using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a reported merge tells the board about every other branch on the same
/// trunk. A runner's merge check says whether a branch holds the trunk as the
/// runner last read it; once a merge lands, the board knows for certain that
/// every other branch is behind, and the runner's next poll is up to a
/// minute away. Marking those checks at once lets the merge train read the
/// next ticket as behind the trunk on its very next tick, instead of merging
/// it from a check older than the trunk.
/// </summary>
public static class MergedTrunk
{
    /// <summary>A pull request's address ends in <c>/pull/&lt;n&gt;</c>; the rest is the repository.</summary>
    private static readonly Regex PullSuffix = new(
        @"/pulls?/\d+/?$", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Stages <see cref="EfHatchMergeCheck.HoldsTrunk"/> false on every other
    /// clean check that held a trunk the merged issue's own clean checks name.
    /// Nothing else on a row changes - not the trunk sha, the branch sha or the
    /// time - so the runner still sees the trunk differ and reads the branch
    /// again, and the board still says the trunk moved. No event is written:
    /// those are for a change of verdict, and this is none. Saved by the
    /// caller, with the merge's own status change.
    /// </summary>
    /// <remarks>
    /// A project that binds several repositories marks only the one the pull
    /// request is on, where the url says which; where it names none the merged
    /// issue's checks do. The merged issue's own checks are read through the
    /// caller's filters, since the caller can see the issue. The sibling read has
    /// the query filter off: a caller scoped to one
    /// project must still mark every project that binds the repository.
    /// </remarks>
    public static async Task MarkBehindAsync(
        HatchContext db, EfHatchIssue merged, string? pullRequestUrl, CancellationToken ct)
    {
        var moved = await db.MergeChecks.AsNoTracking()
            .Where(m => m.IssueId == merged.Id && m.Verdict == MergeVerdicts.Clean)
            .Select(m => new { m.Canonical, m.Trunk })
            .Distinct()
            .ToListAsync(ct);
        if (moved.Count == 0) return;

        if (RepositoryOf(pullRequestUrl) is { } canonical && moved.Any(m => m.Canonical == canonical))
            moved = moved.Where(m => m.Canonical == canonical).ToList();

        foreach (var pair in moved)
        {
            var behind = await db.MergeChecks.IgnoreQueryFilters()
                .Where(m => m.IssueId != merged.Id && m.Canonical == pair.Canonical && m.Trunk == pair.Trunk
                    && m.Verdict == MergeVerdicts.Clean && m.HoldsTrunk == true)
                .ToListAsync(ct);
            foreach (var check in behind) check.HoldsTrunk = false;
        }
    }

    /// <summary>The canonical form of the repository a pull request's url is on, or null where it names none.</summary>
    private static string? RepositoryOf(string? pullRequestUrl)
    {
        if (string.IsNullOrWhiteSpace(pullRequestUrl)) return null;
        var (canonical, _) = RemoteIdentity.Canonical(PullSuffix.Replace(pullRequestUrl.Trim(), ""));
        return canonical;
    }
}
