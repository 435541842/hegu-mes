namespace Hegu.MES.Infrastructure;

using Serilog;
using Serilog.Formatting.Json;
using Serilog.Core;
using Serilog.Events;

internal static class StructuredLogging
{
    sealed class RequestPrivacy : ILogEventEnricher
    {
        public void Enrich(LogEvent evt, ILogEventPropertyFactory factory)
        {
            evt.RemovePropertyIfPresent("RequestPath");
            evt.RemovePropertyIfPresent("QueryString");
        }
    }

    public static void Configure(ILoggingBuilder logging, string service)
    {
        var logger = new LoggerConfiguration()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Npgsql", LogEventLevel.Warning)
            .Enrich.With(new RequestPrivacy())
            .Enrich.WithProperty("Service", service)
            .WriteTo.Console(new JsonFormatter(renderMessage: true))
            .CreateLogger();
        logging.ClearProviders().AddSerilog(logger, dispose: true);
        logging.AddFilter("Microsoft", LogLevel.Warning);
        logging.AddFilter("Hegu.Requests", LogLevel.Information);
    }
}
