using System.Text.Json;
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
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Posting a room's readiness now (HA-3842): one message for each project with an area to post, to that room
/// alone, what it refuses and in what order, which areas are left out and since when it reads, and that the
/// schedule is left as it was. The gate (admin, person-only) is held by
/// <see cref="ChatReadinessPostKeyRefusalTests"/>; here the controller is called directly on the in-memory
/// provider.
/// </summary>
public class ChatReadinessPostTests
{
    private const string Origin = "https://hatch.example.test";
    private const string Nothing = "No project in this room has a readiness area to post.";

    /// <summary>A Wednesday, a little past a whole second. Twelve UTC is one o'clock in Berlin.</summary>
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero).AddMilliseconds(500);

    private sealed class World
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required ChatOutboxSeed Seed { get; init; }
        public required int WorkspaceId { get; init; }
        public required int Aer { get; init; }
        public required int Ops { get; init; }
        public int SaveCount { get; set; }
        public StubReportPrinter Printer { get; } = new();

        public ChatReadinessPostController Controller(HatchContext? db = null, string? origin = Origin)
        {
            db ??= Db;
            var links = new ChatLinks(Microsoft.Extensions.Options.Options.Create(new HatchOptions { PublicBaseUrl = origin }));
            var actors = new StubActorDirectory();

            return new ChatReadinessPostController(
                db, new MeScopeTests.StubCaller(null, null, null), Time, new ChatOutbox(db, Time),
                new ReportPoster(db, Options, links, actors, Time), new ReadinessPoster(Options, links, actors, Time),
                new ReadinessPdf(db, Printer, Options, actors, Time),
                NullLogger<ChatReadinessPostController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
        }

        /// <summary>The controller as a caller who sees only these projects has it.</summary>
        public ChatReadinessPostController Scoped(params int[] visible) => Controller(ScopeSeed.Request(Options, ScopeSeed.Only(visible)));

        public Task<int> RoomAsync(string channel = "general", bool allProjects = true, int[]? chosen = null, bool all = false) =>
            Seed.RoomAsync(WorkspaceId, channel, all, all, all, all, allProjects, chosen);

        public async Task<long> AreaAsync(int project, string name, long? parent = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = project, ParentId = parent, Position = await Db.Areas.IgnoreQueryFilters().CountAsync(),
                Name = name, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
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

        /// <summary>One message of a scheduled slot: the post row and the message it names, sent or still waiting.</summary>
        public async Task SlotAsync(int room, int project, DateTimeOffset composedAt, bool sent)
        {
            var subject = $"readiness:{composedAt:yyyyMMddHHmm}:{project}";
            Db.ChatRoomReadinessPosts.Add(new EfHatchChatRoomReadinessPost
            {
                RoomId = room, ProjectId = project, Subject = subject, ReadSince = composedAt.AddDays(-7), ComposedAt = composedAt,
            });
            Db.ChatMessages.Add(new EfHatchChatMessage
            {
                RoomId = room, WorkspaceId = WorkspaceId, ProjectId = project, Kind = "readiness", Subject = subject,
                Content = "{}", Revision = 1, SentRevision = sent ? 1 : 0, QueuedAt = composedAt, PendingSince = composedAt,
            });
            await Db.SaveChangesAsync();
        }

        public Task<List<EfHatchChatMessageFile>> FilesAsync() =>
            Db.ChatMessageFiles.AsNoTracking().OrderBy(f => f.MessageId).ToListAsync();

        public Task<List<EfHatchChatMessage>> MessagesAsync() =>
            Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().OrderBy(m => m.Id).ToListAsync();
    }

    /// <summary>A workspace bound to two projects. OPS is made first, so key order is not id order.</summary>
    private static async Task<World> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var seed = new ChatOutboxSeed(db, Now);
        var ops = await seed.ProjectAsync("OPS");
        var aer = await seed.ProjectAsync("AER");
        var workspace = await seed.WorkspaceAsync("TACME", aer, ops);
        var world = new World
        {
            Db = db, Options = options, Time = new FakeTimeProvider(Now), Seed = seed, WorkspaceId = workspace, Aer = aer, Ops = ops,
        };
        db.SavedChanges += (_, _) => world.SaveCount++;

        return world;
    }

    /// <summary>A world with one area in each project, so each has something to post.</summary>
    private static async Task<(World W, long Ingest, long Alerts)> WithAreasAsync()
    {
        var w = await NewAsync();

        return (w, await w.AreaAsync(w.Aer, "Ingest"), await w.AreaAsync(w.Ops, "Alerts"));
    }

    private static ChatReadinessPostRequest Body(
        string? written = "client", int? every = 1, string? timeZone = "Europe/Berlin", IReadOnlyList<long>? leaveOut = null) =>
        new(written, every, timeZone, leaveOut);

    private static async Task<ChatReportPostedDto> PostedAsync(ChatReadinessPostController c, int room, ChatReadinessPostRequest? body = null)
    {
        var result = await c.PostReadiness(room, body ?? Body(), default);

        return result.Value ?? throw new InvalidOperationException($"expected an answer, got {result.Result?.GetType().Name}");
    }

    private static List<ChatMessageContent> Contents(IEnumerable<EfHatchChatMessage> messages) =>
        messages.Select(m => ChatMessageContent.Read(m.Content)!).ToList();

    // ---- What is queued ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APost_QueuesOneMessageForEachProject_InKeyOrder_ToThatRoomAlone_WhateverItsSwitchesSay(bool on)
    {
        var (w, _, _) = await WithAreasAsync();
        var asked = await w.RoomAsync("asked", all: on);
        await w.RoomAsync("other", all: true);
        w.SaveCount = 0;

        var posted = await PostedAsync(w.Controller(), asked);

        Assert.Equal("""{"queued":true}""", JsonSerializer.Serialize(posted, JsonSerializerOptions.Web));
        Assert.Equal(1, w.SaveCount);

        var messages = await w.MessagesAsync();
        Assert.Equal([w.Aer, w.Ops], messages.Select(m => m.ProjectId!.Value));
        Assert.All(messages, m =>
        {
            Assert.Equal(("readiness", asked, w.WorkspaceId), (m.Kind, m.RoomId!.Value, m.WorkspaceId));
            Assert.Null(m.LinkId);
            Assert.Equal((1, 0), (m.Revision, m.SentRevision));
            Assert.Matches($@"^readiness:now:[0-9a-f]{{32}}:{m.ProjectId}$", m.Subject);
            Assert.InRange(m.Subject.Length, 1, EfHatchChatSubject.MaxSubjectLength);
        });
        Assert.Equal(["AER readiness · 16 December", "OPS readiness · 16 December"], Contents(messages).Select(c => c.Title));
        Assert.Equal(
            messages.Select(m => m.Subject).Order(),
            (await w.Db.ChatSubjects.AsNoTracking().Where(s => s.Kind == "readiness").Select(s => s.Subject).ToListAsync()).Order());
    }

    [Fact]
    public async Task ASecondPost_IsOtherMessages_AndNeverEditsTheFirst()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room);
        await PostedAsync(w.Controller(), room, Body("team"));

        var all = await w.MessagesAsync();
        Assert.Equal(4, all.Select(m => m.Subject).Distinct().Count());
        Assert.All(all, m => Assert.Equal(1, m.Revision));
    }

    [Fact]
    public async Task OnlyTheProjectsTheRoomCarries_ArePosted()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync(allProjects: false, chosen: [w.Ops]);

        await PostedAsync(w.Controller(), room);

        Assert.Equal(w.Ops, Assert.Single(await w.MessagesAsync()).ProjectId);
    }

    [Theory]
    [InlineData("client", false)]
    [InlineData("  Team ", true)]
    public async Task WrittenIsReadTrimmedAndInAnyCase(string written, bool team)
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body(written));

        Assert.All(Contents(await w.MessagesAsync()), c =>
            Assert.Equal(team, c.Lines.Any(l => l.Contains("Nothing is written yet."))));
    }

    // ---- What is left out ----

    [Fact]
    public async Task AProjectWithEveryAreaLeftOut_GetsNoMessage_AndAnAreaTakesThoseUnderIt()
    {
        var (w, ingest, _) = await WithAreasAsync();
        await w.AreaAsync(w.Aer, "Parsing", ingest);
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, Body(leaveOut: [ingest]));

        Assert.Equal(w.Ops, Assert.Single(await w.MessagesAsync()).ProjectId);
    }

    [Fact]
    public async Task WhereNoProjectHasAnAreaToPost_NothingIsQueued_AndTheAnswerSaysSo()
    {
        var (w, ingest, alerts) = await WithAreasAsync();
        var room = await w.RoomAsync();
        w.SaveCount = 0;

        var posted = await PostedAsync(w.Controller(), room, Body(leaveOut: [ingest, alerts]));

        Assert.Equal(new ChatReportPostedDto(false, Nothing), posted);
        Assert.Equal(0, w.SaveCount);
        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task ARoomWhoseProjectsHaveNoArea_HasNothingToPost()
    {
        var w = await NewAsync();

        Assert.Equal(new ChatReportPostedDto(false, Nothing), await PostedAsync(w.Controller(), await w.RoomAsync()));
        Assert.Empty(await w.MessagesAsync());
    }

    [Fact]
    public async Task TheRequestsLeftOutAreas_StandInForTheStoredOnes_ThatTheCallerSees()
    {
        var (w, ingest, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.LeaveOutAsync(room, ingest);

        await PostedAsync(w.Controller(), room);

        Assert.Equal([w.Aer, w.Ops], (await w.MessagesAsync()).Select(m => m.ProjectId!.Value));
        Assert.Equal(ingest, Assert.Single(await w.Db.ChatRoomReadinessAreas.ToListAsync()).AreaId);
    }

    [Fact]
    public async Task ACallerWhoSeesOneProject_PostsAll_AndStillLeavesOutWhatTheScheduleLeavesOutOfTheOther()
    {
        var (w, _, alerts) = await WithAreasAsync();
        await w.AreaAsync(w.Ops, "Paging");
        var room = await w.RoomAsync();
        await w.LeaveOutAsync(room, alerts);

        var posted = await PostedAsync(w.Scoped(w.Aer), room);

        Assert.True(posted.Queued, posted.Reason);
        var messages = await w.MessagesAsync();
        Assert.Equal([w.Aer, w.Ops], messages.Select(m => m.ProjectId!.Value));
        var theirs = Contents(messages)[1];
        Assert.Contains(theirs.Lines, l => l.Contains("Paging"));
        Assert.DoesNotContain(theirs.Lines, l => l.Contains("Alerts"));
    }

    [Fact]
    public async Task AnAreaTheRoomDoesNotCarry_OrTheCallerDoesNotSee_IsABadRequest()
    {
        var (w, ingest, alerts) = await WithAreasAsync();
        var onlyAer = await w.RoomAsync("aer", allProjects: false, chosen: [w.Aer]);
        var both = await w.RoomAsync("both");

        foreach (var (c, room, leaveOut, named) in new[]
        {
            (w.Controller(), onlyAer, new[] { ingest, alerts }, alerts),
            (w.Controller(), both, new[] { 4040L }, 4040L),
            (w.Scoped(w.Aer), both, new[] { alerts }, alerts),
        })
        {
            var result = await c.PostReadiness(room, Body(leaveOut: leaveOut), default);
            Assert.Equal(
                $"leaveOut names an area that is not in a project this room carries: {named}",
                Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        }

        Assert.Empty(await w.MessagesAsync());
    }

    // ---- The refusals ----

    [Theory]
    [InlineData(null, 1, "Europe/Berlin", "written must be client or team")]
    [InlineData("both", 1, "Europe/Berlin", "written must be client or team")]
    [InlineData("client", null, "Europe/Berlin", "every must be 1, 2 or 4 weeks")]
    [InlineData("client", 3, "Europe/Berlin", "every must be 1, 2 or 4 weeks")]
    [InlineData("client", 1, null, "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData("client", 1, "Mars/Olympus_Mons", "the server does not know a time zone called Mars/Olympus_Mons")]
    // Only the first that fails is said: written, then every, then the zone.
    [InlineData("both", 3, "Mars/Olympus_Mons", "written must be client or team")]
    [InlineData("client", 3, "Mars/Olympus_Mons", "every must be 1, 2 or 4 weeks")]
    public async Task EachBadField_IsABadRequest_ThatSaysWhatIsWrong_BeforeTheRoomIsAskedAbout(
        string? written, int? every, string? timeZone, string sentence)
    {
        var (w, _, _) = await WithAreasAsync();

        foreach (var room in new[] { await w.RoomAsync(), 404 })
        {
            var result = await w.Controller().PostReadiness(room, Body(written, every, timeZone), default);
            Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        }

        Assert.Empty(await w.MessagesAsync());
        Assert.Empty(await w.Db.ChatSubjects.ToListAsync());
    }

    [Fact]
    public async Task ARoomThatCarriesNoProject_IsAConflict_AnUnknownOneNotFound_AndAHiddenOneNotFound_BeforeLeaveOut()
    {
        var (w, _, _) = await WithAreasAsync();
        var none = await w.RoomAsync("none", allProjects: false);
        var bare = await w.Seed.WorkspaceAsync("TBARE");
        var unbound = await w.Seed.RoomAsync(bare, "unbound");
        var hidden = await w.RoomAsync("hidden", allProjects: false, chosen: [w.Ops]);
        var scoped = w.Scoped(w.Aer);
        var bad = Body(leaveOut: [4040]);

        foreach (var room in new[] { none, unbound })
            Assert.Equal(
                "This room carries no project.",
                Assert.IsType<ConflictObjectResult>((await w.Controller().PostReadiness(room, bad, default)).Result).Value);

        Assert.IsType<NotFoundResult>((await w.Controller().PostReadiness(404, bad, default)).Result);
        Assert.IsType<NotFoundResult>((await scoped.PostReadiness(hidden, bad, default)).Result);
        Assert.IsType<ConflictObjectResult>((await scoped.PostReadiness(none, bad, default)).Result);
        Assert.Empty(await w.MessagesAsync());
    }

    [Fact]
    public async Task TheOutbox_RefusesAReadinessPostToEveryoneButOneRoom_AndWithoutAProject()
    {
        var w = await NewAsync();
        var room = await w.RoomAsync();
        var outbox = new ChatOutbox(w.Db, w.Time);
        var content = new ChatMessageContent("Readiness", null, [], []);

        await Assert.ThrowsAsync<ArgumentException>(() => outbox.QueueAsync(ChatMessageKind.Readiness, "readiness:1", w.Aer, content, default));
        await Assert.ThrowsAsync<ArgumentException>(() => outbox.QueueForProjectsAsync(ChatMessageKind.Readiness, "readiness:2", [w.Aer], content, default));
        await Assert.ThrowsAsync<ArgumentException>(() => outbox.QueueToRoomAsync(ChatMessageKind.Readiness, "readiness:3", room, content, default));
        Assert.Empty(await w.MessagesAsync());
    }

    // ---- The PDF ----

    private static ChatReadinessPostRequest WithPdf(IReadOnlyList<long>? leaveOut = null) =>
        Body(written: "team", leaveOut: leaveOut) with { AttachPdf = true };

    [Fact]
    public async Task AskedForThePdf_EachMessageGoesWithItsProjectsFile()
    {
        var (w, ingest, _) = await WithAreasAsync();
        var kept = await w.AreaAsync(w.Aer, "Search");
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(), room, WithPdf([ingest]));

        var messages = await w.MessagesAsync();
        var files = await w.FilesAsync();
        Assert.Equal(messages.Select(m => m.Id), files.Select(f => f.MessageId));
        Assert.Equal(["AER readiness 2026-12-16.pdf", "OPS readiness 2026-12-16.pdf"], files.Select(f => f.FileName));
        Assert.Equal([StubReportPrinter.Pdf(1), StubReportPrinter.Pdf(2)], files.Select(f => f.Bytes));

        var printed = w.Printer.HandedJobs.Select(j => Assert.IsType<PrintedReadiness>(j.Job.Data)).ToList();
        Assert.All(printed, p => Assert.Equal(("team", 60), (p.Written, p.OffsetMinutes)));
        Assert.Equal([kept], printed[0].Read.Projects.Single().Areas.Select(a => a.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task NotAskedForThePdf_QueuesNoFile(bool? attachPdf)
    {
        var (w, _, _) = await WithAreasAsync();

        await PostedAsync(w.Controller(), await w.RoomAsync(), Body() with { AttachPdf = attachPdf });

        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.Empty(await w.FilesAsync());
        Assert.Empty(w.Printer.HandedJobs);
    }

    [Fact]
    public async Task APdfThatCannotBeMade_DoesNotHoldTheMessageBack()
    {
        var (w, _, _) = await WithAreasAsync();
        w.Printer.Sentence = "no browser is installed";

        await PostedAsync(w.Controller(), await w.RoomAsync(), WithPdf());

        Assert.Equal(2, (await w.MessagesAsync()).Count);
        Assert.All(await w.FilesAsync(), f => Assert.Equal((null, "the PDF could not be made: no browser is installed"), (f.Bytes, f.LastRefusal)));
    }

    [Fact]
    public async Task ARoomRemovedWhileItsPdfWasPrinting_IsNotFound_AndNothingIsQueued()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        w.Printer.While = async () =>
        {
            w.Printer.While = null;
            await using var admin = new HatchContext(w.Options);
            admin.ChatRooms.Remove(await admin.ChatRooms.SingleAsync(r => r.Id == room));
            await admin.SaveChangesAsync();
        };

        var result = await w.Controller().PostReadiness(room, WithPdf(), default);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(await w.MessagesAsync());
    }

    // ---- Since when, and what is left alone ----

    private static async Task<string> LinkAsync(World w, int room, ChatReadinessPostRequest body)
    {
        await PostedAsync(w.Controller(), room, body);

        return ChatMessageContent.Read((await w.MessagesAsync()).Last().Content)!.Links.Single().Url;
    }

    [Theory]
    [InlineData(1, "2026-12-09T23:00:00Z")]
    [InlineData(2, "2026-12-02T23:00:00Z")]
    [InlineData(4, "2026-11-18T23:00:00Z")]
    public async Task WithNoSentPost_ItReadsFromTheWeeksAsked(int every, string since)
    {
        var (w, _, _) = await WithAreasAsync();

        var link = await LinkAsync(w, await w.RoomAsync(), Body(every: every));

        Assert.Equal($"{Origin}/readiness?scope=OPS&since={since}", link);
    }

    [Fact]
    public async Task ItReadsFromTheLastScheduledPostThatWasSent()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.SlotAsync(room, w.Aer, new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero), sent: true);
        await w.SlotAsync(room, w.Aer, new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero), sent: false);

        var link = await LinkAsync(w, room, Body(every: 4));

        Assert.EndsWith("since=2026-12-04T08:00:00Z", link);
    }

    [Fact]
    public async Task TheSchedule_ItsLeftOutAreas_AndTheLastPost_AreLeftAsTheyWere()
    {
        var (w, ingest, _) = await WithAreasAsync();
        var room = await w.RoomAsync();
        await w.LeaveOutAsync(room, ingest);
        w.Db.ChatRoomReadinessSchedules.Add(new EfHatchChatRoomReadinessSchedule
        {
            RoomId = room, Every = 2, Weekday = DayOfWeek.Friday, At = new TimeOnly(9, 0), TimeZone = "Europe/Berlin",
            WrittenFor = "team", SetBy = "test", SetAt = Now.AddDays(-3), NextPostAt = Now.AddDays(2),
        });
        await w.Db.SaveChangesAsync();
        Task<string> ScheduleAsync() =>
            w.Db.ChatRoomReadinessSchedules.AsNoTracking().SingleAsync().ContinueWith(s => JsonSerializer.Serialize(s.Result));
        var before = await ScheduleAsync();

        await PostedAsync(w.Controller(), room, Body("client", every: 4, leaveOut: []));

        Assert.Equal(before, await ScheduleAsync());
        Assert.Equal(ingest, Assert.Single(await w.Db.ChatRoomReadinessAreas.AsNoTracking().ToListAsync()).AreaId);
        Assert.Empty(await w.Db.ChatRoomReadinessPosts.ToListAsync());
        Assert.Empty(await ReadinessPostReader.LastComposedAsync(w.Db, [room], default));
    }

    [Fact]
    public async Task WithNoAddressOfItsOwn_TheMessageHasNoLink()
    {
        var (w, _, _) = await WithAreasAsync();
        var room = await w.RoomAsync();

        await PostedAsync(w.Controller(origin: null), room);

        Assert.All(Contents(await w.MessagesAsync()), c =>
        {
            Assert.Empty(c.Links);
            Assert.Null(c.Actions);
        });
    }
}
