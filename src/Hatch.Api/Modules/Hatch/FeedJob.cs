using System.Text.Json;
using Hatch.Api.Jobs;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files one brainstorm in every project whose feed is on and which runs low on
/// waiting epics - <see cref="FeedStanding.ReadAsync"/> counts them and
/// <see cref="FeedVerdict.Judge"/> decides; this job only mints what that says
/// is <see cref="FeedVerdictKind.Due"/>.
///
/// Filed by the board as actor and written directly, for the reason
/// <see cref="ReflectionCadenceJob"/> gives: the controller path resolves its
/// actor to "operator" the moment there is no HTTP request, true on every Quartz
/// firing. No field marks "already filed": the brainstorm is open the moment it
/// exists, so the next firing's verdict is <see cref="FeedVerdictKind.Open"/>.
/// </summary>
public class FeedJob(HatchContext db, RankService ranks, TimeProvider time, ILogger<FeedJob> logger) : IAppJob
{
    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    public string Name => "Feed";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(15);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        var projects = await db.Projects.Where(p => p.FeedFloor != null).ToListAsync(ct);
        foreach (var project in projects)
        {
            var (verdict, row) = await FeedStanding.ReadAsync(db, project, now, ct);

            if (verdict.Kind == FeedVerdictKind.NoRow)
            {
                logger.LogWarning("Project {ProjectKey} has its feed on and is low, but no playbook row would run a brainstorm: {Verdict}", project.Key, verdict.Sentence);
                continue;
            }

            if (verdict.Kind != FeedVerdictKind.Due || row is null) continue;

            var (title, specification) = FeedVerdict.Describe(verdict.Asked, now, project.FeedBrief);

            var filed = false;
            for (var attempt = 1; !filed; attempt++)
            {
                var current = await db.Projects.FirstAsync(p => p.Id == project.Id, ct);

                var issue = new EfHatchIssue
                {
                    ProjectId = current.Id,
                    Number = current.NextIssueNumber,
                    Type = "brainstorm",
                    Title = title,
                    TitleStandIn = true,
                    Specification = specification,
                    StatusId = row.FromStatusId,
                    ParentId = null,
                    Rank = await ranks.BottomAsync(row.FromStatusId, ct),
                    CreatedBy = ReflectionCadenceJob.Actor,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                issue.Events.Add(Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.Created, new { type = issue.Type, title, asked = verdict.Asked }, now));

                current.NextIssueNumber++;
                db.Issues.Add(issue);
                IssueTextWriters.RecordFiled(db, issue);

                try
                {
                    await db.SaveChangesAsync(ct);
                    filed = true;
                    logger.LogInformation("Project {ProjectKey} filed a brainstorm for {Asked} ideas: {Verdict}", project.Key, verdict.Asked, verdict.Sentence);
                }
                catch (DbUpdateException) when (attempt < MintAttempts)
                {
                    db.ChangeTracker.Clear();
                }
                catch (DbUpdateException)
                {
                    logger.LogWarning("Project {ProjectKey} could not mint a brainstorm after {Attempts} attempts - left for the next firing", project.Key, MintAttempts);
                    break;
                }
            }
        }
    }

    private static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };
}
