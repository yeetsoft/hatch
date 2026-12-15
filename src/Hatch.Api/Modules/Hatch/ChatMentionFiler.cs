using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a ticket from a message that mentions the app in a room, in the room's project, then
/// answers in the message's thread - "created 🔧 task HA-12 Title" - and puts
/// <see cref="FiledReaction"/> on the message, so it is plain the ticket exists. Anybody in the
/// channel may file. The ticket is filed in the name of the person the member is linked to, else in
/// the member's own name, and lands where a program's ticket does: the column marked for filing,
/// else the leftmost.
/// </summary>
/// <remarks>
/// Like <see cref="ReflectionCadenceJob"/>, never <see cref="IssuesController.CreateIssueAsync"/>:
/// there is no request here to name the actor. The listener resolves this in a fresh scope with no
/// HTTP context, so the query filters hide nothing. The message's text is somebody's words: it is
/// never logged, and neither is a token.
/// </remarks>
public sealed class ChatMentionFiler(
    HatchContext db, IChatProvider provider, SecretProtector protector, ChatLinkRoster roster, ChatLinks links,
    RankService ranks, TimeProvider time, ILogger<ChatMentionFiler> logger) : IChatMentionHandler
{
    /// <summary>The reaction put on a message a ticket was filed from.</summary>
    public const string FiledReaction = "white_check_mark";

    /// <summary>What the reply says before the type, the key and the title.</summary>
    public const string FiledPrefix = "created";

    /// <summary>Who a ticket is filed by when the member can be named no other way.</summary>
    public const string Somebody = "somebody in chat";

    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    public async Task HandleAsync(int workspaceId, ChatMention mention, CancellationToken ct)
    {
        var workspace = await db.ChatWorkspaces.AsNoTracking().FirstOrDefaultAsync(w => w.Id == workspaceId, ct);
        if (workspace is null) return;

        var token = protector.Unprotect(workspace.Token, SecretStores.ChatWorkspace(workspace.Provider, workspace.ExternalId));
        if (token is null)
        {
            logger.LogWarning("Chat workspace {WorkspaceId} was mentioned, but its stored token cannot be opened.", workspaceId);
            return;
        }

        var secret = token.Reveal();
        var room = await db.ChatRooms.AsNoTracking()
            .FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.ExternalId == mention.ChannelId, ct);
        if (room is null)
        {
            await ReplyAsync(secret, mention, Said(
                "This channel is not one of Hatch's rooms.",
                "An admin can add it on Manage → Chat, with the projects its tickets go to."), ct);
            return;
        }

        var projects = await RoomProjectsAsync(room, ct);
        if (projects.Count == 0)
        {
            await ReplyAsync(secret, mention, Said(
                "This room carries no project, so there is nowhere to file a ticket.",
                "An admin can choose its projects on Manage → Chat."), ct);
            return;
        }

        var text = await NamedAsync(secret, mention, ct);
        var filing = ChatFilingText.Read(text, projects.Select(p => p.Key).ToList(), workspace.TypeEmoji);

        if (filing.ProjectKey is null)
        {
            var keys = string.Join(" or ", projects.Select(p => p.Key));
            await ReplyAsync(secret, mention, Said(
                "Which project is it for?",
                $"This room carries {keys}. Start with one, like: {projects[0].Key} bug The page will not load"), ct);
            return;
        }

        if (filing.Title.Length == 0)
        {
            await ReplyAsync(secret, mention, Said(
                "What should the ticket say?",
                "Mention me with a title, and the type first if it is not a task, like: bug The page will not load"), ct);
            return;
        }

        var project = projects.First(p => p.Key == filing.ProjectKey);
        var actor = await ActorAsync(workspaceId, secret, mention.MemberId, ct);

        var key = await FileAsync(project.Id, filing, actor, ct);
        if (key is null)
        {
            await ReplyAsync(secret, mention, Said("The ticket could not be filed.", "Try again in a moment."), ct);
            return;
        }

        logger.LogInformation("Filed {Key} from a mention in chat workspace {WorkspaceId}.", key, workspaceId);

        var reply = ChatTypeEmoji.Apply(
            new ChatMessageContent($"{key} {filing.Title}", null, [], [],
                TitleLink: new ChatLink(key, links.Issue(key)), TitlePrefix: FiledPrefix, TitleType: filing.Type),
            workspace.TypeEmoji);

        await ReplyAsync(secret, mention, reply, ct);
        await provider.ReactAsync(secret, mention.ChannelId, mention.MessageId, FiledReaction, ct);
    }

    /// <summary>The room's projects, by key: those it chose, or every project bound to the workspace.</summary>
    private async Task<List<(int Id, string Key)>> RoomProjectsAsync(EfHatchChatRoom room, CancellationToken ct)
    {
        var ids = room.AllProjects
            ? db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == room.WorkspaceId).Select(p => p.ProjectId)
            : db.ChatRoomProjects.Where(p => p.RoomId == room.Id).Select(p => p.ProjectId);

        var rows = await db.Projects.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key })
            .ToListAsync(ct);

        return rows.Select(r => (r.Id, r.Key)).ToList();
    }

    /// <summary>The mention's text, with each member it mentions named where the service can name them.</summary>
    private async Task<string> NamedAsync(string token, ChatMention mention, CancellationToken ct)
    {
        var text = mention.Text;
        foreach (var id in mention.Members)
        {
            var found = await provider.FindMemberAsync(token, id, ct);
            if (found.Member is { } member) text = text.Replace("@" + id, "@" + (member.DisplayName ?? member.Name), StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>The linked person's name, else the member's name in the service, else <see cref="Somebody"/>.</summary>
    private async Task<string> ActorAsync(int workspaceId, string token, string memberId, CancellationToken ct)
    {
        var personId = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == memberId)
            .OrderBy(l => l.Id)
            .Select(l => (Guid?)l.PersonId)
            .FirstOrDefaultAsync(ct);

        if (personId is { } id && (await roster.NamesAsync([id], ct)).TryGetValue(id, out var name)) return name;

        var found = await provider.FindMemberAsync(token, memberId, ct);
        var memberName = found.Member is { } m ? (string.IsNullOrWhiteSpace(m.DisplayName) ? m.Name : m.DisplayName) : null;

        return string.IsNullOrWhiteSpace(memberName) ? Somebody : memberName.Trim();
    }

    /// <summary>Mints the ticket and its <c>created</c> event in one save. Its key, or null when no number could be had.</summary>
    private async Task<string?> FileAsync(int projectId, ChatFiling filing, string actor, CancellationToken ct)
    {
        // Where a program files: nothing here chose a column, so it is never gated by WIP.
        var status = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.AgentFiles && !s.IsDeferred && !s.IsTerminal, ct)
            ?? await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstOrDefaultAsync(ct);
        if (status is null) return null;

        var writer = new IssueTextWriters.Writer(actor, ActorKind.Person);
        var now = time.GetUtcNow();

        for (var attempt = 1; attempt <= MintAttempts; attempt++)
        {
            var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null) return null;

            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber,
                Type = filing.Type,
                Title = filing.Title,
                Description = filing.Description,
                StatusId = status.Id,
                Rank = await ranks.BottomAsync(status.Id, ct),
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            IssueTextWriters.SetDescription(issue, writer, issue.Description);
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.Created,
                Payload = JsonSerializer.Serialize(new { type = issue.Type, title = issue.Title }),
                At = now,
            });

            project.NextIssueNumber++;
            db.Issues.Add(issue);

            try
            {
                await db.SaveChangesAsync(ct);
                return IssueKey.Format(project.Key, issue.Number);
            }
            catch (DbUpdateException)
            {
                // Somebody took the number: drop what this attempt staged and read the project again.
                db.ChangeTracker.Clear();
            }
        }

        logger.LogWarning("A ticket from a chat mention could not be given a number after {Attempts} attempts.", MintAttempts);
        return null;
    }

    private static ChatMessageContent Said(string title, string body) => new(title, body, [], []);

    /// <summary>A reply in the mention's thread. One that cannot be sent is logged and dropped.</summary>
    private async Task ReplyAsync(string token, ChatMention mention, ChatMessageContent content, CancellationToken ct)
    {
        var result = await provider.PostInThreadAsync(token, mention.ChannelId, mention.ThreadId, content, ct);
        if (result.Outcome != ChatSendOutcome.Sent)
            logger.LogWarning("A reply to a mention in channel {ChannelId} was not sent: {Sentence}", mention.ChannelId, result.Sentence);
    }
}
