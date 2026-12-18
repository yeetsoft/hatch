using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The job that posts a room's progress report on its day (HA-2901): that a due schedule gives one message
/// and one that is not due gives none, that a late post goes out once and the next is the next slot after
/// now, what each post covers (and that a dropped, waiting or quiet post loses the room no period), that
/// the clocks changing moves nothing on the clock, that a room removed or a schedule that fails stops
/// no other, and that a refused post is tried again by the sender, which is unchanged. The clock is set,
/// never read: <see cref="ReportScheduleClockTests"/> has the arithmetic.
/// </summary>
public class ChatReportJobTests
{
    private static readonly DateTimeOffset Now = AmbitionProgressControllerTests.Now;

    private const string Origin = "https://hatch.example.test";

    // Friday 09:00 in Berlin, in winter: 08:00Z. Fridays after it are a week apart.
    private static readonly DateTimeOffset Friday4Dec = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday11Dec = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday18Dec = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday25Dec = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    private sealed class World
    {
        public required AmbitionProgressControllerTests.Harness H { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int WorkspaceId { get; init; }
        public CapturingLogger Log { get; } = new();
        public StubReportPrinter Printer { get; } = new();
        public ChatReportJob Job => JobOn(H.Db);

        public HatchContext Db => H.Db;

        public ReportPoster Poster(HatchContext db) =>
            new(db, H.Options, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin })), new StubActorDirectory(), H.Time);

        public ChatReportJob JobOn(HatchContext db) => new(
            db, Poster(db), new ChatOutbox(db, H.Time), new ReportPdf(db, Printer, H.Options, new StubActorDirectory(), H.Time), H.Time, Log);

        public Task<List<EfHatchChatMessageFile>> FilesAsync() =>
            Db.ChatMessageFiles.AsNoTracking().OrderBy(f => f.MessageId).ToListAsync();

        public Task<int> RoomAsync(string channel = "general", bool allProjects = true, int[]? chosen = null) =>
            Seed.RoomAsync(WorkspaceId, channel, false, false, false, false, allProjects, chosen);

        /// <summary>A schedule stored as the controller would, but due when the test says.</summary>
        public async Task ScheduleAsync(
            int room, DateTimeOffset nextPostAt, int every = 1, string zone = "Europe/Berlin", string writtenFor = "client",
            bool attachPdf = false)
        {
            Db.ChatRoomReportSchedules.Add(new EfHatchChatRoomReportSchedule
            {
                RoomId = room, Every = every, Weekday = DayOfWeek.Friday, At = new TimeOnly(9, 0), TimeZone = zone, WrittenFor = writtenFor,
                SetBy = "Root", SetAt = Now, NextPostAt = nextPostAt, AttachPdf = attachPdf,
            });
            await Db.SaveChangesAsync();
        }

        public Task<EfHatchIssue> RunningAsync(string title = "running", DateTimeOffset? startedAt = null) =>
            H.FileAmbitionAsync(title, statusId: H.Doing, startedAt: startedAt ?? Now.AddDays(-10));

        /// <summary>One tick at <paramref name="at"/>. A tick that failed is a test failure.</summary>
        public async Task TickAtAsync(DateTimeOffset at)
        {
            H.Time.SetUtcNow(at);
            await Job.RunAsync(CancellationToken.None);
            Assert.False(Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, Log.Lines));
        }

        public async Task<List<EfHatchChatMessage>> ReportsAsync() =>
            await Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().Where(m => m.Kind == "report").OrderBy(m => m.Id).ToListAsync();

        public async Task<List<EfHatchChatRoomReportPost>> PostsAsync() =>
            await Db.ChatRoomReportPosts.AsNoTracking().OrderBy(p => p.Id).ToListAsync();

        public async Task<DateTimeOffset> NextPostAtAsync(int room) =>
            (await Db.ChatRoomReportSchedules.AsNoTracking().SingleAsync(s => s.RoomId == room)).NextPostAt;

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
            row.DroppedAt = H.Time.GetUtcNow();
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<World> NewAsync()
    {
        var h = await AmbitionProgressControllerTests.NewAsync();
        var seed = new ChatOutboxSeed(h.Db, Now);
        var workspace = await seed.WorkspaceAsync("TACME", h.ProjectId, h.Other);

        return new World { H = h, Seed = seed, WorkspaceId = workspace };
    }

    private static string SubjectOf(int room, DateTimeOffset slot) => $"report:{room}:{slot:yyyyMMdd'T'HHmm'Z'}";

    private static readonly Regex Instants = new(@"from=(?<from>[^&]+)&to=(?<to>.+)$");

    private static (DateTimeOffset From, DateTimeOffset To) PeriodOf(EfHatchChatMessage message)
    {
        var url = Assert.Single(ChatMessageContent.Read(message.Content)!.Links).Url;
        var match = Instants.Match(url);
        Assert.True(match.Success, url);

        return (DateTimeOffset.Parse(match.Groups["from"].Value), DateTimeOffset.Parse(match.Groups["to"].Value));
    }

    // ---- When it posts ----

    [Fact]
    public async Task ADueSchedule_QueuesOneReport_ToItsRoom_ForWhoeverItSays_AndMovesOn()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, writtenFor: "team");

        await w.TickAtAsync(Friday4Dec.AddSeconds(30).AddTicks(1234));

        var message = Assert.Single(await w.ReportsAsync());
        Assert.Equal(SubjectOf(room, Friday4Dec), message.Subject);
        Assert.Equal(room, message.RoomId);
        Assert.Null(message.ProjectId);
        Assert.Equal(1, message.Revision);
        Assert.Equal(0, message.SentRevision);
        Assert.Contains("Hatch and Operations progress report", ChatMessageContent.Read(message.Content)!.Title);
        Assert.Contains("for=team", ChatMessageContent.Read(message.Content)!.Links.Single().Url);

        // Its own day and the 6 days before it, from midnight in Berlin (+1), to now cut to the second.
        var post = Assert.Single(await w.PostsAsync());
        Assert.Equal((room, message.Subject), (post.RoomId, post.Subject));
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 23, 0, 0, TimeSpan.Zero), post.CoversFrom);
        Assert.Equal(Friday4Dec.AddSeconds(30), post.CoversTo);
        Assert.Equal((post.CoversFrom, post.CoversTo), PeriodOf(message));

        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task AScheduleThatIsNotDue_GivesNothing_AndIsLeftAlone()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(-1));

        Assert.Empty(await w.ReportsAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday4Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task TheSameSlotTwice_IsOneMessage()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));
        await w.TickAtAsync(Friday4Dec.AddSeconds(65));
        await w.TickAtAsync(Friday4Dec.AddMinutes(30));

        Assert.Single(await w.ReportsAsync());
        Assert.Single(await w.PostsAsync());
        Assert.Single(await w.Db.ChatSubjects.Where(s => s.Kind == "report").ToListAsync());
    }

    [Fact]
    public async Task ASlotAlreadyPosted_OnlyMovesOn_AndPostsNothingMore()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        await new ChatOutbox(w.Db, w.H.Time).QueueToRoomAsync(
            ChatMessageKind.Report, SubjectOf(room, Friday4Dec), room, ChatOutboxTests.Content("already"), default);
        await w.Db.SaveChangesAsync();

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal("already", ChatMessageContent.Read(Assert.Single(await w.ReportsAsync()).Content)!.Title);
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ThreeSlotsMissed_GiveOnePost_AndTheNextIsTheNextSlotAfterNow()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        // Hatch was down for the 4th, 11th and 18th; it is back on the Tuesday after.
        await w.TickAtAsync(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));

        var message = Assert.Single(await w.ReportsAsync());
        Assert.Equal(SubjectOf(room, Friday4Dec), message.Subject);
        Assert.Equal(Friday25Dec, await w.NextPostAtAsync(room));

        await w.TickAtAsync(new DateTimeOffset(2026, 12, 22, 10, 1, 0, TimeSpan.Zero));
        Assert.Single(await w.ReportsAsync());
    }

    [Fact]
    public async Task EveryTwoWeeks_AfterMissedSlots_TheNextIsAFortnightOn_NotTheNextFriday()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, every: 2);

        // The slots are the 4th, the 18th and 1 January. The 25th is not one of them.
        await w.TickAtAsync(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));

        Assert.Single(await w.ReportsAsync());
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero), await w.NextPostAtAsync(room));
        // Fourteen days: its own day and the 13 before it.
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 23, 0, 0, TimeSpan.Zero), Assert.Single(await w.PostsAsync()).CoversFrom);
    }

    // ---- What it covers ----

    [Fact]
    public async Task APostCoversFromTheLastOneSent_ToNow()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));
        await w.MarkSentAsync(SubjectOf(room, Friday4Dec));
        await w.TickAtAsync(Friday11Dec.AddMinutes(1));

        var posts = await w.PostsAsync();
        Assert.Equal(2, posts.Count);
        Assert.Equal(Friday4Dec.AddSeconds(5), posts[0].CoversTo);
        Assert.Equal(posts[0].CoversTo, posts[1].CoversFrom);
        Assert.Equal(Friday11Dec.AddMinutes(1), posts[1].CoversTo);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APostThatWasDroppedOrIsStillWaiting_IsNotTheLast_SoTheNextCoversBothPeriods(bool dropped)
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));
        await w.MarkSentAsync(SubjectOf(room, Friday4Dec));

        // The next one never arrives: the sender dropped it, or it is still being tried.
        await w.TickAtAsync(Friday11Dec.AddSeconds(5));
        if (dropped) await w.MarkDroppedAsync(SubjectOf(room, Friday11Dec));

        await w.TickAtAsync(Friday18Dec.AddSeconds(5));

        var posts = await w.PostsAsync();
        Assert.Equal(3, posts.Count);
        Assert.Equal(Friday4Dec.AddSeconds(5), posts[2].CoversFrom);
        Assert.Equal(Friday18Dec.AddSeconds(5), posts[2].CoversTo);
        Assert.Equal(Friday25Dec, await w.NextPostAtAsync(room));
    }

    [Fact]
    public async Task ANothingToReportPeriod_QueuesNothing_AndMovesOn_AndTheNextCoversFromTheLastSent()
    {
        var w = await NewAsync();
        await w.RunningAsync("first", Now.AddDays(-20));
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));
        await w.MarkSentAsync(SubjectOf(room, Friday4Dec));

        // The only ambition finished before that post, so the next week has nothing running and nothing finished.
        var first = await w.Db.Issues.SingleAsync(i => i.Title == "first");
        first.StatusId = w.H.Done;
        first.ClosedAt = Friday4Dec.AddHours(-1);
        await w.Db.SaveChangesAsync();
        await w.TickAtAsync(Friday11Dec.AddSeconds(5));

        Assert.Single(await w.ReportsAsync());
        Assert.Single(await w.PostsAsync());
        Assert.Equal(Friday18Dec, await w.NextPostAtAsync(room));

        // Then one starts, and the post after covers the quiet week too.
        await w.RunningAsync("second", Friday11Dec.AddDays(1));
        await w.TickAtAsync(Friday18Dec.AddSeconds(5));

        var posts = await w.PostsAsync();
        Assert.Equal(2, posts.Count);
        Assert.Equal(SubjectOf(room, Friday18Dec), posts[1].Subject);
        Assert.Equal(Friday4Dec.AddSeconds(5), posts[1].CoversFrom);
    }

    [Fact]
    public async Task ARoomThatCarriesNoProject_GetsNothing_AndItsScheduleMovesOn()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var none = await w.RoomAsync("none", allProjects: false);
        await w.ScheduleAsync(none, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.ReportsAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(none));
    }

    [Fact]
    public async Task APostCoversEveryProjectItsRoomCarries_AndOnlyThose()
    {
        var w = await NewAsync();
        await w.RunningAsync("ours");
        await w.H.FileAmbitionAsync("theirs", statusId: w.H.Doing, project: w.H.Other, startedAt: Now.AddDays(-10));
        var both = await w.RoomAsync("both");
        var one = await w.RoomAsync("one", allProjects: false, chosen: [w.H.ProjectId]);
        await w.ScheduleAsync(both, Friday4Dec);
        await w.ScheduleAsync(one, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        var messages = await w.ReportsAsync();
        var all = messages.Single(m => m.RoomId == both).Content;
        var only = messages.Single(m => m.RoomId == one).Content;
        Assert.Contains("ours", all);
        Assert.Contains("theirs", all);
        Assert.Contains("ours", only);
        Assert.DoesNotContain("theirs", only);
    }

    // ---- The PDF ----

    [Fact]
    public async Task AScheduleThatAsksForThePdf_QueuesItWithTheMessage_MadeOnceAndKept()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, writtenFor: "team", attachPdf: true);

        await w.TickAtAsync(Friday4Dec.AddSeconds(30));
        await w.TickAtAsync(Friday4Dec.AddSeconds(90));

        var message = Assert.Single(await w.ReportsAsync());
        var file = Assert.Single(await w.FilesAsync());
        Assert.Equal(message.Id, file.MessageId);
        Assert.Equal("Hatch and Operations progress 2026-12-04.pdf", file.FileName);
        Assert.Equal(StubReportPrinter.Pdf(1), file.Bytes);

        // The file covers the message's own period, in the schedule's zone and for whoever it says.
        var (printed, _) = Assert.Single(w.Printer.Handed);
        var post = Assert.Single(await w.PostsAsync());
        Assert.Equal((post.CoversFrom.ToString("O"), post.CoversTo.ToString("O")), (printed.Dates!.From, printed.Dates.To));
        Assert.Equal(("team", 60), (printed.Reader, printed.OffsetMinutes));
    }

    [Fact]
    public async Task AScheduleThatDoesNotAsk_PrintsNothing()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Single(await w.ReportsAsync());
        Assert.Empty(await w.FilesAsync());
        Assert.Empty(w.Printer.Handed);
    }

    [Fact]
    public async Task ATickMakesFivePdfs_AndTheRestAreDueOnTheNext_WhileAScheduleThatAsksForNoneStillPosts()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var rooms = new List<int>();
        for (var i = 0; i < ChatReportJob.MaxPdfsPerTick + 2; i++)
        {
            rooms.Add(await w.RoomAsync($"room-{i}"));
            await w.ScheduleAsync(rooms[i], Friday4Dec.AddSeconds(i), attachPdf: true);
        }

        var plain = await w.RoomAsync("plain");
        await w.ScheduleAsync(plain, Friday4Dec.AddSeconds(30));

        await w.TickAtAsync(Friday4Dec.AddMinutes(1));

        Assert.Equal(5, ChatReportJob.MaxPdfsPerTick);
        Assert.Equal(5, w.Printer.Handed.Count);
        Assert.Equal(5, (await w.FilesAsync()).Count);
        Assert.Equal([.. rooms.Take(5), plain], (await w.ReportsAsync()).Select(m => m.RoomId!.Value));
        // Left as they were, so still due.
        Assert.Equal(Friday4Dec.AddSeconds(5), await w.NextPostAtAsync(rooms[5]));
        Assert.Equal(Friday4Dec.AddSeconds(6), await w.NextPostAtAsync(rooms[6]));

        // The same job again: the count is a tick's, not the job's.
        var job = w.Job;
        await job.RunAsync(CancellationToken.None);

        Assert.Equal(7, w.Printer.Handed.Count);
        Assert.Equal(8, (await w.ReportsAsync()).Count);
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(rooms[6]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APdfThatCannotBeMade_StillQueuesTheMessage_AndMovesOn(bool throws)
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, attachPdf: true);
        if (throws) w.Printer.Throws = new TimeoutException("the print gave up");
        else w.Printer.Sentence = "no browser is installed";

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Single(await w.ReportsAsync());
        Assert.Single(await w.PostsAsync());
        Assert.Equal(Friday11Dec, await w.NextPostAtAsync(room));
        var file = Assert.Single(await w.FilesAsync());
        Assert.Null(file.Bytes);
        Assert.StartsWith("the PDF could not be made: ", file.LastRefusal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AScheduleSavedOrRemovedWhileItsPdfWasPrinting_IsLeftAsTheAdminLeftIt(bool removed)
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec, attachPdf: true);
        w.Printer.While = async () =>
        {
            await using var admin = new HatchContext(w.H.Options);
            var row = await admin.ChatRoomReportSchedules.SingleAsync(s => s.RoomId == room);
            if (removed)
            {
                admin.ChatRoomReportSchedules.Remove(row);
            }
            else
            {
                row.SetAt = Friday4Dec;
                row.NextPostAt = Friday18Dec;
            }

            await admin.SaveChangesAsync();
        };

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.ReportsAsync());
        Assert.Empty(await w.PostsAsync());
        Assert.Empty(await w.FilesAsync());
        if (removed) Assert.Empty(await w.Db.ChatRoomReportSchedules.AsNoTracking().ToListAsync());
        else Assert.Equal(Friday18Dec, await w.NextPostAtAsync(room));
    }

    // ---- The clocks ----

    [Fact]
    public async Task AWeekTheClocksChange_PostsAtTheSameTimeOnTheClock()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();

        // Berlin goes forward on Sunday 28 March 2027: Friday 09:00 is 08:00Z before it and 07:00Z after.
        var before = new DateTimeOffset(2027, 3, 26, 8, 0, 0, TimeSpan.Zero);
        var after = new DateTimeOffset(2027, 4, 2, 7, 0, 0, TimeSpan.Zero);
        await w.ScheduleAsync(room, before);

        await w.TickAtAsync(before.AddSeconds(10));
        Assert.Equal(after, await w.NextPostAtAsync(room));

        await w.TickAtAsync(after.AddSeconds(10));
        Assert.Equal(after.AddDays(7), await w.NextPostAtAsync(room));

        var posts = await w.PostsAsync();
        Assert.Equal([SubjectOf(room, before), SubjectOf(room, after)], posts.Select(p => p.Subject));
        // The second covers from midnight on the Saturday before it, still in winter time (+1).
        Assert.Equal(new DateTimeOffset(2027, 3, 26, 23, 0, 0, TimeSpan.Zero), posts[1].CoversFrom);
    }

    // ---- When something is wrong ----

    [Fact]
    public async Task ARoomRemovedBetweenTwoTicks_IsNotAnError_AndStopsNoOtherRoom()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var gone = await w.RoomAsync("gone");
        var stays = await w.RoomAsync("stays");
        await w.ScheduleAsync(gone, Friday4Dec);
        await w.ScheduleAsync(stays, Friday4Dec);
        await w.TickAtAsync(Friday4Dec.AddSeconds(-1));

        // The schedule was listed as due, and the room went before it was read: the database cascades the
        // schedule, which the in-memory one does not, so only the room is removed here.
        w.Db.ChangeTracker.Clear();
        w.Db.ChatRooms.Remove(await w.Db.ChatRooms.SingleAsync(r => r.Id == gone));
        await w.Db.SaveChangesAsync();
        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal(stays, Assert.Single(await w.ReportsAsync()).RoomId);
        Assert.DoesNotContain(w.Log.Lines, l => l.Contains("could not be posted"));
    }

    [Fact]
    public async Task AScheduleRemovedBetweenTwoTicks_IsNotAnError()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);
        await w.TickAtAsync(Friday4Dec.AddSeconds(-1));

        w.Db.ChatRoomReportSchedules.RemoveRange(await w.Db.ChatRoomReportSchedules.ToListAsync());
        await w.Db.SaveChangesAsync();
        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Empty(await w.ReportsAsync());
        Assert.DoesNotContain(w.Log.Lines, l => l.Contains("could not be posted"));
    }

    [Fact]
    public async Task OneScheduleThatFails_IsLogged_AndTheOthersStillPost()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var broken = await w.RoomAsync("broken");
        var fine = await w.RoomAsync("fine");
        // Every is checked to be 1, 2 or 4 in the database; the in-memory one has no such check.
        await w.ScheduleAsync(broken, Friday4Dec, every: 0);
        await w.ScheduleAsync(fine, Friday4Dec.AddSeconds(1));

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal(fine, Assert.Single(await w.ReportsAsync()).RoomId);
        Assert.Contains(w.Log.Lines, l => l.Contains($"Chat room {broken} report could not be posted"));
        Assert.Equal(Friday4Dec, await w.NextPostAtAsync(broken));
        Assert.DoesNotContain(w.Log.Lines, l => l.Contains(FakeChatProvider.AcmeToken));
    }

    [Fact]
    public async Task AZoneTheHostDoesNotKnow_IsSkippedWithAWarning_AndTheOthersStillPost()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var lost = await w.RoomAsync("lost");
        var fine = await w.RoomAsync("fine");
        await w.ScheduleAsync(lost, Friday4Dec, zone: "Mars/Olympus_Mons");
        await w.ScheduleAsync(fine, Friday4Dec.AddSeconds(1));

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));

        Assert.Equal(fine, Assert.Single(await w.ReportsAsync()).RoomId);
        Assert.Contains(w.Log.Lines, l => l.Contains($"Chat room {lost} report schedule names a time zone"));
        Assert.Equal(Friday4Dec, await w.NextPostAtAsync(lost));
    }

    [Fact]
    public async Task AJobThatFindsNothingToDo_DoesNotThrow()
    {
        var w = await NewAsync();

        await w.TickAtAsync(Friday4Dec);

        Assert.Empty(await w.ReportsAsync());
    }

    // ---- The sender is unchanged ----

    [Fact]
    public async Task ARefusedPost_IsWaiting_WithSlacksSentenceOnTheChatScreen_ThenSentOnce_OnceTheRefusalStops()
    {
        var w = await NewAsync();
        await w.RunningAsync();
        var room = await w.RoomAsync();
        await w.ScheduleAsync(room, Friday4Dec);

        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var workspace = await w.Db.ChatWorkspaces.SingleAsync();
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(workspace.Provider, workspace.ExternalId), out var sealedToken));
        workspace.Token = sealedToken;
        await w.Db.SaveChangesAsync();

        var provider = new FakeChatProvider();
        var refusing = true;
        const string Sentence = "the app has not been invited to that channel";
        provider.Script = _ => refusing ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, Sentence) : ChatSendResult.Sent("ts-report");
        var sender = new ChatSendJob(
            w.Db, provider, protector, new ChatSendJobTests.InProcessSendLock(), w.H.Time, new ChatSendJobTests.CapturingLogger());
        var chat = new ChatController(
            w.Db, provider, new MeScopeTests.StubCaller(null, null, null), w.H.Time, protector,
            new ChatLinks(Options.Create(new HatchOptions())), RosterSeed.For(w.Db, RosterSeed.NewAppDb()), NullLogger<ChatController>.Instance,
            RosterSeed.NewAppDb(), new StubSiteSettings())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        await w.TickAtAsync(Friday4Dec.AddSeconds(5));
        await sender.RunAsync(CancellationToken.None);

        var delivery = (await chat.GetDelivery(default)).Value!.Workspaces.Single();
        Assert.Equal((1, 0), (delivery.Waiting, delivery.Dropped));
        Assert.Equal(Sentence, delivery.LastSaid);
        Assert.Equal(1, (await w.ReportsAsync()).Single().Attempts);

        // A post that is waiting is not the last one sent, and the route says so.
        Assert.Empty(await w.Poster(w.Db).LastSentAsync([room], default));

        refusing = false;
        w.H.Time.Advance(TimeSpan.FromSeconds(30));
        await sender.RunAsync(CancellationToken.None);

        var sent = Assert.Single(await w.ReportsAsync());
        Assert.Equal(1, sent.SentRevision);
        Assert.Equal("ts-report", sent.ExternalId);
        delivery = (await chat.GetDelivery(default)).Value!.Workspaces.Single();
        Assert.Equal((0, 0), (delivery.Waiting, delivery.Dropped));

        // One refused call and one that went through, both a first post and neither an edit.
        Assert.Equal(["post", "post"], provider.Sends.Select(s => s.Kind));

        // The report is one message however many times the job comes round before the next slot.
        await w.TickAtAsync(Friday4Dec.AddMinutes(10));
        await sender.RunAsync(CancellationToken.None);
        Assert.Equal(2, provider.Sends.Count);
        Assert.Single(await w.ReportsAsync());

        // And now it is the last one sent, so the next period begins where it ended.
        var last = Assert.Single(await w.Poster(w.Db).LastSentAsync([room], default));
        Assert.Equal(Friday4Dec.AddSeconds(5), last.Value.To);
    }

    private sealed class CapturingLogger : ILogger<ChatReportJob>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }
}
