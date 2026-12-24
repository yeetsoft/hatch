using Hatch.Api.Modules.Hatch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The line for a heap near its ceiling (HA-3894). The figures are fed, the
/// clock is a fake one, and nothing here allocates toward a real ceiling,
/// collects, or starts the collection callback.
/// </summary>
public class HeapPressureTests
{
    private const long Ceiling = 1000;

    private sealed class FakeHeapReading : IHeapReading
    {
        public long HeapBytes { get; set; }

        public long CeilingBytes { get; set; } = Ceiling;

        public HeapReading Read() => new(HeapBytes, CeilingBytes);
    }

    private static HeapPressureCheck NewCheck(
        RequestsInFlight inFlight, FakeHeapReading heap, CapturedLogs logs, int percent = 80) =>
        new(inFlight, heap, Options.Create(new HatchOptions { HeapWarnPercent = percent }),
            logs.CreateLogger("test").AsLogger<HeapPressureCheck>());

    private static List<string> Lines(CapturedLogs logs) =>
        [.. logs.AtLevel(LogLevel.Warning).Where(l => l.StartsWith("Heap at", StringComparison.Ordinal))];

    private static (RequestsInFlight InFlight, FakeTimeProvider Time) NewRegister()
    {
        var time = new FakeTimeProvider();
        return (new RequestsInFlight(time), time);
    }

    /// <summary>Starts a request whose delegate holds until <paramref name="release"/> is set, and returns once it is inside.</summary>
    private static async Task<Task> StartHeldAsync(
        RequestsInFlight inFlight, CapturedLogs logs, TaskCompletionSource release, string path, string pattern, string method,
        int statements, int rows)
    {
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = RequestTableTests.Run(
            RequestTableTests.NewTable(), logs, RequestTableTests.Request(path, pattern, method),
            async _ =>
            {
                for (var i = 0; i < statements; i++) ScanTally.Current!.CountStatement();
                ScanTally.Current!.AddRows(rows);
                inside.SetResult();
                await release.Task;
            },
            inFlight: inFlight);

        await inside.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return run;
    }

    [Fact]
    public async Task AReadingUnderTheShare_WritesNothing_AndOneOverIt_WritesOneLineNamingTheRequests()
    {
        var (inFlight, time) = NewRegister();
        var logs = new CapturedLogs();
        var heap = new FakeHeapReading { HeapBytes = 790 };
        var check = NewCheck(inFlight, heap, logs);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = await StartHeldAsync(inFlight, logs, release, "/api/issues/HA-1/move", "api/issues/{key}/move", "POST", 6, 120344);
        time.Advance(TimeSpan.FromMilliseconds(8200));
        var second = await StartHeldAsync(inFlight, logs, release, "/api/work/next", "api/work/next", "GET", 18, 40);
        time.Advance(TimeSpan.FromMilliseconds(210));

        check.Tick();
        Assert.Empty(Lines(logs));

        heap.HeapBytes = 820;
        check.Tick();

        var line = Assert.Single(Lines(logs));
        Assert.StartsWith("Heap at 82% of its ceiling (820 of 1000 bytes), 2 requests in flight: ", line);
        Assert.Contains("POST api/issues/{key}/move 8410 ms 120344 rows 6 statements key no key; GET api/work/next 210 ms 40 rows 18 statements key no key", line);
        Assert.DoesNotContain("HA-1", line);

        release.SetResult();
        await first;
        await second;
    }

    [Fact]
    public void MoreReadingsOverTheShare_WriteNothing_AReadingTenPointsUnderReArms_AndCrossingAgainWritesASecond()
    {
        var (inFlight, _) = NewRegister();
        var logs = new CapturedLogs();
        var heap = new FakeHeapReading { HeapBytes = 800 };
        var check = NewCheck(inFlight, heap, logs);

        check.Check();
        Assert.Single(Lines(logs));

        foreach (var bytes in new long[] { 810, 900, 1000 })
        {
            heap.HeapBytes = bytes;
            check.Check();
        }

        Assert.Single(Lines(logs));

        // Fallen, but not 10 points: still not armed.
        heap.HeapBytes = 750;
        check.Check();
        heap.HeapBytes = 900;
        check.Check();
        Assert.Single(Lines(logs));

        heap.HeapBytes = 700;
        check.Check();
        Assert.Single(Lines(logs));

        heap.HeapBytes = 810;
        check.Check();
        Assert.Equal(2, Lines(logs).Count);
    }

