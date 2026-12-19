using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The rules of a conversation, called with a person and no caller - as a chat handler calls them
/// (HA-3607). <see cref="ConversationsTests"/> holds the same rules through the controller.
///
/// <para>Postgres, for the reason that file gives. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.</para>
/// </summary>
public class ConversationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private const string Machine = "BENDER";

    [SkippableFact(Timeout = 120_000)]
    public async Task APersonOtherThanAnyCaller_StartsOnTheirOwnRunnersOnly()
    {
        await using var h = await NewAsync(wall: true);
        await h.RunnerAsync("mine", h.Ann);
        await h.RunnerAsync("his", h.Bob);

        var started = await h.Service().StartAsync(h.Ann, "mine", default);
        Assert.Null(started.Refusal);
        await using var db = h.Connect();
        var row = await db.Conversations.SingleAsync(c => c.Id == started.Id);
        Assert.Equal(h.Ann.Id, row.PersonId);

        Assert.Equal(ConversationRefusalKind.NotFound, (await h.Service().StartAsync(h.Ann, "his", default)).Refusal!.Kind);
        Assert.Equal(ConversationRefusalKind.NotFound, (await h.Service().StartAsync(null, "mine", default)).Refusal!.Kind);

        var theirs = await h.Service().RunnersOfAsync(h.Ann, default);
        Assert.Equal(["mine"], theirs.Select(r => r.Name));
        Assert.Equal(["his"], (await h.Service().RunnersOfAsync(h.Bob, default)).Select(r => r.Name));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WithTheWallOff_EveryRunnerIsTheirs()
    {
        await using var h = await NewAsync(wall: false);
        await h.RunnerAsync("one", null);
        await h.RunnerAsync("two", h.Bob);

        Assert.Equal(["one", "two"], (await h.Service().RunnersOfAsync(null, default)).Select(r => r.Name));
        var started = await h.Service().StartAsync(null, "two", default);
        Assert.Null(started.Refusal);
        await using var db = h.Connect();
        Assert.Null((await db.Conversations.SingleAsync()).PersonId);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AStart_IsRefusedAsAConflict_ForARevokedRunnerOrOneSwitchedOff()
    {
        await using var h = await NewAsync(wall: true);
        var gone = await h.RunnerAsync("gone", h.Ann);
        var quiet = await h.RunnerAsync("quiet", h.Ann);
        await h.RevokeAsync(gone.Id);
        await h.SwitchOffAsync(quiet.Id);

        var revoked = (await h.Service().StartAsync(h.Ann, "gone", default)).Refusal!;
        Assert.Equal((ConversationRefusalKind.Conflict, "gone's key is revoked"), (revoked.Kind, revoked.Words));

        var off = (await h.Service().StartAsync(h.Ann, "quiet", default)).Refusal!;
        Assert.Equal((ConversationRefusalKind.Conflict, "conversations are switched off for quiet"), (off.Kind, off.Words));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ASend_JoinsTheTranscript_NamesTheConversation_AndIsRefusedWhileATurnIsRunning()
    {
        await using var h = await NewAsync(wall: true);
        var key = await h.RunnerAsync("mine", h.Ann);
        var id = (await h.Service().StartAsync(h.Ann, "mine", default)).Id!.Value;

        Assert.Null(await h.Service().SendAsync(await h.ConversationAsync(id), "  first thing\nmore", null, default));
        await using (var db = h.Connect())
        {
            var turn = await db.ConversationTurns.SingleAsync();
            Assert.Equal(("  first thing\nmore", EfHatchConversationTurn.Queued), (turn.Prompt, turn.State));
            Assert.Equal(EfHatchConversationEvent.User, (await db.ConversationEvents.SingleAsync()).Kind);
            Assert.Equal("first thing", (await db.Conversations.SingleAsync()).Title);
        }

        // The runner's session is live, so the open turn stands and a second send is refused.
        var second = await h.Service().SendAsync(await h.ConversationAsync(id), "again", null, default);
        Assert.Equal((ConversationRefusalKind.Conflict, "a turn is running"), (second!.Kind, second.Words));

        await h.RevokeAsync(key.Id);
        var revoked = await h.Service().SendAsync(await h.ConversationAsync(id), "again", null, default);
        Assert.Equal((ConversationRefusalKind.Conflict, "mine's key is revoked"), (revoked!.Kind, revoked.Words));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ASend_IsRefusedWhereTheRunnerWasSwitchedOffSinceTheStart()
    {
        await using var h = await NewAsync(wall: true);
        var key = await h.RunnerAsync("mine", h.Ann);
        var id = (await h.Service().StartAsync(h.Ann, "mine", default)).Id!.Value;
        await h.SwitchOffAsync(key.Id);

        var refused = await h.Service().SendAsync(await h.ConversationAsync(id), "hello", null, default);

        Assert.Equal((ConversationRefusalKind.Conflict, "conversations are switched off for mine"), (refused!.Kind, refused.Words));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TheRunnersAPersonMayChoose_AreTheirLiveKeys_ByIdWithTheCurrentName()
    {
        await using var h = await NewAsync(wall: true);
        var mine = await h.RunnerAsync("mine", h.Ann);
        var revoked = await h.RunnerAsync("revoked", h.Ann);
        await h.RunnerAsync("his", h.Bob);
        await h.RevokeAsync(revoked.Id);

        var names = await h.Service().LiveRunnerNamesAsync(h.Ann.Id, default);

        Assert.Equal(new Dictionary<Guid, string> { [mine.Id] = "mine" }, names);
    }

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

        return new Harness(connectionString, time, auth, new AuthService(coreDb, auth, time, NullLogger<AuthService>.Instance),
            new Runners(Options.Create(new HatchOptions()), auth, new StubHatchRevision()));
    }

    private sealed class Harness(
        string connectionString, FakeTimeProvider time, IOptions<AuthOptions> auth, AuthService keys, Runners rule) : IAsyncDisposable
    {
        private readonly List<HatchContext> open = [];

        public EfPerson Ann { get; } = Person("Ann");

        public EfPerson Bob { get; } = Person("Bob");

        private static EfPerson Person(string name) =>
            new() { Id = Guid.NewGuid(), Name = name, Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };

        public HatchContext Connect()
        {
            var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
            open.Add(db);
            return db;
        }

        /// <summary>A service on a connection of its own, which no caller reaches.</summary>
        public ConversationService Service() =>
            new(Connect(), auth, keys, new RunnerSessions(rule), time, rule, TestClaims.With());

        public async Task<EfHatchConversation> ConversationAsync(Guid id) =>
            await Connect().Conversations.AsNoTracking().SingleAsync(c => c.Id == id);

        /// <summary>A runner: a key owned by <paramref name="owner"/> and a live session that offers conversations.</summary>
        public async Task<EfApiKey> RunnerAsync(string name, EfPerson? owner)
        {
            var key = (await keys.CreateApiKeyAsync(name, owner?.Id, default))!.Key;
            await using var db = Connect();
            db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = key.Id, Kind = "loop", State = "running", StartedAt = Now, LastSeenAt = Now,
                Conversations = true, Where = Machine,
            });
            await db.SaveChangesAsync();
            return key;
        }

        public Task<bool> RevokeAsync(Guid keyId) => keys.RevokeApiKeyAsync(keyId, default);

        public async Task SwitchOffAsync(Guid keyId)
        {
            await using var db = Connect();
            db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = keyId, UpdatedAt = Now, ConversationsOff = true });
            await db.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }
    }
}
