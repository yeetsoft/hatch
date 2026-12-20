using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The half of the flow job the database owns: that two copies of Hatch looking at one due slot post it
/// once, because the subject is unique to the room and the slot. Skips without a Postgres; run it with
/// <c>make test-api-db</c>.
/// </summary>
public class ChatFlowJobDatabaseTests
{
    private static readonly DateTimeOffset Slot = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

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
        Assert.Equal($"flow:{room}:20261225T0800Z", message.Subject);
        // Every 8 hours from 09:00 in Berlin, in winter: the next slot is 17:00, 16:00Z.
        Assert.Equal(Slot.AddHours(8), (await read.ChatRoomFlowSchedules.SingleAsync()).NextPostAt);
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
        var time = new FakeTimeProvider(Slot.AddSeconds(5));
        var subject = $"flow:{room}:20261225T0800Z";
        var stale = await second.ChatRoomFlowSchedules.SingleAsync(s => s.RoomId == room);
        Assert.Equal(Slot, stale.NextPostAt);

        var outbox = new ChatOutbox(second, time);
        Assert.False(await outbox.KnowsAsync(ChatMessageKind.Flow, subject, CancellationToken.None));
        await outbox.QueueToRoomAsync(ChatMessageKind.Flow, subject, room, ChatOutboxTests.Content("already"), CancellationToken.None);
        stale.NextPostAt = Slot.AddHours(8);

        await Job(first, connection, new CapturingLogger()).RunAsync(CancellationToken.None);

        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        await using var read = Open(connection);
        Assert.Single(await read.ChatMessages.IgnoreQueryFilters().ToListAsync());
    }

    private static ChatLinks Links() => new(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example.test" }));

    private static IServiceScopeFactory NoScopes() => new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    private static ChatFlowJob Job(HatchContext db, string connection, ILogger<ChatFlowJob> log)
    {
        var time = new FakeTimeProvider(Slot.AddSeconds(5));
        var poster = new ReportPoster(db, Opts(connection), Links(), new StubActorDirectory(), time);
        // The goose is off, so ComposeAsync never reaches the scope factory.
        var flow = new FlowPoster(Opts(connection), Links(), NoScopes(), Options.Create(new HatchOptions { GooseStuckMinutes = 0 }));
        var charts = new FlowChartFile(Opts(connection), new StubReportPrinter());

        return new ChatFlowJob(db, poster, flow, charts, new ChatOutbox(db, time), time, log);
    }

    /// <summary>A bound workspace, a room that carries its project, a moved ticket, and a schedule due at <see cref="Slot"/>.</summary>
    private static async Task<int> SeedAsync(HatchContext db)
    {
        var seed = new ChatOutboxSeed(db, Slot.AddDays(-30));
        var project = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", project);
        var room = await seed.RoomAsync(workspace, "C1");

        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        db.Statuses.Add(doing);
        await db.SaveChangesAsync();
        var issue = new EfHatchIssue
        {
            ProjectId = project, Number = 1, Type = "task", Title = "moved", Description = "", StatusId = doing.Id, Rank = 1,
            CreatedBy = "operator", CreatedAt = Slot.AddDays(-10), UpdatedAt = Slot.AddHours(-1),
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "test", Kind = EfHatchIssueEvent.StatusChanged, At = Slot.AddHours(-1) });
        db.ChatRoomFlowSchedules.Add(new EfHatchChatRoomFlowSchedule
        {
            RoomId = room, EveryHours = 8, StartsAt = new TimeOnly(9, 0), TimeZone = "Europe/Berlin",
            SetBy = "Root", SetAt = Slot.AddDays(-30), NextPostAt = Slot,
        });
        await db.SaveChangesAsync();

        return room;
    }

    private sealed class CapturingLogger : ILogger<ChatFlowJob>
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
