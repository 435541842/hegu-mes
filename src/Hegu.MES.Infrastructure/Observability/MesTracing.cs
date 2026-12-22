namespace Hegu.MES.Infrastructure;

using System.Diagnostics;
using System.Globalization;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

internal static class MesTracing
{
    internal static readonly ActivitySource Source = new("Hegu.MES");
    public static bool Enabled { get; private set; }

    internal static Uri Collector(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo != "" || uri.Fragment != "" ||
            uri.Query != "" || uri.AbsolutePath != "/v1/traces" ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback))
            throw new InvalidOperationException("MES_OTLP_TRACES 需要 HTTPS 或本机 HTTP 地址，路径为 /v1/traces");
        return uri;
    }

    public static TracerProvider? Start(string component)
    {
        var url = Environment.GetEnvironmentVariable("MES_OTLP_TRACES");
        if (string.IsNullOrWhiteSpace(url)) return null;
        var endpoint = Collector(url);
        if (!double.TryParse(Environment.GetEnvironmentVariable("MES_TRACE_RATIO") ?? "0.05",
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var ratio)
            || !double.IsFinite(ratio) || ratio < 0 || ratio > 1)
            throw new InvalidOperationException("MES_TRACE_RATIO 取值应为 0 至 1");
        var provider = Sdk.CreateTracerProviderBuilder()
            .SetResourceBuilder(ResourceBuilder.CreateEmpty().AddService("Hegu.MES." + component, serviceVersion: MesRelease.Version))
            .SetSampler(new TraceIdRatioBasedSampler(ratio))
            .AddSource(Source.Name)
            .AddOtlpExporter(o =>
            {
                o.Endpoint = endpoint;
                o.Protocol = OtlpExportProtocol.HttpProtobuf;
                o.ExportProcessorType = ExportProcessorType.Batch;
                o.TimeoutMilliseconds = 3000;
                o.HttpClientFactory = () => new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
            }).Build();
        Enabled = true;
        return provider;
    }

    internal static string? CurrentParent =>
        Activity.Current is { Recorded:true, IdFormat:ActivityIdFormat.W3C } span && span.Source == Source ? span.Id : null;

    public static Activity? Consume(string? parent)
    {
        if (!Enabled || !ActivityContext.TryParse(parent, null, true, out var context)) return null;
        return Source.StartActivity("transfer.process", ActivityKind.Consumer, context);
    }
}
