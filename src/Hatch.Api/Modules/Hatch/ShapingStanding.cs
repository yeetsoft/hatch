using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads a project's shaping asks, its board and its playbooks, and gives
/// <see cref="ShapingVerdict.Judge"/> what it needs. One home so <see cref="ShapingFiler"/>, the
/// route that asks and anything that reports the verdict cannot disagree.
///
/// <para>A shaping is in flight while it has no ticket yet, or its ticket stands in a column that
/// is on the board, not terminal and left of the review column. Once the ticket is in review the
/// area may be asked again.</para>
/// </summary>
public static class ShapingStanding
{
    /// <summary>The project's waiting asks, the verdict on them, and the playbook row a ticket would be filed into (null where none covers it).</summary>
    public sealed record Read(ShapingVerdict Verdict, EfHatchPlaybook? Row, IReadOnlyList<EfHatchAreaShaping> Waiting);

    public static async Task<Read> ReadAsync(
        HatchContext db, EfHatchProject project, DateTimeOffset now, CancellationToken ct)
    {
        var waiting = await db.AreaShapings.AsNoTracking()
            .Where(s => s.ProjectId == project.Id && s.IssueId == null)
            .OrderBy(s => s.RequestedAt).ThenBy(s => s.Id)
            .ToListAsync(ct);

        if (waiting.Count == 0)
            return new Read(ShapingVerdict.Judge(project.Key, project.ShapingDailyLimit, [], 0, now), null, waiting);

        var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == project.Id).ToListAsync(ct);
        var row = Dispatch.MatchAreaShaping(playbooks, project.Id);

        var since = now - FeedVerdict.Day;
        var filed = await db.AreaShapings.AsNoTracking()
            .Where(s => s.ProjectId == project.Id && s.FiledAt != null && s.FiledAt > since)
            .Select(s => s.FiledAt!.Value)
            .ToListAsync(ct);

        return new Read(ShapingVerdict.Judge(project.Key, project.ShapingDailyLimit, filed, waiting.Count, now), row, waiting);
    }

    /// <summary>The columns a filed shaping is still in flight in: on the board, not terminal and left of review.</summary>
    /// <param name="statuses">Every status, in board order.</param>
    internal static HashSet<int> OpenColumnIds(List<EfHatchStatus> statuses)
    {
        var pastReview = Columns.AtOrPastReviewIds(statuses);
        return Columns.Board(statuses)
            .Where(s => !s.IsTerminal && !pastReview.Contains(s.Id))
            .Select(s => s.Id)
            .ToHashSet();
    }

    /// <summary>The project's areas that a shaping is in flight for.</summary>
    public static async Task<HashSet<long>> InFlightAreaIdsAsync(HatchContext db, int projectId, CancellationToken ct)
    {
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var openColumns = OpenColumnIds(statuses);

        var rows = await db.AreaShapings.AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .Select(s => new { s.AreaId, s.IssueId, Status = s.Issue == null ? (int?)null : s.Issue.StatusId })
            .ToListAsync(ct);

        return rows
            .Where(r => r.IssueId is null || (r.Status is { } status && openColumns.Contains(status)))
            .Select(r => r.AreaId)
            .ToHashSet();
    }
}
