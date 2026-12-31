using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The pure fold behind the decisions-owed read: what waited on a person at each
/// step, and who answered and approved across the window, pinned against boards
/// and histories built in memory. No route, no database.
/// </summary>
public class DecisionsReportTests
{
    private static DateTimeOffset At(int hour, int minute = 0, int second = 0, int day = 31) =>
        new(2026, 1, day, hour, minute, second, TimeSpan.Zero);

    // backlog 1, todo 2, doing 3, review 4, merge 5 (protected), done 6 (terminal), parked 7 (deferred).
    // The review column is the last unprotected one before the terminal.
    private static List<EfHatchStatus> Board() =>
    [
        new() { Id = 1, Name = "backlog", SortOrder = 10 },
        new() { Id = 2, Name = "todo", SortOrder = 20 },
        new() { Id = 3, Name = "doing", SortOrder = 30 },
        new() { Id = 4, Name = "review", SortOrder = 40 },
        new() { Id = 5, Name = "merge", SortOrder = 50, IsProtected = true },
        new() { Id = 6, Name = "done", SortOrder = 60, IsTerminal = true },
        new() { Id = 7, Name = "parked", SortOrder = 70, IsDeferred = true },
    ];

    private static string NameOf(int id) => Board().Single(s => s.Id == id).Name;

    private static BoardHealthReport.Issue Issue(
        long id, int status, DateTimeOffset createdAt, string key = "HA", bool pr = false) =>
        new(new TimelineReport.Row(id, null, key == "HA" ? 1 : 2, key, (int)id, "task", status, id, createdAt, "ann"), null, pr);

    private static BoardHealthReport.Move Move(
        long issue, long eventId, DateTimeOffset at, int from, int to, string actor = "ann", string extra = "") =>
        new(issue, eventId, at, actor,
            $"{{\"from\":\"{NameOf(from)}\",\"fromId\":{from},\"to\":\"{NameOf(to)}\",\"toId\":{to}{extra}}}");

    private static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>
    {
        ["ann"] = "person", ["bea"] = "person", ["deploy-key"] = "key",
    };

    private static readonly DecisionsReport.Project Ha = new(1, "HA", null);
    private static readonly DecisionsReport.Project Ops = new(2, "OPS", null);

    private static DecisionsReport.Result Fold(
        BoardHealthReport.Issue[] rows, FlowReport.Question[]? questions = null, BoardHealthReport.Move[]? moves = null,
        BoardHealthReport.PullRequestChange[]? prs = null, BoardHealthReport.PreApprovalChange[]? levels = null,
        DecisionsReport.Project[]? projects = null, DateTimeOffset? start = null, DateTimeOffset? end = null,
        BoardHealthReport.Pauses? pauses = null) =>
        DecisionsReport.Fold(
            rows, projects ?? [Ha], moves ?? [], levels ?? [], prs ?? [], questions ?? [], Board(), Kinds,
            start ?? At(10), end ?? At(14), pauses);

    // ---- the steps ----

    [Theory]
    [InlineData(0, 1)]
    [InlineData(30, 1)]
    [InlineData(60, 1)]
    [InlineData(61, 2)]
    [InlineData(4 * 60, 4)]
    [InlineData(48 * 60, 48)]
    [InlineData(49 * 60, 3)]       // past forty-eight hours the step is a day: 2d1h is three
    [InlineData(7 * 24 * 60, 7)]
    public void StepCount_IsHourlyUpToFortyEightHours_ThenDaily_AndAtLeastOne(int minutes, int expected) =>
        Assert.Equal(expected, DecisionsReport.StepCount(At(0), At(0).AddMinutes(minutes)));

    [Fact]
    public void StepCount_OfADecadeOfDays_PassesTheCap() =>
        Assert.True(DecisionsReport.StepCount(At(0), At(0).AddDays(3650)) > WorkLogController.MaxBuckets);

    [Fact]
    public void Steps_RunFromTheStart_EachReadAtItsEnd_TheLastAtTheWindowsEnd()
    {
        var result = Fold([Issue(1, 3, At(1))], start: At(10), end: At(12, 30));

        var steps = result.Projects.Single().Steps;
        Assert.Equal(60, result.StepMinutes);
        Assert.Equal([At(10), At(11), At(12)], steps.Select(s => s.Start));
        Assert.Equal([At(11), At(12), At(12, 30)], steps.Select(s => s.End));
    }

