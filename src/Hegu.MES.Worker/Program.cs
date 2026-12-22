if(args.Length>0 && args[0]=="--collect")
{
    if(args.Length is <2 or >3 || args.Length==3 && args[2]!="--once")throw new ArgumentException("--collect config.json [--once]");
    Environment.ExitCode=await Collector.Run(args[1],args.Length==3);
    return;
}
var cs = Environment.GetEnvironmentVariable("MES_DB");
if (string.IsNullOrWhiteSpace(cs)) throw new InvalidOperationException("未配置 MES_DB");
var factory=Environment.GetEnvironmentVariable("MES_FACTORY_CODE");
if(factory is not (null or "" or "MAIN"))cs=await FactoryConnection.Resolve(cs,factory);
using var traces = MesTracing.Start("Worker");
await using var primary = TransferStorage.Pool(cs);
await TransferBoundary.CheckRoot(primary,factory,TransferStorage.Root);
await TransferWorker.Run(primary, cs, Environment.GetEnvironmentVariable("MES_DEMO") == "1");
