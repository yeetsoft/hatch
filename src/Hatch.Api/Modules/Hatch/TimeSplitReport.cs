using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How each finished ticket's time split between an agent working on it and six
/// kinds of waiting: per project and for the board, over the tickets done in a
/// window.
///
/// Pure in the way <see cref="FlowReport"/> is: rows and trails in, a record out,
/// with no database, no clock and no DTOs, so the rules can be pinned by tests
/// that build a board and a history in memory.
/// </summary>
/// <remarks>
/// <para><b>The span.</b> A ticket's time runs from its first entry into a section
/// column (<c>IsWip</c>, neither deferred nor terminal) to its first entry into a
/// terminal column. A ticket that never stood in the section before finishing has
/// no span and is left out, as is one whose span is under a second. A ticket is a
/// leaf of a board type, done once, inside <c>[from, to)</c>: a reopened ticket
/// does not count again. Time parked - paused, by its own level, an ancestor's or
/// its project's, in a column that is neither deferred nor terminal - is charged to
/// no reason, and a ticket parked from start to finish is left out. Every instant is
/// floored to the whole second before the span is cut, so the seconds of the seven
/// reasons add to the span's seconds less the time parked exactly.</para>
/// <para><b>The cut.</b> The span is cut at every instant an input changes: the
/// ticket's own, its ancestors', its blockers' moves, the WIP report's step edges,
/// a ready date coming, a pause of it starting or ending, and - where its project
/// has a decisions limit - every instant a project issue's question, move, pull
/// request record, pre-approval or pause changes, since the owed count moves
/// then. Each segment is judged at its start, and the first reason below that
/// holds takes the whole segment.</para>
/// <list type="number">
/// <item><c>agent</c>: a claim on the ticket is open. Not capped by the runner's state, as the lanes cap it.</item>
/// <item><c>person</c>: human work, a hold, or a parking question (<see cref="ParkingTrail"/>); an open
/// <c>build</c> level question on the ticket or an ancestor while it stands awaiting review; a pull request
/// waiting on a person (<see cref="BoardHealthReport.WaitersOf"/>); a deferred column, or a column that
/// does not merge whose next column is terminal; or standing before the section while the project's
/// decisions limit is met and the type is a story or bug. What a parked issue is
/// owed does not count against that limit.</item>
/// <item><c>dependency</c>: left of implementation with an unmet edge on the ticket or an ancestor, or with
/// its parent also left of implementation; or a ready date not yet come, in any column.</item>
/// <item><c>wip</c>: standing before the section, and the WIP step holding the instant has its type's slice
/// at the limit. A task has no slice, so never. With a span that starts at WIP entry this is only the time
/// after a send-back.</item>
/// <item><c>build</c>: a remote's newest build verdict is pending.</item>
/// <item><c>train</c>: standing in a column that merges its pull request.</item>
/// <item><c>runner</c>: none of the above.</item>
/// </list>
/// <para><b>Known gaps.</b> Not in the trail, so not judged: a runner's
/// declarations, past limits (the decisions and WIP limits are today's), an
/// epic's own limit, sibling and shared-branch waits, and stall let-goes. A ready date is read at the instant: the board gates by the day in
/// the caller's zone, and the trail has no zone. A ready date an issue was born
/// with, with no event, is not known.</para>
/// <para><b>Inputs.</b> <paramref name="moves"/> hold every status change of every
/// issue, since blockers and ancestors count; the route's load must cover each
/// span. The board row sums the project rows; its medians are read over every
/// ticket pooled, since a median cannot be summed.</para>
/// </remarks>
public static class TimeSplitReport
{
    public const string Agent = "agent";
    public const string Person = "person";
    public const string Dependency = "dependency";
    public const string Wip = "wip";
    public const string Build = "build";
    public const string Train = "train";
    public const string Runner = "runner";

    /// <summary>A stretch when a ticket was paused, by its own level, an ancestor's or its project's: <see cref="From"/> inside it, <see cref="To"/> outside.</summary>
    public sealed record Pause(DateTimeOffset From, DateTimeOffset To);

    /// <summary>Every reason, in the order the first to hold wins.</summary>
    public static readonly string[] Reasons = [Agent, Person, Dependency, Wip, Build, Train, Runner];

