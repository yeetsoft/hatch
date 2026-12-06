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
        Assert.Empty(inboxFull.Tickets);
        Assert.Null(inboxFull.ClosedAt);

        var placedFull = dto.Open.Single(o => o.Key == placed.Key);
        Assert.False(placedFull.InInbox);
        Assert.Equal("2026-12-31", placedFull.DueAt);
        Assert.Equal(("Theo", (Guid?)null), (placedFull.AskedBy!.Name, placedFull.AskedBy.PersonId));
        Assert.Equal((ActorKind.Person, w.Joe.Id), (placedFull.Assignee!.Kind, placedFull.Assignee.Id));
        Assert.Equal("a note", Assert.Single(placedFull.Comments).Body);
        Assert.Equal(new TodoTicketDto(filed.Key, filed.Title, "Doing", false, false), Assert.Single(placedFull.Tickets));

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

        // A wait added, then removed.
        var other = await TicketAsync(w, mary, "Other");
        await WaitAsync(w, todo.Key, other.Key);
        var markWaitAdded = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark5, markWaitAdded);

        await UnwaitAsync(w, todo.Key, other.Key);
        var markWaitRemoved = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markWaitAdded, markWaitRemoved);

        // A ticket filed from the todo, then moved to another column.
        var fromTodo = await TicketAsync(w, mary, "From the todo");
        await FiledFromTodoAsync(w, todo.Key, fromTodo.Key);
        var markFiled = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markWaitRemoved, markFiled);

        mary.Time.Advance(TimeSpan.FromMinutes(1));
        await mary.Issues.MoveIssue(fromTodo.Key, new IssueMoveRequest(w.Doing.Id, null, null), default);
        var markMoved = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markFiled, markMoved);

        // A wait on a ticket of a board the caller cannot see, landing there.
        var hidden = await AddHiddenTicketAsync(w, 1, "Secret", w.Doing);
        await WaitAsync(w, todo.Key, hidden.Key);
        mary.Scope.Current = OnlyTheBoard(w);
        var markHiddenWait = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markMoved, markHiddenWait);

        await w.EditRowAsync(hidden.Key, row => { row.StatusId = w.Done.Id; row.UpdatedAt = TodoTestClock.Now + TimeSpan.FromHours(1); });
        var markHiddenLanded = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markHiddenWait, markHiddenLanded);
        mary.Scope.Current = VisibleProjects.Everything;

        // A named ticket deleted.
        await DeleteTicketAsync(w, fromTodo.Key);
        var markDeleted = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markHiddenLanded, markDeleted);

        mary.Time.Advance(TimeSpan.FromMinutes(1));
        await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest(TodoStates.Done), default);
        var mark6 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(markDeleted, mark6);

        // A closed todo passing out of the 28-day window.
        await w.EditRowAsync(todo.Key, row => row.ClosedAt = TodoTestClock.Now - TimeSpan.FromDays(ListFullRead.ClosedWindowDays + 1));
        var mark7 = Ok(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(mark6, mark7);
    }

    [Fact]
    public async Task ATodoNamesATicketBy_AFiledFromLink_ATicketFiledFromIt_OrAWait_AndOnlyTheWaitWaits()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var fromTicket = await TicketAsync(w, mary, "Filed into", w.Doing);
        var fromTodo = await TicketAsync(w, mary, "Filed from", w.Doing);
        var waited = await TicketAsync(w, mary, "Waited on", w.Doing);
        var one = await PlacedTodoAsync(mary, "One");
        var two = await PlacedTodoAsync(mary, "Two");
        var three = await PlacedTodoAsync(mary, "Three");
        await FileFromAsync(w, one, fromTicket.Key);
        await FiledFromTodoAsync(w, two, fromTodo.Key);
        await WaitAsync(w, three, waited.Key);

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal([new TodoTicketDto(fromTicket.Key, "Filed into", "Doing", false, false)], Of(dto, one));
        Assert.Equal([new TodoTicketDto(fromTodo.Key, "Filed from", "Doing", false, false)], Of(dto, two));
        Assert.Equal([new TodoTicketDto(waited.Key, "Waited on", "Doing", false, true)], Of(dto, three));
    }

    [Fact]
    public async Task ATicketBothFiledFromTheTodoAndWaitedOn_IsNamedOnce_AsAWait()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var ticket = await TicketAsync(w, mary, "Both", w.Doing);
        var todo = await PlacedTodoAsync(mary, "Sweep");
        await FileFromAsync(w, todo, ticket.Key);
        await FiledFromTodoAsync(w, todo, ticket.Key);
        await WaitAsync(w, todo, ticket.Key);

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal([new TodoTicketDto(ticket.Key, "Both", "Doing", false, true)], Of(dto, todo));
    }

    [Fact]
    public async Task ATicketHasLanded_InATerminalColumn_AndInADeferredOne_ButNotInAnOpenOne()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = await PlacedTodoAsync(mary, "Sweep");
        foreach (var (title, column) in new[] { ("Finished", w.Done), ("Shelved", w.Parked), ("Going", w.Doing) })
            await WaitAsync(w, todo, (await TicketAsync(w, mary, title, column)).Key);

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal(
            [("Going", "Doing", false), ("Finished", "Done", true), ("Shelved", "Parked", true)],
            Of(dto, todo).Select(t => (t.Title, t.Column, t.Landed)).ToList());
    }

    [Fact]
    public async Task TheTickets_AreOrdered_NotLandedFirst_ThenWaits_ThenTheOldest()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = await PlacedTodoAsync(mary, "Sweep");
        var landedWait = await TicketAsync(w, mary, "landed wait", w.Done);
        var openLink = await TicketAsync(w, mary, "open link", w.Doing);
        var openWait = await TicketAsync(w, mary, "open wait", w.Doing);
        var landedLink = await TicketAsync(w, mary, "landed link", w.Done);
        var laterOpenWait = await TicketAsync(w, mary, "later open wait", w.Doing);
        await WaitAsync(w, todo, laterOpenWait.Key);
        await WaitAsync(w, todo, openWait.Key);
        await WaitAsync(w, todo, landedWait.Key);
        await FiledFromTodoAsync(w, todo, openLink.Key);
        await FiledFromTodoAsync(w, todo, landedLink.Key);

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal(
            ["open wait", "later open wait", "open link", "landed wait", "landed link"],
            Of(dto, todo).Select(t => t.Title).ToList());
    }

    [Fact]
    public async Task ATicketOfABoardTheCallerCannotSee_IsABlankWait_OrNothingAtAll()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = await PlacedTodoAsync(mary, "Sweep");
        var visible = await TicketAsync(w, mary, "In sight", w.Doing);
        var hiddenWait = await AddHiddenTicketAsync(w, 1, "Secret wait", w.Done);
        var hiddenLink = await AddHiddenTicketAsync(w, 2, "Secret link", w.Doing);
        await WaitAsync(w, todo, visible.Key);
        await WaitAsync(w, todo, hiddenWait.Key);
        await EditFiledFromAsync(w, todo, hiddenLink.Id);
        mary.Scope.Current = OnlyTheBoard(w);

        var dto = Ok(await mary.Lists.GetListFull("TODO", default));

        Assert.Equal(
            [new TodoTicketDto(visible.Key, "In sight", "Doing", false, true), new TodoTicketDto("", "", "", true, true)],
            Of(dto, todo));

        var body = System.Text.Json.JsonSerializer.Serialize(dto);
        Assert.DoesNotContain(hiddenWait.Key, body);
        Assert.DoesNotContain(hiddenLink.Key, body);
        Assert.DoesNotContain("Secret", body);
    }

    [Fact]
    public async Task AClosedTodo_NamesItsTickets_AsAnOpenOneDoes()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var ticket = await TicketAsync(w, mary, "Follow up", w.Doing);
        var waited = await TicketAsync(w, mary, "Waited on", w.Done);
        var todo = await PlacedTodoAsync(mary, "Sweep");
        await FileFromAsync(w, todo, ticket.Key);
        await WaitAsync(w, todo, waited.Key);
        await mary.Todos.PutTodoState(todo, new TodoStateRequest(TodoStates.Done), default);

        var closed = Assert.Single(Ok(await mary.Lists.GetListFull("TODO", default)).Closed);

        Assert.Equal(
            [new TodoTicketDto(ticket.Key, "Follow up", "Doing", false, false), new TodoTicketDto(waited.Key, "Waited on", "Done", true, true)],
            closed.Tickets);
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

    /// <summary>Links a ticket to a todo the other way round: the ticket was filed from it.</summary>
    private static async Task FiledFromTodoAsync(TodoWorld w, string todoKey, string ticketKey)
    {
        var todoId = (await w.RowAsync(todoKey)).Id;
        await w.EditRowAsync(ticketKey, row => row.FiledFromId = todoId);
    }

    /// <summary>Points a todo's own filed-from at a ticket by id, for a ticket that has no key a caller can read.</summary>
    private static async Task EditFiledFromAsync(TodoWorld w, string todoKey, long ticketId) =>
        await w.EditRowAsync(todoKey, row => row.FiledFromId = ticketId);

    /// <summary>
    /// A dependency row saying the todo waits on the ticket. Written directly: the dependency route refuses a todo.
    /// </summary>
    private static async Task WaitAsync(TodoWorld w, string todoKey, string ticketKey)
    {
        var (todoId, ticketId) = ((await w.RowAsync(todoKey)).Id, (await w.RowAsync(ticketKey)).Id);
        await using var db = new HatchContext(w.Options);
        db.Dependencies.Add(new EfHatchIssueDependency { IssueId = todoId, DependsOnId = ticketId, CreatedBy = "test", CreatedAt = TodoTestClock.Now });
        await db.SaveChangesAsync();
    }

    private static async Task UnwaitAsync(TodoWorld w, string todoKey, string ticketKey)
    {
        var (todoId, ticketId) = ((await w.RowAsync(todoKey)).Id, (await w.RowAsync(ticketKey)).Id);
        await using var db = new HatchContext(w.Options);
        db.Dependencies.RemoveRange(await db.Dependencies.IgnoreQueryFilters().Where(d => d.IssueId == todoId && d.DependsOnId == ticketId).ToListAsync());
        await db.SaveChangesAsync();
    }

    private static async Task DeleteTicketAsync(TodoWorld w, string ticketKey)
    {
        var id = (await w.RowAsync(ticketKey)).Id;
        await using var db = new HatchContext(w.Options);
        db.Issues.Remove(await db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == id));
        await db.SaveChangesAsync();
    }

    /// <summary>A task on the board, moved to <paramref name="column"/> by a direct write where one is named.</summary>
    private static async Task<IssueDto> TicketAsync(TodoWorld w, TodoSession session, string title, EfHatchStatus? column = null)
    {
        var ticket = Filed(await session.Issues.CreateIssue(new IssueCreateRequest(w.Board.Id, "task", title, null, null, null, null), default));
        if (column is not null) await w.EditRowAsync(ticket.Key, row => row.StatusId = column.Id);
        return ticket;
    }

    private static async Task<string> PlacedTodoAsync(TodoSession session, string title)
    {
        var todo = Created(await session.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default));
        await session.Todos.PutTodoPlace(todo.Key, new TodoPlaceRequest(), default);
        return todo.Key;
    }

    /// <summary>An issue of a second board, which <see cref="OnlyTheBoard"/> leaves out of the caller's scope.</summary>
    private static async Task<(long Id, string Key)> AddHiddenTicketAsync(TodoWorld w, int number, string title, EfHatchStatus column)
    {
        await using var db = new HatchContext(w.Options);
        var board = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Key == "SEC");
        if (board is null)
        {
            board = new EfHatchProject { Key = "SEC", Name = "Secret", CreatedAt = TodoTestClock.Now, NextIssueNumber = 1 };
            db.Projects.Add(board);
            await db.SaveChangesAsync();
        }

        var issue = new EfHatchIssue
        {
            ProjectId = board.Id, Number = number, Type = "task", Title = title, StatusId = column.Id, Rank = 1000 * number,
            CreatedBy = "test", CreatedAt = TodoTestClock.Now, UpdatedAt = TodoTestClock.Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return (issue.Id, IssueKey.Format("SEC", number));
    }

    private static VisibleProjects OnlyTheBoard(TodoWorld w) => new(false, new HashSet<int> { w.Board.Id });

    private static IReadOnlyList<TodoTicketDto> Of(ListFullDto dto, string todoKey) =>
        dto.Open.Concat(dto.Closed).Single(t => t.Key == todoKey).Tickets;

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
