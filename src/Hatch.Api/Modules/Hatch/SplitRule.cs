namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a split of one ticket at its blocker would move - see docs/hatch.md,
/// "What a split would move". Pure: it takes the tree's rows, the unmet edges
/// and what a person named, and reads nothing.
/// </summary>
public static class SplitRule
{
    /// <summary>One ticket. Done includes a task waiting on its story's pull request.</summary>
    public sealed record Row(long Id, long? ParentId, bool Done, bool Deferred)
    {
        public bool Open => !Done && !Deferred;
    }

    /// <summary>An unmet dependency: <paramref name="IssueId"/> waits on <paramref name="DependsOnId"/>.</summary>
    public sealed record Edge(long IssueId, long DependsOnId);

    /// <summary>
    /// A ticket kept back that the split would leave waiting on one that moves.
    /// <paramref name="PartOf"/> is true where it sits under it, false where it waits on it.
    /// </summary>
    public sealed record Conflict(long StaysId, long MovingId, bool PartOf);

    /// <param name="Moved">Every ticket that moves, with what made it move: null for a blocked one, and for one that only follows its parent.</param>
    /// <param name="Cut">The tickets cut in two: some of what is under each moves, and the ticket itself stays.</param>
    /// <param name="Conflict">The first conflict, in board order, or null.</param>
    public sealed record Plan(IReadOnlyDictionary<long, long?> Moved, IReadOnlySet<long> Cut, Conflict? Conflict);

    /// <param name="splitId">The ticket being split. It never moves and is never cut.</param>
    /// <param name="rows">The tree, in board order. Rows not under <paramref name="splitId"/> are ignored.</param>
    /// <param name="unmet">The unmet edges, in the order a reason is picked from.</param>
    /// <param name="through">
    /// A ticket under <paramref name="splitId"/> that is cut through: it stays, as a ticket named in
    /// <paramref name="stays"/> does, and part of it moves. So each ticket above it is cut and whatever
    /// waits on it or on them moves, while it is left out of <see cref="Plan.Cut"/>. Ignored where it is
    /// not under <paramref name="splitId"/>.
    /// </param>
    public static Plan Work(
        long splitId, IReadOnlyList<Row> rows, IReadOnlyList<Edge> unmet,
        IReadOnlyCollection<long> blocked, IReadOnlyCollection<long> stays, long? through = null)
    {
        var byId = rows.ToDictionary(r => r.Id);
        var waitsOn = unmet.ToLookup(e => e.IssueId, e => e.DependsOnId);
        var kept = stays.ToHashSet();

        // Each row's line from itself up to, but not including, the split ticket. Null for a row not under it.
        var lines = new Dictionary<long, List<long>>();
        foreach (var row in rows)
        {
            var line = new List<long>();
            var seen = new HashSet<long>();
            long? at = row.Id;
            while (at is { } id && id != splitId && seen.Add(id) && byId.TryGetValue(id, out var found))
            {
                line.Add(id);
                at = found.ParentId;
            }

            if (at == splitId) lines[row.Id] = line;
        }

        var under = rows.Where(r => lines.ContainsKey(r.Id)).ToList();
        var descendants = under.ToDictionary(r => r.Id, _ => new List<Row>());
        foreach (var row in under)
            foreach (var above in lines[row.Id].Skip(1))
                descendants[above].Add(row);

        // The tickets moved by name. Everything under one moves with it.
        var holders = new Dictionary<long, long?>();
        // Every ticket with a moving one under it: cut, unless it moves too.
        var holdsMoving = new HashSet<long>();

        if (through is { } cutAt && lines.TryGetValue(cutAt, out var cutLine))
        {
            kept.Add(cutAt);
            holdsMoving.UnionWith(cutLine);
        }

        bool IsMoved(long id) => lines.TryGetValue(id, out var line) && line.Any(holders.ContainsKey);
        bool IsMoving(long id) => IsMoved(id) || holdsMoving.Contains(id);

        void Move(long id, long? because)
        {
            holders[id] = because;
            holdsMoving.UnionWith(lines[id].Skip(1));
        }

        foreach (var id in blocked)
            if (lines.ContainsKey(id))
                Move(id, null);

        // The first thing h waits on that moves. A wait on something above it is not one.
        long? MovingBlocker(long h)
        {
            foreach (var x in waitsOn[h])
                if (IsMoving(x) && !lines[h].Contains(x))
                    return x;
            return null;
        }

        var changed = true;
        while (changed)
        {
            changed = false;

            foreach (var t in under)
            {
                if (!t.Open || IsMoved(t.Id)) continue;

                foreach (var h in lines[t.Id])
                {
                    if (kept.Contains(h) || MovingBlocker(h) is not { } x) continue;

                    Move(h, x);
                    changed = true;
                    break;
                }
            }

            // Deepest first, so a story that moves whole is seen by the one above it.
            foreach (var s in holdsMoving.OrderByDescending(id => lines[id].Count).ToList())
            {
                if (IsMoved(s) || kept.Contains(s) || byId[s].Done) continue;
                if (descendants[s].Any(d => d.Done || (d.Open && !IsMoved(d.Id)))) continue;

                Move(s, null);
                changed = true;
            }
        }

        var moved = new Dictionary<long, long?>();
        foreach (var row in under)
        {
            if (!IsMoved(row.Id)) continue;

            moved[row.Id] = holders.TryGetValue(row.Id, out var because) ? because
                : blocked.Contains(row.Id) ? null
                : MovingBlocker(row.Id);
        }

        var cut = holdsMoving.Where(id => !IsMoved(id) && id != through).ToHashSet();

        Conflict? conflict = null;
        foreach (var row in under)
        {
            if (!kept.Contains(row.Id)) continue;

            var holder = lines[row.Id].Skip(1).Where(holders.ContainsKey).Select(id => (long?)id).FirstOrDefault();
            if (holder is { } whole)
            {
                conflict = new Conflict(row.Id, whole, PartOf: true);
                break;
            }

            if (!row.Open) continue;

            var blocker = lines[row.Id].Select(MovingBlocker).FirstOrDefault(x => x is not null);
            if (blocker is { } on)
            {
                conflict = new Conflict(row.Id, on, PartOf: false);
                break;
            }
        }

        return new Plan(moved, cut, conflict);
    }
}
