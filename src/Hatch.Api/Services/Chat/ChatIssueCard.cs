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
    /// the title and the column. With no address for a key, it shows as text. A rich line is never cut by the
    /// provider, so each title is shortened here, with an ellipsis, until the whole message fits; the
    /// <paramref name="last"/> line is never cut.
    /// </summary>
    /// <param name="typeEmoji">The workspace's pattern for a type's emoji, or null for the standard ones.</param>
    /// <param name="title">What the message is headed.</param>
    /// <param name="last">A line after the tickets, kept whole, or null.</param>
    public static ChatMessageContent List(
        ChatLinks links,
        string? typeEmoji,
        IReadOnlyList<(string Key, string Title, string Type, string Column)> tickets,
        string title = "Linked tickets",
        IReadOnlyList<ChatSpan>? last = null)
    {
        const int Floor = 20;
        var allowance = SlackChatProvider.MaxTitleLength;
        while (true)
        {
            var content = Content(allowance);
            var overage = SlackChatProvider.Format(content).Length - SlackChatProvider.MaxTextLength;
            if (overage <= 0 || allowance <= Floor || tickets.Count == 0) return content;

            var step = (int)Math.Ceiling(overage / (double)tickets.Count) + 1;
            allowance = Math.Max(Floor, allowance - step);
        }

        ChatMessageContent Content(int allow)
        {
            var lines = new List<IReadOnlyList<ChatSpan>>();
            foreach (var (key, ticketTitle, type, column) in tickets)
            {
                lines.Add(
                [
                    new ChatSpan(ChatTypeEmoji.For(type, typeEmoji) + " "),
                    new ChatSpan(key, Url: links.Issue(key)),
                    new ChatSpan(" " + Shorten(ticketTitle, allow)),
                    new ChatSpan(" - " + column),
                ]);
            }

            if (last is not null) lines.Add(last);
            return new ChatMessageContent(title, null, [], [], Rich: lines);
        }
    }

    /// <summary>The text, or its first <c>allow - 1</c> characters and an ellipsis where it is longer than <c>allow</c>.</summary>
    private static string Shorten(string text, int allow)
    {
        if (text.Length <= allow) return text;

        var keep = allow - 1;
        // Never split a surrogate pair.
        if (keep > 0 && char.IsHighSurrogate(text[keep - 1])) keep--;
        return text[..keep] + "…";
    }
}
