using System.Text.Json;
using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The reads behind the board health fold, bounded in the query: the window's
/// own read (<see cref="BoardHealthController"/>) and the kept thirty-day one
/// (<see cref="WaitHistory"/>) both go through here, so the two cut an issue's
/// trail the same way. Every read runs on the context it is given and so on
/// that caller's own query filters, except where <c>everyProject</c> is passed
/// (<see cref="ColumnNormals"/>), which reads every project's.
/// </summary>
internal static class BoardHealthTrail
{
    /// <summary>One event, as the fold's inputs are cut from it.</summary>
    internal sealed record Ev(long IssueId, long Id, string Kind, DateTimeOffset At, string Actor, string? Payload);

    /// <summary>One issue's probe for one kind: the newest event before the window and, with a closed one, the first after it.</summary>
    private sealed class KindProbe
    {
        public long Id { get; init; }
        public string Kind { get; init; } = "";
        public DateTimeOffset? At { get; init; }
        public DateTimeOffset? After { get; init; }
    }

    /// <summary>A row per issue, every project the context can see: a parent outside the scope still carries a level down.</summary>
    internal static async Task<List<BoardHealthReport.Issue>> IssuesAsync(HatchContext db, CancellationToken ct) =>
        (await db.Issues.AsNoTracking()
                .Select(i => new
                {
                    i.Id,
                    i.ParentId,
                    i.ProjectId,
                    ProjectKey = i.Project!.Key,
                    i.Number,
                    i.Type,
                    i.StatusId,
                    i.Rank,
                    i.CreatedAt,
                    i.CreatedBy,
                    i.PreApproval,
                    i.PullRequestUrl,
                })
                .ToListAsync(ct))
            .Select(i => new BoardHealthReport.Issue(
                new TimelineReport.Row(
                    i.Id, i.ParentId, i.ProjectId, i.ProjectKey, i.Number, i.Type,
                    i.StatusId, i.Rank, i.CreatedAt, i.CreatedBy),
                i.PreApproval,
                !string.IsNullOrWhiteSpace(i.PullRequestUrl)))
            .ToList();

    /// <summary>
    /// The same rows as <see cref="IssuesAsync"/>, taken off the house-wide
    /// <paramref name="tree"/> a poll has already read, with the caller's own scope applied here:
    /// <paramref name="db"/>'s <see cref="HatchContext.CanSeeProject"/> is the test the query
    /// filter opens with, as <see cref="IssueClaims.LineageAsync"/> applies it to a row off the
    /// same tree. In board order. A row the tree holds no health facts for is left out.
    /// With <paramref name="everyProject"/> the caller's scope is not applied and every project's
    /// rows come back, for a report that reads the house's tree and narrows its answer itself.
    /// </summary>
    internal static List<BoardHealthReport.Issue> IssuesFrom(PriorityTree tree, HatchContext db, bool everyProject = false)
    {
        var issues = new List<BoardHealthReport.Issue>();
        foreach (var id in tree.OrderedIds)
        {
            if (!tree.TryGet(id, out var row) || tree.Health(id) is not { } facts) continue;

            var family = tree.TryGetFamily(id, out var f) ? f : default;
            var projectId = tree.ProjectOf(id);
            if (!everyProject && !db.CanSeeProject(projectId)) continue;

            issues.Add(new BoardHealthReport.Issue(
                new TimelineReport.Row(
                    id, row.ParentId, projectId, facts.ProjectKey, facts.Number, family.Type,
                    family.StatusId, facts.Rank, facts.CreatedAt, facts.CreatedBy),
                row.PreApproval,
                facts.HasPullRequestUrl));
        }

        return issues;
    }

