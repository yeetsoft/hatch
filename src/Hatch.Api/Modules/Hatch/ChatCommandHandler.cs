using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers the <c>/hatch</c> command, to the person who typed it alone: nothing is said in the channel,
/// so it works in a channel the app is not in. A key on its own, <c>DEMO-12</c>, shows that ticket and
/// files nothing; empty text and <c>help</c> say how to use the command; anything else files a ticket
/// as a mention would (<see cref="ChatMentionFiler"/>), with the answer private.
/// </summary>
/// <remarks>
/// Only a ticket of a project bound to the workspace, of a type the board shows, can be shown. One that
/// is not, and one that does not exist, are answered in the same words, so the answer never says which.
/// The command's words and reply address are never logged, and nothing here holds an exception that
/// might carry the address.
/// </remarks>
public sealed class ChatCommandHandler(
    HatchContext db, ChatMentionFiler filer, IChatProvider provider, ChatLinks links, ILogger<ChatCommandHandler> logger)
    : IChatCommandHandler
{
    /// <summary>The word that asks how to use the command, in any case.</summary>
    public const string Help = "help";

    /// <summary>The title of the answer that says how to use the command.</summary>
    public const string HelpTitle = "How to use /hatch";

    public async Task HandleAsync(int workspaceId, ChatCommand command, CancellationToken ct)
    {
        var text = command.Text.Trim();

        if (text.Length == 0 || text.Equals(Help, StringComparison.OrdinalIgnoreCase))
        {
            await SayAsync(workspaceId, command, HelpCard(), ct);
            return;
        }

        // Only a key on its own is a lookup: with any more said, it is the start of a ticket's title.
        if (!text.Any(char.IsWhiteSpace) && IssueKey.TryParse(text, out var projectKey, out var number))
        {
            await LookUpAsync(workspaceId, command, projectKey, number, ct);
            return;
        }

        await filer.HandleAsync(workspaceId, command with { Text = text }, ct);
    }

    /// <summary>The ticket, or the sentence that there is none. Files nothing.</summary>
    private async Task LookUpAsync(int workspaceId, ChatCommand command, string projectKey, int number, CancellationToken ct)
    {
        var bound = db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == workspaceId).Select(p => p.ProjectId);
        var issue = await db.Issues.AsNoTracking()
            .WithKey(projectKey, number)
            .Where(i => EfHatchIssue.BoardTypes.Contains(i.Type) && bound.Contains(i.ProjectId))
            .Select(i => new { i.Id, i.Title, i.Type, Column = i.Status!.Name })
            .FirstOrDefaultAsync(ct);

        var key = IssueKey.Format(projectKey, number);
        if (issue is null)
        {
            await SayAsync(workspaceId, command, new ChatMessageContent($"There is no ticket {key} here.", null, [], []), ct);
            return;
        }

        var typeEmoji = await db.ChatWorkspaces.AsNoTracking()
            .Where(w => w.Id == workspaceId)
            .Select(w => w.TypeEmoji)
            .FirstOrDefaultAsync(ct);

        var card = ChatIssueCard.Build(links, typeEmoji, key, issue.Title, issue.Type, issue.Column);
        await SayAsync(
            workspaceId, command,
            card with { Actions = [new ChatAction(ChatShareAction.Write(issue.Id), "Post in channel")] }, ct);
    }

    private static ChatMessageContent HelpCard() => new(
        HelpTitle,
        "Only you see the answer.",
        [
            "File a ticket: /hatch bug The export page will not load",
            "Name a project first where there are several: /hatch DEMO bug The export page will not load",
            "Show a ticket: /hatch DEMO-12",
        ],
        []);

    /// <summary>A reply for the typist alone. One that cannot be sent is logged and dropped.</summary>
    private async Task SayAsync(int workspaceId, ChatCommand command, ChatMessageContent content, CancellationToken ct)
    {
        try
        {
            var result = await provider.ReplyAsync(command.ReplyUrl, content, ct);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning(
                    "A reply to a command in chat workspace {WorkspaceId} was not sent: {Sentence}", workspaceId, result.Sentence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry the address.
            logger.LogWarning(
                "A reply to a command in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
        }
    }
}
