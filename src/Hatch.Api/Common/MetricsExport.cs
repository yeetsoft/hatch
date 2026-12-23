using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Common;

/// <summary>
/// Opt-in export of the API's meters over OTLP (the OpenTelemetry protocol), pushed
/// to a collector. Off unless <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set to something:
/// then no provider is registered, no exporter runs and nothing leaves the process.
///
/// <para>Four meters are sent, and nothing else: request time by route
/// (<c>Microsoft.AspNetCore.Hosting</c>), the database pool (<c>Npgsql</c>), the
/// heap and the garbage collector (<c>System.Runtime</c>) and the dispatch scans
/// (<see cref="ScanMetrics.MeterName"/>). None of them carries an API key's name:
/// the route is a template, and the scan caller is a closed list.</para>
///
/// <para>The exporter reads every other <c>OTEL_*</c> variable itself (protocol,
/// headers, interval), so nothing here repeats them.</para>
/// </summary>
public static class MetricsExport
{
    public const string EndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public const string DefaultServiceName = "hatch-api";

    public static IServiceCollection AddHatchMetricsExport(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration[EndpointSetting])) return services;

        services.AddOpenTelemetry()
            // The detector comes after AddService, or OTEL_SERVICE_NAME would lose to the default.
            .ConfigureResource(r => r.AddService(DefaultServiceName).AddEnvironmentVariableDetector())
            .WithMetrics(m => m
                .AddMeter(ScanMetrics.MeterName, ProcessPressure.NpgsqlMeter, "Microsoft.AspNetCore.Hosting", "System.Runtime")
                .AddOtlpExporter());
        return services;
    }
}
