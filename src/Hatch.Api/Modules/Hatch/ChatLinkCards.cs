using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Draws a card under each link to a ticket that somebody pastes into a message, so everyone in the
/// channel sees its title, type and column, whether or not they use Hatch. The card is the ticket as it
/// was when the link was pasted: nothing is stored and nothing updates it afterwards.
/// </summary>
/// <remarks>
/// Only a ticket of a project bound to the workspace, of a type the board shows, gets a card. A link to
/// anything else - a ticket that does not exist, a hidden one, another page - gets none, and says
/// nothing. At most <see cref="MaxCards"/> are drawn for one message. Neither an address nor a title is
/// logged.
/// </remarks>
public sealed class ChatLinkCards(
    HatchContext db, ChatMentionFiler filer, IChatProvider provider, ChatLinks links, ILogger<ChatLinkCards> logger)
    : IChatLinkHandler
{
    /// <summary>The most cards drawn for one message; the links after them are left as they are.</summary>
    public const int MaxCards = 20;

    public async Task HandleAsync(int workspaceId, ChatLinkShared linked, CancellationToken ct)
    {
        // Each distinct address once, with the key it names.
        var wanted = new List<(string Url, string ProjectKey, int Number)>();
        foreach (var url in linked.Urls.Distinct(StringComparer.Ordinal))
        {
            if (links.KeyOf(url) is { } key && IssueKey.TryParse(key, out var projectKey, out var number))
                wanted.Add((url, projectKey, number));
            if (wanted.Count == MaxCards) break;
        }

        if (wanted.Count == 0) return;

        if (await filer.OpenAsync(workspaceId, ct) is not var (workspace, token)) return;

        var bound = db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == workspaceId).Select(p => p.ProjectId);
        var projectKeys = wanted.Select(w => w.ProjectKey).Distinct().ToList();
        var numbers = wanted.Select(w => w.Number).Distinct().ToList();

        var rows = await db.Issues.AsNoTracking()
            .Where(i => EfHatchIssue.BoardTypes.Contains(i.Type) && bound.Contains(i.ProjectId) &&
                        projectKeys.Contains(i.Project!.Key) && numbers.Contains(i.Number))
            .Select(i => new { Key = i.Project!.Key, i.Number, i.Title, i.Type, Column = i.Status!.Name })
            .ToListAsync(ct);

        // The query matched keys and numbers apart; only a pair that is a ticket is kept.
        var cards = new Dictionary<string, ChatMessageContent>();
        foreach (var (url, projectKey, number) in wanted)
        {
            var row = rows.FirstOrDefault(r => r.Key == projectKey && r.Number == number);
            if (row is null) continue;

            cards[url] = ChatIssueCard.Build(links, workspace.TypeEmoji, IssueKey.Format(row.Key, row.Number), row.Title, row.Type, row.Column);
        }

        if (cards.Count == 0) return;

        try
        {
            await provider.UnfurlAsync(token, linked.ChannelId, linked.MessageId, cards, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry an address.
            logger.LogWarning("Cards for links in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
        }
    }
}
