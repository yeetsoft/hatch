using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.TodoChangeKinds;
using Microsoft.EntityFrameworkCore;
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

        // The queue refuses every kind but a comment to a key, before the kind runs, in the sentence the kind keeps for it.
        Refused(result, TimeTodoChange.NotAPerson);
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
            Stretch(Guid.NewGuid(), "TODO-2", Now.AddMinutes(-20), 90));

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

    // A minute counts once. The kept stretch in these is [T, T + 100 s).
    private static readonly DateTimeOffset T = Now.AddHours(-1);

    private static List<(DateTimeOffset Start, long Ran, long Counted)> Rows(IEnumerable<EfHatchTodoTime> times) =>
        times.Select(t => (t.StartedAt, t.RanSeconds, t.CountedSeconds)).ToList();

    private static async Task<(TodoWorld World, TodoSession Mary)> WithAKeptStretchAsync()
    {
        var (w, mary) = await WithATodoAsync();
        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T, 100)), 100);
        return (w, mary);
    }

    private static TodoChangeResult KeptOf(IReadOnlyList<TodoChangeResult> results, long seconds, string outcome = "written")
    {
        var only = Assert.Single(results);
        Assert.True(only.Outcome == outcome, only.Reason);
        Assert.Equal(seconds, only.KeptSeconds);
        return only;
    }

    [Fact]
    public async Task AStretchInsideKeptTime_KeepsNothing_AndIsStillWritten()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(20), 30)), 0);

        Assert.Equal([(T, 100L, 100L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AStretchOverTheSameTimeUnderAnotherChange_KeepsNothing()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T, 100)), 0);

        Assert.Equal([(T, 100L, 100L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AStretchBeforeAndIntoKeptTime_KeepsTheBeforePart_AsLongAsItCounted()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-50), 100)), 50);

        Assert.Equal([(T, 100L, 100L), (T.AddSeconds(-50), 50L, 50L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AStretchIntoKeptTimeAndPastIt_KeepsThePastPart()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(60), 100)), 60);

        Assert.Equal([(T, 100L, 100L), (T.AddSeconds(100), 60L, 60L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AStretchAroundKeptTime_IsKeptAsTwoRows()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-30), 200)), 100);

        Assert.Equal(
            [(T, 100L, 100L), (T.AddSeconds(-30), 30L, 30L), (T.AddSeconds(100), 70L, 70L)],
            Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AStretchAlreadyKept_IsNeverChangedByOneThatArrivesLater()
    {
        var (w, mary) = await WithAKeptStretchAsync();
        var first = Assert.Single(await w.TimesAsync());

        await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-30), 200));

        var kept = (await w.TimesAsync()).Single(t => t.Id == first.Id);
        Assert.Equal((first.StartedAt, first.RanSeconds, first.CountedSeconds, first.ChangeId), (kept.StartedAt, kept.RanSeconds, kept.CountedSeconds, kept.ChangeId));
    }

    [Fact]
    public async Task AnotherPersonsTime_IsNeverCutAgainstTheCallers_AndBothKeepTheSameHour()
    {
        var (w, _) = await WithAKeptStretchAsync();
        await w.AddMemberAsync(w.Joe);
        var joe = await w.OpenAsync(w.Joe);

        KeptOf(await Send(joe, Stretch(Guid.NewGuid(), "TODO-1", T, 100)), 100);

        var rows = await w.TimesAsync();
        Assert.Equal([w.Mary.Id, w.Joe.Id], rows.Select(t => t.PersonId));
        Assert.Equal([(T, 100L, 100L), (T, 100L, 100L)], Rows(rows));
    }

    [Fact]
    public async Task TwoStretchesInOneQueue_TheFirstKeepsTheMinutes_InEitherOrder()
    {
        var (w, mary) = await WithATodoAsync();

        var results = await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T, 100), Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-50), 100));

        Assert.Equal([100L, 50L], results.Select(r => r.KeptSeconds));
        Assert.Equal([(T, 100L, 100L), (T.AddSeconds(-50), 50L, 50L)], Rows(await w.TimesAsync()));

        var reverse = await TodoWorld.NewAsync();
        var maryAgain = await reverse.OpenAsync(reverse.Mary);
        await AddTodoAsync(maryAgain, "Sweep");

        results = await Send(maryAgain, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-50), 100), Stretch(Guid.NewGuid(), "TODO-1", T, 100));

        Assert.Equal([100L, 50L], results.Select(r => r.KeptSeconds));
        Assert.Equal([(T.AddSeconds(-50), 100L, 100L), (T.AddSeconds(50), 50L, 50L)], Rows(await reverse.TimesAsync()));
    }

    [Fact]
    public async Task AStretchOverTimeKeptOnATodoInAListThePersonHasLeft_StillKeepsNothingOfIt()
    {
        var (w, _) = await WithATodoAsync();
        await w.AddListAsync("CHORES", w.Mary);
        var chores = await w.OpenAsync(w.Mary);
        Assert.IsType<CreatedResult>((await chores.Lists.AddTodo("CHORES", new TodoCreateRequest("Mop", null, null, null), default)).Result);
        // The list's own todo is CHORES-1; the first list's is TODO-1.
        Assert.Equal("CHORES-1", Assert.Single(await Send(chores, Stretch(Guid.NewGuid(), "CHORES-1", T, 100))).Key);

        await using (var db = new HatchContext(w.Options))
        {
            var chore = await db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Key == "CHORES");
            db.ProjectMembers.RemoveRange(db.ProjectMembers.Where(m => m.ProjectId == chore.Id && m.PersonId == w.Mary.Id));
            await db.SaveChangesAsync();
        }

        var after = await w.OpenAsync(w.Mary);
        KeptOf(await Send(after, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-20), 60)), 20);

        var rows = await w.TimesAsync();
        Assert.Equal([(T, 100L, 100L), (T.AddSeconds(-20), 20L, 20L)], Rows(rows));
        Assert.NotEqual(rows[0].IssueId, rows[1].IssueId);
    }

    [Fact]
    public async Task APieceUnderTenSeconds_IsNotKept_AndTheRestOfTheStretchIs()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-5), 200)), 95);

        Assert.Equal([(T, 100L, 100L), (T.AddSeconds(100), 95L, 95L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AWholeStretchUnderTenSeconds_KeepsNothing_AndTenSecondsKeepsAll()
    {
        var (w, mary) = await WithATodoAsync();

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T, 9)), 0);
        Assert.Empty(await w.TimesAsync());

        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T, 10)), 10);
        Assert.Equal([(T, 10L, 10L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AShortenedStretch_CoversOnlyWhatItCounted()
    {
        var (w, mary) = await WithAKeptStretchAsync();

        // Ran past the start of kept time, counted only the part before it.
        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-100), 200, 50)), 50);
        // Counted only a part wholly inside kept time.
        KeptOf(await Send(mary, Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(50), 200, 30)), 0);

        Assert.Equal([(T, 100L, 100L), (T.AddSeconds(-100), 200L, 50L)], Rows(await w.TimesAsync()));
    }

    [Fact]
    public async Task AStretchCutInTwo_SentAgain_IsAlreadyWrittenWithTheSameKeptSeconds_AndAddsNoRow()
    {
        var (w, mary) = await WithAKeptStretchAsync();
        var around = Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(-30), 200);
        KeptOf(await Send(mary, around), 100);

        var again = KeptOf(await Send(mary, around), 100, "already_written");

        Assert.Equal("TODO-1", again.Key);
        Assert.Equal(3, (await w.TimesAsync()).Count);
    }

    [Fact]
    public async Task AFullyCoveredStretch_SentAgain_IsAlreadyWrittenWithZeroKept()
    {
        var (w, mary) = await WithAKeptStretchAsync();
        var inside = Stretch(Guid.NewGuid(), "TODO-1", T.AddSeconds(20), 30);
        KeptOf(await Send(mary, inside), 0);

        KeptOf(await Send(mary, inside), 0, "already_written");

        Assert.Single(await w.TimesAsync());
    }

    [SkippableFact]
    public async Task TwoStretchesOverTheSameMinutesFromTwoSessionsAtOnce_KeepThoseMinutesOnce()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - this goes through a real Postgres. Run `make test-api-db`.");
        var w = await TodoWorld.NewAsync(await HatchDatabase.PrepareAsync());
        var first = await w.OpenAsync(w.Mary);
        await AddTodoAsync(first, "Sweep");
        var second = await w.OpenAsync(w.Mary);

        var sent = await Task.WhenAll(
            TodoChangesControllerTests.Send(first.Changes, Stretch(Guid.NewGuid(), "TODO-1", T, 300)),
            TodoChangesControllerTests.Send(second.Changes, Stretch(Guid.NewGuid(), "TODO-1", T, 300)));

        Assert.All(sent.Select(Assert.Single), r => Assert.Equal("written", r.Outcome));
        Assert.Equal([0L, 300L], sent.Select(s => s[0].KeptSeconds ?? -1).Order());
        var row = Assert.Single(await w.TimesAsync());
        Assert.Equal((T, 300L, 300L), (row.StartedAt, row.RanSeconds, row.CountedSeconds));
    }
}
