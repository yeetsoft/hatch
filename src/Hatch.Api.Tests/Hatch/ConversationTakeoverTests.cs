using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A takeover (HA-3605): a person takes their runner from its loop through a conversation, a test
/// standing in for the loop stands down and gives it back with the runner's key.
///
/// <para>Postgres, because one open takeover per runner is a filtered unique index and every stamp is
/// a conditional <c>UPDATE</c>. Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c>
/// sets it.</para>
/// </summary>
public class ConversationTakeoverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    internal const string Host = "bender";
    internal const string One = "bender:/checkouts/one";
    private const string Two = "bender:/checkouts/two";

    // ---- asking: the refusals ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ATake_IsRefusedForABadWhen_AKey_AndAnyoneButTheOwner()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();

        Assert.Equal(400, Code(await h.TakeAsync(id, "soon")));
        Assert.Equal(400, Code(await h.Takeover().Take(id, null, default)));
        Assert.Equal(403, Code(await h.Takeover(key).Take(id, new ConversationTakeoverRequest("now"), default)));
        Assert.Equal(404, Code(await h.TakeAsync(Guid.NewGuid())));

        h.As(h.Bob);
        Assert.Equal(404, Code(await h.TakeAsync(id)));

        // An admin is let as far as the runner's ownership, which is not theirs.
        h.As(h.Admin);
        Assert.Equal(403, Code(await h.TakeAsync(id)));

        // A conversation of Ann's on a runner that is Bob's now.
        var bobs = await h.RunnerAsync("bobs", h.Bob);
        var onBobs = await h.ConversationAsync(bobs, h.Ann);
        h.As(h.Ann);
        Assert.Equal(403, Code(await h.TakeAsync(onBobs)));

        await h.RevokeAsync(key.Id);
        Assert.Equal(409, Code(await h.TakeAsync(id)));
        Assert.Empty(await h.TakeoversAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATake_SaysWhyItCannot_WhereTheMachineCannotBeTaken()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();

        await h.EditSessionsAsync(s => s.Takeovers = null);
        var old = await h.TakeAsync(id);
        Assert.Equal((409, true), (Code(old), Text(old).Contains("too old")));

        // Another loop on the same machine is enough to refuse: it would keep taking tickets.
        await h.EditSessionsAsync(s => s.Takeovers = true);
        await h.SessionAsync(key.Id, Two, conversations: false, takeovers: false);
        Assert.Contains("too old", Text(await h.TakeAsync(id)));

        await h.EditSessionsAsync(s => (s.Takeovers, s.Conversations, s.ConversationsWhy) = (true, false, "no agent installed"));
        Assert.Equal("no agent installed", Text(await h.TakeAsync(id)));

        await h.EditSessionsAsync(s => (s.Conversations, s.ConversationsWhy) = (true, null));
        await h.SwitchOffAsync(key.Id);
        Assert.Equal("conversations are switched off for mine", Text(await h.TakeAsync(id)));
        await h.SwitchOffAsync(key.Id, off: false);

        await h.EditSessionsAsync(s => s.LastSeenAt = Now.AddDays(-1));
        var gone = await h.TakeAsync(id);
        Assert.Equal((409, "the runner has stopped answering"), (Code(gone), Text(gone)));
        Assert.Empty(await h.TakeoversAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APausedRunner_MayBeTaken_AndAsksOnce()
    {
        await using var h = await NewAsync();
        var (_, id) = await h.StartedAsync();
        await h.EditSessionsAsync(s => s.State = "paused");

        Assert.Equal(204, Code(await h.TakeAsync(id)));
        Assert.Equal(204, Code(await h.TakeAsync(id)));

        var row = Assert.Single(await h.TakeoversAsync());
        Assert.Equal((Host, "after", (string?)null), (row.Host, row.When, row.AskedKey));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnotherConversation_IsRefused_WhileOneHoldsTheRunner_AndSoIsAReturningOne()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        var other = await h.ConversationAsync(key, h.Ann);
        await h.HeldAsync(key, id);

        var refused = await h.TakeAsync(other);
        Assert.Equal((409, true), (Code(refused), Text(refused).Contains("another conversation")));

        Assert.Equal(204, Code(await h.Takeover().Give(id, default)));
        var returning = await h.TakeAsync(id);
        Assert.Equal((409, true), (Code(returning), Text(returning).Contains("going back")));
    }

    // ---- standing down ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ATakeover_IsHeld_OnceEveryLoopOnTheMachineHasStoodDown()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.SessionAsync(key.Id, Two, conversations: false);
        await h.SessionAsync(key.Id, "other:/checkouts/one", conversations: false, host: "other");
        var ticket = await h.HoldAsync("mine", Two);

        // Unpinned, so the press picks the idle session and pins to it.
        Assert.Equal(204, Code(await h.TakeAsync(id)));
        Assert.Equal(One, await h.MachineAsync(id));
        var row = Assert.Single(await h.TakeoversAsync());
        Assert.Equal(ticket, row.AskedKey);

        var asked = (await h.Loop(key).Takeover(Two, null, 0, default)).Value!;
        Assert.Equal((row.Id, id, "asked", "after"), (asked.Id, asked.ConversationId, asked.State, asked.When));
        Assert.Equal(204, Code((await h.Loop(key).Takeover("other:/checkouts/one", null, 0, default)).Result));

        Assert.Equal(204, Code(await h.Loop(key).Standing(row.Id, new(One), default)));
        var read = await h.ReadAsync(id);
        Assert.Equal("asked", read.Takeover!.State);
        Assert.Empty(read.Events!);

        Assert.Equal(204, Code(await h.Loop(key).Standing(row.Id, new(Two), default)));
        read = await h.ReadAsync(id);
        Assert.Equal(("held", Now), (read.Takeover!.State, read.Takeover.HeldAt));
        var line = Assert.Single(read.Events!);
        Assert.Equal(("takeover", Guid.Empty, $"Took over after {ticket} finished · asked by you"), (line.Kind, line.TurnId, line.Body));
        Assert.Equal("held", (await h.People().List(default)).Value!.Single().Takeover!.State);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressOfNow_HurriesOneAskedAfter_AndTheLineSaysTheTicketWasSetAside()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        var ticket = await h.HoldAsync("mine", One);

        var before = await h.ReadAsync(id);
        Assert.Equal((ticket, Now, null), (before.HostClaimKey, before.HostClaimedAt, before.Takeover));

        await h.TakeAsync(id);
        Assert.Equal(204, Code(await h.TakeAsync(id, "now")));
        Assert.Equal(204, Code(await h.TakeAsync(id, "after")));
        var row = Assert.Single(await h.TakeoversAsync());
        Assert.Equal("now", row.When);

        await h.Loop(key).Standing(row.Id, new(One), default);
        Assert.Equal($"Took over, {ticket} set aside · asked by you", Assert.Single((await h.ReadAsync(id)).Events!).Body);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnIdleRunner_IsTakenWithThePlainLine()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        var read = await h.ReadAsync(id);
        Assert.Equal("Took over", Assert.Single(read.Events!).Body);
        Assert.Null(read.HostClaimKey);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TheLoopsPoll_AnswersAtOnce_WhenWhatItSawIsNoLongerSo()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();

        Assert.Equal(204, Code((await h.Loop(key).Takeover(One, "", 0, default)).Result));
        await h.TakeAsync(id);

        var asked = (await h.Loop(key).Takeover(One, "", 25, default)).Value!;
        var seen = $"{asked.Id}:{asked.State}:{asked.When}";
        Assert.Equal(asked, (await h.Loop(key).Takeover(One, seen, 0, default)).Value);

        await h.TakeAsync(id, "now");
        Assert.Equal("now", (await h.Loop(key).Takeover(One, seen, 25, default)).Value!.When);

        await h.Takeover().Give(id, default);
        Assert.Equal(204, Code((await h.Loop(key).Takeover(One, seen, 25, default)).Result));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task Standing_IsRefused_ForAnotherKey_AnEndedTakeover_AndNoLoopThere()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        var stranger = await h.RunnerAsync("bobs", h.Bob);
        await h.TakeAsync(id);
        var row = Assert.Single(await h.TakeoversAsync());

        Assert.Equal(404, Code(await h.Loop(stranger).Standing(row.Id, new(One), default)));
        Assert.Equal(409, Code(await h.Loop(key).Standing(row.Id, new("bender:/nowhere"), default)));
        Assert.Equal(400, Code(await h.Loop(key).Standing(row.Id, new(null), default)));
        Assert.Equal(403, Code(await h.Loop(null).Standing(row.Id, new(One), default)));
        Assert.Equal(403, Code((await h.Loop(null).Takeover(One, null, 0, default)).Result));
        Assert.Equal(403, Code(await h.Loop(null).Returned(row.Id, new(One), default)));

        await h.Takeover().Give(id, default);
        Assert.Equal(409, Code(await h.Loop(key).Standing(row.Id, new(One), default)));
    }

    // ---- giving back ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ACancel_BeforeItIsHeld_EndsAtOnce_AndWritesNothingUnlessTheLoopHasSomethingToSay()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.SessionAsync(key.Id, Two, conversations: false);
        await h.TakeAsync(id);
        var row = Assert.Single(await h.TakeoversAsync());
        await h.Loop(key).Standing(row.Id, new(One), default);

        Assert.Equal(204, Code(await h.Takeover().Give(id, default)));
        row = Assert.Single(await h.TakeoversAsync());
        Assert.Equal(("cancelled", (DateTimeOffset?)Now), (row.EndWhy, row.EndedAt));
        Assert.Equal(409, Code(await h.Takeover().Give(id, default)));

        Assert.Equal(204, Code(await h.Loop(key).Returned(row.Id, new(One), default)));
        Assert.Empty((await h.ReadAsync(id)).Events!);

        // A report is kept, even with nothing held.
        await h.TakeAsync(id);
        var second = (await h.TakeoversAsync()).Single(t => t.EndedAt is null);
        await h.Loop(key).Standing(second.Id, new(One), default);
        await h.Takeover().Give(id, default);
        await h.Loop(key).Returned(second.Id, new(One, "stashed one tree"), default);
        Assert.Equal("stashed one tree", Assert.Single((await h.ReadAsync(id)).Events!).Body);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APersonsGiveBack_StopsTheTurn_AndEndsOnceEveryLoopHasReturned()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);
        await h.People().Send(id, new ConversationMessageRequest("fix it"), default);
        var turn = (await h.Loop(key).Next(One, 0, default)).Value!;

        Assert.Equal(204, Code(await h.Takeover().Give(id, default)));
        var read = await h.ReadAsync(id);
        Assert.Equal(("returning", true), (read.Takeover!.State, read.StopRequested));

        // Again is nothing new.
        Assert.Equal(204, Code(await h.Takeover().Give(id, default)));
        var row = Assert.Single(await h.TakeoversAsync());
        Assert.Equal(("given", (DateTimeOffset?)null), (row.EndWhy, row.EndedAt));
        await h.Loop(key).End(turn.TurnId, new ConversationEndRequest("stopped"), default);

        Assert.Equal(204, Code(await h.Loop(key).Returned(row.Id, new(One, "  "), default)));
        Assert.Equal(204, Code(await h.Loop(key).Returned(row.Id, new(One, "a second time"), default)));

        read = await h.ReadAsync(id);
        Assert.Null(read.Takeover);
        var line = Assert.Single(read.Events!, e => e.Kind == "returned");
        Assert.Equal(("Given back.", Guid.Empty), (line.Body, line.TurnId));
        Assert.NotNull(Assert.Single(await h.TakeoversAsync()).EndedAt);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TheAgentsGiveBack_LeavesItsOwnTurnRunning()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);
        await h.People().Send(id, new ConversationMessageRequest("give it back"), default);
        await h.Loop(key).Next(One, 0, default);

        Assert.Equal(204, Code(await h.Takeover(key).Give(id, default)));

        var read = await h.ReadAsync(id);
        Assert.Equal(("returning", false), (read.Takeover!.State, read.StopRequested));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AGiveBack_IsTheConversationsKeys_ItsPersons_TheOwnersOrAnAdmins()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        var stranger = await h.RunnerAsync("bobs", h.Bob);
        await h.TakeAsync(id);

        Assert.Equal(404, Code(await h.Takeover(stranger).Give(id, default)));
        h.As(h.Bob);
        Assert.Equal(404, Code(await h.Takeover().Give(id, default)));
        Assert.Equal(404, Code(await h.Takeover().Give(Guid.NewGuid(), default)));

        h.As(h.Admin);
        Assert.Equal(204, Code(await h.Takeover().Give(id, default)));
        Assert.Equal(409, Code(await h.Takeover(key).Give(id, default)));
    }

    // ---- the rules judged on a read ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AHeldTakeover_IsGivenBack_AfterThirtyQuietMinutes()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        // An open turn is not quiet, however long it takes.
        await h.People().Send(id, new ConversationMessageRequest("a long one"), default);
        var turn = (await h.Loop(key).Next(One, 0, default)).Value!;
        await h.AdvanceAsync(TimeSpan.FromMinutes(31));
        Assert.Equal("held", (await h.ReadAsync(id)).Takeover!.State);

        await h.Loop(key).End(turn.TurnId, new ConversationEndRequest("done"), default);
        await h.AdvanceAsync(TimeSpan.FromMinutes(29));
        Assert.Equal("held", (await h.ReadAsync(id)).Takeover!.State);

        await h.AdvanceAsync(TimeSpan.FromMinutes(1));
        Assert.Equal("returning", (await h.ReadAsync(id)).Takeover!.State);
        var row = Assert.Single(await h.TakeoversAsync());
        Assert.Equal("quiet", row.EndWhy);

        await h.Loop(key).Returned(row.Id, new(One, "nothing left over"), default);
        var read = await h.ReadAsync(id);
        Assert.Null(read.Takeover);
        Assert.Equal("Given back after 30 quiet minutes.\nnothing left over", read.Events![^1].Body);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATakeover_Ends_WhenTheConversationsMachineStopsAnswering()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        // Another loop on the host is not the conversation's machine.
        await h.SessionAsync(key.Id, Two, conversations: false);
        await h.EditSessionsAsync(s => { if (s.Where == One) s.EndedAt = Now; });

        var read = await h.ReadAsync(id);
        Assert.Null(read.Takeover);
        Assert.Equal("The runner stopped answering, so the takeover ended.", read.Events![^1].Body);
        Assert.Equal("gone", Assert.Single(await h.TakeoversAsync()).EndWhy);

        // And the line is written once.
        Assert.Equal(2, (await h.ReadAsync(id)).Events!.Count);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATurn_Writes_OnlyWhileItsOwnConversationHoldsTheMachine()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        var other = await h.ConversationAsync(key, h.Ann);

        async Task<bool> WritesAsync(Guid conversation)
        {
            Assert.Equal(204, Code(await h.People().Send(conversation, new ConversationMessageRequest("go"), default)));
            var turn = (await h.Loop(key).Next(One, 0, default)).Value!;
            await h.Loop(key).End(turn.TurnId, new ConversationEndRequest("done"), default);
            return turn.Writes;
        }

        Assert.False(await WritesAsync(id));
        await h.TakeAsync(id);
        Assert.False(await WritesAsync(id));

        var row = Assert.Single(await h.TakeoversAsync());
        await h.Loop(key).Standing(row.Id, new(One), default);
        Assert.True(await WritesAsync(id));
        Assert.False(await WritesAsync(other));

        await h.Takeover().Give(id, default);
        Assert.False(await WritesAsync(id));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnOffer_IsTheAgentsInsideATurn_AndOnlyWhileNothingIsTaken()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        var stranger = await h.RunnerAsync("bobs", h.Bob);

        Assert.Equal(403, Code(await h.Takeover().Offer(id, default)));
        Assert.Equal(404, Code(await h.Takeover(stranger).Offer(id, default)));
        Assert.Equal(409, Code(await h.Takeover(key).Offer(id, default)));

        await h.People().Send(id, new ConversationMessageRequest("fix it"), default);
        var turn = (await h.Loop(key).Next(One, 0, default)).Value!;
        Assert.Equal(204, Code(await h.Takeover(key).Offer(id, default)));
        var line = (await h.ReadAsync(id)).Events![^1];
        Assert.Equal(("offer", turn.TurnId), (line.Kind, line.TurnId));

        await h.TakeAsync(id);
        Assert.Equal(409, Code(await h.Takeover(key).Offer(id, default)));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ADeletedConversation_TakesItsTakeoverWithIt()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        Assert.Equal(204, Code(await h.People().Delete(id, default)));

        Assert.Empty(await h.TakeoversAsync());
        Assert.Equal(204, Code((await h.Loop(key).Takeover(One, "", 0, default)).Result));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ABeat_SaysWhetherTheLoopCanStandDown_AndSilenceLeavesTheAnswer()
    {
        await using var h = await NewAsync();
        var key = await h.RunnerAsync("lone", h.Ann, session: false);
        var runners = h.RunnersController();
        h.Caller.ApiKey = key;

        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Takeovers: true), default);
        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a"), default);
        await using (var db = h.Connect())
            Assert.True((await db.RunnerSessions.SingleAsync()).Takeovers);

        await runners.SessionHeartbeat(new RunnerHeartbeatRequest(Kind: "loop", Where: "a", Takeovers: false), default);
        await using (var db = h.Connect())
            Assert.False((await db.RunnerSessions.SingleAsync()).Takeovers);
    }

    // ---- the harness ----

    internal static int Code(IActionResult? result) => result switch
    {
        IStatusCodeActionResult { StatusCode: { } code } => code,
        null => 0,
        _ => 200,
    };

    private static string Text(IActionResult result) => (result as ObjectResult)?.Value?.ToString() ?? "";

    /// <param name="owner">The file the scratch database is named for: a class borrowing this harness passes its own, so two classes never share one.</param>
    internal static async Task<Harness> NewAsync([System.Runtime.CompilerServices.CallerFilePath] string owner = "")
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the rules here are the database's. " +
            "Run `make test-api-db`, or point the variable at a scratch database that may be dropped.");

        var connectionString = await HatchDatabase.PrepareAsync(owner);
        var time = new FakeTimeProvider(Now);
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var auth = Options.Create(new AuthOptions { Enabled = true });
        var keys = new AuthService(coreDb, auth, time, NullLogger<AuthService>.Instance);
        var rule = new Runners(Options.Create(new HatchOptions()), auth, new StubHatchRevision());

        var h = new Harness(connectionString, time, auth, keys, rule);
        h.As(h.Ann);
        return h;
    }

    internal sealed class Harness(
        string connectionString, FakeTimeProvider time, IOptions<AuthOptions> auth, AuthService keys, Runners rule) : IAsyncDisposable
    {
        private readonly List<HatchContext> open = [];

        public StubCallerIdentity Caller { get; } = new();

        /// <summary>The directory the runners read resolves a person's name through; empty until a test adds somebody.</summary>
        public StubActorDirectory Actors { get; } = new();

        /// <summary>The wall's switch, shared with every controller the harness builds.</summary>
        public IOptions<AuthOptions> Auth => auth;

        public EfPerson Ann { get; } = Person("Ann", PersonRole.User);

        public EfPerson Bob { get; } = Person("Bob", PersonRole.User);

        public EfPerson Admin { get; } = Person("Root", PersonRole.Admin);

        private static EfPerson Person(string name, PersonRole role) =>
            new() { Id = Guid.NewGuid(), Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

        public void As(EfPerson? person) => Caller.Person = person;

        /// <summary>The wake every controller the harness builds is given; null (the default) is plain polling.</summary>
        public RunnerWake? Wake { get; set; }

        public HatchContext Connect(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? counter = null)
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString);
            if (counter is not null) options.AddInterceptors(counter);
            var db = new HatchContext(options.Options);
            open.Add(db);
            return db;
        }

        private RunnerTakeovers Rules(HatchContext db) => new(db, new RunnerSessions(rule), time, Wake);

        /// <summary>The conversation routes, as the person the caller is now.</summary>
        public ConversationsController People(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? counter = null)
        {
            var db = Connect(counter);
            return new(db, Caller, auth, keys, new RunnerSessions(rule), time, rule, TestClaims.With(), Rules(db), Wake);
        }

        /// <summary>The person routes of a takeover: as <paramref name="key"/> where one is given, else as the caller.</summary>
        public ConversationTakeoverController Takeover(EfApiKey? key = null)
        {
            var db = Connect();
            var who = key is null ? Caller : new StubCallerIdentity { ApiKey = key };
            return new(db, who, auth, keys, time, rule, TestClaims.With(), Rules(db), Wake);
        }

        /// <summary>The loop's routes, as <paramref name="key"/>.</summary>
        public ConversationTurnsController Loop(EfApiKey? key, Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? counter = null)
        {
            var db = Connect(counter);
            return new(db, new StubCallerIdentity { ApiKey = key }, time, Rules(db), Wake);
        }

        public RunnersController RunnersController()
        {
            var db = Connect();
            var actors = Actors;
            var claims = TestClaims.With();
            return new RunnersController(
                db, rule, claims, Caller, actors, time, auth, new StubSiteSettings(), keys,
                new RunnerSessions(rule), new Dispatch(db, actors, claims, time), new StubHatchRevision(), new StubRunnerBuilds(),
                new RunnerStateLog(rule), global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, time), new RunnerTakeovers(db, new RunnerSessions(rule), time), NullLogger<RunnersController>.Instance);
        }

        /// <summary>The board's own read of who is live, as the loop's passes make it.</summary>
        public Dispatch Dispatch()
        {
            var db = Connect();
            return new Dispatch(db, Actors, TestClaims.With(), time, keys, new RunnerSessions(rule), rule);
        }

        public Task<IActionResult> TakeAsync(Guid id, string when = "after") =>
            Takeover().Take(id, new ConversationTakeoverRequest(when), default);

        public async Task<ConversationDto> ReadAsync(Guid id) => (await People().Get(id, default)).Value!;

        /// <summary>A runner: a key owned by <paramref name="owner"/> and, unless said otherwise, a live loop at <see cref="One"/>.</summary>
        public async Task<EfApiKey> RunnerAsync(string name, EfPerson owner, bool session = true)
        {
            var key = (await keys.CreateApiKeyAsync(name, owner.Id, default))!.Key;
            if (session) await SessionAsync(key.Id, name == "mine" ? One : $"{name}:/checkout", host: name == "mine" ? Host : name);
            return key;
        }

        public async Task SessionAsync(
            Guid keyId, string where, bool conversations = true, bool takeovers = true, string host = Host)
        {
            await using var db = Connect();
            db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = keyId,
                Kind = "loop",
                State = "running",
                StartedAt = time.GetUtcNow(),
                LastSeenAt = time.GetUtcNow(),
                Host = host,
                Where = where,
                Conversations = conversations,
                Takeovers = takeovers,
            });
            await db.SaveChangesAsync();
        }

        public async Task EditSessionsAsync(Action<EfHatchRunnerSession> edit)
        {
            await using var db = Connect();
            foreach (var session in await db.RunnerSessions.ToListAsync()) edit(session);
            await db.SaveChangesAsync();
        }

        /// <summary>Moves the clock on, with every session still beating.</summary>
        public async Task AdvanceAsync(TimeSpan by)
        {
            time.Advance(by);
            await EditSessionsAsync(s => s.LastSeenAt = time.GetUtcNow());
        }

        public async Task SwitchOffAsync(Guid keyId, bool off = true)
        {
            await using var db = Connect();
            var config = await db.RunnerConfigs.FirstOrDefaultAsync(c => c.ApiKeyId == keyId);
            if (config is null) db.RunnerConfigs.Add(config = new EfHatchRunnerConfig { ApiKeyId = keyId, UpdatedAt = Now });
            config.ConversationsOff = off;
            await db.SaveChangesAsync();
        }

        public Task<bool> RevokeAsync(Guid keyId) => keys.RevokeApiKeyAsync(keyId, default);

        public async Task<Guid> ConversationAsync(EfApiKey key, EfPerson person)
        {
            await using var db = Connect();
            var conversation = new EfHatchConversation
            {
                Id = Guid.NewGuid(), PersonId = person.Id, ApiKeyId = key.Id, CreatedAt = Now, UpdatedAt = Now,
            };
            db.Conversations.Add(conversation);
            await db.SaveChangesAsync();
            return conversation.Id;
        }

        /// <summary>A runner of Ann's called <c>mine</c> and a conversation of theirs on it.</summary>
        public async Task<(EfApiKey Key, Guid Id)> StartedAsync()
        {
            var key = await RunnerAsync("mine", Ann);
            return (key, await ConversationAsync(key, Ann));
        }

        /// <summary>Asked, and stood down by the one loop at <see cref="One"/>.</summary>
        public async Task HeldAsync(EfApiKey key, Guid id)
        {
            Assert.Equal(204, Code(await TakeAsync(id)));
            var takeover = (await TakeoversAsync()).Single(t => t.EndedAt is null);
            Assert.Equal(204, Code(await Loop(key).Standing(takeover.Id, new(One), default)));
        }

        public async Task<List<EfHatchRunnerTakeover>> TakeoversAsync()
        {
            await using var db = Connect();
            return await db.RunnerTakeovers.AsNoTracking().OrderBy(t => t.AskedAt).ToListAsync();
        }

        public async Task<string?> MachineAsync(Guid id)
        {
            await using var db = Connect();
            return (await db.Conversations.SingleAsync(c => c.Id == id)).Machine;
        }

        /// <summary>A live claim on a new ticket, held by <paramref name="runner"/> at <paramref name="where"/>; the ticket's key.</summary>
        public async Task<string> HoldAsync(string runner, string where)
        {
            await using var db = Connect();
            var project = new EfHatchProject { Key = "HLD", Name = "Held", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
            db.AddRange(project, status);
            await db.SaveChangesAsync();

            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "task", Title = "held", StatusId = status.Id, Rank = 1,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
                ClaimToken = Guid.NewGuid(), ClaimedBy = runner, ClaimRunner = where, ClaimedAt = Now, ClaimHeartbeatAt = Now,
            });
            await db.SaveChangesAsync();
            return $"{project.Key}-1";
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }
    }
}