    [Fact]
    public void ARangePastFortyEightHours_StepsByTheDay()
    {
        var result = Fold([Issue(1, 3, At(1, day: 1))], start: At(0, day: 20), end: At(0, day: 24));

        Assert.Equal(1440, result.StepMinutes);
        Assert.Equal(4, result.Board.Steps.Count);
    }

    // ---- questions ----

    private static FlowReport.Question Question(
        long id, DateTimeOffset asked, DateTimeOffset? answered = null, DateTimeOffset? lapsed = null,
        string? by = null, string? kind = null, DateTimeOffset? settled = null, DateTimeOffset? overturned = null,
        long issue = 1, string? reason = null) =>
        new(issue, id, asked, answered, lapsed, by, kind, settled, overturned, reason);

    [Fact]
    public void Questions_AnsweredByAPerson_AByAKey_AndOneLapsed_AreCountedApart()
    {
        var questions = new[]
        {
            Question(1, At(10, 30), At(11, 30), by: "ann", kind: "person"),
            Question(2, At(11), At(12), by: "deploy-key", kind: "key"),
            Question(3, At(10, 15), lapsed: At(13)),
        };

        var row = Fold([Issue(1, 3, At(1))], questions).Projects.Single();

        Assert.Equal(3, row.Window.Asked);
        Assert.Equal(2, row.Window.Answered);
        Assert.Equal(1, row.Window.Lapsed);
        Assert.Equal(3600, row.Window.MedianWaitSeconds);
        Assert.Equal(3600, row.Window.P90WaitSeconds);
        Assert.Equal(
            [new DecisionsReport.ActorCount("ann", "person", 1), new DecisionsReport.ActorCount("deploy-key", "key", 1)],
            row.Window.AnsweredBy);

        // Read at 11:00, 12:00, 13:00, 14:00.
        Assert.Equal([3, 1, 0, 0], row.Steps.Select(s => s.Questions));
        Assert.Equal(45 * 60, row.Steps[0].OldestWaitSeconds);   // the lapsing one, asked 10:15
        Assert.Equal(105 * 60, row.Steps[1].OldestWaitSeconds);  // the same, at 12:00
        Assert.Null(row.Steps[2].OldestWaitSeconds);
    }

    private static readonly string?[] SixReasons = [.. QuestionReasons.All, null];

    [Fact]
    public void QuestionsAsked_AreCountedByReason_EachOfTheFiveAndNone_AndTheSixAddUpToAsked()
    {
        var questions = new[]
        {
            Question(1, At(10, 1), reason: "user-sees"),
            Question(2, At(10, 2), reason: "money"),
            Question(3, At(10, 3), reason: "money"),
            Question(4, At(10, 4), reason: "privacy-law"),
            Question(5, At(10, 5), reason: "hard-to-undo"),
            Question(6, At(10, 6), reason: "person-only"),
            Question(7, At(10, 7)),
            Question(8, At(10, 8)),
            Question(9, At(10, 9)),
        };

        var window = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window;

        Assert.Equal(SixReasons, window.Reasons.Select(r => r.Reason));
        Assert.Equal([1, 2, 1, 1, 1, 3], window.Reasons.Select(r => r.Count));
        Assert.Equal(window.Asked, window.Reasons.Sum(r => r.Count));
    }

    [Fact]
    public void WithNoQuestions_TheSixReasonsAreStillThere_AllZero()
    {
        var window = Fold([Issue(1, 3, At(1))]).Projects.Single().Window;

        Assert.Equal(SixReasons, window.Reasons.Select(r => r.Reason));
        Assert.All(window.Reasons, r => Assert.Equal(0, r.Count));
    }

    [Fact]
    public void AStoredReasonOfNoneOfTheFive_CountsAsNone_SoTheSixStillAddUpToAsked()
    {
        var questions = new[] { Question(1, At(10, 1), reason: "feelings"), Question(2, At(10, 2), reason: "money") };

        var window = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window;

        Assert.Equal(2, window.Asked);
        Assert.Equal(1, window.Reasons.Single(r => r.Reason is null).Count);
        Assert.Equal(1, window.Reasons.Single(r => r.Reason == "money").Count);
        Assert.Equal(window.Asked, window.Reasons.Sum(r => r.Count));
    }

