using System.Reflection;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The line for a request still running (HA-3893). No database and no real
/// sleeps: the delegate is held on a task, and the clock is a fake one.
/// </summary>
public class LongRequestTests
{
    private const string Pattern = "api/issues/{key}";
    private const int BoundMs = 100;

    private static LongRequestCheck NewCheck(RequestsInFlight inFlight, CapturedLogs logs, int boundMs = BoundMs) =>
        new(inFlight, Options.Create(new HatchOptions { LongRequestMs = boundMs }),
            logs.CreateLogger("test").AsLogger<LongRequestCheck>());

    private static List<string> Lines(CapturedLogs logs) =>
        [.. logs.AtLevel(LogLevel.Warning).Where(l => l.StartsWith("Request still running", StringComparison.Ordinal))];

    /// <summary>Starts a request whose delegate holds until <paramref name="release"/> is set, and returns once it is inside.</summary>
    private static async Task<Task> StartHeldAsync(
        RequestsInFlight inFlight, CapturedLogs logs, TaskCompletionSource release, params object[] metadata)
    {
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = RequestTableTests.Run(
            RequestTableTests.NewTable(), logs, RequestTableTests.Request("/api/issues/HA-1", Pattern, "GET", metadata),
            async _ =>
            {
                ScanTally.Current!.CountStatement();
                ScanTally.Current.CountStatement();
                ScanTally.Current.AddRows(7);
                inside.SetResult();
                await release.Task;
            },
            inFlight: inFlight);

        await inside.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return run;
    }

    [Fact]
    public async Task ARequestPastTheBound_WritesOneWarning_WhileItRuns_AndOnlyOne()
    {
        var time = new FakeTimeProvider();
        var inFlight = new RequestsInFlight(time);
        var logs = new CapturedLogs();
        var check = NewCheck(inFlight, logs);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = await StartHeldAsync(inFlight, logs, release);

        time.Advance(TimeSpan.FromMilliseconds(BoundMs + 50));
        check.Tick();
        check.Tick();
        time.Advance(TimeSpan.FromSeconds(5));
        check.Tick();

        var line = Assert.Single(Lines(logs));
        Assert.Contains($"Request still running {Pattern}: GET, 150 ms so far, 2 statements, 7 rows read, key no key", line);
        Assert.DoesNotContain("HA-1", line);
        Assert.Single(inFlight.Entries);

        release.SetResult();
        await run;
        Assert.Empty(inFlight.Entries);
    }

    [Fact]
    public async Task ARequestThatFinishesUnderTheBound_WritesNothing()
    {
        var time = new FakeTimeProvider();
        var inFlight = new RequestsInFlight(time);
        var logs = new CapturedLogs();
        var check = NewCheck(inFlight, logs);

        await RequestTableTests.Run(
            RequestTableTests.NewTable(), logs, RequestTableTests.Request("/api/issues/HA-1", Pattern),
            _ =>
            {
                time.Advance(TimeSpan.FromMilliseconds(BoundMs - 1));
                return Task.CompletedTask;
            },
            inFlight: inFlight);

        time.Advance(TimeSpan.FromMinutes(1));
        check.Tick();

        Assert.Empty(Lines(logs));
    }

    [Fact]
    public async Task ABoundOfZero_WritesNothing()
    {
        var time = new FakeTimeProvider();
        var inFlight = new RequestsInFlight(time);
        var logs = new CapturedLogs();
        var check = NewCheck(inFlight, logs, boundMs: 0);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = await StartHeldAsync(inFlight, logs, release);
        time.Advance(TimeSpan.FromHours(1));
        check.Tick();
        release.SetResult();
        await run;

        Assert.Empty(Lines(logs));
    }

    [Fact]
    public void TheBound_FallsBackOnlyWhenNegative()
    {
        Assert.Equal(10000, LongRequestCheck.Bound(new HatchOptions()));
        Assert.Equal(0, LongRequestCheck.Bound(new HatchOptions { LongRequestMs = 0 }));
        Assert.Equal(250, LongRequestCheck.Bound(new HatchOptions { LongRequestMs = 250 }));
        Assert.Equal(10000, LongRequestCheck.Bound(new HatchOptions { LongRequestMs = -5 }));
    }

    [Fact]
    public async Task AHeldOpenRoute_WritesNothing_UntilItHasRunPastItsWaitAndTheBound()
    {
        var time = new FakeTimeProvider();
        var inFlight = new RequestsInFlight(time);
        var logs = new CapturedLogs();
        var check = NewCheck(inFlight, logs);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = await StartHeldAsync(inFlight, logs, release, new HeldOpenAttribute(25));

        time.Advance(TimeSpan.FromMilliseconds(BoundMs + 1));
        check.Tick();
        Assert.Empty(Lines(logs));

        time.Advance(TimeSpan.FromSeconds(25) - TimeSpan.FromMilliseconds(1));
        check.Tick();
        Assert.Empty(Lines(logs));

        time.Advance(TimeSpan.FromMilliseconds(1));
        check.Tick();
        Assert.Single(Lines(logs));

        release.SetResult();
        await run;
    }

