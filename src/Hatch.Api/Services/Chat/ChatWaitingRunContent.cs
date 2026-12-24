using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// What a run says in a direct message thread - see docs/hatch-in-slack.md, "A few minutes in Slack". Every
/// message is built here so the item, what it becomes once it is settled, and the last one are worded together.
/// </summary>
public static class ChatWaitingRunContent
{
    /// <summary>The most tickets the message for a workspace with no buttons links.</summary>
    public const int MaxLinked = 5;

    /// <summary>One item: the thing to do, why it waits, what it holds, a link, what the person needs to read, and the buttons.</summary>
    public static ChatMessageContent Item(ChatLinks links, WaitingItemDto item, WaitingOffer offer, long itemId)
    {
        var lines = new List<string> { Holds(item) };
        lines.AddRange(offer.Lines);

        var actions = offer.Buttons
            .Select(b => new ChatAction(ChatRunAction.Write(itemId, b.Verb), b.Label, b.Primary, b.Url))
            .Append(new ChatAction(ChatRunAction.Write(itemId, ChatRunAction.Later), "Later"))
            .ToList();

        return new ChatMessageContent(item.Do, item.Why, lines, TicketLinks(links, item.Key), actions);
    }

    /// <summary>"Holds 7 tickets, about 1 minute": what clearing it moves, and what it takes.</summary>
    public static string Holds(WaitingItemDto item) =>
        $"Holds {Count(item.Holds, "ticket")}, about {Count(item.Minutes, "minute")}";

    /// <summary>What an item's message becomes once a press has settled it: the words, with no buttons.</summary>
    public static ChatMessageContent Settled(ChatLinks links, string icon, string said, string? key) =>
        new($"{icon} {said}", null, [], TicketLinks(links, key));

    /// <summary>The most of a reply's words the offer quotes; what is sent is the whole reply.</summary>
    public const int MaxQuoted = 600;

    /// <summary>A reply quoted back, with the ticket it would go on and one button: nothing is written until it is pressed.</summary>
    public static ChatMessageContent Offer(ChatLinks links, string key, string words, long itemId) =>
        new($"Send this on {key}?", "Nothing is written until you press the button. Your words go in as written.",
            [Quote(words)], TicketLinks(links, key),
            [new ChatAction(ChatRunAction.Write(itemId, ChatRunAction.Send), "Send as my answer", Primary: true)]);

    /// <summary>What is said in place of an offer where a reply cannot be sent from here: the reason, and no button.</summary>
    public static ChatMessageContent NoOffer(string reason) => new("There is no button for this reply", reason, [], []);

    /// <summary>The words of a reply as one quoted block, cut for the message.</summary>
    private static string Quote(string words)
    {
        var shown = words.Length <= MaxQuoted ? words : words[..(MaxQuoted - 1)].TrimEnd() + "…";
        return string.Join('\n', shown.Split('\n').Select(l => "> " + l));
    }

    /// <summary>The last message of a run: what was done, what that freed, what still waits, and why it ended.</summary>
    /// <param name="waiting">How many things wait on the person now, or null where the list could not be read.</param>
    public static ChatMessageContent Last(ChatLinks links, int done, int freed, int? waiting, string because)
    {
        var said = $"{done} done, {Count(freed, "ticket")} can move.";
        if (waiting is { } left)
            said += left == 0 ? " Nothing else waits on you." : $" {left} still {(left == 1 ? "waits" : "wait")} on you.";

        var words = because switch
        {
            EfHatchChatWaitingRun.TimeUp => "That is the time you had.",
            EfHatchChatWaitingRun.NothingFits => "Nothing left fits the time you have, or can be finished from here.",
            EfHatchChatWaitingRun.Empty => "Nothing waits on you.",
            EfHatchChatWaitingRun.Stopped => "Stopped, as you asked.",
            EfHatchChatWaitingRun.Replaced => "You started another run, so this one ends here.",
            _ => null,
        };

        List<ChatLink> to = links.Ballot() is { } ballot ? [new ChatLink("The Ballot", ballot)] : [];
        return new ChatMessageContent(said, words, [], to);
    }

    /// <summary>What is said where the workspace has no app-level token, so a button could not be pressed: said once, with the first tickets.</summary>
    public static ChatMessageContent NoButtons(ChatLinks links, IReadOnlyList<WaitingItemDto> items)
    {
        var tickets = items.Where(i => i.Key is not null).Take(MaxLinked).ToList();
        var body = "Buttons need an app-level token, and this workspace has none, so Hatch cannot give out what waits on you one at a time. "
            + "An admin can add one on Manage → Chat.";

        return new ChatMessageContent(
            "Buttons are not set up here",
            body,
            tickets.Select(t => $"{t.Key}: {t.Do}").ToList(),
            tickets.Select(t => new ChatLink(t.Key!, links.Issue(t.Key!))).ToList());
    }

    private static List<ChatLink> TicketLinks(ChatLinks links, string? key) =>
        key is null ? [] : [new ChatLink(key, links.Issue(key))];

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
}
