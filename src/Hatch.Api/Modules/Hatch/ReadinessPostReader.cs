using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads when a room's last scheduled readiness post was composed. A post is a slot: the rows of one room
/// that share a composed instant, one for each project's message. A slot counts only where every message in it
/// was sent, so a slot with one dropped, or still waiting, is not the last and the one before it is.
/// </summary>
/// <remarks>
/// The messages are read without the caller's scope. A readiness message names its project, and the message
/// table is filtered by project, so a caller who cannot see one project of a slot would otherwise read its
/// message as missing, the slot as unsent, and a wrong instant. The answer is an instant and nothing of the
/// message, so the caller is shown none of what they may not see.
/// </remarks>
internal static class ReadinessPostReader
{
    /// <summary>The kind a readiness message is queued under.</summary>
    internal const string Kind = "readiness";

    /// <summary>Each room's last counted slot, as the instant it was composed. A room with none is left out.</summary>
    public static async Task<Dictionary<int, DateTimeOffset>> LastComposedAsync(
        HatchContext db, IReadOnlyCollection<int> roomIds, CancellationToken ct)
    {
        if (roomIds.Count == 0) return [];

        var rows = await db.ChatRoomReadinessPosts.AsNoTracking().IgnoreQueryFilters()
            .Where(p => roomIds.Contains(p.RoomId))
            .Select(p => new
            {
                p.RoomId,
                p.ComposedAt,
                Sent = db.ChatMessages.Any(m => m.Kind == Kind && m.Subject == p.Subject && m.SentRevision > 0 && m.SentRevision == m.Revision),
            })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => (r.RoomId, r.ComposedAt))
            .Where(slot => slot.All(r => r.Sent))
            .GroupBy(slot => slot.Key.RoomId)
            .ToDictionary(g => g.Key, g => g.Max(slot => slot.Key.ComposedAt));
    }
}
