using System.Net;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the process is short of (HA-3216), with no database: the control
/// group read from a folder of sample files, and the controller's answer as
/// the route serializes it.
/// </summary>
public sealed class ProcessPressureTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"ha-3216-{Guid.NewGuid():N}");

    public ProcessPressureTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void SampleFiles_GiveEveryLimit()
    {
        WriteSample(cpuMax: "150000 100000", memoryMax: "536870912");

        using var json = Answer(new ControlGroupReader(folder));
        var limits = json.RootElement.GetProperty("limits");

        Assert.Equal(1.5, limits.GetProperty("cpuLimit").GetDouble());
        Assert.Equal(1000, limits.GetProperty("periods").GetInt64());
        Assert.Equal(12, limits.GetProperty("periodsThrottled").GetInt64());
        Assert.Equal(0.8, limits.GetProperty("throttledSeconds").GetDouble());
        Assert.Equal(536870912, limits.GetProperty("memoryLimitBytes").GetInt64());
        Assert.Equal(268435456, limits.GetProperty("memoryBytes").GetInt64());
    }

    [Fact]
    public void Max_GivesNullLimits_AndStillThePeriods()
    {
        WriteSample(cpuMax: "max 100000", memoryMax: "max");

        var limits = new ControlGroupReader(folder).Read();

        Assert.Null(limits.CpuLimit);
        Assert.Null(limits.MemoryLimitBytes);
        Assert.Equal(1000, limits.Periods);
        Assert.Equal(12, limits.PeriodsThrottled);
        Assert.Equal(268435456, limits.MemoryBytes);
    }

    [Fact]
    public void NoFolder_GivesEveryLimitNull_AndStillAnswers()
    {
        var reader = new ControlGroupReader(Path.Combine(folder, "missing"));
        var controller = Controller(reader, new DatabaseConnections(null, null), new PoolExhaustedCount());

        Assert.IsType<OkObjectResult>(controller.GetProcess());

        using var json = Answer(reader);
        foreach (var figure in json.RootElement.GetProperty("limits").EnumerateObject())
            Assert.Equal(JsonValueKind.Null, figure.Value.ValueKind);
    }

    [Fact]
    public void AnUnreadableFile_GivesNullForItsOwnFigures_AndNotTheOthers()
    {
        WriteSample(cpuMax: "nonsense", memoryMax: "536870912");

        var limits = new ControlGroupReader(folder).Read();

        Assert.Null(limits.CpuLimit);
        Assert.Equal(1000, limits.Periods);
        Assert.Equal(536870912, limits.MemoryLimitBytes);
    }

    [Fact]
    public void TheProcessFigures_AreRead_AndTheCountIsCarried()
    {
        var count = new PoolExhaustedCount();
        count.Add();
        count.Add();

        using var json = Answer(new ControlGroupReader(folder), count);
        var root = json.RootElement;

        Assert.Equal(2, root.GetProperty("answered503").GetInt64());
        Assert.Equal(Environment.MachineName, root.GetProperty("machine").GetString());
        Assert.Equal(Environment.ProcessorCount, root.GetProperty("process").GetProperty("processors").GetInt32());
        Assert.True(root.GetProperty("process").GetProperty("startedAt").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
        Assert.True(root.GetProperty("process").GetProperty("cpuSeconds").GetDouble() > 0);
        Assert.InRange(root.GetProperty("gc").GetProperty("pausedShare").GetDouble(), 0, 1);
        Assert.True(root.GetProperty("threadPool").GetProperty("threads").GetInt32() > 0);
    }

    [Fact]
    public void APoolWithNoString_IsNull_AndOneNeverOpenedHasItsSizeAlone()
    {
        // A string no test opens, so the driver has no pool under its name.
        var never = $"Host=pressure-test-{Guid.NewGuid():N};Database=none;Username=u;Password=secret;Maximum Pool Size=7";
        using var json = Answer(new ControlGroupReader(folder), connections: new DatabaseConnections(never, null));
        var pools = json.RootElement.GetProperty("pools");

        Assert.Equal(JsonValueKind.Null, pools.GetProperty("quartz").ValueKind);
        var hatch = pools.GetProperty("hatch");
        Assert.Equal(7, hatch.GetProperty("size").GetInt32());
        Assert.Equal(JsonValueKind.Null, hatch.GetProperty("inUse").ValueKind);
        Assert.Equal(JsonValueKind.Null, hatch.GetProperty("idle").ValueKind);
        Assert.Equal(0, hatch.GetProperty("waiting").GetInt64());
        Assert.DoesNotContain("secret", json.RootElement.GetRawText());
        Assert.DoesNotContain("pressure-test", json.RootElement.GetRawText());
    }

    [Fact]
    public void WaitingIsCountedForTheHatchPoolAlone_QuartzHasNone()
    {
        var never = $"Host=pressure-test-{Guid.NewGuid():N};Database=none;Username=u;Password=secret;Maximum Pool Size=7";
        using var json = Answer(new ControlGroupReader(folder), connections: new DatabaseConnections(never, never + ";Application Name=quartz"));
        var pools = json.RootElement.GetProperty("pools");

        Assert.True(pools.GetProperty("hatch").TryGetProperty("waiting", out _));
        Assert.False(pools.GetProperty("quartz").TryGetProperty("waiting", out _));
    }

    private void WriteSample(string cpuMax, string memoryMax)
    {
        File.WriteAllText(Path.Combine(folder, "cpu.max"), cpuMax + "\n");
        File.WriteAllText(Path.Combine(folder, "cpu.stat"),
            "usage_usec 9000000\nuser_usec 6000000\nsystem_usec 3000000\nnr_periods 1000\nnr_throttled 12\nthrottled_usec 800000\n");
        File.WriteAllText(Path.Combine(folder, "memory.max"), memoryMax + "\n");
        File.WriteAllText(Path.Combine(folder, "memory.current"), "268435456\n");
    }

    private static JsonDocument Answer(
        ControlGroupReader reader, PoolExhaustedCount? count = null, DatabaseConnections? connections = null)
    {
        var result = Assert.IsType<OkObjectResult>(
            Controller(reader, connections ?? new DatabaseConnections(null, null), count ?? new PoolExhaustedCount()).GetProcess());
        return JsonDocument.Parse(JsonSerializer.Serialize(result.Value, JsonSerializerOptions.Web));
    }

    private static DiagnosticsController Controller(ControlGroupReader reader, DatabaseConnections connections, PoolExhaustedCount count) =>
        new(new RequestTable(TimeProvider.System), new ProcessPressure(reader, connections, count, new ConnectionTimer(), TimeProvider.System));
}

