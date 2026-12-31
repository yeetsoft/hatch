using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/reports/consumption</c>: the work log loaded, folded by
/// <see cref="ConsumptionReport"/> and answered as a
/// <see cref="ConsumptionReportDto"/>, wired against the in-memory database.
/// </summary>
public class ReportsControllerConsumptionTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required ReportsController Reports { get; init; }
        public required int ProjectId { get; init; }
        public required int StatusId { get; init; }
        public required int OtherStatusId { get; init; }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 10 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        db.Add(project);
        db.AddRange(doing, done);
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db,
            Reports = new ReportsController(
                db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
            ProjectId = project.Id,
            StatusId = doing.Id,
            OtherStatusId = done.Id,
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static string Refusal(IActionResult result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result).Value);

    private static async Task<EfHatchIssue> AddIssueAsync(
        Harness h, string type, int statusId, long? parentId = null, int? projectId = null, int category = Categories.None)
    {
        var project = projectId ?? h.ProjectId;
        var issue = new EfHatchIssue
        {
            ProjectId = project,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == project) + 1,
            Type = type, Title = type, Description = "", StatusId = statusId, ParentId = parentId, Rank = 1024,
            CreatedBy = "ann", CreatedAt = Now, UpdatedAt = Now, Category = category,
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

    private static async Task SpendAsync(
        Harness h, long issueId, DateTimeOffset endedAt, long tokens = 100, decimal? costUsd = 1m, long durationMs = 1_000)
    {
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = issueId,
            SessionId = $"s-{Guid.NewGuid():N}",
            StartedAt = endedAt,
            EndedAt = endedAt,
            DurationMs = durationMs,
            CostUsd = costUsd,
            InputTokens = tokens,
            CreatedAt = endedAt,
        });
        await h.Db.SaveChangesAsync();
    }

    // ---- Refusals, in order ----

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(from, to, null, null, ct: default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(
            Now.ToString("o"), Now.AddDays(-1).ToString("o"), null, null, ct: default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    [Fact]
    public async Task AnOffsetOutOfRange_IsRefused_BeforeAnUnknownType()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(null, null, "saga", null, offsetMinutes: 1441, ct: default);

        Assert.Equal("an offset from UTC is minutes between -1440 and 1440 - not 1441", Refusal(result));
    }

    [Fact]
    public async Task AnUnknownType_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(null, null, "saga", null, ct: default);

        Assert.Equal($"a type is {string.Join(", ", EfHatchIssue.BoardTypes)} or all - not \"saga\"", Refusal(result));
    }

    [Fact]
    public async Task AnUnknownSort_IsRefused_BeforeABadLimit_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(null, null, null, "cheapest", limit: 0, ct: default);

        Assert.Equal("a sort is activity, tokens, cost or time - not \"cheapest\"", Refusal(result));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task ABadLimit_IsRefused(int limit)
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(null, null, null, null, limit: limit, ct: default);

        Assert.Equal($"a limit is between 1 and {ReportsController.MaxConsumptionRows} - not {limit}", Refusal(result));
    }

    [Fact]
    public async Task AnUnknownStatusId_IsRefused_BeforeAnUnknownProjectId()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(
            null, null, null, null, statusId: [999_999], projectId: [999_999], ct: default);

        Assert.Equal("there is no column 999999", Refusal(result));
    }

    [Fact]
    public async Task AnUnknownProjectId_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(null, null, null, null, projectId: [999_999], ct: default);

        Assert.Equal("there is no project 999999", Refusal(result));
    }

    // ---- type ----

    [Fact]
    public async Task TypeDefaultsToEpic_AndDropsOtherTypes()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var task = await AddIssueAsync(h, "task", h.StatusId);
        await SpendAsync(h, epic.Id, Now.AddDays(-1));
        await SpendAsync(h, task.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, ct: default));

        Assert.Equal("epic", report.Type);
        Assert.Equal([$"AER-{epic.Number}"], report.Rows.Select(r => r.Key));
    }

    [Fact]
    public async Task TypeEpic_ListsAWorkTicketWithChildren_BesideTheEpics_AndDropsOneWithNone()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var tree = await AddIssueAsync(h, "work", h.StatusId);
        var task = await AddIssueAsync(h, "task", h.StatusId, parentId: tree.Id);
        var alone = await AddIssueAsync(h, "work", h.StatusId);
        await SpendAsync(h, epic.Id, Now.AddDays(-1));
        await SpendAsync(h, task.Id, Now.AddDays(-1));
        await SpendAsync(h, alone.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, ct: default));

        Assert.Equal("epic", report.Type);
        Assert.Equal(
            new[] { $"AER-{epic.Number}", $"AER-{tree.Number}" }.Order(),
            report.Rows.Select(r => r.Key).Order());
    }

    [Fact]
    public async Task TypeWork_ListsEveryWorkTicket_WithChildrenOrWithout()
    {
        var h = await NewAsync();
        var tree = await AddIssueAsync(h, "work", h.StatusId);
        var task = await AddIssueAsync(h, "task", h.StatusId, parentId: tree.Id);
        var alone = await AddIssueAsync(h, "work", h.StatusId);
        await SpendAsync(h, task.Id, Now.AddDays(-1));
        await SpendAsync(h, alone.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, "work", null, ct: default));

        Assert.Equal("work", report.Type);
        Assert.Equal(
            new[] { $"AER-{tree.Number}", $"AER-{alone.Number}" }.Order(),
            report.Rows.Select(r => r.Key).Order());
    }

    [Fact]
    public async Task TypeStory_ListsStoriesAlone_NotWorkTickets()
    {
        var h = await NewAsync();
        var story = await AddIssueAsync(h, "story", h.StatusId);
        var alone = await AddIssueAsync(h, "work", h.StatusId);
        await SpendAsync(h, story.Id, Now.AddDays(-1));
        await SpendAsync(h, alone.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, "story", null, ct: default));

        Assert.Equal([$"AER-{story.Number}"], report.Rows.Select(r => r.Key));
    }

    [Fact]
    public async Task TypeAmbition_IsAccepted_AndListsOnlyAmbitions()
    {
        var h = await NewAsync();
        var ambition = await AddIssueAsync(h, "ambition", h.StatusId);
        var epic = await AddIssueAsync(h, "epic", h.StatusId, parentId: ambition.Id);
        await SpendAsync(h, ambition.Id, Now.AddDays(-1));
        await SpendAsync(h, epic.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, "ambition", null, ct: default));

        Assert.Equal("ambition", report.Type);
        Assert.Equal([$"AER-{ambition.Number}"], report.Rows.Select(r => r.Key));
    }

    [Fact]
    public async Task TypeAll_ListsEveryType()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var task = await AddIssueAsync(h, "task", h.StatusId);
        await SpendAsync(h, epic.Id, Now.AddDays(-1));
        await SpendAsync(h, task.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, "all", null, ct: default));

        Assert.Equal("all", report.Type);
        Assert.Equal(2, report.Rows.Count);
    }

    // ---- category ----

    [Fact]
    public async Task AnUnknownCategory_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumption(null, null, null, null, category: "chore", ct: default);

        Assert.Equal(Categories.Unknown("chore"), Refusal(result));
    }

    [Fact]
    public async Task AnUnknownCategory_IsRefused_AfterTheTypeAndBeforeTheSort()
    {
        var h = await NewAsync();

        Assert.Equal(
            $"a type is {string.Join(", ", EfHatchIssue.BoardTypes)} or all - not \"saga\"",
            Refusal(await h.Reports.GetConsumption(null, null, "saga", null, category: "chore", ct: default)));
        Assert.Equal(
            Categories.Unknown("chore"),
            Refusal(await h.Reports.GetConsumption(null, null, null, "cheapest", category: "chore", ct: default)));
    }

    [Fact]
    public async Task ABlankCategory_ReadsAsLeftOut()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        await SpendAsync(h, epic.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, category: "  ", ct: default));

        Assert.Null(report.Category);
        Assert.Single(report.Rows);
    }

    [Fact]
    public async Task ALeftOutCategory_AnswersWhatItDidBefore()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId, category: Categories.Feature);
        await SpendAsync(h, epic.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, ct: default));

        Assert.Null(report.Category);
        Assert.Equal(1, report.Totals.Sessions);
    }

    [Fact]
    public async Task CategoryBug_CountsABugWithNone_AndCategoryNone_LeavesItOut()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId, category: Categories.Feature);
        var feature = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id, category: Categories.Feature);
        var bug = await AddIssueAsync(h, "bug", h.StatusId, parentId: epic.Id);
        var oldTask = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id);
        await SpendAsync(h, feature.Id, Now.AddDays(-3), tokens: 10);
        await SpendAsync(h, bug.Id, Now.AddDays(-2), tokens: 200);
        await SpendAsync(h, oldTask.Id, Now.AddDays(-1), tokens: 3_000);

        var bugs = Value(await h.Reports.GetConsumption(null, null, null, null, category: "bug", ct: default));
        var none = Value(await h.Reports.GetConsumption(null, null, null, null, category: "none", ct: default));

        Assert.Equal("bug", bugs.Category);
        Assert.Equal("epic", bugs.Type);
        Assert.Equal(200, bugs.Totals.InputTokens);
        Assert.Equal([$"AER-{epic.Number}"], bugs.Rows.Select(r => r.Key));
        Assert.Equal(200, bugs.Rows.Single().Totals.InputTokens);
        Assert.Equal(3_000, none.Totals.InputTokens);
    }

    [Fact]
    public async Task AnEpicWithNoTicketOfTheCategory_IsNotARow()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var task = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id, category: Categories.Feature);
        await SpendAsync(h, task.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, category: "bug", ct: default));

        Assert.Empty(report.Rows);
        Assert.Equal(0, report.Matched);
        Assert.Equal(0, report.Totals.Sessions);
        Assert.Null(report.FirstSessionAt);
        Assert.Null(report.LastSessionAt);
    }

    [Fact]
    public async Task TheThreeCategories_AddUpToTheTotalWithNone()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var feature = await AddIssueAsync(h, "story", h.StatusId, parentId: epic.Id, category: Categories.Feature);
        var bug = await AddIssueAsync(h, "bug", h.StatusId, parentId: epic.Id);
        var taggedBug = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id, category: Categories.Bug);
        var plain = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id);
        // A bug-type ticket given a category of its own counts as that category, not as a bug.
        var featureBug = await AddIssueAsync(h, "bug", h.StatusId, parentId: epic.Id, category: Categories.Feature);
        await SpendAsync(h, feature.Id, Now.AddDays(-5), tokens: 1);
        await SpendAsync(h, bug.Id, Now.AddDays(-4), tokens: 20);
        await SpendAsync(h, taggedBug.Id, Now.AddDays(-3), tokens: 300);
        await SpendAsync(h, plain.Id, Now.AddDays(-2), tokens: 4_000);
        await SpendAsync(h, featureBug.Id, Now.AddDays(-1), tokens: 50_000);

        var whole = Value(await h.Reports.GetConsumption(null, null, null, null, ct: default));
        var features = Value(await h.Reports.GetConsumption(null, null, null, null, category: "feature", ct: default));
        var bugs = Value(await h.Reports.GetConsumption(null, null, null, null, category: "bug", ct: default));
        var none = Value(await h.Reports.GetConsumption(null, null, null, null, category: "none", ct: default));

        Assert.Equal(50_001, features.Totals.InputTokens);
        Assert.Equal(320, bugs.Totals.InputTokens);
        Assert.Equal(4_000, none.Totals.InputTokens);
        Assert.Equal(whole.Totals.InputTokens, features.Totals.InputTokens + bugs.Totals.InputTokens + none.Totals.InputTokens);
        Assert.Equal(whole.Totals.Sessions, features.Totals.Sessions + bugs.Totals.Sessions + none.Totals.Sessions);
        Assert.Equal(whole.Totals.CostUsd, features.Totals.CostUsd + bugs.Totals.CostUsd + none.Totals.CostUsd);
    }

    [Fact]
    public async Task TheFirstAndLastSession_AreOfTheCategory()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var feature = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id, category: Categories.Feature);
        var plain = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id);

        // More plain sessions than one page, on either side of the one feature session.
        for (var i = 0; i < 30; i++) await SpendAsync(h, plain.Id, Now.AddDays(-10).AddHours(i));
        await SpendAsync(h, feature.Id, Now.AddDays(-5));
        for (var i = 0; i < 30; i++) await SpendAsync(h, plain.Id, Now.AddDays(-2).AddHours(i));

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, category: "feature", ct: default));

        Assert.Equal(Now.AddDays(-5), report.FirstSessionAt);
        Assert.Equal(Now.AddDays(-5), report.LastSessionAt);
        Assert.Equal(Now.AddDays(-5), report.History.LastSessionAt);
    }

    // ---- statusId ----

    [Fact]
    public async Task TwoStatusIds_ReadAsEither()
    {
        var h = await NewAsync();
        var inDoing = await AddIssueAsync(h, "epic", h.StatusId);
        var inDone = await AddIssueAsync(h, "epic", h.OtherStatusId);
        await SpendAsync(h, inDoing.Id, Now.AddDays(-1));
        await SpendAsync(h, inDone.Id, Now.AddDays(-1));

        var report = Value(await h.Reports.GetConsumption(
            null, null, null, null, statusId: [h.StatusId, h.OtherStatusId], ct: default));

        Assert.Equal(2, report.Rows.Count);
    }

    // ---- limit vs. matched/totals ----

    [Fact]
    public async Task ACappedTable_StillAddsUpHonestly()
    {
        var h = await NewAsync();
        var one = await AddIssueAsync(h, "epic", h.StatusId);
        var two = await AddIssueAsync(h, "epic", h.StatusId);
        var three = await AddIssueAsync(h, "epic", h.StatusId);
        await SpendAsync(h, one.Id, Now.AddDays(-1), tokens: 100);
        await SpendAsync(h, two.Id, Now.AddDays(-2), tokens: 200);
        await SpendAsync(h, three.Id, Now.AddDays(-3), tokens: 300);

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, limit: 1, ct: default));

        Assert.Equal(1, report.Rows.Count);
        Assert.Equal(3, report.Matched);
        Assert.Equal(3, report.Totals.Sessions);
        Assert.Equal(600, report.Totals.TotalTokens);
    }

    // ---- nesting ----

    [Fact]
    public async Task ASubEpicsSessions_CreditItsOwnRowAndItsParents_AndTheTotalOnce()
    {
        var h = await NewAsync();
        var parentEpic = await AddIssueAsync(h, "epic", h.StatusId);
        var subEpic = await AddIssueAsync(h, "epic", h.StatusId, parentId: parentEpic.Id);
        await SpendAsync(h, subEpic.Id, Now.AddDays(-1), tokens: 1_000);

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, ct: default));

        Assert.Equal(2, report.Rows.Count);
        Assert.All(report.Rows, r => Assert.Equal(1_000, r.Totals.TotalTokens));
        Assert.Equal(1, report.Totals.Sessions);
        Assert.Equal(1_000, report.Totals.TotalTokens);
        Assert.Equal($"AER-{parentEpic.Number}", report.Rows.Single(r => r.Key == $"AER-{subEpic.Number}").ParentKey);
    }

    [Fact]
    public async Task AWorkTicketInsideAnother_IsItsOwnRow_AndCreditsItsParent_AndTheTotalOnce()
    {
        var h = await NewAsync();
        var outer = await AddIssueAsync(h, "work", h.StatusId);
        var inner = await AddIssueAsync(h, "work", h.StatusId, parentId: outer.Id);
        var task = await AddIssueAsync(h, "task", h.StatusId, parentId: inner.Id);
        await SpendAsync(h, task.Id, Now.AddDays(-1), tokens: 1_000);

        var report = Value(await h.Reports.GetConsumption(null, null, null, null, ct: default));

        Assert.Equal(2, report.Rows.Count);
        Assert.All(report.Rows, r => Assert.Equal(1_000, r.Totals.TotalTokens));
        Assert.Equal(1, report.Totals.Sessions);
        Assert.Equal(1_000, report.Totals.TotalTokens);
        Assert.Equal($"AER-{outer.Number}", report.Rows.Single(r => r.Key == $"AER-{inner.Number}").ParentKey);
    }

    // ---- who may read it ----

    [Fact]
    public void TheRoute_AcceptsAKey()
    {
        var guard = typeof(ReportsController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
    }

    // ---- GetConsumptionCsv ----

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private static async Task<FileContentResult> CsvOf(Harness h,
        string? from = null, string? to = null, string? type = null, string? sort = null,
        int offsetMinutes = 0, List<int>? statusId = null, List<int>? projectId = null) =>
        Assert.IsType<FileContentResult>(await h.Reports.GetConsumptionCsv(
            from, to, type, sort, offsetMinutes, statusId, projectId, ct: default));

    [Theory]
    [InlineData("yesterday-ish", null)]
    [InlineData(null, "not a date")]
    public async Task Csv_AnUnparseableBound_IsRefused_NamingIt(string? from, string? to)
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(from, to, null, null, ct: default);

        Assert.Equal(RangeBounds.NotAnInstant(from ?? to), Refusal(result));
    }

    [Fact]
    public async Task Csv_AnInvertedRange_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(
            Now.ToString("o"), Now.AddDays(-1).ToString("o"), null, null, ct: default);

        Assert.Equal("a range ends before it begins", Refusal(result));
    }

    [Fact]
    public async Task Csv_AnOffsetOutOfRange_IsRefused_BeforeAnUnknownType()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(null, null, "saga", null, offsetMinutes: 1441, ct: default);

        Assert.Equal("an offset from UTC is minutes between -1440 and 1440 - not 1441", Refusal(result));
    }

    [Fact]
    public async Task Csv_AnUnknownType_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(null, null, "saga", null, ct: default);

        Assert.Equal($"a type is {string.Join(", ", EfHatchIssue.BoardTypes)} or all - not \"saga\"", Refusal(result));
    }

    [Fact]
    public async Task Csv_AnUnknownCategory_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(null, null, null, null, category: "chore", ct: default);

        Assert.Equal(Categories.Unknown("chore"), Refusal(result));
    }

    [Fact]
    public async Task Csv_ACategory_DropsTheSessionsOfOtherCategories()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        var bug = await AddIssueAsync(h, "bug", h.StatusId, parentId: epic.Id);
        var plain = await AddIssueAsync(h, "task", h.StatusId, parentId: epic.Id);
        await SpendAsync(h, bug.Id, Now.AddDays(-2), tokens: 7_777);
        await SpendAsync(h, plain.Id, Now.AddDays(-1), tokens: 9_999);

        var file = Assert.IsType<FileContentResult>(
            await h.Reports.GetConsumptionCsv(null, null, null, null, category: "bug", ct: default));
        var body = System.Text.Encoding.UTF8.GetString(file.FileContents);

        Assert.Contains("7777", body);
        Assert.DoesNotContain("9999", body);
    }

    [Fact]
    public async Task Csv_AnUnknownSort_IsRefused_NamingTheChoices()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(null, null, null, "cheapest", ct: default);

        Assert.Equal("a sort is activity, tokens, cost or time - not \"cheapest\"", Refusal(result));
    }

    [Fact]
    public async Task Csv_AnUnknownStatusId_IsRefused_BeforeAnUnknownProjectId()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(
            null, null, null, null, statusId: [999_999], projectId: [999_999], ct: default);

        Assert.Equal("there is no column 999999", Refusal(result));
    }

    [Fact]
    public async Task Csv_AnUnknownProjectId_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Reports.GetConsumptionCsv(null, null, null, null, projectId: [999_999], ct: default);

        Assert.Equal("there is no project 999999", Refusal(result));
    }

    [Fact]
    public void Csv_HasNoLimitParameter()
    {
        Assert.Null(typeof(ReportsController).GetMethod(nameof(ReportsController.GetConsumptionCsv))!
            .GetParameters().FirstOrDefault(p => p.Name == "limit"));
    }

    [Fact]
    public async Task Csv_AnswersTheContentTypeAndTheFileName()
    {
        var h = await NewAsync();

        var file = await CsvOf(h, from: "2026-09-01", to: "2026-09-05");

        Assert.Equal("text/csv; charset=utf-8", file.ContentType);
        Assert.Equal("consumption-2026-09-01-2026-09-05.csv", file.FileDownloadName);
    }

    [Fact]
    public async Task Csv_OpensWithTheUtf8Bom()
    {
        var h = await NewAsync();
        var epic = await AddIssueAsync(h, "epic", h.StatusId);
        await SpendAsync(h, epic.Id, Now.AddDays(-1));

        var file = await CsvOf(h);

        Assert.Equal(Utf8Bom, file.FileContents.Take(3));
    }

    [Fact]
    public async Task Csv_ListsEveryRow_PastTheJsonRoutesDefaultCap()
    {
        var h = await NewAsync();

        for (var i = 0; i < 150; i++)
        {
            var epic = await AddIssueAsync(h, "epic", h.StatusId);
            await SpendAsync(h, epic.Id, Now.AddDays(-1));
        }

        var file = await CsvOf(h);
        var body = System.Text.Encoding.UTF8.GetString(file.FileContents.Skip(3).ToArray());
        var records = body.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(151, records.Length);

        var capped = Value(await h.Reports.GetConsumption(null, null, null, null, limit: 1, ct: default));
        Assert.Equal(1, capped.Rows.Count);
        Assert.Equal(150, capped.Matched);
    }
}
