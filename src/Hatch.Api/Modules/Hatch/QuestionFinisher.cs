using System.Globalization;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Finishes a question with options from a run: shows a ticket's oldest open question with its options, one
/// button each, the recommended one first and green, and answers it by the write a press in a room makes
/// (<see cref="QuestionPresses.AnswerForAsync"/>), as the person.
/// </summary>
/// <remarks>
/// The waiting list's item names a ticket and not a question, so this takes the ticket's oldest open question
/// that has options and has not been given out in this run. A ticket with two such questions is two messages, in
/// the order they were asked, and a question a person left for later is not given out again.
/// </remarks>
public sealed class QuestionFinisher(
    HatchContext db, QuestionPresses presses, ChatLinkRoster roster, ChatLinks links) : IWaitingFinisher
{
    /// <summary>The longest a button's label runs; the options are in full in the message's lines.</summary>
    internal const int MaxLabelLength = 75;

    /// <summary>The longest the question is quoted before it is cut.</summary>
    internal const int MaxQuestionLength = 600;

    /// <summary>The verb of the button at an option's place: <c>a0</c>, <c>a1</c>.</summary>
    private const string AnswerVerb = "a";

    public bool Handles(string kind) => kind == WaitingKinds.QuestionOptions;

    public async Task<WaitingOffer?> OfferAsync(
        WaitingItemDto item, Guid personId, IReadOnlySet<string> seenBases, CancellationToken ct)
    {
        if (!IssueKey.TryParse(item.Key, out var projectKey, out var number)) return null;

        var issueId = await db.Issues.AsNoTracking()
            .Where(i => i.Project!.Key == projectKey && i.Number == number)
            .Select(i => (long?)i.Id)
            .FirstOrDefaultAsync(ct);
        if (issueId is not { } id) return null;

        // Not a look back: those have an answer already, and the work went ahead on them.
        var asked = await (await Questions.WaitingAsync(db, ct, issueIds: [id]))
            .Where(c => c.Options != null)
            .StillOpen(db.Comments)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Body, c.Options })
            .ToListAsync(ct);

        foreach (var question in asked)
        {
            var basis = question.Id.ToString(CultureInfo.InvariantCulture);
            if (seenBases.Contains(basis)) continue;
            if (Questions.ReadOptions(question.Options) is not { Count: > 0 } options) continue;

            var single = options.Count(o => o.Recommended) == 1;
            var lines = new List<string> { Cut(question.Body.Trim(), MaxQuestionLength) };
            lines.AddRange(options.Select((o, i) => $"{i + 1}. {o.Label}{(o.Recommended ? " (recommended)" : "")}"));

            // The recommended option first, as the room's message has it; each keeps its own place in its verb.
            var buttons = options
                .Select((o, i) => (o, i))
                .OrderBy(x => x.o.Recommended ? 0 : 1)
                .Select(x => new WaitingButton(
                    AnswerVerb + x.i.ToString(CultureInfo.InvariantCulture),
                    Cut(x.o.Recommended ? $"{x.o.Label} (recommended)" : x.o.Label, MaxLabelLength),
                    Primary: single && x.o.Recommended))
                .ToList();

            return new WaitingOffer(basis, lines, buttons);
        }

        return null;
    }

    public async Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct)
    {
        if (!long.TryParse(row.Basis, NumberStyles.None, CultureInfo.InvariantCulture, out var questionId)
            || !verb.StartsWith(AnswerVerb, StringComparison.Ordinal)
            || !int.TryParse(verb[AnswerVerb.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var place))
            return new WaitingFinish.Refused(NoLonger());

        var names = await roster.NamesAsync([personId], ct);
        if (!names.TryGetValue(personId, out var name))
            return new WaitingFinish.Refused(QuestionPressReplyContent.Build(links, new PressOutcome(PressCase.NoLink))!);

        // The run has checked the message is its own: the row is the proof.
        var outcome = await presses.AnswerForAsync(
            new ChatPressTarget(questionId, place), personId, name, _ => Task.FromResult(true), ct);
        var key = row.IssueKey ?? outcome.IssueKey ?? "the ticket";

        switch (outcome.Case)
        {
            case PressCase.Answered:
                var said = $"Picked \"{outcome.AnswerBody}\" on {key}.";
                said += outcome.Effect switch
                {
                    AnswerEffect.HumanWorkSet => " The ticket is now human work, so no runner will pick it up.",
                    AnswerEffect.NotPermitted => " It is not human work: setting that is for a person with access to Hatch's tickets.",
                    _ => "",
                };
                return new WaitingFinish.Finished(said);

            case PressCase.AlreadyAnswered:
                return new WaitingFinish.Cleared(
                    $"Already answered on {key}. {QuestionChatContent.AnswerLine(outcome.AnsweredBy, outcome.AnswerBody ?? "", outcome.LookBack)}");

            case PressCase.AskedAgain:
                return new WaitingFinish.Cleared($"{QuestionAskedAgain.Sentence(outcome.AskedAgainKey)}.");

            case PressCase.WorkWentAhead:
                return new WaitingFinish.Cleared($"The work already went ahead on {key}. Open the Ballot to keep that decision or overturn it.");

            default:
                return new WaitingFinish.Refused(QuestionPressReplyContent.Build(links, outcome) ?? NoLonger());
        }
    }

    internal static ChatMessageContent NoLonger() => new(
        "This button no longer works", "Hatch cannot act on it any more. Answer the question from Hatch instead.", [], []);

    internal static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
}
