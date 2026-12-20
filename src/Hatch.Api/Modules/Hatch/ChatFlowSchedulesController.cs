using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// When a room's flow report posts. Only an admin, as a person, reads the schedules, sets, removes or previews
/// one; a key reads nothing here. A schedule posts nothing from here: this stores it, serves it and works out
/// the next post, and the job that posts it reads the same row.
/// </summary>
/// <remarks>
/// <para>A controller of its own, beside <see cref="ChatReportSchedulesController"/>: a room holds one schedule
/// of each, and saving one leaves the other as it was.</para>
///
/// <para>A room names no project, so what it carries is read through the caller's scope by
/// <see cref="ChatRoomCarriage"/>, as the progress report schedules read it. A room that carries none of the
/// caller's projects is left out of the list and is a <c>404</c> on its routes, the same answer as a room that
/// does not exist.</para>
///
/// <para>The row holds no channel id, no token and no part of one.</para>
/// </remarks>
[ApiController]
[Route("api/chat")]
public class ChatFlowSchedulesController(HatchContext db, ICallerIdentity caller, TimeProvider time, ILogger<ChatFlowSchedulesController> logger)
    : ControllerBase
{
    /// <summary>The time of day of the daily post where none is given.</summary>
    internal static readonly TimeOnly DefaultStartsAt = new(9, 0);

    internal const string StartsAtRefusal = "startsAt must be a time of day as HH:mm, such as 09:00";

    /// <summary>
    /// A row for each room that carries a project the caller may see, with its flow schedule or null.
    /// <paramref name="projectId"/>, repeatable, narrows it to the rooms that carry one of those projects; each
    /// row still lists every project it carries that the caller may see.
    /// </summary>
    [HttpGet("flow-schedules")]
    [RequireAdmin]
    public async Task<ActionResult<IReadOnlyList<ChatFlowScheduleRowDto>>> GetFlowSchedules(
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
    /// Sets a room's flow schedule, or replaces it whole, and works out its next post afresh from now. A field
    /// left out takes its default, so a save with no <c>everyHours</c> goes back to 4. The room's switches,
    /// projects and progress report schedule are left as they were.
    /// </summary>
    /// <remarks>Checked in order: the room (<c>404</c>), <c>everyHours</c>, <c>startsAt</c>, then <c>timeZone</c>.</remarks>
    [HttpPut("rooms/{id:int}/flow-schedule")]
    [RequireAdmin]
    public async Task<ActionResult<ChatFlowScheduleRowDto>> PutFlowSchedule(int id, ChatFlowScheduleRequest request, CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var (asked, refusal) = Validate(request.EveryHours, request.StartsAt, request.TimeZone);
        if (asked is null) return BadRequest(refusal);

        var now = time.GetUtcNow();
        var nextPostAt = FlowScheduleClock.Following(asked.Spec, now).At;
        var actor = await caller.ActorNameAsync(ct);
        var setBy = actor.Length > PersonName.MaxChars ? actor[..PersonName.MaxChars] : actor;

        var row = await db.ChatRoomFlowSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
        if (row is null)
        {
            row = new EfHatchChatRoomFlowSchedule { RoomId = id, TimeZone = asked.ZoneName, SetBy = setBy };
            Fill(row, asked, setBy, now, nextPostAt);
            db.ChatRoomFlowSchedules.Add(row);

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
                row = await db.ChatRoomFlowSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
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

        logger.LogInformation("Chat room {RoomId} flow schedule set by {Actor}", id, actor);

        return (await RowAsync(id, ct))!.Dto;
    }

    /// <summary>Removes a room's flow schedule. <c>204</c> also where there was none.</summary>
    [HttpDelete("rooms/{id:int}/flow-schedule")]
    [RequireAdmin]
    public async Task<IActionResult> DeleteFlowSchedule(int id, CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var row = await db.ChatRoomFlowSchedules.FirstOrDefaultAsync(s => s.RoomId == id, ct);
        if (row is not null)
        {
            db.ChatRoomFlowSchedules.Remove(row);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Chat room {RoomId} flow schedule removed by {Actor}", id, await caller.ActorNameAsync(ct));
        }

        return NoContent();
    }

    /// <summary>
    /// When a schedule that is not saved would next post, and whether that post is the daily one. The dialog
    /// draws its "Next post" line from this and from nothing else, so the line and the post are one reckoning.
    /// Checked in the order a save checks.
    /// </summary>
    [HttpGet("rooms/{id:int}/flow-schedule/next")]
    [RequireAdmin]
    public async Task<ActionResult<ChatFlowNextPostDto>> GetNextFlowPost(
        int id, [FromQuery] int? everyHours, [FromQuery] string? startsAt, [FromQuery] string? timeZone, CancellationToken ct)
    {
        if (await RowAsync(id, ct) is null) return NotFound();

        var (asked, refusal) = Validate(everyHours, startsAt, timeZone);
        if (asked is null) return BadRequest(refusal);

        var slot = FlowScheduleClock.Following(asked.Spec, time.GetUtcNow());

        return new ChatFlowNextPostDto(slot.At, slot.Daily);
    }

    /// <summary>What was asked for, once it has been checked.</summary>
    private sealed record Asked(FlowScheduleSpec Spec, string ZoneName);

    /// <summary>
    /// Checks the fields in the order the schedule reads, and says what is wrong with the first that fails, in a
    /// sentence. A field left out is its default, except the zone, which has none.
    /// </summary>
    private static (Asked? Asked, string? Refusal) Validate(int? everyHours, string? startsAt, string? timeZone)
    {
        var every = everyHours ?? ChatFlowReportController.DefaultEveryHours;
        if (!ChatFlowReportController.Periods.Contains(every)) return (null, ChatFlowReportController.EveryHoursRefusal);

        var clock = startsAt?.Trim();
        TimeOnly starts;
        if (clock is null) starts = DefaultStartsAt;
        else if (ChatReportSchedulesController.ClockTime().IsMatch(clock)) starts = TimeOnly.ParseExact(clock, "HH:mm");
        else return (null, StartsAtRefusal);

        var (zone, name, zoneRefusal) = ChatReportSchedulesController.ZoneOf(timeZone);
        if (zone is null) return (null, zoneRefusal);

        return (new Asked(new FlowScheduleSpec(every, starts, zone), name!), null);
    }

    private static void Fill(EfHatchChatRoomFlowSchedule row, Asked asked, string setBy, DateTimeOffset now, DateTimeOffset nextPostAt)
    {
        row.EveryHours = asked.Spec.EveryHours;
        row.StartsAt = asked.Spec.StartsAt;
        row.TimeZone = asked.ZoneName;
        row.SetBy = setBy;
        row.SetAt = now;
        row.NextPostAt = nextPostAt.ToUniversalTime();
    }

    /// <summary>One room's row, or null where it does not exist or carries no project the caller may see.</summary>
    private async Task<Row?> RowAsync(int roomId, CancellationToken ct) => (await RowsAsync(roomId, ct)).FirstOrDefault();

    /// <summary>A row, with the ids of the visible projects it carries, which the route filters on and the wire does not carry.</summary>
    private sealed record Row(ChatFlowScheduleRowDto Dto, IReadOnlyList<int> ProjectIds);

    private async Task<List<Row>> RowsAsync(int? roomId, CancellationToken ct)
    {
        var rooms = await ChatRoomCarriage.ReadAsync(db, roomId, ct);
        if (rooms.Count == 0) return [];

        var ids = rooms.Select(x => x.Room.Id).ToList();
        var schedules = await db.ChatRoomFlowSchedules.AsNoTracking().Where(s => ids.Contains(s.RoomId)).ToDictionaryAsync(s => s.RoomId, ct);

        return rooms.Select(x => new Row(
            new ChatFlowScheduleRowDto(
                x.Room.Id, x.Room.Name, x.Room.WorkspaceId, x.WorkspaceName, x.ProjectKeys, x.CarriesOthers,
                schedules.TryGetValue(x.Room.Id, out var s) ? ScheduleDto(s) : null),
            x.ProjectIds)).ToList();
    }

    private static ChatFlowScheduleDto ScheduleDto(EfHatchChatRoomFlowSchedule s)
    {
        // A name the host no longer knows still reads: the row is served as stored, and its slot is
        // worked out in UTC rather than failing the list.
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.Utc;
        }

        var daily = FlowScheduleClock.SlotOf(new FlowScheduleSpec(s.EveryHours, s.StartsAt, zone), s.NextPostAt)?.Daily ?? false;

        return new ChatFlowScheduleDto(s.EveryHours, s.StartsAt.ToString("HH:mm"), s.TimeZone, s.SetBy, s.SetAt, s.NextPostAt, daily);
    }
}
