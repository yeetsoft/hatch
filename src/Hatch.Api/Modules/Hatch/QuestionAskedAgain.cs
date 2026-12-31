using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where a question set aside is asked now (<see cref="EfHatchComment.AskedAgainId"/>), and the one sentence that
/// says so. The newer question's ticket is named only to a reader who may see it.
/// </summary>
internal static class QuestionAskedAgain
{
    /// <summary>What a refused write is told, with <paramref name="key"/> null where the reader may not see the ticket.</summary>
    public static string Sentence(string? key) =>
        key is null ? "Asked again on another ticket" : $"Not decided now. Asked again on {key}";

    /// <summary>
    /// For each newer question named, the ticket it is on as this context's reader sees it. One entry for every id
    /// given, with a null key where the ticket is hidden. Sends nothing where no id is given.
    /// </summary>
    public static async Task<Dictionary<long, AskedAgainDto>> ReadAsync(
        HatchContext db, IEnumerable<long?> newerIds, CancellationToken ct)
    {
        var ids = newerIds.OfType<long>().Distinct().ToList();
        if (ids.Count == 0) return [];

        // The newer question's ticket is read past the filters, and its key is read through them.
        var on = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.IssueId })
            .ToDictionaryAsync(c => c.Id, c => c.IssueId, ct);

        var issueIds = on.Values.Distinct().ToList();
        var keys = await db.Issues.AsNoTracking()
            .Where(i => issueIds.Contains(i.Id))
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
            .ToDictionaryAsync(i => i.Id, i => IssueKey.Format(i.ProjectKey, i.Number), ct);

        return ids.ToDictionary(
            id => id,
            id => new AskedAgainDto(on.TryGetValue(id, out var issueId) ? keys.GetValueOrDefault(issueId) : null));
    }

    /// <summary>
    /// Where the question <paramref name="questionId"/> on <paramref name="issueId"/> is asked now, or null where it
    /// was not set aside.
    /// </summary>
    /// <param name="sees">
    /// Whether the reader sees a project, for a caller with no request behind it, whose context hides nothing: a press
    /// in chat. Null leaves it to the context's own filters.
    /// </param>
    public static async Task<AskedAgainDto?> ForAsync(
        HatchContext db, long issueId, long questionId, CancellationToken ct, Func<int, Task<bool>>? sees = null)
    {
        var newer = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(c => c.Id == questionId && c.IssueId == issueId)
            .Select(c => c.AskedAgainId)
            .FirstOrDefaultAsync(ct);
        if (newer is not { } id) return null;

        if (sees is not null)
        {
            var projectId = await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Where(c => c.Id == id)
                .Select(c => (int?)c.Issue!.ProjectId)
                .FirstOrDefaultAsync(ct);
            if (projectId is not { } there || !await sees(there)) return new AskedAgainDto(null);
        }

        return (await ReadAsync(db, [id], ct))[id];
    }
}
