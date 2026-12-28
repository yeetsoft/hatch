using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The half of the sender the database owns: the advisory lock that keeps two
/// senders from posting one message twice, the candidate query on a real
/// provider, and a binding removed while a message is out. Skips without a
/// Postgres; run it with <c>make test-api-db</c>.
/// </summary>
public class ChatSendJobDatabaseTests
{
    private static readonly DateTimeOffset Now = ChatOutboxTests.Now;

    [SkippableFact]
    public async Task TwoSendersOnTwoContexts_SendEachMessageOnce()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        var f = await SeedAsync(seedDb, rooms: 3);

        // Whoever takes the lock sits inside its first send until the other has
        // come and gone, so the other has to find the lock held rather than lose a race.
        var entered = new TaskCompletionSource();
        var release = new ManualResetEventSlim();
        f.Provider.Script = call =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("the test never released the first send");
            return ChatSendResult.Sent($"ts-{call.ChannelId}");
        };

        await using var first = Open(connection);
        await using var second = Open(connection);
        var lockbox = new PostgresChatSendLock();
        var a = Task.Run(() => Job(first, f, lockbox).RunAsync(CancellationToken.None));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var b = Task.Run(() => Job(second, f, lockbox).RunAsync(CancellationToken.None));
        await b.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(f.Provider.Sends);

        release.Set();
        await a.WaitAsync(TimeSpan.FromSeconds(30));

        await using var read = Open(connection);
        var rows = await read.ChatMessages.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(r.Revision, r.SentRevision));
        Assert.Equal(3, f.Provider.Sends.Count);
        Assert.Equal(3, f.Provider.Sends.Select(s => s.ChannelId).Distinct().Count());
    }

    [SkippableFact]
    public async Task TheLock_IsFreeAgainOnceTheHolderIsDisposed()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var lockbox = new PostgresChatSendLock();

        var held = await lockbox.TryAcquireAsync(db, CancellationToken.None);
        Assert.NotNull(held);
        Assert.Null(await lockbox.TryAcquireAsync(db, CancellationToken.None));

        await held.DisposeAsync();

        var again = await lockbox.TryAcquireAsync(db, CancellationToken.None);
        Assert.NotNull(again);
        await again.DisposeAsync();
    }

    [SkippableFact]
    public async Task TheChatLock_IsNotTheGooseLock()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);

        await using var goose = await new PostgresGooseLock().TryAcquireAsync(db, CancellationToken.None);
        await using var chat = await new PostgresChatSendLock().TryAcquireAsync(db, CancellationToken.None);

        Assert.NotNull(goose);
        Assert.NotNull(chat);
    }

    [SkippableFact]
    public async Task ABindingRemovedDuringASend_LeavesTheRowsGone_AndTheTickFinishing()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        var f = await SeedAsync(seedDb, rooms: 2);

        f.Provider.Script = call =>
        {
            // An admin unbinds the project while the first message is out. The
            // database takes the waiting rows with it.
            using var other = Open(connection);
            other.ChatWorkspaceProjects.IgnoreQueryFilters()
                .Where(w => w.WorkspaceId == f.Workspace && w.ProjectId == f.Project)
                .ExecuteDelete();
            return ChatSendResult.Sent("ts-1");
        };

        await using var db = Open(connection);
        var job = Job(db, f, new PostgresChatSendLock());

        await job.RunAsync(CancellationToken.None);

        Assert.Single(f.Provider.Sends);
        Assert.False(f.Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, f.Log.Lines));
        await using var read = Open(connection);
        Assert.Empty(await read.ChatMessages.IgnoreQueryFilters().ToListAsync());

        // And the next tick, on the same job, has nothing to do and does not fail.
        await job.RunAsync(CancellationToken.None);
        Assert.Single(f.Provider.Sends);
        Assert.False(f.Log.Lines.Any(l => l.Contains("tick failed")));
    }

    [SkippableFact]
    public async Task TheCandidateQuery_TakesEachRoomsOldest_OnARealDatabase()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var f = await SeedAsync(db, rooms: 2);
        var time = new FakeTimeProvider(Now.AddSeconds(5));
        var outbox = new ChatOutbox(db, time);
        await outbox.QueueAsync(ChatMessageKind.Changelog, "issue:2", f.Project, ChatOutboxTests.Content("later"), default);
        await db.SaveChangesAsync();

        await Job(db, f, new PostgresChatSendLock()).RunAsync(CancellationToken.None);

        // Both rooms hold the older "one" and the newer "later"; each hears its oldest.
        Assert.Equal(["one", "one"], f.Provider.Sends.Select(s => s.Content.Title));
        Assert.Equal(2, f.Provider.Sends.Select(s => s.ChannelId).Distinct().Count());
    }

    [SkippableFact]
    public async Task AReply_WaitsForItsParent_ThenGoesInItsThread_AndOutlivesTheParentsRow_OnARealDatabase()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var f = await SeedAsync(db, rooms: 1);
        var link = await new ChatOutboxSeed(db, Now).LinkAsync(f.Workspace, Guid.NewGuid());
        var time = new FakeTimeProvider(Now.AddSeconds(1));
        var outbox = new ChatOutbox(db, time);
        await outbox.QueueToLinksAsync(ChatMessageKind.Direct, "ticket:1", [link], ChatOutboxTests.Content("Stuck"), default);
        await db.SaveChangesAsync();
        var parent = await db.ChatMessages.SingleAsync(m => m.Subject == "ticket:1");
        await outbox.QueueToLinksAsync(ChatMessageKind.Direct, "proposal:1", [link], ChatOutboxTests.Content("Do it"), default, parent.Id);
        await db.SaveChangesAsync();

        async Task TickAsync()
        {
            await using var tick = Open(connection);
            await new ChatSendJob(tick, f.Provider, f.Protector, new PostgresChatSendLock(), time, f.Log).RunAsync(CancellationToken.None);
            Assert.False(f.Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, f.Log.Lines));
        }

        // The first tick sends the room's message and the parent; the reply is not due until the parent has been sent.
        await TickAsync();
        Assert.Empty(f.Provider.ThreadPosts);
        Assert.Equal(["one", "Stuck"], f.Provider.Sends.Select(s => s.Content.Title).Order(StringComparer.Ordinal).Reverse());

        await TickAsync();

        await using var read = Open(connection);
        var sentParent = await read.ChatMessages.SingleAsync(m => m.Subject == "ticket:1");
        var thread = Assert.Single(f.Provider.ThreadPosts);
        Assert.Equal((sentParent.ExternalId, "Do it"), (thread.ThreadId, thread.Content.Title));
        Assert.Equal(sentParent.Id, (await read.ChatMessages.SingleAsync(m => m.Subject == "proposal:1")).ParentId);

        // Its parent's row going leaves the reply a message of its own, which the foreign key sees to.
        await read.ChatMessages.Where(m => m.Id == sentParent.Id).ExecuteDeleteAsync();
        var reply = await read.ChatMessages.AsNoTracking().SingleAsync(m => m.Subject == "proposal:1");
        Assert.Null(reply.ParentId);
    }

    [SkippableFact]
    public async Task AMessagesFile_IsSentAfterIt_DroppedAfterADay_CountedAndTakenWithItsRoom_OnARealDatabase()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var f = await SeedAsync(db, rooms: 2);
        var rooms = await db.ChatRooms.OrderBy(r => r.Id).Select(r => r.Id).ToListAsync();
        var time = new FakeTimeProvider(Now.AddSeconds(1));
        var outbox = new ChatOutbox(db, time);
        for (var i = 0; i < 2; i++)
            await outbox.QueueToRoomAsync(
                ChatMessageKind.Report, $"report:{i}", rooms[i], ChatOutboxTests.Content($"report {i}"), default,
                ChatFile.Of($"report-{i}.pdf", [(byte)i, 7]));
        await db.SaveChangesAsync();
        f.Provider.UploadScript = call => call.ChannelId == "C1"
            ? ChatSendResult.Sent("F1")
            : ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "no");

        async Task TickAsync()
        {
            await using var tick = Open(connection);
            await new ChatSendJob(tick, f.Provider, f.Protector, new PostgresChatSendLock(), time, f.Log).RunAsync(CancellationToken.None);
            Assert.False(f.Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, f.Log.Lines));
        }

        // The changelog "one" goes first in each room, then the report and its file.
        await TickAsync();
        await TickAsync();

        Assert.Equal(["C1", "C2"], f.Provider.Uploads.Select(u => u.ChannelId).Order());
        Assert.Equal([1, 7], f.Provider.Uploads.Single(u => u.ChannelId == "C2").Bytes);
        await using (var read = Open(connection))
        {
            var left = Assert.Single(await read.ChatMessageFiles.ToListAsync());
            Assert.Equal((1, "no"), (left.Attempts, left.LastRefusal));
            var delivery = await Delivery(read, f);
            Assert.Equal((1, 0), (delivery.Waiting, delivery.Dropped));
        }

        time.Advance(ChatDelivery.DropAfter);
        await TickAsync();

        await using (var read = Open(connection))
        {
            var dropped = Assert.Single(await read.ChatMessageFiles.ToListAsync());
            Assert.Null(dropped.Bytes);
            Assert.NotNull(dropped.DroppedAt);
            // Only those two columns were written.
            Assert.Equal(("report-1.pdf", f.Workspace, 1), (dropped.FileName, dropped.WorkspaceId, dropped.Attempts));
            var delivery = await Delivery(read, f);
            Assert.Equal((0, 1), (delivery.Waiting, delivery.Dropped));

            await read.ChatRooms.Where(r => r.Id == rooms[1]).ExecuteDeleteAsync();
            Assert.Empty(await read.ChatMessageFiles.ToListAsync());
        }
    }

    private static async Task<ChatWorkspaceDeliveryDto> Delivery(HatchContext db, Fixture f)
    {
        var chat = new ChatController(
            db, f.Provider, new MeScopeTests.StubCaller(null, null, null), new FakeTimeProvider(Now), f.Protector,
            new ChatLinks(Options.Create(new HatchOptions())), RosterSeed.For(db, RosterSeed.NewAppDb()), NullLogger<ChatController>.Instance);

        return (await chat.GetDelivery(default)).Value!.Workspaces.Single();
    }

    private static ChatSendJob Job(HatchContext db, Fixture f, IChatSendLock lockbox) =>
        new(db, f.Provider, f.Protector, lockbox, new FakeTimeProvider(Now.AddSeconds(10)), f.Log);

    /// <summary>A bound workspace with a sealed token and some rooms, each holding a queued message titled "one".</summary>
    private static async Task<Fixture> SeedAsync(HatchContext db, int rooms)
    {
        var seed = new ChatOutboxSeed(db, Now);
        var project = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", project);

        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == workspace);
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(row.Provider, row.ExternalId), out var sealedToken));
        row.Token = sealedToken;
        await db.SaveChangesAsync();

        for (var i = 1; i <= rooms; i++) await seed.RoomAsync(workspace, $"C{i}", changelog: true);

        var outbox = new ChatOutbox(db, new FakeTimeProvider(Now));
        await outbox.QueueAsync(ChatMessageKind.Changelog, "issue:1", project, ChatOutboxTests.Content("one"), default);
        await db.SaveChangesAsync();

        return new Fixture(project, workspace, protector);
    }

    private sealed class Fixture(int project, int workspace, SecretProtector protector)
    {
        public int Project { get; } = project;
        public int Workspace { get; } = workspace;
        public SecretProtector Protector { get; } = protector;
        public FakeChatProvider Provider { get; } = new();
        public ChatSendJobTests.CapturingLogger Log { get; } = new();
    }

    private static async Task<string> PrepareAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        return await HatchDatabase.PrepareAsync();
    }

    private static HatchContext Open(string connection) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
}
