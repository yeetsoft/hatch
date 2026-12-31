using System.Reflection;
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
/// <c>GET /api/reports/velocity</c>: how many increments and epics shipped in each
/// period, read off <see cref="EfHatchIssue.ClosedAt"/> and answered as a <see cref="VelocityDto"/>,
/// wired against the in-memory database.
/// </summary>
public class ReportsControllerVelocityTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required ReportsController Reports { get; init; }
        public required int ProjectId { get; init; }
        public required int OtherId { get; init; }
        public required int ListId { get; init; }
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

    /// <summary>Two board projects, a list, and a board of three columns: doing, done (terminal) and parked (deferred), plus one both terminal and deferred.</summary>
    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LST", Name = "A list", Kind = ProjectKinds.List, CreatedAt = Now };
        var statuses = new[]
        {
            new EfHatchStatus { Name = "doing", SortOrder = 10 },
            new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true },
            new EfHatchStatus { Name = "parked", SortOrder = 30, IsDeferred = true },
            new EfHatchStatus { Name = "both", SortOrder = 40, IsTerminal = true, IsDeferred = true },
        };
        db.AddRange(project, other, list);
        db.AddRange(statuses);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Reports = new ReportsController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
            ProjectId = project.Id,
            OtherId = other.Id,
            ListId = list.Id,
            Status = statuses.ToDictionary(s => s.Name, s => s.Id),
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    /// <summary>An issue created long before the range, in <paramref name="status"/>, closed at <paramref name="closedAt"/> when it has one.</summary>
    private static async Task<EfHatchIssue> AddAsync(
        Harness h, int projectId, string type = "task", string status = "done", DateTimeOffset? closedAt = null, EfHatchIssue? parent = null)
    {
        var issue = new EfHatchIssue
        {
            ProjectId = projectId,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == projectId) + 1,
            Type = type, Title = type, Description = "", StatusId = h.Status[status], Rank = 1024,
            ParentId = parent?.Id, ClosedAt = closedAt,
            CreatedBy = "ann", CreatedAt = Now.AddDays(-200), UpdatedAt = Now.AddDays(-200),
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static string At(DateTimeOffset at) => at.ToString("O");

    // ---- What counts ----

    [Fact]
    public async Task TwoLeavesClosedInOnePeriod_CountOnceEach_AndOneOutsideTheRangeNot()
    {
        var h = await NewAsync();
        var to = Now;
        await AddAsync(h, h.ProjectId, closedAt: to.AddHours(-1));
        await AddAsync(h, h.ProjectId, closedAt: to.AddHours(-2));
        await AddAsync(h, h.ProjectId, closedAt: to.AddDays(-30));

        var velocity = Value(await h.Reports.GetVelocity(At(to.AddHours(-4)), At(to), null, 240, default));

        var bucket = Assert.Single(velocity.Buckets);
        Assert.Equal(2, bucket.Increments);
        Assert.Equal(0, bucket.Epics);
        Assert.Equal(2, velocity.Totals.Increments);
    }

    [Fact]
    public async Task AnEpicWithStories_CountsAsAnEpicAndNotAnIncrement_AndOneWithNone_AsBoth()
    {
        var h = await NewAsync();
        var closed = Now.AddHours(-1);
        var parent = await AddAsync(h, h.ProjectId, "epic", closedAt: closed);
        await AddAsync(h, h.ProjectId, "story", closedAt: closed, parent: parent);
        await AddAsync(h, h.ProjectId, "epic", closedAt: closed);

        var velocity = Value(await h.Reports.GetVelocity(At(Now.AddHours(-4)), At(Now), null, 240, default));

        // The story is an increment; the epic with a child is not; the childless epic is both.
        Assert.Equal(2, velocity.Totals.Increments);
        Assert.Equal(2, velocity.Totals.Epics);
    }

    [Fact]
    public async Task AWorkTicketWithChildren_CountsAsAnEpicAndNotAnIncrement_AndOneWithNone_AsAnIncrementAlone()
    {
        var h = await NewAsync();
        var closed = Now.AddHours(-1);
        var tree = await AddAsync(h, h.ProjectId, "work", closedAt: closed);
        await AddAsync(h, h.ProjectId, "task", closedAt: closed, parent: tree);
        await AddAsync(h, h.ProjectId, "work", closedAt: closed);

        var velocity = Value(await h.Reports.GetVelocity(At(Now.AddHours(-4)), At(Now), null, 240, default));

        // The task and the childless work ticket are increments; the work ticket with a child is an epic alone.
        Assert.Equal(2, velocity.Totals.Increments);
        Assert.Equal(1, velocity.Totals.Epics);
    }

    [Fact]
    public async Task ATicketClosedAgain_CountsOnce_InThePeriodOfItsLaterClose_AndOneReopenedDoesNot()
    {
        var h = await NewAsync();
        var again = await AddAsync(h, h.ProjectId, closedAt: Now.AddHours(-9));
        // Its close moves forward when it is closed a second time, as the board stamps it.
        again.ClosedAt = Now.AddHours(-1);
        await h.Db.SaveChangesAsync();
        await AddAsync(h, h.ProjectId, status: "doing", closedAt: null);

        var velocity = Value(await h.Reports.GetVelocity(At(Now.AddHours(-12)), At(Now), null, 240, default));

        Assert.Equal(1, velocity.Totals.Increments);
        Assert.Equal(1, velocity.Buckets[^1].Increments);
        Assert.Equal(0, velocity.Buckets[0].Increments);
    }

    [Fact]
    public async Task ADeferredColumn_AColumnBothTerminalAndDeferred_AndATodoOnAList_NeverCount()
    {
        var h = await NewAsync();
        var closed = Now.AddHours(-1);
        await AddAsync(h, h.ProjectId, status: "parked", closedAt: closed);
        await AddAsync(h, h.ProjectId, status: "both", closedAt: closed);
        await AddAsync(h, h.ListId, "todo", closedAt: closed);

        var velocity = Value(await h.Reports.GetVelocity(At(Now.AddHours(-4)), At(Now), null, 240, default));

        Assert.Equal(0, velocity.Totals.Increments);
        Assert.Equal(0, velocity.Totals.Epics);
    }

    [Fact]
    public async Task AClose_AtTheRangesEnd_IsOut_AndOneAtItsStart_IsIn()
    {
        var h = await NewAsync();
        var from = Now.AddHours(-8);
        await AddAsync(h, h.ProjectId, closedAt: Now);
        await AddAsync(h, h.ProjectId, closedAt: from);

        var velocity = Value(await h.Reports.GetVelocity(At(from), At(Now), null, 240, default));

        Assert.Equal(1, velocity.Totals.Increments);
        Assert.Equal(1, velocity.Buckets[0].Increments);
        Assert.Equal(0, velocity.Buckets[1].Increments);
    }

    [Fact]
    public async Task AClose_OnABoundaryBetweenPeriods_BelongsToTheOneItBegins()
    {
        var h = await NewAsync();
        await AddAsync(h, h.ProjectId, closedAt: Now.AddHours(-4));

        var velocity = Value(await h.Reports.GetVelocity(At(Now.AddHours(-12)), At(Now), null, 240, default));

        Assert.Equal([0, 0, 1], velocity.Buckets.Select(b => b.Increments));
    }

    // ---- The periods ----

    [Fact]
    public async Task TheLastPeriod_EndsAtTo_AndARangeThatIsNotWhole_HasAShortFirstPeriod()
    {
        var h = await NewAsync();
        var from = Now.AddMinutes(-(2 * 240 + 90));

        var velocity = Value(await h.Reports.GetVelocity(At(from), At(Now), null, 240, default));

        Assert.Equal(3, velocity.Buckets.Count);
        Assert.Equal(Now, velocity.Buckets[^1].End);
        Assert.Equal(from, velocity.Buckets[0].Start);
        Assert.Equal(TimeSpan.FromMinutes(90), velocity.Buckets[0].End - velocity.Buckets[0].Start);
        for (var i = 1; i < velocity.Buckets.Count; i++)
        {
            Assert.Equal(velocity.Buckets[i - 1].End, velocity.Buckets[i].Start);
            Assert.Equal(TimeSpan.FromMinutes(240), velocity.Buckets[i].End - velocity.Buckets[i].Start);
        }
    }

    [Fact]
    public async Task TheMean_IsEachTotalOverTheRangeInPeriods_AndUnrounded()
    {
        var h = await NewAsync();
        // 2.5 periods of 240 minutes, three leaves and an epic.
        var from = Now.AddMinutes(-600);
        foreach (var hours in new[] { 1, 2, 6 }) await AddAsync(h, h.ProjectId, closedAt: Now.AddHours(-hours));
        await AddAsync(h, h.ProjectId, "epic", closedAt: Now.AddHours(-3));

        var velocity = Value(await h.Reports.GetVelocity(At(from), At(Now), null, 240, default));

        Assert.Equal(4, velocity.Totals.Increments);
        Assert.Equal(4 / 2.5, velocity.MeanPerBucket.Increments, 10);
        Assert.Equal(1 / 2.5, velocity.MeanPerBucket.Epics, 10);
    }

    [Fact]
    public async Task ARangeOfNoLength_HasNoPeriodsAndAMeanOfZero()
    {
        var h = await NewAsync();
        await AddAsync(h, h.ProjectId, closedAt: Now.AddHours(-1));

        var velocity = Value(await h.Reports.GetVelocity(At(Now), At(Now), null, null, default));

        Assert.Empty(velocity.Buckets);
        Assert.Equal(0, velocity.Totals.Increments);
        Assert.Equal(0, velocity.MeanPerBucket.Increments);
    }

    [Fact]
    public async Task TheFrom_IsPulledForwardToTheFirstIssuesCreation()
    {
        var h = await NewAsync();
        var created = Now.AddHours(-6);
        var issue = await AddAsync(h, h.ProjectId, closedAt: Now.AddHours(-1));
        issue.CreatedAt = created;
        await h.Db.SaveChangesAsync();

        var velocity = Value(await h.Reports.GetVelocity(At(Now.AddDays(-30)), At(Now), null, 240, default));

        Assert.Equal(created, velocity.From);
        Assert.Equal(created, velocity.Buckets[0].Start);
        Assert.Equal(2, velocity.Buckets.Count);
    }

    [Fact]
    public async Task WithNoRange_ItIsTheNinetyDaysEndingNow_InPeriodsOfFourHours()
    {
        var h = await NewAsync();
        await AddAsync(h, h.ProjectId, closedAt: Now.AddHours(-1));

        var velocity = Value(await h.Reports.GetVelocity(null, null, null, null, default));

        Assert.Equal(240, velocity.BucketMinutes);
        Assert.Equal(Now, velocity.To);
        Assert.Equal(1, velocity.Totals.Increments);
    }

    // ---- Which projects ----

    [Fact]
    public async Task AProject_NarrowsEveryCount()
    {
        var h = await NewAsync();
        var closed = Now.AddHours(-1);
        await AddAsync(h, h.ProjectId, closedAt: closed);
        await AddAsync(h, h.OtherId, closedAt: closed);
        await AddAsync(h, h.OtherId, "epic", closedAt: closed);

        var both = Value(await h.Reports.GetVelocity(At(Now.AddHours(-4)), At(Now), null, 240, default));
        var one = Value(await h.Reports.GetVelocity(At(Now.AddHours(-4)), At(Now), ["aer"], 240, default));
        var empty = Value(await h.Reports.GetVelocity(At(Now.AddHours(-4)), At(Now), [" "], 240, default));

        Assert.Equal(3, both.Totals.Increments);
        Assert.Equal(1, one.Totals.Increments);
        Assert.Equal(0, one.Totals.Epics);
        Assert.Equal(both.Totals, empty.Totals);
    }

    [Fact]
    public async Task ACaller_ScopedToOneProject_NeverCountsAnothers()
    {
        var h = await NewAsync();
        var closed = Now.AddHours(-1);
        await AddAsync(h, h.ProjectId, closedAt: closed);
        await AddAsync(h, h.OtherId, closedAt: closed);

        var velocity = Value(await h.ReportsSeeing(h.ProjectId).GetVelocity(At(Now.AddHours(-4)), At(Now), null, 240, default));

        Assert.Equal(1, velocity.Totals.Increments);
    }

    [Fact]
    public async Task AnEpic_WhoseChildIsInAProjectTheCallerCannotSee_IsNotAnIncrement()
    {
        var h = await NewAsync();
        var closed = Now.AddHours(-1);
        var epic = await AddAsync(h, h.ProjectId, "epic", closedAt: closed);
        await AddAsync(h, h.OtherId, "story", status: "doing", parent: epic);

        var velocity = Value(await h.ReportsSeeing(h.ProjectId).GetVelocity(At(Now.AddHours(-4)), At(Now), null, 240, default));

        Assert.Equal(0, velocity.Totals.Increments);
        Assert.Equal(1, velocity.Totals.Epics);
    }

    // ---- What it refuses ----

    [Fact]
    public async Task AnUnknownProject_IsRefused_ByName_AndSoIsAList()
    {
        var h = await NewAsync();

        Assert.Contains("there is no project NOPE", Refusal(await h.Reports.GetVelocity(null, null, ["nope"], null, default)));
        Assert.Contains("there is no project LST", Refusal(await h.Reports.GetVelocity(null, null, ["lst"], null, default)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10081)]
    public async Task ABucketLength_OutsideOneToAWeek_IsRefused(int minutes)
    {
        var h = await NewAsync();

        Assert.Contains($"not {minutes}", Refusal(await h.Reports.GetVelocity(null, null, null, minutes, default)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10080)]
    public async Task ABucketLength_AtEitherEnd_IsAccepted(int minutes)
    {
        var h = await NewAsync();
        var to = Now;

        var velocity = Value(await h.Reports.GetVelocity(At(to.AddHours(-1)), At(to), null, minutes, default));

        Assert.Equal(minutes, velocity.BucketMinutes);
    }

    [Fact]
    public async Task ARange_NeedingMoreThanTheCap_IsRefused_AndOneAtTheCapIsNot()
    {
        var h = await NewAsync();
        var cap = WorkLogController.MaxBuckets;

        var over = Refusal(await h.Reports.GetVelocity(At(Now.AddMinutes(-(cap + 1))), At(Now), null, 1, default));
        var at = Value(await h.Reports.GetVelocity(At(Now.AddMinutes(-cap)), At(Now), null, 1, default));

        Assert.Contains($"{cap + 1} buckets is more than the {cap}", over);
        Assert.Equal(cap, at.Buckets.Count);
    }

    [Fact]
    public async Task ABadOrInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        Assert.Equal(RangeBounds.EndsBeforeItBegins, Refusal(await h.Reports.GetVelocity(At(Now), At(Now.AddDays(-1)), null, null, default)));
        Assert.Equal(RangeBounds.NotAnInstant("soon"), Refusal(await h.Reports.GetVelocity("soon", null, null, null, default)));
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
    [InlineData(typeof(VelocityDto), new[] { "From", "To", "BucketMinutes", "Buckets", "Totals", "MeanPerBucket" })]
    [InlineData(typeof(VelocityBucketDto), new[] { "Start", "End", "Increments", "Epics" })]
    [InlineData(typeof(VelocityCountsDto), new[] { "Increments", "Epics" })]
    [InlineData(typeof(VelocityMeanDto), new[] { "Increments", "Epics" })]
    public void TheDtos_CarryCounts_AndNoIssue(Type dto, string[] expected)
    {
        var names = dto.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.Name != "EqualityContract")
            .Select(p => p.Name);

        Assert.Equal(expected.Order(), names.Order());
    }
}
