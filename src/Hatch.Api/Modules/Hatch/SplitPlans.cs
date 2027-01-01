using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a split would do, as the plan the reader is shown and as the ids a write needs. One
/// read, so the read route and the write compute the same thing: the write calls it again
/// inside its transaction, and the two cannot differ.
/// </summary>
/// <remarks>
/// The tree and the dependencies are read across every project, since a ticket the
/// reader cannot see still waits, moves and counts. Titles come from the reader's own
/// read, so an id it returns no row for is hidden and is never named.
/// </remarks>
internal static partial class SplitPlans
{
    /// <summary>
    /// The plan for splitting the epic <paramref name="key"/> is, or sits under, or else the
    /// topmost ticket above it. A <paramref name="key"/> below that ticket counts as blocked.
    /// </summary>
    /// <param name="blocked">The tickets that cannot be finished, each under the split one and open.</param>
    /// <param name="stays">Tickets a person kept back, each under the split one.</param>
    /// <param name="cut">
    /// Plan a cut through <paramref name="key"/>, a ticket with nothing under it, in place of counting it as blocked.
    /// </param>
    /// <param name="needsOnlyWhatStays">
    /// With <paramref name="cut"/>, tickets that wait on the cut one and need only the half that stays.
    /// </param>
    public static async Task<SplitRead> ReadAsync(
        HatchContext db, IActorDirectory actors, IssueClaims claims, Dispatch dispatch, TimeProvider time,
        string key, string[]? blocked, string[]? stays, CancellationToken ct,
        bool cut = false, string[]? needsOnlyWhatStays = null)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return SplitRead.Missing;

        var found = await db.Issues.AsNoTracking().BoardsOnly().WithKey(projectKey, number)
            .Select(i => (long?)i.Id)
            .FirstOrDefaultAsync(ct);
        if (found is not { } asked) return SplitRead.Missing;

        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var statuses = tree.Statuses;
        var family = await FamilyGate.ForAsync(db, actors, statuses, ct, tree, structureOnly: true);

        var rows = new Dictionary<long, (long? ParentId, string Type, string Key, int StatusId)>();
        foreach (var id in tree.OrderedIds)
            if (tree.TryGetFamily(id, out var row))
                rows[id] = (row.ParentId, row.Type, row.Key, row.StatusId);
        if (!rows.ContainsKey(asked)) return SplitRead.Missing;

        var splitId = SplitTicketOf(asked, rows);

        var below = new HashSet<long>();
        var walk = new Queue<long>([splitId]);
        while (walk.TryDequeue(out var at))
            foreach (var child in family.Children(at))
                if (child != splitId && below.Add(child))
                    walk.Enqueue(child);
        var under = tree.OrderedIds.Where(below.Contains).ToList();

        if (!cut && needsOnlyWhatStays is { Length: > 0 })
            return SplitRead.Rejected("needsOnlyWhatStays is read only with cut=true", splitId, under);

        var askedKey = rows[asked].Key;
        var leaf = family.Children(asked).Count == 0;
        var brief = "";
        List<SplitCriterionDto>? criteria = null;
        IReadOnlyList<string>? alsoSaid = null;
        if (leaf)
        {
            brief = await db.Issues.AsNoTracking().Where(i => i.Id == asked).Select(IssueBrief.TextOf).SingleAsync(ct);
            var read = AcceptanceCriteria.Read(brief);
            criteria = read.Criteria.Select((text, i) => new SplitCriterionDto(i + 1, text)).ToList();
            alsoSaid = read.AlsoSaid;
        }

        SplitRead Refused(string? shownKey, string why)
        {
            var refused = SplitRead.Refused(shownKey, why, splitId, under);
            return refused with { Plan = refused.Plan! with { Criteria = criteria, AlsoSaid = alsoSaid } };
        }

        var edges = await db.Dependencies.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .OrderBy(d => d.DependsOn!.Project!.Key).ThenBy(d => d.DependsOn!.Number)
            .Select(d => new { d.IssueId, d.DependsOnId })
            .ToListAsync(ct);

        var column = statuses.ToDictionary(s => s.Id);
        bool Finished(long id) => column[rows[id].StatusId].IsTerminal;

        var unmet = edges
            .Where(e => rows.ContainsKey(e.IssueId) && rows.ContainsKey(e.DependsOnId))
            .Where(e => !Finished(e.DependsOnId) && !DependencyGate.SharesBranch(tree, statuses, e.IssueId, e.DependsOnId))
            .Select(e => new SplitRule.Edge(e.IssueId, e.DependsOnId))
            .ToList();

