using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Adds a line to a person's work session when they make a todo or finish one while clocked in (HA-3280).
/// </summary>
/// <remarks>
/// <para>Called from the two routes that make and finish a todo, and nowhere else: the queue's <c>make</c>,
/// <c>state</c> and <c>pick</c> changes reach the same two routes, so they are covered without a hook of their own.</para>
/// <para>The line is staged on the caller's context and rides the caller's own save, so a todo and its line land
/// together or not at all. With no session covering the time nothing is staged and the todo's write is exactly what
/// it was. A key adds none: a session is a person's own.</para>
/// <para>There is no unique index behind "one line of each kind per todo". One writer per person makes the check
/// here enough, and a lost race leaves a second line the person can delete, where an index would fail the todo's
/// own write.</para>
/// </remarks>
public static class WorkSessionTodoLines
{
    /// <summary>
    /// Stages a <paramref name="kind"/> line for <paramref name="todo"/> on the session of the person making the
    /// request that covers the moment it happened: the change's <see cref="HatchContext.HappenedAt"/> when it carries
    /// one, else now. The session may have ended since. Does nothing when there is no such session, when the caller is
    /// not a person, or - for a done line - when the session already has one for this todo.
    /// </summary>
    public static async Task AddAsync(
        HatchContext db, IActorDirectory actors, TimeProvider time, string kind, EfHatchIssue todo, CancellationToken ct)
    {
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return;

        var at = (db.HappenedAt ?? time.GetUtcNow()).ToUniversalTime();
        var session = await db.WorkSessions
            .Where(w => w.PersonId == me.Id && w.StartedAt <= at && (w.EndedAt == null || w.EndedAt >= at))
            .OrderByDescending(w => w.StartedAt)
            .FirstOrDefaultAsync(ct);
        if (session is null) return;

        // Done, reopened, done again keeps the first line. A todo that is only being made has no line yet.
        if (kind == WorkSessionEntryKind.TodoDone
            && await db.WorkSessionEntries.AnyAsync(e => e.WorkSessionId == session.Id && e.TodoId == todo.Id && e.Kind == kind, ct))
            return;

        db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry
        {
            Id = Guid.NewGuid(),
            WorkSessionId = session.Id,
            Kind = kind,
            At = at,
            Text = null,
            Todo = todo,
        });
    }
}
