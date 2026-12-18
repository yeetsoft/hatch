using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One capability by its id, whichever project holds it and whether or not an ambition
/// drives it: edit, remove, judge, and read its history. See <see cref="CapabilityWrites"/>.
/// </summary>
/// <remarks>
/// The ambition's key gate applies only where an ambition drives the capability, and then as
/// <see cref="IssueCapabilitiesController"/> applies it; a capability in an area is a person's to
/// write whether or not one does (<see cref="CapabilityWrites.GateInAreaAsync"/>). A verdict is never gated. A write
/// to a driven capability writes the ambition's issue event too, so a person's edit here
/// opens the same change the ambition's own route would. Order is not here: it belongs to
/// the ambition.
/// </remarks>
[ApiController]
[Route("api/capabilities/{id:long}")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class CapabilitiesController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    [HttpPatch]
    public async Task<ActionResult<CapabilityDto>> PatchCapability(long id, CapabilityPatchRequest request, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not { } row) return NotFound();
        if (await GateDrivenAsync(row, ct) is { } gated) return gated;

        var (refused, _) = await CapabilityWrites.EditAsync(db, caller, time, row, row.Issue, request, ct);
        if (refused is not null) return refused;

        return await CapabilityWrites.ReadOneAsync(db, id, ct);
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteCapability(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not { } row) return NotFound();
        if (await GateDrivenAsync(row, ct) is { } gated) return gated;

        await CapabilityWrites.DeleteAsync(db, caller, time, row, row.Issue, ct);

        return NoContent();
    }

    [HttpGet("verdicts")]
    public async Task<ActionResult<CapabilityVerdictDto[]>> GetVerdicts(long id, CancellationToken ct)
    {
        if (!await db.Capabilities.AnyAsync(c => c.Id == id, ct)) return NotFound();

        var rows = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => v.CapabilityId == id)
            .OrderByDescending(v => v.Id)
            .ToListAsync(ct);

        return rows.Select(CapabilityWrites.MapVerdict).ToArray();
    }

    /// <summary>Never gated, as the ambition's own route is not.</summary>
    [HttpPost("verdicts")]
    public async Task<ActionResult<CapabilityVerdictDto>> PostVerdict(long id, CapabilityVerdictRequest request, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not { } row) return NotFound();

        var (refused, added) = await CapabilityWrites.JudgeAsync(db, caller, time, row, row.Issue, request, ct);
        if (refused is not null) return refused;

        return CreatedAtAction(nameof(GetVerdicts), new { id }, CapabilityWrites.MapVerdict(added!));
    }

    /// <summary>
    /// What happened to the capability, newest first. Answers for one that has since been
    /// removed: 404 only where there is no row and no event.
    /// </summary>
    [HttpGet("events")]
    public async Task<ActionResult<ProjectEventDto[]>> GetEvents(long id, CancellationToken ct)
    {
        var events = await db.ProjectEvents.AsNoTracking()
            .Where(e => e.CapabilityId == id)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .ToListAsync(ct);

        if (events.Count == 0 && !await db.Capabilities.AnyAsync(c => c.Id == id, ct)) return NotFound();

        return events.Select(CapabilityWrites.MapEvent).ToArray();
    }

    /// <summary>The row with its ambition, tracked. Null where there is no such row, or where one drives it that the caller cannot see.</summary>
    private async Task<EfHatchCapability?> LoadAsync(long id, CancellationToken ct)
    {
        var row = await db.Capabilities.Include(c => c.Issue).FirstOrDefaultAsync(c => c.Id == id, ct);
        return row is { IssueId: not null, Issue: null } ? null : row;
    }

    /// <summary>A key is refused a capability in an area, driven or not; where an ambition drives it, the ambition's gate applies too.</summary>
    private async Task<ObjectResult?> GateDrivenAsync(EfHatchCapability row, CancellationToken ct)
    {
        if (await CapabilityWrites.GateInAreaAsync(caller, row, ct) is { } inArea) return inArea;

        return row.Issue is null ? null : await CapabilityWrites.GateAsync(db, caller, row.Issue, ct);
    }
}
