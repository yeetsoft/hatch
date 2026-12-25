using System.Globalization;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One level a climb has filed. <see cref="Open"/> where its issue exists in a column that is neither terminal nor deferred.</summary>
public sealed record ClimbFiled(int Level, bool Open);

/// <summary>An area's open climb, as <see cref="ClimbVerdict"/> reads it: whether it holds a place, and the levels it has filed.</summary>
public sealed record ClimbOpen(bool Placed, IReadOnlyList<ClimbFiled> Filed);

/// <summary>One capability an area holds: its level, and whether its newest verdict holds.</summary>
public sealed record ClimbCapability(int Level, bool Holds);

/// <summary>An area of one project: its level (null for a heading), its goal, its capabilities, and its open climb where it has one.</summary>
public sealed record ClimbArea(long Id, int? Level, int? Goal, IReadOnlyList<ClimbCapability> Capabilities, ClimbOpen? Climb);

/// <summary>Why a climb waits (<see cref="Why"/>, one of the constants here), at which level, and the sentence that says so.</summary>
public sealed record ClimbWait(string Why, int Level, string Sentence)
{
    /// <summary>Nothing is written at the level, and the ladder gives no standard capability for it.</summary>
    public const string Shaping = "shaping";

    /// <summary>The level's issue is closed or deferred, and a capability up to it does not hold.</summary>
    public const string Closed = "closed";

    /// <summary>No playbook row covers the type the level files.</summary>
    public const string NoRow = "no_row";

    /// <summary>Every place for climbs in the project is taken.</summary>
    public const string Turn = "turn";
}

/// <summary>
/// What the rule makes of one open climb: it ends (<see cref="End"/>, one of <see cref="EfHatchAreaClimb"/>'s reasons),
/// it takes a place now, it has a level to file (<see cref="Due"/>), or it waits (<see cref="Waiting"/>). A climb that
/// is none of them goes on as it is, and where it holds a place <see cref="Working"/> is the level it goes on at: the
/// lowest filed one whose issue is open with a capability up to it that does not hold.
/// </summary>
public sealed record ClimbJudgement(long AreaId, string? End, bool NewlyPlaced, int? Due, ClimbWait? Waiting, int? Working = null);

/// <summary>
/// Which climbs of a project end, which wait, which take a place and which file a level. Pure and synchronous, as
/// <see cref="FeedVerdict"/> is: reading the rows is <see cref="ClimbStanding"/>'s job.
/// </summary>
public static class ClimbVerdict
{
    /// <summary>
    /// One judgement for each area with an open climb, in the order given, which is the order places are taken in.
    ///
    /// The first of these that is true of a climb decides it: the ladder is empty (ends <c>no_ladder</c>); the area is
    /// a heading (ends <c>heading</c>); the area is at or above its goal (ends <c>met</c>); a level it filed has an open
    /// issue and a capability up to it does not hold (goes on, nothing to file). Else the next level is the lowest above
    /// the area's, up to the goal, that the ladder says files an epic or an ambition, passing over a filed level whose
    /// capabilities hold. No such level ends it <c>nothing_left</c>. It waits where that level is filed already, or has
    /// nothing to shape it, or the level files an epic and (<paramref name="epicRow"/> false) no playbook row covers one.
    ///
    /// The places left under <paramref name="limit"/> by the placed climbs that neither end nor wait go to the
    /// unplaced ones that neither end nor wait, in order. A climb left without one waits its turn
    /// (<see cref="ClimbWait.Turn"/>). A climb that waits is judged whether placed or not.
    /// </summary>
    public static IReadOnlyList<ClimbJudgement> Judge(LadderDto ladder, IReadOnlyList<ClimbArea> areas, int limit, bool epicRow)
    {
        var read = areas.Where(a => a.Climb is not null).Select(a => (Area: a, Own: OwnOf(ladder, a, epicRow))).ToList();
        var free = limit - read.Count(r => r.Area.Climb!.Placed && r.Own is { End: null, Waiting: null });

        var judgements = new List<ClimbJudgement>(read.Count);
        foreach (var (area, own) in read)
        {
            var running = own is { End: null, Waiting: null };
            var newlyPlaced = running && !area.Climb!.Placed && free > 0;
            if (newlyPlaced) free--;

            var placed = running && (area.Climb!.Placed || newlyPlaced);
            var waiting = running && !placed ? Turn((area.Level ?? 0) + 1) : own.Waiting;

            judgements.Add(new ClimbJudgement(area.Id, own.End, newlyPlaced, placed ? own.Due : null, waiting, placed ? own.Working : null));
        }

        return judgements;
    }

    /// <summary>What one climb comes to on its own, places aside.</summary>
    private static (string? End, int? Due, ClimbWait? Waiting, int? Working) OwnOf(LadderDto ladder, ClimbArea area, bool epicRow)
    {
        if (LadderDto.IsEmpty(ladder)) return (EfHatchAreaClimb.NoLadder, null, null, null);
        if (area.Level is not { } standing) return (EfHatchAreaClimb.Heading, null, null, null);

        // A goal cleared ends the climb in the same save, so an open one always has a goal.
        if (area.Goal is not { } goal) return (null, null, null, null);
        if (standing >= goal) return (EfHatchAreaClimb.Met, null, null, null);

        var filed = area.Climb!.Filed;
        int Unheld(int level) => area.Capabilities.Count(c => c.Level <= level && !c.Holds);

        var working = filed.Where(f => f.Open && Unheld(f.Level) > 0).Select(f => (int?)f.Level).Min();
        if (working is not null) return (null, null, null, working);

        for (var level = standing + 1; level <= goal; level++)
        {
            var own = ladder.Levels.GetValueOrDefault(level.ToString(CultureInfo.InvariantCulture));
            if (own?.Files is not (LadderFiles.Epic or LadderFiles.Ambition)) continue;

            var unheld = Unheld(level);
            var isFiled = filed.Any(f => f.Level == level);
            if (isFiled && unheld == 0) continue;

            if (isFiled) return (null, null, Closed(level, unheld), null);

            var standard = own.Capabilities?.Any(c => c.Statement.Length > 0) == true;
            if (!standard && !area.Capabilities.Any(c => c.Level == level)) return (null, null, Shaping(level), null);

            // An ambition needs no playbook row to be filed.
            return own.Files == LadderFiles.Ambition || epicRow ? (null, level, null, null) : (null, null, NoRow(level), null);
        }

        return (EfHatchAreaClimb.NothingLeft, null, null, null);
    }

    private static ClimbWait Shaping(int level) =>
        new(ClimbWait.Shaping, level, $"Level {level} needs shaping first: write a capability there.");

    private static ClimbWait Closed(int level, int unheld) =>
        new(ClimbWait.Closed, level,
            $"The work for Level {level} is no longer open, and {unheld} {(unheld == 1 ? "capability up to it does" : "capabilities up to it do")} not hold. " +
            "Save the goal again to file it again.");

    // The sentence names no number, so it is written to the history once however long the wait.
    private static ClimbWait Turn(int level) =>
        new(ClimbWait.Turn, level, "Waiting for a place: every place for climbs in this project is taken.");

    private static ClimbWait NoRow(int level) =>
        new(ClimbWait.NoRow, level, $"No playbook row covers an epic, so Level {level} cannot be filed.");
}
