using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Removing a workspace is one delete, and what hangs off it goes with it in
/// the database, not in controller code. These keep
/// that true on the day one is added: a foreign key to a workspace that is not
/// a cascade fails the model audit, and on a real Postgres the same is read back
/// out of the schema.
/// </summary>
public class ChatWorkspaceCascadeModelTests
{
    [Fact]
    public void EveryForeignKeyToAWorkspace_IsACascadeDelete()
    {
        var model = Model();

        var offenders = ForeignKeysTo(model, typeof(EfHatchChatWorkspace))
            .Where(fk => fk.DeleteBehavior != DeleteBehavior.Cascade)
            .Select(fk => $"{fk.DeclaringEntityType.ClrType.Name}.{string.Join(",", fk.Properties.Select(p => p.Name))} is {fk.DeleteBehavior}")
            .ToList();

        Assert.True(
            offenders.Count == 0,
            "These foreign keys to a chat workspace are not a cascade delete: " + string.Join("; ", offenders)
            + ". Removing a workspace is one DELETE; give the key OnDelete(DeleteBehavior.Cascade).");
    }

    /// <summary>The scan is not blind: pointed at another entity it finds that entity's foreign keys.</summary>
    [Fact]
    public void TheScan_FindsForeignKeysToAnEntityThatHasThem()
    {
        Assert.NotEmpty(ForeignKeysTo(Model(), typeof(EfHatchProject)));
    }

    private static IModel Model()
    {
        using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return db.Model;
    }

    private static IEnumerable<IForeignKey> ForeignKeysTo(IModel model, Type principal) =>
        model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()).Where(fk => fk.PrincipalEntityType.ClrType == principal);
}

/// <summary>The same, and the routes, on a real Postgres. Skips without one; run it with <c>make test-api-db</c>.</summary>
public class ChatWorkspaceCascadeDatabaseTests
{
    private const string AcmeToken = "xoxb-1111-acmeSecretPart";

