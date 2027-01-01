using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Who is answering: a name, and whether that is a person or a key. Told to
/// <see cref="QuestionAnswers"/> rather than read from a request, so an answer
/// can be written for someone who has no request behind them.
/// </summary>
/// <param name="Kind">An <see cref="ActorKind"/>.</param>
/// <param name="MaySetHumanWork">
/// Whether this answerer is a person who may set an issue's human work. A question whose answer sets it
/// (<see cref="EfHatchComment.OnAnswer"/>) acts only for one; a key never may.
/// </param>
public sealed record AnsweringActor(string Name, string Kind, bool MaySetHumanWork = false);

/// <summary>What writing an answer did besides saying so.</summary>
public enum AnswerEffect
{
    /// <summary>Nothing more: an ordinary answer, or an answer that does not act.</summary>
    None,

    /// <summary>The answer set the issue's own human work, as the answerer.</summary>
    HumanWorkSet,

    /// <summary>It was the answer that sets human work, and the answerer may not set it. The answer is written and nothing else is.</summary>
    NotPermitted,
}

/// <summary>An answer that was written, and what it did.</summary>
public sealed record AnswerWritten(EfHatchComment Comment, AnswerEffect Effect);

/// <summary>
/// The one place an answer to a question is written: the comment, the
/// <c>answered</c> event, and the edit to the question's chat message, in one
/// save. <see cref="IssueThreadController"/> calls it for the Ballot's and the
/// API's answers alike.
/// </summary>
/// <remarks>
/// Nothing here decides whether the answerer may answer, or whether the
/// question is still open: a look back is kept by answering again, so a second
/// answer is written like the first. The caller decides before it writes, with
/// <see cref="PersonScope"/> and <see cref="Questions.StandingAsync"/>.
/// The chat message is queued only when both <see cref="ChatOutbox"/> and
/// <see cref="ChatLinks"/> are present, as everywhere else a question is said
/// in chat.
/// </remarks>
public sealed class QuestionAnswers(
    HatchContext db, TimeProvider time, ChatOutbox? chatOutbox = null, ChatLinks? links = null)
{
    /// <summary>
    /// Writes <paramref name="body"/> as <paramref name="by"/>'s answer to the
    /// question <paramref name="questionId"/> on <paramref name="issueId"/>, and
    /// returns the comment. Null when that is not a question on that issue, or
    /// it was set aside and is asked elsewhere (<see cref="QuestionAskedAgain"/>);
    /// nothing is written then.
    /// </summary>
    /// <param name="via">Where the answer came from when it was not the Ballot or a key; see <see cref="AnswerVia"/>.</param>
    public async Task<EfHatchComment?> WriteAsync(
        long issueId, long questionId, string body, AnsweringActor by, string? via, CancellationToken ct) =>
        (await WriteWithEffectAsync(issueId, questionId, body, by, via, ct))?.Comment;

    /// <summary>
    /// <see cref="WriteAsync"/>, saying also what the answer did. A question the board asked with a stored action
    /// (<see cref="EfHatchComment.OnAnswer"/>) acts on its first answer, when that answer is the stored option's own
    /// label and the answerer may. Which option acts is the stored place, never the words the question was asked in.
    /// The action is staged beside the answer and saved with it.
    /// </summary>
    public async Task<AnswerWritten?> WriteWithEffectAsync(
        long issueId, long questionId, string body, AnsweringActor by, string? via, CancellationToken ct)
    {
        // Same issue, and actually a question. A cross-issue link would put
        // an answer on a thread nobody reading the question can see.
        Task<QuestionRow?> ReadQuestion() => db.Comments.AsNoTracking()
            .Where(c => c.Id == questionId && c.IssueId == issueId && c.Kind == EfHatchComment.Question)
            .Select(c => new QuestionRow(
                c.Id, c.Body, c.Options, c.Level, c.OnAnswer, c.OnAnswerOption, c.AskedAgainId, c.SettledAt,
                db.Issues.IgnoreQueryFilters().Any(i => i.SplitAskedQuestionId == c.Id)))
            .FirstOrDefaultAsync(ct);

        var question = await ReadQuestion();
        if (question is null || question.AskedAgainId is not null) return null;

        // A question with an action races the sweep that settles it, and the sweep does the same action. Both take
        // the question's row lock, and the facts are read again under it, so whichever came second sees the other's
        // answer or settling and writes no second mark. A caller that already holds a transaction holds its own lock.
        await using var transaction = question.OnAnswer is not null && db.Database.IsRelational()
            && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (transaction is not null)
        {
            await QuestionRowLock.AcquireAsync(db, question.Id, ct);
            question = await ReadQuestion();
            if (question is null || question.AskedAgainId is not null) return null;
        }

        var now = time.GetUtcNow();

        var comment = new EfHatchComment
        {
            IssueId = issueId,
            Author = by.Name,
            AuthorKind = by.Kind,
            Body = body,
            Kind = EfHatchComment.Answer,
            AnswersId = question.Id,
            CreatedAt = now,
        };
        db.Comments.Add(comment);
        if (by.Kind == ActorKind.Person) await SplitUnseen.ClearByAnswerAsync(db, question.Id, ct);

        var effect = AnswerEffect.None;
        // Once the board has settled the question it has done the action, so a person's answer, a Keep, does not do
        // it again: that would overwrite a human-work choice a person made since.
        if (question.OnAnswer == EfHatchComment.OnAnswerHumanWork
            && question.SettledAt is null
            && question.OnAnswerOption is { } place
            && Questions.ReadOptions(question.Options) is { } offered
            && place >= 0 && place < offered.Count
            && string.Equals(body, offered[place].Label, StringComparison.Ordinal)
            && !await db.Comments.AsNoTracking().AnyAsync(a => a.AnswersId == question.Id, ct))
        {
            if (!by.MaySetHumanWork || by.Kind != ActorKind.Person)
            {
                effect = AnswerEffect.NotPermitted;
            }
            else
            {
                var issue = await db.Issues.FirstAsync(i => i.Id == issueId, ct);
                // A caller may have read it before the lock; read it as it stands under the lock. One with unsaved
                // changes of its own is left as it is.
                if (transaction is not null && db.Entry(issue).State == EntityState.Unchanged)
                    await db.Entry(issue).ReloadAsync(ct);
                if (HumanWorkWrites.Stage(issue, true, by.Name, now)) effect = AnswerEffect.HumanWorkSet;
            }
        }

        // The event carries no copy of the body - the comment row is the record,
        // and duplicating it here would mean an edit could make the two disagree.
        // It carries the question's id, because "when did this stop waiting on
        // somebody" is the question the trail gets asked.
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId,
            Actor = by.Name,
            Kind = EfHatchIssueEvent.Answered,
            Payload = System.Text.Json.JsonSerializer.Serialize(IssueEventPayload.Answered(question.Id, via)),
            At = now,
        });

        // The question a person's mark to split names has its answer, so the mark has done its work. Read only
        // where the question read said some ticket holds one, so an answer with no mark costs nothing more.
        if (question.SplitAsked)
        {
            var marked = await db.Issues.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.SplitAskedQuestionId == question.Id, ct);
            if (marked is not null) SplitRequests.EndAndRecord(marked, SplitRequests.Answered, by.Name, now);
        }

        if (chatOutbox is not null && links is not null)
        {
            var forChat = await db.Issues.AsNoTracking().Where(i => i.Id == issueId)
                .Select(i => new { i.ProjectId, i.Title, i.Number, ProjectKey = i.Project!.Key, IsTerminal = i.Status!.IsTerminal })
                .FirstAsync(ct);
            var level = QuestionLevels.Normalise(question.Level);
            // Read before this answer is saved, so it is not among them; it is added by hand.
            var priorAuthorKinds = await db.Comments.AsNoTracking()
                .Where(a => a.AnswersId == question.Id).Select(a => a.AuthorKind).ToListAsync(ct);
            var lookBack = Questions.IsLookBack(level, forChat.IsTerminal, [.. priorAuthorKinds, by.Kind]);
            var content = QuestionChatContent.Build(
                links, question.Id, IssueKey.Format(forChat.ProjectKey, forChat.Number), forChat.Title, question.Body,
                Questions.ReadOptions(question.Options), level, by.Name, comment.Body, lookBack);
            await chatOutbox.QueueAsync(ChatMessageKind.Question, $"comment:{question.Id}", forChat.ProjectId, content, ct);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new AnswerWritten(comment, effect);
    }

    private sealed record QuestionRow(
        long Id, string Body, string? Options, string? Level, string? OnAnswer, int? OnAnswerOption,
        long? AskedAgainId, DateTimeOffset? SettledAt, bool SplitAsked);
}
