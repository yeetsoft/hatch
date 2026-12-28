using Hatch.Api.Modules.Hatch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The pressure line every minute (HA-3895). The figures are fed and the clock is
/// a fake one: nothing here waits, collects or opens a connection.
/// </summary>
public class PressureLogTests
{
    private static readonly string[] FieldNames =
    [
        "HeapBytes", "HeapPercent", "GcPausePercent", "PoolSize", "PoolInUse", "PoolIdle", "PoolWaiting",
        "QuartzInUse", "QuartzIdle", "Threads", "Queued", "InFlight", "Requests", "Seconds", "Routes", "Keys",
    ];

    private sealed class FakeHeapReading : IHeapReading
    {
        public long HeapBytes { get; set; } = 250;

        public long CeilingBytes { get; set; } = 1000;

        public TimeSpan GcPause { get; set; }

        public HeapReading Read() => new(HeapBytes, CeilingBytes, GcPause);
    }

    private sealed class FakePressure : IProcessPressure
    {
        public PoolFigures? Hatch { get; set; } = new(10, 3, 2, 4);

        public PoolFigures? Quartz { get; set; } = new(5, 1, 4);

        public PressureReading Read() => new(
            new ProcessFigures(DateTimeOffset.UnixEpoch, 0, 1),
            new ControlGroupLimits(null, null, null, null, null, null),
            new GcFigures(0, 0, 0, 0, false),
            new ThreadPoolFigures(31, 7),
            Hatch,
            Quartz,
            0);
    }

