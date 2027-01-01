using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How a ticket would be split at its blocker, read before anything changes - see
/// docs/hatch.md, "What a split would move". It writes nothing; the rule for what
/// moves is <see cref="SplitRule"/>'s.
/// </summary>
[ApiController]
[Route("api/issues/{key}/split")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueSplitController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, Dispatch dispatch, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// The plan for splitting the epic <paramref name="key"/> is, or sits under, or else the
    /// topmost ticket above it. A <paramref name="key"/> below that ticket counts as blocked.
    /// </summary>
    /// <param name="blocked">The tickets that cannot be finished, each under the split one and open. With none, the answer names the stuck ones.</param>
    /// <param name="stays">Tickets a person kept back, each under the split one.</param>
    /// <param name="cut">
    /// Plan a cut through <paramref name="key"/>, a ticket with nothing under it, in place of counting it as blocked.
    /// </param>
    /// <param name="needsOnlyWhatStays">With <paramref name="cut"/>, tickets waiting on it that need only the half that stays.</param>
    /// <remarks>
    /// The tree and the dependencies are read across every project, since a ticket the
    /// reader cannot see still waits, moves and counts. Titles come from the reader's own
    /// read, so an id it returns no row for is hidden and is never named.
    /// </remarks>
    [HttpGet]
    public async Task<ActionResult<SplitPlanDto>> GetSplit(
        string key, [FromQuery] string[]? blocked, [FromQuery] string[]? stays, CancellationToken ct,
        [FromQuery] bool cut = false, [FromQuery] string[]? needsOnlyWhatStays = null)
    {
        var read = await SplitPlans.ReadAsync(
            db, actors, claims, dispatch, time, key, blocked, stays, ct, cut, needsOnlyWhatStays);
        if (read.NotFound) return NotFound();
        if (read.BadRequest is { } why) return BadRequest(why);

        return read.Plan!;
    }
}
