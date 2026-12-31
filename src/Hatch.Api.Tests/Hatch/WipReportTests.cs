using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The pure fold behind the WIP report: how full each slice was at the end of each
/// step, how much of it was parked, what the limit was, and how many runners sat
/// idle, pinned against boards and histories built in memory. No route, no database.
/// </summary>
public class WipReportTests
{
    private static DateTimeOffset At(int hour, int minute = 0, int day = 31) =>
        new(2026, 1, day, hour, minute, 0, TimeSpan.Zero);

    // backlog 1, todo 2, doing 3 (WIP), review 4 (WIP), merge 5 (protected), done 6 (terminal),
    // parked 7 (deferred, with a stranded WIP flag that must not count).
    private static List<EfHatchStatus> Board() =>
    [
        new() { Id = 1, Name = "backlog", SortOrder = 10 },
        new() { Id = 2, Name = "todo", SortOrder = 20 },
        new() { Id = 3, Name = "doing", SortOrder = 30, IsWip = true },
        new() { Id = 4, Name = "review", SortOrder = 40, IsWip = true },
        new() { Id = 5, Name = "merge", SortOrder = 50, IsProtected = true },
        new() { Id = 6, Name = "done", SortOrder = 60, IsTerminal = true },
        new() { Id = 7, Name = "parked", SortOrder = 70, IsDeferred = true, IsWip = true },
    ];

    private static string NameOf(int id) => Board().Single(s => s.Id == id).Name;

    private static TimelineReport.Row Row(long id, int status, string type = "story", long? parent = null) =>
        new(id, parent, 1, "HA", (int)id, type, status, id, At(0, day: 1), "ann");

    private static BoardHealthReport.Move Move(long issue, long eventId, DateTimeOffset at, int from, int to) =>
        new(issue, eventId, at, "ann",
            $"{{\"from\":\"{NameOf(from)}\",\"fromId\":{from},\"to\":\"{NameOf(to)}\",\"toId\":{to}}}");

    private static WipReport.HumanWorkChange Human(long issue, long eventId, DateTimeOffset at, bool? to) => new(issue, eventId, at, to);

    private static WipReport.HoldChange Hold(long issue, long eventId, DateTimeOffset at, bool held) => new(issue, eventId, at, held);

    private static WipReport.LeveledQuestion Ask(
        long issue, long id, DateTimeOffset askedAt, string? level, DateTimeOffset? answeredAt = null, DateTimeOffset? lapsedAt = null) =>
        new(new FlowReport.Question(issue, id, askedAt, answeredAt, lapsedAt), level);

    private static RunnerStateRule.Change State(DateTimeOffset at, string state) => new(at, state, null);

    private static WipReport.Runner Runner(string name, params RunnerStateRule.Change[] timeline) => new(name, timeline);

    private static readonly IReadOnlyDictionary<string, WipReport.Limit> NoLimits = new Dictionary<string, WipReport.Limit>();

    private static readonly Func<IReadOnlyCollection<long>, IReadOnlySet<string>, int> EveryRunnerCanTake =
        (_, names) => names.Count;

    private sealed class Inputs
    {
        public TimelineReport.Row[] Rows { get; init; } = [];
        public BoardHealthReport.Move[] Moves { get; init; } = [];
        public WipReport.HumanWorkChange[] HumanWork { get; init; } = [];
        public WipReport.HoldChange[] Holds { get; init; } = [];
        public WipReport.QuestionLevelChange[] LevelChanges { get; init; } = [];
        public WipReport.LeveledQuestion[] Questions { get; init; } = [];
        public HashSet<long> Dangerous { get; init; } = [];
        public IReadOnlyDictionary<string, WipReport.Limit> Limits { get; init; } = NoLimits;
        public WipReport.Runner[] Runners { get; init; } = [];
        public BoardHealthReport.ClaimEvent[] Claims { get; init; } = [];
        public Func<IReadOnlyCollection<long>, IReadOnlySet<string>, int> RunnersFor { get; init; } = EveryRunnerCanTake;
        public DateTimeOffset Start { get; init; } = At(10);
        public DateTimeOffset End { get; init; } = At(14);
    }