    [Fact]
    public void AQuestionAskedOutsideTheWindow_IsNotCountedByReason()
    {
        var questions = new[]
        {
            Question(1, At(9), reason: "money"),            // before the window
            Question(2, At(14), reason: "money"),           // at its end: the window is half open
            Question(3, At(11), reason: "user-sees"),
        };

        var window = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window;

        Assert.Equal(1, window.Asked);
        Assert.Equal([1, 0, 0, 0, 0, 0], window.Reasons.Select(r => r.Count));
    }

    [Fact]
    public void TheBoardRowsReasons_AreTheProjectsAdded()
    {
        var questions = new[]
        {
            Question(1, At(10, 1), reason: "money"),
            Question(2, At(10, 2), reason: "person-only", issue: 2),
            Question(3, At(10, 3), issue: 2),
            Question(4, At(10, 4), reason: "money", issue: 2),
        };

        var result = Fold([Issue(1, 3, At(1)), Issue(2, 3, At(1), key: "OPS")], questions, projects: [Ha, Ops]);

        Assert.Equal([0, 1, 0, 0, 0, 0], result.Projects[0].Window.Reasons.Select(r => r.Count));
        Assert.Equal([0, 1, 0, 0, 1, 1], result.Projects[1].Window.Reasons.Select(r => r.Count));
        Assert.Equal([0, 2, 0, 0, 1, 1], result.Board.Window.Reasons.Select(r => r.Count));
        Assert.Equal(result.Board.Window.Asked, result.Board.Window.Reasons.Sum(r => r.Count));
    }

    [Fact]
    public void ALapse_IsNoAnswer_AndHasNoWait()
    {
        var row = Fold([Issue(1, 3, At(1))], [Question(1, At(10, 15), lapsed: At(13))]).Projects.Single();

        Assert.Equal(0, row.Window.Answered);
        Assert.Equal(1, row.Window.Lapsed);
        Assert.Null(row.Window.MedianWaitSeconds);
        Assert.Empty(row.Window.AnsweredBy);
    }

    [Fact]
    public void AnAnswerWithNoKind_OrAKindNobodyKnows_IsCountedAsUnknown()
    {
        var questions = new[]
        {
            Question(1, At(10, 5), At(11), by: "old-hand", kind: null),
            Question(2, At(10, 6), At(11), by: "old-hand", kind: null),
            Question(3, At(10, 7), At(11), by: "odd", kind: "robot"),
        };

        var by = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window.AnsweredBy;

        Assert.Equal(
            [new DecisionsReport.ActorCount("old-hand", "unknown", 2), new DecisionsReport.ActorCount("odd", "unknown", 1)], by);
    }

    [Fact]
    public void Asked_Answered_AndLapsed_AreCountedByTheirOwnInstant_InsideTheWindow()
    {
        var questions = new[]
        {
            Question(1, At(9), At(10, 30), by: "ann", kind: "person"),   // asked before: not asked, but answered
            Question(2, At(13), At(14), by: "ann", kind: "person"),      // answered at the end: not in [start, end)
            Question(3, At(14)),                                         // asked at the end: not asked
        };

        var window = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window;

        Assert.Equal(1, window.Asked);
        Assert.Equal(1, window.Answered);
        Assert.Equal(90 * 60, window.MedianWaitSeconds);
    }

    [Fact]
    public void MedianAndNinetiethPercentile_AreOverTheAnsweredWaits()
    {
        var questions = Enumerable.Range(1, 10)
            .Select(i => Question(i, At(10), At(10, i), by: "ann", kind: "person"))
            .ToArray();

        var window = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window;

        Assert.Equal(10, window.Answered);
        Assert.Equal(330, window.MedianWaitSeconds);   // 5 and 6 minutes, averaged
        Assert.Equal(9 * 60, window.P90WaitSeconds);
    }

    [Fact]
    public void Settled_AndOverturned_AreCountedPerProject_AndAddedForTheBoard()
    {
        var questions = new[]
        {
            Question(1, At(10), settled: At(11)),
            Question(2, At(10), At(12), by: "ann", kind: "person", settled: At(11), overturned: At(12)),
            Question(3, At(10), settled: At(11)),
            Question(4, At(10), settled: At(11), issue: 2),
            Question(5, At(10), At(12), by: "ann", kind: "person", settled: At(11), overturned: At(12), issue: 2),
        };

        var result = Fold([Issue(1, 3, At(1)), Issue(2, 3, At(1), key: "OPS")], questions, projects: [Ha, Ops]);

        Assert.Equal(
            [(3, 1), (2, 1)], result.Projects.Select(r => (r.Window.Settled, r.Window.Overturned)));
        Assert.Equal((5, 2), (result.Board.Window.Settled, result.Board.Window.Overturned));
    }

