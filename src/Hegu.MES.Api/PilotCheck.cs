using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Npgsql;

// Runs before migration, bootstrap, listener creation or hosted jobs. Output contains no connection values.
internal static class PilotCheck
{
    public static async Task<int> Run(Func<string,string> env)
    {
        var checks=new SortedDictionary<string,bool>();
        void Verify(string key,Func<bool> predicate)
        {
            try { checks[key]=predicate(); }
            catch(Exception) { checks[key]=false; }
        }
        var factory=env("MES_FACTORY_CODE");
        if(factory=="")factory="MAIN";
        var line=PilotRun.Limit;
        Verify("production",()=>env("MES_DEMO")=="0" && env("MES_TEST")=="0" &&
            env("MES_API_DOCS")=="0" && env("ASPNETCORE_ENVIRONMENT")=="Production");
        Verify("line",()=>line>0);
        Verify("bootstrapRemoved",()=>env("MES_PASS_ADMIN")=="");
        Verify("entry",()=>{
            _=new AccessGate(false,env);
            var urls=env("ASPNETCORE_URLS").Split(';').Select(x=>new Uri(x)).ToArray();
            return urls.Length==2 && urls.All(x=>x.Scheme=="https") &&
                urls.Select(x=>x.Port).ToHashSet().SetEquals(new[]{int.Parse(env("MES_LOCAL_PORT")),int.Parse(env("MES_REMOTE_PORT"))});
        });
        bool Certificate(string path,string secret)
        {
            using var cert=X509CertificateLoader.LoadPkcs12FromFile(env(path),env(secret),
                OperatingSystem.IsMacOS()?X509KeyStorageFlags.DefaultKeySet:X509KeyStorageFlags.EphemeralKeySet);
            return cert.HasPrivateKey && cert.NotBefore<=DateTime.Now && cert.NotAfter>DateTime.Now;
        }
        Verify("tls",()=>Certificate("ASPNETCORE_Kestrel__Certificates__Default__Path","ASPNETCORE_Kestrel__Certificates__Default__Password"));
        Verify("keyring",()=>Certificate("MES_KEY_CERT","MES_KEY_PASSWORD"));
        Verify("storage",()=>{
            var paths=new[]{env("MES_KEY_DIR"),env("MES_TRANSFER_DIR")};
            return paths.All(x=>Path.IsPathFullyQualified(x) && Directory.Exists(x)) &&
                paths.Select(x=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(x))).Distinct().Count()==2;
        });
        Verify("recovery",()=>RecoveryHealth.Load() is {Enabled:true,Issues.Length:0});
        Verify("databaseTls",()=>{
            var cfg=new NpgsqlConnectionStringBuilder(env("MES_DB"));
            return cfg.SslMode==SslMode.VerifyFull && File.Exists(cfg.RootCertificate);
        });
        Verify("databaseHosts",()=>new NpgsqlConnectionStringBuilder(env("MES_DB")).Host!
            .Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count()>=3);
        checks["database"]=false;
        try
        {
            var cfg=new NpgsqlConnectionStringBuilder(env("MES_DB"));
            // Local lab clusters can exercise the inventory query but always fail the TLS check.
            if(checks["databaseTls"] || cfg.Host!.Split(',').All(h=>h.Split(':')[0]=="127.0.0.1"))
            {
                var facts=await PilotInventory.Read(cfg,factory,line);
                checks["database"]=true;
                foreach(var key in new[]{"factory","replicas","admins","catalog","terminal","settled"})
                    checks[key]=facts.Flag(key);
                checks["schema"]=facts.Num("migration")==SchemaMigration.Latest;
                Verify("printerRoutes",()=>{
                    var routes=new PrintRoutes(false,false,env("MES_PRINT_QUEUES"));
                    var main=routes.Queue(facts.Str("primary_printer"));
                    var backup=routes.Queue(facts.Str("backup_printer"));
                    return main!=null && backup!=null && main!=backup;
                });
            }
        }
        catch(Exception) { checks["database"]=false; }
        var failed=checks.Where(x=>!x.Value).Select(x=>x.Key).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new{release=MesRelease.Version,line,checks,failed,passed=failed.Length==0}));
        return failed.Length==0 ? 0 : 2;
    }
}