    /// <summary>One <c>dependency_added</c> or <c>dependency_removed</c> event: the blocker's display key, and which it was.</summary>
    public sealed record DependencyChange(long IssueId, long EventId, DateTimeOffset At, string Key, bool Added);

    /// <summary>One <c>ready_changed</c> event: the ready date before and after, null for none.</summary>
    public sealed record ReadyChange(long IssueId, long EventId, DateTimeOffset At, DateTimeOffset? From, DateTimeOffset? To);

    /// <summary>One <c>build_check_changed</c> event: the remote and the verdict it moved to.</summary>
    public sealed record BuildChange(long IssueId, long EventId, DateTimeOffset At, string Remote, string Verdict);

    /// <summary>One reason's seconds on a row, its share of the row's span seconds, and the median per ticket (zero where a ticket has none; null with no tickets).</summary>
    public sealed record ReasonTotal(string Reason, long Seconds, double Share, long? MedianSeconds);

    /// <summary>A project's row, or the board's: id and key are null on the board row. One <see cref="ReasonTotal"/> per reason, in <see cref="Reasons"/> order.</summary>
    public sealed record Row(int? ProjectId, string? Key, int Tickets, IReadOnlyList<ReasonTotal> Totals);

    /// <summary>One finished ticket and how its span split, in whole seconds, keyed by every reason.</summary>
    public sealed record Ticket(
        long IssueId, int ProjectId, string ProjectKey, int Number, DateTimeOffset SpanStart, DateTimeOffset SpanEnd,
        IReadOnlyDictionary<string, long> Seconds);

    public sealed record Result(IReadOnlyList<Row> Projects, Row Board, IReadOnlyList<Ticket> Tickets);

    private static readonly string[] StoryTypes = EfHatchPlaybook.SplitTypes(EfHatchWipLimit.StoriesAndBugs);

