using System.Text.Json;
using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether work under a story or bug has started - the fact that locks its one-PR
/// setting (<see cref="IssueOnePrController"/>) and that decides which stories and bugs
/// the project's default must stop moving (<see cref="ProjectsController.PutLanding"/>).
/// </summary>
/// <remarks>
/// "Started" is a descendant standing in the implementation column or any
/// column to its right, a terminal one included; a shelved descendant has not
/// started, and nothing has on a board with no implementation column. Measured
/// off the board, the way every landmark is (<see cref="Columns"/>). Work begun
/// on one branch cannot be moved onto the other, so a story's or bug's setting - its own,
/// or the project's it reads - must not change under it. <see cref="ReturnToInherit"/>
/// is the one place an override goes back to inheriting, with its trail.
/// </remarks>
public static class OnePrLock
{
    /// <summary>
    /// The first descendant of the story that has started, as <c>AER-6 is in
    /// "In Progress"</c>, or null while none has.
    /// </summary>
    public static async Task<string?> FirstStartedAsync(HatchContext db, EfHatchIssue story, CancellationToken ct)
    {
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        if (Columns.Implementation(statuses) is not { } implementation) return null;

        var board = Columns.Board(statuses);
        var from = board.FindIndex(s => s.Id == implementation.Id);

        var ids = await Rollup.DescendantIdsAsync(db, story.Id, ct);
        if (ids.Count == 0) return null;

        var rows = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => new { ProjectKey = i.Project!.Key, i.Number, i.StatusId })
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            var at = board.FindIndex(s => s.Id == row.StatusId);
            if (at >= from && at >= 0) return $"{IssueKey.Format(row.ProjectKey, row.Number)} is in \"{board[at].Name}\"";
        }

        return null;
    }

    /// <summary>
    /// How many <c>task</c> children of the given stories or bugs stand in a
    /// different project from their parent. A task in another project cannot
    /// share its story's branch, so any one-PR setting that reads true must not
    /// stand over one. Read past the caller's project scope and without
    /// tracking, so a project the caller cannot see still counts - and only the
    /// count is ever reported, never the hidden task's key.
    /// </summary>
    /// <param name="exceptProjectId">
    /// A project whose tasks do not count - the one a story is about to move into,
    /// where its tasks stop being across a line.
    /// </param>
    /// <param name="movingIds">
    /// Given when the stories are about to move into <paramref name="exceptProjectId"/>:
    /// the issues moving with them. Then the question is where each task will stand
    /// against where the story will, not where they stand now, so a task counts
    /// when it is not moving and not already in that project - which takes in one
    /// left behind in the story's old project.
    /// </param>
    public static async Task<int> CrossProjectTaskCountAsync(
        HatchContext db, IReadOnlyCollection<long> storyIds, CancellationToken ct,
        int? exceptProjectId = null, IReadOnlyCollection<long>? movingIds = null)
    {
        if (storyIds.Count == 0) return 0;

        var tasks = db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(i => i.Type == "task" && i.ParentId != null && storyIds.Contains(i.ParentId.Value));

        return movingIds is null
            ? await tasks.Where(i => i.ProjectId != i.Parent!.ProjectId && i.ProjectId != exceptProjectId).CountAsync(ct)
            : await tasks.Where(i => !movingIds.Contains(i.Id) && i.ProjectId != exceptProjectId).CountAsync(ct);
    }

    /// <summary>
    /// The refusal for a one-PR setting that would read true over tasks in
    /// another project; <paramref name="what"/> names the story or the project.
    /// </summary>
    public static string CrossProjectRefusal(string what, int count) =>
        $"{what} has {count} {(count == 1 ? "task" : "tasks")} in another project, so its tasks cannot share one pull request - " +
        "move them or turn one-PR off first";

    /// <summary>
    /// The stories of a project that have started work and carry no setting of
    /// their own - the ones that read the project's default, and so the ones a
    /// change to it would move under their tasks. Tracked, with their trail, for
    /// the caller to write on.
    /// </summary>
    public static async Task<List<EfHatchIssue>> StartedInheritingAsync(HatchContext db, int projectId, CancellationToken ct)
    {
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        if (Columns.Implementation(statuses) is not { } implementation) return [];

        var board = Columns.Board(statuses);
        var from = board.FindIndex(s => s.Id == implementation.Id);

        var rows = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == projectId)
            .Select(i => new { i.Id, i.ParentId, i.Type, i.StatusId, i.OnePullRequest })
            .ToListAsync(ct);

        var children = rows.Where(r => r.ParentId != null).GroupBy(r => r.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        var started = rows.ToDictionary(r => r.Id, r => board.FindIndex(s => s.Id == r.StatusId) is var at && at >= 0 && at >= from);

        bool Started(long storyId)
        {
            var seen = new HashSet<long> { storyId };
            var stack = new Stack<long>([storyId]);
            while (stack.Count > 0)
                foreach (var child in children.GetValueOrDefault(stack.Pop(), []))
                {
                    if (!seen.Add(child.Id)) continue;
                    if (started[child.Id]) return true;
                    stack.Push(child.Id);
                }

            return false;
        }

        var ids = rows.Where(r => r.Type is "story" or "bug" && r.OnePullRequest is null && Started(r.Id)).Select(r => r.Id).ToList();
        if (ids.Count == 0) return [];

        return await db.Issues.Include(i => i.Events).Where(i => ids.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync(ct);
    }

    /// <summary>
    /// Returns each story's override to inherit, writing a <c>one_pr_changed</c> event
    /// (<c>from</c>, <c>to: inherit</c>, <paramref name="fixedBecause"/>) on its trail
    /// and stamping <see cref="EfHatchIssue.UpdatedAt"/>. The stories must be tracked,
    /// with their events, as <see cref="OverriddenAndUnstartedAsync"/> returns them.
    /// </summary>
    public static void ReturnToInherit(IEnumerable<EfHatchIssue> stories, string actor, DateTimeOffset now, string fixedBecause)
    {
        foreach (var story in stories)
        {
            story.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.OnePrChanged,
                Payload = JsonSerializer.Serialize(new
                {
                    from = IssueOnePrController.Name(story.OnePullRequest),
                    to = IssueOnePrController.Name(null),
                    fixedBecause,
                }),
                At = now,
            });
            story.OnePullRequest = null;
            story.UpdatedAt = now;
        }
    }

    /// <summary>
    /// The stories and bugs among <paramref name="moving"/> that carry an override
    /// and have no started work under them - the ones a move into an
    /// <see cref="OnePullRequestPolicies.Enforced"/> project returns to inherit.
    /// Worked out in memory, off the statuses the same edit has already staged, and
    /// over the moving set alone: a descendant left behind
    /// (<c>moveDescendants: false</c>) stays in another project, where the move's own
    /// refusal decides whether the story may go, so it does not hold the override. Started is the lock's own test
    /// (<see cref="Columns.AtOrPastImplementation"/>), as in
    /// <see cref="OverriddenAndUnstartedAsync"/>.
    /// </summary>
    public static List<EfHatchIssue> OverriddenAndUnstartedAmong(IReadOnlyList<EfHatchIssue> moving, List<EfHatchStatus> statuses)
    {
        var children = moving.Where(m => m.ParentId != null).GroupBy(m => m.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        bool Started(EfHatchIssue story)
        {
            var seen = new HashSet<long> { story.Id };
            var stack = new Stack<long>([story.Id]);
            while (stack.Count > 0)
                foreach (var child in children.GetValueOrDefault(stack.Pop(), []))
                {
                    if (!seen.Add(child.Id)) continue;
                    if (Columns.AtOrPastImplementation(statuses, child.StatusId)) return true;
                    stack.Push(child.Id);
                }

            return false;
        }

        return moving.Where(m => m.Type is "story" or "bug" && m.OnePullRequest is not null && !Started(m)).ToList();
    }

    /// <summary>
    /// The stories and bugs of a project that carry an override
    /// (<see cref="EfHatchIssue.OnePullRequest"/> is not null) and have no started
    /// work - the ones a tightening to <see cref="OnePullRequestPolicies.Enforced"/>
    /// returns to inherit. Tracked, with their trail, for the caller to write on.
    /// </summary>
    public static async Task<List<EfHatchIssue>> OverriddenAndUnstartedAsync(HatchContext db, int projectId, CancellationToken ct)
    {
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        if (Columns.Implementation(statuses) is not { } implementation) return [];

        var board = Columns.Board(statuses);
        var from = board.FindIndex(s => s.Id == implementation.Id);

        var rows = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == projectId)
            .Select(i => new { i.Id, i.ParentId, i.Type, i.StatusId, i.OnePullRequest })
            .ToListAsync(ct);

        var children = rows.Where(r => r.ParentId != null).GroupBy(r => r.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        var started = rows.ToDictionary(r => r.Id, r => board.FindIndex(s => s.Id == r.StatusId) is var at && at >= 0 && at >= from);

        bool Started(long storyId)
        {
            var seen = new HashSet<long> { storyId };
            var stack = new Stack<long>([storyId]);
            while (stack.Count > 0)
                foreach (var child in children.GetValueOrDefault(stack.Pop(), []))
                {
                    if (!seen.Add(child.Id)) continue;
                    if (started[child.Id]) return true;
                    stack.Push(child.Id);
                }

            return false;
        }

        var ids = rows.Where(r => r.Type is "story" or "bug" && r.OnePullRequest is not null && !Started(r.Id)).Select(r => r.Id).ToList();
        if (ids.Count == 0) return [];

        return await db.Issues.Include(i => i.Events).Where(i => ids.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync(ct);
    }
}
