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
using Microsoft.EntityFrameworkCore.Query;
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

    [SkippableFact(Timeout = 120_000)]
    public async Task AFirstMessage_CarriesTheSubjectToTheRunner_AndOnlyTheTypedWordsToThePerson()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("why is this stuck?", "ha-12"), default)));

        var read = (await h.People().Get(id, default)).Value!;
        var line = Assert.Single(read.Events!);
        Assert.Equal(("user", "why is this stuck?"), (line.Kind, line.Body));
        Assert.Equal("why is this stuck?", read.Title);

        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.StartsWith("why is this stuck?", turn.Prompt);
        Assert.Contains("HA-12", turn.Prompt);
        Assert.NotEqual("why is this stuck?", turn.Prompt);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ALaterMessage_AndAFirstOneWithNoSubject_CarryNothingExtra()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("first"), default)));
        var first = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.Equal("first", first.Prompt);
        Assert.Equal(200, Code(await h.Runner(key).End(first.TurnId, new ConversationEndRequest("done", 10, 0.5m), default)));

        Assert.Equal(204, Code(await h.People().Send(id, new ConversationMessageRequest("second", "HA-12"), default)));
        var second = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        Assert.Equal("second", second.Prompt);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ASubjectThatIsNoKey_IsRefused_AndWritesNoTurn()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Equal(400, Code(await h.People().Send(id, new ConversationMessageRequest("hello", "not a key"), default)));
        Assert.Empty((await h.People().Get(id, default)).Value!.Events!);
        Assert.Null((await h.Runner(key).Next(Machine, 0, default)).Value);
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
    public async Task ATurnWhoseRunnerWentAway_IsEndedAsCutOff_SoTheNextSendGoesThrough()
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
        Assert.Equal(["user", "cut", "user"], events.Select(e => e.Kind).ToArray());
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
        var person = h.Turns(h.Connect(), h.Caller);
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

    [SkippableFact(Timeout = 120_000)]
    public async Task AHeartbeat_CarriesWhetherTheSessionTakesPasses_AndWhyNot()
    {
        await using var h = await NewAsync(wall: false);
        var key = await h.RunnerAsync("passer", null, session: false);
        h.Caller.ApiKey = key;
        var runners = h.RunnersController();

        async Task<(bool?, string?)> StoredAsync()
        {
            await using var db = h.Connect();
            var s = await db.RunnerSessions.SingleAsync();
            return (s.Passes, s.PassesWhy);
        }

        // A loop that says neither is stored as never having said.
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a"), default);
        Assert.Equal((null, null), await StoredAsync());

        // False keeps its reason, cut to one line that fits.
        var long_ = new string('x', 400) + "\nsecond line";
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Passes: false, PassesWhy: long_), default);
        Assert.Equal((false, new string('x', 200)), await StoredAsync());

        // Absent leaves the answer alone.
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a"), default);
        Assert.Equal((false, new string('x', 200)), await StoredAsync());

        // A reason beside a true answer is not kept.
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Passes: true, PassesWhy: "stale"), default);
        Assert.Equal((true, null), await StoredAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ANewSession_IsStoredWithWhatItsFirstBeatSaidAboutPasses()
    {
        await using var h = await NewAsync(wall: false);
        h.Caller.ApiKey = await h.RunnerAsync("passer", null, session: false);

        await h.RunnersController().SessionHeartbeat(
            new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Passes: false, PassesWhy: "no sandbox here"), default);

        await using var db = h.Connect();
        var s = await db.RunnerSessions.SingleAsync();
        Assert.Equal((false, "no sandbox here"), (s.Passes, s.PassesWhy));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AHeartbeat_TellsThePartsRunner_AndNobodyElse_ThatItIsThePartsRunner()
    {
        await using var h = await NewAsync(wall: false);
        var named = await h.RunnerAsync("named", null, session: false);
        var other = await h.RunnerAsync("other", null, session: false);
        var runners = h.RunnersController();

        async Task<bool?> PartAsync(EfApiKey key)
        {
            h.Caller.ApiKey = key;
            var answer = await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: key.Name), default);
            return answer.Value!.Part;
        }

        // No row at all.
        Assert.Null(await PartAsync(named));

        await using var db = h.Connect();
        var part = new EfHatchPart { Name = EfHatchPart.Board, ApiKeyId = named.Id };
        db.Parts.Add(part);
        await db.SaveChangesAsync();

        Assert.True(await PartAsync(named));
        Assert.Null(await PartAsync(other));

        // The part is off.
        part.ApiKeyId = null;
        await db.SaveChangesAsync();
        Assert.Null(await PartAsync(named));
    }

    // ---- titles, seen, runner state (HA-3682) ----

    [SkippableFact(Timeout = 120_000)]
    public async Task TheFirstMessage_NamesTheConversation_AndNoLaterOneChangesIt()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        Assert.Equal("", (await h.People().Get(id, default)).Value!.Title);

        await h.People().Send(id, new ConversationMessageRequest("  \n   Why is   the build\tred?  \nsecond line"), default);
        Assert.Equal("Why is the build red?", (await h.People().Get(id, default)).Value!.Title);

        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        await h.Runner(key).End(turn.TurnId, new ConversationEndRequest("done"), default);
        await h.People().Send(id, new ConversationMessageRequest("something else entirely"), default);
        Assert.Equal("Why is the build red?", (await h.People().List(default)).Value!.Single().Title);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ALongFirstMessage_IsCutOnAWord_WithAnEllipsis()
    {
        await using var h = await NewAsync(wall: true);
        var (_, id) = await h.StartedAsync(h.Ann);

        await h.People().Send(id, new ConversationMessageRequest(string.Join(' ', Enumerable.Repeat("elephant", 20))), default);

        var title = (await h.People().Get(id, default)).Value!.Title;
        Assert.Equal(string.Join(' ', Enumerable.Repeat("elephant", 6)) + "…", title);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ARename_IsTrimmed_AndBlankOrTooLongIsRefused()
    {
        await using var h = await NewAsync(wall: true);
        var (_, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("first"), default);

        Assert.Equal(204, Code(await h.People().Rename(id, new ConversationRenameRequest("  A better name  "), default)));
        Assert.Equal("A better name", (await h.People().Get(id, default)).Value!.Title);

        Assert.Equal(400, Code(await h.People().Rename(id, new ConversationRenameRequest("   "), default)));
        Assert.Equal(400, Code(await h.People().Rename(id, new ConversationRenameRequest(null), default)));
        Assert.Equal(400, Code(await h.People().Rename(id, null, default)));
        Assert.Equal(400, Code(await h.People().Rename(id, new ConversationRenameRequest(new string('x', 121)), default)));
        Assert.Equal(204, Code(await h.People().Rename(id, new ConversationRenameRequest(new string('x', 120)), default)));
        Assert.Equal(120, (await h.People().Get(id, default)).Value!.Title.Length);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ADelete_TakesTheTranscriptAndTurns_AndLeavesTheTicketsAlone()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.AnswerAsync(key, id, "done");
        await h.HoldAsync("mine", "elsewhere");

        Assert.Equal(204, Code(await h.People().Delete(id, default)));

        await using var db = h.Connect();
        Assert.Empty(await db.Conversations.ToListAsync());
        Assert.Empty(await db.ConversationTurns.ToListAsync());
        Assert.Empty(await db.ConversationEvents.ToListAsync());
        Assert.Single(await db.Issues.ToListAsync());
        Assert.Equal(404, Code(await h.People().Get(id, default)));
        Assert.Equal(404, Code(await h.People().Delete(id, default)));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ADelete_WhileATurnIsOpen_IsRefused409_AndKeepsEverything()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);

        Assert.Equal(409, Code(await h.People().Delete(id, default)));
        await h.Runner(key).Next(Machine, 0, default);
        Assert.Equal(409, Code(await h.People().Delete(id, default)));

        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AStrangersConversation_CannotBeRenamedDeletedOrMarkedSeen_AndReadsAsMissing()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.AnswerAsync(key, id, "done");

        foreach (var stranger in new[] { h.Bob, h.Admin })
        {
            h.As(stranger);
            Assert.Equal(404, Code(await h.People().Rename(id, new ConversationRenameRequest("mine now"), default)));
            Assert.Equal(404, Code(await h.People().Delete(id, default)));
            Assert.Equal(404, Code(await h.People().Seen(id, default)));
            Assert.Equal(0, (await h.People().Unseen(default)).Value!.Count);
        }

        h.As(h.Ann);
        var read = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("go", true), (read.Title, read.Unseen));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AFinishedTurn_IsUnseenUntilSeen_AFailedOneToo_AStoppedOneNever()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        // Nothing has finished yet.
        Assert.False((await h.People().Get(id, default)).Value!.Unseen);
        Assert.Equal(0, (await h.People().Unseen(default)).Value!.Count);

        await h.AnswerAsync(key, id, "done");
        Assert.True((await h.People().Get(id, default)).Value!.Unseen);
        Assert.True((await h.People().List(default)).Value!.Single().Unseen);
        Assert.Equal(1, (await h.People().Unseen(default)).Value!.Count);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(204, Code(await h.People().Seen(id, default)));
        Assert.False((await h.People().Get(id, default)).Value!.Unseen);
        Assert.False((await h.People().List(default)).Value!.Single().Unseen);
        Assert.Equal(0, (await h.People().Unseen(default)).Value!.Count);

        // A failure is news again; seeing it clears it again.
        await h.AnswerAsync(key, id, "failed");
        Assert.True((await h.People().Get(id, default)).Value!.Unseen);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.People().Seen(id, default);
        Assert.Equal(0, (await h.People().Unseen(default)).Value!.Count);

        // A stop is the person's own doing: nothing to look at.
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.People().Send(id, new ConversationMessageRequest("never mind"), default);
        h.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(204, Code(await h.People().Stop(id, default)));
        Assert.False((await h.People().Get(id, default)).Value!.Unseen);
        Assert.Equal(0, (await h.People().Unseen(default)).Value!.Count);

        // Someone else's finished conversation is not counted for the caller.
        h.As(h.Bob);
        Assert.Equal(0, (await h.People().Unseen(default)).Value!.Count);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task UnseenNamesAHeldRunner_EmptiesOnceGivenBack_AndIsEmptyForAStranger()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        Assert.Empty((await h.People().Unseen(default)).Value!.Holding!);

        await using (var db = h.Connect())
        {
            db.RunnerTakeovers.Add(new EfHatchRunnerTakeover
            {
                Id = Guid.NewGuid(),
                ApiKeyId = key.Id,
                ConversationId = id,
                Host = Machine,
                When = EfHatchRunnerTakeover.Now,
                AskedAt = h.Time.GetUtcNow(),
                HeldAt = h.Time.GetUtcNow(),
                EndedAt = null,
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(["mine"], (await h.People().Unseen(default)).Value!.Holding);

        h.As(h.Bob);
        Assert.Empty((await h.People().Unseen(default)).Value!.Holding!);
        h.As(h.Ann);

        await using (var db = h.Connect())
        {
            var takeover = await db.RunnerTakeovers.SingleAsync(t => t.ApiKeyId == key.Id);
            takeover.EndedAt = h.Time.GetUtcNow();
            await db.SaveChangesAsync();
        }

        Assert.Empty((await h.People().Unseen(default)).Value!.Holding!);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task UnseenNamesAHeldRunner_OnlyToTheConversationHoldingIt()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        await using (var db = h.Connect())
        {
            // Bob's conversation on the same key, as one is left behind when an admin reassigns a runner.
            db.Conversations.Add(new EfHatchConversation
            {
                Id = Guid.NewGuid(),
                PersonId = h.Bob.Id,
                ApiKeyId = key.Id,
                CreatedAt = h.Time.GetUtcNow(),
                UpdatedAt = h.Time.GetUtcNow(),
            });
            db.RunnerTakeovers.Add(new EfHatchRunnerTakeover
            {
                Id = Guid.NewGuid(),
                ApiKeyId = key.Id,
                ConversationId = id,
                Host = Machine,
                When = EfHatchRunnerTakeover.Now,
                AskedAt = h.Time.GetUtcNow(),
                HeldAt = h.Time.GetUtcNow(),
                EndedAt = null,
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(["mine"], (await h.People().Unseen(default)).Value!.Holding);

        h.As(h.Bob);
        Assert.Empty((await h.People().Unseen(default)).Value!.Holding!);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TheRunnersRoute_ListsIdleThenWorkingThenOff_AndOnlyTheCallersOwn()
    {
        await using var h = await NewAsync(wall: true);

        var working = await h.RunnerAsync("a-working", h.Ann, session: false);
        await h.SessionAsync(working.Id, conversations: true, where: "box-1:/w", agent: "claude");
        var held = await h.HoldAsync("a-working", "box-1:/w");

        var mixed = await h.RunnerAsync("mixed", h.Ann, session: false);
        await h.SessionAsync(mixed.Id, conversations: true, where: "box-2:/a", agent: "claude");
        await h.SessionAsync(mixed.Id, conversations: true, where: "box-2:/b", agent: "claude");
        await h.HoldAsync("mixed", "box-2:/a");

        var idle = await h.RunnerAsync("z-idle", h.Ann, session: false);
        await h.SessionAsync(idle.Id, conversations: true, where: "box-3:/i", agent: "claude");

        var off = await h.RunnerAsync("m-off", h.Ann, session: false);
        await h.SessionAsync(off.Id, conversations: false, why: "the agent is not installed", where: "box-4:/o");
        await h.RunnerAsync("n-none", h.Ann, session: false);

        await h.RunnerAsync("bobs", h.Bob);
        await h.RunnerAsync("nobodys", null);

        h.As(h.Ann);
        var list = (await h.People().Runners(default)).Value!;
        Assert.Equal(["mixed", "z-idle", "a-working", "m-off", "n-none"], list.Select(r => r.Name).ToArray());
        Assert.Equal(["idle", "idle", "working", "off", "off"], list.Select(r => r.State).ToArray());

        var w = list.Single(r => r.Name == "a-working");
        Assert.Equal(("box-1:/w", "claude", held, null), (w.Where, w.Agent, w.ClaimKey, w.Why));
        var m = list.Single(r => r.Name == "mixed");
        Assert.Equal(("box-2:/b", null), (m.Where, m.ClaimKey));
        var o = list.Single(r => r.Name == "m-off");
        Assert.Equal("the agent is not installed", o.Why);
        Assert.Null(list.Single(r => r.Name == "n-none").Why);

        // A conversation carries its runner's state, and the machine only once a turn has been taken.
        var started = await h.People().Start(new ConversationStartRequest("a-working"), default);
        var read = (await h.People().Get(Started(started), default)).Value!;
        Assert.Equal(("working", held, "claude", null), (read.RunnerState, read.RunnerClaimKey, read.Agent, read.Machine));
        Assert.Equal("working", (await h.People().List(default)).Value!.Single().RunnerState);

        h.As(h.Bob);
        Assert.Equal(["bobs"], (await h.People().Runners(default)).Value!.Select(r => r.Name).ToArray());

        // Another person's runner is not even listed to an admin; an ownerless one is nobody's.
        h.As(h.Admin);
        Assert.Empty((await h.People().Runners(default)).Value!);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TheRunnersRoute_WithTheWallOff_ListsEveryRunner_AndARevokedKeyIsLeftOut()
    {
        await using var h = await NewAsync(wall: false);
        await h.RunnerAsync("one", null);
        await h.RunnerAsync("two", null);
        var gone = await h.RunnerAsync("gone", null);
        Assert.True(await h.RevokeAsync(gone.Id));

        var list = (await h.People().Runners(default)).Value!;
        Assert.Equal(["one", "two"], list.Select(r => r.Name).ToArray());
        Assert.All(list, r => Assert.Equal("idle", r.State));
    }

    // ---- why a runner cannot answer (HA-3703) ----

    [SkippableFact(Timeout = 120_000)]
    public async Task EachConversationRoute_SaysWhatKeepsTheRunnerFromAnswering()
    {
        await using var h = await NewAsync(wall: true);
        var (_, id) = await h.StartedAsync(h.Ann);

        var healthy = (await h.People().Get(id, default)).Value!.RunnerFacts!;
        Assert.Equal(
            new ConversationRunnerDto("mine", "idle", Machine, null, null, null, LastSeenAt: Now, Live: true),
            healthy);

        // Paused: a person's pause, on the only session offering.
        await h.SessionsAsync(s => s.SetProperty(x => x.State, RunnerStates.Paused));
        Assert.True((await h.People().Get(id, default)).Value!.RunnerFacts!.Paused);
        Assert.True((await h.People().List(default)).Value!.Single().RunnerFacts!.Paused);
        Assert.True((await h.People().Runners(default)).Value!.Single().Paused);

        // The board's own pause is not a person's.
        await h.SessionsAsync(s => s
            .SetProperty(x => x.State, RunnerStates.Running)
            .SetProperty(x => x.AgentDownKind, RunnerAgentDownKinds.BoardPaused)
            .SetProperty(x => x.AgentDownUntil, (DateTimeOffset?)Now.AddHours(1)));
        var boardPaused = (await h.People().Get(id, default)).Value!.RunnerFacts!;
        Assert.Equal((false, null), (boardPaused.Paused, boardPaused.AgentDownKind));

        // Signed out, and would not start, each for as long as it says.
        foreach (var kind in new[] { RunnerAgentDownKinds.SignedOut, RunnerAgentDownKinds.NotStarting })
        {
            await h.SessionsAsync(s => s.SetProperty(x => x.AgentDownKind, kind));
            Assert.Equal(kind, (await h.People().Get(id, default)).Value!.RunnerFacts!.AgentDownKind);
        }
        await h.SessionsAsync(s => s.SetProperty(x => x.AgentDownUntil, (DateTimeOffset?)Now.AddMinutes(-1)));
        Assert.Null((await h.People().Get(id, default)).Value!.RunnerFacts!.AgentDownKind);

        // Out of usage until the time it gave, and not once that has passed.
        await h.SessionsAsync(s => s.SetProperty(x => x.ExhaustedUntil, (DateTimeOffset?)Now.AddHours(2)));
        Assert.Equal(Now.AddHours(2), (await h.People().Get(id, default)).Value!.RunnerFacts!.ExhaustedUntil);
        await h.SessionsAsync(s => s.SetProperty(x => x.ExhaustedUntil, (DateTimeOffset?)Now.AddMinutes(-1)));
        Assert.Null((await h.People().Get(id, default)).Value!.RunnerFacts!.ExhaustedUntil);

        // Gone: no session is answering, and the last it was heard from is still said.
        await h.SessionsAsync(s => s.SetProperty(x => x.EndedAt, (DateTimeOffset?)Now));
        var gone = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("off", false, false, Now), (gone.RunnerState, gone.RunnerFacts!.Live, gone.RunnerFacts.Paused, gone.RunnerFacts.LastSeenAt));
        Assert.Null(gone.RunnerFacts.ExhaustedUntil);
        Assert.False(gone.CutOff);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AFact_IsSaidOnlyWhereEveryOfferingSessionSaysIt_AndTheMachinesOwnReasonWins()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);

        await h.SessionsAsync(s => s
            .SetProperty(x => x.State, RunnerStates.Paused)
            .SetProperty(x => x.ExhaustedUntil, (DateTimeOffset?)Now.AddHours(1))
            .SetProperty(x => x.AgentDownKind, RunnerAgentDownKinds.SignedOut)
            .SetProperty(x => x.AgentDownUntil, (DateTimeOffset?)Now.AddHours(1)));

        // A second checkout that is well: the conversation, pinned to none yet, can run there.
        await h.SessionAsync(key.Id, conversations: true, where: "other");
        var either = (await h.People().Get(id, default)).Value!.RunnerFacts!;
        Assert.Equal((false, null, null), (either.Paused, either.ExhaustedUntil, either.AgentDownKind));

        // A session that offers no conversations has no say, and its reason is not the runner's.
        await h.SessionAsync(key.Id, conversations: false, why: "no agent", where: "third");
        Assert.Equal("idle", (await h.People().Get(id, default)).Value!.RunnerState);

        await h.SessionsAsync(s => s
            .SetProperty(x => x.Conversations, false)
            .SetProperty(x => x.ConversationsWhy, "started with --no-conversations"));
        await h.SwitchAsync(key, off: true);
        var off = (await h.People().Get(id, default)).Value!.RunnerFacts!;
        Assert.Equal(("off", "started with --no-conversations", true), (off.State, off.Why, off.Live));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APinnedConversation_JudgesOnlyTheSessionsAtItsMachine()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        var fresh = Started(await h.People().Start(new ConversationStartRequest("mine"), default));
        await h.AnswerAsync(key, id, "done");

        await h.SessionsAsync(s => s
            .SetProperty(x => x.LastSeenAt, Now.AddHours(-2))
            .SetProperty(x => x.EndedAt, (DateTimeOffset?)Now.AddHours(-2)));
        await h.SessionAsync(key.Id, conversations: true, where: "other", seen: h.Time.GetUtcNow());

        var pinned = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("off", false, Now.AddHours(-2)), (pinned.RunnerState, pinned.RunnerFacts!.Live, pinned.RunnerFacts.LastSeenAt));

        var free = (await h.People().Get(fresh, default)).Value!;
        Assert.Equal(("idle", true, h.Time.GetUtcNow()), (free.RunnerState, free.RunnerFacts!.Live, free.RunnerFacts.LastSeenAt));

        var list = (await h.People().List(default)).Value!;
        Assert.Equal("off", list.Single(c => c.Id == id).RunnerState);
        Assert.Equal("idle", list.Single(c => c.Id == fresh).RunnerState);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ARevokedKey_IsSaid_AndRefusesANewMessage_AndItsOpenTurnCanBeStoppedOrDeleted()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        h.As(h.Ann);
        var other = Started(await h.People().Start(new ConversationStartRequest("mine"), default));
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        await h.People().Send(other, new ConversationMessageRequest("one"), default);
        await h.Runner(key).Next(Machine, 0, default);
        await h.Runner(key).Next(Machine, 0, default);
        Assert.True(await h.RevokeAsync(key.Id));

        var read = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("off", true, false), (read.RunnerState, read.RunnerFacts!.Revoked, read.RunnerFacts.Live));

        var refused = await h.People().Send(id, new ConversationMessageRequest("two"), default);
        Assert.Equal((409, "mine's key is revoked"), (Code(refused), Text(refused)));
        Assert.Equal(["user"], (await h.People().Get(id, default)).Value!.Events!.Select(e => e.Kind).ToArray());

        Assert.Equal(204, Code(await h.People().Stop(id, default)));
        var stopped = (await h.People().Get(id, default)).Value!;
        Assert.Equal("idle", stopped.State);
        Assert.Equal(["user", "stopped"], stopped.Events!.Select(e => e.Kind).ToArray());

        Assert.Equal(204, Code(await h.People().Delete(other, default)));
    }

    // ---- switching conversations off (HA-3703) ----

    [SkippableFact(Timeout = 120_000)]
    public async Task TheSwitch_IsTheRunnersOwnersAlone()
    {
        await using var h = await NewAsync(wall: true);
        var (key, _) = await h.StartedAsync(h.Ann);
        await h.RunnerAsync("nobodys", null);
        var off = new RunnerConversationsRequest(false);

        foreach (var stranger in new[] { h.Bob, h.Admin })
        {
            h.As(stranger);
            var refused = await h.RunnersController().PutConversations("mine", off, default);
            Assert.Equal((403, "only its owner may switch conversations for mine"), (Code(refused), Text(refused)));
        }
        Assert.Equal(403, Code(await h.RunnersController().PutConversations("nobodys", off, default)));

        h.As(h.Ann);
        h.Caller.ApiKey = key;
        Assert.Equal(403, Code(await h.RunnersController().PutConversations("mine", off, default)));
        h.Caller.ApiKey = null;

        await using (var db = h.Connect()) Assert.Empty(await db.RunnerConfigs.ToListAsync());

        Assert.Equal(404, Code(await h.RunnersController().PutConversations("no-such-runner", off, default)));
        Assert.Equal(400, Code(await h.RunnersController().PutConversations("mine", new RunnerConversationsRequest(null), default)));
        Assert.Equal(400, Code(await h.RunnersController().PutConversations("mine", null, default)));

        var switched = (await h.RunnersController().PutConversations("mine", off, default)).Value!;
        Assert.Equal((true, true), (switched.ConversationsOff, switched.CanSwitchConversations));

        // Another person sees that it is off, and that the switch is not theirs.
        h.As(h.Admin);
        var seen = (await h.RunnersController().GetRunner("mine", default)).Value!;
        Assert.Equal((true, false), (seen.ConversationsOff, seen.CanSwitchConversations));

        h.As(h.Ann);
        var back = (await h.RunnersController().PutConversations("mine", new RunnerConversationsRequest(true), default)).Value!;
        Assert.False(back.ConversationsOff);

        Assert.True(await h.RevokeAsync(key.Id));
        Assert.Equal(409, Code(await h.RunnersController().PutConversations("mine", off, default)));
        Assert.False((await h.RunnersController().GetRunner("mine", default)).Value!.CanSwitchConversations);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WithTheWallOff_TheSwitchIsTheCallers()
    {
        await using var h = await NewAsync(wall: false);
        await h.RunnerAsync("lone", null);

        var switched = (await h.RunnersController().PutConversations("lone", new RunnerConversationsRequest(false), default)).Value!;

        Assert.Equal((true, true), (switched.ConversationsOff, switched.CanSwitchConversations));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task SwitchingOff_EndsTheQueuedTurns_LetsATakenOneFinish_AndRefusesNewOnes()
    {
        await using var h = await NewAsync(wall: true);
        var (key, running) = await h.StartedAsync(h.Ann);
        h.As(h.Ann);
        var waiting = Started(await h.People().Start(new ConversationStartRequest("mine"), default));
        await h.People().Send(running, new ConversationMessageRequest("one"), default);
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;
        await h.People().Send(waiting, new ConversationMessageRequest("two"), default);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.RunnersController().PutConversations("mine", new RunnerConversationsRequest(false), default);

        var ended = (await h.People().Get(waiting, default)).Value!;
        Assert.Equal(("idle", "off", h.Time.GetUtcNow()), (ended.State, ended.RunnerState, ended.UpdatedAt));
        Assert.Equal("switched off on the Runners page", ended.RunnerFacts!.Why);
        Assert.Equal(("error", "conversations are switched off for this runner"), (ended.Events![^1].Kind, ended.Events![^1].Body));

        // The one a runner has goes on to its end.
        Assert.Equal("running", (await h.People().Get(running, default)).Value!.State);
        Assert.False((await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, [new("text", "yes")]), default)).Value!.Stop);
        Assert.Equal(200, Code(await h.Runner(key).End(turn.TurnId, new ConversationEndRequest("done"), default)));

        var send = await h.People().Send(running, new ConversationMessageRequest("three"), default);
        Assert.Equal((409, "conversations are switched off for mine"), (Code(send), Text(send)));
        var start = await h.People().Start(new ConversationStartRequest("mine"), default);
        Assert.Equal((409, "conversations are switched off for mine"), (Code(start), Text(start)));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ASwitchedOffRunner_IsHandedNoTurn_AndItsPollStillWaits()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);

        // Off by the row alone, so a turn is still queued for it.
        await h.SwitchAsync(key, off: true);

        var waited = Stopwatch.StartNew();
        Assert.Equal(204, Code(await h.Runner(key).Next(Machine, 1, default)));
        Assert.True(waited.Elapsed >= TimeSpan.FromSeconds(0.9), $"the poll gave up after {waited.Elapsed}");

        await h.SwitchAsync(key, off: false);
        Assert.Equal("one", (await h.Runner(key).Next(Machine, 0, default)).Value!.Prompt);
    }

    // ---- cut off (HA-3703) ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ATakenTurn_IsCutOff_OnceItsMachineIsGoneAndItIsQuietPastTheLimit()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);

        // It waits in the queue for longer than the limit before anyone takes it.
        h.Time.Advance(TimeSpan.FromHours(1));
        Assert.False((await h.People().Get(id, default)).Value!.CutOff);
        await h.Runner(key).Next(Machine, 0, default);

        // Just taken: its old message is not its last sign of life.
        Assert.False((await h.People().Get(id, default)).Value!.CutOff);
        Assert.Equal(409, Code(await h.People().Delete(id, default)));

        // Another machine being live does not speak for this one.
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.SessionAsync(key.Id, conversations: true, where: "other", seen: h.Time.GetUtcNow());
        Assert.True((await h.People().Get(id, default)).Value!.CutOff);
        Assert.True((await h.People().List(default)).Value!.Single().CutOff);

        // A session at its machine means it is only quiet.
        await h.SessionAsync(key.Id, conversations: true, where: Machine, seen: h.Time.GetUtcNow());
        Assert.False((await h.People().Get(id, default)).Value!.CutOff);
        Assert.Equal(409, Code(await h.People().Delete(id, default)));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ACutOffTurn_EndsAtOnceWhenStopped_OrGoesWithADeleteOrASend()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        h.As(h.Ann);
        var deleted = Started(await h.People().Start(new ConversationStartRequest("mine"), default));
        var sent = Started(await h.People().Start(new ConversationStartRequest("mine"), default));
        foreach (var each in new[] { id, deleted, sent })
        {
            await h.People().Send(each, new ConversationMessageRequest("one"), default);
            await h.Runner(key).Next(Machine, 0, default);
        }

        // Its machine goes quiet while another of the key's stays up.
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.SessionAsync(key.Id, conversations: true, where: "other", seen: h.Time.GetUtcNow());

        Assert.Equal(204, Code(await h.People().Stop(id, default)));
        var stopped = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("idle", false), (stopped.State, stopped.CutOff));
        Assert.Equal(["user", "stopped"], stopped.Events!.Select(e => e.Kind).ToArray());

        Assert.Equal(204, Code(await h.People().Delete(deleted, default)));

        Assert.Equal(204, Code(await h.People().Send(sent, new ConversationMessageRequest("two"), default)));
        var after = (await h.People().Get(sent, default)).Value!;
        Assert.Equal(["user", "cut", "user"], after.Events!.Select(e => e.Kind).ToArray());
        Assert.Equal("the runner stopped answering", after.Events![1].Body);
        Assert.Equal("queued", after.State);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AQueuedTurnWithNoRunnerLeft_KeepsTheErrorLine()
    {
        await using var h = await NewAsync(wall: true);
        var (_, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        await h.SessionsAsync(s => s.SetProperty(x => x.EndedAt, (DateTimeOffset?)Now));

        await h.People().Send(id, new ConversationMessageRequest("two"), default);

        Assert.Equal(["user", "error", "user"], (await h.People().Get(id, default)).Value!.Events!.Select(e => e.Kind).ToArray());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AListenerAskingForWork_CutsTheTurnItDropped_AndNoOther()
    {
        await using var h = await NewAsync(wall: true);
        var (key, id) = await h.StartedAsync(h.Ann);
        await h.People().Send(id, new ConversationMessageRequest("one"), default);
        h.Time.Advance(TimeSpan.FromHours(1));
        var turn = (await h.Runner(key).Next(Machine, 0, default)).Value!;

        // A second poll racing the claim: the turn is old, its claim is not.
        await h.Runner(key).Next(Machine, 0, default);
        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);

        // A line starts the quiet again.
        h.Time.Advance(TimeSpan.FromSeconds(29));
        await h.Runner(key).Pieces(turn.TurnId, new ConversationPiecesRequest(null, [new("text", "hi")]), default);
        h.Time.Advance(TimeSpan.FromSeconds(29));
        await h.Runner(key).Next(Machine, 0, default);
        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);

        // Another machine asking says nothing about this one.
        h.Time.Advance(TimeSpan.FromSeconds(2));
        await h.Runner(key).Next("other", 0, default);
        Assert.Equal("running", (await h.People().Get(id, default)).Value!.State);

        await h.Runner(key).Next(Machine, 0, default);
        var read = (await h.People().Get(id, default)).Value!;
        Assert.Equal(("idle", h.Time.GetUtcNow(), true), (read.State, read.UpdatedAt, read.Unseen));
        Assert.Equal(["user", "text", "cut"], read.Events!.Select(e => e.Kind).ToArray());
        await using var db = h.Connect();
        Assert.Equal("failed", (await db.ConversationTurns.SingleAsync()).Outcome);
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
        public ConversationsController People()
        {
            var db = Connect();
            return new(db, Caller, auth, keys, new RunnerSessions(rule), Time, rule, TestClaims.With(), Takeovers(db));
        }

        private RunnerTakeovers Takeovers(HatchContext db) => new(db, new RunnerSessions(rule), Time);

        public ConversationTurnsController Turns(HatchContext db, ICallerIdentity caller) =>
            new(db, caller, Time, Takeovers(db));

        /// <summary>A controller as the runner's key, on a connection of its own.</summary>
        public ConversationTurnsController Runner(EfApiKey key) =>
            Turns(Connect(), new StubCallerIdentity { ApiKey = key });

        public RunnersController RunnersController()
        {
            var db = Connect();
            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            return new RunnersController(
                db, rule, claims, Caller, actors, Time, auth, new StubSiteSettings(), keys,
                new RunnerSessions(rule), new Dispatch(db, actors, claims, Time), new StubHatchRevision(), new StubRunnerBuilds(),
                new RunnerStateLog(rule), global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, Time), new RunnerTakeovers(db, new RunnerSessions(rule), Time), NullLogger<RunnersController>.Instance);
        }

        /// <summary>A runner: a key (owned by <paramref name="owner"/>) and, unless said otherwise, a live session that offers conversations.</summary>
        public async Task<EfApiKey> RunnerAsync(string name, EfPerson? owner, bool session = true)
        {
            var key = (await keys.CreateApiKeyAsync(name, owner?.Id, default))!.Key;
            if (session) await SessionAsync(key.Id, conversations: true, where: Machine);
            return key;
        }

        public async Task SessionAsync(
            Guid keyId, bool? conversations, string? why = null, DateTimeOffset? seen = null, string? where = null, string? agent = null)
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
                Where = where,
                Agent = agent,
            });
            await db.SaveChangesAsync();
        }

        public Task<bool> RevokeAsync(Guid keyId) => keys.RevokeApiKeyAsync(keyId, default);

        /// <summary>Writes every session alike, the way a beat would.</summary>
        public async Task SessionsAsync(Action<UpdateSettersBuilder<EfHatchRunnerSession>> set)
        {
            await using var db = Connect();
            await db.RunnerSessions.ExecuteUpdateAsync(set);
        }

        /// <summary>The switch on the row alone, with none of what the route does beside it.</summary>
        public async Task SwitchAsync(EfApiKey key, bool off)
        {
            await using var db = Connect();
            var config = await db.RunnerConfigs.FirstOrDefaultAsync(c => c.ApiKeyId == key.Id);
            if (config is null) db.RunnerConfigs.Add(config = new EfHatchRunnerConfig { ApiKeyId = key.Id, UpdatedAt = Now });
            config.ConversationsOff = off;
            await db.SaveChangesAsync();
        }

        /// <summary>A live claim on a new ticket, held by <paramref name="runner"/> at <paramref name="where"/>; the ticket's key.</summary>
        public async Task<string> HoldAsync(string runner, string where)
        {
            await using var db = Connect();
            var project = await db.Projects.FirstOrDefaultAsync();
            if (project is null)
            {
                project = new EfHatchProject { Key = "HLD", Name = "Held", CreatedAt = Now };
                db.Projects.Add(project);
            }
            var status = await db.Statuses.FirstOrDefaultAsync();
            if (status is null)
            {
                status = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
                db.Statuses.Add(status);
            }
            await db.SaveChangesAsync();

            var number = await db.Issues.CountAsync() + 1;
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = number, Type = "task", Title = "held", StatusId = status.Id, Rank = number,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
                ClaimToken = Guid.NewGuid(), ClaimedBy = runner, ClaimRunner = where, ClaimedAt = Now, ClaimHeartbeatAt = Now,
            });
            await db.SaveChangesAsync();
            return $"{project.Key}-{number}";
        }

        /// <summary>One turn, taken and ended as <paramref name="outcome"/>, a minute after the last thing that happened.</summary>
        public async Task AnswerAsync(EfApiKey key, Guid id, string outcome)
        {
            Time.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(204, Code(await People().Send(id, new ConversationMessageRequest("go"), default)));
            var turn = (await Runner(key).Next(Machine, 0, default)).Value!;
            Time.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(200, Code(await Runner(key).End(turn.TurnId, new ConversationEndRequest(outcome), default)));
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
