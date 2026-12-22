using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// When a room's readiness posts. Anyone who may read the board - a person, or a key - reads the schedules and
/// when each next posts; only an admin, as a person, sets, removes or previews one. A schedule posts nothing
/// from here: this stores it, serves it and works out the next post, and the job that posts it reads the same row.
/// </summary>
/// <remarks>
/// <para>A controller of its own, beside <see cref="ChatReportSchedulesController"/>: a room holds one schedule
/// of each kind, and saving one leaves the others as they were. The fields are checked by that controller's own
/// <see cref="ChatReportSchedulesController.Validate"/>, so the sentences cannot drift.</para>
///
/// <para>A room names no project, so what it carries is read through the caller's scope by
/// <see cref="ChatRoomCarriage"/>. A room that carries none of the caller's projects is left out of the list and
/// is a <c>404</c> on its routes, the same answer as a room that does not exist.</para>
///
/// <para>The areas a schedule leaves out are read, and replaced, through the area's own query filter: a caller
/// sees and saves only the areas of projects they may see, and what they cannot see is kept as it was.</para>
///
/// <para>The row holds no channel id, no token and no part of one.</para>
/// </remarks>
[ApiController]
[Route("api/chat")]
public class ChatReadinessSchedulesController(HatchContext db, ICallerIdentity caller, TimeProvider time, ILogger<ChatReadinessSchedulesController> logger)
    : ControllerBase
{
    /// <summary>
    /// A row for each room that carries a project the caller may see, with its readiness schedule or null.
    /// <paramref name="projectId"/>, repeatable, narrows it to the rooms that carry one of those projects; each
    /// row still lists every project it carries that the caller may see.
    /// </summary>
    [HttpGet("readiness-schedules")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ChatReadinessScheduleRowDto>>> GetReadinessSchedules(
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
    /// Sets a room's readiness schedule, or replaces it whole, and works out its next post afresh from now. The
    /// room's switches, projects, progress report schedule and flow schedule are left as they were.
    /// </summary>
    /// <remarks>
    /// Checked in order: the room (<c>404</c>), <c>every</c>, <c>weekday</c>, <c>at</c>, <c>timeZone</c>,
    /// <c>written</c>, then <c>leaveOut</c>: an area that does not exist, or is in no project the room carries,
    /// is a <c>400</c> naming its id.
    /// </remarks>
    [HttpPut("rooms/{id:int}/readiness-schedule")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReadinessScheduleRowDto>> PutReadinessSchedule(int id, ChatReadinessScheduleRequest request, CancellationToken ct)
    {
        var room = await RowAsync(id, ct);
        if (room is null) return NotFound();

        var (asked, refusal) = ChatReportSchedulesController.Validate(
            request.Every, request.Weekday, request.At, request.TimeZone, request.Written, withWrittenFor: true);
        if (asked is null) return BadRequest(refusal);

        var attachPdf = request.AttachPdf == true;

        var leaveOut = (request.LeaveOut ?? []).Distinct().Order().ToList();
        if (await LeaveOutRefusalAsync(db, room.ProjectIds, leaveOut, ct) is { } leaveOutRefusal) return BadRequest(leaveOutRefusal);

        var now = time.GetUtcNow();
        var nextPostAt = ReportScheduleClock.NextPost(asked.Spec, now);
        var actor = await caller.ActorNameAsync(ct);
        var setBy = actor.Length > PersonName.MaxChars ? actor[..PersonName.MaxChars] : actor;

        // The areas first, so the schedule's own row, with its new SetAt, is the last thing a save writes: the job
        // that reads the new SetAt reads the new areas with it, and one that reads the old SetAt can tell.
        await ReplaceLeftOutAsync(id, leaveOut, ct);

        var row = await db.ChatRoomReadinessSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
        if (row is null)
        {
            row = new EfHatchChatRoomReadinessSchedule { RoomId = id, TimeZone = asked.ZoneName, WrittenFor = asked.WrittenFor, SetBy = setBy };
            Fill(row, asked, attachPdf, setBy, now, nextPostAt);
            db.ChatRoomReadinessSchedules.Add(row);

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
                row = await db.ChatRoomReadinessSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
                if (row is null) throw;

                Fill(row, asked, attachPdf, setBy, now, nextPostAt);
                await db.SaveChangesAsync(ct);
            }
        }
        else
        {
            Fill(row, asked, attachPdf, setBy, now, nextPostAt);
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Chat room {RoomId} readiness schedule set by {Actor}", id, actor);

        return (await RowAsync(id, ct))!.Dto;
    }

    /// <summary>Removes a room's readiness schedule. <c>204</c> also where there was none.</summary>
    [HttpDelete("rooms/{id:int}/readiness-schedule")]
    [RequireAdmin]
    public async Task<IActionResult> DeleteReadinessSchedule(int id, CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var row = await db.ChatRoomReadinessSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
        if (row is not null)
        {
            // The left-out areas hang off the room, not the schedule, so they go here: a schedule
            // saved again later starts with none left out. All of them, whoever may see them, since
            // the list is the schedule's and the caller is removing the schedule.
            db.ChatRoomReadinessAreas.RemoveRange(await db.ChatRoomReadinessAreas.IgnoreQueryFilters().Where(a => a.RoomId == id).ToListAsync(ct));
            db.ChatRoomReadinessSchedules.Remove(row);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Chat room {RoomId} readiness schedule removed by {Actor}", id, await caller.ActorNameAsync(ct));
        }

        return NoContent();
    }

    /// <summary>
    /// When a schedule that is not saved would next post, and where that post reads what moved from. The dialog
    /// draws its "Next post" line from this and from nothing else, so the line and the post are one reckoning.
    /// Checked in the order a save checks.
    /// </summary>
    [HttpGet("rooms/{id:int}/readiness-schedule/next")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReadinessNextPostDto>> GetNextReadinessPost(
        int id, [FromQuery] int? every, [FromQuery] string? weekday, [FromQuery] string? at, [FromQuery] string? timeZone,
        CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var (asked, refusal) = ChatReportSchedulesController.Validate(every, weekday, at, timeZone, writtenFor: null, withWrittenFor: false);
        if (asked is null) return BadRequest(refusal);

        var nextPostAt = ReportScheduleClock.NextPost(asked.Spec, time.GetUtcNow());
        var lasts = await ReadinessPostReader.LastComposedAsync(db, [id], ct);

        return new ChatReadinessNextPostDto(nextPostAt, SinceOf(asked.Spec, nextPostAt, lasts.TryGetValue(id, out var last) ? last : null));
    }

    /// <summary>
    /// The sentence refusing the first of <paramref name="leaveOut"/> that is no area of a project in
    /// <paramref name="carried"/>, or null where every one is. Read through the caller's scope, so an area
    /// they cannot see reads as one that is not there.
    /// </summary>
    internal static async Task<string?> LeaveOutRefusalAsync(
        HatchContext db, IReadOnlyList<int> carried, IReadOnlyList<long> leaveOut, CancellationToken ct)
    {
        if (leaveOut.Count == 0) return null;

        var known = await db.Areas.AsNoTracking()
            .Where(a => leaveOut.Contains(a.Id) && carried.Contains(a.ProjectId))
            .Select(a => a.Id)
            .ToListAsync(ct);
        var unknown = leaveOut.Where(a => !known.Contains(a)).ToList();

        return unknown.Count > 0 ? $"leaveOut names an area that is not in a project this room carries: {unknown[0]}" : null;
    }

    private static DateTimeOffset SinceOf(ReportScheduleSpec spec, DateTimeOffset nextPostAt, DateTimeOffset? lastComposed) =>
        ReportScheduleClock.Covers(spec, nextPostAt, lastComposed).From;

    /// <summary>
    /// Makes the areas the caller can see that a room leaves out exactly <paramref name="leaveOut"/>. Only the
    /// rows the area filter lets through are read, so only those are removed, and a row of a project the caller
    /// cannot see is kept. A save that loses a race on an insert reads again and goes second; each lost
    /// race means another save has just written, so a few tries are enough, and the last failure is a real one.
    /// </summary>
    private async Task ReplaceLeftOutAsync(int roomId, List<long> leaveOut, CancellationToken ct)
    {
        const int Tries = 5;

        for (var attempt = 1; ; attempt++)
        {
            var held = await db.ChatRoomReadinessAreas.Where(a => a.RoomId == roomId).ToListAsync(ct);

            db.ChatRoomReadinessAreas.RemoveRange(held.Where(a => !leaveOut.Contains(a.AreaId)));
            var have = held.Select(a => a.AreaId).ToHashSet();
            db.ChatRoomReadinessAreas.AddRange(leaveOut.Where(a => !have.Contains(a)).Select(a => new EfHatchChatRoomReadinessArea { RoomId = roomId, AreaId = a }));

            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) when (attempt < Tries)
            {
                // The one that raced us put a row in first. Read again and take it from there.
                db.ChangeTracker.Clear();
            }
        }
    }

    private static void Fill(
        EfHatchChatRoomReadinessSchedule row, ChatReportSchedulesController.Asked asked, bool attachPdf, string setBy, DateTimeOffset now,
        DateTimeOffset nextPostAt)
    {
        row.Every = asked.Spec.Every;
        row.Weekday = asked.Spec.Weekday;
        row.At = asked.Spec.At;
        row.TimeZone = asked.ZoneName;
        row.WrittenFor = asked.WrittenFor;
        row.AttachPdf = attachPdf;
        row.SetBy = setBy;
        row.SetAt = now;
        row.NextPostAt = nextPostAt.ToUniversalTime();
    }

    /// <summary>One room's row, or null where it does not exist or carries no project the caller may see.</summary>
    private async Task<Row?> RowAsync(int roomId, CancellationToken ct) => (await RowsAsync(roomId, ct)).FirstOrDefault();

    /// <summary>A row, with the ids of the visible projects it carries, which the route filters on and the wire does not carry.</summary>
    private sealed record Row(ChatReadinessScheduleRowDto Dto, IReadOnlyList<int> ProjectIds);

    private async Task<List<Row>> RowsAsync(int? roomId, CancellationToken ct)
    {
        var rooms = await ChatRoomCarriage.ReadAsync(db, roomId, ct);
        if (rooms.Count == 0) return [];

        var ids = rooms.Select(x => x.Room.Id).ToList();
        var schedules = await db.ChatRoomReadinessSchedules.AsNoTracking().Where(s => ids.Contains(s.RoomId)).ToDictionaryAsync(s => s.RoomId, ct);
        var lasts = await ReadinessPostReader.LastComposedAsync(db, ids, ct);

        // Only the areas of a project the room still carries: a room that has dropped a project keeps the rows, but they
        // leave nothing out now, and sent back on a save they would be refused. Read through the caller's scope, so an
        // area they cannot see is not here either.
        var carried = rooms.ToDictionary(x => x.Room.Id, x => x.ProjectIds);
        var held = await (
                from r in db.ChatRoomReadinessAreas.AsNoTracking()
                join area in db.Areas.AsNoTracking() on r.AreaId equals area.Id
                where ids.Contains(r.RoomId)
                select new { r.RoomId, r.AreaId, area.ProjectId })
            .ToListAsync(ct);
        var left = held
            .Where(h => carried[h.RoomId].Contains(h.ProjectId))
            .GroupBy(h => h.RoomId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<long>)g.Select(h => h.AreaId).Order().ToList());

        return rooms.Select(x => new Row(
            new ChatReadinessScheduleRowDto(
                x.Room.Id, x.Room.Name, x.Room.WorkspaceId, x.WorkspaceName, x.ProjectKeys, x.CarriesOthers,
                schedules.TryGetValue(x.Room.Id, out var s)
                    ? ScheduleDto(s, left.GetValueOrDefault(x.Room.Id, []), lasts.TryGetValue(x.Room.Id, out var last) ? last : null)
                    : null),
            x.ProjectIds)).ToList();
    }

    private static ChatReadinessScheduleDto ScheduleDto(EfHatchChatRoomReadinessSchedule s, IReadOnlyList<long> leaveOut, DateTimeOffset? lastComposed)
    {
        // A name the host no longer knows still reads: the row is served as stored, and its
        // since falls back to UTC's midnight rather than failing the list.
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.Utc;
        }

        var since = SinceOf(new ReportScheduleSpec(s.Every, s.Weekday, s.At, zone), s.NextPostAt, lastComposed);

        return new ChatReadinessScheduleDto(
            s.Every, ChatReportSchedulesController.Weekdays[(int)s.Weekday], s.At.ToString("HH:mm"), s.TimeZone, s.WrittenFor,
            leaveOut, s.SetBy, s.SetAt, s.NextPostAt, since, s.AttachPdf);
    }
}
