namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The decisions a person owed across a window: per board project and for the
/// board, how many questions and pull requests stood waiting at the end of each
/// step and how long the oldest had waited, then, over the whole window, how many
/// questions were asked, answered and let lapse, how many the board settled and
/// how many of those were overturned, how long answers took, how many
/// pull requests were approved, and who answered and approved them.
///
/// Pure in the way <see cref="ReworkReport"/> is: rows in, a record out, with no
/// database, no clock and no DTOs, so the rules can be pinned by tests that
/// build a board and a history in memory. Not <see cref="DecisionsOwed"/>, which
/// is the live count against a project's limit.
/// </summary>
/// <remarks>
/// <para>What waits at an instant is <see cref="BoardHealthReport.WaitersOf"/>'s to
/// say, the rule the board health bars read, so at an instant both read the two
/// agree. The end of the window takes that same past-bar rule and not the live
/// attention count, so a pull request held by a conflict or a failed build counts
/// here at the end of a window and not on the live tile.</para>
/// <para>Paused time is left out, by the pause as it stood at each instant:
/// nothing waits at a step its issue was paused at, and no step's oldest or
/// answer's wait counts the time it was. The asked, answered and lapsed counts
/// take no notice of it.</para>
/// <para>Question counts are <see cref="FlowReport"/>'s: asked, answered and lapsed
/// by the instant of each, inside <c>[start, end)</c>. Settled counts the same way.
/// Overturned is read over the settled ones and has no window of its own: an
/// overturn after <c>end</c> still counts.</para>
/// <para>The board row sums the project rows. Counts add, the oldest is the
/// largest, who answered and who approved add by name and kind, and the median
/// and 90th percentile are read over every wait pooled, since a median cannot be
/// summed.</para>
/// </remarks>
public static class DecisionsReport
{
    /// <summary>The name an approval by the approve hop is counted under: the board itself.</summary>
    public const string BoardName = "Hatch";

    /// <summary>The kinds an actor is counted as.</summary>
    public const string PersonKind = "person";
    public const string KeyKind = "key";
    public const string BoardKind = "board";
    public const string UnknownKind = "unknown";

    /// <summary>One board project the answer has a row for. <paramref name="Limit"/> is today's decisions limit; no history is kept.</summary>
    public sealed record Project(int Id, string Key, int? Limit);

    /// <summary>Who did something, and how many times.</summary>
    public sealed record ActorCount(string Name, string Kind, int Count);

    /// <summary>One step: what waited at <paramref name="End"/>, the instant it is read at.</summary>
    public sealed record Step(DateTimeOffset Start, DateTimeOffset End, int Questions, int PullRequests, long? OldestWaitSeconds);

    /// <summary>How many questions were asked for one reason; a null reason is the questions that gave none.</summary>
    public sealed record ReasonCount(string? Reason, int Count);

    /// <summary>
    /// The window-wide half of one row. <paramref name="Reasons"/> is always the five of
    /// <see cref="QuestionReasons.All"/> in order and then none given, zeros included, and adds up to <paramref name="Asked"/>.
    /// </summary>
    public sealed record Window(
        int Asked, int Answered, int Lapsed, int Settled, int Overturned, long? MedianWaitSeconds, long? P90WaitSeconds,
        IReadOnlyList<ActorCount> AnsweredBy, int Approved, IReadOnlyList<ActorCount> ApprovedBy,
        IReadOnlyList<ReasonCount> Reasons);

    /// <summary>A project's row, or the board's: id, key and limit are null on the board row.</summary>
    public sealed record Row(int? ProjectId, string? Key, int? Limit, IReadOnlyList<Step> Steps, Window Window);

    public sealed record Result(
        DateTimeOffset From, DateTimeOffset To, int StepMinutes, IReadOnlyList<Row> Projects, Row Board);

