using Hatch.Api.Jobs;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Posts each room's flow report on its schedule. Once a minute it takes the schedules whose next post is
/// due and, for each, queues the message <see cref="FlowPoster"/> composes to the schedule's room, with the
/// charts <see cref="FlowChartFile"/> draws. The sender delivers it, and is unchanged: a post it refuses is
/// tried again, and counted as waiting and then as dropped, as a changelog message is.
///
/// <para>The schedule moves on in the same save that queues the message, to the next slot after now. A
/// post that came due while Hatch was down goes out once, when it is back; the slot it missed is not
/// posted on its own. The message's subject is unique to the room and the slot, so two copies of Hatch
/// cannot both post one slot: the second one's save is refused and it goes on.</para>
///
/// <para>A flow slot is a fixed grid, so there is no period to carry forward: the report always covers
/// the schedule's own <c>EveryHours</c> back from the slot. A quiet board, or a room with no project left
/// to carry, queues nothing - the schedule still moves on.</para>
///
/// <para>The daily slot's picture carries the 7-day chart; the others do not. A print is slow, so a tick
/// draws only a few: a due schedule past that is left as it was, and is due on the next.</para>
///
/// <para>Never throws, because Quartz re-fires a job that does. One schedule that fails is logged and does
/// not stop the others. A job's context has no request, so it reads every project; each report is read in
/// a context bounded to the projects its own room carries.</para>
/// </summary>
[DisallowConcurrentExecution]
public class ChatFlowJob(
    HatchContext db, ReportPoster poster, FlowPoster flow, FlowChartFile charts, ChatOutbox outbox, TimeProvider time,
    ILogger<ChatFlowJob> logger) : IAppJob
{
    /// <summary>The most schedules posted in one tick; what is left is due on the next.</summary>
    public const int MaxPerTick = 100;

    /// <summary>The most pictures drawn in one tick; a due schedule that asks for one past that waits for the next tick.</summary>
    public const int MaxPicturesPerTick = 5;

    /// <summary>The pictures this tick has drawn, or tried to.</summary>
    private int pictures;

    public string Name => "ChatFlow";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await TickAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The chat flow job's tick failed - the next one tries again");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var due = await db.ChatRoomFlowSchedules.AsNoTracking()
            .Where(s => s.NextPostAt <= now)
            .OrderBy(s => s.NextPostAt).ThenBy(s => s.RoomId)
            .Take(MaxPerTick)
            .Select(s => s.RoomId)
            .ToListAsync(ct);

        pictures = 0;
        foreach (var roomId in due)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await PostAsync(roomId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (DbUpdateException)
            {
                // A concurrency failure is a DbUpdateException too. Either another copy of Hatch posted
                // this slot first, or the room was removed since it was read: neither is an error.
                logger.LogInformation("Chat room {RoomId} flow report was posted by another copy or the room is gone - skipped", roomId);
                db.ChangeTracker.Clear();
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Chat room {RoomId} flow report could not be posted - the other rooms go on", roomId);
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>One schedule: read afresh, so a change since the list was taken is seen.</summary>
    private async Task PostAsync(int roomId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        var schedule = await db.ChatRoomFlowSchedules.FirstOrDefaultAsync(s => s.RoomId == roomId, ct);
        var now = time.GetUtcNow();
        if (schedule is null || schedule.NextPostAt > now) return;

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            logger.LogWarning("Chat room {RoomId} flow schedule names a time zone this host does not know - skipped", roomId);
            return;
        }

        var spec = new FlowScheduleSpec(schedule.EveryHours, schedule.StartsAt, zone);
        var slot = schedule.NextPostAt;
        var daily = FlowScheduleClock.SlotOf(spec, slot)?.Daily ?? false;

        // A flow slot is a fixed grid, so the first slot after now is the one step needed: unlike the
        // progress report's catch-up, there is no period to lose by skipping ahead.
        var next = FlowScheduleClock.Following(spec, now).At;
        if (next <= slot) throw new InvalidOperationException($"The schedule's next slot ({next:u}) is not after {slot:u}");
        schedule.NextPostAt = next.ToUniversalTime();

        var carried = await poster.CarriedAsync(roomId, ct);
        if (carried is null) return;
        if (carried.Count == 0)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        var subject = $"flow:{roomId}:{slot.UtcDateTime:yyyyMMdd'T'HHmm'Z'}";
        if (await outbox.KnowsAsync(ChatMessageKind.Flow, subject, ct))
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        // The period ends at the second, as a post sent by hand does.
        var end = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var composed = await flow.ComposeAsync(carried, schedule.EveryHours, zone, end, ct);
        if (composed.Outcome != FlowOutcome.Composed)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        // Nothing is saved, so the schedule is still due.
        if (pictures >= MaxPicturesPerTick) return;
        pictures++;

        var file = await charts.MakeAsync(carried, end, daily, zone, logger, ct);

        // A print takes long enough for an admin to have saved or removed the schedule meanwhile.
        // What was read before it is then neither posted nor saved over theirs.
        var setAt = await db.ChatRoomFlowSchedules.AsNoTracking()
            .Where(s => s.RoomId == roomId)
            .Select(s => (DateTimeOffset?)s.SetAt)
            .FirstOrDefaultAsync(ct);
        if (setAt != schedule.SetAt) return;

        await outbox.QueueToRoomAsync(ChatMessageKind.Flow, subject, roomId, composed.Content!, ct, file);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Chat room {RoomId} flow report {Outcome} for the slot at {Slot:u}", roomId, composed.Outcome, slot);
    }
}
