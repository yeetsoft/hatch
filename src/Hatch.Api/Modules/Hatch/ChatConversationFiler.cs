using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Carries a direct message to the app into a conversation on the sender's own runner, answered in the
/// message's thread: the one handler that acts on what <see cref="ChatConversationRouter"/> decides. It
/// starts a conversation for a message of its own, joins a reply in a conversation's thread, starts one
/// from a reply to a message Hatch sent about a failing runner or a stuck ticket, and says so in the thread
/// where more than one runner can answer and none is chosen, or none can. It never waits for the agent: the
/// relay job answers.
/// </summary>
/// <remarks>
/// <para>Every message handler runs for every message, in the order they are registered, so this one is
/// registered before <see cref="ChatDirectMessageFiler"/>, which asks the same router and files nothing
/// where it says yes. A message a conversation does not take is not this handler's, and nothing here is done for it.</para>
///
/// <para>A reply that cannot be posted is logged and dropped, with the type of the failure alone: no
/// queue, no retry. A conversation started for a message that is then refused is put back as it was.</para>
/// </remarks>
public sealed class ChatConversationFiler(
    HatchContext db, ChatConversationRouter router, ChatConversationStarter starter, ChatMentionFiler filer,
    IChatProvider provider, ChatLinks links, TimeProvider time, ILogger<ChatConversationFiler> logger) : IChatMessageHandler
{
    public async Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
    {
        var decision = await router.DecideAsync(workspaceId, message, ct);
        if (!decision.Takes || decision.Route == ChatConversationRoute.Handled) return;

        // A run is the run starter's: it needs no runner, and nothing here is said for it.
        if (decision.Route is ChatConversationRoute.Run or ChatConversationRoute.RunStop or ChatConversationRoute.RunReply
            or ChatConversationRoute.RunNext) return;
        if (await filer.OpenAsync(workspaceId, ct) is not var (_, token)) return;

        switch (decision.Route)
        {
            case ChatConversationRoute.Join:
                await JoinAsync(decision, message, token, ct);
                break;
            case ChatConversationRoute.WaitingOnAPress:
                await SayAsync(token, message, Words("Pick a runner on the buttons above, and I will start there."), ct);
                break;
            case ChatConversationRoute.NoneUsable:
                await NoneUsableAsync(workspaceId, decision, message, token, ct);
                break;
            case ChatConversationRoute.Start or ChatConversationRoute.Ask:
                await StartAsync(workspaceId, decision, message, token, ct);
                break;
        }
    }

    private async Task JoinAsync(
        ChatConversationDecision decision, ChatMessagePosted message, string token, CancellationToken ct)
    {
        var row = decision.Row!;
        var conversation = await db.Conversations.FirstOrDefaultAsync(c => c.Id == row.ConversationId, ct);
        if (conversation is null) return;

        var sent = await starter.SendAsync(row, conversation, message.Text, message.MessageId, ct);
        if (sent.Outcome == ChatSentOutcome.Refused) await SayAsync(token, message, Words(Sentence(sent.Words)), ct);
    }

    /// <summary>
    /// Says the person has runners and none can answer. The thread's row is kept, with no conversation in it, so
    /// a message the service sent twice is said to once; the next message in the thread, a moment on, is taken as new.
    /// </summary>
    private async Task NoneUsableAsync(
        int workspaceId, ChatConversationDecision decision, ChatMessagePosted message, string token, CancellationToken ct)
    {
        if (await ClaimAsync(workspaceId, decision, message, pending: false, ct) is null) return;

        await SayAsync(token, message, AssistantNoticeWords.NoneRunning(decision.Runners, time.GetUtcNow(), links.Runner), ct);
    }

    private async Task StartAsync(
        int workspaceId, ChatConversationDecision decision, ChatMessagePosted message, string token, CancellationToken ct)
    {
        var asking = decision.Route == ChatConversationRoute.Ask;
        if (asking && decision.Text.Length > EfHatchChatConversation.MaxPendingTextLength)
        {
            await SayAsync(token, message, Words(
                "That message is too long to keep while you pick a runner. Choose which runner answers in Settings, then send it again."), ct);
            return;
        }

        if (await ClaimAsync(workspaceId, decision, message, pending: asking, ct) is not { } row) return;

        var pool = decision.Candidates;
        string? refused = null;

        if (decision.Chosen is { } chosen)
        {
            var sent = await starter.StartAsync(row, decision.Person, chosen, decision.Text, message.MessageId, ct);
            if (sent.Outcome != ChatSentOutcome.Refused) return;

            // A chosen runner that cannot answer is passed over; the others are offered, and the person told only where there are none.
            refused = sent.Words;
            pool = [.. pool.Where(r => r.KeyId != chosen.KeyId)];
        }

        if (pool.Count == 1 && !asking)
        {
            var sent = await starter.StartAsync(row, decision.Person, pool[0], decision.Text, message.MessageId, ct);
            if (sent.Outcome != ChatSentOutcome.Refused) return;

            refused = sent.Words;
            pool = [];
        }

        if (pool.Count == 0)
        {
            await ReleaseAsync(row, ct);
            await SayAsync(token, message, Words(Sentence(refused)), ct);
            return;
        }

        // More than one can answer: what was said waits for a press.
        if (!asking)
        {
            if (decision.Text.Length > EfHatchChatConversation.MaxPendingTextLength)
            {
                await ReleaseAsync(row, ct);
                await SayAsync(token, message, Words(
                    "That message is too long to keep while you pick a runner. Choose which runner answers in Settings, then send it again."), ct);
                return;
            }

            row.PendingText = decision.Text;
            row.PendingSince = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        var posted = await SayAsync(token, message, Buttons(row, pool), ct);
        if (!posted) await ReleaseAsync(row, ct);
    }

    /// <summary>
    /// Takes the thread: a row for it with no conversation yet, made first so the unique index refuses a
    /// message the service sent twice. A row of this thread that ran out is deleted first. Null where the
    /// thread is already taken.
    /// </summary>
    private async Task<EfHatchChatConversation?> ClaimAsync(
        int workspaceId, ChatConversationDecision decision, ChatMessagePosted message, bool pending, CancellationToken ct)
    {
        if (decision.StaleRowId > 0)
            await db.ChatConversations.Where(r => r.Id == decision.StaleRowId && r.ConversationId == null).ExecuteDeleteAsync(ct);

        var now = time.GetUtcNow();
        var row = new EfHatchChatConversation
        {
            WorkspaceId = workspaceId, ChannelId = message.ChannelId, ThreadId = message.ThreadId, MemberId = message.MemberId,
            CreatedAt = now,
            PendingText = pending ? decision.Text : null,
            PendingSince = pending ? now : null,
        };
        db.ChatConversations.Add(row);

        try
        {
            await db.SaveChangesAsync(ct);
            return row;
        }
        catch (DbUpdateException)
        {
            db.Entry(row).State = EntityState.Detached;
            return null;
        }
    }

    private async Task ReleaseAsync(EfHatchChatConversation row, CancellationToken ct)
    {
        await db.ChatConversations.Where(r => r.Id == row.Id && r.ConversationId == null).ExecuteDeleteAsync(ct);
        db.Entry(row).State = EntityState.Detached;
    }

    private ChatMessageContent Buttons(EfHatchChatConversation row, IReadOnlyList<ConversationRunnerView> runners)
    {
        IReadOnlyList<ChatSpan> settings =
        [
            new ChatSpan("Choose which runner answers in "),
            new ChatSpan("Settings", Url: links.Settings()),
            new ChatSpan(" and send your message again."),
        ];

        return new ChatMessageContent(
            "Which runner should answer?", "I will send your message there. The buttons work for a day.", [], [],
            Actions: [.. runners.Select(r => new ChatAction(ChatRunnerAction.Write(row.Id, r.KeyId), r.Name))],
            InPlaceOfActions: [settings]);
    }

    private static ChatMessageContent Words(string words) => new("", words, [], []);

    private static string Sentence(string? words)
    {
        var said = string.IsNullOrWhiteSpace(words) ? "That could not be sent" : words.Trim();
        said = char.ToUpperInvariant(said[0]) + said[1..];
        return said.EndsWith('.') ? said : said + ".";
    }

    /// <summary>Posts in the message's thread. False where it was not posted; never throws.</summary>
    private async Task<bool> SayAsync(string token, ChatMessagePosted message, ChatMessageContent content, CancellationToken ct)
    {
        try
        {
            var result = await provider.PostInThreadAsync(token, message.ChannelId, message.ThreadId, content, ct);
            if (result.Outcome == ChatSendOutcome.Sent) return true;

            logger.LogWarning("A reply in a direct message thread was not posted: {Sentence}", result.Sentence);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry an address.
            logger.LogWarning("A reply in a direct message thread failed: {Kind}", ex.GetType().Name);
            return false;
        }
    }
}
