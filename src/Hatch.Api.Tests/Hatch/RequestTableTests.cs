using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The table of routes and the slow-request line (HA-3215). The middleware
/// cases need no database: a tally is begun by the real tally middleware, as
/// in <see cref="ScanTallyTests"/>, and the endpoint is set by hand.
/// </summary>
public class RequestTableTests
{
    private const string IssuePattern = "api/issues/{key}";

    internal static RequestTable NewTable() => new(TimeProvider.System);

    internal static DefaultHttpContext Request(
        string path, string pattern = IssuePattern, string method = "GET", params object[] metadata)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.SetEndpoint(new RouteEndpoint(
            _ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), 0, new EndpointMetadataCollection(metadata), pattern));
        return context;
    }

    /// <summary>The tally middleware outside, as in the pipeline, so the delegate has a tally to count against.</summary>
    internal static Task Run(
        RequestTable table, CapturedLogs logs, DefaultHttpContext context, RequestDelegate inner, int slowMs = 1000,
        RequestsInFlight? inFlight = null)
    {
        var middleware = new RequestTableMiddleware(
            inner, table, inFlight ?? new RequestsInFlight(TimeProvider.System), Options.Create(new HatchOptions { SlowRequestMs = slowMs }),
            logs.CreateLogger("test").AsLogger<RequestTableMiddleware>());
        var tally = new ScanTallyMiddleware(middleware.InvokeAsync, logs.CreateLogger("test").AsLogger<ScanTallyMiddleware>());
        return tally.InvokeAsync(context);
    }

    private static List<string> SlowLines(CapturedLogs logs) =>
        [.. logs.AtLevel(LogLevel.Information).Where(l => l.StartsWith("Slow request", StringComparison.Ordinal))];

    [Fact]
    public async Task OneRequest_GivesItsRouteOneRow_WithTheStatementsTheTallyHolds()
    {
        var table = NewTable();

        await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), _ =>
        {
            ScanTally.Current!.CountStatement();
            ScanTally.Current!.CountStatement();
            ScanTally.Current!.CountStatement();
            return Task.CompletedTask;
        });

        var row = Assert.Single(table.Snapshot());
        Assert.Equal("GET", row.Method);
        Assert.Equal(IssuePattern, row.Route);
        Assert.Equal(1, row.Count);
        Assert.Equal(3, row.Statements);
        Assert.Equal(0, row.Errors5xx);
    }

    [Fact]
    public async Task TwoIssueKeysOnOneRoute_GiveOneRow_AndNoPathIsKept()
    {
        var table = NewTable();

        await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), _ => Task.CompletedTask);
        await Run(table, new CapturedLogs(), Request("/api/issues/HA-2"), _ => Task.CompletedTask);

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(2, row.Count);
        Assert.DoesNotContain("HA-", JsonSerializer.Serialize(table.Snapshot()));
    }

    [Fact]
    public async Task ARequestWithNoRoute_IsCountedUnderOneRow_OrAsAStaticFile()
    {
        var table = NewTable();

        var missing = new DefaultHttpContext();
        missing.Request.Path = "/nothing/here/HA-9";
        missing.Response.StatusCode = 404;
        var file = new DefaultHttpContext();
        file.Request.Path = "/assets/app.js";
        var another = new DefaultHttpContext();
        another.Request.Path = "/nothing/else";
        another.Response.StatusCode = 404;

        foreach (var context in new[] { missing, file, another })
            await Run(table, new CapturedLogs(), context, _ => Task.CompletedTask);

        var rows = table.Snapshot().ToDictionary(r => r.Route);
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows[RequestTable.Unrouted].Count);
        Assert.Equal(1, rows[RequestTable.StaticFile].Count);
    }

    [Fact]
    public async Task AnUnusualMethod_CountsUnderOther()
    {
        var table = NewTable();

        await Run(table, new CapturedLogs(), Request("/api/issues/HA-1", method: "BREW"), _ => Task.CompletedTask);

        Assert.Equal(RequestTable.OtherMethod, Assert.Single(table.Snapshot()).Method);
    }

    [Fact]
    public async Task AnExceptionCountsAs500_AndIsRethrown()
    {
        var table = NewTable();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), _ => throw new InvalidOperationException("boom")));

        Assert.Equal(1, Assert.Single(table.Snapshot()).Errors5xx);
    }

    [Fact]
    public async Task A5xxAnswer_IsCounted()
    {
        var table = NewTable();
        var context = Request("/api/issues/HA-1");

        await Run(table, new CapturedLogs(), context, c =>
        {
            c.Response.StatusCode = 503;
            return Task.CompletedTask;
        });

        Assert.Equal(1, Assert.Single(table.Snapshot()).Errors5xx);
    }

    [Fact]
    public async Task RowsRead_ShowInTheSlowLine_AndAddToTheRow()
    {
        var logs = new CapturedLogs();
        var table = NewTable();

        for (var i = 0; i < 2; i++)
            await Run(table, logs, Request("/api/issues/HA-1"), async _ =>
            {
                ScanTally.Current!.AddRows(5);
                await Task.Delay(40);
            }, slowMs: 20);

        Assert.Equal(10, Assert.Single(table.Snapshot()).Rows);
        Assert.All(SlowLines(logs), l => Assert.Contains(" statements, 5 rows, ", l));
        Assert.Equal(2, SlowLines(logs).Count);
    }

    [Fact]
    public async Task ARequestThatThrowsPartWay_KeepsTheRowsItReadBeforeItStopped()
    {
        var table = NewTable();
        var logs = new CapturedLogs();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Run(table, logs, Request("/api/issues/HA-1"), async _ =>
            {
                ScanTally.Current!.AddRows(7);
                await Task.Delay(40);
                throw new InvalidOperationException("boom");
            }, slowMs: 20));

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(7, row.Rows);
        Assert.Contains(": 500, ", Assert.Single(SlowLines(logs)));
        Assert.Contains(" statements, 7 rows, ", Assert.Single(SlowLines(logs)));
    }

    [Fact]
    public async Task ACancelledRequest_KeepsTheRowsItReadBeforeItStopped()
    {
        var table = NewTable();
        var context = Request("/api/issues/HA-1");
        using var gone = new CancellationTokenSource();
        context.RequestAborted = gone.Token;

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Run(table, new CapturedLogs(), context, _ =>
            {
                ScanTally.Current!.AddRows(3);
                gone.Cancel();
                throw new OperationCanceledException(gone.Token);
            }));

        Assert.Equal(3, Assert.Single(table.Snapshot()).Rows);
    }

    [Fact]
    public async Task A409_IsA4xx_AndNotA5xx()
    {
        var table = NewTable();

        await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), c =>
        {
            c.Response.StatusCode = 409;
            return Task.CompletedTask;
        });

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(1, row.Errors4xx);
        Assert.Equal(0, row.Errors5xx);
    }

    [Fact]
    public async Task A500_IsA5xx_AndNotA4xx()
    {
        var table = NewTable();

        await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), c =>
        {
            c.Response.StatusCode = 500;
            return Task.CompletedTask;
        });

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(0, row.Errors4xx);
        Assert.Equal(1, row.Errors5xx);
    }

    [Fact]
    public async Task TheEdgesOfThe4xxRange_Are400In_AndBelow400Out()
    {
        var table = NewTable();

        foreach (var status in new[] { 399, 400, 499, 500 })
            await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), c =>
            {
                c.Response.StatusCode = status;
                return Task.CompletedTask;
            });

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(4, row.Count);
        Assert.Equal(2, row.Errors4xx);
        Assert.Equal(1, row.Errors5xx);
    }

    [Fact]
    public async Task AClientThatWentAway_IsCountedAsNeither()
    {
        var table = NewTable();
        var context = Request("/api/issues/HA-1");
        using var gone = new CancellationTokenSource();
        context.RequestAborted = gone.Token;

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Run(table, new CapturedLogs(), context, _ =>
            {
                gone.Cancel();
                throw new OperationCanceledException(gone.Token);
            }));

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(0, row.Errors4xx);
        Assert.Equal(0, row.Errors5xx);
    }

    [Fact]
    public async Task BytesSent_AreCounted_ByStreamAndByWriter()
    {
        var table = NewTable();
        var context = Request("/api/issues/HA-1");
        context.Response.Body = new MemoryStream();

        await Run(table, new CapturedLogs(), context, async c =>
        {
            await c.Response.Body.WriteAsync(new byte[10]);
            c.Response.Body.Write(new byte[5], 0, 5);
            await c.Response.WriteAsync("abc");
            var writer = c.Response.BodyWriter;
            writer.GetSpan(4)[..4].Fill(1);
            writer.Advance(4);
            await writer.FlushAsync();
        });

        Assert.Equal(10 + 5 + 3 + 4, Assert.Single(table.Snapshot()).Bytes);
    }

    [Fact]
    public async Task JsonSerializedThroughTheWriter_IsAnsweredAndCounted()
    {
        var table = NewTable();
        var context = Request("/api/issues/HA-1");
        var body = new MemoryStream();
        context.Response.Body = body;

        // The way MVC's JSON formatter writes: it refuses a writer that hides its unflushed bytes.
        await Run(table, new CapturedLogs(), context, async c =>
        {
            Assert.True(c.Response.BodyWriter.CanGetUnflushedBytes);
            await JsonSerializer.SerializeAsync(c.Response.BodyWriter, new { key = "value" });
            await c.Response.BodyWriter.FlushAsync();
        });

        Assert.Equal("{\"key\":\"value\"}", System.Text.Encoding.UTF8.GetString(body.ToArray()));
        Assert.Equal(body.Length, Assert.Single(table.Snapshot()).Bytes);
    }

    [Fact]
    public async Task ASlowRequest_WritesOneInformationLine_AndAFastOneWritesNone()
    {
        var logs = new CapturedLogs();
        var table = NewTable();

        await Run(table, logs, Request("/api/issues/HA-1"), async _ =>
        {
            ScanTally.Current!.CountStatement();
            await Task.Delay(60);
        }, slowMs: 20);

        var line = Assert.Single(SlowLines(logs));
        Assert.Contains($"Slow request {IssuePattern}: 200, ", line);
        Assert.Contains(" ms, 1 statements, 0 rows, 0 bytes", line);
        Assert.DoesNotContain("HA-1", line);

        var quiet = new CapturedLogs();
        await Run(table, quiet, Request("/api/issues/HA-1"), _ => Task.CompletedTask, slowMs: 20);

        Assert.Empty(SlowLines(quiet));
    }

    [Fact]
    public async Task ARequestThatTimedTheDatabaseAndAConnection_GivesItsRowBoth()
    {
        var table = NewTable();
        var ticks = Stopwatch.Frequency / 4; // a quarter of a second

        await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), _ =>
        {
            ScanTally.Current!.AddDb(ticks);
            ScanTally.Current!.AddDb(ticks);
            ScanTally.Current!.AddConnectionWait(ticks);
            return Task.CompletedTask;
        });

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(500, row.DbMs);
        Assert.Equal(250, row.ConnectionWaitMs);
    }

    [Fact]
    public async Task ARequestThatTouchedNoDatabase_ReadsZeroForBoth()
    {
        var table = NewTable();

        await Run(table, new CapturedLogs(), Request("/index.html", pattern: "{*path}"), _ => Task.CompletedTask);

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(0, row.DbMs);
        Assert.Equal(0, row.ConnectionWaitMs);
    }

    [Fact]
    public async Task TwoRequests_AddTheirDatabaseAndConnectionTimeOnOneRow()
    {
        var table = NewTable();

        for (var i = 0; i < 2; i++)
            await Run(table, new CapturedLogs(), Request("/api/issues/HA-1"), _ =>
            {
                ScanTally.Current!.AddDb(Stopwatch.Frequency / 10);
                ScanTally.Current!.AddConnectionWait(Stopwatch.Frequency / 100);
                return Task.CompletedTask;
            });

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(200, row.DbMs);
        Assert.Equal(20, row.ConnectionWaitMs);
    }

    [Fact]
    public async Task ASlowRequestLine_NamesTheDatabaseTimeAndTheConnectionWait()
    {
        var logs = new CapturedLogs();

        await Run(NewTable(), logs, Request("/api/issues/HA-1"), async _ =>
        {
            ScanTally.Current!.AddDb(Stopwatch.Frequency / 5);
            ScanTally.Current!.AddConnectionWait(Stopwatch.Frequency / 20);
            await Task.Delay(60);
        }, slowMs: 20);

        var line = Assert.Single(SlowLines(logs));
        Assert.Contains(", 200 ms in the database, 50 ms waiting for a connection", line);
    }

    [Fact]
    public void AnEventDuration_BecomesStopwatchTicks_WhateverTheClockRate()
    {
        Assert.Equal(Stopwatch.Frequency / 5, StatementCounter.ToStopwatchTicks(TimeSpan.FromMilliseconds(200)));
        Assert.Equal(0, StatementCounter.ToStopwatchTicks(TimeSpan.Zero));
    }

    [Fact]
    public async Task ASlowRequest_WritesNothing_WhenTheSettingIsZero()
    {
        var logs = new CapturedLogs();

        await Run(NewTable(), logs, Request("/api/issues/HA-1"), _ => Task.Delay(60), slowMs: 0);

        Assert.Empty(SlowLines(logs));
    }

    [Fact]
    public void TheSlowBound_FallsBackOnlyWhenNegative()
    {
        Assert.Equal(1000, RequestTable.SlowBound(new HatchOptions()));
        Assert.Equal(0, RequestTable.SlowBound(new HatchOptions { SlowRequestMs = 0 }));
        Assert.Equal(250, RequestTable.SlowBound(new HatchOptions { SlowRequestMs = 250 }));
        Assert.Equal(1000, RequestTable.SlowBound(new HatchOptions { SlowRequestMs = -5 }));
    }

    [Fact]
    public void PastTheCap_RequestsCountUnderOther_AndTheTableStopsGrowing()
    {
        var table = new RequestTable(TimeProvider.System, maxRows: 3);

        for (var i = 0; i < 10; i++) table.Record("GET", $"route/{i}", 0, 200, 0, 0, 0, 0);
        table.Record("GET", "route/0", 0, 200, 0, 0, 0, 0);

        var rows = table.Snapshot().ToDictionary(r => r.Route);
        Assert.Equal(4, rows.Count);
        Assert.Equal(7, rows[RequestTable.OtherRoute].Count);
        Assert.Equal(2, rows["route/0"].Count);
    }

    [Fact]
    public void P95_SitsInTheBucketHoldingThatRank_AndNeverAboveTheMax()
    {
        var table = NewTable();
        var ms = (double ms) => (long)(ms * System.Diagnostics.Stopwatch.Frequency / 1000);

        // Ninety fast requests and ten slow ones: the 95th is a slow one, the median is not.
        for (var i = 0; i < 90; i++) table.Record("GET", "a", ms(3), 200, 0, 0, 0, 0);
        for (var i = 0; i < 10; i++) table.Record("GET", "a", ms(300), 200, 0, 0, 0, 0);

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(5, row.P50Ms);
        Assert.InRange(row.P95Ms, 250.01, 300.01);
        Assert.InRange(row.MaxMs, 299.9, 300.1);

        // Every request at two milliseconds: the bucket's edge is two, and the max keeps it from reading five.
        var steady = NewTable();
        steady.Record("GET", "b", ms(4), 200, 0, 0, 0, 0);
        Assert.Equal(4, Assert.Single(steady.Snapshot()).P50Ms, 1);
    }

    [Fact]
    public void TheRowsAnswerLargestTotalFirst_AndTopLimitsThem()
    {
        var table = NewTable();
        var ms = (double ms) => (long)(ms * System.Diagnostics.Stopwatch.Frequency / 1000);
        table.Record("GET", "small", ms(1), 200, 0, 0, 0, 0);
        table.Record("GET", "large", ms(900), 200, 0, 0, 0, 0);
        table.Record("GET", "middle", ms(40), 200, 0, 0, 0, 0);

        Assert.Equal(["large", "middle", "small"], table.Snapshot().Select(r => r.Route));
        Assert.Equal(["large", "middle"], table.Snapshot(2).Select(r => r.Route));
    }
}

