using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// What a chat message says about a ticket somebody asked to see: its key as a link, its title, its
/// type as an emoji and the column it stands in. The one place the card is worded, so a lookup and a
/// test read it the same.
/// </summary>
public static class ChatIssueCard
{
    /// <summary>The card for one ticket. With no address for the key, it shows as text.</summary>
    /// <param name="typeEmoji">The workspace's pattern for a type's emoji, or null for the standard ones.</param>
    public static ChatMessageContent Build(
        ChatLinks links, string? typeEmoji, string key, string title, string type, string column) =>
        ChatTypeEmoji.Apply(
            new ChatMessageContent(
                $"{key} {title}", null, [$"Column: {column}"], [],
                TitleLink: new ChatLink(key, links.Issue(key)), TitleType: type),
            typeEmoji);

    /// <summary>
    /// One message for several tickets: a line each, in the order given, with the type, the key as a link,
    /// the title and the column. With no address for a key, it shows as text.
    /// </summary>
    /// <param name="typeEmoji">The workspace's pattern for a type's emoji, or null for the standard ones.</param>
    public static ChatMessageContent List(
        ChatLinks links, string? typeEmoji, IReadOnlyList<(string Key, string Title, string Type, string Column)> tickets)
    {
        var lines = new List<IReadOnlyList<ChatSpan>>();
        foreach (var (key, title, type, column) in tickets)
        {
            lines.Add(
            [
                new ChatSpan(ChatTypeEmoji.For(type, typeEmoji) + " "),
                new ChatSpan(key, Url: links.Issue(key)),
                new ChatSpan(" " + title),
                new ChatSpan(" - " + column),
            ]);
        }

        return new ChatMessageContent("Linked tickets", null, [], [], Rich: lines);
    }
}
