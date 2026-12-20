using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The job that posts a room's flow report on its schedule (HA-3755): that a due schedule gives one message
/// with its picture and moves on to the next slot, that a late or missed post goes out once at the next
/// slot after now, that the subject is unique to the room and the slot, that only the daily slot's picture
/// carries the week chart, that a quiet board or a room with no project queues nothing but still moves on,
/// that a tick draws at most a few pictures and the rest wait for the next, that a schedule saved or
/// removed while its picture was drawing is not posted over, and that a schedule that fails is logged and
/// stops no other. The arithmetic of a slot is <see cref="FlowScheduleClockTests"/>'s; this sets the clock,
/// never reads it.
/// </summary>
public class ChatFlowJobTests
{
    private const string Origin = "https://hatch.example.test";

    // Every 8 hours from 09:00 in Berlin, in winter (+1): 09:00, 17:00, then 01:00 the next day - the daily
    // post is the one at 09:00. After the goose harness's own clock, which starts on 17 December.
    private static readonly DateTimeOffset Slot1 = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Slot2 = new(2026, 12, 25, 16, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Slot3 = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Slot4 = new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);

    private sealed class World
    {
        public required GooseStuckCheckTests.Harness G { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int WorkspaceId { get; init; }
        public CapturingLogger Log { get; } = new();
        public StubReportPrinter Printer { get; } = new();
        public ChatFlowJob Job => JobOn(Db);

        public HatchContext Db => G.Db;

        public DateTimeOffset Now => G.Time.GetUtcNow();

        private int number;

        public ReportPoster Poster(HatchContext db) =>
            new(db, G.DbOptions, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin })), new StubActorDirectory(), G.Time);

        public IServiceScopeFactory Scopes()
        {
            var services = new ServiceCollection();
            services.AddScoped<RequestScope>();
            services.AddScoped(sp => new HatchContext(G.DbOptions, sp.GetRequiredService<RequestScope>()));
            services.AddScoped(sp => G.NewStuckList(sp.GetRequiredService<HatchContext>()));

            return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        }

        public FlowPoster Flow() =>
            new(G.DbOptions, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin })), Scopes(),
                Options.Create(new HatchOptions { GooseStuckMinutes = 60 }));

        public ChatFlowJob JobOn(HatchContext db) => new(
            db, Poster(db), Flow(), new FlowChartFile(G.DbOptions, Printer), new ChatOutbox(db, G.Time), G.Time, Log);

        public Task<List<EfHatchChatMessageFile>> FilesAsync() =>
            Db.ChatMessageFiles.AsNoTracking().OrderBy(f => f.MessageId).ToListAsync();

        public Task<int> RoomAsync(string channel = "general", bool allProjects = true, int[]? chosen = null) =>
            Seed.RoomAsync(WorkspaceId, channel, false, false, false, false, allProjects, chosen);

        /// <summary>A schedule stored as the controller would, but due when the test says.</summary>
        public async Task ScheduleAsync(
            int room, DateTimeOffset nextPostAt, int everyHours = 8, string zone = "Europe/Berlin", DateTimeOffset? setAt = null)
        {
            Db.ChatRoomFlowSchedules.Add(new EfHatchChatRoomFlowSchedule
            {
                RoomId = room, EveryHours = everyHours, StartsAt = new TimeOnly(9, 0), TimeZone = zone,
                SetBy = "Root", SetAt = setAt ?? Now, NextPostAt = nextPostAt,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue moved into a column at <paramref name="at"/>, so the board is not quiet there.</summary>
        public async Task<EfHatchIssue> MovedAsync(DateTimeOffset at)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = G.ProjectId, Number = ++number, Type = "task", Title = "moved", Description = "",
                StatusId = G.InProgress, Rank = number, CreatedBy = "test", CreatedAt = at.AddDays(-5), UpdatedAt = at,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            Db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "test", Kind = EfHatchIssueEvent.StatusChanged, At = at });
            await Db.SaveChangesAsync();

            return issue;
        }

        /// <summary>One tick at <paramref name="at"/>. A tick that failed is a test failure.</summary>
        public async Task TickAtAsync(DateTimeOffset at)
        {
            G.Time.SetUtcNow(at);
            await Job.RunAsync(CancellationToken.None);
            Assert.False(Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, Log.Lines));
        }

        public async Task<List<EfHatchChatMessage>> FlowsAsync() =>
            await Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().Where(m => m.Kind == "flow").OrderBy(m => m.Id).ToListAsync();

        public async Task<DateTimeOffset> NextPostAtAsync(int room) =>
            (await Db.ChatRoomFlowSchedules.AsNoTracking().SingleAsync(s => s.RoomId == room)).NextPostAt;
    }

    private static async Task<World> NewAsync()
    {
        var g = new GooseStuckCheckTests.Harness();
        var seed = new ChatOutboxSeed(g.Db, g.Time.GetUtcNow());
        var workspace = await seed.WorkspaceAsync("TACME", g.ProjectId);

        return new World { G = g, Seed = seed, WorkspaceId = workspace };
    }

    private static string SubjectOf(int room, DateTimeOffset slot) => $"flow:{room}:{slot:yyyyMMdd'T'HHmm'Z'}";

    // ---- When it posts ----

    [Fact]
    public async Task ADueSchedule_QueuesOneFlowMessage_WithThePicture_AndMovesOnToTheNextSlot()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        await w.TickAtAsync(Slot1.AddSeconds(30));

        var message = Assert.Single(await w.FlowsAsync());
        Assert.Equal(SubjectOf(room, Slot1), message.Subject);
        Assert.Equal(room, message.RoomId);
        Assert.Null(message.ProjectId);
        Assert.Equal(1, message.Revision);
        Assert.Equal(0, message.SentRevision);

        var file = Assert.Single(await w.FilesAsync());
        Assert.Equal(message.Id, file.MessageId);
        Assert.Equal(StubReportPrinter.Png, file.Bytes);

        Assert.Equal(Slot2, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task AScheduleThatIsNotDue_GivesNothing_AndIsLeftAlone()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        await w.TickAtAsync(Slot1.AddSeconds(-1));

        Assert.Empty(await w.FlowsAsync());
        Assert.Equal(Slot1, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task TheSameSlotTwice_IsOneMessage()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        await w.TickAtAsync(Slot1.AddSeconds(5));
        await w.TickAtAsync(Slot1.AddSeconds(10));
        await w.TickAtAsync(Slot1.AddHours(4));

        Assert.Single(await w.FlowsAsync());
        Assert.Single(await w.Db.ChatSubjects.Where(s => s.Kind == "flow").ToListAsync());
    }

    [Fact]
    public async Task ASlotAlreadyPosted_OnlyMovesOn_AndPostsNothingMore()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);
        await new ChatOutbox(w.Db, w.G.Time).QueueToRoomAsync(
            ChatMessageKind.Flow, SubjectOf(room, Slot1), room, ChatOutboxTests.Content("already"), default);
        await w.Db.SaveChangesAsync();

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Equal("already", ChatMessageContent.Read(Assert.Single(await w.FlowsAsync()).Content)!.Title);
        Assert.Equal(Slot2, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task APostAnHourLate_GoesOutOnce_AtTheNextSlotAfterNow()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        await w.TickAtAsync(Slot1.AddHours(1));

        var message = Assert.Single(await w.FlowsAsync());
        Assert.Equal(SubjectOf(room, Slot1), message.Subject);
        Assert.Equal(Slot2, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task HatchDownForThreeSlots_PostsOnce_OnReturn()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        // Down through the 17:00 and the next day's 01:00 slots; back before the 09:00 after that.
        await w.TickAtAsync(new DateTimeOffset(2026, 12, 26, 5, 0, 0, TimeSpan.Zero));

        var message = Assert.Single(await w.FlowsAsync());
        Assert.Equal(SubjectOf(room, Slot1), message.Subject);
        Assert.Equal(Slot4, await w.NextPostAtAsync(room));

        await w.TickAtAsync(new DateTimeOffset(2026, 12, 26, 5, 1, 0, TimeSpan.Zero));
        Assert.Single(await w.FlowsAsync());
    }

    // ---- The charts ----

    [Fact]
    public async Task OnlyTheDailySlot_HasTheWeekChart()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        await w.TickAtAsync(Slot1.AddSeconds(5));
        await w.TickAtAsync(Slot2.AddSeconds(5));

        var pictures = w.Printer.HandedPictures;
        Assert.Equal(2, pictures.Count);
        Assert.Equal(["Last 4 hours", "Last 2 days", "Last 7 days"], Assert.IsType<PrintedFlow>(pictures[0].Job.Data).Charts.Select(c => c.Title));
        Assert.Equal(["Last 4 hours", "Last 2 days"], Assert.IsType<PrintedFlow>(pictures[1].Job.Data).Charts.Select(c => c.Title));
    }

    [Fact]
    public async Task APictureThatCannotBeDrawn_StillQueuesTheMessage_WithTheSentence()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);
        w.Printer.Sentence = "no browser is installed";

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Single(await w.FlowsAsync());
        var file = Assert.Single(await w.FilesAsync());
        Assert.Null(file.Bytes);
        Assert.Equal("the charts could not be drawn: no browser is installed", file.LastRefusal);
        Assert.Equal(Slot2, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ATickDrawsAtMostFivePictures_AndTheRestWaitForTheNextTick()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var rooms = new List<int>();
        for (var i = 0; i < ChatFlowJob.MaxPicturesPerTick + 2; i++)
        {
            rooms.Add(await w.RoomAsync($"room-{i}"));
            await w.ScheduleAsync(rooms[i], Slot1.AddSeconds(i));
        }

        await w.TickAtAsync(Slot1.AddMinutes(1));

        Assert.Equal(5, ChatFlowJob.MaxPicturesPerTick);
        Assert.Equal(5, w.Printer.HandedPictures.Count);
        Assert.Equal(5, (await w.FlowsAsync()).Count);
        // Left as they were, so still due.
        Assert.Equal(Slot1.AddSeconds(5), await w.NextPostAtAsync(rooms[5]));
        Assert.Equal(Slot1.AddSeconds(6), await w.NextPostAtAsync(rooms[6]));

        // The same job again: the count is a tick's, not the job's.
        var job = w.Job;
        await job.RunAsync(CancellationToken.None);

        Assert.Equal(7, w.Printer.HandedPictures.Count);
        Assert.Equal(7, (await w.FlowsAsync()).Count);
        Assert.Equal(Slot2, await w.NextPostAtAsync(rooms[6]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AScheduleSavedOrRemovedWhileItsPictureWasDrawing_IsLeftAsTheAdminLeftIt(bool removed)
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);
        w.Printer.While = async () =>
        {
            await using var admin = new HatchContext(w.G.DbOptions);
            var row = await admin.ChatRoomFlowSchedules.SingleAsync(s => s.RoomId == room);
            if (removed)
            {
                admin.ChatRoomFlowSchedules.Remove(row);
            }
            else
            {
                row.SetAt = Slot1;
                row.NextPostAt = Slot3;
            }

            await admin.SaveChangesAsync();
        };

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Empty(await w.FlowsAsync());
        Assert.Empty(await w.FilesAsync());
        if (removed) Assert.Empty(await w.Db.ChatRoomFlowSchedules.AsNoTracking().ToListAsync());
        else Assert.Equal(Slot3, await w.NextPostAtAsync(room));
    }

    // ---- When there is nothing to say ----

    [Fact]
    public async Task AQuietBoard_QueuesNothing_AndMovesOn()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Slot1);

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Empty(await w.FlowsAsync());
        Assert.Empty(w.Printer.HandedPictures);
        Assert.Equal(Slot2, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ARoomThatCarriesNoProject_QueuesNothing_AndMovesOn()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var none = await w.RoomAsync("none", allProjects: false);
        await w.ScheduleAsync(none, Slot1);

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Empty(await w.FlowsAsync());
        Assert.Empty(w.Printer.HandedPictures);
        Assert.Equal(Slot2, await w.NextPostAtAsync(none));
    }

    // ---- When something is wrong ----

    [Fact]
    public async Task AJobThatFindsNothingToDo_DoesNotThrow()
    {
        var w = await NewAsync();

        await w.TickAtAsync(Slot1);

        Assert.Empty(await w.FlowsAsync());
    }

    [Fact]
    public async Task OneScheduleThatFails_IsLogged_AndTheOthersStillPost()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var broken = await w.RoomAsync("broken");
        var fine = await w.RoomAsync("fine");
        // EveryHours is checked to be 1, 2, 3, 4, 6, 8, 12 or 24 in the database; the in-memory one has no such check.
        await w.ScheduleAsync(broken, Slot1, everyHours: 0);
        await w.ScheduleAsync(fine, Slot1.AddSeconds(1));

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Equal(fine, Assert.Single(await w.FlowsAsync()).RoomId);
        Assert.Contains(w.Log.Lines, l => l.Contains($"Chat room {broken} flow report could not be posted"));
        Assert.Equal(Slot1, await w.NextPostAtAsync(broken));
    }

    [Fact]
    public async Task AZoneTheHostDoesNotKnow_IsSkippedWithAWarning_AndTheOthersStillPost()
    {
        var w = await NewAsync();
        await w.MovedAsync(Slot1.AddHours(-1));
        var lost = await w.RoomAsync("lost");
        var fine = await w.RoomAsync("fine");
        await w.ScheduleAsync(lost, Slot1, zone: "Mars/Olympus_Mons");
        await w.ScheduleAsync(fine, Slot1.AddSeconds(1));

        await w.TickAtAsync(Slot1.AddSeconds(5));

        Assert.Equal(fine, Assert.Single(await w.FlowsAsync()).RoomId);
        Assert.Contains(w.Log.Lines, l => l.Contains($"Chat room {lost} flow schedule names a time zone"));
        Assert.Equal(Slot1, await w.NextPostAtAsync(lost));
    }

    private sealed class CapturingLogger : ILogger<ChatFlowJob>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }
}
