using System.Data.Common;
using System.Diagnostics;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Harness = Hatch.Api.Tests.Hatch.ConversationTakeoverTests.Harness;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A runner's two waits, <c>conversation-turns/next</c> and <c>takeover</c> (HA-3885): each looks every
/// two seconds, a change made through the same copy of the API wakes it at once, and an idle wait is
/// cheap in statements. The person's own wait on <c>events</c> keeps its half second.
/// </summary>
public class RunnerWaitTests
{
    private const string One = ConversationTakeoverTests.One;

    /// <summary>Well under a look (2 s), well over the time a wake and a database round trip take.</summary>
    private static readonly TimeSpan AtOnce = TimeSpan.FromSeconds(1);

    /// <summary>A look, and the answer that follows it.</summary>
    private static readonly TimeSpan NextLook = TimeSpan.FromSeconds(3);

    private static Task<Harness> NewAsync([System.Runtime.CompilerServices.CallerFilePath] string owner = "") =>
        ConversationTakeoverTests.NewAsync(owner);

    private static async Task<(T Value, TimeSpan Took)> AfterAsync<T>(Task<T> wait, Func<Task> change)
    {
        // Long enough for the wait to have looked once and be asleep.
        await Task.Delay(700);
        Assert.False(wait.IsCompleted, "the wait answered before anything changed");

        var timer = Stopwatch.StartNew();
        await change();
        var value = await wait.WaitAsync(TimeSpan.FromSeconds(10));
        return (value, timer.Elapsed);
    }

    private static Task Send(Harness h, Guid id) =>
        h.People().Send(id, new ConversationMessageRequest("hello"), default);

    // ---- the turn wait ----

    [SkippableFact(Timeout = 60_000)]
    public async Task ANextWait_AnswersAtOnce_WhenATurnIsSentThroughTheSameCopy()
    {
        await using var h = await NewAsync();
        h.Wake = new RunnerWake();
        var (key, id) = await h.StartedAsync();

        var (answer, took) = await AfterAsync(h.Loop(key).Next(One, 20, default), () => Send(h, id));

        Assert.NotNull(answer.Value);
        Assert.True(took < AtOnce, $"took {took}");
    }

    [SkippableFact(Timeout = 60_000)]
    public async Task ANextWait_SeesATurnAtTheNextLook_WithNoWake_OrWhenItIsWrittenStraightToTheDatabase()
    {
        foreach (var wake in new RunnerWake?[] { null, new RunnerWake() })
        {
            await using var h = await NewAsync();
            h.Wake = wake;
            var (key, id) = await h.StartedAsync();

            var (answer, took) = await AfterAsync(h.Loop(key).Next(One, 20, default), async () =>
            {
                await using var db = h.Connect();
                db.ConversationTurns.Add(new EfHatchConversationTurn
                {
                    Id = Guid.NewGuid(), ConversationId = id, Prompt = "straight", CreatedAt = DateTimeOffset.UtcNow,
                });
                await db.SaveChangesAsync();
            });

            Assert.NotNull(answer.Value);
            Assert.True(took < TimeSpan.FromSeconds(2.5), $"took {took}");
        }
    }

    [SkippableFact(Timeout = 60_000)]
    public async Task TwoNextWaits_RacingForOneTurn_HandItOutOnce()
    {
        await using var h = await NewAsync();
        h.Wake = new RunnerWake();
        var (key, id) = await h.StartedAsync();

        using var stop = new CancellationTokenSource();
        var first = h.Loop(key).Next(One, 20, stop.Token);
        var second = h.Loop(key).Next(One, 20, stop.Token);
        await Task.Delay(700);
        await Send(h, id);

        var done = await Task.WhenAny(first, second).WaitAsync(TimeSpan.FromSeconds(10));
        var other = done == first ? second : first;
        Assert.NotNull(done.Result.Value);

        // The loser goes on waiting, with a look or two in that time that find nothing.
        await Task.Delay(NextLook);
        Assert.False(other.IsCompleted, "the turn went to both");

        await stop.CancelAsync();
        Assert.Null((await other).Value);
    }

    // ---- the takeover wait ----

