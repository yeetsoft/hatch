using Hatch.Api.Jobs;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Posts each room's progress report on its day. Once a minute it takes the schedules whose next post is
/// due and, for each, queues the message <see cref="ReportPoster"/> composes to the schedule's room,
/// written for whoever the schedule says. The sender delivers it, and is unchanged: a post it refuses is
/// tried again, and counted as waiting and then as dropped, as a changelog message is.
///
/// <para>The schedule moves on in the same save that queues the message, to the next slot after now. A
/// post that came due while Hatch was down goes out once, when it is back; the slots it missed are not
/// posted one by one. The message's subject is unique to the room and the slot, so two copies of Hatch
/// cannot both post one slot: the second one's save is refused and it goes on.</para>
///
/// <para>A post covers from where the room's last post that was <em>sent</em> left off, so a post the
/// sender dropped, or a quiet week with nothing to say, loses the room no period.</para>
///
/// <para>A schedule that asks for the PDF has it made here, once, and queued with its message. A print is
/// slow, so a tick makes only a few: a due schedule past that is left as it was, and is due on the next.
/// One that cannot be made does not hold the message back.</para>
///
/// <para>Never throws, because Quartz re-fires a job that does. One schedule that fails is logged and does
/// not stop the others. A job's context has no request, so it reads every project; each report is read in
/// a context bounded to the projects its own room carries.</para>
/// </summary>
[DisallowConcurrentExecution]
public class ChatReportJob(
    HatchContext db, ReportPoster poster, ChatOutbox outbox, ReportPdf pdfs, TimeProvider time,
    ILogger<ChatReportJob> logger) : IAppJob
{
    /// <summary>The most schedules posted in one tick; what is left is due on the next.</summary>
    public const int MaxPerTick = 100;

    /// <summary>The most PDFs made in one tick; a due schedule that asks for one past that waits for the next.</summary>
    public const int MaxPdfsPerTick = 5;

    /// <summary>The PDFs this tick has made, or tried to.</summary>
    private int renders;

    public string Name => "ChatReport";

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
            logger.LogWarning(e, "The chat report job's tick failed - the next one tries again");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var due = await db.ChatRoomReportSchedules.AsNoTracking()
            .Where(s => s.NextPostAt <= now)
            .OrderBy(s => s.NextPostAt).ThenBy(s => s.RoomId)
            .Take(MaxPerTick)
            .Select(s => s.RoomId)
            .ToListAsync(ct);

        renders = 0;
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
                logger.LogInformation("Chat room {RoomId} report was posted by another copy or the room is gone - skipped", roomId);
                db.ChangeTracker.Clear();
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Chat room {RoomId} report could not be posted - the other rooms go on", roomId);
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// The slot after <paramref name="slot"/>. One that does not come later is a schedule that cannot move
    /// on, which would hold the job in its loop for good; it fails that schedule alone instead.
    /// </summary>
    private static DateTimeOffset Following(ReportScheduleSpec spec, DateTimeOffset slot)
    {
        var next = ReportScheduleClock.Following(spec, slot);
        if (next <= slot) throw new InvalidOperationException($"The schedule's next slot ({next:u}) is not after {slot:u}");

        return next;
    }

    /// <summary>One schedule: read afresh, so a change since the list was taken is seen.</summary>
    private async Task PostAsync(int roomId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();

        var schedule = await db.ChatRoomReportSchedules.FirstOrDefaultAsync(s => s.RoomId == roomId, ct);
        var now = time.GetUtcNow();
        if (schedule is null || schedule.NextPostAt > now) return;

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            logger.LogWarning("Chat room {RoomId} report schedule names a time zone this host does not know - skipped", roomId);
            return;
        }

        var spec = new ReportScheduleSpec(schedule.Every, schedule.Weekday, schedule.At, zone);
        var slot = schedule.NextPostAt;

        // The next slot after now, stepping by the schedule's own interval: a post that is days late goes
        // out once, and the slots it missed do not. NextPost would be wrong for 2 and 4 weeks.
        var next = Following(spec, slot);
        while (next <= now) next = Following(spec, next);
        schedule.NextPostAt = next.ToUniversalTime();

        var carried = await poster.CarriedAsync(roomId, ct);
        if (carried is null) return;

        // The period ends at the second, as a post sent by hand does.
        var end = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var last = (await poster.LastSentAsync([roomId], ct)).GetValueOrDefault(roomId);
        var start = ReportScheduleClock.Covers(spec, slot, last == default ? null : last.To).From;

        var subject = $"report:{roomId}:{slot.UtcDateTime:yyyyMMdd'T'HHmm'Z'}";
        if (carried.Count == 0 || start >= end || await outbox.KnowsAsync(ChatMessageKind.Report, subject, ct))
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        var composed = await poster.ComposeAsync(carried, schedule.WrittenFor, zone, start, end, ct);
        if (composed.Outcome == ReportOutcome.Composed)
        {
            ChatFile? file = null;
            if (schedule.AttachPdf)
            {
                // Nothing is saved, so the schedule is still due.
                if (renders >= MaxPdfsPerTick) return;
                renders++;

                file = await ReportChatFile.MakeAsync(pdfs, carried, start, end, zone, schedule.WrittenFor, logger, ct);

                // A print takes long enough for an admin to have saved or removed the schedule meanwhile.
                // What was read before it is then neither posted nor saved over theirs.
                var setAt = await db.ChatRoomReportSchedules.AsNoTracking()
                    .Where(s => s.RoomId == roomId)
                    .Select(s => (DateTimeOffset?)s.SetAt)
                    .FirstOrDefaultAsync(ct);
                if (setAt != schedule.SetAt) return;
            }

            await outbox.QueueToRoomAsync(ChatMessageKind.Report, subject, roomId, composed.Content!, ct, file);
            db.ChatRoomReportPosts.Add(new EfHatchChatRoomReportPost { RoomId = roomId, Subject = subject, CoversFrom = start, CoversTo = end });
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation("Chat room {RoomId} report {Outcome} for the slot at {Slot:u}", roomId, composed.Outcome, slot);
    }
}
