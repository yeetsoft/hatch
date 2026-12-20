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
    /// <paramref name="since"/>, when given, drops the changes before it in the same statement.
    /// That is exact for a caller that asks only about instants at or after it:
    /// <see cref="PauseHistory"/> answers an instant before the first change it holds with that
    /// change's <c>From</c>, which is what the dropped changes left in force, and with no change
    /// at all with the level on the row today, which then has held since <paramref name="since"/>.
    /// </summary>
    public static async Task<ILookup<long, PauseHistory.Change>> ReadAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since = null)
    {
        var rows = await db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged && ids.Contains(e.IssueId)
                && (since == null || e.At >= since))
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

    /// <summary>
    /// How long each of these issues was paused between two instants, as
    /// <see cref="FlowReport.Fold"/> asks it. <paramref name="needs"/> is
    /// <see cref="FlowReport.PauseNeeds"/>'s answer: an issue not in it reads as
    /// never paused, and no instant before its own may be asked about. The one
    /// statement is skipped when there is nothing to ask.
    /// </summary>
    public static async Task<Func<long, DateTimeOffset, DateTimeOffset, TimeSpan>> BetweenAsync(
        HatchContext db, PriorityTree tree, IReadOnlyDictionary<long, DateTimeOffset> needs, CancellationToken ct)
    {
        if (needs.Count == 0) return (_, _, _) => TimeSpan.Zero;

        var chains = needs.Keys.ToDictionary(id => id, tree.PriorityChain);
        var changes = await ReadAsync(
            db, chains.Values.SelectMany(c => c).Select(link => link.Id).Distinct().ToList(), ct, needs.Values.Min());

        return (id, from, to) => chains.TryGetValue(id, out var chain)
            ? PauseHistory.PausedBetween(chain, changes, from, to)
            : TimeSpan.Zero;
    }
}
