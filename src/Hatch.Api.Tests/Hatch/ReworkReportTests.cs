using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The rework fold: tickets done, the sessions they took, errored sessions that
/// spent nothing, and the pull-request half - over a window and the one before it,
/// with no clock and no database.
/// </summary>
public class ReworkReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Day(int n) => Now.AddDays(n);

    // First column 1, two active 2 and 3, review 4, a column past review 5, terminal 6, deferred 7.
    private static List<EfHatchStatus> Board() =>
    [
        new() { Id = 1, Name = "backlog", SortOrder = 10 },
        new() { Id = 2, Name = "todo", SortOrder = 20 },
        new() { Id = 3, Name = "doing", SortOrder = 30 },
        new() { Id = 4, Name = "review", SortOrder = 40 },
        new() { Id = 5, Name = "approved", SortOrder = 45, IsProtected = true },
        new() { Id = 6, Name = "done", SortOrder = 50, IsTerminal = true },
        new() { Id = 7, Name = "parked", SortOrder = 60, IsDeferred = true },
    ];

    private static TimelineReport.Row Issue(
        long id, string type = "task", long? parent = null, int project = 1, string key = "HA", int status = 2, DateTimeOffset? createdAt = null) =>
        new(id, parent, project, key, (int)id, type, status, id, createdAt ?? Day(-100), "ann");

    private static string NameOf(int id) => Board().Single(s => s.Id == id).Name;

    private static FlowReport.Event Move(long issue, long eventId, DateTimeOffset at, int from, int to, string? extra = null) =>
        new(issue, eventId, EfHatchIssueEvent.StatusChanged, at,
            $"{{\"from\":\"{NameOf(from)}\",\"to\":\"{NameOf(to)}\",\"fromId\":{from},\"toId\":{to}{extra}}}");

    private static FlowReport.Event Done(long issue, long eventId, DateTimeOffset at) => Move(issue, eventId, at, 5, 6);

    private static FlowReport.Event Merged(long issue, long eventId, DateTimeOffset at, string? extra = null) =>
        Move(issue, eventId, at, 4, 5, ",\"merged\":true" + extra);

    private static FlowReport.Event Build(long issue, long eventId, DateTimeOffset at, string sha) =>
        new(issue, eventId, EfHatchIssueEvent.BuildCheckChanged, at,
            $"{{\"remote\":\"r\",\"from\":null,\"to\":{{\"verdict\":\"passing\",\"sha\":\"{sha}\",\"failing\":[]}}}}");

    private static FlowReport.Event MergeCheck(long issue, long eventId, DateTimeOffset at, string verdict) =>
        new(issue, eventId, EfHatchIssueEvent.MergeCheckChanged, at,
            $"{{\"remote\":\"r\",\"from\":null,\"to\":{{\"verdict\":\"{verdict}\",\"files\":[]}}}}");

    private static ReworkReport.Session Session(
        long issue, DateTimeOffset? endedAt = null, bool error = false, long tokens = 100, decimal? cost = 1m, int? playbookFrom = 3) =>
        new(issue, endedAt ?? Day(-1), error, tokens, cost, playbookFrom);

    private static readonly ReworkReport.Project Ha = new(1, "HA", false);

    private static ReworkReport.Result Fold(
        TimelineReport.Row[] rows, FlowReport.Event[]? events = null, ReworkReport.Session[]? sessions = null,
        ReworkReport.Project[]? projects = null, DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        ReworkReport.Fold(rows, projects ?? [Ha], events ?? [], sessions ?? [], Board(), from ?? Day(-7), to ?? Day(0));

    private static ReworkReport.Row Row(ReworkReport.Result r, string key) => r.Projects.Single(p => p.Key == key);

    // ---- The windows ----

    [Fact]
    public void ThePreviousWindow_IsAsLongAsTheWindow_AndEndsWhereItBegins()
    {
        var result = Fold([Issue(1)]);

        Assert.Equal(Day(-14), result.PreviousFrom);
        Assert.Equal(Day(-7), result.PreviousTo);
        Assert.Equal(Day(-7), result.From);
    }

    [Fact]
    public void ThePreviousWindow_IsClampedAtTheFirstIssue()
    {
        var result = Fold([Issue(1, createdAt: Day(-10))]);

        Assert.Equal(Day(-10), result.PreviousFrom);
        Assert.Equal(Day(-7), result.PreviousTo);
    }

    [Fact]
    public void TheWindowItself_IsNotClamped()
    {
        var result = Fold([Issue(1, createdAt: Day(-3))]);

        Assert.Equal(Day(-7), result.From);
        Assert.Equal(Day(-7), result.PreviousFrom);
    }

    [Fact]
    public void WithNoIssues_NothingIsClamped()
    {
        var result = Fold([]);

        Assert.Equal(Day(-14), result.PreviousFrom);
    }

    // ---- Tickets done ----

    [Fact]
    public void ATicketDone_CountsWithEverySessionItEverHad_AndSessionsPerTicketIsTheirRatio()
    {
        var result = Fold(
            [Issue(1), Issue(2)],
            [Done(1, 10, Day(-2)), Done(2, 11, Day(-3))],
            [Session(1), Session(1, Day(-40)), Session(1, Day(-20)), Session(2)]);

        var current = Row(result, "HA").Current;
        Assert.Equal(2, current.TicketsDone);
        Assert.Equal(4, current.SessionsOnDone);
        Assert.Equal(2.0, current.SessionsPerTicketDone);
        Assert.Equal(2, result.Board.Current.TicketsDone);
        Assert.Equal(4, result.Board.Current.SessionsOnDone);
    }

    [Fact]
    public void WhereNoTicketIsDone_TheRatioIsNull()
    {
        var result = Fold([Issue(1)], [], [Session(1)]);

        var current = Row(result, "HA").Current;
        Assert.Equal(0, current.TicketsDone);
        Assert.Null(current.SessionsPerTicketDone);
    }

    [Fact]
    public void ASessionOnAnEpic_IsNotCountedAsADoneTicketsOwn()
    {
        var result = Fold(
            [Issue(1, "epic", status: 6), Issue(2, parent: 1)],
            [Done(1, 10, Day(-2)), Done(2, 11, Day(-2))],
            [Session(1), Session(1), Session(2)]);

        var current = Row(result, "HA").Current;
        Assert.Equal(1, current.TicketsDone);
        Assert.Equal(1, current.SessionsOnDone);
    }

    [Fact]
    public void ATicketWithChildren_IsNotALeaf_AndSoIsNotDone()
    {
        var result = Fold(
            [Issue(1, "story"), Issue(2, parent: 1)],
            [Done(1, 10, Day(-2))]);

        Assert.Equal(0, Row(result, "HA").Current.TicketsDone);
    }

    [Fact]
    public void AReopenedTicket_IsDoneAtItsFirstTerminalEntry_NotItsLast()
    {
        // Done in the previous window, reopened, done again in this one.
        var result = Fold(
            [Issue(1)],
            [Done(1, 10, Day(-10)), Move(1, 11, Day(-5), 6, 3), Done(1, 12, Day(-2))]);

        Assert.Equal(0, Row(result, "HA").Current.TicketsDone);
        Assert.Equal(1, Row(result, "HA").Previous.TicketsDone);
    }

    [Fact]
    public void ATicketDoneInThePreviousWindow_LandsThere()
    {
        var result = Fold(
            [Issue(1)], [Done(1, 10, Day(-9))], [Session(1), Session(1)]);

        var row = Row(result, "HA");
        Assert.Equal(0, row.Current.TicketsDone);
        Assert.Equal(1, row.Previous.TicketsDone);
        Assert.Equal(2, row.Previous.SessionsOnDone);
        Assert.Equal(2.0, row.Previous.SessionsPerTicketDone);
    }

    [Fact]
    public void TheWindow_IsHalfOpen()
    {
        var result = Fold(
            [Issue(1), Issue(2)], [Done(1, 10, Day(-7)), Done(2, 11, Day(0))]);

        Assert.Equal(1, Row(result, "HA").Current.TicketsDone);
        Assert.Equal(0, Row(result, "HA").Previous.TicketsDone);
    }

    // ---- Errored, spent nothing ----

    [Fact]
    public void AnErroredSessionWithNoTokens_Counts_OnAnyIssue_IncludingAnEpic()
    {
        var result = Fold(
            [Issue(1, "epic"), Issue(2)],
            sessions:
            [
                Session(1, error: true, tokens: 0), Session(2, error: true, tokens: 0),
                Session(2, error: true, tokens: 0), Session(2, error: true, tokens: 0, endedAt: Day(-9)),
            ]);

        var row = Row(result, "HA");
        Assert.Equal(3, row.Current.ErroredNoSpend);
        Assert.Equal([new ReworkReport.ErroredTicket("HA-2", 2), new ReworkReport.ErroredTicket("HA-1", 1)], row.Current.ErroredNoSpendTop);
        Assert.Equal(1, row.Previous.ErroredNoSpend);
    }

    [Fact]
    public void AnErroredSessionWithTokens_IsNotCountedAsSpendingNothing()
    {
        var result = Fold([Issue(1)], sessions: [Session(1, error: true, tokens: 1), Session(1, error: false, tokens: 0)]);

        Assert.Equal(0, Row(result, "HA").Current.ErroredNoSpend);
        Assert.Empty(Row(result, "HA").Current.ErroredNoSpendTop);
    }

    [Fact]
    public void TheTopOfTheErrored_IsThree_MostFirst_TiesByKey()
    {
        var result = Fold(
            [Issue(1), Issue(2), Issue(3), Issue(4)],
            sessions:
            [
                Session(4, error: true, tokens: 0), Session(3, error: true, tokens: 0), Session(2, error: true, tokens: 0),
                Session(1, error: true, tokens: 0), Session(4, error: true, tokens: 0),
            ]);

        var row = Row(result, "HA");
        Assert.Equal(5, row.Current.ErroredNoSpend);
        Assert.Equal(["HA-4", "HA-1", "HA-2"], row.Current.ErroredNoSpendTop.Select(e => e.Key));
    }

    // ---- Pull requests ----

    [Fact]
    public void APullRequestMerged_CountsItsFixUpSessions_Cost_Builds_AndConflicts()
    {
        var result = Fold(
            [Issue(1), Issue(2)],
            [
                Build(1, 5, Day(-4), "a"), Build(1, 6, Day(-3), "b"), Build(1, 7, Day(-3), "a"),
                MergeCheck(1, 8, Day(-3), "conflicted"), MergeCheck(1, 9, Day(-3), "clean"), MergeCheck(1, 10, Day(-2), "conflicted"),
                Merged(1, 11, Day(-2)),
                Build(1, 12, Day(-1), "c"), MergeCheck(1, 13, Day(-1), "conflicted"),
                Merged(2, 14, Day(-2)),
            ],
            [
                Session(1, playbookFrom: 3, cost: 9m), // the work itself: not a fix-up
                Session(1, playbookFrom: 4, cost: 2m), Session(1, playbookFrom: 5, cost: null), Session(1, playbookFrom: null, cost: 7m),
                Session(2, playbookFrom: 4, cost: 1m),
            ]);

        var pr = Row(result, "HA").Current.PullRequests!;
        Assert.Equal(2, pr.Merged);
        Assert.Equal(3, pr.FixUpSessions);
        Assert.Equal(3m, pr.FixUpCostUsd);
        Assert.Equal(1, pr.FixUpUnpriced);
        Assert.Equal(2, pr.Builds);
        Assert.Equal(2, pr.Conflicts);
        Assert.Equal(1.5, pr.FixUpSessionsPerPullRequest);
        Assert.Equal(1.5m, pr.FixUpCostUsdPerPullRequest);
        Assert.Equal(1.0, pr.BuildsPerPullRequest);
        Assert.Equal(1.0, pr.ConflictsPerPullRequest);
    }

    [Fact]
    public void WhereNoneMerged_ThePerPullRequestFiguresAreNull_NotZero()
    {
        var result = Fold([Issue(1)]);

        var pr = Row(result, "HA").Current.PullRequests!;
        Assert.Equal(0, pr.Merged);
        Assert.Null(pr.FixUpSessionsPerPullRequest);
        Assert.Null(pr.FixUpCostUsdPerPullRequest);
        Assert.Null(pr.BuildsPerPullRequest);
        Assert.Null(pr.ConflictsPerPullRequest);
    }

    [Fact]
    public void ATrunkProject_ReadsNoPullRequests_WhileItsTicketsDoneStillCount()
    {
        var trunk = new ReworkReport.Project(1, "HA", true);
        var result = Fold(
            [Issue(1)], [Merged(1, 10, Day(-2)), Done(1, 11, Day(-2))], [Session(1, playbookFrom: 4)], [trunk]);

        var current = Row(result, "HA").Current;
        Assert.Null(current.PullRequests);
        Assert.Equal(1, current.TicketsDone);
        Assert.Null(result.Board.Current.PullRequests);
        Assert.Equal(1, result.Board.Current.TicketsDone);
    }

    [Fact]
    public void ATaskCarriedInWithAStorysMerge_IsNoPullRequestOfItsOwn()
    {
        var result = Fold(
            [Issue(1)], [Merged(1, 10, Day(-2), ",\"with\":\"HA-9\"")], [Session(1, playbookFrom: 4)]);

        Assert.Equal(0, Row(result, "HA").Current.PullRequests!.Merged);
        Assert.Equal(0, Row(result, "HA").Current.PullRequests!.FixUpSessions);
    }

    [Fact]
    public void ASecondMergeMark_CountsNothing()
    {
        var result = Fold(
            [Issue(1)],
            [Merged(1, 10, Day(-2)), Merged(1, 11, Day(-1)), Build(1, 12, Day(-1), "late")],
            [Session(1, playbookFrom: 4)]);

        var pr = Row(result, "HA").Current.PullRequests!;
        Assert.Equal(1, pr.Merged);
        Assert.Equal(1, pr.FixUpSessions);
        Assert.Equal(0, pr.Builds);
    }

    [Fact]
    public void AMergeInThePreviousWindow_LandsThere()
    {
        var result = Fold([Issue(1)], [Merged(1, 10, Day(-10))], [Session(1, playbookFrom: 4)]);

        var row = Row(result, "HA");
        Assert.Equal(0, row.Current.PullRequests!.Merged);
        Assert.Equal(1, row.Previous.PullRequests!.Merged);
        Assert.Equal(1, row.Previous.PullRequests!.FixUpSessions);
    }

    // ---- The rows ----

    [Fact]
    public void TheRows_AreInKeyOrder_AndTheBoardSumsThem()
    {
        var result = Fold(
            [Issue(1, project: 1, key: "HA"), Issue(2, project: 2, key: "AER"), Issue(3, project: 2, key: "AER")],
            [Done(1, 10, Day(-2)), Done(2, 11, Day(-2)), Merged(2, 12, Day(-2)), Done(3, 13, Day(-9))],
            [Session(1), Session(2), Session(2, error: true, tokens: 0), Session(2, playbookFrom: 4, cost: 4m)],
            [Ha, new ReworkReport.Project(2, "AER", false)]);

        Assert.Equal(["AER", "HA"], result.Projects.Select(p => p.Key));
        Assert.Equal(2, result.Board.Current.TicketsDone);
        Assert.Equal(1, result.Board.Previous.TicketsDone);
        Assert.Equal(4, result.Board.Current.SessionsOnDone);
        Assert.Equal(1, result.Board.Current.ErroredNoSpend);
        Assert.Null(result.Board.ProjectId);
        Assert.Null(result.Board.Key);
    }

    [Fact]
    public void TheBoardsPullRequests_SumOnlyThePullRequestProjects_AndAreNullWhereThereAreNone()
    {
        var trunk = new ReworkReport.Project(2, "AER", true);
        var mixed = Fold(
            [Issue(1), Issue(2, project: 2, key: "AER")],
            [Merged(1, 10, Day(-2)), Merged(2, 11, Day(-2))], [Session(1, playbookFrom: 4), Session(2, playbookFrom: 4)],
            [Ha, trunk]);

        Assert.Equal(1, mixed.Board.Current.PullRequests!.Merged);
        Assert.Equal(1, mixed.Board.Current.PullRequests!.FixUpSessions);

        var onlyTrunk = Fold([Issue(2, project: 2, key: "AER")], projects: [trunk]);
        Assert.Null(onlyTrunk.Board.Current.PullRequests);
    }

    [Fact]
    public void AnIssueOfAProjectNotInTheAnswer_CountsNothing()
    {
        var result = Fold(
            [Issue(1), Issue(2, project: 2, key: "OPS")],
            [Done(1, 10, Day(-2)), Done(2, 11, Day(-2))], [Session(2, error: true, tokens: 0)]);

        Assert.Equal(1, result.Board.Current.TicketsDone);
        Assert.Equal(0, result.Board.Current.ErroredNoSpend);
    }
}
