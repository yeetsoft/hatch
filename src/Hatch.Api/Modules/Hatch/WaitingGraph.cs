using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The open tickets that cannot move until something clears: its own, the open ones under it, and every
/// open ticket that waits on any of those by <c>depends</c>, followed to the end. Read once, for the whole
/// house, and shared by the waiting list and the Ballot so the two cannot count differently.
/// </summary>
/// <remarks>
/// <para>Read past the reader's scope, as <see cref="DependencyGate.ForAsync"/> reads its edges: a ticket the
/// reader cannot see is still held, so a count includes it. What leaves is a number, never a name.</para>
/// <para>A dependency on a ticket gates the tickets under it as well - <see cref="DependencyGate.Unmet"/> walks
/// up to the nearest ancestor that has an edge - so a dependent brings its open descendants with it.</para>
/// </remarks>
internal sealed class WaitingGraph
{
    private sealed record Node(long Id, long? ParentId, string Type, bool Flagged, bool Open);

    private readonly Dictionary<long, Node> _byId;
    private readonly Dictionary<long, List<long>> _children;
    private readonly Dictionary<long, List<long>> _dependents;
    private readonly Dictionary<long, bool> _dangerous = [];

    private WaitingGraph(Dictionary<long, Node> byId, Dictionary<long, List<long>> children, Dictionary<long, List<long>> dependents)
    {
        _byId = byId;
        _children = children;
        _dependents = dependents;
    }

    /// <summary>Reads every issue, the columns that close work, and every dependency edge in the house.</summary>
    public static async Task<WaitingGraph> LoadAsync(HatchContext db, CancellationToken ct)
    {
        var closed = (await db.Statuses.AsNoTracking()
            .Where(s => s.IsTerminal || s.IsDeferred)
            .Select(s => s.Id)
            .ToListAsync(ct)).ToHashSet();

        var issues = await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Select(i => new { i.Id, i.ParentId, i.Type, i.Dangerous, i.StatusId })
            .ToListAsync(ct);

        var edges = await db.Dependencies.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Select(d => new { d.IssueId, d.DependsOnId })
            .ToListAsync(ct);

        var byId = issues.ToDictionary(i => i.Id, i => new Node(i.Id, i.ParentId, i.Type, !string.IsNullOrEmpty(i.Dangerous), !closed.Contains(i.StatusId)));

        var children = new Dictionary<long, List<long>>();
        foreach (var node in byId.Values)
        {
            if (node.ParentId is not { } parent || !byId.ContainsKey(parent)) continue;

            if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
            list.Add(node.Id);
        }

        var dependents = new Dictionary<long, List<long>>();
        foreach (var edge in edges)
        {
            if (!byId.ContainsKey(edge.IssueId) || !byId.ContainsKey(edge.DependsOnId)) continue;

            if (!dependents.TryGetValue(edge.DependsOnId, out var list)) dependents[edge.DependsOnId] = list = [];
            list.Add(edge.IssueId);
        }

        return new WaitingGraph(byId, children, dependents);
    }

    /// <summary>Whether this issue stands in neither a terminal nor a deferred column. False for one the graph does not hold.</summary>
    public bool Open(long id) => _byId.TryGetValue(id, out var node) && node.Open;

    /// <summary>
    /// Whether this issue or an ancestor is flagged dangerous - the walk <see cref="PriorityTree.EffectiveDangerous"/>
    /// makes, which does not stop at a project line. A cycle ends the walk.
    /// </summary>
    public bool EffectivelyDangerous(long id)
    {
        if (_dangerous.TryGetValue(id, out var known)) return known;

        var seen = new HashSet<long>();
        long? at = id;
        var result = false;

        while (at is { } cur && seen.Add(cur) && _byId.TryGetValue(cur, out var row))
        {
            if (row.Flagged) { result = true; break; }
            at = row.ParentId;
        }

        return _dangerous[id] = result;
    }

    /// <summary>
    /// Every open ticket held while <paramref name="ticketId"/> waits.
    /// </summary>
    /// <param name="ticketId">The ticket the item is about.</param>
    /// <param name="question">
    /// Whether the item is a question: it reaches what <see cref="QuestionLevels.Reaches"/> says it does, and no
    /// more. Anything else reaches every open ticket beneath it.
    /// </param>
    /// <remarks>
    /// A question on an ambition holds the ambition itself, not the work beneath it, unless a descendant is
    /// flagged dangerous - and a dependent of what it holds is held whatever it reaches.
    /// </remarks>
    public HashSet<long> Held(long ticketId, bool question)
    {
        var held = new HashSet<long>();
        if (!_byId.TryGetValue(ticketId, out var self)) return held;

        var queue = new Queue<long>();

        void Add(long id)
        {
            if (held.Add(id)) queue.Enqueue(id);
        }

        if (self.Open) Add(ticketId);
        foreach (var id in OpenBeneath(ticketId, question))
            Add(id);

        // Followed to the end: a dependent is held with everything open beneath it, and so are its own
        // dependents. The held set is the visited set, so a ring ends where it closes.
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            if (!_dependents.TryGetValue(at, out var waiting)) continue;

            foreach (var dependent in waiting)
            {
                if (!_byId[dependent].Open) continue;

                Add(dependent);
                foreach (var id in Beneath(dependent))
                    if (_byId[id].Open) Add(id);
            }
        }

        return held;
    }

    /// <summary>
    /// The open tickets beneath <paramref name="ticketId"/>, at any depth, that an item on it holds. Never the ticket itself,
    /// and never a ticket that only waits on one of these by <c>depends</c> - those are held, but they are not beneath.
    /// </summary>
    /// <param name="ticketId">The ticket the item is about.</param>
    /// <param name="question">Whether the item is a question: it reaches what <see cref="QuestionLevels.Reaches"/> says, and no more.</param>
    public List<long> OpenBeneath(long ticketId, bool question)
    {
        var found = new List<long>();
        if (!_byId.TryGetValue(ticketId, out var self)) return found;

        foreach (var id in Beneath(ticketId))
            if (_byId[id].Open && (!question || QuestionLevels.Reaches(self.Type, false, EffectivelyDangerous(id))))
                found.Add(id);

        return found;
    }

    /// <summary>Every issue under this one, at any depth. A cycle in the parents ends the walk.</summary>
    private List<long> Beneath(long id)
    {
        var found = new List<long>();
        var seen = new HashSet<long> { id };
        var stack = new Stack<long>();
        stack.Push(id);

        while (stack.Count > 0)
        {
            if (!_children.TryGetValue(stack.Pop(), out var kids)) continue;

            foreach (var kid in kids)
            {
                if (!seen.Add(kid)) continue;

                found.Add(kid);
                stack.Push(kid);
            }
        }

        return found;
    }
}