    /// <summary>
    /// Every project's rows off the tree, whatever the caller may see: what
    /// <see cref="ColumnNormals"/> reads, since its figure is the house's and not the caller's.
    /// </summary>
    internal static List<TimelineReport.Row> RowsFrom(PriorityTree tree)
    {
        var rows = new List<TimelineReport.Row>();
        foreach (var id in tree.OrderedIds)
        {
            if (!tree.TryGet(id, out var row) || tree.Health(id) is not { } facts || !tree.TryGetFamily(id, out var family)) continue;

            rows.Add(new TimelineReport.Row(
                id, row.ParentId, family.ProjectId, facts.ProjectKey, facts.Number, family.Type,
                family.StatusId, facts.Rank, facts.CreatedAt, facts.CreatedBy));
        }

        return rows;
    }

    /// <summary>The status changes from <paramref name="since"/>, with the newest one before it for each issue.</summary>
    internal static async Task<List<BoardHealthReport.Move>> MovesAsync(
        HatchContext db, DateTimeOffset since, HashSet<string>? scope, CancellationToken ct) =>
        (await ReadAsync(db, [EfHatchIssueEvent.StatusChanged], since, scope, null, ct))
            .Select(e => new BoardHealthReport.Move(e.IssueId, e.Id, e.At, e.Actor, e.Payload))
            .ToList();

    /// <summary>
    /// The pre-approval changes of every issue from <paramref name="since"/>, with the newest one before it for each.
    /// <paramref name="everyProject"/> reads every project's and not the caller's own, as <see cref="ReadAsync"/> does.
    /// </summary>
    internal static async Task<List<BoardHealthReport.PreApprovalChange>> LevelsAsync(
        HatchContext db, DateTimeOffset since, CancellationToken ct, bool everyProject = false)
    {
        var levels = new List<BoardHealthReport.PreApprovalChange>();
        foreach (var e in await ReadAsync(db, [EfHatchIssueEvent.PreApprovalChanged], since, null, null, ct, everyProject: everyProject))
        {
            if (Sides(e.Payload) is not { } sides) continue;
            levels.Add(new BoardHealthReport.PreApprovalChange(
                e.IssueId, e.Id, e.At, sides.From ?? PreApprovalLevels.InheritName, sides.To ?? PreApprovalLevels.InheritName));
        }

        return levels;
    }

    /// <summary>
    /// The pull request record changes from <paramref name="since"/>, with the newest one before it for each issue.
    /// <paramref name="everyProject"/> reads every project's and not the caller's own, as <see cref="ReadAsync"/> does.
    /// </summary>
    internal static async Task<List<BoardHealthReport.PullRequestChange>> RecordsAsync(
        HatchContext db, DateTimeOffset since, HashSet<string>? scope, CancellationToken ct, bool everyProject = false)
    {
        var records = new List<BoardHealthReport.PullRequestChange>();
        foreach (var e in await ReadAsync(db, [EfHatchIssueEvent.PullRequestChanged], since, scope, null, ct, everyProject: everyProject))
        {
            if (Sides(e.Payload) is not { } sides) continue;
            records.Add(new BoardHealthReport.PullRequestChange(
                e.IssueId, e.Id, e.At, !string.IsNullOrWhiteSpace(sides.From), !string.IsNullOrWhiteSpace(sides.To)));
        }

        return records;
    }

