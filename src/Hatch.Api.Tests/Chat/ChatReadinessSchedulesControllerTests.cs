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
/// A room's readiness schedule: set, read, replace and remove, each refusal in order, the areas it leaves out,
/// what a caller whose scope hides a project does not see and does not disturb, that it never touches the
/// progress or flow schedules, and what <c>since</c> reads from the posts. The gate (admin, no key) is held by
/// <see cref="ChatReadinessSchedulesKeyRefusalTests"/>; here the controller is called directly.
/// </summary>
public class ChatReadinessSchedulesControllerTests
{
    // Wed 2026-12-02 12:00Z. A Friday 09:00 schedule in Berlin next posts on Fri 2026-12-04, 08:00Z.
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset NextFriday = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);

    // With no post yet, a weekly schedule reads from the midnight that begins the day six days before, in Berlin.
    private static readonly DateTimeOffset NoPostSince = new(2026, 11, 27, 23, 0, 0, TimeSpan.Zero);

    private static ChatReadinessScheduleRequest Weekly(
        int? every = 1, string? weekday = "friday", string? at = "09:00", string? zone = "Europe/Berlin", string? written = "client",
        params long[] leaveOut) =>
        new(every, weekday, at, zone, written, leaveOut);

    [Fact]
    public async Task ASave_ReadsBack_WithItsAreasInOrder_AndTheNextPost()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var (areaA, areaB) = (await AddAreaAsync(h.Db, a), await AddAreaAsync(h.Db, b));

        Assert.Null(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule);

        var saved = Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [areaB, areaA, areaB]), default)).Schedule!;

        Assert.Equal(1, saved.Every);
        Assert.Equal("friday", saved.Weekday);
        Assert.Equal("09:00", saved.At);
        Assert.Equal("Europe/Berlin", saved.TimeZone);
        Assert.Equal("client", saved.Written);
        Assert.Equal([areaA, areaB], saved.LeaveOut);
        Assert.Equal("Root", saved.SetBy);
        Assert.Equal(Now, saved.SetAt);
        Assert.Equal(NextFriday, saved.NextPostAt);
        Assert.Equal(NoPostSince, saved.Since);
        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule));
    }

    [Fact]
    public async Task AttachPdf_IsKept_OnThePut_AndTheGet_AndNotAskingIsFalse()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        // Left out, as a caller from before the field sends it.
        Assert.False(Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default)).Schedule!.AttachPdf);

        var asked = Value(await h.Readiness.PutReadinessSchedule(room, Weekly() with { AttachPdf = true }, default));
        Assert.True(asked.Schedule!.AttachPdf);
        Assert.True(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.AttachPdf);
        Assert.True((await h.Db.ChatRoomReadinessSchedules.AsNoTracking().SingleAsync()).AttachPdf);

        // A save replaces the whole schedule, so leaving it out turns it off again.
        Assert.False(Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default)).Schedule!.AttachPdf);
        Assert.False(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.AttachPdf);

        Assert.False(Value(await h.Readiness.PutReadinessSchedule(room, Weekly() with { AttachPdf = false }, default)).Schedule!.AttachPdf);
    }

    [Fact]
    public async Task ASecondSave_ReplacesTheFirst_AreasIncluded_AndOneRowStays()
    {
        var h = NewHarness();
        var (_, a, _) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var (one, two, three) = (await AddAreaAsync(h.Db, a), await AddAreaAsync(h.Db, a), await AddAreaAsync(h.Db, a));

        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [one, two]), default));
        h.Time.Advance(TimeSpan.FromDays(1));
        var second = Value(await h.Readiness.PutReadinessSchedule(room, Weekly(2, "monday", "07:30", "Pacific/Auckland", "team", two, three), default)).Schedule!;

        Assert.Equal([two, three], second.LeaveOut);
        Assert.Equal((2, "monday", "07:30", "Pacific/Auckland", "team"), (second.Every, second.Weekday, second.At, second.TimeZone, second.Written));
        Assert.Equal(Now.AddDays(1), second.SetAt);
        Assert.Equal(1, await h.Db.ChatRoomReadinessSchedules.CountAsync());
        Assert.Equal([two, three], await h.Db.ChatRoomReadinessAreas.Select(x => x.AreaId).OrderBy(x => x).ToListAsync());

        // A save with no leaveOut at all leaves none out.
        var bare = Value(await h.Readiness.PutReadinessSchedule(room, new ChatReadinessScheduleRequest(1, "friday", "09:00", "Europe/Berlin", "client"), default)).Schedule!;
        Assert.Empty(bare.LeaveOut);
        Assert.Empty(await h.Db.ChatRoomReadinessAreas.ToListAsync());
    }

    [Fact]
    public async Task EachField_IsRefused_InOrder_WithTheProgressRoutesSentences()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        async Task<string> Refusal(ChatReadinessScheduleRequest request) =>
            Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>((await h.Readiness.PutReadinessSchedule(room, request, default)).Result).Value);

        async Task<string> ProgressRefusal(ChatReadinessScheduleRequest r) =>
            Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(
                (await h.Reports.PutReportSchedule(room, new ChatReportScheduleRequest(r.Every, r.Weekday, r.At, r.TimeZone, r.Written), default)).Result).Value);

        var bad = new[]
        {
            new ChatReadinessScheduleRequest(3, "friday", "09:00", "Europe/Berlin", "client"),
            new ChatReadinessScheduleRequest(null, "friday", "09:00", "Europe/Berlin", "client"),
            new ChatReadinessScheduleRequest(1, "someday", "09:00", "Europe/Berlin", "client"),
            new ChatReadinessScheduleRequest(1, "friday", "9am", "Europe/Berlin", "client"),
            new ChatReadinessScheduleRequest(1, "friday", "09:00", "Mars/Olympus_Mons", "client"),
            new ChatReadinessScheduleRequest(1, "friday", "09:00", null, "client"),
            new ChatReadinessScheduleRequest(1, "friday", "09:00", "Europe/Berlin", "boss"),
            new ChatReadinessScheduleRequest(1, "friday", "09:00", "Europe/Berlin", null),
            // Two wrong at once: the first in order is the one named.
            new ChatReadinessScheduleRequest(7, "someday", "9am", "nowhere", "boss"),
        };

        foreach (var request in bad) Assert.Equal(await ProgressRefusal(request), await Refusal(request));

        Assert.Equal("every must be 1, 2 or 4 weeks", await Refusal(bad[0]));
        Assert.Equal("written must be client or team", await Refusal(bad[6]));
        Assert.Empty(await h.Db.ChatRoomReadinessSchedules.ToListAsync());
    }

    [Fact]
    public async Task AnAreaThatDoesNotExist_OrIsInAProjectTheRoomDoesNotCarry_IsRefused_NamingItsId()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, allProjects: false, chosen: [a]);
        var mine = await AddAreaAsync(h.Db, a);
        var elsewhere = await AddAreaAsync(h.Db, b);

        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [mine]), default));

        var missing = Assert.IsType<BadRequestObjectResult>((await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [mine, 999_999]), default)).Result);
        Assert.Contains("999999", (string)missing.Value!);

        var other = Assert.IsType<BadRequestObjectResult>((await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [elsewhere]), default)).Result);
        Assert.Contains(elsewhere.ToString(), (string)other.Value!);

        // The refused saves changed nothing.
        Assert.Equal([mine], Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.LeaveOut);
    }

    [Fact]
    public async Task AnAreaOfAProjectTheRoomNoLongerCarries_IsNotInTheRead_SoItCanBeSentBackOnASave()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, allProjects: false, chosen: [a, b]);
        var (areaA, areaB) = (await AddAreaAsync(h.Db, a), await AddAreaAsync(h.Db, b));
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [areaA, areaB]), default));
        Assert.Equal([areaA, areaB], Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.LeaveOut);

        // The room drops the second project: its row stays stored, but it leaves nothing out of a post now.
        h.Db.ChatRoomProjects.RemoveRange(h.Db.ChatRoomProjects.Where(p => p.RoomId == room && p.ProjectId == b));
        await h.Db.SaveChangesAsync();

        var read = Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.LeaveOut;
        Assert.Equal([areaA], read);

        // What the read answers is taken back as it is.
        var saved = Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [.. read]), default));
        Assert.Equal([areaA], saved.Schedule!.LeaveOut);
    }

    [Fact]
    public async Task ASaveByACallerWhoCannotSeeAProject_KeepsItsAreas_AndTheReadDoesNotShowThem()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var (areaA, areaB) = (await AddAreaAsync(h.Db, a), await AddAreaAsync(h.Db, b));
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [areaA, areaB]), default));

        var scoped = h.ScopedReadiness(ScopeSeed.Only(a));

        Assert.Equal([areaA], Single(await scoped.GetReadinessSchedules(null, default)).Schedule!.LeaveOut);

        // The area the caller cannot see is not one they may name.
        Assert.IsType<BadRequestObjectResult>((await scoped.PutReadinessSchedule(room, Weekly(leaveOut: [areaB]), default)).Result);

        // Saving none, as the caller sees it, takes away only what they see.
        var saved = Value(await scoped.PutReadinessSchedule(room, Weekly(leaveOut: []), default)).Schedule!;
        Assert.Empty(saved.LeaveOut);
        Assert.Equal([areaB], await h.Db.ChatRoomReadinessAreas.Select(x => x.AreaId).ToListAsync());
        Assert.Equal([areaB], Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.LeaveOut);

        // And a save that names an area they see adds it beside the one they do not.
        Value(await scoped.PutReadinessSchedule(room, Weekly(leaveOut: [areaA]), default));
        Assert.Equal([areaA, areaB], Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.LeaveOut);
    }

    [Fact]
    public async Task ADelete_IsNoContent_AlsoWhereThereWasNone_AndTakesTheAreasWithIt()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var area = await AddAreaAsync(h.Db, a);
        var hidden = await AddAreaAsync(h.Db, b);

        Assert.IsType<NoContentResult>(await h.Readiness.DeleteReadinessSchedule(room, default));

        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [area, hidden]), default));

        // Deleted by a caller who cannot see B: the schedule goes, and so does the whole list it left out.
        Assert.IsType<NoContentResult>(await h.ScopedReadiness(ScopeSeed.Only(a)).DeleteReadinessSchedule(room, default));

        Assert.Null(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule);
        Assert.Empty(await h.Db.ChatRoomReadinessSchedules.ToListAsync());
        Assert.Empty(await h.Db.ChatRoomReadinessAreas.ToListAsync());

        // A schedule saved again starts with none left out. (The other context deleted the row, so this one forgets it.)
        h.Db.ChangeTracker.Clear();
        Assert.Empty(Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default)).Schedule!.LeaveOut);
    }

    [Fact]
    public async Task ARoomThatDoesNotExist_OrCarriesNone_IsLeftOut_AndIsNotFoundOnEveryRoute()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var carries = await AddRoomAsync(h.Db, h.WorkspaceId, name: "carries");
        var none = await AddRoomAsync(h.Db, h.WorkspaceId, name: "none", allProjects: false);

        Assert.Equal([carries], Value(await h.Readiness.GetReadinessSchedules(null, default)).Select(r => r.RoomId));

        foreach (var id in new[] { none, 424_242 })
        {
            Assert.IsType<NotFoundResult>((await h.Readiness.PutReadinessSchedule(id, Weekly(), default)).Result);
            Assert.IsType<NotFoundResult>(await h.Readiness.DeleteReadinessSchedule(id, default));
            Assert.IsType<NotFoundResult>((await h.Readiness.GetNextReadinessPost(id, 1, "friday", "09:00", "Europe/Berlin", default)).Result);
        }
    }

    [Fact]
    public async Task AScopeThatHidesEveryProjectARoomCarries_DoesNotSeeIt_AndGets404()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var onlyA = await AddRoomAsync(h.Db, h.WorkspaceId, name: "a", allProjects: false, chosen: [a]);
        var onlyB = await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);
        Value(await h.Readiness.PutReadinessSchedule(onlyB, Weekly(), default));

        var scoped = h.ScopedReadiness(ScopeSeed.Only(a));

        Assert.Equal([onlyA], Value(await scoped.GetReadinessSchedules(null, default)).Select(r => r.RoomId));
        Assert.IsType<NotFoundResult>((await scoped.PutReadinessSchedule(onlyB, Weekly(), default)).Result);
        Assert.IsType<NotFoundResult>(await scoped.DeleteReadinessSchedule(onlyB, default));
        Assert.IsType<NotFoundResult>((await scoped.GetNextReadinessPost(onlyB, 1, "friday", "09:00", "Europe/Berlin", default)).Result);
        Assert.Equal(1, await h.Db.ChatRoomReadinessSchedules.CountAsync());
    }

    [Fact]
    public async Task ARoomThatCarriesMore_ThanTheCallerMaySee_SaysSo_AndProjectIdNarrowsTheList()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        await AddRoomAsync(h.Db, h.WorkspaceId, name: "all");
        var onlyB = await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);

        var scoped = Value(await h.ScopedReadiness(ScopeSeed.Only(a)).GetReadinessSchedules(null, default));
        Assert.Equal([ProjectKey(h, a)], Assert.Single(scoped).Projects);
        Assert.True(scoped[0].CarriesOthers);

        Assert.Equal(2, Value(await h.Readiness.GetReadinessSchedules([b], default)).Count);
        Assert.Equal([onlyB], Value(await h.Readiness.GetReadinessSchedules([b, b], default)).Where(r => r.Projects.Count == 1).Select(r => r.RoomId));
        Assert.Empty(Value(await h.Readiness.GetReadinessSchedules([a + b + 100], default)));
    }

    [Fact]
    public async Task TheThreeSchedules_NeverTouchOneAnother()
    {
        var h = NewHarness();
        var (_, a, _) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var area = await AddAreaAsync(h.Db, a);

        Value(await h.Reports.PutReportSchedule(room, new ChatReportScheduleRequest(2, "monday", "08:15", "Pacific/Auckland", "team"), default));
        Value(await h.Flow.PutFlowSchedule(room, new ChatFlowScheduleRequest(3, "06:00", "Europe/Berlin"), default));
        var report = await StoredReport(h);
        var flow = await StoredFlow(h);
        var before = await StoredRoom(h);

        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [area]), default));
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(4, "sunday", "10:00"), default));
        Assert.IsType<NoContentResult>(await h.Readiness.DeleteReadinessSchedule(room, default));

        Assert.Equal(report, await StoredReport(h));
        Assert.Equal(flow, await StoredFlow(h));
        Assert.Equal(before, await StoredRoom(h));

        // And the other way round: removing the others leaves the readiness schedule alone.
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(leaveOut: [area]), default));
        var readiness = Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule;
        Assert.IsType<NoContentResult>(await h.Reports.DeleteReportSchedule(room, default));
        Assert.IsType<NoContentResult>(await h.Flow.DeleteFlowSchedule(room, default));
        Assert.Equal(JsonSerializer.Serialize(readiness), JsonSerializer.Serialize(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule));
    }

    [Fact]
    public async Task ThePreview_AndTheSave_AreOneReckoning_AndThePreviewSavesNothing()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        foreach (var (every, day, at, zone) in new[] { (1, "friday", "09:00", "Pacific/Auckland"), (2, "sunday", "02:30", "Europe/Berlin"), (4, "wednesday", "12:00", "America/New_York") })
        {
            var preview = Value(await h.Readiness.GetNextReadinessPost(room, every, day, at, zone, default));
            Assert.Null(Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule);

            var saved = Value(await h.Readiness.PutReadinessSchedule(room, Weekly(every, day, at, zone), default)).Schedule!;
            Assert.Equal(preview, new ChatReadinessNextPostDto(saved.NextPostAt, saved.Since));
            Assert.IsType<NoContentResult>(await h.Readiness.DeleteReadinessSchedule(room, default));
        }

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Readiness.GetNextReadinessPost(room, 3, "friday", "09:00", "Europe/Berlin", default)).Result);
        Assert.Equal("every must be 1, 2 or 4 weeks", refused.Value);
    }

    [Fact]
    public async Task AStoredZoneTheHostNoLongerKnows_StillReads_InUtc()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        h.Db.ChatRoomReadinessSchedules.Add(new EfHatchChatRoomReadinessSchedule
        {
            RoomId = room, Every = 1, Weekday = DayOfWeek.Friday, At = new TimeOnly(9, 0), TimeZone = "Mars/Olympus_Mons", WrittenFor = "team",
            SetBy = "Root", SetAt = Now, NextPostAt = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero),
        });
        await h.Db.SaveChangesAsync();

        var read = Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!;

        Assert.Equal("Mars/Olympus_Mons", read.TimeZone);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero), read.Since);
    }

    [Fact]
    public async Task TheRead_CarriesNoChannelId_NoToken_AndNoPartOfOne()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, channelId: "C0SECRETCHANNEL", name: "general");

        var json = JsonSerializer.Serialize(Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default)))
            + JsonSerializer.Serialize(Value(await h.Readiness.GetReadinessSchedules(null, default)));

        Assert.DoesNotContain("C0SECRETCHANNEL", json);
        Assert.DoesNotContain("TACME", json);
        Assert.DoesNotContain("sealed", json);
        Assert.Contains("general", json);

        foreach (var type in new[] { typeof(ChatReadinessScheduleRowDto), typeof(ChatReadinessScheduleDto), typeof(ChatReadinessNextPostDto) })
        {
            var names = type.GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();
            Assert.DoesNotContain(names, n => n.Contains("token") || n.Contains("externalid") || n == "channelid");
        }
    }

    // ---- since: when the room's last readiness post was composed ----

    private static readonly DateTimeOffset First = new(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Second = new(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Since_IsTheLastPostComposed_WhereEveryMessageOfItWasSent()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default));

        Assert.Equal(NoPostSince, await SinceAsync(h));

        await AddSlotAsync(h.Db, room, First, (a, Sent), (b, Sent));
        Assert.Equal(First, await SinceAsync(h));
    }

    [Fact]
    public async Task ASlotWithAMessageDropped_OrWaiting_DoesNotCount_SoTheOneBeforeIt_Does()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default));
        await AddSlotAsync(h.Db, room, First, (a, Sent), (b, Sent));

        // One of two is sent and the other waits: the slot is not whole.
        var waiting = await AddSlotAsync(h.Db, room, Second, (a, Sent), (b, Waiting));
        Assert.Equal(First, await SinceAsync(h));

        // The waiting one is dropped instead: still not whole.
        var dropped = await h.Db.ChatMessages.SingleAsync(m => m.Subject == waiting[1]);
        dropped.DroppedAt = Second;
        await h.Db.SaveChangesAsync();
        Assert.Equal(First, await SinceAsync(h));

        // Marked sent, the slot counts and is the last.
        dropped.DroppedAt = null;
        dropped.SentRevision = dropped.Revision;
        await h.Db.SaveChangesAsync();
        Assert.Equal(Second, await SinceAsync(h));
    }

    [Fact]
    public async Task ASlotWithOnlyDroppedOrWaitingMessages_IsNoPostAtAll()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default));

        await AddSlotAsync(h.Db, room, First, (a, Dropped), (b, Waiting));

        Assert.Equal(NoPostSince, await SinceAsync(h));
    }

    [Fact]
    public async Task AMessageEditedAfterItWasSent_IsWaitingAgain_AndItsSlotDoesNotCount()
    {
        var h = NewHarness();
        var (_, a, _) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default));
        var slot = await AddSlotAsync(h.Db, room, First, (a, Sent));

        (await h.Db.ChatMessages.SingleAsync(m => m.Subject == slot[0])).Revision = 2;
        await h.Db.SaveChangesAsync();

        Assert.Equal(NoPostSince, await SinceAsync(h));
    }

    [Fact]
    public async Task APostOnlyThisRoomHas_AndAProgressReportPost_AreNotAnotherRoomsReadiness()
    {
        var h = NewHarness();
        var (_, a, _) = await SeedAsync(h);
        var mine = await AddRoomAsync(h.Db, h.WorkspaceId, name: "mine");
        var other = await AddRoomAsync(h.Db, h.WorkspaceId, name: "other");
        Value(await h.Readiness.PutReadinessSchedule(mine, Weekly(), default));
        Value(await h.Readiness.PutReadinessSchedule(other, Weekly(), default));
        await AddSlotAsync(h.Db, other, First, (a, Sent));

        // A progress report, sent, with a subject of its own, is not a readiness post.
        h.Db.ChatRoomReportPosts.Add(new EfHatchChatRoomReportPost { RoomId = mine, Subject = "report:x", CoversFrom = First.AddDays(-7), CoversTo = Second });
        h.Db.ChatMessages.Add(new EfHatchChatMessage
        {
            RoomId = mine, WorkspaceId = h.WorkspaceId, Kind = "report", Subject = "report:x", Content = "{}", Revision = 1, SentRevision = 1, QueuedAt = Second, PendingSince = Second,
        });
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Readiness.GetReadinessSchedules(null, default));
        Assert.Equal(NoPostSince, rows.Single(r => r.RoomId == mine).Schedule!.Since);
        Assert.Equal(First, rows.Single(r => r.RoomId == other).Schedule!.Since);
    }

    [Fact]
    public async Task ACallerWhoCannotSeeOneProjectOfASlot_ReadsTheSlotAsItIs()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        Value(await h.Readiness.PutReadinessSchedule(room, Weekly(), default));

        // Both of the slot's messages were sent. The caller sees A; B's message is hidden by the message filter.
        await AddSlotAsync(h.Db, room, First, (a, Sent), (b, Sent));
        var scoped = h.ScopedReadiness(ScopeSeed.Only(a));
        Assert.Equal(First, Single(await scoped.GetReadinessSchedules(null, default)).Schedule!.Since);
        Assert.Equal(First, Value(await scoped.GetNextReadinessPost(room, 1, "friday", "09:00", "Europe/Berlin", default)).Since);

        // B's message is still waiting. The slot is not whole, and the caller is told so all the same.
        await AddSlotAsync(h.Db, room, Second, (a, Sent), (b, Waiting));
        Assert.Equal(First, Single(await scoped.GetReadinessSchedules(null, default)).Schedule!.Since);
        Assert.Equal(First, await SinceAsync(h));
    }

    // ---- helpers ----

    private const string Sent = "sent";
    private const string Waiting = "waiting";
    private const string Dropped = "dropped";

    private static async Task<DateTimeOffset> SinceAsync(Harness h) =>
        Single(await h.Readiness.GetReadinessSchedules(null, default)).Schedule!.Since;

    /// <summary>One slot of a room: a post row and a <c>readiness</c> message for each project, written straight to the tables. Returns the subjects.</summary>
    private static async Task<List<string>> AddSlotAsync(HatchContext db, int room, DateTimeOffset composed, params (int Project, string State)[] messages)
    {
        var workspace = await db.ChatRooms.Where(r => r.Id == room).Select(r => r.WorkspaceId).SingleAsync();
        var subjects = new List<string>();

        foreach (var (project, state) in messages)
        {
            var subject = $"readiness:{room}:{project}:{composed.ToUnixTimeSeconds()}";
            subjects.Add(subject);
            db.ChatRoomReadinessPosts.Add(new EfHatchChatRoomReadinessPost
            {
                RoomId = room, ProjectId = project, Subject = subject, ReadSince = composed.AddDays(-7), ComposedAt = composed,
            });
            db.ChatMessages.Add(new EfHatchChatMessage
            {
                RoomId = room, WorkspaceId = workspace, ProjectId = project, Kind = "readiness", Subject = subject, Content = "{}", Revision = 1,
                SentRevision = state == Sent ? 1 : 0, QueuedAt = composed, PendingSince = composed, DroppedAt = state == Dropped ? composed : null,
            });
        }

        await db.SaveChangesAsync();

        return subjects;
    }

    private static async Task<long> AddAreaAsync(HatchContext db, int project)
    {
        var area = new EfHatchArea { ProjectId = project, Position = await db.Areas.IgnoreQueryFilters().CountAsync(), Name = $"Area {Guid.NewGuid():N}"[..14], CreatedBy = "Root", CreatedAt = Now, UpdatedAt = Now };
        db.Areas.Add(area);
        await db.SaveChangesAsync();

        return area.Id;
    }

    private static ChatReadinessScheduleRowDto Single(ActionResult<IReadOnlyList<ChatReadinessScheduleRowDto>> result) => Assert.Single(Value(result));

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

    private static async Task<string> StoredRoom(Harness h)
    {
        var r = await h.Db.ChatRooms.AsNoTracking().SingleAsync();
        var projects = await h.Db.ChatRoomProjects.AsNoTracking().Select(p => p.ProjectId).OrderBy(p => p).ToListAsync();

        return $"{r.Id}/{r.Changelog}/{r.Questions}/{r.Problems}/{r.AllProjects}/{r.UpdatedAt:O}/{string.Join(",", projects)}";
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
            Readiness = Readiness(db, time),
            Flow = new ChatFlowSchedulesController(db, new StubCaller("Root"), time, NullLogger<ChatFlowSchedulesController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            },
            Reports = Reports(db, options, time),
        };
    }

    private static ChatReadinessSchedulesController Readiness(HatchContext db, TimeProvider time) =>
        new(db, new StubCaller("Root"), time, NullLogger<ChatReadinessSchedulesController>.Instance)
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
        public required ChatReadinessSchedulesController Readiness { get; init; }
        public required ChatFlowSchedulesController Flow { get; init; }
        public required ChatReportSchedulesController Reports { get; init; }
        public int WorkspaceId { get; set; }

        /// <summary>A second controller over the same database, scoped as <paramref name="visible"/> sees it.</summary>
        public ChatReadinessSchedulesController ScopedReadiness(VisibleProjects visible) =>
            ChatReadinessSchedulesControllerTests.Readiness(ScopeSeed.Request(Options, visible), Time);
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
