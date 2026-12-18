using System.Security.Cryptography;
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
/// A room's report schedule: set, read, replace and remove, each refusal, what a
/// caller whose scope hides a room's projects does not see, and that the room's
/// switches and projects and its schedule never touch one another. The gate
/// (admin, person-only for writes) is held by
/// <see cref="ChatReportScheduleKeyRefusalTests"/>; here the controller is called
/// directly. The clock arithmetic is <see cref="ReportScheduleClockTests"/>.
/// </summary>
public class ChatReportSchedulesControllerTests
{
    // Wed 2026-12-02 12:00Z. The next Friday 09:00 in Berlin (+1) is Fri 12-04 at 08:00Z.
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FridayNineInBerlin = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);

    private static ChatReportScheduleRequest Weekly(
        int? every = 1, string? weekday = "friday", string? at = "09:00", string? timeZone = "Europe/Berlin", string? writtenFor = "client") =>
        new(every, weekday, at, timeZone, writtenFor);

    [Fact]
    public async Task Set_Read_Replace_Remove()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Assert.Null(Single(await h.Schedules.GetReportSchedules(null, default)).Schedule);

        var set = Value(await h.Schedules.PutReportSchedule(room, Weekly(), default));
        var saved = set.Schedule!;
        Assert.Equal(room, set.RoomId);
        Assert.Equal(1, saved.Every);
        Assert.Equal("friday", saved.Weekday);
        Assert.Equal("09:00", saved.At);
        Assert.Equal("Europe/Berlin", saved.TimeZone);
        Assert.Equal("client", saved.Written);
        Assert.Equal("Root", saved.SetBy);
        Assert.Equal(Now, saved.SetAt);
        Assert.Equal(FridayNineInBerlin, saved.NextPostAt);
        Assert.Equal(FridayNineInBerlin, saved.NextCovers.To);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 23, 0, 0, TimeSpan.Zero), saved.NextCovers.From);

        var read = Single(await h.Schedules.GetReportSchedules(null, default));
        Assert.Equal(saved, read.Schedule);
        Assert.Equal([ProjectKey(h, a), ProjectKey(h, b)], read.Projects.Order());

        h.Time.Advance(TimeSpan.FromDays(3));
        var replaced = Value(await h.Schedules.PutReportSchedule(room, Weekly(4, "Monday", "17:30", "America/New_York", "team"), default)).Schedule!;
        Assert.Equal(4, replaced.Every);
        Assert.Equal("monday", replaced.Weekday);
        Assert.Equal("17:30", replaced.At);
        Assert.Equal("America/New_York", replaced.TimeZone);
        Assert.Equal("team", replaced.Written);
        Assert.Equal(Now.AddDays(3), replaced.SetAt);

        // Sat 12-05 12:00Z; the next Monday 17:30 in New York (-5) is Mon 12-07 22:30Z, and four weeks cover 27 days back from its day.
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 22, 30, 0, TimeSpan.Zero), replaced.NextPostAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 10, 5, 0, 0, TimeSpan.Zero), replaced.NextCovers.From);
        Assert.Equal(1, await h.Db.ChatRoomReportSchedules.CountAsync());

        Assert.IsType<NoContentResult>(await h.Schedules.DeleteReportSchedule(room, default));
        Assert.Null(Single(await h.Schedules.GetReportSchedules(null, default)).Schedule);
        Assert.Equal(0, await h.Db.ChatRoomReportSchedules.CountAsync());
    }

    [Fact]
    public async Task AttachPdf_IsKept_OnThePut_AndTheGet_AndNotAskingIsFalse()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        // Left out, as a caller from before the field sends it.
        Assert.False(Value(await h.Schedules.PutReportSchedule(room, Weekly(), default)).Schedule!.AttachPdf);

        var asked = Value(await h.Schedules.PutReportSchedule(room, Weekly() with { AttachPdf = true }, default));
        Assert.True(asked.Schedule!.AttachPdf);
        Assert.True(Single(await h.Schedules.GetReportSchedules(null, default)).Schedule!.AttachPdf);
        Assert.True((await h.Db.ChatRoomReportSchedules.AsNoTracking().SingleAsync()).AttachPdf);

        // A save replaces the whole schedule, so null turns it off again.
        Assert.False(Value(await h.Schedules.PutReportSchedule(room, Weekly(), default)).Schedule!.AttachPdf);
        Assert.False(Single(await h.Schedules.GetReportSchedules(null, default)).Schedule!.AttachPdf);

        Assert.False(Value(await h.Schedules.PutReportSchedule(room, Weekly() with { AttachPdf = false }, default)).Schedule!.AttachPdf);
    }

    [Theory]
    [InlineData("{}", null)]
    [InlineData("{\"attachPdf\":null}", null)]
    [InlineData("{\"attachPdf\":true}", true)]
    public void AttachPdf_ReadsFromEitherRequest_AsTheWireSendsIt(string json, bool? expected)
    {
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        Assert.Equal(expected, System.Text.Json.JsonSerializer.Deserialize<ChatReportScheduleRequest>(json, options)!.AttachPdf);
        Assert.Equal(expected, System.Text.Json.JsonSerializer.Deserialize<ChatReportPostRequest>(json, options)!.AttachPdf);
    }

    [Fact]
    public async Task Saving_WorksOutTheNextPostAfresh_FromNow()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var first = Value(await h.Schedules.PutReportSchedule(room, Weekly(), default)).Schedule!;
        Assert.Equal(FridayNineInBerlin, first.NextPostAt);

        // Sat 12-05 12:00Z: the same schedule saved again posts on Fri 12-11, 08:00Z.
        h.Time.Advance(TimeSpan.FromDays(3));
        var again = Value(await h.Schedules.PutReportSchedule(room, Weekly(), default)).Schedule!;

        Assert.Equal(new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero), again.NextPostAt);
    }

    [Fact]
    public async Task Delete_WhereThereWasNone_Answers204()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Assert.IsType<NoContentResult>(await h.Schedules.DeleteReportSchedule(room, default));
        Assert.IsType<NoContentResult>(await h.Schedules.DeleteReportSchedule(room, default));
    }

    [Fact]
    public async Task TheWeekday_IsReadWithoutRegardToCase_AndAnsweredInLowerCase()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var set = Value(await h.Schedules.PutReportSchedule(room, Weekly(weekday: "FRIDAY"), default)).Schedule!;

        Assert.Equal("friday", set.Weekday);
    }

    [Theory]
    [InlineData(null, "friday", "09:00", "Europe/Berlin", "client", "every must be 1, 2 or 4 weeks")]
    [InlineData(3, "friday", "09:00", "Europe/Berlin", "client", "every must be 1, 2 or 4 weeks")]
    [InlineData(0, "friday", "09:00", "Europe/Berlin", "client", "every must be 1, 2 or 4 weeks")]
    [InlineData(1, "someday", "09:00", "Europe/Berlin", "client", "weekday must be a day of the week, such as friday")]
    [InlineData(1, "3", "09:00", "Europe/Berlin", "client", "weekday must be a day of the week, such as friday")]
    [InlineData(1, null, "09:00", "Europe/Berlin", "client", "weekday must be a day of the week, such as friday")]
    [InlineData(1, "friday", "9:00", "Europe/Berlin", "client", "at must be a time of day as HH:mm, such as 09:00")]
    [InlineData(1, "friday", "24:00", "Europe/Berlin", "client", "at must be a time of day as HH:mm, such as 09:00")]
    [InlineData(1, "friday", "09:60", "Europe/Berlin", "client", "at must be a time of day as HH:mm, such as 09:00")]
    [InlineData(1, "friday", "09:00:00", "Europe/Berlin", "client", "at must be a time of day as HH:mm, such as 09:00")]
    [InlineData(1, "friday", "9am", "Europe/Berlin", "client", "at must be a time of day as HH:mm, such as 09:00")]
    [InlineData(1, "friday", null, "Europe/Berlin", "client", "at must be a time of day as HH:mm, such as 09:00")]
    [InlineData(1, "friday", "09:00", "Mars/Olympus_Mons", "client", "the server does not know a time zone called Mars/Olympus_Mons")]
    [InlineData(1, "friday", "09:00", "", "client", "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData(1, "friday", "09:00", null, "client", "timeZone must name a time zone, such as Europe/Berlin")]
    [InlineData(1, "friday", "09:00", "Europe/Berlin", "boss", "written must be client or team")]
    [InlineData(1, "friday", "09:00", "Europe/Berlin", null, "written must be client or team")]
    public async Task EachBadField_IsABadRequest_ThatSaysWhatIsWrong_AndSavesNothing(
        int? every, string? weekday, string? at, string? timeZone, string? writtenFor, string sentence)
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var result = await h.Schedules.PutReportSchedule(room, new ChatReportScheduleRequest(every, weekday, at, timeZone, writtenFor), default);

        var refusal = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(sentence, refusal.Value);
        Assert.Equal(0, await h.Db.ChatRoomReportSchedules.CountAsync());
    }

    [Fact]
    public async Task ATooLongZoneName_IsABadRequest()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var result = await h.Schedules.PutReportSchedule(room, Weekly(timeZone: new string('x', 65)), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task OnlyTheFirstThatFails_IsSaid()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var result = await h.Schedules.PutReportSchedule(room, new ChatReportScheduleRequest(7, "nope", "nope", "nope", "nope"), default);

        Assert.Equal("every must be 1, 2 or 4 weeks", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task AnUnknownRoom_IsNotFound_OnEveryRoute_EvenWithABadBody()
    {
        var h = NewHarness();
        await SeedAsync(h);

        Assert.IsType<NotFoundResult>((await h.Schedules.PutReportSchedule(404, Weekly(), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Schedules.PutReportSchedule(404, Weekly(every: 3), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Schedules.DeleteReportSchedule(404, default));
        Assert.IsType<NotFoundResult>((await h.Schedules.GetNextPost(404, 1, "friday", "09:00", "Europe/Berlin", default)).Result);
        Assert.Empty(Value(await h.Schedules.GetReportSchedules(null, default)));
    }

    [Fact]
    public async Task ARoomWithEveryBoundProject_AndARoomWithChosenOnes_AreEachListedWithTheirKeys()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var everyProject = await AddRoomAsync(h.Db, h.WorkspaceId, name: "all");
        var chosen = await AddRoomAsync(h.Db, h.WorkspaceId, name: "chosen", allProjects: false, chosen: [b]);

        var rows = Value(await h.Schedules.GetReportSchedules(null, default));

        Assert.Equal([everyProject, chosen], rows.Select(r => r.RoomId));
        Assert.Equal([ProjectKey(h, a), ProjectKey(h, b)], rows[0].Projects.Order());
        Assert.Equal([ProjectKey(h, b)], rows[1].Projects);
        Assert.All(rows, r => Assert.False(r.CarriesOthers));
        Assert.All(rows, r => Assert.Equal("Acme", r.WorkspaceName));
        Assert.All(rows, r => Assert.Equal(h.WorkspaceId, r.WorkspaceId));
        Assert.Equal(["all", "chosen"], rows.Select(r => r.ChannelName));
    }

    [Fact]
    public async Task ARoomThatCarriesNone_IsLeftOutOfTheRead_AndIsNotFoundOnItsRoutes()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var carries = await AddRoomAsync(h.Db, h.WorkspaceId, name: "carries");
        var none = await AddRoomAsync(h.Db, h.WorkspaceId, name: "none", allProjects: false);

        Assert.Equal([carries], Value(await h.Schedules.GetReportSchedules(null, default)).Select(r => r.RoomId));
        Assert.IsType<NotFoundResult>((await h.Schedules.PutReportSchedule(none, Weekly(), default)).Result);
        Assert.IsType<NotFoundResult>(await h.Schedules.DeleteReportSchedule(none, default));
        Assert.IsType<NotFoundResult>((await h.Schedules.GetNextPost(none, 1, "friday", "09:00", "Europe/Berlin", default)).Result);
        Assert.Equal(0, await h.Db.ChatRoomReportSchedules.CountAsync());
    }

    [Fact]
    public async Task ARoomOnAWorkspaceWithNoBoundProject_IsLeftOut()
    {
        var h = NewHarness();
        var globex = new EfHatchChatWorkspace { Provider = "fake", ExternalId = "TGLOBEX", Name = "Globex", Token = "sealed", CreatedAt = Now, UpdatedAt = Now };
        h.Db.ChatWorkspaces.Add(globex);
        await h.Db.SaveChangesAsync();
        await AddRoomAsync(h.Db, globex.Id);

        Assert.Empty(Value(await h.Schedules.GetReportSchedules(null, default)));
    }

    [Fact]
    public async Task AScopeThatHidesEveryProjectARoomCarries_DoesNotSeeIt_AndGets404()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var onlyA = await AddRoomAsync(h.Db, h.WorkspaceId, name: "a", allProjects: false, chosen: [a]);
        var onlyB = await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);
        Value(await h.Schedules.PutReportSchedule(onlyB, Weekly(), default));

        var scoped = h.ScopedSchedules(ScopeSeed.Only(a));

        Assert.Equal([onlyA], Value(await scoped.GetReportSchedules(null, default)).Select(r => r.RoomId));
        Assert.IsType<NotFoundResult>((await scoped.PutReportSchedule(onlyB, Weekly(), default)).Result);
        Assert.IsType<NotFoundResult>(await scoped.DeleteReportSchedule(onlyB, default));
        Assert.IsType<NotFoundResult>((await scoped.GetNextPost(onlyB, 1, "friday", "09:00", "Europe/Berlin", default)).Result);

        // The refused delete removed nothing.
        Assert.Equal(1, await h.Db.ChatRoomReportSchedules.CountAsync());
    }

    [Fact]
    public async Task ARoomThatCarriesMore_ThanTheCallerMaySee_SaysSo_AndNamesOnlyWhatIsVisible()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var chosen = await AddRoomAsync(h.Db, h.WorkspaceId, name: "chosen", allProjects: false, chosen: [a, b]);

        var rows = Value(await h.ScopedSchedules(ScopeSeed.Only(a)).GetReportSchedules(null, default));

        Assert.Equal([room, chosen], rows.Select(r => r.RoomId));
        Assert.All(rows, r => Assert.Equal([ProjectKey(h, a)], r.Projects));
        Assert.All(rows, r => Assert.True(r.CarriesOthers));

        var everything = Value(await h.Schedules.GetReportSchedules(null, default));
        Assert.All(everything, r => Assert.False(r.CarriesOthers));
    }

    [Fact]
    public async Task ProjectId_NarrowsTheRooms_ToThoseThatCarryOneOfThem_AndKeepsEachRowsProjects()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var everyProject = await AddRoomAsync(h.Db, h.WorkspaceId, name: "all");
        var onlyB = await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);

        var forA = Value(await h.Schedules.GetReportSchedules([a], default));
        var forB = Value(await h.Schedules.GetReportSchedules([b], default));
        var forBoth = Value(await h.Schedules.GetReportSchedules([a, b, b], default));

        Assert.Equal([everyProject], forA.Select(r => r.RoomId));
        Assert.Equal([ProjectKey(h, a), ProjectKey(h, b)], forA[0].Projects.Order());
        Assert.Equal([everyProject, onlyB], forB.Select(r => r.RoomId));
        Assert.Equal([everyProject, onlyB], forBoth.Select(r => r.RoomId));
        Assert.Empty(Value(await h.Schedules.GetReportSchedules([a + b + 100], default)));
    }

    [Fact]
    public async Task ProjectId_NamingAHiddenProject_ListsNothing()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        await AddRoomAsync(h.Db, h.WorkspaceId, name: "b", allProjects: false, chosen: [b]);

        Assert.Empty(Value(await h.ScopedSchedules(ScopeSeed.Only(a)).GetReportSchedules([b], default)));
    }

    [Fact]
    public async Task SettingOrRemovingASchedule_LeavesTheFourSwitchesAndTheProjectsAsTheyWere()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, allProjects: false, chosen: [a, b], changelog: true, questions: false, problems: true, unowned: true);
        var before = await Snapshot(h, room);

        Value(await h.Schedules.PutReportSchedule(room, Weekly(), default));
        Assert.Equal(before, await Snapshot(h, room));

        Value(await h.Schedules.PutReportSchedule(room, Weekly(2, "monday", "08:15", "Pacific/Auckland", "team"), default));
        Assert.Equal(before, await Snapshot(h, room));

        Assert.IsType<NoContentResult>(await h.Schedules.DeleteReportSchedule(room, default));
        Assert.Equal(before, await Snapshot(h, room));
    }

    [Fact]
    public async Task ChangingASwitchOrTheProjects_LeavesTheScheduleAsItWas()
    {
        var h = NewHarness();
        var (_, a, b) = await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, allProjects: false, chosen: [a]);
        Value(await h.Schedules.PutReportSchedule(room, Weekly(2, "thursday", "16:00", "America/New_York", "team"), default));
        var before = await StoredSchedule(h);

        h.Time.Advance(TimeSpan.FromDays(9));
        Value(await h.Chat.PatchRoom(room, new ChatRoomPatchRequest(Changelog: true, Questions: true, Problems: true, UnownedProblems: true, AllProjects: null, ProjectIds: null), default));
        Assert.Equal(before, await StoredSchedule(h));

        Value(await h.Chat.PatchRoom(room, new ChatRoomPatchRequest(null, null, null, null, AllProjects: null, ProjectIds: [a, b]), default));
        Assert.Equal(before, await StoredSchedule(h));

        Value(await h.Chat.PatchRoom(room, new ChatRoomPatchRequest(null, null, null, null, AllProjects: true, ProjectIds: null), default));
        Assert.Equal(before, await StoredSchedule(h));
    }

    [Fact]
    public async Task TheRead_CarriesNoChannelId_NoToken_AndNoPartOfOne()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, channelId: "C0SECRETCHANNEL", name: "general");
        Value(await h.Schedules.PutReportSchedule(room, Weekly(), default));

        var json = JsonSerializer.Serialize(Value(await h.Schedules.GetReportSchedules(null, default)));
        var put = JsonSerializer.Serialize(Value(await h.Schedules.PutReportSchedule(room, Weekly(), default)));

        foreach (var text in new[] { json, put })
        {
            Assert.DoesNotContain("C0SECRETCHANNEL", text);
            Assert.DoesNotContain("TACME", text);
            Assert.DoesNotContain("sealed-token", text);
            Assert.DoesNotContain("sealed", text);
            Assert.Contains("general", text);
        }

        // Nor has the shape a field to hold one.
        foreach (var type in new[] { typeof(ChatReportScheduleRowDto), typeof(ChatReportScheduleDto), typeof(ChatReportNextPostDto), typeof(ChatReportCoversDto) })
        {
            var names = type.GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();
            Assert.DoesNotContain(names, n => n.Contains("token") || n.Contains("externalid") || n == "channelid");
        }
    }

    [Fact]
    public async Task ThePreview_AnswersTheNextPostAndWhatItCovers_ForASchedule_ThatIsNotSaved()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var next = Value(await h.Schedules.GetNextPost(room, 4, "Friday", "09:00", "Europe/Berlin", default));

        Assert.Equal(FridayNineInBerlin, next.NextPostAt);
        Assert.Equal(FridayNineInBerlin, next.NextCovers.To);
        Assert.Equal(new DateTimeOffset(2026, 11, 6, 23, 0, 0, TimeSpan.Zero), next.NextCovers.From);
        Assert.Equal(0, await h.Db.ChatRoomReportSchedules.CountAsync());
    }

    [Fact]
    public async Task LastPost_IsTheLatestScheduledPostThatWasSent_AndNextCoversFollowsIt_OnTheListAndThePreview()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId, "posted");
        var quiet = await AddRoomAsync(h.Db, h.WorkspaceId, "quiet");
        Value(await h.Schedules.PutReportSchedule(room, Weekly(), default));
        Value(await h.Schedules.PutReportSchedule(quiet, Weekly(), default));

        ChatReportScheduleRowDto Row(int id, ActionResult<IReadOnlyList<ChatReportScheduleRowDto>> result) => Value(result).Single(r => r.RoomId == id);
        Assert.Null(Row(room, await h.Schedules.GetReportSchedules(null, default)).LastPost);

        var firstFrom = new DateTimeOffset(2026, 11, 13, 23, 0, 0, TimeSpan.Zero);
        var firstTo = new DateTimeOffset(2026, 11, 20, 8, 0, 5, TimeSpan.Zero);
        var sentFrom = firstTo;
        var sentTo = new DateTimeOffset(2026, 11, 27, 8, 0, 5, TimeSpan.Zero);
        await AddPostAsync(h.Db, room, "report:p:1", firstFrom, firstTo, sent: true);
        await AddPostAsync(h.Db, room, "report:p:2", sentFrom, sentTo, sent: true);
        // Later than the last sent, and neither is the last: one was dropped and one is still waiting.
        await AddPostAsync(h.Db, room, "report:p:3", sentTo, sentTo.AddDays(2), dropped: true);
        await AddPostAsync(h.Db, room, "report:p:4", sentTo, sentTo.AddDays(4));
        await AddPostAsync(h.Db, quiet, "report:q:1", firstFrom, firstTo);

        var rows = await h.Schedules.GetReportSchedules(null, default);

        var last = Row(room, rows).LastPost!;
        Assert.Equal(sentTo, last.At);
        Assert.Equal(new ChatReportCoversDto(sentFrom, sentTo), last.Covers);
        Assert.Equal(new ChatReportCoversDto(sentTo, FridayNineInBerlin), Row(room, rows).Schedule!.NextCovers);

        // A room whose only post is still waiting has none, and covers from its first day.
        Assert.Null(Row(quiet, rows).LastPost);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 23, 0, 0, TimeSpan.Zero), Row(quiet, rows).Schedule!.NextCovers.From);

        // The route for a schedule that is not saved answers for the same room the same way.
        var preview = Value(await h.Schedules.GetNextPost(room, 1, "friday", "09:00", "Europe/Berlin", default));
        Assert.Equal(new ChatReportCoversDto(sentTo, FridayNineInBerlin), preview.NextCovers);
        Assert.Equal(Row(room, rows).Schedule!.NextCovers, preview.NextCovers);

        var json = JsonSerializer.Serialize(Row(room, rows), JsonSerializerOptions.Web);
        Assert.Contains("\"lastPost\":{\"at\":\"2026-11-27T08:00:05+00:00\"", json);
    }

    [Fact]
    public async Task ARoomWithAPostAndNoSchedule_StillSaysItsLastPost()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);
        var from = new DateTimeOffset(2026, 11, 20, 23, 0, 0, TimeSpan.Zero);
        await AddPostAsync(h.Db, room, "report:p:1", from, from.AddDays(7), sent: true);

        var row = Single(await h.Schedules.GetReportSchedules(null, default));

        Assert.Null(row.Schedule);
        Assert.Equal(from.AddDays(7), row.LastPost!.At);
    }

    /// <summary>A scheduled post as the job leaves it, and the message the sender has or has not delivered.</summary>
    private static async Task AddPostAsync(
        HatchContext db, int room, string subject, DateTimeOffset from, DateTimeOffset to, bool sent = false, bool dropped = false)
    {
        var workspace = await db.ChatRooms.Where(r => r.Id == room).Select(r => r.WorkspaceId).SingleAsync();
        db.ChatRoomReportPosts.Add(new EfHatchChatRoomReportPost { RoomId = room, Subject = subject, CoversFrom = from, CoversTo = to });
        db.ChatMessages.Add(new EfHatchChatMessage
        {
            RoomId = room, WorkspaceId = workspace, Kind = "report", Subject = subject, Content = "{}", Revision = 1,
            SentRevision = sent ? 1 : 0, QueuedAt = to, PendingSince = to, DroppedAt = dropped ? to : null,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ThePreview_AndTheSave_AreOneReckoning()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        foreach (var (every, day, at, zone) in new[] { (1, "friday", "09:00", "Pacific/Auckland"), (2, "sunday", "02:30", "Europe/Berlin"), (4, "wednesday", "12:00", "America/New_York") })
        {
            var preview = Value(await h.Schedules.GetNextPost(room, every, day, at, zone, default));
            var saved = Value(await h.Schedules.PutReportSchedule(room, Weekly(every, day, at, zone), default)).Schedule!;

            Assert.Equal(preview.NextPostAt, saved.NextPostAt);
            Assert.Equal(preview.NextCovers, saved.NextCovers);
        }
    }

    [Theory]
    [InlineData(3, "friday", "09:00", "Europe/Berlin")]
    [InlineData(1, "someday", "09:00", "Europe/Berlin")]
    [InlineData(1, "friday", "9", "Europe/Berlin")]
    [InlineData(1, "friday", "09:00", "Mars/Olympus_Mons")]
    public async Task ThePreview_RefusesTheSameFields_TheSaveDoes(int every, string weekday, string at, string zone)
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var preview = await h.Schedules.GetNextPost(room, every, weekday, at, zone, default);
        var put = await h.Schedules.PutReportSchedule(room, Weekly(every, weekday, at, zone), default);

        Assert.Equal(Assert.IsType<BadRequestObjectResult>(put.Result).Value, Assert.IsType<BadRequestObjectResult>(preview.Result).Value);
    }

    [Fact]
    public async Task ThePreview_NeedsNoWrittenFor()
    {
        var h = NewHarness();
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        Assert.NotNull((await h.Schedules.GetNextPost(room, 1, "friday", "09:00", "Europe/Berlin", default)).Value);
    }

    [Fact]
    public async Task APersonsName_AnyLength_Saves()
    {
        var h = NewHarness(actor: new string('n', 400));
        await SeedAsync(h);
        var room = await AddRoomAsync(h.Db, h.WorkspaceId);

        var saved = Value(await h.Schedules.PutReportSchedule(room, Weekly(), default)).Schedule!;

        Assert.Equal(PersonName.MaxChars, saved.SetBy.Length);
    }

    private static ChatReportScheduleRowDto Single(ActionResult<IReadOnlyList<ChatReportScheduleRowDto>> result) => Assert.Single(Value(result));

    private static string ProjectKey(Harness h, int id) => h.Db.Projects.AsNoTracking().Single(p => p.Id == id).Key;

    /// <summary>The room's four switches, its flag and its chosen projects, as one comparable value.</summary>
    private static async Task<string> Snapshot(Harness h, int roomId)
    {
        var room = await h.Db.ChatRooms.AsNoTracking().SingleAsync(r => r.Id == roomId);
        var chosen = await h.Db.ChatRoomProjects.AsNoTracking().Where(p => p.RoomId == roomId).Select(p => p.ProjectId).ToListAsync();

        return $"{room.Changelog}/{room.Questions}/{room.Problems}/{room.UnownedProblems}/{room.AllProjects}/{room.UpdatedAt:O}/{string.Join(",", chosen.Order())}";
    }

    /// <summary>The one stored schedule, every column, as one comparable value.</summary>
    private static async Task<string> StoredSchedule(Harness h)
    {
        var s = await h.Db.ChatRoomReportSchedules.AsNoTracking().SingleAsync();

        return $"{s.RoomId}/{s.Every}/{s.Weekday}/{s.At:HH:mm}/{s.TimeZone}/{s.WrittenFor}/{s.SetBy}/{s.SetAt:O}/{s.NextPostAt:O}";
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
        HatchContext db, int workspaceId, string name = "general", string? channelId = null, bool allProjects = true, int[]? chosen = null,
        bool changelog = false, bool questions = false, bool problems = false, bool unowned = false)
    {
        var room = new EfHatchChatRoom
        {
            WorkspaceId = workspaceId,
            ExternalId = channelId ?? $"C{Guid.NewGuid():N}"[..12],
            Name = name,
            Changelog = changelog,
            Questions = questions,
            Problems = problems,
            UnownedProblems = unowned,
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

    private static Harness NewHarness(string actor = "Root")
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var time = new FakeTimeProvider(Now);
        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var links = new ChatLinks(Options.Create(new HatchOptions()));

        return new Harness
        {
            Db = db,
            Options = options,
            Time = time,
            Actor = actor,
            Schedules = Controller(db, options, time, actor),
            Chat = new ChatController(db, new FakeChatProvider(), new StubCaller("Root"), time, protector, links, RosterSeed.For(db, RosterSeed.NewAppDb()), NullLogger<ChatController>.Instance, RosterSeed.NewAppDb(), new StubSiteSettings())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            },
        };
    }

    private static ChatReportSchedulesController Controller(HatchContext db, DbContextOptions<HatchContext> options, TimeProvider time, string actor) =>
        new(db, new StubCaller(actor), time, new ChatOutbox(db, time),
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
        public required string Actor { get; init; }
        public required ChatReportSchedulesController Schedules { get; init; }
        public required ChatController Chat { get; init; }
        public int WorkspaceId { get; set; }

        /// <summary>A second controller over the same database, scoped as <paramref name="visible"/> sees it.</summary>
        public ChatReportSchedulesController ScopedSchedules(VisibleProjects visible) =>
            Controller(ScopeSeed.Request(Options, visible), Options, Time, Actor);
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
