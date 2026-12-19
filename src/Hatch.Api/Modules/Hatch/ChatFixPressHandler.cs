using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Corrects a ticket from a press on a button under the reply that filed it
/// (<see cref="ChatFilingFixes"/>), then tells the presser why when it changed nothing: one reply,
/// seen by them alone. A press of another kind, a <c>hatch.answer:</c> button included, is left to
/// its own handler, as this one is left alone by theirs.
/// </summary>
/// <remarks>
/// A reply that cannot be sent is logged and dropped: no queue, no retry. Nothing here logs the
/// press's reply address or the reply's words, and nothing leaves this method holding an exception that
/// might carry the address.
/// </remarks>
public sealed class ChatFixPressHandler(
    ChatFilingFixes fixes, IChatProvider provider, ChatLinks links, ILogger<ChatFixPressHandler> logger) : IChatPressHandler
{
    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        var outcome = await fixes.ApplyAsync(workspaceId, press, ct);

        var reply = Reply(outcome);
        if (reply is null) return;

        try
        {
            var result = await provider.ReplyAsync(press.ReplyUrl, reply, ct);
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

    /// <summary>What the presser is told, or null where the press needs no words.</summary>
    private ChatMessageContent? Reply(FixOutcome outcome) => outcome.Case switch
    {
        FixCase.Left => new ChatMessageContent(
            "This ticket can only be changed in Hatch now",
            "It has moved on from where it was filed, or has been broken down, so a button here no longer changes it. Use Hatch.",
            [],
            outcome.IssueKey is { } key ? [new ChatLink(key, links.Issue(key))] : []),

        FixCase.CannotSee => new ChatMessageContent(
            "Your Hatch account cannot see this project",
            "Ask an admin to add you to it, then press the button again.",
            [],
            []),

        FixCase.NoSuchReply => new ChatMessageContent(
            "I cannot change this ticket from here",
            "I do not have this message as one I can correct. Use Hatch.",
            [],
            []),

        FixCase.NotBound => new ChatMessageContent(
            "That project is not bound to this workspace",
            "Use Hatch to move the ticket there.",
            [],
            outcome.IssueKey is { } bound ? [new ChatLink(bound, links.Issue(bound))] : []),

        FixCase.AskClosed => new ChatMessageContent(
            "This question is no longer open",
            "Mention me again with the project named, like: bug The page will not load",
            [],
            []),

        FixCase.NotDone => new ChatMessageContent(
            "That could not be changed",
            "Try again in a moment.",
            [],
            []),

        FixCase.Expired => new ChatMessageContent(
            "These buttons have expired",
            "Buttons on a private answer work for 24 hours. Use Hatch to change the ticket.",
            [],
            outcome.IssueKey is { } expired ? [new ChatLink(expired, links.Issue(expired))] : []),

        FixCase.NotYours => new ChatMessageContent(
            "This answer is not yours to change",
            "Only the person who ran the command can use these buttons.",
            [],
            []),

        _ => null,
    };
}
