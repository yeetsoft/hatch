using Hatch.Api.Ef;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The migrate step's part for Quartz's tables (<see cref="QuartzColumns"/>).
/// A fresh database here is one made from <c>containers/hatch-db/pginit.sql</c>;
/// an older one is that with the columns dropped again, so no second copy of the
/// earlier script is kept.
/// </summary>
public class QuartzColumnsTests
{
    private const string MakeOld = """
        ALTER TABLE qrtz_triggers
            DROP COLUMN misfire_orig_fire_time, DROP COLUMN execution_group,
            DROP COLUMN preferred_node, DROP COLUMN preferred_node_auto;
        ALTER TABLE qrtz_fired_triggers DROP COLUMN execution_group;
        """;

    private static readonly TimeSpan ShortDelay = TimeSpan.FromMilliseconds(50);

    [SkippableFact]
    public async Task AFreshDatabase_HasTheColumns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithDatabasesAsync(async (quartz, _) =>
        {
            var columns = await ColumnsAsync(quartz);

            Assert.Contains("qrtz_triggers.misfire_orig_fire_time bigint null=YES default=", columns);
            Assert.Contains("qrtz_triggers.execution_group text null=YES default=", columns);
            Assert.Contains("qrtz_triggers.preferred_node text null=YES default=", columns);
            Assert.Contains("qrtz_triggers.preferred_node_auto boolean null=NO default=false", columns);
            Assert.Contains("qrtz_fired_triggers.execution_group text null=YES default=", columns);
        });
    }

    [SkippableFact]
    public async Task AnOlderDatabase_GetsTheColumnsAFreshOneHas_AndSaysNothingTheNextTime()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithDatabasesAsync(async (quartz, _) =>
        {
            var fresh = await ColumnsAsync(quartz);
            await ExecuteAsync(quartz, MakeOld);
            Assert.Equal(fresh.Length - 5, (await ColumnsAsync(quartz)).Length);
            var logger = new CapturingLogger();

            await QuartzColumns.AddAsync(quartz, logger);

            Assert.Equal(fresh, await ColumnsAsync(quartz));
            Assert.Equal([(LogLevel.Information, "Quartz columns added.")], logger.Lines);

            var again = new CapturingLogger();
            await QuartzColumns.AddAsync(quartz, again);

            Assert.Equal(fresh, await ColumnsAsync(quartz));
            Assert.Empty(again.Lines);
        });
    }

    /// <summary>With nothing missing no <c>ALTER</c> is run, so a lock somebody else holds is not waited for.</summary>
    [SkippableFact]
    public async Task ACompleteDatabase_IsNotAltered_WhateverHoldsItsTables()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithDatabasesAsync(async (quartz, _) =>
        {
            var logger = new CapturingLogger();

            await WithLockAsync(quartz, "ACCESS EXCLUSIVE", () => QuartzColumns.AddAsync(quartz, logger, attempts: 1));

            Assert.Empty(logger.Lines);
        });
    }

    [SkippableFact]
    public async Task ATableThatStaysLocked_IsOneWarningThatNamesTheScript()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithDatabasesAsync(async (quartz, _) =>
        {
            await ExecuteAsync(quartz, MakeOld);
            var old = await ColumnsAsync(quartz);
            var logger = new CapturingLogger();

            // What a copy still serving holds while it reads the table.
            await WithLockAsync(quartz, "ACCESS SHARE",
                () => QuartzColumns.AddAsync(quartz, logger, attempts: 2, delay: ShortDelay));

            var (level, message) = Assert.Single(logger.Lines);
            Assert.Equal(LogLevel.Warning, level);
            Assert.Contains("lock timeout", message);
            Assert.Contains(QuartzColumns.ScriptPath, message);
            Assert.Equal(old, await ColumnsAsync(quartz));
        });
    }

    [SkippableFact]
    public async Task NoConnectionString_AndNoTables_AreNoWarning()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await WithDatabasesAsync(async (_, empty) =>
        {
            foreach (var connectionString in new[] { null, "  ", empty })
            {
                var logger = new CapturingLogger();

                await QuartzColumns.AddAsync(connectionString, logger);

                var (level, _) = Assert.Single(logger.Lines);
                Assert.Equal(LogLevel.Information, level);
            }

            Assert.Empty(await ColumnsAsync(empty));
        });
    }

    [Fact]
    public async Task AServerThatCannotBeReached_IsOneWarning_WithoutThePassword()
    {
        var logger = new CapturingLogger();

        await QuartzColumns.AddAsync(
            "Host=127.0.0.1;Port=1;Database=quartz;Username=nobody;Password=not-to-be-logged;Timeout=2", logger);

        var (level, message) = Assert.Single(logger.Lines);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(QuartzColumns.ScriptPath, message);
        Assert.DoesNotContain("not-to-be-logged", message);
    }

    /// <summary>A Quartz database made from <c>pginit.sql</c>, and an empty one beside it.</summary>
    private static async Task WithDatabasesAsync(Func<string, string, Task> body)
    {
        var (empty, quartz) = await MinimalDatabases.CreateAsync();
        try
        {
            await body(quartz, empty);
        }
        finally
        {
            await MinimalDatabases.DropAsync(empty, quartz);
        }
    }

    /// <summary>Runs <paramref name="body"/> while another transaction holds <paramref name="mode"/> on <c>qrtz_triggers</c>.</summary>
    private static async Task WithLockAsync(string quartz, string mode, Func<Task> body)
    {
        await using var connection = new NpgsqlConnection(quartz);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand($"LOCK TABLE qrtz_triggers IN {mode} MODE", connection, transaction))
            await command.ExecuteNonQueryAsync();

        await body().WaitAsync(TimeSpan.FromSeconds(30));
    }

    /// <summary>Every column of the two tables the step alters, by name, so their order does not matter.</summary>
    private static async Task<string[]> ColumnsAsync(string database)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT format('%s.%s %s null=%s default=%s', table_name, column_name, data_type, is_nullable, column_default)
            FROM information_schema.columns
            WHERE table_name IN ('qrtz_triggers', 'qrtz_fired_triggers')
            ORDER BY table_name, column_name
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var columns = new List<string>();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));

        return [.. columns];
    }

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }
}
