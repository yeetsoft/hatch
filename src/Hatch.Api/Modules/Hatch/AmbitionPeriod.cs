namespace Hatch.Api.Modules.Hatch;

/// <summary>One capability of an ambition, as the period fold reads it.</summary>
/// <param name="Id">The capability's id.</param>
/// <param name="Position">Its position in the ambition.</param>
/// <param name="Statement">What it says is true.</param>
public record PeriodCapability(long Id, int Position, string Statement);

/// <summary>An epic directly under the ambition that stands in a terminal column and closed in the period.</summary>
/// <param name="Id">The epic's id, which breaks a tie between two closes at the same instant.</param>
/// <param name="Key">Its display key.</param>
/// <param name="Title">Its title.</param>
/// <param name="ClosedAt">When it last closed.</param>
/// <param name="ReleaseNote">Its release note, if it has one.</param>
/// <param name="LinkedCapabilityIds">Every capability it is linked to, of this ambition or not.</param>
public record PeriodEpic(long Id, string Key, string Title, DateTimeOffset ClosedAt, string? ReleaseNote, IReadOnlyList<long> LinkedCapabilityIds);

/// <summary>A story in a terminal column that closed in the period, directly under an epic.</summary>
/// <param name="Id">The story's id, which breaks a tie between two closes at the same instant.</param>
/// <param name="Key">Its display key.</param>
/// <param name="Title">Its title.</param>
/// <param name="ClosedAt">When it last closed.</param>
/// <param name="EpicKey">The key of the epic it is under.</param>
/// <param name="ReleaseNote">Its release note, if it has one.</param>
public record PeriodStory(long Id, string Key, string Title, DateTimeOffset ClosedAt, string EpicKey, string? ReleaseNote);

/// <summary>
/// What one ambition delivered in a period. Pure, like <see cref="AmbitionProgress"/>: the
/// runs, the rows and the bounds are handed in, so it makes no database call. The caller
/// has already narrowed the epics and stories to those that closed in the period and to the
/// ones this ambition reports; this folds them into the answer.
/// </summary>
public static class AmbitionPeriod
{
    /// <summary>
    /// The ambition's period, <c>from</c> inclusive to <c>to</c> exclusive.
    /// </summary>
    /// <param name="capabilities">The ambition's capabilities as they stand now.</param>
    /// <param name="runs">Capability id to the instant its unbroken run of holds began, for those in scope and holding at <paramref name="to"/>: <see cref="AmbitionProgress.DeliveredRuns"/>.</param>
    /// <param name="holding">The ids of the capabilities whose newest verdict holds now.</param>
    /// <param name="from">The start of the period.</param>
    /// <param name="to">The end of the period.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, which decides the day a capability is dated.</param>
    /// <param name="epics">The ambition's epics that closed in the period.</param>
    /// <param name="stories">The stories that closed in the period under those epics or an open one.</param>
    public static AmbitionPeriodDto Of(
        IReadOnlyList<PeriodCapability> capabilities,
        IReadOnlyDictionary<long, DateTimeOffset> runs,
        IReadOnlySet<long> holding,
        DateTimeOffset from, DateTimeOffset to, int offsetMinutes,
        IReadOnlyList<PeriodEpic> epics,
        IReadOnlyList<PeriodStory> stories)
    {
        var delivered = capabilities
            .Where(c => runs.TryGetValue(c.Id, out var began) && began >= from && began < to)
            .OrderBy(c => c.Position).ThenBy(c => c.Id)
            .Select(c => new AmbitionLandedCapabilityDto(
                c.Id, c.Position, c.Statement, DateOnly.FromDateTime(runs[c.Id].UtcDateTime.AddMinutes(offsetMinutes))))
            .ToList();

        // Only a capability of this ambition is served: a link written across ambitions is not a position.
        var byId = capabilities.ToDictionary(c => c.Id);

        var landedEpics = epics
            .OrderByDescending(e => e.ClosedAt).ThenByDescending(e => e.Id)
            .Select(e =>
            {
                var served = e.LinkedCapabilityIds
                    .Distinct()
                    .Where(byId.ContainsKey)
                    .Select(id => byId[id])
                    .OrderBy(c => c.Position)
                    .ToList();

                return new AmbitionLandedEpicDto(
                    e.Key, e.Title, e.ClosedAt, e.ReleaseNote,
                    served.Select(c => c.Position).ToList(),
                    served.Where(c => holding.Contains(c.Id)).Select(c => c.Position).ToList());
            })
            .ToList();

        var landedStories = stories
            .OrderByDescending(s => s.ClosedAt).ThenByDescending(s => s.Id)
            .Select(s => new AmbitionLandedStoryDto(s.Key, s.Title, s.ClosedAt, s.EpicKey, s.ReleaseNote))
            .ToList();

        return new AmbitionPeriodDto(delivered, landedEpics, landedStories);
    }
}
