using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Posting the progress report to one room now (HA-2914): the body and room it refuses, what the message
/// covers and what it leaves out, the period it counts, that it is queued once to that room whatever the
/// room's switches say, and that the room's schedule is not touched. The gate (admin, person-only) is held
/// by <see cref="ChatReportScheduleKeyRefusalTests"/>; here the controller is called directly, on the
/// in-memory provider. What the sender does with a queued report is <see cref="ChatSendJobTests"/>'.
/// </summary>
public class ChatReportPostTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = AmbitionProgressControllerTests.Now;

    private const string Origin = "https://hatch.example.test";

    private sealed class World
    {
        public required AmbitionProgressControllerTests.Harness H { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int WorkspaceId { get; init; }
        public int SaveCount { get; set; }
        public StubReportPrinter Printer { get; } = new();

        public HatchContext Db => H.Db;

        /// <summary>The controller over <paramref name="db"/>, or over the unbounded one.</summary>
        public ChatReportSchedulesController Controller(HatchContext? db = null, string? origin = Origin)
        {
            db ??= H.Db;

            return new ChatReportSchedulesController(
                db, new MeScopeTests.StubCaller(null, null, null), H.Time, new ChatOutbox(db, H.Time), Poster(db, origin),
                new ReportPdf(db, Printer, H.Options, new StubActorDirectory(), H.Time),
                NullLogger<ChatReportSchedulesController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
        }

        /// <summary>The poster the controller and the job share, over <paramref name="db"/>.</summary>
        public ReportPoster Poster(HatchContext db, string? origin = Origin) =>
            new(db, H.Options, new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = origin })), new StubActorDirectory(), H.Time);

        /// <summary>The controller as a caller who sees only these projects has it.</summary>
        public ChatReportSchedulesController Scoped(params int[] visible) => Controller(ScopeSeed.Request(H.Options, ScopeSeed.Only(visible)));

        public Task<int> RoomAsync(string channel = "general", bool allProjects = true, int[]? chosen = null, bool all = false) =>
            Seed.RoomAsync(WorkspaceId, channel, all, all, all, all, allProjects, chosen);
    }

    /// <summary>A workspace bound to both projects, and the clock at <see cref="Now"/>.</summary>
    private async Task<World> NewAsync()
    {
        var h = await AmbitionProgressControllerTests.NewAsync();
        var seed = new ChatOutboxSeed(h.Db, Now);
        var workspace = await seed.WorkspaceAsync("TACME", h.ProjectId, h.Other);
        var world = new World { H = h, Seed = seed, WorkspaceId = workspace };
        h.Db.SavedChanges += (_, _) => world.SaveCount++;

        return world;
    }

    private static ChatReportPostRequest Body(string? writtenFor = "client", int? every = 2, string? timeZone = "Europe/Berlin") =>
        new(writtenFor, every, timeZone);

    private static async Task<ChatReportPostedDto> PostedAsync(ChatReportSchedulesController c, int room, ChatReportPostRequest body)
    {
        var result = await c.PostReport(room, body, default);

        return result.Value ?? throw new InvalidOperationException($"expected an answer, got {result.Result?.GetType().Name}");
    }

    private static Task<EfHatchIssue> RunningAsync(World w, string title = "running", int? project = null) =>
        w.H.FileAmbitionAsync(title, statusId: w.H.Doing, project: project, startedAt: Now.AddDays(-5));

    private static async Task<List<EfHatchChatMessage>> ReportsAsync(World w) =>
        await w.Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().Where(m => m.Kind == "report").OrderBy(m => m.Id).ToListAsync();

    // ---- The PDF ----

    private static Task<List<EfHatchChatMessageFile>> FilesAsync(World w) => w.Db.ChatMessageFiles.AsNoTracking().ToListAsync();

    [Fact]
    public async Task APostThatAsksForThePdf_QueuesItWithTheMessage_MadeOnce_ForTheSameProjectsAndPeriod()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        w.SaveCount = 0;

        var posted = await PostedAsync(w.Controller(), room, Body("team") with { AttachPdf = true });

        Assert.True(posted.Queued);
        // The message and its file land in one save.
        Assert.Equal(1, w.SaveCount);
        var message = Assert.Single(await ReportsAsync(w));
        var file = Assert.Single(await FilesAsync(w));
        Assert.Equal((message.Id, w.WorkspaceId), (file.MessageId, file.WorkspaceId));
        Assert.Equal("Hatch and Operations progress 2026-11-30.pdf", file.FileName);
        Assert.Equal(StubReportPrinter.Pdf(1), file.Bytes);
        Assert.Equal((null, null, 0, null), (file.PendingSince, file.DroppedAt, file.Attempts, file.LastRefusal));

        var (printed, _) = Assert.Single(w.Printer.Handed);
        Assert.Equal("team", printed.Reader);
        Assert.Equal(["AER", "OPS"], printed.ScopeKeys);
        Assert.Equal(Now.ToString("O"), printed.Dates!.To);
        Assert.Equal(60, printed.OffsetMinutes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task APostThatDoesNotAsk_PrintsNothing_AndQueuesNoFile(bool? attach)
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body() with { AttachPdf = attach });

        Assert.Single(await ReportsAsync(w));
        Assert.Empty(await FilesAsync(w));
        Assert.Empty(w.Printer.Handed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APdfThatCannotBeMade_StillQueuesTheMessage_AndKeepsWhy(bool throws)
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        if (throws) w.Printer.Throws = new InvalidOperationException("Host=db;Password=secret");
        else w.Printer.Sentence = "no browser is installed";

        var posted = await PostedAsync(w.Controller(), room, Body() with { AttachPdf = true });

        Assert.True(posted.Queued);
        Assert.Single(await ReportsAsync(w));
        var file = Assert.Single(await FilesAsync(w));
        Assert.Equal((null, null), (file.Bytes, file.FileName));
        Assert.Equal(
            throws ? "the PDF could not be made: the report could not be read" : "the PDF could not be made: no browser is installed",
            file.LastRefusal);
    }

    [Fact]
    public async Task ARoomRemovedWhileItsPdfWasPrinting_IsNotFound_AndNothingIsQueued()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        w.Printer.While = async () =>
        {
            await using var admin = new HatchContext(w.H.Options);
            admin.ChatRooms.Remove(await admin.ChatRooms.SingleAsync(r => r.Id == room));
            await admin.SaveChangesAsync();
        };

        var result = await w.Controller().PostReport(room, Body() with { AttachPdf = true }, default);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(await ReportsAsync(w));
        Assert.Empty(await FilesAsync(w));
    }

    [Fact]
    public async Task NothingToReport_PrintsNothing()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();

        var posted = await PostedAsync(w.Controller(), room, Body() with { AttachPdf = true });

        Assert.False(posted.Queued);
        Assert.Empty(w.Printer.Handed);
        Assert.Empty(await FilesAsync(w));
    }

    // ---- What is queued ----

    [Fact]
    public async Task APost_QueuesOneReport_ToThatRoom_AsOneMessageAndOneSubject()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        w.SaveCount = 0;

        var posted = await PostedAsync(w.Controller(), room, Body());

        Assert.Equal(new ChatReportPostedDto(true), posted);
        Assert.Null(posted.Reason);
        Assert.Equal(1, w.SaveCount);

        var message = Assert.Single(await ReportsAsync(w));
        Assert.Equal(room, message.RoomId);
        Assert.Null(message.LinkId);
        Assert.Null(message.ProjectId);
        Assert.Equal(w.WorkspaceId, message.WorkspaceId);
        Assert.Equal(1, message.Revision);
        Assert.Equal(0, message.SentRevision);
        Assert.Equal(Now, message.QueuedAt);
        Assert.Null(message.DroppedAt);
        Assert.Matches($@"^report:now:{room}:[0-9a-f]{{32}}$", message.Subject);

        var subject = Assert.Single(await w.Db.ChatSubjects.AsNoTracking().Where(s => s.Kind == "report").ToListAsync());
        Assert.Equal(message.Subject, subject.Subject);

        var content = ChatMessageContent.Read(message.Content)!;
        Assert.Contains("Hatch and Operations progress report", content.Title);
    }

    [Fact]
    public async Task ASecondPost_IsAnotherMessage_AndNeverEditsTheFirst()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body());
        var first = Assert.Single(await ReportsAsync(w));
        await w.H.FileAmbitionAsync("another", statusId: w.H.Doing, rank: 2, startedAt: Now.AddDays(-4));
        await PostedAsync(w.Controller(), room, Body("team", 1));

        var both = await ReportsAsync(w);
        Assert.Equal(2, both.Count);
        Assert.NotEqual(both[0].Subject, both[1].Subject);
        Assert.Equal(first.Content, both[0].Content);
        Assert.Equal(1, both[0].Revision);
        Assert.Equal(1, both[1].Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRoomsSwitches_DoNotDecideIt(bool every)
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync(all: every);

        Assert.True((await PostedAsync(w.Controller(), room, Body())).Queued);
        Assert.Equal(room, Assert.Single(await ReportsAsync(w)).RoomId);
    }

    [Fact]
    public async Task OnlyThatRoom_HearsIt()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var asked = await w.RoomAsync("asked");
        await w.RoomAsync("other", all: true);

        await PostedAsync(w.Controller(), asked, Body());

        Assert.Equal(asked, Assert.Single(await ReportsAsync(w)).RoomId);
    }

    [Fact]
    public async Task TheWriterIsTheRoomsWorkspace_NotTheCallers()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var second = await w.Seed.WorkspaceAsync("TGLOBEX", w.H.ProjectId);
        var room = await w.Seed.RoomAsync(second, "globex");

        await PostedAsync(w.Controller(), room, Body());

        Assert.Equal(second, Assert.Single(await ReportsAsync(w)).WorkspaceId);
    }

    // ---- The body ----

    [Theory]
    [InlineData(null, 2, "Europe/Berlin", "written must be client or team")]
    [InlineData("boss", 2, "Europe/Berlin", "written must be client or team")]
    [InlineData("client", null, "Europe/Berlin", "every must be 1, 2 or 4 weeks")]
    [InlineData("client", 3, "Europe/Berlin", "every must be 1, 2 or 4 weeks")]
    [InlineData("client", 0, "Europe/Berlin", "every must be 1, 2 or 4 weeks")]
    [InlineData("client", 2, null, "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData("client", 2, "", "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData("client", 2, "Mars/Olympus_Mons", "the server does not know a time zone called Mars/Olympus_Mons")]
    // Only the first that fails is said, in the order written, every, timeZone.
    [InlineData("boss", 7, "Mars/Olympus_Mons", "written must be client or team")]
    [InlineData("client", 7, "Mars/Olympus_Mons", "every must be 1, 2 or 4 weeks")]
    public async Task EachBadField_IsABadRequest_ThatSaysWhatIsWrong_AndQueuesNothing(
        string? writtenFor, int? every, string? timeZone, string sentence)
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        var result = await w.Controller().PostReport(room, new ChatReportPostRequest(writtenFor, every, timeZone), default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(await ReportsAsync(w));
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task ABodyThatStillSaysWrittenFor_HasNoWritten_AndIsABadRequestNamingWritten()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        var schedules = w.Controller();
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var post = JsonSerializer.Deserialize<ChatReportPostRequest>("""{"writtenFor":"client","every":2,"timeZone":"Europe/Berlin"}""", web)!;
        var put = JsonSerializer.Deserialize<ChatReportScheduleRequest>(
            """{"every":1,"weekday":"friday","at":"09:00","timeZone":"Europe/Berlin","writtenFor":"client"}""", web)!;

        Assert.Equal("written must be client or team", Assert.IsType<BadRequestObjectResult>((await schedules.PostReport(room, post, default)).Result).Value);
        Assert.Equal("written must be client or team", Assert.IsType<BadRequestObjectResult>((await schedules.PutReportSchedule(room, put, default)).Result).Value);
        Assert.Empty(await ReportsAsync(w));
    }

    [Fact]
    public async Task TheSentences_AreTheSchedulesOwn()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        var schedules = w.Controller();

        foreach (var (every, zone, writtenFor) in new[] { (3, "Europe/Berlin", "client"), (1, "Mars/Olympus_Mons", "client"), (1, "", "client"), (1, "Europe/Berlin", "boss") })
        {
            var post = await schedules.PostReport(room, new ChatReportPostRequest(writtenFor, every, zone), default);
            var put = await schedules.PutReportSchedule(room, new ChatReportScheduleRequest(every, "friday", "09:00", zone, writtenFor), default);

            Assert.Equal(Assert.IsType<BadRequestObjectResult>(put.Result).Value, Assert.IsType<BadRequestObjectResult>(post.Result).Value);
        }
    }

    [Fact]
    public async Task TheWording_IsReadWithoutRegardToCaseOrSpaces()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        Assert.True((await PostedAsync(w.Controller(), room, Body(" TEAM ", 2, " Europe/Berlin "))).Queued);
    }

    // ---- Which room ----

    [Fact]
    public async Task AnUnknownRoom_IsNotFound()
    {
        var w = await NewAsync();
        await RunningAsync(w);

        Assert.IsType<NotFoundResult>((await w.Controller().PostReport(404, Body(), default)).Result);
        Assert.Empty(await ReportsAsync(w));
    }

    [Fact]
    public async Task ARoomThatCarriesNoProject_IsAConflict_WithTheScreensSentence()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var none = await w.RoomAsync("none", allProjects: false);
        var bare = await w.Seed.WorkspaceAsync("TBARE");
        var unbound = await w.Seed.RoomAsync(bare, "unbound");

        foreach (var room in new[] { none, unbound })
        {
            var result = await w.Controller().PostReport(room, Body(), default);

            var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
            Assert.Equal("This room carries no project.", conflict.Value);
        }

        Assert.Empty(await ReportsAsync(w));
    }

    [Fact]
    public async Task ARoomThatCarriesProjectsNoneOfWhichTheCallerSees_IsNotFound()
    {
        var w = await NewAsync();
        await RunningAsync(w, project: w.H.Other);
        var onlyOther = await w.RoomAsync("other", allProjects: false, chosen: [w.H.Other]);

        var result = await w.Scoped(w.H.ProjectId).PostReport(onlyOther, Body(), default);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(await ReportsAsync(w));
    }

    [Fact]
    public async Task TheRooms_AreCheckedInOrder_UnknownThenNone_ThenHidden()
    {
        var w = await NewAsync();
        var none = await w.RoomAsync("none", allProjects: false);
        var hidden = await w.RoomAsync("hidden", allProjects: false, chosen: [w.H.Other]);
        var scoped = w.Scoped(w.H.ProjectId);

        Assert.IsType<NotFoundResult>((await scoped.PostReport(404, Body(), default)).Result);
        Assert.IsType<ConflictObjectResult>((await scoped.PostReport(none, Body(), default)).Result);
        Assert.IsType<NotFoundResult>((await scoped.PostReport(hidden, Body(), default)).Result);
    }

    // ---- What it covers ----

    [Fact]
    public async Task ARoomWithEveryBoundProject_CoversAllOfThem_AndAChosenRoomOnlyItsOwn()
    {
        var w = await NewAsync();
        await RunningAsync(w, "ours");
        await RunningAsync(w, "theirs", project: w.H.Other);
        var every = await w.RoomAsync("every");
        var chosen = await w.RoomAsync("chosen", allProjects: false, chosen: [w.H.ProjectId]);

        await PostedAsync(w.Controller(), every, Body());
        await PostedAsync(w.Controller(), chosen, Body());

        var (all, one) = (await ReportsAsync(w)).Select(m => m.Content).ToArray() is [var a, var b] ? (a, b) : throw new InvalidOperationException();
        Assert.Contains("ours", all);
        Assert.Contains("theirs", all);
        Assert.Contains("Hatch and Operations progress report", all);
        Assert.Contains("ours", one);
        Assert.DoesNotContain("theirs", one);
        Assert.Contains("Hatch progress report", one);
    }

    [Fact]
    public async Task AProjectTheCallerCannotSee_IsInTheMessage_AndNoWhereInTheAnswer()
    {
        var w = await NewAsync();
        await RunningAsync(w, "ours");
        await RunningAsync(w, "hidden ambition", project: w.H.Other);
        var room = await w.RoomAsync();

        var result = await w.Scoped(w.H.ProjectId).PostReport(room, Body(), default);

        var posted = result.Value!;
        Assert.True(posted.Queued);
        var json = JsonSerializer.Serialize(posted, JsonSerializerOptions.Web);
        Assert.Equal("""{"queued":true}""", json);

        var message = Assert.Single(await ReportsAsync(w));
        Assert.Contains("hidden ambition", message.Content);
        Assert.Contains("ours", message.Content);
        Assert.Contains("Operations", message.Content);
    }

    [Fact]
    public async Task AnEpicFiledInAnotherProject_UnderARoomProjectsAmbition_IsLeftOut()
    {
        var w = await NewAsync();
        var ambition = await RunningAsync(w, "ours");
        var capability = await w.H.AddAsync(ambition, "a card is charged");
        var open = await w.H.FileEpicAsync(ambition, "their open epic", w.H.Doing, project: w.H.Other);
        await w.H.LinkAsync(open, capability);
        await w.H.FileEpicAsync(ambition, "their closed epic", w.H.Done, closedAt: Now.AddDays(-2), rank: 2, project: w.H.Other);
        var room = await w.RoomAsync("ours only", allProjects: false, chosen: [w.H.ProjectId]);

        // The same board, read with no bound, does tell it: the room's reading is the bounded one.
        var everything = JsonSerializer.Serialize(await w.H.ReportAsync([w.H.ProjectId], Now.AddDays(-13).ToString("O"), Now.ToString("O")));
        Assert.Contains("their closed epic", everything);

        await PostedAsync(w.Controller(), room, Body());

        var message = Assert.Single(await ReportsAsync(w));
        Assert.Contains("ours", message.Content);
        Assert.DoesNotContain("their", message.Content);
    }

    [Fact]
    public async Task TheLinkNamesEveryProjectTheRoomCarries_AndTheWording()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body("team"));

        var link = LinkOf(Assert.Single(await ReportsAsync(w)));
        Assert.StartsWith($"{Origin}/ambitions?view=report&scope=AER,OPS&for=team&from=", link);
    }

    [Fact]
    public async Task WhereHatchHasNoAddress_TheMessageHasNoLink()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(origin: null), room, Body());

        var content = ChatMessageContent.Read(Assert.Single(await ReportsAsync(w)).Content)!;
        Assert.Empty(content.Links);
        Assert.Null(content.Actions);
    }

    // ---- The period ----

    private static readonly Regex Instants = new(@"from=(?<from>[^&]+)&to=(?<to>.+)$");

    private static string LinkOf(EfHatchChatMessage message) =>
        Assert.Single(ChatMessageContent.Read(message.Content)!.Links).Url;

    private static (DateTimeOffset From, DateTimeOffset To) PeriodOf(EfHatchChatMessage message)
    {
        var match = Instants.Match(LinkOf(message));
        Assert.True(match.Success, LinkOf(message));

        return (DateTimeOffset.Parse(match.Groups["from"].Value), DateTimeOffset.Parse(match.Groups["to"].Value));
    }

    [Theory]
    [InlineData(1, "2026-11-25T00:00:00+13:00")]
    [InlineData(2, "2026-11-18T00:00:00+13:00")]
    [InlineData(4, "2026-11-04T00:00:00+13:00")]
    public async Task ThePeriod_IsTodayAndTheDaysBefore_FromMidnightInTheZoneSent(int every, string midnight)
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();

        // 22:30:15.789Z on the 30th is already the 1st of December in Auckland (+13).
        w.H.Time.SetUtcNow(new DateTimeOffset(2026, 11, 30, 22, 30, 15, 789, TimeSpan.Zero));
        await PostedAsync(w.Controller(), room, Body("client", every, "Pacific/Auckland"));

        var (from, to) = PeriodOf(Assert.Single(await ReportsAsync(w)));
        Assert.Equal(DateTimeOffset.Parse(midnight), from);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 22, 30, 15, TimeSpan.Zero), to);
    }

    [Fact]
    public async Task TheDaysAreTheZones_NotUtcs()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        w.H.Time.SetUtcNow(new DateTimeOffset(2026, 11, 30, 22, 30, 0, TimeSpan.Zero));

        await PostedAsync(w.Controller(), room, Body("client", 1, "Pacific/Auckland"));
        await PostedAsync(w.Controller(), room, Body("client", 1, "America/Los_Angeles"));

        var posts = await ReportsAsync(w);
        // Auckland is already on 1 December, so its week starts on the 25th; Los Angeles is still on the 30th, so its starts on the 24th.
        Assert.Equal(DateTimeOffset.Parse("2026-11-25T00:00:00+13:00"), PeriodOf(posts[0]).From);
        Assert.Equal(DateTimeOffset.Parse("2026-11-24T00:00:00-08:00"), PeriodOf(posts[1]).From);
    }

    [Fact]
    public async Task APeriodIsCutToTheSecond_SoThePageCountsWhatThePostCounted()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();
        w.H.Time.SetUtcNow(Now.AddTicks(7_654_321));

        // Closed after the whole second the period ends at, before the clock's own instant: not counted.
        await w.H.FileAmbitionAsync("late", statusId: w.H.Done, startedAt: Now.AddDays(-3), closedAt: Now.AddTicks(3_000_000));
        var posted = await PostedAsync(w.Controller(), room, Body());

        Assert.False(posted.Queued);
        await w.H.FileAmbitionAsync("early", statusId: w.H.Done, startedAt: Now.AddDays(-3), closedAt: Now.AddMinutes(-1));
        Assert.True((await PostedAsync(w.Controller(), room, Body())).Queued);
        Assert.Equal(Now, PeriodOf(Assert.Single(await ReportsAsync(w))).To);
    }

    [Fact]
    public async Task APostNow_CoversFromTheLastScheduledPostSent_AndIsNotRememberedAsOne()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        var sentTo = Now.AddDays(-3);
        w.Db.ChatRoomReportPosts.Add(new EfHatchChatRoomReportPost { RoomId = room, Subject = "report:1:sent", CoversFrom = sentTo.AddDays(-7), CoversTo = sentTo });
        w.Db.ChatMessages.Add(new EfHatchChatMessage
        {
            RoomId = room, WorkspaceId = w.WorkspaceId, Kind = "report", Subject = "report:1:sent", Content = "{}", Revision = 1, SentRevision = 1,
            QueuedAt = sentTo, PendingSince = sentTo,
        });
        await w.Db.SaveChangesAsync();

        await PostedAsync(w.Controller(), room, Body("client", 1));

        var now = (await ReportsAsync(w)).Single(m => m.Subject.StartsWith("report:now:"));
        Assert.Equal((sentTo, Now), PeriodOf(now));
        Assert.Equal(1, await w.Db.ChatRoomReportPosts.CountAsync());
    }

    [Fact]
    public async Task AnAmbitionFinishedInThePeriod_IsPosted_OneFinishedBeforeItIsNot()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();
        w.H.Time.SetUtcNow(new DateTimeOffset(2026, 11, 30, 22, 30, 0, TimeSpan.Zero));

        // Every of 1 in Auckland starts at 2026-11-24T11:00Z.
        var start = new DateTimeOffset(2026, 11, 24, 11, 0, 0, TimeSpan.Zero);
        await w.H.FileAmbitionAsync("before", statusId: w.H.Done, startedAt: start.AddDays(-9), closedAt: start.AddMinutes(-1));
        var before = await PostedAsync(w.Controller(), room, Body("client", 1, "Pacific/Auckland"));
        await w.H.FileAmbitionAsync("inside", statusId: w.H.Done, rank: 2, startedAt: start.AddDays(-9), closedAt: start.AddMinutes(1));
        var inside = await PostedAsync(w.Controller(), room, Body("client", 1, "Pacific/Auckland"));

        Assert.False(before.Queued);
        Assert.True(inside.Queued);
        var content = Assert.Single(await ReportsAsync(w)).Content;
        Assert.Contains("inside", content);
        Assert.DoesNotContain("before", content);
    }

    // ---- Nothing to say ----

    [Fact]
    public async Task WhereNoAmbitionIsRunning_AndNoneFinished_NothingIsQueued_AndTheAnswerSaysWhy()
    {
        var w = await NewAsync();
        await w.H.FileAmbitionAsync("not started", rank: 1);
        await w.H.FileAmbitionAsync("long finished", statusId: w.H.Done, rank: 2, startedAt: Now.AddDays(-90), closedAt: Now.AddDays(-60));
        await RunningAsync(w, "elsewhere", project: w.H.Other);
        var room = await w.RoomAsync("ours", allProjects: false, chosen: [w.H.ProjectId]);
        w.SaveCount = 0;

        var result = await w.Controller().PostReport(room, Body(), default);

        var ok = result;
        Assert.Null(ok.Result);
        Assert.Equal(
            new ChatReportPostedDto(false, "No ambition is running in this room's projects, and none finished in this period."), ok.Value);
        using var wire = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value, JsonSerializerOptions.Web));
        Assert.Equal(["queued", "reason"], wire.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.False(wire.RootElement.GetProperty("queued").GetBoolean());
        Assert.Empty(await ReportsAsync(w));
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
        Assert.Equal(0, w.SaveCount);
    }

    // ---- The schedule is not touched ----

    [Fact]
    public async Task APost_LeavesTheRoomsSchedule_AsItWas_NextPostAndNextCoversToo()
    {
        var w = await NewAsync();
        await RunningAsync(w);
        var room = await w.RoomAsync();
        var controller = w.Controller();
        Assert.NotNull((await controller.PutReportSchedule(room, new ChatReportScheduleRequest(2, "thursday", "16:00", "America/New_York", "team"), default)).Value);
        var before = await StoredAsync(w);
        var row = Assert.Single((await controller.GetReportSchedules(null, default)).Value!);

        w.H.Time.Advance(TimeSpan.FromDays(9));
        Assert.True((await PostedAsync(controller, room, Body("client", 1, "Europe/Berlin"))).Queued);

        Assert.Equal(before, await StoredAsync(w));
        var after = Assert.Single((await controller.GetReportSchedules(null, default)).Value!);
        Assert.Equal(row.Schedule!.NextPostAt, after.Schedule!.NextPostAt);
        Assert.Equal(row.Schedule.NextCovers, after.Schedule.NextCovers);
        Assert.Equal(row.Schedule, after.Schedule);
    }

    private static async Task<string> StoredAsync(World w)
    {
        var s = await w.Db.ChatRoomReportSchedules.AsNoTracking().SingleAsync();

        return $"{s.RoomId}/{s.Every}/{s.Weekday}/{s.At:HH:mm}/{s.TimeZone}/{s.WrittenFor}/{s.SetBy}/{s.SetAt:O}/{s.NextPostAt:O}";
    }

    // ---- The report in full ----

    /// <summary>A running ambition with a held capability, an open and a closed epic, and one finished: every part of the message.</summary>
    private static async Task SeedAReportAsync(World w)
    {
        var running = await w.H.FileAmbitionAsync(
            "Customers pay by card", statusId: w.H.Doing, startedAt: Now.AddDays(-5), budgetUsd: 50, description: "A customer pays by card.");
        var held = await w.H.AddAsync(running, "a card is charged");
        var served = await w.H.AddAsync(running, "a refund goes back");
        await w.H.JudgeAsync(running, held, "holds");
        var open = await w.H.FileEpicAsync(running, "Refunds", w.H.Doing);
        await w.H.LinkAsync(open, served);
        var closed = await w.H.FileEpicAsync(running, "Charges", w.H.Done, closedAt: Now.AddDays(-2), rank: 2);
        await w.H.FileEpicAsync(closed, "The card form", w.H.Done, closedAt: Now.AddDays(-3), type: "story");
        await w.H.LogAsync(open, 4.5m);
        await w.H.FileAmbitionAsync(
            "Receipts are sent", statusId: w.H.Done, project: w.H.Other, rank: 2, startedAt: Now.AddDays(-9), closedAt: Now.AddDays(-4));
        await w.H.NoteAsync(w.H.ProjectId, "Look at the import.", Now.AddDays(-1));
    }

    [Theory]
    [InlineData("client")]
    [InlineData("team")]
    public async Task TheMessage_AsPosted_ReadsAsText(string writtenFor)
    {
        var w = await NewAsync();
        await SeedAReportAsync(w);
        var room = await w.RoomAsync();

        Assert.True((await PostedAsync(w.Controller(), room, Body(writtenFor, 2, "Europe/Berlin"))).Queued);

        var content = ChatMessageContent.Read(Assert.Single(await ReportsAsync(w)).Content)!;
        var text = SlackChatProvider.Format(content, int.MaxValue);
        output.WriteLine($"----- written for the {writtenFor} -----");
        output.WriteLine(text);

        Assert.Contains("progress report", text);
        Assert.Contains("Customers pay by card", text);
        if (writtenFor == "client") Assert.DoesNotMatch(@"\b[A-Z]{2,}-\d+\b", text);
    }
}
