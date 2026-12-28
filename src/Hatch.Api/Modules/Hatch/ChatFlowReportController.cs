using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Posts a room's flow report to it at once: how fast work shipped, and which tickets cannot move without
/// a person. Admin-only and closed to a key, as posting the progress report is. A controller of its own,
/// so <see cref="ChatReportSchedulesController"/> and its tests stay as they are.
/// </summary>
[ApiController]
[Route("api/chat")]
public class ChatFlowReportController(
    HatchContext db, ICallerIdentity caller, TimeProvider time, ChatOutbox outbox, ReportPoster poster, FlowPoster flow,
    FlowChartFile charts, ILogger<ChatFlowReportController> logger) : ControllerBase
{
    /// <summary>The periods a flow report may count in, in hours.</summary>
    internal static readonly int[] Periods = [1, 2, 3, 4, 6, 8, 12, 24];

    /// <summary>The period where none is given.</summary>
    internal const int DefaultEveryHours = 4;

    internal const string EveryHoursRefusal = "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24";

    internal const string Quiet = "Nothing moved in this room's projects in the last 48 hours, and nothing is stuck.";

    /// <summary>
    /// Queues the room's flow report now, whatever the room's switches say, and leaves everything else as it was. The
    /// period ends now, cut to the second, and the velocity lines count the seven days before it.
    /// </summary>
    /// <remarks>
    /// Checked in order: <c>everyHours</c>, the zone, then the room (unknown is <c>404</c>, one that carries
    /// no project is <c>409</c>, one that carries projects the caller may not see is <c>404</c>). Where
    /// nothing moved in 48 hours and nothing is stuck, nothing is queued and the answer says so. The message
    /// carries the flow charts as one picture, and a picture that could not be drawn leaves the message
    /// to go without it.
    /// </remarks>
    [HttpPost("rooms/{id:int}/flow-report")]
    [RequireAdmin]
    public async Task<ActionResult<ChatReportPostedDto>> PostFlowReport(int id, ChatFlowReportPostRequest request, CancellationToken ct)
    {
        var everyHours = request.EveryHours ?? DefaultEveryHours;
        if (!Periods.Contains(everyHours)) return BadRequest(EveryHoursRefusal);
        var (zone, name, zoneRefusal) = ChatReportSchedulesController.ZoneOf(request.TimeZone);
        if (zone is null) return BadRequest(zoneRefusal);

        var carried = await poster.CarriedAsync(id, ct);
        if (carried is null) return NotFound();
        if (carried.Count == 0) return Conflict(ChatReportSchedulesController.CarriesNone);

        // Read through the caller's scope: a room whose projects the caller cannot see is not theirs to post.
        if (!await db.Projects.AsNoTracking().AnyAsync(p => carried.Contains(p.Id), ct)) return NotFound();

        // The period ends at the second, so the page the message opens counts what the post counted.
        var now = time.GetUtcNow();
        var end = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        var composed = await flow.ComposeAsync(carried, everyHours, zone, end, ct);
        if (composed.Outcome == FlowOutcome.CarriesNone) return Conflict(ChatReportSchedulesController.CarriesNone);
        if (composed.Outcome == FlowOutcome.Quiet) return new ChatReportPostedDto(false, Quiet);

        // Made now, once, and kept with the message: a retry sends these bytes and draws nothing.
        var file = await charts.MakeAsync(carried, end, request.IncludeWeek == true, zone, logger, ct);

        // A render takes long enough for the room to have been removed meanwhile.
        if (await poster.CarriedAsync(id, ct) is null) return NotFound();

        await outbox.QueueToRoomAsync(ChatMessageKind.Flow, $"flow:now:{id}:{Guid.NewGuid():N}", id, composed.Content!, ct, file);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Chat room {RoomId} flow report posted now by {Actor}, every {EveryHours} hours, in {Zone}", id, await caller.ActorNameAsync(ct), everyHours, name);

        return new ChatReportPostedDto(true);
    }
}
