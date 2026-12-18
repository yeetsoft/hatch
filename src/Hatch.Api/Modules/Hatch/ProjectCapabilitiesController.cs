using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's capabilities, whether or not an ambition drives them: the list, and a
/// capability added with no ambition. See <see cref="EfHatchCapability"/> and
/// <see cref="CapabilityWrites"/>. A project that is not a board the caller can see
/// answers 404, as it does for a capability, a verdict and a history row inside it.
/// </summary>
/// <remarks>
/// A capability added here has no ambition and so no position, and no key gate:
/// the gate guards an ambition's promise, and this one has none. Where an ambition
/// drives a capability, its own route and <see cref="CapabilitiesController"/> keep
/// that ambition's rules.
/// </remarks>
[ApiController]
[Route("api/projects/{id:int}/capabilities")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class ProjectCapabilitiesController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Every capability of the project: those an ambition drives first, by ambition key
    /// then position, then those with none, by id. <c>loose=true</c> keeps only the latter.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<CapabilityDto[]>> GetCapabilities(int id, [FromQuery] bool loose, CancellationToken ct)
    {
        if (!await IsVisibleBoardAsync(id, ct)) return NotFound();

        var rows = CapabilityWrites.OfProject(db, id);
        if (loose) rows = rows.Where(c => c.IssueId == null);

        return await CapabilityWrites.ReadAsync(db, rows, ct);
    }

    [HttpPost]
    public async Task<ActionResult<CapabilityDto>> PostCapability(int id, CapabilityCreateRequest request, CancellationToken ct)
    {
        if (!await IsVisibleBoardAsync(id, ct)) return NotFound();
        if (request.Position is not null)
            return BadRequest("a capability on a project with no ambition has no position - leave position out");

        var (refused, added) = await CapabilityWrites.AddAsync(db, caller, time, id, null, null, request, null, ct);
        if (refused is not null) return refused;

        return CreatedAtAction(nameof(GetCapabilities), new { id }, await CapabilityWrites.ReadOneAsync(db, added!.Id, ct));
    }

    private Task<bool> IsVisibleBoardAsync(int id, CancellationToken ct) =>
        db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct);
}
