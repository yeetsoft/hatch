using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The time a person spent waiting on their runner while a run was open: the minutes the run gives back. A span runs
/// from when the person's words were queued for the runner to when its turn ended, or to now while it has not.
/// Reading and typing, the gaps between turns, are the person's own time and are left out.
/// </summary>
internal static class ChatWaitingRunWait
{
    /// <summary>
    /// The length of the union of the spans. A span with no end runs to <paramref name="now"/>, an end after now is
    /// clamped to it, and a span that ends before it starts counts nothing. Two turns open at once count once.
    /// </summary>
    public static TimeSpan Of(IEnumerable<(DateTimeOffset From, DateTimeOffset? To)> turns, DateTimeOffset now)
    {
        var spans = turns
            .Select(t => (t.From, To: t.To is { } to && to < now ? to : now))
            .Where(s => s.To > s.From)
            .OrderBy(s => s.From)
            .ToList();

        var total = TimeSpan.Zero;
        DateTimeOffset? from = null, to = null;
        foreach (var span in spans)
        {
            if (to is { } end && span.From <= end)
            {
                if (span.To > end) to = span.To;
                continue;
            }

            if (from is { } start && to is { } last) total += last - start;
            (from, to) = (span.From, span.To);
        }

        if (from is { } s0 && to is { } e0) total += e0 - s0;
        return total;
    }

    /// <summary>
    /// The wait of the conversation held in the thread, read from its turns; zero where the thread has none. A turn
    /// that has ended - failed, stopped or cut off as well as answered - ends at its own end, and any other is still
    /// open and runs to <paramref name="now"/>.
    /// </summary>
    public static async Task<TimeSpan> OfThreadAsync(
        HatchContext db, int workspaceId, string channelId, string threadId, DateTimeOffset now, CancellationToken ct)
    {
        var conversations = await db.ChatConversations.AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId && r.ChannelId == channelId && r.ThreadId == threadId
                && r.ConversationId != null)
            .Select(r => r.ConversationId!.Value)
            .ToListAsync(ct);
        if (conversations.Count == 0) return TimeSpan.Zero;

        var turns = await db.ConversationTurns.AsNoTracking()
            .Where(t => conversations.Contains(t.ConversationId))
            .Select(t => new { t.CreatedAt, t.State, t.ClaimedAt, t.EndedAt })
            .ToListAsync(ct);

        return Of(
            turns.Select(t => (t.CreatedAt,
                t.State == EfHatchConversationTurn.Ended ? t.EndedAt ?? t.ClaimedAt ?? t.CreatedAt : (DateTimeOffset?)null)),
            now);
    }
}
