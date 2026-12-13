using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What an HQL query becomes in the Postgres that ships. The in-memory
/// provider treats a comparison with null as a plain bool; Postgres reads it as
/// unknown, which is the very thing HQL promises never to be - so "!= lists
/// what = leaves out" is proved here, on the SQL, and not only on the model.
///
/// <para>Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c>
/// sets it.</para>
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class SearchHqlDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] Everything = ["AAA-1", "AAA-2", "AAA-3", "BBB-1", "BBB-2"];

    // ---- True or false, never unknown ----

    [SkippableTheory]
    [InlineData("parent = AAA-2", "parent != AAA-2")]
    [InlineData("parent in (AAA-1, BBB-1)", "parent not in (AAA-1, BBB-1)")]
    [InlineData("parent is empty", "parent is not empty")]
    [InlineData("key = AAA-1", "key != AAA-1")]
    [InlineData("project = AAA", "project != AAA")]
    [InlineData("type = epic", "type != epic")]
    [InlineData("status = todo", "status != todo")]
    [InlineData("column in (todo, done)", "column not in (todo, done)")]
    [InlineData("under = AAA-1", "under != AAA-1")]
    [InlineData("under in (AAA-1, BBB-1)", "under not in (AAA-1, BBB-1)")]
    [InlineData("priority = normal", "priority != normal")]
    [InlineData("priority in (low, paused)", "priority not in (low, paused)")]
    [InlineData("priority >= expedited", "priority < expedited")]
    public async Task TheNegativeOperators_ListExactlyWhatThePositiveLeavesOut(string positive, string negative)
    {
        var h = await NewAsync();

        var yes = await h.KeysAsync(h.Search, positive);
        var no = await h.KeysAsync(h.Search, negative);

        Assert.Empty(yes.Intersect(no));
        Assert.Equal(Everything.Order(), yes.Concat(no).Order());
    }

    [SkippableFact]
    public async Task ParentNotEqual_ListsTheIssuesWithNoParentToo()
    {
        var h = await NewAsync();

        Assert.Equal(["BBB-2", "BBB-1", "AAA-3", "AAA-1"], await h.KeysAsync(h.Search, "parent != AAA-1"));
    }

    [SkippableFact]
    public async Task NotOverAJoin_IsTheComplementOfTheJoin()
    {
        var h = await NewAsync();

        var joined = await h.KeysAsync(h.Search, "parent = AAA-1 or type = epic and project = AAA");
        var negated = await h.KeysAsync(h.Search, "not (parent = AAA-1 or type = epic and project = AAA)");

        Assert.Empty(joined.Intersect(negated));
        Assert.Equal(Everything.Order(), joined.Concat(negated).Order());
    }

    [SkippableFact]
    public async Task Under_ListsWhatAncestorKeyLists()
    {
        var h = await NewAsync();
        var issues = new IssuesController(h.Db, new RankService(h.Db), new StubActorDirectory(), TestClaims.With(), null!, new FakeTimeProvider(Now), new ProjectAccess(h.Db, new StubActorDirectory()));

        var ancestor = ((IEnumerable<IssueCardDto>)(await issues.SearchIssues(null, null, null, null, "AAA-1", null, null, default)).Value!).Select(c => c.Key);

        Assert.Equal(ancestor.Order(), (await h.KeysAsync(h.Search, "under = AAA-1")).Order());
    }

    [SkippableFact]
    public async Task TheTotalCountsEveryMatch_AndAColumnIsFoundByLettersAndDigits()
    {
        var h = await NewAsync();

        var page = await h.Search.GetSearch("status = \"TO-DO\"", null, null, null, null, null, null, null, 1, 1, default, "hql");

        Assert.Equal(4, page.Value!.Total);
        Assert.Single(page.Value.Hits);
    }

    // ---- The reader's scope ----

    [SkippableFact]
    public async Task AReaderScopedToOneProject_FindsNothingTheyCouldNotFindBefore_AndIsRefusedAlikeForAbsentAndUnseen()
    {
        var h = await NewAsync();
        var scoped = h.ScopedTo(h.A);

        Assert.Equal(["AAA-3", "AAA-2", "AAA-1"], await h.KeysAsync(scoped, "parent is empty or parent is not empty"));
        Assert.Empty(await h.KeysAsync(scoped, "project != AAA"));

        foreach (var (beyond, absent) in new[]
        {
            ("project = BBB", "project = ZZZ"),
            ("key = BBB-1", "key = ZZZ-1"),
            ("parent = BBB-1", "parent = ZZZ-1"),
            ("under = BBB-1", "under = ZZZ-1"),
        })
        {
            var seen = Assert.IsType<BadRequestObjectResult>((await scoped.GetSearch(beyond, null, null, null, null, null, null, null, 50, 0, default, "hql")).Result).Value!.ToString()!;
            var missing = Assert.IsType<BadRequestObjectResult>((await scoped.GetSearch(absent, null, null, null, null, null, null, null, 50, 0, default, "hql")).Result).Value!.ToString()!;

            Assert.Equal(seen.Replace("BBB", "ZZZ"), missing);
        }
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required SearchController Search { get; init; }

        public required HatchContext Db { get; init; }

        public required DbContextOptions<HatchContext> Options { get; init; }

        public required int A { get; init; }

        public SearchController ScopedTo(int projectId) =>
            new(ScopeSeed.Request(Options, ScopeSeed.Only(projectId)), new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now));

        public async Task<string[]> KeysAsync(SearchController controller, string q)
        {
            var result = await controller.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql");
            return (result.Value ?? throw new InvalidOperationException(Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString()))
                .Hits.Select(h => h.Card.Key).ToArray();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - an HQL condition is only as good as the SQL it becomes. " +
            "Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;
        var db = new HatchContext(options);

        var a = new EfHatchProject { Key = "AAA", Name = "A", CreatedAt = Now };
        var b = new EfHatchProject { Key = "BBB", Name = "B", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "To Do", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 90, IsTerminal = true };
        db.AddRange(a, b, todo, done);
        await db.SaveChangesAsync();

        EfHatchIssue Issue(EfHatchProject project, int number, string type, EfHatchStatus status, long? parentId, int day) => new()
        {
            ProjectId = project.Id,
            Number = number,
            Type = type,
            Title = $"{project.Key} {number}",
            Description = "",
            StatusId = status.Id,
            ParentId = parentId,
            Rank = 1024L * number,
            CreatedBy = "operator",
            CreatedAt = Now.AddDays(day),
            UpdatedAt = Now,
        };

        var a1 = Issue(a, 1, "epic", todo, null, 0);
        var b1 = Issue(b, 1, "story", todo, null, 3);
        db.AddRange(a1, b1);
        await db.SaveChangesAsync();

        var a2 = Issue(a, 2, "story", todo, a1.Id, 1);
        var b2 = Issue(b, 2, "task", done, b1.Id, 4);
        db.AddRange(a2, b2);
        await db.SaveChangesAsync();

        // AAA-1 is emergency, so AAA-2 runs at emergency with it; AAA-3 is paused, BBB-1 low (BBB-2 with it).
        a1.Priority = PriorityLevels.Emergency;
        b1.Priority = PriorityLevels.Low;
        var a3 = Issue(a, 3, "task", todo, a2.Id, 2);
        a3.Priority = PriorityLevels.Paused;
        db.Add(a3);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        return new Harness
        {
            Search = new SearchController(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
            Db = db,
            Options = options,
            A = a.Id,
        };
    }
}
