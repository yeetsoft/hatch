using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The pure fold behind the time split: how a finished ticket's span between
/// entering the WIP section and finishing divided between an agent working and six
/// kinds of waiting, pinned against boards and histories built in memory. No route,
/// no database.
/// </summary>
public class TimeSplitReportTests
{
    private static DateTimeOffset At(int hour, int minute = 0, int second = 0, int day = 31) =>
        new(2026, 1, day, hour, minute, second, TimeSpan.Zero);

    // backlog 1, todo 2, doing 3 (WIP), review 4 (WIP), merge 5 (protected), done 6 (terminal),
    // parked 7 (deferred). Backlog and todo stand left of implementation, which is doing.
    private static List<EfHatchStatus> Board(bool merges = true) =>
    [
        new() { Id = 1, Name = "backlog", SortOrder = 10 },
        new() { Id = 2, Name = "todo", SortOrder = 20 },
        new() { Id = 3, Name = "doing", SortOrder = 30, IsWip = true },
        new() { Id = 4, Name = "review", SortOrder = 40, IsWip = true },
        new() { Id = 5, Name = "merge", SortOrder = 50, IsProtected = true, MergesPullRequest = merges },
        new() { Id = 6, Name = "done", SortOrder = 60, IsTerminal = true },
        new() { Id = 7, Name = "parked", SortOrder = 70, IsDeferred = true, IsWip = true },
    ];

    private static string NameOf(int id) => Board().Single(s => s.Id == id).Name;

    private static BoardHealthReport.Issue Row(
        long id, int status, string type = "story", long? parent = null, int project = 1, string key = "HA",
        int? preApproval = null, bool pullRequest = false) =>
        new(new TimelineReport.Row(id, parent, project, key, (int)id, type, status, id, At(0, day: 1), "ann"), preApproval, pullRequest);

    private static BoardHealthReport.Move Move(long issue, long eventId, DateTimeOffset at, int from, int to) =>
        new(issue, eventId, at, "ann",
            $"{{\"from\":\"{NameOf(from)}\",\"fromId\":{from},\"to\":\"{NameOf(to)}\",\"toId\":{to}}}");

    private static WipReport.HumanWorkChange Human(long issue, long eventId, DateTimeOffset at, bool? to) => new(issue, eventId, at, to);

    private static WipReport.HoldChange Hold(long issue, long eventId, DateTimeOffset at, bool held) => new(issue, eventId, at, held);

    private static WipReport.LeveledQuestion Ask(
        long issue, long id, DateTimeOffset askedAt, string? level, DateTimeOffset? answeredAt = null, DateTimeOffset? lapsedAt = null) =>
        new(new FlowReport.Question(issue, id, askedAt, answeredAt, lapsedAt), level);

    private static BoardHealthReport.ClaimEvent Take(long issue, long eventId, DateTimeOffset at) =>
        new(issue, eventId, EfHatchIssueEvent.ClaimTaken, at, "runner-a");

    private static BoardHealthReport.ClaimEvent Release(long issue, long eventId, DateTimeOffset at) =>
        new(issue, eventId, EfHatchIssueEvent.ClaimReleased, at, "runner-a");

    private static TimeSplitReport.DependencyChange Needs(long issue, long eventId, DateTimeOffset at, string key) =>
        new(issue, eventId, at, key, true);

    private static TimeSplitReport.DependencyChange Frees(long issue, long eventId, DateTimeOffset at, string key) =>
        new(issue, eventId, at, key, false);

    private static TimeSplitReport.BuildChange Check(long issue, long eventId, DateTimeOffset at, string remote, string verdict) =>
        new(issue, eventId, at, remote, verdict);

    // The ticket enters doing at ten, and finishes at twelve: 7200 seconds, in doing the whole way.
    private static BoardHealthReport.Move[] Direct(long issue = 1) =>
        [Move(issue, issue * 10 + 1, At(10), 2, 3), Move(issue, issue * 10 + 2, At(12), 3, 6)];

    // The same, but sent back to todo at half past ten: 1800 seconds in doing, then 5400 in todo.
    private static BoardHealthReport.Move[] SentBack(long issue = 1) =>
        [Move(issue, issue * 10 + 1, At(10), 2, 3), Move(issue, issue * 10 + 2, At(10, 30), 3, 2), Move(issue, issue * 10 + 3, At(12), 2, 6)];

    private static readonly DecisionsReport.Project Ha = new(1, "HA", null);

    private static (long Issue, TimeSplitReport.Pause Stretch) Paused(long issue, DateTimeOffset from, DateTimeOffset to) =>
        (issue, new(from, to));

