using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the conversation controllers and the runner's switch share about an open turn (HA-3703):
/// when it was last heard from, and how the board ends one itself.
/// </summary>
internal static class ConversationTurnRules
{
    /// <summary>The transcript line of a turn whose runner went away.</summary>
    public const string RunnerGone = "the runner stopped answering";

    /// <summary>
    /// Each claimed turn's last sign of life, by turn id: the later of when it was claimed and its
    /// newest line. Not the line alone, since a turn that waited in the queue has an old one. One
    /// grouped read.
    /// </summary>
    public static async Task<Dictionary<Guid, DateTimeOffset>> LastSignsAsync(
        HatchContext db, IReadOnlyCollection<EfHatchConversationTurn> claimed, CancellationToken ct)
    {
        if (claimed.Count == 0) return [];

        var conversations = claimed.Select(t => t.ConversationId).ToList();
        var turns = claimed.Select(t => t.Id).ToList();
        var newest = await db.ConversationEvents.AsNoTracking()
            .Where(e => conversations.Contains(e.ConversationId) && turns.Contains(e.TurnId))
            .GroupBy(e => e.TurnId)
            .Select(g => new { TurnId = g.Key, At = g.Max(e => e.At) })
            .ToDictionaryAsync(g => g.TurnId, g => g.At, ct);

        return claimed.ToDictionary(t => t.Id, t =>
        {
            var at = t.ClaimedAt ?? t.CreatedAt;
            return newest.TryGetValue(t.Id, out var line) && line > at ? line : at;
        });
    }

    /// <summary>
    /// Ends a turn that is still in the state it was read in, with one line in the transcript saying
    /// why. False, and nothing written, where it has moved on since.
    /// </summary>
    public static async Task<bool> EndAsync(
        HatchContext db, EfHatchConversationTurn turn, string outcome, string kind, string body,
        DateTimeOffset now, CancellationToken ct)
    {
        var (turnId, conversationId, state) = (turn.Id, turn.ConversationId, turn.State);

        var ended = await db.ConversationTurns
            .Where(t => t.Id == turnId && t.State == state)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.State, EfHatchConversationTurn.Ended)
                .SetProperty(t => t.Outcome, outcome)
                .SetProperty(t => t.EndedAt, (DateTimeOffset?)now), ct);
        if (ended != 1) return false;

        db.ConversationEvents.Add(new EfHatchConversationEvent
        {
            ConversationId = conversationId,
            TurnId = turnId,
            Kind = kind,
            Body = body,
            At = now,
        });
        await db.SaveChangesAsync(ct);

        await db.Conversations.Where(c => c.Id == conversationId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UpdatedAt, now), ct);

        return true;
    }
}
