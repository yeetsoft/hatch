using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads a project's board and its feed setting, and gives <see cref="FeedVerdict.Judge"/>
/// what it needs. One home so <see cref="FeedJob"/> and anything that reports the
/// verdict cannot disagree.
///
/// <para>The count is ideas waiting on a person. Epics, top-level only, once each:
/// those standing in the feed's columns (<see cref="EfHatchProject.FeedColumnIds"/>),
/// and those filed from this project's brainstorms that nobody has yet moved or
/// pre-approved - an epic a brainstorm filed before brainstorms filed pitches
/// counts while it waits, as it always did. The <c>created</c> event holds no
/// column, so "never moved" - no <see cref="EfHatchIssueEvent.StatusChanged"/>
/// event - is the test for "still in the column it was filed into". A top-level
/// epic has no ancestor, so its own pre-approval is its effective one. And
/// pitches: this project's, from a brainstorm, still <c>waiting</c>.</para>
/// </summary>
public static class FeedStanding
{
    public static async Task<(FeedVerdict Verdict, EfHatchPlaybook? Row)> ReadAsync(
        HatchContext db, EfHatchProject project, DateTimeOffset now, CancellationToken ct)
    {
        var setting = new FeedSetting(project.Key, project.FeedFloor, project.FeedBatchSize, project.FeedDailyLimit);
        if (setting.Floor is null)
            return (FeedVerdict.Judge(setting, 0, 0, null, [], rowCovers: false, now), null);

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var pastReview = Columns.AtOrPastReviewIds(statuses);
        var openColumns = Columns.Board(statuses)
            .Where(s => !s.IsTerminal && !pastReview.Contains(s.Id))
            .Select(s => s.Id)
            .ToList();

        var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == project.Id).ToListAsync(ct);
        var row = Dispatch.MatchBrainstorm(playbooks, project.Id);

        var feedColumns = RunnerStatusIdsColumn.Read(project.FeedColumnIds).ToList();
        var counted = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "epic" && i.ParentId == null && feedColumns.Contains(i.StatusId))
            .Select(i => i.Id)
            .ToListAsync(ct);

        var brainstormIds = db.Issues.Where(i => i.ProjectId == project.Id && i.Type == "brainstorm").Select(i => (long?)i.Id);
        var waiting = await db.Issues.AsNoTracking()
            .Where(i => i.Type == "epic" && i.ParentId == null
                        && i.FiledFromId != null && brainstormIds.Contains(i.FiledFromId)
                        && (i.PreApproval == null || i.PreApproval != PreApprovalLevels.PreApproved)
                        && !i.Events.Any(e => e.Kind == EfHatchIssueEvent.StatusChanged))
            .Select(i => i.Id)
            .ToListAsync(ct);

        // A brainstorm's pitch still waiting is an idea waiting on a person. A turned-down
        // one is decided and no longer counts, so a batch turned down whole lets the next
        // one come; a filed one is an epic by then and counts as the epic does.
        var pitches = await db.Pitches.AsNoTracking()
            .CountAsync(p => p.ProjectId == project.Id && p.SourceKind == PitchSourceKinds.Brainstorm && p.State == PitchStates.Waiting, ct);

        var count = counted.Union(waiting).Count() + pitches;

        var open = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "brainstorm" && openColumns.Contains(i.StatusId))
            .OrderBy(i => i.Number)
            .Select(i => new { i.Number })
            .FirstOrDefaultAsync(ct);

        var since = now - FeedVerdict.Day;
        var filed = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "brainstorm"
                        && i.CreatedBy == ReflectionCadenceJob.Actor && i.CreatedAt > since)
            .Select(i => new { i.Number, i.CreatedAt })
            .ToListAsync(ct);

        var verdict = FeedVerdict.Judge(
            setting,
            count,
            pitches,
            open is null ? null : new FeedBrainstorm($"{project.Key}-{open.Number}", now),
            filed.Select(f => new FeedBrainstorm($"{project.Key}-{f.Number}", f.CreatedAt)).ToList(),
            rowCovers: row is not null,
            now);

        return (verdict, row);
    }
}
