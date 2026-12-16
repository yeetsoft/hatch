namespace Hatch.Contracts;

/// <summary>
/// Which branch an issue's recorded pull request is on. The one place the rule
/// is written, so the review poll, the merges column, the attention list and the
/// issue's own sentences all name the branch that is actually checked.
/// A contribution's head branch belongs to the pull request the contribution
/// came in with; once the issue records another pull request, that branch is
/// not the one under review and only a branch a runner read off the forge is.
/// </summary>
public static class RecordedBranches
{
    /// <summary>Whether two pull request urls name the same pull request: blank is never the same, and case and a trailing slash do not tell them apart.</summary>
    public static bool SamePullRequest(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(a.Trim().TrimEnd('/'), b.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The contribution's pull request while it is the one recorded, else null: a replacement is a runner's, not the contributor's.</summary>
    public static string? OwnPullRequest(string? recordedUrl, string? contributionUrl) =>
        string.IsNullOrWhiteSpace(recordedUrl) || SamePullRequest(recordedUrl, contributionUrl) ? contributionUrl : null;

    /// <summary>
    /// The branch the recorded pull request is on. The contribution's branch
    /// counts when it has one and the issue records no pull request or records
    /// the contribution's own. Otherwise the branch a runner read off the forge,
    /// or null before one has - never the contribution's.
    /// </summary>
    public static string? Of(string? recordedUrl, string? contributionUrl, string? contributionBranch, string? readBranch)
    {
        if (contributionBranch is { Length: > 0 }
            && (string.IsNullOrWhiteSpace(recordedUrl) || SamePullRequest(recordedUrl, contributionUrl)))
            return contributionBranch;
        return readBranch is { Length: > 0 } ? readBranch : null;
    }
}
