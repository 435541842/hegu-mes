using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Hegu.MES.ArchitectureTests;

public partial class Boundaries
{
    static string ProjectFile(string relative) => Path.Combine(Root().FullName,relative);
    static string Read(string relative) => File.ReadAllText(ProjectFile(relative)).Replace("\r\n","\n");

    [Fact]
    public void ReleaseMetadataMatchesAllEntrypoints()
    {
        var version=XDocument.Parse(Read("src/Directory.Build.props")).Descendants("Version").Single().Value;
        Assert.Matches(@"^\d+\.\d+\.\d+$",version);
        foreach(var project in Directory.GetFiles(ProjectFile("src"),"*.csproj",SearchOption.AllDirectories))
            Assert.Empty(XDocument.Load(project).Descendants("Version"));
        Assert.Contains("v"+version+"</small>",Read("web/src/WorkspaceNav.vue"));
        Assert.Contains("VERSION = \""+version+"\"",Read("ops/deploy.py"));
        Assert.Contains("X-Mes-Release: "+version,Read("ops/check-entry.sh"));
        Assert.Contains("mes-"+version+"-XXXXXX",Read("scripts/release.sh"));
        Assert.Contains("MesRelease.Version",Read("src/Hegu.MES.Api/ApiDocs.cs"));
        Assert.Contains("MesRelease.Version",Read("src/Hegu.MES.Infrastructure/Persistence/LaunchAcceptance.cs"));
    }

    [Fact]
    public void AllPublishedMigrationsRemainImmutable()
    {
        var paths=Read("tests/fixtures/6.1.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var previous=Read("tests/fixtures/6.4.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var published=Read("tests/fixtures/6.6.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(51,paths.Length);
        Assert.Equal(52,previous.Length);
        Assert.Equal(53,published.Length);
        var identity=Read("tests/fixtures/6.8.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(54,identity.Length);
        var monitoring=Read("tests/fixtures/7.4.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(55,monitoring.Length);
        var previousIndustry=Read("tests/fixtures/7.6.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var measurement=Read("tests/fixtures/7.7.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var routes=Read("tests/fixtures/7.8.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var lab=Read("tests/fixtures/7.9.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var engine=Read("tests/fixtures/8.0.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var latest=Read("tests/fixtures/8.1.0-SCHEMA256").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(61,latest.Length);
        Assert.Equal(engine,latest.Take(60));
        Assert.Equal(lab,latest.Take(59));
        Assert.Equal(routes,latest.Take(58));
        Assert.Equal(measurement,latest.Take(57));
        Assert.Equal(previousIndustry,latest.Take(56));
        Assert.Equal(monitoring,latest.Take(55));
        Assert.Equal(identity,latest.Take(54));
        Assert.Equal(published,latest.Take(53));
        Assert.Equal(previous,published.Take(52));
        Assert.Equal(paths,published.Take(51));
        foreach(var line in latest)
        {
            var hash=SHA256.HashData(Encoding.UTF8.GetBytes(Read("src/Hegu.MES.Infrastructure/Persistence/"+line[66..])));
            Assert.True(Convert.ToHexStringLower(hash)==line[..64],"已发布迁移被修改 "+line[66..]);
        }
    }

    [Fact]
    public void MigrationResourcesMatchTheUpgradeSequence()
    {
        const string dir="src/Hegu.MES.Infrastructure/Persistence/";
        var catalog=Read(dir+"SchemaMigration.cs");
        var files=Directory.GetFiles(ProjectFile(dir+"Migrations"),"*.sql").Select(Path.GetFileName).Order().ToList();
        var previous=0;
        for(int i=0;i<files.Count;i++)
        {
            Assert.StartsWith((i+2).ToString("D4")+"_",files[i]);
            var pos=catalog.IndexOf("Hegu.MES.Migrations."+files[i]+"\"",StringComparison.Ordinal);
            Assert.True(pos>previous,files[i]);
            previous=pos;
        }
        Assert.Equal(files.Count,catalog.Split("Hegu.MES.Migrations.").Length-1);
        Assert.Contains("max(version)="+(files.Count+1)+" from schema_migrations",Read("scripts/drill.sh"));
    }

    [Fact]
    public void ReadModelsDoNotDiscardCommandCancellation()
    {
        foreach(var file in Directory.GetFiles(ProjectFile("src/Hegu.MES.Infrastructure/ReadModels"),"*.cs",SearchOption.AllDirectories))
        {
            var code=File.ReadAllText(file);
            Assert.DoesNotMatch(@"\bnew\s+Db\s*\(\s*\w+\s*\)",code);
            Assert.DoesNotMatch(@"\b(OpenConnectionAsync|ExecuteReaderAsync|ExecuteScalarAsync|ExecuteNonQueryAsync)\s*\(\s*\)",code);
        }
    }
}
