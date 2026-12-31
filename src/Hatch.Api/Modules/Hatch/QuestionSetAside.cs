using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Sets a question aside and asks it again on another ticket: nothing was decided, and the choice moves with the work.
/// Not a route, on purpose: the split of a ticket is the only caller, inside its own transaction.
/// </summary>
/// <remarks>
/// A column rather than an answer saying "not now". An answer would be read as a decision already made, counted by the
/// decisions reports, and offered on the Ballot as one to look back on where a session wrote it.
/// </remarks>
internal static class QuestionSetAside
{
    /// <summary>
    /// Stages the newer question on <paramref name="toIssueId"/> with its <c>asked</c> event, points
    /// <paramref name="old"/> at it, and returns it. Nothing is saved and no chat message is queued: the question is
    /// asked again on a parked ticket, where it waits on nobody.
    /// </summary>
    /// <param name="old">The question to set aside, tracked by <paramref name="db"/> so the caller's save writes it.</param>
    /// <param name="author">Who is moving the question, the person or key doing the split.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="old"/> is not a question, is not tracked, or is already answered or set aside.
    /// </exception>
    public static async Task<EfHatchComment> StageAsync(
        HatchContext db, EfHatchComment old, long toIssueId, string author, string? authorKind, DateTimeOffset now,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(old);

        if (old.Kind != EfHatchComment.Question)
            throw new InvalidOperationException($"comment {old.Id} is not a question");
        if (db.Entry(old).State == EntityState.Detached)
            throw new InvalidOperationException($"question {old.Id} is not tracked, so setting it aside would not be saved");
        if (old.AskedAgainId is not null || old.AskedAgain is not null)
            throw new InvalidOperationException($"question {old.Id} is already set aside");

        // Waits for an answer being written now, inside the caller's transaction, and then reads it.
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM hatch.\"Comments\" WHERE \"Id\" = {old.Id} FOR UPDATE", ct);
        }

        if (await db.Comments.AnyAsync(a => a.AnswersId == old.Id, ct))
            throw new InvalidOperationException($"question {old.Id} is already answered, so it was decided");

        // A level a person set is theirs and moves with the question. One the board set, or none, does not.
        var asked = QuestionAsks.Stage(
            db, toIssueId, author, authorKind, old.Body, old.Options, old.Undo, old.Reason,
            old.PersonLevelAt is null ? null : old.Level, now);
        asked.PersonLevelAt = old.PersonLevelAt;
        asked.OnAnswer = old.OnAnswer;
        asked.OnAnswerOption = old.OnAnswerOption;

        old.AskedAgain = asked;

        return asked;
    }
}