    /// <summary>
    /// The split of every ticket done in <c>[from, to)</c> that the filters keep.
    /// </summary>
    /// <param name="rows">Every issue, house-wide: a parent or a blocker outside the caller's scope still counts.</param>
    /// <param name="moves">Every status change of every issue.</param>
    /// <param name="wip">The WIP report over the window; null reads as no WIP step at the limit, ever.</param>
    /// <param name="projects">The projects the answer has a row for, with today's decisions limit.</param>
    /// <param name="projectIds">The projects to keep, or none for all.</param>
    /// <param name="pauses">When each issue was paused, by issue id. An issue not in it was never paused.</param>
    public static Result Fold(
        IReadOnlyList<BoardHealthReport.Issue> rows, IReadOnlyList<EfHatchStatus> statuses,
        IReadOnlyList<BoardHealthReport.Move> moves, IReadOnlyList<WipReport.HumanWorkChange> humanWork,
        IReadOnlyList<WipReport.HoldChange> holds, IReadOnlyList<WipReport.QuestionLevelChange> levelChanges,
        IReadOnlyList<WipReport.LeveledQuestion> questions, IReadOnlySet<long> dangerous,
        IReadOnlyList<BoardHealthReport.ClaimEvent> claims, IReadOnlyList<DependencyChange> dependencies,
        IReadOnlyList<ReadyChange> readyChanges, IReadOnlyList<BuildChange> builds,
        IReadOnlyList<BoardHealthReport.PreApprovalChange> levels, IReadOnlyList<BoardHealthReport.PullRequestChange> prRecords,
        WipReport.Result? wip, IReadOnlyList<DecisionsReport.Project> projects,
        DateTimeOffset from, DateTimeOffset to, IReadOnlyList<int>? projectIds, string? type,
        IReadOnlyDictionary<long, IReadOnlyList<Pause>>? pauses = null, int? category = null)
    {
        var ordered = statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var board = Columns.Board(ordered);
        var review = Columns.AwaitingReview(ordered);
        var index = TimelineReport.IndexOf(statuses);

        var slot = new Dictionary<int, int>();
        for (var i = 0; i < board.Count; i++) slot[board[i].Id] = i;

        // Which tickets, and when each finished, read off the instants as they are.
        var plain = rows.Select(i => i.Row).ToList();
        var done = ReworkReport.MilestonesOf(
                plain,
                moves.Select(m => new FlowReport.Event(m.IssueId, m.EventId, EfHatchIssueEvent.StatusChanged, m.At, m.Payload)).ToList(),
                statuses)
            .Done;
        var kept = FlowReport.Kept(plain, projectIds, type, category).Select(r => r.Id).ToHashSet();

        var wanted = projectIds is { Count: > 0 } ? projects.Where(p => projectIds.Contains(p.Id)).ToList() : projects.ToList();
        var wantedIds = wanted.Select(p => p.Id).ToHashSet();

        // Every instant from here on is a whole second.
        var all = rows
            .Select(i => i with { Row = i.Row with { CreatedAt = Floor(i.Row.CreatedAt) } })
            .GroupBy(i => i.Row.Id).Select(g => g.First()).ToList();
        var everyone = all.ToDictionary(i => i.Row.Id);
        var moveList = moves.Select(m => m with { At = Floor(m.At) }).ToList();
        var humanList = humanWork.Select(h => h with { At = Floor(h.At) }).ToList();
        var holdList = holds.Select(h => h with { At = Floor(h.At) }).ToList();
        var levelChangeList = levelChanges.Select(c => c with { At = Floor(c.At) }).ToList();
        var questionList = questions.Select(q => new WipReport.LeveledQuestion(
            q.Question with
            {
                AskedAt = Floor(q.Question.AskedAt),
                AnsweredAt = q.Question.AnsweredAt is { } a ? Floor(a) : null,
                LapsedAt = q.Question.LapsedAt is { } l ? Floor(l) : null,
            }, q.Level)).ToList();
        var claimList = claims.Select(c => c with { At = Floor(c.At) }).ToList();
        var dependencyList = dependencies.Select(d => d with { At = Floor(d.At) }).ToList();
        var readyList = readyChanges.Select(r => r with
        {
            At = Floor(r.At),
            From = r.From is { } f ? Floor(f) : null,
            To = r.To is { } t ? Floor(t) : null,
        }).ToList();
        var buildList = builds.Select(b => b with { At = Floor(b.At) }).ToList();
        var levelList = levels.Select(c => c with { At = Floor(c.At) }).ToList();
        var recordList = prRecords.Select(c => c with { At = Floor(c.At) }).ToList();
        var steps = (wip?.Steps ?? []).Select(s => (Start: Floor(s.Start), End: Floor(s.End))).ToList();
        var pausedByIssue = (pauses ?? new Dictionary<long, IReadOnlyList<Pause>>())
            .SelectMany(p => p.Value.Select(s => (Id: p.Key, From: Floor(s.From), To: Floor(s.To))))
            .ToLookup(s => s.Id);

        var parents = new Dictionary<long, long?>();
        foreach (var i in all) parents[i.Row.Id] = i.Row.ParentId;

        var movesByIssue = moveList.ToLookup(m => m.IssueId);
        var humanByIssue = humanList.ToLookup(h => h.IssueId);
        var holdsByIssue = holdList.ToLookup(h => h.IssueId);
        var levelsByQuestion = levelChangeList.ToLookup(c => c.QuestionId);
        var questionsByIssue = questionList.ToLookup(q => q.Question.IssueId);
        var claimsByIssue = claimList.ToLookup(c => c.IssueId);
        var dependenciesByIssue = dependencyList.ToLookup(d => d.IssueId);
        var readyByIssue = readyList.ToLookup(r => r.IssueId);
        var buildsByIssue = buildList.ToLookup(b => b.IssueId);
        var levelsByIssue = levelList.ToLookup(c => c.IssueId);
        var recordsByIssue = recordList.ToLookup(c => c.IssueId);

        var parking = new ParkingTrail(parents, humanByIssue, holdsByIssue, questionsByIssue, levelsByQuestion, dangerous);

        var claimed = ClaimsOf(claimList);
        var byKey = new Dictionary<(string Key, int Number), long>();
        foreach (var i in all) byKey.TryAdd((i.Row.ProjectKey, i.Row.Number), i.Row.Id);

        // Column facts, measured off the board and never off a name.
        var section = statuses.Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal).Select(s => s.Id).ToHashSet();
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();
        var deferred = statuses.Where(s => s.IsDeferred).Select(s => s.Id).ToHashSet();
        var merging = statuses.Where(s => s.MergesPullRequest).Select(s => s.Id).ToHashSet();
        var leftOfImplementation = statuses.Where(s => Columns.LeftOfImplementation(ordered, s.Id)).Select(s => s.Id).ToHashSet();

