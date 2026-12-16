using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/reports/rework</c>: the two windows read, folded by
/// <see cref="ReworkReport"/> and answered as a <see cref="ReworkDto"/>, wired
/// against the in-memory database.
/// </summary>
public class ReportsControllerReworkTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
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
                new HatchContext(Options, scope), new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now));
        }
    }

    /// <summary>
    /// Two projects, a pull-request one (AER) and a trunk one (OPS), and a board of five columns:
    /// first, two active, terminal, deferred. The last active column is the one a pull request waits in.
    /// </summary>
    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now, Landing = Landings.Trunk };
        var statuses = new[]
        {
            new EfHatchStatus { Name = "backlog", SortOrder = 10 },
            new EfHatchStatus { Name = "todo", SortOrder = 20 },
            new EfHatchStatus { Name = "doing", SortOrder = 30 },
            new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true },
            new EfHatchStatus { Name = "parked", SortOrder = 50, IsDeferred = true },
        };
        db.AddRange(project, other);
        db.AddRange(statuses);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Reports = new ReportsController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
            ProjectId = project.Id,
            OtherId = other.Id,
            Status = statuses.ToDictionary(s => s.Name, s => s.Id),
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static async Task<EfHatchIssue> AddIssueAsync(Harness h, int projectId, string status = "todo", string type = "task")
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == projectId) + 1,
            Type = type, Title = "task", Description = "", StatusId = h.Status[status], Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60),
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task EventAsync(Harness h, long issueId, string kind, string payload, int daysAgo)
    {
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId, Actor = "ann", Kind = kind, Payload = payload, At = Now.AddDays(-daysAgo),
        });
        await h.Db.SaveChangesAsync();
    }

    private static Task MoveAsync(Harness h, long issueId, string from, string to, int daysAgo, string? extra = null) =>
        EventAsync(h, issueId, EfHatchIssueEvent.StatusChanged,
            $"{{\"from\":\"{from}\",\"to\":\"{to}\",\"fromId\":{h.Status[from]},\"toId\":{h.Status[to]}{extra}}}", daysAgo);

    private static async Task SessionAsync(
        Harness h, long issueId, int daysAgo, bool error = false, long tokens = 10, decimal? cost = 1m, string? playbookFrom = null)
    {
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = issueId, SessionId = Guid.NewGuid().ToString("N"),
            StartedAt = Now.AddDays(-daysAgo).AddHours(-1), EndedAt = Now.AddDays(-daysAgo), DurationMs = 3_600_000,
            IsError = error, InputTokens = tokens, CostUsd = cost, CreatedAt = Now.AddDays(-daysAgo),
            PlaybookFromStatusId = playbookFrom is null ? null : h.Status[playbookFrom],
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A ticket of AER that merged and was done in the window, with a fix-up session, a build and a conflict.</summary>
    private static async Task<EfHatchIssue> ShippedAsync(Harness h, int daysAgo, int? projectId = null)
    {
        var issue = await AddIssueAsync(h, projectId ?? h.ProjectId, "doing");
        await EventAsync(h, issue.Id, EfHatchIssueEvent.BuildCheckChanged,
            "{\"remote\":\"r\",\"from\":null,\"to\":{\"verdict\":\"passing\",\"sha\":\"abc\",\"failing\":[]}}", daysAgo + 1);
        await EventAsync(h, issue.Id, EfHatchIssueEvent.MergeCheckChanged,
            "{\"remote\":\"r\",\"from\":null,\"to\":{\"verdict\":\"conflicted\",\"files\":[]}}", daysAgo + 1);
        await MoveAsync(h, issue.Id, "doing", "done", daysAgo, ",\"merged\":true");
        await SessionAsync(h, issue.Id, daysAgo + 2);
        await SessionAsync(h, issue.Id, daysAgo + 1, cost: 2m, playbookFrom: "doing");
        return issue;
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Reports.GetRework(from, to, null, default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetRework(Now.ToString("o"), Now.AddDays(-1).ToString("o"), null, default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    // ---- The answer ----

    [Fact]
    public async Task WithNoBounds_TheWindowIsSevenDays_AndThePreviousOneIsTheSevenBefore()
    {
        var h = await NewAsync();

        var rework = Value(await h.Reports.GetRework(null, null, null, default));

        Assert.Equal(Now.AddDays(-7), rework.From);
        Assert.Equal(Now, rework.To);
        Assert.Equal(Now.AddDays(-14), rework.PreviousFrom);
        Assert.Equal(Now.AddDays(-7), rework.PreviousTo);
    }

    [Fact]
    public async Task BothWindows_AreAnsweredPerProject_InKeyOrder_AndForTheBoard()
    {
        var h = await NewAsync();
        var now = await ShippedAsync(h, 2);
        await ShippedAsync(h, 10);
        var trunk = await AddIssueAsync(h, h.OtherId, "doing");
        await MoveAsync(h, trunk.Id, "doing", "done", 3);
        await SessionAsync(h, trunk.Id, 4);
        await SessionAsync(h, now.Id, 1, error: true, tokens: 0);

        var rework = Value(await h.Reports.GetRework(null, null, null, default));

        Assert.Equal(["AER", "OPS"], rework.Projects.Select(p => p.Key));

        var aer = rework.Projects[0];
        Assert.Equal(h.ProjectId, aer.ProjectId);
        Assert.Equal(1, aer.Current.TicketsDone);
        Assert.Equal(3, aer.Current.SessionsOnDone);
        Assert.Equal(3.0, aer.Current.SessionsPerTicketDone);
        Assert.Equal(1, aer.Current.ErroredNoSpend);
        Assert.Equal("AER-1", aer.Current.ErroredNoSpendTop.Single().Key);
        Assert.Equal(1, aer.Current.PullRequests!.Merged);
        Assert.Equal(1, aer.Current.PullRequests!.FixUpSessions);
        Assert.Equal(2m, aer.Current.PullRequests!.FixUpCostUsd);
        Assert.Equal(1, aer.Current.PullRequests!.Builds);
        Assert.Equal(1, aer.Current.PullRequests!.Conflicts);
        Assert.Equal(1, aer.Previous.TicketsDone);
        Assert.Equal(1, aer.Previous.PullRequests!.Merged);

        var ops = rework.Projects[1];
        Assert.Equal(1, ops.Current.TicketsDone);
        Assert.Equal(1, ops.Current.SessionsOnDone);
        Assert.Null(ops.Current.PullRequests);
        Assert.Null(ops.Previous.PullRequests);

        Assert.Null(rework.Board.ProjectId);
        Assert.Null(rework.Board.Key);
        Assert.Equal(2, rework.Board.Current.TicketsDone);
        Assert.Equal(4, rework.Board.Current.SessionsOnDone);
        Assert.Equal(1, rework.Board.Previous.TicketsDone);
        Assert.Equal(1, rework.Board.Current.PullRequests!.Merged);
    }

    [Fact]
    public async Task AReopenedTicket_IsDoneInTheWindowOfItsFirstTerminalEntry()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.ProjectId, "doing");
        await MoveAsync(h, issue.Id, "doing", "done", 10);
        await MoveAsync(h, issue.Id, "done", "doing", 5);
        await MoveAsync(h, issue.Id, "doing", "done", 2);

        var rework = Value(await h.Reports.GetRework(null, null, null, default));

        Assert.Equal(0, rework.Board.Current.TicketsDone);
        Assert.Equal(1, rework.Board.Previous.TicketsDone);
    }

    [Fact]
    public async Task ProjectId_NarrowsTheRows_AndTheBoardSumsOnlyThem()
    {
        var h = await NewAsync();
        await ShippedAsync(h, 2);
        var trunk = await AddIssueAsync(h, h.OtherId, "doing");
        await MoveAsync(h, trunk.Id, "doing", "done", 3);

        var narrowed = Value(await h.Reports.GetRework(null, null, [h.OtherId], default));

        Assert.Equal("OPS", Assert.Single(narrowed.Projects).Key);
        Assert.Equal(1, narrowed.Board.Current.TicketsDone);
        Assert.Null(narrowed.Board.Current.PullRequests);

        var both = Value(await h.Reports.GetRework(null, null, [h.OtherId, h.ProjectId, h.ProjectId], default));
        Assert.Equal(2, both.Projects.Count);
        Assert.Equal(2, both.Board.Current.TicketsDone);
    }

    [Fact]
    public async Task AnUnknownProjectId_ContributesNothing_AndIsNotRefused()
    {
        var h = await NewAsync();
        await ShippedAsync(h, 2);

        var rework = Value(await h.Reports.GetRework(null, null, [999_999], default));

        Assert.Empty(rework.Projects);
        Assert.Equal(0, rework.Board.Current.TicketsDone);
        Assert.Null(rework.Board.Current.PullRequests);
    }

    [Fact]
    public async Task AProjectOutsideTheCallersScope_IsAbsent_AndItsWorkCountsNothing()
    {
        var h = await NewAsync();
        await ShippedAsync(h, 2);
        var trunk = await AddIssueAsync(h, h.OtherId, "doing");
        await MoveAsync(h, trunk.Id, "doing", "done", 3);
        await SessionAsync(h, trunk.Id, 3, error: true, tokens: 0);

        var rework = Value(await h.ReportsSeeing(h.ProjectId).GetRework(null, null, null, default));

        Assert.Equal("AER", Assert.Single(rework.Projects).Key);
        Assert.Equal(1, rework.Board.Current.TicketsDone);
        Assert.Equal(0, rework.Board.Current.ErroredNoSpend);

        var asked = Value(await h.ReportsSeeing(h.ProjectId).GetRework(null, null, [h.OtherId], default));
        Assert.Empty(asked.Projects);
    }

    [Fact]
    public async Task TheStartOfTheWindow_IsNotClampedToTheFirstIssue()
    {
        var h = await NewAsync();
        var issue = await AddIssueAsync(h, h.ProjectId);
        issue.CreatedAt = Now.AddDays(-10);
        await h.Db.SaveChangesAsync();

        var rework = Value(await h.Reports.GetRework(null, null, null, default));

        Assert.Equal(Now.AddDays(-7), rework.From);
        Assert.Equal(Now.AddDays(-10), rework.PreviousFrom);
        Assert.Equal(Now.AddDays(-7), rework.PreviousTo);
    }
}
