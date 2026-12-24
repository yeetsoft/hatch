using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers the <c>/hatch</c> command, to the person who typed it alone: nothing is said in the channel,
/// so it works in a channel the app is not in. A key on its own, <c>DEMO-12</c>, shows that ticket and
/// files nothing; empty text and <c>help</c> say how to use the command; anything else files a ticket
/// as a mention would (<see cref="ChatMentionFiler"/>), with the answer private. <c>mine</c> on its own lists
/// the typist's open tickets; <c>search</c> and some words lists the tickets whose titles hold them.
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

    /// <summary>The word that asks for the typist's own open tickets, in any case.</summary>
    public const string Mine = "mine";

    /// <summary>The title of the list of the typist's open tickets.</summary>
    public const string MineTitle = "Your open tickets";

    /// <summary>The most tickets <c>mine</c> lists; the rest are counted and linked.</summary>
    public const int MineLimit = 20;

    /// <summary>The first word that asks for tickets by their title, in any case.</summary>
    public const string Search = "search";

    /// <summary>The title of the list of tickets a search found.</summary>
    public const string SearchTitle = "Matching tickets";

    /// <summary>The most tickets <c>search</c> lists; the rest are counted and linked.</summary>
    public const int SearchLimit = 20;

    /// <summary>The most tickets <c>search</c> counts past its list: a count past this reads "more than".</summary>
    public const int SearchCountCap = 100;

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

        // Only the word on its own lists: with more said, it is the start of a ticket's title.
        if (text.Equals(Mine, StringComparison.OrdinalIgnoreCase))
        {
            await MineAsync(workspaceId, command, ct);
            return;
        }

        // The word first, with anything after it: to file a ticket whose title starts with it, put the type first.
        var split = text.IndexOfAny([' ', '\t', '\n', '\r']);
        var head = split < 0 ? text : text[..split];
        if (head.Equals(Search, StringComparison.OrdinalIgnoreCase))
        {
            await SearchAsync(workspaceId, command, split < 0 ? "" : text[split..], ct);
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

    /// <summary>The typist's open tickets, or the sentence that there are none or that they are not linked. Files nothing.</summary>
    private async Task MineAsync(int workspaceId, ChatCommand command, CancellationToken ct)
    {
        var personId = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == command.MemberId)
            .OrderBy(l => l.Id)
            .Select(l => (Guid?)l.PersonId)
            .FirstOrDefaultAsync(ct);

        if (personId is not { } person)
        {
            await SayAsync(
                workspaceId,
                command,
                new ChatMessageContent(
                    "Your Slack account is not linked to Hatch",
                    "Link it in Settings, then type /hatch mine again.",
                    [],
                    [new ChatLink("Settings", links.Settings())]),
                ct);
            return;
        }

        var bound = db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == workspaceId).Select(p => p.ProjectId);
        var open = db.Issues.AsNoTracking()
            .Where(i => i.AssigneePersonId == person && !i.Status!.IsTerminal && !i.Status!.IsDeferred &&
                        EfHatchIssue.BoardTypes.Contains(i.Type) && bound.Contains(i.ProjectId));

        var rows = await open
            .OrderByDescending(i => i.Id)
            .Take(MineLimit)
            .Select(i => new { Key = i.Project!.Key, i.Number, i.Title, i.Type, Column = i.Status!.Name })
            .ToListAsync(ct);

        if (rows.Count == 0)
        {
            await SayAsync(workspaceId, command, new ChatMessageContent("You have no open tickets here.", null, [], []), ct);
            return;
        }

        var more = rows.Count < MineLimit ? 0 : await open.CountAsync(ct) - MineLimit;
        IReadOnlyList<ChatSpan>? last = null;
        if (more > 0)
        {
            var query = await MineQueryAsync(workspaceId, ct);
            var count = $"{more} more";
            last = links.Search(query) is { } address
                ? [new ChatSpan(count + " - "), new ChatSpan("See them all in Hatch", Url: address)]
                : [new ChatSpan(count)];
        }

        var typeEmoji = await db.ChatWorkspaces.AsNoTracking()
            .Where(w => w.Id == workspaceId)
            .Select(w => w.TypeEmoji)
            .FirstOrDefaultAsync(ct);

        var tickets = rows
            .Select(r => (IssueKey.Format(r.Key, r.Number), r.Title, r.Type, r.Column))
            .ToList();

        await SayAsync(workspaceId, command, ChatIssueCard.List(links, typeEmoji, tickets, MineTitle, last), ct);
    }

    /// <summary>
    /// The tickets, open or closed, whose titles hold every word, newest first, or the sentence that there are none
    /// or how to use the command. Needs no linked account. Files nothing.
    /// </summary>
    private async Task SearchAsync(int workspaceId, ChatCommand command, string words, CancellationToken ct)
    {
        var tsquery = SearchQuery.ToTsQuery(words);
        if (tsquery is null)
        {
            await SayAsync(
                workspaceId,
                command,
                new ChatMessageContent("Type /hatch search and the words of a title, for example /hatch search export page.", null, [], []),
                ct);
            return;
        }

        // Only letters and digits, so the sentence below never echoes punctuation.
        var terms = tsquery.Split(" & ").Select(t => t.EndsWith(":*", StringComparison.Ordinal) ? t[..^2] : t).ToList();

        var bound = db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == workspaceId).Select(p => p.ProjectId);
        var matches = db.Issues.AsNoTracking()
            .Where(i => EfHatchIssue.BoardTypes.Contains(i.Type) && bound.Contains(i.ProjectId))
            .Where(i => i.Search!.TitleVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)));

        var rows = await matches
            .OrderByDescending(i => i.Id)
            .Take(SearchLimit)
            .Select(i => new { Key = i.Project!.Key, i.Number, i.Title, i.Type, Column = i.Status!.Name })
            .ToListAsync(ct);

        if (rows.Count == 0)
        {
            await SayAsync(
                workspaceId, command, new ChatMessageContent($"No ticket here has \"{string.Join(" ", terms)}\" in its title.", null, [], []), ct);
            return;
        }

        // Reads at most SearchCountCap + 1 rows past the page: a bare count of a common word's matches is slow.
        var more = rows.Count < SearchLimit
            ? 0
            : await matches.OrderByDescending(i => i.Id).Skip(SearchLimit).Take(SearchCountCap + 1).CountAsync(ct);
        IReadOnlyList<ChatSpan>? last = null;
        if (more > 0)
        {
            var query = await SearchQueryAsync(workspaceId, terms, ct);
            var count = more > SearchCountCap ? $"more than {SearchCountCap} more" : $"{more} more";
            last = links.Search(query) is { } address
                ? [new ChatSpan(count + " - "), new ChatSpan("See them all in Hatch", Url: address)]
                : [new ChatSpan(count)];
        }

        var typeEmoji = await db.ChatWorkspaces.AsNoTracking()
            .Where(w => w.Id == workspaceId)
            .Select(w => w.TypeEmoji)
            .FirstOrDefaultAsync(ct);

        var tickets = rows
            .Select(r => (IssueKey.Format(r.Key, r.Number), r.Title, r.Type, r.Column))
            .ToList();

        await SayAsync(workspaceId, command, ChatIssueCard.List(links, typeEmoji, tickets, SearchTitle, last), ct);
    }

    /// <summary>
    /// The Search query that shows what <see cref="SearchAsync"/> lists: the words in the title, of the board's
    /// types, in the bound projects, in any column.
    /// </summary>
    private async Task<string> SearchQueryAsync(int workspaceId, IReadOnlyList<string> terms, CancellationToken ct) =>
        await ScopedQueryAsync(workspaceId, [$"title ~ {Quote(string.Join(" ", terms))}"], ct);

    /// <summary>
    /// The Search query that shows what <see cref="MineAsync"/> lists: the person's tickets in the columns that
    /// are neither closed nor deferred, of the board's types, in the bound projects. It reads the columns, since
    /// the query's <c>closed</c> means no closing date and a deferred column never sets one.
    /// </summary>
    private async Task<string> MineQueryAsync(int workspaceId, CancellationToken ct)
    {
        var columns = await db.Statuses.AsNoTracking()
            .Where(s => !s.IsTerminal && !s.IsDeferred)
            .Select(s => s.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

        var first = new List<string> { "assignee = me" };
        if (columns.Count > 0) first.Add($"status in ({string.Join(", ", columns.Select(Quote))})");

        return await ScopedQueryAsync(workspaceId, first, ct);
    }

    /// <summary>
    /// <paramref name="first"/> clauses, then the board's types and the workspace's bound projects, newest first:
    /// what every list the command draws is limited to.
    /// </summary>
    private async Task<string> ScopedQueryAsync(int workspaceId, List<string> first, CancellationToken ct)
    {
        var projects = await db.ChatWorkspaceProjects.AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId)
            .Select(p => p.Project!.Key)
            .OrderBy(k => k)
            .ToListAsync(ct);

        var clauses = new List<string>(first)
        {
            $"type in ({string.Join(", ", EfHatchIssue.BoardTypes.Select(Quote))})",
        };
        if (projects.Count > 0) clauses.Add($"project in ({string.Join(", ", projects.Select(Quote))})");

        return string.Join(" and ", clauses) + " order by created desc";
    }

    /// <summary>A value as the query language reads it whatever it holds: in double quotes, a backslash before a quote or backslash.</summary>
    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static ChatMessageContent HelpCard() => new(
        HelpTitle,
        "Only you see the answer.",
        [
            "File a ticket: /hatch bug The export page will not load",
            "Name a project first where there are several: /hatch DEMO bug The export page will not load",
            "Show a ticket: /hatch DEMO-12",
            "List your open tickets: /hatch mine",
            "Find tickets by their title: /hatch search export page",
            "File a ticket whose title starts with search by putting the type first: /hatch bug Search box is broken",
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
