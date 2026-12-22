using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// What only a real Postgres holds: the readiness tables go with their room, their area and their project in
/// the database, the schema refuses a cadence of three, and saves that race on the insert leave one row. Skips
/// without one; run it with <c>make test-api-db</c>.
/// </summary>
public class ChatReadinessSchedulesDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task RemovingARoom_AnArea_OrAProject_TakesWhatHangsOffItAway()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var (workspace, a, b) = await SeedAsync(db);
        var gone = await AddRoomAsync(db, workspace, "C1");
        var kept = await AddRoomAsync(db, workspace, "C2");
        var areaA = await AddAreaAsync(db, a);
        var areaB = await AddAreaAsync(db, b);

        var controller = NewController(db);
        Assert.NotNull((await controller.PutReadinessSchedule(gone, Weekly(areaA, areaB), default)).Value);
        Assert.NotNull((await controller.PutReadinessSchedule(kept, Weekly(areaA, areaB), default)).Value);
        foreach (var room in new[] { gone, kept })
            db.ChatRoomReadinessPosts.Add(new EfHatchChatRoomReadinessPost { RoomId = room, ProjectId = b, Subject = $"readiness:{room}", ReadSince = Now, ComposedAt = Now });
        await db.SaveChangesAsync();

        // The room: its schedule, its areas and its posts.
        await using (var remove = Open(connection))
        {
            remove.ChatRooms.Remove(await remove.ChatRooms.SingleAsync(r => r.Id == gone));
            await remove.SaveChangesAsync();
        }

        await using (var read = Open(connection))
        {
            Assert.Equal([kept], await read.ChatRoomReadinessSchedules.Select(s => s.RoomId).ToListAsync());
            Assert.Equal([kept, kept], await read.ChatRoomReadinessAreas.Select(x => x.RoomId).ToListAsync());
            Assert.Equal([kept], await read.ChatRoomReadinessPosts.Select(p => p.RoomId).ToListAsync());
        }

        // The area: off every list.
        await using (var remove = Open(connection))
        {
            remove.Areas.Remove(await remove.Areas.SingleAsync(x => x.Id == areaA));
            await remove.SaveChangesAsync();
        }

        await using (var read = Open(connection))
            Assert.Equal([areaB], await read.ChatRoomReadinessAreas.Select(x => x.AreaId).ToListAsync());

        // The project: its posts go, and the schedule stays.
        await using (var remove = Open(connection))
        {
            remove.Projects.Remove(await remove.Projects.SingleAsync(p => p.Id == b));
            await remove.SaveChangesAsync();
        }

        await using (var read = Open(connection))
        {
            Assert.Empty(await read.ChatRoomReadinessPosts.ToListAsync());
            Assert.Empty(await read.ChatRoomReadinessAreas.ToListAsync());
            Assert.Single(await read.ChatRoomReadinessSchedules.ToListAsync());
        }
    }

    [SkippableFact]
    public async Task TheDatabaseRefusesACadenceOfThree()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var (workspace, _, _) = await SeedAsync(db);
        var room = await AddRoomAsync(db, workspace, "C1");
        Assert.NotNull((await NewController(db).PutReadinessSchedule(room, Weekly(), default)).Value);

        // Not through the controller, which would refuse it first: the check is the schema's own.
        await using var raw = Open(connection);
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            var bad = await raw.ChatRoomReadinessSchedules.SingleAsync();
            bad.Every = 3;
            await raw.SaveChangesAsync();
        });
    }

    [SkippableFact]
    public async Task SavesRacingOnTheInsert_LeaveOneRow_AndNoneFails()
    {
        var connection = await PrepareAsync();
        await using var db = Open(connection);
        var (workspace, a, _) = await SeedAsync(db);
        var room = await AddRoomAsync(db, workspace, "C1");
        var areas = new[] { await AddAreaAsync(db, a), await AddAreaAsync(db, a) };

        for (var round = 0; round < 5; round++)
        {
            await using (var clear = Open(connection))
            {
                clear.ChatRoomReadinessSchedules.RemoveRange(await clear.ChatRoomReadinessSchedules.ToListAsync());
                await clear.SaveChangesAsync();
            }

            var contexts = Enumerable.Range(0, 6).Select(_ => Open(connection)).ToList();
            try
            {
                var saves = contexts.Select((c, i) =>
                    Task.Run(() => NewController(c).PutReadinessSchedule(room, new ChatReadinessScheduleRequest(i % 2 == 0 ? 1 : 2, "friday", "09:00", "Europe/Berlin", "client", [areas[i % 2]]), default)));
                var results = await Task.WhenAll(saves);

                Assert.All(results, r => Assert.NotNull(r.Value));
            }
            finally
            {
                foreach (var c in contexts) await c.DisposeAsync();
            }

            await using var read = Open(connection);
            var row = await read.ChatRoomReadinessSchedules.SingleAsync();
            Assert.Equal(room, row.RoomId);
            Assert.Contains(row.Every, new[] { 1, 2 });
            Assert.InRange(await read.ChatRoomReadinessAreas.CountAsync(), 1, 2);
        }
    }

    private static ChatReadinessScheduleRequest Weekly(params long[] leaveOut) =>
        new(1, "friday", "09:00", "Europe/Berlin", "client", leaveOut);

    private static async Task<(int Workspace, int A, int B)> SeedAsync(HatchContext db)
    {
        var a = new EfHatchProject { Key = "AAA", Name = "AAA", CreatedAt = Now };
        var b = new EfHatchProject { Key = "BBB", Name = "BBB", CreatedAt = Now };
        db.Projects.AddRange(a, b);
        var acme = new EfHatchChatWorkspace { Provider = "fake", ExternalId = "TACME", Name = "Acme", Token = "sealed-token", CreatedAt = Now, UpdatedAt = Now };
        db.ChatWorkspaces.Add(acme);
        await db.SaveChangesAsync();

        db.ChatWorkspaceProjects.AddRange(
            new EfHatchChatWorkspaceProject { WorkspaceId = acme.Id, ProjectId = a.Id, CreatedAt = Now },
            new EfHatchChatWorkspaceProject { WorkspaceId = acme.Id, ProjectId = b.Id, CreatedAt = Now });
        await db.SaveChangesAsync();

        return (acme.Id, a.Id, b.Id);
    }

    private static async Task<int> AddRoomAsync(HatchContext db, int workspace, string channel)
    {
        var room = new EfHatchChatRoom { WorkspaceId = workspace, ExternalId = channel, Name = "general", AllProjects = true, CreatedAt = Now, UpdatedAt = Now };
        db.ChatRooms.Add(room);
        await db.SaveChangesAsync();

        return room.Id;
    }

    private static async Task<long> AddAreaAsync(HatchContext db, int project)
    {
        var area = new EfHatchArea { ProjectId = project, Position = await db.Areas.CountAsync(), Name = $"Area {Guid.NewGuid():N}"[..14], CreatedBy = "Root", CreatedAt = Now, UpdatedAt = Now };
        db.Areas.Add(area);
        await db.SaveChangesAsync();

        return area.Id;
    }

    private static async Task<string> PrepareAsync()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the foreign keys and the key are the database's. Run `make test-api-db`.");

        return await HatchDatabase.PrepareAsync();
    }

    private static HatchContext Open(string connection) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

    private static ChatReadinessSchedulesController NewController(HatchContext db) =>
        new(db, new StubCaller(), new FakeTimeProvider(Now), NullLogger<ChatReadinessSchedulesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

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
