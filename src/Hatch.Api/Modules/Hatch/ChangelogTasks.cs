using System.Globalization;
using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a task to bring a repository's changelog file current the moment a
/// parentless issue closes, in a project with a repository that elects the
/// changelog (<see cref="EfHatchProjectRepository.Changelog"/>) - so the file
/// is kept with no session reading the board.
///
/// Every write that lands a parentless issue in a terminal column asks
/// <see cref="JustClosed"/> beside its own <see cref="Columns.ClosedAt"/> line,
/// and calls <see cref="FileForAsync"/> after its own save, so the close is
/// never lost to a mint conflict here. It is not a hop: the dispatcher carries
/// nothing, and the board is the actor, the way <see cref="ReflectionCadenceJob"/>
/// is - never <see cref="IssuesController.CreateIssueAsync"/>, which resolves
/// an actor from a request that a close hop does not have.
///
/// <para>One task stands per repository. A recorded task (<see
/// cref="EfHatchChangelogTask"/>) still left of the implementation column, and
/// neither done nor shelved, will be picked up and will bring the file current
/// with every close until then, so a second is not filed. Once it has moved
/// in, the file it writes may already be stale, and the next close files
/// another. The file is regenerated whole, so one task stands for all earlier
/// history.</para>
///
/// <para>A task that waits unstarted for <see cref="StuckAfter"/> stops standing
/// in (<see cref="Stuck"/>). Whatever holds it - a hold it inherited, a person's
/// name on it, a runner that never comes - the next close files a task of its
/// own, so one stuck task never stops the file for good. The task the board
/// files is always agent work, whatever the closed issue above it says, since
/// it is the board's own bookkeeping and no person's.</para>
///
/// <para>A recorded task is never in the file (<c>GET /api/changelog/file</c>),
/// and closing one files nothing, or each task's close would file the next.</para>
/// </summary>
public static class ChangelogTasks
{
    public const string Actor = ReflectionCadenceJob.Actor;

    /// <summary>Same bound as <c>ReflectionCadenceJob</c>'s, for the same reason.</summary>
    private const int MintAttempts = 5;

    /// <summary>
    /// How long a recorded task may wait left of the implementation column
    /// before it stops standing in for later closes and stops holding the poll.
    /// An hour: past the minutes a runner normally takes to pick one up, and
    /// short enough that a stuck one costs an hour of the file, not the rest of
    /// it. A task that is only slow, waiting its turn behind other work, may get
    /// a sibling; whichever runs second finds the file current and finishes with
    /// no code.
    /// </summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromHours(1);

    /// <summary>
    /// Whether a recorded task filed at <paramref name="filedAt"/>, standing in
    /// <paramref name="statusId"/>, has waited past <see cref="StuckAfter"/>
    /// without being started: still left of the implementation column, not
    /// deferred and not terminal. A deferred task was parked by a person on
    /// purpose, so it is never stuck; one that has moved in is being worked.
    /// </summary>
    public static bool Stuck(List<EfHatchStatus> statuses, int statusId, DateTimeOffset filedAt, DateTimeOffset now) =>
        statuses.FirstOrDefault(s => s.Id == statusId) is { IsTerminal: false, IsDeferred: false }
        && !Columns.AtOrPastImplementation(statuses, statusId)
        && now - filedAt >= StuckAfter;

    /// <summary>
    /// What the task says, filled with the remote, the closed issue's key and
    /// the day it closed. Fixed text: the session that picks it up is told the
    /// whole job, and told to change nothing else.
    /// </summary>
    public const string SpecificationTemplate =
        "{1} shipped on {2}. Bring the changelog file of {0} current.\n\n" +
        "In a checkout of {0}:\n\n" +
        "1. Run `hatch changelog --file`.\n" +
        "2. Commit `.hatch/changelog.yml` alone, and push.\n" +
        "3. Open a pull request.\n\n" +
        "Change nothing else. Never edit the file by hand: the command writes it whole from the board.\n\n" +
        "If the command prints `unchanged`, the file is already current. Declare this task finished with no code.";