    [SkippableFact(Timeout = 60_000)]
    public async Task ATakeoverWait_AnswersAtOnce_WhenOneIsAsked_AndAgainWhenItIsGivenBack()
    {
        await using var h = await NewAsync();
        h.Wake = new RunnerWake();
        var (key, id) = await h.StartedAsync();

        var (asked, askedIn) = await AfterAsync(h.Loop(key).Takeover(One, null, 20, default), () => h.TakeAsync(id));
        Assert.Equal("asked", asked.Value!.State);
        Assert.True(askedIn < AtOnce, $"asked took {askedIn}");

        var seen = $"{asked.Value.Id}:{asked.Value.State}:{asked.Value.When}";
        var (held, heldIn) = await AfterAsync(h.Loop(key).Takeover(One, seen, 20, default),
            async () => Assert.Equal(204, Code(await h.Loop(key).Standing(asked.Value.Id, new(One), default))));
        Assert.Equal("held", held.Value!.State);
        Assert.True(heldIn < AtOnce, $"held took {heldIn}");

        seen = $"{held.Value.Id}:{held.Value.State}:{held.Value.When}";
        var (back, backIn) = await AfterAsync(h.Loop(key).Takeover(One, seen, 20, default),
            async () => Assert.Equal(204, Code(await h.Takeover().Give(id, default))));
        Assert.Equal("returning", back.Value!.State);
        Assert.True(backIn < AtOnce, $"given back took {backIn}");
    }

    [SkippableFact(Timeout = 60_000)]
    public async Task ATakeoverWait_SeesAnAsk_AtTheNextLook_WithNoWake()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();

        var (asked, took) = await AfterAsync(h.Loop(key).Takeover(One, null, 20, default), () => h.TakeAsync(id));

        Assert.Equal("asked", asked.Value!.State);
        Assert.True(took < TimeSpan.FromSeconds(2.5), $"took {took}");
    }

    // ---- what they cost ----

    [SkippableFact(Timeout = 60_000)]
    public async Task AnEmptyNextLook_IsOneStatement()
    {
        await using var h = await NewAsync();
        var (key, _) = await h.StartedAsync();
        var count = new Statements();

        Assert.Equal(204, Code((await h.Loop(key, count).Next(One, 0, default)).Result));

        // The orphan check, the one settle before the loop, and the look itself.
        Assert.Equal(3, count.Sent);
    }

    [SkippableFact(Timeout = 90_000)]
    public async Task AnIdleRunner_SendsFewStatements_InTwentySeconds()
    {
        await using var h = await NewAsync();
        h.Wake = new RunnerWake();
        var (key, _) = await h.StartedAsync();
        var next = new Statements();
        var takeover = new Statements();

        var turns = h.Loop(key, next).Next(One, 20, default);
        var takeovers = h.Loop(key, takeover).Takeover(One, null, 20, default);

        Assert.Equal(204, Code((await turns).Result));
        Assert.Equal(204, Code((await takeovers).Result));
        Assert.InRange(next.Sent, 1, 20);
        Assert.InRange(takeover.Sent, 1, 18);
    }

    // ---- the person's wait ----

    [SkippableFact(Timeout = 60_000)]
    public async Task ThePersonsEventsWait_StillLooksEveryHalfSecond()
    {
        await using var h = await NewAsync();
        h.Wake = new RunnerWake();
        var (_, id) = await h.StartedAsync();

        var (lines, took) = await AfterAsync(h.People().Events(id, 0, 20, default), async () =>
        {
            await using var db = h.Connect();
            db.ConversationEvents.Add(new EfHatchConversationEvent
            {
                ConversationId = id, TurnId = default, Kind = EfHatchConversationEvent.User, Body = "hi", At = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        Assert.Single(lines.Value!);
        Assert.True(took < TimeSpan.FromSeconds(1.2), $"took {took}");
    }

    private static int Code(IActionResult? result) => result switch
    {
        StatusCodeResult s => s.StatusCode,
        ObjectResult o => o.StatusCode ?? 200,
        null => 204,
        _ => 200,
    };

    /// <summary>Counts the commands a context sends.</summary>
    private sealed class Statements : DbCommandInterceptor
    {
        private int sent;

        public int Sent => Volatile.Read(ref sent);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            Interlocked.Increment(ref sent);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            Interlocked.Increment(ref sent);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken ct = default)
        {
            Interlocked.Increment(ref sent);
            return ValueTask.FromResult(result);
        }
    }
}
