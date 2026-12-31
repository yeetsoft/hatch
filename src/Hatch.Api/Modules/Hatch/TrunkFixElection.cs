using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The issue elected to carry a trunk's fix. It always stands in the review column.</summary>
public sealed record TrunkFixElected(EfHatchIssue Issue);

/// <summary>
/// Picks the issue already in flight that carries a failing trunk's fix, so
/// that no bug is filed beside it. It holds the candidate rule and nothing
/// else: naming the issue, the comment and the event are the caller's.
/// </summary>
/// <remarks>
/// A candidate is a pre-approved story, bug or task, or a work ticket with no children, in the winner project, that
/// stands in the review column, is not stalled, and whose own build fails every check the trunk fails: a session is
/// coming to work that build, so the fix rides it. A branch that only conflicts is not a candidate, nor is a ticket
/// in a code column, whose work no runner is known to be doing. The trunk is not elected for at all once an elected
/// issue has been let go for want of a runner (<see cref="EfHatchTrunkBuild.ElectionClosed"/>). Rows come in rank
/// order.
/// </remarks>
public static class TrunkFixElection
{
    /// <summary>The issue that carries the fix for the failing trunk <paramref name="trunk"/> in <paramref name="projectId"/>, or null where none stands.</summary>
    public static async Task<TrunkFixElected?> ElectAsync(
        HatchContext db, IActorDirectory actors, int projectId, EfHatchTrunkBuild trunk, DateTimeOffset now, CancellationToken ct)
    {
        if (trunk.ElectionClosed) return null;

        var failed = EfHatchBuildCheck.ReadFailing(trunk.Failing).Select(f => f.Name).ToList();
        if (failed.Count == 0) return null;

        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var board = Columns.Board(tree.Statuses);
        if (Columns.AwaitingReview(board) is not { } review) return null;

        var candidates = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == projectId
                && i.StatusId == review.Id
                && (i.Type == "story" || i.Type == "bug" || i.Type == "task" || i.Type == "work")
                && !i.Held
                && i.StalledAt == null
                && i.AssigneePersonId == null)
            .Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .ToListAsync(ct);

        var today = Dispatch.DayNumber(now, 0);
        var ordered = candidates
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Where(i => !Dispatch.IsWaiting(i, today, 0) && !Stopgap.Holds(i) && Passes(tree, i))
            .ToList();
        if (ordered.Count == 0) return null;

        var ids = ordered.Select(i => i.Id).ToList();
        var merges = (await db.MergeChecks.AsNoTracking().Where(m => ids.Contains(m.IssueId)).OrderBy(m => m.Canonical).ToListAsync(ct))
            .GroupBy(m => m.IssueId).ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchMergeCheck>)g.ToList());
        var builds = (await db.BuildChecks.AsNoTracking().Where(b => ids.Contains(b.IssueId)).OrderBy(b => b.Canonical).ToListAsync(ct))
            .GroupBy(b => b.IssueId).ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchBuildCheck>)g.ToList());

        foreach (var issue in ordered)
        {
            var issueMerges = merges.TryGetValue(issue.Id, out var m) ? m : [];
            var issueBuilds = builds.TryGetValue(issue.Id, out var b) ? b : [];

            // A session is dispatched for a conflict or a failed build, and only
            // a failed build is the trunk's own fault to mend. A row folded for
            // any other reason, or one that only conflicts, is left alone.
            var judged = ReviewWork.Judge(issue, issueMerges, issueBuilds);
            if (judged.Fold is null && judged.Kind == WorkKinds.Build && FailsAsTheTrunkDoes(trunk.Canonical, failed, issueMerges, issueBuilds))
                return new TrunkFixElected(issue);
        }

        return null;
    }

    /// <summary>
    /// Whether the build on the branch's own tip, in the trunk's repository, failed every check the trunk fails. A
    /// build about any other sha says nothing about the branch as it stands.
    /// </summary>
    private static bool FailsAsTheTrunkDoes(
        string canonical, IReadOnlyList<string> trunkChecks, IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds) =>
        builds.Any(b => b.Canonical == canonical
            && b.Verdict == BuildVerdicts.Failed
            && merges.Any(m => m.Canonical == b.Canonical && m.Verdict == MergeVerdicts.Clean && m.BranchSha == b.Sha)
            && trunkChecks.All(c => EfHatchBuildCheck.ReadFailing(b.Failing).Any(f => f.Name == c)));

    private static bool Passes(PriorityTree tree, EfHatchIssue issue) =>
        tree.EffectivePreApproval(issue.Id).Level >= PreApprovalLevels.PreApproved
        && !tree.IsPaused(issue.Id)
        && !tree.EffectiveHumanWork(issue.Id).Human
        && tree.EffectiveDangerous(issue.Id).Reason is null
        && tree.EffectiveQuestion(issue.Id) is null
        // A task on its story's one pull request lands on the story's, not its own.
        && !(issue.Type == "task" && tree.EffectiveOnePr(issue.Id).OnePr)
        // A work ticket carries the fix as a story does, only while it has no children.
        && !(issue.Type == "work" && tree.HasChildren(issue.Id));
}