        // A person closes it from here: the column before a terminal one, where nothing merges.
        var beforeDone = new HashSet<int>();
        // Standing here, the next move enters the section.
        var beforeSection = new HashSet<int>();
        for (var i = 0; i + 1 < board.Count; i++)
        {
            var column = board[i];
            if (column.IsTerminal) continue;
            if (board[i + 1].IsTerminal && !column.MergesPullRequest) beforeDone.Add(column.Id);
            if (!section.Contains(column.Id) && section.Contains(board[i + 1].Id)) beforeSection.Add(column.Id);
        }

        var limitOf = projects.ToDictionary(p => p.Id, p => p.Limit);

        // Each issue's stretches, cut once: every column, and the board's own.
        var everyStretches = new Dictionary<long, List<(int Id, DateTimeOffset Opens, DateTimeOffset? To)>>();
        var boardStretches = new Dictionary<long, List<(int Id, DateTimeOffset Opens, DateTimeOffset? To)>>();

        List<(int Id, DateTimeOffset Opens, DateTimeOffset? To)> StretchesOfAny(long id)
        {
            if (everyStretches.TryGetValue(id, out var cached)) return cached;
            if (!everyone.TryGetValue(id, out var issue)) return everyStretches[id] = [];

            var changes = movesByIssue[id]
                .Select(m => TimelineReport.ParseChange(m.IssueId, m.EventId, m.At, m.Payload))
                .OfType<TimelineReport.Change>()
                .OrderBy(c => c.At).ThenBy(c => c.EventId)
                .ToList();

            return everyStretches[id] = TimelineReport.StretchesOf(issue.Row, changes, index)
                .Where(s => s.To is null || s.To > s.From)
                .Where(s => s.Resolved && s.StatusId is not null)
                .Select(s => (Id: s.StatusId!.Value, Opens: s.From > issue.Row.CreatedAt ? s.From : issue.Row.CreatedAt, s.To))
                .ToList();
        }

        List<(int Id, DateTimeOffset Opens, DateTimeOffset? To)> StretchesOnBoard(long id)
        {
            if (boardStretches.TryGetValue(id, out var cached)) return cached;
            if (!everyone.TryGetValue(id, out var issue)) return boardStretches[id] = [];

            return boardStretches[id] = BoardHealthReport.StretchesOf(issue.Row, movesByIssue[id], index, slot);
        }

        int? ColumnAt(long id, DateTimeOffset t)
        {
            foreach (var s in StretchesOfAny(id))
            {
                if (s.Opens <= t && (s.To is null || s.To > t)) return s.Id;
            }

            return null;
        }

        // Parked: paused, and not on a shelf or finished. A paused ticket in a deferred column still waits on a person.
        bool ParkedAt(long id, DateTimeOffset t) =>
            pausedByIssue[id].Any(p => p.From <= t && t < p.To)
            && !(ColumnAt(id, t) is { } column && (deferred.Contains(column) || terminal.Contains(column)));

        // Only a ticket with no children is timed (MilestonesOf), so a work ticket here runs as a story.
        static string RunsAs(TimelineReport.Row row) => IssueTypeKinds.RunsAs(row.Type, hasChildren: false);

        // Spans first: who finished, and when each entered the section.
        var spans = new List<(BoardHealthReport.Issue Issue, DateTimeOffset Start, DateTimeOffset End)>();
        foreach (var (id, doneAt) in done)
        {
            if (doneAt < from || doneAt >= to || !kept.Contains(id)) continue;
            if (!everyone.TryGetValue(id, out var issue) || !wantedIds.Contains(issue.Row.ProjectId)) continue;

            var end = Floor(doneAt);
            var entered = StretchesOnBoard(id).Where(s => section.Contains(s.Id)).OrderBy(s => s.Opens).Select(s => (DateTimeOffset?)s.Opens).FirstOrDefault();
            if (entered is not { } enteredAt || enteredAt >= end) continue;

            spans.Add((issue, enteredAt, end));
        }

        // The owed count of each project with a decisions limit, as a step function read at its own change instants.
        var owed = new Dictionary<int, (List<DateTimeOffset> Reads, int[] Owed)>();
        var owedInstants = new Dictionary<int, List<DateTimeOffset>>();