    [SkippableFact]
    public async Task NoForeignKeyToTheWorkspaceTable_HasADeleteRuleOtherThanCascade()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);

        var rules = await db.Database.SqlQueryRaw<string>(
            """
            SELECT rc.delete_rule AS "Value"
            FROM information_schema.referential_constraints rc
            JOIN information_schema.table_constraints pk
              ON pk.constraint_schema = rc.unique_constraint_schema AND pk.constraint_name = rc.unique_constraint_name
            WHERE pk.table_schema = 'hatch' AND pk.table_name = 'ChatWorkspaces'
            """).ToListAsync();

        Assert.DoesNotContain(rules, rule => rule != "CASCADE");
    }

    [SkippableFact]
    public async Task ADeleteThroughTheController_RemovesTheRow()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        Assert.IsType<NoContentResult>(await chat.RemoveWorkspace(acme.Id, default));

        await using var read = Open(connection);
        Assert.Empty(await read.ChatWorkspaces.ToListAsync());
    }

    [SkippableFact]
    public async Task ASecondInsertOfTheSameWorkspace_IsAConflict_NotAServerError()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        Assert.NotNull((await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value);
        var again = await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default);

        Assert.IsType<ConflictObjectResult>(again.Result);
        await using var read = Open(connection);
        Assert.Single(await read.ChatWorkspaces.ToListAsync());
    }

    /// <summary>
    /// The race itself: another connect of the same workspace lands between the
    /// controller's look and its insert, so only the unique index stops it.
    /// </summary>
    [SkippableFact]
    public async Task ARacingInsert_IsCaughtFromTheUniqueIndex_AsAConflict()
    {
        var connection = await PrepareAsync();
        var rival = new RivalInserts(connection);
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).AddInterceptors(rival).Options);
        var chat = NewController(db);

        var result = await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default);

        Assert.True(rival.Fired, "the competing insert never ran, so the index was not what refused");
        Assert.IsType<ConflictObjectResult>(result.Result);
        await using var read = Open(connection);
        Assert.Single(await read.ChatWorkspaces.ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingAWorkspace_RemovesItsBindingsAndRooms_AndARoomsChosenProjects()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1", a), default)).Value!;

        Assert.IsType<NoContentResult>(await chat.RemoveWorkspace(acme.Id, default));

        await using var read = Open(connection);
        Assert.Empty(await read.ChatWorkspaces.ToListAsync());
        Assert.Empty(await read.ChatWorkspaceProjects.ToListAsync());
        Assert.Empty(await read.ChatRooms.ToListAsync());
        Assert.Empty(await read.ChatRoomProjects.Where(p => p.RoomId == room.Id).ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingAWorkspace_RemovesTheDirectMessagesOfItsLinks()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var link = new EfHatchChatLink
        {
            WorkspaceId = acme.Id, PersonId = Guid.NewGuid(), MemberId = "U1", MemberName = "U1", ConversationId = "D1",
            CreatedAt = DateTimeOffset.UtcNow, ConfirmedAt = DateTimeOffset.UtcNow,
        };
        db.ChatLinks.Add(link);
        await db.SaveChangesAsync();
        db.ChatMessages.Add(new EfHatchChatMessage
        {
            LinkId = link.Id, WorkspaceId = acme.Id, Kind = "direct", Subject = "failure:1", Content = "{}",
            QueuedAt = DateTimeOffset.UtcNow, PendingSince = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        Assert.IsType<NoContentResult>(await chat.RemoveWorkspace(acme.Id, default));

        await using var read = Open(connection);
        Assert.Empty(await read.ChatLinks.ToListAsync());
        Assert.Empty(await read.ChatMessages.IgnoreQueryFilters().ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingARoom_RemovesItsReportSchedule_ButNotTheOthers()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);
        var schedules = NewSchedules(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var gone = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default)).Value!;
        var kept = (await chat.CreateRoom(acme.Id, NewRoomRequest("C2"), default)).Value!;
        var request = new ChatReportScheduleRequest(1, "friday", "09:00", "Europe/Berlin", "client");
        Assert.NotNull((await schedules.PutReportSchedule(gone.Id, request, default)).Value);
        Assert.NotNull((await schedules.PutReportSchedule(kept.Id, request, default)).Value);

        Assert.IsType<NoContentResult>(await chat.RemoveRoom(gone.Id, default));

        await using var read = Open(connection);
        Assert.Equal([kept.Id], await read.ChatRoomReportSchedules.Select(s => s.RoomId).ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingAWorkspace_RemovesTheReportSchedulesOfItsRooms()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default)).Value!;
        Assert.NotNull((await NewSchedules(db).PutReportSchedule(room.Id, new ChatReportScheduleRequest(2, "monday", "08:00", "America/New_York", "team"), default)).Value);

        Assert.IsType<NoContentResult>(await chat.RemoveWorkspace(acme.Id, default));

        await using var read = Open(connection);
        Assert.Empty(await read.ChatRoomReportSchedules.ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingARoom_RemovesItsFlowSchedule_ButNotTheOthers_AndNotTheReportSchedule()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);
        var schedules = NewSchedules(db);
        var flow = NewFlowSchedules(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var gone = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default)).Value!;
        var kept = (await chat.CreateRoom(acme.Id, NewRoomRequest("C2"), default)).Value!;
        var request = new ChatFlowScheduleRequest(null, null, "Europe/Berlin");
        Assert.NotNull((await flow.PutFlowSchedule(gone.Id, request, default)).Value);
        Assert.NotNull((await flow.PutFlowSchedule(kept.Id, request, default)).Value);
        Assert.NotNull((await schedules.PutReportSchedule(kept.Id, new ChatReportScheduleRequest(1, "friday", "09:00", "Europe/Berlin", "client"), default)).Value);

        Assert.IsType<NoContentResult>(await chat.RemoveRoom(gone.Id, default));

        await using var read = Open(connection);
        Assert.Equal([kept.Id], await read.ChatRoomFlowSchedules.Select(s => s.RoomId).ToListAsync());
        Assert.Equal([kept.Id], await read.ChatRoomReportSchedules.Select(s => s.RoomId).ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingAWorkspace_RemovesTheFlowSchedulesOfItsRooms()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default)).Value!;
        Assert.NotNull((await NewFlowSchedules(db).PutFlowSchedule(room.Id, new ChatFlowScheduleRequest(6, "07:30", "America/New_York"), default)).Value);

        Assert.IsType<NoContentResult>(await chat.RemoveWorkspace(acme.Id, default));

        await using var read = Open(connection);
        Assert.Empty(await read.ChatRoomFlowSchedules.ToListAsync());
    }

    [SkippableFact]
    public async Task TheDatabaseRefusesAFlowCadenceOfFive()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default)).Value!;
        Assert.NotNull((await NewFlowSchedules(db).PutFlowSchedule(room.Id, new ChatFlowScheduleRequest(8, "06:00", "Europe/Berlin"), default)).Value);

        // Not through the controller, which would refuse it first: the check is the schema's own.
        await using var raw = Open(connection);
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            var bad = await raw.ChatRoomFlowSchedules.SingleAsync();
            bad.EveryHours = 5;
            await raw.SaveChangesAsync();
        });
    }

    [SkippableFact]
    public async Task AScheduleIsSavedAndReplacedInPlace_OnePerRoom_AndTheDatabaseRefusesACadenceOfThree()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);
        var schedules = NewSchedules(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1"), default)).Value!;

        Assert.NotNull((await schedules.PutReportSchedule(room.Id, new ChatReportScheduleRequest(1, "friday", "09:00", "Europe/Berlin", "client"), default)).Value);
        var replaced = (await schedules.PutReportSchedule(room.Id, new ChatReportScheduleRequest(4, "tuesday", "07:45", "America/New_York", "team"), default)).Value!;

        Assert.Equal(4, replaced.Schedule!.Every);
        await using var read = Open(connection);
        var row = await read.ChatRoomReportSchedules.SingleAsync();
        Assert.Equal((4, DayOfWeek.Tuesday, new TimeOnly(7, 45), "America/New_York", "team"), (row.Every, row.Weekday, row.At, row.TimeZone, row.WrittenFor));
        Assert.Equal(TimeSpan.Zero, row.NextPostAt.Offset);

        // Not through the controller, which would refuse it first: the check is the schema's own.
        await using var raw = Open(connection);
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            var bad = await raw.ChatRoomReportSchedules.SingleAsync();
            bad.Every = 3;
            await raw.SaveChangesAsync();
        });
    }

    [SkippableFact]
    public async Task RemovingAProject_RemovesItsBindingsAndChosenRows_AndLeavesTheRoomAndWorkspace()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1", a), default)).Value!;

        db.Projects.Remove(await db.Projects.SingleAsync(p => p.Id == a));
        await db.SaveChangesAsync();

        await using var read = Open(connection);
        Assert.Empty(await read.ChatWorkspaceProjects.ToListAsync());
        Assert.Empty(await read.ChatRoomProjects.Where(p => p.RoomId == room.Id).ToListAsync());
        Assert.NotNull(await read.ChatWorkspaces.SingleOrDefaultAsync(w => w.Id == acme.Id));
        Assert.NotNull(await read.ChatRooms.SingleOrDefaultAsync(r => r.Id == room.Id));
    }

    [SkippableFact]
    public async Task UnbindingAProjectFromTheWorkspace_RemovesItFromTheRoomThatChoseIt()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var chat = NewController(db);

        var acme = (await chat.ConnectWorkspace(new ChatTokenRequest(AcmeToken), default)).Value!;
        var a = await AddProjectAsync(db, "AAA");
        var b = await AddProjectAsync(db, "BBB");
        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([a, b]), default)).Value);
        var room = (await chat.CreateRoom(acme.Id, NewRoomRequest("C1", a, b), default)).Value!;

        Assert.NotNull((await chat.PutProjects(acme.Id, new ChatProjectsRequest([b]), default)).Value);

        await using var read = Open(connection);
        Assert.Equal([b], await read.ChatRoomProjects.Where(p => p.RoomId == room.Id).Select(p => p.ProjectId).ToListAsync());
    }

    private static async Task<int> AddProjectAsync(HatchContext db, string key)
    {
        var project = new EfHatchProject { Key = key, Name = key, CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private static ChatRoomCreateRequest NewRoomRequest(string channelId, params int[] projectIds) =>
        new(channelId, "general", Changelog: false, Questions: false, Problems: false, UnownedProblems: false,
            AllProjects: projectIds.Length == 0, ProjectIds: projectIds.Length == 0 ? null : projectIds);

    private static async Task<string> PrepareAsync()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the foreign keys and the unique index are the database's. Run `make test-api-db`.");

        return await HatchDatabase.PrepareAsync();
    }

    private static HatchContext Open(string connection) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

    private static readonly SecretProtector Protector = new(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));

    private static ChatController NewController(HatchContext db) =>
        new(db, new AcmeProvider(), new StubCaller(), new FakeTimeProvider(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero)), Protector,
            new ChatLinks(Microsoft.Extensions.Options.Options.Create(new HatchOptions())),
            global::Hatch.Api.Tests.Chat.RosterSeed.For(db, global::Hatch.Api.Tests.Chat.RosterSeed.NewAppDb()), NullLogger<ChatController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static ChatFlowSchedulesController NewFlowSchedules(HatchContext db) =>
        new(db, new StubCaller(), new FakeTimeProvider(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero)), NullLogger<ChatFlowSchedulesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static ChatReportSchedulesController NewSchedules(HatchContext db)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero));

        // The post-now route reads through a context of its own; these tests never post one.
        return new ChatReportSchedulesController(
            db, new StubCaller(), time, new ChatOutbox(db, time),
            new ReportPoster(
                db, new DbContextOptionsBuilder<HatchContext>().Options, new ChatLinks(Microsoft.Extensions.Options.Options.Create(new HatchOptions())),
                new global::Hatch.Api.Tests.Hatch.StubActorDirectory(), time),
            new global::Hatch.Api.Services.Printing.ReportPdf(
                db, new global::Hatch.Api.Tests.Chat.StubReportPrinter(), new DbContextOptionsBuilder<HatchContext>().Options,
                new global::Hatch.Api.Tests.Hatch.StubActorDirectory(), time),
            NullLogger<ChatReportSchedulesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private sealed class AcmeProvider : IChatProvider
    {
        public string Name => "fake";

        public string Manifest() => "{}";

        public Task<ChatTokenCheck> CheckTokenAsync(string token, CancellationToken ct) =>
            Task.FromResult(ChatTokenCheck.Workspace("TACME", "Acme"));

        public Task<ChatAppTokenCheck> CheckAppTokenAsync(string appToken, CancellationToken ct) =>
            Task.FromResult(ChatAppTokenCheck.Accepted());

        public Task<ChatChannelList> ListChannelsAsync(string token, CancellationToken ct) =>
            Task.FromResult(ChatChannelList.Of([]));

        public Task<ChatMemberFound> FindMemberByEmailAsync(string token, string email, CancellationToken ct) =>
            Task.FromResult(ChatMemberFound.Of(null));

        public Task<ChatMemberList> ListMembersAsync(string token, CancellationToken ct) =>
            Task.FromResult(ChatMemberList.Of([]));

        public Task<ChatConversationOpened> OpenDirectMessageAsync(string token, string memberId, CancellationToken ct) =>
            Task.FromResult(ChatConversationOpened.Of("D1"));

        public Task<ChatPostResult> PostMessageAsync(string token, string channelId, string text, CancellationToken ct) =>
            Task.FromResult(ChatPostResult.Delivered());

        public Task<ChatSendResult> PostAsync(string token, string channelId, ChatMessageContent content, CancellationToken ct) =>
            Task.FromResult(ChatSendResult.Sent("ts-1"));

        public Task<ChatSendResult> UpdateAsync(string token, string channelId, string messageId, ChatMessageContent content, CancellationToken ct) =>
            Task.FromResult(ChatSendResult.Sent(messageId));

        public Task<ChatSendResult> UploadFileAsync(string token, string channelId, string fileName, byte[] bytes, CancellationToken ct) =>
            Task.FromResult(ChatSendResult.Sent("F1"));

        public Task<ChatSendResult> ReplyAsync(string replyUrl, ChatMessageContent content, CancellationToken ct, bool replaceOriginal = false) =>
            throw new NotSupportedException();

        public async Task<ChatListenEnd> ListenAsync(
            string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, CancellationToken ct)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
            }

            return ChatListenEnd.Stopped();
        }
    }

    /// <summary>Inserts the same workspace through a connection of its own, once, just before the first save lands.</summary>
    private sealed class RivalInserts(string connection) : SaveChangesInterceptor
    {
        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Fired) return result;
            Fired = true;

            await using var other = Open(connection);
            var now = DateTimeOffset.UtcNow;
            other.ChatWorkspaces.Add(new EfHatchChatWorkspace
            {
                Provider = "fake", ExternalId = "TACME", Name = "Acme", Token = Protector.TrySeal(AcmeToken, SecretStores.ChatWorkspace("fake", "TACME"), out var sealedToken) ? sealedToken : "", CreatedAt = now, UpdatedAt = now,
            });
            await other.SaveChangesAsync(ct);

            return result;
        }
    }

    private sealed class StubCaller : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult("Root");
    }
}
