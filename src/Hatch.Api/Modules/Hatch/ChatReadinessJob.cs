using Hatch.Api.Jobs;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Posts each room's readiness on its day. Once a minute it takes the readiness schedules whose next post is
/// due and, for each, queues the messages <see cref="ReadinessPoster"/> composes to the schedule's room: one
/// for each project the room carries that has an area to post, written for whoever the schedule says, with the
/// areas the schedule leaves out left out. The sender delivers them, and is unchanged: a post it refuses is
/// tried again, and counted as waiting and then as dropped, as a changelog message is.
///
/// <para>The schedule moves on in the same save that queues the messages and remembers the post, to the next
/// slot after now. A post that came due while Hatch was down goes out once, when it is back; the slots it
/// missed are not posted one by one. Each message's subject is unique to the room, the project and the slot,
/// so two copies of Hatch cannot both post one slot: the second one's save is refused and it goes on.</para>
///
/// <para>A post reads what moved from where the room's last post that was <em>sent</em> left off, so a post
/// the sender dropped loses the room no period. That is <see cref="ReadinessPostReader"/>'s sum, the one the
/// schedule list shows.</para>
///
/// <para>A schedule that asks for the PDF has one made here for each message, of the message's project, once,
/// and queued with it. A print is slow, so a tick makes only a few: a due schedule that asks for them once that
/// many are made is left as it was, and is due on the next. One schedule's are all made in one tick, so a room
/// with more projects than that still posts. A file that cannot be made does not hold its message back.</para>
///
/// <para>Never throws, because Quartz re-fires a job that does. One schedule that fails is logged and does not
/// stop the others. A job's context has no request, so it reads every project; each read is made in a context
/// bounded to the projects its own room carries.</para>
/// </summary>
[DisallowConcurrentExecution]
public class ChatReadinessJob(
    HatchContext db, ReadinessPoster poster, ReportPoster rooms, ChatOutbox outbox, ReadinessPdf pdfs, TimeProvider time,
    ILogger<ChatReadinessJob> logger) : IAppJob
{
    /// <summary>The most schedules posted in one tick; what is left is due on the next.</summary>
    public const int MaxPerTick = 100;

    /// <summary>
    /// Once this many PDFs are made in a tick, a due schedule that asks for them waits for the next. The one
    /// that reaches it makes all of its own.
    /// </summary>
    public const int MaxPdfsPerTick = 5;

    /// <summary>The PDFs this tick has made, or tried to.</summary>
    private int renders;

    public string Name => "ChatReadiness";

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
            logger.LogWarning(e, "The chat readiness job's tick failed - the next one tries again");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var due = await db.ChatRoomReadinessSchedules.AsNoTracking()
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
                // this slot first, or the room or its schedule was removed since it was read: neither is an error.
                logger.LogInformation("Chat room {RoomId} readiness was posted by another copy or the room is gone - skipped", roomId);
                db.ChangeTracker.Clear();
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Chat room {RoomId} readiness could not be posted - the other rooms go on", roomId);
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

        var schedule = await db.ChatRoomReadinessSchedules.FirstOrDefaultAsync(s => s.RoomId == roomId, ct);
        var now = time.GetUtcNow();
        if (schedule is null || schedule.NextPostAt > now) return;

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            logger.LogWarning("Chat room {RoomId} readiness schedule names a time zone this host does not know - skipped", roomId);
            return;
        }

        var spec = new ReportScheduleSpec(schedule.Every, schedule.Weekday, schedule.At, zone);
        var slot = schedule.NextPostAt;
        var setAt = schedule.SetAt;

        // The next slot after now, stepping by the schedule's own interval: a post that is days late goes
        // out once, and the slots it missed do not. NextPost would be wrong for 2 and 4 weeks.
        var next = Following(spec, slot);
        while (next <= now) next = Following(spec, next);
        schedule.NextPostAt = next.ToUniversalTime();

        var carried = await rooms.CarriedAsync(roomId, ct);
        if (carried is null) return;

        // What moved is read to the second, as a post sent by hand does, so the page a message opens reads
        // what the post read.
        var composedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        // Every area the room leaves out, whoever may see it: a job has no caller.
        var leaveOut = await LeftOutAsync(roomId, ct);

        var last = (await ReadinessPostReader.LastComposedAsync(db, [roomId], ct)).TryGetValue(roomId, out var composed) ? composed : (DateTimeOffset?)null;
        var since = ReportScheduleClock.Covers(spec, slot, last).From;

        var messages = carried.Count == 0
            ? []
            : await poster.ComposeAsync(carried, schedule.WrittenFor, zone, since, leaveOut, ct);

        if (messages.Count == 0)
        {
            await SaveMovedOnAsync(roomId, setAt, leaveOut, ct);
            logger.LogInformation("Chat room {RoomId} readiness had nothing to post for the slot at {Slot:u}", roomId, slot);
            return;
        }

        var subjects = messages.Select(m => SubjectOf(roomId, slot, m.ProjectId)).ToList();
        foreach (var subject in subjects)
        {
            if (!await outbox.KnowsAsync(ChatMessageKind.Readiness, subject, ct)) continue;

            // Another copy posted this slot. Queueing it again would edit a message already sent, so only
            // the move is saved.
            await SaveMovedOnAsync(roomId, setAt, leaveOut, ct);
            logger.LogInformation("Chat room {RoomId} readiness for the slot at {Slot:u} was already posted", roomId, slot);
            return;
        }

        var files = new ChatFile?[messages.Count];
        if (schedule.AttachPdf)
        {
            // Nothing is saved, so the schedule is still due.
            if (renders >= MaxPdfsPerTick) return;
            renders += messages.Count;

            for (var i = 0; i < messages.Count; i++)
            {
                var projectId = messages[i].ProjectId;
                var left = await ReadinessChatFile.LeftOutOfAsync(db, projectId, leaveOut, ct);

                files[i] = await ReadinessChatFile.MakeAsync(pdfs, projectId, since, zone, composedAt, schedule.WrittenFor, left, logger, ct);
            }
        }

        // A compose, and more so a print, takes long enough for an admin to have saved or removed the schedule
        // meanwhile. What was read before it is then neither posted nor saved over theirs.
        if (await ChangedAsync(roomId, setAt, leaveOut, ct)) return;

        for (var i = 0; i < messages.Count; i++)
        {
            var (projectId, content) = messages[i];
            await outbox.QueueToRoomAsync(ChatMessageKind.Readiness, subjects[i], roomId, content, ct, files[i], projectId);

            // Every message of a slot shares one composed instant: that is what makes them a slot.
            db.ChatRoomReadinessPosts.Add(new EfHatchChatRoomReadinessPost
            {
                RoomId = roomId, ProjectId = projectId, Subject = subjects[i], ReadSince = since, ComposedAt = composedAt,
            });
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Chat room {RoomId} readiness posted {Count} message(s) for the slot at {Slot:u}", roomId, messages.Count, slot);
    }

    /// <summary>
    /// Unique to the room, the slot and the project, and under the subject column's length: a Friday slot in a
    /// room with a five-digit id and a five-digit project reads under fifty characters.
    /// </summary>
    internal static string SubjectOf(int roomId, DateTimeOffset slot, int projectId) =>
        $"readiness:{roomId}:{slot.UtcDateTime:yyyyMMdd'T'HHmm'Z'}:{projectId}";

    private async Task<List<long>> LeftOutAsync(int roomId, CancellationToken ct) =>
        await db.ChatRoomReadinessAreas.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.RoomId == roomId).Select(a => a.AreaId).OrderBy(a => a).ToListAsync(ct);

    /// <summary>
    /// True where the schedule has been saved or removed, or its left-out areas changed, since they were read.
    /// A save writes the areas before the schedule's own row, so one that shows the new <c>SetAt</c> shows the
    /// new areas too.
    /// </summary>
    private async Task<bool> ChangedAsync(int roomId, DateTimeOffset setAt, IReadOnlyList<long> leaveOut, CancellationToken ct)
    {
        var current = await db.ChatRoomReadinessSchedules.AsNoTracking()
            .Where(s => s.RoomId == roomId)
            .Select(s => (DateTimeOffset?)s.SetAt)
            .FirstOrDefaultAsync(ct);

        return current != setAt || !(await LeftOutAsync(roomId, ct)).SequenceEqual(leaveOut);
    }

    /// <summary>Saves the schedule moved on, and nothing queued, unless it was changed meanwhile.</summary>
    private async Task SaveMovedOnAsync(int roomId, DateTimeOffset setAt, IReadOnlyList<long> leaveOut, CancellationToken ct)
    {
        if (await ChangedAsync(roomId, setAt, leaveOut, ct)) return;

        await db.SaveChangesAsync(ct);
    }
}
