using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3055: <c>GET /lists/{key}/full</c>, built on <see cref="TodoWorld"/> and
/// <see cref="TodoSession"/> - the same ground <see cref="TodosControllerTests"/> runs on.
/// </summary>
public class ListFullReadTests
{
    [Fact]
    public async Task AMember_ReadsEveryPartOfTheList()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await w.AddListAsync("OTHER", w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var joe = await w.OpenAsync(w.Joe);

        // A todo of another list, so a leak would show up as an extra row below.
        await joe.Lists.AddTodo("OTHER", new TodoCreateRequest("Not this list", null, null, null), default);

        var inbox = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "Sweep", "a chore", null, null, new AskedByRequest("Mary", w.Mary.Id), new SourceRequest("meeting", "said it", "https://example.com/m")), default));

        var placed = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "Mop", null, "2026-12-31", new AssigneeRequest(ActorKind.Person, w.Joe.Id), new AskedByRequest("Theo", null)), default));
        await mary.Todos.PutTodoPlace(placed.Key, new TodoPlaceRequest(), default);
        await mary.Thread.AddComment(placed.Key, new CommentCreateRequest("a note"), default);

        var filed = Filed(await mary.Issues.CreateIssue(new IssueCreateRequest(w.Board.Id, "task", "Follow up", null, null, null, null), default));
        await mary.Issues.MoveIssue(filed.Key, new IssueMoveRequest(w.Doing.Id, null, null), default);
        await FileFromAsync(w, placed.Key, filed.Key);

        var closedDone = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Done chore", null, null, null), default));
        await mary.Todos.PutTodoPlace(closedDone.Key, new TodoPlaceRequest(), default);
        await mary.Todos.PutTodoState(closedDone.Key, new TodoStateRequest(TodoStates.Done), default);

        var closedDropped = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Dropped chore", null, null, null), default));
        await mary.Todos.PutTodoPlace(closedDropped.Key, new TodoPlaceRequest(), default);
        await mary.Todos.PutTodoState(closedDropped.Key, new TodoStateRequest(TodoStates.Dropped), default);

        await mary.Lists.PutToday("TODO", new TodoTodayRequest(placed.Key), default);

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal(("TODO", "TODO"), (dto.Key, dto.Name));
        Assert.Equal(2, dto.Members.Count);
        Assert.Contains(dto.Members, m => m.PersonId == w.Mary.Id && m.Role == ProjectMemberRole.Owner);
        Assert.Contains(dto.Members, m => m.PersonId == w.Joe.Id && m.Role == ProjectMemberRole.Member);
        Assert.Equal(placed.Key, dto.TodayAfterKey);
        Assert.Equal(["Mary", "Theo"], dto.AskedByNames);

        Assert.Equal([inbox.Key, placed.Key], dto.Open.Select(o => o.Key).ToList());

        var inboxFull = dto.Open.Single(o => o.Key == inbox.Key);
        Assert.True(inboxFull.InInbox);
        Assert.Equal(TodoStates.Open, inboxFull.State);
        Assert.Equal(("Mary", (Guid?)w.Mary.Id), (inboxFull.AskedBy!.Name, inboxFull.AskedBy.PersonId));
        Assert.Equal(("meeting", "said it", "https://example.com/m"), (inboxFull.Source!.Kind, inboxFull.Source.Quote, inboxFull.Source.Link));
        Assert.Null(inboxFull.DueAt);
        Assert.Null(inboxFull.Assignee);
        Assert.Empty(inboxFull.Comments);
        Assert.Contains(inboxFull.Events, e => e.Kind == EfHatchIssueEvent.Created);
        Assert.Null(inboxFull.LinkedTicket);
        Assert.Null(inboxFull.ClosedAt);

        var placedFull = dto.Open.Single(o => o.Key == placed.Key);
        Assert.False(placedFull.InInbox);
        Assert.Equal("2026-12-31", placedFull.DueAt);
        Assert.Equal(("Theo", (Guid?)null), (placedFull.AskedBy!.Name, placedFull.AskedBy.PersonId));
        Assert.Equal((ActorKind.Person, w.Joe.Id), (placedFull.Assignee!.Kind, placedFull.Assignee.Id));
        Assert.Equal("a note", Assert.Single(placedFull.Comments).Body);
        Assert.Equal((filed.Key, filed.Title, "Doing"), (placedFull.LinkedTicket!.Key, placedFull.LinkedTicket.Title, placedFull.LinkedTicket.Column));

        Assert.Equal([closedDropped.Key, closedDone.Key], dto.Closed.Select(c => c.Key).ToList());

        var doneFull = dto.Closed.Single(c => c.Key == closedDone.Key);
        Assert.Equal(TodoStates.Done, doneFull.State);
        Assert.NotNull(doneFull.ClosedAt);

        var droppedFull = dto.Closed.Single(c => c.Key == closedDropped.Key);
        Assert.Equal(TodoStates.Dropped, droppedFull.State);
        Assert.Null(droppedFull.ClosedAt);

        Assert.False(string.IsNullOrEmpty(dto.Mark));
        Assert.Equal(TodoTestClock.Now, dto.AsOf);
    }

    [Fact]
    public async Task ANonMember_AKeyNoListHas_AndABadKey_Are404()
    {
        var w = await TodoWorld.NewAsync();
        var joe = await w.OpenAsync(w.Joe);

        Assert.IsType<NotFoundResult>(await joe.Lists.GetListFull("TODO", default));
        Assert.IsType<NotFoundResult>(await joe.Lists.GetListFull("ZZZZZ", default));

        var key = await w.OpenKeyAsync();
        Assert.IsType<NotFoundResult>(await key.Lists.GetListFull("TODO", default));
    }

    [Fact]
    public async Task AnUnchangedList_Answers304WithNoBody_OnTheSameMark()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var first = await mary.Lists.GetListFull("TODO", default);
        var dto = Ok(first);
        var etag = Etag(mary);
        Assert.False(string.IsNullOrEmpty(etag));
        Assert.Equal($"\"{dto.Mark}\"", etag);

        mary.Lists.ControllerContext.HttpContext.Request.Headers.IfNoneMatch = etag;
        var second = await mary.Lists.GetListFull("TODO", default);

        var status = Assert.IsType<StatusCodeResult>(second);
        Assert.Equal(StatusCodes.Status304NotModified, status.StatusCode);
    }

    [Fact]
    public async Task EachKindOfChangeTheBriefNames_MovesTheMark()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        await mary.Todos.PutTodoPlace(todo.Key, new TodoPlaceRequest(), default);

        var filed = Filed(await mary.Issues.CreateIssue(new IssueCreateRequest(w.Board.Id, "task", "Follow up", null, null, null, null), default));
        await FileFromAsync(w, todo.Key, filed.Key);

        var mark0 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;

        await mary.Issues.PatchIssue(todo.Key, new IssuePatchRequest(
            Title: "Sweep the hall", Description: null, Type: null, StatusId: null, ParentKey: null, ReadyAt: null,
            DueAt: null, PullRequestUrl: null, ProjectId: null, MoveDescendants: null), default);
        var mark1 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark0, mark1);

        await mary.Thread.AddComment(todo.Key, new CommentCreateRequest("a note"), default);
        var mark2 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark1, mark2);

        await mary.Lists.PutMember("TODO", w.Admin.Id, new ProjectMemberWriteRequest(ProjectMemberRole.Member), default);
        var mark3 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark2, mark3);

        await mary.Lists.PutToday("TODO", new TodoTodayRequest(todo.Key), default);
        var mark4 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark3, mark4);

        // The clock has to move for a column change to show up in a linked ticket's updated time.
        mary.Time.Advance(TimeSpan.FromMinutes(1));
        await mary.Issues.MoveIssue(filed.Key, new IssueMoveRequest(w.Doing.Id, null, null), default);
        var mark5 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark4, mark5);

        mary.Time.Advance(TimeSpan.FromMinutes(1));
        await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest(TodoStates.Done), default);
        var mark6 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark5, mark6);

        // A closed todo passing out of the 28-day window.
        await w.EditRowAsync(todo.Key, row => row.ClosedAt = TodoTestClock.Now - TimeSpan.FromDays(ListFullRead.ClosedWindowDays + 1));
        var mark7 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark6, mark7);
    }

    [Fact]
    public async Task ReRankingAPlacedTodo_MovesTheMark_SoAPhoneIsNotAnswered304WithTheOldOrder()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("First", null, null, null), default));
        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Second", null, null, null), default));
        await mary.Todos.PutTodoPlace(first.Key, new TodoPlaceRequest(), default);
        await mary.Todos.PutTodoPlace(second.Key, new TodoPlaceRequest(AfterKey: first.Key), default);
        var before = Ok(await mary.Lists.GetListFull("TODO", default));
        Assert.Equal([first.Key, second.Key], before.Open.Select(t => t.Key));

        // A todo already placed is only re-ranked: no event, and no updated time.
        await mary.Todos.PutTodoPlace(second.Key, new TodoPlaceRequest(BeforeKey: first.Key), default);
        var after = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal([second.Key, first.Key], after.Open.Select(t => t.Key));
        Assert.NotEqual(before.Mark, after.Mark);
    }

    [Fact]
    public async Task AToDoClosedTooLongAgo_IsLeftOutOfClosed()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var recent = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Recent", null, null, null), default));
        await mary.Todos.PutTodoPlace(recent.Key, new TodoPlaceRequest(), default);
        await mary.Todos.PutTodoState(recent.Key, new TodoStateRequest(TodoStates.Done), default);

        var staleDone = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Stale done", null, null, null), default));
        await mary.Todos.PutTodoPlace(staleDone.Key, new TodoPlaceRequest(), default);
        await mary.Todos.PutTodoState(staleDone.Key, new TodoStateRequest(TodoStates.Done), default);
        await w.EditRowAsync(staleDone.Key, row => row.ClosedAt = TodoTestClock.Now - TimeSpan.FromDays(ListFullRead.ClosedWindowDays + 1));

        var staleDropped = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Stale dropped", null, null, null), default));
        await mary.Todos.PutTodoPlace(staleDropped.Key, new TodoPlaceRequest(), default);
        await mary.Todos.PutTodoState(staleDropped.Key, new TodoStateRequest(TodoStates.Dropped), default);
        await BackdateStatusChangedAsync(w, staleDropped.Key, TodoTestClock.Now - TimeSpan.FromDays(ListFullRead.ClosedWindowDays + 1));

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal([recent.Key], dto.Closed.Select(c => c.Key).ToList());
    }

    /// <summary>
    /// Links a todo to a ticket as <c>FileTodoChange</c> would, without going through the change
    /// queue's JSON shape: a direct write of the one field it sets.
    /// </summary>
    private static async Task FileFromAsync(TodoWorld w, string todoKey, string ticketKey)
    {
        var ticketId = (await w.RowAsync(ticketKey)).Id;
        await w.EditRowAsync(todoKey, row => row.FiledFromId = ticketId);
    }

    private static async Task BackdateStatusChangedAsync(TodoWorld w, string key, DateTimeOffset at)
    {
        var row = await w.RowAsync(key);
        await using var db = new HatchContext(w.Options);
        var change = await db.IssueEvents.IgnoreQueryFilters().SingleAsync(e => e.IssueId == row.Id && e.Kind == EfHatchIssueEvent.StatusChanged);
        change.At = at;
        await db.SaveChangesAsync();
    }

    private static string Etag(TodoSession session) => session.Lists.ControllerContext.HttpContext.Response.Headers.ETag.ToString();

    private static ListFullDto Ok(IActionResult result) =>
        Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(result).Value);

    private static IssueDto Created(ActionResult<IssueDto> result) =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(result.Result).Value);

    private static IssueDto Filed(ActionResult<IssueDto> result) =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);
}
