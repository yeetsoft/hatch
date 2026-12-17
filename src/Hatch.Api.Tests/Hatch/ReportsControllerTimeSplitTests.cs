using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/reports/time-split</c>: the read, folded by <see cref="TimeSplitReport"/>
/// and answered as a <see cref="TimeSplitDto"/>, wired against the in-memory database.
/// </summary>
public class ReportsControllerTimeSplitTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required TimeSplitController Split { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherProjectId { get; init; }
        public required Dictionary<string, int> Status { get; init; }

        /// <summary>The same controller as a caller who sees no project at all.</summary>
        public TimeSplitController SplitSeeingNothing() => Build(new HatchContext(Options, new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int>()),
        }));

        /// <summary>The same controller as a caller who sees the first project alone.</summary>
        public TimeSplitController SplitSeeingFirst() => Build(new HatchContext(Options, new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int> { ProjectId }),
        }));
    }

    private static TimeSplitController Build(HatchContext db)
    {
        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();
        var auth = new AuthOptions();
        var authOptions = Microsoft.Extensions.Options.Options.Create(auth);
        var runners = new Runners(
            Microsoft.Extensions.Options.Options.Create(new HatchOptions()), authOptions, new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, authOptions, time, NullLogger<AuthService>.Instance);
        var sessions = new RunnerSessions(runners);

        return new TimeSplitController(
            db, actors, new Dispatch(db, actors, TestClaims.With(), time, keys, sessions), new RunnerStateLog(runners), keys, time);
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "BEE", Name = "Other", CreatedAt = Now };
        var statuses = new[]
        {
            new EfHatchStatus { Name = "backlog", SortOrder = 10 },
            new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true },
            new EfHatchStatus { Name = "done", SortOrder = 60, IsTerminal = true },
        };
        db.AddRange(project, other);
        db.AddRange(statuses);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Split = Build(db),
            ProjectId = project.Id,
            OtherProjectId = other.Id,
            Status = statuses.ToDictionary(s => s.Name, s => s.Id),
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static async Task EventAsync(Harness h, long issueId, string kind, DateTimeOffset at, string? payload = null, string actor = "runner-a")
    {
        h.Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issueId, Actor = actor, Kind = kind, At = at, Payload = payload });
        await h.Db.SaveChangesAsync();
    }

    private static Task MoveAsync(Harness h, long issueId, string from, string to, DateTimeOffset at) =>
        EventAsync(h, issueId, EfHatchIssueEvent.StatusChanged, at,
            $"{{\"from\":\"{from}\",\"to\":\"{to}\",\"fromId\":{h.Status[from]},\"toId\":{h.Status[to]}}}", "ann");

    /// <summary>
    /// A story that entered the section thirty hours ago and finished twenty-four hours ago, so its span
    /// is six hours; when <paramref name="claimed"/> it held a claim for three of them.
    /// </summary>
    private static async Task<EfHatchIssue> FinishedAsync(Harness h, int projectId, string title, bool claimed)
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == projectId) + 1,
            Type = "story", Title = title, Description = "", StatusId = h.Status["done"], Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60),
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();

        await MoveAsync(h, issue.Id, "backlog", "doing", Now.AddHours(-30));
        if (claimed)
        {
            await EventAsync(h, issue.Id, EfHatchIssueEvent.ClaimTaken, Now.AddHours(-29));
            await EventAsync(h, issue.Id, EfHatchIssueEvent.ClaimReleased, Now.AddHours(-26));
        }

        await MoveAsync(h, issue.Id, "doing", "done", Now.AddHours(-24));
        return issue;
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Split.GetTimeSplit(from, to, null, null, default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Split.GetTimeSplit(Now.ToString("o"), Now.AddDays(-1).ToString("o"), null, null, default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    [Fact]
    public async Task ATypeThatIsNotABoardType_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Split.GetTimeSplit(null, null, null, "chore", default);

        Assert.Equal(
            $"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"chore\"",
            Refusal(result));
    }

    [Fact]
    public void TheRoute_AcceptsAKey()
    {
        var guard = typeof(TimeSplitController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
    }

    // ---- The answer ----

    [Fact]
    public async Task ANamelessRange_IsSevenDays_AndAnEmptyBoardAnswersEveryProjectWithNoTickets()
    {
        var h = await NewAsync();

        var report = Value(await h.Split.GetTimeSplit(null, null, null, null, default));

        Assert.Equal(Now.AddDays(-7), report.From);
        Assert.Equal(Now, report.To);
        Assert.Equal(["AER", "BEE"], report.Projects.Select(p => p.Key));
        Assert.All(report.Projects, p => Assert.Equal(0, p.Tickets));
        Assert.Equal(0, report.Board.Tickets);
        Assert.Null(report.Board.ProjectId);
        Assert.Null(report.Board.Key);
        Assert.Empty(report.Tickets);
    }

    [Fact]
    public async Task AClaimedTicket_SplitsItsSpan_AndTheSecondsAddUpToIt()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "ship it", claimed: true);

        var report = Value(await h.Split.GetTimeSplit(null, null, null, null, default));

        var ticket = Assert.Single(report.Tickets);
        Assert.Equal(Now.AddHours(-30), ticket.SpanStart);
        Assert.Equal(Now.AddHours(-24), ticket.SpanEnd);
        Assert.Equal(3 * 3600, ticket.Seconds[TimeSplitReport.Agent]);
        Assert.Equal(6 * 3600, ticket.Seconds.Values.Sum());
        Assert.Equal(TimeSplitReport.Reasons, ticket.Seconds.Keys);

        var agent = report.Board.Reasons.Single(r => r.Reason == TimeSplitReport.Agent);
        Assert.Equal(3.0, agent.TotalHours);
        Assert.Equal(0.5, agent.Share);
        Assert.Equal(3.0, agent.MedianHours);
        Assert.Equal(TimeSplitReport.Reasons, report.Board.Reasons.Select(r => r.Reason));
    }

    [Fact]
    public async Task ATicketWithNoClaim_HasNoAgentSeconds()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "quiet", claimed: false);

        var report = Value(await h.Split.GetTimeSplit(null, null, null, null, default));

        var ticket = Assert.Single(report.Tickets);
        Assert.Equal(0, ticket.Seconds[TimeSplitReport.Agent]);
        Assert.Equal(6 * 3600, ticket.Seconds.Values.Sum());
    }

    [Fact]
    public async Task ATicketsTitleAndKey_ComeBack()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "ship it", claimed: true);

        var report = Value(await h.Split.GetTimeSplit(null, null, null, null, default));

        var ticket = Assert.Single(report.Tickets);
        Assert.Equal("AER-1", ticket.Key);
        Assert.Equal("ship it", ticket.Title);
    }

    [Fact]
    public async Task ATicketDoneBeforeTheRange_IsNotCounted()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "old news", claimed: true);

        var report = Value(await h.Split.GetTimeSplit(Now.AddDays(-30).ToString("o"), Now.AddDays(-20).ToString("o"), null, null, default));

        Assert.Empty(report.Tickets);
        Assert.Equal(0, report.Board.Tickets);
    }

    // ---- Scope and filters ----

    [Fact]
    public async Task ACallerWhoSeesNoProject_GetsNoTicketsAndNoProjectRows()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "hidden", claimed: true);

        var report = Value(await h.SplitSeeingNothing().GetTimeSplit(null, null, null, null, default));

        Assert.Empty(report.Tickets);
        Assert.Empty(report.Projects);
        Assert.Equal(0, report.Board.Tickets);
    }

    [Fact]
    public async Task ACallerWhoSeesOneProject_GetsItsTicketsAlone()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "mine", claimed: true);
        await FinishedAsync(h, h.OtherProjectId, "theirs", claimed: true);

        var report = Value(await h.SplitSeeingFirst().GetTimeSplit(null, null, null, null, default));

        Assert.Equal(["mine"], report.Tickets.Select(t => t.Title));
        Assert.Equal(["AER"], report.Projects.Select(p => p.Key));
        Assert.Equal(1, report.Board.Tickets);
    }

    [Fact]
    public async Task AProjectId_NarrowsTheRowsAndTheBoard()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "mine", claimed: true);
        await FinishedAsync(h, h.OtherProjectId, "theirs", claimed: true);

        var report = Value(await h.Split.GetTimeSplit(null, null, [h.OtherProjectId], null, default));

        Assert.Equal(["BEE"], report.Projects.Select(p => p.Key));
        Assert.Equal(["theirs"], report.Tickets.Select(t => t.Title));
        Assert.Equal(1, report.Board.Tickets);
    }

    [Fact]
    public async Task AProjectIdNamingNoProject_IsNoRefusal_AndAnswersNothing()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "mine", claimed: true);

        var report = Value(await h.Split.GetTimeSplit(null, null, [9999], null, default));

        Assert.Empty(report.Projects);
        Assert.Empty(report.Tickets);
        Assert.Equal(0, report.Board.Tickets);
    }

    [Fact]
    public async Task AType_NarrowsTheTickets()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "a story", claimed: true);

        var bugs = Value(await h.Split.GetTimeSplit(null, null, null, "bug", default));
        var stories = Value(await h.Split.GetTimeSplit(null, null, null, "story", default));

        Assert.Empty(bugs.Tickets);
        Assert.Single(stories.Tickets);
    }
}
