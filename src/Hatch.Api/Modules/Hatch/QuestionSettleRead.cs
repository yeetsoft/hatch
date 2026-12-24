using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What <see cref="QuestionSettling"/> reads of one question, with what a message about it names. Shared by
/// <see cref="QuestionSettleJob"/> and a question's chat message, so what the message forecasts is what the
/// sweep does.
/// </summary>
public sealed record QuestionSettleRead(
    long IssueId, int ProjectId, string ProjectKey, int Number, string IssueTitle, string Body, string? Options,
    QuestionSettling.Facts Facts, QuestionSettling.Clock Clock)
{
    /// <summary>
    /// The question read afresh against <paramref name="now"/>, or null where there is no such question.
    /// Untracked, so it can be called again under a row lock and see what was written meanwhile.
    /// </summary>
    public static async Task<QuestionSettleRead?> ReadAsync(
        HatchContext db, DateTimeOffset now, long id, CancellationToken ct)
    {
        var q = await db.Comments.AsNoTracking()
            .Where(c => c.Id == id && c.Kind == EfHatchComment.Question)
            .Select(c => new
            {
                c.IssueId,
                c.Body,
                c.Level,
                c.Undo,
                c.Options,
                c.CreatedAt,
                c.SettledAt,
                c.ClockStoppedAt,
                c.PersonLevelAt,
                Answered = db.Comments.Any(a => a.AnswersId == c.Id),
                Terminal = c.Issue!.Status!.IsTerminal,
                Deferred = c.Issue.Status.IsDeferred,
                ProjectId = c.Issue.ProjectId,
                ProjectKey = c.Issue.Project!.Key,
                c.Issue.Number,
                IssueTitle = c.Issue.Title,
                Easy = c.Issue.Project.QuestionClockEasyMinutes,
                Hard = c.Issue.Project.QuestionClockHardMinutes,
                AwayEasy = c.Issue.Project.QuestionClockAwayEasyMinutes,
                AwayHard = c.Issue.Project.QuestionClockAwayHardMinutes,
                ClockLevel = c.Issue.Project.QuestionClockLevel,
            })
            .FirstOrDefaultAsync(ct);
        if (q is null) return null;

        var dangerous = (await QuestionDanger.AmongAsync(db, [q.IssueId], ct)).Contains(q.IssueId);

        // Read against now each time, so the owners coming back changes the very next sweep and nothing is stored.
        var ownersAway = (q.AwayEasy is not null || q.AwayHard is not null)
            && (await QuestionOwnersAway.ProjectsAsync(db, [q.ProjectId], now, ct)).Contains(q.ProjectId);

        return new QuestionSettleRead(
            q.IssueId, q.ProjectId, q.ProjectKey, q.Number, q.IssueTitle, q.Body, q.Options,
            new QuestionSettling.Facts(
                q.Level, q.Undo, q.Options, q.CreatedAt, q.Answered, q.SettledAt, q.Terminal, q.Deferred, dangerous,
                q.ClockStoppedAt is not null, q.PersonLevelAt),
            QuestionSettling.ClockFor(q.Easy, q.Hard, q.AwayEasy, q.AwayHard, q.ClockLevel, ownersAway));
    }
}
