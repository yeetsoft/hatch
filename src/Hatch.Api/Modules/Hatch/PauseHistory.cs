namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// When an issue was paused, read off the priority changes of the issue and of
/// the ancestors whose level can reach it (<see cref="PriorityTree.PriorityHistoryChain"/>).
/// No database and no clock: the caller says which instants it means. Whether an
/// issue is paused now is <see cref="PriorityTree.Effective"/>'s answer and not
/// this one's, so the two cannot disagree with the dispatcher.
/// </summary>
internal static class PauseHistory
{
    /// <summary>
    /// One change to an issue's own priority; a null side is <c>inherit</c>. <see cref="By"/> is the name of who
    /// made it; <see cref="FromSetter"/> and <see cref="ToSetter"/> are who set the level on each side, as far as
    /// the event says.
    /// </summary>
    internal sealed record Change(
        long IssueId, long EventId, DateTimeOffset At, int? From, int? To, string? By = null,
        Setter FromSetter = default, Setter ToSetter = default);

    /// <summary>
    /// Who set a level, for judging it across a project line: a person, or a session's split. Neither where
    /// nothing is recorded.
    /// </summary>
    internal readonly record struct Setter(Guid? Person, bool BySplit);

    /// <summary>A stretch of paused time, the project's or the issue's: <see cref="From"/> inside it, <see cref="To"/> outside.</summary>
    internal sealed record Span(DateTimeOffset From, DateTimeOffset To)
    {
        public bool Covers(DateTimeOffset at) => From <= at && at < To;
    }

    /// <summary>
    /// Whether the issue was paused at <paramref name="at"/>: its project was, by one of
    /// <paramref name="spans"/> (the issue's own project's, never an ancestor's), or the level in force on
    /// the first issue of <paramref name="chain"/> was: the first own level set, walking up.
    /// Any level stops the walk, normal included; only <c>inherit</c> passes on.
    /// </summary>
    public static bool PausedAt(
        IReadOnlyList<(long Id, int? Priority)> chain, ILookup<long, Change> changes, DateTimeOffset at,
        IReadOnlyList<Span>? spans = null)
    {
        if (spans is not null && spans.Any(s => s.Covers(at))) return true;

        foreach (var (id, today) in chain)
            if (LevelAt(today, changes[id], at) is { } level)
                return level == PriorityLevels.Paused;

        return false;
    }

    /// <summary>
    /// Every instant the answer of <see cref="PausedAt"/> can turn at: each change on the chain and each end of
    /// each span, in no order. A span's end can be <see cref="DateTimeOffset.MinValue"/> or
    /// <see cref="DateTimeOffset.MaxValue"/>.
    /// </summary>
    public static IEnumerable<DateTimeOffset> Edges(
        IReadOnlyList<(long Id, int? Priority)> chain, ILookup<long, Change> changes, IReadOnlyList<Span>? spans = null) =>
        chain.SelectMany(link => changes[link.Id])
            .Select(c => c.At)
            .Concat((spans ?? []).SelectMany(s => new[] { s.From, s.To }));

    /// <summary>
    /// How much of the time from <paramref name="from"/> to <paramref name="to"/>
    /// the issue was paused. An instant paused twice over - by itself, by an
    /// ancestor, by its project - counts once.
    /// </summary>
    public static TimeSpan PausedBetween(
        IReadOnlyList<(long Id, int? Priority)> chain, ILookup<long, Change> changes,
        DateTimeOffset from, DateTimeOffset to, IReadOnlyList<Span>? spans = null) =>
        PausedStretches(chain, changes, from, to, spans).Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.To - s.From));

    /// <summary>
    /// When, between <paramref name="from"/> and <paramref name="to"/>, the issue was paused: oldest first,
    /// inside those two instants, and never two that touch. None where <paramref name="to"/> is not after
    /// <paramref name="from"/>.
    /// </summary>
    public static IReadOnlyList<Span> PausedStretches(
        IReadOnlyList<(long Id, int? Priority)> chain, ILookup<long, Change> changes,
        DateTimeOffset from, DateTimeOffset to, IReadOnlyList<Span>? spans = null)
    {
        if (to <= from) return [];

        // The level in force only moves at a change, so the range cut at every
        // change inside it holds one answer a piece.
        var cuts = Edges(chain, changes, spans)
            .Where(at => at > from && at < to)
            .Append(from)
            .Append(to)
            .Distinct()
            .Order()
            .ToList();

        var paused = new List<Span>();
        for (var i = 1; i < cuts.Count; i++)
        {
            if (!PausedAt(chain, changes, cuts[i - 1], spans)) continue;

            if (paused.Count > 0 && paused[^1].To == cuts[i - 1]) paused[^1] = paused[^1] with { To = cuts[i] };
            else paused.Add(new Span(cuts[i - 1], cuts[i]));
        }

        return paused;
    }

    /// <summary>
    /// One issue's own level at <paramref name="at"/>: what the newest change at
    /// or before it set, else what the first change after it replaced, else the
    /// level on the row today.
    /// </summary>
    private static int? LevelAt(int? today, IEnumerable<Change> changes, DateTimeOffset at)
    {
        var trail = changes.OrderBy(c => c.At).ThenBy(c => c.EventId).ToList();
        if (trail.Count == 0) return today;

        var last = trail.LastOrDefault(c => c.At <= at);
        return last is null ? trail[0].From : last.To;
    }
}