    /// <summary>
    /// Whether a move from <paramref name="from"/> to <paramref name="to"/>
    /// closed <paramref name="issue"/> now: parentless, of a type a changelog lists
    /// (<see cref="EfHatchIssue.InChangelog"/>, so never a screening or a shaping), into a terminal column,
    /// out of one that was not. Beside <see cref="Columns.ClosedAt"/> at every
    /// call site, which answers the same question about the date.
    /// </summary>
    public static bool JustClosed(EfHatchStatus? from, EfHatchStatus to, EfHatchIssue issue) =>
        issue.ParentId == null && EfHatchIssue.InChangelog(issue.Type) && to.IsTerminal && from?.IsTerminal != true;

    /// <summary>
    /// Files the changelog task for each closed issue, one issue at a time and
    /// one save each, so the second of two closes in one request sees the
    /// first's task and files nothing. Call it after the caller's own save.
    /// </summary>
    public static async Task FileForAsync(
        HatchContext db, IActorDirectory actors, RankService ranks, TimeProvider time, IEnumerable<EfHatchIssue> closed, CancellationToken ct, ILogger? log = null)
    {
        var issues = closed.Where(i => i.ParentId == null && EfHatchIssue.InChangelog(i.Type) && i.ClosedAt != null).DistinctBy(i => i.Id).ToList();
        if (issues.Count == 0) return;

        var statuses = await LoadStatusesAsync(db, ct);

        foreach (var issue in issues)
        {
            // Closing a changelog task is the file being brought current, not
            // news for the file - and filing another would never end.
            if (await db.ChangelogTasks.AsNoTracking().AnyAsync(t => t.IssueId == issue.Id, ct)) continue;

            var canonicals = await db.ProjectRepositories.AsNoTracking()
                .Where(r => r.ProjectId == issue.ProjectId && r.Changelog)
                .OrderBy(r => r.SortOrder).ThenBy(r => r.Id)
                .Select(r => r.Canonical)
                .ToListAsync(ct);

            foreach (var canonical in canonicals.Distinct())
                await FileOneAsync(db, actors, ranks, time, statuses, issue, canonical, log, ct);
        }
    }

    /// <summary>
    /// Files one task for <paramref name="canonical"/> from the latest-closed
    /// parentless issue in the project, where a repository has just been
    /// elected: one task stands for all the history before it. None closed,
    /// none filed. The same dedupe applies.
    /// </summary>
    public static async Task FileForRepositoryAsync(
        HatchContext db, IActorDirectory actors, RankService ranks, TimeProvider time, int projectId, string canonical, CancellationToken ct, ILogger? log = null)
    {
        var latest = await db.Issues
            .Where(i => i.ProjectId == projectId && i.ParentId == null && !EfHatchIssue.LeftOutOfChangelog.Contains(i.Type) && i.Status!.IsTerminal && i.ClosedAt != null
                        && !db.ChangelogTasks.Any(t => t.IssueId == i.Id))
            .OrderByDescending(i => i.ClosedAt).ThenByDescending(i => i.Id)
            .FirstOrDefaultAsync(ct);
        if (latest is null) return;

        await FileOneAsync(db, actors, ranks, time, await LoadStatusesAsync(db, ct), latest, canonical, log, ct);
    }

    private static Task<List<EfHatchStatus>> LoadStatusesAsync(HatchContext db, CancellationToken ct) =>
        db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

    private static async Task FileOneAsync(
        HatchContext db, IActorDirectory actors, RankService ranks, TimeProvider time, List<EfHatchStatus> statuses,
        EfHatchIssue closed, string canonical, ILogger? log, CancellationToken ct)
    {
        if (await StandsAsync(db, statuses, canonical, time.GetUtcNow(), ct)) return;

        await MintAsync(db, actors, ranks, time, statuses, closed, canonical, log, ct);
    }

