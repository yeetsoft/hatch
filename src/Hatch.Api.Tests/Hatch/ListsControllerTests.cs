using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Making a list and the four routes that follow it. Every case runs the way a
/// request does: the scope the filter would resolve, then the lists
/// <see cref="ListMemberships"/> lets the caller through to, then the action.
/// </summary>
public class ListsControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    // ---- Making a list ----

    [Fact]
    public async Task APostedList_IsAProjectOfKindList_AndTheCallerIsItsOwner()
    {
        var w = new World();
        var me = w.Open(w.Mary);

        var result = await me.Lists.CreateList(new ListCreateRequest("todo", "  My todos "), default);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<ListDto>(created.Value);
        Assert.Equal("TODO", dto.Key);
        Assert.Equal("My todos", dto.Name);
        Assert.Equal(Now, dto.CreatedAt);
        Assert.Equal(ProjectMemberRole.Owner, dto.MyRole);
        var member = Assert.Single(dto.Members);
        Assert.Equal((w.Mary.Id, "Mary", ProjectMemberRole.Owner), (member.PersonId, member.Name, member.Role));

        await using var db = new HatchContext(w.Options);
        var stored = await db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Key == "TODO");
        Assert.Equal(ProjectKinds.List, stored.Kind);
        var row = await db.ProjectMembers.IgnoreQueryFilters().SingleAsync(m => m.ProjectId == stored.Id);
        Assert.Equal((w.Mary.Id, ProjectMemberRole.Owner), (row.PersonId, row.Role));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("1ab")]
    [InlineData("TOOLONGKEY")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ABadKey_IsRefusedWithAProjectsSentence_SayingList(string? key)
    {
        var w = new World();

        var result = await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest(key, "Name"), default);

        Assert.Equal(
            $"a list key is two to six letters or digits starting with a letter - not \"{key}\"",
            Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(await w.AllProjectsAsync());
    }

    [Theory]
    [InlineData(null, "a list needs a name")]
    [InlineData("   ", "a list needs a name")]
    public async Task ABlankName_IsRefused(string? name, string sentence)
    {
        var w = new World();

        var result = await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", name), default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task ATooLongName_IsRefused()
    {
        var w = new World();
        var name = new string('n', EfHatchProject.MaxNameLength + 1);

        var result = await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", name), default);

        Assert.Equal(
            $"a list name is at most {EfHatchProject.MaxNameLength} characters",
            Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task AKeyAListHolds_IsTaken_EvenOneThePersonCannotSee()
    {
        var w = new World();
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("TODO", "Joe's"), default);

        var result = await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("todo", "Mary's"), default);

        Assert.Equal("TODO is already taken", Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Single(await w.AllProjectsAsync());
    }

    [Fact]
    public async Task AKeyABoardHolds_IsTaken_EvenForACallerScopedToNothing()
    {
        var w = new World();
        await w.AddBoardAsync("AER");

        var result = await w.Open(w.Mary, VisibleProjects.Nothing).Lists.CreateList(new ListCreateRequest("AER", "Clash"), default);

        Assert.Equal("AER is already taken", Assert.IsType<ConflictObjectResult>(result.Result).Value);
        Assert.Single(await w.AllProjectsAsync());
    }

    [Fact]
    public async Task AKey_IsRefused_AndSoIsAProgramWithNoKey()
    {
        var w = new World();

        var withKey = await w.OpenKey().Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        var keyless = await w.OpenProgram().Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(withKey.Result).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(keyless.Result).StatusCode);
        Assert.Empty(await w.AllProjectsAsync());
    }

    [Fact]
    public async Task WithTheWallOff_TheLocalPersonMakesAList_AndOwnsIt()
    {
        var w = new World();
        var local = w.Open(w.LocalPerson);

        var created = await local.Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        Assert.IsType<CreatedAtActionResult>(created.Result);
        await local.LetThroughAsync();
        var dto = Assert.IsType<ListDto>(Assert.IsType<CreatedAtActionResult>(created.Result).Value);
        Assert.Equal(LocalCaller.PersonId, Assert.Single(dto.Members).PersonId);
        Assert.Equal("TODO", Assert.Single(Value(await local.Lists.GetLists(default))).Key);
    }

    // ---- Reading ----

    [Fact]
    public async Task GetLists_AnswersTheListsTheCallerIsAMemberOf_WithMembersAndTheirOwnRole()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("ZED", "Zed"), default);
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("ABE", "Abe"), default);
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("JOE", "Joe's"), default);

        var mine = Value(await (await w.OpenThroughAsync(w.Mary)).Lists.GetLists(default));

        Assert.Equal(["ABE", "ZED"], mine.Select(l => l.Key));
        Assert.All(mine, l =>
        {
            Assert.Equal(ProjectMemberRole.Owner, l.MyRole);
            Assert.Equal("Mary", Assert.Single(l.Members).Name);
            Assert.Equal(Now, l.CreatedAt);
        });
    }

    [Fact]
    public async Task GetList_AnswersTheListByKey_AnyCase()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        var dto = Value(await (await w.OpenThroughAsync(w.Mary)).Lists.GetList("todo", default));

        Assert.Equal(("TODO", "Mine"), (dto.Key, dto.Name));
    }

    [Fact]
    public async Task ToAPersonWhoIsNotAMember_AListDoesNotExist()
    {
        var w = new World();
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("TODO", "Joe's"), default);
        var mary = await w.OpenThroughAsync(w.Mary);

        Assert.Empty(Value(await mary.Lists.GetLists(default)));
        Assert.IsType<NotFoundResult>((await mary.Lists.GetList("TODO", default)).Result);
        Assert.IsType<NotFoundResult>((await mary.Lists.GetList("NOPE", default)).Result);
        Assert.IsType<NotFoundResult>((await mary.Lists.PatchList("TODO", new ListPatchRequest("x"), default)).Result);
        Assert.IsType<NotFoundResult>(await mary.Lists.DeleteList("TODO", default));
        Assert.Equal(1, await w.CountProjectsAsync());
    }

    [Fact]
    public async Task ToAKey_EvenTheOwnersKey_AListDoesNotExist()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        var key = await w.OpenKeyThroughAsync();

        Assert.Empty(Value(await key.Lists.GetLists(default)));
        Assert.IsType<NotFoundResult>((await key.Lists.GetList("TODO", default)).Result);
        Assert.IsType<NotFoundResult>((await key.Lists.PatchList("TODO", new ListPatchRequest("x"), default)).Result);
        Assert.IsType<NotFoundResult>(await key.Lists.DeleteList("TODO", default));
    }

    [Fact]
    public async Task AnAdminWhoIsNotAMember_ReadsNoMoreThanAnyoneElse()
    {
        var w = new World();
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("TODO", "Joe's"), default);
        var admin = await w.OpenThroughAsync(w.Admin, VisibleProjects.Everything);

        Assert.Empty(Value(await admin.Lists.GetLists(default)));
        Assert.IsType<NotFoundResult>((await admin.Lists.GetList("TODO", default)).Result);
    }

    // ---- Scope does not reach a list ----

    [Fact]
    public async Task APersonScopedToNothing_StillSeesTheirOwnList()
    {
        var w = new World();
        await w.AddBoardAsync("AER");
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        var mary = await w.OpenThroughAsync(w.Mary, VisibleProjects.Nothing);

        Assert.Equal(["TODO"], Value(await mary.Lists.GetLists(default)).Select(l => l.Key));
        Assert.Equal(["TODO"], await mary.Db.Projects.Select(p => p.Key).ToListAsync());
    }

    [Fact]
    public async Task APersonScopedToEverything_SeesNobodyElsesList()
    {
        var w = new World();
        await w.AddBoardAsync("AER");
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("TODO", "Joe's"), default);

        var mary = await w.OpenThroughAsync(w.Mary, VisibleProjects.Everything);

        Assert.Empty(Value(await mary.Lists.GetLists(default)));
        Assert.Equal(["AER"], await mary.Db.Projects.Select(p => p.Key).ToListAsync());
    }

    [Fact]
    public async Task TheProjectsRoute_NamesNoList_ToItsOwner()
    {
        var w = new World();
        await w.AddBoardAsync("AER");
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        // /api/projects does not take lists, so the filter leaves AllowedLists empty.
        var session = w.Open(w.Mary, VisibleProjects.Everything);
        var projects = new ProjectsController(
            session.Db, new FakeTimeProvider(Now), session.Caller, session.Actors, new ProjectAccess(session.Db, session.Actors),
            NullLogger<ProjectsController>.Instance, new RankService(session.Db), TestClaims.With())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = Value(await projects.GetProjects(default));

        Assert.Equal(["AER"], result.Select(p => p.Key));
        Assert.IsType<NotFoundResult>(await projects.DeleteProject(await w.ListIdAsync("TODO"), default));
    }

    // ---- Changing a list ----

    [Fact]
    public async Task APatch_RenamesAList()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        var dto = Value(await (await w.OpenThroughAsync(w.Mary)).Lists.PatchList("TODO", new ListPatchRequest(" Ours "), default));

        Assert.Equal(("TODO", "Ours"), (dto.Key, dto.Name));
    }

    [Fact]
    public async Task APatch_RekeysAList_AndALeavesTheNameAlone()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        var dto = Value(await (await w.OpenThroughAsync(w.Mary)).Lists.PatchList("TODO", new ListPatchRequest(Key: "later"), default));

        Assert.Equal(("LATER", "Mine"), (dto.Key, dto.Name));
        Assert.Equal(["LATER"], (await w.AllProjectsAsync()).Select(p => p.Key));
    }

    [Fact]
    public async Task ARekeyOntoAKeyAnyProjectHolds_IsAConflict()
    {
        var w = new World();
        await w.AddBoardAsync("AER");
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("JOE", "Joe's"), default);
        var mary = await w.OpenThroughAsync(w.Mary);

        var board = await mary.Lists.PatchList("TODO", new ListPatchRequest(Key: "AER"), default);
        var list = await mary.Lists.PatchList("TODO", new ListPatchRequest(Key: "JOE"), default);

        Assert.Equal("AER is already taken", Assert.IsType<ConflictObjectResult>(board.Result).Value);
        Assert.Equal("JOE is already taken", Assert.IsType<ConflictObjectResult>(list.Result).Value);
    }

    [Fact]
    public async Task APatch_RefusesWhatACreateRefuses()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        var mary = await w.OpenThroughAsync(w.Mary);

        Assert.Equal("a list needs a name", Assert.IsType<BadRequestObjectResult>((await mary.Lists.PatchList("TODO", new ListPatchRequest("  "), default)).Result).Value);
        Assert.Equal(
            "a list key is two to six letters or digits starting with a letter - not \"1\"",
            Assert.IsType<BadRequestObjectResult>((await mary.Lists.PatchList("TODO", new ListPatchRequest(Key: "1"), default)).Result).Value);
        Assert.Equal(
            $"a list name is at most {EfHatchProject.MaxNameLength} characters",
            Assert.IsType<BadRequestObjectResult>((await mary.Lists.PatchList("TODO", new ListPatchRequest(new string('n', EfHatchProject.MaxNameLength + 1)), default)).Result).Value);
    }

    [Fact]
    public async Task AMemberWhoIsNotAnOwner_IsRefusedAPatchAndADelete_AfterTheLookup()
    {
        var w = new World();
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("TODO", "Joe's"), default);
        await w.AddMemberAsync("TODO", w.Mary, ProjectMemberRole.Approver);
        var mary = await w.OpenThroughAsync(w.Mary);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>((await mary.Lists.PatchList("TODO", new ListPatchRequest("x"), default)).Result).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await mary.Lists.DeleteList("TODO", default)).StatusCode);
        Assert.Equal("Joe's", (await w.AllProjectsAsync()).Single().Name);
    }

    // ---- Sharing a list ----

    private static IReadOnlyList<ProjectMemberDto> Members(ActionResult<IReadOnlyList<ProjectMemberDto>> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected members, got {result.Result}");

    private static async Task<World> OwnedByMaryAsync()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        return w;
    }

    private static int Status(IActionResult? result) =>
        Assert.IsType<ObjectResult>(result).StatusCode ?? 0;

    [Fact]
    public async Task AnOwner_AddsAPersonAsAMember_AndAnswersWithTheMembers()
    {
        var w = await OwnedByMaryAsync();
        var mary = await w.OpenThroughAsync(w.Mary);

        var members = Members(await mary.Lists.PutMember("todo", w.Joe.Id, new ProjectMemberWriteRequest(" member "), default));

        Assert.Equal(
            new[] { ("Mary", ProjectMemberRole.Owner), ("Joe", ProjectMemberRole.Member) },
            members.OrderByDescending(m => m.Role).Select(m => (m.Name, m.Role)));
    }

    [Fact]
    public async Task AnOwner_ChangesAPersonsRole_AndASecondOwnerMayBeMade()
    {
        var w = await OwnedByMaryAsync();
        var mary = await w.OpenThroughAsync(w.Mary);
        await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);

        var members = Members(await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default));

        Assert.All(members, m => Assert.Equal(ProjectMemberRole.Owner, m.Role));
        Assert.Equal(2, members.Count);
    }

    [Fact]
    public async Task APutThatChangesNothing_WritesNothing_AndStillAnswersWithTheMembers()
    {
        var w = await OwnedByMaryAsync();
        var mary = await w.OpenThroughAsync(w.Mary);

        var members = Members(await mary.Lists.PutMember("TODO", w.Mary.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default));

        Assert.Equal("Mary", Assert.Single(members).Name);
        Assert.Equal(1, await mary.Db.ProjectMembers.CountAsync());
    }

    [Fact]
    public async Task APersonAdded_SeesTheList_AtTheirNextRequest()
    {
        var w = await OwnedByMaryAsync();
        Assert.Empty(Value(await (await w.OpenThroughAsync(w.Joe)).Lists.GetLists(default)));

        await (await w.OpenThroughAsync(w.Mary)).Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);

        var joe = await w.OpenThroughAsync(w.Joe);
        var mine = Assert.Single(Value(await joe.Lists.GetLists(default)));
        Assert.Equal(("TODO", ProjectMemberRole.Member), (mine.Key, mine.MyRole));
        Assert.Equal("TODO", Value(await joe.Lists.GetList("TODO", default)).Key);
    }

    [Fact]
    public async Task APlainMember_ReadsTheListAndItsMembers()
    {
        var w = await OwnedByMaryAsync();
        await w.AddMemberAsync("TODO", w.Joe, ProjectMemberRole.Member);

        var joe = await w.OpenThroughAsync(w.Joe);

        var dto = Value(await joe.Lists.GetList("TODO", default));
        Assert.Equal(["Joe", "Mary"], dto.Members.Select(m => m.Name).Order());
        Assert.Equal(ProjectMemberRole.Member, dto.MyRole);
    }

    [Fact]
    public async Task APlainMember_MayNotRenameRekeyDeleteOrChangeWhoIsOnTheList()
    {
        var w = await OwnedByMaryAsync();
        await w.AddMemberAsync("TODO", w.Joe, ProjectMemberRole.Member);
        var joe = await w.OpenThroughAsync(w.Joe);

        Assert.Equal(403, Status((await joe.Lists.PatchList("TODO", new ListPatchRequest("x"), default)).Result));
        Assert.Equal(403, Status((await joe.Lists.PatchList("TODO", new ListPatchRequest(Key: "NEW"), default)).Result));
        Assert.Equal(403, Status(await joe.Lists.DeleteList("TODO", default)));
        var put = await joe.Lists.PutMember("TODO", w.Admin.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);
        Assert.Equal("only a list's owner may add or remove its members", Assert.IsType<ObjectResult>(put.Result).Value);
        Assert.Equal(403, Status(put.Result));
        Assert.Equal(403, Status((await joe.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default)).Result));
        Assert.Equal(403, Status((await joe.Lists.DeleteMember("TODO", w.Mary.Id, default)).Result));
        Assert.Equal(403, Status((await joe.Lists.DeleteMember("TODO", w.Joe.Id, default)).Result));

        var rows = await w.MemberRowsAsync("TODO");
        Assert.Equal(2, rows.Count);
        Assert.Equal(ProjectMemberRole.Member, rows.Single(r => r.PersonId == w.Joe.Id).Role);
        Assert.Equal("Mine", (await w.AllProjectsAsync()).Single().Name);
    }

    [Fact]
    public async Task ANonMember_AndAKey_FindNoListToShare()
    {
        var w = await OwnedByMaryAsync();
        var joe = await w.OpenThroughAsync(w.Joe);
        var key = await w.OpenKeyThroughAsync();

        Assert.IsType<NotFoundResult>((await joe.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default)).Result);
        Assert.IsType<NotFoundResult>((await joe.Lists.DeleteMember("TODO", w.Mary.Id, default)).Result);
        Assert.IsType<NotFoundResult>((await key.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default)).Result);
        Assert.IsType<NotFoundResult>((await key.Lists.DeleteMember("TODO", w.Mary.Id, default)).Result);
        Assert.IsType<NotFoundResult>((await joe.Lists.PutMember("NOPE", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default)).Result);
        Assert.Single(await w.MemberRowsAsync("TODO"));
    }

    [Fact]
    public async Task APersonWhoDoesNotExist_IsRefused()
    {
        var w = await OwnedByMaryAsync();
        var mary = await w.OpenThroughAsync(w.Mary);

        var result = await mary.Lists.PutMember("TODO", Guid.NewGuid(), new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);

        Assert.Equal("there is no such person", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Single(await w.MemberRowsAsync("TODO"));
    }

    [Theory]
    [InlineData("approver")]
    [InlineData("admin")]
    [InlineData("")]
    [InlineData(null)]
    public async Task AListRole_IsOwnerOrMember(string? role)
    {
        var w = await OwnedByMaryAsync();
        var mary = await w.OpenThroughAsync(w.Mary);

        var result = await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(role!), default);

        Assert.Equal(
            $"a list role is \"owner\" or \"member\" - not \"{role}\"",
            Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Single(await w.MemberRowsAsync("TODO"));
    }

    [Fact]
    public async Task TheLastOwner_IsNeitherDemotedNorRemoved()
    {
        var w = await OwnedByMaryAsync();
        var mary = await w.OpenThroughAsync(w.Mary);

        var demote = await mary.Lists.PutMember("TODO", w.Mary.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);
        var remove = await mary.Lists.DeleteMember("TODO", w.Mary.Id, default);

        Assert.Equal("TODO would be left with no owner", Assert.IsType<ConflictObjectResult>(demote.Result).Value);
        Assert.Equal("TODO would be left with no owner", Assert.IsType<ConflictObjectResult>(remove.Result).Value);
        Assert.Equal(ProjectMemberRole.Owner, Assert.Single(await w.MemberRowsAsync("TODO")).Role);
    }

    [Fact]
    public async Task AnOwnerWhoIsNotTheLastOne_MayBeDemotedOrRemoved_ByAnotherOwner()
    {
        var w = await OwnedByMaryAsync();
        await w.AddMemberAsync("TODO", w.Joe, ProjectMemberRole.Owner);
        var mary = await w.OpenThroughAsync(w.Mary);

        var demoted = Members(await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default));
        Assert.Equal(ProjectMemberRole.Member, demoted.Single(m => m.Name == "Joe").Role);

        await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default);
        var removed = Members(await mary.Lists.DeleteMember("TODO", w.Joe.Id, default));
        Assert.Equal("Mary", Assert.Single(removed).Name);
    }

    [Fact]
    public async Task AnOwnerWhoTakesThemselvesOff_WhileAnotherRemains_LosesTheListAtTheirNextRequest()
    {
        var w = await OwnedByMaryAsync();
        await w.AddMemberAsync("TODO", w.Joe, ProjectMemberRole.Owner);

        var left = Members(await (await w.OpenThroughAsync(w.Mary)).Lists.DeleteMember("TODO", w.Mary.Id, default));

        Assert.Equal("Joe", Assert.Single(left).Name);
        var mary = await w.OpenThroughAsync(w.Mary);
        Assert.Empty(Value(await mary.Lists.GetLists(default)));
        Assert.IsType<NotFoundResult>((await mary.Lists.GetList("TODO", default)).Result);
    }

    [Fact]
    public async Task APersonTakenOff_GetsWhatAStrangerGets_AtTheirNextRequest()
    {
        var w = await OwnedByMaryAsync();
        await (await w.OpenThroughAsync(w.Mary)).Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);
        Assert.Single(Value(await (await w.OpenThroughAsync(w.Joe)).Lists.GetLists(default)));

        await (await w.OpenThroughAsync(w.Mary)).Lists.DeleteMember("TODO", w.Joe.Id, default);

        var joe = await w.OpenThroughAsync(w.Joe);
        Assert.Empty(Value(await joe.Lists.GetLists(default)));
        Assert.IsType<NotFoundResult>((await joe.Lists.GetList("TODO", default)).Result);
        Assert.IsType<NotFoundResult>((await joe.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default)).Result);
    }

    [Fact]
    public async Task TakingOffAPersonWithNoRow_IsNotFound()
    {
        var w = await OwnedByMaryAsync();

        var result = await (await w.OpenThroughAsync(w.Mary)).Lists.DeleteMember("TODO", w.Joe.Id, default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AMemberRowForAPersonWhoIsGone_IsLeftOutOfEveryAnswer_AndDoesNotCountAsAnOwner()
    {
        var w = await OwnedByMaryAsync();
        var gone = new Actor(ActorKind.Person, Guid.NewGuid(), "Gone");
        await w.AddMemberAsync("TODO", gone, ProjectMemberRole.Owner);
        var mary = await w.OpenThroughAsync(w.Mary);

        Assert.Equal(["Mary"], Value(await mary.Lists.GetList("TODO", default)).Members.Select(m => m.Name));
        Assert.Equal(["Mary"], Value(await mary.Lists.GetLists(default)).Single().Members.Select(m => m.Name));
        Assert.Equal(["Mary"], Members(await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default)).Where(m => m.Role == ProjectMemberRole.Owner).Select(m => m.Name));
        // The gone person's row is no second owner: Mary is still the last one.
        Assert.IsType<ConflictObjectResult>((await mary.Lists.DeleteMember("TODO", w.Mary.Id, default)).Result);
    }

    // ---- Deleting a list ----

    [Fact]
    public async Task AnEmptyList_IsDeleted()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        var mary = await w.OpenThroughAsync(w.Mary);

        Assert.IsType<NoContentResult>(await mary.Lists.DeleteList("todo", default));

        Assert.Empty(await w.AllProjectsAsync());
    }

    [Fact]
    public async Task AListHoldingAnIssue_IsNotDeleted()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        await w.AddIssueAsync("TODO");
        var mary = await w.OpenThroughAsync(w.Mary);

        var result = await mary.Lists.DeleteList("TODO", default);

        Assert.Equal("TODO still has 1 issue in it", Assert.IsType<ConflictObjectResult>(result).Value);
        Assert.Single(await w.AllProjectsAsync());
    }

    // ---- Which lists a request is let through to ----

    [Fact]
    public async Task ListMemberships_AreThePersonsListsAlone_AndNeverAKeys()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("JOE", "Joe's"), default);
        await w.AddBoardAsync("AER");
        await w.AddMemberAsync("AER", w.Mary, ProjectMemberRole.Owner);

        var mary = w.Open(w.Mary);
        var key = w.OpenKey();
        var admin = w.Open(w.Admin);

        Assert.Equal([await w.ListIdAsync("TODO")], await new ListMemberships(mary.Db, mary.Actors).IdsAsync(default));
        Assert.Empty(await new ListMemberships(key.Db, key.Actors).IdsAsync(default));
        Assert.Empty(await new ListMemberships(admin.Db, admin.Actors).IdsAsync(default));
    }

    // ---- What an admin sees: which lists exist ----

    [Fact]
    public async Task AnAdminWhoIsAMemberOfNothing_GetsEveryList_AToZ_WithMembersAndWhetherAnOwnerIsLeft()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("ZED", "Mary's"), default);
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("ABC", "Joe's"), default);
        await w.AddMemberAsync("ABC", w.Mary, ProjectMemberRole.Approver);

        // Neither the filters nor the lists let through are the admin's: the route reads past both.
        var admin = await w.OpenThroughAsync(w.Admin, VisibleProjects.Nothing);
        var all = Value(await admin.Lists.GetAllLists(default));

        Assert.Equal(["ABC", "ZED"], all.Select(l => l.Key));
        Assert.Equal(["Joe's", "Mary's"], all.Select(l => l.Name));
        Assert.All(all, l => Assert.Equal(Now, l.CreatedAt));
        Assert.All(all, l => Assert.True(l.HasLiveOwner));
        Assert.Equal(
            [(w.Joe.Id, "Joe", ProjectMemberRole.Owner), (w.Mary.Id, "Mary", ProjectMemberRole.Approver)],
            all[0].Members.Select(m => (m.PersonId, m.Name, m.Role)).OrderBy(m => m.Name, StringComparer.Ordinal));
        Assert.Equal([(w.Mary.Id, "Mary", ProjectMemberRole.Owner)], all[1].Members.Select(m => (m.PersonId, m.Name, m.Role)));
    }

    [Fact]
    public async Task AdminWithNoListsOnTheInstallation_GetsAnEmptyAnswer()
    {
        var w = new World();
        await w.AddBoardAsync("AER");

        Assert.Empty(Value(await w.Open(w.Admin).Lists.GetAllLists(default)));
    }

    [Fact]
    public async Task AMemberWhoseLivePersonIsGone_IsLeftOut_AndALastOwnerGoneMeansNoLiveOwner()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("ONE", "Mary's"), default);
        await w.Open(w.Joe).Lists.CreateList(new ListCreateRequest("TWO", "Joe's"), default);

        // Joe's person goes: the stub directory no longer resolves him.
        var admin = w.Open(w.Admin);
        admin.Actors.Live.RemoveAll(a => a.Id == w.Joe.Id);

        var all = Value(await admin.Lists.GetAllLists(default));

        var one = all.Single(l => l.Key == "ONE");
        Assert.True(one.HasLiveOwner);
        Assert.Single(one.Members);

        var two = all.Single(l => l.Key == "TWO");
        Assert.Empty(two.Members);
        Assert.False(two.HasLiveOwner);
    }

    [Fact]
    public async Task AListThatHoldsAnIssue_ReadsWithNoPropertyBeyondTheFive()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        await w.AddIssueAsync("TODO");

        var all = Value(await w.Open(w.Admin).Lists.GetAllLists(default));
        var json = System.Text.Json.JsonSerializer.Serialize(
            all, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        using var doc = System.Text.Json.JsonDocument.Parse(json);

        var row = Assert.Single(doc.RootElement.EnumerateArray());
        Assert.Equal(
            ["createdAt", "hasLiveOwner", "key", "members", "name"],
            row.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("an issue", json);
    }

    [Fact]
    public async Task TheLocalPerson_WithTheWallOff_GetsEveryList_BecauseTheGateLetsThemIn()
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);

        // The wall is off, so the role gate is dormant: nothing refuses the local person.
        var context = AdminGateContext(new StubRoleGate { Enabled = false, Decision = RoleDecision.Dormant });
        await new RequireAdminAttribute().OnAuthorizationAsync(context);
        Assert.Null(context.Result);

        var local = w.Open(w.LocalPerson);
        Assert.Equal(["TODO"], Value(await local.Lists.GetAllLists(default)).Select(l => l.Key));
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ALL")]
    [InlineData(" All ")]
    public async Task TheKeyAll_IsKeptForTheRouteThatListsEveryList_OnCreate(string key)
    {
        var w = new World();

        var result = await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest(key, "Name"), default);

        Assert.Equal("ALL is kept for the route that lists every list", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(await w.AllProjectsAsync());
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ALL")]
    [InlineData(" All ")]
    public async Task TheKeyAll_IsKeptForTheRouteThatListsEveryList_OnARekey(string key)
    {
        var w = new World();
        await w.Open(w.Mary).Lists.CreateList(new ListCreateRequest("TODO", "Mine"), default);
        var mary = await w.OpenThroughAsync(w.Mary);

        var result = await mary.Lists.PatchList("TODO", new ListPatchRequest(null, key), default);

        Assert.Equal("ALL is kept for the route that lists every list", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Equal("TODO", Assert.Single(await w.AllProjectsAsync()).Key);
    }

    private static AuthorizationFilterContext AdminGateContext(IRoleGate gate)
    {
        var services = new ServiceCollection();
        services.AddSingleton(gate);

        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        http.Request.Method = HttpMethods.Get;
        http.Request.Path = "/api/lists/all";

        return new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), []);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    /// <summary>A house of boards, lists and people in one in-memory database, and the sessions that read it.</summary>
    private sealed class World
    {
        public DbContextOptions<HatchContext> Options { get; } =
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        public Actor Mary { get; } = new(ActorKind.Person, Guid.NewGuid(), "Mary");
        public Actor Joe { get; } = new(ActorKind.Person, Guid.NewGuid(), "Joe");
        public Actor Admin { get; } = new(ActorKind.Person, Guid.NewGuid(), "Admin");
        public Actor LocalPerson { get; } = new(ActorKind.Person, LocalCaller.PersonId, "Local");

        private Actor[] People => [Mary, Joe, Admin, LocalPerson];

        /// <summary>A request as <paramref name="me"/>: the scope resolved, and no list let through yet.</summary>
        public Session Open(Actor me, VisibleProjects? visible = null)
        {
            var actors = new StubActorDirectory { Me = me, Principal = me };
            foreach (var person in People) actors.Live.Add(person);

            var caller = new StubCallerIdentity { Person = new EfPerson { Name = me.Name, CreatedAt = Now, UpdatedAt = Now } };
            return Build(actors, caller, visible);
        }

        /// <summary>A key whose owner is a person who is a member of a list: still a key.</summary>
        public Session OpenKey()
        {
            var key = new Actor(ActorKind.Key, Guid.NewGuid(), "a-key");
            var actors = new StubActorDirectory { Me = key, Principal = Mary };
            foreach (var person in People) actors.Live.Add(person);
            actors.Live.Add(key);

            var caller = new StubCallerIdentity
            {
                ApiKey = new EfApiKey { Name = "a-key", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now },
            };
            return Build(actors, caller, VisibleProjects.Everything);
        }

        /// <summary>A program with no key: the local caller reads as a key actor.</summary>
        public Session OpenProgram()
        {
            var program = new Actor(ActorKind.Key, Guid.NewGuid(), "program");
            var actors = new StubActorDirectory { Me = program, Principal = null };
            var caller = new StubCallerIdentity { Local = program };
            return Build(actors, caller, VisibleProjects.Everything);
        }

        /// <summary>The same, after the filter has let the request through to the caller's lists.</summary>
        public async Task<Session> OpenThroughAsync(Actor me, VisibleProjects? visible = null)
        {
            var session = Open(me, visible);
            await session.LetThroughAsync();
            return session;
        }

        public async Task<Session> OpenKeyThroughAsync()
        {
            var session = OpenKey();
            await session.LetThroughAsync();
            return session;
        }

        private Session Build(StubActorDirectory actors, StubCallerIdentity caller, VisibleProjects? visible)
        {
            var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = visible ?? VisibleProjects.Everything };
            var db = new HatchContext(Options, scope);
            var lists = new ListsController(db, new FakeTimeProvider(Now), caller, actors, new ProjectAccess(db, actors), new RankService(db), TestClaims.With())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            return new Session(db, scope, actors, caller, lists);
        }

        public async Task<List<EfHatchProject>> AllProjectsAsync()
        {
            await using var db = new HatchContext(Options);
            return await db.Projects.IgnoreQueryFilters().ToListAsync();
        }

        public async Task<int> CountProjectsAsync() => (await AllProjectsAsync()).Count;

        public async Task<int> ListIdAsync(string key) => (await AllProjectsAsync()).Single(p => p.Key == key).Id;

        public async Task AddBoardAsync(string key)
        {
            await using var db = new HatchContext(Options);
            db.Add(new EfHatchProject { Key = key, Name = key, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        public async Task AddMemberAsync(string key, Actor person, string role)
        {
            await using var db = new HatchContext(Options);
            db.Add(new EfHatchProjectMember { ProjectId = await ListIdAsync(key), PersonId = person.Id, Role = role, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        public async Task<List<EfHatchProjectMember>> MemberRowsAsync(string key)
        {
            await using var db = new HatchContext(Options);
            var id = await ListIdAsync(key);
            return await db.ProjectMembers.IgnoreQueryFilters().Where(m => m.ProjectId == id).ToListAsync();
        }

        public async Task AddIssueAsync(string key)
        {
            await using var db = new HatchContext(Options);
            db.Add(new EfHatchIssue
            {
                ProjectId = await ListIdAsync(key), Number = 1, Type = "story", Title = "an issue", StatusId = 1, Rank = 1000,
                CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
            });
            await db.SaveChangesAsync();
        }
    }

    private sealed record Session(
        HatchContext Db, RequestScope Scope, StubActorDirectory Actors, StubCallerIdentity Caller, ListsController Lists)
    {
        /// <summary>What <see cref="ScopeResolutionFilter"/> does for an action that takes lists.</summary>
        public async Task LetThroughAsync() => Scope.AllowedLists = await new ListMemberships(Db, Actors).IdsAsync(default);
    }
}