    [Fact]
    public void WithSixtyRequestsInFlight_TheLineNamesFifty_LongestFirst_ThenCountsTheRest()
    {
        var (inFlight, time) = NewRegister();
        var logs = new CapturedLogs();
        var heap = new FakeHeapReading { HeapBytes = 900 };
        var check = NewCheck(inFlight, heap, logs);

        // The first to start is the longest running: route r0 .. r59.
        for (var i = 0; i < 60; i++)
        {
            inFlight.Add("GET", $"route/r{i}", null, TimeSpan.Zero);
            time.Advance(TimeSpan.FromMilliseconds(10));
        }

        check.Check();

        var line = Assert.Single(Lines(logs));
        Assert.Contains("60 requests in flight", line);
        Assert.EndsWith("; and 10 more", line.TrimEnd());
        Assert.Equal(50, System.Text.RegularExpressions.Regex.Matches(line, @"GET route/r\d+ ").Count);
        Assert.True(line.IndexOf("route/r0 ", StringComparison.Ordinal) < line.IndexOf("route/r1 ", StringComparison.Ordinal));
        Assert.Contains("route/r49 ", line);
        Assert.DoesNotContain("route/r50 ", line);
    }

    [Fact]
    public void ASettingOfZero_WritesNothing_EvenAtAFullHeap()
    {
        var (inFlight, _) = NewRegister();
        var logs = new CapturedLogs();
        var heap = new FakeHeapReading { HeapBytes = Ceiling };
        var check = NewCheck(inFlight, heap, logs, percent: 0);

        check.Check();
        check.Tick();

        Assert.Empty(Lines(logs));
    }

    [Fact]
    public void TheSetting_FallsBackToEightyOnlyWhenNegativeOrOverOneHundred()
    {
        Assert.Equal(80, HeapPressureCheck.WarnPercent(new HatchOptions()));
        Assert.Equal(80, HeapPressureCheck.WarnPercent(new HatchOptions { HeapWarnPercent = -1 }));
        Assert.Equal(80, HeapPressureCheck.WarnPercent(new HatchOptions { HeapWarnPercent = 101 }));
        Assert.Equal(0, HeapPressureCheck.WarnPercent(new HatchOptions { HeapWarnPercent = 0 }));
        Assert.Equal(1, HeapPressureCheck.WarnPercent(new HatchOptions { HeapWarnPercent = 1 }));
        Assert.Equal(100, HeapPressureCheck.WarnPercent(new HatchOptions { HeapWarnPercent = 100 }));
    }

    [Fact]
    public void ACeilingOfZero_WritesNothing_AndDoesNotThrow()
    {
        var (inFlight, _) = NewRegister();
        var logs = new CapturedLogs();
        var heap = new FakeHeapReading { HeapBytes = 500, CeilingBytes = 0 };
        var check = NewCheck(inFlight, heap, logs);

        check.Check();

        Assert.Empty(Lines(logs));
    }

    [Fact]
    public void OneRequest_ReadsAsOneRequest_AndNoneAsNone()
    {
        var (inFlight, _) = NewRegister();
        var logs = new CapturedLogs();
        var heap = new FakeHeapReading { HeapBytes = 900 };
        var check = NewCheck(inFlight, heap, logs);
        inFlight.Add("GET", "api/work/next", null, TimeSpan.Zero);

        check.Check();
        Assert.Contains(", 1 request in flight: GET api/work/next 0 ms 0 rows 0 statements key no key", Assert.Single(Lines(logs)));

        heap.HeapBytes = 100;
        check.Check();
        foreach (var entry in inFlight.Entries.ToList()) inFlight.Remove(entry);
        heap.HeapBytes = 900;
        check.Check();

        Assert.Contains(", 0 requests in flight: ", Lines(logs)[1]);
    }

    private sealed class ThrowingHeapReading : IHeapReading
    {
        public HeapReading Read() => throw new InvalidOperationException("no memory to read the heap");
    }

    [Fact]
    public void ACollectionCallback_WhoseCheckThrows_StillRegistersAgain()
    {
        var (inFlight, _) = NewRegister();
        var check = new HeapPressureCheck(inFlight, new ThrowingHeapReading(),
            Options.Create(new HatchOptions { HeapWarnPercent = 80 }),
            new CapturedLogs().CreateLogger("test").AsLogger<HeapPressureCheck>());
        var callback = new HeapPressureCheck.FullCollectionCallback(check, seen: -1);

        Assert.True(callback.Pulse());
        Assert.True(callback.Pulse());

        GC.KeepAlive(check);
    }
}
