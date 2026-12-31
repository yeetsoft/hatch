using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The time split read for its window alone: the rows <see cref="TimeSplitReport.Fold"/>
/// needs to answer what it would from every event there is.
/// <see cref="TimeSplitController"/> and <see cref="TimeSplitWeeks"/> go through here.
/// </summary>
/// <remarks>
/// <para>The tickets and their rows are the caller's: only projects the caller sees
/// are handed to the fold as projects, and only a ticket of one of them is a
/// candidate. Everything else the fold reads - a parent, a blocker, another
/// ticket's claim - is the house's, since a ticket's wait on a ticket the caller
/// cannot see is still a wait, and only counts, seconds, keys and titles of visible
/// tickets leave.</para>
/// <para>Which tickets finished in the window is read first, from the whole
/// status history of every ticket that moved in it. Only then is the rest read,
/// from the earliest instant a finished ticket entered a section column, so a
/// quiet week on a long-lived board is not a read of its whole trail.
/// <see cref="BoardHealthTrail.ReadAsync"/> keeps, for each issue, the newest event
/// before that instant across the kinds it is asked for, so the kinds that must each
/// keep their own newest are read apart, and the ones that are one state together
/// (<c>held</c> with <c>resumed</c>) are read together.</para>
/// <para>A ticket's blockers and its own builds are the two things one newest event
/// cannot stand for: every blocker added before the instant is still a blocker, and
/// every remote has its own newest verdict. Those two are read whole, from the
/// issue's creation, for the issues that need them.</para>
/// </remarks>
internal static class TimeSplitRead
{
    private static readonly string[] ClaimKinds =
    [
        EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased, EfHatchIssueEvent.ClaimCleared, EfHatchIssueEvent.ClaimLapsed,
    ];

    private static readonly string[] DependencyKinds = [EfHatchIssueEvent.DependencyAdded, EfHatchIssueEvent.DependencyRemoved];

    internal static async Task<TimeSplitReport.Result> ReadAsync(
        HatchContext db, IActorDirectory actors, Dispatch dispatch, RunnerStateLog stateLog, IAuthService keys,
        IReadOnlyList<EfHatchStatus> statuses, DateTimeOffset now, DateTimeOffset from, DateTimeOffset to,
        IReadOnlyList<int>? projectIds, string? type, bool withWip, CancellationToken ct, int? category = null)
    {
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var rows = BoardHealthTrail.IssuesFrom(tree, db, everyProject: true);

        var dangerous = new HashSet<long>();
        foreach (var id in tree.OrderedIds)
        {
            if (tree.EffectiveDangerous(id).Reason is not null) dangerous.Add(id);
        }

        // The projects the answer has a row for: the caller's own filter does the scope.
        var projects = (await db.Projects.AsNoTracking()
                .Where(p => p.Kind == ProjectKinds.Board)
                .OrderBy(p => p.Key)
                .Select(p => new { p.Id, p.Key, p.DecisionsLimit })
                .ToListAsync(ct))
            .Select(p => new DecisionsReport.Project(p.Id, p.Key, p.DecisionsLimit))
            .ToList();
        var visible = projects.Select(p => p.Id).ToHashSet();

        // Who finished: the whole status history, before `to`, of every visible ticket that moved in the window.
        var moved = db.IssueEvents.AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && e.At >= from && e.At < to);
        if (projectIds is { Count: > 0 })
        {
            var narrowed = projectIds.ToList();
            moved = moved.Where(e => narrowed.Contains(e.Issue!.ProjectId));
        }

        var candidates = await moved.Select(e => e.IssueId).Distinct().ToListAsync(ct);
        candidates = candidates
            .Where(id => tree.TryGetFamily(id, out var family) && visible.Contains(family.ProjectId))
            .ToList();

