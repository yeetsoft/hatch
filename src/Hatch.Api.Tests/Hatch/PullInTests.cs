using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Pulling a board issue in to a list: <c>POST /api/lists/{key}/todos</c> with <c>filedFromKey</c>. The todo is made
/// filed from the issue, in the caller's list, and the issue is only read - what a person outside the list, an admin
/// outside it and a key then read of the issue holds no trace of the todo.
/// </summary>
public class PullInTests
{
    [Fact]
    public async Task APulledInTodo_IsFiledFromTheIssue_InTheInbox_AndTheCallers_AndNamesTheIssue()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Tell Sam it shipped", null, null, null, FiledFromKey: w.BoardIssueKey), default));

        Assert.Equal(w.BoardIssueKey, todo.FiledFromKey);
        Assert.Equal("todo", todo.Type);
        Assert.Equal(w.Mary.Id, todo.Assignee!.Id);
        Assert.Equal(w.Mary.Id, (await w.RowAsync(todo.Key)).AssigneePersonId);
        Assert.NotNull((await w.RowAsync(todo.Key)).InboxAt);
        Assert.Equal((await w.RowAsync(w.BoardIssueKey)).Id, (await w.RowAsync(todo.Key)).FiledFromId);

        // It does not wait on the ticket, so nothing folds it away.
        Assert.Empty(await DependencyEdgesAsync(w));
        Assert.Empty(todo.DependsOnKeys);

