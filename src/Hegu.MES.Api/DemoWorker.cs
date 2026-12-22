using System.Diagnostics;
static class DemoWorker
{
    public static void StartDemo(WebApplication app, string cs)
    {
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_ROOT") is string root ? Path.Combine(root, "dotnet") : "dotnet") { UseShellExecute = false };
        info.ArgumentList.Add(Environment.GetEnvironmentVariable("MES_WORKER_DLL") ?? Path.Combine(AppContext.BaseDirectory, "worker", "Hegu.MES.Worker.dll"));

        info.Environment["MES_DB"] = cs;
        info.Environment["MES_WORKER_PARENT"] = Environment.ProcessId.ToString();
        var p = Process.Start(info)!;
        app.Lifetime.ApplicationStopping.Register(() => { if (!p.HasExited) p.Kill(); });
        Console.WriteLine("MES_WORKER_PID=" + p.Id);
    }
}
