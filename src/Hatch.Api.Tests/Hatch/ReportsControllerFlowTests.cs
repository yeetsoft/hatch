using System.Reflection;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/reports/flow</c>: the whole trail loaded, folded by
/// <see cref="FlowReport"/> and answered as a <see cref="FlowDto"/>, wired
/// against the in-memory database.
/// </summary>
public class ReportsControllerFlowTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required ReportsController Reports { get; init; }
        public required int ProjectId { get; init; }
        public required Dictionary<string, int> Status { get; init; }
    }

    /// <summary>One project, and a board of five columns: first, two active, terminal, deferred.</summary>
    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var statuses = new[]
        {
            new EfHatchStatus { Name = "backlog", SortOrder = 10 },
            new EfHatchStatus { Name = "todo", SortOrder = 20 },
            new EfHatchStatus { Name = "doing", SortOrder = 30 },
            new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true },
            new EfHatchStatus { Name = "parked", SortOrder = 50, IsDeferred = true },
        };
        db.Add(project);
        db.AddRange(statuses);
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db,
            Reports = new ReportsController(
                db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
            ProjectId = project.Id,
            Status = statuses.ToDictionary(s => s.Name, s => s.Id),
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static async Task<EfHatchIssue> AddIssueAsync(
        Harness h, int statusId, DateTimeOffset createdAt, int? projectId = null, string type = "task", int category = Categories.None)
    {
        var project = projectId ?? h.ProjectId;
        var issue = new EfHatchIssue
        {
            ProjectId = project,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == project) + 1,
            Type = type, Title = type, Description = "", StatusId = statusId, Rank = 1024,
            CreatedBy = "ann", CreatedAt = createdAt, UpdatedAt = createdAt, Category = category,
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task<int> AddProjectAsync(Harness h, string key)
    {
        var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
        h.Db.Projects.Add(project);
        await h.Db.SaveChangesAsync();
        return project.Id;
    }

    private static async Task EventAsync(Harness h, long issueId, string kind, string payload, int daysAgo)
    {
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId, Actor = "ann", Kind = kind, Payload = payload, At = Now.AddDays(-daysAgo),
        });
        await h.Db.SaveChangesAsync();
    }

    private static Task MoveAsync(Harness h, long issueId, string from, string to, int daysAgo) =>
        EventAsync(h, issueId, EfHatchIssueEvent.StatusChanged,
            $"{{\"from\":\"{from}\",\"to\":\"{to}\",\"fromId\":{h.Status[from]},\"toId\":{h.Status[to]}}}", daysAgo);

    // ---- Paused time ----

    [Fact]
    public async Task AStayPausedFromEntryToExit_IsLeftAndNotDwelled()
    {
        var h = await NewAsync();
        foreach (var paused in new[] { true, false })
        {
            var issue = await AddIssueAsync(h, h.Status["done"], Now.AddDays(-30));
            await MoveAsync(h, issue.Id, "todo", "doing", daysAgo: 10);
            await MoveAsync(h, issue.Id, "doing", "done", daysAgo: 8);
            if (!paused) continue;

            await EventAsync(h, issue.Id, EfHatchIssueEvent.PriorityChanged, """{"from":"inherit","to":"paused"}""", daysAgo: 10);
            await EventAsync(h, issue.Id, EfHatchIssueEvent.PriorityChanged, """{"from":"paused","to":"inherit"}""", daysAgo: 8);
        }

        var doing = Value(await h.Reports.GetFlow(null, null, null, null, default))
            .Columns.Single(c => c.StatusId == h.Status["doing"]);

        Assert.Equal((2, 1), (doing.Left, doing.Dwelled));
        Assert.Equal(2 * 86_400, doing.MedianDwellSeconds);
    }

    [Fact]
    public async Task AStayInAProjectPausedFromEntryToExit_IsLeftAndNotDwelled()
    {
        var h = await NewAsync();
        var held = await AddProjectAsync(h, "HLD");
        foreach (var inHeld in new[] { true, false })
        {
            var issue = await AddIssueAsync(h, h.Status["done"], Now.AddDays(-30), inHeld ? held : null);
            await MoveAsync(h, issue.Id, "todo", "doing", daysAgo: 10);
            await MoveAsync(h, issue.Id, "doing", "done", daysAgo: 8);
        }

        // Paused from the day the stays began until the day they ended, recorded by the unpause alone.
        h.Db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = held, Actor = "ann", Kind = EfHatchProjectEvent.PriorityChanged, At = Now.AddDays(-8),
            Payload = System.Text.Json.JsonSerializer.Serialize(
                new { from = ProjectPriorities.Paused, to = ProjectPriorities.Normal, since = Now.AddDays(-10) }),
        });
        await h.Db.SaveChangesAsync();

        var doing = Value(await h.Reports.GetFlow(null, null, null, null, default))
            .Columns.Single(c => c.StatusId == h.Status["doing"]);

        Assert.Equal((2, 1), (doing.Left, doing.Dwelled));
        Assert.Equal(2 * 86_400, doing.MedianDwellSeconds);
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Reports.GetFlow(from, to, null, null, default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetFlow(
            Now.ToString("o"), Now.AddDays(-1).ToString("o"), null, null, default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    [Fact]
    public async Task AnUnknownType_IsRefused_WithTheSentenceTheIssueListUses()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetFlow(null, null, null, "saga", default);

        Assert.Equal(
            $"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"saga\"", Refusal(result));
    }

    // ---- The repeatable project filter ----

    [Fact]
    public async Task OneProjectId_NarrowsTheCounts()
    {
        var h = await NewAsync();
        var other = await AddProjectAsync(h, "OPS");
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1));
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1), projectId: other);

        var flow = Value(await h.Reports.GetFlow(null, null, [h.ProjectId], null, default));

        Assert.Equal(1, flow.Columns.Single(c => c.Name == "todo").Standing);
    }

    [Fact]
    public async Task TwoProjectIds_AnswerEitherProjects()
    {
        var h = await NewAsync();
        var other = await AddProjectAsync(h, "OPS");
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1));
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1), projectId: other);

        var flow = Value(await h.Reports.GetFlow(null, null, [h.ProjectId, other], null, default));

        Assert.Equal(2, flow.Columns.Single(c => c.Name == "todo").Standing);
    }

    [Fact]
    public async Task ARepeatedProjectId_CountsOnce_SameAsOnce()
    {
        var h = await NewAsync();
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1));

        var flow = Value(await h.Reports.GetFlow(null, null, [h.ProjectId, h.ProjectId], null, default));

        Assert.Equal(1, flow.Columns.Single(c => c.Name == "todo").Standing);
    }

    [Fact]
    public async Task AnUnknownProjectIdMixedWithAKnownOne_AnswersTheKnownOnesRatherThanRefusing()
    {
        var h = await NewAsync();
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1));

        var flow = Value(await h.Reports.GetFlow(null, null, [h.ProjectId, 999_999], null, default));

        Assert.Equal(1, flow.Columns.Single(c => c.Name == "todo").Standing);
    }

    [Fact]
    public async Task AnUnknownProjectIdAlone_AnswersNoRowsRatherThanARefusal()
    {
        var h = await NewAsync();
        await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-1));

        var flow = Value(await h.Reports.GetFlow(null, null, [999_999], null, default));

        Assert.Equal(0, flow.Columns.Single(c => c.Name == "todo").Standing);
    }

    [Fact]
    public async Task ABadBound_IsRefusedBeforeAnUnknownType()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetFlow("yesterday-ish", null, null, "saga", default);

        Assert.Equal(RangeBounds.NotAnInstant("yesterday-ish"), Refusal(result));
    }

    // ---- The answer ----

    [Fact]
    public async Task AnEmptyTracker_AnswersTheBoardsColumns_WithZerosAndNullDurations()
    {
        var h = await NewAsync();

        var flow = Value(await h.Reports.GetFlow(null, null, null, null, default));

        Assert.Equal(["backlog", "todo", "doing", "done"], flow.Columns.Select(c => c.Name));
        Assert.All(flow.Columns, c =>
        {
            Assert.Equal(0, c.Entered);
            Assert.Equal(0, c.Left);
            Assert.Equal(0, c.Dwelled);
            Assert.Equal(0, c.Standing);
            Assert.Null(c.MedianDwellSeconds);
            Assert.Null(c.P90DwellSeconds);
        });
        Assert.Equal(0, flow.Window.Dropped);
        Assert.Equal(0, flow.Window.Sessions);
        Assert.Null(flow.Window.MedianAnswerWaitSeconds);
        Assert.Null(flow.Window.LongestAnswerWaitSeconds);
        Assert.Equal(0, flow.Unresolved);
        Assert.Equal(Now, flow.To);
    }

    [Fact]
    public async Task OneTaskThroughTheBoard_IsCountedFromTheWholeTrail()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.Status["doing"], Now.AddDays(-5));

        await MoveAsync(h, issue.Id, "backlog", "todo", 4);
        await MoveAsync(h, issue.Id, "todo", "doing", 3);
        await EventAsync(h, issue.Id, EfHatchIssueEvent.ClaimReleased, "{\"outcome\":\"dropped\"}", 2);

        var asked = new EfHatchComment
        {
            IssueId = issue.Id, Author = "ann", Body = "which way?", Kind = EfHatchComment.Question,
            CreatedAt = Now.AddDays(-3),
        };
        h.Db.Comments.Add(asked);
        await h.Db.SaveChangesAsync();
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = "bo", Body = "that way", Kind = EfHatchComment.Answer,
            AnswersId = asked.Id, CreatedAt = Now.AddDays(-3).AddSeconds(3600),
        });

        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = issue.Id, SessionId = "s1", StartedAt = Now.AddDays(-1).AddHours(-1),
            EndedAt = Now.AddDays(-1), DurationMs = 3_600_000, IsError = true, CreatedAt = Now.AddDays(-1),
        });
        await h.Db.SaveChangesAsync();

        var flow = Value(await h.Reports.GetFlow(null, null, null, null, default));

        Assert.Equal(Now.AddDays(-5), flow.From);
        Assert.Equal(1, flow.Columns.Single(c => c.Name == "todo").Entered);
        Assert.Equal(1, flow.Columns.Single(c => c.Name == "doing").Entered);
        Assert.Equal(1, flow.Columns.Single(c => c.Name == "doing").Standing);
        Assert.Equal(1, flow.Window.Dropped);
        Assert.Equal(1, flow.Window.QuestionsAsked);
        Assert.Equal(1, flow.Window.QuestionsAnswered);
        Assert.Equal(3600, flow.Window.MedianAnswerWaitSeconds);
        Assert.Equal(1, flow.Window.Sessions);
        Assert.Equal(1, flow.Window.SessionErrors);
        Assert.NotEmpty(flow.Window.Hops);
    }

    private static async Task<EfHatchComment> AskAsync(Harness h, long issueId, DateTimeOffset at)
    {
        var asked = new EfHatchComment
        {
            IssueId = issueId, Author = "ann", Body = "which way?", Kind = EfHatchComment.Question, CreatedAt = at,
        };
        h.Db.Comments.Add(asked);
        await h.Db.SaveChangesAsync();
        return asked;
    }

    private static async Task AnswerAsync(Harness h, EfHatchComment asked, string author, DateTimeOffset at, bool lapsed = false)
    {
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = asked.IssueId, Author = author, Body = "that way", Kind = EfHatchComment.Answer,
            AnswersId = asked.Id, CreatedAt = at,
        });

        if (lapsed)
            h.Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = asked.IssueId, Actor = author, Kind = EfHatchIssueEvent.Answered, At = at,
                Payload = $"{{\"questionId\":{asked.Id},\"lapsed\":true}}",
            });

        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ALapsedQuestion_IsCountedApartFromAPersonsAnswer()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.Status["doing"], Now.AddDays(-5));
        var at = Now.AddDays(-3);

        var lapsed = await AskAsync(h, issue.Id, at);
        await AnswerAsync(h, lapsed, "Hatch", at.AddSeconds(300), lapsed: true);
        var answered = await AskAsync(h, issue.Id, at);
        await AnswerAsync(h, answered, "bo", at.AddSeconds(3600));

        var flow = Value(await h.Reports.GetFlow(null, null, null, null, default));

        Assert.Equal(2, flow.Window.QuestionsAsked);
        Assert.Equal(1, flow.Window.QuestionsAnswered);
        Assert.Equal(1, flow.Window.QuestionsLapsed);
        Assert.Equal(3600, flow.Window.MedianAnswerWaitSeconds);
        Assert.Equal(3600, flow.Window.LongestAnswerWaitSeconds);
    }

    [Fact]
    public async Task APersonsAnswerAfterALapse_CountsAsAnswered_AndWaitsToThePerson()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.Status["doing"], Now.AddDays(-5));
        var at = Now.AddDays(-3);

        var asked = await AskAsync(h, issue.Id, at);
        await AnswerAsync(h, asked, "Hatch", at.AddSeconds(300), lapsed: true);
        await AnswerAsync(h, asked, "bo", at.AddSeconds(7200));

        var flow = Value(await h.Reports.GetFlow(null, null, null, null, default));

        Assert.Equal(1, flow.Window.QuestionsAsked);
        Assert.Equal(1, flow.Window.QuestionsAnswered);
        Assert.Equal(0, flow.Window.QuestionsLapsed);
        Assert.Equal(7200, flow.Window.MedianAnswerWaitSeconds);
    }

    [Fact]
    public async Task ATypeFilter_DropsTheIssuesOfOtherTypes()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-5));
        await MoveAsync(h, issue.Id, "backlog", "todo", 4);

        var flow = Value(await h.Reports.GetFlow(null, null, null, "epic", default));

        Assert.All(flow.Columns, c => Assert.Equal(0, c.Entered));
    }

    [Fact]
    public async Task AnUnknownCategory_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetFlow(null, null, null, null, default, "chore");

        Assert.Equal(Categories.Unknown("chore"), Refusal(result));
    }

    [Fact]
    public async Task ABlankCategory_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetFlow(null, null, null, null, default, "");

        Assert.Equal(Categories.Unknown(""), Refusal(result));
    }

    [Fact]
    public async Task ACategoryFilter_KeepsTheTicketsThatCountAsIt_AndABugTypeAtNoneIsABug()
    {
        var h = await NewAsync();
        var feature = await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-5), category: Categories.Feature);
        var bug = await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-5), type: "bug");
        var plain = await AddIssueAsync(h, h.Status["todo"], Now.AddDays(-5));
        foreach (var issue in new[] { feature, bug, plain }) await MoveAsync(h, issue.Id, "backlog", "todo", 4);

        async Task<int> Entered(string? category) =>
            Value(await h.Reports.GetFlow(null, null, null, null, default, category))
                .Columns.Single(c => c.StatusId == h.Status["todo"]).Entered;

        Assert.Equal(3, await Entered(null));
        Assert.Equal(1, await Entered("feature"));
        Assert.Equal(1, await Entered("bug"));
        Assert.Equal(1, await Entered("none"));
    }

    [Fact]
    public async Task ACategoryFilter_NarrowsTheSessionsAndTheirErrors()
    {
        var h = await NewAsync();
        var bug = await AddIssueAsync(h, h.Status["doing"], Now.AddDays(-5), type: "bug");
        var plain = await AddIssueAsync(h, h.Status["doing"], Now.AddDays(-5));
        foreach (var (issue, isError) in new[] { (bug, true), (plain, false), (plain, false) })
        {
            h.Db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = $"s-{Guid.NewGuid():N}", StartedAt = Now.AddDays(-2), EndedAt = Now.AddDays(-2), DurationMs = 1_000,
                IsError = isError, CreatedAt = Now.AddDays(-2),
            });
        }

        await h.Db.SaveChangesAsync();

        var all = Value(await h.Reports.GetFlow(null, null, null, null, default)).Window;
        var bugs = Value(await h.Reports.GetFlow(null, null, null, null, default, "bug")).Window;
        var none = Value(await h.Reports.GetFlow(null, null, null, null, default, "none")).Window;

        Assert.Equal((3, 1), (all.Sessions, all.SessionErrors));
        Assert.Equal((1, 1), (bugs.Sessions, bugs.SessionErrors));
        Assert.Equal((2, 0), (none.Sessions, none.SessionErrors));
    }

    // ---- Who may read it ----

    [Fact]
    public void TheRoute_AcceptsAKey()
    {
        var guard = typeof(ReportsController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
    }

    // ---- What it leaves out ----

    [Theory]
    [InlineData(typeof(FlowDto), new[] { "From", "To", "Columns", "Window", "Unresolved" })]
    [InlineData(typeof(FlowColumnDto), new[]
    {
        "StatusId", "Name", "Entered", "Left", "Dwelled", "MedianDwellSeconds", "P90DwellSeconds", "Standing",
    })]
    [InlineData(typeof(FlowWindowDto), new[]
    {
        "Dropped", "Hops", "SendBacks", "QuestionsAsked", "QuestionsAnswered", "QuestionsLapsed",
        "MedianAnswerWaitSeconds", "LongestAnswerWaitSeconds", "Sessions", "SessionErrors",
    })]
    public void TheDtos_CarryCountsAndDurations_AndNoIssue(Type dto, string[] expected)
    {
        var names = dto.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.Name != "EqualityContract")
            .Select(p => p.Name);

        Assert.Equal(expected.Order(), names.Order());
    }
}
