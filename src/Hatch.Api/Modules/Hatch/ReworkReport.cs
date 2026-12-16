using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How much work came back: per project and for the board, over a window and
/// the window before it of the same length. Tickets done, the sessions they
/// took, sessions that errored having spent nothing, and - for a project that
/// lands by pull request - the merged pull requests, what fixing them up
/// cost, and how often their build or merge check turned bad first.
///
/// Pure in the way <see cref="FlowReport"/> is: rows, events and sessions in,
/// a shape out, with no database and no clock, so the rules can be pinned by
/// tests that build a board and a history in memory.
/// </summary>
/// <remarks>
/// <para>A ticket is done at its first move into a terminal column. A reopen
/// clears <c>ClosedAt</c> but not the trail, so the trail is what is read.</para>
/// <para>A pull request is merged at the ticket's first <c>status_changed</c>
/// that carries <c>merged: true</c> and no <c>with</c> (<see cref="Ballot.MarkedMergedAlone"/>).
/// A task carried in with its story's merge has no pull request of its own. No
/// other record of a merge exists in the trail.</para>
/// </remarks>
public static class ReworkReport
{
    /// <summary>One project the answer has a row for. <paramref name="LandsOnTrunk"/> projects have no pull requests to count.</summary>
    public sealed record Project(int Id, string Key, bool LandsOnTrunk);

    /// <summary>
    /// One work-log session. <paramref name="Tokens"/> is the sum of the four
    /// token counts; <paramref name="CostUsd"/> is null when the agent reported
    /// no price. <paramref name="PlaybookFromStatusId"/> is the column the
    /// session's playbook was taken from, null from an older runner.
    /// </summary>
    public sealed record Session(
        long IssueId, DateTimeOffset EndedAt, bool IsError, long Tokens, decimal? CostUsd, int? PlaybookFromStatusId);

    /// <summary>An issue's key and how many sessions of it errored having spent nothing.</summary>
    public sealed record ErroredTicket(string Key, int Count);

    /// <summary>The pull-request half of one window. The four per-pull-request figures are null where none merged.</summary>
    public sealed record PullRequests(
        int Merged, int FixUpSessions, decimal FixUpCostUsd, int FixUpUnpriced, int Builds, int Conflicts,
        double? FixUpSessionsPerPullRequest, decimal? FixUpCostUsdPerPullRequest,
        double? BuildsPerPullRequest, double? ConflictsPerPullRequest);

    /// <summary>One window of one row. <paramref name="PullRequests"/> is null where there are none to count: "none", not zero.</summary>
    public sealed record Period(
        int TicketsDone, int SessionsOnDone, double? SessionsPerTicketDone,
        int ErroredNoSpend, IReadOnlyList<ErroredTicket> ErroredNoSpendTop, PullRequests? PullRequests);

    /// <summary>A project's two windows, or the board's: <paramref name="ProjectId"/> is null on the board row.</summary>
    public sealed record Row(int? ProjectId, string? Key, Period Current, Period Previous);

    public sealed record Result(
        DateTimeOffset From, DateTimeOffset To, DateTimeOffset PreviousFrom, DateTimeOffset PreviousTo,
        IReadOnlyList<Row> Projects, Row Board);

    /// <summary>When a ticket was first done, and when and in which event its pull request first merged.</summary>
    internal sealed record Milestones(
        IReadOnlyDictionary<long, DateTimeOffset> Done, IReadOnlyDictionary<long, (DateTimeOffset At, long EventId)> Merged);

    /// <summary>How many errored tickets <see cref="Period.ErroredNoSpendTop"/> names.</summary>
    private const int TopCount = 3;

    /// <summary>
    /// The start of the window before <c>[from, to)</c>: as long as it, ending
    /// where it begins, and no earlier than the first issue there is. Never past
    /// <paramref name="from"/>, so the window before is never inverted.
    /// </summary>
    public static DateTimeOffset PreviousFrom(IReadOnlyList<TimelineReport.Row> rows, DateTimeOffset from, DateTimeOffset to)
    {
        var start = from - (to - from);
        if (rows.Count > 0 && rows.Min(r => r.CreatedAt) is var first && start < first) start = first;

        return start > from ? from : start;
    }

