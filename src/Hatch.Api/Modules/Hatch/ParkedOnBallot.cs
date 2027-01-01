using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The questions of parked tickets that are on the Ballot all the same. A parked question is off the Ballot,
/// because a person who parks work knows. Two things put one back: a session split a ticket, parked part of it
/// and no person has seen that (<see cref="EfHatchIssue.SplitUnseenAt"/>, see <see cref="SplitUnseen"/>); or the
/// day a person chose to look again has come (<see cref="EfHatchIssue.LookAgainOn"/>).
/// </summary>
/// <remarks>
/// The one place the rule is: <see cref="Ballot"/> lists these and <see cref="AttentionRead"/> counts them.
/// Neither <see cref="Questions.WaitingAsync"/> nor anything that reads it knows of them, so one holds no limit,
/// its question clock stays still and it lights nothing but the Ballot's own row. One read finds both kinds.
/// </remarks>
public static class ParkedOnBallot
{
    /// <param name="IssueId">The ticket that waits for the question: marked, or with a day.</param>
    /// <param name="QuestionIssueId">The ticket the question is on: that one, or one that moved under it.</param>
    /// <param name="MarkedAt">When a session split it, where no person has seen that.</param>
    /// <param name="Day">The day to look again, where it has come and the question has no answer.</param>
    public sealed record Listed(
        long IssueId, long QuestionId, long QuestionIssueId, DateTimeOffset? MarkedAt, DateTimeOffset? Day,
        int StatusId, DateTimeOffset CreatedAt);

    /// <summary>One question's card: the split row, the day row or both. The oldest of each where tickets share it.</summary>
    public sealed record Card(Listed? Split, Listed? LookAgain)
    {
        /// <summary>Where it sorts among the other cards: by its day, else by when it was split.</summary>
        public DateTimeOffset At => LookAgain?.Day ?? Split!.MarkedAt!.Value;
    }

    /// <summary>
    /// Every ticket the reader can see with a mark, or a day that has come, whose question still wants a person:
    /// not set aside, and neither ticket done or shelved. A day counts only while the ticket is paused and the
    /// question has no answer at all; a mark survives a key's answer and not a person's. A date is held at its
    /// midnight in UTC, which is when it comes. Whether the ticket the question is on is parked is the caller's
    /// to judge, with <see cref="Cards"/>.
    /// </summary>
    public static async Task<List<Listed>> ReadAsync(HatchContext db, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await (
            from issue in db.Issues.AsNoTracking()
            where (issue.SplitUnseenAt != null
                    || (issue.LookAgainOn != null && issue.LookAgainOn <= now && issue.Priority == PriorityLevels.Paused))
                && !issue.Status!.IsTerminal && !issue.Status!.IsDeferred
            join question in db.Comments.AsNoTracking() on issue.WaitsForQuestionId equals (long?)question.Id
            where question.Kind == EfHatchComment.Question && question.AskedAgainId == null
                && !question.Issue!.Status!.IsTerminal && !question.Issue!.Status!.IsDeferred
                // A null kind is a person, as a row answered before the column existed is.
                && !db.Comments.Any(a => a.AnswersId == question.Id && a.AuthorKind != ActorKind.Key)
            select new
            {
                issue.Id,
                QuestionId = question.Id,
                QuestionIssueId = question.IssueId,
                issue.SplitUnseenAt,
                issue.LookAgainOn,
                issue.Priority,
                issue.StatusId,
                issue.CreatedAt,
                Answered = db.Comments.Any(a => a.AnswersId == question.Id),
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new Listed(
                r.Id, r.QuestionId, r.QuestionIssueId, r.SplitUnseenAt,
                r.LookAgainOn <= now && r.Priority == PriorityLevels.Paused && !r.Answered ? r.LookAgainOn : null,
                r.StatusId, r.CreatedAt))
            .Where(l => l.MarkedAt is not null || l.Day is not null)
            .ToList();
    }

    /// <summary>
    /// The listed questions whose ticket is parked, by question: the ones only a mark or a day keeps on the
    /// Ballot. One whose ticket is not parked waits on a person in the ordinary way, and is not here to be
    /// counted twice.
    /// </summary>
    public static Dictionary<long, Card> Cards(IEnumerable<Listed> listed, Func<long, bool> isParked) =>
        listed
            .Where(l => isParked(l.QuestionIssueId))
            .GroupBy(l => l.QuestionId)
            .ToDictionary(g => g.Key, g => new Card(
                g.Where(l => l.MarkedAt is not null).OrderBy(l => l.MarkedAt).ThenBy(l => l.IssueId).FirstOrDefault(),
                g.Where(l => l.Day is not null).OrderBy(l => l.Day).ThenBy(l => l.IssueId).FirstOrDefault()));
}
