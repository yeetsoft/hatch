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
/// cheap in statements. The person's own wait on <c>events</c> keeps its half second. A caller that goes
/// away from any of the three mid-wait is answered quietly, wherever its cancellation lands (HA-4278).
/// </summary>
public class RunnerWaitTests
{
    private const string One = ConversationTakeoverTests.One;

    /// <summary>Well under a look (2 s), well over the time a wake and a database round trip take.</summary>
    private static readonly TimeSpan AtOnce = TimeSpan.FromSeconds(1);

    /// <summary>A look, and the answer that follows it.</summary>
    private static readonly TimeSpan NextLook = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long a wait whose caller has gone may take to answer: far under any wait, so one that did not hear
    /// its caller go fails here, and far over a slow machine's stall.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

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

    // ---- a caller that goes away ----

    /// <summary>
    /// A caller that goes away mid-wait gets the route's quiet answer wherever its cancellation lands
    /// (HA-4278): on the first look's last statement (<paramref name="afterMs"/> 0), or in the sleep after it.
    /// The statement is counted, not timed. A call with no wait says how many statements the checks and one
    /// look send, and the waiting call's caller is cancelled as the last of them is sent.
    /// </summary>
    [SkippableTheory(Timeout = 60_000)]
    [InlineData("events", 0)]
    [InlineData("events", 200)]
    [InlineData("next", 0)]
    [InlineData("next", 200)]
    [InlineData("takeover", 0)]
    [InlineData("takeover", 200)]
    public async Task ACallerThatGoesAwayMidWait_IsAnsweredQuietly_OnAStatementOrInTheSleep(string route, int afterMs)
    {
        await using var h = await NewAsync();
        h.Wake = new RunnerWake();
        var (key, id) = await h.StartedAsync();

        async Task<string> AskAsync(IInterceptor statements, int wait, CancellationToken ct) => route switch
        {
            "events" => Said(await h.People(statements).Events(id, 0, wait, ct)),
            "next" => Said(await h.Loop(key, statements).Next(One, wait, ct)),
            _ => Said(await h.Loop(key, statements).Takeover(One, null, wait, ct)),
        };

        var quiet = route == "events" ? "[]" : "204";
        var first = new Statements();
        Assert.Equal(quiet, await AskAsync(first, 0, default));
        Assert.True(first.Sent > 0, "the call with no wait sent no statement to count");

        using var caller = new CancellationTokenSource();
        var goes = new GoesAway(first.Sent, caller, TimeSpan.FromMilliseconds(afterMs));

        // More than the cap for events, since a caller may ask for any wait. The answer is bounded, or a wait
        // that never heard its caller go would run out on its own into the same quiet answer.
        var answer = await AskAsync(goes, route == "events" ? 9999 : 20, caller.Token).WaitAsync(Patience);

        Assert.Equal(quiet, answer);
        Assert.True(caller.IsCancellationRequested, "the caller never went away");

        // Cancelled on a statement, the wait sends nothing after it.
        if (afterMs == 0) Assert.Equal(first.Sent, goes.Sent);
    }

    /// <summary>
    /// The failure the build met (HA-4278), with the statement counted and no timer: the caller goes away as
    /// the second look sends its first statement, after one sleep.
    /// </summary>
    [SkippableFact(Timeout = 60_000)]
    public async Task AnEventsRead_WhoseCallerGoesAwayOnItsSecondLook_AnswersEmpty()
    {
        await using var h = await NewAsync();
        var (_, id) = await h.StartedAsync();

        var first = new Statements();
        Assert.Empty((await h.People(first).Events(id, 0, 0, default)).Value!);

        using var caller = new CancellationTokenSource();
        var goes = new GoesAway(first.Sent + 1, caller, TimeSpan.Zero);

        var lines = await h.People(goes).Events(id, 0, 20, caller.Token).WaitAsync(Patience);

        Assert.Empty(lines.Value!);
        Assert.True(caller.IsCancellationRequested, "the caller never went away");
        Assert.Equal(first.Sent + 1, goes.Sent);
    }

    /// <summary>
    /// The other way a cancellation comes back from a statement: the server is already running it. A lock
    /// holds the look's read there until the caller goes, so no clock decides where the cancellation lands.
    /// </summary>
    [SkippableFact(Timeout = 60_000)]
    public async Task AnEventsRead_WhoseCallerGoesAwayWhileTheServerRunsALook_AnswersEmpty()
    {
        await using var h = await NewAsync();
        var (_, id) = await h.StartedAsync();

        await using var holder = h.Connect();
        var events = holder.Model.FindEntityType(typeof(EfHatchConversationEvent))!;

        // Composed here and not at the calls: both names come from the model, and neither statement takes a parameter.
        var table = $"\"{events.GetSchema() ?? HatchContext.Schema}\".\"{events.GetTableName()}\"";
        var lockIt = $"LOCK TABLE {table} IN ACCESS EXCLUSIVE MODE";
        var blocked =
            $"""
            SELECT count(*)::int AS "Value" FROM pg_locks
            WHERE NOT granted AND locktype = 'relation' AND mode = 'AccessShareLock' AND relation = '{table}'::regclass
              AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
            """;

        await using var held = await holder.Database.BeginTransactionAsync();
        await holder.Database.ExecuteSqlRawAsync(lockIt);

        using var caller = new CancellationTokenSource();
        var read = h.People().Events(id, 0, 20, caller.Token);

        // Only the look's read asks to read that table, so a reader waiting on it is the look, on the server.
        await using var watcher = h.Connect();
        for (var waiting = Stopwatch.StartNew(); await watcher.Database.SqlQueryRaw<int>(blocked).SingleAsync() == 0;)
        {
            Assert.False(read.IsCompleted, "the read answered before it reached the lock");
            Assert.True(waiting.Elapsed < Patience, "the read never reached the lock");
            await Task.Delay(20);
        }

        await caller.CancelAsync();

        Assert.Empty((await read.WaitAsync(Patience)).Value!);
        await held.RollbackAsync();
    }

    /// <summary>What a route answered, in a word: <c>[]</c> for an empty list, <c>204</c> for no content.</summary>
    private static string Said<T>(ActionResult<T> answer) => answer switch
    {
        { Result: NoContentResult } => "204",
        { Result: { } other } => other.GetType().Name,
        { Value: System.Collections.ICollection { Count: 0 } } => "[]",
        _ => "a value",
    };

    private static int Code(IActionResult? result) => result switch
    {
        StatusCodeResult s => s.StatusCode,
        ObjectResult o => o.StatusCode ?? 200,
        null => 204,
        _ => 200,
    };

    /// <summary>Counts the commands a context sends.</summary>
    internal class Statements : DbCommandInterceptor
    {
        private int sent;

        public int Sent => Volatile.Read(ref sent);

        /// <summary>Called as each command is about to be sent, with how many that makes.</summary>
        protected virtual void Sending(int count)
        {
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            Sending(Interlocked.Increment(ref sent));
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            Sending(Interlocked.Increment(ref sent));
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken ct = default)
        {
            Sending(Interlocked.Increment(ref sent));
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Counts as <see cref="Statements"/> does, and makes the caller go away as statement <paramref name="at"/>
    /// is sent, or <paramref name="after"/> later. The token is cancelled before the driver has the
    /// statement, so with no delay the cancellation lands on that statement and nowhere else.
    /// </summary>
    internal sealed class GoesAway(int at, CancellationTokenSource caller, TimeSpan after) : Statements
    {
        protected override void Sending(int count)
        {
            if (count != at) return;

            if (after > TimeSpan.Zero) caller.CancelAfter(after);
            else caller.Cancel();
        }
    }
}
