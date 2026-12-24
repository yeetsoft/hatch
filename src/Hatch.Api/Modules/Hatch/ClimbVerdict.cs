using System.Globalization;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>An area's open climb, as <see cref="ClimbVerdict"/> reads it: whether it holds a place, and whether it has filed a level.</summary>
public sealed record ClimbOpen(bool Placed, bool HasFiled);

/// <summary>An area of one project: its level (null for a heading), its goal, and its open climb where it has one.</summary>
public sealed record ClimbArea(long Id, int? Level, int? Goal, ClimbOpen? Climb);

/// <summary>
/// What the rule makes of one open climb: it is met, it takes a place now, or it has a level to file
/// (<see cref="Due"/>). A climb that waits is none of them.
/// </summary>
public sealed record ClimbJudgement(long AreaId, bool Met, bool NewlyPlaced, int? Due);

/// <summary>
/// Which climbs of a project end, which take a place and which file a level. Pure and synchronous, as
/// <see cref="FeedVerdict"/> is: reading the rows is <see cref="ClimbStanding"/>'s job.
/// </summary>
public static class ClimbVerdict
{
    /// <summary>
    /// One judgement for each area with an open climb, in the order given, which is the order places are
    /// taken in. An area at or above its goal is met, placed or not. The places left under
    /// <paramref name="limit"/> by the placed climbs go to the unplaced ones in order, and a heading takes none.
    /// A placed climb that has filed nothing is due the lowest level above its area's, up to the goal,
    /// that the ladder says files anything - where that is an epic. Where it is an ambition, or no level
    /// files anything, the climb waits.
    /// </summary>
    public static IReadOnlyList<ClimbJudgement> Judge(LadderDto ladder, IReadOnlyList<ClimbArea> areas, int limit)
    {
        static bool Met(ClimbArea a) => a.Level is { } level && a.Goal is { } goal && level >= goal;

        var climbing = areas.Where(a => a.Climb is not null).ToList();
        var free = limit - climbing.Count(a => a.Climb!.Placed && !Met(a));

        var judgements = new List<ClimbJudgement>(climbing.Count);
        foreach (var area in climbing)
        {
            if (Met(area))
            {
                judgements.Add(new ClimbJudgement(area.Id, Met: true, NewlyPlaced: false, Due: null));
                continue;
            }

            var newlyPlaced = !area.Climb!.Placed && area.Level is not null && free > 0;
            if (newlyPlaced) free--;

            var due = (area.Climb.Placed || newlyPlaced) && !area.Climb.HasFiled ? DueOf(ladder, area) : null;
            judgements.Add(new ClimbJudgement(area.Id, Met: false, newlyPlaced, due));
        }

        return judgements;
    }

    /// <summary>The level an epic is due at, or null where the climb waits.</summary>
    private static int? DueOf(LadderDto ladder, ClimbArea area)
    {
        if (area.Level is not { } standing || area.Goal is not { } goal) return null;

        for (var level = standing + 1; level <= goal; level++)
        {
            var files = ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture))?.Files;
            if (files is null or LadderFiles.None) continue;

            return files == LadderFiles.Epic ? level : null;
        }

        return null;
    }
}
