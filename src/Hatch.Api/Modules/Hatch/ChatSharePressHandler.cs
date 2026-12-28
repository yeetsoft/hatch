using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Posts a filed or looked-up ticket's card in the channel a "Post in channel" button was pressed in,
/// as a snapshot of its title, type and column, with who shared it - then takes every button off the
/// private answer the button was on. A press of another kind, a <c>hatch.fix:</c> or
/// <c>hatch.answer:</c> button included, is left to its own handler, as this one is left alone by theirs.
/// </summary>
/// <remarks>
/// Pressed twice quickly, only the first posts: <see cref="ChatLinkCardsReplied"/> remembers the
/// private answer's own message id, which every press on it carries the same way. A ticket that has
/// since moved to an unbound project, or to a type the board does not show, is told so privately, and
/// nothing is posted. Nothing here logs the press's reply address or the ticket's words, and nothing
/// leaves this method holding an exception that might carry the address.
/// </remarks>
public sealed class ChatSharePressHandler(
    HatchContext db, ChatMentionFiler filer, IChatProvider provider, ChatLinks links, ChatLinkCardsReplied cardsReplied,
    ILogger<ChatSharePressHandler> logger) : IChatPressHandler
{
    private static readonly ChatMessageContent TryAgain = new("That could not be posted", "Try again in a moment.", [], []);

    private static readonly ChatMessageContent Posted = new("Posted in the channel", null, [], []);

    private static readonly ChatMessageContent CannotShow = new(
        "This ticket can no longer be shared", "It has moved to a project, or a type, this cannot show. Use Hatch.", [], []);

    private static readonly ChatMessageContent CannotPostHere = new(
        "I cannot post there",
        "Add me to the channel and press the button again. I cannot post in a direct message between two people.",
        [], []);

    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        if (ChatShareAction.Read(press.ActionId) is not { } issueId) return;

        if (await filer.OpenAsync(workspaceId, ct) is not var (workspace, token))
        {
            await ReplyAsync(workspaceId, press, TryAgain, ct);
            return;
        }

        if (cardsReplied.Contains(workspaceId, press.ChannelId, press.MessageId))
        {
            await ReplyAsync(workspaceId, press, Posted, ct, replaceOriginal: true);
            return;
        }

        var bound = db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == workspaceId).Select(p => p.ProjectId);
        var issue = await db.Issues.AsNoTracking()
            .Where(i => i.Id == issueId && EfHatchIssue.BoardTypes.Contains(i.Type) && bound.Contains(i.ProjectId))
            .Select(i => new { Key = i.Project!.Key, i.Number, i.Title, i.Type, Column = i.Status!.Name })
            .FirstOrDefaultAsync(ct);
        if (issue is null)
        {
            await ReplyAsync(workspaceId, press, CannotShow, ct);
            return;
        }

        var key = IssueKey.Format(issue.Key, issue.Number);
        var actor = await filer.ActorAsync(workspaceId, token, press.MemberId, ct, ct);
        var built = ChatIssueCard.Build(links, workspace.TypeEmoji, key, issue.Title, issue.Type, issue.Column);
        var card = built with { Lines = [.. built.Lines, $"Shared by {actor}"] };

        ChatSendResult sent;
        try
        {
            sent = await provider.PostAsync(token, press.ChannelId, card, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry the address.
            logger.LogWarning("A shared card in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
            await ReplyAsync(workspaceId, press, TryAgain, ct);
            return;
        }

        switch (sent.Outcome)
        {
            case ChatSendOutcome.Sent:
                cardsReplied.TryAdd(workspaceId, press.ChannelId, press.MessageId);
                await ReplyAsync(workspaceId, press, Posted, ct, replaceOriginal: true);
                return;
            case ChatSendOutcome.RoomRefused:
                await ReplyAsync(workspaceId, press, CannotPostHere, ct);
                return;
            default:
                logger.LogWarning("A shared card in chat workspace {WorkspaceId} was not posted: {Sentence}", workspaceId, sent.Sentence);
                await ReplyAsync(workspaceId, press, TryAgain, ct);
                return;
        }
    }

    private async Task ReplyAsync(
        int workspaceId, ChatPress press, ChatMessageContent content, CancellationToken ct, bool replaceOriginal = false)
    {
        try
        {
            var result = await provider.ReplyAsync(press.ReplyUrl, content, ct, replaceOriginal);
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
}
