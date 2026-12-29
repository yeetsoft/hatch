using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The tests a run passed only on a second try: each recorded once per run, and one open bug for a test that does
/// it in two runs within seven days (HA-4110).
/// </summary>
public class SecondTriesControllerTests
{
    private const string Remote = "https://forge.example/owner/repo.git";
    private const string Test = "Example.Tests.BoardTests.TheCardMoves";

    // ---- Recording and filing ----

    [Fact]
    public async Task OneRun_IsRecorded_AndFilesNothing()
    {
        var h = await NewAsync();

        var outcome = await h.ReportAsync("1", Test);

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Recorded), outcome);
        var row = Assert.Single(await h.Db.SecondTries.AsNoTracking().ToListAsync());
        Assert.Equal("forge.example/owner/repo", row.Canonical);
        Assert.Null(row.IssueId);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ASecondRun_FilesOneNormalBug_LinkingBothRuns()
    {
        var h = await NewAsync();
        await h.ReportAsync("1", Test, "first broke");

        h.Time.Advance(TimeSpan.FromDays(1));
        var outcome = await h.ReportAsync("2", Test, "second broke", branch: "topic");

        Assert.Equal(SecondTryOutcomes.Filed, outcome.Outcome);
        var bug = Assert.Single(await h.Db.Issues.AsNoTracking().Include(i => i.Project).ToListAsync());
        Assert.Equal(IssueKey.Format("AER", bug.Number), outcome.IssueKey);
        Assert.Equal("bug", bug.Type);
        Assert.Equal("Flaky test: BoardTests.TheCardMoves", bug.Title);
        Assert.True(bug.TitleStandIn);
        Assert.Equal(PriorityLevels.Normal, bug.Priority);
        Assert.Null(bug.PreApproval);
        Assert.Null(bug.ParentId);
        Assert.Equal("", bug.Description);

        Assert.Contains($"`{Test}` needed a second try twice in 7 days", bug.Specification);
        Assert.Contains("no test skipped, removed or weakened", bug.Specification);
        Assert.Contains("[Run 1](https://ci.example/runs/1)", bug.Specification);
        Assert.Contains("[Run 2](https://ci.example/runs/2) on `topic`", bug.Specification);
        Assert.Contains("first broke", bug.Specification);
        Assert.Contains("second broke", bug.Specification);

        var rows = await h.Db.SecondTries.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal(bug.Id, r.IssueId));
        Assert.Equal([false, true], rows.Select(r => r.Filed));
    }

    [Fact]
    public async Task ARunReportedAgain_IsKnown_AndWritesNothing()
    {
        var h = await NewAsync();
        await h.ReportAsync("1", Test);

        var again = await h.ReportAsync("1", Test, "something else");

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Known), again);
        Assert.Null(Assert.Single(await h.Db.SecondTries.AsNoTracking().ToListAsync()).Error);

        var filed = await h.ReportAsync("2", Test);
        var known = await h.ReportAsync("2", Test);

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Known, filed.IssueKey), known);
        Assert.Equal(1, await h.Db.Issues.CountAsync());
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task ALaterRun_IsCommentedOnTheOpenTicket()
    {
        var h = await NewAsync();
        await h.ReportAsync("1", Test);
        var filed = await h.ReportAsync("2", Test);

        h.Time.Advance(TimeSpan.FromHours(1));
        var later = await h.ReportAsync("3", Test, "third broke");

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Added, filed.IssueKey), later);
        var comment = Assert.Single(await h.Db.Comments.AsNoTracking().ToListAsync());
        Assert.Equal("Hatch", comment.Author);
        Assert.Contains("needed a second try again", comment.Body);
        Assert.Contains("third broke", comment.Body);
        Assert.DoesNotContain("[Run 2]", comment.Body);

        var bug = await h.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal(h.Time.GetUtcNow(), bug.UpdatedAt);
        Assert.All(await h.Db.SecondTries.AsNoTracking().ToListAsync(), r => Assert.Equal(bug.Id, r.IssueId));
    }

    [Fact]
    public async Task ADeferredTicket_IsStillOpen()
    {
        var h = await NewAsync();
        await h.ReportAsync("1", Test);
        var filed = await h.ReportAsync("2", Test);
        await h.MoveAsync(h.Deferred, closedAt: null);

        var later = await h.ReportAsync("3", Test);

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Added, filed.IssueKey), later);
        Assert.Equal(1, await h.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task ARunOlderThanSevenDays_DoesNotCount()
    {
        var h = await NewAsync();
        await h.ReportAsync("1", Test);

        h.Time.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        var outcome = await h.ReportAsync("2", Test);

        Assert.Equal(SecondTryOutcomes.Recorded, outcome.Outcome);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AfterItsTicketCloses_ACaseStartsAgain()
    {
        var h = await NewAsync();
        await h.ReportAsync("1", Test);
        var first = await h.ReportAsync("2", Test);

        h.Time.Advance(TimeSpan.FromHours(1));
        await h.MoveAsync(h.Done, closedAt: h.Time.GetUtcNow());

        h.Time.Advance(TimeSpan.FromHours(1));
        var one = await h.ReportAsync("3", Test);
        var two = await h.ReportAsync("4", Test);

        Assert.Equal(SecondTryOutcomes.Recorded, one.Outcome);
        Assert.Equal(SecondTryOutcomes.Filed, two.Outcome);
        Assert.NotEqual(first.IssueKey, two.IssueKey);
        var second = await h.Db.Issues.AsNoTracking().OrderByDescending(i => i.Number).FirstAsync();
        Assert.DoesNotContain("[Run 2]", second.Specification);
    }

    // ---- A ticket that already names the test ----

    [Theory]
    [InlineData("Title")]
    [InlineData("Description")]
    [InlineData("Specification")]
    public async Task AnOpenTicketNamingTheCase_TakesTheRuns_AndNothingIsFiled(string field)
    {
        var h = await NewAsync();
        var naming = await h.IssueAsync("task", "BoardTests.TheCardMoves is flaky", field);

        await h.ReportAsync("1", Test);
        var outcome = await h.ReportAsync("2", Test);

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Added, IssueKey.Format("AER", naming.Number)), outcome);
        Assert.Equal(1, await h.Db.Issues.CountAsync());
        var comment = Assert.Single(await h.Db.Comments.AsNoTracking().ToListAsync());
        Assert.Contains("[Run 1]", comment.Body);
        Assert.Contains("[Run 2]", comment.Body);
        Assert.All(await h.Db.SecondTries.AsNoTracking().ToListAsync(), r => Assert.Equal(naming.Id, r.IssueId));
    }

    [Fact]
    public async Task ABugIsChosenBeforeAnyOtherTicket_ThenTheNewest()
    {
        var h = await NewAsync();
        await h.IssueAsync("bug", "Older: BoardTests.TheCardMoves", "Title");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        var newest = await h.IssueAsync("bug", "Newer: BoardTests.TheCardMoves", "Title");
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.IssueAsync("task", "Newest, a task: BoardTests.TheCardMoves", "Title");

        await h.ReportAsync("1", Test);
        var outcome = await h.ReportAsync("2", Test);

        Assert.Equal(IssueKey.Format("AER", newest.Number), outcome.IssueKey);
    }

    [Theory]
    [InlineData("BoardTests.TheCardMovesTwice")]
    [InlineData("BoardTests.TheCardMoves_Again")]
    [InlineData("OldBoardTests.TheCardMoves")]
    public async Task ALongerName_IsNotTheSameCase(string title)
    {
        var h = await NewAsync();
        await h.IssueAsync("bug", title, "Title");

        await h.ReportAsync("1", Test);
        var outcome = await h.ReportAsync("2", Test);

        Assert.Equal(SecondTryOutcomes.Filed, outcome.Outcome);
    }

    [Fact]
    public async Task AClosedTicketNamingTheCase_IsPassedOver()
    {
        var h = await NewAsync();
        await h.IssueAsync("bug", "BoardTests.TheCardMoves", "Title");
        await h.MoveAsync(h.Done, closedAt: h.Time.GetUtcNow().AddDays(-30));

        await h.ReportAsync("1", Test);
        var outcome = await h.ReportAsync("2", Test);

        Assert.Equal(SecondTryOutcomes.Filed, outcome.Outcome);
    }

    [Theory]
    [InlineData("Example.Tests.BoardTests.TheCardMoves", "BoardTests.TheCardMoves")]
    [InlineData("BoardTests.TheCardMoves", "BoardTests.TheCardMoves")]
    [InlineData("the card moves", "the card moves")]
    [InlineData("Example.BoardTests.TheCardMoves(wait: 1.5)", "BoardTests.TheCardMoves(wait: 1.5)")]
    public void TheShortName_IsTheClassAndMethod(string name, string expected) => Assert.Equal(expected, SecondTries.ShortName(name));

    // ---- The limit ----

    [Fact]
    public async Task APastTheThirdBugInADay_TheCaseIsCapped_AndALaterRunFiles()
    {
        var h = await NewAsync();
        for (var i = 1; i <= SecondTriesController.MaxFiled; i++)
        {
            await h.ReportAsync("1", $"Example.Tests.Case{i}");
            Assert.Equal(SecondTryOutcomes.Filed, (await h.ReportAsync("2", $"Example.Tests.Case{i}")).Outcome);
        }

        await h.ReportAsync("1", Test);
        var capped = await h.ReportAsync("2", Test);

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Capped), capped);
        Assert.All(await h.Db.SecondTries.AsNoTracking().Where(s => s.Case == Test).ToListAsync(), r => Assert.Null(r.IssueId));

        h.Time.Advance(TimeSpan.FromHours(25));
        var filed = await h.ReportAsync("3", Test);

        Assert.Equal(SecondTryOutcomes.Filed, filed.Outcome);
        Assert.All(await h.Db.SecondTries.AsNoTracking().Where(s => s.Case == Test).ToListAsync(), r => Assert.NotNull(r.IssueId));
    }

    [Fact]
    public async Task ATicketListsTheTenNewestRuns_AndSaysHowManyMore()
    {
        var h = await NewAsync();
        for (var i = 1; i <= SecondTriesController.MaxFiled; i++)
        {
            await h.ReportAsync("1", $"Example.Tests.Case{i}");
            await h.ReportAsync("2", $"Example.Tests.Case{i}");
        }
        for (var run = 1; run <= 12; run++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            await h.ReportAsync($"r{run:00}", Test);
        }

        h.Time.Advance(TimeSpan.FromHours(25));
        var filed = await h.ReportAsync("r13", Test);

        var key = filed.IssueKey!;
        var bug = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Number == int.Parse(key.Substring(4)));
        Assert.Contains("in 13 runs", bug.Specification);
        Assert.Contains("[Run r13]", bug.Specification);
        Assert.Contains("[Run r04]", bug.Specification);
        Assert.DoesNotContain("[Run r03]", bug.Specification);
        Assert.Contains("3 older runs are not listed.", bug.Specification);
    }

    // ---- Off, and refusals ----

    [Fact]
    public async Task WithTheSettingOff_NothingIsRecorded()
    {
        var h = await NewAsync();
        (await h.Db.Projects.SingleAsync()).FilesSecondTryTickets = false;
        await h.Db.SaveChangesAsync();

        var outcome = await h.ReportAsync("1", Test);

        Assert.Equal(new SecondTryOutcomeDto(Test, SecondTryOutcomes.Off), outcome);
        Assert.Empty(await h.Db.SecondTries.ToListAsync());
    }

    public static TheoryData<string, SecondTriesRequest> Bad()
    {
        var good = Request("1", [new(Test)]);
        return new()
        {
            { "bad remote", good with { Remote = "nonsense" } },
            { "unbound remote", good with { Remote = "https://forge.example/other/repo" } },
            { "no cases", good with { Cases = [] } },
            { "too many cases", good with { Cases = Enumerable.Range(0, 51).Select(i => new SecondTryCase($"c{i}")).ToList() } },
            { "empty name", good with { Cases = [new("  ")] } },
            { "two-line name", good with { Cases = [new("a\nb")] } },
            { "long name", good with { Cases = [new(new string('a', 501))] } },
            { "empty run id", good with { RunId = "" } },
            { "spaced run id", good with { RunId = "a b" } },
            { "long run id", good with { RunId = new string('1', 101) } },
            { "relative run url", good with { RunUrl = "runs/1" } },
            { "file run url", good with { RunUrl = "file:///tmp/run" } },
            { "long run url", good with { RunUrl = "https://ci.example/" + new string('a', 2000) } },
        };
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public async Task ABadRequest_IsRefused_AndWritesNothing(string why, SecondTriesRequest request)
    {
        var h = await NewAsync();

        var result = await h.Controller.PostSecondTries(request, default);

        Assert.True(result.Result is BadRequestObjectResult, why);
        Assert.Empty(await h.Db.SecondTries.ToListAsync());
    }

    [Fact]
    public async Task ANameSentTwice_CountsOnce()
    {
        var h = await NewAsync();

        var answer = Value(await h.Controller.PostSecondTries(Request("1", [new(Test, "one"), new($" {Test} ", "two")]), default));

        Assert.Single(answer);
        Assert.Equal("one", Assert.Single(await h.Db.SecondTries.AsNoTracking().ToListAsync()).Error);
    }

    [Fact]
    public async Task ALongBranchAndError_AreCut_AndTheTimeIsStoredInUtc()
    {
        var h = await NewAsync();
        var ranAt = new DateTimeOffset(2026, 11, 19, 14, 0, 0, TimeSpan.FromHours(2));
        var request = Request("1", [new(Test, new string('e', 5000))]) with { Branch = new string('b', 300), RanAt = ranAt };

        Value(await h.Controller.PostSecondTries(request, default));

        var row = await h.Db.SecondTries.AsNoTracking().SingleAsync();
        Assert.Equal(255, row.Branch!.Length);
        Assert.Equal(4000, row.Error!.Length);
        Assert.Equal(TimeSpan.Zero, row.RanAt.Offset);
        Assert.Equal(ranAt, row.RanAt);
    }

    // ---- Text from CI ----

    [Fact]
    public async Task TextFromCi_CannotBreakOutOfTheMarkdown()
    {
        var h = await NewAsync();
        const string name = "Example.Tests.`odd`";
        var request = Request("1", [new(name, "```\n# not a heading\n```")]) with
        {
            Branch = "a`b", RunUrl = "https://ci.example/run(1)",
        };
        Value(await h.Controller.PostSecondTries(request, default));
        Value(await h.Controller.PostSecondTries(request with { RunId = "2" }, default));

        var text = (await h.Db.Issues.AsNoTracking().SingleAsync()).Specification;

        Assert.Contains($"`` {name} ``", text);
        Assert.Contains("on ``a`b``", text);
        Assert.Contains("](https://ci.example/run%281%29)", text);
        Assert.Contains("````text\n```\n# not a heading\n```\n````", text);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    private static SecondTriesRequest Request(string runId, IReadOnlyList<SecondTryCase> cases) =>
        new(Remote, runId, $"https://ci.example/runs/{runId}", null, Now, cases, "a-runner");

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required SecondTriesController Controller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int Todo { get; init; }
        public required int Deferred { get; init; }
        public required int Done { get; init; }

        /// <summary>Reports one case of a run that finished now.</summary>
        public async Task<SecondTryOutcomeDto> ReportAsync(string runId, string name, string? error = null, string? branch = null)
        {
            var request = Request(runId, [new(name, error)]) with { Branch = branch, RanAt = Time.GetUtcNow() };
            return Assert.Single(Value(await Controller.PostSecondTries(request, default)));
        }

        /// <summary>Moves the one issue there is.</summary>
        public async Task MoveAsync(int statusId, DateTimeOffset? closedAt)
        {
            var issue = await Db.Issues.SingleAsync();
            issue.StatusId = statusId;
            issue.ClosedAt = closedAt;
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchIssue> IssueAsync(string type, string text, string field)
        {
            var project = await Db.Projects.SingleAsync();
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber++,
                Type = type,
                Title = field == "Title" ? text : "Something else",
                Description = field == "Description" ? text : "",
                Specification = field == "Specification" ? text : "",
                StatusId = Todo,
                Rank = 1,
                CreatedBy = "test",
                CreatedAt = Time.GetUtcNow(),
                UpdatedAt = Time.GetUtcNow(),
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        var deferred = new EfHatchStatus { Name = "later", SortOrder = 20, IsDeferred = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
        db.AddRange(project, todo, deferred, done);
        await db.SaveChangesAsync();
        db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = project.Id, Remote = Remote, Canonical = "forge.example/owner/repo", CreatedAt = Now,
        });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new MergeCheckControllerTests.StubCallerIdentity
        {
            Key = new EfApiKey { Name = "a-runner", Prefix = "hatch_ak_test", Hash = [1], CreatedAt = Now },
        };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Controller = new SecondTriesController(
                db, new RankService(db), actors, TestClaims.With(), caller, new ProjectAccess(db, actors), time)
            {
                ControllerContext = new ControllerContext(new ActionContext(
                    new DefaultHttpContext(), new RouteData(), new ControllerActionDescriptor(), new ModelStateDictionary())),
            },
            Time = time,
            ProjectId = project.Id,
            Todo = todo.Id,
            Deferred = deferred.Id,
            Done = done.Id,
        };
    }
}
