using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads a project's unread pitches and its board, and gives <see cref="ScreeningVerdict.Judge"/>
/// what it needs. One home so <see cref="ScreeningJob"/> and the route that reports the
/// verdict cannot disagree. The batch and the unread rule are <see cref="ScreeningBatch"/>'s;
/// nothing here restates them.
///
/// <para>It returns early, in order, so a quiet project is cheap: the setting off reads nothing;
/// no unread pitch is one count and nothing else.</para>
/// </summary>
public static class ScreeningStanding
{
    public static async Task<(ScreeningVerdict Verdict, EfHatchPlaybook? Row, IReadOnlyList<long> BatchPitchIds)> ReadAsync(
        HatchContext db, EfHatchProject project, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<long> none = [];

        if (!project.ScreensPitches)
            return (ScreeningVerdict.Judge(project.Key, false, 0, 0, 0, null, [], rowCovers: false, now), null, none);

        var unread = await ScreeningBatch.Unread(db, project.Id).AsNoTracking().CountAsync(ct);
        if (unread == 0)
            return (ScreeningVerdict.Judge(project.Key, true, 0, 0, 0, null, [], rowCovers: false, now), null, none);

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var pastReview = Columns.AtOrPastReviewIds(statuses);
        var openColumns = Columns.Board(statuses)
            .Where(s => !s.IsTerminal && !pastReview.Contains(s.Id))
            .Select(s => s.Id)
            .ToList();

        var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == project.Id).ToListAsync(ct);
        var row = Dispatch.MatchScreening(playbooks, project.Id);

        var open = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "screening" && openColumns.Contains(i.StatusId))
            .OrderBy(i => i.Number)
            .Select(i => new { i.Id, i.Number })
            .FirstOrDefaultAsync(ct);
        var openPitches = open is null
            ? 0
            : await db.ScreeningPitches.AsNoTracking().CountAsync(s => s.IssueId == open.Id, ct);

        var since = now - FeedVerdict.Day;
        var filed = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "screening"
                        && i.CreatedBy == ReflectionCadenceJob.Actor && i.CreatedAt > since)
            .Select(i => i.CreatedAt)
            .ToListAsync(ct);

        var stuck = await ScreeningBatch.Stuck(db, project.Id).AsNoTracking().CountAsync(ct);

        var candidates = await ScreeningBatch.Unread(db, project.Id).AsNoTracking()
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Take(ScreeningBatch.Max)
            .Select(p => new ScreeningBatch.Candidate(p.Id, p.CreatedAt, p.Body.Length))
            .ToListAsync(ct);
        var batch = ScreeningBatch.Take(candidates);

        var verdict = ScreeningVerdict.Judge(
            project.Key,
            on: true,
            unread,
            stuck,
            batch.Count,
            open is null ? null : new ScreeningOpen($"{project.Key}-{open.Number}", openPitches),
            filed,
            rowCovers: row is not null,
            now);

        return (verdict, row, batch.Select(b => b.Id).ToList());
    }
}
