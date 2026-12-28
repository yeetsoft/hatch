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
/// The job that posts a room's readiness on its day (HA-3835): that a due schedule gives one message and one
/// remembered post for each project with an area to post, and one that is not due gives none; that a late
/// post goes out once and the next is the next slot after now; that a post the sender dropped loses the room
/// no period; that a room that carries nothing still moves on; that a schedule saved or removed while the
/// job composes is neither posted from the old read nor saved over; and that one that fails stops no other.
/// The clock is set, never read: <see cref="ReportScheduleClockTests"/> has the arithmetic.
/// </summary>
public class ChatReadinessJobTests
{
    private static readonly DateTimeOffset Seeded = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private const string Origin = "https://hatch.example.test";

    // Friday 09:00 in Berlin, in winter: 08:00Z. Fridays after it are a week apart.
    private static readonly DateTimeOffset Friday4Dec = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday11Dec = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday18Dec = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday25Dec = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A clock that does something the first time the poster asks it the time, which is while the job is
    /// composing: an admin's save landing in the middle of a read.
    /// </summary>
    private sealed class HookTime(TimeProvider inner) : TimeProvider
    {
        public Func<Task>? OnRead { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            var hook = OnRead;
            OnRead = null;
            hook?.Invoke().GetAwaiter().GetResult();

            return inner.GetUtcNow();
        }
    }

    private sealed class World
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int WorkspaceId { get; init; }
        public required int Aer { get; init; }
        public required int Ops { get; init; }
        public HookTime Hook => hook ??= new HookTime(Time);
        public CapturingLogger Log { get; } = new();
        public StubReportPrinter Printer { get; } = new();

        private HookTime? hook;

        public ChatReadinessJob Job
        {
            get
            {
                var links = new ChatLinks(Microsoft.Extensions.Options.Options.Create(new HatchOptions { PublicBaseUrl = Origin }));
                var actors = new StubActorDirectory();

                return new ChatReadinessJob(
                    Db, new ReadinessPoster(Options, links, actors, Hook), new ReportPoster(Db, Options, links, actors, Time),
                    new ChatOutbox(Db, Time), new ReadinessPdf(Db, Printer, Options, actors, Time), Time, Log);
            }
        }

        public Task<int> RoomAsync(string channel = "general", bool allProjects = true, int[]? chosen = null) =>
            Seed.RoomAsync(WorkspaceId, channel, false, false, false, false, allProjects, chosen);

        public async Task<long> AreaAsync(int project, string name, long? parent = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = project, ParentId = parent, Position = await Db.Areas.IgnoreQueryFilters().CountAsync(),
                Name = name, CreatedBy = "test", CreatedAt = Seeded, UpdatedAt = Seeded,
            };
            Db.Areas.Add(area);
            await Db.SaveChangesAsync();

