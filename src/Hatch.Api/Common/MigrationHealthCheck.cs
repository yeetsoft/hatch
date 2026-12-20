using Hatch.Api.Ef;
using Hatch.Api.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hatch.Api.Common;

// Backs /health/ready (see Program.cs), tagged "ready" like DatabaseHealthCheck,
// so /health/live stays a pure process-is-up probe. A copy whose database
// lacks a migration this build carries fails every request that touches the
// new column, so it must wait outside the Service until the migrate step has
// run - whatever order the deploy tool happened to start the two in.
//
// Pending means in this build's model and not in the history table, so a
// database ahead of the build (the old copy during a rollout) is still ready.
// Contract steps (IModuleMigrationStep) are not EF migrations and are not
// counted: a contract step waits for the old copies to leave, so holding
// readiness for one would deadlock the rollout.
//
// The core context's history table is named with its schema. Left to the
// connection's search_path it would sit in "$user" before public, and where
// the database role shares a module's schema name (a role called hatch, with
// the hatch schema) the lookup would read that module's history instead and
// call every core migration pending. The module contexts already name theirs.
public class MigrationHealthCheck(DatabaseConnections connections, IEnumerable<IModuleContext> moduleContexts) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        await using var appDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connections.Hatch, npgsql =>
                npgsql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, "public"))
            .Options);

        var contexts = new List<DbContext> { appDb };
        contexts.AddRange(moduleContexts.OfType<DbContext>());

        var pending = new List<string>();
        foreach (var db in contexts)
        {
            var missing = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            if (missing.Count > 0)
                pending.Add($"{db.GetType().Name}: {string.Join(", ", missing)}");
        }

        return pending.Count == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Migrations not applied - " + string.Join("; ", pending));
    }
}
