using System.Text;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A queue of changes, taken in one request: each one applied through the route that makes that write on its own, saved on
/// its own, and answered under its own id. Every case runs the way a request does - the caller's lists are let through first,
/// as <see cref="TakesListsAttribute"/> asks, and then the action runs.
/// </summary>
/// <remarks>
/// The question each kind is held to is whether it is the single route: the same write is sent through both doors into two
/// houses that were set up alike, and the whole of what each wrote - every todo, event, comment and today line - must read the
/// same. A refusal is held to the single route's own sentence.
/// </remarks>
public class TodoChangesControllerTests
{
    // ---- Each kind is the single route ----

    [Fact]
    public async Task Make_WritesWhatTheSingleRouteWrites_EventsIncluded()
    {
        await SameThroughBothDoors(
            setup: (_, _) => Task.CompletedTask,
            single: async (w, s) => Created(await s.Lists.AddTodo("TODO",
                new TodoCreateRequest("  Sweep the hall ", "Before the service", "2026-12-24", new AssigneeRequest("person", w.Joe.Id),
                    new AskedByRequest("Ruth"), new SourceRequest("email", "can you?", "https://example.test/mail/1", "Gate thread"), NeedsTicket: true), default)),
            queued: async (w, s) => Written(await Send(s, new
            {
                id = Guid.NewGuid(), kind = "make", list = "TODO",
                fields = new
                {
                    title = "  Sweep the hall ", description = "Before the service", dueAt = "2026-12-24",
                    assignee = new { kind = "person", id = w.Joe.Id }, askedBy = new { name = "Ruth" },
                    source = new { kind = "email", quote = "can you?", link = "https://example.test/mail/1", name = "Gate thread" }, needsTicket = true,
                },
            }), "TODO-1"),
            memberAdded: w => w.AddMemberAsync(w.Joe));
    }

    [Fact]
    public async Task Edit_WritesWhatTheSingleRouteWrites_EventsIncluded()
    {
        await SameThroughBothDoors(
            setup: async (_, s) => Created(await s.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", "old", null, null), default)),
            single: async (_, s) => Value(await s.Issues.PatchIssue("TODO-1",
                new IssuePatchRequest("Sweep well", "new words", null, null, null, null, "2026-12-30", null, null, null,
                    Source: new SourceRequest("meeting", null, null, "Fernhill weekly"), NeedsTicket: true), default)),
            queued: async (_, s) => Written(await Send(s, new
            {
                id = Guid.NewGuid(), kind = "edit", todo = "TODO-1",
                fields = new
                {
                    title = new { to = "Sweep well" }, description = new { to = "new words" }, dueAt = new { to = "2026-12-30" },
                    source = new { to = new { kind = "meeting", name = "Fernhill weekly" } }, needsTicket = new { to = true },
                },
            }), "TODO-1"));
    }

    [Fact]
    public async Task Edit_OfNeedsTicket_WritesOneEvent_HoweverOftenItIsSent_AndIgnoresAWas()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        // A was sent beside a flag is ignored: a flag is last write wins.
        for (var i = 0; i < 3; i++)
            Written(await Send(mary, new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { needsTicket = new { to = true, was = true } } }), "TODO-1");