    /// <summary>
    /// The events of these kinds at or after <paramref name="since"/>, plus, for
    /// each issue, the newest one of them before it - which is the state the
    /// window opens on. Bounded in the query, so history older than that is
    /// never loaded.
    /// </summary>
    /// <remarks>
    /// <para>Three reads, not one filter. The window is a range on the event
    /// indexes. The older ones are driven from <c>Issues</c>: for each issue and
    /// kind, one probe of (<c>IssueId</c>, <c>Kind</c>, <c>At</c>) for the time of
    /// the newest event before <paramref name="since"/>, and then one read of the
    /// rows at those times, which settles a tie by <c>Id</c>. The probe reads
    /// every issue, visible or not, and the read of the rows applies the
    /// caller's project visibility, so what is returned is the same. An <c>OR</c> against a per-row subquery cannot use an index,
    /// so the filter this replaced visited every event of these kinds.</para>
    /// <para>The newest is the latest by <c>At</c>, then by <c>Id</c>, over every
    /// kind asked for. <paramref name="olderOnlyIf"/> keeps it only when it is
    /// of this kind, so a take that a later release closed before the window is
    /// dropped and not read as open.</para>
    /// <para><paramref name="until"/> closes the window, for a report that folds a
    /// range and not an open-ended tail. The window then ends at <paramref name="until"/>
    /// inclusive - a change at that instant opens a stretch the fold counts - and,
    /// for each issue with no event of these kinds at or before it, the first one
    /// after it is read too: that move's <c>from</c> is the column the issue stood
    /// in throughout. One is enough, and later ones are never read. Left null, the
    /// statements are the ones above and nothing changes. It has no meaning beside
    /// <paramref name="olderOnlyIf"/>, which decides what to keep of the newest
    /// before the window, so naming both is refused.</para>
    /// <para><paramref name="wholeInstant"/> keeps, for each issue, every row at the
    /// newest instant before <paramref name="since"/>, and not only the one with the
    /// highest <c>Id</c>. Two moves at one instant make a stay of no length that the
    /// fold drops, and which of them is the last decides whether the stay before
    /// merges with the one after. It has no meaning beside <paramref name="olderOnlyIf"/>,
    /// which keeps one event, so naming both is refused. Left false, the rows are the
    /// ones it always read.</para>
    /// <para>An event whose payload names no column on either side is dropped by
    /// the fold's parser, and a cut keeps only the newest before the window; if
    /// that one were such an event the state before it would be lost. Every writer
    /// goes through <c>IssueEventPayload.StatusChanged</c>, which writes both
    /// sides, so none exists; this has not been checked against production rows.</para>
    /// <para><paramref name="everyProject"/> reads the window, the issues the probe is
    /// driven from and the rows at an instant on every project and not the caller's
    /// own, for a figure that is the house's and not the caller's. The probe already
    /// read every issue; only the rows returned differ. Left false, the statements
    /// are the ones above.</para>
    /// </remarks>
    internal static async Task<List<Ev>> ReadAsync(
        HatchContext db, string[] kinds, DateTimeOffset since, HashSet<string>? scope, List<long>? issueIds,
        CancellationToken ct, string? olderOnlyIf = null, DateTimeOffset? until = null, bool wholeInstant = false,
        bool everyProject = false)
    {
        if (until is not null && olderOnlyIf is not null)
            throw new ArgumentException("until and olderOnlyIf have no meaning together", nameof(until));
        if (wholeInstant && olderOnlyIf is not null)
            throw new ArgumentException("wholeInstant and olderOnlyIf have no meaning together", nameof(wholeInstant));

        var window = Events(db, everyProject)
            .Where(e => e.At >= since && kinds.Contains(e.Kind));

        if (until is { } closed) window = window.Where(e => e.At <= closed);

        var drivers = Issues(db, everyProject);

        if (scope is not null)
        {
            var keys = scope.ToList();
            window = window.Where(e => keys.Contains(e.Issue!.Project!.Key));
            drivers = drivers.Where(i => keys.Contains(i.Project!.Key));
        }

        if (issueIds is not null)
        {
            window = window.Where(e => issueIds.Contains(e.IssueId));
            drivers = drivers.Where(i => issueIds.Contains(i.Id));
        }

        var found = await window
            .Select(e => new Ev(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
            .ToListAsync(ct);

        // One probe per issue and kind: the time of the newest event before the
        // window, as a correlated scalar MAX, which Postgres answers with one
        // backward probe of (IssueId, Kind, At). Two shapes were tried and
        // dropped: ORDER BY At, Id LIMIT 1 is matched exactly by the table-wide
        // (At, Id) index, which the planner then walks backward for every issue
        // that has no earlier event of the kind; and an At = (max) join is
        // flattened into a scan of every older event of the kind. The opt-out of the
        // query filters is query-wide, so the probe reads every issue and not just
        // the caller's; it only finds instants, and the read of the rows below
        // applies the caller's own filter, so nothing hidden is returned. It is keyed to a
        // driver's own id, and the drivers are board issues where a list must not be
        // counted, so it takes no BoardsOnly of its own: that would join every driver's
        // events to their issue and project again, once per driver.
        var newest = new Dictionary<(long IssueId, string Kind), DateTimeOffset>();
        var after = new Dictionary<(long IssueId, string Kind), DateTimeOffset>();
        // One statement for every kind: a probe pass per kind, joined with UNION ALL,
        // so the claims read's four kinds are one trip and not four. Each pass is the
        // statement it was; the kind is a column of its own to tell them apart.
        IQueryable<KindProbe>? probes = null;
        foreach (var kind in kinds)
        {
            var k = kind;
            // With a closed window the same statement also probes the first event
            // after it, one column more. Without one it is the statement it always
            // was: a second shape, not a null parameter, so the SQL does not change.
            var pass = until is { } closes
                ? drivers
                    .Select(i => new KindProbe
                    {
                        Id = i.Id,
                        Kind = k,
                        At = db.IssueEvents.IgnoreQueryFilters()
                            .Where(x => x.IssueId == i.Id && x.Kind == k && x.At < since)
                            .Max(x => (DateTimeOffset?)x.At),
                        After = db.IssueEvents.IgnoreQueryFilters()
                            .Where(x => x.IssueId == i.Id && x.Kind == k && x.At > closes)
                            .Min(x => (DateTimeOffset?)x.At),
                    })
                : drivers
                    .Select(i => new KindProbe
                    {
                        Id = i.Id,
                        Kind = k,
                        At = db.IssueEvents.IgnoreQueryFilters()
                            .Where(x => x.IssueId == i.Id && x.Kind == k && x.At < since)
                            .Max(x => (DateTimeOffset?)x.At),
                        After = null,
                    });
            probes = probes is null ? pass : probes.Concat(pass);
        }

        if (probes is not null)
        {
            foreach (var p in await probes.ToListAsync(ct))
            {
                if (p.At is { } at) newest[(p.Id, p.Kind)] = at;
                if (p.After is { } later) after[(p.Id, p.Kind)] = later;
            }
        }

        if (newest.Count > 0)
        {
            // The rows at those instants for those issues: the probed ones, and any
            // other of the same kind at the same instant, so the tie is settled by
            // Id here. A few more that match an instant but not their own issue's
            // are dropped below.
            var instants = newest.Values.Distinct().ToList();
            var owners = newest.Keys.Select(k => k.IssueId).Distinct().ToList();
            var atThose = await Events(db, everyProject)
                .Where(e => kinds.Contains(e.Kind) && owners.Contains(e.IssueId) && instants.Contains(e.At) && e.At < since)
                .Select(e => new Ev(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
                .ToListAsync(ct);

            var atProbed = atThose
                .Where(e => newest.TryGetValue((e.IssueId, e.Kind), out var at) && at == e.At)
                .ToList();

            if (wholeInstant)
            {
                // Every row at the issue's newest instant over the kinds asked for.
                foreach (var g in atProbed.GroupBy(e => e.IssueId))
                {
                    var instant = g.Max(e => e.At);
                    found.AddRange(g.Where(e => e.At == instant));
                }
            }
            else
            {
                var latestOfKind = atProbed
                    .GroupBy(e => (e.IssueId, e.Kind))
                    .Select(g => g.OrderByDescending(e => e.Id).First());

                foreach (var latest in latestOfKind
                             .GroupBy(e => e.IssueId)
                             .Select(g => g.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).First()))
                {
                    if (olderOnlyIf is null || latest.Kind == olderOnlyIf) found.Add(latest);
                }
            }
        }

        if (until is { } end && after.Count > 0)
        {
            // An issue with nothing at or before the end of the window stood in
            // its first move's from column throughout: read that one move. Only
            // issues with a first event after the end and none before it get here.
            var seen = found.Select(e => e.IssueId).ToHashSet();
            var bare = after.Where(a => !seen.Contains(a.Key.IssueId)).ToList();

            if (bare.Count > 0)
            {
                var instants = bare.Select(a => a.Value).Distinct().ToList();
                var owners = bare.Select(a => a.Key.IssueId).Distinct().ToList();
                var atThose = await Events(db, everyProject)
                    .Where(e => kinds.Contains(e.Kind) && owners.Contains(e.IssueId) && instants.Contains(e.At) && e.At > end)
                    .Select(e => new Ev(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
                    .ToListAsync(ct);

                // The earliest across kinds, by At and then Id, the fold's order.
                var wanted = bare.ToDictionary(a => (a.Key.IssueId, a.Key.Kind), a => a.Value);
                found.AddRange(atThose
                    .Where(e => wanted.TryGetValue((e.IssueId, e.Kind), out var at) && at == e.At)
                    .GroupBy(e => e.IssueId)
                    .Select(g => g.OrderBy(e => e.At).ThenBy(e => e.Id).First()));
            }
        }

        return found;
    }

    /// <summary>
    /// Every event of one kind on one issue at the newest instant before
    /// <paramref name="before"/>, or none when it has nothing earlier. One probe
    /// of (<c>IssueId</c>, <c>Kind</c>, <c>At</c>) for the instant, and one read of
    /// the rows at it, so a long history is never read. It runs on the caller's
    /// own query filters, as the issue it is asked about is one the caller has
    /// already read - unless <paramref name="everyProject"/> is set, as in
    /// <see cref="ReadAsync"/>.
    /// </summary>
    internal static async Task<List<Ev>> EarlierAsync(
        HatchContext db, string kind, long issueId, DateTimeOffset before, CancellationToken ct, bool everyProject = false)
    {
        var at = await Events(db, everyProject)
            .Where(e => e.IssueId == issueId && e.Kind == kind && e.At < before)
            .MaxAsync(e => (DateTimeOffset?)e.At, ct);

        if (at is not { } instant) return [];

        return await Events(db, everyProject)
            .Where(e => e.IssueId == issueId && e.Kind == kind && e.At == instant)
            .Select(e => new Ev(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
            .ToListAsync(ct);
    }

    /// <summary>Events, on the caller's own filters, or on every project's when <paramref name="everyProject"/> is set.</summary>
    private static IQueryable<EfHatchIssueEvent> Events(HatchContext db, bool everyProject) =>
        everyProject ? db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking() : db.IssueEvents.AsNoTracking();

    /// <summary>Issues, on the caller's own filters, or on every project's when <paramref name="everyProject"/> is set.</summary>
    private static IQueryable<EfHatchIssue> Issues(HatchContext db, bool everyProject) =>
        everyProject ? db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking() : db.Issues.AsNoTracking();

    /// <summary>
    /// The state rows of these runners at or after <paramref name="from"/>, plus
    /// for each name the newest one before it, in time order. One statement
    /// whatever the fleet: a lateral probe of (<c>Runner</c>, <c>At</c>, <c>Id</c>)
    /// for each name, so a long history is never read and a runner added does
    /// not add a statement.
    /// </summary>
    internal static async Task<List<EfHatchRunnerState>> RunnerStatesAsync(
        HatchContext db, List<string> names, DateTimeOffset from, CancellationToken ct)
    {
        var distinct = names.Distinct(StringComparer.Ordinal).ToArray();

        // The in-memory provider the controller tests run on takes no raw SQL: the same rows, by LINQ.
        var rows = db.Database.IsRelational()
            ? await db.RunnerStates.FromSqlRaw(StatesSql, distinct, from).AsNoTracking().ToListAsync(ct)
            : await db.RunnerStates.AsNoTracking()
                .Where(s => distinct.Contains(s.Runner) && (s.At >= from
                    || s.Id == db.RunnerStates
                        .Where(x => x.Runner == s.Runner && x.At < from)
                        .OrderByDescending(x => x.At).ThenByDescending(x => x.Id)
                        .Select(x => (long?)x.Id)
                        .FirstOrDefault()))
                .ToListAsync(ct);

        return rows.OrderBy(s => s.At).ThenBy(s => s.Id).ToList();
    }

    // The window, then for each name one backward probe of (Runner, At, Id): the
    // newest row before it. A GROUP BY or ROW_NUMBER over the older rows would read
    // every one of them, and an OR against a per-row subquery cannot use the index.
    // {0} is the names, {1} the start of the window.
    private const string StatesSql =
        "SELECT w.* FROM " + HatchContext.Schema + "." + "\"RunnerStates\" w " +
        "WHERE w.\"At\" >= {1} AND w.\"Runner\" = ANY({0}) " +
        "UNION ALL " +
        "SELECT p.* FROM unnest({0}::text[]) AS n(name) " +
        "CROSS JOIN LATERAL (" +
        "SELECT x.* FROM " + HatchContext.Schema + "." + "\"RunnerStates\" x " +
        "WHERE x.\"Runner\" = n.name AND x.\"At\" < {1} " +
        "ORDER BY x.\"At\" DESC, x.\"Id\" DESC LIMIT 1) p";

    private const string IdleReasonsSql =
        "SELECT w.* FROM " + HatchContext.Schema + "." + "\"RunnerIdleReasons\" w " +
        "WHERE w.\"At\" >= {1} AND w.\"Runner\" = ANY({0}) " +
        "UNION ALL " +
        "SELECT p.* FROM unnest({0}::text[]) AS n(name) " +
        "CROSS JOIN LATERAL (" +
        "SELECT x.* FROM " + HatchContext.Schema + "." + "\"RunnerIdleReasons\" x " +
        "WHERE x.\"Runner\" = n.name AND x.\"At\" < {1} " +
        "ORDER BY x.\"At\" DESC, x.\"Id\" DESC LIMIT 1) p";

    /// <summary>
    /// The idle reasons of these runners at or after <paramref name="from"/>, plus
    /// for each name the newest one before it, in time order. The same shape as
    /// <see cref="RunnerStatesAsync"/>.
    /// </summary>
    internal static async Task<List<EfHatchRunnerIdleReason>> RunnerIdleReasonsAsync(
        HatchContext db, List<string> names, DateTimeOffset from, CancellationToken ct)
    {
        var distinct = names.Distinct(StringComparer.Ordinal).ToArray();

        var rows = db.Database.IsRelational()
            ? await db.RunnerIdleReasons.FromSqlRaw(IdleReasonsSql, distinct, from).AsNoTracking().ToListAsync(ct)
            : await db.RunnerIdleReasons.AsNoTracking()
                .Where(s => distinct.Contains(s.Runner) && (s.At >= from
                    || s.Id == db.RunnerIdleReasons
                        .Where(x => x.Runner == s.Runner && x.At < from)
                        .OrderByDescending(x => x.At).ThenByDescending(x => x.Id)
                        .Select(x => (long?)x.Id)
                        .FirstOrDefault()))
                .ToListAsync(ct);

        return rows.OrderBy(s => s.At).ThenBy(s => s.Id).ToList();
    }

    /// <summary>
    /// Who set each side of a priority change payload (<see cref="PriorityWrites.Payload"/>): nobody recorded on a
    /// side of an event written before setters were, and on a payload that will not parse.
    /// </summary>
    internal static (PauseHistory.Setter From, PauseHistory.Setter To) Setters(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return default;

        PauseHistory.Setter Side(string person, string split) => new(
            json.TryGetProperty(person, out var p) && p.ValueKind == JsonValueKind.String && p.TryGetGuid(out var id) ? id : null,
            json.TryGetProperty(split, out var s) && s.ValueKind == JsonValueKind.True);

        return (Side("wasBy", "wasBySplit"), Side("by", "bySplit"));
    }

    /// <summary>The <c>from</c> and <c>to</c> of a change payload, as text; null when it will not parse.</summary>
    internal static (string? From, string? To)? Sides(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return null;

        string? Side(string name) =>
            json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        return (Side("from"), Side("to"));
    }
}
