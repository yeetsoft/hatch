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
/// <c>GET /api/reports/wip</c>: the window read, folded by <see cref="WipReport"/>
/// and answered as a <see cref="WipReportDto"/>, wired against the in-memory database.
/// </summary>
public class ReportsControllerWipTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required WipReportController Wip { get; init; }
        public required int ProjectId { get; init; }
        public required Dictionary<string, int> Status { get; init; }

        /// <summary>The same controller as a caller who sees no project at all.</summary>
        public WipReportController WipSeeingNothing() => Build(new HatchContext(Options, new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int>()),
        }));
    }

    private static WipReportController Build(HatchContext db)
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

        return new WipReportController(
            db, actors, new Dispatch(db, actors, TestClaims.With(), time, keys, sessions), new RunnerStateLog(runners), keys, time);
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var statuses = new[]
        {
            new EfHatchStatus { Name = "backlog", SortOrder = 10 },
            new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true },
            new EfHatchStatus { Name = "done", SortOrder = 60, IsTerminal = true },
        };
        db.Add(project);
        db.AddRange(statuses);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Wip = Build(db),
            ProjectId = project.Id,
            Status = statuses.ToDictionary(s => s.Name, s => s.Id),
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static async Task<EfHatchIssue> AddStoryAsync(Harness h, string status = "doing")
    {
        var issue = new EfHatchIssue
        {
            ProjectId = h.ProjectId,
            Number = await h.Db.Issues.CountAsync() + 1,
            Type = "story", Title = "story", Description = "", StatusId = h.Status[status], Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-60), UpdatedAt = Now.AddDays(-60),
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Wip.GetWipReport(from, to, default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Wip.GetWipReport(Now.ToString("o"), Now.AddDays(-1).ToString("o"), default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    [Fact]
    public async Task ARangeOfMoreThanAThousandSteps_IsRefused_BeforeAnythingIsRead()
    {
        var h = await NewAsync();

        var result = await h.Wip.GetWipReport(Now.AddDays(-1500).ToString("o"), Now.ToString("o"), default);

        Assert.Equal(
            $"1500 steps is more than the {WorkLogController.MaxBuckets} this answers in - ask for a shorter range",
            Refusal(result));
    }

    [Fact]
    public async Task ARangeOfExactlyAThousandSteps_IsAnswered()
    {
        var h = await NewAsync();

        var report = Value(await h.Wip.GetWipReport(Now.AddDays(-1000).ToString("o"), Now.ToString("o"), default));

        Assert.Equal(1000, report.Steps.Count);
    }

    [Fact]
    public void TheRoute_AcceptsAKey()
    {
        var guard = typeof(WipReportController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
    }

    // ---- The answer ----

    [Fact]
    public async Task ANamelessRange_IsSevenDays_AndAnswersBothSlices()
    {
        var h = await NewAsync();

        var report = Value(await h.Wip.GetWipReport(null, null, default));

        Assert.Equal(Now.AddDays(-7), report.From);
        Assert.Equal(Now, report.To);
        Assert.Equal(1440, report.StepMinutes);
        Assert.Equal(7, report.Steps.Count);
        Assert.Equal([["story", "bug"], ["epic"]], report.Slices.Select(s => s.Types.ToArray()));
        Assert.All(report.Slices, s => Assert.Equal(7, s.Steps.Count));
    }

    [Fact]
    public async Task LoadParkedAndLimit_AreReadFromTheStoredRowsAndTrail()
    {
        var h = await NewAsync();
        await AddStoryAsync(h);
        var held = await AddStoryAsync(h);
        h.Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 1 });
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = held.Id, Actor = "ann", Kind = EfHatchIssueEvent.Held, At = Now.AddHours(-30),
            Payload = "{\"from\":false,\"to\":true}",
        });
        held.Held = true;
        await h.Db.SaveChangesAsync();

        var report = Value(await h.Wip.GetWipReport(Now.AddHours(-2).ToString("o"), Now.ToString("o"), default));

        var stories = report.Slices[0];
        Assert.Equal(2, stories.Steps.Count);
        Assert.All(stories.Steps, s =>
        {
            Assert.Equal(1, s.Load);
            Assert.Equal(1, s.Parked);
            Assert.Equal(1, s.Limit);
            Assert.True(s.AtLimit);
        });
        Assert.All(report.Slices[1].Steps, s => Assert.Null(s.Limit));
    }

    [Fact]
    public async Task ACallerWhoSeesNoProject_ReadsTheSameCounts()
    {
        var h = await NewAsync();
        await AddStoryAsync(h);
        h.Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = 3 });
        await h.Db.SaveChangesAsync();

        var window = (Now.AddHours(-2).ToString("o"), Now.ToString("o"));
        var everyone = Value(await h.Wip.GetWipReport(window.Item1, window.Item2, default));
        var nothing = Value(await h.WipSeeingNothing().GetWipReport(window.Item1, window.Item2, default));

        Assert.Equal(1, everyone.Slices[0].Steps[0].Load);
        Assert.Equal(everyone.Slices[0].Steps.Select(s => (s.Load, s.Parked, s.Limit)), nothing.Slices[0].Steps.Select(s => (s.Load, s.Parked, s.Limit)));
    }
}
