using System.Security.Cryptography;
using System.Text;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Keeps the takeover message in a chat thread true (HA-3608): posts it where the agent has offered a
/// takeover, binds it to a takeover somebody opened on the page, and edits it as the takeover moves.
/// Run at the end of each tick of <see cref="ChatConversationRelayJob"/>, so no job of its own and no
/// new trigger.
/// </summary>
/// <remarks>
/// <para>Nothing the message says is stored: <see cref="DrawAsync"/> builds it from the takeover each
/// time, and a message is edited only when what it would show has changed, at most once every
/// <see cref="ChatDelivery.Interval"/>. The minutes a ticket has been held are left out of that
/// comparison, so a waiting message is not edited every minute for the sake of a number.</para>
///
/// <para>A press replaces the message at once through <see cref="ChatTakeoverPress"/>, which draws with
/// the same method, so whoever moved the takeover, the thread and the page tell one story.</para>
/// </remarks>
public sealed class ChatTakeoverRelay(
    HatchContext db, IChatProvider provider, ChatLinks links, ConversationService conversations, Runners runners,
    IssueClaims claims, RunnerTakeovers takeovers, TimeProvider time, ILogger<ChatTakeoverRelay> logger)
{
    /// <summary>What a message shows now. <paramref name="Hash"/> leaves the minutes out.</summary>
    /// <param name="Stale">An offer that was never taken, and is no longer standing.</param>
    public sealed record Drawn(ChatMessageContent Content, string Hash, bool Stale);

    private sealed record Facts(
        Dictionary<Guid, Runner> Keyed,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> Held);

    private Facts? facts;

    /// <summary>
    /// Brings the takeover messages up to date, and answers the calls it made.
    /// </summary>
    /// <param name="tokenOf">The token to write to a workspace with, or null where it is to be left alone this tick.</param>
    /// <param name="leave">Called with a workspace the chat service refused, so nothing more is sent to it this tick.</param>
    /// <param name="budget">The most calls to the chat service to make.</param>
    public async Task<int> RunAsync(Func<int, Task<string?>> tokenOf, Action<int> leave, int budget, CancellationToken ct)
    {
        facts = null;
        await MakeRowsAsync(ct);

        var due = await db.ChatTakeoverMessages.AsNoTracking()
            .Where(m => !m.Closed)
            .OrderBy(m => m.EditedAt != null)
            .ThenBy(m => m.EditedAt)
            .ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.EditedAt, m.ChatConversation!.WorkspaceId })
            .ToListAsync(ct);

        var calls = 0;
        foreach (var message in due)
        {
            if (calls >= budget) break;
            ct.ThrowIfCancellationRequested();

            if (time.GetUtcNow() - message.EditedAt < ChatDelivery.Interval) continue;
            if (await tokenOf(message.WorkspaceId) is not { } token) continue;

            var (made, stopped) = await RelayAsync(message.Id, token, ct);
            calls += made;
            if (stopped) leave(message.WorkspaceId);
        }

        return calls;
    }

    /// <summary>Gives each standing offer its row, and each takeover opened elsewhere a message to follow it.</summary>
    private async Task MakeRowsAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var since = now - ChatMentionFiler.AskLifetime;

        // The newest offer in a conversation, where nothing has answered it and no row is yet made.
        var offers = await (
                from c in db.ChatConversations.AsNoTracking()
                where c.ConversationId != null
                join e in db.ConversationEvents.AsNoTracking() on c.ConversationId!.Value equals e.ConversationId
                where e.Kind == EfHatchConversationEvent.Offer && e.At >= since
                    && !db.ChatTakeoverMessages.Any(m => m.ChatConversationId == c.Id && m.OfferEventId == e.Id)
                    && !db.ConversationEvents.Any(x => x.ConversationId == e.ConversationId && x.Id > e.Id
                        && (x.Kind == EfHatchConversationEvent.Offer || x.Kind == EfHatchConversationEvent.Takeover
                            || x.Kind == EfHatchConversationEvent.Returned))
                orderby e.Id
                select new { Thread = c.Id, Offer = e.Id })
            .ToListAsync(ct);

        foreach (var offer in offers)
        {
            db.ChatTakeoverMessages.Add(new EfHatchChatTakeoverMessage
            {
                ChatConversationId = offer.Thread, OfferEventId = offer.Offer, CreatedAt = now,
            });
            await SaveAsync(ct);
        }

        var open = await (
                from t in db.RunnerTakeovers.AsNoTracking()
                where t.EndedAt == null && !db.ChatTakeoverMessages.Any(m => m.TakeoverId == t.Id)
                join c in db.ChatConversations.AsNoTracking() on t.ConversationId equals c.ConversationId
                orderby t.AskedAt, c.Id
                select new { t.Id, t.ApiKeyId, Thread = c.Id })
            .ToListAsync(ct);

        foreach (var takeover in open.GroupBy(t => t.Id).Select(g => g.First()))
        {
            // Judged first: one that has already ended needs no message made for it.
            if (await takeovers.SettleAsync(takeover.ApiKeyId, ct) is not { } current || current.Id != takeover.Id) continue;

            var unpressed = await db.ChatTakeoverMessages
                .Where(m => m.ChatConversationId == takeover.Thread && m.TakeoverId == null && !m.Dismissed && !m.Closed && m.PressedBy == null)
                .OrderByDescending(m => m.Id)
                .FirstOrDefaultAsync(ct);

            if (unpressed is null)
                db.ChatTakeoverMessages.Add(new EfHatchChatTakeoverMessage
                {
                    ChatConversationId = takeover.Thread, TakeoverId = takeover.Id, CreatedAt = now,
                });
            else
                unpressed.TakeoverId = takeover.Id;

            await SaveAsync(ct);
        }
    }

    /// <summary>Brings one message up to date. Answers the calls made, and whether the workspace is to be left.</summary>
    private async Task<(int Calls, bool Stopped)> RelayAsync(long id, string token, CancellationToken ct)
    {
        var row = await db.ChatTakeoverMessages
            .Include(m => m.ChatConversation!).ThenInclude(c => c.Conversation)
            .FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row is not { ChatConversation: { Conversation: { } conversation } thread })
        {
            if (row is not null)
            {
                row.Closed = true;
                await SaveAsync(ct);
            }

            return (0, false);
        }

        var drawn = await DrawAsync(row, conversation, ct);
        var now = time.GetUtcNow();

        if (drawn.Stale)
        {
            row.Closed = true;
            await SaveAsync(ct);
            return (0, false);
        }

        var calls = 0;
        if (drawn.Hash != row.Shown)
        {
            calls = 1;
            var posting = row.MessageId is null;
            var sent = posting
                ? await provider.PostInThreadAsync(token, thread.ChannelId, thread.ThreadId, drawn.Content, ct)
                : await provider.UpdateAsync(token, thread.ChannelId, row.MessageId!, drawn.Content, ct);

            if (sent.Outcome is not (ChatSendOutcome.Sent or ChatSendOutcome.RoomRefused)) return (calls, true);

            // The thread, the channel or the message is gone: recorded as shown, so it is not asked again.
            if (sent.Outcome == ChatSendOutcome.RoomRefused)
            {
                logger.LogWarning(
                    "A takeover message in chat workspace {WorkspaceId} could not be sent: {Sentence}", thread.WorkspaceId, sent.Sentence);
                row.Closed = true;
            }
            else if (posting && sent.MessageId is { } posted) row.MessageId = posted;
            // A post that named no message cannot be edited, and posting it again would repeat it.
            else if (posting) row.Closed = true;

            row.Shown = drawn.Hash;
            row.EditedAt = now;
            if (!await SaveAsync(ct) || row.Closed) return (calls, false);
        }

        // An ended takeover is looked at once more after its last word: the loop's report may follow it.
        if (await EndedAtAsync(row, ct) is { } ended && now - ended >= ChatDelivery.Interval)
        {
            row.Closed = true;
            await SaveAsync(ct);
        }

        return (calls, false);
    }

    private async Task<DateTimeOffset?> EndedAtAsync(EfHatchChatTakeoverMessage row, CancellationToken ct)
    {
        if (row.Dismissed) return time.GetUtcNow();
        if (row.TakeoverId is not { } id) return null;

        return await db.RunnerTakeovers.AsNoTracking().Where(t => t.Id == id).Select(t => t.EndedAt).FirstOrDefaultAsync(ct)
            ?? (await db.RunnerTakeovers.AnyAsync(t => t.Id == id, ct) ? null : time.GetUtcNow());
    }

    /// <summary>What a message shows now, built from the takeover it follows and nothing else stored.</summary>
    public async Task<Drawn> DrawAsync(EfHatchChatTakeoverMessage row, EfHatchConversation conversation, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        facts ??= new(await conversations.KeyedRunnersAsync(ct), await runners.HeldAsync(db, claims, now, ct));

        var runner = facts.Keyed.TryGetValue(conversation.ApiKeyId, out var known) ? known.Key!.Name : "the runner";
        var url = links.Conversation(conversation.Id);

        ChatMessageContent Make(int minutes, ChatTakeoverState state, string? ticket, string? when, ChatTakeoverEnding? ending = null) =>
            ChatTakeoverContent.For(row.Id, state, runner, ticket, minutes, when, ending, url);

        Drawn Of(ChatTakeoverState state, string? ticket, DateTimeOffset? since, string? when, ChatTakeoverEnding? ending = null, bool stale = false)
        {
            var minutes = since is { } s ? Math.Max(0, (int)(now - s).TotalMinutes) : 0;
            return new(Make(minutes, state, ticket, when, ending), Hash(Make(0, state, ticket, when, ending)), stale);
        }

        if (row.Dismissed) return Of(ChatTakeoverState.Dismissed, null, null, null);

        if (row.TakeoverId is not { } takeoverId)
        {
            var claim = takeovers.HostClaimFor(conversation, facts.Keyed, facts.Held, now);
            var stale = row.OfferEventId is { } offer
                && (now - row.CreatedAt >= ChatMentionFiler.AskLifetime
                    || await db.ConversationEvents.AnyAsync(x => x.ConversationId == conversation.Id && x.Id > offer
                        && (x.Kind == EfHatchConversationEvent.Offer || x.Kind == EfHatchConversationEvent.Takeover
                            || x.Kind == EfHatchConversationEvent.Returned), ct));
            return Of(ChatTakeoverState.Offer, claim?.Key, claim?.ClaimedAt, null, stale: stale);
        }

        var settled = await takeovers.SettleAsync(conversation.ApiKeyId, ct);
        var takeover = settled is { } open && open.Id == takeoverId
            ? open
            : await db.RunnerTakeovers.AsNoTracking().FirstOrDefaultAsync(t => t.Id == takeoverId, ct);

        if (takeover is null) return Of(ChatTakeoverState.Ended, null, null, null, ChatTakeoverContent.Ending(runner, EfHatchRunnerTakeover.Gone, null));

        if (takeover.EndedAt is null)
        {
            var state = ChatTakeoverContent.StateOf(RunnerTakeovers.StateOf(takeover));
            // The ticket is still the runner's while it is waited for; its time is the claim's.
            var held = takeovers.HostClaimFor(conversation, facts.Keyed, facts.Held, now);
            var since = held is { } claim && claim.Key == takeover.AskedKey ? claim.ClaimedAt : takeover.AskedAt;
            return Of(state, takeover.AskedKey, since, takeover.When);
        }

        var reported = await db.ConversationEvents.AsNoTracking()
            .Where(e => e.ConversationId == conversation.Id && e.Kind == EfHatchConversationEvent.Returned && e.At >= takeover.AskedAt)
            .OrderByDescending(e => e.Id)
            .Select(e => e.Body)
            .FirstOrDefaultAsync(ct);

        return Of(ChatTakeoverState.Ended, takeover.AskedKey, null, takeover.When, ChatTakeoverContent.Ending(runner, takeover.EndWhy, reported));
    }

    internal static string Hash(ChatMessageContent content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.Write())))[..16];

    /// <summary>False where the row went with its thread or its conversation while this ran.</summary>
    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