    [Fact]
    public void Settled_IsCountedInsideTheWindow_AndAnOverturnAfterItStillCounts()
    {
        var questions = new[]
        {
            // Settled before the window and at its end: neither is counted, nor its overturn.
            Question(1, At(8), At(11), by: "ann", kind: "person", settled: At(9), overturned: At(11)),
            Question(2, At(8), settled: At(14), overturned: At(15)),
            // Settled at the start, overturned after the end.
            Question(3, At(8), settled: At(10), overturned: At(20)),
            // Overturned, and never settled by the clock.
            Question(4, At(10), At(11), by: "ann", kind: "person", overturned: At(11)),
        };

        var window = Fold([Issue(1, 3, At(1))], questions).Projects.Single().Window;

        Assert.Equal((1, 1), (window.Settled, window.Overturned));
    }

    // ---- pull requests ----

    [Fact]
    public void ApprovedByAPerson_AndByTheApproveHop_AreCountedApart()
    {
        var rows = new[] { Issue(1, 5, At(1), pr: true), Issue(2, 5, At(1), pr: true), Issue(3, 4, At(1), pr: true) };
        var moves = new[]
        {
            Move(1, 1, At(10, 10), 3, 4), Move(1, 2, At(11), 4, 5, "ann"),
            Move(2, 3, At(10, 20), 3, 4), Move(2, 4, At(12), 4, 5, "hatch-runner", ",\"preapproved\":true"),
            Move(3, 5, At(10, 10), 3, 4),
        };

        var row = Fold(rows, moves: moves, prs: [], projects: [Ha]).Projects.Single();

        Assert.Equal(2, row.Window.Approved);
        Assert.Equal(
            [new DecisionsReport.ActorCount("Hatch", "board", 1), new DecisionsReport.ActorCount("ann", "person", 1)],
            row.Window.ApprovedBy);

        // Issue 3 waits in review throughout; 1 waits 10:10-11:00 and 2 waits 10:20-12:00.
        Assert.Equal([2, 1, 1, 1], row.Steps.Select(s => s.PullRequests));
        Assert.Equal(3 * 3600 + 50 * 60, row.Steps[3].OldestWaitSeconds);   // issue 3, in review since 10:10, read at 14:00
    }

    [Fact]
    public void ANameFoundNowhere_IsCountedAsUnknown_AKeyAsKey()
    {
        var rows = new[] { Issue(1, 5, At(1), pr: true), Issue(2, 5, At(1), pr: true) };
        var moves = new[]
        {
            Move(1, 1, At(10, 10), 3, 4), Move(1, 2, At(11), 4, 5, "ghost"),
            Move(2, 3, At(10, 20), 3, 4), Move(2, 4, At(12), 4, 5, "deploy-key"),
        };

        var by = Fold(rows, moves: moves).Projects.Single().Window.ApprovedBy;

        Assert.Equal(
            [new DecisionsReport.ActorCount("deploy-key", "key", 1), new DecisionsReport.ActorCount("ghost", "unknown", 1)], by);
    }

    [Fact]
    public void OnlyAMoveOutOfReviewIntoAProtectedColumn_InsideTheWindow_IsAnApproval()
    {
        var rows = new[] { Issue(1, 6, At(1), pr: true), Issue(2, 6, At(1), pr: true), Issue(3, 5, At(1), pr: true) };
        var moves = new[]
        {
            Move(1, 1, At(10, 10), 4, 6, "ann"),            // review straight to done: not protected
            Move(2, 2, At(10, 20), 5, 6, "ann"),            // merge to done: not out of review
            Move(3, 3, At(9, 30), 4, 5, "ann"),             // before the window
            Move(3, 4, At(14), 5, 6, "ann"),                // at the end
        };

        Assert.Equal(0, Fold(rows, moves: moves).Projects.Single().Window.Approved);
    }

