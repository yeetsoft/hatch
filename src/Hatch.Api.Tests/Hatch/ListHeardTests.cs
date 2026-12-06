using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>HA-3133: <c>GET /lists/{key}/heard</c>, on the same ground <see cref="ListFullReadTests"/> runs on.</summary>
public class ListHeardTests
{
    private static readonly DateTimeOffset Base = TodoTestClock.Now;

    [Fact]
    public async Task Names_AreNewestFirst_ThenAToZ_AndCountEveryState()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var theo1 = await AddAsync(mary, w, "Theo", null, Base - TimeSpan.FromDays(60));
        await CloseAsync(mary, theo1, TodoStates.Done);
        var theo2 = await AddAsync(mary, w, "Theo", null, Base - TimeSpan.FromDays(40));
        await CloseAsync(mary, theo2, TodoStates.Dropped);
        await AddAsync(mary, w, "Theo", null, Base - TimeSpan.FromDays(35));
        await AddAsync(mary, w, "Zed", null, Base - TimeSpan.FromDays(1));
        await AddAsync(mary, w, "Abe", null, Base - TimeSpan.FromDays(1));
        await AddAsync(mary, w, "Ruth", null, Base - TimeSpan.FromDays(2));

        var heard = Ok(await mary.Lists.GetHeard("TODO", default));

        Assert.Equal(["Abe", "Zed", "Ruth", "Theo"], heard.Take(4).Select(h => h.Name).ToList());
        var theo = heard.Single(h => h.Name == "Theo");
        Assert.Equal((3, (DateTimeOffset?)(Base - TimeSpan.FromDays(35))), (theo.Count, theo.LastHeardAt));
    }

    [Fact]
    public async Task TheLogin_IsTakenFromTheNewestTodoThatHasOne()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        await AddAsync(mary, w, "Joey", w.Joe.Id, Base - TimeSpan.FromDays(3));
        await AddAsync(mary, w, "Joey", w.Admin.Id, Base - TimeSpan.FromDays(2));
        await AddAsync(mary, w, "Joey", null, Base - TimeSpan.FromDays(1));

        var joey = Assert.Single(Ok(await mary.Lists.GetHeard("TODO", default)), h => h.Name == "Joey");
        Assert.Equal(w.Admin.Id, joey.PersonId);
        Assert.Equal(3, joey.Count);
    }

    [Fact]
    public async Task ADeletedPerson_ReadsNull_AndTheNextNewestLoginIsUsed()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        await AddAsync(mary, w, "Joey", w.Joe.Id, Base - TimeSpan.FromDays(3));
        await AddAsync(mary, w, "Joey", w.Admin.Id, Base - TimeSpan.FromDays(1));
        await AddAsync(mary, w, "Solo", w.Joe.Id, Base - TimeSpan.FromDays(2));

        w.Deleted.Add(w.Admin.Id);
        w.Deleted.Add(w.Joe.Id);
        var after = await w.OpenAsync(w.Mary);
        var heard = Ok(await after.Lists.GetHeard("TODO", default));
        Assert.Null(heard.Single(h => h.Name == "Joey").PersonId);
        Assert.Null(heard.Single(h => h.Name == "Solo").PersonId);

        w.Deleted.Remove(w.Joe.Id);
        var onlyJoe = await w.OpenAsync(w.Mary);
        Assert.Equal(w.Joe.Id, Ok(await onlyJoe.Lists.GetHeard("TODO", default)).Single(h => h.Name == "Joey").PersonId);
    }

    [Fact]
    public async Task Members_WhoHaveAskedForNothing_FollowAToZ_WithCountZero()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await w.AddMemberAsync(w.Admin);
        var mary = await w.OpenAsync(w.Mary);

        await AddAsync(mary, w, "Theo", null, Base - TimeSpan.FromDays(1));

        var heard = Ok(await mary.Lists.GetHeard("TODO", default));

        Assert.Equal(["Theo", "Admin", "Joe", "Mary"], heard.Select(h => h.Name).ToList());
        Assert.All(heard.Skip(1), h => Assert.Equal((null, 0), (h.LastHeardAt, h.Count)));
        Assert.Equal([w.Admin.Id, w.Joe.Id, w.Mary.Id], heard.Skip(1).Select(h => h.PersonId!.Value).ToList());
    }

    [Fact]
    public async Task AMember_IsNotListedTwice_WhereTheirNameOrLoginIsAlreadyHeard()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await w.AddMemberAsync(w.Admin);
        var mary = await w.OpenAsync(w.Mary);

        await AddAsync(mary, w, "mary", null, Base - TimeSpan.FromDays(2));
        await AddAsync(mary, w, "Joey", w.Joe.Id, Base - TimeSpan.FromDays(1));

        var heard = Ok(await mary.Lists.GetHeard("TODO", default));

        Assert.Equal(["Joey", "mary", "Admin"], heard.Select(h => h.Name).ToList());
    }

    [Fact]
    public async Task ANonMember_AndAKey_Read404()
    {
        var w = await TodoWorld.NewAsync();
        var joe = await w.OpenAsync(w.Joe);
        var admin = await w.OpenAsync(w.Admin);
        var key = await w.OpenKeyAsync();

        Assert.IsType<NotFoundResult>((await joe.Lists.GetHeard("TODO", default)).Result);
        Assert.IsType<NotFoundResult>((await admin.Lists.GetHeard("TODO", default)).Result);
        Assert.IsType<NotFoundResult>((await key.Lists.GetHeard("TODO", default)).Result);
        Assert.IsType<NotFoundResult>((await joe.Lists.GetHeard("ZZZZZ", default)).Result);
    }

    [Fact]
    public async Task AListWithNoTodos_AnswersItsMembers_AndAnotherListsTodosNeverAppear()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("OTHER", w.Mary);
        var mary = await w.OpenAsync(w.Mary);

        await mary.Lists.AddTodo("OTHER", new TodoCreateRequest("Elsewhere", null, null, null, new AskedByRequest("Stranger", null)), default);

        var heard = Ok(await mary.Lists.GetHeard("TODO", default));

        var only = Assert.Single(heard);
        Assert.Equal(new HeardNameDto("Mary", w.Mary.Id, null, 0), only);
    }

    private static async Task<string> AddAsync(TodoSession s, TodoWorld w, string name, Guid? personId, DateTimeOffset at)
    {
        var created = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>((await s.Lists.AddTodo(
            "TODO", new TodoCreateRequest("Todo for " + name, null, null, null, new AskedByRequest(name, personId)), default)).Result).Value);
        await w.EditRowAsync(created.Key, row => row.CreatedAt = at);
        return created.Key;
    }

    private static async Task CloseAsync(TodoSession s, string key, string state)
    {
        await s.Todos.PutTodoPlace(key, new TodoPlaceRequest(), default);
        await s.Todos.PutTodoState(key, new TodoStateRequest(state), default);
    }

    private static List<HeardNameDto> Ok(ActionResult<List<HeardNameDto>> result) =>
        Assert.IsType<List<HeardNameDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
}