        var history = candidates.Count == 0
            ? []
            : await db.IssueEvents.AsNoTracking()
                .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && e.At < to && candidates.Contains(e.IssueId))
                .Select(e => new BoardHealthTrail.Ev(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
                .ToListAsync(ct);

        var plain = rows.Select(i => i.Row).ToList();
        var finished = ReworkReport.MilestonesOf(
                plain.Where(r => visible.Contains(r.ProjectId)).ToList(),
                history.Select(e => new FlowReport.Event(e.IssueId, e.Id, e.Kind, e.At, e.Payload)).ToList(),
                statuses)
            .Done
            .Where(d => d.Value >= from && d.Value < to)
            .Select(d => d.Key)
            .ToHashSet();
        finished.IntersectWith(FlowReport.Kept(plain, projectIds, type).Select(r => r.Id));

        // The priority tree carries no category, so it is read only when one is asked for, and only for the
        // finished tickets: those are the rows the fold counts. It goes on their rows before the fold keeps by it.
        if (category is { } asked)
        {
            var wanted = finished.ToList();
            var categories = wanted.Count == 0
                ? new Dictionary<long, int>()
                : await db.Issues.IgnoreQueryFilters().AsNoTracking()
                    .Where(i => wanted.Contains(i.Id))
                    .Select(i => new { i.Id, i.Category })
                    .ToDictionaryAsync(i => i.Id, i => i.Category, ct);

            rows = rows
                .Select(i => categories.TryGetValue(i.Row.Id, out var own) ? i with { Row = i.Row with { Category = own } } : i)
                .ToList();
            plain = rows.Select(i => i.Row).ToList();
            finished.IntersectWith(FlowReport.Kept(plain, projectIds, type, asked).Select(r => r.Id));
        }

        var ordered = statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var board = Columns.Board(ordered);
        var slot = new Dictionary<int, int>();
        for (var i = 0; i < board.Count; i++) slot[board[i].Id] = i;
        var index = TimelineReport.IndexOf(statuses);
        var section = statuses.Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal).Select(s => s.Id).ToHashSet();
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();

        var historyMoves = history
            .Select(e => new BoardHealthReport.Move(e.IssueId, e.Id, e.At, e.Actor, e.Payload))
            .ToLookup(m => m.IssueId);
        var rowOf = rows.ToDictionary(i => i.Row.Id);

        // Where each finished ticket's time begins, and whether it was ever sent back to a column before the section.
        DateTimeOffset? since = null;
        var sentBack = false;
        foreach (var id in finished)
        {
            if (!rowOf.TryGetValue(id, out var issue)) continue;

            var stretches = BoardHealthReport.StretchesOf(issue.Row, historyMoves[id], index, slot);
            var entered = stretches.Where(s => section.Contains(s.Id)).OrderBy(s => s.Opens).Select(s => (DateTimeOffset?)s.Opens).FirstOrDefault();
            if (entered is not { } enteredAt) continue;

            if (since is null || enteredAt < since) since = enteredAt;
            if (stretches.Any(s => s.Opens > enteredAt && !section.Contains(s.Id) && !terminal.Contains(s.Id))) sentBack = true;
        }

        if (since is not { } first)
        {
            return TimeSplitReport.Fold(
                rows, statuses, [], [], [], [], [], dangerous, [], [], [], [], [], [], null, projects, from, to, projectIds, type,
                category: category);
        }

        // Every instant is read to the whole second, so the read begins on one.
        var begin = first.AddTicks(-(first.Ticks % TimeSpan.TicksPerSecond));

        // Parked time is charged to none. A finished ticket's pauses are asked for, and - where its project has
        // a decisions limit - every issue's of that project, since a parked one owes nothing against the limit.
        var limited = projects.Where(p => p.Limit is not null).Select(p => p.Id).ToHashSet();
        var counted = finished
            .Select(id => rowOf.TryGetValue(id, out var issue) ? issue.Row.ProjectId : 0)
            .Where(limited.Contains)
            .ToHashSet();
        var pausable = finished
            .Concat(rows.Where(i => counted.Contains(i.Row.ProjectId)).Select(i => i.Row.Id))
            .Distinct()
            .ToList();
        var pauses = (await PauseTrail.StretchesAsync(db, tree, pausable, begin, to, ct))
            .ToDictionary(
                p => p.Key,
                p => (IReadOnlyList<TimeSplitReport.Pause>)p.Value.Select(s => new TimeSplitReport.Pause(s.From, s.To)).ToList());

        var moveRows = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.StatusChanged], begin, null, null, ct, everyProject: true))
            .Concat(history)
            .GroupBy(e => e.Id).Select(g => g.First())
            .Where(e => e.At < to)
            .Select(e => new BoardHealthReport.Move(e.IssueId, e.Id, e.At, e.Actor, e.Payload))
            .ToList();

        var humanWork = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.HumanWorkChanged], begin, null, null, ct, everyProject: true))
            .Select(e => new WipReport.HumanWorkChange(e.IssueId, e.Id, e.At, WipReport.HumanWorkOf(e.Payload)))
            .ToList();

        var holds = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.Held, EfHatchIssueEvent.Resumed], begin, null, null, ct, everyProject: true))
            .Select(e => new WipReport.HoldChange(e.IssueId, e.Id, e.At, e.Kind == EfHatchIssueEvent.Held))
            .ToList();

        var levelChanges = new List<WipReport.QuestionLevelChange>();
        foreach (var e in await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.QuestionLevelChanged], begin, null, null, ct, everyProject: true))
        {
            if (WipReport.LevelChangeOf(e.Payload) is not { } change || change.From is not { } fromLevel) continue;
            levelChanges.Add(new WipReport.QuestionLevelChange(change.QuestionId, e.Id, e.At, fromLevel));
        }

        var questions = await QuestionTrail.ReadAsync(db, begin, to, ct, everyProject: true);
        var questionIds = questions.Select(q => q.Id).ToList();
        var levels = questionIds.Count == 0
            ? new Dictionary<long, string?>()
            : (await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                    .Where(c => questionIds.Contains(c.Id))
                    .Select(c => new { c.Id, c.Level })
                    .ToListAsync(ct))
                .ToDictionary(c => c.Id, c => c.Level);
        var leveled = questions
            .Select(q => new WipReport.LeveledQuestion(q, levels.GetValueOrDefault(q.Id)))
            .ToList();

        var claims = (await BoardHealthTrail.ReadAsync(
                db, ClaimKinds, begin, null, null, ct, olderOnlyIf: EfHatchIssueEvent.ClaimTaken, everyProject: true))
            .Select(e => new BoardHealthReport.ClaimEvent(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
            .ToList();

        // Blockers and builds, whole: one newest event cannot stand for a set of blockers or for each remote.
        var chainIds = new HashSet<long>();
        foreach (var id in finished)
        {
            var seen = new HashSet<long>();
            long? at = id;
            while (at is { } current && seen.Add(current) && rowOf.TryGetValue(current, out var issue))
            {
                chainIds.Add(current);
                at = issue.Row.ParentId;
            }
        }

        var born = rows.Where(i => chainIds.Contains(i.Row.Id)).Select(i => i.Row.CreatedAt).DefaultIfEmpty(begin).Min();

        var dependencies = new List<TimeSplitReport.DependencyChange>();
        foreach (var e in await BoardHealthTrail.ReadAsync(
                     db, DependencyKinds, born, null, chainIds.ToList(), ct, everyProject: true))
        {
            if (TimeSplitReport.DependencyOf(e.Kind, e.Payload) is not { } dependency) continue;
            dependencies.Add(new TimeSplitReport.DependencyChange(e.IssueId, e.Id, e.At, dependency.Key, dependency.Added));
        }

        var readyChanges = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.ReadyChanged], begin, null, null, ct, everyProject: true))
            .Select(e =>
            {
                var (readyFrom, readyTo) = TimeSplitReport.ReadyOf(e.Payload);
                return new TimeSplitReport.ReadyChange(e.IssueId, e.Id, e.At, readyFrom, readyTo);
            })
            .ToList();

        var builds = new List<TimeSplitReport.BuildChange>();
        foreach (var e in await BoardHealthTrail.ReadAsync(
                     db, [EfHatchIssueEvent.BuildCheckChanged], born, null, finished.ToList(), ct, everyProject: true))
        {
            if (TimeSplitReport.BuildOf(e.Payload) is not { } build) continue;
            builds.Add(new TimeSplitReport.BuildChange(e.IssueId, e.Id, e.At, build.Remote, build.Verdict));
        }

        var preApprovals = await BoardHealthTrail.LevelsAsync(db, begin, ct, everyProject: true);
        var records = await BoardHealthTrail.RecordsAsync(db, begin, null, ct, everyProject: true);

        // The WIP report is read only for a ticket sent back to a column before the section, the one place a span waits on it.
        // A caller that asks only for the seconds waiting on a person skips it: a person is judged before the WIP limit.
        WipReport.Result? wip = null;
        if (sentBack && withWip)
        {
            var wipStart = begin;
            if (DecisionsReport.StepCount(wipStart, to) > WorkLogController.MaxBuckets)
                wipStart = to.AddDays(-WorkLogController.MaxBuckets);

            wip = await WipReportRead.ReadAsync(db, actors, dispatch, stateLog, keys, statuses, now, wipStart, to, ct);
        }

        return TimeSplitReport.Fold(
            rows, statuses, moveRows, humanWork, holds, levelChanges, leveled, dangerous, claims, dependencies,
            readyChanges, builds, preApprovals, records, wip, projects, from, to, projectIds, type, pauses, category);
    }

    /// <summary>The title of each ticket in <paramref name="result"/>, by issue id: one read.</summary>
    internal static async Task<Dictionary<long, string>> TitlesAsync(
        HatchContext db, TimeSplitReport.Result result, CancellationToken ct)
    {
        var ids = result.Tickets.Select(t => t.IssueId).ToList();
        if (ids.Count == 0) return [];

        return (await db.Issues.AsNoTracking()
                .Where(i => ids.Contains(i.Id))
                .Select(i => new { i.Id, i.Title })
                .ToListAsync(ct))
            .ToDictionary(i => i.Id, i => i.Title);
    }
}
