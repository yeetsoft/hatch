using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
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
/// A room's flow schedule: set, read, replace and remove, each refusal in order, what a caller whose scope
/// hides a room's projects does not see, and that the flow schedule and the progress report schedule never
/// touch one another. The gate (admin, no key) is held by <see cref="ChatFlowSchedulesKeyRefusalTests"/>;
/// here the controller is called directly. The clock arithmetic is <see cref="FlowScheduleClockTests"/>.
/// </summary>
public class ChatFlowSchedulesControllerTests
{
    // Wed 2026-12-02 12:00Z, which is 13:00 in Berlin (+1). The next slot at the defaults (09:00, every 4) is
    // 17:00 in Berlin, 16:00Z, and it is not the daily one.
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SeventeenInBerlin = new(2026, 12, 2, 16, 0, 0, TimeSpan.Zero);

    private static ChatFlowScheduleRequest Flow(int? everyHours = null, string? startsAt = null, string? timeZone = "Europe/Berlin") =>
        new(everyHours, startsAt, timeZone);

    [Fact]
    public async Task WithNoEveryHoursAndNoStartsAt_ItSavesFourAndNine()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Assert.Null(Single(await h.Flow.GetFlowSchedules(null, default)).Schedule);

        var saved = Value(await h.Flow.PutFlowSchedule(room, Flow(), default)).Schedule!;

