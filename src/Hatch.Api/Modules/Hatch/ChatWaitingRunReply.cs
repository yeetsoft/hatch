using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Offers a reply in an open run's thread back to the person: their words quoted, the ticket's key, and the button
/// <em>Send as my answer</em> and, where a runner of theirs can answer, <em>Ask about it</em>. Nothing is written to the
/// ticket here; the press does that (<see cref="RunTypedWords"/> for Send, <see cref="RunAsk"/> for Ask). No model is called.
/// </summary>
/// <remarks>
/// <para>The message's id is claimed on the item's row first, in one statement where the database has them, so two
/// copies of one reply sent at once offer once, and a second copy later is the router's
/// <see cref="ChatConversationRoute.Handled"/>. A different second reply changes the open offer's words and edits its
/// message, so the button sends what is quoted. Where an item cannot take words - it names no ticket, it holds several
/// tickets, or the words are longer than one comment - a line says why and there is no button.</para>
///
/// <para>A message that cannot be posted or edited is logged by the run with the type of the failure alone, and
/// dropped: the person can say it again.</para>
/// </remarks>
public sealed class ChatWaitingRunReply(
    HatchContext db, ChatWaitingRun run, ChatMentionFiler filer, ChatLinks links, TimeProvider time)
{
    /// <summary>The most a reply may hold: what one comment does.</summary>
    private const int MaxWords = EfHatchComment.MaxBodyLength;

    public async Task OfferAsync(int workspaceId, ChatConversationDecision decision, ChatMessagePosted message, CancellationToken ct)
    {
        if (decision.Item is not { } seen || decision.OpenRun is not { } open) return;

        if (!await ClaimAsync(seen.Id, message.MessageId, ct)) return;

        var item = await db.ChatWaitingRunItems.FirstOrDefaultAsync(i => i.Id == seen.Id, ct);
        if (item is null || item.State != EfHatchChatWaitingRunItem.Sent) return;

        if (await filer.OpenAsync(workspaceId, ct) is not { } opened) return;

        var words = message.Text.Trim();
        var run0 = await db.ChatWaitingRuns.FirstOrDefaultAsync(r => r.Id == open.Id, ct) ?? open;

        if (WhyNot(item, words) is { } reason)
        {
            await run.PostAsync(opened.Token, run0, ChatWaitingRunContent.NoOffer(reason), ct);
            return;
        }

        var key = item.IssueKey!;
        var hadOffer = item.OfferText is not null && item.OfferMessageId is not null;
        item.OfferText = words;
        await db.SaveChangesAsync(ct);

        // A conversation already about the item is the thread's, so a further reply joins it and never reaches here.
        var canAsk = decision.Candidates.Count > 0;
        var why = canAsk ? null : NoRunnerWhy(decision);
        var content = ChatWaitingRunContent.Offer(links, key, words, item.Id, canAsk, why);
        if (hadOffer)
        {
            await run.SettleMessageAsync(opened.Token, run0, item.OfferMessageId!, content, ct);
            return;
        }

        var posted = await run.PostAsync(opened.Token, run0, content, ct);
        if (posted?.Outcome == ChatSendOutcome.Sent)
        {
            item.OfferMessageId = posted.MessageId;
        }
        else
        {
            // Nobody was shown a button, so there is nothing for the words to wait for.
            item.OfferText = null;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The words <see cref="AssistantNoticeWords.NoneRunning"/> says where no runner can answer, as lines for the offer: its
    /// title in bold first, since an offer has a title of its own, then each runner and how to start one.
    /// </summary>
    private IReadOnlyList<IReadOnlyList<ChatSpan>> NoRunnerWhy(ChatConversationDecision decision)
    {
        var said = AssistantNoticeWords.NoneRunning(decision.Runners, time.GetUtcNow(), links.Runner);
        return [[new ChatSpan(said.Title, Bold: true)], .. said.Rich ?? []];
    }

    /// <summary>Why a reply cannot be sent for this item, or null where it can.</summary>
    private static string? WhyNot(EfHatchChatWaitingRunItem item, string words)
    {
        if (item.IssueKey is null)
            return "This item names no ticket, so there is nowhere to put your words. Say it on the ticket in Hatch.";

        // Several tickets in one item: the basis lists each as KEY=status. A reply cannot say which one it is for.
        if (item.Kind == WaitingKinds.HumanWork && item.Basis is { } basis && basis.Contains('='))
            return "This item holds several tickets, and a reply cannot say which one it is for. Comment on the ticket in Hatch.";

        if (words.Length > MaxWords)
            return $"Your reply is longer than one comment holds, which is {MaxWords:N0} characters. Say it on the ticket in Hatch.";

        return null;
    }

    /// <summary>
    /// Takes the message's id as the item's last reply, once. False where it already was: another copy of the same
    /// message got here first. On a database with no statements of that kind the check is read-then-write.
    /// </summary>
    private async Task<bool> ClaimAsync(long itemId, string messageId, CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            var claimed = await db.ChatWaitingRunItems
                .Where(i => i.Id == itemId && i.State == EfHatchChatWaitingRunItem.Sent
                    && (i.ReplyMessageId == null || i.ReplyMessageId != messageId))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ReplyMessageId, messageId), ct);
            return claimed > 0;
        }

        var row = await db.ChatWaitingRunItems.FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (row is null || row.State != EfHatchChatWaitingRunItem.Sent || row.ReplyMessageId == messageId) return false;

        row.ReplyMessageId = messageId;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
