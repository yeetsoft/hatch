using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The ordered list of remotes bound to a project - the one place two
/// spellings of a remote are compared, and the one write in this file closed
/// to a key. Every host below is a reserved name (<c>example.com</c>), never a
/// real forge or account - docs/ethos.md.
/// </summary>
public class ProjectsControllerTests
{
    [Fact]
    public async Task APutThenAGet_RoundTripsAnOrderedListWithABaseBranch()
    {
        var h = await NewAsync();

        var written = Value(await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", "main"),
            new ProjectRepositoryWriteRequest("https://example.com/owner/two.git", null),
        ], default));

        Assert.Equal(["https://example.com/owner/one.git", "https://example.com/owner/two.git"], written.Select(r => r.Remote));
        Assert.Equal("main", written[0].BaseBranch);
        Assert.Null(written[1].BaseBranch);

        var read = Value(await h.Projects.GetRepositories(h.ProjectId, default));
        Assert.Equal(written.Select(r => r.Remote), read.Select(r => r.Remote));
        Assert.Equal(written.Select(r => r.BaseBranch), read.Select(r => r.BaseBranch));
    }

    /// <summary>The one example the acceptance criteria name.</summary>
    [Fact]
    public async Task TheCanonicalFormOfAnScpLikeRemote_ReadsAsHostOwnerRepo()
    {
        var h = await NewAsync();

        var written = Value(await h.Projects.PutRepositories(
            h.ProjectId, [new ProjectRepositoryWriteRequest("git@example.com:Owner/Repo.git", null)], default));

        Assert.Equal("example.com/owner/repo", Assert.Single(written).Canonical);
    }

    [Fact]
    public async Task APut_ReplacesAndReorders()
    {
        var h = await NewAsync();
        await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null),
            new ProjectRepositoryWriteRequest("https://example.com/owner/two.git", null),
        ], default);

        var written = Value(await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/two.git", null),
            new ProjectRepositoryWriteRequest("https://example.com/owner/three.git", null),
        ], default));

        Assert.Equal(["example.com/owner/two", "example.com/owner/three"], written.Select(r => r.Canonical));
        Assert.Equal(2, await h.Db.ProjectRepositories.CountAsync());
    }

    [Fact]
    public async Task ADuplicateByCanonicalForm_IsRefusedNamingBothEntries()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null),
            new ProjectRepositoryWriteRequest("git@example.com:owner/repo.git", null),
        ], default);

        Assert.Contains("entry 2", Reason(result.Result));
        Assert.Contains("entry 1", Reason(result.Result));
        Assert.Empty(await h.Db.ProjectRepositories.ToListAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyRemote_IsRefusedNamingTheEntry(string remote)
    {
        var h = await NewAsync();

        var result = await h.Projects.PutRepositories(
            h.ProjectId, [new ProjectRepositoryWriteRequest(remote, null)], default);

        Assert.Contains("entry 1", Reason(result.Result));
    }

    [Fact]
    public async Task AnUnparseableRemote_IsRefusedNamingTheEntry()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutRepositories(
            h.ProjectId, [new ProjectRepositoryWriteRequest("not a url", null)], default);

        Assert.Contains("entry 1", Reason(result.Result));
    }

    [Fact]
    public async Task OverTheLimit_IsRefused()
    {
        var h = await NewAsync();
        var many = Enumerable.Range(0, ProjectsController.MaxRepositories + 1)
            .Select(i => new ProjectRepositoryWriteRequest($"https://example.com/owner/repo{i}.git", (string?)null))
            .ToList();

        var result = await h.Projects.PutRepositories(h.ProjectId, many, default);

        Assert.Contains("at most", Reason(result.Result));
    }

    /// <summary>There is no UpdatedAt here to make this true by accident - the handler has to notice for itself.</summary>
    [Fact]
    public async Task ResendingTheSameList_WritesNothing()
    {
        var h = await NewAsync();
        var request = new List<ProjectRepositoryWriteRequest> { new("https://example.com/owner/repo.git", "main") };
        var first = Value(await h.Projects.PutRepositories(h.ProjectId, request, default));
        var idsBefore = await h.Db.ProjectRepositories.Select(r => r.Id).ToListAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        var second = Value(await h.Projects.PutRepositories(h.ProjectId, request, default));
        var idsAfter = await h.Db.ProjectRepositories.Select(r => r.Id).ToListAsync();

        Assert.Equal(first.Select(r => r.Canonical), second.Select(r => r.Canonical));
        Assert.Equal(idsBefore, idsAfter);
    }

    [Fact]
    public async Task ElectingAChangelog_ReadsBackOnThatRemoteAlone()
    {
        var h = await NewAsync();

        var written = Value(await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true),
            new ProjectRepositoryWriteRequest("https://example.com/owner/two.git", null),
        ], default));

        Assert.Equal([true, false], written.Select(r => r.Changelog));
        Assert.Equal([true, false], Value(await h.Projects.GetRepositories(h.ProjectId, default)).Select(r => r.Changelog));
        var project = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);
        Assert.Equal([true, false], project.Repositories.Select(r => r.Changelog));
    }

    [Fact]
    public async Task ResendingTheSameListWithItsFlag_WritesNothing_ButAChangedFlagWrites()
    {
        var h = await NewAsync();
        var request = new List<ProjectRepositoryWriteRequest> { new("https://example.com/owner/repo.git", "main", true) };
        Value(await h.Projects.PutRepositories(h.ProjectId, request, default));
        var idsBefore = await h.Db.ProjectRepositories.Select(r => r.Id).ToListAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        Value(await h.Projects.PutRepositories(h.ProjectId, request, default));
        Assert.Equal(idsBefore, await h.Db.ProjectRepositories.Select(r => r.Id).ToListAsync());

        var flipped = Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", "main", false)], default));

        Assert.False(Assert.Single(flipped).Changelog);
        Assert.NotEqual(idsBefore, await h.Db.ProjectRepositories.Select(r => r.Id).ToListAsync());
    }

    [Fact]
    public async Task TurningAChangelogOn_FilesOneTaskForThatRemote_FromTheLatestClosedIssue()
    {
        var h = await NewAsync();
        var todo = await AddBoardAsync(h);
        await ClosedParentlessAsync(h, todo.Done, number: 1, closedAt: Now.AddDays(-2));
        await ClosedParentlessAsync(h, todo.Done, number: 2, closedAt: Now.AddDays(-1));

        Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true)], default));

        var record = await h.Db.ChangelogTasks.SingleAsync();
        Assert.Equal("example.com/owner/one", record.Canonical);
        var task = await h.Db.Issues.SingleAsync(i => i.Id == record.IssueId);
        Assert.Equal("Record AER-2 in the changelog", task.Title);
        Assert.Equal(todo.Todo, task.StatusId);

        // The same list sent again writes nothing, and files nothing more.
        Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true)], default));
        Assert.Single(await h.Db.ChangelogTasks.ToListAsync());
    }

    [Fact]
    public async Task TurningAChangelogOn_WithNothingClosed_FilesNothing()
    {
        var h = await NewAsync();
        await AddBoardAsync(h);

        Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true)], default));

        Assert.Empty(await h.Db.ChangelogTasks.ToListAsync());
    }

    [Fact]
    public async Task TurningAChangelogOff_FilesNothing_AndDeletesNothing()
    {
        var h = await NewAsync();
        var board = await AddBoardAsync(h);
        await ClosedParentlessAsync(h, board.Done, number: 1, closedAt: Now.AddDays(-1));
        Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true)], default));
        var issuesBefore = await h.Db.Issues.CountAsync();

        Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, false)], default));

        Assert.Single(await h.Db.ChangelogTasks.ToListAsync());
        Assert.Equal(issuesBefore, await h.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task ARepositoryAlreadyElected_IsNotAFreshElection_WhenAnotherIsAdded()
    {
        var h = await NewAsync();
        var board = await AddBoardAsync(h);
        await ClosedParentlessAsync(h, board.Done, number: 1, closedAt: Now.AddDays(-1));
        Value(await h.Projects.PutRepositories(h.ProjectId,
            [new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true)], default));
        // Its one task is picked up, so a second would be filed if the election were read as new.
        var doing = await h.Db.Statuses.SingleAsync(s => s.Name == "doing");
        (await h.Db.Issues.SingleAsync(i => i.Title.StartsWith("Record"))).StatusId = doing.Id;
        await h.Db.SaveChangesAsync();

        Value(await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null, true),
            new ProjectRepositoryWriteRequest("https://example.com/owner/two.git", null, false),
        ], default));

        Assert.Single(await h.Db.ChangelogTasks.ToListAsync());
    }

    private static async Task<(int Todo, int Done)> AddBoardAsync(Harness h)
    {
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 50, IsTerminal = true };
        h.Db.AddRange(todo, doing, done);
        await h.Db.SaveChangesAsync();
        return (todo.Id, done.Id);
    }

    private static async Task ClosedParentlessAsync(Harness h, int doneId, int number, DateTimeOffset closedAt)
    {
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.NextIssueNumber = number + 1;
        h.Db.Issues.Add(new EfHatchIssue
        {
            ProjectId = h.ProjectId,
            Number = number,
            Type = "story",
            Title = $"shipped {number}",
            StatusId = doneId,
            ClosedAt = closedAt,
            Rank = 1024,
            CreatedBy = "operator",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AKey_IsRefusedOnThePutAndAllowedOnTheGet()
    {
        var h = await NewAsync(program: true);

        var put = await h.Projects.PutRepositories(
            h.ProjectId, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);
        Assert.Equal(403, ((ObjectResult)put.Result!).StatusCode);
        Assert.Empty(await h.Db.ProjectRepositories.ToListAsync());

        var get = Value(await h.Projects.GetRepositories(h.ProjectId, default));
        Assert.Empty(get);
    }

    [Fact]
    public async Task APutAgainstAProjectThatDoesNotExist_Is404()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutRepositories(
            12345, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    /// <summary>The bindings are not a reason to keep a project around - they go with it, the way an empty project itself may.</summary>
    [Fact]
    public async Task DeletingAProject_TakesItsBindingsWithIt()
    {
        var h = await NewAsync();
        await h.Projects.PutRepositories(
            h.ProjectId, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);

        var result = await h.Projects.DeleteProject(h.ProjectId, default);

        Assert.IsType<NoContentResult>(result);
        Assert.Empty(await h.Db.ProjectRepositories.ToListAsync());
    }

    /// <summary>A playbook naming the project is a reason to keep it around, the same as an issue - see <see cref="DeletingAProject_TakesItsBindingsWithIt"/> above for what is not.</summary>
    [Fact]
    public async Task DeletingAProjectAPlaybookNames_IsRefused()
    {
        var h = await NewAsync();
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        h.Db.AddRange(todo, doing);
        await h.Db.SaveChangesAsync();
        h.Db.Add(new EfHatchPlaybook
        {
            FromStatusId = todo.Id,
            ToStatusId = doing.Id,
            Types = "",
            Shape = EfHatchPlaybook.AnyShape,
            Prompt = "do it",
            Model = "sonnet",
            Effort = "high",
            ProjectId = h.ProjectId,
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var result = await h.Projects.DeleteProject(h.ProjectId, default);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.NotNull(await h.Db.Projects.FindAsync(h.ProjectId));
    }

    [Fact]
    public async Task AListsKey_IsTaken_ThoughNoReadShowsTheList()
    {
        var h = await NewAsync();
        h.Db.Projects.Add(new EfHatchProject { Key = "LLL", Name = "A list", Kind = ProjectKinds.List, CreatedAt = Now });
        await h.Db.SaveChangesAsync();

        var result = await h.Projects.CreateProject(new ProjectCreateRequest("LLL", "Another"), default);

        Assert.Equal("409: LLL is already taken", Reason(result.Result));
        Assert.DoesNotContain(Value(await h.Projects.GetProjects(default)), p => p.Key == "LLL");
    }

    [Fact]
    public async Task GetProjects_CarriesTheListInOrder()
    {
        var h = await NewAsync();
        await h.Projects.PutRepositories(h.ProjectId,
        [
            new ProjectRepositoryWriteRequest("https://example.com/owner/one.git", null),
            new ProjectRepositoryWriteRequest("https://example.com/owner/two.git", null),
        ], default);

        var project = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);

        Assert.Equal(["example.com/owner/one", "example.com/owner/two"], project.Repositories.Select(r => r.Canonical));
    }

    [Fact]
    public async Task GetProjects_ReadsInOrderOfKey()
    {
        var h = await NewAsync();
        await NewBoundProjectAsync(h, "ZED");
        await NewBoundProjectAsync(h, "BEE");

        var keys = Value(await h.Projects.GetProjects(default)).Select(p => p.Key).ToList();

        Assert.Contains("ZED", keys);
        Assert.Contains("BEE", keys);
        Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
    }

    [Fact]
    public async Task GetProjects_CarriesMembersAndTheCallersCanApproveCanAdminister()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var stranger = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, stranger.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);

        var ownerView = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(2, ownerView.Members.Count);
        Assert.Contains(ownerView.Members, m => m.PersonId == h.Nathan.Id && m.Role == ProjectMemberRole.Owner);
        Assert.Contains(ownerView.Members, m => m.PersonId == stranger.Id && m.Role == ProjectMemberRole.Approver);
        Assert.True(ownerView.CanAdminister);
        Assert.True(ownerView.CanApprove);

        h.Actors.Me = stranger;
        var approverView = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(approverView.CanAdminister);
        Assert.True(approverView.CanApprove);

        var directoryOnly = h.Actors.AddPerson("Bob");
        h.Actors.Me = directoryOnly;
        var strangerView = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(strangerView.CanAdminister);
        Assert.False(strangerView.CanApprove);
    }

    // ---- Last issue number ----

    [Fact]
    public async Task AProjectWithNoIssues_SaysItsLastIssueNumberIsZero()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Equal(0, created.LastIssueNumber);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(0, read.LastIssueNumber);
    }

    [Fact]
    public async Task AProjectsLastIssueNumber_IsTheNumberBeforeTheNextOne()
    {
        var h = await NewAsync();
        var project = (await h.Db.Projects.FindAsync(h.ProjectId))!;
        project.NextIssueNumber = 4;
        h.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = h.ProjectId, PersonId = h.Nathan.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);
        Assert.Equal(3, read.LastIssueNumber);

        var landed = Value(await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null), default));
        Assert.Equal(3, landed.LastIssueNumber);
    }

    [Fact]
    public async Task DeletingTheNewestIssue_LeavesTheLastIssueNumberWhereItWas()
    {
        var h = await NewAsync();
        var (todo, _) = await AddPlaybookRowsAsync(h, h.ProjectId, 1);
        var project = (await h.Db.Projects.FindAsync(h.ProjectId))!;

        // Numbers are never reused (Entities.cs:59-75), so deleting the newest
        // issue must not lower what the next one takes.
        h.Db.Issues.Add(new EfHatchIssue
        {
            ProjectId = h.ProjectId,
            Number = project.NextIssueNumber++,
            Type = "task",
            Title = "First",
            Description = "",
            StatusId = todo.Id,
            Rank = 1024,
            CreatedBy = "Nathan",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        var second = new EfHatchIssue
        {
            ProjectId = h.ProjectId,
            Number = project.NextIssueNumber++,
            Type = "task",
            Title = "Second",
            Description = "",
            StatusId = todo.Id,
            Rank = 2048,
            CreatedBy = "Nathan",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        h.Db.Issues.Add(second);
        await h.Db.SaveChangesAsync();

        h.Db.Issues.Remove(second);
        await h.Db.SaveChangesAsync();

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);
        Assert.Equal(2, read.LastIssueNumber);
    }

    // ---- Colour and icon ----

    [Fact]
    public async Task ACreatedProjectsColourAndIcon_RoundTripThroughTheList()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test", "#AB12EF", "rocket"), default));

        Assert.Equal("#ab12ef", created.Color);
        Assert.Equal("rocket", created.Icon);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal("#ab12ef", read.Color);
        Assert.Equal("rocket", read.Icon);
    }

    [Fact]
    public async Task PatchingColorToEmpty_ClearsJustTheColour()
    {
        var h = await NewAsync();
        await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Color: "#2a78d6", Icon: "rocket"), default);

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Color: ""), default));

        Assert.Null(patched.Color);
        Assert.Equal("rocket", patched.Icon);
    }

    [Fact]
    public async Task PatchingIconToEmpty_ClearsJustTheIcon()
    {
        var h = await NewAsync();
        await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Color: "#2a78d6", Icon: "rocket"), default);

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Icon: ""), default));

        Assert.Equal("#2a78d6", patched.Color);
        Assert.Null(patched.Icon);
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#ab1")]
    [InlineData("6b7280")]
    [InlineData("#gggggg")]
    [InlineData("rgb(1,2,3)")]
    public async Task ACreateWithAColourThatIsNotAHexValue_IsRefusedNamingColourAndWritesNothing(string color)
    {
        var h = await NewAsync();

        var result = await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test", color), default);

        Assert.Contains("colour", Reason(result.Result));
        Assert.Empty(await h.Db.Projects.Where(p => p.Key == "TST").ToListAsync());
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#ab1")]
    [InlineData("6b7280")]
    [InlineData("#gggggg")]
    [InlineData("rgb(1,2,3)")]
    public async Task APatchWithAColourThatIsNotAHexValue_IsRefusedNamingColourAndChangesNothing(string color)
    {
        var h = await NewAsync();

        var result = await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Color: color), default);

        Assert.Contains("colour", Reason(result.Result));
        Assert.Null((await h.Db.Projects.FindAsync(h.ProjectId))!.Color);
    }

    [Theory]
    [InlineData("Rocket")]
    [InlineData("a slug")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task ACreateWithABadIconSlug_IsRefusedNamingIconAndWritesNothing(string icon)
    {
        var h = await NewAsync();

        var result = await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test", Icon: icon), default);

        Assert.Contains("icon", Reason(result.Result));
        Assert.Empty(await h.Db.Projects.Where(p => p.Key == "TST").ToListAsync());
    }

    [Theory]
    [InlineData("Rocket")]
    [InlineData("a slug")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task APatchWithABadIconSlug_IsRefusedNamingIconAndChangesNothing(string icon)
    {
        var h = await NewAsync();

        var result = await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Icon: icon), default);

        Assert.Contains("icon", Reason(result.Result));
        Assert.Null((await h.Db.Projects.FindAsync(h.ProjectId))!.Icon);
    }

    [Fact]
    public async Task ResendingTheColourAndIconAProjectAlreadyHolds_IsANoOp()
    {
        var h = await NewAsync();
        var first = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Color: "#2a78d6", Icon: "rocket"), default));

        var second = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest(null, Color: "#2a78d6", Icon: "rocket"), default));

        Assert.Equal(first.Color, second.Color);
        Assert.Equal(first.Icon, second.Icon);
    }

    // ---- Logo ----

    [Fact]
    public async Task APngUpload_Returns200AndSetsLogoUpdatedAt()
    {
        var h = await NewAsync();

        var written = Value(await PutLogo(h.Projects, h.ProjectId, Png));

        Assert.Equal(Now, written.LogoUpdatedAt);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);
        Assert.Equal(Now, read.LogoUpdatedAt);
    }

    [Fact]
    public async Task TheUploadedBytes_AreServedBackWithTheSniffedTypeAndAnETag()
    {
        var h = await NewAsync();
        await PutLogo(h.Projects, h.ProjectId, Png);

        var result = Assert.IsType<FileContentResult>(await h.Projects.GetLogo(h.ProjectId, default));

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(Png, result.FileContents);
        Assert.NotNull(result.EntityTag);
        Assert.Equal("nosniff", h.Projects.ControllerContext.HttpContext.Response.Headers.XContentTypeOptions);
    }

    [Fact]
    public async Task BytesThatAreNotAnImage_AreRefusedAndNothingIsStored()
    {
        var h = await NewAsync();

        var result = await PutLogo(h.Projects, h.ProjectId, "<script>alert(1)</script>"u8.ToArray());

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(PersonPhoto.UnsupportedError, bad.Value);
        Assert.Empty(await h.Db.ProjectLogos.ToListAsync());
    }

    [Fact]
    public async Task AnEmptyBody_IsRefused()
    {
        var h = await NewAsync();

        var result = await PutLogo(h.Projects, h.ProjectId, []);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(PersonPhoto.EmptyError, bad.Value);
    }

    [Fact]
    public async Task AKey_IsRefusedOnThePutAndTheDeleteButNotTheGet()
    {
        var h = await NewAsync(program: true);

        var put = await PutLogo(h.Projects, h.ProjectId, Png);
        Assert.Equal(403, ((ObjectResult)put.Result!).StatusCode);

        var delete = await h.Projects.DeleteLogo(h.ProjectId, default);
        Assert.Equal(403, ((ObjectResult)delete.Result!).StatusCode);

        Assert.IsType<NotFoundResult>(await h.Projects.GetLogo(h.ProjectId, default));
    }

    [Fact]
    public async Task DeletingTheLogo_Makes404TheNextGetAndClearsLogoUpdatedAt()
    {
        var h = await NewAsync();
        await PutLogo(h.Projects, h.ProjectId, Png);

        var deleted = Value(await h.Projects.DeleteLogo(h.ProjectId, default));

        Assert.Null(deleted.LogoUpdatedAt);
        Assert.IsType<NotFoundResult>(await h.Projects.GetLogo(h.ProjectId, default));
        Assert.Empty(await h.Db.ProjectLogos.ToListAsync());
    }

    [Fact]
    public async Task DeletingAProject_TakesItsLogoWithIt()
    {
        var h = await NewAsync();
        await PutLogo(h.Projects, h.ProjectId, Png);

        await h.Projects.DeleteProject(h.ProjectId, default);

        Assert.Empty(await h.Db.ProjectLogos.ToListAsync());
    }

    [Fact]
    public async Task HasNoLogoToServeUntilOneIsUploaded()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>(await h.Projects.GetLogo(h.ProjectId, default));
    }

    [Fact]
    public async Task DeletingALogoThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Projects.DeleteLogo(h.ProjectId, default)).Result);
    }

    // ---- Members ----

    [Fact]
    public async Task CreatingAProjectAsAPerson_MakesThemSoleOwner()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var members = Value(await h.Projects.GetMembers(created.Id, default));

        var member = Assert.Single(members);
        Assert.Equal(h.Nathan.Id, member.PersonId);
        Assert.Equal(ProjectMemberRole.Owner, member.Role);
    }

    /// <summary>The ordinary case: the person who created it is the one asking, so both questions are yes.</summary>
    [Fact]
    public async Task CreatingAProjectAsAPerson_TheResponseSaysTheyCanAdministerAndApprove()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.True(created.CanAdminister);
        Assert.True(created.CanApprove);
        var member = Assert.Single(created.Members);
        Assert.Equal(h.Nathan.Id, member.PersonId);
    }

    [Fact]
    public async Task CreatingAsAKeyWithAnOwnerPrincipal_MakesThatPersonOwner()
    {
        var h = await NewAsync(program: true);
        h.Actors.Principal = h.Nathan;

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var members = Value(await h.Projects.GetMembers(created.Id, default));

        var member = Assert.Single(members);
        Assert.Equal(h.Nathan.Id, member.PersonId);
        Assert.Equal(ProjectMemberRole.Owner, member.Role);
    }

    /// <summary>
    /// The key made Nathan the owner, but the key is not Nathan: the response's
    /// own CanAdminister/CanApprove must stay false for the caller, which is the
    /// key - not the principal it just wrote as owner.
    /// </summary>
    [Fact]
    public async Task CreatingAsAKeyWithAnOwnerPrincipal_TheResponseSaysTheKeyCannotAdministerOrApprove()
    {
        var h = await NewAsync(program: true);
        h.Actors.Principal = h.Nathan;

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.CanAdminister);
        Assert.False(created.CanApprove);
        var member = Assert.Single(created.Members);
        Assert.Equal(h.Nathan.Id, member.PersonId);
    }

    [Fact]
    public async Task CreatingAsAKeyWithNoPrincipal_HasNoMembers()
    {
        var h = await NewAsync(program: true);

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var members = Value(await h.Projects.GetMembers(created.Id, default));

        Assert.Empty(members);
    }

    [Fact]
    public async Task AKey_Is403OnTheWritesAnd200OnGetMembers()
    {
        var h = await NewAsync(program: true);

        var put = await h.Projects.PutMember(h.ProjectId, Guid.NewGuid(), new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default);
        Assert.Equal(403, ((ObjectResult)put.Result!).StatusCode);

        var delete = await h.Projects.DeleteMember(h.ProjectId, Guid.NewGuid(), default);
        Assert.Equal(403, ((ObjectResult)delete.Result!).StatusCode);

        var claim = await h.Projects.ClaimProject(h.ProjectId, default);
        Assert.Equal(403, ((ObjectResult)claim.Result!).StatusCode);

        var get = Value(await h.Projects.GetMembers(h.ProjectId, default));
        Assert.Empty(get);
    }

    [Fact]
    public async Task ANonOwnerPerson_Is403OnPutAndDeleteMemberNamingTheProjectKey()
    {
        var h = await NewAsync();
        await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default);
        var notAnOwner = h.Actors.AddPerson("Alice");
        h.Actors.Principal = notAnOwner;
        h.Actors.Me = notAnOwner;

        var put = await h.Projects.PutMember(h.ProjectId, Guid.NewGuid(), new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        Assert.Contains("AER", Reason(put.Result));

        var delete = await h.Projects.DeleteMember(h.ProjectId, h.Nathan.Id, default);
        Assert.Contains("AER", Reason(delete.Result));
    }

    [Fact]
    public async Task AddingASecondOwnerThenRemovingTheFirst_Succeeds()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");

        var afterAdd = Value(await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default));
        Assert.Equal(2, afterAdd.Count);
        Assert.All(afterAdd, m => Assert.Equal(ProjectMemberRole.Owner, m.Role));

        var afterRemove = Value(await h.Projects.DeleteMember(created.Id, h.Nathan.Id, default));
        var remaining = Assert.Single(afterRemove);
        Assert.Equal(alice.Id, remaining.PersonId);
    }

    [Fact]
    public async Task RemovingTheSoleRemainingOwner_IsRefusedAndChangesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.DeleteMember(created.Id, h.Nathan.Id, default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        var members = Value(await h.Projects.GetMembers(created.Id, default));
        var member = Assert.Single(members);
        Assert.Equal(ProjectMemberRole.Owner, member.Role);
    }

    [Fact]
    public async Task AMemberRole_IsRefusedOnABoard_WhoseRolesAreOwnerAndApprover()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");

        var result = await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);

        Assert.Equal("a role is \"owner\" or \"approver\" - not \"member\"", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Single(Value(await h.Projects.GetMembers(created.Id, default)));
    }

    [Fact]
    public async Task DemotingTheSoleRemainingOwner_IsRefusedAndChangesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutMember(created.Id, h.Nathan.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        var members = Value(await h.Projects.GetMembers(created.Id, default));
        var member = Assert.Single(members);
        Assert.Equal(ProjectMemberRole.Owner, member.Role);
    }

    [Fact]
    public async Task ClaimProject_SucceedsAgainstAProjectWithNoMembersAtAll()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        // The sole-owner guard on DeleteMember would refuse reaching this
        // state through the route, so clear the table directly instead.
        h.Db.ProjectMembers.RemoveRange(h.Db.ProjectMembers);
        await h.Db.SaveChangesAsync();

        var alice = h.Actors.AddPerson("Alice");
        h.Actors.Me = alice;

        var claimed = Value(await h.Projects.ClaimProject(created.Id, default));

        var member = Assert.Single(claimed);
        Assert.Equal(alice.Id, member.PersonId);
        Assert.Equal(ProjectMemberRole.Owner, member.Role);
    }

    [Fact]
    public async Task ClaimProject_SucceedsWhenTheOnlyOwnerIsNoLongerLive()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        h.Actors.Live.Remove(h.Nathan);
        var alice = h.Actors.AddPerson("Alice");
        h.Actors.Me = alice;

        var claimed = Value(await h.Projects.ClaimProject(created.Id, default));

        var member = Assert.Single(claimed);
        Assert.Equal(alice.Id, member.PersonId);
        Assert.Equal(ProjectMemberRole.Owner, member.Role);
    }

    [Fact]
    public async Task ClaimProject_Is409AgainstAProjectWithALiveOwner()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");
        h.Actors.Me = alice;

        var result = await h.Projects.ClaimProject(created.Id, default);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task RePuttingARoleAMemberAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var countBefore = await h.Db.ProjectMembers.CountAsync();

        var result = Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default));

        Assert.Equal(countBefore, await h.Db.ProjectMembers.CountAsync());
        Assert.Equal(countBefore, result.Count);
    }

    // ---- Members: forge account and pre-approval switch ----

    private static ProjectMemberWriteRequest Owner(string? login = null, bool? on = null) =>
        new(ProjectMemberRole.Owner, login, on);

    private static async Task<EfHatchProjectMember> RowAsync(Harness h, int projectId, Guid personId) =>
        await h.Db.ProjectMembers.AsNoTracking().SingleAsync(m => m.ProjectId == projectId && m.PersonId == personId);

    [Fact]
    public async Task AnOwnerSettingAForgeAccount_StoresItTrimmedAsTypedAndClearingItWithEmptyRemovesIt()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var set = Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("  Nathan-Dev "), default));
        Assert.Equal("Nathan-Dev", Assert.Single(set).ForgeLogin);
        Assert.Equal("Nathan-Dev", (await RowAsync(h, created.Id, h.Nathan.Id)).ForgeLogin);

        var cleared = Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(""), default));
        Assert.Null(Assert.Single(cleared).ForgeLogin);
        Assert.Null((await RowAsync(h, created.Id, h.Nathan.Id)).ForgeLogin);
    }

    [Fact]
    public async Task TurningTheSwitchOnAndOff_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");

        var added = Value(await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, "alice-dev", null), default));
        var fresh = added.Single(m => m.PersonId == alice.Id);
        Assert.False(fresh.PreApprovesPullRequests);
        Assert.Null(fresh.PreApprovesPullRequestsBy);
        Assert.Null(fresh.PreApprovesPullRequestsAt);

        h.Time.Advance(TimeSpan.FromHours(1));
        var on = Value(await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, null, true), default)).Single(m => m.PersonId == alice.Id);
        Assert.True(on.PreApprovesPullRequests);
        Assert.Equal("alice-dev", on.ForgeLogin);
        Assert.Equal(h.Nathan.Name, on.PreApprovesPullRequestsBy);
        Assert.Equal(Now.AddHours(1), on.PreApprovesPullRequestsAt);

        h.Time.Advance(TimeSpan.FromHours(1));
        var off = Value(await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, null, false), default)).Single(m => m.PersonId == alice.Id);
        Assert.False(off.PreApprovesPullRequests);
        Assert.Equal(Now.AddHours(2), off.PreApprovesPullRequestsAt);
        Assert.Equal("alice-dev", (await RowAsync(h, created.Id, alice.Id)).ForgeLogin);
    }

    [Fact]
    public async Task AMemberAddedWithTheSwitchOn_IsStampedAtCreation()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");

        await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, "alice-dev", true), default);

        var row = await RowAsync(h, created.Id, alice.Id);
        Assert.True(row.PreApprovesPullRequests);
        Assert.Equal(h.Nathan.Name, row.PreApprovesPullRequestsBy);
        Assert.Equal(Now, row.PreApprovesPullRequestsAt);
    }

    [Fact]
    public async Task TheSwitchOnWithNoForgeAccount_Is400AndWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(null, true), default);

        Assert.Contains("forge account", Assert.IsType<BadRequestObjectResult>(result.Result).Value!.ToString());
        Assert.False((await RowAsync(h, created.Id, h.Nathan.Id)).PreApprovesPullRequests);
    }

    [Fact]
    public async Task ClearingTheAccountWhileTheSwitchStaysOn_Is400AndChangesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("nathan-dev", true), default);

        var result = await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(""), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var row = await RowAsync(h, created.Id, h.Nathan.Id);
        Assert.Equal("nathan-dev", row.ForgeLogin);
        Assert.True(row.PreApprovesPullRequests);
    }

    [Fact]
    public async Task ClearingTheAccountAndSwitchingOffInOneCall_Succeeds()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("nathan-dev", true), default);

        var result = Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("", false), default));

        var member = Assert.Single(result);
        Assert.Null(member.ForgeLogin);
        Assert.False(member.PreApprovesPullRequests);
    }

    [Fact]
    public async Task AForgeAccountOverTheLimit_Is400AndAtTheLimitIsAccepted()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var over = await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(new string('x', ContributionRequest.MaxAuthorLoginLength + 1)), default);
        Assert.IsType<BadRequestObjectResult>(over.Result);
        Assert.Null((await RowAsync(h, created.Id, h.Nathan.Id)).ForgeLogin);

        var at = Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(new string('x', ContributionRequest.MaxAuthorLoginLength)), default));
        Assert.Equal(ContributionRequest.MaxAuthorLoginLength, Assert.Single(at).ForgeLogin!.Length);
    }

    [Theory]
    [InlineData("alice-dev")]
    [InlineData("Alice-DEV")]
    public async Task AForgeAccountAnotherMemberHolds_Is409NamingThemEvenWhenOnlyTheCaseDiffers(string typed)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, "alice-dev", null), default);

        var result = await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(typed), default);

        var message = Assert.IsType<ConflictObjectResult>(result.Result).Value!.ToString();
        Assert.Contains("Alice", message);
        Assert.Null((await RowAsync(h, created.Id, h.Nathan.Id)).ForgeLogin);
    }

    [Fact]
    public async Task AMemberChangingTheCaseOfTheirOwnAccount_Is200()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("nathan-dev"), default);

        var result = Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("Nathan-Dev"), default));

        Assert.Equal("Nathan-Dev", Assert.Single(result).ForgeLogin);
        Assert.Equal("Nathan-Dev", (await RowAsync(h, created.Id, h.Nathan.Id)).ForgeLogin);
    }

    [Fact]
    public async Task TheSameForgeAccountOnTwoProjects_IsAccepted()
    {
        var h = await NewAsync();
        var one = Created(await h.Projects.CreateProject(new ProjectCreateRequest("ONE", "One"), default));
        var two = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TWO", "Two"), default));
        var alice = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(one.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, "shared", null), default);

        var result = await h.Projects.PutMember(two.Id, h.Nathan.Id, Owner("shared"), default);

        Assert.Equal("shared", Assert.Single(Value(result)).ForgeLogin);
    }

    [Fact]
    public async Task AKey_IsRefusedTheForgeFieldsBeforeAnythingElse()
    {
        var h = await NewAsync(program: true);

        var put = await h.Projects.PutMember(h.ProjectId, Guid.NewGuid(), Owner("someone", true), default);

        Assert.Equal(403, ((ObjectResult)put.Result!).StatusCode);
        Assert.Empty(await h.Db.ProjectMembers.Where(m => m.ForgeLogin != null).ToListAsync());
    }

    [Fact]
    public async Task ANonOwnerPerson_IsRefusedTheForgeFields()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Principal = alice;
        h.Actors.Me = alice;

        var put = await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, "alice-dev", true), default);

        Assert.Equal(403, ((ObjectResult)put.Result!).StatusCode);
        Assert.Null((await RowAsync(h, created.Id, alice.Id)).ForgeLogin);
    }

    [Fact]
    public async Task ReSendingTheAccountAndSwitchAMemberAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("nathan-dev", true), default);
        var before = await RowAsync(h, created.Id, h.Nathan.Id);
        h.Time.Advance(TimeSpan.FromHours(1));

        Value(await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner(" nathan-dev ", true), default));

        var after = await RowAsync(h, created.Id, h.Nathan.Id);
        Assert.Equal(before.PreApprovesPullRequestsAt, after.PreApprovesPullRequestsAt);
        Assert.Equal(before.ForgeLogin, after.ForgeLogin);
        Assert.Equal(Now, after.PreApprovesPullRequestsAt);
    }

    [Fact]
    public async Task AnOldClientSendingOnlyARole_ChangesNeitherTheAccountNorTheSwitch()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var alice = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver, "alice-dev", true), default);
        h.Time.Advance(TimeSpan.FromHours(1));

        Value(await h.Projects.PutMember(created.Id, alice.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default));

        var row = await RowAsync(h, created.Id, alice.Id);
        Assert.Equal(ProjectMemberRole.Owner, row.Role);
        Assert.Equal("alice-dev", row.ForgeLogin);
        Assert.True(row.PreApprovesPullRequests);
        Assert.Equal(Now, row.PreApprovesPullRequestsAt);
    }

    [Fact]
    public async Task GetMembersAndGetProjects_CarryTheAccountAndTheSwitch()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutMember(created.Id, h.Nathan.Id, Owner("nathan-dev", true), default);

        var members = Assert.Single(Value(await h.Projects.GetMembers(created.Id, default)));
        var onBoard = Assert.Single(Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).Members);

        foreach (var member in new[] { members, onBoard })
        {
            Assert.Equal("nathan-dev", member.ForgeLogin);
            Assert.True(member.PreApprovesPullRequests);
            Assert.Equal(h.Nathan.Name, member.PreApprovesPullRequestsBy);
            Assert.Equal(Now, member.PreApprovesPullRequestsAt);
        }
    }

    // ---- Landing ----

    [Fact]
    public async Task AnOwnerSettingLandingAndChecksRequired_RoundTripsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(Landings.Trunk, false), default));
        Assert.Equal(Landings.Trunk, written.Landing);
        Assert.False(written.ChecksRequired);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(Landings.Trunk, read.Landing);
        Assert.False(read.ChecksRequired);
    }

    [Fact]
    public async Task AProject_StartsBringingBranchesCurrentBeforeMerging()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.True(created.UpdateBeforeMerge);
        Assert.True((await h.Db.Projects.FindAsync(created.Id))!.UpdateBeforeMerge);
    }

    [Fact]
    public async Task AnOwnerTurningUpdateBeforeMergeOff_RoundTripsAndLeavesTheRestAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutLanding(
            created.Id, new ProjectLandingWriteRequest(null, null, UpdateBeforeMerge: false), default));
        Assert.False(written.UpdateBeforeMerge);
        Assert.Equal(Landings.PullRequest, written.Landing);
        Assert.True(written.ChecksRequired);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(read.UpdateBeforeMerge);

        // Null leaves it alone, as every other landing field.
        var untouched = Value(await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, false), default));
        Assert.False(untouched.UpdateBeforeMerge);
        Assert.False(untouched.ChecksRequired);

        var back = Value(await h.Projects.PutLanding(
            created.Id, new ProjectLandingWriteRequest(null, null, UpdateBeforeMerge: true), default));
        Assert.True(back.UpdateBeforeMerge);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutLandingNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(Landings.Trunk, false), default);

        Assert.Contains("TST", Reason(result.Result));
        Assert.Equal(Landings.PullRequest, (await h.Db.Projects.FindAsync(created.Id))!.Landing);
    }

    [Fact]
    public async Task AKey_Is403OnPutLanding()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(Landings.Trunk, false), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task AnUnknownLandingValue_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest("carrier-pigeon", false), default);

        Assert.Contains("landing", Reason(result.Result));
        var project = await h.Db.Projects.FindAsync(created.Id);
        Assert.Equal(Landings.PullRequest, project!.Landing);
        Assert.True(project.ChecksRequired);
    }

    [Fact]
    public async Task ResendingTheLandingAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(Landings.Trunk, false), default);
        var countBefore = await h.Db.Projects.CountAsync();

        var result = Value(await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(Landings.Trunk, false), default));

        Assert.Equal(countBefore, await h.Db.Projects.CountAsync());
        Assert.Equal(Landings.Trunk, result.Landing);
        Assert.False(result.ChecksRequired);
    }

    [Fact]
    public async Task PatchProject_LeavesLandingAndChecksRequiredAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(Landings.Trunk, false), default);

        var patched = Value(await h.Projects.PatchProject(created.Id, new ProjectPatchRequest("Renamed"), default));

        Assert.Equal(Landings.Trunk, patched.Landing);
        Assert.False(patched.ChecksRequired);
    }

    [Fact]
    public async Task AProject_StartsWithOnePullRequestOff()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.OnePullRequest);
        Assert.False(Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).OnePullRequest);
    }

    [Fact]
    public async Task AnOwnerSettingOnePullRequest_RoundTripsAndLeavesLandingAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, null, true), default));

        Assert.True(written.OnePullRequest);
        Assert.Equal(Landings.PullRequest, written.Landing);
        Assert.True(written.ChecksRequired);
        Assert.True(Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).OnePullRequest);
    }

    [Fact]
    public async Task OmittingOnePullRequest_LeavesItWhereItWas()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, null, true), default);

        var written = Value(await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(Landings.Trunk, false), default));

        Assert.True(written.OnePullRequest);
    }

    [Fact]
    public async Task OnePullRequest_CanBeTurnedBackOff()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, null, true), default);

        var written = Value(await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, null, false), default));

        Assert.False(written.OnePullRequest);
    }

    [Fact]
    public async Task ANonOwnerApprover_CannotSetOnePullRequest()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, null, true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.OnePullRequest);
    }

    [Fact]
    public async Task AKey_CannotSetOnePullRequest()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(h.ProjectId))!.OnePullRequest);
    }

    // ---- Playbooks source ----

    [Fact]
    public async Task AKey_Is403OnPutPlaybooksSource()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutPlaybooksSource(h.ProjectId, new ProjectRepoSourcedWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutPlaybooksSourceNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default);

        Assert.Contains("TST", Reason(result.Result));
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.RepoSourced);
    }

    [Fact]
    public async Task TurningOnWithNoRepositoryBound_IsRefusedNamingTheProjectsPage()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default);

        Assert.Contains("Projects page", Reason(result.Result));
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.RepoSourced);
    }

    [Fact]
    public async Task TurningOnWithOnePlaybookRowNamingIt_IsRefusedInTheSingular()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRepositories(
            created.Id, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);
        await AddPlaybookRowsAsync(h, created.Id, 1);

        var result = await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default);

        var reason = Reason(result.Result);
        Assert.Contains("1 playbook row", reason);
        Assert.Contains("still names this project", reason);
        Assert.Contains("delete it or hand it", reason);
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.RepoSourced);
    }

    [Fact]
    public async Task TurningOnWithTwoPlaybookRowsNamingIt_IsRefusedInThePlural()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRepositories(
            created.Id, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);
        await AddPlaybookRowsAsync(h, created.Id, 2);

        var result = await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default);

        var reason = Reason(result.Result);
        Assert.Contains("2 playbook rows", reason);
        Assert.Contains("still name this project", reason);
        Assert.Contains("delete them or hand them", reason);
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.RepoSourced);
    }

    [Fact]
    public async Task TurningOnWithARepositoryBoundAndNoPlaybookRows_Succeeds()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRepositories(
            created.Id, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);

        var written = Value(await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default));

        Assert.True(written.RepoSourced);
        Assert.Equal(h.Nathan.Name, written.RepoSourcedBy);
        Assert.Equal(Now, written.RepoSourcedAt);
    }

    [Fact]
    public async Task TurningOff_SucceedsAndLeavesEveryTableRowExactlyAsItWas()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRepositories(
            created.Id, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);
        await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default);
        var repositoryId = (await h.Db.ProjectRepositories.SingleAsync(r => r.ProjectId == created.Id)).Id;
        var rowCountBefore = await h.Db.Projects.CountAsync();

        var written = Value(await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(false), default));

        Assert.False(written.RepoSourced);
        Assert.Equal(h.Nathan.Name, written.RepoSourcedBy);
        Assert.Equal(Now, written.RepoSourcedAt);
        Assert.Equal(rowCountBefore, await h.Db.Projects.CountAsync());
        Assert.Equal(repositoryId, (await h.Db.ProjectRepositories.SingleAsync(r => r.ProjectId == created.Id)).Id);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsRepoSourcedFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.RepoSourced);
        Assert.Null(created.RepoSourcedBy);
        Assert.Null(created.RepoSourcedAt);

        await h.Projects.PutRepositories(
            created.Id, [new ProjectRepositoryWriteRequest("https://example.com/owner/repo.git", null)], default);
        await h.Projects.PutPlaybooksSource(created.Id, new ProjectRepoSourcedWriteRequest(true), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(read.RepoSourced);
        Assert.Equal(h.Nathan.Name, read.RepoSourcedBy);
        Assert.Equal(Now, read.RepoSourcedAt);
    }

    // ---- Binds tracker ----

    [Fact]
    public async Task AKey_Is403OnPutBindsTracker()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutBindsTracker(h.ProjectId, new ProjectBindsTrackerWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutBindsTrackerNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = await NewBoundProjectAsync(h, "TST");
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutBindsTracker(created.Id, new ProjectBindsTrackerWriteRequest(true), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("TST", Reason(result.Result));
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.BindsTracker);
    }

    [Fact]
    public async Task TurningOnWithNoRepositoryBound_IsRefusedNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutBindsTracker(created.Id, new ProjectBindsTrackerWriteRequest(true), default);

        Assert.Contains("400", Reason(result.Result));
        Assert.Contains("TST binds no repository", Reason(result.Result));
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.BindsTracker);
    }

    [Fact]
    public async Task TurningOn_SucceedsRecordingWhoAndWhen_AndClearsNothingWhenNoProjectHadIt()
    {
        var h = await NewAsync();
        var created = await NewBoundProjectAsync(h, "TST");

        var written = Value(await h.Projects.PutBindsTracker(created.Id, new ProjectBindsTrackerWriteRequest(true), default));

        Assert.True(written.Project.BindsTracker);
        Assert.Equal(h.Nathan.Name, written.Project.BindsTrackerBy);
        Assert.Equal(Now, written.Project.BindsTrackerAt);
        Assert.Null(written.ClearedKey);
    }

    [Fact]
    public async Task ASecondProjectTurningOn_TakesTheFlagFromTheFirst_AndNamesItsKey()
    {
        var h = await NewAsync();
        var first = await NewBoundProjectAsync(h, "ONE");
        var second = await NewBoundProjectAsync(h, "TWO");
        await h.Projects.PutBindsTracker(first.Id, new ProjectBindsTrackerWriteRequest(true), default);
        h.Time.Advance(TimeSpan.FromHours(1));

        var written = Value(await h.Projects.PutBindsTracker(second.Id, new ProjectBindsTrackerWriteRequest(true), default));

        Assert.True(written.Project.BindsTracker);
        Assert.Equal("ONE", written.ClearedKey);
        var rows = await h.Db.Projects.ToListAsync();
        Assert.Equal(["TWO"], rows.Where(p => p.BindsTracker).Select(p => p.Key));
        var cleared = rows.Single(p => p.Key == "ONE");
        Assert.Equal(h.Nathan.Name, cleared.BindsTrackerBy);
        Assert.Equal(Now.AddHours(1), cleared.BindsTrackerAt);
    }

    [Fact]
    public async Task TurningOff_ClearsOnlyThatProject()
    {
        var h = await NewAsync();
        var first = await NewBoundProjectAsync(h, "ONE");
        var second = await NewBoundProjectAsync(h, "TWO");
        await h.Projects.PutBindsTracker(first.Id, new ProjectBindsTrackerWriteRequest(true), default);

        var written = Value(await h.Projects.PutBindsTracker(first.Id, new ProjectBindsTrackerWriteRequest(false), default));

        Assert.False(written.Project.BindsTracker);
        Assert.Null(written.ClearedKey);
        Assert.Empty(await h.Db.Projects.Where(p => p.BindsTracker).ToListAsync());
        Assert.Null((await h.Db.Projects.FindAsync(second.Id))!.BindsTrackerBy);
    }

    [Fact]
    public async Task TurningOffAProjectThatDoesNotHaveIt_LeavesTheHolderAlone()
    {
        var h = await NewAsync();
        var first = await NewBoundProjectAsync(h, "ONE");
        var second = await NewBoundProjectAsync(h, "TWO");
        await h.Projects.PutBindsTracker(first.Id, new ProjectBindsTrackerWriteRequest(true), default);

        var written = Value(await h.Projects.PutBindsTracker(second.Id, new ProjectBindsTrackerWriteRequest(false), default));

        Assert.Null(written.ClearedKey);
        Assert.Null(written.Project.BindsTrackerAt);
        Assert.True((await h.Db.Projects.FindAsync(first.Id))!.BindsTracker);
    }

    [Fact]
    public async Task TurningOnAProjectThatAlreadyHasIt_ChangesNothing()
    {
        var h = await NewAsync();
        var created = await NewBoundProjectAsync(h, "TST");
        await h.Projects.PutBindsTracker(created.Id, new ProjectBindsTrackerWriteRequest(true), default);
        h.Time.Advance(TimeSpan.FromHours(1));

        var written = Value(await h.Projects.PutBindsTracker(created.Id, new ProjectBindsTrackerWriteRequest(true), default));

        Assert.True(written.Project.BindsTracker);
        Assert.Null(written.ClearedKey);
        Assert.Equal(Now, written.Project.BindsTrackerAt);
    }

    [Fact]
    public async Task GetProjects_CarriesTheFlagOnEveryProject_AndExactlyOneReadsTrue()
    {
        var h = await NewAsync();
        var first = await NewBoundProjectAsync(h, "ONE");
        await NewBoundProjectAsync(h, "TWO");
        await h.Projects.PutBindsTracker(first.Id, new ProjectBindsTrackerWriteRequest(true), default);

        var read = Value(await h.Projects.GetProjects(default));

        Assert.Equal(3, read.Count);
        Assert.Equal(["ONE"], read.Where(p => p.BindsTracker).Select(p => p.Key));
        Assert.Equal(h.Nathan.Name, read.Single(p => p.Key == "ONE").BindsTrackerBy);
    }

    [Fact]
    public async Task APatchProject_LeavesTheFlagUntouched()
    {
        var h = await NewAsync();
        var created = await NewBoundProjectAsync(h, "TST");
        await h.Projects.PutBindsTracker(created.Id, new ProjectBindsTrackerWriteRequest(true), default);

        var patched = Value(await h.Projects.PatchProject(created.Id, new ProjectPatchRequest("Renamed"), default));

        Assert.Equal("Renamed", patched.Name);
        Assert.True(patched.BindsTracker);
    }

    private static async Task<ProjectDto> NewBoundProjectAsync(Harness h, string key)
    {
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest(key, key), default));
        await h.Projects.PutRepositories(
            created.Id, [new ProjectRepositoryWriteRequest($"https://example.com/owner/{key.ToLowerInvariant()}.git", null)], default);
        return created;
    }

    // ---- Stories on epics ----

    [Fact]
    public async Task AKey_Is403OnPutStoriesOnEpics()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutStoriesOnEpics(h.ProjectId, new ProjectStoriesOnEpicsWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutStoriesOnEpicsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutStoriesOnEpics(created.Id, new ProjectStoriesOnEpicsWriteRequest(true), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether stories show on their epics", Reason(result.Result));
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.StoriesOnEpics);
    }

    [Fact]
    public async Task AnOwnersTrueThenFalse_RoundTripsThroughAFreshGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        Assert.False(created.StoriesOnEpics);

        var on = Value(await h.Projects.PutStoriesOnEpics(created.Id, new ProjectStoriesOnEpicsWriteRequest(true), default));
        var readOn = Value(await h.Projects.GetProjects(default)).Single(p => p.Key == "TST");

        Assert.True(on.StoriesOnEpics);
        Assert.True(readOn.StoriesOnEpics);

        var off = Value(await h.Projects.PutStoriesOnEpics(created.Id, new ProjectStoriesOnEpicsWriteRequest(false), default));
        var readOff = Value(await h.Projects.GetProjects(default)).Single(p => p.Key == "TST");

        Assert.False(off.StoriesOnEpics);
        Assert.False(readOff.StoriesOnEpics);
    }

    [Fact]
    public async Task ResendingTheStoriesOnEpicsAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutStoriesOnEpics(created.Id, new ProjectStoriesOnEpicsWriteRequest(true), default);
        var countBefore = await h.Db.Projects.CountAsync();

        var result = Value(await h.Projects.PutStoriesOnEpics(created.Id, new ProjectStoriesOnEpicsWriteRequest(true), default));

        Assert.Equal(countBefore, await h.Db.Projects.CountAsync());
        Assert.True(result.StoriesOnEpics);
    }

    // ---- Check approves merge ----

    [Fact]
    public async Task AKey_Is403OnPutCheckApprovesMerge()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutCheckApprovesMerge(h.ProjectId, new ProjectCheckApprovesMergeWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(h.ProjectId))!.CheckApprovesMerge);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutCheckApprovesMergeNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(true), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether a passing check approves the merge", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.False(row.CheckApprovesMerge);
        Assert.Null(row.CheckApprovesMergeBy);
        Assert.Null(row.CheckApprovesMergeAt);
    }

    [Fact]
    public async Task PutCheckApprovesMerge_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutCheckApprovesMerge(h.ProjectId + 1000, new ProjectCheckApprovesMergeWriteRequest(true), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwnerTurningItOn_StampsWhoAndWhenWithNoRepositoryAndNoMergeColumn()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        Assert.Empty(created.Repositories);

        var written = Value(await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(true), default));

        Assert.True(written.CheckApprovesMerge);
        Assert.Equal(h.Nathan.Name, written.CheckApprovesMergeBy);
        Assert.Equal(Now, written.CheckApprovesMergeAt);
    }

    [Fact]
    public async Task AnOwnerTurningItOff_RestampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.CheckApprovesMergeBy = "someone earlier";
        row.CheckApprovesMergeAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(false), default));

        Assert.False(written.CheckApprovesMerge);
        Assert.Equal(h.Nathan.Name, written.CheckApprovesMergeBy);
        Assert.Equal(Now, written.CheckApprovesMergeAt);
    }

    [Fact]
    public async Task ResendingTheCheckApprovesMergeAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.CheckApprovesMergeBy = "someone earlier";
        row.CheckApprovesMergeAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(true), default));

        Assert.True(result.CheckApprovesMerge);
        Assert.Equal("someone earlier", result.CheckApprovesMergeBy);
        Assert.Equal(Now.AddDays(-1), result.CheckApprovesMergeAt);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsCheckApprovesMergeFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.CheckApprovesMerge);
        Assert.Null(created.CheckApprovesMergeBy);
        Assert.Null(created.CheckApprovesMergeAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(fresh.CheckApprovesMerge);
        Assert.Null(fresh.CheckApprovesMergeBy);
        Assert.Null(fresh.CheckApprovesMergeAt);

        await h.Projects.PutCheckApprovesMerge(created.Id, new ProjectCheckApprovesMergeWriteRequest(true), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(read.CheckApprovesMerge);
        Assert.Equal(h.Nathan.Name, read.CheckApprovesMergeBy);
        Assert.Equal(Now, read.CheckApprovesMergeAt);
    }

    // ---- One-PR policy ----

    private static async Task<ProjectDto> PutPolicy(Harness h, int id, string policy) =>
        Value(await h.Projects.PutOnePrPolicy(id, new ProjectOnePrPolicyWriteRequest(policy), default));

    [Fact]
    public async Task AFreshProject_StartsOptionalWithNoByOrAt()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Equal(OnePullRequestPolicies.Optional, created.OnePullRequestPolicy);
        Assert.Null(created.OnePullRequestPolicyBy);
        Assert.Null(created.OnePullRequestPolicyAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(OnePullRequestPolicies.Optional, fresh.OnePullRequestPolicy);
        Assert.Null(fresh.OnePullRequestPolicyBy);
        Assert.Null(fresh.OnePullRequestPolicyAt);
    }

    [Fact]
    public async Task AnOwner_RoundTripsOptionalToEnforcedToOptional()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        h.Time.SetUtcNow(Now.AddMinutes(1));
        var enforced = await PutPolicy(h, created.Id, OnePullRequestPolicies.Enforced);
        Assert.Equal(OnePullRequestPolicies.Enforced, enforced.OnePullRequestPolicy);
        Assert.Equal(h.Nathan.Name, enforced.OnePullRequestPolicyBy);
        Assert.Equal(Now.AddMinutes(1), enforced.OnePullRequestPolicyAt);

        h.Time.SetUtcNow(Now.AddMinutes(2));
        var optional = await PutPolicy(h, created.Id, OnePullRequestPolicies.Optional);
        Assert.Equal(OnePullRequestPolicies.Optional, optional.OnePullRequestPolicy);
        Assert.Equal(h.Nathan.Name, optional.OnePullRequestPolicyBy);
        Assert.Equal(Now.AddMinutes(2), optional.OnePullRequestPolicyAt);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutOnePrPolicyNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutOnePrPolicy(created.Id, new ProjectOnePrPolicyWriteRequest(OnePullRequestPolicies.Enforced), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change its one-pull-request policy", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Equal(OnePullRequestPolicies.Optional, row.OnePullRequestPolicy);
        Assert.Null(row.OnePullRequestPolicyBy);
        Assert.Null(row.OnePullRequestPolicyAt);
    }

    [Fact]
    public async Task AKey_Is403OnPutOnePrPolicy()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutOnePrPolicy(h.ProjectId, new ProjectOnePrPolicyWriteRequest(OnePullRequestPolicies.Enforced), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(OnePullRequestPolicies.Optional, (await h.Db.Projects.FindAsync(h.ProjectId))!.OnePullRequestPolicy);
    }

    [Fact]
    public async Task ANonsensePolicy_Is400NamingBothValuesAndWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutOnePrPolicy(created.Id, new ProjectOnePrPolicyWriteRequest("nonsense"), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var reason = Reason(result.Result);
        Assert.Contains("nonsense", reason);
        Assert.Contains(OnePullRequestPolicies.Optional, reason);
        Assert.Contains(OnePullRequestPolicies.Enforced, reason);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Equal(OnePullRequestPolicies.Optional, row.OnePullRequestPolicy);
    }

    [Fact]
    public async Task PutOnePrPolicy_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutOnePrPolicy(h.ProjectId + 1000, new ProjectOnePrPolicyWriteRequest(OnePullRequestPolicies.Enforced), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ResendingTheEnforcedPolicyAlreadyHeld_KeepsByAndAt_AndSkipsReconciliation()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        var row = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        row.OnePullRequestPolicy = OnePullRequestPolicies.Enforced;
        row.OnePullRequestPolicyBy = "someone earlier";
        row.OnePullRequestPolicyAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();
        var story = await IssueAsync(h, "story", todo.Id, onePr: true);

        var result = await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        Assert.Equal(OnePullRequestPolicies.Enforced, result.OnePullRequestPolicy);
        Assert.Equal("someone earlier", result.OnePullRequestPolicyBy);
        Assert.Equal(Now.AddDays(-1), result.OnePullRequestPolicyAt);
        h.Db.ChangeTracker.Clear();
        var storyRow = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.True(storyRow.OnePullRequest);
        Assert.Empty(storyRow.Events);
    }

    [Fact]
    public async Task Tightening_ReturnsAnUnstartedOverrideOfAStoryAndABugToInherit()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", todo.Id, onePr: true);
        await IssueAsync(h, "task", todo.Id, story.Id);
        var bug = await IssueAsync(h, "bug", todo.Id, onePr: false);
        await IssueAsync(h, "task", todo.Id, bug.Id);
        story.UpdatedAt = Now.AddDays(-1);
        bug.UpdatedAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();
        h.Time.SetUtcNow(Now.AddMinutes(1));

        await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        h.Db.ChangeTracker.Clear();
        var storyRow = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.Null(storyRow.OnePullRequest);
        Assert.Equal(h.Time.GetUtcNow(), storyRow.UpdatedAt);
        var storyEvent = Assert.Single(storyRow.Events);
        Assert.Equal(EfHatchIssueEvent.OnePrChanged, storyEvent.Kind);
        Assert.Equal("Nathan", storyEvent.Actor);
        var storyPayload = System.Text.Json.JsonDocument.Parse(storyEvent.Payload!).RootElement;
        Assert.Equal("on", storyPayload.GetProperty("from").GetString());
        Assert.Equal("inherit", storyPayload.GetProperty("to").GetString());
        Assert.Contains("nothing under this story started", storyPayload.GetProperty("fixedBecause").GetString());

        var bugRow = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == bug.Id);
        Assert.Null(bugRow.OnePullRequest);
        Assert.Equal(h.Time.GetUtcNow(), bugRow.UpdatedAt);
        var bugEvent = Assert.Single(bugRow.Events);
        Assert.Equal(EfHatchIssueEvent.OnePrChanged, bugEvent.Kind);
        var bugPayload = System.Text.Json.JsonDocument.Parse(bugEvent.Payload!).RootElement;
        Assert.Equal("off", bugPayload.GetProperty("from").GetString());
        Assert.Equal("inherit", bugPayload.GetProperty("to").GetString());
        Assert.Contains("nothing under this story started", bugPayload.GetProperty("fixedBecause").GetString());
    }

    [Fact]
    public async Task Tightening_LeavesAStartedStorysOverrideAlone()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", doing.Id, onePr: true);
        await IssueAsync(h, "task", doing.Id, story.Id);
        var updatedAt = story.UpdatedAt;

        await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.True(row.OnePullRequest);
        Assert.Empty(row.Events);
        Assert.Equal(updatedAt, row.UpdatedAt);
    }

    [Fact]
    public async Task Tightening_LeavesATerminalStorysOverrideAloneWhenATaskSitsInDone()
    {
        var h = await NewAsync();
        await BoardAsync(h);
        var done = await h.Db.Statuses.SingleAsync(s => s.IsTerminal);
        var story = await IssueAsync(h, "story", done.Id, onePr: true);
        await IssueAsync(h, "task", done.Id, story.Id);
        var updatedAt = story.UpdatedAt;

        await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.True(row.OnePullRequest);
        Assert.Empty(row.Events);
        Assert.Equal(updatedAt, row.UpdatedAt);
    }

    [Fact]
    public async Task Loosening_WritesOnlyTheProjectRowAndLeavesEveryIssueAlone()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var row = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        row.OnePullRequestPolicy = OnePullRequestPolicies.Enforced;
        await h.Db.SaveChangesAsync();
        var story = await IssueAsync(h, "story", todo.Id, onePr: false);
        var bug = await IssueAsync(h, "bug", todo.Id, onePr: true);
        var storyUpdatedAt = story.UpdatedAt;
        var bugUpdatedAt = bug.UpdatedAt;

        var result = await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Optional);

        Assert.Equal(OnePullRequestPolicies.Optional, result.OnePullRequestPolicy);
        Assert.Equal(h.Nathan.Name, result.OnePullRequestPolicyBy);
        Assert.Equal(Now, result.OnePullRequestPolicyAt);
        h.Db.ChangeTracker.Clear();
        var storyRow = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.False(storyRow.OnePullRequest);
        Assert.Empty(storyRow.Events);
        Assert.Equal(storyUpdatedAt, storyRow.UpdatedAt);
        var bugRow = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == bug.Id);
        Assert.True(bugRow.OnePullRequest);
        Assert.Empty(bugRow.Events);
        Assert.Equal(bugUpdatedAt, bugRow.UpdatedAt);
    }

    [Fact]
    public async Task OnePrEnforced_FollowsTheProjectLive()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", todo.Id);

        var before = await IssueProjection.ToDtoAsync(h.Db, h.Actors, story, TestClaims.With(), Now, default);
        Assert.False(before.OnePrEnforced);
        var updatedAtBefore = before.UpdatedAt;

        await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);
        h.Db.ChangeTracker.Clear();
        var afterEnforcedRow = await h.Db.Issues.SingleAsync(i => i.Id == story.Id);
        var afterEnforced = await IssueProjection.ToDtoAsync(h.Db, h.Actors, afterEnforcedRow, TestClaims.With(), Now, default);
        Assert.True(afterEnforced.OnePrEnforced);
        Assert.Equal(updatedAtBefore, afterEnforced.UpdatedAt);

        await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Optional);
        h.Db.ChangeTracker.Clear();
        var afterOptionalRow = await h.Db.Issues.SingleAsync(i => i.Id == story.Id);
        var afterOptional = await IssueProjection.ToDtoAsync(h.Db, h.Actors, afterOptionalRow, TestClaims.With(), Now, default);
        Assert.False(afterOptional.OnePrEnforced);
        Assert.Equal(updatedAtBefore, afterOptional.UpdatedAt);
    }

    // ---- No-code closes ----

    [Fact]
    public async Task AKey_Is403OnPutNoCodeCloses()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutNoCodeCloses(h.ProjectId, new ProjectNoCodeClosesWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(h.ProjectId))!.NoCodeCloses);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutNoCodeClosesNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(true), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether a no-code declaration closes the ticket", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.False(row.NoCodeCloses);
        Assert.Null(row.NoCodeClosesBy);
        Assert.Null(row.NoCodeClosesAt);
    }

    [Fact]
    public async Task PutNoCodeCloses_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutNoCodeCloses(h.ProjectId + 1000, new ProjectNoCodeClosesWriteRequest(true), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwnerTurningNoCodeClosesOn_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(true), default));

        Assert.True(written.NoCodeCloses);
        Assert.Equal(h.Nathan.Name, written.NoCodeClosesBy);
        Assert.Equal(Now, written.NoCodeClosesAt);
    }

    [Fact]
    public async Task AnOwnerTurningNoCodeClosesOff_RestampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.NoCodeClosesBy = "someone earlier";
        row.NoCodeClosesAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(false), default));

        Assert.False(written.NoCodeCloses);
        Assert.Equal(h.Nathan.Name, written.NoCodeClosesBy);
        Assert.Equal(Now, written.NoCodeClosesAt);
    }

    [Fact]
    public async Task ResendingTheNoCodeClosesAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.NoCodeClosesBy = "someone earlier";
        row.NoCodeClosesAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(true), default));

        Assert.True(result.NoCodeCloses);
        Assert.Equal("someone earlier", result.NoCodeClosesBy);
        Assert.Equal(Now.AddDays(-1), result.NoCodeClosesAt);
    }

    // ---- Screening: runners read pitches ----

    [Fact]
    public async Task AKey_Is403OnPutScreening()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutScreening(h.ProjectId, new ProjectScreeningWriteRequest(false), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.True((await h.Db.Projects.FindAsync(h.ProjectId))!.ScreensPitches);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutScreeningNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutScreening(created.Id, new ProjectScreeningWriteRequest(false), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether runners read its pitches", Reason(result.Result));
        Assert.True((await h.Db.Projects.FindAsync(created.Id))!.ScreensPitches);
    }

    [Fact]
    public async Task PutScreening_WithoutOn_Is400AndChangesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutScreening(created.Id, new ProjectScreeningWriteRequest(null), default);

        Assert.Contains("400", Reason(result.Result));
        Assert.Contains("screening is set with on: true or on: false", Reason(result.Result));
        Assert.True((await h.Db.Projects.FindAsync(created.Id))!.ScreensPitches);
    }

    [Fact]
    public async Task PutScreening_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutScreening(h.ProjectId + 1000, new ProjectScreeningWriteRequest(false), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ANewProject_ReadsPitchesFromOutside_AndTheSwitchRoundTripsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        Assert.True(created.ScreensPitches);
        Assert.True(Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).ScreensPitches);

        var off = Value(await h.Projects.PutScreening(created.Id, new ProjectScreeningWriteRequest(false), default));

        Assert.False(off.ScreensPitches);
        Assert.False(Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).ScreensPitches);

        await h.Projects.PutScreening(created.Id, new ProjectScreeningWriteRequest(true), default);

        Assert.True(Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).ScreensPitches);
    }

    [Fact]
    public async Task ResendingTheScreeningAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutScreening(created.Id, new ProjectScreeningWriteRequest(false), default);
        h.Db.ChangeTracker.Clear();

        var result = Value(await h.Projects.PutScreening(created.Id, new ProjectScreeningWriteRequest(false), default));

        Assert.False(result.ScreensPitches);
        Assert.Empty(h.Db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged));
    }

    [Fact]
    public async Task ProjectDto_RoundTripsNoCodeClosesFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.NoCodeCloses);
        Assert.Null(created.NoCodeClosesBy);
        Assert.Null(created.NoCodeClosesAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(fresh.NoCodeCloses);
        Assert.Null(fresh.NoCodeClosesBy);
        Assert.Null(fresh.NoCodeClosesAt);

        await h.Projects.PutNoCodeCloses(created.Id, new ProjectNoCodeClosesWriteRequest(true), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(read.NoCodeCloses);
        Assert.Equal(h.Nathan.Name, read.NoCodeClosesBy);
        Assert.Equal(Now, read.NoCodeClosesAt);
    }

    // ---- Runners work contributions ----

    [Fact]
    public async Task AKey_Is403OnPutRunnersWorkContributions()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutRunnersWorkContributions(h.ProjectId, new ProjectRunnersWorkContributionsWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(h.ProjectId))!.RunnersWorkContributions);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutRunnersWorkContributionsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(true), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether runners work a contribution's branch", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.False(row.RunnersWorkContributions);
        Assert.Null(row.RunnersWorkContributionsBy);
        Assert.Null(row.RunnersWorkContributionsAt);
    }

    [Fact]
    public async Task PutRunnersWorkContributions_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutRunnersWorkContributions(h.ProjectId + 1000, new ProjectRunnersWorkContributionsWriteRequest(true), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwnerTurningRunnersWorkContributionsOn_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(true), default));

        Assert.True(written.RunnersWorkContributions);
        Assert.Equal(h.Nathan.Name, written.RunnersWorkContributionsBy);
        Assert.Equal(Now, written.RunnersWorkContributionsAt);
    }

    [Fact]
    public async Task AnOwnerTurningRunnersWorkContributionsOff_RestampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.RunnersWorkContributionsBy = "someone earlier";
        row.RunnersWorkContributionsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(false), default));

        Assert.False(written.RunnersWorkContributions);
        Assert.Equal(h.Nathan.Name, written.RunnersWorkContributionsBy);
        Assert.Equal(Now, written.RunnersWorkContributionsAt);
    }

    [Fact]
    public async Task ResendingTheRunnersWorkContributionsAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.RunnersWorkContributionsBy = "someone earlier";
        row.RunnersWorkContributionsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(true), default));

        Assert.True(result.RunnersWorkContributions);
        Assert.Equal("someone earlier", result.RunnersWorkContributionsBy);
        Assert.Equal(Now.AddDays(-1), result.RunnersWorkContributionsAt);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsRunnersWorkContributionsFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.RunnersWorkContributions);
        Assert.Null(created.RunnersWorkContributionsBy);
        Assert.Null(created.RunnersWorkContributionsAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(fresh.RunnersWorkContributions);
        Assert.Null(fresh.RunnersWorkContributionsBy);
        Assert.Null(fresh.RunnersWorkContributionsAt);

        await h.Projects.PutRunnersWorkContributions(created.Id, new ProjectRunnersWorkContributionsWriteRequest(true), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(read.RunnersWorkContributions);
        Assert.Equal(h.Nathan.Name, read.RunnersWorkContributionsBy);
        Assert.Equal(Now, read.RunnersWorkContributionsAt);
    }

    // ---- Files contributions ----

    [Fact]
    public async Task AKey_Is403OnPutFilesContributions()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutFilesContributions(h.ProjectId, new ProjectFilesContributionsWriteRequest(true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(h.ProjectId))!.FilesContributions);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutFilesContributionsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(true), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether this board files outside pull requests", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.False(row.FilesContributions);
        Assert.Null(row.FilesContributionsBy);
        Assert.Null(row.FilesContributionsAt);
    }

    [Fact]
    public async Task PutFilesContributions_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutFilesContributions(h.ProjectId + 1000, new ProjectFilesContributionsWriteRequest(true), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwnerTurningFilesContributionsOn_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(true), default));

        Assert.True(written.FilesContributions);
        Assert.Equal(h.Nathan.Name, written.FilesContributionsBy);
        Assert.Equal(Now, written.FilesContributionsAt);
    }

    [Fact]
    public async Task AnOwnerTurningFilesContributionsOff_RestampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.FilesContributionsBy = "someone earlier";
        row.FilesContributionsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(false), default));

        Assert.False(written.FilesContributions);
        Assert.Equal(h.Nathan.Name, written.FilesContributionsBy);
        Assert.Equal(Now, written.FilesContributionsAt);
    }

    [Fact]
    public async Task ResendingTheFilesContributionsAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(true), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.FilesContributionsBy = "someone earlier";
        row.FilesContributionsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(true), default));

        Assert.True(result.FilesContributions);
        Assert.Equal("someone earlier", result.FilesContributionsBy);
        Assert.Equal(Now.AddDays(-1), result.FilesContributionsAt);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsFilesContributionsFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.False(created.FilesContributions);
        Assert.Null(created.FilesContributionsBy);
        Assert.Null(created.FilesContributionsAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(fresh.FilesContributions);
        Assert.Null(fresh.FilesContributionsBy);
        Assert.Null(fresh.FilesContributionsAt);

        await h.Projects.PutFilesContributions(created.Id, new ProjectFilesContributionsWriteRequest(true), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(read.FilesContributions);
        Assert.Equal(h.Nathan.Name, read.FilesContributionsBy);
        Assert.Equal(Now, read.FilesContributionsAt);
    }

    // ---- Keys may set picks ----

    [Fact]
    public async Task AKey_Is403OnPutKeysPickModels()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutKeysPickModels(h.ProjectId, new ProjectKeysPickModelsWriteRequest(false), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.True((await h.Db.Projects.FindAsync(h.ProjectId))!.KeysPickModels);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutKeysPickModelsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutKeysPickModels(created.Id, new ProjectKeysPickModelsWriteRequest(false), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether keys may set picks", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.True(row.KeysPickModels);
        Assert.Null(row.KeysPickModelsBy);
        Assert.Null(row.KeysPickModelsAt);
    }

    [Fact]
    public async Task PutKeysPickModels_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutKeysPickModels(h.ProjectId + 1000, new ProjectKeysPickModelsWriteRequest(true), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task KeysPickModels_IsOnOnANewProject_AndTheReadShowsWhoTurnedItOffAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.True(created.KeysPickModels);
        Assert.Null(created.KeysPickModelsBy);
        Assert.Null(created.KeysPickModelsAt);

        await h.Projects.PutKeysPickModels(created.Id, new ProjectKeysPickModelsWriteRequest(false), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(read.KeysPickModels);
        Assert.Equal(h.Nathan.Name, read.KeysPickModelsBy);
        Assert.Equal(Now, read.KeysPickModelsAt);
    }

    [Fact]
    public async Task ResendingTheKeysPickModelsSettingAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var fresh = Value(await h.Projects.PutKeysPickModels(created.Id, new ProjectKeysPickModelsWriteRequest(true), default));
        Assert.Null(fresh.KeysPickModelsBy);
        Assert.Null(fresh.KeysPickModelsAt);

        await h.Projects.PutKeysPickModels(created.Id, new ProjectKeysPickModelsWriteRequest(false), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.KeysPickModelsBy = "someone earlier";
        row.KeysPickModelsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var again = Value(await h.Projects.PutKeysPickModels(created.Id, new ProjectKeysPickModelsWriteRequest(false), default));
        Assert.Equal("someone earlier", again.KeysPickModelsBy);
        Assert.Equal(Now.AddDays(-1), again.KeysPickModelsAt);

        var on = Value(await h.Projects.PutKeysPickModels(created.Id, new ProjectKeysPickModelsWriteRequest(true), default));
        Assert.True(on.KeysPickModels);
        Assert.Equal(h.Nathan.Name, on.KeysPickModelsBy);
        Assert.Equal(Now, on.KeysPickModelsAt);
    }

    // ---- Allows unsigned commits ----

    [Fact]
    public async Task AKey_Is403OnPutAllowsUnsignedCommits()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutAllowsUnsignedCommits(h.ProjectId, new ProjectAllowsUnsignedCommitsWriteRequest(false), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.True((await h.Db.Projects.FindAsync(h.ProjectId))!.AllowsUnsignedCommits);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutAllowsUnsignedCommitsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(false), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether it allows unsigned commits", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.True(row.AllowsUnsignedCommits);
        Assert.Null(row.AllowsUnsignedCommitsBy);
        Assert.Null(row.AllowsUnsignedCommitsAt);
    }

    [Fact]
    public async Task PutAllowsUnsignedCommits_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutAllowsUnsignedCommits(h.ProjectId + 1000, new ProjectAllowsUnsignedCommitsWriteRequest(false), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwnerTurningUnsignedCommitsOff_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(false), default));

        Assert.False(written.AllowsUnsignedCommits);
        Assert.Equal(h.Nathan.Name, written.AllowsUnsignedCommitsBy);
        Assert.Equal(Now, written.AllowsUnsignedCommitsAt);
    }

    [Fact]
    public async Task AnOwnerTurningUnsignedCommitsBackOn_RestampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(false), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.AllowsUnsignedCommitsBy = "someone earlier";
        row.AllowsUnsignedCommitsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(true), default));

        Assert.True(written.AllowsUnsignedCommits);
        Assert.Equal(h.Nathan.Name, written.AllowsUnsignedCommitsBy);
        Assert.Equal(Now, written.AllowsUnsignedCommitsAt);
    }

    [Fact]
    public async Task ResendingTheUnsignedCommitsSettingAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        // The default is on, so sending on is the held value and stamps nothing.
        var fresh = Value(await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(true), default));
        Assert.True(fresh.AllowsUnsignedCommits);
        Assert.Null(fresh.AllowsUnsignedCommitsBy);
        Assert.Null(fresh.AllowsUnsignedCommitsAt);

        await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(false), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.AllowsUnsignedCommitsBy = "someone earlier";
        row.AllowsUnsignedCommitsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(false), default));

        Assert.False(result.AllowsUnsignedCommits);
        Assert.Equal("someone earlier", result.AllowsUnsignedCommitsBy);
        Assert.Equal(Now.AddDays(-1), result.AllowsUnsignedCommitsAt);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsAllowsUnsignedCommitsFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.True(created.AllowsUnsignedCommits);
        Assert.Null(created.AllowsUnsignedCommitsBy);
        Assert.Null(created.AllowsUnsignedCommitsAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(fresh.AllowsUnsignedCommits);
        Assert.Null(fresh.AllowsUnsignedCommitsBy);
        Assert.Null(fresh.AllowsUnsignedCommitsAt);

        await h.Projects.PutAllowsUnsignedCommits(created.Id, new ProjectAllowsUnsignedCommitsWriteRequest(false), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(read.AllowsUnsignedCommits);
        Assert.Equal(h.Nathan.Name, read.AllowsUnsignedCommitsBy);
        Assert.Equal(Now, read.AllowsUnsignedCommitsAt);
    }

    // ---- Files second-try tickets ----

    [Fact]
    public async Task AKey_Is403OnPutFilesSecondTryTickets()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutFilesSecondTryTickets(h.ProjectId, new ProjectFilesSecondTryTicketsWriteRequest(false), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.True((await h.Db.Projects.FindAsync(h.ProjectId))!.FilesSecondTryTickets);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutFilesSecondTryTicketsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(false), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change whether it files bugs for second tries", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.True(row.FilesSecondTryTickets);
        Assert.Null(row.FilesSecondTryTicketsBy);
        Assert.Null(row.FilesSecondTryTicketsAt);
    }

    [Fact]
    public async Task PutFilesSecondTryTickets_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutFilesSecondTryTickets(h.ProjectId + 1000, new ProjectFilesSecondTryTicketsWriteRequest(false), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwnerTurningSecondTryTicketsOff_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(false), default));

        Assert.False(written.FilesSecondTryTickets);
        Assert.Equal(h.Nathan.Name, written.FilesSecondTryTicketsBy);
        Assert.Equal(Now, written.FilesSecondTryTicketsAt);
    }

    [Fact]
    public async Task AnOwnerTurningSecondTryTicketsBackOn_RestampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(false), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.FilesSecondTryTicketsBy = "someone earlier";
        row.FilesSecondTryTicketsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(true), default));

        Assert.True(written.FilesSecondTryTickets);
        Assert.Equal(h.Nathan.Name, written.FilesSecondTryTicketsBy);
        Assert.Equal(Now, written.FilesSecondTryTicketsAt);
    }

    [Fact]
    public async Task ResendingTheSecondTryTicketsSettingAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        // The default is on, so sending on is the held value and stamps nothing.
        var fresh = Value(await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(true), default));
        Assert.True(fresh.FilesSecondTryTickets);
        Assert.Null(fresh.FilesSecondTryTicketsBy);
        Assert.Null(fresh.FilesSecondTryTicketsAt);

        await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(false), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.FilesSecondTryTicketsBy = "someone earlier";
        row.FilesSecondTryTicketsAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(false), default));

        Assert.False(result.FilesSecondTryTickets);
        Assert.Equal("someone earlier", result.FilesSecondTryTicketsBy);
        Assert.Equal(Now.AddDays(-1), result.FilesSecondTryTicketsAt);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsFilesSecondTryTicketsFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.True(created.FilesSecondTryTickets);
        Assert.Null(created.FilesSecondTryTicketsBy);
        Assert.Null(created.FilesSecondTryTicketsAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.True(fresh.FilesSecondTryTickets);
        Assert.Null(fresh.FilesSecondTryTicketsBy);
        Assert.Null(fresh.FilesSecondTryTicketsAt);

        await h.Projects.PutFilesSecondTryTickets(created.Id, new ProjectFilesSecondTryTicketsWriteRequest(false), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.False(read.FilesSecondTryTickets);
        Assert.Equal(h.Nathan.Name, read.FilesSecondTryTicketsBy);
        Assert.Equal(Now, read.FilesSecondTryTicketsAt);
    }

    // ---- Decisions limit ----

    private static ProjectDecisionsLimitWriteRequest Limit(int? limit) => new(limit);

    [Fact]
    public async Task AKey_Is403OnPutDecisionsLimit()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutDecisionsLimit(h.ProjectId, Limit(3), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Null((await h.Db.Projects.FindAsync(h.ProjectId))!.DecisionsLimit);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutDecisionsLimitNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutDecisionsLimit(created.Id, Limit(3), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may change its decisions limit", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(row.DecisionsLimit);
        Assert.Null(row.DecisionsLimitBy);
        Assert.Null(row.DecisionsLimitAt);
    }

    [Fact]
    public async Task PutDecisionsLimit_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutDecisionsLimit(h.ProjectId + 1000, Limit(3), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ALimitBelowOne_Is400AndWritesNothing(int limit)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutDecisionsLimit(created.Id, Limit(limit), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(row.DecisionsLimit);
        Assert.Null(row.DecisionsLimitBy);
    }

    [Fact]
    public async Task AnOwnerSettingALimit_StampsWhoAndWhen()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        Assert.Null(created.DecisionsLimit);

        var written = Value(await h.Projects.PutDecisionsLimit(created.Id, Limit(6), default));

        Assert.Equal(6, written.DecisionsLimit);
        Assert.Equal(h.Nathan.Name, written.DecisionsLimitBy);
        Assert.Equal(Now, written.DecisionsLimitAt);
        Assert.Null(written.DecisionsOwed);
    }

    [Fact]
    public async Task AnOwnerClearingTheLimit_StampsWhoAndWhenToo()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutDecisionsLimit(created.Id, Limit(6), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.DecisionsLimitBy = "someone earlier";
        row.DecisionsLimitAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutDecisionsLimit(created.Id, Limit(null), default));

        Assert.Null(written.DecisionsLimit);
        Assert.Equal(h.Nathan.Name, written.DecisionsLimitBy);
        Assert.Equal(Now, written.DecisionsLimitAt);
    }

    [Fact]
    public async Task ResendingTheLimitAProjectAlreadyHolds_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        // No limit is the held value of a fresh project, so a clear stamps nothing.
        var fresh = Value(await h.Projects.PutDecisionsLimit(created.Id, Limit(null), default));
        Assert.Null(fresh.DecisionsLimitBy);
        Assert.Null(fresh.DecisionsLimitAt);

        await h.Projects.PutDecisionsLimit(created.Id, Limit(6), default);
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.DecisionsLimitBy = "someone earlier";
        row.DecisionsLimitAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutDecisionsLimit(created.Id, Limit(6), default));

        Assert.Equal(6, result.DecisionsLimit);
        Assert.Equal("someone earlier", result.DecisionsLimitBy);
        Assert.Equal(Now.AddDays(-1), result.DecisionsLimitAt);
    }

    [Fact]
    public async Task TheProjectList_CarriesTheLimitAndWhatIsOwed_AndNullForAProjectWithNone()
    {
        var h = await NewAsync();
        var limited = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var plain = Created(await h.Projects.CreateProject(new ProjectCreateRequest("PLN", "Plain"), default));
        await h.Projects.PutDecisionsLimit(limited.Id, Limit(2), default);

        var read = Value(await h.Projects.GetProjects(default));

        var withLimit = read.Single(p => p.Id == limited.Id);
        Assert.Equal(2, withLimit.DecisionsLimit);
        Assert.Equal(h.Nathan.Name, withLimit.DecisionsLimitBy);
        Assert.Equal(Now, withLimit.DecisionsLimitAt);
        Assert.Equal(0, withLimit.DecisionsOwed);
        var without = read.Single(p => p.Id == plain.Id);
        Assert.Null(without.DecisionsLimit);
        Assert.Null(without.DecisionsOwed);
    }

    // ---- Reflection ----

    [Fact]
    public async Task AnOwnerSettingACadenceWithAReflectionPlaybookRow_Succeeds()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);

        var written = Value(await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default));

        Assert.Equal(7, written.ReflectionCadenceDays);
        Assert.Null(written.ReflectionLastPeriodStart);
        Assert.Equal(Now, written.ReflectionNextDueAt);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutReflectionNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default);

        Assert.Contains("TST", Reason(result.Result));
        Assert.Null((await h.Db.Projects.FindAsync(created.Id))!.ReflectionCadenceDays);
    }

    [Fact]
    public async Task ACadenceWithNoReflectionPlaybookRow_IsRefusedNamingThePlaybooksPage()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default);

        var reason = Reason(result.Result);
        Assert.Contains("TST has no reflection playbook row", reason);
        Assert.Contains("Playbooks page", reason);
        Assert.Null((await h.Db.Projects.FindAsync(created.Id))!.ReflectionCadenceDays);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ANonPositiveCadence_IsRefused(int cadenceDays)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);

        var result = await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(cadenceDays), default);

        Assert.Contains("a positive number of days", Reason(result.Result));
        Assert.Null((await h.Db.Projects.FindAsync(created.Id))!.ReflectionCadenceDays);
    }

    [Fact]
    public async Task TurningItOff_NeverTouchesLastPeriodStart()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default);
        var project = (await h.Db.Projects.FindAsync(created.Id))!;
        project.ReflectionLastPeriodStart = Now;
        await h.Db.SaveChangesAsync();

        var written = Value(await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(null), default));

        Assert.Null(written.ReflectionCadenceDays);
        Assert.Equal(Now, (await h.Db.Projects.FindAsync(created.Id))!.ReflectionLastPeriodStart);
    }

    [Fact]
    public async Task PatchProject_LeavesReflectionFieldsAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default);

        var patched = Value(await h.Projects.PatchProject(created.Id, new ProjectPatchRequest("Renamed"), default));

        Assert.Equal(7, patched.ReflectionCadenceDays);
        Assert.Null(patched.ReflectionLastPeriodStart);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsReflectionNextDueAtThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);

        Assert.Equal(7, read.ReflectionCadenceDays);
        Assert.Equal(Now, read.ReflectionNextDueAt);
    }

    // ---- Feed ----

    private static async Task<(EfHatchStatus Todo, EfHatchStatus Review, EfHatchStatus Done, EfHatchStatus Later)> AddFeedColumnsAsync(Harness h)
    {
        var todo = new EfHatchStatus { Name = "feed todo", SortOrder = 120 };
        var review = new EfHatchStatus { Name = "feed review", SortOrder = 130 };
        var done = new EfHatchStatus { Name = "feed done", SortOrder = 140, IsTerminal = true };
        var later = new EfHatchStatus { Name = "feed later", SortOrder = 150, IsDeferred = true };
        h.Db.AddRange(todo, review, done, later);
        await h.Db.SaveChangesAsync();
        return (todo, review, done, later);
    }

    [Fact]
    public async Task AnOwnerTurningTheFeedOn_StoresAllFiveFieldsSortedAndDistinct()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, review, _, _) = await AddFeedColumnsAsync(h);

        var written = Value(await h.Projects.PutFeed(created.Id,
            new ProjectFeedWriteRequest(5, 3, [review.Id, todo.Id, review.Id], "file about speed", 2), default));

        Assert.Equal(5, written.FeedFloor);
        Assert.Equal(3, written.FeedBatchSize);
        Assert.Equal([todo.Id, review.Id], written.FeedColumnIds);
        Assert.Equal("file about speed", written.FeedBrief);
        Assert.Equal(2, written.FeedDailyLimit);
    }

    [Fact]
    public async Task AFreshProject_CarriesTheFeedDefaults()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Null(created.FeedFloor);
        Assert.Equal(ProjectFeed.DefaultBatchSize, created.FeedBatchSize);
        Assert.Empty(created.FeedColumnIds);
        Assert.Equal("", created.FeedBrief);
        Assert.Equal(ProjectFeed.DefaultDailyLimit, created.FeedDailyLimit);
        Assert.Equal(ProjectShaping.DefaultDailyLimit, created.ShapingDailyLimit);
        Assert.Equal(ProjectShaping.DefaultDailyLimit, Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id).ShapingDailyLimit);
    }

    [Fact]
    public async Task AKey_Is403OnPutFeed()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutFeed(h.ProjectId, new ProjectFeedWriteRequest(null), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task AKey_Is403OnPutShaping()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutShaping(h.ProjectId, new ProjectShapingWriteRequest(8), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutShapingNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutShaping(created.Id, new ProjectShapingWriteRequest(8), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Contains("TST", Reason(result.Result));
        Assert.Equal(ProjectShaping.DefaultDailyLimit, (await h.Db.Projects.FindAsync(created.Id))!.ShapingDailyLimit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(101)]
    public async Task AShapingLimitOutsideOneToAHundred_IsRefused_AndWritesNothing(int limit)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutShaping(created.Id, new ProjectShapingWriteRequest(limit), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(ProjectShaping.DefaultDailyLimit, (await h.Db.Projects.FindAsync(created.Id))!.ShapingDailyLimit);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(100)]
    public async Task AnOwner_SetsTheShapingLimit_AndTheSameValueAgainWritesNothing(int limit)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Equal(limit, Value(await h.Projects.PutShaping(created.Id, new ProjectShapingWriteRequest(limit), default)).ShapingDailyLimit);
        Assert.Equal(limit, (await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == created.Id)).ShapingDailyLimit);

        h.Db.ChangeTracker.Clear();
        Assert.IsType<ProjectDto>(Value(await h.Projects.PutShaping(created.Id, new ProjectShapingWriteRequest(limit), default)));
        Assert.Empty(h.Db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged));
    }

    [Fact]
    public async Task APutShapingOnNoProject_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Projects.PutShaping(999_999, new ProjectShapingWriteRequest(8), default)).Result);
    }

    [Fact]
    public async Task AFreshProject_ClimbsThreeAreasAtOnce()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Equal(3, created.AreasClimbingAtOnce);
    }

    [Fact]
    public async Task AKey_Is403OnPutClimbs()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutClimbs(h.ProjectId, new ProjectClimbsWriteRequest(8), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutClimbsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutClimbs(created.Id, new ProjectClimbsWriteRequest(8), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Contains("TST", Reason(result.Result));
        Assert.Equal(ProjectClimbs.DefaultAtOnce, (await h.Db.Projects.FindAsync(created.Id))!.AreasClimbingAtOnce);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(101)]
    public async Task AClimbCountOutsideOneToAHundred_IsRefused_AndWritesNothing(int atOnce)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutClimbs(created.Id, new ProjectClimbsWriteRequest(atOnce), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("400: areas climbing at once is 1 to 100", Reason(result.Result));
        Assert.Equal(ProjectClimbs.DefaultAtOnce, (await h.Db.Projects.FindAsync(created.Id))!.AreasClimbingAtOnce);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(100)]
    public async Task AnOwner_SetsTheClimbCount_AndTheSameValueAgainWritesNothing(int atOnce)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var set = Assert.IsType<ProjectDto>(Value(await h.Projects.PutClimbs(created.Id, new ProjectClimbsWriteRequest(atOnce), default)));
        Assert.Equal(atOnce, set.AreasClimbingAtOnce);
        Assert.Equal(atOnce, (await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == created.Id)).AreasClimbingAtOnce);

        h.Db.ChangeTracker.Clear();
        Assert.IsType<ProjectDto>(Value(await h.Projects.PutClimbs(created.Id, new ProjectClimbsWriteRequest(atOnce), default)));
        Assert.Empty(h.Db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged));
    }

    [Fact]
    public async Task APutClimbsOnNoProject_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Projects.PutClimbs(999_999, new ProjectClimbsWriteRequest(8), default)).Result);
    }

    // ---- The agent allowance: pitches a day an agent's yes may start ----

    [Fact]
    public async Task AFreshProject_LetsAnAgentStartNothing_AndNamesNoSetter()
    {
        var h = await NewAsync();

        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Equal(0, created.AgentAllowancePerDay);
        Assert.Null(created.AgentAllowanceSetBy);
        Assert.False(created.AgentAllowanceHoldsNothing);
    }

    [Fact]
    public async Task AKey_Is403OnPutAgentAllowance()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutAgentAllowance(h.ProjectId, new ProjectAgentAllowanceWriteRequest(8), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(0, (await h.Db.Projects.FindAsync(h.ProjectId))!.AgentAllowancePerDay);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutAgentAllowanceNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(8), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Contains("only an owner of TST may change how many pitches an agent's yes may start a day", Reason(result.Result));
        Assert.Equal(0, (await h.Db.Projects.FindAsync(created.Id))!.AgentAllowancePerDay);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task AnAgentAllowanceOutsideZeroToAHundred_IsRefused_AndWritesNothing(int perDay)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(perDay), default);

        Assert.Equal("400: an agent allowance is 0 to 100 pitches a day", Reason(result.Result));
        Assert.Equal(0, (await h.Db.Projects.FindAsync(created.Id))!.AgentAllowancePerDay);
        Assert.Empty(await AllowanceEventsAsync(h, created.Id));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(100)]
    public async Task AnOwner_SetsTheAgentAllowance_AndTheSameValueAgainWritesNothing(int perDay)
    {
        var h = await NewAsync();
        var owner = h.Actors.Me!;
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var set = Assert.IsType<ProjectDto>(Value(await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(perDay), default)));
        Assert.Equal(perDay, set.AgentAllowancePerDay);
        Assert.Equal(owner.Name, set.AgentAllowanceSetBy);
        Assert.False(set.AgentAllowanceHoldsNothing);
        Assert.Equal(owner.Id, (await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == created.Id)).AgentAllowanceSetBy);

        h.Db.ChangeTracker.Clear();
        Assert.IsType<ProjectDto>(Value(await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(perDay), default)));
        Assert.Empty(h.Db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged));
        Assert.Single(await AllowanceEventsAsync(h, created.Id));
    }

    [Fact]
    public async Task EachChangeOfTheAgentAllowance_LeavesAnEventWithTheNumberBeforeAndAfter_AndWhoSetIt()
    {
        var h = await NewAsync();
        var owner = h.Actors.Me!;
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(8), default);
        await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(0), default);

        var events = await AllowanceEventsAsync(h, created.Id);
        Assert.Equal(["""{"from":0,"to":8}""", """{"from":8,"to":0}"""], events.Select(e => e.Payload));
        Assert.All(events, e => Assert.Equal(owner.Name, e.Actor));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAllowanceWhoseSetterNoLongerOwns_HoldsNothing_UntilAnOwnerSetsItAgain(bool removed)
    {
        var h = await NewAsync();
        var first = h.Actors.Me!;
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(8), default);
        var second = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, second.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default);
        h.Actors.Me = second;

        if (removed) await h.Projects.DeleteMember(created.Id, first.Id, default);
        else await h.Projects.PutMember(created.Id, first.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(8, read.AgentAllowancePerDay);
        Assert.Null(read.AgentAllowanceSetBy);
        Assert.True(read.AgentAllowanceHoldsNothing);

        // The same number is how the other owner takes it up.
        var again = Assert.IsType<ProjectDto>(Value(await h.Projects.PutAgentAllowance(created.Id, new ProjectAgentAllowanceWriteRequest(8), default)));
        Assert.Equal(second.Name, again.AgentAllowanceSetBy);
        Assert.False(again.AgentAllowanceHoldsNothing);
        Assert.Equal("""{"from":8,"to":8}""", (await AllowanceEventsAsync(h, created.Id))[^1].Payload);
    }

    [Fact]
    public async Task APutAgentAllowanceOnNoProject_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Projects.PutAgentAllowance(999_999, new ProjectAgentAllowanceWriteRequest(8), default)).Result);
    }

    private static Task<List<EfHatchProjectEvent>> AllowanceEventsAsync(Harness h, int projectId) =>
        h.Db.ProjectEvents.AsNoTracking()
            .Where(e => e.ProjectId == projectId && e.Kind == EfHatchProjectEvent.AgentAllowanceChanged)
            .OrderBy(e => e.Id)
            .ToListAsync();

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutFeedNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id]), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Contains("TST", Reason(result.Result));
        Assert.Null((await h.Db.Projects.FindAsync(created.Id))!.FeedFloor);
    }

    [Fact]
    public async Task AFloorWithNoBrainstormPlaybookRow_IsRefusedNamingThePlaybooksPage()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var (todo, doing) = await AddPlaybookRowsAsync(h, created.Id, 0);
        h.Db.Add(new EfHatchPlaybook
        {
            FromStatusId = todo.Id, ToStatusId = doing.Id, Types = "reflection", Shape = EfHatchPlaybook.AnyShape,
            Prompt = "reflect", Model = "sonnet", Effort = "high", ProjectId = created.Id, CreatedAt = Now, UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var result = await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id]), default);

        var reason = Reason(result.Result);
        Assert.Contains("TST has no brainstorm playbook row", reason);
        Assert.Contains("Playbooks page", reason);
        var stored = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(stored.FeedFloor);
        Assert.Equal("[]", stored.FeedColumnIds);
    }

    public enum BadFeed { FloorZero, BatchSizeZero, DailyLimitZero, BriefTooLong, UnknownColumn, TerminalColumn, DeferredColumn, FloorWithNoColumns }

    [Theory]
    [InlineData(BadFeed.FloorZero)]
    [InlineData(BadFeed.BatchSizeZero)]
    [InlineData(BadFeed.DailyLimitZero)]
    [InlineData(BadFeed.BriefTooLong)]
    [InlineData(BadFeed.UnknownColumn)]
    [InlineData(BadFeed.TerminalColumn)]
    [InlineData(BadFeed.DeferredColumn)]
    [InlineData(BadFeed.FloorWithNoColumns)]
    public async Task ABadFeedBody_Is400AndWritesNothing(BadFeed bad)
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, done, later) = await AddFeedColumnsAsync(h);

        var request = bad switch
        {
            BadFeed.FloorZero => new ProjectFeedWriteRequest(0, ColumnIds: [todo.Id]),
            BadFeed.BatchSizeZero => new ProjectFeedWriteRequest(5, 0, [todo.Id]),
            BadFeed.DailyLimitZero => new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id], DailyLimit: 0),
            BadFeed.BriefTooLong => new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id], Brief: new string('x', ProjectFeed.BriefMaxChars + 1)),
            BadFeed.UnknownColumn => new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id, 999_999]),
            BadFeed.TerminalColumn => new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id, done.Id]),
            BadFeed.DeferredColumn => new ProjectFeedWriteRequest(5, ColumnIds: [later.Id]),
            _ => new ProjectFeedWriteRequest(5),
        };

        var result = await h.Projects.PutFeed(created.Id, request, default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var stored = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Null(stored.FeedFloor);
        Assert.Equal(ProjectFeed.DefaultBatchSize, stored.FeedBatchSize);
        Assert.Equal(ProjectFeed.DefaultDailyLimit, stored.FeedDailyLimit);
        Assert.Equal("", stored.FeedBrief);
        Assert.Equal("[]", stored.FeedColumnIds);
    }

    [Fact]
    public async Task TurningTheFeedOff_ClearsTheFloorAndKeepsTheRest()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, 3, [todo.Id], "a brief", 2), default);

        var written = Value(await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(null), default));

        Assert.Null(written.FeedFloor);
        Assert.Equal(3, written.FeedBatchSize);
        Assert.Equal([todo.Id], written.FeedColumnIds);
        Assert.Equal("a brief", written.FeedBrief);
        Assert.Equal(2, written.FeedDailyLimit);
    }

    private static async Task AddWaitingEpicsAsync(Harness h, int projectId, int statusId, int count)
    {
        var project = await h.Db.Projects.FirstAsync(p => p.Id == projectId);
        for (var i = 0; i < count; i++)
        {
            h.Db.Add(new EfHatchIssue
            {
                ProjectId = projectId, Number = project.NextIssueNumber++, Type = "epic", Title = $"epic {i}",
                StatusId = statusId, CreatedBy = "someone", CreatedAt = Now, UpdatedAt = Now, Rank = project.NextIssueNumber,
            });
        }

        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AKeyReadingTheFeeds_GetsTheVerdictsSentenceAndCount()
    {
        var h = await NewAsync(program: true);
        await AddPlaybookRowsAsync(h, h.ProjectId, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        var project = await h.Db.Projects.FirstAsync(p => p.Id == h.ProjectId);
        project.FeedFloor = 6;
        project.FeedColumnIds = RunnerStatusIdsColumn.Write([todo.Id]);
        await h.Db.SaveChangesAsync();
        await AddWaitingEpicsAsync(h, h.ProjectId, todo.Id, 4);

        var feed = Assert.Single(Value(await h.Projects.GetFeeds(default)));

        Assert.Equal(h.ProjectId, feed.ProjectId);
        Assert.Equal("AER", feed.ProjectKey);
        Assert.Equal(6, feed.Floor);
        Assert.Equal(4, feed.Count);
        Assert.Equal("due", feed.Kind);
        Assert.StartsWith("AER: 4 ideas waiting against a floor of 6.", feed.Sentence);
    }

    [Fact]
    public async Task APersonReadingTheFeeds_GetsTheSameAnswer()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        Value(await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(6, ColumnIds: [todo.Id]), default));
        await AddWaitingEpicsAsync(h, created.Id, todo.Id, 2);

        var feed = Value(await h.Projects.GetFeeds(default)).Single(f => f.ProjectId == created.Id);

        Assert.Equal(6, feed.Floor);
        Assert.Equal(2, feed.Count);
        Assert.Equal("due", feed.Kind);
        Assert.StartsWith("TST: 2 ideas waiting against a floor of 6.", feed.Sentence);
    }

    [Fact]
    public async Task AProjectWithTheFeedOff_AnswersNoFloorAndKindOff()
    {
        var h = await NewAsync();

        var feed = Assert.Single(Value(await h.Projects.GetFeeds(default)));

        Assert.Null(feed.Floor);
        Assert.Equal("off", feed.Kind);
        Assert.Equal(0, feed.Count);
        Assert.Null(feed.OpenKey);
        Assert.Null(feed.NextMayFileAt);
    }

    [Fact]
    public async Task TheFeeds_AnswerInKeyOrder()
    {
        var h = await NewAsync();
        Created(await h.Projects.CreateProject(new ProjectCreateRequest("ZED", "Zed"), default));
        Created(await h.Projects.CreateProject(new ProjectCreateRequest("BEE", "Bee"), default));

        var keys = Value(await h.Projects.GetFeeds(default)).Select(f => f.ProjectKey).ToList();

        Assert.Equal(["AER", "BEE", "ZED"], keys);
    }

    private static async Task AddOutsidePitchesAsync(Harness h, int projectId, int count)
    {
        for (var i = 0; i < count; i++)
        {
            h.Db.Pitches.Add(new EfHatchPitch
            {
                ProjectId = projectId,
                Title = "An idea",
                Body = "Why it is worth doing.",
                SourceKind = PitchSourceKinds.Outside,
                Source = "support-desk",
                FiledBy = "someone",
                State = PitchStates.Waiting,
                CreatedAt = Now.AddMinutes(i),
                UpdatedAt = Now,
            });
        }

        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AKeyReadingTheScreenings_GetsTheVerdictsSentenceAndCount()
    {
        var h = await NewAsync(program: true);
        await AddPlaybookRowsAsync(h, h.ProjectId, 1);
        await AddOutsidePitchesAsync(h, h.ProjectId, 4);

        var screening = Assert.Single(Value(await h.Projects.GetScreenings(default)));

        Assert.Equal(h.ProjectId, screening.ProjectId);
        Assert.Equal("AER", screening.ProjectKey);
        Assert.True(screening.On);
        Assert.Equal(4, screening.Unread);
        Assert.Equal("due", screening.Kind);
        Assert.Equal("AER: 4 pitches from outside unread. A screening for 4 is due.", screening.Sentence);
        Assert.Null(screening.OpenKey);
    }

    [Fact]
    public async Task AProjectWithNoRowForScreenings_SaysSo()
    {
        var h = await NewAsync();
        await AddOutsidePitchesAsync(h, h.ProjectId, 2);

        var screening = Assert.Single(Value(await h.Projects.GetScreenings(default)));

        Assert.Equal("noRow", screening.Kind);
        Assert.Equal("AER: 2 pitches from outside unread. No playbook row would run a screening.", screening.Sentence);
    }

    [Fact]
    public async Task AProjectNotScreening_AnswersOffAndNoneUnread()
    {
        var h = await NewAsync();
        await AddOutsidePitchesAsync(h, h.ProjectId, 2);
        (await h.Db.Projects.FirstAsync(p => p.Id == h.ProjectId)).ScreensPitches = false;
        await h.Db.SaveChangesAsync();

        var screening = Assert.Single(Value(await h.Projects.GetScreenings(default)));

        Assert.False(screening.On);
        Assert.Equal("off", screening.Kind);
        Assert.Equal(0, screening.Unread);
    }

    [Fact]
    public async Task TheScreenings_AnswerInKeyOrder()
    {
        var h = await NewAsync();
        Created(await h.Projects.CreateProject(new ProjectCreateRequest("ZED", "Zed"), default));
        Created(await h.Projects.CreateProject(new ProjectCreateRequest("BEE", "Bee"), default));

        var keys = Value(await h.Projects.GetScreenings(default)).Select(f => f.ProjectKey).ToList();

        Assert.Equal(["AER", "BEE", "ZED"], keys);
    }

    [Fact]
    public async Task TurningTheFeedOff_IsNeverRefusedWhateverElseTheBodyCarries()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, ColumnIds: [todo.Id]), default);

        var written = Value(await h.Projects.PutFeed(created.Id,
            new ProjectFeedWriteRequest(null, 0, [999_999], new string('x', ProjectFeed.BriefMaxChars + 1), 0), default));

        Assert.Null(written.FeedFloor);
        Assert.Equal(ProjectFeed.DefaultBatchSize, written.FeedBatchSize);
        Assert.Equal([todo.Id], written.FeedColumnIds);
    }

    [Fact]
    public async Task TheSameFeedBodyTwice_ChangesNothingTheSecondTime()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, review, _, _) = await AddFeedColumnsAsync(h);
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, 3, [todo.Id, review.Id], "a brief", 2), default);
        h.Db.ChangeTracker.Clear();
        var before = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == created.Id);

        // The same ids in another order are the same body.
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, 3, [review.Id, todo.Id], "a brief", 2), default);

        Assert.Empty(h.Db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged));
        h.Db.ChangeTracker.Clear();
        var after = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == created.Id);
        Assert.Equal(before.FeedFloor, after.FeedFloor);
        Assert.Equal(before.FeedBatchSize, after.FeedBatchSize);
        Assert.Equal(before.FeedColumnIds, after.FeedColumnIds);
        Assert.Equal(before.FeedBrief, after.FeedBrief);
        Assert.Equal(before.FeedDailyLimit, after.FeedDailyLimit);
    }

    [Fact]
    public async Task ANullFieldOtherThanTheFloor_LeavesTheStoredValueAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, 3, [todo.Id], "a brief", 2), default);

        var written = Value(await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(8), default));

        Assert.Equal(8, written.FeedFloor);
        Assert.Equal(3, written.FeedBatchSize);
        Assert.Equal([todo.Id], written.FeedColumnIds);
        Assert.Equal("a brief", written.FeedBrief);
        Assert.Equal(2, written.FeedDailyLimit);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsTheFeedFieldsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, 3, [todo.Id], "a brief", 2), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);

        Assert.Equal(5, read.FeedFloor);
        Assert.Equal(3, read.FeedBatchSize);
        Assert.Equal([todo.Id], read.FeedColumnIds);
        Assert.Equal("a brief", read.FeedBrief);
        Assert.Equal(2, read.FeedDailyLimit);
    }

    [Fact]
    public async Task PatchProject_LeavesFeedFieldsAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var (todo, _, _, _) = await AddFeedColumnsAsync(h);
        await h.Projects.PutFeed(created.Id, new ProjectFeedWriteRequest(5, 3, [todo.Id], "a brief", 2), default);

        var patched = Value(await h.Projects.PatchProject(created.Id, new ProjectPatchRequest("Renamed"), default));

        Assert.Equal(5, patched.FeedFloor);
        Assert.Equal(3, patched.FeedBatchSize);
        Assert.Equal([todo.Id], patched.FeedColumnIds);
        Assert.Equal("a brief", patched.FeedBrief);
        Assert.Equal(2, patched.FeedDailyLimit);
    }

    // ---- Reflect now ----

    [Fact]
    public async Task AnOwnersPress_FilesOneReflectionWithA30DayWindowByDefault()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var (todo, _) = await AddPlaybookRowsAsync(h, created.Id, 1);

        var filed = Value(await h.Projects.PostReflect(created.Id, default));

        Assert.Equal("reflection", filed.Type);
        Assert.Equal(todo.Id, filed.StatusId);
        Assert.Contains(Now.AddDays(-30).ToString("yyyy-MM-dd"), filed.Specification);
        Assert.Contains(Now.ToString("yyyy-MM-dd"), filed.Specification);
        Assert.Equal("", filed.Description);
        Assert.Null(filed.DescriptionWrittenBy);
        Assert.Null(filed.SpecificationWrittenBy);
        Assert.Null(filed.SpecificationWrittenByKind);
        IssueKey.TryParse(filed.Key, out var projectKey, out var number);
        var row = await h.Db.Issues.WithKey(projectKey, number).SingleAsync();
        Assert.Equal(row.Id, (await h.Db.Projects.FindAsync(created.Id))!.ReflectNowIssueId);
        Assert.Equal(PriorityLevels.InheritName, filed.PriorityOwn);
        Assert.Null(row.Priority);
        Assert.Null(row.PrioritySetBy);
    }

    [Fact]
    public async Task APressedReflection_IsFiledUnderATitleTheBoardMadeUp_SoItIsMarkedAStandIn()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);

        var filed = Value(await h.Projects.PostReflect(created.Id, default));

        Assert.True(filed.TitleStandIn);
        IssueKey.TryParse(filed.Key, out var projectKey, out var number);
        Assert.True((await h.Db.Issues.WithKey(projectKey, number).SingleAsync()).TitleStandIn);
    }

    [Fact]
    public async Task ACadenceOf7_FilesA7DayWindow()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        await h.Projects.PutReflection(created.Id, new ProjectReflectionWriteRequest(7), default);

        var filed = Value(await h.Projects.PostReflect(created.Id, default));

        Assert.Contains(Now.AddDays(-7).ToString("yyyy-MM-dd"), filed.Specification);
    }

    [Fact]
    public async Task ASecondPressWhileItStands_ReturnsTheSameIssueAndFilesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);

        var first = Value(await h.Projects.PostReflect(created.Id, default));
        var second = Value(await h.Projects.PostReflect(created.Id, default));

        Assert.Equal(first.Key, second.Key);
        Assert.Equal(1, await h.Db.Issues.CountAsync(i => i.ProjectId == created.Id && i.Type == "reflection"));
    }

    [Fact]
    public async Task OnceThatIssueIsTerminal_APressFilesASecondDifferentOne()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var first = Value(await h.Projects.PostReflect(created.Id, default));

        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        h.Db.Add(done);
        await h.Db.SaveChangesAsync();
        IssueKey.TryParse(first.Key, out var projectKey, out var number);
        var firstIssue = await h.Db.Issues.WithKey(projectKey, number).SingleAsync();
        firstIssue.StatusId = done.Id;
        await h.Db.SaveChangesAsync();

        var second = Value(await h.Projects.PostReflect(created.Id, default));

        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(2, await h.Db.Issues.CountAsync(i => i.ProjectId == created.Id && i.Type == "reflection"));
    }

    [Fact]
    public async Task NoCoveringPlaybookRow_Is400NamingThePlaybooksPageAndFilesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PostReflect(created.Id, default);

        var reason = Reason(result.Result);
        Assert.Contains("has no reflection playbook row", reason);
        Assert.Contains("Playbooks page", reason);
        Assert.Equal(0, await h.Db.Issues.CountAsync(i => i.ProjectId == created.Id));
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPostReflectNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await AddPlaybookRowsAsync(h, created.Id, 1);
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PostReflect(created.Id, default);

        Assert.Contains("TST", Reason(result.Result));
        Assert.Equal(0, await h.Db.Issues.CountAsync(i => i.ProjectId == created.Id));
    }

    [Fact]
    public async Task AKey_Is403OnPostReflect()
    {
        var h = await NewAsync(program: true);
        await AddPlaybookRowsAsync(h, h.ProjectId, 1);

        var result = await h.Projects.PostReflect(h.ProjectId, default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task AnUnknownProject_Is404OnPostReflect()
    {
        var h = await NewAsync();

        var result = await h.Projects.PostReflect(h.ProjectId + 999, default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnIssueTheJobFiled_DoesNotSatisfyAPress()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var (todo, _) = await AddPlaybookRowsAsync(h, created.Id, 1);
        var project = (await h.Db.Projects.FindAsync(created.Id))!;

        // Simulating the job: filed directly, never through ReflectNowIssueId.
        h.Db.Issues.Add(new EfHatchIssue
        {
            ProjectId = created.Id,
            Number = project.NextIssueNumber++,
            Type = "reflection",
            Title = "Reflection: job-filed",
            Description = "",
            StatusId = todo.Id,
            Rank = 1024,
            CreatedBy = ReflectionCadenceJob.Actor,
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var filed = Value(await h.Projects.PostReflect(created.Id, default));

        Assert.Equal(2, await h.Db.Issues.CountAsync(i => i.ProjectId == created.Id && i.Type == "reflection"));
        var afterPress = (await h.Db.Projects.FindAsync(created.Id))!;
        IssueKey.TryParse(filed.Key, out var projectKey, out var number);
        var filedIssue = await h.Db.Issues.WithKey(projectKey, number).SingleAsync();
        Assert.Equal(filedIssue.Id, afterPress.ReflectNowIssueId);
    }

    // ---- Runner tags ----

    [Fact]
    public async Task AnOwnerSettingRunnerTags_StoresCaseFoldedAndDeduplicatedInTheOrderSent()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var written = Value(await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["GPU", "gpu", "Windows"]), default));

        Assert.Equal(["gpu", "windows"], written.RunnerTags);
    }

    [Fact]
    public async Task ProjectDto_RoundTripsRunnerTagsThroughGetProjects()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["gpu", "windows"]), default);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);

        Assert.Equal(["gpu", "windows"], read.RunnerTags);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutRunnerTagsNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["gpu"]), default);

        Assert.Contains("TST", Reason(result.Result));
        Assert.Equal("[]", (await h.Db.Projects.FindAsync(created.Id))!.RunnerTags);
    }

    [Fact]
    public async Task AKey_Is403OnPutRunnerTags()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutRunnerTags(h.ProjectId, new ProjectRunnerTagsWriteRequest(["gpu"]), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Contains("operator's to set", Reason(result.Result));
        Assert.Equal("[]", (await h.Db.Projects.FindAsync(h.ProjectId))!.RunnerTags);
    }

    [Fact]
    public async Task ATagBreakingTheRule_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["needs gpu"]), default);

        Assert.Contains("no space or comma", Reason(result.Result));
        Assert.Equal("[]", (await h.Db.Projects.FindAsync(created.Id))!.RunnerTags);
    }

    [Fact]
    public async Task TooManyRunnerTags_IsRefused400AndWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var tags = Enumerable.Range(1, RunnerTags.MaxCount + 1).Select(i => $"tag{i}").ToArray();

        var result = await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(tags), default);

        Assert.Contains("at most 8", Reason(result.Result));
        Assert.Equal("[]", (await h.Db.Projects.FindAsync(created.Id))!.RunnerTags);
    }

    [Fact]
    public async Task ResendingTheSameRunnerTags_WritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["gpu", "windows"]), default);
        // The same tags, spaced the way RunnerTagColumn.Write never writes them: a rewrite
        // would replace this string, a no-op leaves it.
        const string Sentinel = "[\"gpu\", \"windows\"]";
        (await h.Db.Projects.FindAsync(created.Id))!.RunnerTags = Sentinel;
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["gpu", "windows"]), default));

        Assert.Equal(Sentinel, (await h.Db.Projects.FindAsync(created.Id))!.RunnerTags);
        Assert.Equal(["gpu", "windows"], result.RunnerTags);
    }

    [Fact]
    public async Task APutOfAnEmptyList_ClearsTheStoredTags()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["gpu"]), default);

        var written = Value(await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest([]), default));

        Assert.Empty(written.RunnerTags);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Empty(read.RunnerTags);
    }

    [Fact]
    public async Task PatchProject_LeavesRunnerTagsAlone()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        await h.Projects.PutRunnerTags(created.Id, new ProjectRunnerTagsWriteRequest(["gpu"]), default);

        var patched = Value(await h.Projects.PatchProject(created.Id, new ProjectPatchRequest("Renamed"), default));

        Assert.Equal(["gpu"], patched.RunnerTags);
    }

    private static async Task<(EfHatchStatus Todo, EfHatchStatus Doing)> AddPlaybookRowsAsync(Harness h, int projectId, int count)
    {
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        h.Db.AddRange(todo, doing);
        await h.Db.SaveChangesAsync();

        for (var i = 0; i < count; i++)
        {
            h.Db.Add(new EfHatchPlaybook
            {
                FromStatusId = todo.Id,
                ToStatusId = doing.Id,
                Types = "",
                Shape = EfHatchPlaybook.AnyShape,
                Prompt = "do it",
                Model = "sonnet",
                Effort = "high",
                ProjectId = projectId,
                CreatedAt = Now,
                UpdatedAt = Now,
            });
        }

        await h.Db.SaveChangesAsync();
        return (todo, doing);
    }

    // ---- Auto-heal ----

    [Fact]
    public async Task AProject_StartsWithAutoHealOffAtEmergencyAndExpressAndNoColumn()
    {
        var h = await NewAsync();

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);

        Assert.False(read.AutoHealBugEnabled);
        Assert.Equal(PriorityLevels.EmergencyName, read.AutoHealBugPriority);
        Assert.Equal(PreApprovalLevels.ExpressName, read.AutoHealBugPreApproval);
        Assert.Null(read.AutoHealBugStatusId);
    }

    [Fact]
    public async Task AnOwnerSettingEachAutoHealField_RoundTripsThroughGetProjects()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);

        var written = Value(await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugEnabled: true, AutoHealBugPriority: PriorityLevels.LowName,
                AutoHealBugPreApproval: PreApprovalLevels.PreApprovedName, AutoHealBugStatusId: todo.Id.ToString()), default));

        Assert.True(written.AutoHealBugEnabled);
        Assert.Equal(PriorityLevels.LowName, written.AutoHealBugPriority);
        Assert.Equal(PreApprovalLevels.PreApprovedName, written.AutoHealBugPreApproval);
        Assert.Equal(todo.Id, written.AutoHealBugStatusId);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);
        Assert.True(read.AutoHealBugEnabled);
        Assert.Equal(PriorityLevels.LowName, read.AutoHealBugPriority);
        Assert.Equal(PreApprovalLevels.PreApprovedName, read.AutoHealBugPreApproval);
        Assert.Equal(todo.Id, read.AutoHealBugStatusId);
    }

    [Fact]
    public async Task AnOwnerClearingAutoHealStatusId_ReturnsItToNull()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, AutoHealBugStatusId: todo.Id.ToString()), default);

        var written = Value(await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, AutoHealBugStatusId: ""), default));

        Assert.Null(written.AutoHealBugStatusId);
    }

    [Fact]
    public async Task ANonOwnerApprover_CannotSetAutoHeal()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutLanding(created.Id, new ProjectLandingWriteRequest(null, null, AutoHealBugEnabled: true), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.False((await h.Db.Projects.FindAsync(created.Id))!.AutoHealBugEnabled);
    }

    [Fact]
    public async Task AnUnknownAutoHealPriorityValue_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var result = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, AutoHealBugPriority: "carrier-pigeon"), default);

        Assert.Contains("priority", Reason(result.Result));
        var project = await h.Db.Projects.FindAsync(h.ProjectId);
        Assert.Equal(PriorityLevels.Emergency, project!.AutoHealBugPriority);
    }

    [Fact]
    public async Task AnUnknownAutoHealPreApprovalValue_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var result = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, AutoHealBugPreApproval: "carrier-pigeon"), default);

        Assert.Contains("pre-approval", Reason(result.Result));
        var project = await h.Db.Projects.FindAsync(h.ProjectId);
        Assert.Equal(PreApprovalLevels.Express, project!.AutoHealBugPreApproval);
    }

    [Fact]
    public async Task AnAutoHealStatusIdNamingNoColumn_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var result = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, AutoHealBugStatusId: "404"), default);

        Assert.Contains("no column", Reason(result.Result));
        var project = await h.Db.Projects.FindAsync(h.ProjectId);
        Assert.Null(project!.AutoHealBugStatusId);
    }

    [Fact]
    public async Task AnAutoHealStatusIdThatIsNotANumber_IsRefused()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var result = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, AutoHealBugStatusId: "carrier-pigeon"), default);

        Assert.Contains("no column", Reason(result.Result));
    }

    [Fact]
    public async Task OmittingAutoHealFields_LeavesThemWhereTheyWere()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugEnabled: true, AutoHealBugPriority: PriorityLevels.LowName,
                AutoHealBugPreApproval: PreApprovalLevels.PreApprovedName, AutoHealBugStatusId: todo.Id.ToString()), default);

        var written = Value(await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(Landings.Trunk, false), default));

        Assert.True(written.AutoHealBugEnabled);
        Assert.Equal(PriorityLevels.LowName, written.AutoHealBugPriority);
        Assert.Equal(PreApprovalLevels.PreApprovedName, written.AutoHealBugPreApproval);
        Assert.Equal(todo.Id, written.AutoHealBugStatusId);
    }

    [Fact]
    public async Task AProject_StartsWithTrunkBugsOnFableAtMax()
    {
        var h = await NewAsync();

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);

        Assert.Equal("fable", read.AutoHealBugModel);
        Assert.Equal("max", read.AutoHealBugEffort);
    }

    [Fact]
    public async Task AnOwner_RoundTripsTheTrunkBugModelAndEffort()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var written = Value(await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "opus", AutoHealBugEffort: "high"), default));

        Assert.Equal("opus", written.AutoHealBugModel);
        Assert.Equal("high", written.AutoHealBugEffort);
        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);
        Assert.Equal("opus", read.AutoHealBugModel);
        Assert.Equal("high", read.AutoHealBugEffort);
    }

    [Fact]
    public async Task AnUnknownTrunkBugModel_IsRefusedInThePlaybooksWords_AndWritesNothing()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var result = await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "carrier-pigeon", AutoHealBugEffort: "high"), default);

        Assert.Equal($"400: {PlaybookFile.InvalidModel("carrier-pigeon")}", Reason(result.Result));
        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal("fable", project.AutoHealBugModel);
        Assert.Equal("max", project.AutoHealBugEffort);
    }

    [Fact]
    public async Task AnUnknownTrunkBugEffort_IsRefusedInThePlaybooksWords_AndWritesNothing()
    {
        var h = await NewAsync();
        await BoardAsync(h);

        var result = await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "opus", AutoHealBugEffort: "frantic"), default);

        Assert.Equal($"400: {PlaybookFile.InvalidEffort("frantic")}", Reason(result.Result));
        var project = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal("fable", project.AutoHealBugModel);
        Assert.Equal("max", project.AutoHealBugEffort);
    }

    [Fact]
    public async Task AnEmptyTrunkBugModelOrEffort_PutsTheDefaultBack()
    {
        var h = await NewAsync();
        await BoardAsync(h);
        await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "opus", AutoHealBugEffort: "high"), default);

        var written = Value(await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "", AutoHealBugEffort: "  "), default));

        Assert.Equal("fable", written.AutoHealBugModel);
        Assert.Equal("max", written.AutoHealBugEffort);
    }

    [Fact]
    public async Task OmittingTheTrunkBugModelAndEffort_LeavesThemWhereTheyWere()
    {
        var h = await NewAsync();
        await BoardAsync(h);
        await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "opus", AutoHealBugEffort: "high"), default);

        var written = Value(await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(Landings.Trunk, false), default));

        Assert.Equal("opus", written.AutoHealBugModel);
        Assert.Equal("high", written.AutoHealBugEffort);
    }

    [Fact]
    public async Task WritingTheTrunkBugModelAndEffortThatAreAlreadySet_WritesNothing()
    {
        var h = await NewAsync();
        await BoardAsync(h);
        var before = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);

        var written = Value(await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugModel: "fable", AutoHealBugEffort: "max"), default));

        Assert.Equal("fable", written.AutoHealBugModel);
        Assert.Equal("max", written.AutoHealBugEffort);
        var after = await h.Db.Projects.AsNoTracking().SingleAsync(p => p.Id == h.ProjectId);
        Assert.Equal(before.AutoHealBugModel, after.AutoHealBugModel);
        Assert.Equal(before.AutoHealBugEffort, after.AutoHealBugEffort);
    }

    [Fact]
    public async Task PatchProject_LeavesAutoHealAlone()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        await h.Projects.PutLanding(h.ProjectId,
            new ProjectLandingWriteRequest(null, null, AutoHealBugEnabled: true, AutoHealBugStatusId: todo.Id.ToString()), default);

        var patched = Value(await h.Projects.PatchProject(h.ProjectId, new ProjectPatchRequest("Renamed"), default));

        Assert.True(patched.AutoHealBugEnabled);
        Assert.Equal(todo.Id, patched.AutoHealBugStatusId);
    }

    // ---- Project level ----

    private static async Task<ProjectDto> PutLevel(Harness h, int id, string level) =>
        Value(await h.Projects.PutPriority(id, new ProjectPriorityWriteRequest(level), default));

    [Fact]
    public async Task AFreshProject_StartsNormalWithNoByOrAt()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        Assert.Equal(ProjectPriorities.Normal, created.Priority);
        Assert.Null(created.PriorityBy);
        Assert.Null(created.PriorityAt);
        var fresh = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(ProjectPriorities.Normal, fresh.Priority);
        Assert.Null(fresh.PriorityBy);
        Assert.Null(fresh.PriorityAt);
    }

    [Fact]
    public async Task AnOwner_RoundTripsNormalToExpeditedToPausedToNormal()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        h.Time.SetUtcNow(Now.AddMinutes(1));
        var expedited = await PutLevel(h, created.Id, ProjectPriorities.Expedited);
        Assert.Equal(ProjectPriorities.Expedited, expedited.Priority);
        Assert.Equal(h.Nathan.Name, expedited.PriorityBy);
        Assert.Equal(Now.AddMinutes(1), expedited.PriorityAt);

        h.Time.SetUtcNow(Now.AddMinutes(2));
        var paused = await PutLevel(h, created.Id, ProjectPriorities.Paused);
        Assert.Equal(ProjectPriorities.Paused, paused.Priority);
        Assert.Equal(Now.AddMinutes(2), paused.PriorityAt);

        h.Time.SetUtcNow(Now.AddMinutes(3));
        var normal = await PutLevel(h, created.Id, ProjectPriorities.Normal);
        Assert.Equal(ProjectPriorities.Normal, normal.Priority);
        Assert.Equal(h.Nathan.Name, normal.PriorityBy);
        Assert.Equal(Now.AddMinutes(3), normal.PriorityAt);

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == created.Id);
        Assert.Equal(ProjectPriorities.Normal, read.Priority);
        Assert.Equal(Now.AddMinutes(3), read.PriorityAt);
    }

    private static async Task<List<(string Actor, DateTimeOffset At, string? From, string? To, DateTimeOffset? Since, long? AreaId, long? CapabilityId)>> LevelEventsAsync(Harness h, int projectId)
    {
        var rows = await h.Db.ProjectEvents.AsNoTracking()
            .Where(e => e.ProjectId == projectId && e.Kind == EfHatchProjectEvent.PriorityChanged)
            .OrderBy(e => e.Id).ToListAsync();

        return rows.Select(e =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(e.Payload!);
            var root = json.RootElement;
            var since = root.GetProperty("since");
            return (e.Actor, e.At, root.GetProperty("from").GetString(), root.GetProperty("to").GetString(),
                since.ValueKind == System.Text.Json.JsonValueKind.Null ? (DateTimeOffset?)null : since.GetDateTimeOffset(),
                e.AreaId, e.CapabilityId);
        }).ToList();
    }

    [Fact]
    public async Task EachChangeOfLevel_WritesOneEvent_WithWhatItReplacedAndWhenThatWasSet()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        h.Time.SetUtcNow(Now.AddMinutes(1));
        await PutLevel(h, created.Id, ProjectPriorities.Paused);
        h.Time.SetUtcNow(Now.AddMinutes(2));
        await PutLevel(h, created.Id, ProjectPriorities.Normal);

        var events = await LevelEventsAsync(h, created.Id);
        Assert.Equal(2, events.Count);
        // The first replaces a level never set: no since.
        Assert.Equal((h.Nathan.Name, Now.AddMinutes(1), "normal", "paused", (DateTimeOffset?)null, (long?)null, (long?)null), events[0]);
        // The second replaces the one set a minute before.
        Assert.Equal((h.Nathan.Name, Now.AddMinutes(2), "paused", "normal", (DateTimeOffset?)Now.AddMinutes(1), (long?)null, (long?)null), events[1]);
    }

    [Fact]
    public async Task TheSameLevel_OrARefusedCall_WritesNoEvent()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        await PutLevel(h, created.Id, ProjectPriorities.Normal);
        await h.Projects.PutPriority(created.Id, new ProjectPriorityWriteRequest("nonsense"), default);
        h.Actors.Me = h.Actors.AddPerson("Bob");
        await h.Projects.PutPriority(created.Id, new ProjectPriorityWriteRequest(ProjectPriorities.Paused), default);

        Assert.Empty(await LevelEventsAsync(h, created.Id));
    }

    [Fact]
    public async Task ALevelChange_ShowsInNeitherAnAreasHistoryNorACapabilitys()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        await PutLevel(h, created.Id, ProjectPriorities.Paused);

        var event_ = Assert.Single(await h.Db.ProjectEvents.AsNoTracking().Where(e => e.ProjectId == created.Id).ToListAsync());
        Assert.Null(event_.AreaId);
        Assert.Null(event_.CapabilityId);
    }

    [Fact]
    public async Task ANonOwnerApprover_Is403OnPutPriorityNamingTheProjectKey()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var approver = h.Actors.AddPerson("Alice");
        await h.Projects.PutMember(created.Id, approver.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Approver), default);
        h.Actors.Me = approver;

        var result = await h.Projects.PutPriority(created.Id, new ProjectPriorityWriteRequest(ProjectPriorities.Expedited), default);

        Assert.Contains("403", Reason(result.Result));
        Assert.Contains("only an owner of TST may set its level", Reason(result.Result));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Equal(ProjectPriorities.Normal, row.Priority);
        Assert.Null(row.PriorityBy);
        Assert.Null(row.PriorityAt);
    }

    [Fact]
    public async Task ASomeoneWithNoRoleOnTheProject_Is403OnPutPriority()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        h.Actors.Me = h.Actors.AddPerson("Bob");

        var result = await h.Projects.PutPriority(created.Id, new ProjectPriorityWriteRequest(ProjectPriorities.Paused), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(ProjectPriorities.Normal, (await h.Db.Projects.FindAsync(created.Id))!.Priority);
    }

    [Fact]
    public async Task AKey_Is403OnPutPriority()
    {
        var h = await NewAsync(program: true);

        var result = await h.Projects.PutPriority(h.ProjectId, new ProjectPriorityWriteRequest(ProjectPriorities.Expedited), default);

        Assert.Equal(403, ((ObjectResult)result.Result!).StatusCode);
        Assert.Equal(ProjectPriorities.Normal, (await h.Db.Projects.FindAsync(h.ProjectId))!.Priority);
    }

    [Fact]
    public async Task ANonsenseLevel_Is400NamingAllFourAndWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        var result = await h.Projects.PutPriority(created.Id, new ProjectPriorityWriteRequest("nonsense"), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var reason = Reason(result.Result);
        Assert.Contains("nonsense", reason);
        Assert.Equal(4, ProjectPriorities.All.Count);
        Assert.All(["paused", "low", "normal", "expedited"], level => Assert.Contains(level, reason));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        Assert.Equal(ProjectPriorities.Normal, row.Priority);
        Assert.Null(row.PriorityBy);
    }

    [Fact]
    public async Task PutPriority_OnAnUnknownProject_IsNotFound()
    {
        var h = await NewAsync();

        var result = await h.Projects.PutPriority(h.ProjectId + 1000, new ProjectPriorityWriteRequest(ProjectPriorities.Paused), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AnOwner_SetsLow_WithWhoAndWhen_AndSendingItAgainWritesNothing()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));

        h.Time.SetUtcNow(Now.AddMinutes(1));
        var low = await PutLevel(h, created.Id, ProjectPriorities.Low);
        Assert.Equal(ProjectPriorities.Low, low.Priority);
        Assert.Equal(h.Nathan.Name, low.PriorityBy);
        Assert.Equal(Now.AddMinutes(1), low.PriorityAt);

        h.Time.SetUtcNow(Now.AddMinutes(2));
        var again = await PutLevel(h, created.Id, ProjectPriorities.Low);
        Assert.Equal(ProjectPriorities.Low, again.Priority);
        Assert.Equal(Now.AddMinutes(1), again.PriorityAt);
    }

    [Fact]
    public async Task ResendingTheLevelAlreadyHeld_KeepsByAndAt()
    {
        var h = await NewAsync();
        var created = Created(await h.Projects.CreateProject(new ProjectCreateRequest("TST", "Test"), default));
        var row = (await h.Db.Projects.FindAsync(created.Id))!;
        row.Priority = ProjectPriorities.Expedited;
        row.PriorityBy = "someone earlier";
        row.PriorityAt = Now.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = await PutLevel(h, created.Id, ProjectPriorities.Expedited);

        Assert.Equal(ProjectPriorities.Expedited, result.Priority);
        Assert.Equal("someone earlier", result.PriorityBy);
        Assert.Equal(Now.AddDays(-1), result.PriorityAt);
    }

    // ---- The project's one-PR default, and stories that have started ----
    //
    // A story with no setting of its own reads the project's default, so
    // changing it would move the story under tasks already begun on one branch.
    // The change fixes those stories at the value they were reading first.

    private static async Task<(EfHatchStatus Todo, EfHatchStatus Doing)> BoardAsync(Harness h)
    {
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20, IsImplementation = true };
        h.Db.AddRange(todo, doing, new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true });

        // The caller owns the project - only an owner writes its default.
        h.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = h.ProjectId, PersonId = h.Nathan.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        return (todo, doing);
    }

    private static async Task<EfHatchIssue> IssueAsync(
        Harness h, string type, int statusId, long? parentId = null, bool? onePr = null, int? projectId = null)
    {
        var project = projectId ?? h.ProjectId;
        var issue = new EfHatchIssue
        {
            ProjectId = project,
            Number = await h.Db.Issues.CountAsync(i => i.ProjectId == project) + 1,
            Type = type, Title = type, Description = "", StatusId = statusId, Rank = 1024, ParentId = parentId,
            OnePullRequest = onePr, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.Issues.Add(issue);
        await h.Db.SaveChangesAsync();
        return issue;
    }

    private static async Task SetDefaultAsync(Harness h, bool on) =>
        Value(await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, on), default));

    // ---- Across a project line ----
    //
    // A task in another project cannot share its story's branch, so neither the
    // default nor the policy may be turned toward "on" over one.

    private static async Task<int> OtherProjectAsync(Harness h)
    {
        var project = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        h.Db.Projects.Add(project);
        await h.Db.SaveChangesAsync();
        return project.Id;
    }

    private static string Said(IActionResult? result) =>
        Assert.IsAssignableFrom<ObjectResult>(result).Value!.ToString()!;

    [Fact]
    public async Task TurningTheDefaultOn_IsRefusedWithACount_WhileAStoryHasATaskInAnotherProject()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        var story = await IssueAsync(h, "story", todo.Id);
        var hidden = await IssueAsync(h, "task", todo.Id, story.Id, projectId: ops);
        await IssueAsync(h, "task", todo.Id, story.Id);

        var refused = await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, true), default);

        Assert.IsType<ConflictObjectResult>(refused.Result);
        var said = Said(refused.Result);
        Assert.Contains("1 task in another project", said);
        Assert.DoesNotContain($"OPS-{hidden.Number}", said);
        h.Db.ChangeTracker.Clear();
        Assert.False((await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).OnePullRequest);
    }

    [Fact]
    public async Task TurningTheDefaultOn_IsRefusedBeforeAnyStoryIsWritten()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        var started = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", doing.Id, started.Id);
        var crossing = await IssueAsync(h, "story", todo.Id);
        await IssueAsync(h, "task", todo.Id, crossing.Id, projectId: ops);

        Assert.IsType<ConflictObjectResult>(
            (await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(null, null, true), default)).Result);

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == started.Id);
        Assert.Null(row.OnePullRequest);
        Assert.Empty(row.Events);
    }

    [Fact]
    public async Task TurningTheDefaultOn_IsAllowed_WhenNoTaskIsInAnotherProject_OrItIsBeingTurnedOff()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        var story = await IssueAsync(h, "story", todo.Id);
        await IssueAsync(h, "task", todo.Id, story.Id);
        var elsewhere = await IssueAsync(h, "story", todo.Id, projectId: ops);
        await IssueAsync(h, "task", todo.Id, elsewhere.Id);

        await SetDefaultAsync(h, true);
        Assert.True((await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).OnePullRequest);

        await IssueAsync(h, "task", todo.Id, story.Id, projectId: ops);
        await SetDefaultAsync(h, false);
        Assert.False((await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).OnePullRequest);
    }

    [Fact]
    public async Task TurningTheDefaultOn_IsNotHeldBack_ByAStartedStoryThatKeepsTheOldValue()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        var story = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", doing.Id, story.Id);
        await IssueAsync(h, "task", todo.Id, story.Id, projectId: ops);

        await SetDefaultAsync(h, true);

        h.Db.ChangeTracker.Clear();
        Assert.True((await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).OnePullRequest);
        Assert.False((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
    }

    [Fact]
    public async Task Enforcing_IsRefusedWithACount_WhenAnOverrideHandedBackWouldReadOnOverATaskInAnotherProject()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        await SetDefaultAsync(h, true);
        var story = await IssueAsync(h, "story", todo.Id, onePr: false);
        await IssueAsync(h, "task", todo.Id, story.Id, projectId: ops);

        var refused = await h.Projects.PutOnePrPolicy(h.ProjectId, new ProjectOnePrPolicyWriteRequest(OnePullRequestPolicies.Enforced), default);

        Assert.IsType<ConflictObjectResult>(refused.Result);
        Assert.Contains("1 task in another project", Said(refused.Result));
        h.Db.ChangeTracker.Clear();
        Assert.Equal(OnePullRequestPolicies.Optional, (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).OnePullRequestPolicy);
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.False(row.OnePullRequest);
        Assert.Empty(row.Events);
    }

    [Fact]
    public async Task Enforcing_IsAllowed_WhenTheDefaultIsOff()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        var story = await IssueAsync(h, "story", todo.Id, onePr: false);
        await IssueAsync(h, "task", todo.Id, story.Id, projectId: ops);

        var enforced = await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        Assert.Equal(OnePullRequestPolicies.Enforced, enforced.OnePullRequestPolicy);
    }

    [Fact]
    public async Task Enforcing_IsAllowed_WhenNoTaskIsInAnotherProject()
    {
        var h = await NewAsync();
        var (todo, _) = await BoardAsync(h);
        await SetDefaultAsync(h, true);
        var story = await IssueAsync(h, "story", todo.Id, onePr: false);
        await IssueAsync(h, "task", todo.Id, story.Id);

        var enforced = await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        Assert.Equal(OnePullRequestPolicies.Enforced, enforced.OnePullRequestPolicy);
    }

    [Fact]
    public async Task Enforcing_IsNotHeldBack_ByAStartedOverrideThatKeepsItsOwnValue()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var ops = await OtherProjectAsync(h);
        await SetDefaultAsync(h, true);
        var started = await IssueAsync(h, "story", doing.Id, onePr: false);
        await IssueAsync(h, "task", doing.Id, started.Id);
        await IssueAsync(h, "task", doing.Id, started.Id, projectId: ops);

        await PutPolicy(h, h.ProjectId, OnePullRequestPolicies.Enforced);

        h.Db.ChangeTracker.Clear();
        Assert.False((await h.Db.Issues.SingleAsync(i => i.Id == started.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingTheDefault_FixesAStartedStoryAtTheValueItWasReading()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        await SetDefaultAsync(h, true);
        var story = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", doing.Id, story.Id);

        await SetDefaultAsync(h, false);

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.True(row.OnePullRequest);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.OnePrChanged, e.Kind);
        Assert.Equal("Nathan", e.Actor);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("inherit", payload.GetProperty("from").GetString());
        Assert.Equal("on", payload.GetProperty("to").GetString());
        Assert.False((await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingTheDefault_FixesTheOtherWayToo()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", doing.Id, story.Id);

        await SetDefaultAsync(h, true);

        h.Db.ChangeTracker.Clear();
        Assert.False((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingTheDefault_LeavesAStoryWithNothingStartedToFollowIt()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", todo.Id, story.Id);
        var childless = await IssueAsync(h, "story", todo.Id);

        await SetDefaultAsync(h, true);

        h.Db.ChangeTracker.Clear();
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == childless.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingTheDefault_LeavesAStoryWithASettingOfItsOwn_AsItWas()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", doing.Id, onePr: false);
        await IssueAsync(h, "task", doing.Id, story.Id);

        await SetDefaultAsync(h, true);

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == story.Id);
        Assert.False(row.OnePullRequest);
        Assert.Empty(row.Events);
    }

    [Fact]
    public async Task ChangingTheDefault_FixesAStartedBugAtTheValueItWasReading_AsItDoesAStory()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        await SetDefaultAsync(h, true);
        var bug = await IssueAsync(h, "bug", doing.Id);
        await IssueAsync(h, "task", doing.Id, bug.Id);
        var notStarted = await IssueAsync(h, "bug", todo.Id);
        await IssueAsync(h, "task", todo.Id, notStarted.Id);

        await SetDefaultAsync(h, false);

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.Issues.Include(i => i.Events).SingleAsync(i => i.Id == bug.Id);
        Assert.True(row.OnePullRequest);
        var e = Assert.Single(row.Events);
        Assert.Equal(EfHatchIssueEvent.OnePrChanged, e.Kind);
        var payload = System.Text.Json.JsonDocument.Parse(e.Payload!).RootElement;
        Assert.Equal("inherit", payload.GetProperty("from").GetString());
        Assert.Equal("on", payload.GetProperty("to").GetString());
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == notStarted.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingTheDefault_ReachesATaskStartedBelowABug()
    {
        var h = await NewAsync();
        var (todo, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", todo.Id);
        var bug = await IssueAsync(h, "bug", todo.Id, story.Id);
        await IssueAsync(h, "task", doing.Id, bug.Id);

        await SetDefaultAsync(h, true);

        h.Db.ChangeTracker.Clear();
        Assert.False((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
        Assert.False((await h.Db.Issues.SingleAsync(i => i.Id == bug.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingTheDefault_LeavesAnotherProjectsStoriesAlone()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        var story = await IssueAsync(h, "story", doing.Id, projectId: other.Id);
        await IssueAsync(h, "task", doing.Id, story.Id, projectId: other.Id);

        await SetDefaultAsync(h, true);

        h.Db.ChangeTracker.Clear();
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ResendingTheDefaultItAlreadyHolds_FixesNothing()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", doing.Id, story.Id);

        await SetDefaultAsync(h, false);

        h.Db.ChangeTracker.Clear();
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
    }

    [Fact]
    public async Task ChangingLanding_NotTheDefault_FixesNothing()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var story = await IssueAsync(h, "story", doing.Id);
        await IssueAsync(h, "task", doing.Id, story.Id);

        Value(await h.Projects.PutLanding(h.ProjectId, new ProjectLandingWriteRequest(Landings.Trunk, null), default));

        h.Db.ChangeTracker.Clear();
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == story.Id)).OnePullRequest);
    }

    // ---- The merge train's last driver act (HA-2948) ----

    [Fact]
    public async Task GetProjects_AProjectNobodyHasActedOn_CarriesNoTrainDriver()
    {
        var h = await NewAsync();

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId);

        Assert.Null(read.TrainDriver);
    }

    [Fact]
    public async Task GetProjects_CarriesTheProjectsLastAct_NamedByItsIssueKey()
    {
        var h = await NewAsync();
        var (_, doing) = await BoardAsync(h);
        var issue = await IssueAsync(h, "task", doing.Id);

        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.TrainActBy = "hatch-loop";
        project.TrainActKind = TrainActKinds.Merged;
        project.TrainActIssueId = issue.Id;
        project.TrainActAt = Now;
        project.TrainActElected = true;
        project.TrainOffElectionSince = null;
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();

        var read = Value(await h.Projects.GetProjects(default)).Single(p => p.Id == h.ProjectId).TrainDriver;

        Assert.NotNull(read);
        Assert.Equal("hatch-loop", read.Runner);
        Assert.Equal(TrainActKinds.Merged, read.Act);
        Assert.Equal(IssueKey.Format("AER", issue.Number), read.IssueKey);
        Assert.Equal(Now, read.At);
        Assert.True(read.Elected);
        Assert.Null(read.OffElectionSince);
    }

    [Fact]
    public async Task GetProjects_AScopedCaller_IsNotToldAHiddenProjectsTrainAct()
    {
        var h = await NewAsync();
        var hidden = await NewBoundProjectAsync(h, "HID");
        var hiddenRow = await h.Db.Projects.SingleAsync(p => p.Id == hidden.Id);
        hiddenRow.TrainActBy = "hatch-loop";
        hiddenRow.TrainActKind = TrainActKinds.Merged;
        hiddenRow.TrainActAt = Now;
        hiddenRow.TrainActElected = true;
        await h.Db.SaveChangesAsync();

        var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var scopedController = new ProjectsController(
            scoped, h.Time, new StubCaller { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } },
            h.Actors, new ProjectAccess(scoped, h.Actors), NullLogger<ProjectsController>.Instance, new RankService(scoped), TestClaims.With());

        var read = Value(await scopedController.GetProjects(default));

        Assert.DoesNotContain(read, p => p.Id == hidden.Id);
    }

    // ---- Harness ----

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01];

    private static readonly DateTimeOffset Now = new(2026, 9, 27, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required ProjectsController Projects { get; init; }
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required Actor Nathan { get; init; }
    }

    private static async Task<Harness> NewAsync(bool program = false)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);

        var actors = new StubActorDirectory();
        var nathan = actors.AddPerson("Nathan");

        var caller = program
            ? new StubCaller
            {
                Key = new EfApiKey
                {
                    Name = "hatch",
                    Hash = [1],
                    Prefix = "hatch_ak_x",
                    CreatedAt = Now,
                },
            }
            : new StubCaller { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };

        if (!program)
        {
            actors.Principal = nathan;
            actors.Me = nathan;
        }

        var ranks = new RankService(db);

        return new Harness
        {
            Projects = new ProjectsController(db, time, caller, actors, new ProjectAccess(db, actors), NullLogger<ProjectsController>.Instance, ranks, TestClaims.With())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            },
            Db = db,
            Options = options,
            Time = time,
            ProjectId = project.Id,
            Actors = actors,
            Nathan = nathan,
        };
    }

    private static Task<ActionResult<ProjectDto>> PutLogo(
        ProjectsController controller, int id, byte[] bytes, string declaredContentType = "application/octet-stream")
    {
        controller.ControllerContext.HttpContext.Request.Body = new MemoryStream(bytes);
        controller.ControllerContext.HttpContext.Request.ContentType = declaredContentType;
        return controller.PutLogo(id, CancellationToken.None);
    }

    /// <summary>Whoever is holding the phone: a person, or the key an agent carries.</summary>
    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; init; }

        public EfApiKey? Key { get; init; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(Key is not null);

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    /// <summary>The plain-text reason on a refusal - what the UI puts on screen.</summary>
    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => $"{o.StatusCode}: {o.Value}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
