using System.Text.Json;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// What the app says in a message's thread about a mention: that it filed the ticket, with buttons to
/// correct its type and project, or that it needs to be told which project. The filer posts it and a
/// press edits it, so the two read the same.
/// </summary>
public static class ChatFiledReply
{
    /// <summary>What the reply adds where the title was a guess.</summary>
    public const string TitleGuessed = "Title will be tidied";

    /// <summary>The title of the reply that asks which project.</summary>
    public const string WhichProject = "Which project is it for?";

    /// <summary>The most projects a reply offers beside the type buttons.</summary>
    public const int MaxProjectButtons = 10;

    /// <summary>
    /// What a reply shows that can go stale: the ticket's key, type and title, and whether it says the
    /// title will be tidied, and the category where there is one. Two equal signatures mean there is
    /// nothing to edit. A ticket with no category signs as it always did, so no stored one goes stale.
    /// </summary>
    public static string Signature(string key, string type, string title, bool titleIsGuess, int category = 0) =>
        JsonSerializer.Serialize(category == Categories.None
            ? new object[] { key, type, title, titleIsGuess }
            : [key, type, title, titleIsGuess, Categories.Name(category)]);

    /// <summary>The reply to a filed ticket.</summary>
    /// <param name="others">The workspace's other bound projects, by key; the first <see cref="MaxProjectButtons"/> get a button.</param>
    /// <param name="rowId">Above 0, the stored row of a command's private answer, which each button carries: that answer has no message id to find it by.</param>
    /// <param name="category">The ticket's category, which the project line names where it has one.</param>
    public static ChatMessageContent Build(
        ChatLinks links, string? typeEmoji, string key, string title, string type, ChatProject project,
        bool titleIsGuess, bool threadUnread, IReadOnlyList<ChatProject> others, long rowId = 0, int category = 0)
    {
        var said = $"Project: {project.Name} ({project.Key}) · Type: {type}";
        if (category != Categories.None) said += $" · Category: {Categories.Name(category)}";
        List<string> lines = [said];
        if (titleIsGuess) lines.Add(TitleGuessed);

        List<ChatAction> actions = [.. ChatFixAction.Types.Select(t => new ChatAction(ChatFixAction.WriteType(t, rowId), t, Primary: t == type))];
        actions.AddRange(others
            .Where(p => p.Id != project.Id)
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Take(MaxProjectButtons)
            .Select(p => new ChatAction(ChatFixAction.WriteProject(p.Id, rowId), p.Key)));

        return ChatTypeEmoji.Apply(
            new ChatMessageContent(
                $"{key} {title}", threadUnread ? ChatMentionFiler.ThreadUnread : null, lines, [], actions,
                TitleLink: new ChatLink(key, links.Issue(key)), TitlePrefix: ChatMentionFiler.FiledPrefix, TitleType: type),
            typeEmoji);
    }

    /// <summary>The reply that asks which project, with a button for each project it may be.</summary>
    /// <param name="offered">The projects it may be.</param>
    /// <param name="askId">Above 0, the row that holds what a command asked, which each button carries.</param>
    public static ChatMessageContent Ask(IReadOnlyList<ChatProject> offered, long askId = 0) =>
        new(
            WhichProject,
            askId > 0
                ? $"Name one of {string.Join(" or ", offered.Select(p => p.Key))} in the command, like: /hatch {offered[0].Key} bug The page will not load"
                : $"Name one of {string.Join(" or ", offered.Select(p => p.Key))} in the message, like: {offered[0].Key} bug The page will not load",
            [], [],
            [.. offered.Take(MaxProjectButtons).Select(p => new ChatAction(ChatFixAction.WriteAsk(p.Id, askId), p.Key))]);
}
