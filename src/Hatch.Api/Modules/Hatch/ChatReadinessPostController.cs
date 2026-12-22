using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Printing;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Posts a room's readiness to it at once, one message for each project. Admin-only and closed to a key, as
/// posting the progress report is. A controller of its own, so <see cref="ChatReadinessSchedulesController"/>
/// stays about the schedule.
/// </summary>
[ApiController]
[Route("api/chat")]
public class ChatReadinessPostController(
    HatchContext db, ICallerIdentity caller, TimeProvider time, ChatOutbox outbox, ReportPoster rooms, ReadinessPoster poster,
    ReadinessPdf pdfs, ILogger<ChatReadinessPostController> logger) : ControllerBase
{
    /// <summary>The sentence for a room with no area that has a level to post.</summary>
    internal const string NothingToPost = "No project in this room has a readiness area to post.";

    /// <summary>
    /// Queues one readiness message for each project the room carries that has an area with a level, to this
    /// room only, whatever its switches say. Every project the room carries is read, without the caller's scope,
    /// so the caller is shown none of it. What moved is read from the room's last scheduled post that was sent,
    /// or with none, from today and the 6, 13 or 27 days before it in the zone sent. The room's schedule and
    /// switches are left as they were, and a post now is not remembered as the last.
    /// </summary>
    /// <remarks>
    /// <para>Checked in order: <c>written</c>, <c>every</c>, the zone, then the room (unknown is <c>404</c>, one
    /// that carries no project is <c>409</c>, one that carries projects the caller may not see is <c>404</c>),
    /// then <c>leaveOut</c>. Where no project has an area to post, nothing is queued and the answer says so.</para>
    ///
    /// <para>The areas the request names stand in for the stored ones the caller can see, as on the schedule's
    /// save. A stored one the caller cannot see is left out all the same, so a caller who sees less does not
    /// publish what the schedule leaves out.</para>
    ///
    /// <para>Where <c>attachPdf</c> is true, each message goes with its project's readiness as a PDF, made now,
    /// for the same reader and areas. One that cannot be made does not hold its message back.</para>
    /// </remarks>
    [HttpPost("rooms/{id:int}/readiness")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReportPostedDto>> PostReadiness(int id, ChatReadinessPostRequest request, CancellationToken ct)
    {
        var who = request.Written?.Trim().ToLowerInvariant();
        if (who is not ("client" or "team")) return BadRequest(ChatReportSchedulesController.WrittenRefusal);
        if (ChatReportSchedulesController.EveryRefusal(request.Every) is { } everyRefusal) return BadRequest(everyRefusal);
        var (zone, name, zoneRefusal) = ChatReportSchedulesController.ZoneOf(request.TimeZone);
        if (zone is null) return BadRequest(zoneRefusal);
        var every = request.Every!.Value;

        var carried = await rooms.CarriedAsync(id, ct);
        if (carried is null) return NotFound();
        if (carried.Count == 0) return Conflict(ChatReportSchedulesController.CarriesNone);

        var seen = await ChatRoomCarriage.ReadAsync(db, id, ct);
        if (seen.Count == 0) return NotFound();

        var named = (request.LeaveOut ?? []).Distinct().Order().ToList();
        if (await ChatReadinessSchedulesController.LeaveOutRefusalAsync(db, seen[0].ProjectIds, named, ct) is { } leaveOutRefusal)
            return BadRequest(leaveOutRefusal);

        var visible = await db.ChatRoomReadinessAreas.AsNoTracking().Where(a => a.RoomId == id).Select(a => a.AreaId).ToListAsync(ct);
        var stored = await db.ChatRoomReadinessAreas.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.RoomId == id).Select(a => a.AreaId).ToListAsync(ct);
        var leaveOut = named.Union(stored.Except(visible)).ToList();

        // What moved is read to the second, so the page the message opens reads what the post read.
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var lasts = await ReadinessPostReader.LastComposedAsync(db, [id], ct);
        var since = ReportScheduleClock.Covers(
            new ReportScheduleSpec(every, DayOfWeek.Sunday, TimeOnly.MinValue, zone), now, lasts.TryGetValue(id, out var last) ? last : null).From;

        var messages = await poster.ComposeAsync(carried, who, zone, since, leaveOut, ct);
        if (messages.Count == 0) return new ChatReportPostedDto(false, NothingToPost);

        // Made now, once, and kept with each message: a retry sends these bytes and prints nothing.
        var files = new ChatFile?[messages.Count];
        if (request.AttachPdf == true)
        {
            for (var i = 0; i < messages.Count; i++)
            {
                var projectId = messages[i].ProjectId;
                var left = await ReadinessChatFile.LeftOutOfAsync(db, projectId, leaveOut, ct);

                files[i] = await ReadinessChatFile.MakeAsync(pdfs, projectId, since, zone, now, who, left, logger, ct);
            }

            // A print takes long enough for the room to have been removed meanwhile.
            if (await rooms.CarriedAsync(id, ct) is null) return NotFound();
        }

        // One subject for each message, and none repeated by a later post. It holds no room id: with one, it
        // would not fit the column.
        var post = Guid.NewGuid();
        for (var i = 0; i < messages.Count; i++)
        {
            var (projectId, content) = messages[i];
            await outbox.QueueToRoomAsync(ChatMessageKind.Readiness, $"readiness:now:{post:N}:{projectId}", id, content, ct, files[i], projectId);
        }
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Chat room {RoomId} readiness posted now by {Actor}, every {Every}, in {Zone}", id, await caller.ActorNameAsync(ct), every, name);

        return new ChatReportPostedDto(true);
    }
}
