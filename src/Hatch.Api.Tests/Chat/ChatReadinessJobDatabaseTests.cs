using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The half of the readiness job the database owns: that two copies of Hatch looking at one due slot post it
/// once, because each message's subject is unique to the room, the project and the slot, and that a room
/// removed takes its schedule and its remembered posts with it. Skips without a Postgres; run it with
/// <c>make test-api-db</c>.
/// </summary>
public class ChatReadinessJobDatabaseTests
{
    private static readonly DateTimeOffset Slot = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Slot.AddSeconds(5);

    [SkippableFact]
    public async Task TwoCopiesOnOneSlot_PostItOnce()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        var room = await SeedAsync(seedDb);

        // Run together, so one may find the schedule moved on and the other may lose the save; either way
        // the room hears the slot once, and neither copy calls it a failure.
        await using var first = Open(connection);
        await using var second = Open(connection);
        var log = new CapturingLogger();
        await Task.WhenAll(
            Task.Run(() => Job(first, connection, log).RunAsync(CancellationToken.None)),
            Task.Run(() => Job(second, connection, log).RunAsync(CancellationToken.None)));

        await using var read = Open(connection);
        var message = await read.ChatMessages.IgnoreQueryFilters().SingleAsync();
        Assert.Equal($"readiness:{room}:20261204T0800Z:{message.ProjectId}", message.Subject);
        Assert.Single(await read.ChatRoomReadinessPosts.ToListAsync());
        Assert.Equal(Slot.AddDays(7), (await read.ChatRoomReadinessSchedules.SingleAsync()).NextPostAt);
        Assert.DoesNotContain(log.Lines, l => l.Contains("tick failed") || l.Contains("could not be posted"));
    }

    [SkippableFact]
    public async Task TwoCopiesThatBothReadTheSlotBeforeEitherSavesIt_PostItOnce()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        var room = await SeedAsync(seedDb);

        // The second copy has read the schedule as due and queued the slot, but not saved it. The first
        // posts the slot in the meantime, so the second's save meets the unique subject and is refused,
        // which the job takes as "another copy got there first".
        await using var first = Open(connection);
        await using var second = Open(connection);
        var time = new FakeTimeProvider(Now);
        var project = await second.Projects.Select(p => p.Id).SingleAsync();
        var subject = $"readiness:{room}:20261204T0800Z:{project}";
        var stale = await second.ChatRoomReadinessSchedules.SingleAsync(s => s.RoomId == room);
        Assert.Equal(Slot, stale.NextPostAt);

        var poster = new ReadinessPoster(Opts(connection), Links(), new StubActorDirectory(), time);
        var outbox = new ChatOutbox(second, time);
        Assert.False(await outbox.KnowsAsync(ChatMessageKind.Readiness, subject, CancellationToken.None));
        var composed = await poster.ComposeAsync([project], "client", TimeZoneInfo.Utc, Slot.AddDays(-6), [], CancellationToken.None);
        var (projectId, content) = Assert.Single(composed);
        await outbox.QueueToRoomAsync(ChatMessageKind.Readiness, subject, room, content, CancellationToken.None, projectId: projectId);
        second.ChatRoomReadinessPosts.Add(new EfHatchChatRoomReadinessPost
        {
            RoomId = room, ProjectId = projectId, Subject = subject, ReadSince = Slot.AddDays(-6), ComposedAt = Now,
        });
        stale.NextPostAt = Slot.AddDays(7);

        await Job(first, connection, new CapturingLogger()).RunAsync(CancellationToken.None);

        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        await using var read = Open(connection);
        Assert.Single(await read.ChatMessages.IgnoreQueryFilters().ToListAsync());
        Assert.Single(await read.ChatRoomReadinessPosts.ToListAsync());
    }

    [SkippableFact]
    public async Task ARoomRemoved_TakesItsScheduleAndItsPosts()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        var room = await SeedAsync(seedDb);
        await Job(seedDb, connection, new CapturingLogger()).RunAsync(CancellationToken.None);
        Assert.Single(await seedDb.ChatRoomReadinessPosts.ToListAsync());

        await using var other = Open(connection);
        await other.ChatRooms.Where(r => r.Id == room).ExecuteDeleteAsync();

        await using var read = Open(connection);
        Assert.Empty(await read.ChatRoomReadinessSchedules.ToListAsync());
        Assert.Empty(await read.ChatRoomReadinessPosts.ToListAsync());
        Assert.Empty(await read.ChatMessages.IgnoreQueryFilters().ToListAsync());
    }

    private static ChatLinks Links() => new(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example.test" }));

    private static ChatReadinessJob Job(HatchContext db, string connection, ILogger<ChatReadinessJob> log)
    {
        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();

        return new ChatReadinessJob(
            db, new ReadinessPoster(Opts(connection), Links(), actors, time), new ReportPoster(db, Opts(connection), Links(), actors, time),
            new ChatOutbox(db, time),
            new ReadinessPdf(db, new StubReportPrinter(), Opts(connection), actors, time), time, log);
    }

    /// <summary>A bound workspace, a room that carries its project, an area to post, and a schedule due at <see cref="Slot"/>.</summary>
    private static async Task<int> SeedAsync(HatchContext db)
    {
        var seed = new ChatOutboxSeed(db, Slot.AddDays(-30));
        var project = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", project);
        var room = await seed.RoomAsync(workspace, "C1");

        db.Areas.Add(new EfHatchArea
        {
            ProjectId = project, Position = 0, Name = "Ingest", CreatedBy = "test", CreatedAt = Slot.AddDays(-30), UpdatedAt = Slot.AddDays(-30),
        });
        db.ChatRoomReadinessSchedules.Add(new EfHatchChatRoomReadinessSchedule
        {
            RoomId = room, Every = 1, Weekday = DayOfWeek.Friday, At = new TimeOnly(9, 0), TimeZone = "Europe/Berlin", WrittenFor = "client",
            SetBy = "Root", SetAt = Slot.AddDays(-30), NextPostAt = Slot,
        });
        await db.SaveChangesAsync();

        return room;
    }

    private sealed class CapturingLogger : ILogger<ChatReadinessJob>
    {
        private readonly object gate = new();
        private readonly List<string> lines = [];

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (gate) return [.. lines];
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (gate) lines.Add($"{formatter(state, exception)} {exception}");
        }
    }

    private static async Task<string> PrepareAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        return await HatchDatabase.PrepareAsync();
    }

    private static HatchContext Open(string connection) =>
        new(Opts(connection));

    private static DbContextOptions<HatchContext> Opts(string connection) =>
        new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options;
}
