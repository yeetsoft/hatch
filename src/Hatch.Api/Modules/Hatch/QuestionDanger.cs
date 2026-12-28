using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which of a set of issues is dangerous: itself, or an ancestor, carries a reason - see
/// <see cref="EfHatchIssue.Dangerous"/>. Shared by <see cref="QuestionSettleJob"/> and
/// <see cref="Questions.ProjectAsync"/>, so the sweep and a question's own read can never disagree
/// about which one is dangerous.
/// </summary>
/// <remarks>
/// A level of parents read per statement, not a walk per issue, so a house-wide sweep costs one
/// query a level deep rather than one per question. Stops at a loop: a parent already loaded is
/// never asked for again.
/// </remarks>
public static class QuestionDanger
{
    /// <summary>
    /// The ids among <paramref name="issueIds"/> that are dangerous. The first level is read
    /// through the caller's own scope - every one of <paramref name="issueIds"/> is already
    /// something the caller may see - but every level above it is read with
    /// <c>IgnoreQueryFilters().BoardsOnly()</c>, so an ancestor in a project the caller cannot
    /// see still counts: a question's own read and the sweep must come to the same answer.
    /// </summary>
    public static async Task<HashSet<long>> AmongAsync(HatchContext db, IReadOnlyCollection<long> issueIds, CancellationToken ct)
    {
        var parent = new Dictionary<long, long?>();
        var flagged = new HashSet<long>();
        var wanted = issueIds.Distinct().ToList();
        var first = true;

        while (wanted.Count > 0)
        {
            var level = wanted;
            var query = first ? db.Issues.AsNoTracking() : db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking();
            var read = await query
                .Where(i => level.Contains(i.Id))
                .Select(i => new { i.Id, i.ParentId, i.Dangerous })
                .ToListAsync(ct);
            first = false;

            foreach (var r in read)
            {
                parent[r.Id] = r.ParentId;
                if (!string.IsNullOrEmpty(r.Dangerous)) flagged.Add(r.Id);
            }

            wanted = read
                .Where(r => r.ParentId is { } p && !parent.ContainsKey(p))
                .Select(r => r.ParentId!.Value)
                .Distinct()
                .ToList();
        }

        var dangerous = new HashSet<long>();
        foreach (var id in issueIds)
        {
            var at = (long?)id;
            var walked = new HashSet<long>();
            while (at is { } cur && walked.Add(cur))
            {
                if (flagged.Contains(cur))
                {
                    dangerous.Add(id);
                    break;
                }

                at = parent.GetValueOrDefault(cur);
            }
        }

        return dangerous;
    }
}