    private sealed class Case
    {
        public bool Merges { get; init; } = true;
        public BoardHealthReport.Issue[] Rows { get; init; } = [Row(1, 6)];
        public BoardHealthReport.Move[] Moves { get; init; } = Direct();
        public WipReport.HumanWorkChange[] HumanWork { get; init; } = [];
        public WipReport.HoldChange[] Holds { get; init; } = [];
        public WipReport.QuestionLevelChange[] LevelChanges { get; init; } = [];
        public WipReport.LeveledQuestion[] Questions { get; init; } = [];
        public HashSet<long> Dangerous { get; init; } = [];
        public BoardHealthReport.ClaimEvent[] Claims { get; init; } = [];
        public TimeSplitReport.DependencyChange[] Dependencies { get; init; } = [];
        public TimeSplitReport.ReadyChange[] Ready { get; init; } = [];
        public TimeSplitReport.BuildChange[] Builds { get; init; } = [];
        public BoardHealthReport.PreApprovalChange[] Levels { get; init; } = [];
        public BoardHealthReport.PullRequestChange[] Records { get; init; } = [];
        public WipReport.Result? Wip { get; init; }
        public DecisionsReport.Project[] Projects { get; init; } = [Ha];
        public DateTimeOffset From { get; init; } = At(0, day: 1);
        public DateTimeOffset To { get; init; } = At(23);
        public int[]? ProjectIds { get; init; }
        public string? Type { get; init; }
        public (long Issue, TimeSplitReport.Pause Stretch)[] Pauses { get; init; } = [];

        public TimeSplitReport.Result Fold() =>
            TimeSplitReport.Fold(
                Rows, Board(Merges), Moves, HumanWork, Holds, LevelChanges, Questions, Dangerous, Claims, Dependencies,
                Ready, Builds, Levels, Records, Wip, Projects, From, To, ProjectIds, Type,
                Pauses.GroupBy(x => x.Issue).ToDictionary(
                    g => g.Key, g => (IReadOnlyList<TimeSplitReport.Pause>)g.Select(x => x.Stretch).ToList()));
    }

    /// <summary>
    /// Folds, checks every ticket's reasons add to its span less <paramref name="parked"/> seconds, and returns
    /// ticket one's seconds by reason.
    /// </summary>
    private static Dictionary<string, long> Split(Case c, long parked = 0)
    {
        var result = c.Fold();
        foreach (var t in result.Tickets) AssertSums(t, parked);

        return result.Tickets.Single(t => t.IssueId == 1).Seconds.ToDictionary(p => p.Key, p => p.Value);
    }

    private static void AssertSums(TimeSplitReport.Ticket t, long parked)
    {
        Assert.Equal(TimeSplitReport.Reasons, t.Seconds.Keys.Order(Comparer<string>.Create((a, b) =>
            Array.IndexOf(TimeSplitReport.Reasons, a).CompareTo(Array.IndexOf(TimeSplitReport.Reasons, b)))));
        Assert.Equal((long)(t.SpanEnd - t.SpanStart).TotalSeconds - parked, t.Seconds.Values.Sum());
    }

    /// <summary>The seconds by reason, with the reasons not named at zero.</summary>
    private static Dictionary<string, long> Seconds(
        long agent = 0, long person = 0, long dependency = 0, long wip = 0, long build = 0, long train = 0, long runner = 0) =>
        new()
        {
            ["agent"] = agent, ["person"] = person, ["dependency"] = dependency, ["wip"] = wip,
            ["build"] = build, ["train"] = train, ["runner"] = runner,
        };

    private static WipReport.Result WipSteps(string[] types, params bool[] atLimit)
    {
        var steps = atLimit.Select((_, k) => new WipReport.Step(At(10 + k), At(11 + k), 0)).ToList();
        var slice = new WipReport.Slice(types, atLimit.Select(a => new WipReport.SliceStep(1, 0, 1, null, null, a)).ToList());
        var empty = new WipReport.Slice(["epic"], atLimit.Select(_ => new WipReport.SliceStep(0, 0, null, null, null, false)).ToList());
        return new WipReport.Result(At(10), At(10 + atLimit.Length), 60, steps, [slice, empty]);
    }

    private static readonly string[] StoryTypes = ["story", "bug"];

    // ---- the span ----

    [Fact]
    public void ATicketNothingHoldsBack_IsTheRunners_ForItsWholeSpan()
    {
        var result = new Case().Fold();

        var ticket = Assert.Single(result.Tickets);
        Assert.Equal(At(10), ticket.SpanStart);
        Assert.Equal(At(12), ticket.SpanEnd);
        Assert.Equal(1, ticket.IssueId);
        Assert.Equal("HA", ticket.ProjectKey);
        Assert.Equal(1, ticket.Number);
        Assert.Equal(Seconds(runner: 7200), ticket.Seconds);
    }

    [Fact]
    public void TheSpanStartsAtTheFirstSectionEntry_NotTheLast()
    {
        var split = Split(new Case
        {
            Moves = [Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 2), Move(1, 3, At(11), 2, 3), Move(1, 4, At(12), 3, 6)],
        });

