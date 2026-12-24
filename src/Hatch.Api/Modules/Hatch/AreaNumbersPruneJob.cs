using Hatch.Api.Ef;
using Hatch.Api.Jobs;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Drops every number whose day is more than <see cref="EfHatchAreaNumber.KeepDays"/> days before today in UTC,
/// once a day. "On start, then daily" is <c>JobsInit</c>'s, not a trigger of its own, as for
/// <see cref="ServingBuildsPruneJob"/>.
/// </summary>
/// <remarks>
/// Reads past the query filter: a job has no caller whose projects are visible. Takes no lock and writes no
/// event; a name whose last value goes frees its slot. Never throws, because Quartz re-fires a job that does.
/// </remarks>
public class AreaNumbersPruneJob(HatchContext db, TimeProvider time, ILogger<AreaNumbersPruneJob> logger) : IAppJob
{
    public string Name => "AreaNumbersPrune";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromHours(24);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var cutoff = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(-EfHatchAreaNumber.KeepDays);
            var removed = await AreaNumberWrites.DeleteAsync(db, db.AreaNumbers.IgnoreQueryFilters().Where(n => n.Day < cutoff), ct);
            if (removed == 0) return;

            logger.LogInformation("Pruned {Count} area numbers older than {Days} days", removed, EfHatchAreaNumber.KeepDays);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not prune the area numbers.");
        }
    }
}
