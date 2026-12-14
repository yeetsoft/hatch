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

    public static WorkSessionDto Dto(EfHatchWorkSession s) => new(s.Id, s.StartedAt, s.EndedAt);

    /// <summary>The person's running session, or none.</summary>
    public Task<EfHatchWorkSession?> RunningAsync(Guid personId, CancellationToken ct) =>
        db.WorkSessions.FirstOrDefaultAsync(w => w.PersonId == personId && w.EndedAt == null, ct);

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
        var session = await db.WorkSessions.FirstOrDefaultAsync(w => w.Id == id && w.PersonId == personId, ct);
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
}