    /// <summary>
    /// The first move into a terminal column of every leaf ticket of a board
    /// type, and the first merge of every issue, from <paramref name="events"/>
    /// (any kind; only <c>status_changed</c> is read). Events are taken in
    /// <c>At</c> order, then id.
    /// </summary>
    internal static Milestones MilestonesOf(
        IReadOnlyList<TimelineReport.Row> rows, IReadOnlyList<FlowReport.Event> events, IReadOnlyList<EfHatchStatus> statuses)
    {
        var board = TimelineReport.IndexOf(statuses);
        var parents = rows.Where(r => r.ParentId is not null).Select(r => r.ParentId!.Value).ToHashSet();
        var leafTickets = rows.Where(r => EfHatchIssue.IsBoardType(r.Type) && !parents.Contains(r.Id)).Select(r => r.Id).ToHashSet();
        var known = rows.Select(r => r.Id).ToHashSet();

        var done = new Dictionary<long, DateTimeOffset>();
        var merged = new Dictionary<long, (DateTimeOffset, long)>();

        foreach (var e in events.Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && known.Contains(e.IssueId))
                     .OrderBy(e => e.At).ThenBy(e => e.EventId))
        {
            if (leafTickets.Contains(e.IssueId) && !done.ContainsKey(e.IssueId)
                && TimelineReport.ParseChange(e.IssueId, e.EventId, e.At, e.Payload) is { } change
                && TimelineReport.Resolve(change.To, change.ToId, board) is ({ } toId, true)
                && board.Terminal.Contains(toId))
            {
                done[e.IssueId] = e.At;
            }

            if (!merged.ContainsKey(e.IssueId) && Ballot.MarkedMergedAlone(e.Payload)) merged[e.IssueId] = (e.At, e.EventId);
        }

