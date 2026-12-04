using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="MinimalDatabases.CreateMigratedAsync"/>: a pair copied from a
/// template migrated once per process is the same as a pair made by
/// <see cref="MinimalDatabases.CreateAsync"/> and then migrated, and is its own
/// pair. Asserted against a real Postgres, so these skip without
/// <c>HATCH_TEST_DATABASE_URL</c>.
/// </summary>
public class MinimalDatabasesTemplateTests
{
    /// <summary>Every history table in the database, all schemas, and the rows they hold between them.</summary>
    private const string MigrationRows = """
        SELECT coalesce(sum((xpath('/row/c/text()',
            query_to_xml(format('SELECT count(*) AS c FROM %I.%I', table_schema, table_name), false, true, '')))[1]::text::int), 0)
        FROM information_schema.tables WHERE table_name = '__EFMigrationsHistory'
        """;

    [SkippableFact]
    public async Task TwoCalls_GiveDifferentPairs()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var first = await MinimalDatabases.CreateMigratedAsync();
        var second = await MinimalDatabases.CreateMigratedAsync();
        try
        {
            Assert.NotEqual(first.Hatch, second.Hatch);
            Assert.NotEqual(first.Quartz, second.Quartz);
        }
        finally
        {
            await MinimalDatabases.DropAsync(first.Hatch, first.Quartz);
            await MinimalDatabases.DropAsync(second.Hatch, second.Quartz);
        }
    }

    [SkippableFact]
    public async Task APair_HoldsEveryMigrationAndTheQuartzTables()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateAsync();
        long expected;
        try
        {
            await MinimalDatabases.MigrateAsync(hatch);
            expected = await ScalarAsync(hatch, MigrationRows);
        }
        finally
        {
            await MinimalDatabases.DropAsync(hatch, quartz);
        }

        Assert.True(expected > 0, "the reference migration left no history rows to compare against.");

        var copy = await MinimalDatabases.CreateMigratedAsync();
        try
        {
            Assert.Equal(expected, await ScalarAsync(copy.Hatch, MigrationRows));
            Assert.Equal(1, await ScalarAsync(copy.Quartz, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'qrtz_triggers'"));
        }
        finally
        {
            await MinimalDatabases.DropAsync(copy.Hatch, copy.Quartz);
        }
    }

    [SkippableFact]
    public async Task AWriteToOnePair_IsAbsentFromTheOther()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var first = await MinimalDatabases.CreateMigratedAsync();
        var second = await MinimalDatabases.CreateMigratedAsync();
        try
        {
            await ScalarAsync(first.Hatch, "CREATE TABLE public.marker (id int)");
            await ScalarAsync(first.Hatch, "INSERT INTO public.marker VALUES (1)");

            Assert.Equal(1, await ScalarAsync(first.Hatch, "SELECT count(*) FROM public.marker"));
            Assert.Equal(0, await ScalarAsync(second.Hatch, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'marker'"));

            // Nor did the write reach the template the next copy is made from.
            var third = await MinimalDatabases.CreateMigratedAsync();
            try
            {
                Assert.Equal(0, await ScalarAsync(third.Hatch, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'marker'"));
            }
            finally
            {
                await MinimalDatabases.DropAsync(third.Hatch, third.Quartz);
            }
        }
        finally
        {
            await MinimalDatabases.DropAsync(first.Hatch, first.Quartz);
            await MinimalDatabases.DropAsync(second.Hatch, second.Quartz);
        }
    }

    [SkippableFact]
    public async Task DropAsync_RemovesBothDatabases()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();
        var names = new[] { new NpgsqlConnectionStringBuilder(hatch).Database!, new NpgsqlConnectionStringBuilder(quartz).Database! };

        Assert.Equal(2, await ExistingAsync(hatch, names));

        await MinimalDatabases.DropAsync(hatch, quartz);

        Assert.Equal(0, await ExistingAsync(hatch, names));
    }

    /// <summary>How many of these databases the server still has, asked of the <c>postgres</c> database.</summary>
    private static async Task<long> ExistingAsync(string beside, string[] names)
    {
        var maintenance = new NpgsqlConnectionStringBuilder(beside) { Database = "postgres", Pooling = false }.ConnectionString;
        await using var db = new NpgsqlConnection(maintenance);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand("SELECT count(*) FROM pg_database WHERE datname = ANY(@names)", db);
        command.Parameters.AddWithValue("names", names);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<long> ScalarAsync(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connection) { Pooling = false }.ConnectionString);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand(sql, db);
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L);
    }
}