/// <summary>The route over the real host and the real wall (HA-3215): a key reads it, a signed-out browser does not.</summary>
public class RequestTableWallTests
{
    [SkippableFact(Timeout = 120_000)]
    public async Task AKeyReadsTheTable_AndASignedOutBrowserIsRefused()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the wall runs on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);

        using var key = await host.AsKeyAsync(await host.MintKeyAsync("diagnostics-key", host.Some));
        using (var ok = await deadline.BoundAsync("reading as a key", () => key.GetAsync("/api/diagnostics/requests")))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            var body = await ok.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(body);
            Assert.True(json.RootElement.TryGetProperty("startedAt", out _));
            Assert.Equal(Environment.MachineName, json.RootElement.GetProperty("machine").GetString());
            Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("rows").ValueKind);
            Assert.DoesNotContain(host.ConnectionString, body);
            Assert.DoesNotContain("Password", body, StringComparison.OrdinalIgnoreCase);
        }

        // The second read finds the first: the real host counts under the route pattern.
        using (var again = await deadline.BoundAsync("reading again", () => key.GetAsync("/api/diagnostics/requests?top=1")))
        {
            using var json = JsonDocument.Parse(await again.Content.ReadAsStringAsync());
            var rows = json.RootElement.GetProperty("rows");
            Assert.Equal(1, rows.GetArrayLength());
            Assert.Equal("api/diagnostics/requests", rows[0].GetProperty("route").GetString());

            // The wall left the key's name, and only its name: the first read counted under it.
            var keys = json.RootElement.GetProperty("keys");
            var mine = Assert.Single(keys.EnumerateArray(), k => k.GetProperty("key").GetString() == "diagnostics-key");
            Assert.True(mine.GetProperty("count").GetInt64() >= 1);
        }

        using var bad = await deadline.BoundAsync("top of zero", () => key.GetAsync("/api/diagnostics/requests?top=0"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        using var nobody = await host.AsNobodyAsync();
        using var refused = await deadline.BoundAsync("reading signed out", () => nobody.GetAsync("/api/diagnostics/requests"));
        Assert.True(
            refused.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"a signed-out browser got {(int)refused.StatusCode}");
    }
}
