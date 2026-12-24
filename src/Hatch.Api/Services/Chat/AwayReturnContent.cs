using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// What a return message says - see docs/hatch-in-slack.md, "While you are away": what was decided without
/// the person, what landed, and what still waits, each at most <see cref="MaxLines"/> lines, then how many
/// more with a link to the Ballot. <see cref="AwayReturnJob"/> queues it; <see cref="AwayReturnPressHandler"/>
/// edits it once <em>Keep all</em> is pressed.
/// </summary>
public static class AwayReturnContent
{
    /// <summary>The most lines one part shows before it says how many more.</summary>
    public const int MaxLines = 20;

    public static ChatMessageContent Build(ChatLinks links, string subject, AwayReturnRead read)
    {
        var rich = new List<IReadOnlyList<ChatSpan>>();
        var ballot = links.Ballot();

        Part(rich, "Decided without you", read.Decided.Count, read.Decided.Select(d => DecidedLine(d, links)).ToList(), ballot);
        Part(rich, "Landed", read.Landed.Count, read.Landed.Select(l => LandedLine(l, links)).ToList(), ballot);
        Part(rich, "Still waits", read.StillWaits.Count, read.StillWaits.Select(w => WaitingLine(w, links)).ToList(), ballot);

        var keepable = read.Decided.Count(d => d.Keepable);
        var actions = keepable > 0 ? new List<ChatAction> { new(ChatKeepAllAction.Write(subject), "Keep all") } : null;

        return new ChatMessageContent("While you were away", null, [], [], actions, Rich: rich);
    }

    /// <summary>The message, edited once <em>Keep all</em> has answered: the same lines, with no button and a count kept.</summary>
    public static ChatMessageContent Kept(ChatMessageContent said, int kept, int of) =>
        said with
        {
            Actions = null,
            Rich = [.. said.Rich ?? [], [new ChatSpan($"Kept {kept} of {of} decisions.", Italic: true)]],
        };

    private static void Part(
        List<IReadOnlyList<ChatSpan>> rich, string heading, int total, List<IReadOnlyList<ChatSpan>> lines, string? ballot)
    {
        if (total == 0) return;

        rich.Add([new ChatSpan(heading, Bold: true)]);
        rich.AddRange(lines.Take(MaxLines));
        if (total > MaxLines)
            rich.Add(ballot is null
                ? [new ChatSpan($"and {total - MaxLines} more.")]
                : [new ChatSpan($"and {total - MaxLines} more: "), new ChatSpan("the Ballot", Url: ballot), new ChatSpan(".")]);
    }

    private static IReadOnlyList<ChatSpan> DecidedLine(AwayReturnDecided d, ChatLinks links) =>
        [
            new ChatSpan($"{d.IssueKey} ", Url: links.Issue(d.IssueKey)),
            new ChatSpan($"{TicketMessages.OneLine(d.IssueTitle)} - went ahead on \"{d.WentAheadOn}\", {d.DecidedBy} decided."),
        ];

    private static IReadOnlyList<ChatSpan> LandedLine(AwayReturnLanded l, ChatLinks links) =>
        [
            new ChatSpan($"{l.IssueKey} ", Url: links.Issue(l.IssueKey)),
            new ChatSpan($"{TicketMessages.OneLine(l.IssueTitle)} landed."),
        ];

    private static IReadOnlyList<ChatSpan> WaitingLine(AwayReturnWaiting w, ChatLinks links)
    {
        if (w.Key is { } key)
            return [new ChatSpan($"{key} ", Url: links.Issue(key)), new ChatSpan(w.Sentence)];

        return w.Url is { } url ? [new ChatSpan(w.Sentence, Url: url)] : [new ChatSpan(w.Sentence)];
    }
}
