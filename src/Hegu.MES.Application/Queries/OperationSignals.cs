namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

public sealed record OperationSignal(string Code, string Title, string Severity, string Detail, int HoldSeconds = 0);

public static class OperationSignals
{
    public static List<OperationSignal> Collect(JsonObject status, bool demo, RequestWindow.Report report)
    {
        List<OperationSignal> signals = [];
        if (!status.Flag("worker")) signals.Add(new("worker", "后台心跳异常", "严重", "60 秒内未收到同版本 Worker 心跳"));
        if (!demo)
        {
            var streaming = status["replicas"]!.AsArray().Where(r => r!["state"]!.ToString() == "streaming").ToList();
            if (streaming.Count < 2) signals.Add(new("replicas","流复制备库不足","严重",$"当前 {streaming.Count} 台，要求至少 2 台"));
            if (!streaming.Any(r => r!["sync"]!.ToString() is "sync" or "quorum"))
                signals.Add(new("sync","无同步备库","严重","请核对同步策略和回放进度"));
        }
        void Count(string code, string title, string severity)
        {
            if (status.Num(code) > 0) signals.Add(new(code, title, severity, $"检测到 {status.Num(code)} 项"));
        }
        Count("issues","质检待复验","严重");
        Count("blocked","冻结授权待核账","严重");
        Count("expired","授权到期未交账","关注");
        Count("jobs","打印任务中断","关注");
        Count("overdue","流程审批超期","关注");
        Count("mismatches","ERP 差异待处理","关注");
        // Allow other application nodes to report their own readings before clearing local API signals.
        if (report.Total.Errors > 0)
        {
            var trace = report.Incidents.FirstOrDefault(i => i.Status >= 500)?.Trace;
            signals.Add(new("errors","接口服务错误","严重",$"窗口内 {report.Total.Errors} 次 5xx" +
                (trace == null ? "" : $" · 追踪号 {trace}"), 60));
        }
        if (report.Total.P95 >= report.Threshold)
            signals.Add(new("latency","接口耗时超限","关注",$"P95 为 {report.Total.P95} ms，阈值 {report.Threshold} ms",60));
        return signals;
    }
}
