using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What one work-session rule decided: the session it leaves, or a refusal with a
/// status and a sentence. The controller turns it into a response.
/// </summary>
public sealed record WorkSessionOutcome(EfHatchWorkSession? Session, int Status, string? Message)
{
    public static WorkSessionOutcome Ok(EfHatchWorkSession session) => new(session, StatusCodes.Status200OK, null);

    public static WorkSessionOutcome Refused(int status, string message) => new(null, status, message);

    public bool IsOk => Session is not null;
}

/// <summary>
/// What adding a note decided: the entry it leaves or found, or a refusal with a
/// status and a sentence.
/// </summary>
public sealed record WorkSessionEntryOutcome(EfHatchWorkSessionEntry? Entry, int Status, string? Message)
{
    public static WorkSessionEntryOutcome Ok(EfHatchWorkSessionEntry entry) => new(entry, StatusCodes.Status200OK, null);

    public static WorkSessionEntryOutcome Refused(int status, string message) => new(null, status, message);
}

/// <summary>
/// The rules of a person's work sessions (HA-3243 and HA-3244), kept out of the
/// controller so each can be tested alone.
/// </summary>
/// <remarks>
/// Every time is compared and stored in UTC, because Npgsql refuses a
/// <see cref="DateTimeOffset"/> with another offset. Rule 6 of the epic, one running
/// session at a time, is held by a unique partial index; the code answers the
/// common case itself and treats the index's refusal as the same answer.
/// </remarks>
public sealed class WorkSessions(HatchContext db, TimeProvider time)
{
    /// <summary>A session is at most this long.</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromHours(24);

    /// <summary>
    /// The session as it is answered, its entries oldest first (by time, then id). The
    /// <paramref name="step"/> is required so that no route can forget the person's rounding.
    /// </summary>
    public static WorkSessionDto Dto(EfHatchWorkSession s, string step)
    {
        long? seconds = s.EndedAt is { } ended ? Math.Max(0, (long)Math.Floor((ended - s.StartedAt).TotalSeconds)) : null;
        return new(
            s.Id, s.StartedAt, s.EndedAt, s.Purpose,
            s.Entries.OrderBy(e => e.At).ThenBy(e => e.Id).Select(EntryDto).ToList(),
            seconds, seconds is { } exact ? HoursOf(exact, step) : null);
    }

    /// <summary>
    /// The seconds of a session once rounded to <paramref name="step"/>: to the nearest step,
    /// a tie going up. With <see cref="WorkRoundingStep.None"/> (or any step it does not know)
    /// they are the seconds as they came. The one rule: every figure, in the app and in an
    /// export, comes from here.
    /// </summary>
    public static long RoundedSeconds(long seconds, string step)
    {
        var size = WorkRoundingStep.Seconds(step);
        return size == 0 ? seconds : (seconds + size / 2) / size * size;
    }

    /// <summary>
    /// The hours of a session of <paramref name="seconds"/> at <paramref name="step"/>, to two
    /// places, half away from zero.
    /// </summary>
    public static decimal HoursOf(long seconds, string step) =>
        Math.Round(RoundedSeconds(seconds, step) / 3600m, 2, MidpointRounding.AwayFromZero);

    /// <summary>The person's rounding step; none where they have never chosen.</summary>
    public async Task<string> StepAsync(Guid personId, CancellationToken ct) =>
        await db.PersonRoundings.AsNoTracking().Where(r => r.PersonId == personId).Select(r => r.Step).FirstOrDefaultAsync(ct)
        ?? WorkRoundingStep.None;

