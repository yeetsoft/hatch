using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether anybody is working a failing trunk's named fix, and since when nobody has. The one place that says so, for
/// both things <see cref="TrunkFixSweepJob"/> does about a quiet one: let an elected issue go, and tell people of any other.
/// </summary>
public static class TrunkFixWork
{
    private static readonly string[] ClaimKinds =
    [
        EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased, EfHatchIssueEvent.ClaimCleared,
        EfHatchIssueEvent.ClaimLapsed,
    ];

    /// <summary>
    /// Since when nobody has worked <paramref name="issue"/>, the fix <paramref name="row"/> names, however short a time
    /// that is; or null while it is moving.
    /// </summary>
    /// <remarks>
    /// <para>It is moving while a runner holds it or a child of it, while a person has it (assigned, or human work), once
    /// it is finished or past review, and in review while its build or its checks are still to be read or it is clean and
    /// only waits to be merged. None of those needs a session, so that no session comes says nothing.</para>
    ///
    /// <para>Otherwise it counts from the later of when it was named and the last claim taken or let go on it or a child.
    /// The claim events say when a session ended: releasing a claim clears the issue's own heartbeat. A fix named before
    /// the name's time was kept counts from when the trunk began failing, else from the sha's first sighting.</para>
    /// </remarks>
    public static async Task<DateTimeOffset?> QuietSinceAsync(
        HatchContext db, IActorDirectory actors, IssueClaims claims, EfHatchTrunkBuild row, EfHatchIssue issue, DateTimeOffset now, CancellationToken ct)
    {
        if (issue.AssigneePersonId is not null) return null;

        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        if (tree.EffectiveHumanWork(issue.Id).Human || await MovesOnItsOwnAsync(db, tree, issue, ct)) return null;

        var family = await db.Issues.AsNoTracking().Where(i => i.ParentId == issue.Id).Select(i => i.Id).ToListAsync(ct);
        family.Add(issue.Id);
        if (await db.Issues.AsNoTracking().Where(i => family.Contains(i.Id)).AnyAsync(claims.Live(now), ct)) return null;

        var claimed = await db.IssueEvents.AsNoTracking()
            .Where(e => family.Contains(e.IssueId) && ClaimKinds.Contains(e.Kind))
            .MaxAsync(e => (DateTimeOffset?)e.At, ct);

        var since = row.FixNamedAt ?? row.FailingSince ?? row.ShaSince;
        if (claimed > since) since = claimed.Value;
        // A runner that died without letting go leaves its last heartbeat behind.
        if (issue.ClaimHeartbeatAt > since) since = issue.ClaimHeartbeatAt.Value;
        return since;
    }

    /// <summary>Whether the issue goes on without a session: finished, past review, or in review with nothing for one to do yet.</summary>
    private static async Task<bool> MovesOnItsOwnAsync(HatchContext db, PriorityTree tree, EfHatchIssue issue, CancellationToken ct)
    {
        var board = Columns.Board(tree.Statuses);
        var at = board.FindIndex(s => s.Id == issue.StatusId);
        if (at < 0 || board[at].IsTerminal) return true;
        if (Columns.AwaitingReview(board) is not { } review) return false;

        var reviewAt = board.FindIndex(s => s.Id == review.Id);
        if (at != reviewAt) return at > reviewAt;

        var judged = await db.Issues.AsNoTracking()
            .Include(i => i.Project).ThenInclude(p => p!.Repositories)
            .SingleAsync(i => i.Id == issue.Id, ct);
        var merges = await db.MergeChecks.AsNoTracking().Where(m => m.IssueId == issue.Id).OrderBy(m => m.Canonical).ToListAsync(ct);
        var builds = await db.BuildChecks.AsNoTracking().Where(b => b.IssueId == issue.Id).OrderBy(b => b.Canonical).ToListAsync(ct);
        return ReviewWork.Judge(judged, merges, builds).Reason
            is ReviewReasons.Unchecked or ReviewReasons.BuildUnread or ReviewReasons.BuildRunning or ReviewReasons.Clean;
    }
}