        Assert.Equal(4, saved.EveryHours);
        Assert.Equal("09:00", saved.StartsAt);
        Assert.Equal("Europe/Berlin", saved.TimeZone);
        Assert.Equal("Root", saved.SetBy);
        Assert.Equal(Now, saved.SetAt);
        Assert.Equal(SeventeenInBerlin, saved.NextPostAt);
        Assert.False(saved.NextIsDaily);
        Assert.Equal(saved, Single(await h.Flow.GetFlowSchedules(null, default)).Schedule);
    }

    [Fact]
    public async Task TheNextPost_CanBeTheDailyOne()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        // Every 24 hours from 09:00: the next is Thu 12-03 09:00 in Berlin, 08:00Z, and it is the daily one.
        var saved = Value(await h.Flow.PutFlowSchedule(room, Flow(24), default)).Schedule!;

        Assert.Equal(new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero), saved.NextPostAt);
        Assert.True(saved.NextIsDaily);
        Assert.True(Single(await h.Flow.GetFlowSchedules(null, default)).Schedule!.NextIsDaily);
    }

    [Fact]
    public async Task Replace_IsInPlace_AndTheWholeScheduleGoesBackToItsDefaults()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Value(await h.Flow.PutFlowSchedule(room, Flow(6, "07:30", "America/New_York"), default));
        h.Time.Advance(TimeSpan.FromHours(2));

        var replaced = Value(await h.Flow.PutFlowSchedule(room, Flow(timeZone: "Europe/Berlin"), default)).Schedule!;

        Assert.Equal(4, replaced.EveryHours);
        Assert.Equal("09:00", replaced.StartsAt);
        Assert.Equal("Europe/Berlin", replaced.TimeZone);
        Assert.Equal(Now.AddHours(2), replaced.SetAt);
        Assert.Equal(1, await h.Db.ChatRoomFlowSchedules.CountAsync());
    }

    [Fact]
    public async Task Delete_RemovesIt_AndWhereThereWasNone_Answers204()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Assert.IsType<NoContentResult>(await h.Flow.DeleteFlowSchedule(room, default));

        Value(await h.Flow.PutFlowSchedule(room, Flow(), default));
        Assert.IsType<NoContentResult>(await h.Flow.DeleteFlowSchedule(room, default));

        Assert.Null(Single(await h.Flow.GetFlowSchedules(null, default)).Schedule);
        Assert.Equal(0, await h.Db.ChatRoomFlowSchedules.CountAsync());
    }

    [Theory]
    [InlineData(5, "09:00", "Europe/Berlin", "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24")]
    [InlineData(0, "09:00", "Europe/Berlin", "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24")]
    [InlineData(4, "9:00", "Europe/Berlin", "startsAt must be a time of day as HH:mm, such as 09:00")]
    [InlineData(4, "24:00", "Europe/Berlin", "startsAt must be a time of day as HH:mm, such as 09:00")]
    [InlineData(4, "09:60", "Europe/Berlin", "startsAt must be a time of day as HH:mm, such as 09:00")]
    [InlineData(4, "", "Europe/Berlin", "startsAt must be a time of day as HH:mm, such as 09:00")]
    [InlineData(4, "09:00", null, "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData(4, "09:00", "  ", "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData(4, "09:00", "Mars/Olympus_Mons", "the server does not know a time zone called Mars/Olympus_Mons")]
    public async Task EachBadField_IsABadRequest_ThatSaysWhatIsWrong_AndSavesNothing(int everyHours, string startsAt, string? timeZone, string refusal)
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var put = await h.Flow.PutFlowSchedule(room, Flow(everyHours, startsAt, timeZone), default);
        var next = await h.Flow.GetNextFlowPost(room, everyHours, startsAt, timeZone, default);

        Assert.Equal(refusal, Assert.IsType<BadRequestObjectResult>(put.Result).Value);
        Assert.Equal(refusal, Assert.IsType<BadRequestObjectResult>(next.Result).Value);
        Assert.Equal(0, await h.Db.ChatRoomFlowSchedules.CountAsync());
    }

    [Fact]
    public async Task OnlyTheFirstThatFails_IsSaid_InTheOrderRoomEveryHoursStartsAtZone()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var all = await h.Flow.PutFlowSchedule(room, Flow(7, "nope", "Mars/Olympus_Mons"), default);
        var noEvery = await h.Flow.PutFlowSchedule(room, Flow(4, "nope", "Mars/Olympus_Mons"), default);
        var noStart = await h.Flow.PutFlowSchedule(room, Flow(4, "09:00", "Mars/Olympus_Mons"), default);

        Assert.Equal(ChatFlowReportController.EveryHoursRefusal, Assert.IsType<BadRequestObjectResult>(all.Result).Value);
        Assert.Equal(ChatFlowSchedulesController.StartsAtRefusal, Assert.IsType<BadRequestObjectResult>(noEvery.Result).Value);
        Assert.Contains("Mars/Olympus_Mons", (string)Assert.IsType<BadRequestObjectResult>(noStart.Result).Value!);

        // The room comes before all of them: an unknown room is 404 whatever the body.
        Assert.IsType<NotFoundResult>((await h.Flow.PutFlowSchedule(room + 99, Flow(7, "nope", null), default)).Result);
    }

    [Fact]
    public async Task ThePreview_IsTheSavedPost_ForTheSameSchedule_AndSavesNothing()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var preview = Value(await h.Flow.GetNextFlowPost(room, 4, "09:00", "Europe/Berlin", default));
        Assert.Equal(0, await h.Db.ChatRoomFlowSchedules.CountAsync());

        var saved = Value(await h.Flow.PutFlowSchedule(room, Flow(4, "09:00"), default)).Schedule!;

        Assert.Equal(saved.NextPostAt, preview.NextPostAt);
        Assert.Equal(saved.NextIsDaily, preview.NextIsDaily);
        Assert.Equal(SeventeenInBerlin, preview.NextPostAt);

        // Left out, the preview takes the same defaults.
        Assert.Equal(preview, Value(await h.Flow.GetNextFlowPost(room, null, null, "Europe/Berlin", default)));
    }

    [Fact]
    public async Task AnUnknownRoom_IsNotFound_OnEveryRoute()
    {
        var h = NewHarness();
        await SeedAsync(h);

        Assert.IsType<NotFoundResult>((await h.Flow.PutFlowSchedule(999, Flow(), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Flow.DeleteFlowSchedule(999, default));
        Assert.IsType<NotFoundResult>((await h.Flow.GetNextFlowPost(999, 4, "09:00", "Europe/Berlin", default)).Result);
        Assert.Empty(Value(await h.Flow.GetFlowSchedules(null, default)));
    }

    [Fact]
    public async Task ARoomThatCarriesNone_IsLeftOut_AndIsNotFoundOnItsRoutes()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var carries = await AddRoomAsync(h.Db, h.WorkspaceId, name: "carries");
        var none = await AddRoomAsync(h.Db, h.WorkspaceId, name: "none", allProjects: false);

        Assert.Equal([carries], Value(await h.Flow.GetFlowSchedules(null, default)).Select(r => r.RoomId));
        Assert.IsType<NotFoundResult>((await h.Flow.PutFlowSchedule(none, Flow(), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Flow.DeleteFlowSchedule(none, default));
        Assert.IsType<NotFoundResult>((await h.Flow.GetNextFlowPost(none, 4, "09:00", "Europe/Berlin", default)).Result);
    }

    [Fact]
    public async Task AScopeThatHidesEveryProjectARoomCarries_DoesNotSeeIt_AndGets404()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var onlyA = await AddRoomAsync(h.Db, h.WorkspaceId, name: "a", allProjects: false, chosen: [a]);
        var onlyB = await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);
        Value(await h.Flow.PutFlowSchedule(onlyB, Flow(), default));

        var scoped = h.ScopedFlow(ScopeSeed.Only(a));

        Assert.Equal([onlyA], Value(await scoped.GetFlowSchedules(null, default)).Select(r => r.RoomId));
        Assert.IsType<NotFoundResult>((await scoped.PutFlowSchedule(onlyB, Flow(), default)).Result);
        Assert.IsType<NotFoundResult>(await scoped.DeleteFlowSchedule(onlyB, default));
        Assert.IsType<NotFoundResult>((await scoped.GetNextFlowPost(onlyB, 4, "09:00", "Europe/Berlin", default)).Result);

        // The refused delete removed nothing.
        Assert.Equal(1, await h.Db.ChatRoomFlowSchedules.CountAsync());
    }

    [Fact]
    public async Task ARoomThatCarriesMore_ThanTheCallerMaySee_SaysSo_AndProjectIdNarrowsTheList()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        await AddRoomAsync(h.Db, h.WorkspaceId, name: "all");
        var onlyB = await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);

        var scoped = Value(await h.ScopedFlow(ScopeSeed.Only(a)).GetFlowSchedules(null, default));
        Assert.Equal([ProjectKey(h, a)], Assert.Single(scoped).Projects);
        Assert.True(scoped[0].CarriesOthers);

        var forB = Value(await h.Flow.GetFlowSchedules([b], default));
        Assert.Equal(2, forB.Count);
        Assert.Equal([onlyB], Value(await h.Flow.GetFlowSchedules([b, b], default)).Where(r => r.Projects.Count == 1).Select(r => r.RoomId));
        Assert.Empty(Value(await h.Flow.GetFlowSchedules([a + b + 100], default)));
    }

    [Fact]
    public async Task TheFlowSchedule_AndTheReportSchedule_NeverTouchOneAnother()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Value(await h.Reports.PutReportSchedule(room, new ChatReportScheduleRequest(2, "monday", "08:15", "Pacific/Auckland", "team"), default));
        var report = await StoredReport(h);

        // Saving, replacing and removing a flow schedule leaves the report schedule as it was.
        Value(await h.Flow.PutFlowSchedule(room, Flow(), default));
        Value(await h.Flow.PutFlowSchedule(room, Flow(2, "10:00"), default));
        Assert.Equal(report, await StoredReport(h));
        Assert.IsType<NoContentResult>(await h.Flow.DeleteFlowSchedule(room, default));
        Assert.Equal(report, await StoredReport(h));

        // And the other way round: the flow schedule stays while the report schedule is replaced, then removed.
        Value(await h.Flow.PutFlowSchedule(room, Flow(3, "06:00"), default));
        var flow = await StoredFlow(h);
        h.Time.Advance(TimeSpan.FromDays(2));
        Value(await h.Reports.PutReportSchedule(room, new ChatReportScheduleRequest(1, "friday", "09:00", "Europe/Berlin", "client"), default));
        Assert.Equal(flow, await StoredFlow(h));
        Assert.IsType<NoContentResult>(await h.Reports.DeleteReportSchedule(room, default));
        Assert.Equal(flow, await StoredFlow(h));
    }

    [Fact]
    public async Task TheRead_CarriesNoChannelId_NoToken_AndNoPartOfOne()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, channelId: "C0SECRETCHANNEL", name: "general");

        var json = JsonSerializer.Serialize(Value(await h.Flow.PutFlowSchedule(room, Flow(), default)))
            + JsonSerializer.Serialize(Value(await h.Flow.GetFlowSchedules(null, default)));

        Assert.DoesNotContain("C0SECRETCHANNEL", json);
        Assert.DoesNotContain("TACME", json);
        Assert.DoesNotContain("sealed", json);
        Assert.Contains("general", json);

        foreach (var type in new[] { typeof(ChatFlowScheduleRowDto), typeof(ChatFlowScheduleDto), typeof(ChatFlowNextPostDto) })
        {
            var names = type.GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();
            Assert.DoesNotContain(names, n => n.Contains("token") || n.Contains("externalid") || n == "channelid");
        }
    }

    [Fact]
    public async Task AStoredZoneTheHostNoLongerKnows_StillReads_InUtc()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        h.Db.ChatRoomFlowSchedules.Add(new EfHatchChatRoomFlowSchedule
        {
            RoomId = room, EveryHours = 4, StartsAt = new TimeOnly(9, 0), TimeZone = "Mars/Olympus_Mons", SetBy = "Root", SetAt = Now,
            NextPostAt = new DateTimeOffset(2026, 12, 2, 13, 0, 0, TimeSpan.Zero),
        });
        await h.Db.SaveChangesAsync();

        // 13:00Z is a slot of 09:00 every 4 in UTC, and not the daily one.
        var read = Single(await h.Flow.GetFlowSchedules(null, default)).Schedule!;
        Assert.Equal("Mars/Olympus_Mons", read.TimeZone);
        Assert.False(read.NextIsDaily);
    }

    private static ChatFlowScheduleRowDto Single(ActionResult<IReadOnlyList<ChatFlowScheduleRowDto>> result) => Assert.Single(Value(result));

    private static string ProjectKey(Harness h, int id) => h.Db.Projects.AsNoTracking().Single(p => p.Id == id).Key;

    private static async Task<string> StoredReport(Harness h)
    {
        var s = await h.Db.ChatRoomReportSchedules.AsNoTracking().SingleAsync();

        return $"{s.RoomId}/{s.Every}/{s.Weekday}/{s.At:HH:mm}/{s.TimeZone}/{s.WrittenFor}/{s.SetBy}/{s.SetAt:O}/{s.NextPostAt:O}";
    }

    private static async Task<string> StoredFlow(Harness h)
    {
        var s = await h.Db.ChatRoomFlowSchedules.AsNoTracking().SingleAsync();

        return $"{s.RoomId}/{s.EveryHours}/{s.StartsAt:HH:mm}/{s.TimeZone}/{s.SetBy}/{s.SetAt:O}/{s.NextPostAt:O}";
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}");

    /// <summary>One workspace, "Acme", bound to two projects. Returns its id and the two project ids.</summary>
    private static async Task<(int WorkspaceId, int A, int B)> SeedAsync(Harness h)
    {
        var a = new EfHatchProject { Key = "AAA", Name = "AAA", CreatedAt = Now };
        var b = new EfHatchProject { Key = "BBB", Name = "BBB", CreatedAt = Now };
        h.Db.Projects.AddRange(a, b);
        var acme = new EfHatchChatWorkspace { Provider = "fake", ExternalId = "TACME", Name = "Acme", Token = "sealed-token", CreatedAt = Now, UpdatedAt = Now };
        h.Db.ChatWorkspaces.Add(acme);
        await h.Db.SaveChangesAsync();

        h.Db.ChatWorkspaceProjects.AddRange(
            new EfHatchChatWorkspaceProject { WorkspaceId = acme.Id, ProjectId = a.Id, CreatedAt = Now },
            new EfHatchChatWorkspaceProject { WorkspaceId = acme.Id, ProjectId = b.Id, CreatedAt = Now });
        await h.Db.SaveChangesAsync();

        h.WorkspaceId = acme.Id;

        return (acme.Id, a.Id, b.Id);
    }

    private static async Task<int> AddRoomAsync(
        HatchContext db, int workspaceId, string name = "general", string? channelId = null, bool allProjects = true, int[]? chosen = null)
    {
        var room = new EfHatchChatRoom
        {
            WorkspaceId = workspaceId,
            ExternalId = channelId ?? $"C{Guid.NewGuid():N}"[..12],
            Name = name,
            AllProjects = allProjects,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        db.ChatRooms.Add(room);
        await db.SaveChangesAsync();

        foreach (var p in chosen ?? [])
            db.ChatRoomProjects.Add(new EfHatchChatRoomProject { RoomId = room.Id, WorkspaceId = workspaceId, ProjectId = p });
        await db.SaveChangesAsync();

        return room.Id;
    }

    private static Harness NewHarness()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var time = new FakeTimeProvider(Now);

        return new Harness
        {
            Db = db,
            Options = options,
            Time = time,
            Flow = Flow(db, time),
            Reports = Reports(db, options, time),
        };
    }

    private static ChatFlowSchedulesController Flow(HatchContext db, TimeProvider time) =>
        new(db, new StubCaller("Root"), time, NullLogger<ChatFlowSchedulesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static ChatReportSchedulesController Reports(HatchContext db, DbContextOptions<HatchContext> options, TimeProvider time) =>
        new(db, new StubCaller("Root"), time, new ChatOutbox(db, time),
            new ReportPoster(db, options, new ChatLinks(Options.Create(new HatchOptions())), new StubActorDirectory(), time),
            new ReportPdf(db, new StubReportPrinter(), options, new StubActorDirectory(), time),
            NullLogger<ChatReportSchedulesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required ChatFlowSchedulesController Flow { get; init; }
        public required ChatReportSchedulesController Reports { get; init; }
        public int WorkspaceId { get; set; }

        /// <summary>A second controller over the same database, scoped as <paramref name="visible"/> sees it.</summary>
        public ChatFlowSchedulesController ScopedFlow(VisibleProjects visible) =>
            ChatFlowSchedulesControllerTests.Flow(ScopeSeed.Request(Options, visible), Time);
    }

    private sealed class StubCaller(string name) : ICallerIdentity
    {
        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);
        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);
        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult<EfApiKey?>(null);
        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);
        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(false);
        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(name);
    }
}