        // A ticket that needs only the half that stays waits on neither the cut ticket nor a story above it.
        // Its edges go before anything is read off them; a name that holds none is refused further down.
        string? noSuchWait = null;
        if (needsOnlyWhatStays is { Length: > 0 })
        {
            var onto = new HashSet<long> { asked };
            for (var at = asked; at != splitId && rows[at].ParentId is { } above && above != splitId && onto.Add(above);)
                at = above;

            var byKey = rows.ToDictionary(r => r.Value.Key, r => r.Key, StringComparer.Ordinal);
            var texts = needsOnlyWhatStays
                .Select(text => (Text: text, Id: IssueKey.TryParse(text, out var p, out var n)
                    && byKey.TryGetValue(IssueKey.Format(p, n), out var id) ? id : (long?)null))
                .ToList();
            var ids = texts.Where(t => t.Id is not null).Select(t => t.Id!.Value).ToList();
            var seen = (await db.Issues.AsNoTracking().Where(i => ids.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct)).ToHashSet();

            foreach (var (text, id) in texts)
            {
                if (id is { } waiter && seen.Contains(waiter) && unmet.Any(e => e.IssueId == waiter && onto.Contains(e.DependsOnId)))
                    continue;

                noSuchWait = $"{text} does not wait on {askedKey}";
                break;
            }

            unmet.RemoveAll(e => seen.Contains(e.IssueId) && onto.Contains(e.DependsOnId));
        }

        // Unfinished tickets outside the split one that wait on it or on something under it.
        var outside = unmet
            .Where(e => e.IssueId != splitId && !below.Contains(e.IssueId) && !Finished(e.IssueId)
                && (e.DependsOnId == splitId || below.Contains(e.DependsOnId)))
            .ToList();

        var named = under.Append(splitId).Concat(outside.Select(e => e.IssueId)).Distinct().ToList();
        var titles = await db.Issues.AsNoTracking()
            .Where(i => named.Contains(i.Id))
            .Select(i => new { i.Id, i.Title })
            .ToDictionaryAsync(i => i.Id, i => i.Title, ct);

        bool Visible(long id) => titles.ContainsKey(id);
        string? KeyOf(long? id) => id is { } at && Visible(at) ? rows[at].Key : null;

        if (!Visible(splitId))
            return Refused(null, "The ticket this would split is in a project you cannot see.");

        var splitKey = rows[splitId].Key;
        var splitColumn = column[rows[splitId].StatusId];
        if (splitColumn.IsDeferred) return Refused(splitKey, $"{splitKey} is set aside, so there is nothing to split.");
        if (splitColumn.IsTerminal) return Refused(splitKey, $"{splitKey} is finished, so there is nothing to split.");
        if (splitColumn.IsProtected)
            return Refused(splitKey, $"{splitKey} is in \"{splitColumn.Name}\", a protected column, so it cannot be split.");

        var askedColumn = column[rows[asked].StatusId];
        if (cut)
        {
            if (!leaf) return Refused(splitKey, $"{askedKey} has tickets under it, so there is no one ticket to cut.");
            if (askedColumn.IsDeferred) return Refused(splitKey, $"{askedKey} is set aside, so there is nothing to cut.");
            if (askedColumn.IsTerminal || family.IsWaiting(asked))
                return Refused(splitKey, $"{askedKey} is finished, so there is nothing to cut.");
            if (tree.IsParked(asked)) return Refused(splitKey, $"{askedKey} is parked, so it cannot be cut.");
            if (askedColumn.IsProtected)
                return Refused(splitKey, $"{askedKey} is in \"{askedColumn.Name}\", a protected column, so it cannot be cut.");
        }

        if (noSuchWait is not null) return SplitRead.Rejected(noSuchWait, splitId, under);

        var sorted = under.Select(id =>
        {
            var held = column[rows[id].StatusId];
            var done = !held.IsDeferred && (held.IsTerminal || family.IsWaiting(id));
            return new SplitRule.Row(id, rows[id].ParentId, done, held.IsDeferred);
        }).ToList();
        var byId = sorted.ToDictionary(r => r.Id);