        foreach (var group in spans.GroupBy(s => s.Issue.Row.ProjectId))
        {
            if (limitOf.GetValueOrDefault(group.Key) is null) continue;
            if (!group.Any(s => StoryTypes.Contains(RunsAs(s.Issue.Row)))) continue;

            var projectIssues = all.Where(i => i.Row.ProjectId == group.Key).ToList();
            var instants = new HashSet<DateTimeOffset>();
            foreach (var i in projectIssues) AddOwedInstants(instants, i.Row.Id);

            var low = group.Min(s => s.Start);
            var high = group.Max(s => s.End);
            owedInstants[group.Key] = instants.OrderBy(x => x).ToList();

            var reads = instants.Where(x => x > low && x < high).Append(low).Distinct().OrderBy(x => x).ToList();
            var counts = new int[reads.Count];
            foreach (var i in projectIssues)
            {
                foreach (var w in BoardHealthReport.WaitersOf(
                             i, StretchesOnBoard(i.Row.Id), questionsByIssue[i.Row.Id].Select(q => q.Question),
                             recordsByIssue[i.Row.Id], levelsByIssue, everyone, review, board, slot, reads))
                {
                    // A parked issue asks nobody for anything until it is picked up again.
                    if (!ParkedAt(i.Row.Id, reads[w.Read])) counts[w.Read]++;
                }
            }

            owed[group.Key] = (reads, counts);
        }

        void AddOwedInstants(HashSet<DateTimeOffset> set, long id)
        {
            foreach (var m in movesByIssue[id]) set.Add(m.At);
            foreach (var c in levelsByIssue[id]) set.Add(c.At);
            foreach (var c in recordsByIssue[id]) set.Add(c.At);
            foreach (var q in questionsByIssue[id])
            {
                set.Add(q.Question.AskedAt);
                if (q.Question.AnsweredAt is { } a) set.Add(a);
                if (q.Question.LapsedAt is { } l) set.Add(l);
            }

            foreach (var p in pausedByIssue[id])
            {
                set.Add(p.From);
                set.Add(p.To);
            }
        }

        var tickets = new List<Ticket>();
        foreach (var (issue, spanStart, spanEnd) in spans)
        {
            var id = issue.Row.Id;
            var chain = ChainOf(id, parents);

            // Every instant inside the span where an input changes.
            var cuts = new HashSet<DateTimeOffset>();
            foreach (var c in chain)
            {
                AddOwedInstants(cuts, c);
                foreach (var h in humanByIssue[c]) cuts.Add(h.At);
                foreach (var h in holdsByIssue[c]) cuts.Add(h.At);
                foreach (var q in questionsByIssue[c])
                {
                    foreach (var change in levelsByQuestion[q.Question.Id]) cuts.Add(change.At);
                }

                foreach (var d in dependenciesByIssue[c])
                {
                    cuts.Add(d.At);
                    if (BlockerOf(d.Key, byKey) is { } blocker)
                    {
                        foreach (var m in movesByIssue[blocker]) cuts.Add(m.At);
                    }
                }
            }

            foreach (var c in claimsByIssue[id]) cuts.Add(c.At);
            foreach (var b in buildsByIssue[id]) cuts.Add(b.At);
            foreach (var r in readyByIssue[id])
            {
                cuts.Add(r.At);
                if (r.From is { } f) cuts.Add(f);
                if (r.To is { } t) cuts.Add(t);
            }

            foreach (var (start, end) in steps)
            {
                cuts.Add(start);
                cuts.Add(end);
            }

            if (owedInstants.TryGetValue(issue.Row.ProjectId, out var projectInstants))
            {
                foreach (var x in projectInstants) cuts.Add(x);
            }

            var reads = cuts.Where(x => x > spanStart && x < spanEnd).Append(spanStart).OrderBy(x => x).ToList();

            var waiting = BoardHealthReport.WaitersOf(
                    issue, StretchesOnBoard(id), [], recordsByIssue[id], levelsByIssue, everyone, review, board, slot, reads)
                .Where(w => !w.IsQuestion)
                .Select(w => w.Read)
                .ToHashSet();

            var seconds = Reasons.ToDictionary(r => r, _ => 0L);
            for (var k = 0; k < reads.Count; k++)
            {
                var t = reads[k];
                var next = k + 1 < reads.Count ? reads[k + 1] : spanEnd;

                // Parked time is charged to no reason, whatever else was going on.
                if (ParkedAt(id, t)) continue;

                seconds[ReasonAt(issue, chain, t, waiting.Contains(k))] += (next - t).Ticks / TimeSpan.TicksPerSecond;
            }

            // Parked from its start to its finish: it had no time to move in.
            if (seconds.Values.Sum() == 0) continue;

            tickets.Add(new Ticket(
                id, issue.Row.ProjectId, issue.Row.ProjectKey, issue.Row.Number, spanStart, spanEnd, seconds));
        }

