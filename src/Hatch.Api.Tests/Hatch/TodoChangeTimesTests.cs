using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A todo change may say <c>happenedAt</c>: when it happened, as against <see cref="EfHatchTodoChange.ReceivedAt"/>, when it
/// arrived. Every write it makes carries that time as <see cref="EfHatchIssueEvent.At"/>, with the server's own clock moved
/// aside to <see cref="EfHatchIssueEvent.ArrivedAt"/>.
/// </summary>
public class TodoChangeTimesTests
{
    [Fact]
    public async Task AClosedTodo_TimedThreeDaysBack_ClosesThere_AndTheEventIsFoundByAtForThatDay()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-10).ToString("O"),
        }), "TODO-1");

        var happened = TodoTestClock.Now.AddDays(-3);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", happenedAt = happened.ToString("O"),
        }), "TODO-1");

        var row = await w.RowAsync("TODO-1");
        Assert.Equal(happened, row.ClosedAt);
        Assert.Equal(TodoTestClock.Now, row.UpdatedAt);

        var statusEvent = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.StatusChanged);
        Assert.Equal(happened, statusEvent.At);
        Assert.Equal(TodoTestClock.Now, statusEvent.ArrivedAt);

        var dayStart = new DateTimeOffset(happened.Year, happened.Month, happened.Day, 0, 0, 0, TimeSpan.Zero);
        await using var db = new HatchContext(w.Options);
        var ofThatDay = await db.IssueEvents.IgnoreQueryFilters()
            .Where(e => e.At >= dayStart && e.At < dayStart.AddDays(1)).ToListAsync();
        Assert.Contains(ofThatDay, e => e.Kind == EfHatchIssueEvent.StatusChanged);
    }

    [Fact]
    public async Task ATimedComment_SetsCreatedAtThere_AndItsEventCarriesBothTimes()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-2).ToString("O"),
        }), "TODO-1");

        var happened = TodoTestClock.Now.AddHours(-6);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "done by hand", happenedAt = happened.ToString("O"),
        }), "TODO-1");

        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal(happened, comment.CreatedAt);

        var commentEvent = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.Commented);
        Assert.Equal(happened, commentEvent.At);
        Assert.Equal(TodoTestClock.Now, commentEvent.ArrivedAt);
    }

    [Fact]
    public async Task AFutureTime_StaysTheClock_ABeforeCreationTime_ClampsToIt_AndABadValueRefusesButTheNextWrites()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var madeAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var made = Guid.NewGuid();
        Written(await Send(mary, new
        {
            id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = madeAt.ToString("O"),
        }), "TODO-1");
        Assert.Equal(madeAt, (await w.RowAsync("TODO-1")).CreatedAt);

        var future = TodoTestClock.Now.AddDays(1);
        var before = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "in the future", happenedAt = future.ToString("O") },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "before it was made", happenedAt = before.ToString("O") },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "yesterday", happenedAt = "yesterday" },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "a number", happenedAt = 5 },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "no offset", happenedAt = "2026-01-01T00:00:00" },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "plain" });

        Assert.Equal(["written", "written", "refused", "refused", "refused", "written"], results.Select(r => r.Outcome));

        var comments = (await w.CommentsAsync("TODO-1")).OrderBy(c => c.Id).ToList();
        var commentEvents = (await w.EventsAsync("TODO-1")).Where(e => e.Kind == EfHatchIssueEvent.Commented).OrderBy(e => e.Id).ToList();
        Assert.Equal(3, comments.Count);
        Assert.Equal(3, commentEvents.Count);

        Assert.Equal("in the future", comments[0].Body);
        Assert.Equal(TodoTestClock.Now, comments[0].CreatedAt);
        Assert.Equal(TodoTestClock.Now, commentEvents[0].At);
        Assert.Null(commentEvents[0].ArrivedAt);

        Assert.Equal("before it was made", comments[1].Body);
        Assert.Equal(madeAt, comments[1].CreatedAt);
        Assert.Equal(madeAt, commentEvents[1].At);
        Assert.Equal(TodoTestClock.Now, commentEvents[1].ArrivedAt);

        Assert.Equal("plain", comments[2].Body);
        Assert.Equal(TodoTestClock.Now, comments[2].CreatedAt);
        Assert.Equal(TodoTestClock.Now, commentEvents[2].At);
        Assert.Null(commentEvents[2].ArrivedAt);
    }

    [Fact]
    public async Task MakeThenState_SameDay_BothTimed_ClosesAfterItWasMade()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var madeAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var closedAt = new DateTimeOffset(2026, 12, 1, 17, 0, 0, TimeSpan.Zero);
        var made = Guid.NewGuid();

        var results = await Send(mary,
            new { id = made, kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = madeAt.ToString("O") },
            new { id = Guid.NewGuid(), kind = "state", todo = made, state = "done", happenedAt = closedAt.ToString("O") });

        Assert.All(results, r => Assert.Equal("written", r.Outcome));

        var row = await w.RowAsync("TODO-1");
        Assert.Equal(madeAt, row.CreatedAt);
        Assert.Equal(closedAt, row.ClosedAt);
        Assert.True(row.ClosedAt > row.CreatedAt);
    }

    [Fact]
    public async Task TwoEventsWithTheSameHappenedAt_KeepTheOrderTheyWereSentIn()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var same = TodoTestClock.Now.AddDays(-1);
        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "first", happenedAt = same.ToString("O") },
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "second", happenedAt = same.ToString("O") });
        Assert.All(results, r => Assert.Equal("written", r.Outcome));

        var events = Value(await mary.Thread.GetEvents("TODO-1", default));
        var commentEvents = events.Where(e => e.Kind == EfHatchIssueEvent.Commented).ToList();
        var comments = (await w.CommentsAsync("TODO-1")).OrderBy(c => c.Id).ToList();
        Assert.Equal(2, commentEvents.Count);
        Assert.Equal("second", comments[1].Body);

        // Newest first: the later-sent of the two equal times is listed first.
        Assert.True(commentEvents[0].Id > commentEvents[1].Id);
        Assert.Equal(comments[1].CreatedAt, commentEvents[0].At);
    }

    [Fact]
    public async Task ATimedEditOrComment_NamingABoardIssue_IsRefused_AndWritesNothing_UntimedIsNotAffected()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = await w.EventsAsync(w.BoardIssueKey);

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "edit", todo = w.BoardIssueKey, fields = new { title = new { to = "Renamed" } }, happenedAt = TodoTestClock.Now.AddDays(-1).ToString("O") },
            new { id = Guid.NewGuid(), kind = "comment", todo = w.BoardIssueKey, body = "a note", happenedAt = TodoTestClock.Now.AddDays(-1).ToString("O") });

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.All(results, r => Assert.Equal(ActionOutcome.NoSuchTodo, r.Reason));
        Assert.Equal(before, await w.EventsAsync(w.BoardIssueKey));
    }

    [Fact]
    public async Task ABoardIssuesEvent_CarriesOnlyTheServersClock_EvenWithAStrayHappenedAtOnTheRequest()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default));

        var raw = """{ "title": "Renamed", "happenedAt": "2020-01-01T00:00:00Z" }""";
        var request = JsonSerializer.Deserialize<IssuePatchRequest>(raw, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Value(await mary.Issues.PatchIssue("TODO-1", request, default));

        var retitled = Assert.Single(await w.EventsAsync("TODO-1"), e => e.Kind == EfHatchIssueEvent.Retitled);
        Assert.Equal(TodoTestClock.Now, retitled.At);
        Assert.Null(retitled.ArrivedAt);
    }

    [Fact]
    public async Task AResentChange_KeepsTheFirstHappenedAt_AndWritesNoSecondEvent()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-5).ToString("O"),
        }), "TODO-1");

        var id = Guid.NewGuid();
        var happened = TodoTestClock.Now.AddDays(-1);

        Written(await Send(mary, new { id, kind = "comment", todo = "TODO-1", body = "note", happenedAt = happened.ToString("O") }), "TODO-1");
        var before = await w.EventsAsync("TODO-1");

        var again = await Send(mary, new { id, kind = "comment", todo = "TODO-1", body = "note", happenedAt = TodoTestClock.Now.ToString("O") });
        Assert.Equal("already_written", Assert.Single(again).Outcome);

        Assert.Equal(before.Count, (await w.EventsAsync("TODO-1")).Count);

        var record = (await w.RecordsAsync()).Single(r => r.ChangeId == id);
        Assert.Equal(happened, record.HappenedAt);
    }

    // ---- Helpers ----

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) =>
        TodoChangesControllerTests.Send(s.Changes, changes);

    private static void Written(IReadOnlyList<TodoChangeResult> results, string key)
    {
        var only = Assert.Single(results);
        Assert.True(only.Outcome == "written", only.Reason);
        Assert.Equal(key, only.Key);
        Assert.Null(only.Reason);
    }

    private static T Value<T>(Microsoft.AspNetCore.Mvc.ActionResult<T> result) =>
        result.Value ?? throw new Xunit.Sdk.XunitException($"expected a value, got {result.Result}");

    private static IssueDto Created(Microsoft.AspNetCore.Mvc.ActionResult<IssueDto> result)
    {
        var created = Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedResult>(result.Result);
        return Assert.IsType<IssueDto>(created.Value);
    }
}