    [Fact]
    public void APullRequest_PreApprovedAtTheRead_IsNotWaiting()
    {
        var rows = new[] { Issue(1, 4, At(1), pr: true) };
        var moves = new[] { Move(1, 1, At(10, 10), 3, 4) };
        var levels = new[] { new BoardHealthReport.PreApprovalChange(1, 2, At(12, 30), PreApprovalLevels.NoneName, PreApprovalLevels.PreApprovedName) };

        var row = Fold(rows, moves: moves, levels: levels).Projects.Single();

        Assert.Equal([1, 1, 0, 0], row.Steps.Select(s => s.PullRequests));
    }

    // ---- limit, projects and the board ----

    [Fact]
    public void ALimit_IsCarriedOnItsProjectsRow_AndNotOnTheBoards()
    {
        var result = Fold(
            [Issue(1, 3, At(1))], projects: [new DecisionsReport.Project(1, "HA", 5), new DecisionsReport.Project(2, "OPS", null)]);

        Assert.Equal([5, null], result.Projects.Select(p => p.Limit));
        Assert.Null(result.Board.Limit);
        Assert.Null(result.Board.ProjectId);
        Assert.Null(result.Board.Key);
    }

    [Fact]
    public void Projects_AreInKeyOrder_AndTheBoardSumsThem()
    {
        var rows = new[] { Issue(1, 3, At(1)), Issue(2, 3, At(1), key: "OPS") };
        var questions = new[]
        {
            Question(1, At(10, 30), At(11, 30), by: "ann", kind: "person"),
            new FlowReport.Question(2, 2, At(10, 0), At(12, 0), null, "ann", "person"),
            new FlowReport.Question(2, 3, At(10, 5), null),
        };

        var result = Fold(rows, questions, projects: [Ops, Ha]);

        Assert.Equal(["HA", "OPS"], result.Projects.Select(p => p.Key));

        var ha = result.Projects[0];
        var ops = result.Projects[1];
        var board = result.Board;

        Assert.Equal(1, ha.Window.Asked);
        Assert.Equal(2, ops.Window.Asked);
        Assert.Equal(3, board.Window.Asked);
        Assert.Equal(2, board.Window.Answered);
        Assert.Equal([new DecisionsReport.ActorCount("ann", "person", 2)], board.Window.AnsweredBy);

        for (var k = 0; k < 4; k++)
        {
            Assert.Equal(ha.Steps[k].Questions + ops.Steps[k].Questions, board.Steps[k].Questions);
            Assert.Equal(
                new[] { ha.Steps[k].OldestWaitSeconds, ops.Steps[k].OldestWaitSeconds }.Max(), board.Steps[k].OldestWaitSeconds);
        }

        // The board's median is over every answered wait, not a sum of medians: 1h and 2h.
        Assert.Equal(5400, board.Window.MedianWaitSeconds);
    }

    [Fact]
    public void AnIssueOfAProjectNotAsked_CountsNothing()
    {
        var rows = new[] { Issue(1, 3, At(1)), Issue(2, 3, At(1), key: "OPS") };
        var questions = new[] { new FlowReport.Question(2, 1, At(10, 30), null) };

        var result = Fold(rows, questions, projects: [Ha]);

        Assert.Equal(0, result.Board.Window.Asked);
        Assert.All(result.Board.Steps, s => Assert.Equal(0, s.Questions));
    }

    // ---- the same count as the board health bars ----

