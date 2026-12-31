namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How many issues sat in each board column at each instant - the cumulative
/// flow half of what <see cref="TimelineReport"/> already rebuilds per issue,
/// swept once across every issue's stretches in time order rather than asking
/// at every grid point whether each issue was there.
///
/// Pure in the way <see cref="TimelineReport"/> is: rows and changes in, a
/// shape out, with no database, no clock and no DTOs, so the rules can be
/// pinned by tests that build a board and a history in memory.
///
/// <para>Membership is decided against <see cref="Columns.Board"/>, not
/// <see cref="TimelineReport.BoardIndex.Active"/>: the Timeline skips the
/// first column and drops the terminal ones because it draws neither, but a
/// cumulative flow needs both - an issue waiting in the first column, or
/// closed in the last one, still sat somewhere.</para>
/// </summary>
public static class CumulativeFlowReport
{
    /// <summary>One instant on the grid, and how many issues sat in each column, and in each project, then.</summary>
    public sealed record Point(DateTimeOffset At, IReadOnlyList<int> Counts, IReadOnlyList<int> ProjectCounts);

    public sealed record Result(
        DateTimeOffset From, DateTimeOffset To, int StepMinutes,
        IReadOnlyList<int> Columns, IReadOnlyList<string> Projects, IReadOnlyList<Point> Points, int Unresolved);

    /// <summary>The bucket sizes a grid may take, in minutes, finest first: 1, 5, 15, 30 minutes; 1, 3, 6, 12 hours; a day; a week.</summary>
    private static readonly int[] Ladder = [1, 5, 15, 30, 60, 180, 360, 720, 1440, 10080];

    /// <summary>
    /// Counts per board column, swept from <paramref name="start"/> to
    /// <paramref name="to"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="to"/> is the range as resolved, not clamped to
    /// <paramref name="now"/>: the sweep itself stops no later than
    /// <paramref name="now"/>, since nothing is known of a column past it, but
    /// <see cref="Result.Unresolved"/> is measured against <paramref name="to"/>
    /// unclamped - the same bound <see cref="TimelineReport.Fold"/> is handed -
    /// so the two answer the same number over the same history and range.
    /// </remarks>
    public static Result Fold(
        IReadOnlyList<TimelineReport.Row> rows, IReadOnlyList<TimelineReport.Change> changes,
        IReadOnlyList<EfHatchStatus> statuses, DateTimeOffset start, DateTimeOffset to, DateTimeOffset now,
        IReadOnlySet<string>? projectKeys = null, int? category = null)
    {
        var ordered = statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var columns = Columns.Board(ordered).Select(s => s.Id).ToList();
        var slot = new Dictionary<int, int>();
        for (var i = 0; i < columns.Count; i++) slot[columns[i]] = i;

        var scoped = projectKeys is null ? rows : rows.Where(r => projectKeys.Contains(r.ProjectKey)).ToList();
        if (category is { } asked) scoped = scoped.Where(r => ReportCategory.Counts(r.Category, r.Type, asked)).ToList();

        var projects = scoped.Select(r => r.ProjectKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        var projectSlot = new Dictionary<string, int>();
        for (var i = 0; i < projects.Count; i++) projectSlot[projects[i]] = i;

        var end = to < now ? to : now;
        var step = StepOf(start, end);

        DateTimeOffset? first = scoped.Count > 0 ? scoped.Min(r => r.CreatedAt) : null;
        if (first is not { } firstCreatedAt || firstCreatedAt > end)
            return new Result(start, to, step, columns, projects, [], 0);

        var from = RangeBounds.ClampStart(start, end, firstCreatedAt);
        if (end < from)
            return new Result(from, to, step, columns, projects, [], 0);

        var board = TimelineReport.IndexOf(statuses);
        var changesByIssue = changes.ToLookup(c => c.IssueId);

        var unresolved = 0;
        var deltas = new List<(DateTimeOffset At, int Slot, int Delta)>();
        var projectDeltas = new List<(DateTimeOffset At, int Slot, int Delta)>();

        foreach (var row in scoped)
        {
            var projectAt = projectSlot[row.ProjectKey];
            var issueChanges = changesByIssue[row.Id].OrderBy(c => c.At).ThenBy(c => c.EventId).ToList();
            var stretches = TimelineReport.StretchesOf(row, issueChanges, board)
                .Where(s => s.To is null || s.To > s.From);

            foreach (var s in stretches)
            {
                if (!s.Resolved && TimelineReport.Overlaps(s, from, to)) unresolved++;
                if (!s.Resolved || s.StatusId is not { } id || !slot.TryGetValue(id, out var at)) continue;

                var opens = s.From > row.CreatedAt ? s.From : row.CreatedAt;
                if (board.Terminal.Contains(id) && opens < from) continue;

                deltas.Add((opens, at, +1));
                projectDeltas.Add((opens, projectAt, +1));
                if (s.To is { } closes)
                {
                    deltas.Add((closes, at, -1));
                    projectDeltas.Add((closes, projectAt, -1));
                }
            }
        }

        deltas.Sort((a, b) => a.At.CompareTo(b.At));
        projectDeltas.Sort((a, b) => a.At.CompareTo(b.At));

        var grid = GridOf(from, end, step);
        var counts = new int[columns.Count];
        var projectCounts = new int[projects.Count];
        var points = new List<Point>(grid.Count);
        var cursor = 0;
        var projectCursor = 0;
        foreach (var at in grid)
        {
            while (cursor < deltas.Count && deltas[cursor].At <= at)
            {
                counts[deltas[cursor].Slot] += deltas[cursor].Delta;
                cursor++;
            }

            while (projectCursor < projectDeltas.Count && projectDeltas[projectCursor].At <= at)
            {
                projectCounts[projectDeltas[projectCursor].Slot] += projectDeltas[projectCursor].Delta;
                projectCursor++;
            }

            points.Add(new Point(at, (int[])counts.Clone(), (int[])projectCounts.Clone()));
        }

        return new Result(from, to, step, columns, projects, points, unresolved);
    }

    /// <summary>
    /// The grid's bucket size in minutes, chosen from the span of
    /// <c>[from, end]</c>: the finest rung of <see cref="Ladder"/> whose point
    /// count fits <see cref="WorkLogController.MaxBuckets"/>, falling back to
    /// the week - the widest bucket this draws - rather than refusing a range
    /// that outgrows even that.
    /// </summary>
    private static int StepOf(DateTimeOffset from, DateTimeOffset end)
    {
        var span = end - from;
        foreach (var rung in Ladder)
            if (PointsOver(span, TimeSpan.FromMinutes(rung)) <= WorkLogController.MaxBuckets) return rung;
        return Ladder[^1];
    }

    private static int PointsOver(TimeSpan span, TimeSpan step) =>
        span <= TimeSpan.Zero ? 1 : (int)((span.Ticks + step.Ticks - 1) / step.Ticks) + 1;

    /// <summary>
    /// Every grid point from <paramref name="from"/> to <paramref name="end"/>,
    /// <paramref name="step"/> apart, with <paramref name="end"/> appended when
    /// it does not already land on the grid.
    /// </summary>
    private static List<DateTimeOffset> GridOf(DateTimeOffset from, DateTimeOffset end, int stepMinutes)
    {
        var span = TimeSpan.FromMinutes(stepMinutes);
        var grid = new List<DateTimeOffset>();
        for (var at = from; at <= end; at += span) grid.Add(at);
        if (grid[^1] < end) grid.Add(end);
        return grid;
    }
}
