using System.Data.Common;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The time a request spends in the database (HA-3792), against a real
/// Postgres: a statement that sleeps for 200 ms reads as at least that in
/// <c>dbMs</c>, and never as more than the request took. Lower bounds only,
/// since a scheduler may always be late.
/// </summary>
public class RequestTableTimingTests
{
    private const string Pattern = "api/slow";

    [SkippableFact(Timeout = 120_000)]
    public async Task AStatementThatSleeps_IsCountedInTheDatabaseTime_ByTheReaderPathAndTheNonQueryPath()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the time comes from a real Postgres. Run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(
            new ReadCounter().Options(connectionString, StatementCounter.Instance, ConnectionTimer.Instance));

        var table = RequestTableTests.NewTable();

        // The reader path: the rows come back after the sleep.
        await RequestTableTests.Run(table, new CapturedLogs(), RequestTableTests.Request("/api/slow", Pattern, "GET"), async _ =>
        {
            var rows = await db.Database.SqlQueryRaw<int>("select 1 as \"Value\" from pg_sleep(0.2)").ToListAsync();
            Assert.Single(rows);
        });

        var reader = Assert.Single(table.Snapshot());
        Assert.True(reader.DbMs >= 200, $"dbMs was {reader.DbMs}");
        Assert.True(reader.TotalMs >= reader.DbMs, $"totalMs {reader.TotalMs} was under dbMs {reader.DbMs}");
        Assert.Equal(1, reader.Statements);

        // The non-query path.
        var other = RequestTableTests.NewTable();
        await RequestTableTests.Run(other, new CapturedLogs(), RequestTableTests.Request("/api/slow", Pattern, "POST"), async _ =>
            await db.Database.ExecuteSqlRawAsync("select pg_sleep(0.2)"));

        var nonQuery = Assert.Single(other.Snapshot());
        Assert.True(nonQuery.DbMs >= 200, $"dbMs was {nonQuery.DbMs}");
        Assert.True(nonQuery.TotalMs >= nonQuery.DbMs, $"totalMs {nonQuery.TotalMs} was under dbMs {nonQuery.DbMs}");
    }

    // ---- Rows read (HA-3892), against the driver ----

    /// <summary>Remembers the <c>ReadCount</c> of each reader as it is disposed, which the tally is held against.</summary>
    private sealed class ReadCountSeen : DbCommandInterceptor
    {
        public List<int> Counts { get; } = [];

        public override InterceptionResult DataReaderDisposing(
            DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            lock (Counts) Counts.Add(eventData.ReadCount);
            return result;
        }
    }

    private static async Task<(HatchContext Db, ReadCountSeen Seen)> ContextAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the rows come from a real Postgres. Run `make test-api-db`.");

        var seen = new ReadCountSeen();
        var connectionString = await HatchDatabase.PrepareAsync();
        var db = new HatchContext(
            new ReadCounter().Options(connectionString, StatementCounter.Instance, seen));
        return (db, seen);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ARequestThatReadsFiveRows_CountsFive_OnItsRowAndInItsLine()
    {
        var (db, seen) = await ContextAsync();
        await using var _ = db;
        var table = RequestTableTests.NewTable();
        var logs = new CapturedLogs();

        await RequestTableTests.Run(table, logs, RequestTableTests.Request("/api/slow", Pattern, "GET"), async _ =>
        {
            var rows = await db.Database.SqlQueryRaw<int>("select g as \"Value\" from generate_series(1, 5) g").ToListAsync();
            Assert.Equal(5, rows.Count);
            await Task.Delay(40);
        }, slowMs: 20);

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(5, row.Rows);

        // The driver's own count: five rows, and the call that found there were no more.
        Assert.Equal(6, Assert.Single(seen.Counts));
        Assert.Equal(seen.Counts[0] - 1, row.Rows);
        Assert.Contains(" statements, 5 rows, ", Assert.Single(logs.AtLevel(Microsoft.Extensions.Logging.LogLevel.Information), l => l.StartsWith("Slow request")));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AReadThatStopsEarly_CountsTheRowsItActuallyRead()
    {
        var (db, seen) = await ContextAsync();
        await using var _ = db;
        var table = RequestTableTests.NewTable();

        await RequestTableTests.Run(table, new CapturedLogs(), RequestTableTests.Request("/api/slow", Pattern, "GET"), async _ =>
        {
            var first = await db.Database.SqlQueryRaw<int>("select g as \"Value\" from generate_series(1, 50) g")
                .AsAsyncEnumerable().Take(3).ToListAsync();
            Assert.Equal(3, first.Count);
        });

        Assert.Equal(3, Assert.Single(table.Snapshot()).Rows);
        Assert.Equal(3, Assert.Single(seen.Counts));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AReaderThatThrowsPartWay_LeavesTheEarlierRowsCounted()
    {
        var (db, _) = await ContextAsync();
        await using var _ = db;
        var table = RequestTableTests.NewTable();

        // The fourth row cannot be read as an int, so three rows are read, and the request dies.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            RequestTableTests.Run(table, new CapturedLogs(), RequestTableTests.Request("/api/slow", Pattern, "GET"), async _ =>
                await db.Database.SqlQueryRaw<int>(
                    "select case when g = 4 then 'x'::text else g::text end::int as \"Value\" from generate_series(1, 6) g").ToListAsync()));

        var row = Assert.Single(table.Snapshot());
        Assert.Equal(1, row.Errors5xx);
        Assert.Equal(3, row.Rows);
    }
}
