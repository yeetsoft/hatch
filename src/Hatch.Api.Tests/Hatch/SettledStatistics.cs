using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Settles a scratch database's statistics so a seeded read or plan costs the
/// same on every run, shared by every test that seeds a database and then
/// measures one.
/// </summary>
internal static class SettledStatistics
{
    /// <summary>How long the seed waits for the visibility map to be set before it gives up.</summary>
    private static readonly TimeSpan VisibilityPatience = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Deletes any statistics the hatch schema's tables held before this seed,
    /// then runs <c>VACUUM (ANALYZE)</c> until every page of every table in the
    /// schema is marked all-visible, so a read or a plan taken straight after
    /// costs the same on every run. Opens <paramref name="db"/>'s connection
    /// first, if it is not open already.
    /// </summary>
    public static async Task SettleAsync(HatchContext db)
    {
        await db.Database.OpenConnectionAsync();

        // The database is emptied with a TRUNCATE, which keeps the column
        // statistics, and ANALYZE writes none over them for a table left empty.
        // So a table this seed fills nothing into would be planned on whatever
        // an earlier test put in it, and a read's cost would follow the order
        // the tests ran in.
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM pg_statistic WHERE starelid IN (SELECT c.oid FROM pg_class c " +
            $"JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = '{HatchContext.Schema}')");

        // Statistics for the planner, and the visibility map for index-only
        // scans, both settled now. Left to autovacuum, the second is set
        // whenever it gets round to it, and an index-only scan counts fewer
        // rows once it has - so the numbers would move between runs.
        await SettleVisibilityAsync(db);
    }

    /// <summary>
    /// Runs <c>VACUUM (ANALYZE)</c> until every page of every table in the hatch schema is marked
    /// all-visible, and fails if that never happens.
    ///
    /// <para><c>VACUUM</c> marks a page all-visible only when no transaction in the database can still
    /// see an older version of its rows. Anything else open in the same database while the seed commits
    /// and vacuums - a host a neighbouring test left running, a pooled connection mid-transaction -
    /// holds that back, and the pages it covers stay unmarked. An index-only scan fetches the heap row
    /// for each unmarked page it touches and Postgres counts that read, so a measured call came out a
    /// few hundred rows dearer on the runs where something was open and not on the runs where nothing
    /// was (HA-2976: <c>GET /api/board/health?project</c> read 5887 rows of <c>Issues</c> against the
    /// table's 5714). Retrying until the map is complete waits the holder out, so the counts are the
    /// same on every run; one that never lets go is a failure here, naming the table, and not a
    /// puzzling difference in a read's cost.</para>
    /// </summary>
    private static async Task SettleVisibilityAsync(HatchContext db)
    {
        var connection = db.Database.GetDbConnection();
        var deadline = DateTime.UtcNow + VisibilityPatience;

        while (true)
        {
            await db.Database.ExecuteSqlRawAsync("VACUUM (ANALYZE)");

            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT c.relname || ' (' || c.relallvisible || ' of ' || c.relpages || ' pages)' " +
                "FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
                $"WHERE c.relkind = 'r' AND n.nspname = '{HatchContext.Schema}' AND c.relallvisible < c.relpages " +
                "ORDER BY c.relname";

            var unmarked = new List<string>();
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync()) unmarked.Add(reader.GetString(0));

            if (unmarked.Count == 0) return;

            if (DateTime.UtcNow > deadline)
                throw new InvalidOperationException(
                    $"VACUUM left pages unmarked in {string.Join(", ", unmarked)} for {VisibilityPatience.TotalSeconds:0} s: " +
                    "something else in this database holds a transaction open, so the reads would not be counted the same on every run.");

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }
    }
}
