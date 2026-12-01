using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// When a room's progress report posts. Anyone who may read the board - a
/// person, or a key - reads the schedules and when each next posts; only an
/// admin, as a person, sets, removes or previews one, or posts a report to a
/// room at once. A schedule posts nothing from here: this stores it, serves it
/// and works out the next post. Posting one now queues a single message and
/// leaves the schedule as it was.
/// </summary>
/// <remarks>
/// <para>A controller of its own, so <see cref="ChatController"/> stays an
/// admin's and closed to a key, and its test stays as it is.</para>
///
/// <para>A room names no project, so what it carries is read through the
/// caller's scope: the bound or chosen projects the caller may see. A room that
/// carries none of them is not seen - it is left out of the list and a
/// <c>404</c> on its routes, the same answer as a room that does not exist.
/// One helper builds every row, so the four routes cannot disagree.</para>
///
/// <para>The row holds no channel id, no token and no part of one.</para>
/// </remarks>
[ApiController]
[Route("api/chat")]
public partial class ChatReportSchedulesController(
    HatchContext db, ICallerIdentity caller, TimeProvider time, ChatOutbox outbox, ChatLinks links, IActorDirectory actors,
    DbContextOptions<HatchContext> options, ILogger<ChatReportSchedulesController> logger) : ControllerBase
{
    private static readonly string[] Weekdays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    [GeneratedRegex(@"^([01]\d|2[0-3]):[0-5]\d$")]
    private static partial Regex ClockTime();

    /// <summary>
    /// A row for each room that carries a project the caller may see, with its
    /// schedule or null. <paramref name="projectId"/>, repeatable, narrows it to
    /// the rooms that carry one of those projects; each row still lists every
    /// project it carries that the caller may see.
    /// </summary>
    [HttpGet("report-schedules")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ChatReportScheduleRowDto>>> GetReportSchedules(
        [FromQuery] List<int>? projectId, CancellationToken ct)
    {
        var named = (projectId ?? []).Distinct().ToList();
        var rows = await RowsAsync(null, ct);

        return rows
            .Where(r => named.Count == 0 || r.ProjectIds.Any(named.Contains))
            .Select(r => r.Dto)
            .ToList();
    }

    /// <summary>
    /// Sets a room's schedule, or replaces it, and works out its next post afresh
    /// from now. The room's switches and projects are left as they were.
    /// </summary>
    [HttpPut("rooms/{id:int}/report-schedule")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReportScheduleRowDto>> PutReportSchedule(int id, ChatReportScheduleRequest request, CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var (asked, refusal) = Validate(request.Every, request.Weekday, request.At, request.TimeZone, request.WrittenFor, withWrittenFor: true);
        if (asked is null) return BadRequest(refusal);

        var now = time.GetUtcNow();
        var nextPostAt = ReportScheduleClock.NextPost(asked.Spec, now);
        var actor = await caller.ActorNameAsync(ct);
        var setBy = actor.Length > PersonName.MaxChars ? actor[..PersonName.MaxChars] : actor;

        var row = await db.ChatRoomReportSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
        if (row is null)
        {
            row = new EfHatchChatRoomReportSchedule { RoomId = id, TimeZone = asked.ZoneName, WrittenFor = asked.WrittenFor, SetBy = setBy };
            Fill(row, asked, setBy, now, nextPostAt);
            db.ChatRoomReportSchedules.Add(row);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Two saves racing on the insert: the key let one in. The one that
                // won is replaced, as if this save had come second. Anything else
                // is a real failure.
                db.Entry(row).State = EntityState.Detached;
                row = await db.ChatRoomReportSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
                if (row is null) throw;

                Fill(row, asked, setBy, now, nextPostAt);
                await db.SaveChangesAsync(ct);
            }
        }
        else
        {
            Fill(row, asked, setBy, now, nextPostAt);
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Chat room {RoomId} report schedule set by {Actor}", id, actor);

        return (await RowAsync(id, ct))!.Dto;
    }

    /// <summary>Removes a room's schedule. <c>204</c> also where there was none.</summary>
    [HttpDelete("rooms/{id:int}/report-schedule")]
    [RequireAdmin]
    public async Task<IActionResult> DeleteReportSchedule(int id, CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var row = await db.ChatRoomReportSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
        if (row is not null)
        {
            db.ChatRoomReportSchedules.Remove(row);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Chat room {RoomId} report schedule removed by {Actor}", id, await caller.ActorNameAsync(ct));
        }

        return NoContent();
    }

    /// <summary>
    /// When a schedule that is not saved would next post, and what that post
    /// would cover. The dialog draws its "Next post" line from this and from
    /// nothing else, so the line and the post are one reckoning.
    /// </summary>
    [HttpGet("rooms/{id:int}/report-schedule/next")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReportNextPostDto>> GetNextPost(
        int id, [FromQuery] int? every, [FromQuery] string? weekday, [FromQuery] string? at, [FromQuery] string? timeZone,
        CancellationToken ct)
    {
        var room = await RowAsync(id, ct);
        if (room is null) return NotFound();

        var (asked, refusal) = Validate(every, weekday, at, timeZone, writtenFor: null, withWrittenFor: false);
        if (asked is null) return BadRequest(refusal);

        var nextPostAt = ReportScheduleClock.NextPost(asked.Spec, time.GetUtcNow());
        var covers = ReportScheduleClock.Covers(asked.Spec, nextPostAt, lastComposed: null);

        return new ChatReportNextPostDto(nextPostAt, new ChatReportCoversDto(covers.From, covers.To));
    }

    /// <summary>The sentence a room that carries no project gets; the Chat screen says the same.</summary>
    internal const string CarriesNone = "This room carries no project.";

    /// <summary>The sentence for a report with nothing in it to post.</summary>
    internal const string NothingToReport = "No ambition is running in this room's projects, and none finished in this period.";

    /// <summary>
    /// Posts the progress report to this one room now, as one queued message. It covers every project the
    /// room carries, read without the caller's scope so the caller is shown none of it, and the period the
    /// schedule would cover with no earlier post: today and the 6, 13 or 27 days before it in the zone
    /// sent. The room's schedule, switches and projects are left as they were.
    /// </summary>
    /// <remarks>
    /// Checked in order: the body, then the room (unknown is <c>404</c>, one that carries no project is
    /// <c>409</c>, one that carries projects the caller may not see is <c>404</c>). Where nothing is
    /// running and nothing finished in the period, nothing is queued and the answer says so.
    /// </remarks>
    [HttpPost("rooms/{id:int}/report")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReportPostedDto>> PostReport(int id, ChatReportPostRequest request, CancellationToken ct)
    {
        var who = request.WrittenFor?.Trim().ToLowerInvariant();
        if (who is not ("client" or "team")) return BadRequest(WrittenForRefusal);
        if (EveryRefusal(request.Every) is { } everyRefusal) return BadRequest(everyRefusal);
        var (zone, name, zoneRefusal) = ZoneOf(request.TimeZone);
        if (zone is null) return BadRequest(zoneRefusal);
        var every = request.Every!.Value;

        var carried = await CarriedAsync(id, ct);
        if (carried is null) return NotFound();
        if (carried.Count == 0) return Conflict(CarriesNone);
        if (await RowAsync(id, ct) is null) return NotFound();

        // The period ends at the second, so the page the message opens counts what the post counted.
        var now = time.GetUtcNow();
        var end = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var start = ReportScheduleClock.Covers(new ReportScheduleSpec(every, DayOfWeek.Sunday, TimeOnly.MinValue, zone), end, lastComposed: null).From;

        // A context bounded to the room's own projects, as the report file is read: the caller's would
        // hide some, a job's would reach an epic filed elsewhere under one of their ambitions.
        var scope = new RequestScope { Current = new VisibleProjects(false, carried.ToHashSet()) };
        await using var bounded = new HatchContext(options, scope);

        var projects = await bounded.Projects.AsNoTracking().OrderBy(p => p.Key).Select(p => new { p.Id, p.Key, p.Name }).ToListAsync(ct);
        if (projects.Count == 0) return Conflict(CarriesNone);

        var read = await new AmbitionReads(bounded, actors, time).ReportBetweenAsync(
            projects.Select(p => p.Id).ToList(), start, end, AmbitionReportRead.Dates, ReportMessage.OffsetAt(zone, end), end, ct);
        if (read.Report.Ambitions.Count == 0) return new ChatReportPostedDto(false, NothingToReport);

        var keys = projects.Select(p => p.Key).ToList();
        var content = ReportMessage.Compose(
            read, projects.Select(p => new ReportMessage.Project(p.Key, p.Name)).ToList(), who, zone, links.Report(keys, start, end, who));

        await outbox.QueueToRoomAsync(ChatMessageKind.Report, $"report:now:{id}:{Guid.NewGuid():N}", id, content, ct);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Chat room {RoomId} report posted now by {Actor}, every {Every}, in {Zone}", id, await caller.ActorNameAsync(ct), every, name);

        return new ChatReportPostedDto(true);
    }

    /// <summary>
    /// The ids of the projects a room carries - its workspace's bound projects under <c>AllProjects</c>,
    /// its chosen ones otherwise - or null where there is no such room. Read past the caller's scope, so
    /// "carries none" and "carries some the caller may not see" can be told apart; the ids go to the
    /// bounded read alone and none reaches the response.
    /// </summary>
    private async Task<List<int>?> CarriedAsync(int roomId, CancellationToken ct)
    {
        var room = await db.ChatRooms.AsNoTracking().Where(r => r.Id == roomId)
            .Select(r => new { r.WorkspaceId, r.AllProjects }).FirstOrDefaultAsync(ct);
        if (room is null) return null;

        var ids = room.AllProjects
            ? await db.ChatWorkspaceProjects.AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.WorkspaceId == room.WorkspaceId).Select(p => p.ProjectId).ToListAsync(ct)
            : await db.ChatRoomProjects.AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.RoomId == roomId).Select(p => p.ProjectId).ToListAsync(ct);

        return ids.Distinct().Order().ToList();
    }

    private const string WrittenForRefusal = "writtenFor must be client or team";

    private static string? EveryRefusal(int? every) => every is (1 or 2 or 4) ? null : "every must be 1, 2 or 4 weeks";

    /// <summary>The zone a name is, with the name as it was sent, or the sentence saying why it is not one.</summary>
    private static (TimeZoneInfo? Zone, string? Name, string? Refusal) ZoneOf(string? timeZone)
    {
        var name = timeZone?.Trim();
        if (string.IsNullOrEmpty(name)) return (null, null, "timeZone must name a time zone, such as Europe/Berlin");
        if (name.Length > EfHatchChatRoomReportSchedule.MaxTimeZoneLength) return (null, null, "timeZone is too long to be a time zone name");

        try
        {
            return (TimeZoneInfo.FindSystemTimeZoneById(name), name, null);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return (null, null, $"the server does not know a time zone called {name}");
        }
    }

    /// <summary>What was asked for, once it has been checked.</summary>
    private sealed record Asked(ReportScheduleSpec Spec, string ZoneName, string WrittenFor);

    /// <summary>
    /// Checks the fields in the order the schedule reads, and says what is wrong
    /// with the first that fails, in a sentence. The preview has no
    /// <c>writtenFor</c> to check, and says so with <paramref name="withWrittenFor"/>.
    /// </summary>
    private static (Asked? Asked, string? Refusal) Validate(
        int? every, string? weekday, string? at, string? timeZone, string? writtenFor, bool withWrittenFor)
    {
        if (EveryRefusal(every) is { } everyRefusal) return (null, everyRefusal);

        var day = Array.IndexOf(Weekdays, weekday?.Trim().ToLowerInvariant());
        if (day < 0) return (null, "weekday must be a day of the week, such as friday");

        var clock = at?.Trim();
        if (clock is null || !ClockTime().IsMatch(clock)) return (null, "at must be a time of day as HH:mm, such as 09:00");

        var (zone, name, zoneRefusal) = ZoneOf(timeZone);
        if (zone is null) return (null, zoneRefusal);

        var who = writtenFor?.Trim().ToLowerInvariant();
        if (withWrittenFor && who is not ("client" or "team")) return (null, WrittenForRefusal);

        return (new Asked(new ReportScheduleSpec(every!.Value, (DayOfWeek)day, TimeOnly.ParseExact(clock, "HH:mm"), zone), name!, who ?? ""), null);
    }

    private static void Fill(EfHatchChatRoomReportSchedule row, Asked asked, string setBy, DateTimeOffset now, DateTimeOffset nextPostAt)
    {
        row.Every = asked.Spec.Every;
        row.Weekday = asked.Spec.Weekday;
        row.At = asked.Spec.At;
        row.TimeZone = asked.ZoneName;
        row.WrittenFor = asked.WrittenFor;
        row.SetBy = setBy;
        row.SetAt = now;
        row.NextPostAt = nextPostAt.ToUniversalTime();
    }

    /// <summary>One room's row, or null where it does not exist or carries no project the caller may see.</summary>
    private async Task<Row?> RowAsync(int roomId, CancellationToken ct) => (await RowsAsync(roomId, ct)).FirstOrDefault();

    /// <summary>A row, with the ids of the visible projects it carries, which the route filters on and the wire does not carry.</summary>
    private sealed record Row(ChatReportScheduleRowDto Dto, IReadOnlyList<int> ProjectIds);

    /// <summary>
    /// The rows for every room, or for one, in workspace then room order, oldest
    /// first. A room carries its workspace's bound projects under
    /// <c>AllProjects</c> and its chosen ones otherwise; both reads pass the
    /// caller's scope, so what is left is what the caller may see, and a room
    /// with none left is not a row. Whether it carries others is the same read
    /// with the scope set aside, and only that comparison leaves this method.
    /// </summary>
    private async Task<List<Row>> RowsAsync(int? roomId, CancellationToken ct)
    {
        var rooms = await db.ChatRooms.AsNoTracking()
            .Where(r => roomId == null || r.Id == roomId)
            .Join(db.ChatWorkspaces.AsNoTracking(), r => r.WorkspaceId, w => w.Id, (r, w) => new { Room = r, WorkspaceName = w.Name })
            .OrderBy(x => x.Room.WorkspaceId).ThenBy(x => x.Room.CreatedAt).ThenBy(x => x.Room.Id)
            .ToListAsync(ct);
        if (rooms.Count == 0) return [];

        var keys = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Id, p => p.Key, ct);

        var seenBound = await BoundAsync(db.ChatWorkspaceProjects.AsNoTracking(), ct);
        var allBound = await BoundAsync(db.ChatWorkspaceProjects.AsNoTracking().IgnoreQueryFilters(), ct);
        var seenChosen = await ChosenAsync(db.ChatRoomProjects.AsNoTracking(), ct);
        var allChosen = await ChosenAsync(db.ChatRoomProjects.AsNoTracking().IgnoreQueryFilters(), ct);

        var ids = rooms.Select(x => x.Room.Id).ToList();
        var schedules = await db.ChatRoomReportSchedules.AsNoTracking().Where(s => ids.Contains(s.RoomId)).ToDictionaryAsync(s => s.RoomId, ct);

        var result = new List<Row>();
        foreach (var x in rooms)
        {
            var r = x.Room;
            var seen = r.AllProjects ? seenBound.GetValueOrDefault(r.WorkspaceId, []) : seenChosen.GetValueOrDefault(r.Id, []);
            var all = r.AllProjects ? allBound.GetValueOrDefault(r.WorkspaceId, []) : allChosen.GetValueOrDefault(r.Id, []);

            var visible = seen.Where(keys.ContainsKey).Order().ToList();
            if (visible.Count == 0) continue;

            var dto = new ChatReportScheduleRowDto(
                r.Id, r.Name, r.WorkspaceId, x.WorkspaceName, visible.Select(p => keys[p]).ToList(), all.Count > visible.Count,
                r.Changelog, r.Questions, r.Problems, schedules.TryGetValue(r.Id, out var s) ? ScheduleDto(s) : null);

            result.Add(new Row(dto, visible));
        }

        return result;
    }

    private static async Task<Dictionary<int, List<int>>> BoundAsync(IQueryable<EfHatchChatWorkspaceProject> query, CancellationToken ct) =>
        (await query.Select(p => new { p.WorkspaceId, p.ProjectId }).ToListAsync(ct))
            .GroupBy(p => p.WorkspaceId).ToDictionary(g => g.Key, g => g.Select(p => p.ProjectId).ToList());

    private static async Task<Dictionary<int, List<int>>> ChosenAsync(IQueryable<EfHatchChatRoomProject> query, CancellationToken ct) =>
        (await query.Select(p => new { p.RoomId, p.ProjectId }).ToListAsync(ct))
            .GroupBy(p => p.RoomId).ToDictionary(g => g.Key, g => g.Select(p => p.ProjectId).ToList());

    private static ChatReportScheduleDto ScheduleDto(EfHatchChatRoomReportSchedule s)
    {
        // A name the host no longer knows still reads: the row is served as
        // stored, and its covers fall back to UTC's midnight rather than failing the list.
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.Utc;
        }

        var covers = ReportScheduleClock.Covers(new ReportScheduleSpec(s.Every, s.Weekday, s.At, zone), s.NextPostAt, lastComposed: null);

        return new ChatReportScheduleDto(
            s.Every, Weekdays[(int)s.Weekday], s.At.ToString("HH:mm"), s.TimeZone, s.WrittenFor, s.SetBy, s.SetAt, s.NextPostAt,
            new ChatReportCoversDto(covers.From, covers.To));
    }
}