        string ReasonAt(BoardHealthReport.Issue issue, List<long> chain, DateTimeOffset t, bool pullRequestWaiting)
        {
            var id = issue.Row.Id;
            var column = ColumnAt(id, t);

            // 1. An agent holds a claim. Not capped by the runner's state: the trail does not say when a runner stopped.
            if (claimed.TryGetValue(id, out var held) && held.Any(h => h.Start <= t && (h.End is null || h.End > t))) return Agent;

            // 2. A person.
            if (parking.Parked(id, t)) return Person;
            if (column is { } c0 && review is { } r && c0 == r.Id && parking.OpenLevels(id, t).Contains(QuestionLevels.BuildName)) return Person;
            if (pullRequestWaiting) return Person;
            if (column is { } c1 && (deferred.Contains(c1) || beforeDone.Contains(c1))) return Person;
            if (column is { } c2 && beforeSection.Contains(c2)
                && StoryTypes.Contains(RunsAs(issue.Row))
                && limitOf.GetValueOrDefault(issue.Row.ProjectId) is { } limit
                && OwedAt(issue.Row.ProjectId, t) >= limit)
            {
                return Person;
            }

            // 3. Another ticket, or a date.
            if (column is { } c3 && leftOfImplementation.Contains(c3))
            {
                if (chain.Any(x => Unmet(x, t))) return Dependency;
                if (parents.GetValueOrDefault(id) is { } parent && ColumnAt(parent, t) is { } pc && leftOfImplementation.Contains(pc)) return Dependency;
            }

            if (ReadyAt(id, t) is { } ready && t < ready) return Dependency;

            // 4. The WIP section was full.
            if (column is { } c4 && beforeSection.Contains(c4) && WipAtLimit(RunsAs(issue.Row), t)) return Wip;

            // 5. A build is running.
            if (buildsByIssue[id].GroupBy(b => b.Remote, StringComparer.Ordinal)
                .Any(g => g.Where(b => b.At <= t).OrderBy(b => b.At).ThenBy(b => b.EventId).LastOrDefault()?.Verdict == BuildVerdicts.Pending))
            {
                return Build;
            }

            // 6. The merge train.
            if (column is { } c5 && merging.Contains(c5)) return Train;

            return Runner;
        }

        int OwedAt(int projectId, DateTimeOffset t)
        {
            if (!owed.TryGetValue(projectId, out var known)) return 0;

            var at = known.Reads.FindLastIndex(x => x <= t);
            return at < 0 ? 0 : known.Owed[at];
        }

        bool Unmet(long id, DateTimeOffset t)
        {
            var active = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in dependenciesByIssue[id].Where(d => d.At <= t).OrderBy(d => d.At).ThenBy(d => d.EventId))
            {
                if (d.Added) active.Add(d.Key);
                else active.Remove(d.Key);
            }

            foreach (var key in active)
            {
                if (BlockerOf(key, byKey) is not { } blocker) continue;
                if (ColumnAt(blocker, t) is not { } at || !terminal.Contains(at)) return true;
            }

