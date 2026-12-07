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
/// A project's kind: a board unless made otherwise, and a list left out of every
/// read the request has not been let through to.
/// </summary>
public class ProjectKindTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ANewProject_IsABoard()
    {
        var project = new EfHatchProject { Key = "AAA", Name = "A", CreatedAt = Now };

        Assert.Equal(ProjectKinds.Board, project.Kind);
    }

    [Fact]
    public async Task APostedProject_AnswersAsABoard()
    {
        await using var db = new HatchContext(Options());
        var actors = new StubActorDirectory();
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Root", CreatedAt = Now, UpdatedAt = Now } };
        actors.Me = actors.Principal = actors.AddPerson("Root");
        var projects = new ProjectsController(
            db, new FakeTimeProvider(Now), caller, actors, new ProjectAccess(db, actors),
            NullLogger<ProjectsController>.Instance, new RankService(db), TestClaims.With())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = await projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default);

        var created = Assert.IsType<ProjectDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);
        Assert.Equal(ProjectKinds.Board, created.Kind);
        Assert.Equal(ProjectKinds.Board, (await db.Projects.SingleAsync()).Kind);
    }

    [Fact]
    public async Task AList_IsHiddenFromAnUnboundedCaller_UntilTheRequestIsLetThrough()
    {
        var options = Options();
        var (_, list) = await SeedAsync(options);

        var request = Request(VisibleProjects.Everything);
        await using var db = new HatchContext(options, request);

        Assert.Equal(["AAA"], await db.Projects.Select(p => p.Key).ToListAsync());
        Assert.Equal(1, await db.Issues.CountAsync());
        Assert.Equal(1, await db.Comments.CountAsync());

        request.AllowedLists = new HashSet<int> { list };

        Assert.Equal(2, await db.Projects.CountAsync());
        Assert.Equal(2, await db.Issues.CountAsync());
        Assert.Equal(2, await db.Comments.CountAsync());
    }

    [Fact]
    public async Task AListTheRequestIsLetThroughTo_IsReadByACallerScopedToNothing()
    {
        var options = Options();
        var (board, list) = await SeedAsync(options);

        var request = Request(VisibleProjects.Nothing);
        request.AllowedLists = new HashSet<int> { list };
        await using var db = new HatchContext(options, request);

        Assert.Equal([list], await db.Projects.Select(p => p.Id).ToListAsync());
        Assert.Equal(0, await db.Issues.CountAsync(i => i.ProjectId == board));
        Assert.Equal(1, await db.Comments.CountAsync());
    }

    [Fact]
    public async Task AScopeNamingAList_DoesNotShowIt()
    {
        var options = Options();
        var (board, list) = await SeedAsync(options);

        await using var db = new HatchContext(options, Request(new VisibleProjects(false, new HashSet<int> { board, list })));

        Assert.Equal([board], await db.Projects.Select(p => p.Id).ToListAsync());
        Assert.Equal(1, await db.Issues.CountAsync());
    }

    [Fact]
    public async Task AProposalOnABoardsIssue_ThatEditsAListsPlaybook_IsHiddenWhole_IncludedChangesAndAll()
    {
        var options = Options();
        var (board, list) = await SeedAsync(options);

        await using (var seed = new HatchContext(options))
        {
            var status = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            seed.Add(status);
            var playbook = new EfHatchPlaybook
            {
                FromStatusId = status.Id, ToStatusId = status.Id, Types = "", Shape = EfHatchPlaybook.AnyShape,
                Model = "m", Effort = "low", ProjectId = list, CreatedAt = Now, UpdatedAt = Now,
            };
            seed.Add(playbook);
            await seed.SaveChangesAsync();

            var proposal = new EfHatchPlaybookProposal
            {
                Reason = "why", Author = "test", State = EfHatchPlaybookProposal.Pending, CreatedAt = Now,
                IssueId = (await seed.Issues.SingleAsync(i => i.ProjectId == board)).Id,
            };
            proposal.Changes.Add(new EfHatchPlaybookProposalChange
            {
                ProposalId = 0, PlaybookId = playbook.Id, Before = "{}", Patch = "{}", BasedOnUpdatedAt = Now,
            });
            seed.Add(proposal);
            await seed.SaveChangesAsync();
        }

        var scope = Request(VisibleProjects.Everything);
        await using var db = new HatchContext(options, scope);

        Assert.Empty(await db.PlaybookProposals.Include(p => p.Changes).ToListAsync());
        Assert.Equal(0, await db.PlaybookProposalChanges.CountAsync());

        scope.AllowedLists = new HashSet<int> { list };

        Assert.Single((await db.PlaybookProposals.Include(p => p.Changes).SingleAsync()).Changes);
        Assert.Equal(1, await db.PlaybookProposalChanges.CountAsync());
    }

    private static DbContextOptions<HatchContext> Options() =>
        new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static RequestScope Request(VisibleProjects visible) =>
        new(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = visible };

    /// <summary>A board and a list, each with one issue that carries one comment.</summary>
    private static async Task<(int Board, int List)> SeedAsync(DbContextOptions<HatchContext> options)
    {
        await using var db = new HatchContext(options);
        var board = new EfHatchProject { Key = "AAA", Name = "A", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LLL", Name = "L", Kind = ProjectKinds.List, CreatedAt = Now };
        db.AddRange(board, list);
        await db.SaveChangesAsync();

        foreach (var project in new[] { board, list })
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "story", Title = "an issue", StatusId = 1, Rank = 1000,
                CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
            };
            issue.Comments.Add(new EfHatchComment { Author = "test", Body = "hello", CreatedAt = Now });
            db.Add(issue);
        }

        await db.SaveChangesAsync();
        return (board.Id, list.Id);
    }
}