        var idOf = under.Where(Visible).ToDictionary(id => rows[id].Key, StringComparer.Ordinal);
        long? Named(string text) =>
            IssueKey.TryParse(text, out var p, out var n) && idOf.TryGetValue(IssueKey.Format(p, n), out var id) ? id : null;

        // A cut goes through the asked ticket, so it is not one of the blocked ones.
        var cutsSplit = cut && asked == splitId;
        long? through = cut && !cutsSplit ? asked : null;

        var stuckAt = new List<long>();
        if (!cut && asked != splitId) stuckAt.Add(asked);
        var keptIds = new List<long>();
        foreach (var (texts, into) in new[] { (blocked ?? [], stuckAt), (stays ?? [], keptIds) })
        {
            foreach (var text in texts)
            {
                if (Named(text) is not { } id) return SplitRead.Rejected($"{text} is not under {splitKey}", splitId, under);
                if (into == stuckAt && id == through)
                    return SplitRead.Rejected($"{askedKey} is the ticket being cut, so it cannot be named as blocked", splitId, under);
                if (!into.Contains(id)) into.Add(id);
            }
        }

        foreach (var id in stuckAt)
            if (!byId[id].Open) return SplitRead.Rejected($"{rows[id].Key} is not open", splitId, under);
        foreach (var id in keptIds)
            if (stuckAt.Contains(id)) return SplitRead.Rejected($"{rows[id].Key} is named as blocked and as staying", splitId, under);

        var plan = SplitRule.Work(splitId, sorted, unmet, stuckAt, keptIds, through);
        bool Moved(long id) => plan.Moved.ContainsKey(id);
        bool Moving(long id) => Moved(id) || plan.Cut.Contains(id) || id == through;

        SplitTicketDto Ticket(long id, long? waitsOn) => new(
            rows[id].Key, rows[id].Type, titles[id], KeyOf(rows[id].ParentId), column[rows[id].StatusId].Name, KeyOf(waitsOn));

        var moves = under.Where(id => Moved(id) && Visible(id)).Select(id => Ticket(id, plan.Moved[id])).ToList();

        var cuts = under.Where(id => plan.Cut.Contains(id) && Visible(id)).Select(id =>
        {
            var children = family.Children(id).Where(Visible).ToList();
            return new SplitCutDto(
                rows[id].Key, titles[id],
                children.Where(Moving).Select(c => rows[c].Key).ToList(),
                children.Where(c => !Moved(c)).Select(c => rows[c].Key).ToList());
        }).ToList();

        var staying = under.Where(id => !Moving(id) && !byId[id].Done && Visible(id)).Select(id => Ticket(id, null)).ToList();
        var doneCount = under.Count(id => !Moved(id) && byId[id].Done);

        // One row a waiter, naming the first thing it waits on, in board order.
        List<SplitWaiterDto> Waiters(Func<long, bool> on)
        {
            var first = outside.Where(e => on(e.DependsOnId) && Visible(e.IssueId) && Visible(e.DependsOnId))
                .GroupBy(e => e.IssueId)
                .ToDictionary(g => g.Key, g => g.First().DependsOnId);

            return tree.OrderedIds.Where(first.ContainsKey)
                .Select(id => new SplitWaiterDto(rows[id].Key, titles[id], rows[first[id]].Key))
                .ToList();
        }

        var hidden = named.Count(id => !Visible(id));

        string? refusal = null;
        if (under.Any(id => Moving(id) && !Visible(id)))
            refusal = "A ticket in a project you cannot see would move, so you cannot make this split.";
        else if (plan.Conflict is { } conflict)
            refusal = conflict.PartOf
                ? $"{rows[conflict.StaysId].Key} is part of {rows[conflict.MovingId].Key}, which moves whole."
                : $"{rows[conflict.StaysId].Key} waits on {rows[conflict.MovingId].Key}, which moves.";

        if (cut && refusal is null && criteria!.Count < 2)
            refusal = $"{askedKey} has fewer than two acceptance criteria, so write them into the Specification under `## Acceptance criteria` first.";

        var open = under.Where(id => byId[id].Open && !Moved(id)).ToList();
        var whole = !cut && doneCount == 0 && open.Count == 0;

        var closes = refusal is not null || cutsSplit ? null
            : whole ? "Nothing would stay to close."
            : open.Count == 0 ? $"{splitKey} has nothing left to finish."
            : open is [var only] && Visible(only) ? $"{splitKey} can close once {rows[only].Key} is done."
            : open.Count == 1 ? $"{splitKey} can close once the 1 open ticket that stays is done."
            : $"{splitKey} can close once the {open.Count} open tickets that stay are done.";

