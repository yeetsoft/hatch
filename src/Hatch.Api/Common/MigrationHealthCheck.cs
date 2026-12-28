using Hatch.Api.Ef;
using Hatch.Api.Modules;
using Microsoft.EntityFrameworkCore;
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
// Every context is the one the app registered, the same ones the migrate step
// resolves, so the check reads each history from the table that step writes.
// The core's is pinned into public by CoreMigrations.Pin, and each module's
// into its schema; a check that configured its own context could read a table
// the migrate step does not, and hold a migrated copy out of the Service.
public class MigrationHealthCheck(AppDbContext core, IEnumerable<IModuleContext> moduleContexts) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var contexts = new List<DbContext> { core };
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
