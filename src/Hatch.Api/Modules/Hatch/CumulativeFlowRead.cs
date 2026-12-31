using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The reads behind the cumulative flow chart, for the route that answers one window and for the flow post
/// that draws several: the board once, the trail once per window, and the fold over each. Reads through the
/// context it is given, so a caller that wants a room's projects only hands it a context bounded to them.
/// </summary>
internal static class CumulativeFlowRead
{
    /// <summary>
    /// The board's statuses in board order, with the cumulative flow of each of <paramref name="windows"/>
    /// in the same order. <paramref name="keys"/> narrows every count to those projects; empty counts all.
    /// </summary>
    public static async Task<(List<EfHatchStatus> Statuses, List<CumulativeFlowDto> Charts)> ReadAsync(
        HatchContext db, IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> windows, DateTimeOffset now,
        IReadOnlySet<string> keys, CancellationToken ct, int? category = null)
    {
        var scope = keys.Count > 0 ? keys.ToHashSet() : null;
        var (statuses, rows) = await LoadBoardAsync(db, ct);

        var charts = new List<CumulativeFlowDto>(windows.Count);
        foreach (var (start, end) in windows)
        {
            // From where the timeline would start. The fold clamps by the scoped
            // issues' first creation, which is never earlier than this one, so the
            // read reaches back far enough; the raw start is what the fold is given.
            var readFrom = RangeBounds.ClampStart(start, end, rows.Count > 0 ? rows.Min(r => r.CreatedAt) : null);
            var changes = await LoadTrailAsync(db, readFrom, end, scope, ct);

            var result = CumulativeFlowReport.Fold(rows, changes, statuses, start, end, now, scope, category);

            charts.Add(new CumulativeFlowDto(
                result.From,
                result.To,
                result.StepMinutes,
                result.Columns,
                result.Projects,
                result.Points.Select(p => new CumulativeFlowPointDto(p.At, p.Counts, p.ProjectCounts)).ToList(),
                result.Unresolved));
        }

        return (statuses, charts);
    }

    /// <summary>
    /// The <c>status_changed</c> events a report folding the range [<paramref name="since"/>,
    /// <paramref name="until"/>] needs: per issue, its moves inside the range, the newest one before it, and
    /// the first one after it only when it has none at or before the end. That is what
    /// <see cref="BoardHealthTrail.ReadAsync"/> cuts, so the health poll and the reports cut a trail the same
    /// way, and the fold answers what it would from every move there is.
    /// </summary>
    /// <param name="scope">Project keys to read the moves of; every project when null.</param>
    public static async Task<List<TimelineReport.Change>> LoadTrailAsync(
        HatchContext db, DateTimeOffset since, DateTimeOffset until, HashSet<string>? scope, CancellationToken ct) =>
        (await BoardHealthTrail.ReadAsync(
                db, [EfHatchIssueEvent.StatusChanged], since, scope, null, ct, until: until))
            .Select(e => TimelineReport.ParseChange(e.IssueId, e.Id, e.At, e.Payload))
            .OfType<TimelineReport.Change>()
            .ToList();

    /// <summary>The board's statuses in board order, and every issue as the folds want it.</summary>
    public static async Task<(List<EfHatchStatus> Statuses, List<TimelineReport.Row> Rows)> LoadBoardAsync(
        HatchContext db, CancellationToken ct)
    {
        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var rows = (await db.Issues.AsNoTracking()
                .Select(i => new
                {
                    i.Id,
                    i.ParentId,
                    i.ProjectId,
                    ProjectKey = i.Project!.Key,
                    i.Number,
                    i.Type,
                    i.StatusId,
                    i.Rank,
                    i.CreatedAt,
                    i.CreatedBy,
                    i.Category,
                })
                .ToListAsync(ct))
            .Select(i => new TimelineReport.Row(
                i.Id, i.ParentId, i.ProjectId, i.ProjectKey, i.Number, i.Type,
                i.StatusId, i.Rank, i.CreatedAt, i.CreatedBy, i.Category))
            .ToList();

        return (statuses, rows);
    }
}
