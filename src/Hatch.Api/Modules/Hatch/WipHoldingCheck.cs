using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person is told when runners stand idle because the WIP section is full of
/// work no runner can move, and which tickets are filling it - HA-3443.
/// </summary>
/// <remarks>
/// <para><b>The condition.</b> At least <see cref="GooseSettings.WipIdleRunners"/>
/// live runners hold no claim, while the dispatcher folds at least one row for
/// WIP (<see cref="BlockedKinds.Wip"/>). The subject is the limit that is full:
/// <c>slice:</c> and the slice's types, or <c>epic:</c> and the epic's key. A row
/// over both limits is counted under both. The fold is read by
/// <see cref="Dispatch.WipFoldOf"/>, the dispatcher's own, so the check never
/// works out a second time what is full or who holds it.</para>
///
/// <para><b>The clock</b> is the reconciler's, started on the first sweep that
/// sees idle runners and a fold together. The token is the newest claim event
/// among the idle runners who have been idle longest, so one of them taking a
/// claim, even one taken and released between two sweeps, restarts it.</para>
///
/// <para><b>What the evidence says</b> about each ticket counted against the
/// limit is the dispatcher's own reading of its row: the sentence of its fold,
/// verbatim, or - for a row that is clear or only waiting its turn - that no
/// live runner's queue offers it. A ticket whose priority is paused, and
/// any parked ticket (human work, held for a person, a question that holds, no
/// live runner that could take it), cannot appear, because
/// <see cref="Wip.LoadAsync"/> frees its slot.</para>
///
/// <para>It moves nothing and changes no limit.</para>
/// </remarks>
public sealed class WipHoldingCheck(HatchContext db, ReadyWork work, IOptions<HatchOptions> options, TimeProvider time, FindingMessages? messages = null)
    : FindingCheck(db, time, messages)
{
    public const string CheckName = "wip-holding";

    /// <summary>The most stuck tickets the evidence lists before it says how many more.</summary>
    private const int MostListed = 20;

    /// <summary>How many folded keys the evidence names.</summary>
    private const int MostFoldedNamed = 5;

    public override string Name => CheckName;

    /// <summary>One full limit this sweep found, and the rows it folds.</summary>
    private sealed record Full(WipSlice? Slice, EpicLimit? Epic, List<ScanRow> Folded, HashSet<long> Holders);

    /// <summary>Set in <see cref="ReadAsync"/>, read back by <see cref="DescribeAsync"/> within the same sweep.</summary>
    private IReadOnlyDictionary<string, Full> full = new Dictionary<string, Full>();
    private ReadySnapshot? snapshot;
    private WipSection? wip;
    private IReadOnlyList<Dispatch.ReadyPeer> idle = [];
    private IReadOnlyDictionary<string, DateTimeOffset> lastClaims = new Dictionary<string, DateTimeOffset>();
    private TimeSpan bound;

    protected override async Task<(string Looked, TimeSpan Bound, IReadOnlyList<FindingCandidate> Candidates)> ReadAsync(
        DateTimeOffset now, CancellationToken ct)
    {
        full = new Dictionary<string, Full>();
        snapshot = null;
        wip = null;
        idle = [];
        lastClaims = new Dictionary<string, DateTimeOffset>();

        var threshold = GooseSettings.WipIdleRunners(options.Value);
        bound = GooseSettings.WipIdleBound(options.Value);
        if (threshold == 0 || bound == TimeSpan.Zero) return ("turned off", TimeSpan.Zero, []);

        snapshot = await work.ReadAsync(ct);
        if (snapshot.Board is not { } board) return ("the board could not be read", bound, []);

        wip = board.Wip;
        var groups = new Dictionary<string, Full>(StringComparer.Ordinal);
        foreach (var row in board.Rows)
        {
            if (row.BlockedKind != BlockedKinds.Wip || row.To is null) continue;
            if (Dispatch.WipFoldOf(board.Wip, row.Issue, row.From, row.To, board.Epics) is not { } fold) continue;

            if (fold.Slice is { } slice)
                Add(Group(groups, $"slice:{string.Join(",", slice.Types)}", slice, null), row, fold.SliceHolders);

            if (fold.Epic is { } epic)
                Add(Group(groups, $"epic:{epic.Key}", null, epic), row, fold.EpicHolders);
        }

        idle = snapshot.IdleRunners ?? [];
        var looked = $"{idle.Count} idle runners, {groups.Count} full limits folding work";
        if (groups.Count == 0 || idle.Count < threshold) return (looked, bound, []);

        // The newest claim event of each idle runner, taken or released: a
        // runner that took one and gave it back is not one that stood idle.
        var names = idle.Select(p => p.Name).ToList();
        var newest = await Db.IssueEvents.AsNoTracking()
            .Where(e => (e.Kind == EfHatchIssueEvent.ClaimTaken || e.Kind == EfHatchIssueEvent.ClaimReleased) && names.Contains(e.Actor))
            .GroupBy(e => e.Actor)
            .Select(g => new { Actor = g.Key, Id = g.Max(e => e.Id) })
            .ToListAsync(ct);

        var ids = newest.Select(n => n.Id).ToList();
        var at = await Db.IssueEvents.AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.At })
            .ToDictionaryAsync(e => e.Id, e => e.At, ct);

        var idByName = newest.ToDictionary(n => n.Actor, n => n.Id, StringComparer.Ordinal);
        lastClaims = newest.ToDictionary(n => n.Actor, n => at[n.Id], StringComparer.Ordinal);

        // The runners who have been idle longest, a runner with no claim on
        // record first: the ones whose standing is the condition.
        var longest = idle
            .OrderBy(p => lastClaims.TryGetValue(p.Name, out var claimedAt) ? claimedAt : DateTimeOffset.MinValue)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .Take(threshold)
            .Select(p => idByName.GetValueOrDefault(p.Name))
            .ToList();

        var token = longest.Any(id => id != 0)
            ? $"idle:{longest.Max().ToString(CultureInfo.InvariantCulture)}"
            : "idle:none";

        full = groups;
        var candidates = groups.Keys.Order(StringComparer.Ordinal).Select(subject => new FindingCandidate(subject, token, null)).ToList();
        return (looked, bound, candidates);
    }

    private static Full Group(Dictionary<string, Full> groups, string subject, WipSlice? slice, EpicLimit? epic)
    {
        if (!groups.TryGetValue(subject, out var found))
            groups[subject] = found = new Full(slice, epic, [], []);

        return found;
    }

    private static void Add(Full group, ScanRow row, IReadOnlyList<long> holders)
    {
        group.Folded.Add(row);
        group.Holders.UnionWith(holders);
    }

    protected override async Task<(string Sentence, IReadOnlyList<GooseFindingEvidence> Evidence)> DescribeAsync(
        FindingCandidate candidate, DateTimeOffset began, CancellationToken ct)
    {
        // Always present: candidate.Subject is one of full's own keys, set by
        // ReadAsync earlier in this same sweep.
        var group = full[candidate.Subject];
        var minutes = (int)bound.TotalMinutes;

        string sentence, limit;
        if (group.Epic is { } epic)
        {
            var load = wip!.LoadUnder(epic.Id);
            sentence = $"{idle.Count} runners idle for {minutes} minutes while {epic.Key}'s own limit is full ({load} of {epic.Limit})";
            limit = $"{epic.Key}'s own limit: {load} of {epic.Limit} of its {TypeWords.Slice(EfHatchPlaybook.SplitTypes(EfHatchWipLimit.StoriesAndBugs))}";
        }
        else
        {
            var slice = group.Slice!;
            var types = TypeWords.Slice(slice.Types);
            sentence = $"{idle.Count} runners idle for {minutes} minutes while the WIP section's {types} slice is full ({slice.Load} of {slice.Limit})";
            limit = $"{slice.Load} of {slice.Limit} {types}";
        }

        var folded = group.Folded
            .DistinctBy(r => r.Issue.Id)
            .OrderBy(r => r.Issue.Rank).ThenBy(r => r.Issue.Id)
            .ToList();

        var evidence = new List<GooseFindingEvidence>
        {
            new("limit", limit),
            new("folded", $"{folded.Count}: {string.Join(", ", folded.Take(MostFoldedNamed).Select(KeyOf))}"),
        };

        foreach (var peer in idle.OrderBy(p => p.Name, StringComparer.Ordinal))
            evidence.Add(new GooseFindingEvidence(
                peer.Name,
                lastClaims.TryGetValue(peer.Name, out var claimedAt) ? $"last held a claim at {claimedAt:O}" : "no claim on record"));

        var (stuck, movable, working) = await ClassifyAsync(group, ct);

        foreach (var (key, reason) in stuck.Take(MostListed))
            evidence.Add(new GooseFindingEvidence(key, reason));
        if (stuck.Count > MostListed)
            evidence.Add(new GooseFindingEvidence("more", $"and {stuck.Count - MostListed} more"));

        evidence.Add(new GooseFindingEvidence("movable by a runner", movable.ToString(CultureInfo.InvariantCulture)));
        evidence.Add(new GooseFindingEvidence("being worked", working.ToString(CultureInfo.InvariantCulture)));

        return (sentence, evidence);
    }

    /// <summary>
    /// Each ticket counted against the limit, read as the dispatcher read its
    /// row: stuck with a reason, movable by a runner, or being worked.
    /// </summary>
    private async Task<(List<(string Key, string Reason)> Stuck, int Movable, int Working)> ClassifyAsync(Full group, CancellationToken ct)
    {
        var board = snapshot!.Board!;
        var rows = board.Rows.GroupBy(r => r.Issue.Id).ToDictionary(g => g.Key, g => g.First());
        var steps = snapshot.ByProject.Values.SelectMany(p => p.Steps).GroupBy(s => s.IssueId).ToDictionary(g => g.Key, g => g.First());

        var stuck = new List<(string Key, string Reason)>();
        var movable = 0;
        var working = 0;
        var unread = new List<long>();

        foreach (var id in group.Holders.Order())
        {
            if (!rows.TryGetValue(id, out var row))
            {
                unread.Add(id);
                continue;
            }

            if (row.BlockedKind == BlockedKinds.Working)
            {
                working++;
            }
            else if (row.Blocked is null || row.BlockedKind == BlockedKinds.Turn)
            {
                if (steps.TryGetValue(id, out var step) && step.Takers.Count == 0)
                {
                    var why = string.Join("; ", step.Untaken.Select(u => u.Reason).Distinct(StringComparer.Ordinal));
                    stuck.Add((KeyOf(row), why.Length == 0 ? "no live runner's queue offers it" : $"no live runner's queue offers it - {why}"));
                }
                else
                {
                    movable++;
                }
            }
            else
            {
                stuck.Add((KeyOf(row), row.Blocked));
            }
        }

        if (unread.Count > 0)
        {
            var keys = await Db.Issues.AsNoTracking()
                .Where(i => unread.Contains(i.Id))
                .OrderBy(i => i.Id)
                .Select(i => new { i.Project!.Key, i.Number })
                .ToListAsync(ct);

            foreach (var k in keys)
                stuck.Add((IssueKey.Format(k.Key, k.Number), "the queue has no row for it"));
        }

        return (stuck, movable, working);
    }

    private static string KeyOf(ScanRow row) => IssueKey.Format(row.Issue.Project!.Key, row.Issue.Number);
}