    private static WipReport.Result Fold(Inputs i) =>
        WipReport.Fold(
            i.Rows, Board(), i.Moves, i.HumanWork, i.Holds, i.LevelChanges, i.Questions, i.Dangerous, i.Limits,
            i.Runners, i.Claims, i.RunnersFor, i.Start, i.End);

    private static WipReport.Slice Stories(WipReport.Result r) => r.Slices.Single(s => s.Types.SequenceEqual(["story", "bug"]));

    private static WipReport.Slice Epics(WipReport.Result r) => r.Slices.Single(s => s.Types.SequenceEqual(["epic"]));

    private static IReadOnlyDictionary<string, WipReport.Limit> StoryLimit(int value, int? perRunner = null) =>
        new Dictionary<string, WipReport.Limit> { ["story,bug"] = new(value, perRunner) };

    // ---- the steps and the load ----

    [Fact]
    public void Steps_RunFromTheStart_EachReadAtItsEnd_TheLastAtTheWindowsEnd()
    {
        var result = Fold(new Inputs { Start = At(10), End = At(12, 30) });

        Assert.Equal(60, result.StepMinutes);
        Assert.Equal([At(10), At(11), At(12)], result.Steps.Select(s => s.Start));
        Assert.Equal([At(11), At(12), At(12, 30)], result.Steps.Select(s => s.End));
        Assert.All(result.Slices, s => Assert.Equal(3, s.Steps.Count));
    }

    [Fact]
    public void BothSlices_AreAnswered_InTheBoardsOrder()
    {
        var result = Fold(new Inputs());

        Assert.Equal([["story", "bug"], ["epic"]], result.Slices.Select(s => s.Types.ToArray()));
    }

