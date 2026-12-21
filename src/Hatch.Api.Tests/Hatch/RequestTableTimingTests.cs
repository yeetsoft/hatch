using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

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
}
