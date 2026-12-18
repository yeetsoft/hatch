using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// An ambition's capabilities: rows with a statement and a how-to-tell line,
/// read in order and written one at a time. Every route answers 400 on an
/// issue that is not an ambition. The rows belong to the ambition's project and
/// outlive the ambition: <see cref="CapabilityWrites"/> holds the writes.
/// </summary>
/// <remarks>
/// <see cref="EfHatchCapability.Position"/> runs 1 to n with no gaps, and
/// every write here leaves it so - there is no unique index to lean on, so the
/// tests do. A write that changes nothing writes no event and moves no
/// <c>UpdatedAt</c>, as <see cref="IssueDreamsController"/> does. A key may
/// read anywhere but write only left of the implementation column: see
/// <see cref="CapabilityWrites.GateAsync"/>. A verdict is the exception: <c>POST .../verdicts</c>
/// never gates, so a key may record one in any column.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/capabilities")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueCapabilitiesController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CapabilityDto[]>> GetCapabilities(string key, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;

        return await ReadAsync(issue.Id, ct);
    }

    [HttpPost]
    public async Task<ActionResult<CapabilityDto>> PostCapability(string key, CapabilityCreateRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityWrites.GateAsync(db, caller, issue, ct) is { } gated) return gated;

        var (refused, added) = await CapabilityWrites.AddAsync(db, caller, time, issue.ProjectId, issue, key, request, request.Position, ct);
        if (refused is not null) return refused;

        return CreatedAtAction(nameof(GetCapabilities), new { key }, await CapabilityWrites.ReadOneAsync(db, added!.Id, ct));
    }

    [HttpPatch("{id:long}")]
    public async Task<ActionResult<CapabilityDto>> PatchCapability(string key, long id, CapabilityPatchRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityWrites.GateAsync(db, caller, issue, ct) is { } gated) return gated;

        if (await CapabilityAsync(issue.Id, id, ct) is not { } row) return NotFound();
        if (await CapabilityWrites.GateInAreaAsync(caller, row, ct) is { } inArea) return inArea;

        var (refused, _) = await CapabilityWrites.EditAsync(db, caller, time, row, issue, request, ct);
        if (refused is not null) return refused;

        return await CapabilityWrites.ReadOneAsync(db, row.Id, ct);
    }

    /// <summary>
    /// Puts the capabilities in the order the body names. The body must name
    /// every capability once and nothing else; a body that names the order
    /// already there writes nothing. Writes no project history: a reorder
    /// changes no capability.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<CapabilityDto[]>> PutOrder(string key, CapabilityOrderRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityWrites.GateAsync(db, caller, issue, ct) is { } gated) return gated;

        var rows = await CapabilityWrites.RowsAsync(db, issue.Id, ct);
        var wanted = request.Ids;
        var held = rows.Select(r => r.Id).ToHashSet();

        if (wanted.Distinct().Count() != wanted.Count)
            return BadRequest("the order names a capability twice");
        if (wanted.Where(id => !held.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } foreign)
            return BadRequest($"capability {foreign} is not one of {key}'s");
        if (wanted.Count != rows.Count)
            return BadRequest($"the order names {wanted.Count} of {key}'s {rows.Count} capabilities - it must name every one");

        var before = rows.Select(r => r.Id).ToList();
        if (!before.SequenceEqual(wanted))
        {
            var now = time.GetUtcNow();
            var actor = await caller.ActorNameAsync(ct);
            var byId = rows.ToDictionary(r => r.Id);

            for (var i = 0; i < wanted.Count; i++)
            {
                var row = byId[wanted[i]];
                if (row.Position == i + 1) continue;
                row.Position = i + 1;
                row.UpdatedAt = now;
            }

            issue.Events.Add(CapabilityWrites.IssueEvent(actor, EfHatchIssueEvent.CapabilityMoved, new { from = before, to = wanted }, now));
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await ReadAsync(issue.Id, ct);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> DeleteCapability(string key, long id, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityWrites.GateAsync(db, caller, issue, ct) is { } gated) return gated;

        if (await CapabilityAsync(issue.Id, id, ct) is not { } row) return NotFound();
        if (await CapabilityWrites.GateInAreaAsync(caller, row, ct) is { } inArea) return inArea;

        await CapabilityWrites.DeleteAsync(db, caller, time, row, issue, ct);

        return NoContent();
    }

    [HttpGet("{id:long}/verdicts")]
    public async Task<ActionResult<CapabilityVerdictDto[]>> GetVerdicts(string key, long id, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityAsync(issue.Id, id, ct) is null) return NotFound();

        var rows = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => v.CapabilityId == id)
            .OrderByDescending(v => v.Id)
            .ToListAsync(ct);

        return rows.Select(CapabilityWrites.MapVerdict).ToArray();
    }

    /// <summary>Never gated: see the class remarks.</summary>
    [HttpPost("{id:long}/verdicts")]
    public async Task<ActionResult<CapabilityVerdictDto>> PostVerdict(string key, long id, CapabilityVerdictRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (CapabilityWrites.NotAnAmbition(issue, key) is { } refusal) return refusal;
        if (await CapabilityAsync(issue.Id, id, ct) is not { } capability) return NotFound();

        var (refused, added) = await CapabilityWrites.JudgeAsync(db, caller, time, capability, issue, request, ct);
        if (refused is not null) return refused;

        return CreatedAtAction(nameof(GetVerdicts), new { key, id }, CapabilityWrites.MapVerdict(added!));
    }

    private async Task<EfHatchCapability?> CapabilityAsync(long issueId, long id, CancellationToken ct) =>
        await db.Capabilities.FirstOrDefaultAsync(c => c.Id == id && c.IssueId == issueId, ct);

    private async Task<CapabilityDto[]> ReadAsync(long issueId, CancellationToken ct) =>
        await CapabilityWrites.ReadAsync(db, db.Capabilities.Where(c => c.IssueId == issueId), ct);

    /// <summary>Kept for the readers that already call it: see <see cref="CapabilityWrites.NewestVerdictsAsync"/>.</summary>
    internal static Task<Dictionary<long, EfHatchCapabilityVerdict>> NewestVerdictsAsync(HatchContext db, IEnumerable<long> capabilityIds, CancellationToken ct) =>
        CapabilityWrites.NewestVerdictsAsync(db, capabilityIds, ct);

    private async Task<EfHatchIssue?> LoadAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
    }
}