    /// <summary>
    /// Files one task for <paramref name="canonical"/> when its trunk's file
    /// has been read and found behind or absent - the poll healing a gap no
    /// close left a task for (a task cancelled with no commit, a file deleted,
    /// a repository elected before the poll could read it). The task is filed
    /// from the newest entry of <paramref name="projection"/> the file lacks
    /// (<paramref name="lacking"/>, as <see cref="ChangelogFileState.Judge"/>
    /// names them), or the newest entry at all where the file only has extras.
    /// An empty projection has nothing to record and files nothing.
    /// </summary>
    /// <remarks>
    /// Held by a recorded task standing in <em>any</em> non-terminal column,
    /// deferred ones included (<see cref="HeldAsync"/>), unlike the close's own
    /// <see cref="StandsAsync"/>: a close may file another once the first has
    /// moved into implementation, but a poll runs every interval, and a task
    /// somebody parked on purpose must not be refiled each time. The one
    /// exception is a <see cref="Stuck"/> task, which holds nothing. Never filed
    /// from an issue whose own task is still open, stuck or not, so a hold that
    /// task inherited from the issue is not inherited again: a stuck task costs
    /// at most one more task an hour, and never more than one for each entry the
    /// file lacks. Two runners putting the same canonical
    /// in the same instant can still file two; the close has the same window.
    /// </remarks>
    public static async Task FileForGapAsync(
        HatchContext db, IActorDirectory actors, RankService ranks, TimeProvider time, string canonical,
        IReadOnlyList<Changelog.Entry> projection, IReadOnlySet<string> lacking, CancellationToken ct, ILogger? log = null)
    {
        if (projection.Count == 0) return;

        var statuses = await LoadStatusesAsync(db, ct);
        if (await HeldAsync(db, statuses, canonical, time.GetUtcNow(), ct)) return;

        var covered = (await db.ChangelogTasks.AsNoTracking()
                .Where(t => t.Canonical == canonical && t.SourceIssueId != null && !t.Issue!.Status!.IsTerminal)
                .Select(t => t.SourceIssueId!.Value)
                .ToListAsync(ct))
            .ToHashSet();

        bool Lacks(Changelog.Entry e) => lacking.Contains(IssueKey.Format(e.ProjectKey, e.Number));

        // The newest entry the file lacks that has no task of its own, or, where
        // it lacks none (an absent file, or a gap of extras only), the newest
        // such entry at all. Where everything it lacks already has one, nothing.
        var free = projection.Where(e => !covered.Contains(e.IssueId)).ToList();
        var candidates = projection.Any(Lacks) ? free.Where(Lacks).ToList() : free;
        if (candidates.Count == 0) return;

        var newest = candidates.MaxBy(e => (e.ClosedAt, e.IssueId));

        var closed = await db.Issues.FirstOrDefaultAsync(i => i.Id == newest.IssueId, ct);
        if (closed is null) return;

        await MintAsync(db, actors, ranks, time, statuses, closed, canonical, log, ct);
    }

    private static async Task MintAsync(
        HatchContext db, IActorDirectory actors, RankService ranks, TimeProvider time, List<EfHatchStatus> statuses,
        EfHatchIssue closed, string canonical, ILogger? log, CancellationToken ct)
    {
        var column = Columns.SendBack(statuses)
            ?? statuses.FirstOrDefault(s => s.AgentFiles && !s.IsDeferred && !s.IsTerminal)
            ?? statuses.FirstOrDefault();
        if (column is null) return;

        var now = time.GetUtcNow();

        // A task cannot hang under a task, so one that closes gets a parentless
        // task beside it, and carries its own effective level, since nothing
        // above it will.
        var parentless = !EfHatchIssue.LegalParentTypes["task"].Contains(closed.Type);
        // A child task inherits from the issue it hangs under, so it is filed at
        // inherit (null); a parentless one carries the level, or inherit where
        // there is none to carry.
        int? preApproval = null;
        if (parentless
            && (await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true)).EffectivePreApproval(closed.Id).Level is var carried
            && carried != PreApprovalLevels.None)
            preApproval = carried;

