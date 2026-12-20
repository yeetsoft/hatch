namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// When an issue was paused, read off the priority changes of the issue and of
/// the ancestors whose level can reach it (<see cref="PriorityTree.PriorityChain"/>).
/// No database and no clock: the caller says which instants it means. Whether an
/// issue is paused now is <see cref="PriorityTree.Effective"/>'s answer and not
/// this one's, so the two cannot disagree with the dispatcher.
/// </summary>
internal static class PauseHistory
{
    /// <summary>One change to an issue's own priority; a null side is <c>inherit</c>.</summary>
    internal sealed record Change(long IssueId, long EventId, DateTimeOffset At, int? From, int? To);

    /// <summary>
    /// Whether the level in force on the first issue of <paramref name="chain"/>
    /// was paused at <paramref name="at"/>: the first own level set, walking up.
    /// Any level stops the walk, normal included; only <c>inherit</c> passes on.
    /// </summary>
    public static bool PausedAt(
        IReadOnlyList<(long Id, int? Priority)> chain, ILookup<long, Change> changes, DateTimeOffset at)
    {
        foreach (var (id, today) in chain)
            if (LevelAt(today, changes[id], at) is { } level)
                return level == PriorityLevels.Paused;

        return false;
    }

    /// <summary>
    /// How much of the time from <paramref name="from"/> to <paramref name="to"/>
    /// the issue was paused. An instant paused twice over - by itself and by an
    /// ancestor - counts once.
    /// </summary>
    public static TimeSpan PausedBetween(
        IReadOnlyList<(long Id, int? Priority)> chain, ILookup<long, Change> changes,
        DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from) return TimeSpan.Zero;

        // The level in force only moves at a change, so the range cut at every
        // change inside it holds one answer a piece.
        var cuts = chain
            .SelectMany(link => changes[link.Id])
            .Select(c => c.At)
            .Where(at => at > from && at < to)
            .Append(from)
            .Append(to)
            .Distinct()
            .Order()
            .ToList();

        var paused = TimeSpan.Zero;
        for (var i = 1; i < cuts.Count; i++)
            if (PausedAt(chain, changes, cuts[i - 1]))
                paused += cuts[i] - cuts[i - 1];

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