    [Fact]
    public async Task TheRegister_IsEmptyAfterANormalEnd_AThrow_AndACancelledRequest()
    {
        var inFlight = new RequestsInFlight(new FakeTimeProvider());
        var logs = new CapturedLogs();

        await RequestTableTests.Run(
            RequestTableTests.NewTable(), logs, RequestTableTests.Request("/api/issues/HA-1", Pattern),
            _ =>
            {
                Assert.Single(inFlight.Entries);
                return Task.CompletedTask;
            },
            inFlight: inFlight);
        Assert.Empty(inFlight.Entries);

        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestTableTests.Run(
            RequestTableTests.NewTable(), logs, RequestTableTests.Request("/api/issues/HA-1", Pattern),
            _ => throw new InvalidOperationException("boom"), inFlight: inFlight));
        Assert.Empty(inFlight.Entries);

        using var cts = new CancellationTokenSource();
        var context = RequestTableTests.Request("/api/issues/HA-1", Pattern);
        context.RequestAborted = cts.Token;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RequestTableTests.Run(
            RequestTableTests.NewTable(), logs, context,
            _ =>
            {
                cts.Cancel();
                cts.Token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
            inFlight: inFlight));
        Assert.Empty(inFlight.Entries);
    }

    [Fact]
    public async Task TheWatch_TicksEveryCheckEachSecond_AndALoudCheckStopsNeitherTheOthersNorTheNextBeat()
    {
        var time = new FakeTimeProvider();
        var logs = new CapturedLogs();
        var loud = new CountingCheck(throws: true);
        var quiet = new CountingCheck(throws: false);
        using var watch = new RequestWatch([loud, quiet], time, logs.CreateLogger("test").AsLogger<RequestWatch>());

        await watch.StartAsync(CancellationToken.None);
        try
        {
            for (var beat = 1; beat <= 2; beat++)
            {
                time.Advance(RequestWatch.Every);
                await quiet.Beat(beat).WaitAsync(TimeSpan.FromSeconds(10));
            }

            Assert.Equal(2, loud.Ticks);
            Assert.Equal(2, quiet.Ticks);
            Assert.Contains(logs.AtLevel(LogLevel.Warning), l => l.Contains("A request check failed: CountingCheck"));
        }
        finally
        {
            await watch.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task TheWatch_SurvivesALoggerThatAlsoThrows()
    {
        var time = new FakeTimeProvider();
        var loud = new CountingCheck(throws: true);
        var quiet = new CountingCheck(throws: false);
        using var watch = new RequestWatch([loud, quiet], time, new ThrowingLogger());

        watch.Tick();
        Assert.Equal(1, loud.Ticks);
        Assert.Equal(1, quiet.Ticks);

        await watch.StartAsync(CancellationToken.None);
        try
        {
            for (var beat = 2; beat <= 3; beat++)
            {
                time.Advance(RequestWatch.Every);
                await quiet.Beat(beat).WaitAsync(TimeSpan.FromSeconds(10));
            }

            Assert.Equal(3, loud.Ticks);
            Assert.Equal(3, quiet.Ticks);
            Assert.False(watch.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await watch.StopAsync(CancellationToken.None);
        }
    }

    private sealed class ThrowingLogger : ILogger<RequestWatch>
    {
        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new InvalidOperationException("the logger is out of memory");
    }

    [Fact]
    public void EveryActionThatTakesAWait_SaysHowLongItMayHoldTheRequest()
    {
        var actions = typeof(HatchModule).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetParameters().Any(p => p.Name == "wait"))
            .ToList();

        Assert.NotEmpty(actions);
        Assert.All(actions, m => Assert.True(
            m.GetCustomAttribute<HeldOpenAttribute>() is { } held
                && held.Allowance == TimeSpan.FromSeconds(ConversationsController.MaxWaitSeconds),
            $"{m.DeclaringType!.Name}.{m.Name} takes a wait and has no HeldOpen"));
    }

    private sealed class CountingCheck(bool throws) : IRequestWatchCheck
    {
        private readonly object gate = new();
        private readonly Dictionary<int, TaskCompletionSource> beats = [];
        private int ticks;

        public int Ticks => Volatile.Read(ref ticks);

        /// <summary>Completes once the check has been ticked this many times.</summary>
        public Task Beat(int n)
        {
            lock (gate) return Source(n).Task;
        }

        public void Tick()
        {
            var n = Interlocked.Increment(ref ticks);
            lock (gate) Source(n).TrySetResult();
            if (throws) throw new InvalidOperationException("boom");
        }

        private TaskCompletionSource Source(int n) =>
            beats.TryGetValue(n, out var s) ? s : beats[n] = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
