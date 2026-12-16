using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person is told when a pre-approved ticket has been ready for the board to
/// move for longer than a bound and nothing has moved it - HA-3472.
/// </summary>
/// <remarks>
/// <para><b>Why it exists.</b> <see cref="ReadyUnclaimedCheck"/> and
/// <see cref="ReadyNoRunnerCheck"/> read the ready steps, which leave hops out on
/// purpose, since a hop takes no claim. <see cref="TrainReadyCheck"/> watches the
/// merge column, which a ticket in review has not reached. A move that needs no
/// session can stand still, and no other check sees it.</para>
///
/// <para><b>What is watched.</b> A row the queue calls clear whose next move is
/// an approve hop or a close hop (<see cref="HopKinds.Approve"/>,
/// <see cref="HopKinds.Close"/>). <see cref="ScanRow.Hop"/> is set only for a
/// clear row, so a live claim or a row folded for a person never counts. An
/// issue filed as the bug for a finding is left out, as
/// <see cref="StandingStillCheck"/> leaves it out.</para>
///
/// <para><b>The row's clock</b> is the newest change event on the issue: a move
/// (<see cref="EfHatchIssueEvent.StatusChanged"/>), the pre-approval, the merge
/// check, the build check or the pull request's state. A close hop also takes the
/// newest move of its direct children, since it waits for the last of them.
/// <see cref="EfHatchIssue.UpdatedAt"/> stands in where there is no event.
/// <b>The check never reads a merge or build check's own <c>CheckedAt</c>:</b> a
/// runner's report rewrites it every time, so a polling runner would restart the
/// clock for ever. The change events fire only on a change. A pre-approval
/// inherited from an ancestor writes its event on the ancestor, so the row's own
/// events bound its clock - a known gap.</para>
///
/// <para><b>The finding</b> is one per project, with a constant token, so it
/// stays open while any such row stands and closes on the first sweep that
/// finds none. A row not yet past the bound is not a candidate at all. The
/// evidence says what each live runner is doing, so a person can tell a busy
/// fleet from an absent one.</para>
///
/// <para>It says what it saw and moves nothing.</para>
/// </remarks>
public sealed class HopWaitingCheck(HatchContext db, ReadyWork work, IOptions<HatchOptions> options, TimeProvider time, FindingMessages? messages = null)
    : FindingCheck(db, time, messages)
{
    /// <summary>The check's name.</summary>
    public const string CheckName = "hop-waiting";

    /// <summary>The finding's token: the condition is "a hop is waiting", not any one row.</summary>
    private const string Waiting = "waiting";

    /// <summary>The most rows the evidence names before it says how many more.</summary>
    private const int MostListed = 10;

    public override string Name => CheckName;

    /// <summary>A row past the bound, and when its clock started.</summary>
    private sealed record Waiter(ScanRow Row, string Key, DateTimeOffset Since);

    /// <summary>This sweep's waiting rows by project key, set in <see cref="ReadAsync"/>, read back by <see cref="DescribeAsync"/> within the same sweep.</summary>
    private IReadOnlyDictionary<string, List<Waiter>> waiting = new Dictionary<string, List<Waiter>>();
    private ReadySnapshot? snapshot;
    private DateTimeOffset sweptAt;

    protected override async Task<(string Looked, TimeSpan Bound, IReadOnlyList<FindingCandidate> Candidates)> ReadAsync(
        DateTimeOffset now, CancellationToken ct)
    {
        waiting = new Dictionary<string, List<Waiter>>();
        snapshot = null;
        sweptAt = now;

        var bound = GooseSettings.HopWaitingBound(options.Value);
        if (bound == TimeSpan.Zero) return ("turned off", bound, []);

        snapshot = await work.ReadAsync(ct);
        if (snapshot.Board is not { } scan) return ("the board could not be read", bound, []);

        var rows = scan.Rows.Where(r => r.Hop && r.HopKind is HopKinds.Approve or HopKinds.Close).ToList();

        var kept = new List<ScanRow>();
        foreach (var row in rows)
            if (!await GooseFindings.FiledFromAFindingAsync(Db, row.Issue.Id, ct))
                kept.Add(row);

        var looked = $"{rows.Count} approve or close hops clear to move";
        if (kept.Count == 0) return (looked, bound, []);

        var ids = kept.Select(r => r.Issue.Id).ToList();
        var own = await NewestAsync(ids, ct);

        var closing = kept.Where(r => r.HopKind == HopKinds.Close).Select(r => r.Issue.Id).ToList();
        var children = await NewestChildMovesAsync(closing, ct);

        var past = new Dictionary<string, List<Waiter>>(StringComparer.Ordinal);
        foreach (var row in kept)
        {
            var since = own.TryGetValue(row.Issue.Id, out var ownAt) ? ownAt : (DateTimeOffset?)null;
            if (children.TryGetValue(row.Issue.Id, out var childAt) && (since is null || childAt > since)) since = childAt;
            since ??= row.Issue.UpdatedAt;

            if (now - since.Value < bound) continue;

            var projectKey = row.Issue.Project!.Key;
            if (!past.TryGetValue(projectKey, out var list)) past[projectKey] = list = [];
            list.Add(new Waiter(row, IssueKey.Format(projectKey, row.Issue.Number), since.Value));
        }

        foreach (var list in past.Values) list.Sort((a, b) => a.Since != b.Since ? a.Since.CompareTo(b.Since) : a.Row.Issue.Id.CompareTo(b.Row.Issue.Id));

        waiting = past;

        var candidates = past
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new FindingCandidate(p.Key, Waiting, p.Value[0].Row.Issue.ProjectId, p.Value[0].Since))
            .ToList();

        return ($"{looked}, {past.Values.Sum(l => l.Count)} past the bound", bound, candidates);
    }

    /// <summary>The newest change event of the kinds that bound a row's clock, by issue id.</summary>
    private async Task<Dictionary<long, DateTimeOffset>> NewestAsync(IReadOnlyList<long> ids, CancellationToken ct) =>
        (await Db.IssueEvents.AsNoTracking()
            .Where(e => ids.Contains(e.IssueId) && (
                e.Kind == EfHatchIssueEvent.StatusChanged || e.Kind == EfHatchIssueEvent.PreApprovalChanged
                || e.Kind == EfHatchIssueEvent.MergeCheckChanged || e.Kind == EfHatchIssueEvent.BuildCheckChanged
                || e.Kind == EfHatchIssueEvent.PullRequestStateChanged))
            .GroupBy(e => e.IssueId)
            .Select(g => new { IssueId = g.Key, At = g.Max(e => e.At) })
            .ToListAsync(ct))
        .ToDictionary(e => e.IssueId, e => e.At);

    /// <summary>The newest move of any direct child, by the parent's id - what a close hop waits for.</summary>
    private async Task<Dictionary<long, DateTimeOffset>> NewestChildMovesAsync(IReadOnlyList<long> parentIds, CancellationToken ct)
    {
        if (parentIds.Count == 0) return [];

        return (await Db.IssueEvents.AsNoTracking()
                .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && e.Issue != null
                    && e.Issue.ParentId != null && parentIds.Contains(e.Issue.ParentId.Value))
                .GroupBy(e => e.Issue!.ParentId!.Value)
                .Select(g => new { ParentId = g.Key, At = g.Max(e => e.At) })
                .ToListAsync(ct))
            .ToDictionary(e => e.ParentId, e => e.At);
    }

    protected override Task<(string Sentence, IReadOnlyList<GooseFindingEvidence> Evidence)> DescribeAsync(
        FindingCandidate candidate, DateTimeOffset began, CancellationToken ct)
    {
        // Always present: candidate.Subject is one of waiting's own keys, set
        // by ReadAsync earlier in this same sweep.
        var rows = waiting[candidate.Subject];
        var count = rows.Count;

        var sentence = $"{candidate.Subject} has {count} {(count == 1 ? "ticket" : "tickets")} ready for the board to move and nothing has moved {(count == 1 ? "it" : "them")}";

        var evidence = new List<GooseFindingEvidence>();
        foreach (var w in rows.Take(MostListed))
        {
            var minutes = (long)(sweptAt - w.Since).TotalMinutes;
            var hop = w.Row.HopKind == HopKinds.Close ? "close" : "approve";
            evidence.Add(new GooseFindingEvidence(
                w.Key, $"{hop} hop, clear for {minutes.ToString(CultureInfo.InvariantCulture)} min, since {w.Since:O}"));
        }

        if (count > MostListed)
            evidence.Add(new GooseFindingEvidence("more", $"{count - MostListed} more not listed"));

        var peers = snapshot?.LivePeers ?? [];
        if (peers.Count == 0)
        {
            evidence.Add(new GooseFindingEvidence("live runners", "no runner is live"));
        }
        else
        {
            var held = snapshot?.Held;
            foreach (var name in peers.Select(p => p.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                var holding = held is null
                    ? []
                    : held.Where(h => string.Equals(h.Key.Runner, name, StringComparison.Ordinal))
                        .OrderBy(h => h.Key.Where, StringComparer.Ordinal)
                        .Select(h => $"holding {h.Value.Key} ({h.Value.Status ?? "no column"})")
                        .ToList();

                evidence.Add(new GooseFindingEvidence(name, holding.Count == 0 ? "idle" : string.Join("; ", holding)));
            }
        }

        return Task.FromResult<(string, IReadOnlyList<GooseFindingEvidence>)>((sentence, evidence));
    }
}
