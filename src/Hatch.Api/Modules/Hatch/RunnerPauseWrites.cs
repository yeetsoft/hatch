using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Lifts a pause the board set on a runner's session: the body <c>DELETE /api/runners/{name}/sessions/{id}/pause</c>
/// runs after its gate, and the part's proposal to lift one runs by a person's press.
/// </summary>
internal static class RunnerPauseWrites
{
    /// <summary>
    /// Clears the board's pause from <paramref name="session"/> and from every session of the key in the same place, ended
    /// ones included, and records the runner's state. The caller has checked that the session is board-paused and in force.
    /// </summary>
    public static async Task LiftAsync(
        HatchContext db, IAuthService keys, RunnerStateLog stateLog, EfApiKey key, EfHatchRunnerSession session,
        DateTimeOffset now, CancellationToken ct)
    {
        // A pause the board wrote outlives the row it was written on - see the
        // same comment on HeartbeatSessionAsync - so a restart in this checkout
        // would otherwise inherit it straight back. Cleared everywhere at once,
        // ended rows included.
        var siblings = await db.RunnerSessions
            .Where(s => s.ApiKeyId == key.Id && s.Where == session.Where
                && s.AgentDownKind == RunnerAgentDownKinds.BoardPaused && s.AgentDownUntil > now)
            .ToListAsync(ct);

        await stateLog.SettleAsync(db, keys, key.Name, now, ct);

        foreach (var sibling in siblings)
        {
            sibling.AgentDownUntil = null;
            sibling.AgentDownKind = null;
            sibling.AgentDownLine = null;
            sibling.PauseStreak = 0;
        }

        await db.SaveChangesAsync(ct);
        await stateLog.RecordAsync(db, keys, key.Name, now, ct);
    }
}
