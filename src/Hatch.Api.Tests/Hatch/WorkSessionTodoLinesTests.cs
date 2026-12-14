using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A todo a person makes or finishes while clocked in joins their work session as a line, and every read of a
/// session carries it (HA-3280). The writes go through the two routes the queue's changes also reach; the reads
/// go through <see cref="MeWorkSessionsController"/>.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class WorkSessionTodoLinesTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private static async Task<Guid> ClockedInAsync(TodoWorld w, Actor person, DateTimeOffset? started = null, DateTimeOffset? ended = null)
    {
        await using var db = new HatchContext(w.Options);
        var id = Guid.NewGuid();
        db.WorkSessions.Add(new EfHatchWorkSession { Id = id, PersonId = person.Id, StartedAt = started ?? Now.AddHours(-1), EndedAt = ended });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<List<EfHatchWorkSessionEntry>> LinesAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        return await db.WorkSessionEntries.AsNoTracking().OrderBy(e => e.At).ToListAsync();
    }

    private static async Task<List<string>> KindsAsync(TodoWorld w) => (await LinesAsync(w)).Select(e => e.Kind).ToList();

    private static async Task<IssueDto> MakeAsync(TodoSession s, string title = "Sweep the hall") =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>((await s.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default)).Result).Value);

    private static async Task StateAsync(TodoSession s, string key, string state) =>
        Assert.IsType<IssueDto>((await s.Todos.PutTodoState(key, new TodoStateRequest(state), default)).Value);

    private static MeWorkSessionsController Sessions(TodoWorld w, TodoSession s, Actor person) =>
        new(s.Db, new MeScopeTests.StubCaller(null, new EfPerson { Id = person.Id, Name = person.Name, CreatedAt = Now, UpdatedAt = Now }, null), s.Actors, s.Time);

    private static WorkSessionDto Only(ActionResult<WorkSessionsDto> result) => Assert.Single(Assert.IsType<WorkSessionsDto>(result.Value).Sessions);

    private static async Task<WorkSessionDto> ReadAsync(TodoWorld w, TodoSession s, Actor person) =>
        Only(await Sessions(w, s, person).List("2026-12-01", "2026-12-31", 0, default));

    // ---- Writing: each route ----

    [Fact]
    public async Task MakingATodo_WhileClockedIn_AddsATodoMadeLine_AtNow()
    {
        var w = await TodoWorld.NewAsync();
        var session = await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);

        var todo = await MakeAsync(mary);

        var line = Assert.Single(await LinesAsync(w));
        Assert.Equal((WorkSessionEntryKind.TodoMade, session, Now, null), (line.Kind, line.WorkSessionId, line.At, line.Text));
        Assert.Equal((await w.RowAsync(todo.Key)).Id, line.TodoId);
    }

    [Fact]
    public async Task MarkingATodoDone_WhileClockedIn_AddsATodoDoneLine()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = await MakeAsync(mary);
        await ClockedInAsync(w, w.Mary);

        await StateAsync(mary, todo.Key, TodoStates.Done);

        var line = Assert.Single(await LinesAsync(w));
        Assert.Equal((WorkSessionEntryKind.TodoDone, Now), (line.Kind, line.At));
        Assert.Equal((await w.RowAsync(todo.Key)).Id, line.TodoId);
    }

    [Fact]
    public async Task ASplitAndATodoPulledInFromATicket_AreMadeTodos_AndCount()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var first = await MakeAsync(mary, "Fix the gate");

        Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Mow the lawn", null, null, null, SplitFromKey: first.Key), default)).Result);
        Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("From a ticket", null, null, null, FiledFromKey: w.BoardIssueKey), default)).Result);

        Assert.Equal(3, (await KindsAsync(w)).Count(k => k == WorkSessionEntryKind.TodoMade));
    }

    // ---- Writing: the queue's changes reach the same two routes ----

    [Fact]
    public async Task TheQueuesMakeAndState_AddTheSameLines()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);

        var made = await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } });
        Assert.Equal("written", Assert.Single(made).Outcome);
        var done = await TodoChangesControllerTests.Send(mary.Changes, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done" });
        Assert.Equal("written", Assert.Single(done).Outcome);

        Assert.Equal([WorkSessionEntryKind.TodoMade, WorkSessionEntryKind.TodoDone], (await KindsAsync(w)).Order().Reverse().ToList());
    }

    [Fact]
    public async Task AChangesHappenedAt_PicksTheSession_EvenOneThatHasEnded()
    {
        var w = await TodoWorld.NewAsync();
        var earlier = await ClockedInAsync(w, w.Mary, Now.AddDays(-3), Now.AddDays(-2));
        var mary = await w.OpenAsync(w.Mary);
        var happened = Now.AddDays(-2).AddHours(-4);

        var made = await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = happened.ToString("O") });
        Assert.Equal("written", Assert.Single(made).Outcome);

        var line = Assert.Single(await LinesAsync(w));
        Assert.Equal((earlier, happened), (line.WorkSessionId, line.At));
    }

    [Fact]
    public async Task AHappenedAt_OutsideEverySession_AddsNoLine_EvenWithASessionRunningNow()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);

        var made = await TodoChangesControllerTests.Send(mary.Changes,
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = Now.AddDays(-2).ToString("O") });

        Assert.Equal("written", Assert.Single(made).Outcome);
        Assert.Empty(await LinesAsync(w));
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    // ---- Writing: when nothing is added ----

    [Fact]
    public async Task WithNoSessionCoveringTheTime_NoLineIsWritten_AndTheTodoIsAsItWas()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary, Now.AddDays(-3), Now.AddDays(-2));
        var mary = await w.OpenAsync(w.Mary);

        var todo = await MakeAsync(mary);
        await StateAsync(mary, todo.Key, TodoStates.Done);

        Assert.Empty(await LinesAsync(w));
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    [Fact]
    public async Task DroppingAndReopening_AddNothing_AndNeitherDoesDoneOnDone()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var todo = await MakeAsync(mary);
        string[] made = [WorkSessionEntryKind.TodoMade];

        await StateAsync(mary, todo.Key, TodoStates.Dropped);
        Assert.Equal(made, await KindsAsync(w));

        await StateAsync(mary, todo.Key, TodoStates.Open);
        Assert.Equal(made, await KindsAsync(w));

        await StateAsync(mary, todo.Key, TodoStates.Done);
        await StateAsync(mary, todo.Key, TodoStates.Done);
        Assert.Equal(1, (await KindsAsync(w)).Count(k => k == WorkSessionEntryKind.TodoDone));
    }

    [Fact]
    public async Task DoneReopenedAndDoneAgain_KeepsTheFirstLine_AndReopeningLeavesIt()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var todo = await MakeAsync(mary);

        await StateAsync(mary, todo.Key, TodoStates.Done);
        var first = (await LinesAsync(w)).Single(l => l.Kind == WorkSessionEntryKind.TodoDone);

        mary.Time.Advance(TimeSpan.FromMinutes(10));
        await StateAsync(mary, todo.Key, TodoStates.Open);
        Assert.Contains(first.Id, (await LinesAsync(w)).Select(l => l.Id));

        await StateAsync(mary, todo.Key, TodoStates.Done);
        var done = (await LinesAsync(w)).Where(l => l.Kind == WorkSessionEntryKind.TodoDone).ToList();
        Assert.Equal((first.Id, first.At), (Assert.Single(done).Id, done[0].At));
    }

    [Fact]
    public async Task AKeysWrite_AddsNothing_EvenWithItsOwnersSessionRunning()
    {
        var w = await TodoWorld.NewAsync();
        var key = new EfApiKey { Id = Guid.NewGuid(), Name = "mary-agent", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now, OwnerPersonId = w.Mary.Id };
        w.Keys.Keys.Add(key);
        var mary = await w.OpenAsync(w.Mary);
        Assert.NotNull((await mary.Lists.PutAgent("TODO", new ListAgentWriteRequest(key.Id), default)).Value);
        var todo = await MakeAsync(mary);
        Assert.NotNull((await mary.Todos.PostTodoHandoff(todo.Key, new TodoHandoffRequest(new AssigneeRequest(ActorKind.Key, key.Id), null), default)).Value);
        await ClockedInAsync(w, w.Mary);
        var asKey = await w.OpenHeldKeyAsync(key);

        Assert.NotNull((await asKey.Todos.PutTodoState(todo.Key, new TodoStateRequest(TodoStates.Done), default)).Value);

        Assert.Empty(await LinesAsync(w));
    }

    [Fact]
    public async Task AnotherPersonsSession_IsNeverUsed()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        await ClockedInAsync(w, w.Joe);
        var mary = await w.OpenAsync(w.Mary);

        await MakeAsync(mary);

        Assert.Empty(await LinesAsync(w));
    }

    [Fact]
    public async Task ATodosAnswer_IsTheSame_WhetherOrNotThePersonIsClockedIn()
    {
        var with = await TodoWorld.NewAsync();
        await ClockedInAsync(with, with.Mary);
        var without = await TodoWorld.NewAsync();

        var a = await MakeAsync(await with.OpenAsync(with.Mary));
        var b = await MakeAsync(await without.OpenAsync(without.Mary));
        Assert.Equal(JsonSerializer.Serialize(b), JsonSerializer.Serialize(a));

        var doneA = (await (await with.OpenAsync(with.Mary)).Todos.PutTodoState(a.Key, new TodoStateRequest(TodoStates.Done), default)).Value;
        var doneB = (await (await without.OpenAsync(without.Mary)).Todos.PutTodoState(b.Key, new TodoStateRequest(TodoStates.Done), default)).Value;
        Assert.Equal(JsonSerializer.Serialize(doneB), JsonSerializer.Serialize(doneA));
    }

    // ---- Reading ----

    [Fact]
    public async Task EveryReadOfASession_CarriesTheLine_WithTheTodoAsItStandsNow()
    {
        var w = await TodoWorld.NewAsync();
        var session = await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var todo = await MakeAsync(mary, "Sweep the hall");
        await StateAsync(mary, todo.Key, TodoStates.Done);
        await w.EditRowAsync(todo.Key, t => t.Title = "Sweep the whole hall");
        var sessions = Sessions(w, mary, w.Mary);

        var listed = Only(await sessions.List("2026-12-01", "2026-12-31", 0, default));
        var running = Assert.IsType<RunningWorkSessionDto>((await sessions.GetRunning(default)).Value).Session!;
        var one = Assert.IsType<WorkSessionAnswerDto>((await sessions.Get(session, default)).Value).Session;

        foreach (var read in new[] { listed, running, one })
        {
            Assert.Equal([WorkSessionEntryKind.TodoMade, WorkSessionEntryKind.TodoDone], read.Entries.Select(e => e.Kind).Order().Reverse().ToList());
            Assert.All(read.Entries, e =>
            {
                Assert.Null(e.Text);
                Assert.Equal(new WorkSessionTodoDto(todo.Key, "Sweep the whole hall", "TODO", "TODO"), e.Todo);
            });
        }
    }

    [Fact]
    public async Task ANote_HasNoTodo()
    {
        var w = await TodoWorld.NewAsync();
        var session = await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var sessions = Sessions(w, mary, w.Mary);

        var answer = await sessions.AddEntry(session, new AddWorkSessionEntryRequest(Guid.NewGuid(), "a note", null), default);

        Assert.Null(Assert.IsType<WorkSessionEntryAnswerDto>(answer.Value).Entry.Todo);
        Assert.Null((await ReadAsync(w, mary, w.Mary)).Entries.Single().Todo);
    }

    [Fact]
    public async Task ALineWhoseTodoThePersonCanNoLongerSee_ReadsAsNull_AndIsStillThere()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        await MakeAsync(mary);

        mary.Scope.AllowedLists = new HashSet<int>();
        var read = await ReadAsync(w, mary, w.Mary);

        var line = Assert.Single(read.Entries);
        Assert.Equal(WorkSessionEntryKind.TodoMade, line.Kind);
        Assert.Null(line.Todo);
    }

    [Fact]
    public async Task ALineIsDeletable_AndNotPatchable_WhateverTheBodyNames()
    {
        var w = await TodoWorld.NewAsync();
        var session = await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        await MakeAsync(mary);
        var line = Assert.Single(await LinesAsync(w));
        var sessions = Sessions(w, mary, w.Mary);

        foreach (var body in new[] { new WorkSessionEntryPatchRequest("words", null), new WorkSessionEntryPatchRequest(null, Now), new WorkSessionEntryPatchRequest("words", Now), new WorkSessionEntryPatchRequest(null, null) })
        {
            var refused = Assert.IsType<BadRequestObjectResult>((await sessions.PatchEntry(session, line.Id, body, default)).Result);
            Assert.Equal("a todo line has no text of its own - delete it instead", refused.Value);
        }

        Assert.Single(await LinesAsync(w));
        Assert.IsType<NoContentResult>(await sessions.DeleteEntry(session, line.Id, default));
        Assert.Empty(await LinesAsync(w));
        Assert.Equal(1, await w.CountIssuesAsync("TODO"));
    }

    // ---- Deleting a todo ----

    [Fact]
    public async Task DeletingATodo_DeletesItsLines_AndOnlyItsLines()
    {
        var w = await TodoWorld.NewAsync();
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var gone = await MakeAsync(mary, "Gone");
        await MakeAsync(mary, "Kept");
        await StateAsync(mary, gone.Key, TodoStates.Done);
        Assert.Equal(3, (await LinesAsync(w)).Count);

        Assert.IsType<NoContentResult>(await mary.Issues.DeleteIssue(gone.Key, default));

        var left = Assert.Single(await LinesAsync(w));
        Assert.Equal((await w.RowAsync("TODO-2")).Id, left.TodoId);
    }

    [SkippableFact]
    public async Task OnPostgres_TheDatabasesCascade_TakesTheLinesWithTheTodo()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await TodoWorld.NewAsync(await HatchDatabase.PrepareAsync());
        await ClockedInAsync(w, w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var todo = await MakeAsync(mary);
        await StateAsync(mary, todo.Key, TodoStates.Done);
        Assert.Equal(2, (await LinesAsync(w)).Count);

        // Straight at the table, past the controller's own cleanup, so it is the foreign key that is tested.
        await using (var db = new HatchContext(w.Options))
            await db.Issues.IgnoreQueryFilters().Where(i => i.Number == 1 && i.Type == EfHatchIssue.Todo).ExecuteDeleteAsync();

        Assert.Empty(await LinesAsync(w));
    }
}