    /// <summary>Keeps each line's structured values, which <see cref="CapturedLogs"/> flattens into text.</summary>
    private sealed class StructuredLogger : ILogger<PressureLogCheck>
    {
        public List<(LogLevel Level, Dictionary<string, object?> Values, string Text)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(p => p.Key, p => p.Value) ?? [];
            Lines.Add((logLevel, values, formatter(state, exception)));
        }
    }

    private sealed class Rig
    {
        public FakeTimeProvider Time { get; } = new();

        public RequestTable Table { get; }

        public RequestsInFlight InFlight { get; }

        public FakeHeapReading Heap { get; } = new();

        public FakePressure Pressure { get; } = new();

        public StructuredLogger Logger { get; } = new();

        public PressureLogCheck Check { get; }

        public Rig(int seconds = 60)
        {
            Table = new RequestTable(Time);
            InFlight = new RequestsInFlight(Time);
            Check = new PressureLogCheck(
                Table, InFlight, Heap, Pressure, Options.Create(new HatchOptions { PressureLogSeconds = seconds }), Time, Logger);
        }

        public void Record(string method, string route, int count = 1)
        {
            for (var i = 0; i < count; i++) Table.Record(method, route, TimeSpan.FromMilliseconds(1).Ticks, 200, 0, 0, 0, 0);
        }

        public void AdvanceAndTick(int seconds)
        {
            Time.Advance(TimeSpan.FromSeconds(seconds));
            Check.Tick();
        }

        public Dictionary<string, object?> Line(int index) => Logger.Lines[index].Values;
    }

    [Fact]
    public void NoLineBeforeTheInterval_OneAtIt_AndAnotherAFullIntervalLater()
    {
        var rig = new Rig();

        rig.AdvanceAndTick(59);
        Assert.Empty(rig.Logger.Lines);

        rig.AdvanceAndTick(1);
        Assert.Single(rig.Logger.Lines);
        Assert.Equal(LogLevel.Information, rig.Logger.Lines[0].Level);

        rig.AdvanceAndTick(30);
        Assert.Single(rig.Logger.Lines);

        rig.AdvanceAndTick(30);
        Assert.Equal(2, rig.Logger.Lines.Count);
    }

    [Fact]
    public void ALine_CarriesEveryField_WithTheFedValues()
    {
        var rig = new Rig();
        rig.Heap.HeapBytes = 333;
        rig.Record("GET", "api/issues", 2);
        rig.InFlight.Add("GET", "api/work/next", null, TimeSpan.FromSeconds(30));

        rig.AdvanceAndTick(60);

        var values = rig.Line(0);
        foreach (var name in FieldNames) Assert.True(values.ContainsKey(name), $"the line has no {name}");
        Assert.Equal(333L, values["HeapBytes"]);
        Assert.Equal(33.3, values["HeapPercent"]);
        Assert.Equal(0.0, values["GcPausePercent"]);
        Assert.Equal(10, values["PoolSize"]);
        Assert.Equal(3L, values["PoolInUse"]);
        Assert.Equal(2L, values["PoolIdle"]);
        Assert.Equal(4L, values["PoolWaiting"]);
        Assert.Equal(1L, values["QuartzInUse"]);
        Assert.Equal(4L, values["QuartzIdle"]);
        Assert.Equal(31, values["Threads"]);
        Assert.Equal(7L, values["Queued"]);
        Assert.Equal(1, values["InFlight"]);
        Assert.Equal(2L, values["Requests"]);
        Assert.Equal(60L, values["Seconds"]);
        Assert.Equal("GET api/issues=2", values["Routes"]);
        Assert.Contains("4 waiting", rig.Logger.Lines[0].Text);
    }

    [Fact]
    public void APoolWithNoFigures_WritesZeroForItsFields()
    {
        var rig = new Rig();
        rig.Pressure.Hatch = null;
        rig.Pressure.Quartz = new PoolFigures(5, null, null);

        rig.AdvanceAndTick(60);

        var values = rig.Line(0);
        foreach (var name in new[] { "PoolSize", "PoolInUse", "PoolIdle", "PoolWaiting", "QuartzInUse", "QuartzIdle" })
            Assert.Equal(0, Convert.ToInt64(values[name]));
        Assert.Equal("none", values["Routes"]);
    }

    [Fact]
    public void TwelveRoutes_GiveTenNamed_AndTheRestSummed_WithEveryRequestCounted()
    {
        var rig = new Rig();
        // Fast ones count as much as slow ones: each is recorded at 1 ms.
        for (var i = 1; i <= 12; i++) rig.Record("GET", $"api/route-{i:00}", i);

        rig.AdvanceAndTick(60);

        var values = rig.Line(0);
        Assert.Equal(78L, values["Requests"]);
        var routes = Assert.IsType<string>(values["Routes"]);
        Assert.StartsWith("GET api/route-12=12; GET api/route-11=11;", routes);
        Assert.EndsWith("; and 2 more=3", routes);
        Assert.Equal(11, routes.Split("; ").Length);
        Assert.DoesNotContain("route-01", routes);
    }

    [Fact]
    public void ASecondInterval_CountsOnlyWhatCameAfterTheFirst()
    {
        var rig = new Rig();
        rig.Record("GET", "api/issues", 5);
        rig.AdvanceAndTick(60);

        rig.Record("GET", "api/issues", 2);
        rig.Record("POST", "api/issues/{key}/move", 1);
        rig.AdvanceAndTick(60);

        Assert.Equal(5L, rig.Line(0)["Requests"]);
        Assert.Equal(3L, rig.Line(1)["Requests"]);
        Assert.Equal("GET api/issues=2; POST api/issues/{key}/move=1", rig.Line(1)["Routes"]);

        rig.AdvanceAndTick(60);
        Assert.Equal(0L, rig.Line(2)["Requests"]);
        Assert.Equal("none", rig.Line(2)["Routes"]);
    }

    [Fact]
    public void ThePauseShare_IsForTheInterval_NotSinceStart()
    {
        var rig = new Rig();
        rig.Heap.GcPause = TimeSpan.FromSeconds(6);
        rig.AdvanceAndTick(60);
        Assert.Equal(10.0, rig.Line(0)["GcPausePercent"]);

        // Constant total: nothing paused in this interval, however much was before.
        rig.AdvanceAndTick(60);
        Assert.Equal(0.0, rig.Line(1)["GcPausePercent"]);
    }

    [Fact]
    public void TheInterval_DefaultsToSixty_ZeroStaysZero_AndANegativeFallsBack()
    {
        Assert.Equal(60, PressureLogCheck.Interval(new HatchOptions()));
        Assert.Equal(0, PressureLogCheck.Interval(new HatchOptions { PressureLogSeconds = 0 }));
        Assert.Equal(60, PressureLogCheck.Interval(new HatchOptions { PressureLogSeconds = -5 }));
        Assert.Equal(15, PressureLogCheck.Interval(new HatchOptions { PressureLogSeconds = 15 }));
    }

    [Fact]
    public void ZeroSeconds_WritesNothing_HoweverLongTheClockRuns()
    {
        var rig = new Rig(seconds: 0);
        rig.Record("GET", "api/issues");

        for (var i = 0; i < 10; i++) rig.AdvanceAndTick(600);

        Assert.Empty(rig.Logger.Lines);
    }
}
