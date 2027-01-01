using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How many decisions each project with a decisions limit owes a person: a
/// question waiting on an answer counts one, and so does a pull request waiting
/// on an approver. Neither counts where its issue is parked
/// (<see cref="PriorityTree.IsParked"/>): it waits on nobody until it comes back.
/// The one place that says so, as <see cref="Questions"/> is for what a question
/// is, so the board and the settings list cannot come to different counts.
/// </summary>
/// <remarks>
/// The count is the house's, never the reader's: it reads past every query
/// filter, boards only, and a caller narrows what it shows to what its reader
/// sees. It reads nothing but the projects when none has a limit.
/// </remarks>
public static class DecisionsOwed
{
    /// <summary>What one limited project owes.</summary>
    /// <param name="ProjectKey">The project's key.</param>
    /// <param name="Limit">The project's decisions limit.</param>
    /// <param name="Questions">The issue key of each waiting question, one entry per question.</param>
    /// <param name="PullRequests">The issue key of each pull request waiting on an approver.</param>
    public sealed record ProjectDecisions(string ProjectKey, int Limit, IReadOnlyList<string> Questions, IReadOnlyList<string> PullRequests)
    {
        /// <summary>Questions and pull requests together.</summary>
        public int Owed => Questions.Count + PullRequests.Count;

        /// <summary>Whether the project owes as many as its limit allows, or more.</summary>
        public bool AtLimit => Owed >= Limit;

        public WipProjectDto ToDto() => new(ProjectKey, Owed, Limit, Questions, PullRequests);
    }

    /// <summary>
    /// What every project with a limit owes, by project id. Empty, with no
    /// further read, where no project has a limit.
    /// </summary>
    /// <param name="tree">A tree read over every project, as <see cref="PriorityTree.ForReaderAsync"/> builds it, or <see cref="PriorityTree.ForAsync"/> with filters ignored as the scan does: the count uses only its statuses, waiting-on, pre-approval, children and what is parked, and those are the same in both.</param>
    /// <param name="limitsFromTree">
    /// Take the limits from the tree, which carries those of every project that has
    /// an issue, rather than from the projects table: no statement of its own. A
    /// project with no issue owes nothing and holds nothing, so only a caller that
    /// lists every limited project - the board, the settings - leaves it false. The
    /// move gate and the dispatcher's scan, which read inside a request's budget of
    /// one <c>Projects</c> statement, pass true.
    /// </param>
    public static async Task<Dictionary<int, ProjectDecisions>> ReadAsync(
        HatchContext db, PriorityTree tree, CancellationToken ct, bool limitsFromTree = false)
    {
        var limited = limitsFromTree && tree.DecisionsLimits is { } fromTree
            ? fromTree.Select(p => new { Id = p.Key, p.Value.Key, p.Value.Limit }).ToList()
            : await db.Projects.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Where(p => p.DecisionsLimit != null)
                .Select(p => new { p.Id, p.Key, Limit = p.DecisionsLimit!.Value })
                .ToListAsync(ct);
        if (limited.Count == 0) return [];

        var ids = limited.Select(p => p.Id).ToList();
        var questions = ids.ToDictionary(id => id, _ => new List<string>());
        var pullRequests = ids.ToDictionary(id => id, _ => new List<string>());

        var waiting = await (await Questions.WaitingAsync(db, ct, ignoreFilters: true))
            .NotForSplit()
            .Where(c => ids.Contains(c.Issue!.ProjectId))
            .OrderBy(c => c.Issue!.ProjectId).ThenBy(c => c.Issue!.Number).ThenBy(c => c.Id)
            .Select(c => new { c.IssueId, c.Issue!.ProjectId, ProjectKey = c.Issue.Project!.Key, c.Issue.Number })
            .ToListAsync(ct);
        foreach (var q in waiting.Where(q => !tree.IsParked(q.IssueId))) questions[q.ProjectId].Add(IssueKey.Format(q.ProjectKey, q.Number));

        foreach (var (projectId, keys) in await WaitingOnApproverAsync(db, tree, ids, ct))
            pullRequests[projectId].AddRange(keys);

        return limited.ToDictionary(p => p.Id, p => new ProjectDecisions(p.Key, p.Limit, questions[p.Id], pullRequests[p.Id]));
    }