        return new Milestones(done, merged);
    }

    /// <summary>
    /// Rework per project, in key order, and for the board, over
    /// <c>[from, to)</c> and the window of the same length before it.
    /// </summary>
    /// <param name="rows">Every issue the caller sees.</param>
    /// <param name="projects">The projects the answer has a row for. An issue of any other project counts nothing.</param>
    /// <param name="events">
    /// Every <c>status_changed</c> before <paramref name="to"/> of the issues that moved in the two windows, and the
    /// <c>build_check_changed</c> and <c>merge_check_changed</c> events of those that merged in them.
    /// </param>
    /// <param name="sessions">
    /// Every session of a ticket done or merged in the two windows, and every errored session that ended in them.
    /// </param>
    public static Result Fold(
        IReadOnlyList<TimelineReport.Row> rows, IReadOnlyList<Project> projects, IReadOnlyList<FlowReport.Event> events,
        IReadOnlyList<Session> sessions, IReadOnlyList<EfHatchStatus> statuses, DateTimeOffset from, DateTimeOffset to)
    {
        var previousFrom = PreviousFrom(rows, from, to);
        var previousTo = from;

        var milestones = MilestonesOf(rows, events, statuses);
        var fixUpColumns = Columns.AtOrPastReviewIds(statuses.ToList());
        var rowOf = rows.ToDictionary(r => r.Id);
        var eventsByIssue = events.ToLookup(e => e.IssueId);
        var sessionsByIssue = sessions.ToLookup(s => s.IssueId);

        var ordered = projects.OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
        var current = new Dictionary<int, Tally>();
        var previous = new Dictionary<int, Tally>();
        foreach (var p in ordered)
        {
            current[p.Id] = new Tally(p.LandsOnTrunk);
            previous[p.Id] = new Tally(p.LandsOnTrunk);
        }

        Tally? Of(int projectId, DateTimeOffset at) =>
            at >= from && at < to ? current.GetValueOrDefault(projectId)
            : at >= previousFrom && at < previousTo ? previous.GetValueOrDefault(projectId)
            : null;

        foreach (var (id, at) in milestones.Done)
        {
            if (!rowOf.TryGetValue(id, out var row) || Of(row.ProjectId, at) is not { } tally) continue;

            tally.TicketsDone++;
            tally.SessionsOnDone += sessionsByIssue[id].Count();
        }

        foreach (var (id, merge) in milestones.Merged)
        {
            if (!rowOf.TryGetValue(id, out var row) || Of(row.ProjectId, merge.At) is not { OnTrunk: false } tally) continue;

            tally.Merged++;

            foreach (var s in sessionsByIssue[id].Where(s => s.PlaybookFromStatusId is { } c && fixUpColumns.Contains(c)))
            {
                tally.FixUpSessions++;
                if (s.CostUsd is { } cost) tally.FixUpCostUsd += cost;
                else tally.FixUpUnpriced++;
            }

            var upToMerge = eventsByIssue[id].Where(e => e.EventId <= merge.EventId).ToList();

            tally.Builds += upToMerge
                .Where(e => e.Kind == EfHatchIssueEvent.BuildCheckChanged)
                .Select(e => ShaOf(e.Payload))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Count();

            tally.Conflicts += upToMerge.Count(e => e.Kind == EfHatchIssueEvent.MergeCheckChanged && IsConflicted(e.Payload));
        }

        foreach (var s in sessions)
        {
            if (!s.IsError || s.Tokens != 0 || !rowOf.TryGetValue(s.IssueId, out var row)) continue;
            if (Of(row.ProjectId, s.EndedAt) is not { } tally) continue;

            var key = $"{row.ProjectKey}-{row.Number}";
            tally.Errored[key] = tally.Errored.GetValueOrDefault(key) + 1;
        }

        var rowsOut = ordered
            .Select(p => new Row(p.Id, p.Key, current[p.Id].ToPeriod(), previous[p.Id].ToPeriod()))
            .ToList();

        var board = new Row(
            null, null,
            Tally.Sum(ordered.Select(p => current[p.Id])).ToPeriod(),
            Tally.Sum(ordered.Select(p => previous[p.Id])).ToPeriod());

        return new Result(from, to, previousFrom, previousTo, rowsOut, board);
    }

    /// <summary>A <c>build_check_changed</c> payload's new sha, or null where it carries none.</summary>
    private static string? ShaOf(string? payload) =>
        IssueEventPayload.Parse(payload) is { ValueKind: JsonValueKind.Object } json
        && json.TryGetProperty("to", out var side) && side.ValueKind == JsonValueKind.Object
        && side.TryGetProperty("sha", out var sha) && sha.ValueKind == JsonValueKind.String
            ? sha.GetString()
            : null;

    /// <summary>Whether a <c>merge_check_changed</c> payload turned the verdict to conflicted.</summary>
    private static bool IsConflicted(string? payload) =>
        IssueEventPayload.Parse(payload) is { ValueKind: JsonValueKind.Object } json
        && json.TryGetProperty("to", out var side) && side.ValueKind == JsonValueKind.Object
        && side.TryGetProperty("verdict", out var verdict) && verdict.ValueKind == JsonValueKind.String
        && verdict.GetString() == MergeVerdicts.Conflicted;

    /// <summary>One row's running counts for one window.</summary>
    private sealed class Tally(bool landsOnTrunk)
    {
        public bool OnTrunk { get; } = landsOnTrunk;
        public int TicketsDone;
        public int SessionsOnDone;
        public Dictionary<string, int> Errored { get; } = new(StringComparer.Ordinal);
        public int Merged;
        public int FixUpSessions;
        public decimal FixUpCostUsd;
        public int FixUpUnpriced;
        public int Builds;
        public int Conflicts;

        /// <summary>The board's tally: every count added, the pull-request ones over the pull-request projects only.</summary>
        public static Tally Sum(IEnumerable<Tally> tallies)
        {
            var list = tallies.ToList();
            var sum = new Tally(list.All(t => t.OnTrunk));
            foreach (var t in list)
            {
                sum.TicketsDone += t.TicketsDone;
                sum.SessionsOnDone += t.SessionsOnDone;
                foreach (var (key, count) in t.Errored) sum.Errored[key] = sum.Errored.GetValueOrDefault(key) + count;

                if (t.OnTrunk) continue;
                sum.Merged += t.Merged;
                sum.FixUpSessions += t.FixUpSessions;
                sum.FixUpCostUsd += t.FixUpCostUsd;
                sum.FixUpUnpriced += t.FixUpUnpriced;
                sum.Builds += t.Builds;
                sum.Conflicts += t.Conflicts;
            }

            return sum;
        }

        public Period ToPeriod()
        {
            var top = Errored
                .OrderByDescending(e => e.Value).ThenBy(e => e.Key, StringComparer.Ordinal)
                .Take(TopCount)
                .Select(e => new ErroredTicket(e.Key, e.Value))
                .ToList();

            return new Period(
                TicketsDone, SessionsOnDone, TicketsDone == 0 ? null : (double)SessionsOnDone / TicketsDone,
                Errored.Values.Sum(), top,
                OnTrunk ? null : PullRequestsOf());
        }

        private PullRequests PullRequestsOf() => new(
            Merged, FixUpSessions, FixUpCostUsd, FixUpUnpriced, Builds, Conflicts,
            Merged == 0 ? null : (double)FixUpSessions / Merged,
            Merged == 0 ? null : FixUpCostUsd / Merged,
            Merged == 0 ? null : (double)Builds / Merged,
            Merged == 0 ? null : (double)Conflicts / Merged);
    }
}
