using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/reports/decisions</c>: the window read, folded by
/// <see cref="DecisionsReport"/> and answered as a <see cref="DecisionsOwedDto"/>,
/// wired against the in-memory database.
/// </summary>
public class ReportsControllerDecisionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required ReportsController Reports { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherId { get; init; }
        public required Dictionary<string, int> Status { get; init; }

        /// <summary>The same controller as a caller who sees only these projects.</summary>
        public ReportsController ReportsSeeing(params int[] projectIds)
        {
            var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
            {
                Current = new VisibleProjects(false, projectIds.ToHashSet()),
            };
            return new ReportsController(
                new HatchContext(Options, scope), Actors, TestClaims.With(), new FakeTimeProvider(Now));
        }
    }

    /// <summary>
    /// Two board projects and a board of six columns: backlog, todo, doing, review,
    /// a protected merge column, terminal, and a deferred one. Review is where a pull request waits.
    /// </summary>
    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now, DecisionsLimit = 3 };
        var other = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        var statuses = new[]
        {
            new EfHatchStatus { Name = "backlog", SortOrder = 10 },
            new EfHatchStatus { Name = "todo", SortOrder = 20 },
            new EfHatchStatus { Name = "doing", SortOrder = 30 },
            new EfHatchStatus { Name = "review", SortOrder = 40 },
            new EfHatchStatus { Name = "merge", SortOrder = 50, IsProtected = true },
            new EfHatchStatus { Name = "done", SortOrder = 60, IsTerminal = true },
            new EfHatchStatus { Name = "parked", SortOrder = 70, IsDeferred = true },
        };
        db.AddRange(project, other);
        db.AddRange(statuses);
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();
        actors.AddPerson("ann");
        actors.Live.Add(new Actor(ActorKind.Key, Guid.NewGuid(), "deploy-key"));

        return new Harness
        {
            Options = options,
            Db = db,
            Actors = actors,
            Reports = new ReportsController(db, actors, TestClaims.With(), new FakeTimeProvider(Now)),
            ProjectId = project.Id,
            OtherId = other.Id,
            Status = statuses.ToDictionary(s => s.Name, s => s.Id),
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static async Task<EfHatchIssue> AddIssueAsync(Harness h, int projectId, string status = "doing")
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == projectId) + 1,
            Type = "task", Title = "task", Description = "", StatusId = h.Status[status], Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60),
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task<EfHatchComment> AskAsync(Harness h, EfHatchIssue issue, DateTimeOffset at)
    {
        var question = new EfHatchComment
        {
            IssueId = issue.Id, Author = "hatch-agent", Body = "which way?", Kind = EfHatchComment.Question, CreatedAt = at,
        };
        h.Db.Comments.Add(question);
        await h.Db.SaveChangesAsync();
        return question;
    }

    private static async Task AnswerAsync(
        Harness h, EfHatchIssue issue, EfHatchComment question, DateTimeOffset at, string author, string? kind, bool lapsed = false)
    {
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = author, AuthorKind = kind, Body = "that way", Kind = EfHatchComment.Answer,
            AnswersId = question.Id, CreatedAt = at,
        });
        if (lapsed)
        {
            h.Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "Hatch", Kind = EfHatchIssueEvent.Answered, At = at,
                Payload = $"{{\"questionId\":{question.Id},\"lapsed\":true}}",
            });
        }

        await h.Db.SaveChangesAsync();
    }

    private static async Task MoveAsync(
        Harness h, long issueId, string from, string to, DateTimeOffset at, string actor = "ann", string? extra = null)
    {
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId, Actor = actor, Kind = EfHatchIssueEvent.StatusChanged, At = at,
            Payload = $"{{\"from\":\"{from}\",\"to\":\"{to}\",\"fromId\":{h.Status[from]},\"toId\":{h.Status[to]}{extra}}}",
        });
        await h.Db.SaveChangesAsync();
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Reports.GetDecisions(from, to, null, default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetDecisions(Now.ToString("o"), Now.AddDays(-1).ToString("o"), null, default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    [Fact]
    public async Task ARangeOfMoreThanAThousandSteps_IsRefused_BeforeAnythingIsRead()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetDecisions(Now.AddDays(-1500).ToString("o"), Now.ToString("o"), null, default);

        Assert.Equal(
            $"1500 steps is more than the {WorkLogController.MaxBuckets} this answers in - ask for a shorter range",
            Refusal(result));
    }

    [Fact]
    public async Task ARangeOfExactlyAThousandSteps_IsAnswered()
    {
        var h = await NewAsync();

        var decisions = Value(await h.Reports.GetDecisions(Now.AddDays(-1000).ToString("o"), Now.ToString("o"), null, default));

        Assert.Equal(1000, decisions.Board.Steps.Count);
    }

    [Fact]
    public void TheRoute_AcceptsAKey()
    {
        var guard = typeof(ReportsController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
    }

    // ---- The answer ----

    [Fact]
    public async Task WithNoBounds_TheWindowIsSevenDays_InDailySteps()
    {
        var h = await NewAsync();

        var decisions = Value(await h.Reports.GetDecisions(null, null, null, default));

        Assert.Equal(Now.AddDays(-7), decisions.From);
        Assert.Equal(Now, decisions.To);
        Assert.Equal(1440, decisions.StepMinutes);
        Assert.Equal(7, decisions.Board.Steps.Count);
    }

    [Fact]
    public async Task TheWindow_CountsWhoAnsweredAndApproved_PerProject_AndForTheBoard()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.ProjectId);

        var byPerson = await AskAsync(h, issue, Now.AddDays(-3));
        await AnswerAsync(h, issue, byPerson, Now.AddDays(-3).AddHours(2), "ann", ActorKind.Person);
        var byKey = await AskAsync(h, issue, Now.AddDays(-2));
        await AnswerAsync(h, issue, byKey, Now.AddDays(-2).AddHours(4), "deploy-key", ActorKind.Key);
        var lapsed = await AskAsync(h, issue, Now.AddDays(-1));
        await AnswerAsync(h, issue, lapsed, Now.AddDays(-1).AddHours(1), "Hatch", null, lapsed: true);
        await AskAsync(h, issue, Now.AddHours(-5));   // still open at the end

        var byHand = await AddIssueAsync(h, h.ProjectId, "merge");
        await MoveAsync(h, byHand.Id, "doing", "review", Now.AddDays(-4));
        await MoveAsync(h, byHand.Id, "review", "merge", Now.AddDays(-3), "ann");
        var byHop = await AddIssueAsync(h, h.ProjectId, "merge");
        await MoveAsync(h, byHop.Id, "doing", "review", Now.AddDays(-4));
        await MoveAsync(h, byHop.Id, "review", "merge", Now.AddDays(-2), "hatch-loop", ",\"preapproved\":true");
        var waiting = await AddIssueAsync(h, h.ProjectId, "review");
        waiting.PullRequestUrl = "https://forge.example/owner/repo/pull/1";
        await MoveAsync(h, waiting.Id, "doing", "review", Now.AddDays(-1));

        var decisions = Value(await h.Reports.GetDecisions(null, null, null, default));

        var aer = decisions.Projects.Single(p => p.Key == "AER");
        Assert.Equal(h.ProjectId, aer.ProjectId);
        Assert.Equal(3, aer.Limit);
        Assert.Equal(4, aer.Window.Asked);
        Assert.Equal(2, aer.Window.Answered);
        Assert.Equal(1, aer.Window.Lapsed);
        Assert.Equal(3 * 3600, aer.Window.MedianWaitSeconds);   // 2h and 4h
        Assert.Equal(
            [new DecisionActorDto("ann", "person", 1), new DecisionActorDto("deploy-key", "key", 1)], aer.Window.AnsweredBy);
        Assert.Equal(2, aer.Window.Approved);
        Assert.Equal([new DecisionActorDto("Hatch", "board", 1), new DecisionActorDto("ann", "person", 1)], aer.Window.ApprovedBy);

        var last = aer.Steps[^1];
        Assert.Equal(Now, last.End);
        Assert.Equal(1, last.Questions);
        Assert.Equal(1, last.PullRequests);
        Assert.Equal(Now.AddDays(-1), Now - TimeSpan.FromSeconds(last.OldestWaitSeconds!.Value));

        var ops = decisions.Projects.Single(p => p.Key == "OPS");
        Assert.Null(ops.Limit);
        Assert.Equal(0, ops.Window.Asked);

        Assert.Null(decisions.Board.ProjectId);
        Assert.Null(decisions.Board.Key);
        Assert.Null(decisions.Board.Limit);
        Assert.Equal(4, decisions.Board.Window.Asked);
        Assert.Equal(2, decisions.Board.Window.Approved);
    }

    [Fact]
    public async Task SettledAndOverturned_AreReadThroughTheRoute()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.ProjectId);
        for (var i = 0; i < 3; i++)
        {
            var question = await AskAsync(h, issue, Now.AddDays(-3));
            question.SettledAt = Now.AddDays(-2);
            if (i == 0) question.OverturnedAt = Now.AddDays(-1);
        }

        await h.Db.SaveChangesAsync();

        var decisions = Value(await h.Reports.GetDecisions(null, null, null, default));

        var row = decisions.Projects.Single(p => p.Key == "AER").Window;
        Assert.Equal((3, 1), (row.Settled, row.Overturned));
        Assert.Equal((3, 1), (decisions.Board.Window.Settled, decisions.Board.Window.Overturned));
    }

    [Fact]
    public async Task ReasonsAsked_AreReadThroughTheRoute_ForAProjectAndTheBoard()
    {
        var h = await NewAsync();
        var aer = await AddIssueAsync(h, h.ProjectId);
        var ops = await AddIssueAsync(h, h.OtherId);
        foreach (var (issue, reason) in new (EfHatchIssue, string?)[]
                 { (aer, "money"), (aer, "money"), (aer, null), (ops, "person-only"), (ops, "user-sees") })
            (await AskAsync(h, issue, Now.AddDays(-1))).Reason = reason;

        await h.Db.SaveChangesAsync();

        var decisions = Value(await h.Reports.GetDecisions(null, null, null, default));

        string?[] order = [.. QuestionReasons.All, null];
        var project = decisions.Projects.Single(p => p.Key == "AER").Window;
        Assert.Equal(order, project.Reasons.Select(r => r.Reason));
        Assert.Equal([0, 2, 0, 0, 0, 1], project.Reasons.Select(r => r.Count));
        Assert.Equal(project.Asked, project.Reasons.Sum(r => r.Count));

        var board = decisions.Board.Window;
        Assert.Equal([1, 2, 0, 0, 1, 1], board.Reasons.Select(r => r.Count));
        Assert.Equal(board.Asked, board.Reasons.Sum(r => r.Count));
    }

    [Fact]
    public async Task ProjectsAreInKeyOrder_AndProjectId_NarrowsThemAndTheBoard()
    {
        var h = await NewAsync();
        var aer = await AddIssueAsync(h, h.ProjectId);
        var ops = await AddIssueAsync(h, h.OtherId);
        await AskAsync(h, aer, Now.AddDays(-1));
        await AskAsync(h, ops, Now.AddDays(-1));

        var both = Value(await h.Reports.GetDecisions(null, null, null, default));
        Assert.Equal(["AER", "OPS"], both.Projects.Select(p => p.Key));
        Assert.Equal(2, both.Board.Window.Asked);

        var narrowed = Value(await h.Reports.GetDecisions(null, null, [h.OtherId, h.OtherId], default));
        Assert.Equal("OPS", Assert.Single(narrowed.Projects).Key);
        Assert.Equal(1, narrowed.Board.Window.Asked);
    }

    [Fact]
    public async Task AnUnknownProjectId_ContributesNothing_AndIsNotRefused()
    {
        var h = await NewAsync();
        await AskAsync(h, await AddIssueAsync(h, h.ProjectId), Now.AddDays(-1));

        var decisions = Value(await h.Reports.GetDecisions(null, null, [999_999], default));

        Assert.Empty(decisions.Projects);
        Assert.Equal(0, decisions.Board.Window.Asked);
    }

    [Fact]
    public async Task AProjectOutsideTheCallersScope_IsAbsent_AndItsDecisionsCountNothing()
    {
        var h = await NewAsync();
        await AskAsync(h, await AddIssueAsync(h, h.ProjectId), Now.AddDays(-1));
        await AskAsync(h, await AddIssueAsync(h, h.OtherId), Now.AddDays(-1));

        var decisions = Value(await h.ReportsSeeing(h.ProjectId).GetDecisions(null, null, null, default));

        Assert.Equal("AER", Assert.Single(decisions.Projects).Key);
        Assert.Equal(1, decisions.Board.Window.Asked);

        var asked = Value(await h.ReportsSeeing(h.ProjectId).GetDecisions(null, null, [h.OtherId], default));
        Assert.Empty(asked.Projects);
        Assert.Equal(0, asked.Board.Window.Asked);
    }

    [Fact]
    public async Task TimeAnIssueWasPaused_IsReadFromItsTrail_AndLeftOut()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.ProjectId);
        await AskAsync(h, issue, Now.AddDays(-3));
        foreach (var (at, from, to) in new[] { (Now.AddDays(-2), "inherit", "paused"), (Now.AddDays(-1), "paused", "inherit") })
        {
            h.Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "ann", Kind = EfHatchIssueEvent.PriorityChanged, At = at,
                Payload = $"{{\"from\":\"{from}\",\"to\":\"{to}\"}}",
            });
        }
        await h.Db.SaveChangesAsync();

        var steps = Value(await h.Reports.GetDecisions(null, null, null, default)).Board.Steps;

        // Read two days ago, a day ago and now.
        Assert.Equal([0, 1, 1], steps.TakeLast(3).Select(s => s.Questions));
        Assert.Equal([null, 86400L, 2 * 86400L], steps.TakeLast(3).Select(s => s.OldestWaitSeconds));
    }

}