    /// <summary>One issue in the review column, as the count needs it.</summary>
    private sealed record ReviewRow
    {
        public long Id { get; init; }
        public int ProjectId { get; init; }
        public string ProjectKey { get; init; } = "";
        public int Number { get; init; }
        public string? NoCode { get; init; }
        public string? WaitingPrTitle { get; init; }
        public string? PullRequestUrl { get; init; }
        public string? PullRequestHeadBranch { get; init; }
        public List<EfHatchProjectRepository> Repositories { get; init; } = [];

        /// <summary>The branch the recorded pull request is on. The contribution record is not read here.</summary>
        public string? RecordedBranch => RecordedBranches.Of(PullRequestUrl, null, null, PullRequestHeadBranch);
    }

    /// <summary>
    /// The tickets in review that the review judge marks as waiting on an
    /// approver, by project, as <see cref="TrainsRead"/> judges the same rows.
    /// A ticket that rides a story's pull request, or waits on its driver to
    /// open one, waits on no approver, and nor does a parked one.
    /// </summary>
    private static async Task<Dictionary<int, List<string>>> WaitingOnApproverAsync(
        HatchContext db, PriorityTree tree, List<int> projectIds, CancellationToken ct)
    {
        var found = new Dictionary<int, List<string>>();
        var statuses = tree.Statuses;
        if (Columns.AwaitingReview(statuses) is not { } review) return found;

        var rows = await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(i => i.StatusId == review.Id && projectIds.Contains(i.ProjectId))
            .OrderBy(i => i.ProjectId).ThenBy(i => i.Number)
            .Select(i => new ReviewRow
            {
                Id = i.Id,
                ProjectId = i.ProjectId,
                ProjectKey = i.Project!.Key,
                Number = i.Number,
                NoCode = i.NoCode,
                WaitingPrTitle = i.WaitingPrTitle,
                PullRequestUrl = i.PullRequestUrl,
                PullRequestHeadBranch = i.PullRequestHeadBranch,
                Repositories = i.Project!.Repositories.ToList(),
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return found;

        var issueIds = rows.Select(i => i.Id).ToList();
        var merges = (await db.MergeChecks.IgnoreQueryFilters().AsNoTracking()
                .Where(m => issueIds.Contains(m.IssueId))
                .OrderBy(m => m.Canonical)
                .ToListAsync(ct))
            .GroupBy(m => m.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchMergeCheck>)g.ToList());
        var builds = (await db.BuildChecks.IgnoreQueryFilters().AsNoTracking()
                .Where(b => issueIds.Contains(b.IssueId))
                .OrderBy(b => b.Canonical)
                .ToListAsync(ct))
            .GroupBy(b => b.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchBuildCheck>)g.ToList());

        // Read only where some build failed, as Dispatch.OutagesAsync does.
        var failed = builds.Values.SelectMany(list => list)
            .Where(b => b.Verdict == BuildVerdicts.Failed)
            .Select(b => b.Canonical)
            .ToList();
        var outages = await TrunkOutages.ForAsync(db, failed, tree, ct);

        var advance = Columns.Advance(statuses, review) is { MergesPullRequest: true };

        foreach (var issue in rows)
        {
            if (tree.WaitingOn(issue.Id, statuses) is not null || tree.IsParked(issue.Id)) continue;
            if (WaitingPullRequest.Has(issue.WaitingPrTitle) && string.IsNullOrWhiteSpace(issue.PullRequestUrl)) continue;

            var key = IssueKey.Format(issue.ProjectKey, issue.Number);
            var judged = ReviewWork.Judge(
                issue.NoCode,
                issue.Repositories.OrderBy(r => r.SortOrder).ToList(),
                merges.GetValueOrDefault(issue.Id, []),
                builds.GetValueOrDefault(issue.Id, []),
                issue.RecordedBranch,
                tree.EffectivePreApproval(issue.Id).Level,
                new ReviewWork.Carry(
                    key, !string.IsNullOrWhiteSpace(issue.PullRequestUrl) || WaitingPullRequest.Has(issue.WaitingPrTitle),
                    tree.HasChildren(issue.Id), advance),
                outages,
                issue.Id);

            if (judged is not { WaitsOnApprover: true, DeadEnd: false }) continue;

            if (!found.TryGetValue(issue.ProjectId, out var list)) found[issue.ProjectId] = list = [];
            list.Add(key);
        }

        return found;
    }
}
