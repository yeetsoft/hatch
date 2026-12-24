using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// What a question's chat message says, asked or answered - see
/// docs/hatch-in-slack.md, "Questions in a room". Every caller passes the same
/// subject for the same question, so an answer, an overturn or a level change
/// edits the row asking queued rather than adding a second one.
/// </summary>
public static class QuestionChatContent
{
    /// <summary>
    /// The line saying who answered and with what. A reply to a refused press uses
    /// this too, so the two cannot be worded apart.
    /// </summary>
    public static string AnswerLine(string? answeredBy, string answerBody, bool lookBack) =>
        $"{(lookBack ? "A program" : answeredBy)} answered: {answerBody}";

    /// <summary>The reaction an answered question carries, by Slack's name for it.</summary>
    public const string AnsweredReaction = "white_check_mark";

    /// <summary>The longest a typed answer runs in the message before it is cut; the ticket has it whole.</summary>
    public const int MaxAnswerLength = 300;

    /// <param name="questionId">The question comment's id, written into every button's action id.</param>
    /// <param name="options">The stored options, in order: a button's place in an action id is its index here.</param>
    /// <param name="answeredBy">The answer's author, shown unless <paramref name="lookBack"/>. Null while unanswered.</param>
    /// <param name="answerBody">The latest answer's own text, with no history of earlier ones. Null while unanswered.</param>
    /// <param name="lookBack">True when every answer so far is a key's - see <see cref="Questions.IsLookBack"/> - so the message names no key.</param>
    /// <param name="settle">What to say about the question's clock, or null to say nothing. Ignored once answered.</param>
    /// <remarks>
    /// Asked, it reads: the ticket as its title with the key a link, the question, then what the
    /// level means and where to answer. <paramref name="settle"/> comes before the level: when it goes ahead and on what,
    /// why it waits, or what the board went ahead on. Each option is a button, the recommended one first, green and
    /// marked, and <em>Stop the clock</em> follows them while the question will settle; where buttons cannot go, the options are a numbered list instead. Answered, the
    /// options are a numbered list with the one picked in bold and who picked it, or the typed
    /// answer under them, and the message carries <see cref="AnsweredReaction"/>.
    /// </remarks>
    public static ChatMessageContent Build(
        ChatLinks links, long questionId, string issueKey, string issueTitle, string body,
        IReadOnlyList<QuestionOptionDto>? options, string level,
        string? answeredBy = null, string? answerBody = null, bool lookBack = false,
        QuestionSettleNote? settle = null)
    {
        var ballot = links.Ballot();
        var rich = new List<IReadOnlyList<ChatSpan>>();
        List<IReadOnlyList<ChatSpan>>? inPlaceOfActions = null;
        List<ChatAction>? actions = null;
        var hasOptions = options is { Count: > 0 };

        if (answerBody is null)
        {
            if (hasOptions) (actions, inPlaceOfActions) = Buttons(questionId, options!);

            if (settle is not null)
            {
                foreach (var line in settle.Lines) rich.Add([new ChatSpan(line)]);
                if (settle.Stoppable) (actions ??= []).Add(new ChatAction(ChatClockAction.Write(questionId), "Stop the clock"));
            }

            rich.Add([new ChatSpan(LevelSentence(level), Italic: true), new ChatSpan(" · "), new ChatSpan("Answer in Hatch", Url: ballot)]);
        }
        else
        {
            var who = lookBack ? "a program" : Capitalized(answeredBy);
            var answer = answerBody.Trim();
            var picked = hasOptions ? options!.Select((o, i) => (o, i)).Where(x => string.Equals(x.o.Label.Trim(), answer, StringComparison.Ordinal)).Select(x => x.i).DefaultIfEmpty(-1).First() : -1;
            IReadOnlyList<ChatSpan> change = [new ChatSpan(" ["), new ChatSpan("change in Hatch", Url: ballot), new ChatSpan("]")];

            if (hasOptions)
            {
                for (var i = 0; i < options!.Count; i++)
                {
                    var o = options[i];
                    rich.Add(i == picked
                        ? [new ChatSpan($"{i + 1}. "), new ChatSpan(o.Label, Bold: true), .. Recommended(o),
                            new ChatSpan(" --> "), new ChatSpan($"picked by {who}", Italic: true), .. change]
                        : [new ChatSpan($"{i + 1}. "), new ChatSpan(o.Label), .. Recommended(o)]);
                }
            }

            if (picked < 0)
            {
                var typed = answer.Length > MaxAnswerLength ? answer[..MaxAnswerLength].TrimEnd() + "…" : answer;
                rich.Add([new ChatSpan($"{Capitalized(who)} said:", Italic: true), new ChatSpan($" \"{typed}\""), .. change]);
            }
        }

        return new ChatMessageContent(
            $"❓ {issueKey} {issueTitle}",
            body,
            [],
            [],
            actions,
            TitleLink: new ChatLink(issueKey, links.Issue(issueKey)),
            Rich: rich,
            InPlaceOfActions: inPlaceOfActions,
            Reaction: new ChatReaction(AnsweredReaction, On: answerBody is not null));
    }

    /// <summary>
    /// An open question's buttons, and the numbered list that stands in for them where buttons cannot go. The
    /// recommended option comes first, green where it is the only one. Each button keeps its option's own place
    /// in its action id, so a press reads the stored list as it always did. A ticket's own direct message draws
    /// them here too, so a press means the same on both.
    /// </summary>
    public static (List<ChatAction> Actions, List<IReadOnlyList<ChatSpan>> InPlaceOfActions) Buttons(
        long questionId, IReadOnlyList<QuestionOptionDto> options)
    {
        var single = options.Count(o => o.Recommended) == 1;
        var actions = options
            .Select((o, i) => (o, i))
            .OrderBy(x => x.o.Recommended ? 0 : 1)
            .Select(x => new ChatAction(
                ChatPressAction.Write(questionId, x.i),
                x.o.Recommended ? $"{x.o.Label} (recommended)" : x.o.Label,
                Primary: single && x.o.Recommended))
            .ToList();

        var inPlaceOfActions = options.Select((o, i) => (IReadOnlyList<ChatSpan>)
            [new ChatSpan($"{i + 1}. "), new ChatSpan(o.Label, Bold: o.Recommended), .. Recommended(o)]).ToList();

        return (actions, inPlaceOfActions);
    }

    private static IEnumerable<ChatSpan> Recommended(QuestionOptionDto option) =>
        option.Recommended ? [new ChatSpan(" (recommended)")] : [];

    /// <summary>What a question's level means for its ticket, in words; an unknown level is named as it is.</summary>
    public static string LevelSentence(string level) => level switch
    {
        QuestionLevels.HoldName => "⏸️ This ticket is paused until someone answers.",
        QuestionLevels.BuildName => "🔨 Work goes ahead but won't merge until someone answers.",
        QuestionLevels.MergeName => "🚀 Work goes ahead and merges. The answer is checked afterwards.",
        _ => $"Level: {level}",
    };

    /// <summary>A name with its first letter made a capital, as people type their own in lower case.</summary>
    private static string Capitalized(string? name) =>
        string.IsNullOrEmpty(name) ? "someone" : char.ToUpperInvariant(name[0]) + name[1..];
}