        var events = await w.EventsAsync(todo.Key);
        Assert.Equal([EfHatchIssueEvent.Created, EfHatchIssueEvent.AssigneeChanged], events.Select(e => e.Kind));
        Assert.DoesNotContain(w.BoardIssueKey, events[0].Payload);
    }

    [Fact]
    public async Task PullingIn_WritesNothingOnTheIssue()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = await w.RowAsync(w.BoardIssueKey);
        var eventsBefore = (await w.EventsAsync(w.BoardIssueKey)).Count;
        mary.Time.Advance(TimeSpan.FromHours(3));

        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Follow up", null, null, null, FiledFromKey: w.BoardIssueKey), default));

        var after = await w.RowAsync(w.BoardIssueKey);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(eventsBefore, (await w.EventsAsync(w.BoardIssueKey)).Count);
    }

    [Fact]
    public async Task APulledInTodo_GivenNoOneElse_IsTheCallersOnly_WhenTheCallerIsAPerson()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        // A todo not pulled in stays unassigned, as it always has.
        var plain = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Plain", null, null, null), default));
        Assert.Null(plain.Assignee);

        // Who is named is who gets it: the person pulling in does not override.
        var named = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Named", null, null,
            new AssigneeRequest(ActorKind.Person, w.Joe.Id), FiledFromKey: w.BoardIssueKey), default));
        Assert.Equal(w.Joe.Id, named.Assignee!.Id);
    }

    [Fact]
    public async Task APullIn_ThatNamesATodo_AAList_OrNothing_IsRefused_AndWritesNothing()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var existing = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("First", null, null, null), default));
        var count = await w.CountIssuesAsync("TODO");

        foreach (var named in new[] { existing.Key, "TODO", "AER-99", "nonsense" })
        {
            var answer = await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Nope", null, null, null, FiledFromKey: named), default);
            var refusal = Assert.IsType<BadRequestObjectResult>(answer.Result).Value!.ToString();
            Assert.Equal(named == "nonsense" || named == "TODO" ? $"\"{named}\" is not an issue key" : $"there is no {named}", refusal);
        }

        Assert.Equal(count, await w.CountIssuesAsync("TODO"));
        Assert.Equal(2, (await w.ProjectAsync("TODO")).NextIssueNumber);
    }

    [Fact]
    public async Task ThePatchStillRefuses_ToFileATodoFromAnIssue()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, null), default));

        var answer = await mary.Issues.PatchIssue(todo.Key, new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, FiledFromKey: w.BoardIssueKey), default);

        Assert.Equal("a todo is not filed from another issue", Assert.IsType<BadRequestObjectResult>(answer.Result).Value);
        Assert.Null((await w.RowAsync(todo.Key)).FiledFromId);
    }

    [Fact]
    public async Task TheSameIssuePulledInTwice_MakesTwoTodos()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var one = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Once", null, null, null, FiledFromKey: w.BoardIssueKey), default));
        var two = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Twice", null, null, null, FiledFromKey: w.BoardIssueKey), default));

        Assert.NotEqual(one.Key, two.Key);
        Assert.Equal((w.BoardIssueKey, w.BoardIssueKey), (one.FiledFromKey, two.FiledFromKey));
    }

    [Fact]
    public async Task AClosedIssue_CanBePulledIn()
    {
        var w = await TodoWorld.NewAsync();
        await using (var db = new HatchContext(w.Options))
        {
            (await db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Number == 1 && i.ProjectId == w.Board.Id)).StatusId = w.Done.Id;
            await db.SaveChangesAsync();
        }
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Tell them", null, null, null, FiledFromKey: w.BoardIssueKey), default));

        Assert.Equal(w.BoardIssueKey, todo.FiledFromKey);
    }

    [Fact]
    public async Task TheIssue_ReadByAMemberOfTheList_NamesNoTodo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Follow up", null, null, null, FiledFromKey: w.BoardIssueKey), default));

        var issue = Value(await mary.Issues.GetIssue(w.BoardIssueKey, default));
        Assert.Empty(issue.FiledKeys);

        // The filter that lists what an issue was filed into does not answer it either, though the member can see their todo.
        Assert.Empty(Value(await mary.Issues.SearchIssues(null, null, null, null, null, null, w.BoardIssueKey, default)));
    }

    [Fact]
    public async Task TheIssue_ReadBy_APersonOutsideTheList_AnAdminOutsideIt_AndAKey_HoldsNoTraceOfTheTodo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Follow up", null, null, null, FiledFromKey: w.BoardIssueKey), default));

        var outside = new Dictionary<string, TodoSession>
        {
            ["a person outside the list"] = await w.OpenAsync(w.Joe),
            ["an admin outside it"] = await w.OpenAsync(w.Admin),
            ["a key"] = await w.OpenKeyAsync(),
        };

        foreach (var (who, session) in outside)
        {
            var issue = Json(Value(await session.Issues.GetIssue(w.BoardIssueKey, default)));
            var events = Json(Value(await session.Thread.GetEvents(w.BoardIssueKey, default)));
            var filed = Json(Value(await session.Issues.SearchIssues(null, null, null, null, null, null, w.BoardIssueKey, default)));
            // Nobody outside the list can ask after the todo: it reads as absent, as a key that was never made does.
            var asked = Assert.IsType<BadRequestObjectResult>((await session.Issues.SearchIssues(null, null, null, null, null, null, todo.Key, default)).Result);
            Assert.Equal($"there is no {todo.Key}", asked.Value);

            foreach (var (read, text) in new[] { ("the issue", issue), ("its events", events), ("its filed-from search", filed) })
            {
                Assert.True(!text.Contains(todo.Key, StringComparison.Ordinal), $"{read}, read by {who}, names the todo {todo.Key}");
                Assert.True(!text.Contains("TODO-", StringComparison.Ordinal), $"{read}, read by {who}, names the list");
            }

            Assert.Equal("[]", filed);
            Assert.Equal("[]", Json(Value(await session.Issues.GetIssue(w.BoardIssueKey, default)).FiledKeys));
        }
    }

    private static async Task<List<EfHatchIssueDependency>> DependencyEdgesAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        return await db.Dependencies.IgnoreQueryFilters().ToListAsync();
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    private static IssueDto Created(ActionResult<IssueDto> result) =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(result.Result).Value);
}
