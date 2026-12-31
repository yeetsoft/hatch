using System.Text.Json;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What stopping a question's clock found - see <see cref="QuestionClockStop.StopAsync"/>.</summary>
public enum QuestionClockStopOutcome
{
    /// <summary>Stopped just now.</summary>
    Stopped,

    /// <summary>Already stopped; nothing was written.</summary>
    AlreadyStopped,

    /// <summary>Already answered, so its clock no longer matters.</summary>
    Answered,

    /// <summary>Already settled, so its clock no longer matters.</summary>
    Settled,

    /// <summary>The id named is not a question on that issue.</summary>
    NotAQuestion,

    /// <summary>Set aside and asked again elsewhere, so it has no clock - see <see cref="QuestionAskedAgain"/>.</summary>
    AskedAgain,
}

/// <summary>
/// Stops an open question's clock, so <see cref="QuestionSettling.Forecast"/> waits for a person
/// instead of a sweep. No HTTP of its own - <see cref="QuestionClockController"/> calls it, and so
/// does <see cref="QuestionPresses.StopClockAsync"/> for a press in chat.
/// </summary>
/// <remarks>
/// Any open, unanswered, unsettled question may be stopped, whatever level or grade it carries - a
/// clock with no wait set is not running, but a person may still mark it stopped for the record. A
/// stopped clock is never restarted; the only way past it is an answer.
/// </remarks>
public static class QuestionClockStop
{
    /// <summary>
    /// Stops <paramref name="questionId"/>'s clock on <paramref name="issueId"/>, writing one
    /// <see cref="EfHatchIssueEvent.QuestionClockStopped"/> event as <paramref name="actor"/> and
    /// queuing the question's chat message again at its current level, as
    /// <see cref="QuestionLevelController"/> does. On Postgres the question's own row is locked
    /// first, the same as <see cref="QuestionSettleJob"/>'s settle does, so a sweep settling it or
    /// an answer being written at the same moment waits, then finds what this wrote.
    /// </summary>
    public static async Task<QuestionClockStopOutcome> StopAsync(
        HatchContext db, long issueId, long questionId, string actor, DateTimeOffset now,
        ChatOutbox? chatOutbox, ChatLinks? links, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Comments\" WHERE \"Id\" = {questionId} FOR UPDATE", ct);
        }

        var row = await db.Comments.FirstOrDefaultAsync(
            c => c.Id == questionId && c.IssueId == issueId && c.Kind == EfHatchComment.Question, ct);
        if (row is null) return QuestionClockStopOutcome.NotAQuestion;
        if (row.AskedAgainId is not null) return QuestionClockStopOutcome.AskedAgain;

        if (await db.Comments.AnyAsync(a => a.AnswersId == questionId, ct)) return QuestionClockStopOutcome.Answered;
        if (row.SettledAt is not null) return QuestionClockStopOutcome.Settled;
        if (row.ClockStoppedAt is not null) return QuestionClockStopOutcome.AlreadyStopped;

        row.ClockStoppedAt = now;

        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId,
            Actor = actor,
            Kind = EfHatchIssueEvent.QuestionClockStopped,
            Payload = JsonSerializer.Serialize(new { questionId }),
            At = now,
        });

        if (chatOutbox is not null && links is not null)
        {
            // Saved first, inside the transaction, so the note reads the clock as stopped.
            await db.SaveChangesAsync(ct);

            var issue = await db.Issues.AsNoTracking()
                .Where(i => i.Id == issueId)
                .Select(i => new { i.Title, i.ProjectId, ProjectKey = i.Project!.Key, i.Number })
                .FirstAsync(ct);
            var content = QuestionChatContent.Build(
                links, questionId, IssueKey.Format(issue.ProjectKey, issue.Number), issue.Title, row.Body,
                Questions.ReadOptions(row.Options), QuestionLevels.Normalise(row.Level),
                settle: await QuestionSettleNotes.ReadAsync(db, now, questionId, ct));
            await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{questionId}", issue.ProjectId, content, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return QuestionClockStopOutcome.Stopped;
    }
}
