using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The priority changes <see cref="PauseHistory"/> folds, read in one statement.</summary>
internal static class PauseTrail
{
    /// <summary>
    /// Every priority change of these issues, whatever project they are in: a
    /// parent the caller cannot see still pauses a card they can. The changes
    /// stay on the server; only the time worked out from them leaves it. A
    /// payload that names no level on a side it carries is skipped.
    /// <paramref name="since"/>, when given, drops the changes before it in the same statement.
    /// That is exact for a caller that asks only about instants at or after it:
    /// <see cref="PauseHistory"/> answers an instant before the first change it holds with that
    /// change's <c>From</c>, which is what the dropped changes left in force, and with no change
    /// at all with the level on the row today, which then has held since <paramref name="since"/>.
    /// </summary>
    public static async Task<ILookup<long, PauseHistory.Change>> ReadAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since = null)
    {
        var rows = await db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged && ids.Contains(e.IssueId)
                && (since == null || e.At >= since))
            .Select(e => new { e.IssueId, e.Id, e.At, e.Payload, e.Actor })
            .ToListAsync(ct);

        var changes = new List<PauseHistory.Change>(rows.Count);
        foreach (var e in rows)
        {
            if (BoardHealthTrail.Sides(e.Payload) is not { } sides) continue;
            if (!PriorityLevels.TryParseOwn(sides.From, out var from)) continue;
            if (!PriorityLevels.TryParseOwn(sides.To, out var to)) continue;
            changes.Add(new PauseHistory.Change(e.IssueId, e.Id, e.At, from, to, e.Actor));
        }

        return changes.ToLookup(c => c.IssueId);
    }

    /// <summary>
    /// When each of these projects was paused, as <see cref="PauseHistory.Span"/>s, in one statement: a
    /// span for each <c>priority_changed</c> event whose <c>from</c> was paused, from when that level was set
    /// (<c>since</c>, none read as the beginning of time) to the event, and one from <c>PriorityAt</c> to
    /// forever where the project is paused now. An event going <em>to</em> paused is not read: the span it
    /// starts is closed by the next event, or is the one paused now. Read past the caller's scope, as
    /// <see cref="ReadAsync"/> is: only seconds worked out from the spans leave.
    /// <paramref name="since"/>, when given, drops the events before it, exact for a caller that asks
    /// only about instants at or after it. A project with no pause has no entry.
    /// </summary>
    public static async Task<IReadOnlyDictionary<int, IReadOnlyList<PauseHistory.Span>>> ProjectSpansAsync(
        HatchContext db, IReadOnlyCollection<int> projectIds, CancellationToken ct, DateTimeOffset? since = null)
    {
        var rows = await db.Projects.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.Priority,
                p.PriorityAt,
                Events = db.ProjectEvents.IgnoreQueryFilters().AsNoTracking()
                    .Where(e => e.ProjectId == p.Id && e.Kind == EfHatchProjectEvent.PriorityChanged
                        && (since == null || e.At >= since))
                    .Select(e => new { e.At, e.Payload })
                    .ToList(),
            })
            .ToListAsync(ct);

        var spans = new Dictionary<int, IReadOnlyList<PauseHistory.Span>>();
        foreach (var p in rows)
        {
            var list = new List<PauseHistory.Span>();
            foreach (var e in p.Events)
            {
                if (ChangeOf(e.Payload) is not { } change || change.From != ProjectPriorities.Paused) continue;
                list.Add(new PauseHistory.Span(change.Since ?? DateTimeOffset.MinValue, e.At));
            }

            if (p.Priority == ProjectPriorities.Paused)
                list.Add(new PauseHistory.Span(p.PriorityAt ?? DateTimeOffset.MinValue, DateTimeOffset.MaxValue));

            if (list.Count > 0) spans[p.Id] = list;
        }

        return spans;
    }

    /// <summary>The <c>from</c> and <c>since</c> of a project's level change; null where the payload will not parse.</summary>
    private static (string? From, DateTimeOffset? Since)? ChangeOf(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: System.Text.Json.JsonValueKind.Object } json) return null;

        var from = json.TryGetProperty("from", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.String ? f.GetString() : null;
        DateTimeOffset? since = json.TryGetProperty("since", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.String
            && DateTimeOffset.TryParse(s.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;
        return (from, since);
    }

    /// <summary>
    /// When each of these issues was paused, as <see cref="BoardHealthReport.Pauses"/> answers it: by its own
    /// level, an ancestor's (<see cref="PriorityTree.PriorityChain"/>) or its own project's level
    /// (<see cref="PriorityTree.ProjectOf"/>, never an ancestor's project's). Two statements, the issues' and
    /// the projects'. <see cref="BoardHealthReport.Pauses.None"/> for no ids, and then nothing is read.
    /// <paramref name="since"/> is as for <see cref="ReadAsync"/>: no instant before it may be asked about.
    /// The tree needs only <see cref="PriorityTree.PriorityChain"/> and <see cref="PriorityTree.ProjectOf"/>
    /// (<see cref="PriorityTree.ForChainsAsync"/> answers both).
    /// </summary>
    public static async Task<BoardHealthReport.Pauses> ForAsync(
        HatchContext db, PriorityTree tree, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since = null)
    {
        if (ids.Count == 0) return BoardHealthReport.Pauses.None;

        var (chains, changes, spans) = await HistoryAsync(db, tree, ids, ct, since);
        return BoardHealthReport.PausesOf(chains, changes, spans);
    }

    /// <summary>
    /// The stretches between <paramref name="from"/> and <paramref name="to"/> each of these issues was paused,
    /// by issue id and as <see cref="ForAsync"/> reads a pause; an issue never paused in it has no entry. Two
    /// statements, the issues' and the projects', and none for no ids.
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, IReadOnlyList<PauseHistory.Span>>> StretchesAsync(
        HatchContext db, PriorityTree tree, IReadOnlyCollection<long> ids, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct)
    {
        var stretches = new Dictionary<long, IReadOnlyList<PauseHistory.Span>>();
        if (ids.Count == 0) return stretches;

        var (chains, changes, spans) = await HistoryAsync(db, tree, ids, ct, since: from);
        foreach (var (id, chain) in chains)
        {
            var paused = PauseHistory.PausedStretches(chain, changes, from, to, spans.GetValueOrDefault(id));
            if (paused.Count > 0) stretches[id] = paused;
        }

        return stretches;
    }

    /// <summary>
    /// What a pause of these issues is worked out from: each one's chain, the priority changes along every
    /// chain, and the stretches each one's own project was paused. Two statements.
    /// </summary>
    private static async Task<(
        IReadOnlyDictionary<long, IReadOnlyList<(long Id, int? Priority)>> Chains,
        ILookup<long, PauseHistory.Change> Changes,
        IReadOnlyDictionary<long, IReadOnlyList<PauseHistory.Span>> Spans)> HistoryAsync(
        HatchContext db, PriorityTree tree, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since)
    {
        var chains = ids.Distinct().ToDictionary(id => id, id => tree.PriorityChain(id));
        var changes = await ReadAsync(
            db, chains.Values.SelectMany(c => c).Select(link => link.Id).Distinct().ToList(), ct, since);
        var projects = await ProjectSpansAsync(db, ids.Select(tree.ProjectOf).Distinct().ToList(), ct, since);

        var spans = new Dictionary<long, IReadOnlyList<PauseHistory.Span>>();
        foreach (var id in ids)
            if (projects.TryGetValue(tree.ProjectOf(id), out var list)) spans[id] = list;

        return (chains, changes, spans);
    }

    /// <summary>
    /// <see cref="ForAsync"/> over the issues in <paramref name="needs"/>, from the earliest instant any of them
    /// may be asked about. <see cref="BoardHealthReport.Pauses.None"/>, with nothing read, when it is empty.
    /// </summary>
    public static async Task<BoardHealthReport.Pauses> ForNeedsAsync(
        HatchContext db, PriorityTree tree, IReadOnlyDictionary<long, DateTimeOffset> needs, CancellationToken ct) =>
        needs.Count == 0
            ? BoardHealthReport.Pauses.None
            : await ForAsync(db, tree, needs.Keys.ToList(), ct, needs.Values.Min());

    /// <summary>
    /// How long each of these issues was paused between two instants, as
    /// <see cref="FlowReport.Fold"/> asks it. <paramref name="needs"/> is
    /// <see cref="FlowReport.PauseNeeds"/>'s answer: an issue not in it reads as
    /// never paused, and no instant before its own may be asked about. Nothing
    /// is read when there is nothing to ask.
    /// </summary>
    public static async Task<Func<long, DateTimeOffset, DateTimeOffset, TimeSpan>> BetweenAsync(
        HatchContext db, PriorityTree tree, IReadOnlyDictionary<long, DateTimeOffset> needs, CancellationToken ct) =>
        (await ForNeedsAsync(db, tree, needs, ct)).Between;
}
