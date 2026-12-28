using Hatch.Api.Jobs;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files the shapings that owners asked for and the day's limit held back. One read finds the
/// projects with an ask waiting; nothing else is read for a project with none.
/// <see cref="ShapingFiler.FileDueAsync"/> does the filing, the same path an ask takes when
/// there is room at once, so the two cannot disagree. Filed by the board as actor, for the
/// reason <see cref="ReflectionCadenceJob"/> gives.
/// </summary>
public class ShapingJob(HatchContext db, RankService ranks, TimeProvider time, ILogger<ShapingJob> logger) : IAppJob
{
    public string Name => "Shaping";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(15);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        var projectIds = await db.AreaShapings.AsNoTracking()
            .Where(s => s.IssueId == null)
            .Select(s => s.ProjectId)
            .Distinct()
            .ToListAsync(ct);

        foreach (var projectId in projectIds)
        {
            var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null) continue;

            var done = await ShapingFiler.FileDueAsync(db, ranks, project, now, ct);
            foreach (var filing in done)
                logger.LogInformation("Project {ProjectKey} shaping {ShapingId} for area {AreaId}: {Kind} {IssueKey}", project.Key, filing.ShapingId, filing.AreaId, filing.Kind, filing.IssueKey);
        }
    }
}
