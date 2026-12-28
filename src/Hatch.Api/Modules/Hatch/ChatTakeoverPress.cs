using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers a press on a takeover message's button (HA-3608): takes the runner over, hurries or cancels
/// that, or gives it back, and replaces the message with what it now says. A press of another kind is
/// left to its own handler, as this one is left alone by theirs.
/// </summary>
/// <remarks>
/// <para>Only the runner's owner may press, through a confirmed link, give back included: the same
/// person the page's buttons serve (<see cref="RunnersController.Yours"/>). Anybody else is told why, in
/// a message only they see, and nothing changes. Taking over is <see cref="TakeoverAsks"/>' and
/// giving back is <see cref="RunnerTakeovers"/>', so the board says the same thing here as on the page.</para>
///
/// <para>Nothing the press carries is trusted but the row's id and a verb: the conversation, runner and
/// owner are read afresh. A reply that cannot be sent is logged and dropped; nothing here logs the press's
/// reply address or the words of a refusal.</para>
/// </remarks>
public sealed class ChatTakeoverPress(
    HatchContext db, AppDbContext appDb, ConversationService conversations, TakeoverAsks asks, RunnerTakeovers takeovers,
    ChatTakeoverRelay relay, IOptions<AuthOptions> auth, IChatProvider provider, TimeProvider time,
    ILogger<ChatTakeoverPress> logger) : IChatPressHandler
{
    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        if (ChatTakeoverAction.Read(press.ActionId) is not { } target) return;

        var (reply, replace) = await AnswerAsync(workspaceId, press, target, ct);

        try
        {
            var result = await provider.ReplyAsync(press.ReplyUrl, reply, ct, replace);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning(
                    "A reply to a button press in chat workspace {WorkspaceId} was not sent: {Sentence}", workspaceId, result.Sentence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry the address.
            logger.LogWarning(
                "A reply to a button press in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
        }
    }

    private async Task<(ChatMessageContent Reply, bool Replace)> AnswerAsync(
        int workspaceId, ChatPress press, ChatTakeoverTarget target, CancellationToken ct)
    {
        var row = await db.ChatTakeoverMessages.AsNoTracking()
            .Include(m => m.ChatConversation!).ThenInclude(c => c.Conversation)
            .FirstOrDefaultAsync(m => m.Id == target.RowId && m.ChatConversation!.WorkspaceId == workspaceId
                && m.ChatConversation.ChannelId == press.ChannelId && m.MessageId == press.MessageId, ct);

        if (row?.ChatConversation?.Conversation is not { } conversation)
            return (Say("This message is no longer current", "Ask the assistant again."), false);

        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (link is null) return (Say("Your Hatch account is not linked", "Link it in Settings, then press the button again."), false);

        var person = await appDb.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == link.PersonId, ct);
        var key = await conversations.KeyOfAsync(conversation, ct);
        if (!RunnersController.Yours(key?.OwnerPersonId, auth.Value.Enabled, person))
            return (Say("This runner is not yours", "Only the runner's owner can take it over or give it back."), false);

        var open = await takeovers.SettleAsync(conversation.ApiKeyId, ct);
        var ours = row.TakeoverId is { } id && open?.Id == id ? open : null;

        switch (target.Verb)
        {
            case ChatTakeoverAction.After or ChatTakeoverAction.Now:
            {
                if (row.Dismissed) return (Say("You said not now", "Ask the assistant again to take it over."), false);
                if (row.TakeoverId is not null && ours is null) return (Moved(), false);

                var offerStands = row.TakeoverId is not null || !(await relay.DrawAsync(row, conversation, ct)).Stale;
                if (!offerStands) return (Moved(), false);

                var asked = await asks.AskAsync(conversation, key, target.Verb, ct);
                if (asked.Result == TakeoverAsked.Refused) return (Say("That could not be taken over", Sentence(asked.Words)), false);
                break;
            }

            case ChatTakeoverAction.Dismiss:
                if (row.TakeoverId is not null || open?.ConversationId == conversation.Id || row.Dismissed) return (Moved(), false);
                break;

            case ChatTakeoverAction.Cancel:
                if (ours is null) return (Moved(), false);
                if (ours.HeldAt is not null) return (Say("It is already held", "Use Give back."), false);
                await takeovers.GiveBackAsync(conversation.ApiKeyId, conversation.Id, true, ct);
                break;

            default:
                if (ours is null) return (Moved(), false);
                await takeovers.GiveBackAsync(conversation.ApiKeyId, conversation.Id, true, ct);
                break;
        }

        return (await ReplaceAsync(row, conversation, target, press.MemberId, ct), true);
    }

    /// <summary>Records the press, then draws the message afresh, as the relay will.</summary>
    private async Task<ChatMessageContent> ReplaceAsync(
        EfHatchChatTakeoverMessage row, EfHatchConversation conversation, ChatTakeoverTarget target, string member, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var dismissed = target.Verb == ChatTakeoverAction.Dismiss;

        if (dismissed)
        {
            await db.ChatTakeoverMessages.Where(m => m.Id == row.Id && m.TakeoverId == null && !m.Dismissed)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Dismissed, true).SetProperty(m => m.Closed, true), ct);
            row.Dismissed = true;
        }
        else if (row.TakeoverId is null && await takeovers.OpenAsync(conversation.ApiKeyId, ct) is { } started
            && started.ConversationId == conversation.Id)
        {
            try
            {
                // The relay may have bound it to a message of its own first: then that one tells it.
                var bound = await db.ChatTakeoverMessages.Where(m => m.Id == row.Id && m.TakeoverId == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.TakeoverId, (Guid?)started.Id), ct);
                if (bound == 1) row.TakeoverId = started.Id;
            }
            catch (DbUpdateException)
            {
            }
        }

        var drawn = await relay.DrawAsync(row, conversation, ct);
        await db.ChatTakeoverMessages.Where(m => m.Id == row.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.PressedBy, member)
                .SetProperty(m => m.Shown, drawn.Hash)
                .SetProperty(m => m.EditedAt, (DateTimeOffset?)now), ct);

        return drawn.Content;
    }

    private static ChatMessageContent Moved() => Say("This has moved on", "The message above says where the takeover stands.");

    private static string Sentence(string? words) =>
        string.IsNullOrEmpty(words) ? "The board would not." : char.ToUpperInvariant(words[0]) + words[1..] + (words.EndsWith('.') ? "" : ".");

    private static ChatMessageContent Say(string title, string? body) => new(title, body, [], []);
}