    /// <summary>How wide a step is over <c>[start, end]</c>: hourly up to forty-eight hours, daily past it.</summary>
    public static TimeSpan StepWidth(DateTimeOffset start, DateTimeOffset end) =>
        WorkLogRollup.ChooseBucketSize(start, end) == WorkLogBucketSize.Day ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1);

    /// <summary>
    /// How many steps <c>[start, end]</c> is read in, at least one. Public so the
    /// route can refuse a range that is too long before it reads anything.
    /// </summary>
    public static int StepCount(DateTimeOffset start, DateTimeOffset end)
    {
        var width = StepWidth(start, end).Ticks;
        var span = (end - start).Ticks;
        if (span <= 0) return 1;

        var whole = span / width;
        var count = span % width == 0 ? whole : whole + 1;
        return (int)Math.Min(int.MaxValue, Math.Max(1, count));
    }

    /// <summary>
    /// The decisions owed over <c>[start, end]</c> for each of <paramref name="projects"/>.
    /// </summary>
    /// <param name="rows">Every issue, scoped or not: a parent outside the scope still carries a pre-approval down.</param>
    /// <param name="moves">Status changes, with the newest before <paramref name="start"/> for each issue, as <see cref="BoardHealthReport.Fold"/> is given them.</param>
    /// <param name="actorKinds">The kind, <c>person</c> or <c>key</c>, of each name the directory knows; a name not in it counts as unknown.</param>
    /// <param name="pauses">When each issue was paused; null is never.</param>
    public static Result Fold(
        IReadOnlyList<BoardHealthReport.Issue> rows, IReadOnlyList<Project> projects,
        IReadOnlyList<BoardHealthReport.Move> moves, IReadOnlyList<BoardHealthReport.PreApprovalChange> levels,
        IReadOnlyList<BoardHealthReport.PullRequestChange> prRecords, IReadOnlyList<FlowReport.Question> questions,
        IReadOnlyList<EfHatchStatus> statuses, IReadOnlyDictionary<string, string> actorKinds,
        DateTimeOffset start, DateTimeOffset end, BoardHealthReport.Pauses? pauses = null)
    {
        var paused = pauses ?? BoardHealthReport.Pauses.None;
        var ordered = statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var board = Columns.Board(ordered);
        var review = Columns.AwaitingReview(ordered);
        var index = TimelineReport.IndexOf(statuses);
        var protectedIds = statuses.Where(s => s.IsProtected).Select(s => s.Id).ToHashSet();

        var slot = new Dictionary<int, int>();
        for (var i = 0; i < board.Count; i++) slot[board[i].Id] = i;

        var stepWidth = StepWidth(start, end);
        var steps = StepCount(start, end);
        var starts = Enumerable.Range(0, steps).Select(k => start + stepWidth * k).ToList();
        var reads = starts.Select((s, k) => k == steps - 1 ? end : s + stepWidth).ToList();

        var everyone = rows.GroupBy(r => r.Row.Id).ToDictionary(g => g.Key, g => g.First());
        var movesByIssue = moves.ToLookup(m => m.IssueId);
        var levelsByIssue = levels.ToLookup(c => c.IssueId);
        var recordsByIssue = prRecords.ToLookup(c => c.IssueId);
        var questionsByIssue = questions.ToLookup(q => q.IssueId);

        var built = new Dictionary<int, Tally>();
        foreach (var p in projects) built[p.Id] = new Tally(steps);

        foreach (var issue in rows)
        {
            if (!built.TryGetValue(issue.Row.ProjectId, out var tally)) continue;

            var row = issue.Row;
            var stretches = BoardHealthReport.StretchesOf(row, movesByIssue[row.Id], index, slot);

            foreach (var w in BoardHealthReport.WaitersOf(
                         issue, stretches, questionsByIssue[row.Id], recordsByIssue[row.Id], levelsByIssue,
                         everyone, review, board, slot, reads, paused))
            {
                if (w.IsQuestion) tally.Questions[w.Read]++;
                else tally.PullRequests[w.Read]++;

                var seconds = w.SecondsAt(reads[w.Read]);
                if (tally.Oldest[w.Read] is not { } current || seconds > current) tally.Oldest[w.Read] = seconds;
            }

            foreach (var q in questionsByIssue[row.Id])
            {
                if (q.AskedAt >= start && q.AskedAt < end)
                {
                    tally.Asked++;
                    tally.ByReason[Tally.ReasonSlot(q.Reason)]++;
                }

                if (q.AnsweredAt is { } answeredAt && answeredAt >= start && answeredAt < end)
                {
                    tally.Answered++;
                    var waited = answeredAt - q.AskedAt - paused.Between(row.Id, q.AskedAt, answeredAt);
                    tally.Waits.Add(Math.Max(0, (long)Math.Round(waited.TotalSeconds)));
                    tally.AnsweredBy.Add(AnswererOf(q));
                }

                if (q.LapsedAt is { } lapsedAt && lapsedAt >= start && lapsedAt < end) tally.Lapsed++;

                if (q.SettledAt is { } settledAt && settledAt >= start && settledAt < end)
                {
                    tally.Settled++;
                    if (q.OverturnedAt is not null) tally.Overturned++;
                }
            }

            if (review is not { } reviewColumn) continue;

            foreach (var m in movesByIssue[row.Id])
            {
                if (m.At < start || m.At >= end) continue;
                if (TimelineReport.ParseChange(m.IssueId, m.EventId, m.At, m.Payload) is not { } change) continue;
                if (TimelineReport.Resolve(change.From, change.FromId, index) is not ({ } fromId, true) || fromId != reviewColumn.Id) continue;
                if (TimelineReport.Resolve(change.To, change.ToId, index) is not ({ } toId, true) || !protectedIds.Contains(toId)) continue;

                tally.Approved++;
                tally.ApprovedBy.Add(FlowReport.HopKindOf(m.Payload, index) == HopKinds.Approve
                    ? (BoardName, BoardKind)
                    : (m.Actor, actorKinds.TryGetValue(m.Actor, out var kind) ? kind : UnknownKind));
            }
        }

        var rowsOut = projects
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => RowOf(p.Id, p.Key, p.Limit, starts, reads, built[p.Id]))
            .ToList();

        var all = new Tally(steps);
        foreach (var t in built.Values) all.Add(t);

        return new Result(start, end, (int)stepWidth.TotalMinutes, rowsOut, RowOf(null, null, null, starts, reads, all));
    }

    private static (string Name, string Kind) AnswererOf(FlowReport.Question q) =>
        (q.AnsweredBy ?? UnknownKind,
            q.AnsweredByKind is PersonKind or KeyKind ? q.AnsweredByKind : UnknownKind);

    private static Row RowOf(
        int? id, string? key, int? limit, List<DateTimeOffset> starts, List<DateTimeOffset> reads, Tally t)
    {
        var steps = new List<Step>(starts.Count);
        for (var k = 0; k < starts.Count; k++)
            steps.Add(new Step(starts[k], reads[k], t.Questions[k], t.PullRequests[k], t.Oldest[k]));

        var window = new Window(
            t.Asked, t.Answered, t.Lapsed, t.Settled, t.Overturned, FlowReport.Median(t.Waits), FlowReport.Percentile90(t.Waits),
            Counted(t.AnsweredBy), t.Approved, Counted(t.ApprovedBy),
            QuestionReasons.All.Select((r, i) => new ReasonCount(r, t.ByReason[i]))
                .Append(new ReasonCount(null, t.ByReason[QuestionReasons.All.Count]))
                .ToList());

        return new Row(id, key, limit, steps, window);
    }

    /// <summary>Counts by name and kind, most first, ties by name then kind, so the order is the same on every read.</summary>
    private static List<ActorCount> Counted(List<(string Name, string Kind)> actors) =>
        actors.GroupBy(a => a)
            .Select(g => new ActorCount(g.Key.Name, g.Key.Kind, g.Count()))
            .OrderByDescending(a => a.Count)
            .ThenBy(a => a.Name, StringComparer.Ordinal)
            .ThenBy(a => a.Kind, StringComparer.Ordinal)
            .ToList();

    /// <summary>One row's running totals; the board's is the projects' added.</summary>
    private sealed class Tally(int steps)
    {
        public int[] Questions { get; } = new int[steps];
        public int[] PullRequests { get; } = new int[steps];
        public long?[] Oldest { get; } = new long?[steps];
        public int Asked, Answered, Lapsed, Settled, Overturned, Approved;

        /// <summary>Questions asked in the window by reason, in the order of <see cref="QuestionReasons.All"/> and then none given.</summary>
        public int[] ByReason { get; } = new int[QuestionReasons.All.Count + 1];

        /// <summary>Where a reason is counted: its place among the five, or the last for none, or for a stored value that is none of them.</summary>
        public static int ReasonSlot(string? reason)
        {
            for (var i = 0; i < QuestionReasons.All.Count; i++)
                if (QuestionReasons.All[i] == reason) return i;

            return QuestionReasons.All.Count;
        }
        public List<long> Waits { get; } = [];
        public List<(string Name, string Kind)> AnsweredBy { get; } = [];
        public List<(string Name, string Kind)> ApprovedBy { get; } = [];

        public void Add(Tally other)
        {
            for (var k = 0; k < Questions.Length; k++)
            {
                Questions[k] += other.Questions[k];
                PullRequests[k] += other.PullRequests[k];
                if (other.Oldest[k] is { } o && (Oldest[k] is not { } mine || o > mine)) Oldest[k] = o;
            }

            for (var i = 0; i < ByReason.Length; i++) ByReason[i] += other.ByReason[i];

            Asked += other.Asked;
            Answered += other.Answered;
            Lapsed += other.Lapsed;
            Settled += other.Settled;
            Overturned += other.Overturned;
            Approved += other.Approved;
            Waits.AddRange(other.Waits);
            AnsweredBy.AddRange(other.AnsweredBy);
            ApprovedBy.AddRange(other.ApprovedBy);
        }
    }
}