    [Fact]
    public void Load_CountsWhatStoodInASectionColumnAtTheStepsEnd_AndOnlyTheSlicesTypes()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 4, "bug"), Row(3, 3, "epic"), Row(4, 2), Row(5, 6), Row(6, 7)],
        });

        Assert.All(Stories(result).Steps, s => Assert.Equal(2, s.Load));
        Assert.All(Epics(result).Steps, s => Assert.Equal(1, s.Load));
    }

    [Fact]
    public void Load_CountsAWorkTicketWithNoChildrenAsAStory_AndOneWithChildrenAsAnEpic()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3, "work"), Row(2, 3, "work"), Row(3, 2, "task", parent: 2), Row(4, 3, "work"), Row(5, 2, "task", parent: 4)],
        });

        Assert.All(Stories(result).Steps, s => Assert.Equal(1, s.Load));
        Assert.All(Epics(result).Steps, s => Assert.Equal(2, s.Load));
    }

    [Fact]
    public void Load_FollowsTheIssueThroughTheColumnsItStoodIn()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 5)],
            Moves = [Move(1, 10, At(11, 30), 2, 3), Move(1, 11, At(12, 30), 3, 4), Move(1, 12, At(13, 30), 4, 5)],
        });

        Assert.Equal([0, 1, 1, 0], Stories(result).Steps.Select(s => s.Load));
    }

    [Fact]
    public void Load_ChargesALineOfTheTreeOnce_ItsRoot()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3, parent: 1), Row(3, 3, parent: 2), Row(4, 3)],
        });

        Assert.All(Stories(result).Steps, s => Assert.Equal(2, s.Load));
    }

    // ---- the limit ----

    [Fact]
    public void ASliceAtItsLimit_SaysSo_AndOneBelowItDoesNot()
    {
        var rows = new[] { Row(1, 3), Row(2, 3) };

        var full = Fold(new Inputs { Rows = rows, Limits = StoryLimit(2) });
        Assert.All(Stories(full).Steps, s =>
        {
            Assert.Equal(2, s.Load);
            Assert.Equal(2, s.Limit);
            Assert.True(s.AtLimit);
            Assert.Null(s.PerRunner);
            Assert.Null(s.Runners);
        });

        var roomy = Fold(new Inputs { Rows = rows, Limits = StoryLimit(3) });
        Assert.All(Stories(roomy).Steps, s => Assert.False(s.AtLimit));
    }

    [Fact]
    public void ASliceWithNoLimitRow_HasNoLimit_AndIsNeverAtLimit()
    {
        var result = Fold(new Inputs { Rows = [Row(1, 3), Row(2, 3)], Limits = StoryLimit(1) });

        Assert.All(Epics(result).Steps, s =>
        {
            Assert.Null(s.Limit);
            Assert.False(s.AtLimit);
        });
    }

    [Fact]
    public void APerRunnerLimit_MovesAsRunnersComeAndGo()
    {
        // Two stories always in the section. ann is up from the start, bea from 11:30, and ann goes at 12:30.
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3)],
            Limits = StoryLimit(2, perRunner: 2),
            Runners =
            [
                Runner("ann", State(At(9), RunnerStateRule.Running), State(At(12, 30), RunnerStateRule.Gone)),
                Runner("bea", State(At(11, 30), RunnerStateRule.Running)),
            ],
        });

        var steps = Stories(result).Steps;
        Assert.Equal([1, 2, 1, 1], steps.Select(s => s.Runners));
        Assert.Equal([2, 4, 2, 2], steps.Select(s => s.Limit));
        Assert.All(steps, s => Assert.Equal(2, s.PerRunner));
        Assert.Equal([true, false, true, true], steps.Select(s => s.AtLimit));
    }

    [Fact]
    public void APerRunnerLimit_WithNoRunnerUp_AssumesOne()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3)],
            Limits = StoryLimit(3, perRunner: 3),
            Runners = [Runner("ann", State(At(9), RunnerStateRule.Gone))],
        });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(0, s.Runners);
            Assert.Equal(3, s.Limit);
        });
    }

    [Fact]
    public void APerRunnerLimit_AsksOnlyTheRunnersNotGone_AboutTheCountedIssues()
    {
        IReadOnlySet<string>? asked = null;
        IReadOnlyCollection<long>? about = null;

        Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3)],
            Limits = StoryLimit(1, perRunner: 1),
            Holds = [Hold(2, 1, At(9), true)],
            Runners = [Runner("ann", State(At(9), RunnerStateRule.Running)), Runner("bea", State(At(9), RunnerStateRule.Gone))],
            RunnersFor = (ids, names) =>
            {
                asked = names;
                about = ids;
                return names.Count;
            },
            End = At(11),
        });

        Assert.Equal(new[] { "ann" }, asked!);
        Assert.Equal(new[] { 1L }, about!);
    }

    // ---- parked work ----

    [Theory]
    [InlineData("""{"from":"inherit","to":"human"}""", true)]
    [InlineData("""{"from":"human","to":"local"}""", true)]
    [InlineData("""{"from":"local","to":"agent"}""", false)]
    [InlineData("""{"from":"local","to":"inherit"}""", null)]
    [InlineData("""{"from":"inherit","to":"sometimes"}""", null)]
    public void AnEventsLocalSide_ReadsAsHumanWork(string payload, bool? expected) =>
        Assert.Equal(expected, WipReport.HumanWorkOf(payload));

    [Fact]
    public void HumanWork_IsParked_NotLoaded()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3)],
            HumanWork = [Human(1, 1, At(9), true)],
        });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(1, s.Parked);
        });
    }

    [Fact]
    public void HumanWork_Set_OrClearedMidWindow_ChangesTheStepItIsRead()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3)],
            HumanWork = [Human(1, 1, At(11, 30), true), Human(1, 2, At(13, 30), false)],
        });

        var steps = Stories(result).Steps;
        Assert.Equal([1, 0, 0, 1], steps.Select(s => s.Load));
        Assert.Equal([0, 1, 1, 0], steps.Select(s => s.Parked));
    }

    [Fact]
    public void Inherit_WalksUpToTheNearestAncestorThatIsNotInherit()
    {
        // 1 is an epic marked human; 2 and 3 are stories under it. 3's own newest is inherit, an earlier human is not read.
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3, "epic"), Row(2, 3, parent: 1), Row(3, 3, parent: 1), Row(4, 3)],
            HumanWork = [Human(1, 1, At(9), true), Human(3, 2, At(8), false), Human(3, 3, At(9), null)],
        });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(2, s.Parked);
        });
    }

    [Fact]
    public void AnExplicitAgent_OptsBackOut_FromUnderAHumanAncestor()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3, "epic"), Row(2, 3, parent: 1)],
            HumanWork = [Human(1, 1, At(9), true), Human(2, 2, At(9), false)],
        });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(0, s.Parked);
        });
    }

    [Fact]
    public void AHold_ParksUntilItIsResumed_AndOnlyOnTheIssueItself()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3, "epic"), Row(2, 3, parent: 1), Row(3, 3)],
            Holds = [Hold(3, 1, At(11, 30), true), Hold(3, 2, At(13, 30), false), Hold(1, 3, At(9), true)],
        });

        // The epic's hold does not reach its child: a hold is the issue's own.
        var steps = Stories(result).Steps;
        Assert.Equal([2, 1, 1, 2], steps.Select(s => s.Load));
        Assert.Equal([0, 1, 1, 0], steps.Select(s => s.Parked));
    }

    [Fact]
    public void AQuestionAtHold_ParksTheIssue_AndItsChildren_WhileItIsOpen()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3, "epic"), Row(2, 3, parent: 1), Row(3, 3)],
            Questions = [Ask(1, 100, At(11, 30), "hold", answeredAt: At(13, 30))],
        });

        var steps = Stories(result).Steps;
        Assert.Equal([2, 1, 1, 2], steps.Select(s => s.Load));
        Assert.Equal([0, 1, 1, 0], steps.Select(s => s.Parked));
    }

    [Fact]
    public void ANullLevel_ReadsAsHold()
    {
        var result = Fold(new Inputs { Rows = [Row(1, 3)], Questions = [Ask(1, 100, At(9), null)] });

        Assert.All(Stories(result).Steps, s => Assert.Equal(1, s.Parked));
    }

    [Fact]
    public void ALapsedQuestion_StopsParkingAtItsLapse()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3)],
            Questions = [Ask(1, 100, At(9), "hold", lapsedAt: At(12, 30))],
        });

        Assert.Equal([1, 1, 0, 0], Stories(result).Steps.Select(s => s.Parked));
    }

    [Fact]
    public void ADangerousIssue_IsParkedByAQuestionAtBuild()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3)],
            Questions = [Ask(1, 100, At(9), "build"), Ask(2, 101, At(9), "build")],
            Dangerous = [1],
        });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(1, s.Parked);
        });
    }

    [Fact]
    public void AQuestionAtBuild_OnASafeIssue_ParksNothing()
    {
        var result = Fold(new Inputs { Rows = [Row(1, 3)], Questions = [Ask(1, 100, At(9), "build")] });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(0, s.Parked);
        });
    }

    [Fact]
    public void ALevelChangedAfterTheInstant_ReadsItsFrom()
    {
        // Now at build, but it was hold until 12:30: parked for the first two reads, not for the last two.
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3)],
            Questions = [Ask(1, 100, At(9), "build")],
            LevelChanges = [new WipReport.QuestionLevelChange(100, 5, At(12, 30), "hold")],
        });

        Assert.Equal([1, 1, 0, 0], Stories(result).Steps.Select(s => s.Parked));
    }

    [Fact]
    public void ALevelChangedBeforeTheInstant_ReadsItsCurrentLevel()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3)],
            Questions = [Ask(1, 100, At(9), "hold")],
            LevelChanges = [new WipReport.QuestionLevelChange(100, 5, At(8), "build")],
        });

        Assert.All(Stories(result).Steps, s => Assert.Equal(1, s.Parked));
    }

    [Fact]
    public void Parked_CountsOnePerLine_AndLoadPlusParkedIsTheLoadBeforeParking()
    {
        // 1 parked at the root of a line of 1, 2, 3; 4 is its own line. Before parking: two lines.
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3, parent: 1), Row(3, 3, parent: 2), Row(4, 3)],
            Holds = [Hold(1, 1, At(9), true)],
        });

        // The held root frees its slot, and its child becomes the root of the line: the line still costs one.
        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(2, s.Load);
            Assert.Equal(1, s.Parked);
        });
    }

    [Fact]
    public void AParkedChild_UnderACountedParent_GivesNothingBack()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3, parent: 1)],
            Holds = [Hold(2, 1, At(9), true)],
        });

        Assert.All(Stories(result).Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(0, s.Parked);
        });
    }

    [Fact]
    public void ParkedWork_LeavesTheLimitsLoad_SoASliceNeedNotBeAtLimit()
    {
        var result = Fold(new Inputs
        {
            Rows = [Row(1, 3), Row(2, 3)],
            Holds = [Hold(2, 1, At(9), true)],
            Limits = StoryLimit(2),
        });

        Assert.All(Stories(result).Steps, s => Assert.False(s.AtLimit));
    }

    // ---- idle runners ----

    [Fact]
    public void AnIdleRunner_IsOneRunningOrStoppingHoldingNoClaim()
    {
        var result = Fold(new Inputs
        {
            Runners =
            [
                Runner("ann", State(At(9), RunnerStateRule.Running)),
                Runner("bea", State(At(9), RunnerStateRule.Stopping)),
                Runner("cy", State(At(9), RunnerStateRule.Paused)),
                Runner("di", State(At(9), RunnerStateRule.Gone)),
                Runner("ed", State(At(9), RunnerStateRule.Exhausted)),
            ],
        });

        Assert.All(result.Steps, s => Assert.Equal(2, s.IdleRunners));
    }

    [Fact]
    public void ARunnerHoldingAClaim_IsNotIdle_UntilItLetsGo()
    {
        var result = Fold(new Inputs
        {
            Runners = [Runner("ann", State(At(9), RunnerStateRule.Running)), Runner("bea", State(At(9), RunnerStateRule.Running))],
            Claims =
            [
                new BoardHealthReport.ClaimEvent(1, 1, EfHatchIssueEvent.ClaimTaken, At(10, 30), "ann"),
                new BoardHealthReport.ClaimEvent(1, 2, EfHatchIssueEvent.ClaimReleased, At(12, 30), "ann"),
            ],
        });

        Assert.Equal([1, 1, 2, 2], result.Steps.Select(s => s.IdleRunners));
    }

    [Fact]
    public void AClaimOpenBeforeTheWindow_HoldsAtItsStart()
    {
        var result = Fold(new Inputs
        {
            Runners = [Runner("ann", State(At(8), RunnerStateRule.Running))],
            Claims = [new BoardHealthReport.ClaimEvent(1, 1, EfHatchIssueEvent.ClaimTaken, At(9), "ann")],
        });

        Assert.All(result.Steps, s => Assert.Equal(0, s.IdleRunners));
    }

    [Fact]
    public void ARunnerIsIdleOnlyFromTheInstantItsStateSaysSo()
    {
        var result = Fold(new Inputs
        {
            Runners = [Runner("ann", State(At(8), RunnerStateRule.Gone), State(At(11, 30), RunnerStateRule.Running), State(At(13, 30), RunnerStateRule.Paused))],
        });

        Assert.Equal([0, 1, 1, 0], result.Steps.Select(s => s.IdleRunners));
    }

    [Fact]
    public void IdleRunners_AreTheSameNumberOnBothSlices_AndCountedOnceAStep()
    {
        var result = Fold(new Inputs { Runners = [Runner("ann", State(At(9), RunnerStateRule.Running))] });

        Assert.Equal(result.Steps.Count, result.Slices[0].Steps.Count);
        Assert.Equal(result.Steps.Count, result.Slices[1].Steps.Count);
        Assert.All(result.Steps, s => Assert.Equal(1, s.IdleRunners));
    }
}