        Assert.Equal(Seconds(runner: 7200), split);
    }

    [Fact]
    public void ATicketThatSkippedTheSection_HasNoSpan_AndIsLeftOut()
    {
        var result = new Case { Moves = [Move(1, 1, At(12), 2, 6)] }.Fold();

        Assert.Empty(result.Tickets);
        Assert.Equal(0, result.Board.Tickets);
        Assert.Equal(0, Assert.Single(result.Projects).Tickets);
    }

    [Fact]
    public void OnlyTheFirstTerminalEntryCounts_AReopenedTicketDoesNotCountAgain()
    {
        var moves = Direct().Concat([Move(1, 13, At(13), 6, 2), Move(1, 14, At(15), 2, 6)]).ToArray();

        var split = new Case { Moves = moves }.Fold();
        var ticket = Assert.Single(split.Tickets);
        Assert.Equal(At(12), ticket.SpanEnd);
        Assert.Equal(7200, ticket.Seconds.Values.Sum());

        Assert.Empty(new Case { Moves = moves, From = At(13, 30) }.Fold().Tickets);
        Assert.Empty(new Case { Moves = moves, To = At(12) }.Fold().Tickets);
        Assert.Single(new Case { Moves = moves, From = At(12), To = At(12, 0, 1) }.Fold().Tickets);
    }

    [Fact]
    public void OnlyALeafIsATicket_AParentIsNot()
    {
        var result = new Case
        {
            Rows = [Row(1, 6, parent: 3), Row(3, 6, "epic")],
            Moves = [.. Direct(1), .. Direct(3)],
        }.Fold();

        Assert.Equal([1L], result.Tickets.Select(t => t.IssueId));
    }

    [Fact]
    public void EveryInstantIsFlooredToTheWholeSecond_SoTheReasonsStillAddUp()
    {
        var split = Split(new Case
        {
            Moves = [Move(1, 1, At(10).AddMilliseconds(900), 2, 3), Move(1, 2, At(12).AddMilliseconds(200), 3, 6)],
            HumanWork = [Human(1, 1, At(10).AddMilliseconds(700), true)],
        });

        Assert.Equal(Seconds(person: 7200), split);
    }

    [Fact]
    public void Tickets_AreOrderedBySpanEnd()
    {
        var result = new Case
        {
            Rows = [Row(1, 6), Row(2, 6)],
            Moves = [Move(1, 1, At(9), 2, 3), Move(1, 2, At(13), 3, 6), Move(2, 3, At(10), 2, 3), Move(2, 4, At(11), 3, 6)],
        }.Fold();

        Assert.Equal([2L, 1L], result.Tickets.Select(t => t.IssueId));
    }

    // ---- each reason alone ----

    [Fact]
    public void Agent_ACloseClaimHoldsTheTicket_NotCappedByTheRunnersState()
    {
        Assert.Equal(Seconds(agent: 7200), Split(new Case { Claims = [Take(1, 1, At(9))] }));

        Assert.Equal(
            Seconds(agent: 1800, runner: 5400),
            Split(new Case { Claims = [Take(1, 1, At(10, 30)), Release(1, 2, At(11))] }));
    }

    [Fact]
    public void Person_HumanWork()
    {
        Assert.Equal(Seconds(person: 7200), Split(new Case { HumanWork = [Human(1, 1, At(9), true)] }));

        Assert.Equal(
            Seconds(person: 3600, runner: 3600),
            Split(new Case { HumanWork = [Human(1, 1, At(9), true), Human(1, 2, At(11), null)] }));
    }

    [Fact]
    public void Person_AHold()
    {
        Assert.Equal(
            Seconds(person: 3600, runner: 3600),
            Split(new Case { Holds = [Hold(1, 1, At(9), true), Hold(1, 2, At(11), false)] }));
    }

    [Fact]
    public void Person_AnOpenQuestionAtHold_UntilItIsAnswered_AndNotOneAtMerge()
    {
        Assert.Equal(
            Seconds(person: 3600, runner: 3600),
            Split(new Case { Questions = [Ask(1, 1, At(9), "hold", answeredAt: At(11))] }));

        Assert.Equal(Seconds(runner: 7200), Split(new Case { Questions = [Ask(1, 1, At(9), "merge")] }));
    }

    [Fact]
    public void Person_AQuestionAtAnyLevel_OnADangerousTicket()
    {
        Assert.Equal(
            Seconds(person: 7200),
            Split(new Case { Questions = [Ask(1, 1, At(9), "merge")], Dangerous = [1] }));
    }

    [Fact]
    public void Person_AQuestionsLevelIsTheOneItHadAtTheInstant()
    {
        // Now at merge, but it was at hold until eleven.
        var level = new WipReport.QuestionLevelChange(1, 5, At(11), "hold");

        Assert.Equal(
            Seconds(person: 3600, runner: 3600),
            Split(new Case { Questions = [Ask(1, 1, At(9), "merge")], LevelChanges = [level] }));
    }

    [Fact]
    public void Person_ABuildLevelQuestion_OnlyWhileTheTicketAwaitsReview()
    {
        var moves = new[] { Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 4), Move(1, 3, At(12), 4, 6) };

        Assert.Equal(
            Seconds(person: 5400, runner: 1800),
            Split(new Case { Moves = moves, Questions = [Ask(1, 1, At(9), "build")] }));

        // In doing the whole way, the same question holds nothing.
        Assert.Equal(Seconds(runner: 7200), Split(new Case { Questions = [Ask(1, 1, At(9), "build")] }));
    }

    [Fact]
    public void Person_APullRequestWaitingInReview_UntilItIsPreApproved()
    {
        var moves = new[]
        {
            Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 4), Move(1, 3, At(11, 30), 4, 5), Move(1, 4, At(12), 5, 6),
        };

        Assert.Equal(
            Seconds(person: 3600, train: 1800, runner: 1800),
            Split(new Case { Rows = [Row(1, 6, pullRequest: true)], Moves = moves }));

        Assert.Equal(
            Seconds(train: 1800, runner: 5400),
            Split(new Case { Rows = [Row(1, 6, preApproval: PreApprovalLevels.PreApproved, pullRequest: true)], Moves = moves }));
    }

    [Fact]
    public void Person_ADeferredColumn()
    {
        var moves = new[]
        {
            Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 7), Move(1, 3, At(11), 7, 3), Move(1, 4, At(12), 3, 6),
        };

        Assert.Equal(Seconds(person: 1800, runner: 5400), Split(new Case { Moves = moves }));
    }

    [Fact]
    public void Person_TheColumnBeforeDone_WhereNothingMerges_AndTrain_WhereSomethingDoes()
    {
        var moves = new[] { Move(1, 1, At(10), 2, 3), Move(1, 2, At(11), 3, 5), Move(1, 3, At(12), 5, 6) };

        Assert.Equal(Seconds(person: 3600, runner: 3600), Split(new Case { Moves = moves, Merges = false }));
        Assert.Equal(Seconds(train: 3600, runner: 3600), Split(new Case { Moves = moves, Merges = true }));
    }

    [Fact]
    public void Person_TheDecisionsLimitIsMet_ForAStoryStandingBeforeTheSection()
    {
        var waiting = new[] { Row(1, 6), Row(2, 2) };
        var question = Ask(2, 1, At(9), "hold", answeredAt: At(11));

        // One decision owed against a limit of one, until it is answered at eleven.
        var held = Split(new Case
        {
            Rows = waiting, Moves = SentBack(), Questions = [question], Projects = [new(1, "HA", 1)],
        });
        Assert.Equal(Seconds(person: 1800, runner: 5400), held);

        Assert.Equal(
            Seconds(runner: 7200),
            Split(new Case { Rows = waiting, Moves = SentBack(), Questions = [question], Projects = [new(1, "HA", 2)] }));
        Assert.Equal(
            Seconds(runner: 7200),
            Split(new Case { Rows = waiting, Moves = SentBack(), Questions = [question], Projects = [Ha] }));
    }

    [Fact]
    public void Person_TheDecisionsLimit_CountsAPullRequestWaitingInReview()
    {
        var rows = new[] { Row(1, 6), Row(2, 4, pullRequest: true) };

        var split = Split(new Case { Rows = rows, Moves = SentBack(), Projects = [new(1, "HA", 1)] });

        Assert.Equal(Seconds(person: 5400, runner: 1800), split);
    }

    [Fact]
    public void Person_TheDecisionsLimit_HoldsATimedWorkTicketAsAStory()
    {
        var question = Ask(2, 1, At(9), "hold", answeredAt: At(11));

        var split = Split(new Case
        {
            Rows = [Row(1, 6, "work"), Row(2, 2)], Moves = SentBack(), Questions = [question],
            Projects = [new(1, "HA", 1)],
        });

        Assert.Equal(Seconds(person: 1800, runner: 5400), split);
    }

    [Fact]
    public void Person_TheDecisionsLimit_NeverHoldsATask()
    {
        var split = Split(new Case
        {
            Rows = [Row(1, 6, "task"), Row(2, 2)], Moves = SentBack(),
            Questions = [Ask(2, 1, At(9), "hold")], Projects = [new(1, "HA", 1)],
        });

        Assert.Equal(Seconds(runner: 7200), split);
    }

    [Fact]
    public void Dependency_AnUnmetEdge_UntilTheBlockerFinishes()
    {
        var rows = new[] { Row(1, 6), Row(2, 6) };
        var edge = Needs(1, 1, At(9), "HA-2");

        // The blocker finishes at eleven.
        var met = new Case { Rows = rows, Moves = [.. SentBack(), Move(2, 30, At(11), 2, 6)], Dependencies = [edge] };
        Assert.Equal(Seconds(dependency: 1800, runner: 5400), Split(met));

        // The blocker was never done.
        var unmet = new Case { Rows = [Row(1, 6), Row(2, 2)], Moves = SentBack(), Dependencies = [edge] };
        Assert.Equal(Seconds(dependency: 5400, runner: 1800), Split(unmet));
    }

    [Fact]
    public void Dependency_AnEdgeFreedStopsHolding()
    {
        var split = Split(new Case
        {
            Rows = [Row(1, 6), Row(2, 2)], Moves = SentBack(),
            Dependencies = [Needs(1, 1, At(9), "HA-2"), Frees(1, 2, At(11), "HA-2")],
        });

        Assert.Equal(Seconds(dependency: 1800, runner: 5400), split);
    }

    [Fact]
    public void Dependency_HoldsOnlyLeftOfImplementation()
    {
        // In doing the whole way, an unmet edge holds nothing.
        var split = Split(new Case
        {
            Rows = [Row(1, 6), Row(2, 2)], Dependencies = [Needs(1, 1, At(9), "HA-2")],
        });

        Assert.Equal(Seconds(runner: 7200), split);
    }

    [Fact]
    public void Dependency_AParentsUnmetEdgeHoldsTheChild()
    {
        var split = Split(new Case
        {
            Rows = [Row(1, 6, parent: 3), Row(2, 2), Row(3, 3, "epic")],
            Moves = SentBack(),
            Dependencies = [Needs(3, 1, At(9), "HA-2")],
        });

        Assert.Equal(Seconds(dependency: 5400, runner: 1800), split);
    }

    [Fact]
    public void Dependency_ALeftOfImplementationParentHoldsTheChild_AndOneInDoingDoesNot()
    {
        var left = Split(new Case { Rows = [Row(1, 6, parent: 3), Row(3, 2, "epic")], Moves = SentBack() });
        Assert.Equal(Seconds(dependency: 5400, runner: 1800), left);

        var started = Split(new Case { Rows = [Row(1, 6, parent: 3), Row(3, 3, "epic")], Moves = SentBack() });
        Assert.Equal(Seconds(runner: 7200), started);
    }

    [Fact]
    public void Dependency_AReadyDateNotYetCome_InAnyColumn_UntilItPasses()
    {
        var split = Split(new Case { Ready = [new(1, 1, At(9), null, At(11))] });

        Assert.Equal(Seconds(dependency: 3600, runner: 3600), split);
    }

    [Fact]
    public void Dependency_AReadyDateIsReadAtTheInstant_ItsOwnChangesIncluded()
    {
        // Set to two, then pulled in to half past ten: the first holds until the second takes over.
        var changed = Split(new Case
        {
            Ready = [new(1, 1, At(9), null, At(13)), new(1, 2, At(10, 30), At(13), At(10, 30))],
        });
        Assert.Equal(Seconds(dependency: 1800, runner: 5400), changed);

        // Cleared at eleven.
        var cleared = Split(new Case { Ready = [new(1, 1, At(9), null, At(13)), new(1, 2, At(11), At(13), null)] });
        Assert.Equal(Seconds(dependency: 3600, runner: 3600), cleared);

        // Already past.
        Assert.Equal(Seconds(runner: 7200), Split(new Case { Ready = [new(1, 1, At(8), null, At(9))] }));
    }

    [Fact]
    public void Wip_StandingBeforeASectionThatIsAtItsLimit_ForTheStepsItIsAtItIn()
    {
        // Not at the limit for the first hour of the window, at it for the second.
        var wip = WipSteps(StoryTypes, false, true);

        Assert.Equal(Seconds(wip: 3600, runner: 3600), Split(new Case { Moves = SentBack(), Wip = wip }));
    }

    [Fact]
    public void Wip_NeverForATask_NorWithoutAReport()
    {
        var wip = WipSteps(StoryTypes, true, true);

        Assert.Equal(Seconds(runner: 7200), Split(new Case { Rows = [Row(1, 6, "task")], Moves = SentBack(), Wip = wip }));
        Assert.Equal(Seconds(runner: 7200), Split(new Case { Moves = SentBack(), Wip = null }));
    }

    [Fact]
    public void Wip_ABugIsCountedBytheStoriesSlice()
    {
        var wip = WipSteps(StoryTypes, true, true);

        Assert.Equal(Seconds(wip: 5400, runner: 1800), Split(new Case { Rows = [Row(1, 6, "bug")], Moves = SentBack(), Wip = wip }));
    }

    // Only a ticket with no children is timed, so a work ticket here runs as a story.
    [Fact]
    public void Wip_ATimedWorkTicketIsCountedByTheStoriesSlice()
    {
        BoardHealthReport.Issue[] rows = [Row(1, 6, "work")];

        Assert.Equal(
            Seconds(wip: 5400, runner: 1800),
            Split(new Case { Rows = rows, Moves = SentBack(), Wip = WipSteps(StoryTypes, true, true) }));
        Assert.Equal(
            Seconds(runner: 7200),
            Split(new Case { Rows = rows, Moves = SentBack(), Wip = WipSteps(["epic"], true, true) }));
    }

    [Fact]
    public void Build_APendingVerdictOnAnyRemote_UntilEveryOneHasSettled()
    {
        Assert.Equal(
            Seconds(build: 1800, runner: 5400),
            Split(new Case { Builds = [Check(1, 1, At(10, 30), "r1", "pending"), Check(1, 2, At(11), "r1", "passed")] }));

        // A second remote still pending holds the ticket after the first has passed.
        Assert.Equal(
            Seconds(build: 5400, runner: 1800),
            Split(new Case
            {
                Builds =
                [
                    Check(1, 1, At(10, 30), "r1", "pending"), Check(1, 2, At(10, 30), "r2", "pending"),
                    Check(1, 3, At(11), "r1", "passed"),
                ],
            }));
    }

    [Fact]
    public void Build_APendingVerdictFromBeforeTheSpanHoldsFromItsStart()
    {
        Assert.Equal(Seconds(build: 7200), Split(new Case { Builds = [Check(1, 1, At(9), "r1", "pending")] }));
    }

    [Fact]
    public void Train_StandingInAColumnThatMergesThePullRequest()
    {
        var moves = new[] { Move(1, 1, At(10), 2, 3), Move(1, 2, At(11), 3, 5), Move(1, 3, At(12), 5, 6) };

        Assert.Equal(Seconds(train: 3600, runner: 3600), Split(new Case { Moves = moves }));
    }

    // ---- when two hold: the earlier takes it ----

    [Fact]
    public void Pair_AgentOverPerson()
    {
        var split = Split(new Case { Claims = [Take(1, 1, At(9))], HumanWork = [Human(1, 1, At(9), true)] });

        Assert.Equal(Seconds(agent: 7200), split);
    }

    [Fact]
    public void Pair_PersonOverDependency()
    {
        var split = Split(new Case { HumanWork = [Human(1, 1, At(9), true)], Ready = [new(1, 1, At(9), null, At(13))] });

        Assert.Equal(Seconds(person: 7200), split);
    }

    [Fact]
    public void Pair_DependencyOverWip()
    {
        var split = Split(new Case
        {
            Rows = [Row(1, 6), Row(2, 2)], Moves = SentBack(), Dependencies = [Needs(1, 1, At(9), "HA-2")],
            Wip = WipSteps(StoryTypes, true, true),
        });

        Assert.Equal(Seconds(dependency: 5400, runner: 1800), split);
    }

    [Fact]
    public void Pair_WipOverBuild()
    {
        var split = Split(new Case
        {
            Moves = SentBack(), Wip = WipSteps(StoryTypes, true, true), Builds = [Check(1, 1, At(9), "r1", "pending")],
        });

        // Standing in todo the wip limit takes it; in doing, where no limit applies, the build does.
        Assert.Equal(Seconds(wip: 5400, build: 1800), split);
    }

    [Fact]
    public void Pair_BuildOverTrain()
    {
        var moves = new[] { Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 5), Move(1, 3, At(12), 5, 6) };

        var split = Split(new Case { Moves = moves, Builds = [Check(1, 1, At(9), "r1", "pending")] });

        Assert.Equal(Seconds(build: 7200), split);
    }

    [Fact]
    public void Pair_TrainOverRunner()
    {
        var moves = new[] { Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 5), Move(1, 3, At(12), 5, 6) };

        Assert.Equal(Seconds(train: 5400, runner: 1800), Split(new Case { Moves = moves }));
    }

    // ---- inherited from an ancestor ----

    [Fact]
    public void Inherits_HumanWorkFromAnAncestor_UnlessTheTicketSaysOtherwise()
    {
        var rows = new[] { Row(1, 6, parent: 3), Row(3, 3, "epic") };

        Assert.Equal(Seconds(person: 7200), Split(new Case { Rows = rows, HumanWork = [Human(3, 1, At(9), true)] }));

        Assert.Equal(
            Seconds(runner: 7200),
            Split(new Case { Rows = rows, HumanWork = [Human(3, 1, At(9), true), Human(1, 2, At(9), false)] }));
    }

    [Fact]
    public void Inherits_AQuestionFromAnAncestor()
    {
        var split = Split(new Case
        {
            Rows = [Row(1, 6, parent: 3), Row(3, 3, "epic")],
            Questions = [Ask(3, 1, At(9), "hold", answeredAt: At(11))],
        });

        Assert.Equal(Seconds(person: 3600, runner: 3600), split);
    }

    [Fact]
    public void Inherits_ABuildQuestionFromAnAncestor_WhileTheTicketAwaitsReview()
    {
        var split = Split(new Case
        {
            Rows = [Row(1, 6, parent: 3), Row(3, 3, "epic")],
            Moves = [Move(1, 1, At(10), 2, 3), Move(1, 2, At(11), 3, 4), Move(1, 3, At(12), 4, 6)],
            Questions = [Ask(3, 1, At(9), "build")],
        });

        Assert.Equal(Seconds(person: 3600, runner: 3600), split);
    }

    // ---- the rows ----

    [Fact]
    public void AShareIsASecondsOverTheRowsSpanSeconds_AndAMedianCountsTheTicketsWithNone()
    {
        var result = new Case
        {
            Rows = [Row(1, 6), Row(2, 6)],
            // Ticket one spans two hours; ticket two one hour, all of it an agent's.
            Moves = [.. Direct(1), Move(2, 21, At(10), 2, 3), Move(2, 22, At(11), 3, 6)],
            Claims = [Take(2, 1, At(9)), Release(2, 2, At(11))],
        }.Fold();

        var row = Assert.Single(result.Projects);
        Assert.Equal(2, row.Tickets);
        Assert.Equal(TimeSplitReport.Reasons, row.Totals.Select(t => t.Reason));

        var agent = row.Totals[0];
        Assert.Equal(3600, agent.Seconds);
        Assert.Equal(3600d / 10800, agent.Share, 9);
        Assert.Equal(1800, agent.MedianSeconds);

        var runner = row.Totals[6];
        Assert.Equal(7200, runner.Seconds);
        Assert.Equal(7200d / 10800, runner.Share, 9);
        Assert.Equal(3600, runner.MedianSeconds);

        Assert.Equal(1d, row.Totals.Sum(t => t.Share), 9);
        Assert.All(row.Totals.Skip(1).Take(5), t => Assert.Equal(0, t.MedianSeconds));
    }

    [Fact]
    public void ARowWithNoTickets_HasNoShareAndNoMedian()
    {
        var result = new Case { Moves = Direct(), Projects = [Ha, new(2, "AB", null)] }.Fold();

        var empty = result.Projects.Single(p => p.Key == "AB");
        Assert.Equal(0, empty.Tickets);
        Assert.All(empty.Totals, t =>
        {
            Assert.Equal(0, t.Seconds);
            Assert.Equal(0d, t.Share);
            Assert.Null(t.MedianSeconds);
        });
    }

    [Fact]
    public void ProjectsAreInKeyOrder_AndTheBoardRowSumsThem()
    {
        var result = new Case
        {
            Rows = [Row(1, 6), Row(2, 6, project: 2, key: "AB"), Row(3, 6, project: 2, key: "AB")],
            Moves = [.. Direct(1), Move(2, 21, At(10), 2, 3), Move(2, 22, At(11), 3, 6), Move(3, 31, At(10), 2, 3), Move(3, 32, At(13), 3, 6)],
            Claims = [Take(2, 1, At(9)), Release(2, 2, At(11))],
            Projects = [Ha, new(2, "AB", null)],
        }.Fold();

        Assert.Equal(["AB", "HA"], result.Projects.Select(p => p.Key));
        Assert.Null(result.Board.ProjectId);
        Assert.Null(result.Board.Key);
        Assert.Equal(3, result.Board.Tickets);
        Assert.Equal(result.Projects.Sum(p => p.Tickets), result.Board.Tickets);

        for (var k = 0; k < TimeSplitReport.Reasons.Length; k++)
            Assert.Equal(result.Projects.Sum(p => p.Totals[k].Seconds), result.Board.Totals[k].Seconds);

        // The median is read over all three tickets pooled, not summed: agent 3600, 0, 0.
        Assert.Equal(0, result.Board.Totals[0].MedianSeconds);
        Assert.Equal(3600, result.Board.Totals[0].Seconds);
        Assert.Equal(7200 + 10800, result.Board.Totals[6].Seconds);
        Assert.Equal(7200, result.Board.Totals[6].MedianSeconds);
    }

    [Fact]
    public void TheProjectAndTypeFiltersKeepWhatTheyNameOnly()
    {
        var all = new Case
        {
            Rows = [Row(1, 6), Row(2, 6, "bug", project: 2, key: "AB")],
            Moves = [.. Direct(1), .. Direct(2)],
            Projects = [Ha, new(2, "AB", null)],
        };

        Assert.Equal([1L, 2L], all.Fold().Tickets.Select(t => t.IssueId).Order());

        var byProject = new Case
        {
            Rows = all.Rows, Moves = all.Moves, Projects = all.Projects, ProjectIds = [2],
        }.Fold();
        Assert.Equal([2L], byProject.Tickets.Select(t => t.IssueId));
        Assert.Equal(["AB"], byProject.Projects.Select(p => p.Key));
        Assert.Equal(1, byProject.Board.Tickets);

        var byType = new Case { Rows = all.Rows, Moves = all.Moves, Projects = all.Projects, Type = "story" }.Fold();
        Assert.Equal([1L], byType.Tickets.Select(t => t.IssueId));
        Assert.Equal(1, byType.Board.Tickets);
        Assert.Equal(0, byType.Projects.Single(p => p.Key == "AB").Tickets);
    }

    // ---- parked time ----

    [Fact]
    public void Parked_TimeIsChargedToNoReason_AndARowsSharesStillAddToOne()
    {
        var c = new Case { Pauses = [Paused(1, At(10, 30), At(11))] };

        Assert.Equal(Seconds(runner: 5400), Split(c, parked: 1800));

        var row = c.Fold().Board;
        Assert.Equal(5400, row.Totals.Sum(t => t.Seconds));
        Assert.Equal(1d, row.Totals.Sum(t => t.Share), 9);
        Assert.Equal(5400, row.Totals[6].MedianSeconds);
    }

    [Fact]
    public void Parked_WhileARunnerStillHeldTheTicket_IsNotAnAgentWorking()
    {
        var split = Split(new Case { Claims = [Take(1, 1, At(9))], Pauses = [Paused(1, At(10, 30), At(11))] }, parked: 1800);

        Assert.Equal(Seconds(agent: 5400), split);
    }

    [Fact]
    public void Parked_FromStartToFinish_IsNeitherListedNorCounted()
    {
        var result = new Case { Pauses = [Paused(1, At(9), At(13))] }.Fold();

        Assert.Empty(result.Tickets);
        Assert.Equal(0, result.Board.Tickets);
        Assert.Equal(0, Assert.Single(result.Projects).Tickets);
        Assert.All(result.Board.Totals, t => Assert.Null(t.MedianSeconds));
    }

    [Fact]
    public void Parked_OutsideTheSpan_ChangesNothing()
    {
        var split = Split(new Case { Pauses = [Paused(1, At(8), At(9, 30)), Paused(1, At(12), At(13))] });

        Assert.Equal(Seconds(runner: 7200), split);
    }

    [Fact]
    public void Parked_EdgesAreFlooredToTheWholeSecond_LikeEveryOtherInstant()
    {
        var split = Split(
            new Case { Pauses = [Paused(1, At(10, 30).AddMilliseconds(900), At(11).AddMilliseconds(200))] }, parked: 1800);

        Assert.Equal(Seconds(runner: 5400), split);
    }

    [Fact]
    public void Parked_NotInADeferredColumn_WhichStillWaitsOnAPerson()
    {
        var moves = new[]
        {
            Move(1, 1, At(10), 2, 3), Move(1, 2, At(10, 30), 3, 7), Move(1, 3, At(11), 7, 3), Move(1, 4, At(12), 3, 6),
        };

        var split = Split(new Case { Moves = moves, Pauses = [Paused(1, At(10, 30), At(11))] });

        Assert.Equal(Seconds(person: 1800, runner: 5400), split);
    }

    [Fact]
    public void Parked_AnotherTicketsQuestion_DoesNotCountAgainstTheDecisionsLimit()
    {
        Case Under(params (long, TimeSplitReport.Pause)[] pauses) => new()
        {
            Rows = [Row(1, 6), Row(2, 2)], Moves = SentBack(), Questions = [Ask(2, 1, At(9), "hold", answeredAt: At(11))],
            Projects = [new(1, "HA", 1)], Pauses = pauses,
        };

        Assert.Equal(Seconds(runner: 7200), Split(Under(Paused(2, At(9), At(13)))));

        // Picked up again at quarter to eleven, the question is owed until it is answered.
        Assert.Equal(Seconds(person: 900, runner: 6300), Split(Under(Paused(2, At(9), At(10, 45)))));
    }

    // ---- reading the trail ----

    [Fact]
    public void TheTrailsPayloads_ReadBack()
    {
        Assert.Equal(("HA-12", true), TimeSplitReport.DependencyOf(EfHatchIssueEvent.DependencyAdded, "{\"from\":null,\"to\":\"HA-12\"}"));
        Assert.Equal(("HA-12", false), TimeSplitReport.DependencyOf(EfHatchIssueEvent.DependencyRemoved, "{\"from\":\"HA-12\",\"to\":null}"));
        Assert.Null(TimeSplitReport.DependencyOf(EfHatchIssueEvent.DependencyAdded, "{\"from\":\"HA-12\",\"to\":null}"));
        Assert.Null(TimeSplitReport.DependencyOf(EfHatchIssueEvent.DependencyAdded, "not json"));

        Assert.Equal((null, At(11, 0, 0, 12)), TimeSplitReport.ReadyOf("{\"from\":null,\"to\":\"2026-01-12T11:00:00Z\"}"));
        Assert.Equal(
            (new DateTimeOffset(2026, 1, 12, 0, 0, 0, TimeSpan.Zero), (DateTimeOffset?)null),
            TimeSplitReport.ReadyOf("{\"from\":\"2026-01-12\",\"to\":null}"));
        Assert.Equal((null, null), TimeSplitReport.ReadyOf("{\"from\":\"soon\",\"to\":3}"));

        Assert.Equal(
            ("github.com/a/b", "pending"),
            TimeSplitReport.BuildOf("{\"remote\":\"github.com/a/b\",\"from\":null,\"to\":{\"verdict\":\"pending\",\"sha\":\"abc\",\"failing\":[]}}"));
        Assert.Null(TimeSplitReport.BuildOf("{\"remote\":\"r\",\"to\":null}"));
    }
}
