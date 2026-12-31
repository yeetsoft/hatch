using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A todo: added to a list by a member, read and edited by every member, and nothing to anybody
/// else. Every case runs the way a request does - the lists the caller is a member of are let
/// through first, as <see cref="TakesListsAttribute"/> asks, and then the action runs.
/// </summary>
public class TodosControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    // ---- The type ----

    [Fact]
    public void ATodo_IsAnIssueType_ThatTakesNoParent_AndNoTypeTakesIt()
    {
        Assert.Contains("todo", EfHatchIssue.Types);
        Assert.DoesNotContain("todo", EfHatchIssue.BoardTypes);
        Assert.True(EfHatchIssue.IsValidType("todo"));
        Assert.False(EfHatchIssue.IsBoardType("todo"));

        Assert.Empty(EfHatchIssue.LegalParentTypes["todo"]);
        Assert.All(EfHatchIssue.LegalParentTypes, entry => Assert.DoesNotContain("todo", entry.Value));
    }

    [Fact]
    public void APlaybookOfEveryBoardType_StillReadsAsAnyType()
    {
        Assert.Equal("", EfHatchPlaybook.NormalizeTypes(EfHatchIssue.BoardTypes));
        Assert.Equal("story,task", EfHatchPlaybook.NormalizeTypes(["task", "story"]));
    }

    // ---- Adding one ----

    [Fact]
    public async Task AMember_AddsATodo_ThatTakesTheListsNextNumber_AndStandsInTheLeftmostOpenColumn()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var first = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("  Buy milk ", "From the shop", "2026-12-24", null), default));
        var second = Created(await mary.Lists.AddTodo("todo", new TodoCreateRequest("Post the card", null, null, null), default));

        Assert.Equal(("TODO-1", "todo", "Buy milk", "From the shop", "2026-12-24"), (first.Key, first.Type, first.Title, first.Description, first.DueAt));
        Assert.Equal("TODO-2", second.Key);
        Assert.Equal(w.Inbox.Id, first.StatusId);
        Assert.Equal(w.Inbox.Id, second.StatusId);
        Assert.True(second.Rank > first.Rank, "the second todo goes to the bottom of the column");
        Assert.Null(first.ParentKey);

        var row = await w.RowAsync("TODO-1");
        Assert.Equal(("Mary", ActorKind.Person), (row.DescriptionWrittenBy, row.DescriptionWrittenByKind));
        Assert.Equal(string.Empty, row.Specification);

        var events = Value(await mary.Thread.GetEvents("TODO-1", default));
        var created = Assert.Single(events);
        Assert.Equal((EfHatchIssueEvent.Created, "Mary"), (created.Kind, created.Actor));
        Assert.Equal("todo", created.Payload!.Value.GetProperty("type").GetString());
        Assert.Equal(3, (await w.ProjectAsync("TODO")).NextIssueNumber);
    }

    [Fact]
    public async Task ATodo_GivenAMemberAtBirth_NamesThemAndWritesTheEvent()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, new AssigneeRequest(ActorKind.Person, w.Joe.Id)), default));

        Assert.Equal(("Joe", ActorKind.Person), (todo.Assignee!.Name, todo.Assignee.Kind));
        var kinds = Value(await mary.Thread.GetEvents(todo.Key, default)).Select(e => e.Kind).Order().ToList();
        Assert.Equal([EfHatchIssueEvent.AssigneeChanged, EfHatchIssueEvent.Created], kinds);
    }

    [Fact]
    public async Task ATodo_StandsInTheLeftmostColumn_ThatIsNeitherDeferredNorDone()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        // "Parked" is deferred and sorts first, "Done" is terminal: neither is where a todo is born.
        Assert.Equal(w.Inbox.Id, todo.StatusId);
        Assert.NotEqual(w.Parked.Id, todo.StatusId);
    }

    [Theory]
    [InlineData(null, "a todo needs a title")]
    [InlineData("   ", "a todo needs a title")]
    public async Task ATodoWithNoTitle_IsRefused(string? title, string sentence)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var result = await mary.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Equal(1, (await w.ProjectAsync("TODO")).NextIssueNumber);
    }

    [Fact]
    public async Task ATodoWithABadDate_OrALongTitle_OrAKeyOrAStrangerForAnAssignee_IsRefusedAndNothingIsMinted()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        Assert.Contains("dueAt", Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, "someday", null), default)));
        Assert.Contains("at most", Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(new string('t', EfHatchIssue.MaxTitleLength + 1), null, null, null), default)));
        Assert.Contains("not to a key", Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, new AssigneeRequest(ActorKind.Key, w.AKey.Id)), default)));
        Assert.Contains("not on it", Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, new AssigneeRequest(ActorKind.Person, w.Joe.Id)), default)));
        Assert.Contains("no such person", Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, new AssigneeRequest(ActorKind.Person, Guid.NewGuid())), default)));
        Assert.Equal(1, (await w.ProjectAsync("TODO")).NextIssueNumber);
    }

    [Fact]
    public async Task APlainMember_AddsATodoToo()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        var todo = Created(await joe.Lists.AddTodo("TODO", new TodoCreateRequest("Joe's own", null, null, null), default));

        Assert.Equal("TODO-1", todo.Key);
        Assert.Equal("Joe", Value(await joe.Thread.GetEvents(todo.Key, default)).Single().Actor);
    }

    // ---- Made no other way ----

    [Fact]
    public async Task ATodo_IsRefusedByTheRoutesThatFileIssues_WithASentence()
    {
        var w = await TodoWorld.NewAsync();
        var mary = w.Open(w.Mary);

        var created = await mary.Issues.CreateIssue(new IssueCreateRequest(w.Board.Id, "todo", "sneaky", null, null, null, null), default);
        var named = Assert.IsType<BadRequestObjectResult>(created.Result);
        Assert.Equal(IssuesController.TodoIsAddedToAList, named.Value);
        Assert.Contains("POST /api/lists/{key}/todos", (string)named.Value!);

        var bulk = await mary.Issues.BulkEdit(new IssueBulkEditRequest([w.BoardIssueKey], Type: "todo"), default);
        Assert.Equal(IssuesController.TodoIsAddedToAList, Assert.IsType<BadRequestObjectResult>(bulk.Result).Value);

        var search = await mary.Issues.SearchIssues(null, "todo", null, null, null, null, null, default);
        Assert.Contains("not \"todo\"", Assert.IsType<BadRequestObjectResult>(search.Result).Value!.ToString());
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task ATodo_TakesNoCategory_ByTheEditOrInBulk()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, null), default));

        var patch = await mary.Issues.PatchIssue(todo.Key, new IssuePatchRequest("renamed", null, null, null, null, null, null, null, null, null, Category: "bug"), default);
        var bulk = Value(await mary.Issues.BulkEdit(new IssueBulkEditRequest([todo.Key], Category: "bug"), default));

        Assert.Equal("a todo has no category", Assert.IsType<BadRequestObjectResult>(patch.Result).Value);
        Assert.Equal("a todo has no category", Assert.Single(bulk.Failures).Reason);
        Assert.Empty(bulk.Changed);
        var row = await w.RowAsync(todo.Key);
        Assert.Equal(("t", Categories.None), (row.Title, row.Category));
    }

    [Fact]
    public async Task AListsId_IsNoProjectToFileAnIssueOn()
    {
        var w = await TodoWorld.NewAsync();
        var mary = w.Open(w.Mary);

        var created = await mary.Issues.CreateIssue(new IssueCreateRequest((await w.ProjectAsync("TODO")).Id, "story", "into a list", null, null, null, null), default);

        Assert.IsType<NotFoundResult>(created.Result);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task NoIssueCanBeRetypedToATodo_OrHangUnderOne()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, null), default));

        var retype = await mary.Issues.PatchIssue(w.BoardIssueKey, new IssuePatchRequest(null, null, "todo", null, null, null, null, null, null, null), default);
        Assert.Equal(IssuesController.TodoIsAddedToAList, Assert.IsType<BadRequestObjectResult>(retype.Result).Value);

        // This route takes lists, so a member's todo is in view - and is still no parent, by name.
        var hang = await mary.Issues.PatchIssue(w.BoardIssueKey, new IssuePatchRequest(null, null, null, null, todo.Key, null, null, null, null, null), default);
        Assert.Equal("a story hangs under a work ticket or an epic or a reflection, not a todo", Assert.IsType<BadRequestObjectResult>(hang.Result).Value);

        // Nor is it the issue one was filed from, and a list is no project to move an issue to.
        var from = await mary.Issues.PatchIssue(w.BoardIssueKey, new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, FiledFromKey: todo.Key), default);
        Assert.Equal($"there is no {todo.Key}", Assert.IsType<BadRequestObjectResult>(from.Result).Value);
        var listId = (await w.ProjectAsync("TODO")).Id;
        var move = await mary.Issues.PatchIssue(w.BoardIssueKey, new IssuePatchRequest(null, null, null, null, null, null, null, null, listId, null), default);
        Assert.Equal($"there is no project {listId}", Assert.IsType<BadRequestObjectResult>(move.Result).Value);
        Assert.Equal(w.Board.Id, (await w.RowAsync(w.BoardIssueKey)).ProjectId);
        Assert.Null((await w.RowAsync(w.BoardIssueKey)).FiledFromId);
        Assert.Equal("story", (await w.RowAsync(w.BoardIssueKey)).Type);
        Assert.Null((await w.RowAsync(w.BoardIssueKey)).ParentId);
    }

    // ---- Reading the open ones ----

    [Fact]
    public async Task TheOpenTodos_AreAnsweredInRankOrder_AndADoneOneIsLeftOut()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var a = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null), default));
        var b = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("b", null, null, null), default));
        var c = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("c", null, null, null), default));

        // Placed, re-ranked by hand, and one closed: only the order and the open ones are the read's.
        await w.PlaceAllAsync(a.Key, b.Key, c.Key);
        await w.RerankAsync(c.Key, 1);
        await w.RerankAsync(a.Key, 2);
        await w.CloseAsync(b.Key);

        var cards = Value(await (await w.OpenAsync(w.Joe)).Lists.GetTodos("TODO", default)).Ranked;

        Assert.Equal([c.Key, a.Key], cards.Select(card => card.Key));
        Assert.All(cards, card => Assert.Equal("todo", card.Type));
    }

    [Fact]
    public async Task TheOpenTodos_OfAnotherList_AreNotThisLists()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("TWO", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        await mary.Lists.AddTodo("TODO", new TodoCreateRequest("one", null, null, null), default);
        await mary.Lists.AddTodo("TWO", new TodoCreateRequest("two", null, null, null), default);

        Assert.Equal(["TODO-1"], Value(await mary.Lists.GetTodos("TODO", default)).Inbox.Select(c => c.Key));
        Assert.Equal(["TWO-1"], Value(await mary.Lists.GetTodos("two", default)).Inbox.Select(c => c.Key));
        Assert.Empty(Value(await mary.Lists.GetTodos("TODO", default)).Ranked);
    }

    // ---- What a member does with one ----

    [Fact]
    public async Task EveryMember_ReadsEditsCommentsAndGivesATodo()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        var joe = await w.OpenAsync(w.Joe);

        Assert.Equal("Sweep", Value(await joe.Issues.GetIssue(todo.Key, default)).Title);

        var patched = Value(await joe.Issues.PatchIssue(
            todo.Key,
            new IssuePatchRequest("Sweep the hall", "All of it", null, null, null, null, "2026-12-31", null, null, null, Specification: "Start at the door"),
            default));
        Assert.Equal(("Sweep the hall", "All of it", "2026-12-31"), (patched.Title, patched.Description, patched.DueAt));
        var row = await w.RowAsync(todo.Key);
        Assert.Equal("Start at the door", row.Specification);
        Assert.Equal("todo", row.Type);

        var comment = Value(await joe.Thread.AddComment(todo.Key, new CommentCreateRequest("  remember the porch "), default));
        Assert.Equal((EfHatchComment.Note, "remember the porch", "Joe"), (comment.Kind, comment.Body, comment.Author));
        Assert.Equal(["remember the porch"], Value(await mary.Thread.GetComments(todo.Key, default)).Select(c => c.Body));

        var given = Value(await joe.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(ActorKind.Person, w.Mary.Id), default));
        Assert.Equal("Mary", given.Assignee!.Name);

        var kinds = Value(await mary.Thread.GetEvents(todo.Key, default)).Select(e => e.Kind).ToHashSet();
        Assert.Superset(
            new HashSet<string> { EfHatchIssueEvent.Created, EfHatchIssueEvent.Commented, EfHatchIssueEvent.AssigneeChanged }, kinds);

        Assert.IsType<NoContentResult>(await joe.Issues.DeleteIssue(todo.Key, default));
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task ATodoIsGivenToAMemberOfItsList_AndToNobodyElse()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var stranger = await mary.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(ActorKind.Person, w.Joe.Id), default);
        Assert.Contains("not on it", Assert.IsType<BadRequestObjectResult>(stranger.Result).Value!.ToString());

        var key = await mary.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(ActorKind.Key, w.AKey.Id), default);
        Assert.Contains("not to a key", Assert.IsType<BadRequestObjectResult>(key.Result).Value!.ToString());

        var gone = await mary.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(ActorKind.Person, Guid.NewGuid()), default);
        Assert.Equal("there is no such person", Assert.IsType<BadRequestObjectResult>(gone.Result).Value);

        Assert.Null((await w.RowAsync(todo.Key)).AssigneePersonId);

        // Nobody is always allowed: it takes the name off.
        await w.AddMemberAsync(w.Joe);
        Value(await mary.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(ActorKind.Person, w.Joe.Id), default));
        Assert.Null(Value(await mary.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(null, null), default)).Assignee);
    }

    [Fact]
    public async Task ATodoIsRefusedEveryFieldItHasNot_EachWithASentence_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        var before = await w.RowAsync(todo.Key);

        (string Field, IssuePatchRequest Request)[] cases =
        [
            ("type", new IssuePatchRequest(null, null, "story", null, null, null, null, null, null, null)),
            ("parentKey", new IssuePatchRequest(null, null, null, null, w.BoardIssueKey, null, null, null, null, null)),
            ("parentKey cleared", new IssuePatchRequest(null, null, null, null, "", null, null, null, null, null)),
            ("projectId", new IssuePatchRequest(null, null, null, null, null, null, null, null, w.Board.Id, null)),
            ("statusId", new IssuePatchRequest(null, null, null, w.Doing.Id, null, null, null, null, null, null)),
            ("readyAt", new IssuePatchRequest(null, null, null, null, null, "2027-01-01", null, null, null, null)),
            ("pullRequestUrl", new IssuePatchRequest(null, null, null, null, null, null, null, "https://example.test/pull/1", null, null)),
            ("filedFromKey", new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, FiledFromKey: w.BoardIssueKey)),
            ("moveDescendants", new IssuePatchRequest(null, null, null, null, null, null, null, null, null, true)),
            ("wipOverride", new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, WipOverride: true)),
            ("openedWaitingPullRequest", new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, OpenedWaitingPullRequest: true)),
            // The allowed fields do not rescue a request that names one that is not.
            ("title and a type", new IssuePatchRequest("Renamed", null, "task", null, null, null, null, null, null, null)),
        ];

        foreach (var (field, request) in cases)
        {
            var result = await mary.Issues.PatchIssue(todo.Key, request, default);
            var sentence = Assert.IsType<BadRequestObjectResult>(result.Result).Value as string;
            Assert.True(!string.IsNullOrWhiteSpace(sentence) && sentence.StartsWith("a todo "), $"{field}: {sentence}");
        }

        var after = await w.RowAsync(todo.Key);
        Assert.Equal((before.Title, before.Type, before.StatusId, before.ParentId, before.UpdatedAt), (after.Title, after.Type, after.StatusId, after.ParentId, after.UpdatedAt));
        Assert.Single(Value(await mary.Thread.GetEvents(todo.Key, default)));
    }

    [Theory]
    [InlineData("question")]
    [InlineData("answer")]
    [InlineData("message")]
    public async Task ACommentOnATodo_IsAPlainNote_AndTheLoopsKindsAreRefused(string kind)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var result = await mary.Thread.AddComment(todo.Key, new CommentCreateRequest("what now?", kind, kind == "answer" ? 1 : null), default);

        var sentence = Assert.IsType<BadRequestObjectResult>(result.Result).Value as string;
        Assert.Contains("plain note", sentence);
        Assert.Empty(await w.CommentsAsync(todo.Key));
        Assert.Equal(0, await w.ChatMessagesAsync());
        Assert.Single(Value(await mary.Thread.GetEvents(todo.Key, default)));
    }

    [Fact]
    public async Task NothingAMemberDoesToATodo_QueuesAMessage()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await w.AddRoomAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, new AssigneeRequest(ActorKind.Person, w.Joe.Id)), default));
        await mary.Issues.PatchIssue(todo.Key, new IssuePatchRequest("Sweep it", "d", null, null, null, null, "2026-12-30", null, null, null), default);
        await mary.Thread.AddComment(todo.Key, new CommentCreateRequest("a note"), default);
        await mary.Thread.AddComment(todo.Key, new CommentCreateRequest("a question", "question"), default);
        await mary.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(null, null), default);
        await mary.Issues.DeleteIssue(todo.Key, default);

        Assert.Equal(0, await w.ChatMessagesAsync());
    }

    // ---- Taking a person off the list ----

    [Fact]
    public async Task TakingAPersonOffTheList_UnassignsTheirOpenTodos_EachWithItsEvent_InOneSave()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        string Add(string title, Guid? to) =>
            Created(mary.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, to is null ? null : new AssigneeRequest(ActorKind.Person, to)), default).Result).Key;

        var joesOne = Add("one", w.Joe.Id);
        var joesTwo = Add("two", w.Joe.Id);
        var joesDone = Add("done", w.Joe.Id);
        var marys = Add("marys", w.Mary.Id);
        var nobodys = Add("nobodys", null);
        await w.CloseAsync(joesDone);

        var after = Value(await mary.Lists.DeleteMember("TODO", w.Joe.Id, default));

        Assert.DoesNotContain(after, m => m.PersonId == w.Joe.Id);
        Assert.Null((await w.RowAsync(joesOne)).AssigneePersonId);
        Assert.Null((await w.RowAsync(joesTwo)).AssigneePersonId);
        Assert.Equal(w.Joe.Id, (await w.RowAsync(joesDone)).AssigneePersonId);
        Assert.Equal(w.Mary.Id, (await w.RowAsync(marys)).AssigneePersonId);
        Assert.Null((await w.RowAsync(nobodys)).AssigneePersonId);

        foreach (var key in new[] { joesOne, joesTwo })
        {
            var changed = Assert.Single((await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.AssigneeChanged).Skip(1));
            Assert.Equal("Mary", changed.Actor);
            var payload = JsonDocument.Parse(changed.Payload!).RootElement;
            Assert.Equal("Joe", payload.GetProperty("from").GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.Null, payload.GetProperty("to").ValueKind);
        }

        // The ones that were not Joe's gained no event: only the creation, and Mary's own at birth.
        Assert.Single((await w.EventsAsync(nobodys)));
        Assert.Equal(2, (await w.EventsAsync(marys)).Count);
    }

    // ---- Nobody else's ----

    [Fact]
    public async Task ToAPersonWhoIsNotAMember_AnAdminIncluded_ATodoDoesNotExist()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        Guid attachment = await w.AttachAsync("TODO");

        foreach (var outsider in new[] { w.Joe, w.Admin })
        {
            var s = await w.OpenAsync(outsider);
            await AssertAbsentAsync(w, s, todo.Key, attachment, outsider.Name);
        }

        Assert.Equal("Sweep", (await w.RowAsync(todo.Key)).Title);
    }

    [Fact]
    public async Task ToAKey_EvenTheOwnersKey_ATodoDoesNotExist()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        Guid attachment = await w.AttachAsync("TODO");

        var key = await w.OpenKeyAsync();
        await AssertAbsentAsync(w, key, todo.Key, attachment, "a key");

        // And the assignee write reads 404 where the todo is concerned, ahead of the key refusal.
        var assign = await key.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(null, null), default);
        Assert.IsType<NotFoundResult>(assign.Result);
    }

    [Fact]
    public async Task APersonTakenOffTheList_ReadsTheTodoAsAbsent()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));
        Value(await mary.Lists.DeleteMember("TODO", w.Joe.Id, default));

        await AssertAbsentAsync(w, await w.OpenAsync(w.Joe), todo.Key, await w.AttachAsync("TODO"), "a removed person");
    }

    private static async Task AssertAbsentAsync(TodoWorld w, TodoSession s, string key, Guid attachment, string who)
    {
        Assert.True((await s.Issues.GetIssue(key, default)).Result is NotFoundResult, $"{who}: GetIssue");
        Assert.True((await s.Issues.PatchIssue(key, new IssuePatchRequest("x", null, null, null, null, null, null, null, null, null), default)).Result is NotFoundResult, $"{who}: PatchIssue");
        Assert.True(await s.Issues.DeleteIssue(key, default) is NotFoundResult, $"{who}: DeleteIssue");
        Assert.True((await s.Thread.GetComments(key, default)).Result is NotFoundResult, $"{who}: GetComments");
        Assert.True((await s.Thread.AddComment(key, new CommentCreateRequest("c"), default)).Result is NotFoundResult, $"{who}: AddComment");
        Assert.True((await s.Thread.GetEvents(key, default)).Result is NotFoundResult, $"{who}: GetEvents");
        Assert.True((await s.Todos.PutTodoState(key, new TodoStateRequest("done"), default)).Result is NotFoundResult, $"{who}: PutTodoState");
        Assert.True((await s.Todos.PutTodoPlace(key, new TodoPlaceRequest(), default)).Result is NotFoundResult, $"{who}: PutTodoPlace");
        Assert.True((await s.Todos.PutTodoInbox(key, default)).Result is NotFoundResult, $"{who}: PutTodoInbox");
        Assert.True((await s.Lists.GetTodos("TODO", default)).Result is NotFoundResult, $"{who}: GetTodos");
        Assert.True((await s.Lists.PutToday("TODO", new TodoTodayRequest(key), default)).Result is NotFoundResult, $"{who}: PutToday");
        Assert.True((await s.Lists.AddTodo("TODO", new TodoCreateRequest("t", null, null, null), default)).Result is NotFoundResult, $"{who}: AddTodo");
        Assert.True(await s.Attachments.GetAttachment(attachment, default) is NotFoundResult, $"{who}: GetAttachment");
        Assert.True(await s.Images.GetImage(attachment, default) is NotFoundResult, $"{who}: GetImage");

        // The same absence, one step past what the list says: nothing was written.
        Assert.Equal("Sweep", (await w.RowAsync(key)).Title);
        Assert.Equal(w.Inbox.Id, (await w.RowAsync(key)).StatusId);
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
        Assert.Empty(await w.CommentsAsync(key));
    }

    // ---- Who asked, and where from ----

    [Fact]
    public async Task ATodo_SaysWhoAskedAndWhereFrom_FromBirth_WithNoChangeEvent()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "Fix the gate", null, null, null,
            new AskedByRequest("  Sam from next door "),
            new SourceRequest("slack", "  could you look at the *gate*?\nIt sticks. ", " https://example.test/thread/1 ", "  #gate-repairs  ")), default));

        var asked = new AskedByDto("Sam from next door", null);
        var source = new SourceDto("slack", "could you look at the *gate*?\nIt sticks.", "https://example.test/thread/1", "#gate-repairs");
        Assert.Equal(asked, todo.AskedBy);
        Assert.Equal(source, todo.Source);

        var read = Value(await mary.Issues.GetIssue(todo.Key, default));
        Assert.Equal((asked, source), (read.AskedBy, read.Source));
        Assert.Equal([EfHatchIssueEvent.Created], (await w.EventsAsync(todo.Key)).Select(e => e.Kind));
    }

    [Fact]
    public async Task APersonNamedWithNoName_GivesTheirs_AndNeedNotBeOnTheList()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        // Joe is not a member of the list.
        var filled = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null, new AskedByRequest(" ", w.Joe.Id)), default));
        var written = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("b", null, null, null, new AskedByRequest("Joseph", w.Joe.Id)), default));

        Assert.Equal(new AskedByDto("Joe", w.Joe.Id), filled.AskedBy);
        Assert.Equal(new AskedByDto("Joseph", w.Joe.Id), written.AskedBy);
        Assert.Null(filled.Source);

        var patched = Value(await mary.Issues.PatchIssue(written.Key, Patch(askedBy: new AskedByRequest(null, w.Mary.Id)), default));
        Assert.Equal(new AskedByDto("Mary", w.Mary.Id), patched.AskedBy);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "  ")]
    public async Task EitherField_WithNothingInIt_SaysNothingAtBirth(string? name, string? blank)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "a", null, null, null, new AskedByRequest(name), new SourceRequest(blank, blank, blank)), default));

        Assert.Null(todo.AskedBy);
        Assert.Null(todo.Source);
    }

    [Fact]
    public async Task APatch_SetsChangesAndClearsEitherField_EachChangeWithOneEvent()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var adder = await w.OpenAsync(w.Mary);
        var key = Created(await adder.Lists.AddTodo("TODO", new TodoCreateRequest("Fix the gate", null, null, null), default)).Key;
        var joe = await w.OpenAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        var set = Value(await joe.Issues.PatchIssue(key, Patch(new AskedByRequest("Sam"), new SourceRequest("meeting")), default));
        Assert.Equal((new AskedByDto("Sam", null), new SourceDto("meeting", null, null)), (set.AskedBy, set.Source));

        var changed = Value(await mary.Issues.PatchIssue(
            key, Patch(source: new SourceRequest("email", "the gate sticks", "http://example.test/mail/2", " Gate thread ")), default));
        Assert.Equal(new AskedByDto("Sam", null), changed.AskedBy);
        Assert.Equal(new SourceDto("email", "the gate sticks", "http://example.test/mail/2", "Gate thread"), changed.Source);

        // A patch of something else leaves both alone.
        var retitled = Value(await mary.Issues.PatchIssue(key, new IssuePatchRequest("Mend the gate", null, null, null, null, null, null, null, null, null), default));
        Assert.Equal((changed.AskedBy, changed.Source), (retitled.AskedBy, retitled.Source));

        var cleared = Value(await mary.Issues.PatchIssue(key, Patch(new AskedByRequest(), new SourceRequest("", " ", "", " ")), default));
        Assert.Null(cleared.AskedBy);
        Assert.Null(cleared.Source);
        var row = await w.RowAsync(key);
        Assert.Equal((null, null, null, null, null, null), (row.AskedByName, row.AskedByPersonId, row.SourceKind, row.SourceQuote, row.SourceLink, row.SourceName));

        var events = await w.EventsAsync(key);
        var asked = events.Where(e => e.Kind == EfHatchIssueEvent.AskedByChanged).ToList();
        var sources = events.Where(e => e.Kind == EfHatchIssueEvent.SourceChanged).ToList();
        Assert.Equal(["Joe", "Mary"], asked.Select(e => e.Actor));
        Assert.Equal(["Joe", "Mary", "Mary"], sources.Select(e => e.Actor));
        Assert.Equal("""{"from":null,"to":{"name":"Sam","personId":null}}""", asked[0].Payload);
        Assert.Equal("""{"from":{"name":"Sam","personId":null},"to":null}""", asked[1].Payload);
        Assert.Equal("""{"from":null,"to":{"kind":"meeting","quote":null,"link":null,"name":null}}""", sources[0].Payload);
        Assert.Equal(
            """{"from":{"kind":"meeting","quote":null,"link":null,"name":null},"to":{"kind":"email","quote":"the gate sticks","link":"http://example.test/mail/2","name":"Gate thread"}}""",
            sources[1].Payload);
    }

    [Fact]
    public async Task SendingWhatATodoAlreadyHolds_WritesNothing_AndLeavesItsUpdatedTime()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "a", null, null, null, new AskedByRequest(null, w.Joe.Id), new SourceRequest("other", "q", null)), default)).Key;
        var empty = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("b", null, null, null), default)).Key;
        var earlier = Now.AddDays(-1);
        await w.TouchAsync(key, earlier);
        await w.TouchAsync(empty, earlier);
        mary = await w.OpenAsync(w.Mary);

        Value(await mary.Issues.PatchIssue(key, Patch(new AskedByRequest(" Joe ", w.Joe.Id), new SourceRequest("other", "q ", "")), default));
        Value(await mary.Issues.PatchIssue(empty, Patch(new AskedByRequest(), new SourceRequest()), default));

        foreach (var todo in new[] { key, empty })
        {
            Assert.Equal(earlier, (await w.RowAsync(todo)).UpdatedAt);
            Assert.Single(await w.EventsAsync(todo));
        }
    }

    public static TheoryData<AskedByRequest?, SourceRequest?, string> Refused => new()
    {
        { new AskedByRequest(new string('n', PersonName.MaxChars + 1)), null, "askedBy.name is at most 240 characters" },
        { new AskedByRequest("Sam", Guid.NewGuid()), null, "names nobody" },
        { null, new SourceRequest("phone"), "not \"phone\"" },
        { null, new SourceRequest(null, "a quote"), "needs a kind" },
        { null, new SourceRequest(" ", null, "https://example.test/1"), "needs a kind" },
        { null, new SourceRequest("slack", new string('q', EfHatchIssue.MaxSourceQuoteLength + 1)), "source.quote is at most 2000 characters" },
        { null, new SourceRequest("slack", null, "https://example.test/" + new string('l', EfHatchIssue.MaxSourceLinkLength)), "source.link is at most 500 characters" },
        { null, new SourceRequest("slack", null, "ftp://example.test/file"), "http or https" },
        { null, new SourceRequest("slack", null, "example.test/thread"), "http or https" },
        { null, new SourceRequest(null, null, null, "Fernhill weekly"), "needs a kind" },
        { null, new SourceRequest("slack", null, null, new string('n', EfHatchIssue.MaxSourceNameLength + 1)), "source.name is at most 200 characters" },
        // One good field does not carry a bad one in beside it.
        { new AskedByRequest("Sam"), new SourceRequest("phone"), "not \"phone\"" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task ABadValue_IsRefusedWithASentence_AndNothingIsWritten(AskedByRequest? askedBy, SourceRequest? source, string sentence)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        Assert.Contains(sentence, Refusal(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null, askedBy, source), default)));
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
        Assert.Equal(1, (await w.ProjectAsync("TODO")).NextIssueNumber);

        var key = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null), default)).Key;
        var patch = Patch(askedBy, source) with { Title = "renamed" };
        Assert.Contains(sentence, Refusal(await mary.Issues.PatchIssue(key, patch, default)));

        var row = await w.RowAsync(key);
        Assert.Equal(("a", null, null), (row.Title, row.AskedByName, row.SourceKind));
        Assert.Single(await w.EventsAsync(key));
    }

    [Fact]
    public async Task AValueAtItsLimit_IsKept()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var name = new string('n', PersonName.MaxChars);
        var quote = new string('q', EfHatchIssue.MaxSourceQuoteLength);
        var link = "https://example.test/".PadRight(EfHatchIssue.MaxSourceLinkLength, 'l');

        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "a", null, null, null, new AskedByRequest(name), new SourceRequest("other", quote, link)), default));

        Assert.Equal((new AskedByDto(name, null), new SourceDto("other", quote, link)), (todo.AskedBy, todo.Source));
    }

    [Fact]
    public async Task AnIssueThatIsNotATodo_TakesNeitherField()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = (await w.RowAsync(w.BoardIssueKey)).UpdatedAt;

        foreach (var request in new[] { Patch(askedBy: new AskedByRequest("Sam")), Patch(source: new SourceRequest("slack")), Patch(askedBy: new AskedByRequest()) })
            Assert.StartsWith("only a todo ", Refusal(await mary.Issues.PatchIssue(w.BoardIssueKey, request with { Title = "renamed" }, default)));

        var row = await w.RowAsync(w.BoardIssueKey);
        Assert.Equal(("a board story", before), (row.Title, row.UpdatedAt));
        Assert.Empty(await w.EventsAsync(w.BoardIssueKey));
    }

    // ---- Needs a ticket ----

    [Fact]
    public async Task ANewTodo_ReadsNeedsTicketFalse_OrHoldsWhatTheAddSent()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var plain = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("plain", null, null, null), default));
        var flagged = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("flagged", null, null, null, NeedsTicket: true), default));

        Assert.False(plain.NeedsTicket);
        Assert.True(flagged.NeedsTicket);
        Assert.True((await w.RowAsync(flagged.Key)).NeedsTicket);

        // The add writes no event, as for askedBy.
        Assert.Empty((await w.EventsAsync(flagged.Key)).Where(e => e.Kind == EfHatchIssueEvent.NeedsTicketChanged));

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        Assert.Equal([false, true], full.Open.OrderBy(t => t.Key).Select(t => t.NeedsTicket));
    }

    [Fact]
    public async Task NeedsTicket_IsSetAndCleared_OneEventEach_AndNothingForAResend()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null), default)).Key;
        var earlier = Now.AddDays(-1);
        await w.TouchAsync(key, earlier);
        mary = await w.OpenAsync(w.Mary);

        // Sending false to a todo that holds false is no change.
        Assert.False(Value(await mary.Issues.PatchIssue(key, Patch(needsTicket: false), default)).NeedsTicket);
        Assert.Empty((await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.NeedsTicketChanged));
        Assert.Equal(earlier, (await w.RowAsync(key)).UpdatedAt);

        Assert.True(Value(await mary.Issues.PatchIssue(key, Patch(needsTicket: true), default)).NeedsTicket);
        Assert.True(Value(await mary.Issues.PatchIssue(key, Patch(needsTicket: true), default)).NeedsTicket);
        Assert.Single((await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.NeedsTicketChanged));

        // A patch of something else leaves it alone.
        Assert.True(Value(await mary.Issues.PatchIssue(key, new IssuePatchRequest("renamed", null, null, null, null, null, null, null, null, null), default)).NeedsTicket);

        Assert.False(Value(await mary.Issues.PatchIssue(key, Patch(needsTicket: false), default)).NeedsTicket);
        Assert.False((await w.RowAsync(key)).NeedsTicket);

        var events = (await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.NeedsTicketChanged).ToList();
        Assert.Equal(["Mary", "Mary"], events.Select(e => e.Actor));
        Assert.Equal("""{"from":false,"to":true}""", events[0].Payload);
        Assert.Equal("""{"from":true,"to":false}""", events[1].Payload);
    }

    [Fact]
    public async Task NeedsTicket_OnAnIssueThatIsNotATodo_IsRefusedWithASentence_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = (await w.RowAsync(w.BoardIssueKey)).UpdatedAt;

        foreach (var wanted in new[] { true, false })
            Assert.Equal(
                "only a todo can need a ticket - leave needsTicket out",
                Refusal(await mary.Issues.PatchIssue(w.BoardIssueKey, Patch(needsTicket: wanted) with { Title = "renamed" }, default)));

        var row = await w.RowAsync(w.BoardIssueKey);
        Assert.Equal(("a board story", before, false), (row.Title, row.UpdatedAt, row.NeedsTicket));
        Assert.Empty(await w.EventsAsync(w.BoardIssueKey));

        // A board issue shows it as null, where a todo shows false.
        Assert.Null(Value(await mary.Issues.GetIssue(w.BoardIssueKey, default)).NeedsTicket);
    }

    // ---- Left out of the client's report ----

    [Fact]
    public async Task ANewTodo_ReadsLeftOutOfReportFalse_InTheFullList_AndInTheIssue()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var plain = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("plain", null, null, null), default));

        Assert.False((await w.RowAsync(plain.Key)).LeftOutOfReport);
        Assert.Equal(false, Value(await mary.Issues.GetIssue(plain.Key, default)).LeftOutOfReport);
        Assert.Empty((await w.EventsAsync(plain.Key)).Where(e => e.Kind == EfHatchIssueEvent.LeftOutOfReportChanged));

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        Assert.False(Assert.Single(full.Open).LeftOutOfReport);

        // Once set, the full list shows it.
        Value(await mary.Issues.PatchIssue(plain.Key, Patch(leftOutOfReport: true), default));
        full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        Assert.True(Assert.Single(full.Open).LeftOutOfReport);
    }

    [Fact]
    public async Task LeftOutOfReport_IsSetAndCleared_OneEventEach_AndNothingForAResend()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null), default)).Key;
        var earlier = Now.AddDays(-1);
        await w.TouchAsync(key, earlier);
        mary = await w.OpenAsync(w.Mary);

        // Sending false to a todo that holds false is no change.
        Assert.Equal(false, Value(await mary.Issues.PatchIssue(key, Patch(leftOutOfReport: false), default)).LeftOutOfReport);
        Assert.Empty((await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.LeftOutOfReportChanged));
        Assert.Equal(earlier, (await w.RowAsync(key)).UpdatedAt);

        Assert.Equal(true, Value(await mary.Issues.PatchIssue(key, Patch(leftOutOfReport: true), default)).LeftOutOfReport);
        var afterSet = (await w.RowAsync(key)).UpdatedAt;
        Assert.NotEqual(earlier, afterSet);

        // A resend writes no second event and does not move UpdatedAt.
        Assert.Equal(true, Value(await mary.Issues.PatchIssue(key, Patch(leftOutOfReport: true), default)).LeftOutOfReport);
        Assert.Single((await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.LeftOutOfReportChanged));
        Assert.Equal(afterSet, (await w.RowAsync(key)).UpdatedAt);

        // A patch of something else leaves it alone, and needsTicket is a flag of its own.
        Assert.Equal(true, Value(await mary.Issues.PatchIssue(key, new IssuePatchRequest("renamed", null, null, null, null, null, null, null, null, null), default)).LeftOutOfReport);
        var flagged = Value(await mary.Issues.PatchIssue(key, Patch(needsTicket: true), default));
        Assert.Equal((true, true), (flagged.NeedsTicket, flagged.LeftOutOfReport));

        Assert.Equal(false, Value(await mary.Issues.PatchIssue(key, Patch(leftOutOfReport: false), default)).LeftOutOfReport);
        Assert.False((await w.RowAsync(key)).LeftOutOfReport);

        var events = (await w.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.LeftOutOfReportChanged).ToList();
        Assert.Equal(["Mary", "Mary"], events.Select(e => e.Actor));
        Assert.Equal("""{"from":false,"to":true}""", events[0].Payload);
        Assert.Equal("""{"from":true,"to":false}""", events[1].Payload);
    }

    [Fact]
    public async Task LeftOutOfReport_OnAnIssueThatIsNotATodo_IsRefusedWithASentence_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = (await w.RowAsync(w.BoardIssueKey)).UpdatedAt;

        foreach (var wanted in new[] { true, false })
            Assert.Equal(
                "only a todo can be left out of a report - leave leftOutOfReport out",
                Refusal(await mary.Issues.PatchIssue(w.BoardIssueKey, Patch(leftOutOfReport: wanted) with { Title = "renamed" }, default)));

        var row = await w.RowAsync(w.BoardIssueKey);
        Assert.Equal(("a board story", before, false), (row.Title, row.UpdatedAt, row.LeftOutOfReport));
        Assert.Empty(await w.EventsAsync(w.BoardIssueKey));

        // A board issue shows it as null, where a todo shows false.
        Assert.Null(Value(await mary.Issues.GetIssue(w.BoardIssueKey, default)).LeftOutOfReport);
    }

    [Fact]
    public async Task LeftOutOfReport_ToAKey_IsRefused_AsATodoDoesNotExistToIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var key = await w.OpenKeyAsync();
        Assert.IsType<NotFoundResult>((await key.Issues.PatchIssue(todo.Key, Patch(leftOutOfReport: true), default)).Result);
        Assert.False((await w.RowAsync(todo.Key)).LeftOutOfReport);
    }

    [Fact]
    public async Task APersonWhoIsDeleted_LeavesTheirName_AndTheReadDropsTheirId()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("a", null, null, null, new AskedByRequest(null, w.Joe.Id)), default)).Key;

        w.Deleted.Add(w.Joe.Id);
        var later = await w.OpenAsync(w.Mary);

        Assert.Equal(new AskedByDto("Joe", null), Value(await later.Issues.GetIssue(key, default)).AskedBy);

        // Sending back what the read says is not a change.
        Value(await later.Issues.PatchIssue(key, Patch(askedBy: new AskedByRequest("Joe")), default));
        Assert.Single(await w.EventsAsync(key));

        Assert.Contains("names nobody", Refusal(await later.Issues.PatchIssue(key, Patch(askedBy: new AskedByRequest("Joe", w.Joe.Id)), default)));
    }

    [Fact]
    public async Task BeingNamedAsTheOneWhoAsked_ShowsAPersonNothing_AndTellsNobody()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddRoomAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null, new AskedByRequest(null, w.Joe.Id)), default));
        Value(await mary.Issues.PatchIssue(todo.Key, Patch(askedBy: new AskedByRequest("Joseph", w.Joe.Id)), default));

        await AssertAbsentAsync(w, await w.OpenAsync(w.Joe), todo.Key, await w.AttachAsync("TODO"), "the one who asked");
        Assert.Equal(0, await w.ChatMessagesAsync());
    }

    [Fact]
    public async Task BothFields_AreOptionalOnTheWire_AndAnEmptyObjectIsNotAnAbsentOne()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(
            "a", null, null, null, new AskedByRequest("Sam"), new SourceRequest("slack")), default));

        var wire = JsonSerializer.SerializeToNode(todo, web)!.AsObject();
        Assert.Equal("Sam", (string?)wire["askedBy"]!["name"]);
        Assert.Equal("slack", (string?)wire["source"]!["kind"]);
        Assert.True(wire.Remove("askedBy") && wire.Remove("source"));

        var without = wire.Deserialize<IssueDto>(web)!;
        Assert.Equal((todo.Key, null, null), (without.Key, without.AskedBy, without.Source));

        var absent = JsonSerializer.Deserialize<IssuePatchRequest>("""{"title":"b"}""", web)!;
        Assert.Equal((null, null), (absent.AskedBy, absent.Source));
        var emptied = JsonSerializer.Deserialize<IssuePatchRequest>("""{"askedBy":{},"source":{}}""", web)!;
        Assert.Equal((new AskedByRequest(), new SourceRequest()), (emptied.AskedBy, emptied.Source));
    }

    private static IssuePatchRequest Patch(AskedByRequest? askedBy = null, SourceRequest? source = null, bool? needsTicket = null, bool? leftOutOfReport = null) =>
        new(null, null, null, null, null, null, null, null, null, null, AskedBy: askedBy, Source: source, NeedsTicket: needsTicket, LeftOutOfReport: leftOutOfReport);

    // ---- Every other route ----

    [Fact]
    public async Task EveryOtherIssueRoute_AnswersATodosKeyAsAKeyNobodyMinted()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        // The routes that take no list run with none let through, which is how the lists are hidden.
        var bare = w.Open(w.Mary);

        Assert.IsType<NotFoundResult>((await bare.Issues.GetIssue(todo.Key, default)).Result);
        Assert.IsType<NotFoundResult>((await bare.Issues.MoveIssue(todo.Key, new IssueMoveRequest(w.Doing.Id, null, null), default)).Result);
        Assert.IsType<NotFoundResult>((await bare.Assignee.PutIssueAssignee(todo.Key, new AssigneeRequest(null, null), default)).Result);
        Assert.IsType<NotFoundResult>((await bare.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default)).Result);

        var bulk = Value(await bare.Issues.BulkEdit(new IssueBulkEditRequest([todo.Key], DueAt: "2026-12-31"), default));
        Assert.Equal([todo.Key], bulk.Failures.Select(f => f.Key));
        Assert.Empty(bulk.Changed);

        var row = await w.RowAsync(todo.Key);
        Assert.Equal((w.Inbox.Id, null as DateTimeOffset?), (row.StatusId, row.DueAt));
    }

    [Fact]
    public void OnlyTheRoutesThatReachATodoTakeLists()
    {
        static string[] Taking(Type controller) => controller
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => m.IsDefined(typeof(TakesListsAttribute), true))
            .Select(m => m.Name)
            .Order()
            .ToArray();

        Assert.Equal(["DeleteIssue", "GetIssue", "PatchIssue"], Taking(typeof(IssuesController)));
        Assert.Equal(["AddComment", "GetComments", "GetEvents", "PutCommentSent"], Taking(typeof(IssueThreadController)));
        Assert.Equal(["PostIssueAttachment"], Taking(typeof(IssueAttachmentsController)));
        Assert.Equal(["PutIssueAssignee"], Taking(typeof(AssigneeController)));
        Assert.Equal(["GetMine", "PostTodoHandoff", "PutTodoInbox", "PutTodoPlace", "PutTodoState"], Taking(typeof(TodosController)));
        Assert.Equal(["GetAttachment"], Taking(typeof(AttachmentsController)));
        Assert.Equal(["GetImage"], Taking(typeof(ImagesController)));
    }


    // ---- Done, dropped and reopened ----

    private static async Task<(TodoWorld TodoWorld, TodoSession Mary, IssueDto Todo)> OneTodoAsync(string title = "Sweep")
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        return (w, mary, Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default)));
    }

    [Fact]
    public async Task ATodo_IsClosedDroppedAndReopened_ByTheColumnsFlags()
    {
        var (w, mary, todo) = await OneTodoAsync();
        Assert.Equal("open", todo.State);

        var done = Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));
        var row = await w.RowAsync(todo.Key);
        Assert.Equal(("done", w.Done.Id, (DateTimeOffset?)Now), (done.State, row.StatusId, row.ClosedAt));

        var dropped = Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("dropped"), default));
        row = await w.RowAsync(todo.Key);
        Assert.Equal(("dropped", w.Parked.Id, (DateTimeOffset?)null), (dropped.State, row.StatusId, row.ClosedAt));

        var closedAgain = Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));
        Assert.Equal("done", closedAgain.State);
        Assert.Equal((DateTimeOffset?)Now, (await w.RowAsync(todo.Key)).ClosedAt);

        var open = Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("open"), default));
        row = await w.RowAsync(todo.Key);
        Assert.Equal(("open", w.Inbox.Id, (DateTimeOffset?)null), (open.State, row.StatusId, row.ClosedAt));
    }

    [Fact]
    public async Task AChange_WritesOneStatusChangedEvent_WithTheUsualPayload()
    {
        var (w, mary, todo) = await OneTodoAsync();

        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));

        var events = await w.EventsAsync(todo.Key);
        Assert.Equal([EfHatchIssueEvent.Created, EfHatchIssueEvent.StatusChanged, EfHatchIssueEvent.InboxChanged], events.Select(e => e.Kind));
        var changed = events[1];
        Assert.Equal("Mary", changed.Actor);
        using var payload = JsonDocument.Parse(changed.Payload!);
        Assert.Equal(("Inbox", "Done", w.Inbox.Id, w.Done.Id),
            (payload.RootElement.GetProperty("from").GetString(), payload.RootElement.GetProperty("to").GetString(),
             payload.RootElement.GetProperty("fromId").GetInt32(), payload.RootElement.GetProperty("toId").GetInt32()));
    }

    [Fact]
    public async Task AChange_NamesTheStateEachColumnReads_BesideTheColumns()
    {
        var (w, mary, todo) = await OneTodoAsync();

        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));
        var events = await w.EventsAsync(todo.Key);
        var toDone = JsonDocument.Parse(events.Single(e => e.Kind == EfHatchIssueEvent.StatusChanged).Payload!).RootElement;
        Assert.Equal(("open", "done"), (toDone.GetProperty("fromState").GetString(), toDone.GetProperty("state").GetString()));

        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("open"), default));
        var reopened = await w.EventsAsync(todo.Key);
        var toOpen = JsonDocument.Parse(reopened.Where(e => e.Kind == EfHatchIssueEvent.StatusChanged).Last().Payload!).RootElement;
        Assert.Equal(("done", "open"), (toOpen.GetProperty("fromState").GetString(), toOpen.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task APlainMember_MayCloseAndReopen()
    {
        var (w, _, todo) = await OneTodoAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        Assert.Equal("done", Value(await joe.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default)).State);
        Assert.Equal("open", Value(await joe.Todos.PutTodoState(todo.Key, new TodoStateRequest("open"), default)).State);
        Assert.Equal(["Mary", "Joe", "Joe", "Joe", "Joe"], (await w.EventsAsync(todo.Key)).Select(e => e.Actor));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("finished")]
    [InlineData("Done")]
    public async Task AnotherState_OrNone_IsRefused_AndNothingIsWritten(string? state)
    {
        var (w, mary, todo) = await OneTodoAsync();
        var before = await w.RowAsync(todo.Key);

        var result = await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest(state), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var after = await w.RowAsync(todo.Key);
        Assert.Equal((before.StatusId, before.UpdatedAt), (after.StatusId, after.UpdatedAt));
        Assert.Single(await w.EventsAsync(todo.Key));
    }

    [Fact]
    public async Task SettingTheStateATodoHas_WritesNothing_AndMovesNothing()
    {
        var (w, mary, todo) = await OneTodoAsync();
        var second = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Post", null, null, null), default));
        // A second open column: "open" must not shuffle a todo between the two.
        await w.EditRowAsync(second.Key, i => i.StatusId = w.Doing.Id);
        var before = await w.RowAsync(second.Key);

        Value(await mary.Todos.PutTodoState(second.Key, new TodoStateRequest("open"), default));
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));
        var closed = await w.RowAsync(todo.Key);
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));

        var after = await w.RowAsync(second.Key);
        Assert.Equal((w.Doing.Id, before.Rank, before.UpdatedAt), (after.StatusId, after.Rank, after.UpdatedAt));
        Assert.Single(await w.EventsAsync(second.Key));
        Assert.Equal(3, (await w.EventsAsync(todo.Key)).Count);
        var again = await w.RowAsync(todo.Key);
        Assert.Equal((closed.Rank, closed.UpdatedAt, closed.ClosedAt), (again.Rank, again.UpdatedAt, again.ClosedAt));
    }

    [Theory]
    [InlineData("open", "no column a todo can be open in")]
    [InlineData("done", "no done column")]
    [InlineData("dropped", "no deferred column")]
    public async Task ABoardWithoutTheColumn_AnswersAConflict_AndChangesNothing(string state, string sentence)
    {
        var (w, mary, todo) = await OneTodoAsync();
        if (state == "open")
        {
            Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));
            await w.RemoveStatusAsync(w.Inbox.Id);
            await w.RemoveStatusAsync(w.Doing.Id);
        }
        else await w.RemoveStatusAsync(state == "done" ? w.Done.Id : w.Parked.Id);
        var before = await w.RowAsync(todo.Key);
        var events = (await w.EventsAsync(todo.Key)).Count;

        var result = await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest(state), default);

        Assert.Contains(sentence, Assert.IsType<ConflictObjectResult>(result.Result).Value!.ToString());
        var after = await w.RowAsync(todo.Key);
        Assert.Equal((before.StatusId, before.ClosedAt, before.UpdatedAt, before.Rank), (after.StatusId, after.ClosedAt, after.UpdatedAt, after.Rank));
        Assert.Equal(events, (await w.EventsAsync(todo.Key)).Count);
    }

    [Fact]
    public async Task ABothFlagsColumn_ReadsAsDropped_AndIsNeverPickedForDoneOrDropped()
    {
        var (w, mary, todo) = await OneTodoAsync();
        await w.EditStatusAsync(w.Done.Id, s => s.IsDeferred = true);

        // Terminal and deferred reads as dropped; with no other terminal column, "done" has nowhere to go.
        Assert.IsType<ConflictObjectResult>((await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default)).Result);
        Assert.Equal(w.Parked.Id, Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("dropped"), default)).StatusId);
        Assert.Equal("dropped", TodoStates.Of(new EfHatchStatus { Name = "x", SortOrder = 1, IsTerminal = true, IsDeferred = true }));
    }

    [Fact]
    public async Task TheBoardsGates_NeverRefuseIt()
    {
        var (w, _, todo) = await OneTodoAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        // A protected done column, a full section of the board, and a claim on the todo itself.
        await w.EditStatusAsync(w.Done.Id, s => s.IsProtected = true);
        await w.EditStatusAsync(w.Inbox.Id, s => s.IsWip = true);
        await w.LimitStoriesAsync(1);   // AER-1 already stands in Inbox
        await w.EditRowAsync(todo.Key, i => { i.ClaimToken = Guid.NewGuid(); i.ClaimedBy = "a-runner"; i.ClaimedAt = Now; });

        Assert.Equal("done", Value(await joe.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default)).State);
        Assert.Equal("open", Value(await joe.Todos.PutTodoState(todo.Key, new TodoStateRequest("open"), default)).State);
        Assert.Equal("dropped", Value(await joe.Todos.PutTodoState(todo.Key, new TodoStateRequest("dropped"), default)).State);
    }

    [Fact]
    public async Task ClosingOne_AnnouncesNothing_AndLeavesTheBoardAlone()
    {
        var (w, mary, todo) = await OneTodoAsync();
        await w.AddRoomAsync();
        var board = await w.RowAsync(w.BoardIssueKey);
        var boardEvents = (await w.EventsAsync(w.BoardIssueKey)).Count;
        var messages = await w.ChatMessagesAsync();
        var issues = await w.CountIssuesAsync("AER");

        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("dropped"), default));
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("open"), default));

        Assert.Equal(messages, await w.ChatMessagesAsync());
        Assert.Equal(issues, await w.CountIssuesAsync("AER"));
        Assert.Equal(boardEvents, (await w.EventsAsync(w.BoardIssueKey)).Count);
        Assert.Empty(await w.CommentsAsync(w.BoardIssueKey));
        var after = await w.RowAsync(w.BoardIssueKey);
        Assert.Equal((board.StatusId, board.Rank, board.UpdatedAt, board.ClosedAt), (after.StatusId, after.Rank, after.UpdatedAt, after.ClosedAt));
    }

    [Fact]
    public async Task ACloseGoesToTheBottom_AReopenToTheBottomOrBackBetweenItsNeighbours()
    {
        var (w, mary, a) = await OneTodoAsync("a");
        var b = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("b", null, null, null), default));
        var c = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("c", null, null, null), default));

        await PlacedAsync(mary, a.Key);
        await PlacedAsync(mary, b.Key);
        await PlacedAsync(mary, c.Key);
        foreach (var key in new[] { b.Key, c.Key })
            Value(await mary.Todos.PutTodoState(key, new TodoStateRequest("done"), default));
        Assert.True((await w.RowAsync(c.Key)).Rank > (await w.RowAsync(b.Key)).Rank, "a close goes to the bottom of Done");

        // Reopened with no neighbours: the bottom of the open column, below a.
        Value(await mary.Todos.PutTodoState(c.Key, new TodoStateRequest("open"), default));
        Assert.True((await w.RowAsync(c.Key)).Rank > (await w.RowAsync(a.Key)).Rank);
        await PlacedAsync(mary, c.Key);

        // Reopened between its old neighbours: an undo.
        Value(await mary.Todos.PutTodoState(a.Key, new TodoStateRequest("done"), default));
        Value(await mary.Todos.PutTodoState(a.Key, new TodoStateRequest("open", AfterKey: null, BeforeKey: c.Key), default));
        Assert.True((await w.RowAsync(a.Key)).Rank < (await w.RowAsync(c.Key)).Rank, "put back above c");
        Value(await mary.Todos.PutTodoState(b.Key, new TodoStateRequest("open", AfterKey: a.Key, BeforeKey: c.Key), default));
        var (ra, rb, rc) = ((await w.RowAsync(a.Key)).Rank, (await w.RowAsync(b.Key)).Rank, (await w.RowAsync(c.Key)).Rank);
        Assert.True(ra < rb && rb < rc, $"b put back between a and c: {ra} {rb} {rc}");
    }

    [Fact]
    public async Task ANeighbourThatIsABoardIssue_IsIgnored()
    {
        var (w, mary, todo) = await OneTodoAsync();
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));

        var back = Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("open", w.BoardIssueKey, w.BoardIssueKey), default));

        Assert.Equal("open", back.State);
    }

    [Fact]
    public async Task EveryReadOfATodo_SaysItsState_AndABoardIssueSaysNone()
    {
        var (w, mary, todo) = await OneTodoAsync();
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("dropped"), default));

        Assert.Equal("dropped", Value(await mary.Issues.GetIssue(todo.Key, default)).State);
        Assert.Equal("dropped", Assert.Single(Value(await mary.Lists.GetTodos("TODO", default, state: "dropped")).Ranked).State);
        Assert.Null(Value(await w.Open(w.Mary).Issues.GetIssue(w.BoardIssueKey, default)).State);
    }

    [Fact]
    public async Task ARenamedOrReorderedColumn_ChangesNoTodosState_ButAFlagChangeDoes()
    {
        var (w, mary, todo) = await OneTodoAsync();
        Value(await mary.Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default));

        await w.EditStatusAsync(w.Done.Id, s => { s.Name = "Finished"; s.SortOrder = 1; });
        Assert.Equal("done", Value(await mary.Issues.GetIssue(todo.Key, default)).State);

        await w.EditStatusAsync(w.Done.Id, s => s.IsTerminal = false);
        Assert.Equal("open", Value(await mary.Issues.GetIssue(todo.Key, default)).State);
    }

    [Fact]
    public async Task TheThreeReads_AnswerOpenDoneAndDropped_AndClosedOnesAreNewestFirstAPageAtATime()
    {
        var (w, mary, a) = await OneTodoAsync("a");
        var keys = new List<string> { a.Key };
        for (var i = 0; i < 4; i++) keys.Add(Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest($"t{i}", null, null, null), default)).Key);

        // Close the first three a minute apart, and drop the fourth.
        for (var i = 0; i < 3; i++)
        {
            Value(await mary.Todos.PutTodoState(keys[i], new TodoStateRequest("done"), default));
            var minutes = i;
            await w.EditRowAsync(keys[i], row => row.ClosedAt = Now.AddMinutes(minutes));
        }
        Value(await mary.Todos.PutTodoState(keys[3], new TodoStateRequest("dropped"), default));

        static IEnumerable<string> Keys(IEnumerable<IssueCardDto> cards) => cards.Select(c => c.Key);
        Assert.Equal([keys[4]], Keys(Value(await mary.Lists.GetTodos("TODO", default)).Inbox));
        Assert.Equal([keys[2], keys[1], keys[0]], Keys(Value(await mary.Lists.GetTodos("TODO", default, state: "done")).Ranked));
        Assert.Equal([keys[3]], Keys(Value(await mary.Lists.GetTodos("TODO", default, state: "dropped")).Ranked));

        Assert.Equal([keys[1]], Keys(Value(await mary.Lists.GetTodos("TODO", default, state: "done", limit: 1, offset: 1)).Ranked));
        Assert.All(Value(await mary.Lists.GetTodos("TODO", default, state: "done")).Ranked, card => Assert.Equal("done", card.State));
        Assert.Equal(3, Value(await mary.Lists.GetTodos("TODO", default, state: "done", limit: 1000)).Ranked.Count);
    }

    [Fact]
    public async Task ADroppedTodo_IsNotOpen_AndKeepsItsAssignee_WhenThePersonLeaves()
    {
        var (w, mary, _) = await OneTodoAsync();
        await w.AddMemberAsync(w.Joe);
        var joes = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Joes", null, null, new AssigneeRequest(ActorKind.Person, w.Joe.Id)), default));
        var joesOpen = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Joes open", null, null, new AssigneeRequest(ActorKind.Person, w.Joe.Id)), default));
        Value(await mary.Todos.PutTodoState(joes.Key, new TodoStateRequest("dropped"), default));

        Assert.DoesNotContain(joes.Key, Value(await mary.Lists.GetTodos("TODO", default)).Ranked.Select(c => c.Key));
        Value(await mary.Lists.DeleteMember("TODO", w.Joe.Id, default));

        Assert.NotNull((await w.RowAsync(joes.Key)).AssigneePersonId);
        Assert.Null((await w.RowAsync(joesOpen.Key)).AssigneePersonId);
    }

    [Fact]
    public async Task ABadStateOrPageOnTheRead_IsRefused()
    {
        var (_, mary, _) = await OneTodoAsync();

        Assert.IsType<BadRequestObjectResult>((await mary.Lists.GetTodos("TODO", default, state: "finished")).Result);
        Assert.IsType<BadRequestObjectResult>((await mary.Lists.GetTodos("TODO", default, limit: 0)).Result);
    }

    [Fact]
    public async Task ABoardIssuesKey_IsNotATodo_AndAnAdminIsNoMember()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        Assert.IsType<NotFoundResult>((await mary.Todos.PutTodoState(w.BoardIssueKey, new TodoStateRequest("done"), default)).Result);
        Assert.IsType<NotFoundResult>((await mary.Todos.PutTodoState("nonsense", new TodoStateRequest("done"), default)).Result);
        Assert.IsType<NotFoundResult>((await (await w.OpenAsync(w.Admin)).Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default)).Result);
        Assert.IsType<NotFoundResult>((await (await w.OpenKeyAsync()).Todos.PutTodoState(todo.Key, new TodoStateRequest("done"), default)).Result);
        Assert.Equal(w.Inbox.Id, (await w.RowAsync(todo.Key)).StatusId);
        Assert.Equal(w.Inbox.Id, (await w.RowAsync(w.BoardIssueKey)).StatusId);
    }

    // ---- The inbox and the rank ----

    private static async Task<IssueDto> AddAsync(TodoSession s, string title) =>
        Created(await s.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default));

    private static async Task<IssueDto> PlacedAsync(TodoSession s, string key, string? after = null, string? before = null) =>
        Value(await s.Todos.PutTodoPlace(key, new TodoPlaceRequest(after, before), default));

    /// <summary>What the list read answers, as text: <c>inbox: a, b | ranked: c</c>.</summary>
    private static async Task<string> ReadAsync(TodoSession s, string state = "open")
    {
        var read = Value(await s.Lists.GetTodos("TODO", default, state: state));
        return Shape(read.Inbox.Select(c => c.Key), read.Ranked.Select(c => c.Key));
    }

    private static async Task<string[]> RankedAsync(TodoSession s) =>
        Value(await s.Lists.GetTodos("TODO", default)).Ranked.Select(c => c.Key).ToArray();

    private static string Shape(IEnumerable<string> inbox, IEnumerable<string> ranked) =>
        $"inbox: {string.Join(", ", inbox)} | ranked: {string.Join(", ", ranked)}";

    private static async Task<List<IssueEventDto>> InboxEventsAsync(TodoSession s, string key) =>
        Value(await s.Thread.GetEvents(key, default)).Where(e => e.Kind == EfHatchIssueEvent.InboxChanged).OrderBy(e => e.Id).ToList();

    [Fact]
    public async Task ANewTodo_WaitsInTheInbox_AndCreationWritesNoInboxEvent()
    {
        var (w, mary, todo) = await OneTodoAsync("a");

        Assert.Equal(Now, todo.InboxAt);
        Assert.Equal(Now, (await w.RowAsync(todo.Key)).InboxAt);
        Assert.Empty(await InboxEventsAsync(mary, todo.Key));
        Assert.Equal(Shape(new[] { todo.Key }, Array.Empty<string>()), await ReadAsync(mary));
    }

    [Fact]
    public async Task ATodoThatExistedBeforeTheInbox_IsAlreadyPlaced()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var old = await AddAsync(mary, "old");
        await w.EditRowAsync(old.Key, i => i.InboxAt = null);
        mary = await w.OpenAsync(w.Mary);

        Assert.Null(Value(await mary.Issues.GetIssue(old.Key, default)).InboxAt);
        Assert.Equal(Shape(Array.Empty<string>(), new[] { old.Key }), await ReadAsync(mary));
    }

    [Fact]
    public async Task APlacedTodo_LeavesTheInbox_BetweenItsNeighbours_AtTheTop_OrAtTheBottom()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var a = await AddAsync(mary, "a");
        var b = await AddAsync(mary, "b");
        var c = await AddAsync(mary, "c");
        var d = await AddAsync(mary, "d");

        Assert.Null((await PlacedAsync(mary, a.Key)).InboxAt);
        await PlacedAsync(mary, b.Key, after: a.Key);
        await PlacedAsync(mary, c.Key, before: a.Key);
        Assert.Equal(Shape(new[] { d.Key }, new[] { c.Key, a.Key, b.Key }), await ReadAsync(mary));

        // Between two neighbours.
        await PlacedAsync(mary, d.Key, after: a.Key, before: b.Key);
        Assert.Equal(Shape(Array.Empty<string>(), new[] { c.Key, a.Key, d.Key, b.Key }), await ReadAsync(mary));
        foreach (var todo in new[] { a, b, c, d }) Assert.Null((await w.RowAsync(todo.Key)).InboxAt);
    }

    [Fact]
    public async Task EnteringAndLeavingTheInbox_WritesOneEventEach_AndAReRankNone()
    {
        var (w, mary, a) = await OneTodoAsync("a");
        var b = await AddAsync(mary, "b");

        await PlacedAsync(mary, a.Key);
        var left = Assert.Single(await InboxEventsAsync(mary, a.Key));
        Assert.Equal("Mary", left.Actor);
        Assert.Equal(JsonValueKind.String, left.Payload!.Value.GetProperty("from").ValueKind);
        Assert.Equal(JsonValueKind.Null, left.Payload.Value.GetProperty("to").ValueKind);

        // Placed again: only a re-rank, and the todo is not touched at all.
        await w.EditRowAsync(a.Key, i => i.UpdatedAt = Now.AddDays(-1));
        await PlacedAsync(mary, b.Key);
        await PlacedAsync(mary, a.Key, after: b.Key);
        await PlacedAsync(mary, a.Key, before: b.Key);
        Assert.Single(await InboxEventsAsync(mary, a.Key));
        Assert.Equal(Now.AddDays(-1), (await w.RowAsync(a.Key)).UpdatedAt);
        Assert.Null((await w.RowAsync(a.Key)).InboxAt);
        Assert.Equal(Shape(Array.Empty<string>(), new[] { a.Key, b.Key }), await ReadAsync(mary));

        Value(await mary.Todos.PutTodoInbox(a.Key, default));
        var events = await InboxEventsAsync(mary, a.Key);
        Assert.Equal(2, events.Count);
        Assert.Equal(JsonValueKind.Null, events[1].Payload!.Value.GetProperty("from").ValueKind);
        Assert.Equal(JsonValueKind.String, events[1].Payload!.Value.GetProperty("to").ValueKind);
    }

    [Fact]
    public async Task ANeighbourThatIsNoUsableTodo_IsRefusedWithASentence_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("TWO", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var a = await AddAsync(mary, "a");
        var placed = await AddAsync(mary, "placed");
        await PlacedAsync(mary, placed.Key);
        var inInbox = await AddAsync(mary, "waiting");
        var closed = await AddAsync(mary, "closed");
        await PlacedAsync(mary, closed.Key);
        Value(await mary.Todos.PutTodoState(closed.Key, new TodoStateRequest("done"), default));
        var other = Created(await mary.Lists.AddTodo("TWO", new TodoCreateRequest("elsewhere", null, null, null), default));
        await w.EditRowAsync(other.Key, i => i.InboxAt = null);
        var before = await w.RowAsync(a.Key);

        foreach (var (neighbour, fragment) in new[]
        {
            (other.Key, "is not a todo in TODO"),
            (w.BoardIssueKey, "is not a todo in TODO"),
            ("nonsense", "is not a todo in TODO"),
            (closed.Key, "is closed"),
            (inInbox.Key, "still in the inbox"),
            (a.Key, "being placed"),
        })
        {
            Assert.Contains(fragment, Refusal(await mary.Todos.PutTodoPlace(a.Key, new TodoPlaceRequest(neighbour, null), default)));
            Assert.Contains(fragment, Refusal(await mary.Todos.PutTodoPlace(a.Key, new TodoPlaceRequest(placed.Key, neighbour), default)));
        }

        var after = await w.RowAsync(a.Key);
        Assert.Equal((before.Rank, before.InboxAt, before.UpdatedAt), (after.Rank, after.InboxAt, after.UpdatedAt));
        Assert.Empty(await InboxEventsAsync(mary, a.Key));
    }

    [Fact]
    public async Task AClosedTodo_CannotBePlaced_OrSentToTheInbox()
    {
        var (w, mary, a) = await OneTodoAsync("a");
        await PlacedAsync(mary, a.Key);
        Value(await mary.Todos.PutTodoState(a.Key, new TodoStateRequest("dropped"), default));

        Assert.IsType<ConflictObjectResult>((await mary.Todos.PutTodoPlace(a.Key, new TodoPlaceRequest(), default)).Result);
        Assert.IsType<ConflictObjectResult>((await mary.Todos.PutTodoInbox(a.Key, default)).Result);

        Value(await mary.Todos.PutTodoState(a.Key, new TodoStateRequest("done"), default));
        Assert.IsType<ConflictObjectResult>((await mary.Todos.PutTodoPlace(a.Key, new TodoPlaceRequest(), default)).Result);
        Assert.IsType<ConflictObjectResult>((await mary.Todos.PutTodoInbox(a.Key, default)).Result);
        Assert.Null((await w.RowAsync(a.Key)).InboxAt);
    }

    [Fact]
    public async Task APlacedTodo_IsSentBackToTheInbox_KeepingItsRank_AndRepeatingItWritesNothing()
    {
        var (w, mary, a) = await OneTodoAsync("a");
        var b = await AddAsync(mary, "b");
        await PlacedAsync(mary, a.Key);
        await PlacedAsync(mary, b.Key);
        var rank = (await w.RowAsync(a.Key)).Rank;

        var sent = Value(await mary.Todos.PutTodoInbox(a.Key, default));
        Assert.Equal(Now, sent.InboxAt);
        Assert.Equal(rank, (await w.RowAsync(a.Key)).Rank);
        Assert.Equal(Shape(new[] { a.Key }, new[] { b.Key }), await ReadAsync(mary));
        var events = (await w.EventsAsync(a.Key)).Count;

        var again = Value(await mary.Todos.PutTodoInbox(a.Key, default));
        Assert.Equal(Now, again.InboxAt);
        Assert.Equal(events, (await w.EventsAsync(a.Key)).Count);
    }

    [Fact]
    public async Task ClosingATodo_TakesItOutOfTheInbox_AndReopeningPutsItBackOrPlacesIt()
    {
        var (w, mary, a) = await OneTodoAsync("a");
        var b = await AddAsync(mary, "b");
        var c = await AddAsync(mary, "c");
        await PlacedAsync(mary, a.Key);
        await PlacedAsync(mary, b.Key, after: a.Key);

        // Closed straight from the inbox: out of it, with the event.
        var closed = Value(await mary.Todos.PutTodoState(c.Key, new TodoStateRequest("done"), default));
        Assert.Null(closed.InboxAt);
        var out1 = Assert.Single(await InboxEventsAsync(mary, c.Key));
        Assert.Equal(JsonValueKind.Null, out1.Payload!.Value.GetProperty("to").ValueKind);

        // Reopened with no neighbours: nothing says where it goes, so it waits in the inbox.
        var reopened = Value(await mary.Todos.PutTodoState(c.Key, new TodoStateRequest("open"), default));
        Assert.Equal(Now, reopened.InboxAt);
        Assert.Equal(2, (await InboxEventsAsync(mary, c.Key)).Count);

        // Reopened between usable neighbours: placed, and no event.
        Value(await mary.Todos.PutTodoState(b.Key, new TodoStateRequest("done"), default));
        Assert.Single(await InboxEventsAsync(mary, b.Key)); // the placement alone
        var back = Value(await mary.Todos.PutTodoState(b.Key, new TodoStateRequest("open", AfterKey: a.Key), default));
        Assert.Null(back.InboxAt);
        Assert.Single(await InboxEventsAsync(mary, b.Key));
        Assert.Equal(Shape(new[] { c.Key }, new[] { a.Key, b.Key }), await ReadAsync(mary));

        // A neighbour that is no longer usable counts as none: the todo goes to the inbox rather than being refused.
        Value(await mary.Todos.PutTodoState(b.Key, new TodoStateRequest("done"), default));
        var unusable = Value(await mary.Todos.PutTodoState(b.Key, new TodoStateRequest("open", AfterKey: c.Key, BeforeKey: w.BoardIssueKey), default));
        Assert.Equal(Now, unusable.InboxAt);
    }

    [Fact]
    public async Task TheOpenRead_AnswersTheInboxNewestFirst_AndTheRest_AndAClosedReadHasNoInbox()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var a = await AddAsync(mary, "a");
        var b = await AddAsync(mary, "b");
        var c = await AddAsync(mary, "c");
        var d = await AddAsync(mary, "d");
        var e = await AddAsync(mary, "e");
        await PlacedAsync(mary, d.Key);
        await PlacedAsync(mary, e.Key);
        await w.EditRowAsync(a.Key, i => i.InboxAt = Now.AddHours(1));
        Value(await mary.Todos.PutTodoState(b.Key, new TodoStateRequest("done"), default));
        Value(await mary.Todos.PutTodoState(e.Key, new TodoStateRequest("dropped"), default));

        Assert.Equal(Shape(new[] { a.Key, c.Key }, new[] { d.Key }), await ReadAsync(mary));

        // limit and offset page the ranked todos alone.
        var f = await AddAsync(mary, "f");
        await PlacedAsync(mary, f.Key);
        var paged = Value(await mary.Lists.GetTodos("TODO", default, limit: 1, offset: 1));
        Assert.Equal([a.Key, c.Key], paged.Inbox.Select(x => x.Key));
        Assert.Equal([f.Key], paged.Ranked.Select(x => x.Key));
        Assert.All(paged.Inbox, card => Assert.NotNull(card.InboxAt));
        Assert.All(paged.Ranked, card => Assert.Null(card.InboxAt));

        var done = Value(await mary.Lists.GetTodos("TODO", default, state: "done", limit: 1));
        Assert.Empty(done.Inbox);
        Assert.Equal([b.Key], done.Ranked.Select(x => x.Key));
        Assert.Equal(Shape(Array.Empty<string>(), new[] { e.Key }), await ReadAsync(mary, "dropped"));
    }

    [Fact]
    public async Task PlacingTodos_NeverReordersTheBoardsIssues_EvenWhenTheColumnIsRenumbered()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var t1 = await AddAsync(mary, "t1");
        var t2 = await AddAsync(mary, "t2");
        await PlacedAsync(mary, t1.Key);
        await PlacedAsync(mary, t2.Key, after: t1.Key);
        await w.AddBoardIssuesAsync((2, 2500), (3, 4000));
        await w.RerankAsync(t1.Key, 2000);
        await w.RerankAsync(t2.Key, 3000);
        mary = await w.OpenAsync(w.Mary);
        var boardBefore = await w.BoardOrderAsync();

        // Each lands just above the last, in the gap between the board issue and t2: the gap halves until it closes.
        var added = new List<string>();
        var before = t2.Key;
        for (var i = 0; i < 14; i++)
        {
            var x = await AddAsync(mary, $"x{i}");
            await PlacedAsync(mary, x.Key, before: before);
            added.Insert(0, x.Key);
            before = x.Key;
        }

        Assert.Equal(boardBefore, await w.BoardOrderAsync());
        Assert.Equal(new[] { "AER-1", "AER-2", "AER-3" }, (await w.BoardOrderAsync()).ToArray());
        var ranked = (await RankedAsync(mary));
        Assert.Equal(new[] { t1.Key }.Concat(added).Append(t2.Key).ToArray(), ranked);
    }

    [Fact]
    public async Task TheBoardMovingItsIssues_NeverReordersAListsTodos_EvenWhenTheColumnIsRenumbered()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var t1 = await AddAsync(mary, "t1");
        var t2 = await AddAsync(mary, "t2");
        await PlacedAsync(mary, t1.Key);
        await PlacedAsync(mary, t2.Key, after: t1.Key);
        await w.AddBoardIssuesAsync((2, 1500), (3, 4000));
        mary = await w.OpenAsync(w.Mary);
        var todosBefore = (await RankedAsync(mary));

        // Board issues dropped again and again just above AER-3 close the gap and renumber the whole column, todos included.
        for (var i = 0; i < 14; i++)
        {
            await w.AddBoardIssuesAsync((10 + i, 0));
            Value(await mary.Issues.MoveIssue($"AER-{10 + i}", new IssueMoveRequest(w.Inbox.Id, null, "AER-3"), default));
        }

        Assert.Equal(todosBefore, (await RankedAsync(mary)));
        Assert.Equal(new[] { "AER-1", "AER-2" }.Concat(Enumerable.Range(10, 14).Select(n => $"AER-{n}")).Append("AER-3").ToArray(), (await w.BoardOrderAsync()).ToArray());
    }

    // ---- The today line ----

    private static async Task<(TodoWorld TodoWorld, TodoSession Mary, string A, string B, string C)> ThreePlacedAsync()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var a = await AddAsync(mary, "a");
        var b = await AddAsync(mary, "b");
        var c = await AddAsync(mary, "c");
        await PlacedAsync(mary, a.Key);
        await PlacedAsync(mary, b.Key, after: a.Key);
        await PlacedAsync(mary, c.Key, after: b.Key);
        return (w, mary, a.Key, b.Key, c.Key);
    }

    /// <summary>The caller's line as text: <c>under TODO-2: TODO-1, TODO-2</c>, or <c>at the top:</c> where nothing is today.</summary>
    private static string Line(string? after, params string[] today) =>
        $"{(after is null ? "at the top" : $"under {after}")}: {string.Join(", ", today)}";

    private static async Task<string> TodayAsync(TodoSession s)
    {
        var read = Value(await s.Lists.GetTodos("TODO", default));
        Assert.All(read.Inbox, card => Assert.False(card.Today, $"{card.Key} is in the inbox"));
        return Line(read.TodayAfterKey, read.Ranked.Where(c => c.Today).Select(c => c.Key).ToArray());
    }

    private static async Task<string[]> TodaySetAsync(TodoSession s) =>
        Value(await s.Lists.GetTodos("TODO", default)).Ranked.Where(c => c.Today).Select(c => c.Key).ToArray();

    private static async Task<string?> SetTodayAsync(TodoSession s, string? after) =>
        Value(await s.Lists.PutToday("TODO", new TodoTodayRequest(after), default)).TodayAfterKey;

    private static async Task<List<(Guid Person, long After)>> LinesAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        return (await db.ListTodayLines.IgnoreQueryFilters().AsNoTracking().OrderBy(l => l.Id).ToListAsync())
            .Select(l => (l.PersonId, l.AfterTodoId)).ToList();
    }

    private static readonly string AtTheTop = Line(null);

    [Fact]
    public async Task AMember_PutsTheirLineUnderATodo_AndAtTheTop()
    {
        var (_, mary, a, b, c) = await ThreePlacedAsync();

        Assert.Equal(b, await SetTodayAsync(mary, b));
        Assert.Equal(Line(b, a, b), await TodayAsync(mary));

        Assert.Equal(c, await SetTodayAsync(mary, $" {c.ToLowerInvariant()} "));
        Assert.Equal(Line(c, a, b, c), await TodayAsync(mary));

        Assert.Null(await SetTodayAsync(mary, ""));
        Assert.Equal(AtTheTop, await TodayAsync(mary));
        Assert.Null(await SetTodayAsync(mary, null));
    }

    [Fact]
    public async Task AMemberWithNoLine_HasItAtTheTop_AndNothingIsToday()
    {
        var (w, mary, _, _, _) = await ThreePlacedAsync();

        Assert.Equal(AtTheTop, await TodayAsync(mary));
        Assert.Empty(await LinesAsync(w));

        // Putting it at the top when it is there already writes nothing.
        Assert.Null(await SetTodayAsync(mary, null));
        Assert.Empty(await LinesAsync(w));
    }

    [Fact]
    public async Task ALine_CanOnlyGoUnderAnOpenPlacedTodoOfTheList_AndARefusalWritesNothing()
    {
        var (w, mary, a, b, _) = await ThreePlacedAsync();
        var waiting = await AddAsync(mary, "waiting");
        var closed = await AddAsync(mary, "closed");
        await PlacedAsync(mary, closed.Key);
        Value(await mary.Todos.PutTodoState(closed.Key, new TodoStateRequest("done"), default));
        await SetTodayAsync(mary, a);

        foreach (var bad in new[] { waiting.Key, closed.Key, w.BoardIssueKey, "TODO-99", "NOPE-1", "nonsense", "TODO-" })
            Assert.Equal("afterKey must be an open todo of this list that has been placed",
                Refusal(await mary.Lists.PutToday("TODO", new TodoTodayRequest(bad), default)));

        Assert.Equal(Line(a, a), await TodayAsync(mary));
        Assert.Single(await LinesAsync(w));
        Assert.Equal(b, await SetTodayAsync(mary, b));
    }

    [Fact]
    public async Task ATodoPlacedAboveTheLine_IsToday_AndOneBelowIsNot()
    {
        var (_, mary, a, b, c) = await ThreePlacedAsync();
        await SetTodayAsync(mary, b);

        var above = await AddAsync(mary, "above");
        var below = await AddAsync(mary, "below");
        await PlacedAsync(mary, above.Key, before: a);
        await PlacedAsync(mary, below.Key, after: c);

        Assert.Equal(Line(b, above.Key, a, b), await TodayAsync(mary));

        // One placed between two todos above the line is above it; one placed straight under the anchor is below it.
        var between = await AddAsync(mary, "between");
        await PlacedAsync(mary, between.Key, after: a, before: b);
        Assert.Contains(between.Key, await TodaySetAsync(mary));
        var under = await AddAsync(mary, "under");
        await PlacedAsync(mary, under.Key, after: b, before: c);
        Assert.DoesNotContain(under.Key, await TodaySetAsync(mary));
        Assert.DoesNotContain(below.Key, await TodaySetAsync(mary));
    }

    [Fact]
    public async Task AnInboxTodo_IsNeverToday()
    {
        var (_, mary, a, b, c) = await ThreePlacedAsync();
        await SetTodayAsync(mary, c);

        Value(await mary.Todos.PutTodoInbox(a, default));

        var today = await TodaySetAsync(mary);
        Assert.Equal([b, c], today);
        Assert.DoesNotContain(a, today);
    }

    [Fact]
    public async Task EachMember_HoldsTheirOwnLine_AndReadsOnlyThat()
    {
        var (w, mary, a, b, c) = await ThreePlacedAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        await SetTodayAsync(mary, a);
        Assert.Equal(AtTheTop, await TodayAsync(joe));

        await SetTodayAsync(joe, c);
        Assert.Equal(Line(a, a), await TodayAsync(mary));
        Assert.Equal(Line(c, a, b, c), await TodayAsync(joe));

        // Mary moving hers leaves Joe's alone, and the other way about.
        await SetTodayAsync(mary, b);
        Assert.Equal(Line(c, a, b, c), await TodayAsync(joe));
        Assert.Null(await SetTodayAsync(joe, null));
        Assert.Equal(Line(b, a, b), await TodayAsync(mary));
        Assert.Single(await LinesAsync(w));
    }

    [Theory]
    [InlineData("done")]
    [InlineData("dropped")]
    [InlineData("inbox")]
    [InlineData("replace")]
    public async Task TheLine_HoldsItsPlace_WhenTheTodoItSitsUnderLeavesTheRank(string how)
    {
        var (_, mary, a, b, c) = await ThreePlacedAsync();
        await SetTodayAsync(mary, b);

        switch (how)
        {
            case "inbox": Value(await mary.Todos.PutTodoInbox(b, default)); break;
            case "replace": await PlacedAsync(mary, b, after: c); break;
            default: Value(await mary.Todos.PutTodoState(b, new TodoStateRequest(how), default)); break;
        }

        // The line is under the todo that was above b, not carried off with b.
        Assert.Equal(Line(a, a), await TodayAsync(mary));
    }

    [Fact]
    public async Task TheLine_StepsUpOnceMore_WhenTheTodoItSteppedToLeavesToo_AndEndsAtTheTop()
    {
        var (w, mary, a, b, c) = await ThreePlacedAsync();
        await SetTodayAsync(mary, c);

        Value(await mary.Todos.PutTodoState(c, new TodoStateRequest("done"), default));
        Assert.Equal(Line(b, a, b), await TodayAsync(mary));
        Value(await mary.Todos.PutTodoState(b, new TodoStateRequest("dropped"), default));
        Assert.Equal(Line(a, a), await TodayAsync(mary));
        Value(await mary.Todos.PutTodoState(a, new TodoStateRequest("done"), default));

        Assert.Equal(AtTheTop, await TodayAsync(mary));
        Assert.Empty(await LinesAsync(w));
    }

    [Fact]
    public async Task EveryMembersLine_StepsUp_WhenTheirTodoLeaves_NotJustTheCallers()
    {
        var (w, mary, a, b, _) = await ThreePlacedAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);
        await SetTodayAsync(mary, b);
        await SetTodayAsync(joe, b);

        Value(await mary.Todos.PutTodoState(b, new TodoStateRequest("done"), default));

        Assert.Equal(Line(a, a), await TodayAsync(mary));
        Assert.Equal(Line(a, a), await TodayAsync(joe));
    }

    [Fact]
    public async Task ARenumberOfTheRank_DoesNotMoveTheLine()
    {
        var (_, mary, a, b, _) = await ThreePlacedAsync();
        await SetTodayAsync(mary, a);
        var before = await TodayAsync(mary);

        // Each lands between a and the todo placed last, closing the gap until the column is renumbered.
        var next = b;
        for (var i = 0; i < 14; i++)
        {
            var x = await AddAsync(mary, $"x{i}");
            await PlacedAsync(mary, x.Key, after: a, before: next);
            next = x.Key;
        }

        Assert.Equal(before, await TodayAsync(mary));
        Assert.Equal(Line(a, a), await TodayAsync(mary));
    }

    [Fact]
    public async Task MovingTheLine_WritesNoEvent_AndLeavesEveryUpdatedAt()
    {
        var (w, mary, a, b, c) = await ThreePlacedAsync();
        var keys = new[] { a, b, c };
        foreach (var key in keys) await w.EditRowAsync(key, i => i.UpdatedAt = Now.AddDays(-1));
        mary = await w.OpenAsync(w.Mary); // a fresh context, so no todo is held with the time the edit replaced
        var events = new Dictionary<string, int>();
        foreach (var key in keys) events[key] = (await w.EventsAsync(key)).Count;

        await SetTodayAsync(mary, b);
        await SetTodayAsync(mary, c);
        await SetTodayAsync(mary, null);

        foreach (var key in keys)
        {
            Assert.Equal(Now.AddDays(-1), (await w.RowAsync(key)).UpdatedAt);
            Assert.Equal(events[key], (await w.EventsAsync(key)).Count);
        }
    }

    [Fact]
    public async Task ClosingTheTodoALineSitsUnder_AddsTheEventsItAlwaysDid_AndTouchesNoOtherTodo()
    {
        var (w, mary, a, b, c) = await ThreePlacedAsync();
        foreach (var key in new[] { a, b, c }) await w.EditRowAsync(key, i => i.UpdatedAt = Now.AddDays(-1));
        mary = await w.OpenAsync(w.Mary);
        var aEvents = (await w.EventsAsync(a)).Count;
        var cEvents = (await w.EventsAsync(c)).Count;
        var bEvents = (await w.EventsAsync(b)).Count;
        await SetTodayAsync(mary, b);

        Value(await mary.Todos.PutTodoState(b, new TodoStateRequest("done"), default));

        Assert.Equal(bEvents + 1, (await w.EventsAsync(b)).Count);
        Assert.Equal(EfHatchIssueEvent.StatusChanged, (await w.EventsAsync(b)).OrderBy(e => e.Id).Last().Kind);
        Assert.Equal(Now, (await w.RowAsync(b)).UpdatedAt);
        foreach (var key in new[] { a, c }) Assert.Equal(Now.AddDays(-1), (await w.RowAsync(key)).UpdatedAt);
        Assert.Equal(aEvents, (await w.EventsAsync(a)).Count);
        Assert.Equal(cEvents, (await w.EventsAsync(c)).Count);
    }

    [Fact]
    public async Task TakingAPersonOffTheList_RemovesTheirLine_AndKeepsTheOthers()
    {
        var (w, mary, a, b, _) = await ThreePlacedAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);
        await SetTodayAsync(mary, a);
        await SetTodayAsync(joe, b);
        Assert.Equal(2, (await LinesAsync(w)).Count);

        Value(await mary.Lists.DeleteMember("TODO", w.Joe.Id, default));

        var left = Assert.Single(await LinesAsync(w));
        Assert.Equal(w.Mary.Id, left.Person);
        Assert.Equal(Line(a, a), await TodayAsync(mary));
    }

    [Fact]
    public async Task ALine_ReadsAsTheTop_WhenItsTodoIsNoLongerOpenAndPlaced()
    {
        var (w, mary, a, b, _) = await ThreePlacedAsync();
        await SetTodayAsync(mary, b);

        // A path that closed the todo without stepping the line up, as a hand edit would.
        await w.CloseAsync(b);

        Assert.Equal(AtTheTop, await TodayAsync(mary));
        Assert.Equal(a, await SetTodayAsync(mary, a));
    }

    [Fact]
    public async Task TheTodayLine_IsAMembersAlone_ToAnAdminAndEveryKeyTheListIsAbsent()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await AddAsync(mary, "a");
        await PlacedAsync(mary, todo.Key);

        foreach (var (who, session) in new[] { ("an admin", await w.OpenAsync(w.Admin)), ("a key", await w.OpenKeyAsync()) })
        {
            Assert.True((await session.Lists.PutToday("TODO", new TodoTodayRequest(todo.Key), default)).Result is NotFoundResult, who);
            Assert.True((await session.Lists.PutToday("TODO", new TodoTodayRequest(null), default)).Result is NotFoundResult, who);
        }

        Assert.Empty(await LinesAsync(w));
    }

    // ---- Helpers ----

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    private static IssueDto Created(ActionResult<IssueDto> result)
    {
        var created = Assert.IsType<CreatedResult>(result.Result);
        return Assert.IsType<IssueDto>(created.Value);
    }

    private static string Refusal<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value!.ToString()!;
}
