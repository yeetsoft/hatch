using System.Text.Json;
using Hatch.Api.Jobs;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files one screening in every project that has pitches unread - its own, or
/// from outside where it reads those - <see cref="ScreeningStanding.ReadAsync"/> reads and
/// <see cref="ScreeningVerdict.Judge"/> decides; this job only mints what that says
/// is <see cref="ScreeningVerdictKind.Due"/>, and the <c>ScreeningPitches</c> rows
/// that hand it its batch, in the same save as the ticket.
///
/// Filed by the board as actor and written directly, for the reason
/// <see cref="FeedJob"/> gives. No field marks "already filed": the screening is
/// open the moment it exists, so the next firing's verdict is
/// <see cref="ScreeningVerdictKind.Open"/>.
/// </summary>
public class ScreeningJob(HatchContext db, RankService ranks, TimeProvider time, ILogger<ScreeningJob> logger) : IAppJob
{
    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    public string Name => "Screening";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(15);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();

        // One read for who has anything to screen, so a quiet project costs nothing.
        var waiting = await ScreeningBatch.Unread(db).Select(p => p.ProjectId).Distinct().ToListAsync(ct);
        var projects = waiting.Count == 0
            ? []
            : await db.Projects.Where(p => waiting.Contains(p.Id)).OrderBy(p => p.Id).ToListAsync(ct);
        foreach (var project in projects)
        {
            var (verdict, row, batchIds) = await ScreeningStanding.ReadAsync(db, project, now, ct);

            if (verdict.Kind == ScreeningVerdictKind.NoRow)
            {
                logger.LogWarning("Project {ProjectKey} has pitches unread, but no playbook row would run a screening: {Verdict}", project.Key, verdict.Sentence);
                continue;
            }

            if (verdict.Kind != ScreeningVerdictKind.Due || row is null || batchIds.Count == 0) continue;

            var batch = await ScreeningBatch.Ordered(db.Pitches.Where(p => batchIds.Contains(p.Id))).AsNoTracking()
                .Select(p => new { p.Id, p.Source, p.SourceKind })
                .ToListAsync(ct);
            var (title, specification) = ScreeningVerdict.Describe(project.Key, batch.Select(p => (p.Id, p.Source, p.SourceKind)).ToList(), now);

            var filed = false;
            for (var attempt = 1; !filed; attempt++)
            {
                var current = await db.Projects.FirstAsync(p => p.Id == project.Id, ct);

                var issue = new EfHatchIssue
                {
                    ProjectId = current.Id,
                    Number = current.NextIssueNumber,
                    Type = "screening",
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
                issue.Events.Add(Event(ReflectionCadenceJob.Actor, EfHatchIssueEvent.Created, new { type = issue.Type, title, pitches = batch.Count }, now));

                current.NextIssueNumber++;
                db.Issues.Add(issue);
                IssueTextWriters.RecordFiled(db, issue);

                // Rebuilt every attempt: ChangeTracker.Clear() drops them with the issue.
                // The issue's real id is filled in on save, by the navigation.
                foreach (var pitch in batch)
                    db.ScreeningPitches.Add(new EfHatchScreeningPitch { Issue = issue, IssueId = 0, PitchId = pitch.Id });

                try
                {
                    await db.SaveChangesAsync(ct);
                    filed = true;
                    logger.LogInformation("Project {ProjectKey} filed a screening of {Pitches} pitches: {Verdict}", project.Key, batch.Count, verdict.Sentence);
                }
                catch (DbUpdateException) when (attempt < MintAttempts)
                {
                    db.ChangeTracker.Clear();
                }
                catch (DbUpdateException)
                {
                    logger.LogWarning("Project {ProjectKey} could not mint a screening after {Attempts} attempts - left for the next firing", project.Key, MintAttempts);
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