        for (var attempt = 1; ; attempt++)
        {
            var project = await db.Projects.FirstAsync(p => p.Id == closed.ProjectId, ct);

            var key = IssueKey.Format(project.Key, closed.Number);
            var title = $"Record {key} in the changelog";
            var taskNumber = project.NextIssueNumber;
            var taskKey = IssueKey.Format(project.Key, taskNumber);

            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = taskNumber,
                Type = "task",
                Category = Categories.AtFiling(null, "task", parentless ? null : closed.Category),
                Title = title,
                TitleStandIn = true,
                Specification = string.Format(
                    CultureInfo.InvariantCulture, SpecificationTemplate,
                    canonical, key, closed.ClosedAt!.Value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                StatusId = column.Id,
                ParentId = parentless ? null : closed.Id,
                FiledFromId = closed.Id,
                Rank = await ranks.BottomAsync(column.Id, ct),
                PreApproval = preApproval,
                // Agent work, said on its own row so the walk stops here: a
                // task under a closed issue a person kept for themselves would
                // otherwise inherit that, sit where no runner takes it, and
                // stand in for every close after it.
                HumanWork = false,
                CreatedBy = Actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            var created = Event(Actor, EfHatchIssueEvent.Created, new { type = issue.Type, title }, now);
            issue.Events.Add(created);

            var filed = new EfHatchIssueEvent
            {
                IssueId = closed.Id,
                Actor = Actor,
                Kind = EfHatchIssueEvent.ChangelogTaskFiled,
                Payload = JsonSerializer.Serialize(new { key = taskKey, canonical }),
                At = now,
            };
            var record = new EfHatchChangelogTask
            {
                Issue = issue,
                SourceIssueId = closed.Id,
                Canonical = canonical,
                CreatedAt = now,
            };

            project.NextIssueNumber++;
            db.Issues.Add(issue);
            var breakdown = IssueTextWriters.RecordFiled(db, issue);
            db.IssueEvents.Add(filed);
            db.ChangelogTasks.Add(record);

            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                // Only what this attempt staged: the caller still holds tracked
                // entities of its own, so the tracker is not cleared.
                foreach (var staged in new object?[] { record, filed, created, breakdown, issue }.OfType<object>())
                    db.Entry(staged).State = EntityState.Detached;
                await db.Entry(project).ReloadAsync(ct);
            }
            catch (DbUpdateException)
            {
                foreach (var staged in new object?[] { record, filed, created, breakdown, issue }.OfType<object>())
                    db.Entry(staged).State = EntityState.Detached;
                await db.Entry(project).ReloadAsync(ct);

                log?.LogWarning("Project {ProjectKey} could not mint a changelog task for {Remote} after {Attempts} attempts - left for the next close", project.Key, canonical, MintAttempts);
                return;
            }
        }
    }

    /// <summary>
    /// Whether a recorded task for this remote is still to be picked up: left
    /// of the implementation column, neither done nor shelved, and not
    /// <see cref="Stuck"/>.
    /// </summary>
    private static async Task<bool> StandsAsync(HatchContext db, List<EfHatchStatus> statuses, string canonical, DateTimeOffset now, CancellationToken ct)
    {
        var standing = await db.ChangelogTasks.AsNoTracking()
            .Where(t => t.Canonical == canonical)
            .Select(t => new { t.Issue!.StatusId, t.CreatedAt })
            .ToListAsync(ct);

        var byId = statuses.ToDictionary(s => s.Id);
        return standing.Any(t =>
            byId.TryGetValue(t.StatusId, out var s) && !s.IsTerminal && !s.IsDeferred
            && !Columns.AtOrPastImplementation(statuses, t.StatusId)
            && !Stuck(statuses, t.StatusId, t.CreatedAt, now));
    }

    /// <summary>
    /// Whether a recorded task for this remote holds the poll: one in any
    /// column that is not terminal, deferred ones too, unless it is
    /// <see cref="Stuck"/>.
    /// </summary>
    private static async Task<bool> HeldAsync(HatchContext db, List<EfHatchStatus> statuses, string canonical, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.ChangelogTasks.AsNoTracking()
            .Where(t => t.Canonical == canonical && !t.Issue!.Status!.IsTerminal)
            .Select(t => new { t.Issue!.StatusId, t.CreatedAt })
            .ToListAsync(ct);

        return open.Any(t => !Stuck(statuses, t.StatusId, t.CreatedAt, now));
    }

    private static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };
}
