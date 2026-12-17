using Hatch.Api.Ef;
using Hatch.Api.Jobs;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Drops the serving-build rows whose last beat is older than
/// <see cref="ServingBuilds.Keep"/>, once a day. "On start, then daily" is
/// <c>JobsInit</c>'s, not a trigger of its own, as for <see cref="BackupJob"/>.
/// </summary>
/// <remarks>
/// Loads and removes the rows rather than deleting in the database, so the
/// in-memory provider the tests use can run it. Never throws, because Quartz
/// re-fires a job that does.
/// </remarks>
public class ServingBuildsPruneJob(HatchContext db, TimeProvider time, ILogger<ServingBuildsPruneJob> logger) : IAppJob
{
    public string Name => "ServingBuildsPrune";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromHours(24);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var cutoff = time.GetUtcNow() - ServingBuilds.Keep;
            var old = await db.ServingBuilds.Where(b => b.LastBeatAt < cutoff).ToListAsync(ct);
            if (old.Count == 0) return;

            db.ServingBuilds.RemoveRange(old);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Pruned {Count} serving-build rows older than {Days} days", old.Count, ServingBuilds.Keep.TotalDays);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not prune the serving-build rows.");
        }
    }
}