        var stuck = new List<SplitStuckDto>();
        if (!cut && stuckAt.Count == 0)
        {
            var parents = rows.ToDictionary(r => r.Key, r => r.Value.ParentId);
            var why = await SplitStuck.ReadAsync(
                db, claims, dispatch, time, tree, statuses, parents, under.Where(id => byId[id].Open && Visible(id)), ct);
            foreach (var id in under.Where(why.ContainsKey))
                stuck.Add(new SplitStuckDto(rows[id].Key, titles[id], why[id]));
        }

        var shown = new SplitPlanDto(
            splitKey, moves, cuts, staying, doneCount,
            Waiters(on => on == splitId ? cutsSplit : Moving(on)), cutsSplit ? [] : Waiters(on => on == splitId),
            stuck, hidden, whole,
            whole ? null : TitleFor(titles[splitId]), closes, refusal,
            Stamp(
                cutsSplit ? under.Append(asked) : under, rows,
                edges.Where(e => below.Contains(e.IssueId) && below.Contains(e.DependsOnId))
                    .Select(e => (e.IssueId, e.DependsOnId)),
                cut ? brief : null),
            criteria, alsoSaid,
            cut && refusal is null ? NewHalf(HalfColumn()) : null);

        SplitNewHalfDto NewHalf(EfHatchStatus where) =>
            new(cutsSplit ? "ticket" : rows[splitId].Type == "epic" ? "epic" : "parent", where.Name);

        // Its own column while the work is still being broken down, else the one that feeds
        // implementation; then left past whatever only a person, or nobody, may put work in.
        EfHatchStatus HalfColumn()
        {
            var target = Columns.LeftOfImplementation(statuses, askedColumn.Id)
                ? askedColumn
                : Columns.SendBack(statuses) ?? askedColumn;
            var board = Columns.Board(statuses);
            var at = board.FindIndex(s => s.Id == target.Id);
            while (at >= 0 && (board[at].IsProtected || board[at].IsTerminal)) at--;

            return at >= 0 ? board[at] : askedColumn;
        }

        return new SplitRead(
            false, null, shown, splitId, under, rows, column,
            plan.Moved, plan.Cut, stuckAt, Visible,
            outside.Where(e => e.DependsOnId != splitId && Moving(e.DependsOnId)).Select(e => (e.IssueId, e.DependsOnId)).ToList(),
            outside.Where(e => e.DependsOnId == splitId).Select(e => e.IssueId).Distinct().ToList(),
            unmet,
            cut && refusal is null ? HalfColumn().Id : null);
    }

    /// <summary>The ticket itself if it is an epic, else the nearest epic above, else the topmost ticket above.</summary>
    private static long SplitTicketOf(long asked, IReadOnlyDictionary<long, (long? ParentId, string Type, string Key, int StatusId)> rows)
    {
        var seen = new HashSet<long>();
        var at = asked;
        while (seen.Add(at))
        {
            var row = rows[at];
            if (row.Type == "epic" || row.ParentId is not { } parent || !rows.ContainsKey(parent)) break;
            at = parent;
        }

        return at;
    }

    /// <summary>The split ticket's title with <c>, part 2</c>, or with the part it already names counted on.</summary>
    internal static string TitleFor(string title)
    {
        var stem = title;
        var part = 2;
        if (PartSuffix().Match(title) is { Success: true } match && int.TryParse(match.Groups[2].Value, out var held) && held < int.MaxValue)
        {
            stem = match.Groups[1].Value;
            part = held + 1;
        }

        var suffix = $", part {part}";
        var room = EfHatchIssue.MaxTitleLength - suffix.Length;
        if (stem.Length > room)
            stem = stem[..(char.IsHighSurrogate(stem[room - 1]) ? room - 1 : room)].TrimEnd();

        return stem + suffix;
    }

    [GeneratedRegex(@"^(.*), part (\d+)$")]
    private static partial Regex PartSuffix();

    /// <summary>
    /// A digest of each ticket under the split one - its id, parent and column - and of each
    /// dependency between two of them, so it changes with those and with nothing else.
    /// A cut's digest also takes in the cut ticket, and the text of its brief.
    /// </summary>
    internal static string Stamp(
        IEnumerable<long> under, IReadOnlyDictionary<long, (long? ParentId, string Type, string Key, int StatusId)> rows,
        IEnumerable<(long IssueId, long DependsOnId)> edges, string? brief = null)
    {
        var text = new StringBuilder();
        foreach (var id in under.Order())
            text.Append(id).Append(':').Append(rows[id].ParentId).Append(':').Append(rows[id].StatusId).Append('\n');
        foreach (var (issue, on) in edges.Order())
            text.Append(issue).Append('>').Append(on).Append('\n');
        text.Append(brief);

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}

