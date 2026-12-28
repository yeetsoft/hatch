using System.Net;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Requests counted by the API key they came with (HA-3896), and the key's name on
/// every line that names a request. No database: the key is left on the request
/// by hand, as the wall and the caller identity do.
/// </summary>
public class RequestTableKeyTests
{
    private static long Ms(double ms) => (long)(ms * System.Diagnostics.Stopwatch.Frequency / 1000);

    private static List<string> SlowLines(CapturedLogs logs) =>
        [.. logs.AtLevel(LogLevel.Information).Where(l => l.StartsWith("Slow request", StringComparison.Ordinal))];

    private static EfApiKey NewKey(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Prefix = "hatch_ak_abc",
        Hash = AuthTokens.Hash("hatch_ak_secret"),
        CreatedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public async Task TwoKeys_GetOneRowEach_AndARequestWithNoKeyCountsUnderNoKey()
    {
        var table = RequestTableTests.NewTable();
        var logs = new CapturedLogs();

        async Task Make(string? key, int status, int statements, int rows)
        {
            var context = RequestTableTests.Request("/api/issues/HA-1");
            await RequestTableTests.Run(table, logs, context, c =>
            {
                if (key is not null) c.NoteKeyName(key);
                ScanTally.Current!.AddRows(rows);
                for (var i = 0; i < statements; i++) ScanTally.Current.CountStatement();
                c.Response.StatusCode = status;
                return Task.CompletedTask;
            });
        }

        await Make("runner-a", 200, 2, 10);
        await Make("runner-a", 404, 1, 5);
        await Make("runner-b", 500, 3, 0);
        await Make(null, 200, 4, 1);
        await Make(null, 200, 0, 0);

        var keys = table.KeySnapshot().ToDictionary(k => k.Key);
        Assert.Equal(3, keys.Count);
        Assert.Equal((2, 3, 15, 1, 0), (keys["runner-a"].Count, keys["runner-a"].Statements, keys["runner-a"].Rows, keys["runner-a"].Errors4xx, keys["runner-a"].Errors5xx));
        Assert.Equal((1, 3, 0, 0, 1), (keys["runner-b"].Count, keys["runner-b"].Statements, keys["runner-b"].Rows, keys["runner-b"].Errors4xx, keys["runner-b"].Errors5xx));
        Assert.Equal((2, 4, 1), (keys[RequestTable.NoKey].Count, keys[RequestTable.NoKey].Statements, keys[RequestTable.NoKey].Rows));
    }

    [Fact]
    public void KeysAnswerLargestTotalFirst_AndTopLimitsThem()
    {
        var table = RequestTableTests.NewTable();
        table.Record("GET", "r", Ms(1), 200, 0, 0, 0, 0, key: "small");
        table.Record("GET", "r", Ms(900), 200, 0, 0, 0, 0, key: "large");
        table.Record("GET", "r", Ms(40), 200, 0, 0, 0, 0, key: "middle");

        Assert.Equal(["large", "middle", "small"], table.KeySnapshot().Select(k => k.Key));
        Assert.Equal(["large", "middle"], table.KeySnapshot(2).Select(k => k.Key));
    }

    [Fact]
    public void PastTheCap_RequestsCountUnderOther_ButNoKeyIsStillLetIn()
    {
        var table = new RequestTable(TimeProvider.System, 512, maxKeys: 3);

        for (var i = 0; i < 10; i++) table.Record("GET", "r", 0, 200, 0, 0, 0, 0, key: $"key-{i}");
        table.Record("GET", "r", 0, 200, 0, 0, 0, 0, key: "key-0");
        table.Record("GET", "r", 0, 200, 0, 0, 0, 0);

        var keys = table.KeySnapshot().ToDictionary(k => k.Key);
        Assert.Equal(5, keys.Count);
        Assert.Equal(7, keys[RequestTable.OtherKey].Count);
        Assert.Equal(2, keys["key-0"].Count);
        Assert.Equal(1, keys[RequestTable.NoKey].Count);
    }

    [Fact]
    public void TheCapIs256Names()
    {
        Assert.Equal(256, RequestTable.MaxKeys);

        var table = RequestTableTests.NewTable();
        for (var i = 0; i < 300; i++) table.Record("GET", "r", 0, 200, 0, 0, 0, 0, key: $"key-{i}");

        Assert.Equal(257, table.KeyCount);
        Assert.Equal(44, table.KeySnapshot().Single(k => k.Key == RequestTable.OtherKey).Count);
    }

    [Fact]
    public async Task TheSlowLine_NamesTheKey_OrNoKey()
    {
        var logs = new CapturedLogs();
        var table = RequestTableTests.NewTable();

        await RequestTableTests.Run(table, logs, RequestTableTests.Request("/api/issues/HA-1"), async c =>
        {
            c.NoteKeyName("runner-a");
            await Task.Delay(60);
        }, slowMs: 20);
        await RequestTableTests.Run(table, logs, RequestTableTests.Request("/api/issues/HA-1"), _ => Task.Delay(60), slowMs: 20);

        var lines = SlowLines(logs);
        Assert.Equal(2, lines.Count);
        Assert.EndsWith(", key runner-a", lines[0].TrimEnd());
        Assert.EndsWith(", key no key", lines[1].TrimEnd());
    }

    [Fact]
    public async Task TheLongRequestLine_NamesTheKey_EvenThoughTheWallFoundItAfterTheEntryWasMade()
    {
        var time = new FakeTimeProvider();
        var inFlight = new RequestsInFlight(time);
        var logs = new CapturedLogs();
        var check = new LongRequestCheck(
            inFlight, Options.Create(new HatchOptions { LongRequestMs = 100 }),
            logs.CreateLogger("test").AsLogger<LongRequestCheck>());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = RequestTableTests.Run(RequestTableTests.NewTable(), logs, RequestTableTests.Request("/api/issues/HA-1"), async c =>
        {
            c.NoteKeyName("runner-a");
            inside.SetResult();
            await release.Task;
        }, inFlight: inFlight);
        await inside.Task.WaitAsync(TimeSpan.FromSeconds(10));

        time.Advance(TimeSpan.FromMilliseconds(150));
        check.Tick();

        var line = Assert.Single(logs.AtLevel(LogLevel.Warning).Where(l => l.StartsWith("Request still running", StringComparison.Ordinal)));
        Assert.EndsWith(", key runner-a", line.TrimEnd());

        release.SetResult();
        await run;
    }

    [Fact]
    public void TheHeapLine_NamesEachRequestsKey()
    {
        var time = new FakeTimeProvider();
        var inFlight = new RequestsInFlight(time);
        var named = new RequestKeyName { Name = "runner-a" };
        inFlight.Add("GET", "api/work/next", null, TimeSpan.Zero, named);
        inFlight.Add("GET", "api/board", null, TimeSpan.Zero);
        var logs = new CapturedLogs();
        var check = new HeapPressureCheck(
            inFlight, new Heap(), Options.Create(new HatchOptions { HeapWarnPercent = 80 }),
            logs.CreateLogger("test").AsLogger<HeapPressureCheck>());

        check.Check();

        var line = Assert.Single(logs.AtLevel(LogLevel.Warning).Where(l => l.StartsWith("Heap at", StringComparison.Ordinal)));
        Assert.Contains("GET api/work/next 0 ms 0 rows 0 statements key runner-a", line);
        Assert.Contains("GET api/board 0 ms 0 rows 0 statements key no key", line);
    }

    private sealed class Heap : IHeapReading
    {
        public HeapReading Read() => new(900, 1000);
    }

    [Fact]
    public void TheKeyIsRead_WhenTheLineIsWritten_NotWhenTheEntryIsMade()
    {
        var inFlight = new RequestsInFlight(TimeProvider.System);
        var holder = new RequestKeyName();
        var entry = inFlight.Add("GET", "r", null, TimeSpan.Zero, holder);

        Assert.Equal(RequestTable.NoKey, entry.Key);
        holder.Name = "runner-a";
        Assert.Equal("runner-a", entry.Key);
    }

    [Fact]
    public void ThePressureLine_ListsTheTenBusiestKeys_AndSumsTheRest()
    {
        var time = new FakeTimeProvider();
        var table = new RequestTable(time);
        var logger = new Logger();
        var check = new PressureLogCheck(
            table, new RequestsInFlight(time), new Heap(), new ProcessPressureNone(),
            Options.Create(new HatchOptions { PressureLogSeconds = 60 }), time, logger);

        // Twelve keys, key-1 the busiest with 12 requests, key-12 the least with 1; plus two with none.
        for (var k = 1; k <= 12; k++)
            for (var i = 0; i < 13 - k; i++) table.Record("GET", "r", 0, 200, 0, 0, 0, 0, key: $"key-{k}");
        for (var i = 0; i < 3; i++) table.Record("GET", "r", 0, 200, 0, 0, 0, 0);

        time.Advance(TimeSpan.FromSeconds(60));
        check.Tick();

        var keys = (string)logger.Values["Keys"]!;
        Assert.StartsWith("key-1=12; key-2=11;", keys);
        Assert.Contains("key-10=3", keys);
        Assert.DoesNotContain("key-11=", keys);
        // key-11 and key-12 and the no-key three are the "more": 2 + 1 + 3 = 6 over three names.
        Assert.EndsWith("; and 3 more=6", keys);

        // A second line counts only what came since the first.
        table.Record("GET", "r", 0, 200, 0, 0, 0, 0, key: "key-5");
        time.Advance(TimeSpan.FromSeconds(60));
        check.Tick();
        Assert.Equal("key-5=1", logger.Values["Keys"]);

        time.Advance(TimeSpan.FromSeconds(60));
        check.Tick();
        Assert.Equal("none", logger.Values["Keys"]);
    }

    private sealed class Logger : ILogger<PressureLogCheck>
    {
        public Dictionary<string, object?> Values { get; private set; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Values = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(p => p.Key, p => p.Value) ?? [];
    }

    private sealed class ProcessPressureNone : IProcessPressure
    {
        public PressureReading Read() => new(
            new ProcessFigures(DateTimeOffset.UnixEpoch, 0, 1),
            new ControlGroupLimits(null, null, null, null, null, null),
            new GcFigures(0, 0, 0, 0, false),
            new ThreadPoolFigures(1, 0),
            null,
            null,
            0);
    }

    // ---- The caller identity: the name is left on the request, and no statement is added ----

    private static (CallerIdentity Identity, StubAuthService Auth, DefaultHttpContext Context) Identity(bool wallOn = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer hatch_ak_secret";
        var auth = new StubAuthService();
        var identity = new CallerIdentity(
            new HttpContextAccessor { HttpContext = context }, auth,
            Options.Create(new AuthOptions { Enabled = wallOn, CookieName = "hatch_grant" }), new NoSettings());
        return (identity, auth, context);
    }

    private sealed class NoSettings : ISiteSettingsService
    {
        public Task<SiteSettingsSnapshot> GetAsync(CancellationToken ct) => throw new NotSupportedException("a key's name must cost no settings read");

        public void Invalidate()
        {
        }
    }

    [Fact]
    public async Task WithTheWallOff_AKeyTheIdentityResolves_LeavesItsNameOnTheRequest_AndNotTheVerdict()
    {
        var (identity, auth, context) = Identity();
        auth.Key = NewKey("runner-a");

        Assert.NotNull(await identity.ApiKeyAsync(default));
        Assert.NotNull(await identity.ApiKeyAsync(default));

        Assert.Equal("runner-a", context.KeyNameHolder().Name);
        // Not SetApiKey: other code reads that as the wall's verdict.
        Assert.Null(context.GetApiKey());
        // Asked twice, verified once, as before.
        Assert.Single(auth.KeysVerified);
    }

    [Fact]
    public async Task WithNoKeyResolved_NothingIsLeftOnTheRequest_AndNothingIsVerifiedForTheTable()
    {
        var (identity, auth, context) = Identity();

        Assert.Null(await identity.ApiKeyAsync(default));

        Assert.Null(context.KeyNameHolder().Name);

        // The table only reads what is there: a request nothing asked about a key for verifies nothing.
        var (_, quiet, _) = Identity();
        Assert.Empty(quiet.KeysVerified);
    }

    [Fact]
    public async Task AKeyTheWallAlreadyHeld_IsNotVerifiedAgain_AndItsNameIsLeftToo()
    {
        var (identity, auth, context) = Identity(wallOn: true);
        context.SetApiKey(NewKey("runner-b"));
        context.NoteKeyName("runner-b");

        await identity.ApiKeyAsync(default);

        Assert.Empty(auth.KeysVerified);
        Assert.Equal("runner-b", context.KeyNameHolder().Name);
    }

    [Fact]
    public async Task TheNameLeftByTheIdentity_IsWhatTheTableCounts()
    {
        var table = RequestTableTests.NewTable();
        var logs = new CapturedLogs();
        var (identity, auth, context) = Identity();
        auth.Key = NewKey("runner-a");

        var request = RequestTableTests.Request("/api/work/next", "api/work/next");
        request.Request.Headers.Authorization = "Bearer hatch_ak_secret";
        var accessor = new HttpContextAccessor { HttpContext = request };
        var polling = new CallerIdentity(accessor, auth, Options.Create(new AuthOptions { Enabled = false }), new NoSettings());

        await RequestTableTests.Run(table, logs, request, async _ => await polling.ApiKeyAsync(default));

        var row = Assert.Single(table.KeySnapshot());
        Assert.Equal("runner-a", row.Key);
        Assert.Equal(1, row.Count);
        Assert.Single(auth.KeysVerified);
    }
}
