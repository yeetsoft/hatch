using System.Globalization;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Gives out a question that has no options from a run: shows a ticket's oldest open question of that kind and asks
/// for the answer in the thread. It has no button of its own: the person replies, and the reply is offered back as
/// their answer (<see cref="ChatWaitingRunReply"/>), written only when they press it.
/// </summary>
/// <remarks>
/// Like <see cref="QuestionFinisher"/>, the item names a ticket and not a question, so this takes the ticket's oldest
/// open question without options that has not been given out in this run. There is nothing here to finish by a
/// button, so a press that reaches it is refused.
/// </remarks>
public sealed class ProseQuestionFinisher(HatchContext db) : IWaitingFinisher
{
    public bool Handles(string kind) => kind == WaitingKinds.QuestionProse;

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
            .Where(c => c.Options == null && !db.Comments.Any(a => a.AnswersId == c.Id))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Body })
            .ToListAsync(ct);

        foreach (var question in asked)
        {
            var basis = question.Id.ToString(CultureInfo.InvariantCulture);
            if (seenBases.Contains(basis)) continue;

            List<string> lines =
            [
                QuestionFinisher.Cut(question.Body.Trim(), QuestionFinisher.MaxQuestionLength),
                "Reply in this thread with your answer.",
            ];
            return new WaitingOffer(basis, lines, []);
        }

        return null;
    }

    public Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct) =>
        Task.FromResult<WaitingFinish>(new WaitingFinish.Refused(QuestionFinisher.NoLonger()));
}