    /// <summary>Saves the person's rounding step, one row each.</summary>
    public async Task SetStepAsync(Guid personId, string step, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var row = await db.PersonRoundings.FirstOrDefaultAsync(r => r.PersonId == personId, ct);
        if (row is null)
            db.PersonRoundings.Add(new EfHatchPersonRounding { PersonId = personId, Step = step, UpdatedAt = now });
        else
        {
            row.Step = step;
            row.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    public static WorkSessionEntryDto EntryDto(EfHatchWorkSessionEntry e) => new(e.Id, e.Kind, e.At, e.Text);

    /// <summary>The person's running session, with its entries, or none.</summary>
    public Task<EfHatchWorkSession?> RunningAsync(Guid personId, CancellationToken ct) =>
        db.WorkSessions.Include(w => w.Entries).FirstOrDefaultAsync(w => w.PersonId == personId && w.EndedAt == null, ct);

    /// <summary>
    /// Starts a session, then or now. With one running it answers that one and
    /// writes nothing, whatever <paramref name="startedAt"/> says.
    /// </summary>
    public async Task<WorkSessionOutcome> ClockInAsync(Guid personId, DateTimeOffset? startedAt, CancellationToken ct)
    {
        if (await RunningAsync(personId, ct) is { } running) return WorkSessionOutcome.Ok(running);

        var now = time.GetUtcNow();
        var start = (startedAt ?? now).ToUniversalTime();
        if (start > now) start = now;

        if (now - start > MaxLength)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, "a session can start at most 24 hours ago - add it as a session of its own");

        if (await OverlapAsync(personId, null, start, now, now, ct) is { } other)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, RunsInto(other));

        var session = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = personId, StartedAt = start };
        db.WorkSessions.Add(session);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsOneRunning(e))
        {
            // Another request clocked this person in between the read and the write:
            // the index kept the second out, and the answer is the one that won.
            db.Entry(session).State = EntityState.Detached;
            if (await RunningAsync(personId, ct) is { } winner) return WorkSessionOutcome.Ok(winner);
            throw;
        }

        return WorkSessionOutcome.Ok(session);
    }

    /// <summary>Ends the running session, then or now.</summary>
    public async Task<WorkSessionOutcome> ClockOutAsync(Guid personId, DateTimeOffset? endedAt, CancellationToken ct)
    {
        if (await RunningAsync(personId, ct) is not { } running)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, "there is no session running to clock out of");

        var now = time.GetUtcNow();
        if (endedAt is null && now - running.StartedAt > MaxLength)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status409Conflict,
                "this session has run more than 24 hours - say when it ended with endedAt");

        var end = (endedAt ?? now).ToUniversalTime();
        if (Check(running.StartedAt, end, now) is { } refusal) return refusal;

        // Shrinking a session into its own span cannot run it into another, but the
        // rule is cheap and the check is the one every write holds.
        if (await OverlapAsync(personId, running.Id, running.StartedAt, end, now, ct) is { } other)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, RunsInto(other));

        running.EndedAt = end;
        await db.SaveChangesAsync(ct);
        return WorkSessionOutcome.Ok(running);
    }

    /// <summary>
    /// Moves a session's start, its end, or both. Another person's session is none.
    /// A running session given an end is ended.
    /// </summary>
    public async Task<WorkSessionOutcome> PatchAsync(
        Guid personId, Guid id, DateTimeOffset? startedAt, DateTimeOffset? endedAt, CancellationToken ct)
    {
        var session = await db.WorkSessions.Include(w => w.Entries)
            .FirstOrDefaultAsync(w => w.Id == id && w.PersonId == personId, ct);
        if (session is null) return WorkSessionOutcome.Refused(StatusCodes.Status404NotFound, "no such session");

        if (startedAt is null && endedAt is null)
            return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "give startedAt, endedAt or both");

        var now = time.GetUtcNow();
        var start = startedAt?.ToUniversalTime() ?? session.StartedAt;
        var end = endedAt?.ToUniversalTime() ?? session.EndedAt;

        if (Check(start, end, now) is { } refusal) return refusal;

        if (await OverlapAsync(personId, session.Id, start, end ?? now, now, ct) is { } other)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, RunsInto(other));

        session.StartedAt = start;
        session.EndedAt = end;
        await db.SaveChangesAsync(ct);
        return WorkSessionOutcome.Ok(session);
    }

    /// <summary>
    /// Adds a note to the person's running session, at <paramref name="at"/> or now.
    /// The same <paramref name="id"/> sent again on the same session answers the note
    /// already written and writes nothing, whatever the text says and whether or not
    /// the session has ended since; on another session it is a conflict that does not
    /// say whose.
    /// </summary>
    public async Task<WorkSessionEntryOutcome> AddNoteAsync(
        Guid personId, Guid sessionId, Guid id, string? text, DateTimeOffset? at, CancellationToken ct)
    {
        var session = await db.WorkSessions.FirstOrDefaultAsync(w => w.Id == sessionId && w.PersonId == personId, ct);
        if (session is null) return WorkSessionEntryOutcome.Refused(StatusCodes.Status404NotFound, "no such session");

        if (await db.WorkSessionEntries.FirstOrDefaultAsync(e => e.Id == id, ct) is { } existing)
            return Known(existing, sessionId);

        if (session.EndedAt is not null)
            return WorkSessionEntryOutcome.Refused(
                StatusCodes.Status409Conflict, "this session has ended - clock in to write a note");

        var body = text?.Trim();
        if (string.IsNullOrEmpty(body))
            return WorkSessionEntryOutcome.Refused(StatusCodes.Status400BadRequest, "a note needs some text");
        if (body.Length > EfHatchComment.MaxBodyLength)
            return WorkSessionEntryOutcome.Refused(
                StatusCodes.Status400BadRequest, $"a note can be at most {EfHatchComment.MaxBodyLength:N0} characters");

        var now = time.GetUtcNow();
        var when = (at ?? now).ToUniversalTime();
        if (when < session.StartedAt)
            return WorkSessionEntryOutcome.Refused(
                StatusCodes.Status400BadRequest, "a note cannot be written before its session started");
        if (when > now)
            return WorkSessionEntryOutcome.Refused(StatusCodes.Status400BadRequest, "a note cannot be written in the future");

        var entry = new EfHatchWorkSessionEntry
        {
            Id = id,
            WorkSessionId = sessionId,
            Kind = WorkSessionEntryKind.Note,
            At = when,
            Text = body,
        };
        db.WorkSessionEntries.Add(entry);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsIdTaken(e))
        {
            // Another request wrote this id between the read and the write: the key
            // kept the second out, and the answer is the row that won.
            db.Entry(entry).State = EntityState.Detached;
            if (await db.WorkSessionEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } winner)
                return Known(winner, sessionId);
            throw;
        }

        return WorkSessionEntryOutcome.Ok(entry);
    }

    private static WorkSessionEntryOutcome Known(EfHatchWorkSessionEntry entry, Guid sessionId) =>
        entry.WorkSessionId == sessionId
            ? WorkSessionEntryOutcome.Ok(entry)
            : WorkSessionEntryOutcome.Refused(StatusCodes.Status409Conflict, "that id is already used by another note");

    /// <summary>
    /// Rule 4: starts no later than it ends, ends no later than now, at most 24
    /// hours long. A running session ends now, for all three.
    /// </summary>
    private static WorkSessionOutcome? Check(DateTimeOffset start, DateTimeOffset? end, DateTimeOffset now)
    {
        if (end is { } ended && ended > now)
            return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "a session cannot end in the future");

        var until = end ?? now;
        if (start > until)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest,
                end is null ? "a session cannot start in the future" : "a session cannot end before it starts");

        if (until - start > MaxLength)
            return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "a session can be at most 24 hours long");

        return null;
    }

    /// <summary>
    /// Another of the person's sessions that [<paramref name="start"/>, <paramref name="end"/>)
    /// runs into, the earliest first. A running session ends now; one that ends
    /// exactly where another starts does not overlap it.
    /// </summary>
    private Task<EfHatchWorkSession?> OverlapAsync(
        Guid personId, Guid? except, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now, CancellationToken ct) =>
        db.WorkSessions
            .Where(o => o.PersonId == personId && o.Id != except)
            .Where(o => o.StartedAt < end && start < (o.EndedAt ?? now))
            .OrderBy(o => o.StartedAt)
            .FirstOrDefaultAsync(ct);

    private static string RunsInto(EfHatchWorkSession other) =>
        $"this would run into the session that started {Stamp(other.StartedAt)} and "
        + (other.EndedAt is { } ended ? $"ended {Stamp(ended)}" : "is still running")
        + $" ({other.Id})";

    private static string Stamp(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'");

    /// <summary>The unique index on the running session refused a second one.</summary>
    private static bool IsOneRunning(DbUpdateException e) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>The entry table's key refused a second row with one id.</summary>
    private static bool IsIdTaken(DbUpdateException e) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
