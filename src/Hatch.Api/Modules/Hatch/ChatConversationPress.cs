using Hatch.Api.Ef;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers a press on a runner's button under the question <see cref="ChatConversationFiler"/> asks
/// where more than one runner can answer: starts the conversation on that runner, sends what the person
/// said, and shows which runner was used in place of the buttons. A press of another kind is left to its
/// own handler, as this one is left alone by theirs.
/// </summary>
/// <remarks>
/// <para>Only the member who sent the message may press, and only within
/// <see cref="ChatMentionFiler.AskLifetime"/> of the question. The first press takes the row by clearing its
/// <c>PendingSince</c> in one statement, so two presses start one conversation. A press that cannot start
/// puts the row back, so another runner may still be pressed.</para>
///
/// <para>A reply that cannot be sent is logged and dropped. Nothing here logs the press's reply address or
/// the reply's words.</para>
/// </remarks>
public sealed class ChatConversationPress(
    HatchContext db, AppDbContext appDb, ConversationService conversations, ChatConversationStarter starter,
    IChatProvider provider, TimeProvider time, ILogger<ChatConversationPress> logger) : IChatPressHandler
{
    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        if (ChatRunnerAction.Read(press.ActionId) is not { } target) return;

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
        int workspaceId, ChatPress press, ChatRunnerTarget target, CancellationToken ct)
    {
        var row = await db.ChatConversations.FirstOrDefaultAsync(
            r => r.Id == target.RowId && r.WorkspaceId == workspaceId && r.ChannelId == press.ChannelId, ct);

        if (row is null || row.ConversationId is not null || row.PendingText is null || row.PendingSince is not { } asked)
            return (Say("This question is no longer open", "Send your message again."), false);

        if (row.MemberId != press.MemberId)
            return (Say("This question is not yours to answer", "Only the person who sent the message can pick its runner."), false);

        if (time.GetUtcNow() - asked >= ChatMentionFiler.AskLifetime)
            return (Say("These buttons have expired", "Buttons work for 24 hours. Send your message again."), false);

        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (link is null) return (Say("Your Hatch account is not linked", "Link it in Settings, then send your message again."), false);

        var person = await appDb.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == link.PersonId, ct);
        var runner = (await conversations.RunnersOfAsync(person, ct)).FirstOrDefault(r => r.KeyId == target.KeyId && r.Live && r.State != "off");
        if (runner is null) return (Say("That runner cannot answer now", "Pick another, or start it and send your message again."), false);

        // The first press takes the row; a second finds nothing to take.
        var taken = await db.ChatConversations
            .Where(r => r.Id == row.Id && r.ConversationId == null && r.PendingSince != null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.PendingSince, (DateTimeOffset?)null), ct);
        if (taken == 0) return (Say("A runner is already being chosen", "Give it a moment."), false);

        await db.Entry(row).ReloadAsync(ct);
        var sent = await starter.StartAsync(row, person, runner, row.PendingText!, row.ThreadId, ct);

        switch (sent.Outcome)
        {
            case ChatSentOutcome.Sent:
                row.PendingText = null;
                await db.SaveChangesAsync(ct);
                return (Say($"Using {runner.Name}", null), true);

            case ChatSentOutcome.Refused:
                // Put back, so another runner can still be pressed.
                row.PendingSince = asked;
                await db.SaveChangesAsync(ct);
                return (Say("That could not be sent", sent.Words), false);

            default:
                return (Say("Already started", null), false);
        }
    }

    private static ChatMessageContent Say(string title, string? body) => new(title, body, [], []);
}
