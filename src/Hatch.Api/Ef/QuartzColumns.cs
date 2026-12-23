using Npgsql;

namespace Hatch.Api.Ef;

/// <summary>
/// The migrate step for Quartz's tables. <c>containers/hatch-db/pginit.sql</c>
/// makes them, and only on an empty volume, so a column the Quartz in this build
/// reads reaches an existing database from here.
///
/// <para>It never fails the migration. The scheduler runs without these columns,
/// with the features that need them turned off, so where they cannot be added it
/// says which script adds them and the deploy goes on.</para>
///
/// <para>A copy of the previous build may be using the tables meanwhile. The
/// script sets a short <c>lock_timeout</c>, and each of its statements runs as a
/// command of its own: one batch is one transaction, which would hold the first
/// table's lock while it waited for the second.</para>
/// </summary>
public static class QuartzColumns
{
    /// <summary>Where the script sits in the repository, for the line that asks an operator to run it.</summary>
    public const string ScriptPath = "src/Hatch.Api/Ef/quartz-columns.sql";

    /// <summary>
    /// Both tables are there, and the number of columns the script adds that
    /// they already hold. The names are the script's.
    /// </summary>
    private const string Probe = """
        SELECT to_regclass('qrtz_triggers') IS NOT NULL AND to_regclass('qrtz_fired_triggers') IS NOT NULL,
               (SELECT count(*)
                FROM pg_catalog.pg_attribute
                WHERE NOT attisdropped
                  AND (attrelid = to_regclass('qrtz_triggers')
                           AND attname IN ('misfire_orig_fire_time', 'execution_group', 'preferred_node', 'preferred_node_auto')
                       OR attrelid = to_regclass('qrtz_fired_triggers') AND attname = 'execution_group'))
        """;

    private const int ColumnCount = 5;

    /// <summary>
    /// Adds the columns that are missing from the database at
    /// <paramref name="connectionString"/>. A lock it cannot have in time, or a
    /// deadlock, is tried <paramref name="attempts"/> times,
    /// <paramref name="delay"/> apart (two seconds by default). Throws only when
    /// <paramref name="ct"/> is cancelled.
    /// </summary>
    public static async Task AddAsync(
        string? connectionString, ILogger logger, CancellationToken ct = default, int attempts = 5, TimeSpan? delay = null)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            logger.LogInformation("Quartz columns: no Quartz connection string, so there is nothing to add them to.");
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await TryAddAsync(connectionString, logger, ct);
                return;
            }
            catch (PostgresException ex) when (attempt < attempts
                && ex.SqlState is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected)
            {
                await Task.Delay(delay ?? TimeSpan.FromSeconds(2), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // The message and never the connection string, which holds a password.
                logger.LogWarning(
                    "Quartz columns not added: {Reason} Run {Script} against the quartz database. Until then the scheduler runs without them.",
                    ex.Message, ScriptPath);
                return;
            }
        }
    }

    private static async Task TryAddAsync(string connectionString, ILogger logger, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);

        bool tables;
        long present;
        await using (var probe = new NpgsqlCommand(Probe, connection))
        await using (var reader = await probe.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            tables = reader.GetBoolean(0);
            present = reader.GetInt64(1);
        }

        if (!tables)
        {
            logger.LogInformation("Quartz columns: the database holds no Quartz tables, so there is nothing to add them to.");
            return;
        }

        // Nothing is altered when nothing is missing: ADD COLUMN IF NOT EXISTS
        // still locks the table, and is refused to a role that does not own it.
        if (present == ColumnCount)
            return;

        foreach (var statement in Statements())
        {
            await using var command = new NpgsqlCommand(statement, connection);
            await command.ExecuteNonQueryAsync(ct);
        }

        logger.LogInformation("Quartz columns added.");
    }

    /// <summary>The script's statements, its comment lines taken out.</summary>
    private static string[] Statements()
    {
        using var stream = typeof(QuartzColumns).Assembly.GetManifestResourceStream("quartz-columns.sql")
            ?? throw new InvalidOperationException("quartz-columns.sql is not embedded in this build.");
        using var reader = new StreamReader(stream);

        var lines = reader.ReadToEnd().Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal));

        return string.Join('\n', lines).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
