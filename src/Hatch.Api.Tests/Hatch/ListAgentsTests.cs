using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A member lets one of their own keys into a list: the routes, the one rule that says whether the key still reaches,
/// and what happens to the todos it held when it goes. Letting a key in gives it nothing to read.
/// </summary>
public class ListAgentsTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private static EfApiKey Key(string name, Guid? owner, DateTimeOffset? revokedAt = null) =>
        new() { Id = Guid.NewGuid(), Name = name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = owner, RevokedAt = revokedAt };

    private static EfApiKey AddKey(TodoWorld w, string name, Guid? owner, DateTimeOffset? revokedAt = null)
    {
        var key = Key(name, owner, revokedAt);
        w.Keys.Keys.Add(key);
        return key;
    }

    private static IReadOnlyList<ProjectMemberDto> Members(ActionResult<IReadOnlyList<ProjectMemberDto>> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected members, got {result.Result}");

    private static string? AgentOf(IEnumerable<ProjectMemberDto> members, string member) =>
        members.Single(m => m.Name == member).Agent;

    private static string Refusal(ActionResult<IReadOnlyList<ProjectMemberDto>> result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static ListAgentWriteRequest Let(EfApiKey key) => new(key.Id);

    /// <summary>A list with Mary as owner, Joe as a member, and a key of Mary's.</summary>
    private static async Task<(TodoWorld World, EfApiKey MarysKey)> WorldAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        return (w, AddKey(w, "mary-agent", w.Mary.Id));
    }

    private static async Task<List<EfHatchListAgent>> RowsAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        return await db.ListAgents.IgnoreQueryFilters().AsNoTracking().ToListAsync();
    }

    private static ListAgents AgentsAsync(TodoWorld w, HatchContext db) =>
        new(db, w.Keys, new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now));

    /// <summary>An open todo and a done one, both held by the key, written straight into the list.</summary>
    private static async Task SeedHeldTodosAsync(TodoWorld w, Guid keyId, params (int Number, bool Open)[] todos)
    {
        var list = await w.ProjectAsync("TODO");
        await using var db = new HatchContext(w.Options);
        foreach (var (number, open) in todos)
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = list.Id, Number = number, Type = EfHatchIssue.Todo, Title = $"todo {number}",
                StatusId = open ? w.Inbox.Id : w.Done.Id, Rank = 1000 * number, AssigneeApiKeyId = keyId,
                GivenAt = Now, GivenByPersonId = w.Mary.Id,
                ClosedAt = open ? null : Now, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now.AddHours(-1),
            });
        await db.SaveChangesAsync();
    }

    // ---- Letting a key in ----

    [Fact]
    public async Task AMember_LetsOneOfTheirOwnLiveKeysIn_AndTheMembersNameIt()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);

        var members = Members(await mary.Lists.PutAgent("todo", Let(key), default));

        Assert.Equal("mary-agent", AgentOf(members, "Mary"));
        Assert.Null(AgentOf(members, "Joe"));
        var row = Assert.Single(await RowsAsync(w));
        Assert.Equal((key.Id, w.Mary.Id), (row.ApiKeyId, row.PersonId));
    }

    [Fact]
    public async Task APlainMember_MayLetAKeyIn_ItIsNotAnOwnersToDo()
    {
        var (w, _) = await WorldAsync();
        var joesKey = AddKey(w, "joe-agent", w.Joe.Id);
        var joe = await w.OpenAsync(w.Joe);

        var members = Members(await joe.Lists.PutAgent("TODO", Let(joesKey), default));

        Assert.Equal("joe-agent", AgentOf(members, "Joe"));
    }

    [Fact]
    public async Task ASecondKey_ReplacesTheFirst_AndThereIsOneRow()
    {
        var (w, first) = await WorldAsync();
        var second = AddKey(w, "mary-second", w.Mary.Id);
        var mary = await w.OpenAsync(w.Mary);

        await mary.Lists.PutAgent("TODO", Let(first), default);
        var members = Members(await mary.Lists.PutAgent("TODO", Let(second), default));

        Assert.Equal("mary-second", AgentOf(members, "Mary"));
        Assert.Equal(second.Id, Assert.Single(await RowsAsync(w)).ApiKeyId);
    }

    [Fact]
    public async Task LettingTheSameKeyInAgain_ChangesNothing()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        await SeedHeldTodosAsync(w, key.Id, (1, true));

        var members = Members(await mary.Lists.PutAgent("TODO", Let(key), default));

        Assert.Equal("mary-agent", AgentOf(members, "Mary"));
        Assert.Equal(key.Id, (await w.RowAsync("TODO-1")).AssigneeApiKeyId);
    }

    [Fact]
    public async Task AKeyThatIsSomebodyElses_IsRefused_WithASentence()
    {
        var (w, _) = await WorldAsync();
        var joesKey = AddKey(w, "joe-agent", w.Joe.Id);
        var mary = await w.OpenAsync(w.Mary);

        var refusal = Refusal(await mary.Lists.PutAgent("TODO", Let(joesKey), default));

        Assert.Contains("not your key", refusal);
        Assert.Empty(await RowsAsync(w));
    }

    [Fact]
    public async Task AKeyThatIsRevoked_IsRefused_WithASentence()
    {
        var (w, _) = await WorldAsync();
        var gone = AddKey(w, "mary-old", w.Mary.Id, revokedAt: Now.AddDays(-1));
        var mary = await w.OpenAsync(w.Mary);

        Assert.Contains("revoked", Refusal(await mary.Lists.PutAgent("TODO", Let(gone), default)));
        Assert.Empty(await RowsAsync(w));
    }

    [Fact]
    public async Task AKeyWithNoOwner_IsRefused_WithASentence()
    {
        var (w, _) = await WorldAsync();
        var ownerless = AddKey(w, "nobodys", null);
        var mary = await w.OpenAsync(w.Mary);

        Assert.Contains("belongs to nobody", Refusal(await mary.Lists.PutAgent("TODO", Let(ownerless), default)));
        Assert.Empty(await RowsAsync(w));
    }

    [Fact]
    public async Task AnEmptyOrUnknownKeyId_IsRefused_WithASentence()
    {
        var (w, _) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);

        Assert.Contains("apiKeyId", Refusal(await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(null), default)));
        Assert.Contains("apiKeyId", Refusal(await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(Guid.Empty), default)));
        Assert.Contains("no such key", Refusal(await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(Guid.NewGuid()), default)));
    }

    [Fact]
    public async Task APersonWhoIsNotAMember_MeetsA404_OnBothRoutes()
    {
        var (w, key) = await WorldAsync();
        var admin = await w.OpenAsync(w.Admin);

        Assert.IsType<NotFoundResult>((await admin.Lists.PutAgent("TODO", Let(key), default)).Result);
        Assert.IsType<NotFoundResult>((await admin.Lists.DeleteAgent("TODO", default)).Result);
        Assert.Empty(await RowsAsync(w));
    }

    [Fact]
    public async Task AKey_MeetsA404_OnBothRoutes_WhoeverItIsLetInAs()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        var asKey = await w.OpenKeyAsync();

        Assert.IsType<NotFoundResult>((await asKey.Lists.PutAgent("TODO", Let(key), default)).Result);
        Assert.IsType<NotFoundResult>((await asKey.Lists.DeleteAgent("TODO", default)).Result);
        Assert.Equal(key.Id, Assert.Single(await RowsAsync(w)).ApiKeyId);
    }

    [Fact]
    public void TheAgentRoutes_AreUnderPeck_SoTheyRefuseWhileItIsOff()
    {
        // The class wears the attribute, so each action below it refuses with RequirePeckAttribute.Off; the switch's own
        // test (PeckRouteTests) turns Peck off over the real host and reads every route under api/lists.
        Assert.NotNull(Attribute.GetCustomAttribute(typeof(ListsController), typeof(RequirePeckAttribute)));
        Assert.NotNull(typeof(ListsController).GetMethod(nameof(ListsController.PutAgent)));
        Assert.NotNull(typeof(ListsController).GetMethod(nameof(ListsController.DeleteAgent)));
    }

    // ---- Letting a key in reads nothing ----

    [Fact]
    public async Task ALetInKey_StillReadsNothing_ItsListsAreStillEmpty()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        var asKey = await w.OpenKeyAsync();

        Assert.Empty(asKey.Scope.AllowedLists);
        Assert.IsType<NotFoundResult>((await asKey.Lists.GetList("TODO", default)).Result);
        Assert.IsType<NotFoundResult>(await asKey.Lists.GetListFull("TODO", default));
    }

    // ---- Taking it out, and the four ways it stops reaching ----

    [Fact]
    public async Task TakingTheAgentOut_RemovesTheRow_AndAnswersTheMembers()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);

        var members = Members(await mary.Lists.DeleteAgent("TODO", default));

        Assert.Null(AgentOf(members, "Mary"));
        Assert.Empty(await RowsAsync(w));
    }

    [Fact]
    public async Task TakingOutAnAgentThereIsNone_ChangesNothing()
    {
        var (w, _) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);

        var members = Members(await mary.Lists.DeleteAgent("TODO", default));

        Assert.Equal(2, members.Count);
    }

    [Fact]
    public async Task ARevokedKey_NoLongerReaches_OnTheMembersRead_OrInListsReachedBy()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        var list = await w.ProjectAsync("TODO");
        await using var db = new HatchContext(w.Options);
        var agents = AgentsAsync(w, db);
        Assert.Equal(key.Id, await agents.AgentOfAsync(list.Id, w.Mary.Id, default));
        Assert.Equal([list.Id], await agents.ListsReachedByAsync(key.Id, default));

        key.RevokedAt = Now.AddMinutes(-1);

        Assert.Null(AgentOf((await mary.Lists.GetList("TODO", default)).Value!.Members, "Mary"));
        Assert.Null(await agents.AgentOfAsync(list.Id, w.Mary.Id, default));
        Assert.Empty(await agents.ListsReachedByAsync(key.Id, default));
        Assert.Single(await RowsAsync(w));
    }

    [Fact]
    public async Task AKeyHandedToSomebodyElse_NoLongerReaches()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        var list = await w.ProjectAsync("TODO");
        await using var db = new HatchContext(w.Options);
        var agents = AgentsAsync(w, db);

        key.OwnerPersonId = w.Joe.Id;

        Assert.Null(AgentOf((await mary.Lists.GetList("TODO", default)).Value!.Members, "Mary"));
        Assert.Empty(await agents.ListsReachedByAsync(key.Id, default));
        Assert.Null(await agents.AgentOfAsync(list.Id, w.Mary.Id, default));
    }

    [Fact]
    public async Task AKeyWhoseOwnerIsNoLongerAMember_NoLongerReaches()
    {
        var (w, _) = await WorldAsync();
        var joesKey = AddKey(w, "joe-agent", w.Joe.Id);
        await (await w.OpenAsync(w.Joe)).Lists.PutAgent("TODO", Let(joesKey), default);
        var list = await w.ProjectAsync("TODO");

        // The member row goes without the route that takes the agent row with it.
        await using (var raw = new HatchContext(w.Options))
        {
            raw.ProjectMembers.Remove(await raw.ProjectMembers.IgnoreQueryFilters().SingleAsync(m => m.ProjectId == list.Id && m.PersonId == w.Joe.Id));
            await raw.SaveChangesAsync();
        }

        await using var db = new HatchContext(w.Options);
        var agents = AgentsAsync(w, db);
        Assert.Null(await agents.AgentOfAsync(list.Id, w.Joe.Id, default));
        Assert.Empty(await agents.ListsReachedByAsync(joesKey.Id, default));
        Assert.Single(await RowsAsync(w));
    }

    [Fact]
    public async Task ADeletedRow_NoLongerReaches()
    {
        var (w, key) = await WorldAsync();
        await (await w.OpenAsync(w.Mary)).Lists.PutAgent("TODO", Let(key), default);
        var list = await w.ProjectAsync("TODO");
        await using (var raw = new HatchContext(w.Options))
        {
            raw.ListAgents.RemoveRange(await raw.ListAgents.IgnoreQueryFilters().ToListAsync());
            await raw.SaveChangesAsync();
        }

        await using var db = new HatchContext(w.Options);
        var agents = AgentsAsync(w, db);
        Assert.Null(await agents.AgentOfAsync(list.Id, w.Mary.Id, default));
        Assert.Empty(await agents.ListsReachedByAsync(key.Id, default));
    }

    [Fact]
    public async Task AKeyLetIntoTwoLists_ReachesBoth_AndNoOneElses()
    {
        var (w, key) = await WorldAsync();
        await w.AddListAsync("TWO", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        await mary.Lists.PutAgent("TWO", Let(key), default);

        await using var db = new HatchContext(w.Options);
        var reached = await AgentsAsync(w, db).ListsReachedByAsync(key.Id, default);

        Assert.Equal(
            new[] { (await w.ProjectAsync("TODO")).Id, (await w.ProjectAsync("TWO")).Id }.Order(),
            reached.Order());
        Assert.Empty(await AgentsAsync(w, db).ListsReachedByAsync(Guid.NewGuid(), default));
    }

    // ---- The same rule from a directory alone ----

    [Fact]
    public async Task TheStaticForm_AgreesWithTheInstance_InEachOfTheFourWaysAndWhileItReaches()
    {
        var (w, key) = await WorldAsync();
        await (await w.OpenAsync(w.Mary)).Lists.PutAgent("TODO", Let(key), default);
        var joesKey = AddKey(w, "joe-agent", w.Joe.Id);
        await (await w.OpenAsync(w.Joe)).Lists.PutAgent("TODO", Let(joesKey), default);
        var list = await w.ProjectAsync("TODO");
        var directory = (await w.OpenAsync(w.Mary)).Actors;

        async Task AssertAgreeAsync()
        {
            await using var db = new HatchContext(w.Options);
            var instance = await AgentsAsync(w, db).AgentsOfAsync(list.Id, default);
            var reaching = await ListAgents.ReachingAsync(db, directory, [list.Id], default);

            Assert.Equal(
                instance.OrderBy(a => a.Key).Select(a => (a.Key, a.Value.KeyId, a.Value.Name)),
                reaching.OrderBy(r => r.PersonId).Select(r => (r.PersonId, r.KeyId, r.KeyName)));
        }

        await AssertAgreeAsync();
        await using (var db = new HatchContext(w.Options))
            Assert.Equal(2, (await ListAgents.ReachingAsync(db, directory, [list.Id], default)).Count);

        key.RevokedAt = Now.AddMinutes(-1);
        await AssertAgreeAsync();

        joesKey.OwnerPersonId = w.Mary.Id;
        await AssertAgreeAsync();
        await using (var db = new HatchContext(w.Options))
            Assert.Empty(await ListAgents.ReachingAsync(db, directory, [list.Id], default));

        joesKey.OwnerPersonId = w.Joe.Id;
        await using (var raw = new HatchContext(w.Options))
        {
            raw.ProjectMembers.Remove(await raw.ProjectMembers.IgnoreQueryFilters().SingleAsync(m => m.ProjectId == list.Id && m.PersonId == w.Joe.Id));
            await raw.SaveChangesAsync();
        }

        await AssertAgreeAsync();
        await using (var db = new HatchContext(w.Options))
            Assert.Empty(await ListAgents.ReachingAsync(db, directory, [list.Id], default));
    }

    // ---- The todos it held ----

    [Fact]
    public async Task ReplacingTheAgent_GivesItsOpenTodosBackToTheMember_WithAnEventEach_AndTheyKeepTheirPlace()
    {
        var (w, first) = await WorldAsync();
        var second = AddKey(w, "mary-second", w.Mary.Id);
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(first), default);
        await SeedHeldTodosAsync(w, first.Id, (1, true), (2, false), (3, true));
        var before = await w.RowAsync("TODO-1");

        await mary.Lists.PutAgent("TODO", Let(second), default);

        var open = await w.RowAsync("TODO-1");
        Assert.Equal((w.Mary.Id, (Guid?)null), (open.AssigneePersonId, open.AssigneeApiKeyId));
        Assert.Equal((before.Rank, before.StatusId), (open.Rank, open.StatusId));
        Assert.Null(open.GivenAt);
        Assert.Equal(Now, open.UpdatedAt);
        Assert.Equal(w.Mary.Id, (await w.RowAsync("TODO-3")).AssigneePersonId);

        var done = await w.RowAsync("TODO-2");
        Assert.Equal((first.Id, (Guid?)null), (done.AssigneeApiKeyId, done.AssigneePersonId));

        var change = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        using var payload = JsonDocument.Parse(change.Payload!);
        Assert.Equal(("key", "mary-agent"), (payload.RootElement.GetProperty("from").GetProperty("kind").GetString(), payload.RootElement.GetProperty("from").GetProperty("name").GetString()));
        Assert.Equal(("person", "Mary"), (payload.RootElement.GetProperty("to").GetProperty("kind").GetString(), payload.RootElement.GetProperty("to").GetProperty("name").GetString()));
        Assert.Empty((await w.EventsAsync("TODO-2")).Where(e => e.Kind == EfHatchIssueEvent.AssigneeChanged));
    }

    [Fact]
    public async Task TakingTheAgentOut_GivesItsOpenTodosBack_EvenWhenTheKeyWasRevoked()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        await SeedHeldTodosAsync(w, key.Id, (1, true));
        key.RevokedAt = Now.AddMinutes(-1);

        await mary.Lists.DeleteAgent("TODO", default);

        Assert.Equal(w.Mary.Id, (await w.RowAsync("TODO-1")).AssigneePersonId);
        var change = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        Assert.Contains("mary-agent", change.Payload);
    }

    [Fact]
    public async Task ATodoHeldByAnotherKey_IsLeftAloneWhenTheAgentGoes()
    {
        var (w, key) = await WorldAsync();
        var other = AddKey(w, "another", w.Mary.Id);
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        await SeedHeldTodosAsync(w, other.Id, (1, true));

        await mary.Lists.DeleteAgent("TODO", default);

        Assert.Equal(other.Id, (await w.RowAsync("TODO-1")).AssigneeApiKeyId);
    }

    [Fact]
    public async Task TakingAMemberOff_RemovesTheirAgentRow_AndUnassignsTheTodosTheAgentHeld_WithTheirOwn()
    {
        var (w, _) = await WorldAsync();
        var joesKey = AddKey(w, "joe-agent", w.Joe.Id);
        await (await w.OpenAsync(w.Joe)).Lists.PutAgent("TODO", Let(joesKey), default);
        await SeedHeldTodosAsync(w, joesKey.Id, (1, true), (2, false));
        await SeedHeldByPersonAsync(w, w.Joe.Id, 3);
        var mary = await w.OpenAsync(w.Mary);

        var members = Members(await mary.Lists.DeleteMember("TODO", w.Joe.Id, default));

        Assert.DoesNotContain(members, m => m.Name == "Joe");
        Assert.Empty(await RowsAsync(w));

        var agents = await w.RowAsync("TODO-1");
        Assert.Equal(((Guid?)null, (Guid?)null), (agents.AssigneePersonId, agents.AssigneeApiKeyId));
        var own = await w.RowAsync("TODO-3");
        Assert.Null(own.AssigneePersonId);

        var agentEvent = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.AssigneeChanged);
        Assert.Contains("joe-agent", agentEvent.Payload);
        Assert.Equal(joesKey.Id, (await w.RowAsync("TODO-2")).AssigneeApiKeyId);
    }

    private static async Task SeedHeldByPersonAsync(TodoWorld w, Guid personId, int number)
    {
        var list = await w.ProjectAsync("TODO");
        await using var db = new HatchContext(w.Options);
        db.Issues.Add(new EfHatchIssue
        {
            ProjectId = list.Id, Number = number, Type = EfHatchIssue.Todo, Title = $"todo {number}", StatusId = w.Inbox.Id,
            Rank = 1000 * number, AssigneePersonId = personId, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
        });
        await db.SaveChangesAsync();
    }

    // ---- Who is whose agent, on every read ----

    [Fact]
    public async Task TheAgentsName_IsOnEveryMembersRead()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);

        var one = (await mary.Lists.GetList("TODO", default)).Value!;
        Assert.Equal("mary-agent", AgentOf(one.Members, "Mary"));

        var all = (await mary.Lists.GetLists(default)).Value!;
        Assert.Equal("mary-agent", AgentOf(all.Single(l => l.Key == "TODO").Members, "Mary"));

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        Assert.Equal("mary-agent", AgentOf(full.Members, "Mary"));
        Assert.Null(AgentOf(full.Members, "Joe"));

        var admin = await w.OpenAsync(w.Admin);
        var every = (await admin.Lists.GetAllLists(default)).Value!;
        Assert.Equal("mary-agent", AgentOf(every.Single(l => l.Key == "TODO").Members, "Mary"));

        var put = Members(await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Owner), default));
        Assert.Equal("mary-agent", AgentOf(put, "Mary"));
    }

    [Fact]
    public async Task ARevokedKey_IsNamedByNoMembersRead()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.PutAgent("TODO", Let(key), default);
        key.RevokedAt = Now.AddMinutes(-1);

        var again = await w.OpenAsync(w.Mary);
        Assert.Null(AgentOf((await again.Lists.GetList("TODO", default)).Value!.Members, "Mary"));
        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await again.Lists.GetListFull("TODO", default)).Value);
        Assert.Null(AgentOf(full.Members, "Mary"));
    }

    // ---- Deleting the list ----

    [Fact]
    public async Task DeletingAListWithNoLiveMember_TakesItsAgentRowsToo()
    {
        var (w, key) = await WorldAsync();
        await (await w.OpenAsync(w.Mary)).Lists.PutAgent("TODO", Let(key), default);
        w.Deleted.Add(w.Mary.Id);
        w.Deleted.Add(w.Joe.Id);
        var admin = await w.OpenAsync(w.Admin);

        await admin.Lists.DeleteListForAdmin("TODO", new ListCleanupRequest("TODO"), default);

        Assert.Empty(await RowsAsync(w));
    }

    // ---- The id on your own row ----

    private static ProjectMemberDto Row(IEnumerable<ProjectMemberDto> members, string member) => members.Single(m => m.Name == member);

    private static ListFullDto Full(IActionResult result) => Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task YourOwnRow_CarriesYourAgentsId_InEveryAnswerThatNamesTheAgent_AndNobodyElsesDoes()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);

        var put = Members(await mary.Lists.PutAgent("TODO", Let(key), default));
        Assert.Equal(key.Id, Row(put, "Mary").AgentId);
        Assert.Null(Row(put, "Joe").AgentId);

        var inLists = Row((await mary.Lists.GetLists(default)).Value!.Single().Members, "Mary");
        Assert.Equal(key.Id, inLists.AgentId);
        Assert.Equal(key.Id, Row((await mary.Lists.GetList("TODO", default)).Value!.Members, "Mary").AgentId);
        Assert.Equal(key.Id, Row(Full(await mary.Lists.GetListFull("TODO", default)).Members, "Mary").AgentId);
        Assert.Equal(key.Id, Row(Members(await mary.Lists.PutMember("TODO", w.Joe.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default)), "Mary").AgentId);

        // Joe reads the same list: Mary's agent is named, and its key's id is not on the wire.
        var joe = await w.OpenAsync(w.Joe);
        var joesLists = Row((await joe.Lists.GetLists(default)).Value!.Single().Members, "Mary");
        Assert.Equal(("mary-agent", (Guid?)null), (joesLists.Agent, joesLists.AgentId));
        var joesFull = Row(Full(await joe.Lists.GetListFull("TODO", default)).Members, "Mary");
        Assert.Equal(("mary-agent", (Guid?)null), (joesFull.Agent, joesFull.AgentId));
        Assert.Null(Row(Full(await joe.Lists.GetListFull("TODO", default)).Members, "Joe").AgentId);

        var taken = Members(await mary.Lists.DeleteAgent("TODO", default));
        Assert.All(taken, m => Assert.Null(m.AgentId));
    }

    [Fact]
    public async Task AMemberWithNoAgent_HasNoAgentAndNoAgentId()
    {
        var (w, _) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);

        var row = Row(Full(await mary.Lists.GetListFull("TODO", default)).Members, "Mary");

        Assert.Equal(((string?)null, (Guid?)null), (row.Agent, row.AgentId));
    }

    [Fact]
    public async Task AnAdminWhoIsInAList_SeesTheirOwnAgentsIdInAllLists_AndNobodyElses()
    {
        var (w, marysKey) = await WorldAsync();
        await w.AddMemberAsync(w.Admin);
        var adminsKey = AddKey(w, "admin-agent", w.Admin.Id);
        await (await w.OpenAsync(w.Mary)).Lists.PutAgent("TODO", Let(marysKey), default);
        var admin = await w.OpenAsync(w.Admin);
        await admin.Lists.PutAgent("TODO", Let(adminsKey), default);

        var all = (await admin.Lists.GetAllLists(default)).Value!.Single().Members;

        Assert.Equal(("admin-agent", (Guid?)adminsKey.Id), (Row(all, "Admin").Agent, Row(all, "Admin").AgentId));
        Assert.Equal(("mary-agent", (Guid?)null), (Row(all, "Mary").Agent, Row(all, "Mary").AgentId));
    }

    [Fact]
    public async Task AnAdminWhoIsNotInTheList_SeesNoAgentId_AndTheHandOverAnswersByTheSameRule()
    {
        var (w, key) = await WorldAsync();
        await (await w.OpenAsync(w.Mary)).Lists.PutAgent("TODO", Let(key), default);
        var admin = await w.OpenAsync(w.Admin);

        var all = (await admin.Lists.GetAllLists(default)).Value!.Single().Members;

        Assert.Equal(("mary-agent", (Guid?)null), (Row(all, "Mary").Agent, Row(all, "Mary").AgentId));
        Assert.All(all, m => Assert.Null(m.AgentId));
    }

    [Fact]
    public async Task TheMarkOfTheFullRead_MovesWhenTheCallersAgentIsLetIn_Replaced_AndTakenOut()
    {
        var (w, first) = await WorldAsync();
        var second = AddKey(w, "mary-second", w.Mary.Id);
        var mary = await w.OpenAsync(w.Mary);

        var none = Full(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.Equal(none, Full(await mary.Lists.GetListFull("TODO", default)).Mark);

        await mary.Lists.PutAgent("TODO", Let(first), default);
        var letIn = Full(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(none, letIn);
        Assert.Equal(letIn, Full(await mary.Lists.GetListFull("TODO", default)).Mark);

        await mary.Lists.PutAgent("TODO", Let(second), default);
        var replaced = Full(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(letIn, replaced);

        await mary.Lists.DeleteAgent("TODO", default);
        var takenOut = Full(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(replaced, takenOut);
        Assert.Equal(none, takenOut);
    }

    [Fact]
    public async Task AFullReadSentTheCurrentMark_Is304_UntilTheAgentChanges()
    {
        var (w, key) = await WorldAsync();
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.GetListFull("TODO", default);
        var etag = mary.Lists.ControllerContext.HttpContext.Response.Headers.ETag.ToString();

        mary.Lists.ControllerContext.HttpContext.Request.Headers.IfNoneMatch = etag;
        Assert.Equal(StatusCodes.Status304NotModified, Assert.IsType<StatusCodeResult>(await mary.Lists.GetListFull("TODO", default)).StatusCode);

        await mary.Lists.PutAgent("TODO", Let(key), default);
        Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default));
    }
}
