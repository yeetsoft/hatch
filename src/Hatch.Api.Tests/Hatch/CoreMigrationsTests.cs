using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The core context's migration history stays in <c>public</c> whatever the
/// role's search path finds first (<see cref="CoreMigrations"/>). Every case
/// migrates with the <c>hatch</c> module schema first in the path - the path a
/// role named <c>hatch</c> gets by default - and sets it on the connection, so
/// the case does not depend on which role the test database is reached as.
/// </summary>
public class CoreMigrationsTests
{
    internal const string PublicHistory = "public.\"__EFMigrationsHistory\"";
    internal const string ModuleHistory = "hatch.\"__EFMigrationsHistory\"";

    /// <summary>What a row copied rather than applied carries, so a case can tell the two apart.</summary>
    internal const string CopiedVersion = "copied-by-test";

    /// <summary>
    /// The second migrate on such a database used to read the module's history
    /// by the bare name, find no core rows there, apply every core migration
    /// again and record them in the module's table.
    /// </summary>
    [SkippableFact]
    public async Task MigratingAgainWithTheModuleSchemaFirst_RecordsNoCoreRowOutsidePublic()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithMigratedAsync(async (hatch, db) =>
        {
            var core = db.Database.GetMigrations().ToArray();

            await CoreMigrations.MigrateAsync(db, NullLogger.Instance);

            Assert.Equal(core.Length, await CountAsync(hatch, PublicHistory, core));
            Assert.Equal(0, await CountAsync(hatch, ModuleHistory, core));
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        });
    }

    /// <summary>
    /// A database a second migrate already wrote the old way: its older core
    /// rows in both tables, its newest only in the module's. The migrate step
    /// copies those into public before it migrates, so none is applied again.
    /// </summary>
    [SkippableFact]
    public async Task ACoreHistoryInTheModuleSchema_IsCopiedToPublic_AndNotAppliedAgain()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithMigratedAsync(async (hatch, db) =>
        {
            var core = db.Database.GetMigrations().ToArray();
            var newest = Newest(db, 3);
            await LeaveNewestInTheModuleHistoryAsync(hatch, newest);
            Assert.Equal(core.Length - newest.Length, await CountAsync(hatch, PublicHistory, core));

            await CoreMigrations.MigrateAsync(db, NullLogger.Instance);

            Assert.Equal(core.Length, await CountAsync(hatch, PublicHistory, core));
            Assert.Equal(newest.Length, await CountAsync(hatch, PublicHistory, newest, CopiedVersion));
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        });
    }

    /// <summary>The newest <paramref name="count"/> core migrations this build carries.</summary>
    internal static string[] Newest(AppDbContext db, int count) =>
        [.. db.Database.GetMigrations().Order(StringComparer.Ordinal).TakeLast(count)];

    /// <summary>A core context on <paramref name="hatch"/>, pinned as the app pins it, with the module schema first in the search path.</summary>
    internal static AppDbContext ModuleFirst(string hatch) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(hatch) { SearchPath = "hatch,public" }.ConnectionString, CoreMigrations.Pin)
            .Options);

    /// <summary>
    /// Shapes a migrated database the way an unpinned second migrate left a
    /// real one: every core row also in the module's table, and the
    /// <paramref name="newest"/> ones there alone, marked <see cref="CopiedVersion"/>.
    /// </summary>
    internal static async Task LeaveNewestInTheModuleHistoryAsync(string hatch, string[] newest)
    {
        await using var connection = new NpgsqlConnection(hatch);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO {ModuleHistory} ("MigrationId", "ProductVersion")
            SELECT "MigrationId", CASE WHEN "MigrationId" = ANY(@newest) THEN @copied ELSE "ProductVersion" END
            FROM {PublicHistory};
            DELETE FROM {PublicHistory} WHERE "MigrationId" = ANY(@newest);
            """, connection);
        command.Parameters.AddWithValue("newest", newest);
        command.Parameters.AddWithValue("copied", CopiedVersion);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task WithMigratedAsync(Func<string, AppDbContext, Task> body)
    {
        var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();
        try
        {
            await using var db = ModuleFirst(hatch);
            await body(hatch, db);
        }
        finally
        {
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    private static async Task<long> CountAsync(string hatch, string table, string[] ids, string? version = null)
    {
        await using var connection = new NpgsqlConnection(hatch);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {table} WHERE \"MigrationId\" = ANY(@ids) AND (@version::text IS NULL OR \"ProductVersion\" = @version)",
            connection);
        command.Parameters.AddWithValue("ids", ids);
        command.Parameters.Add(new NpgsqlParameter("version", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)version ?? DBNull.Value });
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
