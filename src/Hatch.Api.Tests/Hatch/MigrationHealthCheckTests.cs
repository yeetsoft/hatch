using System.Net;
using Hatch.Api.Ef;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A copy of the API answers /health/ready 503 while its database lacks an EF
/// Core migration the build carries, and 200 once it has them (HA-3769). Every
/// case boots the real host against a scratch pair that was migrated, then
/// edits <c>hatch."__EFMigrationsHistory"</c> directly: migrations only add
/// (docs/migrations.md), so a real <c>Down()</c> may not exist to undo one.
/// </summary>
public class MigrationHealthCheckTests
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string History = "hatch.\"__EFMigrationsHistory\"";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ADatabaseMissingItsNewestMigration_IsNotReady_ThenIsOnceMigrated_WithoutARestart()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(async (client, hatch, deadline) =>
        {
            var (id, version) = await NewestAsync(hatch);
            await ExecuteAsync(hatch, $"DELETE FROM {History} WHERE \"MigrationId\" = @id", ("id", id));

            var ready = await deadline.BoundAsync("serving /health/ready", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);

            await ExecuteAsync(
                hatch, $"INSERT INTO {History} (\"MigrationId\", \"ProductVersion\") VALUES (@id, @version)",
                ("id", id), ("version", version));

            // The same host and the same client: nothing was restarted.
            ready = await deadline.BoundAsync("serving /health/ready again", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ADatabaseAheadOfTheBuild_IsReady()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(async (client, hatch, deadline) =>
        {
            var (_, version) = await NewestAsync(hatch);
            await ExecuteAsync(
                hatch, $"INSERT INTO {History} (\"MigrationId\", \"ProductVersion\") VALUES (@id, @version)",
                ("id", "99999999999999_Future"), ("version", version));

            var ready = await deadline.BoundAsync("serving /health/ready", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        });
    }

    /// <summary>
    /// A role named for a module's schema (CI's <c>hatch</c> role, and the
    /// <c>hatch</c> schema) puts that schema first in the search path. The core
    /// context's history table is then not the one a bare name finds, and a
    /// check that read it by bare name called every core migration pending.
    /// The path is set on the connection here, so the case does not depend on
    /// which role the test database is reached as.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AModuleSchemaFirstInTheSearchPath_DoesNotMakeTheCoreMigrationsPending()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(async (client, _, deadline) =>
        {
            var ready = await deadline.BoundAsync("serving /health/ready", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }, searchPath: "hatch,public");
    }

    /// <summary>
    /// A database an unpinned second migrate wrote by the bare name, with its
    /// newest core rows in the <c>hatch</c> module's history table and not in
    /// public's (<see cref="CoreMigrations"/>). The copy waits outside the
    /// Service until the migrate step has copied them across, then is ready
    /// without a restart. Before the check and the migrate step read one
    /// table, it waited for a step that had nothing left to do.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ACoreHistoryInTheModuleSchema_IsReadyOnceTheMigrateStepHasRun()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(async (client, hatch, deadline) =>
        {
            await using var db = CoreMigrationsTests.ModuleFirst(hatch);
            await CoreMigrationsTests.LeaveNewestInTheModuleHistoryAsync(hatch, CoreMigrationsTests.Newest(db, 3));

            var ready = await deadline.BoundAsync("serving /health/ready", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);

            await deadline.BoundAsync("running the core migrate step", () => CoreMigrations.MigrateAsync(db, NullLogger.Instance));

            ready = await deadline.BoundAsync("serving /health/ready again", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }, searchPath: "hatch,public");
    }

    /// <summary>
    /// <c>MigrateAsync</c> never runs a contract step, so on a migrated pair
    /// every one is still pending. Holding readiness for one would deadlock a
    /// rollout, since a contract step waits for the old copies to leave.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APendingContractStep_DoesNotHoldReadiness()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(async (client, _, deadline) =>
        {
            var ready = await deadline.BoundAsync("serving /health/ready", () => client.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        });
    }

    private static async Task RunAsync(Func<HttpClient, string, Deadline, Task> body, string? searchPath = null)
    {
        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);
        var factory = new MinimalFactory(
            searchPath is null ? hatch : new NpgsqlConnectionStringBuilder(hatch) { SearchPath = searchPath }.ConnectionString,
            quartz, logs);
        try
        {
            using var client = await deadline.BoundAsync("starting the host", () => Task.Run(factory.CreateClient));

            await body(client, hatch, deadline);

            await deadline.BoundAsync("letting the jobs' first firings finish", () => FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>()));
        }
        finally
        {
            await deadline.BoundAsync("stopping the host", () => factory.DisposeAsync().AsTask());
            await deadline.BoundAsync("dropping the scratch databases", () => MinimalDatabases.DropAsync(hatch, quartz));
        }
    }

    private static async Task<(string Id, string Version)> NewestAsync(string hatch)
    {
        await using var connection = new NpgsqlConnection(hatch);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT \"MigrationId\", \"ProductVersion\" FROM {History} ORDER BY \"MigrationId\" DESC LIMIT 1", connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), "the migrated database has no migration history");
        return (reader.GetString(0), reader.GetString(1));
    }

    private static async Task ExecuteAsync(string hatch, string sql, params (string Name, string Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(hatch);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }
}
