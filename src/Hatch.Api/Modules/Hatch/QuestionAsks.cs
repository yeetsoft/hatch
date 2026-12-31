using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one write that asks a question on a ticket: the question and its <c>asked</c> event. The comments route
/// makes it for a person's or a key's request, and the part's <see cref="AskQuestion"/> for a person's press, so
/// the two cannot come to ask differently.
/// </summary>
internal static class QuestionAsks
{
    /// <summary>
    /// Stages the question and its event on <paramref name="db"/> and returns the question. Nothing is saved: the
    /// caller saves, and then has the question's id for its chat message.
    /// </summary>
    /// <param name="options">The options as <see cref="Questions.WriteOptions"/> keeps them, or null.</param>
    /// <param name="reason">Why the question is a person's, one of <see cref="QuestionReasons"/>, or null for none given.</param>
    /// <param name="level">The question's level, or null to leave it unset, which reads as the strictest.</param>
    public static EfHatchComment Stage(
        HatchContext db, long issueId, string author, string? authorKind, string body, string? options, string? undo,
        string? reason, string? level, DateTimeOffset now)
    {
        var question = new EfHatchComment
        {
            IssueId = issueId,
            Author = author,
            AuthorKind = authorKind,
            Body = body,
            Kind = EfHatchComment.Question,
            Options = options,
            Undo = undo,
            Reason = reason,
            Level = level,
            CreatedAt = now,
        };
        db.Comments.Add(question);

        // The event carries no copy of the body: the comment row is the record.
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId,
            Actor = author,
            Kind = EfHatchIssueEvent.Asked,
            At = now,
        });

        return question;
    }

    /// <summary>The bodies of the ticket's questions nobody has answered yet, read past the query filters.</summary>
    public static async Task<List<string>> OpenBodiesAsync(HatchContext db, long issueId, CancellationToken ct)
    {
        var comments = db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking();
        return await comments
            .Where(c => c.IssueId == issueId && c.Kind == EfHatchComment.Question)
            .StillOpen(comments)
            .Select(c => c.Body)
            .ToListAsync(ct);
    }

    /// <summary>When the ticket's open questions were asked, oldest first.</summary>
    public static async Task<List<DateTimeOffset>> OpenAskedAtAsync(HatchContext db, long issueId, CancellationToken ct)
    {
        var comments = db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking();
        return await comments
            .Where(c => c.IssueId == issueId && c.Kind == EfHatchComment.Question)
            .StillOpen(comments)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => c.CreatedAt)
            .ToListAsync(ct);
    }
}
