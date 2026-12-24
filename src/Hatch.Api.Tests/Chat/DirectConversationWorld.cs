using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// What the tests of a direct message that starts a conversation stand on: a workspace, a linked person
/// (<c>U1</c>), runners of theirs, and every piece the handlers are made of. In memory for what only
/// reads, which is <see cref="ChatConversationRouter"/>; on Postgres for what starts a conversation,
/// since a send is an update the in-memory provider cannot run, and for the unique indexes a repeated
/// event meets.
/// </summary>
internal sealed class DirectConversationWorld
{
    public const string Channel = "D1";
    public const string Origin = "https://hatch.example";
    private const string Machine = "box";

    private IOptions<AuthOptions> auth = null!;
    private SecretProtector protector = null!;
    private ChatLinks chatLinks = null!;
    private Runners runnerList = null!;
    private int sources;
    private readonly List<Guid> keyIds = [];

    public HatchContext Db { get; private set; } = null!;
    public AppDbContext AppDb { get; private set; } = null!;

    /// <summary>The options of <see cref="AppDb"/>, so a second context of a test reads the same people.</summary>
    public DbContextOptions<AppDbContext> AppOptions { get; private set; } = null!;
    public FakeChatProvider Provider { get; } = new();
    public FakeTimeProvider Time { get; } = new(ChatOutboxTests.Now);
    public AuthService Keys { get; private set; } = null!;
    public ConversationService Conversations { get; private set; } = null!;
    public ChatMentionFiler Filer { get; private set; } = null!;
    public ChatConversationRouter Router { get; private set; } = null!;
    public ChatConversationFiler Handler { get; private set; } = null!;
    public ChatConversationPress Press { get; private set; } = null!;
    public ChatDirectMessageFiler Direct { get; private set; } = null!;
    public EfPerson Ann { get; } = new() { Id = Guid.NewGuid(), Name = "Ann", Role = PersonRole.User, CreatedAt = ChatOutboxTests.Now, UpdatedAt = ChatOutboxTests.Now };
    public EfPerson Bob { get; } = new() { Id = Guid.NewGuid(), Name = "Bob", Role = PersonRole.User, CreatedAt = ChatOutboxTests.Now, UpdatedAt = ChatOutboxTests.Now };
    public int Workspace { get; private set; }
    public int Project { get; private set; }
    public int LinkId { get; private set; }