            return area.Id;
        }

        public async Task LeaveOutAsync(int room, params long[] areas)
        {
            Db.ChatRoomReadinessAreas.AddRange(areas.Select(a => new EfHatchChatRoomReadinessArea { RoomId = room, AreaId = a }));
            await Db.SaveChangesAsync();
        }

        /// <summary>A schedule stored as the controller would, but due when the test says.</summary>
        public async Task ScheduleAsync(
            int room, DateTimeOffset nextPostAt, int every = 1, string zone = "Europe/Berlin", string writtenFor = "client",
            bool attachPdf = false)
        {
            Db.ChatRoomReadinessSchedules.Add(new EfHatchChatRoomReadinessSchedule
            {
                RoomId = room, Every = every, Weekday = DayOfWeek.Friday, At = new TimeOnly(9, 0), TimeZone = zone, WrittenFor = writtenFor,
                AttachPdf = attachPdf, SetBy = "Root", SetAt = Seeded, NextPostAt = nextPostAt,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>One tick at <paramref name="at"/>. A tick that failed is a test failure.</summary>
        public async Task TickAtAsync(DateTimeOffset at)
        {
            Time.SetUtcNow(at);
            await Job.RunAsync(CancellationToken.None);
            Assert.False(Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, Log.Lines));
        }

        public async Task<List<EfHatchChatMessage>> MessagesAsync() =>
            await Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().Where(m => m.Kind == "readiness").OrderBy(m => m.Id).ToListAsync();

        public Task<List<EfHatchChatMessageFile>> FilesAsync() =>
            Db.ChatMessageFiles.AsNoTracking().OrderBy(f => f.MessageId).ToListAsync();

        public async Task<List<EfHatchChatRoomReadinessPost>> PostsAsync() =>
            await Db.ChatRoomReadinessPosts.AsNoTracking().OrderBy(p => p.Id).ToListAsync();

        public async Task<DateTimeOffset> NextPostAtAsync(int room) =>
            (await Db.ChatRoomReadinessSchedules.AsNoTracking().SingleAsync(s => s.RoomId == room)).NextPostAt;

        /// <summary>What the sender does with a post it delivered: the revision sent is the revision queued.</summary>
        public async Task MarkSentAsync(string subject)
        {
            var row = await Db.ChatMessages.IgnoreQueryFilters().SingleAsync(m => m.Subject == subject);
            row.SentRevision = row.Revision;
            await Db.SaveChangesAsync();
        }

        public async Task MarkDroppedAsync(string subject)
        {
            var row = await Db.ChatMessages.IgnoreQueryFilters().SingleAsync(m => m.Subject == subject);
            row.DroppedAt = Time.GetUtcNow();
            await Db.SaveChangesAsync();
        }
    }

    /// <summary>A workspace bound to two projects, with no area in either. OPS is made first, so key order is not id order.</summary>
    private static async Task<World> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var seed = new ChatOutboxSeed(db, Seeded);
        var ops = await seed.ProjectAsync("OPS");
        var aer = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", aer, ops);

        return new World { Db = db, Options = options, Time = new FakeTimeProvider(Seeded.AddMonths(-3)), Seed = seed, WorkspaceId = workspace, Aer = aer, Ops = ops };
    }

    /// <summary>A world with one area in each project, so each has something to post.</summary>
    private static async Task<(World W, long Ingest, long Alerts)> WithAreasAsync()
    {
        var w = await NewAsync();

        return (w, await w.AreaAsync(w.Aer, "Ingest"), await w.AreaAsync(w.Ops, "Alerts"));
    }

    private static string SubjectOf(int room, DateTimeOffset slot, int project) =>
        $"readiness:{room}:{slot:yyyyMMdd'T'HHmm'Z'}:{project}";

    // ---- When it posts ----

    [Fact]
    public async Task ADueSchedule_QueuesOneMessagePerProject_RemembersEach_AndMovesOn()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, writtenFor: "team");

        await w.TickAtAsync(Friday4Dec.AddSeconds(30).AddTicks(1234));

        // Key order: AER, then OPS, though OPS has the lower id.
        var messages = await w.MessagesAsync();
        Assert.Equal([SubjectOf(room, Friday4Dec, w.Aer), SubjectOf(room, Friday4Dec, w.Ops)], messages.Select(m => m.Subject));
        Assert.All(messages, m =>
        {
            Assert.Equal(room, m.RoomId);
            Assert.Equal(1, m.Revision);
            Assert.Equal(0, m.SentRevision);
        });
        Assert.Equal([w.Aer, w.Ops], messages.Select(m => m.ProjectId!.Value));

        // One remembered post for each, sharing the instant composed, which is now cut to the second. What it
        // read from is midnight in Berlin (+1) on the Saturday before.
        var posts = await w.PostsAsync();
        Assert.Equal(messages.Select(m => m.Subject), posts.Select(p => p.Subject));
        Assert.Equal([w.Aer, w.Ops], posts.Select(p => p.ProjectId));
        Assert.All(posts, p =>
        {
            Assert.Equal(room, p.RoomId);
            Assert.Equal(Friday4Dec.AddSeconds(30), p.ComposedAt);
            Assert.Equal(new DateTimeOffset(2026, 11, 27, 23, 0, 0, TimeSpan.Zero), p.ReadSince);
        });

        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task AScheduleThatIsNotDue_GivesNothing_AndIsLeftAlone()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(-1));

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday4Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task TheSameSlotTwice_IsOneMessagePerProject()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));
        await w.TickAtAsync(Friday4Dec.AddSeconds(65));
        await w.TickAtAsync(Friday4Dec.AddMinutes(30));

        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Equal(2, (await w.PostsAsync()).Count);
        Assert.Equal(2, await w.Db.ChatSubjects.CountAsync(s => s.Kind == "readiness"));
    }

    [Fact]
    public async Task ASlotAnotherCopyAlreadyPosted_OnlyMovesOn_AndEditsNothingSent()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        await new ChatOutbox(w.Db, w.Time).QueueToRoomAsync(
            ChatMessageKind.Readiness, SubjectOf(room, Friday4Dec, w.Aer), room, ChatOutboxTests.Content("already"), default, projectId: w.Aer);
        await w.Db.SaveChangesAsync();

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        var only = Assert.Single(await w.MessagesAsync());
        Assert.Equal("already", ChatMessageContent.Read(only.Content)!.Title);
        Assert.Equal(1, only.Revision);
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ThreeSlotsMissed_GiveOnePost_AndTheNextIsTheNextSlotAfterNow()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        // Hatch was down for the 4th, 11th and 18th; it is back on the Tuesday after.
        await w.TickAtAsync(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));

        Assert.All(await w.MessagesAsync(), m => Assert.Contains($":20261204T0800Z:", m.Subject));
        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Equal(Friday25Dec, await w.NextPostAtAsync(room));

        await w.TickAtAsync(new DateTimeOffset(2026, 12, 22, 10, 1, 0, TimeSpan.Zero));
        Assert.Equal(2, (await w.MessagesAsync()).Count);
    }

    [Fact]
    public async Task EveryTwoWeeks_AfterMissedSlots_TheNextIsAFortnightOn_NotTheNextFriday()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, every: 2);

        // The slots are the 4th, the 18th and 1 January. The 25th is not one of them.
        await w.TickAtAsync(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));

        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero), await w.NextPostAtAsync(room));
        // Fourteen days: its own day and the 13 before it.
        Assert.All(await w.PostsAsync(), p => Assert.Equal(new DateTimeOffset(2026, 11, 20, 23, 0, 0, TimeSpan.Zero), p.ReadSince));
    }

    // ---- What it reads ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APostThatWasDropped_IsNotTheLast_SoTheNextReadsFromTheOneBefore_AndASentOneIsTheLast(bool sent)
    {
        var w = await NewAsync();
        await w.AreaAsync(w.Aer, "Ingest");
        var room = await w.RoomAsync("general", false, [w.Aer]);

        // Berlin is on summer time until Sunday 25 October 2026: Friday 09:00 is 07:00Z, and a week on it is 08:00Z.
        var first = new DateTimeOffset(2026, 10, 23, 7, 0, 0, TimeSpan.Zero);
        var second = new DateTimeOffset(2026, 10, 30, 8, 0, 0, TimeSpan.Zero);
        await w.ScheduleAsync(room, first);

        var firstTick = first.AddSeconds(5);
        await w.TickAtAsync(firstTick);
        var queued = Assert.Single(await w.MessagesAsync());
        Assert.Equal(SubjectOf(room, first, w.Aer), queued.Subject);
        Assert.Equal(second, await w.NextPostAtAsync(room));
        Assert.Equal(new DateTimeOffset(2026, 10, 16, 22, 0, 0, TimeSpan.Zero), Assert.Single(await w.PostsAsync()).ReadSince);

        if (sent) await w.MarkSentAsync(queued.Subject);
        else await w.MarkDroppedAsync(queued.Subject);

        await w.TickAtAsync(second.AddSeconds(5));

        var posts = await w.PostsAsync();
        Assert.Equal(2, posts.Count);
        Assert.Equal(SubjectOf(room, second, w.Aer), posts[1].Subject);
        Assert.Equal(
            sent ? firstTick : new DateTimeOffset(2026, 10, 23, 22, 0, 0, TimeSpan.Zero),
            posts[1].ReadSince);
    }

    [Fact]
    public async Task AZoneAcrossTheClocksChanging_PostsAtTheSameTimeOnTheClock()
    {
        var w = await NewAsync();
        await w.AreaAsync(w.Aer, "Ingest");
        var room = await w.RoomAsync("general", false, [w.Aer]);

        // Friday 23 October 2026 09:00 in Berlin is 07:00Z; the clocks go back on the Sunday, so the next
        // Friday 09:00 is 08:00Z.
        var before = new DateTimeOffset(2026, 10, 23, 7, 0, 0, TimeSpan.Zero);
        var after = new DateTimeOffset(2026, 10, 30, 8, 0, 0, TimeSpan.Zero);
        await w.ScheduleAsync(room, before);

        await w.TickAtAsync(before.AddSeconds(10));
        Assert.Equal(after, await w.NextPostAtAsync(room));

        await w.TickAtAsync(after.AddSeconds(10));
        Assert.Equal(after.AddDays(7), await w.NextPostAtAsync(room));
        Assert.Equal([SubjectOf(room, before, w.Aer), SubjectOf(room, after, w.Aer)], (await w.PostsAsync()).Select(p => p.Subject));
    }

    [Fact]
    public async Task TheAreasASchedulesLeavesOut_AreNotPosted()
    {
        var (w, ingest, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        await w.LeaveOutAsync(room, ingest);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        // AER has nothing left, so only OPS posts.
        var message = Assert.Single(await w.MessagesAsync());
        Assert.Equal(w.Ops, message.ProjectId);
        Assert.Contains("Alerts", message.Content);
        Assert.DoesNotContain("Ingest", message.Content);
        Assert.Equal(w.Ops, Assert.Single(await w.PostsAsync()).ProjectId);
    }

    // ---- A room with nothing to post ----

    [Fact]
    public async Task ARoomThatCarriesNoProject_GetsNothing_AndItsScheduleMovesOn()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync("empty", false, []);
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ARoomWhoseProjectsHaveNoAreaToPost_GetsNothing_AndItsScheduleMovesOn()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ARoomThatLeavesOutEveryArea_GetsNothing_AndItsScheduleMovesOn()
    {
        var (w, ingest, alerts) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        await w.LeaveOutAsync(room, ingest, alerts);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    // ---- A schedule changed while the job composes ----

    [Theory]
    [InlineData("removed")]
    [InlineData("saved")]
    [InlineData("area")]
    public async Task AScheduleChangedWhileItIsComposing_IsNeitherPostedFromTheOldReadNorSavedOver(string change)
    {
        var (w, ingest, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        w.Hook.OnRead = async () =>
        {
            await using var admin = new HatchContext(w.Options);
            if (change == "area")
            {
                admin.ChatRoomReadinessAreas.Add(new EfHatchChatRoomReadinessArea { RoomId = room, AreaId = ingest });
            }
            else
            {
                var row = await admin.ChatRoomReadinessSchedules.SingleAsync(s => s.RoomId == room);
                if (change == "removed")
                {
                    admin.ChatRoomReadinessSchedules.Remove(row);
                }
                else
                {
                    row.SetAt = Friday4Dec;
                    row.NextPostAt = Friday18Dec;
                }
            }

            await admin.SaveChangesAsync();
        };

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.PostsAsync());
        switch (change)
        {
            case "removed":
                Assert.Empty(await w.Db.ChatRoomReadinessSchedules.AsNoTracking().ToListAsync());
                break;
            case "saved":
                Assert.Equal(Friday18Dec, await w.NextPostAtAsync(room));
                break;
            default:
                // Not saved over: the slot is still due, and the next tick reads the new areas.
                Assert.Equal(Friday4Dec, await w.NextPostAtAsync(room));
                await w.TickAtAsync(Friday4Dec.AddSeconds(65));
                Assert.Equal(w.Ops, Assert.Single(await w.MessagesAsync()).ProjectId);
                break;
        }
    }

    // ---- The PDF ----

    private static PrintedReadiness PrintedOf((PrintJob Job, string? Zone) handed) => Assert.IsType<PrintedReadiness>(handed.Job.Data);

    [Fact]
    public async Task AScheduleThatAsksForThePdf_QueuesOneFilePerMessage_MadeOnceAndKept()
    {
        var (w, ingest, _) = await WithAreasAsync();
        var kept = await w.AreaAsync(w.Aer, "Search");
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, writtenFor: "team", attachPdf: true);
        await w.LeaveOutAsync(room, ingest);

        await w.TickAtAsync(Friday4Dec.AddSeconds(30));
        await w.TickAtAsync(Friday4Dec.AddSeconds(90));

        var messages = await w.MessagesAsync();
        var files = await w.FilesAsync();
        Assert.Equal(messages.Select(m => m.Id), files.Select(f => f.MessageId));
        Assert.Equal(["AER readiness 2026-12-04.pdf", "OPS readiness 2026-12-04.pdf"], files.Select(f => f.FileName));
        Assert.Equal([StubReportPrinter.Pdf(1), StubReportPrinter.Pdf(2)], files.Select(f => f.Bytes));

        // Each file is its message's project, read from where the message reads, for the schedule's reader and in
        // its zone, without what the room leaves out of that project.
        var printed = w.Printer.HandedJobs.Select(PrintedOf).ToList();
        Assert.Equal(["AER", "OPS"], printed.Select(p => p.Project.Key));
        var since = (await w.PostsAsync())[0].ReadSince;
        Assert.All(printed, p =>
        {
            Assert.Equal(("team", 60), (p.Written, p.OffsetMinutes));
            Assert.Equal(since, p.Read.Since);
        });
        Assert.Equal([kept], printed[0].Read.Projects.Single().Areas.Select(a => a.Id));
    }

    [Fact]
    public async Task AScheduleThatDoesNotAskForThePdf_PrintsNothing()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Empty(await w.FilesAsync());
        Assert.Empty(w.Printer.HandedJobs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APdfThatCannotBeMade_StillQueuesTheMessage_AndMovesOn(bool throws)
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, attachPdf: true);
        if (throws) w.Printer.Throws = new TimeoutException("the print gave up");
        else w.Printer.Sentence = "no browser is installed";

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Equal(2, (await w.PostsAsync()).Count);
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
        var files = await w.FilesAsync();
        Assert.Equal(2, files.Count);
        Assert.All(files, f =>
        {
            Assert.Null(f.Bytes);
            Assert.StartsWith("the PDF could not be made: ", f.LastRefusal);
        });
    }

    [Fact]
    public async Task ATickStopsAtFivePdfs_AndTheRestAreDueOnTheNext_WhileAScheduleThatAsksForNoneStillPosts()
    {
        var (w, _, _) = await WithAreasAsync();
        var rooms = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            rooms.Add(await w.RoomAsync($"room-{i}"));
            await w.ScheduleAsync(rooms[i], Friday4Dec.AddSeconds(i), attachPdf: true);
        }

        var plain = await w.RoomAsync("plain");
        await w.ScheduleAsync(plain, Friday4Dec.AddSeconds(30));

        // One job for both ticks: the count is a tick's, not the job's.
        var job = w.Job;
        w.Time.SetUtcNow(Friday4Dec.AddMinutes(1));
        await job.RunAsync(CancellationToken.None);

        // Two projects a room: the third room starts under the cap and makes both of its own, the fourth waits.
        Assert.Equal(5, ChatReadinessJob.MaxPdfsPerTick);
        Assert.Equal(6, w.Printer.HandedJobs.Count);
        Assert.Equal(6, (await w.FilesAsync()).Count);
        Assert.Equal(
            [rooms[0], rooms[0], rooms[1], rooms[1], rooms[2], rooms[2], plain, plain],
            (await w.MessagesAsync()).Select(m => m.RoomId!.Value));
        // Left as it was, so still due.
        Assert.Equal(Friday4Dec.AddSeconds(3), await w.NextPostAtAsync(rooms[3]));

        await job.RunAsync(CancellationToken.None);

        Assert.Equal(8, w.Printer.HandedJobs.Count);
        Assert.Equal(10, (await w.MessagesAsync()).Count);
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(rooms[3]));
    }

    [Fact]
    public async Task ARoomWithMoreProjectsThanTheCap_GetsAllItsFilesInOneTick()
    {
        var (w, _, _) = await WithAreasAsync();
        foreach (var key in new[] { "BBB", "CCC", "DDD", "EEE" })
        {
            var project = await w.Seed.ProjectAsync(key);
            await w.AreaAsync(project, "Ingest");
            w.Db.ChatWorkspaceProjects.Add(new EfHatchChatWorkspaceProject { WorkspaceId = w.WorkspaceId, ProjectId = project, CreatedAt = Seeded });
        }

        await w.Db.SaveChangesAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, attachPdf: true);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal(6, (await w.MessagesAsync()).Count);
        Assert.Equal(6, (await w.FilesAsync()).Count);
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AScheduleSavedOrRemovedWhileItsPdfWasPrinting_IsLeftAsTheAdminLeftIt(bool removed)
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, attachPdf: true);
        w.Printer.While = async () =>
        {
            w.Printer.While = null;
            await using var admin = new HatchContext(w.Options);
            var row = await admin.ChatRoomReadinessSchedules.SingleAsync(s => s.RoomId == room);
            if (removed)
            {
                admin.ChatRoomReadinessSchedules.Remove(row);
            }
            else
            {
                row.SetAt = Friday4Dec;
                row.NextPostAt = Friday18Dec;
            }

            await admin.SaveChangesAsync();
        };

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.FilesAsync());
        Assert.Empty(await w.PostsAsync());
        if (removed) Assert.Empty(await w.Db.ChatRoomReadinessSchedules.AsNoTracking().ToListAsync());
        else Assert.Equal(Friday18Dec, await w.NextPostAtAsync(room));
    }

    // ---- When something is wrong ----

    [Fact]
    public async Task AScheduleRemovedBetweenTwoTicks_IsNotAnError()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        await w.TickAtAsync(Friday4Dec.AddSeconds(-1));

        w.Db.ChatRoomReadinessSchedules.RemoveRange(await w.Db.ChatRoomReadinessSchedules.ToListAsync());
        await w.Db.SaveChangesAsync();
        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.MessagesAsync());
        Assert.DoesNotContain(w.Log.Lines, l => l.Contains("could not be posted"));
    }

    [Fact]
    public async Task OneScheduleThatFails_IsLogged_AndTheOthersStillPost()
    {
        var (w, _, _) = await WithAreasAsync();
        var broken = await w.RoomAsync("broken");
        var fine = await w.RoomAsync("fine");
        // Every is checked to be 1, 2 or 4 in the database; the in-memory one has no such check.
        await w.ScheduleAsync(broken, Friday4Dec, every: 0);
        await w.ScheduleAsync(fine, Friday4Dec.AddSeconds(1));

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.All(await w.MessagesAsync(), m => Assert.Equal(fine, m.RoomId));
        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Contains(w.Log.Lines, l => l.Contains($"Chat room {broken} readiness could not be posted"));
        Assert.Equal(Friday4Dec, await w.NextPostAtAsync(broken));
    }

    [Fact]
    public async Task AZoneTheHostDoesNotKnow_IsSkippedWithAWarning_AndTheOthersStillPost()
    {
        var (w, _, _) = await WithAreasAsync();
        var lost = await w.RoomAsync("lost");
        var fine = await w.RoomAsync("fine");
        await w.ScheduleAsync(lost, Friday4Dec, zone: "Mars/Olympus_Mons");
        await w.ScheduleAsync(fine, Friday4Dec.AddSeconds(1));

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.All(await w.MessagesAsync(), m => Assert.Equal(fine, m.RoomId));
        Assert.Contains(w.Log.Lines, l => l.Contains($"Chat room {lost} readiness schedule names a time zone"));
        Assert.Equal(Friday4Dec, await w.NextPostAtAsync(lost));
    }

    [Fact]
    public async Task ATickPostsAtMostAFixedNumber_AndTheRestAreDueOnTheNext()
    {
        var w = await NewAsync();
        var rooms = new List<int>();
        for (var i = 0; i <= ChatReadinessJob.MaxPerTick; i++)
        {
            var room = await w.RoomAsync($"room{i}");
            rooms.Add(room);
            await w.ScheduleAsync(room, Friday4Dec.AddSeconds(i));
        }

        await w.TickAtAsync(Friday4Dec.AddMinutes(5));

        // The last, which was due latest, is the one left.
        var left = await w.Db.ChatRoomReadinessSchedules.AsNoTracking().Where(s => s.NextPostAt <= Friday4Dec.AddMinutes(5)).ToListAsync();
        Assert.Equal(rooms[^1], Assert.Single(left).RoomId);

        await w.TickAtAsync(Friday4Dec.AddMinutes(6));
        Assert.Empty(await w.Db.ChatRoomReadinessSchedules.AsNoTracking().Where(s => s.NextPostAt <= Friday4Dec.AddMinutes(6)).ToListAsync());
    }

    [Fact]
    public async Task AJobThatFindsNothingToDo_DoesNotThrow()
    {
        var w = await NewAsync();

        await w.TickAtAsync(Friday4Dec);
        await w.Job.RunAsync(new CancellationToken(true));

        Assert.Empty(await w.MessagesAsync());
    }

    private sealed class CapturingLogger : ILogger<ChatReadinessJob>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }
}
