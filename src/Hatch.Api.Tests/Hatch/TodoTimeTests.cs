using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>time</c> change keeps a person's stretch against a todo, and two reads give it back: <c>GET /issues/{key}/time</c> and
/// the whole-list read. These run in memory; the one that needs two connections at once is skipped without Postgres, and
/// <c>make test-api-db</c> runs it.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class TodoTimeTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private static string At(DateTimeOffset when) => when.ToString("O");

    private static async Task<(TodoWorld World, TodoSession Mary)> WithATodoAsync()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddTodoAsync(mary, "Sweep");
        return (w, mary);
    }

    private static async Task AddTodoAsync(TodoSession s, string title) =>
        Assert.IsType<CreatedResult>((await s.Lists.AddTodo("TODO", new TodoCreateRequest(title, null, null, null), default)).Result);

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) =>
        TodoChangesControllerTests.Send(s.Changes, changes);

    private static object Stretch(Guid id, string todo, DateTimeOffset startedAt, long ran, long? counted = null) =>
        counted is null
            ? new { id, kind = "time", todo, startedAt = At(startedAt), ranSeconds = ran }
            : new { id, kind = "time", todo, startedAt = At(startedAt), ranSeconds = ran, countedSeconds = counted.Value };

    private static void Written(IReadOnlyList<TodoChangeResult> results, string key)
    {
        var only = Assert.Single(results);
        Assert.True(only.Outcome == "written", only.Reason);
        Assert.Equal(key, only.Key);
        Assert.Null(only.Reason);
    }

    private static void Refused(TodoChangeResult result, string reason)
    {
        Assert.Equal("refused", result.Outcome);
        Assert.Equal(reason, result.Reason);
    }

    private static T Value<T>(ActionResult<T> result) => result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    private static ListFullDto Full(IActionResult result) => Assert.IsType<ListFullDto>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task ATimeChange_KeepsTheStretchForTheCaller_AndWritesNoEventAndLeavesTheTodoAlone()
    {
        var (w, mary) = await WithATodoAsync();
        var before = await w.RowAsync("TODO-1");
        var events = (await w.EventsAsync("TODO-1")).Count;
        var id = Guid.NewGuid();
        var start = Now.AddMinutes(-30);

        Written(await Send(mary, Stretch(id, "todo-1", start, 600, 540)), "TODO-1");

        var row = Assert.Single(await w.TimesAsync());
        Assert.Equal((w.Mary.Id, start, 600L, 540L, id, Now), (row.PersonId, row.StartedAt, row.RanSeconds, row.CountedSeconds, row.ChangeId, row.ReceivedAt));
        Assert.Equal(before.Id, row.IssueId);
        Assert.Equal(events, (await w.EventsAsync("TODO-1")).Count);
        Assert.Equal(before.UpdatedAt, (await w.RowAsync("TODO-1")).UpdatedAt);
    }

    [Fact]
    public async Task CountedLeftOut_IsWhatRan()
    {
        var (w, mary) = await WithATodoAsync();

        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-10), 120)), "TODO-1");

        var row = Assert.Single(await w.TimesAsync());
        Assert.Equal((120L, 120L), (row.RanSeconds, row.CountedSeconds));
    }

    [Fact]
    public async Task ThePerson_IsAlwaysTheCaller_WhateverTheChangeSays()
    {
        var (w, mary) = await WithATodoAsync();

        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "time", todo = "TODO-1", startedAt = At(Now.AddMinutes(-5)), ranSeconds = 60, person = w.Joe.Id, personId = w.Joe.Id,
        }), "TODO-1");

        Assert.Equal(w.Mary.Id, Assert.Single(await w.TimesAsync()).PersonId);
    }

    [Fact]
    public async Task TheStartedAt_IsTheTime_AndHappenedAtIsNotRead()
    {
        var (w, mary) = await WithATodoAsync();
        var start = Now.AddHours(-2);

        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "time", todo = "TODO-1", startedAt = At(start), ranSeconds = 60, happenedAt = At(Now.AddMinutes(-1)),
        }), "TODO-1");

        Assert.Equal(start, Assert.Single(await w.TimesAsync()).StartedAt);
    }

    [Fact]
    public async Task TheSameChangeSentTwice_IsWrittenOnce_AndTheSecondIsAlreadyWritten()
    {
        var (w, mary) = await WithATodoAsync();
        var change = Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-10), 300);

        Written(await Send(mary, change), "TODO-1");
        var again = Assert.Single(await Send(mary, change));

        Assert.Equal("already_written", again.Outcome);
        Assert.Equal("TODO-1", again.Key);
        Assert.Single(await w.TimesAsync());
    }

    [SkippableFact]
    public async Task TheSameChangeFromTwoSessionsAtOnce_IsOneStretch()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - this goes through a real Postgres. Run `make test-api-db`.");
        var w = await TodoWorld.NewAsync(await HatchDatabase.PrepareAsync());
        var first = await w.OpenAsync(w.Mary);
        await AddTodoAsync(first, "Sweep");
        var second = await w.OpenAsync(w.Mary);
        var change = Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-10), 300);

        var sent = await Task.WhenAll(TodoChangesControllerTests.Send(first.Changes, change), TodoChangesControllerTests.Send(second.Changes, change));

        Assert.Equal(["already_written", "written"], sent.Select(Assert.Single).Select(a => a.Outcome).Order(StringComparer.Ordinal));
        Assert.Single(await w.TimesAsync());
    }

    [Fact]
    public async Task AKey_IsRefusedWithOneSentence_AndNothingIsKept()
    {
        var (w, _) = await WithATodoAsync();
        var key = await w.OpenKeyAsync();

        var result = Assert.Single(await Send(key, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), 60)));

        Refused(result, "keeping time is a person's own, not an agent's");
        Assert.Empty(await w.TimesAsync());
    }

    [Fact]
    public async Task APersonOutsideTheList_IsRefused_AsTheTodoIsOneNothingHas()
    {
        var (w, _) = await WithATodoAsync();
        var joe = await w.OpenAsync(w.Joe);

        var result = Assert.Single(await Send(joe, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), 60)));

        Refused(result, "there is no such todo");
        Assert.Empty(await w.TimesAsync());
    }

    [Fact]
    public async Task AnIssueOnTheBoard_IsRefusedWithOneSentence()
    {
        var (w, mary) = await WithATodoAsync();

        Refused(Assert.Single(await Send(mary, Stretch(Guid.NewGuid(), w.BoardIssueKey, Now.AddMinutes(-5), 60))), "only a todo takes time");

        Assert.Empty(await w.TimesAsync());
    }

    [Fact]
    public async Task ATodoThatDoesNotExist_AndAChangeThatNamesNone_AreRefused()
    {
        var (w, mary) = await WithATodoAsync();

        var results = await Send(mary,
            Stretch(Guid.NewGuid(), "TODO-99", Now.AddMinutes(-5), 60),
            new { id = Guid.NewGuid(), kind = "time", startedAt = At(Now.AddMinutes(-5)), ranSeconds = 60 });

        Refused(results[0], "there is no such todo");
        Assert.Equal("refused", results[1].Outcome);
        Assert.Empty(await w.TimesAsync());
    }

    [Fact]
    public async Task CountedOverRan_IsRefused_AndTheRestOfTheQueueIsWritten()
    {
        var (w, mary) = await WithATodoAsync();

        var results = await Send(mary,
            Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-30), 60),
            Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-20), 60, 61),
            Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-10), 60, 30));

        Assert.Equal(["written", "refused", "written"], results.Select(r => r.Outcome));
        Assert.Equal("countedSeconds is never more than ranSeconds", results[1].Reason);
        Assert.Equal([60L, 30L], (await w.TimesAsync()).Select(t => t.CountedSeconds));
    }

    [Theory]
    [InlineData(0, null, "ranSeconds is at least 1")]
    [InlineData(-5, null, "ranSeconds is at least 1")]
    [InlineData(60, 0, "countedSeconds is at least 1")]
    [InlineData(60, -1, "countedSeconds is at least 1")]
    public async Task ASecondsFigureOfZeroOrLess_IsRefused(int ran, int? counted, string reason)
    {
        var (w, mary) = await WithATodoAsync();

        Refused(Assert.Single(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), ran, counted))), reason);

        Assert.Empty(await w.TimesAsync());
    }

    [Theory]
    [InlineData("ranSeconds", "\"60\"")]
    [InlineData("ranSeconds", "60.5")]
    [InlineData("ranSeconds", "99999999999999999999")]
    [InlineData("countedSeconds", "true")]
    [InlineData("countedSeconds", "1.5")]
    public async Task SecondsThatAreNotAWholeNumber_AreRefused_WithoutOverflowing(string field, string json)
    {
        var (w, mary) = await WithATodoAsync();
        var raw = $$"""{ "id": "{{Guid.NewGuid()}}", "kind": "time", "todo": "TODO-1", "startedAt": "{{At(Now.AddMinutes(-5))}}", "ranSeconds": 60, "{{field}}": {{json}} }""";
        var body = JsonDocument.Parse(raw).RootElement;

        var answer = await mary.Changes.PostChanges(new TodoChangesRequest([body]), default);

        var result = Assert.Single(Assert.IsType<TodoChangesAnswer>(answer.Value).Results);
        Refused(result, $"{field} is a whole number of seconds");
        Assert.Empty(await w.TimesAsync());
    }

    [Fact]
    public async Task AStartAheadOfTheClock_HasNotHappened_AndIsRefused()
    {
        var (w, mary) = await WithATodoAsync();

        Refused(Assert.Single(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(1), 60))), "that stretch has not happened yet");

        Assert.Empty(await w.TimesAsync());
    }

    [Fact]
    public async Task AStretchThatWouldEndAfterTheClock_IsCutToEndAtIt_AndCountedIsCutWithIt()
    {
        var (w, mary) = await WithATodoAsync();

        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddSeconds(-60), 120, 100)), "TODO-1");

        var row = Assert.Single(await w.TimesAsync());
        Assert.Equal(Now.AddSeconds(-60), row.StartedAt);
        Assert.Equal((60L, 60L), (row.RanSeconds, row.CountedSeconds));
    }

    [Fact]
    public async Task AStretchThatIsCut_KeepsACountedShorterThanTheCut()
    {
        var (w, mary) = await WithATodoAsync();

        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddSeconds(-60), 120, 30)), "TODO-1");

        var row = Assert.Single(await w.TimesAsync());
        Assert.Equal((60L, 30L), (row.RanSeconds, row.CountedSeconds));
    }

    [Fact]
    public async Task ATodoThatIsDoneOrDropped_StillTakesTime()
    {
        var (w, mary) = await WithATodoAsync();
        await AddTodoAsync(mary, "Mop");
        Value(await mary.Todos.PutTodoState("TODO-1", new TodoStateRequest("done"), default));
        Value(await mary.Todos.PutTodoState("TODO-2", new TodoStateRequest("dropped"), default));

        var results = await Send(mary,
            Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), 60),
            Stretch(Guid.NewGuid(), "TODO-2", Now.AddMinutes(-5), 90));

        Assert.All(results, r => Assert.Equal("written", r.Outcome));
        Assert.Equal(2, (await w.TimesAsync()).Count);
    }

    [Fact]
    public async Task ATodoMadeInTheSameQueue_IsNamedByTheIdOfTheChangeThatMadeIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var made = Guid.NewGuid();

        var results = await Send(mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" } },
            Stretch(Guid.NewGuid(), made.ToString(), Now.AddMinutes(-5), 60));

        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.Equal("TODO-1", results[1].Key);
        Assert.Equal((await w.RowAsync("TODO-1")).Id, Assert.Single(await w.TimesAsync()).IssueId);
    }

    [Fact]
    public async Task TheRead_AnswersTotalsPerPerson_MostFirstThenByName_AndStretchesNewestFirst()
    {
        var (w, mary) = await WithATodoAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(-5), 100, 80)), "TODO-1");
        Written(await Send(joe, Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(-4), 200, 150)), "TODO-1");
        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(-3), 90, 70)), "TODO-1");

        var time = Value(await mary.TimeKept.GetTime("TODO-1", default));

        Assert.Equal(300L, time.CountedSeconds);
        Assert.Equal([("Joe", 150L), ("Mary", 150L)], time.People.Select(p => (p.Name, p.CountedSeconds)));
        Assert.Equal([w.Mary.Id, w.Joe.Id, w.Mary.Id], time.Stretches.Select(s => s.PersonId));
        Assert.Equal([Now.AddHours(-3), Now.AddHours(-4), Now.AddHours(-5)], time.Stretches.Select(s => s.StartedAt));
        Assert.Equal([(90L, 70L), (200L, 150L), (100L, 80L)], time.Stretches.Select(s => (s.RanSeconds, s.CountedSeconds)));
        Assert.Equal(["Mary", "Joe", "Mary"], time.Stretches.Select(s => s.Name));

        // Whoever may read the todo may read its time.
        Assert.Equal(300L, Value(await joe.TimeKept.GetTime("TODO-1", default)).CountedSeconds);
    }

    [Fact]
    public async Task TheRead_OfATodoNobodyHasKeptTimeOn_IsEmpty_AndNamesNullWhereThePersonIsGone()
    {
        var (w, mary) = await WithATodoAsync();
        var empty = Value(await mary.TimeKept.GetTime("TODO-1", default));
        Assert.Equal(0L, empty.CountedSeconds);
        Assert.Empty(empty.People);
        Assert.Empty(empty.Stretches);

        await w.AddMemberAsync(w.Joe);
        Written(await Send(await w.OpenAsync(w.Joe), Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(-1), 60)), "TODO-1");
        w.Deleted.Add(w.Joe.Id);

        var after = Value(await (await w.OpenAsync(w.Mary)).TimeKept.GetTime("TODO-1", default));
        Assert.Null(Assert.Single(after.People).Name);
        Assert.Null(Assert.Single(after.Stretches).Name);
    }

    [Fact]
    public async Task TheRead_AnswersNotFound_ForABoardIssue_AMissingTodo_AKey_AndAPersonOutsideTheList()
    {
        var (w, mary) = await WithATodoAsync();
        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), 60)), "TODO-1");

        Assert.IsType<NotFoundResult>((await mary.TimeKept.GetTime(w.BoardIssueKey, default)).Result);
        Assert.IsType<NotFoundResult>((await mary.TimeKept.GetTime("TODO-99", default)).Result);
        Assert.IsType<NotFoundResult>((await mary.TimeKept.GetTime("not a key", default)).Result);
        Assert.IsType<NotFoundResult>((await (await w.OpenKeyAsync()).TimeKept.GetTime("TODO-1", default)).Result);
        Assert.IsType<NotFoundResult>((await (await w.OpenAsync(w.Joe)).TimeKept.GetTime("TODO-1", default)).Result);
    }

    [Fact]
    public async Task TheWholeListRead_CarriesCountedSecondsForEachTodo_InAllAndForEachPerson()
    {
        var (w, mary) = await WithATodoAsync();
        await AddTodoAsync(mary, "Mop");
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(-3), 100, 80)), "TODO-1");
        Written(await Send(joe, Stretch(Guid.NewGuid(), "TODO-1", Now.AddHours(-2), 200, 150)), "TODO-1");

        var full = Full(await mary.Lists.GetListFull("TODO", default));

        var swept = full.Open.Single(t => t.Key == "TODO-1");
        Assert.Equal(230L, swept.CountedSeconds);
        Assert.Equal([("Joe", 150L), ("Mary", 80L)], swept.CountedByPerson.Select(p => (p.Name, p.CountedSeconds)));
        var mopped = full.Open.Single(t => t.Key == "TODO-2");
        Assert.Equal(0L, mopped.CountedSeconds);
        Assert.Empty(mopped.CountedByPerson);
    }

    [Fact]
    public async Task TheWholeListMark_ChangesAfterAStretch_AndNotAfterAResend()
    {
        var (_, mary) = await WithATodoAsync();
        var before = Full(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.Equal(before, Full(await mary.Lists.GetListFull("TODO", default)).Mark);

        var change = Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), 60);
        Written(await Send(mary, change), "TODO-1");
        var written = Full(await mary.Lists.GetListFull("TODO", default)).Mark;
        Assert.NotEqual(before, written);

        Assert.Equal("already_written", Assert.Single(await Send(mary, change)).Outcome);
        Assert.Equal(written, Full(await mary.Lists.GetListFull("TODO", default)).Mark);

        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-2), 60)), "TODO-1");
        Assert.NotEqual(written, Full(await mary.Lists.GetListFull("TODO", default)).Mark);
    }

    [Fact]
    public async Task NothingBuiltForTheBoard_ReadsTheTime()
    {
        var (w, mary) = await WithATodoAsync();
        var events = (await w.EventsAsync("TODO-1")).Select(e => e.Kind).ToList();
        Written(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", Now.AddMinutes(-5), 600, 540)), "TODO-1");

        var issue = JsonSerializer.Serialize(Value(await mary.Issues.GetIssue("TODO-1", default)));
        Assert.DoesNotContain("counted", issue, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ranSeconds", issue, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(events, (await w.EventsAsync("TODO-1")).Select(e => e.Kind));
        var thread = JsonSerializer.Serialize(Value(await mary.Thread.GetEvents("TODO-1", default)));
        Assert.DoesNotContain("counted", thread, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await w.CommentsAsync("TODO-1"));
    }
}
