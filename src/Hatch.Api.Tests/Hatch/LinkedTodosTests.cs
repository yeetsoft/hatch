using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The todos a ticket's own read carries, and the todo a ticket never names anywhere else. The same answers
/// held across the whole wire, for every kind of reader, are in <see cref="LinkedTodosHostTests"/>, which needs a database.
/// </summary>
public class LinkedTodosTests
{
    private static IssueDto Ok(ActionResult<IssueDto> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected the issue, got {result.Result}");

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) => TodoChangesControllerTests.Send(s.Changes, changes);

    private static object File(Guid id, object todo) =>
        new Dictionary<string, object?> { ["id"] = id, ["kind"] = "file", ["todo"] = todo, ["project"] = "AER", ["type"] = "story" };

    private static async Task AddTodoAsync(TodoSession s, string list, string title, string? from = null) =>
        Assert.IsType<CreatedResult>((await s.Lists.AddTodo(list, new TodoCreateRequest(title, null, null, null, FiledFromKey: from), default)).Result);

    private static async Task<IssueDto> ReadAsync(TodoSession s, string key) => Ok(await s.Issues.GetIssue(key, default));

    // ---- Each link, alone ----

    [Fact]
    public async Task ATodoMadeFromTheTicket_ReadsAsPulledIn()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate", from: "AER-1");

        var read = await ReadAsync(mary, "AER-1");