        Assert.True((await w.RowAsync("TODO-1")).NeedsTicket);
        var events = (await w.EventsAsync("TODO-1")).Where(e => e.Kind == EfHatchIssueEvent.NeedsTicketChanged).ToList();
        Assert.Single(events);
        Assert.Equal("""{"from":false,"to":true}""", events[0].Payload);
    }

    [Fact]
    public async Task Make_WithNeedsTicket_HoldsIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep", needsTicket = true } }), "TODO-1");

        Assert.True((await w.RowAsync("TODO-1")).NeedsTicket);
    }

    [Fact]
    public async Task State_WritesWhatTheSingleRouteWrites_ClosingAndReopeningBetweenNeighbours()
    {
        await SameThroughBothDoors(
            setup: async (_, s) => await ThreePlacedAsync(s),
            single: async (_, s) =>
            {
                Value(await s.Todos.PutTodoState("TODO-2", new TodoStateRequest("done"), default));
                Value(await s.Todos.PutTodoState("TODO-2", new TodoStateRequest("open", "TODO-1", "TODO-3"), default));
                Value(await s.Todos.PutTodoState("TODO-3", new TodoStateRequest("dropped"), default));
            },
            queued: async (_, s) =>
            {
                var results = await Send(s,
                    new { id = Guid.NewGuid(), kind = "state", todo = "TODO-2", state = "done" },
                    new { id = Guid.NewGuid(), kind = "state", todo = "TODO-2", state = "open", afterKey = "TODO-1", beforeKey = "TODO-3" },
                    new { id = Guid.NewGuid(), kind = "state", todo = "TODO-3", state = "dropped" });
                Assert.All(results, r => Assert.Equal("written", r.Outcome));
            });
    }

    [Fact]
    public async Task Place_WritesWhatTheSingleRouteWrites_EventsIncluded()
    {
        await SameThroughBothDoors(
            setup: async (_, s) =>
            {
                for (var i = 1; i <= 4; i++) Created(await s.Lists.AddTodo("TODO", new TodoCreateRequest($"T{i}", null, null, null), default));
                Value(await s.Todos.PutTodoPlace("TODO-1", new TodoPlaceRequest(), default));
                Value(await s.Todos.PutTodoPlace("TODO-2", new TodoPlaceRequest("TODO-1", null), default));
            },
            single: async (_, s) =>
            {
                Value(await s.Todos.PutTodoPlace("TODO-3", new TodoPlaceRequest("TODO-1", "TODO-2"), default));
                Value(await s.Todos.PutTodoPlace("TODO-4", new TodoPlaceRequest(null, "TODO-1"), default));
            },
            queued: async (_, s) =>
            {
                var results = await Send(s,
                    new { id = Guid.NewGuid(), kind = "place", todo = "TODO-3", above = new[] { "TODO-1" }, below = new[] { "TODO-2" } },
                    new { id = Guid.NewGuid(), kind = "place", todo = "TODO-4", above = Array.Empty<string>(), below = new[] { "TODO-1" } });
                Assert.All(results, r => Assert.Equal("written", r.Outcome));
            });
    }

    [Fact]
    public async Task Place_OfTheTodoTheLineSitsUnder_StepsTheLineUp_AsTheSingleRouteDoes()
    {
        await SameThroughBothDoors(
            setup: async (_, s) =>
            {
                await ThreePlacedAsync(s);
                Value(await s.Lists.PutToday("TODO", new TodoTodayRequest("TODO-2"), default));
            },
            single: async (_, s) => Value(await s.Todos.PutTodoPlace("TODO-2", new TodoPlaceRequest("TODO-3", null), default)),
            queued: async (_, s) => Written(await Send(s, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-2", above = new[] { "TODO-3" }, below = Array.Empty<string>() }), "TODO-2"));
    }

    [Fact]
    public async Task Place_OfTheTodoTheLineSitsUnder_LeavesTheLineUnderTheTodoAboveIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Value(await mary.Lists.PutToday("TODO", new TodoTodayRequest("TODO-2"), default));

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-2", above = new[] { "TODO-3" }, below = Array.Empty<string>() }), "TODO-2");

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        Assert.Equal(["TODO-1", "TODO-3", "TODO-2"], full.Open.Select(t => t.Key));
        Assert.Equal("TODO-1", full.TodayAfterKey);
    }

    [Fact]
    public async Task Place_OfTheTodoTheLineSitsUnder_StepsTheLineUp_EvenWhenTheColumnIsRenumberedByIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        for (var i = 1; i <= 8; i++) Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest($"T{i}", null, null, null), default));
        Value(await mary.Todos.PutTodoPlace("TODO-1", new TodoPlaceRequest(), default));
        for (var i = 2; i <= 8; i++) Value(await mary.Todos.PutTodoPlace($"TODO-{i}", new TodoPlaceRequest($"TODO-{i - 1}", null), default));
        Value(await mary.Lists.PutToday("TODO", new TodoTodayRequest("TODO-4"), default));

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-6", above = Array.Empty<string>(), below = new[] { "TODO-1", "TODO-2", "TODO-3", "TODO-4", "TODO-5" } }), "TODO-6");
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-4", above = new[] { "TODO-5", "TODO-3", "TODO-2", "TODO-1", "TODO-6" }, below = new[] { "TODO-7", "TODO-8" } }), "TODO-4");

        var full = Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(await mary.Lists.GetListFull("TODO", default)).Value);
        Assert.Equal(["TODO-6", "TODO-1", "TODO-2", "TODO-3", "TODO-5", "TODO-4", "TODO-7", "TODO-8"], full.Open.Select(t => t.Key));
        Assert.Equal("TODO-3", full.TodayAfterKey);
    }

    [Fact]
    public async Task Comment_WritesWhatTheSingleRouteWrites_EventsIncluded()
    {
        await SameThroughBothDoors(
            setup: async (_, s) => Created(await s.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default)),
            single: async (_, s) => Value(await s.Thread.AddComment("TODO-1", new CommentCreateRequest("  Done by hand "), default)),
            queued: async (_, s) => Written(await Send(s, new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "  Done by hand " }), "TODO-1"));
    }

    [Fact]
    public async Task Today_WritesWhatTheSingleRouteWrites_AndAnswersTheListsKey()
    {
        await SameThroughBothDoors(
            setup: async (_, s) => await ThreePlacedAsync(s),
            single: async (_, s) =>
            {
                Value(await s.Lists.PutToday("TODO", new TodoTodayRequest("TODO-2"), default));
            },
            queued: async (_, s) => Written(await Send(s, new { id = Guid.NewGuid(), kind = "today", list = "todo", after = "TODO-2" }), "TODO"));
    }

    [Fact]
    public async Task Today_WithNothingAfter_PutsTheLineAtTheTop()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Value(await mary.Lists.PutToday("TODO", new TodoTodayRequest("TODO-2"), default));

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "today", list = "TODO", after = "" }), "TODO");

        Assert.Empty(await w.TodayLinesAsync());
    }

    // ---- Each kind refuses what the single route refuses, in its words ----

    [Fact]
    public async Task Make_RefusesWhatTheSingleRouteRefuses_InItsWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var single = Said((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("  ", null, null, null), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "  " } });

        Refused(queued, single);
        Assert.Equal("a todo needs a title", single);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task Make_GivenToAKey_IsRefusedInTheSingleRoutesWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var single = Said((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, new AssigneeRequest("key", w.AKey.Id)), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep", assignee = new { kind = "key", id = w.AKey.Id } } });

        Refused(queued, single);
        Assert.Contains("not to a key", single);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task Edit_RefusesWhatTheSingleRouteRefuses_InItsWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var single = Said((await mary.Issues.PatchIssue("TODO-1", new IssuePatchRequest(null, null, null, 3, null, null, null, null, null, null), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { statusId = new { to = 3 } } });

        Refused(queued, single);
        Assert.Equal("a todo has no column - it is open until it is done", single);
    }

    [Fact]
    public async Task Edit_ToNull_IsRefused_AndAnUnknownFieldIsRefusedByName()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = new { to = (string?)null } } },
            new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { colour = new { to = "red" } } },
            new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = "Sweep well" } });

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.Contains("title cannot be set to null", results[0].Reason);
        Assert.Equal("a todo has no field called \"colour\"", results[1].Reason);
        Assert.Contains("\"to\"", results[2].Reason);
        Assert.Equal("Sweep", (await w.RowAsync("TODO-1")).Title);
    }

    [Fact]
    public async Task State_RefusesWhatTheSingleRouteRefuses_InItsWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var single = Said((await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest("stuck"), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "stuck" });

        Refused(queued, single);
    }

    [Fact]
    public async Task Place_RefusesWhatTheSingleRouteRefuses_InItsWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Value(await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest("done"), default));

        var single = Said((await mary.Todos.PutTodoPlace("TODO-1", new TodoPlaceRequest(), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-1", above = Array.Empty<string>(), below = Array.Empty<string>() });

        Refused(queued, single);
        Assert.Contains("is closed", single);
    }

    [Fact]
    public async Task Comment_RefusesWhatTheSingleRouteRefuses_InItsWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var single = Said((await mary.Thread.AddComment("TODO-1", new CommentCreateRequest("   "), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "   " });

        Refused(queued, single);
        Assert.Empty(await w.CommentsAsync("TODO-1"));
    }

    [Fact]
    public async Task Today_RefusesWhatTheSingleRouteRefuses_InItsWords()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Still in the inbox", null, null, null), default));

        var single = Said((await mary.Lists.PutToday("TODO", new TodoTodayRequest("TODO-1"), default)).Result);
        var queued = await Send(mary, new { id = Guid.NewGuid(), kind = "today", list = "TODO", after = "TODO-1" });

        Refused(queued, single);
        Assert.Empty(await w.TodayLinesAsync());
    }

    // ---- Each change is saved on its own ----

    [Fact]
    public async Task ARefusedChangeInTheMiddle_LeavesTheEarlierWritten_AndDoesNotStopTheLater()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        var results = await Send(mary,
            new { id = first, kind = "make", list = "TODO", fields = new { title = "One" } },
            new { id = second, kind = "state", todo = "TODO-1", state = "stuck" },
            new { id = third, kind = "make", list = "TODO", fields = new { title = "Three" } });

        Assert.Equal([first, second, third], results.Select(r => r.Id));
        Assert.Equal(["written", "refused", "written"], results.Select(r => r.Outcome));
        Assert.Equal(["TODO-1", null, "TODO-2"], results.Select(r => r.Key));
        Assert.NotNull(results[1].Reason);
        Assert.Null(results[0].Reason);
        Assert.Equal("Three", (await w.RowAsync("TODO-2")).Title);
    }

    [Fact]
    public async Task AKindThatThrows_IsRefused_LeavesNothingOfItBehind_AndTheNextChangeRuns()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var boom = Guid.NewGuid();
        var results = await Send(mary.ChangesPlus(new Boom()),
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "One" } },
            new { id = boom, kind = "boom" },
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Three" } });

        Assert.Equal(["written", "refused", "written"], results.Select(r => r.Outcome));
        Assert.Equal(TodoChangeQueue.CouldNotBeWritten, results[1].Reason);

        // The row the kind staged before it threw was dropped, not carried into the next change's save.
        Assert.Equal(2, await w.CountIssuesAsync("TODO"));
        Assert.Equal("Three", (await w.RowAsync("TODO-2")).Title);
    }

    [Fact]
    public async Task AnUnknownKind_AndARepeatedId_AreRefusedEntries()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var same = Guid.NewGuid();
        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "juggle", todo = "TODO-1" },
            new { id = Guid.NewGuid(), todo = "TODO-1" },
            new { id = same, kind = "comment", todo = "TODO-1", body = "once" },
            new { id = same, kind = "comment", todo = "TODO-1", body = "twice" });

        Assert.Equal(["refused", "refused", "written", "refused"], results.Select(r => r.Outcome));
        Assert.Contains("\"juggle\"", results[0].Reason);
        Assert.Equal("a change needs a kind", results[1].Reason);
        Assert.Contains("has this id", results[3].Reason);
        Assert.Equal(same, results[3].Id);
        Assert.Equal(["once"], (await w.CommentsAsync("TODO-1")).Select(c => c.Body));
    }

    // ---- A todo made in the request is named by the id of the change that made it ----

    [Fact]
    public async Task ATodoMadeInTheRequest_IsNamedByTheIdOfItsChange_ByEveryKindThatNamesATodo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var made = Guid.NewGuid();
        var results = await Send(mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" } },
            new { id = Guid.NewGuid(), kind = "edit", todo = made, fields = new { title = new { to = "Sweep well" } } },
            new { id = Guid.NewGuid(), kind = "comment", todo = made, body = "started" },
            new { id = Guid.NewGuid(), kind = "place", todo = made, above = Array.Empty<string>(), below = Array.Empty<string>() },
            new { id = Guid.NewGuid(), kind = "today", list = "TODO", after = made },
            new { id = Guid.NewGuid(), kind = "state", todo = made, state = "done" });

        Assert.All(results, r => Assert.Equal("written", r.Outcome));
        Assert.Equal("TODO-1", results[0].Key);
        Assert.Equal(["TODO-1", "TODO-1", "TODO-1", "TODO", "TODO-1"], results.Skip(1).Select(r => r.Key));

        var row = await w.RowAsync("TODO-1");
        Assert.Equal("Sweep well", row.Title);
        Assert.Equal(w.Done.Id, row.StatusId);
        Assert.Equal(["started"], (await w.CommentsAsync("TODO-1")).Select(c => c.Body));
    }

    [Fact]
    public async Task APlaceCanNameATodoMadeInTheRequestAsANeighbour()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var results = await Send(mary,
            new { id = a, kind = "make", list = "TODO", fields = new { title = "A" } },
            new { id = b, kind = "make", list = "TODO", fields = new { title = "B" } },
            new { id = Guid.NewGuid(), kind = "place", todo = a, above = Array.Empty<string>(), below = Array.Empty<string>() },
            new { id = Guid.NewGuid(), kind = "place", todo = b, above = new[] { a.ToString() }, below = Array.Empty<string>() });

        Assert.All(results, r => Assert.Equal("written", r.Outcome));
        Assert.Equal(["TODO-1", "TODO-2"], await RankedAsync(mary));
    }

    [Fact]
    public async Task WhereTheMakingWasRefused_EveryChangeThatNamesItIsRefused_SayingItWasNeverMade()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var made = Guid.NewGuid();
        var results = await Send(mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "" } },
            new { id = Guid.NewGuid(), kind = "edit", todo = made, fields = new { title = new { to = "x" } } },
            new { id = Guid.NewGuid(), kind = "comment", todo = made, body = "x" },
            new { id = Guid.NewGuid(), kind = "place", todo = made, above = Array.Empty<string>(), below = Array.Empty<string>() },
            new { id = Guid.NewGuid(), kind = "state", todo = made, state = "done" },
            new { id = Guid.NewGuid(), kind = "today", list = "TODO", after = made });

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.Equal("a todo needs a title", results[0].Reason);
        Assert.All(results.Skip(1), r => Assert.Equal("that todo was never made", r.Reason));
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task AnIdThatNoEarlierMakeHas_IsRefused_AsIsTheIdOfAChangeThatMadeNothing()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var comment = Guid.NewGuid();
        var results = await Send(mary,
            new { id = comment, kind = "comment", todo = "TODO-1", body = "a note" },
            new { id = Guid.NewGuid(), kind = "comment", todo = comment, body = "on the note" },
            new { id = Guid.NewGuid(), kind = "comment", todo = Guid.NewGuid(), body = "on nothing" });

        Assert.Equal(["written", "refused", "refused"], results.Select(r => r.Outcome));
        Assert.All(results.Skip(1), r => Assert.Contains("no change of yours", r.Reason));
    }

    // ---- A place names the todos it goes between ----

    [Fact]
    public async Task APlace_SkipsANeighbourThatHasBeenClosed_AndUsesTheNearestThatIsStillInTheRank()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("D", null, null, null), default));
        Value(await mary.Todos.PutTodoState("TODO-2", new TodoStateRequest("done"), default));

        // B is closed, so D goes just under A, the nearest above it that is still ranked.
        var results = await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-4", above = new[] { "TODO-2", "TODO-1" }, below = Array.Empty<string>() });

        Written(results, "TODO-4");
        Assert.Equal(["TODO-1", "TODO-4", "TODO-3"], await RankedAsync(mary));
    }

    [Fact]
    public async Task APlace_UsesTheNearestBelowThatQualifies_AndAnInboxedOrUnknownNeighbourIsPassedOver()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("D", null, null, null), default));
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("E", null, null, null), default));

        // TODO-5 is still in the inbox and TODO-99 is nothing: the nearest below that qualifies is TODO-3.
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-4", above = Array.Empty<string>(), below = new[] { "TODO-5", "TODO-99", "TODO-3" } }), "TODO-4");

        Assert.Equal(["TODO-1", "TODO-2", "TODO-4", "TODO-3"], await RankedAsync(mary));
    }

    [Fact]
    public async Task APlaceWithNoNeighbourLeft_GoesToTheTopOfTheRank()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("D", null, null, null), default));
        Value(await mary.Todos.PutTodoState("TODO-2", new TodoStateRequest("done"), default));
        Value(await mary.Todos.PutTodoState("TODO-3", new TodoStateRequest("dropped"), default));

        // Both names it was put between are closed now; nothing left on either side.
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-4", above = new[] { "TODO-2" }, below = new[] { "TODO-3" } }), "TODO-4");
        Assert.Equal(["TODO-4", "TODO-1"], await RankedAsync(mary));

        // And so does one that names nobody at all.
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("E", null, null, null), default));
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "place", todo = "TODO-5", above = Array.Empty<string>(), below = Array.Empty<string>() }), "TODO-5");
        Assert.Equal(["TODO-5", "TODO-4", "TODO-1"], await RankedAsync(mary));

        // The todo leaves the inbox, as it does by the route.
        Assert.Null((await w.RowAsync("TODO-5")).InboxAt);
    }

    [Fact]
    public async Task TwoPlacesOfTheSameTodo_NeverClash_TheLastToArriveStands()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "place", todo = "TODO-3", above = Array.Empty<string>(), below = new[] { "TODO-1" } },
            new { id = Guid.NewGuid(), kind = "place", todo = "TODO-3", above = new[] { "TODO-1" }, below = new[] { "TODO-2" } });

        Assert.All(results, r => Assert.Equal("written", r.Outcome));
        Assert.Equal(["TODO-1", "TODO-3", "TODO-2"], await RankedAsync(mary));
    }

    [Fact]
    public async Task APlace_NamingMoreThanFiveOnASide_IsRefused()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        var six = new[] { "TODO-1", "TODO-2", "TODO-1", "TODO-2", "TODO-1", "TODO-2" };

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "place", todo = "TODO-3", above = six, below = Array.Empty<string>() },
            new { id = Guid.NewGuid(), kind = "place", todo = "TODO-3", above = Array.Empty<string>(), below = six },
            new { id = Guid.NewGuid(), kind = "place", todo = "TODO-3", above = six.Take(5), below = six.Take(5) });

        Assert.Equal(["refused", "refused", "written"], results.Select(r => r.Outcome));
        Assert.Equal("above names at most 5 todos, nearest first", results[0].Reason);
        Assert.Equal("below names at most 5 todos, nearest first", results[1].Reason);
    }

    // ---- Nothing is refused because somebody else changed something ----

    [Fact]
    public async Task ACommentOnATodoThatWasClosedMeanwhile_AndAMakeIntoAListThatHasMoved_AreWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        Value(await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest("dropped"), default));
        Value(await mary.Todos.PutTodoState("TODO-2", new TodoStateRequest("done"), default));
        await w.EditRowAsync("TODO-3", i => i.Title = "renamed by somebody else");

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "on a dropped one" },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-2", body = "on a done one" },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-3", body = "on a renamed one" },
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "New" } });

        Assert.All(results, r => Assert.Equal("written", r.Outcome));
    }

    // ---- The whole request ----

    [Fact]
    public async Task AnEmptyQueue_IsAnsweredWithNoEntries()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        Assert.Empty(await Send(mary));
    }

    [Fact]
    public async Task MoreThanFiveHundredChanges_AreRefusedWhole_NamingTheLimit_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var many = Enumerable.Range(0, 501).Select(_ => (object)new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "x" } }).ToArray();
        var answer = await mary.Changes.PostChanges(Request(many), default);

        var sentence = Assert.IsType<BadRequestObjectResult>(answer.Result).Value!.ToString()!;
        Assert.Contains("500", sentence);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task FiveHundredChanges_AreTaken()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var many = Enumerable.Range(0, 500).Select(i => (object)new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = $"note {i}" }).ToArray();
        var results = await Send(mary, many);

        Assert.Equal(500, results.Count);
        Assert.All(results, r => Assert.Equal("written", r.Outcome));
        Assert.Equal(500, (await w.CommentsAsync("TODO-1")).Count);
    }

    [Fact]
    public async Task AChangeWithNoUuidForAnId_RefusesTheWholeRequest_NamingItsPosition_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        foreach (var bad in new object[]
        {
            new { id = "TODO-3", kind = "make", list = "TODO", fields = new { title = "x" } },
            new { id = "not a uuid", kind = "make", list = "TODO", fields = new { title = "x" } },
            new { kind = "make", list = "TODO", fields = new { title = "x" } },
            new { id = 7, kind = "make", list = "TODO", fields = new { title = "x" } },
        })
        {
            var answer = await mary.Changes.PostChanges(
                Request(new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "first" } }, bad), default);

            var sentence = Assert.IsType<BadRequestObjectResult>(answer.Result).Value!.ToString()!;
            Assert.StartsWith("change 2 ", sentence);
        }

        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task AChangeThatIsNotAnObject_AndABodyWithNoChanges_AreRefusedWhole()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var notAnObject = new TodoChangesRequest([JsonSerializer.SerializeToElement("make a todo")]);
        Assert.StartsWith("change 1 is not an object", Assert.IsType<BadRequestObjectResult>((await mary.Changes.PostChanges(notAnObject, default)).Result).Value!.ToString());

        Assert.IsType<BadRequestObjectResult>((await mary.Changes.PostChanges(new TodoChangesRequest(null), default)).Result);
    }

    // ---- The wire ----

    [Fact]
    public async Task ABodyAsAPhoneSendsIt_IsReadAsTheRequest_AndTheAnswerLeavesOutWhatItDoesNotCarry()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();
        var stuck = Guid.NewGuid();

        // The options the host reads a body with, and writes an answer with.
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var body = $$"""
            { "changes": [
                { "id": "{{made}}", "kind": "make", "list": "TODO", "fields": { "title": "Sweep", "dueAt": "2026-12-24" } },
                { "id": "{{stuck}}", "kind": "state", "todo": "{{made}}", "state": "stuck" }
            ] }
            """;

        var request = JsonSerializer.Deserialize<TodoChangesRequest>(body, web)!;
        var answer = Assert.IsType<TodoChangesAnswer>((await mary.Changes.PostChanges(request, default)).Value);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(answer, web));
        var entries = json.RootElement.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal(["id", "outcome", "key"], entries[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "outcome", "reason"], entries[1].EnumerateObject().Select(p => p.Name));
        Assert.Equal(made.ToString(), entries[0].GetProperty("id").GetString());
        Assert.Equal("TODO-1", entries[0].GetProperty("key").GetString());
        Assert.Equal("refused", entries[1].GetProperty("outcome").GetString());
    }

    // ---- Who may do what is the single routes' own ----

    [Fact]
    public async Task AChangeAboutATodoInAListTheCallerIsNotIn_IsRefusedInTheWordsOfOneThatDoesNotExist()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);
        var before = await SnapshotAsync(w);

        foreach (var (who, session) in new[] { ("a person outside the list", await w.OpenAsync(w.Joe)), ("a key", await w.OpenKeyAsync()) })
        {
            var real = await Send(session, EveryKindAbout("TODO-1", "TODO"));
            var gone = await Send(session, EveryKindAbout("TODO-99", "NOPE"));

            Assert.All(real, r => Assert.Equal("refused", r.Outcome));
            Assert.Equal(gone.Select(r => r.Reason), real.Select(r => r.Reason));

            // A key is refused every kind but a comment in the kind's own sentence, and a comment as a todo it has not got reads: absent.
            var key = TodoChangeQueue.KeyMayOnlyComment;
            Assert.Equal(
                who == "a key"
                    ? [key, TodoKeyRefusals.For(TodoKeyRefusals.Edit), TodoKeyRefusals.For(TodoKeyRefusals.State), TodoKeyRefusals.For(TodoKeyRefusals.Place), ActionOutcome.NoSuchTodo, key]
                    : [ActionOutcome.NoSuchList, ActionOutcome.NoSuchTodo, ActionOutcome.NoSuchTodo, ActionOutcome.NoSuchTodo, ActionOutcome.NoSuchTodo, ActionOutcome.NoSuchList],
                real.Select(r => r.Reason));
            Assert.True(real.All(r => !r.Reason!.Contains("TODO")), who);
        }

        Assert.Equal(before, await SnapshotAsync(w));
    }

    [Fact]
    public async Task ANeighbourInAListTheCallerIsNotIn_CountsForNothing_WhereAPlaceIsMade()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("OTHER", w.Joe);
        var joe = await w.OpenAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        await ThreePlacedAsync(mary);

        // Joe names Mary's todo as a neighbour of his own; it is not a todo he can see, so it is passed over.
        Created(await joe.Lists.AddTodo("OTHER", new TodoCreateRequest("Mine", null, null, null), default));
        Written(await Send(joe, new { id = Guid.NewGuid(), kind = "place", todo = "OTHER-1", above = new[] { "TODO-1" }, below = Array.Empty<string>() }), "OTHER-1");

        Assert.Equal(["TODO-1", "TODO-2", "TODO-3"], await RankedAsync(mary));
    }

    // ---- The queue knows no kind ----

    [Fact]
    public async Task AKindRegisteredBesideTheOthers_IsTakenWithoutTheQueueChanging()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var results = await Send(mary.ChangesPlus(new Echo()), new { id = Guid.NewGuid(), kind = "echo" });

        Written(results, "ECHO");
    }

    // ---- A change sent twice is written once ----

    [Fact]
    public async Task AQueueSentTwice_LeavesEachTodoCommentAndEventOnce_AndTheSecondAnswersCarryTheFirstKeys()
    {
        var w = await TodoWorld.NewAsync();
        var made = Guid.NewGuid();
        var queue = new object[]
        {
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" } },
            new { id = Guid.NewGuid(), kind = "comment", todo = made, body = "started" },
            new { id = Guid.NewGuid(), kind = "edit", todo = made, fields = new { title = new { to = "Sweep well" } } },
            new { id = Guid.NewGuid(), kind = "place", todo = made, above = Array.Empty<string>(), below = Array.Empty<string>() },
            new { id = Guid.NewGuid(), kind = "today", list = "TODO", after = made },
            new { id = Guid.NewGuid(), kind = "state", todo = made, state = "done" },
        };

        var first = await Send(await w.OpenAsync(w.Mary), queue);
        Assert.All(first, r => Assert.Equal("written", r.Outcome));
        var written = await SnapshotAsync(w);

        // Another request, as a phone sends it after its signal dropped: the same changes under the same ids.
        var second = await Send(await w.OpenAsync(w.Mary), queue);

        Assert.All(second, r => Assert.Equal("already_written", r.Outcome));
        Assert.Equal(first.Select(r => r.Id), second.Select(r => r.Id));
        Assert.Equal(first.Select(r => r.Key), second.Select(r => r.Key));
        Assert.Equal("TODO", second[4].Key);
        Assert.All(second, r => Assert.Null(r.Reason));

        Assert.Equal(written, await SnapshotAsync(w));
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
        Assert.Equal(["started"], (await w.CommentsAsync("TODO-1")).Select(c => c.Body));
        Assert.Equal(6, (await w.RecordsAsync()).Count);
    }

    [Fact]
    public async Task OneChangeRepeatedInTheSameQueue_IsStillRefused_AndTheRepeatInALaterQueueIsAnswered()
    {
        var w = await TodoWorld.NewAsync();
        var id = Guid.NewGuid();
        var change = new { id, kind = "make", list = "TODO", fields = new { title = "Sweep" } };

        var results = await Send(await w.OpenAsync(w.Mary), change, change);
        Assert.Equal(["written", "refused"], results.Select(r => r.Outcome));

        results = await Send(await w.OpenAsync(w.Mary), change);
        Assert.Equal("already_written", Assert.Single(results).Outcome);
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task TheSameIdFromAnotherSender_IsAnotherChange_APersonOrAKey()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var id = Guid.NewGuid();
        var make = new { id, kind = "make", list = "TODO", fields = new { title = "Sweep" } };

        Written(await Send(await w.OpenAsync(w.Mary), make), "TODO-1");
        Written(await Send(await w.OpenAsync(w.Joe), make), "TODO-2");

        // A key writes no todo - every key reads every todo as absent - so it sends a kind that writes for a key.
        var echo = new { id, kind = "echo" };
        Written(await Send((await w.OpenKeyAsync()).ChangesPlus(new Echo()), echo), "ECHO");

        Assert.Equal(2, await w.CountIssuesAsync("TODO"));
        var records = await w.RecordsAsync();
        Assert.Equal([ActorKind.Person, ActorKind.Person, ActorKind.Key], records.Select(r => r.SenderKind));
        Assert.Equal([w.Mary.Id, w.Joe.Id, w.AKey.Id], records.Select(r => r.SenderId));
        Assert.All(records, r => Assert.Equal(id, r.ChangeId));

        // Each sender's own repeat is still a repeat, with its own key.
        var again = await Send(await w.OpenAsync(w.Joe), make);
        Assert.Equal("already_written", Assert.Single(again).Outcome);
        Assert.Equal("TODO-2", again[0].Key);

        again = await Send((await w.OpenKeyAsync()).ChangesPlus(new Echo()), echo);
        Assert.Equal("already_written", Assert.Single(again).Outcome);
        Assert.Equal("ECHO", again[0].Key);
    }

    [Fact]
    public async Task ARefusedChange_LeavesNoRecord_AndSentAgainIsJudgedAgain()
    {
        var w = await TodoWorld.NewAsync();
        var change = new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } };

        // Joe is no member of the list, so the route refuses.
        var refused = await Send(await w.OpenAsync(w.Joe), change);
        Assert.Equal("refused", Assert.Single(refused).Outcome);
        Assert.Empty(await w.RecordsAsync());
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));

        await w.AddMemberAsync(w.Joe);
        Written(await Send(await w.OpenAsync(w.Joe), change), "TODO-1");
        Assert.Single(await w.RecordsAsync());
    }

    [Fact]
    public async Task ATodoMadeByAChange_IsNamedByThatChangesId_InALaterRequestFromTheSameSender()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var made = Guid.NewGuid();
        Written(await Send(await w.OpenAsync(w.Mary), new { id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" } }), "TODO-1");

        var results = await Send(await w.OpenAsync(w.Mary),
            new { id = Guid.NewGuid(), kind = "comment", todo = made, body = "started" },
            new { id = Guid.NewGuid(), kind = "state", todo = made.ToString(), state = "done" });
        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.Equal(["TODO-1", "TODO-1"], results.Select(r => r.Key));
        Assert.Equal(["started"], (await w.CommentsAsync("TODO-1")).Select(c => c.Body));
        Assert.Equal(w.Done.Id, (await w.RowAsync("TODO-1")).StatusId);

        // Nobody else made it: for Joe the id names nothing.
        var other = await Send(await w.OpenAsync(w.Joe), new { id = Guid.NewGuid(), kind = "comment", todo = made, body = "mine" });
        Refused(other, "no change of yours that makes a todo has that id");
    }

    [Fact]
    public async Task DeletingATodo_DoesNotLetTheChangeThatMadeItMakeASecond()
    {
        var w = await TodoWorld.NewAsync();
        var make = new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } };
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, make), "TODO-1");

        Assert.IsType<NoContentResult>(await mary.Issues.DeleteIssue("TODO-1", default));
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));

        var again = await Send(await w.OpenAsync(w.Mary), make);
        Assert.Equal("already_written", Assert.Single(again).Outcome);
        Assert.Equal("TODO-1", again[0].Key);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
        Assert.Single(await w.RecordsAsync());
    }

    [Fact]
    public async Task ARequestWithNobodySending_IsNotLetIn()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        mary.Actors.Me = null;

        var answer = await mary.Changes.PostChanges(Request(new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } }), default);

        Assert.IsType<UnauthorizedResult>(answer.Result);
        Assert.Equal(0, await w.CountIssuesAsync("TODO"));
    }

    // ---- Helpers ----

    /// <summary>One change of each kind, in the order <c>comment</c> ... about a todo, and <c>make</c> and <c>today</c> about a list.</summary>
    private static object[] EveryKindAbout(string todo, string list) =>
    [
        new { id = Guid.NewGuid(), kind = "make", list, fields = new { title = "New" } },
        new { id = Guid.NewGuid(), kind = "edit", todo, fields = new { title = new { to = "Renamed" } } },
        new { id = Guid.NewGuid(), kind = "state", todo, state = "done" },
        new { id = Guid.NewGuid(), kind = "place", todo, above = Array.Empty<string>(), below = Array.Empty<string>() },
        new { id = Guid.NewGuid(), kind = "comment", todo, body = "a note" },
        new { id = Guid.NewGuid(), kind = "today", list, after = todo },
    ];

    internal static TodoChangesRequest Request(params object[] changes) =>
        new(changes.Select(c => JsonSerializer.SerializeToElement(c)).ToList());

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) => Send(s.Changes, changes);

    internal static async Task<IReadOnlyList<TodoChangeResult>> Send(TodoChangesController route, params object[] changes)
    {
        var answer = await route.PostChanges(Request(changes), default);
        return Assert.IsType<TodoChangesAnswer>(answer.Value).Results;
    }

    private static void Written(IReadOnlyList<TodoChangeResult> results, string key)
    {
        var only = Assert.Single(results);
        Assert.True(only.Outcome == "written", only.Reason);
        Assert.Equal(key, only.Key);
        Assert.Null(only.Reason);
    }

    private static void Refused(IReadOnlyList<TodoChangeResult> results, string reason)
    {
        var only = Assert.Single(results);
        Assert.Equal("refused", only.Outcome);
        Assert.Null(only.Key);
        Assert.Equal(reason, only.Reason);
    }

    /// <summary>The sentence a single route refused with: the body of its answer.</summary>
    private static string Said(IActionResult? answer) =>
        Assert.IsAssignableFrom<ObjectResult>(answer).Value?.ToString() ?? throw new Xunit.Sdk.XunitException("the route gave no sentence");

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    private static IssueDto Created(ActionResult<IssueDto> result)
    {
        var created = Assert.IsType<CreatedResult>(result.Result);
        return Assert.IsType<IssueDto>(created.Value);
    }

    /// <summary>Three todos, placed in the rank in the order TODO-1, TODO-2, TODO-3.</summary>
    private static async Task ThreePlacedAsync(TodoSession s)
    {
        for (var i = 1; i <= 3; i++) Created(await s.Lists.AddTodo("TODO", new TodoCreateRequest($"T{i}", null, null, null), default));
        Value(await s.Todos.PutTodoPlace("TODO-1", new TodoPlaceRequest(), default));
        Value(await s.Todos.PutTodoPlace("TODO-2", new TodoPlaceRequest("TODO-1", null), default));
        Value(await s.Todos.PutTodoPlace("TODO-3", new TodoPlaceRequest("TODO-2", null), default));
    }

    /// <summary>The list's placed, open todos in the order the list reads them.</summary>
    private static async Task<string[]> RankedAsync(TodoSession s)
    {
        var read = Value(await s.Lists.GetTodos("TODO", default));
        return read.Ranked.Select(c => c.Key).ToArray();
    }

    /// <summary>
    /// Sends one write through the single route into one house, and the same write through the queue into another that was set up
    /// alike, and holds everything the two wrote to be the same: every todo with its events, comments and today lines.
    /// </summary>
    private static async Task SameThroughBothDoors(
        Func<TodoWorld, TodoSession, Task> setup, Func<TodoWorld, TodoSession, Task> single, Func<TodoWorld, TodoSession, Task> queued,
        Func<TodoWorld, Task>? memberAdded = null)
    {
        var (a, b) = (await TodoWorld.NewAsync(), await TodoWorld.NewAsync());
        if (memberAdded is not null)
        {
            await memberAdded(a);
            await memberAdded(b);
        }

        var (viaRoute, viaQueue) = (await a.OpenAsync(a.Mary), await b.OpenAsync(b.Mary));
        await setup(a, viaRoute);
        await setup(b, viaQueue);

        var before = await SnapshotAsync(a);
        Assert.Equal(before, await SnapshotAsync(b));

        await single(a, viaRoute);
        await queued(b, viaQueue);

        var after = await SnapshotAsync(a);
        Assert.NotEqual(before, after);
        Assert.Equal(after, await SnapshotAsync(b));
    }

    /// <summary>
    /// Everything the list holds, as text: each todo's fields, its events as the actor, kind and payload, its comments, and the
    /// today lines. People are named by who they are, since two houses mint their own ids.
    /// </summary>
    private static async Task<string> SnapshotAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        var text = new StringBuilder();

        foreach (var todo in await db.Issues.IgnoreQueryFilters().AsNoTracking().Where(i => i.Type == EfHatchIssue.Todo).OrderBy(i => i.Id).ToListAsync())
        {
            text.AppendLine($"{todo.Number}|{todo.Title}|{todo.Description}|{todo.StatusId}|{todo.Rank}|{todo.InboxAt:O}|{todo.ClosedAt:O}|{todo.DueAt:O}|{todo.DueAtHasTime}"
                + $"|{todo.AssigneePersonId}|{todo.AskedByName}|{todo.SourceKind}|{todo.SourceQuote}|{todo.SourceLink}|{todo.SourceName}|{todo.CreatedBy}|{todo.CreatedAt:O}|{todo.UpdatedAt:O}");

            foreach (var e in await db.IssueEvents.IgnoreQueryFilters().Where(e => e.IssueId == todo.Id).OrderBy(e => e.Id).ToListAsync())
                text.AppendLine($"  event {e.Kind}|{e.Actor}|{e.Payload}|{e.At:O}");

            foreach (var c in await db.Comments.IgnoreQueryFilters().Where(c => c.IssueId == todo.Id).OrderBy(c => c.Id).ToListAsync())
                text.AppendLine($"  comment {c.Author}|{c.AuthorKind}|{c.Kind}|{c.Body}|{c.CreatedAt:O}");
        }

        foreach (var line in await db.ListTodayLines.IgnoreQueryFilters().AsNoTracking().OrderBy(l => l.Id).ToListAsync())
            text.AppendLine($"today {line.PersonId}|{line.AfterTodoId}");

        return text.ToString()
            .Replace(w.Mary.Id.ToString(), "<mary>").Replace(w.Joe.Id.ToString(), "<joe>").Replace(w.Admin.Id.ToString(), "<admin>");
    }

    /// <summary>A kind that stages a row and then fails, as a save that is refused by the database does.</summary>
    private sealed class Boom : ITodoChangeKind
    {
        public string Kind => "boom";

        public string KeyRefusal(TodoChange change) => TodoChangeQueue.KeyMayOnlyComment;

        public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
        {
            var db = run.Service<HatchContext>();
            var list = await db.Projects.FirstAsync(p => p.Key == "TODO", ct);
            var column = await db.Statuses.FirstAsync(ct);
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = list.Id, Number = 900, Type = EfHatchIssue.Todo, Title = "ghost", StatusId = column.Id, Rank = 1,
                CreatedBy = "test", CreatedAt = TodoTestClock.Now, UpdatedAt = TodoTestClock.Now,
            });
            throw new InvalidOperationException("the database said no");
        }
    }

    /// <summary>A kind that writes nothing and answers a key of its own: all the queue needs of one.</summary>
    private sealed class Echo : ITodoChangeKind
    {
        public string Kind => "echo";

        public bool AcceptsKey => true;

        public string KeyRefusal(TodoChange change) => TodoChangeQueue.KeyMayOnlyComment;

        public Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct) =>
            Task.FromResult(TodoChangeOutcome.Wrote("ECHO"));
    }
}
