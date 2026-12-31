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

        /// <summary>The controller as a later caller of the same database would get it, at <paramref name="now"/>.</summary>
        public TimeSplitController SplitAt(DateTimeOffset now) => Build(new HatchContext(Options), now);
    }

    internal static TimeSplitController Build(HatchContext db, DateTimeOffset? now = null)
    {
        var time = new FakeTimeProvider(now ?? Now);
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
            // Merges, so the column before it is not one a person closes a ticket from.
            new EfHatchStatus { Name = "merging", SortOrder = 50, MergesPullRequest = true },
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
    private static async Task<EfHatchIssue> FinishedAsync(
        Harness h, int projectId, string title, bool claimed, string type = "story", int category = Categories.None)
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == projectId) + 1,
            Type = type, Title = title, Description = "", StatusId = h.Status["done"], Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60), Category = category,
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

    [Fact]
    public async Task AnUnknownCategory_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Split.GetTimeSplit(null, null, null, null, default, "chore");

        Assert.Equal(Categories.Unknown("chore"), Refusal(result));
    }

    [Fact]
    public async Task ACategory_NarrowsTheTickets_AndABugTypeAtNoneIsABug()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "a feature", claimed: true, category: Categories.Feature);
        await FinishedAsync(h, h.ProjectId, "a bug", claimed: true, type: "bug");
        await FinishedAsync(h, h.ProjectId, "a story", claimed: true);

        async Task<TimeSplitDto> Split(string? category) =>
            Value(await h.Split.GetTimeSplit(null, null, null, null, default, category));

        Assert.Equal(3, (await Split(null)).Tickets.Count);
        Assert.Equal(["a feature"], (await Split("feature")).Tickets.Select(t => t.Title));
        Assert.Equal(["a bug"], (await Split("bug")).Tickets.Select(t => t.Title));
        Assert.Equal(["a story"], (await Split("none")).Tickets.Select(t => t.Title));
        Assert.Equal(1, (await Split("bug")).Board.Tickets);
    }

    [Fact]
    public async Task ACategoryNoTicketCountsAs_AnswersNoTickets()
    {
        var h = await NewAsync();
        await FinishedAsync(h, h.ProjectId, "a story", claimed: true);

        var report = Value(await h.Split.GetTimeSplit(null, null, null, null, default, "bug"));

        Assert.Empty(report.Tickets);
        Assert.Equal(0, report.Board.Tickets);
    }

    // ---- Parked time ----

    /// <summary>The three pauses a ticket can be under.</summary>
    public enum PausedBy
    {
        Itself,
        AnAncestor,
        ItsProject,
    }

    [Theory]
    [InlineData(PausedBy.Itself)]
    [InlineData(PausedBy.AnAncestor)]
    [InlineData(PausedBy.ItsProject)]
    public async Task TimeParked_GoesToNoReason_WhicheverPauseParkedIt(PausedBy by)
    {
        var h = await NewAsync();
        var issue = await FinishedAsync(h, h.ProjectId, "parked a while", claimed: true);

        // Paused from twenty-nine hours ago to twenty-seven, inside the three a runner held it.
        var from = Now.AddHours(-29);
        var to = Now.AddHours(-27);

        if (by == PausedBy.ItsProject)
        {
            h.Db.ProjectEvents.Add(new EfHatchProjectEvent
            {
                ProjectId = h.ProjectId, Actor = "ann", Kind = EfHatchProjectEvent.PriorityChanged, At = to,
                Payload = System.Text.Json.JsonSerializer.Serialize(
                    new { from = ProjectPriorities.Paused, to = ProjectPriorities.Normal, since = from }),
            });
            await h.Db.SaveChangesAsync();
        }
        else
        {
            var pausedId = issue.Id;
            if (by == PausedBy.AnAncestor)
            {
                var epic = new EfHatchIssue
                {
                    ProjectId = h.ProjectId, Number = 2, Type = "epic", Title = "above", Description = "",
                    StatusId = h.Status["doing"], Rank = 2048, CreatedBy = "ann",
                    CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60),
                };
                h.Db.Issues.Add(epic);
                await h.Db.SaveChangesAsync();
                issue.ParentId = epic.Id;
                await h.Db.SaveChangesAsync();
                pausedId = epic.Id;
            }

            await EventAsync(h, pausedId, EfHatchIssueEvent.PriorityChanged, from, """{"from":"inherit","to":"paused"}""", "ann");
            await EventAsync(h, pausedId, EfHatchIssueEvent.PriorityChanged, to, """{"from":"paused","to":"inherit"}""", "ann");
        }

        var report = Value(await h.Split.GetTimeSplit(null, null, null, null, default));

        var ticket = Assert.Single(report.Tickets);
        Assert.Equal(Now.AddHours(-30), ticket.SpanStart);
        Assert.Equal(Now.AddHours(-24), ticket.SpanEnd);
        Assert.Equal(1 * 3600, ticket.Seconds[TimeSplitReport.Agent]);
        Assert.Equal(4 * 3600, ticket.Seconds.Values.Sum());
    }

    [Fact]
    public async Task AKeptWeekOfAnOlderRule_IsWorkedOutAgain_LeavingParkedTimeOut()
    {
        var h = await NewAsync();
        var finished = ThisMonday.AddDays(-5);
        var issue = await WaitedAsync(h, h.ProjectId, finished, heldHours: 4);

        // Held from the second hour to the sixth, and parked for the third.
        await EventAsync(h, issue.Id, EfHatchIssueEvent.PriorityChanged, finished.AddHours(-8), """{"from":"inherit","to":"paused"}""", "ann");
        await EventAsync(h, issue.Id, EfHatchIssueEvent.PriorityChanged, finished.AddHours(-7), """{"from":"paused","to":"inherit"}""", "ann");

        h.Db.WaitWeeks.Add(new EfHatchWaitWeek
        {
            ProjectId = h.ProjectId, WeekStart = ThisMonday.AddDays(-7), Tickets = 1, Waited = 1,
            PersonSeconds = 4 * 3600, SpanSeconds = 10 * 3600, Rule = 1,
        });
        await h.Db.SaveChangesAsync();

        var weeks = await WeeksAsync(h.SplitAt(Now));

        Assert.Equal(3, weeks[^2].PersonHours);
        Assert.Equal(3d / 9, weeks[^2].Share, 9);
    }

    // ---- Week by week ----

    /// <summary>The Monday of the week <see cref="Now"/>, a Saturday, stands in.</summary>
    private static readonly DateTimeOffset ThisMonday = new(2026, 1, 26, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A story that entered the section at <paramref name="finishedAt"/> less ten hours and finished then,
    /// held for <paramref name="heldHours"/> of them.
    /// </summary>
    private static async Task<EfHatchIssue> WaitedAsync(Harness h, int projectId, DateTimeOffset finishedAt, int heldHours)
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == projectId) + 1,
            Type = "story", Title = "work", Description = "", StatusId = h.Status["done"], Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-200), UpdatedAt = Now.AddDays(-200),
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();

        var entered = finishedAt.AddHours(-10);
        await MoveAsync(h, issue.Id, "backlog", "doing", entered);
        if (heldHours > 0)
        {
            await EventAsync(h, issue.Id, EfHatchIssueEvent.Held, entered.AddHours(1));
            await EventAsync(h, issue.Id, EfHatchIssueEvent.Resumed, entered.AddHours(1 + heldHours));
        }

        await MoveAsync(h, issue.Id, "doing", "done", finishedAt);
        return issue;
    }

    private static async Task<IReadOnlyList<WaitWeekDto>> WeeksAsync(TimeSplitController split, params int[] projectIds) =>
        Value(await split.GetWeeks(projectIds.ToList(), default)).Weeks;

    [Fact]
    public async Task TwelveWeeks_ComeOldestFirst_FromMondayUtc_WithTheCurrentOneLastAndNotFinished()
    {
        var h = await NewAsync();

        var weeks = await WeeksAsync(h.Split);

        Assert.Equal(Enumerable.Range(0, 12).Select(i => ThisMonday.AddDays(7 * (i - 11))), weeks.Select(w => w.From));
        Assert.All(weeks, w => Assert.Equal(w.From.AddDays(7), w.To));
        Assert.Equal(Enumerable.Repeat(true, 11).Append(false), weeks.Select(w => w.Finished));
        Assert.All(weeks, w =>
        {
            Assert.Equal(0, w.Tickets);
            Assert.Equal(0, w.Waited);
            Assert.Equal(0, w.PersonHours);
            Assert.Equal(0, w.Share);
            Assert.False(w.FirstPass);
        });
    }

    [Fact]
    public async Task EachWeek_IsWhatTheTimeSplitAskedForThatWeekSays()
    {
        var h = await NewAsync();
        await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(-20), heldHours: 3);
        await WaitedAsync(h, h.OtherProjectId, ThisMonday.AddDays(-19), heldHours: 0);
        await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(-7), heldHours: 5); // a Monday's first instant
        await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(2), heldHours: 2);

        var weeks = await WeeksAsync(h.Split);

        foreach (var week in weeks)
        {
            var report = Value(await h.Split.GetTimeSplit(week.From.ToString("o"), week.To.ToString("o"), null, null, default));
            var person = report.Board.Reasons.Single(r => r.Reason == TimeSplitReport.Person);

            Assert.Equal(report.Board.Tickets, week.Tickets);
            Assert.Equal(person.TotalHours, week.PersonHours);
            Assert.Equal(person.Share, week.Share, 9);
            Assert.Equal(report.Tickets.Count(t => t.Seconds[TimeSplitReport.Person] > 0), week.Waited);
        }

        Assert.Equal([2, 0, 1, 1], weeks.TakeLast(4).Select(w => w.Tickets));
        Assert.Equal([1, 0, 1, 1], weeks.TakeLast(4).Select(w => w.Waited));
        Assert.Equal([3.0, 0.0, 5.0, 2.0], weeks.TakeLast(4).Select(w => w.PersonHours));
        Assert.Equal(0.15, weeks[^4].Share, 9);
    }

    [Fact]
    public async Task AFinishedWeek_IsKeptForEachProject_AndALateEventDoesNotChangeIt_WhereTheCurrentOneDoes()
    {
        var h = await NewAsync();
        var past = await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(-5), heldHours: 1);
        var current = await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(3), heldHours: 1);

        await WeeksAsync(h.Split);

        // Eleven finished weeks for two projects, zeros among them, and none for the week not over.
        Assert.Equal(22, await h.Db.WaitWeeks.CountAsync());
        Assert.False(await h.Db.WaitWeeks.AnyAsync(w => w.WeekStart == ThisMonday));

        foreach (var issue in new[] { past, current })
        {
            var finished = issue == past ? ThisMonday.AddDays(-5) : ThisMonday.AddDays(3);
            await EventAsync(h, issue.Id, EfHatchIssueEvent.Held, finished.AddHours(-4));
            await EventAsync(h, issue.Id, EfHatchIssueEvent.Resumed, finished.AddHours(-2));
        }

        var weeks = await WeeksAsync(h.SplitAt(Now));

        Assert.Equal(1, weeks[^2].PersonHours);
        Assert.Equal(3, weeks[^1].PersonHours);
    }

    [Fact]
    public async Task AWeek_IsNotKept_UntilItHasBeenOverAnHour()
    {
        var h = await NewAsync();
        var lastWeek = ThisMonday.AddDays(-7);

        await WeeksAsync(h.SplitAt(ThisMonday.AddMinutes(30)));
        Assert.False(await h.Db.WaitWeeks.AnyAsync(w => w.WeekStart == lastWeek));

        await WeeksAsync(h.SplitAt(ThisMonday.AddHours(1)));
        Assert.Equal(2, await h.Db.WaitWeeks.CountAsync(w => w.WeekStart == lastWeek));
    }

    [Fact]
    public async Task AKeptWeekOfAnOlderRule_IsWorkedOutAgain()
    {
        var h = await NewAsync();
        await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(-5), heldHours: 4);
        h.Db.WaitWeeks.Add(new EfHatchWaitWeek
        {
            ProjectId = h.ProjectId, WeekStart = ThisMonday.AddDays(-7), Tickets = 9, PersonSeconds = 360000, SpanSeconds = 360000,
            Rule = TimeSplitWeeks.Rule - 1,
        });
        await h.Db.SaveChangesAsync();

        var weeks = await WeeksAsync(h.SplitAt(Now));

        Assert.Equal(1, weeks[^2].Tickets);
        Assert.Equal(4, weeks[^2].PersonHours);
    }

    [Fact]
    public async Task ANarrowedCallerOrRequest_CountsItsProjectsAlone_AndKeepsOnlyTheirRows()
    {
        var h = await NewAsync();
        await WaitedAsync(h, h.ProjectId, ThisMonday.AddDays(-5), heldHours: 1);
        await WaitedAsync(h, h.OtherProjectId, ThisMonday.AddDays(-5), heldHours: 7);

        var seeingFirst = await WeeksAsync(h.SplitSeeingFirst());

        Assert.Equal(1, seeingFirst[^2].PersonHours);
        Assert.Equal([h.ProjectId], await h.Db.WaitWeeks.Select(w => w.ProjectId).Distinct().ToListAsync());

        Assert.Equal(7, (await WeeksAsync(h.SplitAt(Now), h.OtherProjectId))[^2].PersonHours);
        Assert.Equal(8, (await WeeksAsync(h.SplitAt(Now)))[^2].PersonHours);
        Assert.All(await WeeksAsync(h.SplitAt(Now), 9999), w => Assert.Equal(0, w.Tickets));
        Assert.All(await WeeksAsync(h.SplitSeeingNothing()), w => Assert.Equal(0, w.Tickets));
    }

    [Fact]
    public async Task TheWeekOfTheFirstPass_IsMarked_ForACallerWhoSeesTheWholeBoard()
    {
        var h = await NewAsync();
        var part = new EfHatchPart { Name = EfHatchPart.Board, FirstPassAt = ThisMonday.AddDays(-13) };
        h.Db.Parts.Add(part);
        await h.Db.SaveChangesAsync();

        var weeks = await WeeksAsync(h.Split);

        Assert.Equal([ThisMonday.AddDays(-14)], weeks.Where(w => w.FirstPass).Select(w => w.From));
        Assert.All(await WeeksAsync(h.SplitSeeingFirst()), w => Assert.False(w.FirstPass));
    }

    [Fact]
    public async Task WithNoStampedFirstPass_TheOldestPassStoredIsMarked()
    {
        var h = await NewAsync();
        var part = new EfHatchPart { Name = EfHatchPart.Board };
        h.Db.Parts.Add(part);
        await h.Db.SaveChangesAsync();
        foreach (var at in new[] { ThisMonday.AddDays(1), ThisMonday.AddDays(-20) })
        {
            h.Db.PartPasses.Add(new EfHatchPartPass
            {
                PartId = part.Id, CreatedAt = at, EndedAt = at, WokeBy = "[]", Head = "", GlanceText = "", NotebookBefore = "[]", Seen = "[]",
            });
        }

        await h.Db.SaveChangesAsync();

        var weeks = await WeeksAsync(h.Split);

        Assert.Equal([ThisMonday.AddDays(-21)], weeks.Where(w => w.FirstPass).Select(w => w.From));
    }
}
