using System.Diagnostics;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A conversation as the board keeps it (HA-3601): a person starts one on a runner they own, sends, reads
/// it grow and stops it; a test standing in for the runner calls the runner routes with its key.
///
/// <para>Postgres, because the rules that matter are the database's: one open turn per conversation is a
/// filtered unique index, and a turn is handed out once because the claim is a conditional
/// <c>UPDATE</c>. The in-memory provider holds neither. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.</para>
/// </summary>
public class ConversationsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private const string Machine = "BENDER";

    // ---- 1 and 2: starting ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AConversation_StartsOnlyOnARunnerTheCallerOwns_AnyOtherRunnerAnswers404()
    {
        await using var h = await NewAsync(wall: true);
        var mine = await h.RunnerAsync("mine", h.Ann);
        var his = await h.RunnerAsync("his", h.Bob);
        var nobodys = await h.RunnerAsync("nobodys", null);

        h.As(h.Ann);
        Assert.Equal(201, Code(await h.People().Start(new ConversationStartRequest("mine"), default)));
        Assert.Equal(404, Code(await h.People().Start(new ConversationStartRequest("his"), default)));

        // A runner with no owner is nobody's to talk to while the wall is on, an admin's included.
        Assert.Equal(404, Code(await h.People().Start(new ConversationStartRequest("nobodys"), default)));
        h.As(h.Admin);
        Assert.Equal(404, Code(await h.People().Start(new ConversationStartRequest("his"), default)));
        Assert.Equal(404, Code(await h.People().Start(new ConversationStartRequest("nobodys"), default)));
        Assert.Equal(404, Code(await h.People().Start(new ConversationStartRequest("no-such-runner"), default)));

        Assert.NotNull(mine);
        Assert.NotNull(his);
        Assert.NotNull(nobodys);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WithTheWallOff_AnyRunnerIsTheCallers_AndTheConversationBelongsToNoOne()
    {
        await using var h = await NewAsync(wall: false);
        await h.RunnerAsync("lone", null);

        var started = await h.People().Start(new ConversationStartRequest("lone"), default);
        Assert.Equal(201, Code(started));

        var id = Started(started);
        await using var db = h.Connect();
        Assert.Null((await db.Conversations.SingleAsync()).PersonId);
        Assert.Equal(id, (await h.People().List(default)).Value!.Single().Id);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AStart_IsRefusedWithASentence_WhenNoLiveSessionOffersConversations()
    {
        await using var h = await NewAsync(wall: true);
        var key = await h.RunnerAsync("quiet", h.Ann, session: false);
        h.As(h.Ann);

        // No session at all.
        var none = await h.People().Start(new ConversationStartRequest("quiet"), default);
        Assert.Equal(409, Code(none));
        Assert.Equal("this runner does not offer conversations", Text(none));

        // A live session that has not said.
        await h.SessionAsync(key.Id, conversations: null);
        Assert.Equal(409, Code(await h.People().Start(new ConversationStartRequest("quiet"), default)));

        // A live session that says why not: that sentence is the answer.
        await h.SessionAsync(key.Id, conversations: false, why: "the agent is not installed");
        var why = await h.People().Start(new ConversationStartRequest("quiet"), default);
        Assert.Equal(409, Code(why));
        Assert.Equal("the agent is not installed", Text(why));

        // A session that offers, but has gone quiet, does not count.
        await h.SessionAsync(key.Id, conversations: true, seen: Now.AddDays(-1));
        Assert.Equal(409, Code(await h.People().Start(new ConversationStartRequest("quiet"), default)));

        await h.SessionAsync(key.Id, conversations: true);
        Assert.Equal(201, Code(await h.People().Start(new ConversationStartRequest("quiet"), default)));
    }

    // ---- 3: send and read ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AMessage_IsReadBackInTheTranscript_AndTheAnswerGrowsIt()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("hello there"), default)));

        var read = (await h.People().Get(id, default)).Value!;
        Assert.Equal("queued", read.State);
        Assert.Equal("mine", read.Runner);
        var line = Assert.Single(read.Events!);
        Assert.Equal(("user", "hello there"), (line.Kind, line.Body));

        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.Equal("hello there", turn.Prompt);
        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);

        var pieces = new ConversationPiecesRequest("agent-1", [new("activity", "read a file"), new("text", "hi")]);
        Assert.False((await h.Runner(key).Pieces(turn.TurnId, pieces, default)).Value!.Stop);

        var all = (await h.People().Get(id, default)).Value!.Events!;
        Assert.Equal(["user", "activity", "text"], all.Select(e => e.Kind).ToArray());
        Assert.Equal(all.Select(e => e.Id).Order().ToArray(), all.Select(e => e.Id).ToArray());

        // after is a cursor: only what came later.
        var later = (await h.People().Events(id, all[1].Id, 0, default)).Value!;
        Assert.Equal(["text"], later.Select(e => e.Kind).ToArray());

        Assert.Equal(200, Code(await h.Runner(key).End(turn.TurnId, new ConversationEndRequest("done", 10, 0.5m), default)));
        Assert.Equal("idle", (await h.People().Get(id, default)).Value!.State);

        // The next turn resumes the agent's session and stays on the machine.
        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("and again"), default)));
        var second = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.Equal("agent-1", second.AgentSessionId);
    }

    // ---- 4: one turn at a time ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ASecondSend_WhileATurnIsOpen_IsRefused_QueuedOrClaimed()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("one"), default)));

        var queued = await h.People().Send(id, new ConversationMessageRequest("two"), default);
        Assert.Equal(409, Code(queued));
        Assert.Equal("a turn is running", Text(queued));

        await h.Runner(key).Next(Machine, 0, default);
        var claimed = await h.People().Send(id, new ConversationMessageRequest("two"), default);
        Assert.Equal(409, Code(claimed));
        Assert.Equal("a turn is running", Text(claimed));

        // A refused send leaves nothing in the transcript.
        Assert.Single((await h.People().Get(id, default)).Value!.Events!);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TwoSendsRacing_LeaveOneTurn_TheDatabaseHoldsTheRefusal()
    {
        await using var h = await NewAsync(wall: true);
        var (_, id) = await h.StartedAsync(h.Ann);

        var results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(i => Task.Run(async () => Code(await h.People().Send(id, new ConversationMessageRequest($"m{i}"), default)))));

        Assert.Equal(1, results.Count(c => c == 204));
        Assert.Equal(5, results.Count(c => c == 409));

        await using var db = h.Connect();
        Assert.Single(await db.ConversationTurns.ToListAsync());
        Assert.Single(await db.ConversationEvents.ToListAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATurnWhoseRunnerWentAway_IsEndedAsFailed_SoTheNextSendGoesThrough()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        await h.Runner(key).Next(Machine, 0, default);

        // Every session of the key is over.
        await using (var db = h.Connect())
            await db.RunnerSessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.EndedAt, (DateTimeOffset?)Now.AddMinutes(-1)));

        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("two"), default)));

        var events = (await h.People().Get(id, default)).Value!.Events!;
        Assert.Equal(["user", "error", "user"], events.Select(e => e.Kind).ToArray());
        await using var check = h.Connect();
        Assert.Equal(["failed", null], (await check.ConversationTurns.OrderBy(t => t.CreatedAt).ThenBy(t => t.State).ToListAsync())
            .OrderBy(t => t.State == "ended" ? 0 : 1).Select(t => t.Outcome).ToArray());
    }

    // ---- 5: reading live ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AReadWithWait_ReturnsWithinTwoSecondsOfANewEvent_OrEmptyWhenTheWaitEnds()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("go"), default);
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        var cursor = (await h.People().Get(id, default)).Value!.Events!.Max(e => e.Id);

        var watch = Stopwatch.StartNew();
        var read = Task.Run(async () => (await h.People().Events(id, cursor, 20, default)).Value!);
        await Task.Delay(700);
        await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, [new("text", "now")]), default);
        var got = await read;
        var took = watch.Elapsed;

        Assert.Equal(["now"], got.Select(e => e.Body).ToArray());
        Assert.True(took < TimeSpan.FromSeconds(0.7 + 2), $"the read took {took}");

        // Nothing new: the wait runs out and the answer is empty.
        var quiet = Stopwatch.StartNew();
        var empty = (await h.People().Events(id, got.Max(e => e.Id), 1, default)).Value!;
        Assert.Empty(empty);
        Assert.InRange(quiet.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(3));

        // A wait is capped, and a caller that goes away ends the read.
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        Assert.Empty((await h.People().Events(id, got.Max(e => e.Id), 9999, cancel.Token)).Value!);
    }

    // ---- 6: stopping ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AQueuedTurn_EndsAtOnceWhenStopped_AClaimedOneIsToldOnTheRunnersNextPost()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Equal(409, Code(await h.People().Stop(id, default)));

        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        Assert.Equal(204, Code(await h.People().Stop(id, default)));
        var read = (await h.People().Get(id, default)).Value!;
        Assert.Equal("idle", read.State);
        Assert.Equal(["user", "stopped"], read.Events!.Select(e => e.Kind).ToArray());
        Assert.Equal(204, Code(await h.Runner(key).Next(Machine, 0, default)));

        // A claimed turn keeps running until the runner hears.
        await h.People().Send(id, new ConversationMessageRequest("two"), default);
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.Equal(204, Code(await h.People().Stop(id, default)));
        var mid = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("running", true), (mid.State, mid.StopRequested));

        Assert.True((await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, []), default)).Value!.Stop);
        Assert.Equal(200, Code(await h.Runner(key).End(turn.TurnId, new ConversationEndRequest("stopped", 3, 0.1m), default)));
        Assert.Equal("idle", (await h.People().Get(id, default)).Value!.State);

        // And what is ended is told to stop, and takes nothing.
        var late = await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, [new("text", "late")]), default);
        Assert.True(late.Value!.Stop);
        Assert.DoesNotContain("late", (await h.People().Get(id, default)).Value!.Events!.Select(e => e.Body));
    }

    // ---- 7: whose it is ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AConversationThatIsNotTheCallers_ReadsAsMissing_AnAdminHasNoMoreAccess()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("private"), default);
        var missing = Guid.NewGuid();

        foreach (var stranger in new[] { h.Bob, h.Admin })
        {
            h.As(stranger);
            foreach (var target in new[] { id, missing })
            {
                Assert.Equal(404, Code(await h.People().Get(target, default)));
                Assert.Equal(404, Code(await h.People().Events(target, 0, 0, default)));
                Assert.Equal(404, Code(await h.People().Send(target, new ConversationMessageRequest("hi"), default)));
                Assert.Equal(404, Code(await h.People().Stop(target, default)));
            }

            Assert.Empty((await h.People().List(default)).Value!);
        }

        h.As(h.Ann);
        Assert.Single((await h.People().List(default)).Value!);

        // A caller who is nobody at all, wall on, sees nothing either.
        h.As(null);
        Assert.Equal(404, Code(await h.People().Get(id, default)));
        Assert.Empty((await h.People().List(default)).Value!);
        Assert.NotNull(key);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AKey_SeesOnlyTheTurnsOnItsOwnRunner()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        var other = await h.RunnerAsync("other", h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;

        // Another runner's key finds nothing to take, and cannot touch the turn.
        Assert.Equal(204, Code(await h.Runner(other).Next(Machine, 0, default)));
        Assert.Equal(404, Code(await h.Runner(other).Pieces(turn.TurnId, new ConversationPiecesRequest(null, []), default)));
        Assert.Equal(404, Code(await h.Runner(other).End(turn.TurnId, new ConversationEndRequest("done"), default)));
        Assert.Equal(404, Code(await h.Runner(key).Pieces(Guid.NewGuid(), new ConversationPiecesRequest(null, []), default)));
    }

    // ---- 8: handing a turn out ----

    [SkippableFact(Timeout = 120_000)]
    public async Task TwoPollsRacingForOneTurn_HandItOutOnce()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(i => Task.Run(async () => await h.Runner(key).Next($"machine-{i % 2}", 0, default))));

        Assert.Equal(1, results.Count(r => r.Value is not null));
        Assert.Equal(7, results.Count(r => Code(r) == 204));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATurn_IsPinnedToTheFirstMachineThatTakesIt()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        Assert.NotNull((await h.Runner(key).Next("first", 0, default)).Value);
        await using (var db = h.Connect()) Assert.Equal("first", (await db.Conversations.SingleAsync()).Machine);

        var turn = await TurnAsync(h);
        await h.Runner(key).End(turn, new ConversationEndRequest("done"), default);

        await h.People().Send(id, new ConversationMessageRequest("two"), default);
        Assert.Equal(204, Code(await h.Runner(key).Next("second", 0, default)));
        Assert.Equal("two", (await h.Runner(key).Next("first", 0, default)).Value!.Prompt);

        // Another conversation on the same key is free for the other machine.
        h.As(h.Ann);
        var fresh = Started(await h.People().Start(new ConversationStartRequest("mine"), default));
        await h.People().Send(fresh, new ConversationMessageRequest("elsewhere"), default);
        Assert.Equal("elsewhere", (await h.Runner(key).Next("second", 0, default)).Value!.Prompt);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AWaitingPoll_ReturnsAsSoonAsATurnIsQueued_AndNoContentWhenTheWaitEnds()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        var empty = Stopwatch.StartNew();
        Assert.Equal(204, Code(await h.Runner(key).Next(Machine, 1, default)));
        Assert.True(empty.Elapsed >= TimeSpan.FromSeconds(0.9), $"the poll gave up after {empty.Elapsed}");

        var poll = Task.Run(async () => (await h.Runner(key).Next(Machine, 20, default)).Value);
        await Task.Delay(700);
        await h.People().Send(id, new ConversationMessageRequest("wake"), default);
        var turn = await poll;

        Assert.Equal("wake", turn!.Prompt);
        Assert.Equal(400, Code(await h.Runner(key).Next(" ", 0, default)));
    }

    // ---- 9: counting ----

    [SkippableFact(Timeout = 120_000)]
    public async Task EndingATurnTwice_CountsItsTokensAndCostOnce()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;

        var end = new ConversationEndRequest("failed", 100, 0.25m, "agent-9", "it broke");
        Assert.Equal(200, Code(await h.Runner(key).End(turn.TurnId, end, default)));
        Assert.Equal(200, Code(await h.Runner(key).End(turn.TurnId, end with { Tokens = 900, Cost = 9m }, default)));

        var all = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => Task.Run(async () => Code(await h.Runner(key).End(turn.TurnId, end, default)))));
        Assert.All(all, c => Assert.Equal(200, c));

        await using var db = h.Connect();
        var conversation = await db.Conversations.SingleAsync();
        Assert.Equal((100L, 0.25m, "agent-9"), (conversation.Tokens, conversation.Cost, conversation.AgentSessionId));
        var row = await db.ConversationTurns.SingleAsync();
        Assert.Equal(("ended", "failed", 100L), (row.State, row.Outcome, row.Tokens));
        Assert.Single(await db.ConversationEvents.Where(e => e.Kind == "error").ToListAsync());

        // Totals add over turns.
        await h.People().Send(id, new ConversationMessageRequest("two"), default);
        var next = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        await h.Runner(key).End(next.TurnId, new ConversationEndRequest("done", 50, 0.5m), default);
        var read = (await h.People().Get(id, default)).Value!;
        Assert.Equal((150L, 0.75m), (read.Tokens, read.Cost));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ARunnerPost_ThatIsMalformed_IsRefusedWithoutChangingAnything()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;

        Assert.Equal(400, Code(await h.Runner(key).End(turn.TurnId, new ConversationEndRequest("sideways"), default)));
        Assert.Equal(400, Code(await h.Runner(key).End(turn.TurnId, new ConversationEndRequest("done", -1), default)));
        Assert.Equal(400, Code(await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, [new("user", "x")]), default)));
        Assert.Equal(400, Code(await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, null), default)));
        Assert.Equal(400, Code(await h.People().Send(id, new ConversationMessageRequest("  "), default)));

        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);
    }

    // ---- 10: who may call ----

    [Fact]
    public void ThePersonRoutes_RequireAPersonAndAcceptNoKey_TheRunnerRoutesAcceptOne()
    {
        foreach (var (type, acceptsKey) in new[] { (typeof(ConversationsController), false), (typeof(ConversationTurnsController), true) })
        {
            var actions = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0)
                .ToList();
            Assert.NotEmpty(actions);

            foreach (var action in actions)
            {
                var role = (RequireRoleAttribute?)action.GetCustomAttributes(typeof(RequireRoleAttribute), true).FirstOrDefault()
                    ?? (RequireRoleAttribute?)type.GetCustomAttributes(typeof(RequireRoleAttribute), true).FirstOrDefault();

                Assert.True(role is not null, $"{type.Name}.{action.Name} asks for no role at all");
                Assert.True(role!.Minimum == PersonRole.User, $"{type.Name}.{action.Name} asks for {role.Minimum}");
                Assert.True(role.AcceptKey == acceptsKey, $"{type.Name}.{action.Name} AcceptKey is {role.AcceptKey}");
            }
        }
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APerson_IsRefusedOnTheRunnerRoutes()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);

        // The same controller, answering as a person with no key.
        var person = new ConversationTurnsController(h.Connect(), h.Caller, h.Time);
        h.As(h.Admin);
        Assert.Equal(403, Code(await person.Next(Machine, 0, default)));
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.Equal(403, Code(await person.Pieces(turn.TurnId, new ConversationPiecesRequest(null, []), default)));
        Assert.Equal(403, Code(await person.End(turn.TurnId, new ConversationEndRequest("done"), default)));

        // And it did nothing.
        h.As(h.Ann);
        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);
    }

    // ---- the runner says it can ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AHeartbeat_CarriesWhetherTheSessionOffersConversations_AndWhyNot()
    {
        await using var h = await NewAsync(wall: false);
        var key = await h.RunnerAsync("beater", null, session: false);
        h.Caller.ApiKey = key;
        var runners = h.RunnersController();

        // A new session, offering.
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Conversations: true), default);
        await using (var db = h.Connect())
        {
            var s = await db.RunnerSessions.SingleAsync();
            Assert.Equal((true, null), (s.Conversations, s.ConversationsWhy));
        }

        // Absent leaves the answer alone; sent as false it keeps its reason, cut to one line that fits.
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a"), default);
        await using (var db = h.Connect()) Assert.True((await db.RunnerSessions.SingleAsync()).Conversations);

        var long_ = "no agent installed\nsecond line " + new string('x', 400);
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Conversations: false, ConversationsWhy: long_), default);
        await using (var db = h.Connect())
        {
            var s = await db.RunnerSessions.SingleAsync();
            Assert.Equal((false, "no agent installed"), (s.Conversations, s.ConversationsWhy));
        }

        // A reason beside a true answer is not kept.
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Conversations: true, ConversationsWhy: "stale"), default);
        await using (var db = h.Connect())
        {
            var s = await db.RunnerSessions.SingleAsync();
            Assert.Equal((true, null), (s.Conversations, s.ConversationsWhy));
        }
    }

    // ---- the harness ----

    private static async Task<Guid> TurnAsync(Harness h)
    {
        await using var db = h.Connect();
        return (await db.ConversationTurns.SingleAsync(t => t.State != "ended")).Id;
    }

    private static int Code(IActionResult? result) => result switch
    {
        IStatusCodeActionResult { StatusCode: { } code } => code,
        null => 0,
        _ => 200,
    };

    private static int Code<T>(ActionResult<T> result) => result.Result is null ? 200 : Code(result.Result);

    private static string Text(IActionResult result) => (result as ObjectResult)?.Value?.ToString() ?? "";

    private static string Text<T>(ActionResult<T> result) => Text(result.Result!);

    private static Guid Started(ActionResult<ConversationStartedDto> result) =>
        ((ConversationStartedDto)((ObjectResult)result.Result!).Value!).Id;

    private static async Task<Harness> NewAsync(bool wall)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the rules here are the database's. " +
            "Run `make test-api-db`, or point the variable at a scratch database that may be dropped.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var time = new FakeTimeProvider(Now);
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var auth = Options.Create(new AuthOptions { Enabled = wall });
        var keys = new AuthService(coreDb, auth, time, NullLogger<AuthService>.Instance);
        var rule = new Runners(Options.Create(new HatchOptions()), auth, new StubHatchRevision());

        var h = new Harness(connectionString, time, auth, keys, rule);
        h.Caller.Person = wall ? h.Ann : null;
        return h;
    }

    private sealed class Harness(
        string connectionString, FakeTimeProvider time, IOptions<AuthOptions> auth, AuthService keys, Runners rule) : IAsyncDisposable
    {
        private readonly List<HatchContext> open = [];

        public FakeTimeProvider Time { get; } = time;

        public StubCallerIdentity Caller { get; } = new();

        public EfPerson Ann { get; } = Person("Ann", PersonRole.User);

        public EfPerson Bob { get; } = Person("Bob", PersonRole.User);

        public EfPerson Admin { get; } = Person("Root", PersonRole.Admin);

        private static EfPerson Person(string name, PersonRole role) =>
            new() { Id = Guid.NewGuid(), Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

        public void As(EfPerson? person) => Caller.Person = person;

        public HatchContext Connect()
        {
            var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
            open.Add(db);
            return db;
        }

        /// <summary>A controller on a connection of its own, as the caller is now.</summary>
        public ConversationsController People() =>
            new(Connect(), Caller, auth, keys, new RunnerSessions(rule), Time);

        /// <summary>A controller as the runner's key, on a connection of its own.</summary>
        public ConversationTurnsController Runner(EfApiKey key) =>
            new(Connect(), new StubCallerIdentity { ApiKey = key }, Time);

        public RunnersController RunnersController()
        {
            var db = Connect();
            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            return new RunnersController(
                db, rule, claims, Caller, actors, Time, auth, new StubSiteSettings(), keys,
                new RunnerSessions(rule), new Dispatch(db, actors, claims, Time), new StubHatchRevision(), new StubRunnerBuilds(),
                new RunnerStateLog(rule), global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, Time), NullLogger<RunnersController>.Instance);
        }

        /// <summary>A runner: a key (owned by <paramref name="owner"/>) and, unless said otherwise, a live session that offers conversations.</summary>
        public async Task<EfApiKey> RunnerAsync(string name, EfPerson? owner, bool session = true)
        {
            var key = (await keys.CreateApiKeyAsync(name, owner?.Id, default))!.Key;
            if (session) await SessionAsync(key.Id, conversations: true);
            return key;
        }

        public async Task SessionAsync(Guid keyId, bool? conversations, string? why = null, DateTimeOffset? seen = null)
        {
            await using var db = Connect();
            db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = keyId,
                Kind = "loop",
                State = "running",
                StartedAt = Now,
                LastSeenAt = seen ?? Now,
                Conversations = conversations,
                ConversationsWhy = why,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>A runner called <c>mine</c> owned by <paramref name="owner"/>, and a conversation of theirs on it; the caller becomes them.</summary>
        public async Task<(EfApiKey Key, Guid Id)> StartedAsync(EfPerson owner)
        {
            var key = await RunnerAsync("mine", owner);
            As(owner);
            var started = await People().Start(new ConversationStartRequest("mine"), default);
            Assert.Equal(201, Code(started));
            return (key, Started(started));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }
    }
}
