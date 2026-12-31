using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which open tickets the board calls stuck, and why. The one rule behind the split plan's
/// list of stuck tickets and the reason the single issue read gives, so the two cannot differ.
/// </summary>
internal static class SplitStuck
{
    /// <summary>
    /// The reason for each of <paramref name="ids"/> that is stuck, by id; one with none is absent.
    /// A ticket is stuck when it has a reason of its own to be parked that its parent does not
    /// share, so only the ticket the reason starts on is named, and when no runner is on it or
    /// on anything under it. Every id must have a parent in <paramref name="tree"/>.
    /// </summary>
    /// <param name="ids">The tickets to judge. The caller has already kept only the open ones it may show.</param>
    /// <param name="parents">Each ticket's parent, for the line of claims.</param>
    public static async Task<Dictionary<long, string>> ReadAsync(
        HatchContext db, IssueClaims claims, Dispatch dispatch, TimeProvider time, PriorityTree tree,
        List<EfHatchStatus> statuses, IReadOnlyDictionary<long, long?> parents, IEnumerable<long> ids, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var claimedLine = Wip.ClaimedLine(claims, tree, parents, now);
        var reach = await Wip.FleetReach.ReadAsync(db, await dispatch.LiveFleetAsync(ct), statuses, tree, ct);
        var reason = await Wip.OwnReasonsAsync(db, claims, now, reach, tree, ct);

        // A reason the parent has too is passed down, so only the ticket it starts on is named.
        var stuck = new Dictionary<long, string>();
        foreach (var id in ids.Where(id => !claimedLine.Contains(id)))
            if (reason(id) is { } why && why != reason(parents[id]!.Value))
                stuck[id] = why;

        return stuck;
    }
}
