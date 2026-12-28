using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the part proposed that a person could do, and a person's answer to it. A press is a person's: no route
/// here takes a key, so nothing the part reads can press one. The rules are <see cref="PartProposals"/>'s. Its
/// proposals hold what was seen in every project, so a caller whose scope is narrower is told there is nothing here.
/// </summary>
[ApiController]
[Route("api/parts/proposals")]
public class PartProposalsController(
    HatchContext db, ICallerIdentity caller, PartProposals proposals) : ControllerBase
{
    /// <summary>
    /// The proposals still open, oldest first; or, with <c>?state=done-alone</c>, what the part did by itself in the
    /// last 30 days and nobody has put back, newest first, so a person has an id to undo. No <c>state</c> means
    /// <c>open</c>; any other value is a <c>400</c>.
    /// </summary>
    [HttpGet]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IReadOnlyList<PartProposalDto>>> List([FromQuery] string? state, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var asked = string.IsNullOrWhiteSpace(state) ? EfHatchPartProposal.Open : state.Trim();
        if (asked is not (EfHatchPartProposal.Open or EfHatchPartProposal.DoneAlone))
            return BadRequest($"state is {EfHatchPartProposal.Open} or {EfHatchPartProposal.DoneAlone}");

        var query = db.PartProposals.AsNoTracking()
            .Include(p => p.Issue).ThenInclude(i => i!.Project)
            .Where(p => p.State == asked);
        var rows = asked == EfHatchPartProposal.Open
            ? await query.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct)
            : await proposals.EndedSince(query, PartsController.RecordDays).OrderByDescending(p => p.EndedAt).ThenByDescending(p => p.Id).ToListAsync(ct);

        return Ok(rows.Select(PartProposals.Map).ToList());
    }

    /// <summary>
    /// A person's answer: <c>do</c> does it in their name, <c>no</c> keeps it from being proposed again while the
    /// ticket stays in its column. Where nothing was done - it had ended, the ticket changed, or a rule of the write
    /// refused it, as a full column does - 409 says why and the proposal's own state; where the
    /// person may not, 403 says that and the proposal stays open.
    /// </summary>
    [HttpPost("{id:long}/press")]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> Press(long id, PartProposalPressRequest request, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var choice = request.Choice?.Trim();
        if (choice is not (PartProposals.Do or PartProposals.No)) return BadRequest($"choice is {PartProposals.Do} or {PartProposals.No}");
        if (await PersonAsync(ct) is not var (personId, name)) return StatusCode(403, "a press is a person's");

        return Answer(await proposals.PressAsync(id, personId, name, choice, ct));
    }

    /// <summary>Puts back what the part did by itself, in the person's name.</summary>
    [HttpPost("{id:long}/undo")]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> Undo(long id, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();
        if (await PersonAsync(ct) is not var (personId, name)) return StatusCode(403, "an undo is a person's");

        return Answer(await proposals.UndoAsync(id, personId, name, ct));
    }

    private IActionResult Answer(PartPressResult result)
    {
        var dto = result.Proposal is null ? null : PartProposals.Map(result.Proposal);
        return result.Case switch
        {
            PartPressCase.Done or PartPressCase.Declined => Ok(new PartProposalPressDto(true, null, dto!)),
            PartPressCase.NotFound => NotFound(),
            PartPressCase.NotAllowed => StatusCode(403, new PartProposalPressDto(false, result.Why, dto!)),
            _ => Conflict(new PartProposalPressDto(false, result.Why, dto!)),
        };
    }

    /// <summary>The person asking, by id and name: the one who signed in, or the local person where the wall is off.</summary>
    private async Task<(Guid, string)?> PersonAsync(CancellationToken ct)
    {
        if (await caller.PersonIdAsync(ct) is { } id) return (id, await caller.ActorNameAsync(ct));
        if (await caller.LocalAsync(ct) is { } local) return (local.Id, local.Name);

        return null;
    }
}
