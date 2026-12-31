using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The issue elected to carry a trunk's fix, and whether it stands in the review column.</summary>
public sealed record TrunkFixElected(EfHatchIssue Issue, bool InReview);

/// <summary>
/// Picks the issue already in flight that carries a failing trunk's fix, so
/// that no bug is filed beside it. It holds the candidate rule and nothing
/// else: naming the issue, the comment and the event are the caller's.
/// </summary>
/// <remarks>
/// A candidate is a pre-approved story, bug or task, or a work ticket with no children, in the winner project that
/// a runner will work anyway: in the review column where the review judge says
/// a session is coming (a conflict or a failed build), or in a code column,
/// where its own pull request is the fix once it merges. Review rows come
/// first, then code columns left to right, and inside a column rank order.
/// </remarks>
public static class TrunkFixElection
{
    /// <summary>The issue that carries the fix for a failing trunk in <paramref name="projectId"/>, or null where none stands.</summary>
    public static async Task<TrunkFixElected?> ElectAsync(
        HatchContext db, IActorDirectory actors, int projectId, DateTimeOffset now, CancellationToken ct)
    {
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var board = Columns.Board(tree.Statuses);
        if (Columns.AwaitingReview(board) is not { } review) return null;

        // Board order: the review column first, then the code columns left
        // to right, from where code is written up to, not including, review.
        var reviewAt = board.FindIndex(s => s.Id == review.Id);
        var codeAt = Columns.Implementation(board) is { } implementation ? board.FindIndex(s => s.Id == implementation.Id) : -1;
        var lanes = new List<int> { review.Id };
        if (codeAt >= 0 && codeAt < reviewAt)
            lanes.AddRange(board.Skip(codeAt).Take(reviewAt - codeAt).Where(s => !s.IsTerminal).Select(s => s.Id));

        var candidates = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == projectId
                && lanes.Contains(i.StatusId)
                && (i.Type == "story" || i.Type == "bug" || i.Type == "task" || i.Type == "work")
                && !i.Held
                && i.AssigneePersonId == null)
            .Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .ToListAsync(ct);

        var today = Dispatch.DayNumber(now, 0);
        var ordered = candidates
            .OrderBy(i => lanes.IndexOf(i.StatusId)).ThenBy(i => i.Rank).ThenBy(i => i.Id)
            .Where(i => !Dispatch.IsWaiting(i, today, 0) && !Stopgap.Holds(i) && Passes(tree, i))
            .ToList();
        if (ordered.Count == 0) return null;

        var reviewIds = ordered.Where(i => i.StatusId == review.Id).Select(i => i.Id).ToList();
        var merges = (await db.MergeChecks.AsNoTracking().Where(m => reviewIds.Contains(m.IssueId)).OrderBy(m => m.Canonical).ToListAsync(ct))
            .GroupBy(m => m.IssueId).ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchMergeCheck>)g.ToList());
        var builds = (await db.BuildChecks.AsNoTracking().Where(b => reviewIds.Contains(b.IssueId)).OrderBy(b => b.Canonical).ToListAsync(ct))
            .GroupBy(b => b.IssueId).ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchBuildCheck>)g.ToList());

        foreach (var issue in ordered)
        {
            if (issue.StatusId != review.Id) return new TrunkFixElected(issue, false);

            // A session is dispatched for a conflict or a failed build, so the
            // fix rides it. A row folded for any other reason is left alone.
            var judged = ReviewWork.Judge(
                issue,
                merges.TryGetValue(issue.Id, out var m) ? m : [],
                builds.TryGetValue(issue.Id, out var b) ? b : []);
            if (judged.Fold is null) return new TrunkFixElected(issue, true);
        }

        return null;
    }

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
