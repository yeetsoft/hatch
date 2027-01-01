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
    /// The issues in <paramref name="whole"/> are read with every change, <paramref name="since"/> or not.
    /// </summary>
    public static async Task<ILookup<long, PauseHistory.Change>> ReadAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since = null,
        IReadOnlyCollection<long>? whole = null)
    {
        var uncut = whole ?? [];
        var rows = await db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.PriorityChanged && ids.Contains(e.IssueId)
                && (since == null || e.At >= since || uncut.Contains(e.IssueId)))
            .Select(e => new { e.IssueId, e.Id, e.At, e.Payload, e.Actor })
            .ToListAsync(ct);

        var changes = new List<PauseHistory.Change>(rows.Count);
        foreach (var e in rows)
        {
            if (BoardHealthTrail.Sides(e.Payload) is not { } sides) continue;
            if (!PriorityLevels.TryParseOwn(sides.From, out var from)) continue;
            if (!PriorityLevels.TryParseOwn(sides.To, out var to)) continue;
            var (fromSetter, toSetter) = BoardHealthTrail.Setters(e.Payload);
            changes.Add(new PauseHistory.Change(e.IssueId, e.Id, e.At, from, to, e.Actor, fromSetter, toSetter));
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
    /// level, an ancestor's (<see cref="PriorityTree.PriorityHistoryChain"/>) or its own project's level
    /// (<see cref="PriorityTree.ProjectOf"/>, never an ancestor's project's). Two statements, the issues' and
    /// the projects'. <see cref="BoardHealthReport.Pauses.None"/> for no ids, and then nothing is read.
    /// <paramref name="since"/> is as for <see cref="ReadAsync"/>: no instant before it may be asked about.
    /// The tree needs only <see cref="PriorityTree.PriorityHistoryChain"/>, <see cref="PriorityTree.HonoursSetter"/>
    /// and <see cref="PriorityTree.ProjectOf"/> (<see cref="PriorityTree.ForChainsAsync"/> answers all three).
    /// </summary>
    public static async Task<BoardHealthReport.Pauses> ForAsync(
        HatchContext db, PriorityTree tree, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since = null)
    {
        if (ids.Count == 0) return BoardHealthReport.Pauses.None;

        var (chains, changes, spans, _) = await HistoryAsync(db, tree, ids, ct, since);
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

        var (chains, changes, spans, _) = await HistoryAsync(db, tree, ids, ct, since: from);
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
    /// <remarks>
    /// An ancestor in another project (<see cref="PriorityTree.HistoryLink.Across"/>) stands in a chain under a
    /// key of its own, one for each project that reads it, with its changes as that project reads them - see
    /// <see cref="Judged"/>. <c>Walks</c> holds the same links, in the same order, under their real ids.
    /// </remarks>
    private static async Task<(
        IReadOnlyDictionary<long, IReadOnlyList<(long Id, int? Priority)>> Chains,
        ILookup<long, PauseHistory.Change> Changes,
        IReadOnlyDictionary<long, IReadOnlyList<PauseHistory.Span>> Spans,
        IReadOnlyDictionary<long, IReadOnlyList<PriorityTree.HistoryLink>> Walks)> HistoryAsync(
        HatchContext db, PriorityTree tree, IReadOnlyCollection<long> ids, CancellationToken ct, DateTimeOffset? since)
    {
        var walks = ids.Distinct().ToDictionary(id => id, id => tree.PriorityHistoryChain(id));
        var links = walks.Values.SelectMany(w => w).ToList();
        var read = await ReadAsync(
            db, links.Select(l => l.Id).Distinct().ToList(), ct, since,
            whole: links.Where(l => l.Across).Select(l => l.Id).ToHashSet());
        var projects = await ProjectSpansAsync(db, ids.Select(tree.ProjectOf).Distinct().ToList(), ct, since);

        var judged = read.SelectMany(g => g).ToList();
        var keys = new Dictionary<(long Link, int Project), long>();
        var chains = new Dictionary<long, IReadOnlyList<(long Id, int? Priority)>>();
        foreach (var (id, walk) in walks)
            chains[id] = walk.Select(link =>
            {
                if (!link.Across || !read.Contains(link.Id)) return (link.Id, link.Priority);

                var pair = (link.Id, tree.ProjectOf(id));
                if (!keys.TryGetValue(pair, out var key))
                {
                    // Below zero, where no issue's id is.
                    keys[pair] = key = -(keys.Count + 1L);
                    judged.AddRange(Judged(tree, id, link.HonouredToday, read[link.Id], key));
                }

                return (key, link.Priority);
            }).ToList();

        var spans = new Dictionary<long, IReadOnlyList<PauseHistory.Span>>();
        foreach (var id in ids)
            if (projects.TryGetValue(tree.ProjectOf(id), out var list)) spans[id] = list;

        return (chains, judged.ToLookup(c => c.IssueId), spans, walks);
    }

    /// <summary>
    /// One ancestor's changes as an issue in another project reads them, under <paramref name="key"/>: a level
    /// that did not hold the issue reads as inherit. A level holds it where a session's split paused it, or where
    /// who set it is honoured in the issue's project (<see cref="PriorityTree.HonoursSetter"/>) - judged by
    /// today's authority, as the live walk judges it. Who set it is read off the change that set it, else off the
    /// change that replaced it. Where neither says, as on events written before setters were recorded, it holds
    /// only where the ancestor's level today is honoured.
    /// </summary>
    private static IEnumerable<PauseHistory.Change> Judged(
        PriorityTree tree, long issueId, bool today, IEnumerable<PauseHistory.Change> changes, long key)
    {
        bool? Holds(PauseHistory.Setter setter, int? level) =>
            setter.BySplit && level == PriorityLevels.Paused ? true
            : setter.Person is not null ? tree.HonoursSetter(setter.Person, issueId)
            : null;

        var trail = changes.OrderBy(c => c.At).ThenBy(c => c.EventId).ToList();

        // Only the first change's From is ever read, for the instants before it; each later one is the To before it.
        var held = trail.Count > 0 && (Holds(trail[0].FromSetter, trail[0].From) ?? today);
        for (var i = 0; i < trail.Count; i++)
        {
            var change = trail[i];
            var holds = Holds(change.ToSetter, change.To)
                ?? (i + 1 < trail.Count ? Holds(trail[i + 1].FromSetter, trail[i + 1].From) : null)
                ?? today;

            yield return change with { IssueId = key, From = held ? change.From : null, To = holds ? change.To : null };
            held = holds;
        }
    }

    /// <summary>
    /// One issue's stretches, as <see cref="StretchesAsync"/> reads them, and the issues that could have made
    /// them: itself and every ancestor whose pause can hold it - one in another project only where a pause of it
    /// did, or its level today is honoured. Nearest first. Two statements.
    /// </summary>
    public static async Task<(IReadOnlyList<PauseHistory.Span> Stretches, IReadOnlyList<long> Chain)> OfOneAsync(
        HatchContext db, PriorityTree tree, long id, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var (chains, changes, spans, walks) = await HistoryAsync(db, tree, [id], ct, since: from);

        var holders = walks[id].Zip(chains[id])
            .Where(link => !link.First.Across || link.First.Priority == PriorityLevels.Paused
                || changes[link.Second.Id].Any(c => c.From == PriorityLevels.Paused || c.To == PriorityLevels.Paused))
            .Select(link => link.First.Id)
            .ToList();

        return (PauseHistory.PausedStretches(chains[id], changes, from, to, spans.GetValueOrDefault(id)), holders);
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