/// <summary>
/// What <see cref="SplitPlans.ReadAsync"/> found: an outcome that is no plan (<see cref="NotFound"/>, or
/// <see cref="BadRequest"/> with its sentence), a plan that is a refusal and nothing more, or the plan with
/// the ids a write needs.
/// </summary>
/// <param name="NotFound">The key is no ticket the reader may ask about.</param>
/// <param name="BadRequest">A named ticket is not under the split one, or is not open, or is named twice; the sentence.</param>
/// <param name="Plan">What the reader is shown. Null on <paramref name="NotFound"/> and <paramref name="BadRequest"/>.</param>
/// <param name="SplitId">The ticket being split, on every outcome but <paramref name="NotFound"/>.</param>
/// <param name="Under">
/// Every ticket under the split one, in board order, on every outcome but <paramref name="NotFound"/>: the write
/// judges a key by the whole family, whatever the plan answers.
/// </param>
/// <param name="Rows">Each ticket's parent, type, key and column, by id.</param>
/// <param name="Column">Each column, by id.</param>
/// <param name="Moved">Each ticket that moves whole, and the ticket it waits on, or null where it only follows its parent or was named blocked.</param>
/// <param name="Cut">The tickets on the way down that are split in two.</param>
/// <param name="Stuck">The tickets that stand in as blocked: the one asked about where it is below the split ticket, and each named.</param>
/// <param name="Visible">Whether the reader may see the ticket, by id.</param>
/// <param name="Waiters">Unfinished tickets outside the split one that wait on something that moves, and what, hidden ones included.</param>
/// <param name="WaitOnEpic">Unfinished tickets outside the split one that wait on the split ticket itself, hidden ones included.</param>
/// <param name="Unmet">Every dependency that still holds, among the tickets the tree knows.</param>
/// <param name="HalfColumnId">The id of the column a cut's new half is put in, the one <see cref="SplitPlanDto.NewHalf"/> names; null without a cut.</param>
internal sealed record SplitRead(
    bool NotFound,
    string? BadRequest,
    SplitPlanDto? Plan,
    long SplitId,
    IReadOnlyList<long> Under,
    IReadOnlyDictionary<long, (long? ParentId, string Type, string Key, int StatusId)> Rows,
    IReadOnlyDictionary<int, EfHatchStatus> Column,
    IReadOnlyDictionary<long, long?> Moved,
    IReadOnlySet<long> Cut,
    IReadOnlyList<long> Stuck,
    Func<long, bool> Visible,
    IReadOnlyList<(long IssueId, long DependsOnId)> Waiters,
    IReadOnlyList<long> WaitOnEpic,
    IReadOnlyList<SplitRule.Edge> Unmet,
    int? HalfColumnId = null)
{
    /// <summary>No ticket by that key, or none the reader may ask about.</summary>
    public static SplitRead Missing { get; } = Nothing(true, null, null, 0, []);

    /// <summary>A refused request, with the sentence that says why.</summary>
    public static SplitRead Rejected(string why, long splitId, IReadOnlyList<long> under) =>
        Nothing(false, why, null, splitId, under);

    /// <summary>A plan that is a refusal and nothing else.</summary>
    public static SplitRead Refused(string? key, string why, long splitId, IReadOnlyList<long> under) =>
        Nothing(false, null, new SplitPlanDto(key, [], [], [], 0, [], [], [], 0, false, null, null, why, ""), splitId, under);

    private static SplitRead Nothing(
        bool notFound, string? badRequest, SplitPlanDto? plan, long splitId, IReadOnlyList<long> under) => new(
        notFound, badRequest, plan, splitId, under, new Dictionary<long, (long?, string, string, int)>(),
        new Dictionary<int, EfHatchStatus>(), new Dictionary<long, long?>(), new HashSet<long>(), [],
        _ => false, [], [], []);
}