            return false;
        }

        DateTimeOffset? ReadyAt(long id, DateTimeOffset t)
        {
            var trail = readyByIssue[id].OrderBy(r => r.At).ThenBy(r => r.EventId).ToList();
            if (trail.Count == 0) return null;

            var newest = trail.LastOrDefault(r => r.At <= t);
            return newest is null ? trail[0].From : newest.To;
        }

        bool WipAtLimit(string issueType, DateTimeOffset t)
        {
            if (wip is null) return false;

            var slice = wip.Slices.FirstOrDefault(s => s.Types.Contains(issueType));
            if (slice is null) return false;

            // The report reads each step at its end, so the step holding t is the one that ends after it.
            var at = steps.FindIndex(s => s.Start <= t && t < s.End);
            if (at < 0 && steps.Count > 0 && steps[^1].End == t) at = steps.Count - 1;
            return at >= 0 && at < slice.Steps.Count && slice.Steps[at].AtLimit;
        }

        tickets = tickets.OrderBy(x => x.SpanEnd).ThenBy(x => x.IssueId).ToList();

        var rowsOut = wanted
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => RowOf(p.Id, p.Key, tickets.Where(x => x.ProjectId == p.Id).ToList()))
            .ToList();

        var boardRow = RowOf(null, null, tickets.Where(x => wantedIds.Contains(x.ProjectId)).ToList());

        return new Result(rowsOut, boardRow, tickets);
    }

    private static Row RowOf(int? id, string? key, List<Ticket> tickets)
    {
        // The span less the time parked, so the shares of a row add to one.
        var spanSeconds = tickets.Sum(t => t.Seconds.Values.Sum());

        var totals = Reasons.Select(reason =>
        {
            var each = tickets.Select(t => t.Seconds[reason]).ToList();
            var sum = each.Sum();
            return new ReasonTotal(reason, sum, spanSeconds == 0 ? 0 : (double)sum / spanSeconds, FlowReport.Median(each));
        }).ToList();

        return new Row(id, key, tickets.Count, totals);
    }

    /// <summary>The ticket and its ancestors, nearest first.</summary>
    private static List<long> ChainOf(long id, IReadOnlyDictionary<long, long?> parents)
    {
        var chain = new List<long>();
        var seen = new HashSet<long>();
        long? at = id;
        while (at is { } current && seen.Add(current))
        {
            chain.Add(current);
            at = parents.GetValueOrDefault(current);
        }

        return chain;
    }

    /// <summary>Each issue's claim intervals, as the lanes replay them and without the runner's state capping them.</summary>
    private static Dictionary<long, List<(DateTimeOffset Start, DateTimeOffset? End)>> ClaimsOf(
        IReadOnlyList<BoardHealthReport.ClaimEvent> claims) =>
        RunnerLanes.Replay(claims).Intervals
            .GroupBy(i => i.IssueId)
            .ToDictionary(g => g.Key, g => g.Select(i => (i.Start, i.End)).ToList());

    /// <summary>The issue a display key names, or null where there is none or it will not read.</summary>
    private static long? BlockerOf(string key, IReadOnlyDictionary<(string Key, int Number), long> byKey)
    {
        var dash = key.LastIndexOf('-');
        if (dash <= 0 || !int.TryParse(key.AsSpan(dash + 1), out var number)) return null;

        return byKey.TryGetValue((key[..dash], number), out var id) ? id : null;
    }

    private static DateTimeOffset Floor(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond));

    /// <summary>The blocker's display key from a <c>dependency_added</c> (<c>to</c>) or <c>dependency_removed</c> (<c>from</c>) payload, or null when it will not read.</summary>
    internal static (string Key, bool Added)? DependencyOf(string kind, string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return null;

        var added = kind == EfHatchIssueEvent.DependencyAdded;
        if (!json.TryGetProperty(added ? "to" : "from", out var side) || side.ValueKind != JsonValueKind.String) return null;

        return side.GetString() is { Length: > 0 } key ? (key, added) : null;
    }

    /// <summary>The <c>from</c> and <c>to</c> of a <c>ready_changed</c> payload, each null for none or what will not read.</summary>
    internal static (DateTimeOffset? From, DateTimeOffset? To) ReadyOf(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return (null, null);

        DateTimeOffset? Side(string name) =>
            json.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            && IssueMoment.TryParse(p.GetString(), out var moment)
                ? moment.At
                : null;

        return (Side("from"), Side("to"));
    }

    /// <summary>The remote and verdict a <c>build_check_changed</c> payload moved to, or null when it will not read.</summary>
    internal static (string Remote, string Verdict)? BuildOf(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return null;
        if (!json.TryGetProperty("remote", out var remote) || remote.ValueKind != JsonValueKind.String) return null;
        if (!json.TryGetProperty("to", out var to) || to.ValueKind != JsonValueKind.Object) return null;
        if (!to.TryGetProperty("verdict", out var verdict) || verdict.ValueKind != JsonValueKind.String) return null;

        return (remote.GetString()!, verdict.GetString()!);
    }
}