        var todo = Assert.Single(read.Todos);
        Assert.Equal(new LinkedTodoDto("TODO-1", "Mend the gate", TodoStates.Open, "TODO", "TODO", [TodoLinkNames.PulledIn]), todo, new LinkedTodoComparer());
    }

    [Fact]
    public async Task ATicketFiledFromATodo_ReadsTheTodoAsFiled_AndNamesItNowhereElse()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate");
        Assert.Equal("written", Assert.Single(await Send(mary, File(Guid.NewGuid(), "TODO-1"))).Outcome);

        var read = await ReadAsync(await w.OpenAsync(w.Mary), "AER-2");

        var todo = Assert.Single(read.Todos);
        Assert.Equal("TODO-1", todo.Key);
        Assert.Equal([TodoLinkNames.Filed], todo.Links);

        // The key fields never name a todo, a member's read included.
        Assert.Null(read.FiledFromKey);
        Assert.Empty(read.FiledKeys);
        Assert.Empty(read.DependsOnKeys);
        Assert.Empty(read.DependentKeys);
    }

    [Fact]
    public async Task ATodoThatWaitsOnTheTicket_ReadsAsWaits_AndTheTicketNamesItInNoKeyField()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate");
        Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));

        var read = await ReadAsync(mary, "AER-1");

        var todo = Assert.Single(read.Todos);
        Assert.Equal("TODO-1", todo.Key);
        Assert.Equal([TodoLinkNames.Waits], todo.Links);
        Assert.Empty(read.DependentKeys);
        Assert.Empty(read.DependsOnKeys);
    }

    [Fact]
    public async Task ATodoThatIsTwoLinks_IsOneEntry_WithEachLinkInOrder()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate", from: "AER-1");
        Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));

        var both = Assert.Single((await ReadAsync(mary, "AER-1")).Todos);
        Assert.Equal([TodoLinkNames.PulledIn, TodoLinkNames.Waits], both.Links);

        // A todo hatched into a ticket and then waiting on it is filed and waits.
        await AddTodoAsync(mary, "TODO", "Paint the door");
        Assert.Equal("written", Assert.Single(await Send(await w.OpenAsync(w.Mary), File(Guid.NewGuid(), "TODO-2"))).Outcome);
        // The queue files into the leftmost column, which here is parked, and a todo cannot wait on a ticket that has landed.
        await w.EditRowAsync("AER-2", i => i.StatusId = w.Inbox.Id);
        Ok(await mary.Waits.PutWait("TODO-2", "AER-2", default));

        var hatched = Assert.Single((await ReadAsync(await w.OpenAsync(w.Mary), "AER-2")).Todos);
        Assert.Equal("TODO-2", hatched.Key);
        Assert.Equal([TodoLinkNames.Filed, TodoLinkNames.Waits], hatched.Links);
    }

    // ---- State and order ----

    [Fact]
    public async Task EachTodoReadsItsState_AndTheOpenOnesComeFirst_ThenByListKeyAndNumber()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("AAA", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "closed one", from: "AER-1");   // TODO-1
        await AddTodoAsync(mary, "TODO", "open one", from: "AER-1");     // TODO-2
        await AddTodoAsync(mary, "TODO", "dropped one", from: "AER-1");  // TODO-3
        await AddTodoAsync(mary, "AAA", "other list", from: "AER-1");    // AAA-1
        await w.CloseAsync("TODO-1");
        await w.EditRowAsync("TODO-3", i => i.StatusId = w.Parked.Id);

        var read = await ReadAsync(mary, "AER-1");

        Assert.Equal(
            [("AAA-1", TodoStates.Open), ("TODO-2", TodoStates.Open), ("TODO-1", TodoStates.Done), ("TODO-3", TodoStates.Dropped)],
            read.Todos.Select(t => (t.Key, t.State)));
        Assert.Equal(["AAA", "TODO", "TODO", "TODO"], read.Todos.Select(t => t.ListKey));
    }

    // ---- Who is told ----

    [Fact]
    public async Task ATicketThatIsATodo_ReadsNone()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate", from: "AER-1");
        Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));

        Assert.Empty((await ReadAsync(mary, "TODO-1")).Todos);
    }

    [Fact]
    public async Task AReaderWhoIsNotLetThroughToTheList_ReadsNone_AMemberOfNoListAndASessionWithNoListsAlike()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate", from: "AER-1");
        Ok(await mary.Waits.PutWait("TODO-1", "AER-1", default));
        Assert.Single((await ReadAsync(mary, "AER-1")).Todos); // the control

        Assert.Empty((await ReadAsync(await w.OpenAsync(w.Admin), "AER-1")).Todos);
        Assert.Empty((await ReadAsync(w.Open(w.Joe), "AER-1")).Todos);
        Assert.Empty((await ReadAsync(w.Open(w.Mary), "AER-1")).Todos); // not yet let through
        Assert.Empty((await ReadAsync(await w.OpenKeyAsync(), "AER-1")).Todos); // a key is no member
    }

    [Fact]
    public async Task WithPeckOff_AMemberReadsNone()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate", from: "AER-1");
        Assert.Single((await ReadAsync(mary, "AER-1")).Todos);

        mary.Scope.PeckOn = false;

        Assert.Empty((await ReadAsync(mary, "AER-1")).Todos);
    }

    // ---- What a todo's own read still says ----

    [Fact]
    public async Task ATodosOwnRead_StillSaysWhatItWaitsOn_AndWhereItWasPulledFrom()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "TODO", "Mend the gate", from: "AER-1");
        await w.AddBoardIssuesAsync((2, 2000));
        Ok(await mary.Waits.PutWait("TODO-1", "AER-2", default));

        var todo = await ReadAsync(mary, "TODO-1");

        Assert.Equal("AER-1", todo.FiledFromKey);
        Assert.Equal(["AER-2"], todo.DependsOnKeys);
    }

    private sealed class LinkedTodoComparer : IEqualityComparer<LinkedTodoDto>
    {
        public bool Equals(LinkedTodoDto? x, LinkedTodoDto? y) =>
            x is not null && y is not null
            && (x.Key, x.Title, x.State, x.ListKey, x.ListName) == (y.Key, y.Title, y.State, y.ListKey, y.ListName)
            && x.Links.SequenceEqual(y.Links);

        public int GetHashCode(LinkedTodoDto obj) => obj.Key.GetHashCode();
    }
}