    [Fact]
    public void AtTheInstantsBothRead_TheStepsEqualTheBoardHealthPastBarCounts()
    {
        // A 24-hour window is hourly bars, so the steps read at the bars' own instants.
        var now = At(12, 30);
        var axis = BoardHealthReport.AxisOf(24, now);

        var rows = new[]
        {
            Issue(1, 3, At(1, day: 30)),
            Issue(2, 4, At(1, day: 30), pr: true),
            Issue(3, 4, At(1, day: 30), pr: true),
            Issue(4, 5, At(1, day: 30), pr: true),
            Issue(5, 3, At(1, day: 30), key: "OPS"),
            Issue(6, 4, At(1, day: 30), key: "OPS", pr: true),
        };
        var moves = new[]
        {
            Move(2, 1, At(2, 20, day: 31), 3, 4),
            Move(3, 2, At(5, 0, day: 31), 3, 4),
            Move(4, 3, At(6, 0, day: 31), 3, 4), Move(4, 4, At(9, 0, day: 31), 4, 5),
            Move(6, 5, At(4, 40, day: 31), 3, 4),
        };
        var questions = new[]
        {
            new FlowReport.Question(1, 1, At(3, 10), At(8, 0)),
            new FlowReport.Question(1, 2, At(7, 30), null),
            new FlowReport.Question(1, 3, At(11, 0), null, At(11, 45)),
            new FlowReport.Question(5, 4, At(6, 5), null),
        };
        var prs = new[] { new BoardHealthReport.PullRequestChange(3, 6, At(7, 0), false, true) };
        var levels = new[]
        {
            new BoardHealthReport.PreApprovalChange(2, 7, At(10, 0), PreApprovalLevels.NoneName, PreApprovalLevels.PreApprovedName),
        };

        var board = Board();
        var health = BoardHealthReport.Fold(
            rows, moves, [], levels, prs, questions, board, 24, now, null, new HashSet<long>(), new Dictionary<int, long>(), null);
        var healthHa = BoardHealthReport.Fold(
            rows, moves, [], levels, prs, questions, board, 24, now, new HashSet<string> { "HA" }, new HashSet<long>(),
            new Dictionary<int, long>(), null);

        var result = DecisionsReport.Fold(rows, [Ha, Ops], moves, levels, prs, questions, board, Kinds, axis.From, now);

        Assert.Equal(24, result.Board.Steps.Count);
        Assert.Equal(health.Bars.Count, result.Board.Steps.Count);
        for (var k = 0; k < 24; k++)
        {
            Assert.Equal(health.Bars[k].Start, result.Board.Steps[k].Start);
            Assert.Equal(health.Bars[k].WaitingQuestions, result.Board.Steps[k].Questions);
            Assert.Equal(health.Bars[k].WaitingPullRequests, result.Board.Steps[k].PullRequests);
            Assert.Equal(health.Bars[k].OldestWaitSeconds, result.Board.Steps[k].OldestWaitSeconds);

            Assert.Equal(healthHa.Bars[k].WaitingQuestions, result.Projects[0].Steps[k].Questions);
            Assert.Equal(healthHa.Bars[k].WaitingPullRequests, result.Projects[0].Steps[k].PullRequests);
            Assert.Equal(healthHa.Bars[k].OldestWaitSeconds, result.Projects[0].Steps[k].OldestWaitSeconds);
        }

        // The comparison is not vacuous.
        Assert.True(result.Board.Steps.Any(s => s.Questions > 0));
        Assert.True(result.Board.Steps.Any(s => s.PullRequests > 0));
    }

    [Fact]
    public void PausedTime_IsLeftOutOfTheSteps_TheOldestAndTheAnswerWaits_AndNotTheCounts()
    {
        // Issues 1 and 3 are paused from 10:30 to 12:30; issue 2 never. Steps are read at 11, 12, 13 and 14.
        var rows = new[] { Issue(1, 3, At(1)), Issue(2, 3, At(1)), Issue(3, 4, At(10), pr: true) };
        var questions = new[]
        {
            Question(1, At(10), At(13), by: "ann", kind: "person"),
            Question(2, At(10)),
            Question(3, At(10), At(12), by: "ann", kind: "person", issue: 2),
        };
        var pauses = BoardHealthReport.PausesOf(
            new Dictionary<long, IReadOnlyList<(long Id, int? Priority)>> { [1] = [(1, null)], [3] = [(3, null)] },
            new[]
            {
                new PauseHistory.Change(1, 1, At(10, 30), null, PriorityLevels.Paused),
                new PauseHistory.Change(1, 2, At(12, 30), PriorityLevels.Paused, null),
                new PauseHistory.Change(3, 3, At(10, 30), null, PriorityLevels.Paused),
                new PauseHistory.Change(3, 4, At(12, 30), PriorityLevels.Paused, null),
            }.ToLookup(c => c.IssueId));

        var row = Fold(rows, questions, pauses: pauses).Projects.Single();

        Assert.Equal([1, 0, 1, 1], row.Steps.Select(s => s.Questions));
        Assert.Equal([0, 0, 1, 1], row.Steps.Select(s => s.PullRequests));
        Assert.Equal([3600L, null, 3600L, 7200L], row.Steps.Select(s => s.OldestWaitSeconds));
        Assert.Equal((3, 2, 0), (row.Window.Asked, row.Window.Answered, row.Window.Lapsed));
        Assert.Equal(5400, row.Window.MedianWaitSeconds);   // an hour of the first one's three, and two hours
        Assert.Equal(7200, row.Window.P90WaitSeconds);
    }

}
