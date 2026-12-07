using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>clock</c> change turns the sender's own Peck clock on or off, through the queue, with the same write
/// <c>PUT /api/me/clock</c> makes. It names no todo.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class TodoChangeClockTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private const string NotAnAgent = "turning the clock off is a person's own, not an agent's";

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) =>
        TodoChangesControllerTests.Send(s.Changes, changes);

    private static async Task<List<EfHatchPersonClock>> ClocksAsync(TodoWorld w)
    {
        await using var db = new HatchContext(w.Options);
        return await db.PersonClocks.AsNoTracking().OrderBy(c => c.PersonId).ToListAsync();
    }

    [Fact]
    public async Task AClockChange_SavesTheSendersSetting_AndIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var only = Assert.Single(await Send(mary, new { id = Guid.NewGuid(), kind = "clock", on = false }));

        Assert.True(only.Outcome == "written", only.Reason);
        Assert.Null(only.Reason);
        var row = Assert.Single(await ClocksAsync(w));
        Assert.Equal((w.Mary.Id, false, Now), (row.PersonId, row.ClockOn, row.UpdatedAt));
    }

    [Fact]
    public async Task TurningItBackOn_ChangesTheSameRow()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "clock", on = false },
            new { id = Guid.NewGuid(), kind = "clock", on = true });

        Assert.Equal(["written", "written"], results.Select(r => r.Outcome));
        Assert.True(Assert.Single(await ClocksAsync(w)).ClockOn);
    }

    [Fact]
    public async Task TheSameChangeSentTwice_IsWrittenOnce_AndTheSecondIsAlreadyWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var change = new { id = Guid.NewGuid(), kind = "clock", on = false };

        Assert.Equal("written", Assert.Single(await Send(mary, change)).Outcome);
        Assert.Equal("already_written", Assert.Single(await Send(mary, change)).Outcome);

        Assert.False(Assert.Single(await ClocksAsync(w)).ClockOn);
    }

    [Fact]
    public async Task AKey_IsRefusedWithTheRoutesSentence_AndNothingIsSaved()
    {
        var w = await TodoWorld.NewAsync();
        var key = await w.OpenKeyAsync();

        var only = Assert.Single(await Send(key, new { id = Guid.NewGuid(), kind = "clock", on = false }));

        Assert.Equal("refused", only.Outcome);
        Assert.Equal(NotAnAgent, only.Reason);
        Assert.Empty(await ClocksAsync(w));
    }

    [Theory]
    [InlineData("{ \"id\": \"{0}\", \"kind\": \"clock\" }")]
    [InlineData("{ \"id\": \"{0}\", \"kind\": \"clock\", \"on\": null }")]
    [InlineData("{ \"id\": \"{0}\", \"kind\": \"clock\", \"on\": \"false\" }")]
    [InlineData("{ \"id\": \"{0}\", \"kind\": \"clock\", \"on\": 0 }")]
    public async Task ABodyWithNoBoolean_IsRefused_AndTheRestOfTheQueueIsWritten(string json)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var bad = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(json.Replace("{0}", Guid.NewGuid().ToString()));

        var results = await Send(mary, bad, new { id = Guid.NewGuid(), kind = "clock", on = false });

        Assert.Equal(["refused", "written"], results.Select(r => r.Outcome));
        Assert.NotNull(results[0].Reason);
        Assert.False(Assert.Single(await ClocksAsync(w)).ClockOn);
    }

    [Fact]
    public async Task NobodyElsesSettingMoves()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var joe = await w.OpenAsync(w.Joe);

        await Send(joe, new { id = Guid.NewGuid(), kind = "clock", on = false });
        await Send(mary, new { id = Guid.NewGuid(), kind = "clock", on = false, person = w.Joe.Id, personId = w.Joe.Id });
        await Send(mary, new { id = Guid.NewGuid(), kind = "clock", on = true });

        var rows = (await ClocksAsync(w)).ToDictionary(c => c.PersonId, c => c.ClockOn);
        Assert.Equal(2, rows.Count);
        Assert.False(rows[w.Joe.Id]);
        Assert.True(rows[w.Mary.Id]);
    }

    [Fact]
    public async Task ATimeChange_FromAPersonWhoseClockIsOff_IsStillWritten()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new global::Hatch.Contracts.TodoCreateRequest("Sweep", null, null, null), default)).Result);
        await Send(mary, new { id = Guid.NewGuid(), kind = "clock", on = false });

        var only = Assert.Single(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "time", todo = "TODO-1", startedAt = Now.AddMinutes(-10).ToString("O"), ranSeconds = 300,
        }));

        Assert.True(only.Outcome == "written", only.Reason);
        Assert.Single(await w.TimesAsync());
    }
}
