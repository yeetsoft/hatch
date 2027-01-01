using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The end of a person's mark to split a ticket - see <see cref="EfHatchIssue.SplitAskedAt"/>. Every write that
/// ends it goes through <see cref="End(EfHatchIssue, string, string, DateTimeOffset)"/>, so the event and the
/// cleared fields cannot come apart.
/// </summary>
/// <remarks>
/// <see cref="End"/> and the moves are pure: no query, so a ticket that holds no mark costs nothing at a site that
/// calls it. Only <see cref="EndInColumnAsync"/> reads. The caller saves, so the mark ends in the same save as what
/// ended it.
/// </remarks>
internal static class SplitRequests
{
    /// <summary>The most of a question's first line <see cref="Waiting"/> says.</summary>
    public const int WaitingLineLimit = 200;

    /// <summary>
    /// What a marked ticket is waiting to be split at: the one sentence the queue, the issue, the review read and
    /// the train reads say. The question's first line, clipped; without it where the question is gone.
    /// </summary>
    public static string Waiting(string? question)
    {
        var line = Questions.FirstLine(question ?? "");
        if (line.Length > WaitingLineLimit)
            line = line[..(char.IsHighSurrogate(line[WaitingLineLimit - 1]) ? WaitingLineLimit - 1 : WaitingLineLimit)];

        return line.Length == 0 ? "waiting to be split" : $"waiting to be split at: {line}";
    }

    /// <summary>What a marked ticket answers where no board row splits it.</summary>
    public static string NoRow(string key) =>
        $"{key} is marked to be split, and no row splits here - add one on the Playbooks page, or take the request back";

    /// <summary>What a route that would move a marked ticket answers instead.</summary>
    public static string NothingElseMoves(string key) => $"{key} is marked to be split, so nothing else moves it";

    /// <summary>The person took the mark back.</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>A split was made of the ticket.</summary>
    public const string Split = "split";

    /// <summary>The question the mark names was answered.</summary>
    public const string Answered = "answered";

    /// <summary>The ticket gained a child.</summary>
    public const string Child = "child";

    /// <summary>The ticket was finished.</summary>
    public const string Finished = "finished";

    /// <summary>The ticket was set aside.</summary>
    public const string Deferred = "deferred";

    /// <summary>The ticket was parked.</summary>
    public const string Parked = "parked";

    /// <summary>
    /// The words of each question a mark names, by the question's id. One read, and none where no id is given,
    /// so a read of tickets that are not marked costs no statement for it.
    /// </summary>
    public static async Task<Dictionary<long, string>> TextsAsync(
        HatchContext db, IReadOnlyCollection<long> questionIds, CancellationToken ct) =>
        questionIds.Count == 0
            ? []
            : await db.Comments.AsNoTracking()
                .Where(c => questionIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Body })
                .ToDictionaryAsync(c => c.Id, c => c.Body, ct);

    /// <summary>
    /// Clears the mark on <paramref name="issue"/> and returns the <c>split_unasked</c> event for the caller to
    /// add, or null, changing nothing, where the issue holds no mark.
    /// </summary>
    public static EfHatchIssueEvent? End(EfHatchIssue issue, string reason, string actor, DateTimeOffset now)
    {
        if (issue.SplitAskedAt is null) return null;

        issue.SplitAskedAt = null;
        issue.SplitAskedQuestionId = null;
        issue.SplitAskedQuestion = null;
        return IssueMoves.Event(actor, EfHatchIssueEvent.SplitUnasked, new { reason }, now);
    }

    /// <summary>
    /// The ending a move to <paramref name="to"/> makes: <c>finished</c> into a terminal column, <c>deferred</c>
    /// into a deferred one, and nothing, null, into any other.
    /// </summary>
    public static EfHatchIssueEvent? EndForMove(EfHatchIssue issue, EfHatchStatus to, string actor, DateTimeOffset now) =>
        to.IsDeferred ? End(issue, Deferred, actor, now)
        : to.IsTerminal ? End(issue, Finished, actor, now)
        : null;

    /// <summary>
    /// The same for a column that has just been ticked terminal or deferred: every marked ticket standing in it is
    /// ended. Does nothing when the column already held one of the two flags (<paramref name="wasLanded"/>, read before
    /// either flag changed) or holds neither now. Called after both flags are set; the caller's save carries it.
    /// </summary>
    public static async Task EndInColumnAsync(
        HatchContext db, EfHatchStatus column, bool wasLanded, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (wasLanded || !TodoReturns.IsLanded(column)) return;

        // The column is every project's, and a caller who cannot see one must not leave its tickets marked.
        var id = column.Id;
        var marked = await db.Issues.IgnoreQueryFilters()
            .Where(i => i.StatusId == id && i.SplitAskedAt != null)
            .ToListAsync(ct);
        foreach (var issue in marked) EndForMoveAndRecord(issue, column, actor, now);
    }

    /// <summary>
    /// Ends the mark and adds the event to <paramref name="issue"/> where there was one. For the sites that
    /// already hold the issue and add its events as they go.
    /// </summary>
    public static void EndAndRecord(EfHatchIssue issue, string reason, string actor, DateTimeOffset now)
    {
        if (End(issue, reason, actor, now) is { } ended) issue.Events.Add(ended);
    }

    /// <inheritdoc cref="EndForMove"/>
    public static void EndForMoveAndRecord(EfHatchIssue issue, EfHatchStatus to, string actor, DateTimeOffset now)
    {
        if (EndForMove(issue, to, actor, now) is { } ended) issue.Events.Add(ended);
    }
}
