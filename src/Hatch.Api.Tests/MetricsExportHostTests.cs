using System.Collections.Concurrent;
using System.Diagnostics;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace Hatch.Api.Tests;

/// <summary>
/// HA-3897: a host started with an endpoint reads the four meters. The endpoint is a
/// port nothing listens on, so nothing is delivered anywhere; an in-memory exporter
/// beside the real one is what a case reads.
///
/// <para>The meters are process-wide, so another case's points may be in the list
/// too: a case asserts presence only.</para>
/// </summary>
public class MetricsExportHostTests(MetricsExportFixture fixture) : IClassFixture<MetricsExportFixture>
{
    [SkippableFact]
    public async Task AnApiWithAnEndpoint_ExportsTheFourMeters()
    {
        fixture.SkipIfUnavailable();

        using var response = await fixture.Client.GetAsync("/api/work/queue");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        // The request's duration is recorded just after the client has its answer, so look
        // again until it is there.
        var deadline = Stopwatch.StartNew();
        List<Metric> seen;
        do
        {
            fixture.Flush();
            seen = fixture.Exported.ToList();
            if (Has(seen, "http.server.request.duration") && HasRoute(seen)) break;
            await Task.Delay(100);
        } while (deadline.Elapsed < TimeSpan.FromSeconds(10));

        Assert.True(HasRoute(seen), "http.server.request.duration has no point for api/work/queue");
        Assert.True(Has(seen, "db.client.connection.count", "Npgsql"), "no Npgsql pool figure");
        Assert.True(Has(seen, "dotnet.gc.collections"), "no garbage-collector figure");
        Assert.True(Has(seen, "hatch.dispatch.scans"), "no dispatch scan figure");
    }

    private static bool Has(IEnumerable<Metric> metrics, string name, string? meter = null) =>
        metrics.Any(m => m.Name == name && (meter is null || m.MeterName == meter));

    private static bool HasRoute(IEnumerable<Metric> metrics)
    {
        foreach (var metric in metrics.Where(m => m.Name == "http.server.request.duration"))
            foreach (var point in metric.GetMetricPoints())
                foreach (var tag in point.Tags)
                    if (tag.Key == "http.route" && tag.Value as string == "api/work/queue") return true;
        return false;
    }
}

public sealed class MetricsExportFixture : IAsyncLifetime
{
    private string? hatch;
    private string? quartz;
    private MinimalFactory? factory;
    private readonly List<Metric> exported = [];

    public HttpClient Client { get; private set; } = null!;

    public IEnumerable<Metric> Exported
    {
        get { lock (exported) return exported.ToList(); }
    }

    public void SkipIfUnavailable() => Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

    public void Flush() => factory!.Services.GetRequiredService<MeterProvider>().ForceFlush(5_000);

    public async Task InitializeAsync()
    {
        if (!HatchDatabase.Available) return;

        (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();
        // Nothing listens on port 1, so the real exporter has nowhere to deliver to.
        factory = new MinimalFactory(hatch, quartz, new CapturedLogs(),
            settings: new Dictionary<string, string> { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:1" },
            services: s => s.ConfigureOpenTelemetryMeterProvider(m => m.AddInMemoryExporter(exported)));
        Client = factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (factory is not null) await factory.DisposeAsync();
        if (hatch is not null && quartz is not null) await MinimalDatabases.DropAsync(hatch, quartz);
    }
}
