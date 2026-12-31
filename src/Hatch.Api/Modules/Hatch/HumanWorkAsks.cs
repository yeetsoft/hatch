using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The board's own question, asked when enough runners have recused from one ticket: should it become
/// human work? A recusal keeps only that one runner off, so without this every new runner pays a session
/// to find out what the last did. The board asks and does not decide, because a recusal is sometimes the
/// runner's own gap and not the ticket's.
/// </summary>
/// <remarks>
/// <para>Asked at <see cref="QuestionLevels.HoldName"/>, so <c>Dispatch.QuestionFold</c> keeps every runner off
/// the ticket until a person answers or the project's easy wait passes (<see cref="QuestionSettleJob"/>). The first option carries the action: <see cref="EfHatchComment.OnAnswer"/>
/// and <see cref="EfHatchComment.OnAnswerOption"/> are written here, and <see cref="QuestionAnswers"/> acts on
/// them whichever way the answer arrives.</para>
///
/// <para>Every standing recusal counts, whatever its reason: a reason is free text and no rule reads it
/// reliably. The question quotes each one, so the person can tell a runner's gap from the ticket's. Recusals
/// end when the ticket changes column (<see cref="Recusals"/>), so every one counted stands in the column the
/// ticket is in now.</para>
/// </remarks>
internal static class HumanWorkAsks
{
    public const string MakeHumanWork = "Make it human work";
    public const string LeaveToRunners = "Leave it to runners";

    /// <summary>
    /// Stages the question and its event on <paramref name="db"/> when the rule says to ask, and returns the
    /// question; null when it does not. Nothing is saved. Call it after the omission is staged and before the
    /// save, so the question and the recusal that set it off commit together.
    /// </summary>
    /// <param name="added">The recusal row this write added, which the database does not hold yet; null when it only rewrote one.</param>
    public static async Task<EfHatchComment?> StageAsync(
        HatchContext db, IActorDirectory actors, IssueClaims claims, EfHatchIssue issue,
        EfHatchIssueRunnerOmission? added, DateTimeOffset now, CancellationToken ct)
    {
        var threshold = claims.HumanWorkAskAfterRecusals;
        if (threshold <= 0) return null;

        // Compared in memory and ordinally: the database's collation may fold case.
        var rows = await db.RunnerOmissions.Where(o => o.IssueId == issue.Id).ToListAsync(ct);
        if (added is not null) rows.Add(added);

        var own = rows
            .Where(o => string.Equals(o.By, o.RunnerName, StringComparison.Ordinal))
            .OrderBy(o => o.RunnerName, StringComparer.Ordinal)
            .ToList();
        if (own.Select(o => o.RunnerName).Distinct(StringComparer.Ordinal).Count() < threshold) return null;

        if ((await PriorityTree.ForAsync(db, actors, ct)).EffectiveHumanWork(issue.Id).Human) return null;

        var since = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.StatusChanged)
            .OrderByDescending(e => e.At)
            .Select(e => (DateTimeOffset?)e.At)
            .FirstOrDefaultAsync(ct) ?? issue.CreatedAt;

        var asked = await db.Comments.AsNoTracking().AnyAsync(c =>
            c.IssueId == issue.Id && c.Kind == EfHatchComment.Question
            && c.OnAnswer == EfHatchComment.OnAnswerHumanWork && c.CreatedAt >= since, ct);
        if (asked) return null;

        var question = new EfHatchComment
        {
            IssueId = issue.Id,
            Author = IssueClaimController.HatchActor,
            AuthorKind = null,
            Kind = EfHatchComment.Question,
            Level = QuestionLevels.HoldName,
            Body = Body(own),
            Options = Questions.WriteOptions(
            [
                new QuestionOptionDto(
                    MakeHumanWork,
                    "Marks this ticket as human work. No runner is sent to it, and it is yours to do or reassign.",
                    Recommended: true),
                new QuestionOptionDto(
                    LeaveToRunners,
                    "Releases the hold. Runners may pick it up again, and may recuse again; nothing else changes."),
            ]),
            OnAnswer = EfHatchComment.OnAnswerHumanWork,
            OnAnswerOption = 0,
            // Easy to undo, so the project's easy wait applies: when it passes with nobody answering, the board
            // settles it on the first option, which is the one that carries the action.
            Undo = QuestionUndo.Easy,
            CreatedAt = now,
        };
        db.Comments.Add(question);

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = IssueClaimController.HatchActor,
            Kind = EfHatchIssueEvent.Asked,
            At = now,
        });

        return question;
    }

    /// <summary>The question's chat message, queued once the question has an id. Saves the context.</summary>
    public static async Task QueueChatAsync(
        HatchContext db, ChatOutbox? chatOutbox, ChatLinks? links, EfHatchIssue issue, EfHatchComment question, CancellationToken ct)
    {
        if (chatOutbox is null || links is null) return;

        var content = QuestionChatContent.Build(
            links, question.Id, IssueKey.Format(issue.Project!.Key, issue.Number), issue.Title, question.Body,
            Questions.ReadOptions(question.Options), QuestionLevels.Normalise(question.Level),
            settle: await QuestionSettleNotes.ReadAsync(db, question.CreatedAt, question.Id, ct));
        await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{question.Id}", issue.ProjectId, content, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The runners <see cref="Body"/> quotes, read back from it: each line that starts <c>- </c>, cut at its first
    /// <c>": "</c>. A line with no such cut is not a quoted runner and is left out.
    /// </summary>
    public static IReadOnlyList<string> QuotedRunners(string body) =>
        body.Split('\n')
            .Where(l => l.StartsWith("- ", StringComparison.Ordinal))
            .Select(l => l[2..])
            .Select(l => (Cut: l.IndexOf(": ", StringComparison.Ordinal), Line: l))
            .Where(x => x.Cut > 0)
            .Select(x => x.Line[..x.Cut])
            .ToList();

    internal static string Body(IReadOnlyList<EfHatchIssueRunnerOmission> own)
    {
        var text = new StringBuilder();
        text.Append(own.Count).Append(" runners have recused from this ticket since it last changed column. ")
            .Append("No runner will be sent to it until this is answered. Should it become human work?\n");

        foreach (var row in own)
            text.Append("\n- ").Append(row.RunnerName).Append(": ").Append(string.IsNullOrWhiteSpace(row.Reason) ? "no reason given" : row.Reason.Trim());

        return text.ToString();
    }
}
