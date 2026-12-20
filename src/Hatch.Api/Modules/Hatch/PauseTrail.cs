using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The priority changes <see cref="PauseHistory"/> folds, read in one statement.</summary>
internal static class PauseTrail
{
    /// <summary>
    /// Every priority change of these issues, whatever project they are in: a
    /// parent the caller cannot see still pauses a card they can. The changes
    /// stay on the server; only the time worked out from them leaves it. A
    /// payload that names no level on a side it carries is skipped.
    /// </summary>
    public static async Task<ILookup<long, PauseHistory.Change>> ReadAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var rows = await db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged && ids.Contains(e.IssueId))
            .Select(e => new { e.IssueId, e.Id, e.At, e.Payload })
            .ToListAsync(ct);

        var changes = new List<PauseHistory.Change>(rows.Count);
        foreach (var e in rows)
        {
            if (BoardHealthTrail.Sides(e.Payload) is not { } sides) continue;
            if (!PriorityLevels.TryParseOwn(sides.From, out var from)) continue;
            if (!PriorityLevels.TryParseOwn(sides.To, out var to)) continue;
            changes.Add(new PauseHistory.Change(e.IssueId, e.Id, e.At, from, to));
        }

        return changes.ToLookup(c => c.IssueId);
    }
}