    /// <param name="database">Postgres, where a conversation is started; skips where there is none.</param>
    /// <param name="wall">Whether runners belong to the people who own their keys.</param>
    /// <param name="linked">Whether Ann has a confirmed link as <c>U1</c>.</param>
    /// <param name="owner">The test file asking, which names the scratch database: a class of its own is not run beside another on one database.</param>
    public static async Task<DirectConversationWorld> NewAsync(
        bool database, bool wall = false, bool linked = true, [System.Runtime.CompilerServices.CallerFilePath] string owner = "")
    {
        var w = new DirectConversationWorld();
        if (database)
        {
            Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
            w.Db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync(owner)).Options);
        }
        else
        {
            w.Db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        }

        w.AppOptions = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        w.AppDb = new AppDbContext(w.AppOptions);
        w.AppDb.People.AddRange(w.Ann, w.Bob);
        await w.AppDb.SaveChangesAsync();

        w.auth = Options.Create(new AuthOptions { Enabled = wall });
        w.Keys = new AuthService(w.AppDb, w.auth, w.Time, NullLogger<AuthService>.Instance);
        var runners = new Runners(Options.Create(new HatchOptions()), w.auth, new StubHatchRevision());
        w.runnerList = runners;
        w.Conversations = new ConversationService(w.Db, w.auth, w.Keys, new RunnerSessions(runners), w.Time, runners, TestClaims.With());

        // Unique in the scratch database, which every test of a class shares.
        var tag = Guid.NewGuid().ToString("N");
        var seed = new ChatOutboxSeed(w.Db, ChatOutboxTests.Now);
        w.Project = await seed.ProjectAsync("P" + new string(tag.Where(char.IsAsciiLetter).Take(5).ToArray()).ToUpperInvariant().PadRight(5, 'X'));
        w.Workspace = await seed.WorkspaceAsync("T" + tag[..12], w.Project);

        var protector = w.protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var row = await w.Db.ChatWorkspaces.SingleAsync(x => x.Id == w.Workspace);
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(row.Provider, row.ExternalId), out var sealedToken));
        row.Token = sealedToken;
        w.Db.Statuses.Add(new EfHatchStatus { Name = "Backlog" + tag[..6], SortOrder = 10, AgentFiles = true });
        await w.Db.SaveChangesAsync();

        if (linked) w.LinkId = await seed.LinkAsync(w.Workspace, w.Ann.Id, "U1");

        var links = w.chatLinks = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin }));
        w.Filer = new ChatMentionFiler(
            w.Db, w.Provider, protector, RosterSeed.For(w.Db, w.AppDb), links, new RankService(w.Db), w.Time,
            NullLogger<ChatMentionFiler>.Instance);
        w.Router = new ChatConversationRouter(w.Db, w.AppDb, w.Conversations, w.Time);
        var starter = new ChatConversationStarter(w.Db, w.Conversations, w.Time);
        w.Handler = new ChatConversationFiler(
            w.Db, w.Router, starter, w.Filer, w.Provider, links, w.Time, NullLogger<ChatConversationFiler>.Instance);
        w.Press = new ChatConversationPress(
            w.Db, w.AppDb, w.Conversations, starter, w.Provider, w.Time, NullLogger<ChatConversationPress>.Instance);
        w.Direct = new ChatDirectMessageFiler(w.Db, w.Filer, w.Router);

        return w;
    }

    /// <summary>
    /// The conversation service over a context of the test's own, as a second request would have: its keys and runners are read
    /// on <paramref name="db"/> and <paramref name="appDb"/>, so two copies handled at once never share one context.
    /// </summary>
    public ConversationService ConversationsFor(HatchContext db, AppDbContext appDb) =>
        new(db, auth, new AuthService(appDb, auth, Time, NullLogger<AuthService>.Instance), new RunnerSessions(runnerList), Time, runnerList, TestClaims.With());

    /// <summary>A message filer on a context of the test's own, as a second request would have: nothing is shared with <see cref="Filer"/> but the database.</summary>
    public ChatMentionFiler FilerFor(HatchContext db, AppDbContext appDb) =>
        new(db, Provider, protector, RosterSeed.For(db, appDb), chatLinks, new RankService(db), Time, NullLogger<ChatMentionFiler>.Instance);

    /// <summary>A runner: a key owned by <paramref name="owner"/> (Ann unless said) and a live session that offers conversations.</summary>
    public async Task<EfApiKey> RunnerAsync(string name, EfPerson? owner = null, bool offers = true, bool seen = true)
    {
        var key = (await Keys.CreateApiKeyAsync(name, (owner ?? Ann).Id, default))!.Key;
        keyIds.Add(key.Id);
        if (seen)
        {
            Db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = key.Id, Kind = "loop", State = "running", StartedAt = Time.GetUtcNow(), LastSeenAt = Time.GetUtcNow(),
                Conversations = offers, Where = Machine,
            });
            await Db.SaveChangesAsync();
        }

        return key;
    }

    public async Task SwitchOffAsync(Guid keyId)
    {
        Db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = keyId, UpdatedAt = Time.GetUtcNow(), ConversationsOff = true });
        await Db.SaveChangesAsync();
    }

    /// <summary>Every runner heard from now, as a time moved on leaves them unheard.</summary>
    public async Task BeatAsync()
    {
        foreach (var session in await Db.RunnerSessions.ToListAsync()) session.LastSeenAt = Time.GetUtcNow();
        await Db.SaveChangesAsync();
    }

    public async Task ChooseAsync(Guid? keyId)
    {
        var link = await Db.ChatLinks.SingleAsync(l => l.Id == LinkId);
        link.AssistantRunnerKeyId = keyId;
        await Db.SaveChangesAsync();
    }

    /// <summary>A message to the app in a one-to-one direct message, its own thread unless <paramref name="thread"/> says.</summary>
    public ChatMessagePosted Said(string text, string? id = null, string? thread = null, string member = "U1", string? type = "im")
    {
        id ??= $"1.{++sources}";
        return new ChatMessagePosted(member, Channel, id, thread ?? id, text, [], type);
    }

    /// <summary>Every message handler, in the order the module registers them, as the listener runs them.</summary>
    public async Task DeliverAsync(ChatMessagePosted message)
    {
        await Filer.HandleAsync(Workspace, message, default);
        await Handler.HandleAsync(Workspace, message, default);
        await Direct.HandleAsync(Workspace, message, default);
    }

    /// <summary>A message Hatch sent Ann directly, which a reply in its thread may be about.</summary>
    public async Task HatchSentAsync(string subject, string threadId, ChatMessageContent content, int? link = null)
    {
        Db.ChatMessages.Add(new EfHatchChatMessage
        {
            LinkId = link ?? LinkId, WorkspaceId = Workspace, Kind = ChatOutbox.KindName(ChatMessageKind.Direct), Subject = subject,
            Content = content.Write(), ExternalId = threadId, SentRevision = 1, QueuedAt = Time.GetUtcNow(), PendingSince = Time.GetUtcNow(),
        });
        await Db.SaveChangesAsync();
    }

    public Task<List<EfHatchChatConversation>> ThreadsAsync() =>
        Db.ChatConversations.AsNoTracking().Where(c => c.WorkspaceId == Workspace).OrderBy(c => c.Id).ToListAsync();

    /// <summary>The conversations on this world's runners: the scratch database is shared by every test of a class.</summary>
    public Task<List<EfHatchConversation>> ConversationsAsync() =>
        Db.Conversations.AsNoTracking().Where(c => keyIds.Contains(c.ApiKeyId)).OrderBy(c => c.CreatedAt).ToListAsync();

    public Task<List<EfHatchConversationTurn>> TurnsAsync() =>
        Db.ConversationTurns.AsNoTracking()
            .Where(t => keyIds.Contains(Db.Conversations.Where(c => c.Id == t.ConversationId).Select(c => c.ApiKeyId).First()))
            .OrderBy(t => t.CreatedAt).ToListAsync();

    /// <summary>A second person's link, <c>U3</c>, for a message that is not Ann's.</summary>
    public Task<int> OtherLinkAsync() => new ChatOutboxSeed(Db, ChatOutboxTests.Now).LinkAsync(Workspace, Bob.Id, "U3");

    public Task<List<EfHatchChatConversationAnswer>> AnswersAsync() =>
        Db.ChatConversationAnswers.AsNoTracking().Where(a => a.ChatConversation!.WorkspaceId == Workspace).OrderBy(a => a.Id).ToListAsync();

    public Task<int> TicketsAsync() => Db.Issues.CountAsync(i => i.ProjectId == Project);

    /// <summary>A runner takes every queued turn: from then on the conversation holds only one at a time.</summary>
    public async Task ClaimTurnsAsync()
    {
        var mine = (await ConversationsAsync()).Select(c => c.Id).ToList();
        // The machine that took it, as a runner's claim records it.
        foreach (var conversation in await Db.Conversations.Where(c => mine.Contains(c.Id)).ToListAsync()) conversation.Machine = Machine;
        foreach (var turn in await Db.ConversationTurns.Where(t => mine.Contains(t.ConversationId) && t.State == EfHatchConversationTurn.Queued).ToListAsync())
            (turn.State, turn.ClaimedAt) = (EfHatchConversationTurn.Claimed, Time.GetUtcNow());

        await Db.SaveChangesAsync();
    }

    /// <summary>Ends every open turn, as a runner finishing the answer does, so the conversation can take another message.</summary>
    public async Task EndTurnsAsync()
    {
        var mine = (await ConversationsAsync()).Select(c => c.Id).ToList();
        foreach (var turn in await Db.ConversationTurns.Where(t => mine.Contains(t.ConversationId) && t.State != EfHatchConversationTurn.Ended).ToListAsync())
            (turn.State, turn.Outcome, turn.EndedAt) = (EfHatchConversationTurn.Ended, EfHatchConversationTurn.Done, Time.GetUtcNow());

        await Db.SaveChangesAsync();
    }

    public ChatPress Pressed(long rowId, Guid keyId, string member = "U1") =>
        new(member, Channel, "ts-thread-1", ChatRunnerAction.Write(rowId, keyId), null, "https://chat.example.test/reply");
}