/// <summary>The route over the real host and the real wall (HA-3216): a key reads it, a signed-out browser does not.</summary>
public class ProcessPressureWallTests
{
    [SkippableFact(Timeout = 120_000)]
    public async Task AKeyReadsThePressure_WithNoSecretInIt_AndASignedOutBrowserIsRefused()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the wall runs on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));
        var missing = Path.Combine(Path.GetTempPath(), $"ha-3216-missing-{Guid.NewGuid():N}");

        await using var host = await WalledHost.StartAsync(deadline, logs,
            services: s => s.AddSingleton(new ControlGroupReader(missing)));

        using var key = await host.AsKeyAsync(await host.MintKeyAsync("pressure-key", host.Some));
        using (var ok = await deadline.BoundAsync("reading as a key", () => key.GetAsync("/api/diagnostics/process")))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            var body = await ok.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(body);

            foreach (var figure in json.RootElement.GetProperty("limits").EnumerateObject())
                Assert.Equal(JsonValueKind.Null, figure.Value.ValueKind);

            // The key's own lookup opened the hatch pool, so the meter has it.
            var hatch = json.RootElement.GetProperty("pools").GetProperty("hatch");
            Assert.True(hatch.GetProperty("size").GetInt32() > 0);
            Assert.Equal(JsonValueKind.Number, hatch.GetProperty("inUse").ValueKind);

            var databaseHost = new Npgsql.NpgsqlConnectionStringBuilder(host.ConnectionString).Host!;
            Assert.DoesNotContain(host.ConnectionString, body);
            Assert.DoesNotContain("Password", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(databaseHost, body, StringComparison.OrdinalIgnoreCase);
        }

        using var nobody = await host.AsNobodyAsync();
        using var refused = await deadline.BoundAsync("reading signed out", () => nobody.GetAsync("/api/diagnostics/process"));
        Assert.True(
            refused.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"a signed-out browser got {(int)refused.StatusCode}");
    }
}
