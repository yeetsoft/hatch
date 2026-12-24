using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's areas: named groups of capabilities, one level deep, each capability in one
/// at a level 1 to 9. See <see cref="EfHatchArea"/> and <see cref="AreaWrites"/>. A project
/// that is not a board the caller can see answers 404, as it does for a capability.
/// </summary>
/// <remarks>
/// A key reads every area, adds one and renames one where no goal is in the way. Every other write
/// answers it <c>403</c>, with a sentence saying why: removing, moving, ordering, a note and a goal.
/// It is checked in the action rather than left to <c>RoleGate</c>, for <see cref="IssuesController"/>'s
/// reason - these routes have to go on accepting a key to read. A key's add and rename are refused
/// inside <see cref="AreaWrites"/>, before anything is written, so a refused call leaves nothing behind. A write that changes nothing writes no
/// event. A delete that would leave something behind answers <c>409</c> with the count.
/// </remarks>
[ApiController]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class AreasController(HatchContext db, IActorDirectory actors, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>The project's areas in order, each top-level area followed by those under it.</summary>
    [HttpGet("api/projects/{id:int}/areas")]
    public async Task<ActionResult<AreaDto[]>> GetAreas(int id, CancellationToken ct)
    {
        if (!await IsVisibleBoardAsync(id, ct)) return NotFound();

        return await AreaWrites.ReadAsync(db, id, ct);
    }

    [HttpPost("api/projects/{id:int}/areas")]
    public async Task<ActionResult<AreaDto>> PostArea(int id, AreaCreateRequest request, CancellationToken ct)
    {
        if (!await IsVisibleBoardAsync(id, ct)) return NotFound();
        var byKey = await caller.IsProgramAsync(ct);

        var (refused, added) = await AreaWrites.AddAsync(db, caller, time, id, request, byKey, ct);
        if (refused is not null) return refused;

        return CreatedAtAction(nameof(GetAreas), new { id }, await AreaWrites.ReadOneAsync(db, added!.Id, ct));
    }

    /// <summary>
    /// Puts the areas under one parent (the top level where <c>parentId</c> is null) in the order
    /// the body names. The body must name every one of them once; a top-level area moves with
    /// everything under it. Answers the project's areas.
    /// </summary>
    [HttpPut("api/projects/{id:int}/areas/order")]
    public async Task<ActionResult<AreaDto[]>> PutOrder(int id, AreaOrderRequest request, CancellationToken ct)
    {
        if (!await IsVisibleBoardAsync(id, ct)) return NotFound();
        if (await caller.IsProgramAsync(ct)) return AreaWrites.Forbidden("ordering areas is a person's call, not an agent's");

        var refused = await AreaWrites.OrderAsync(db, caller, time, id, request, ct);
        if (refused is not null) return refused;

        return await AreaWrites.ReadAsync(db, id, ct);
    }

    /// <summary>
    /// Renames an area, changes its summary, or moves it with <c>parentId</c>: under another area, or <c>null</c> for the top
    /// level. A key may rename, and set or clear the summary, of an area with no goal; a <c>parentId</c> sent at all, even
    /// <c>null</c>, is refused whole.
    /// </summary>
    [HttpPatch("api/areas/{id:long}")]
    public async Task<ActionResult<AreaDto>> PatchArea(long id, AreaPatchRequest request, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        var byKey = await caller.IsProgramAsync(ct);

        var (refused, _) = await AreaWrites.EditAsync(db, caller, time, area, request, byKey, ct);
        if (refused is not null) return refused;

        return await AreaWrites.ReadOneAsync(db, id, ct);
    }

    /// <summary>Sets the area's note, 1 to 300 characters trimmed, and stamps who and when. Every save restamps. Answers the area.</summary>
    [HttpPut("api/areas/{id:long}/note")]
    public async Task<ActionResult<AreaDto>> PutNote(long id, AreaNoteRequest request, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        if (await caller.IsProgramAsync(ct)) return AreaWrites.Forbidden("writing a note is a person's call, not an agent's");

        var refused = await AreaWrites.SetNoteAsync(db, caller, time, area, request, ct);
        if (refused is not null) return refused;

        return await AreaWrites.ReadOneAsync(db, id, ct);
    }

    /// <summary>Clears the area's note. An area with no note answers the same, and writes no event.</summary>
    [HttpDelete("api/areas/{id:long}/note")]
    public async Task<IActionResult> DeleteNote(long id, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        if (await caller.IsProgramAsync(ct)) return AreaWrites.Forbidden("clearing a note is a person's call, not an agent's");

        var refused = await AreaWrites.ClearNoteAsync(db, caller, time, area, ct);
        if (refused is not null) return refused;

        return NoContent();
    }

    /// <summary>Removes an area that holds no capability and has no area under it, or answers <c>409</c> with the count.</summary>
    [HttpDelete("api/areas/{id:long}")]
    public async Task<IActionResult> DeleteArea(long id, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        if (await caller.IsProgramAsync(ct)) return AreaWrites.Forbidden("removing an area is a person's call, not an agent's");

        var refused = await AreaWrites.DeleteAsync(db, caller, time, area, ct);
        if (refused is not null) return refused;

        return NoContent();
    }

    /// <summary>
    /// Sets the area's goal: a level above the one it stands at, and optionally the day it is for. A person's call,
    /// never a key's. Refuses a heading, an area at 9, and a level at or below the area's own. Answers the area.
    /// </summary>
    [HttpPut("api/areas/{id:long}/goal")]
    public async Task<ActionResult<AreaDto>> PutGoal(long id, AreaGoalRequest request, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        if (await caller.IsProgramAsync(ct)) return GoalForbidden();

        var refused = await AreaWrites.SetGoalAsync(db, caller, time, area, request, await RaiserAsync(ct), ct);
        if (refused is not null) return refused;

        return await AreaWrites.ReadOneAsync(db, id, ct);
    }

    /// <summary>Clears the area's goal. Answers <c>204</c> whether or not there was one.</summary>
    [HttpDelete("api/areas/{id:long}/goal")]
    public async Task<IActionResult> DeleteGoal(long id, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        if (await caller.IsProgramAsync(ct)) return GoalForbidden();

        var refused = await AreaWrites.ClearGoalAsync(db, caller, time, area, await RaiserAsync(ct), ct);
        if (refused is not null) return refused;

        return NoContent();
    }

    private async Task<ClimbRaiser> RaiserAsync(CancellationToken ct) =>
        new(await SetterAuthority.CallerAsync(actors, ct), await caller.ActorNameAsync(ct));

    private static ObjectResult GoalForbidden() => CapabilityWrites.Forbidden("setting a goal is a person's call, not an agent's");

    /// <summary>
    /// What happened to the area, newest first: its events, and one <c>level_changed</c> for each row of its
    /// level history. Answers for one that has since been removed: 404 only where there is no event, no row and no area.
    /// </summary>
    [HttpGet("api/areas/{id:long}/events")]
    public async Task<ActionResult<ProjectEventDto[]>> GetEvents(long id, CancellationToken ct)
    {
        var events = await db.ProjectEvents.AsNoTracking()
            .Where(e => e.AreaId == id)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .ToListAsync(ct);

        var levels = await db.AreaLevels.AsNoTracking()
            .Where(l => l.AreaId == id)
            .OrderBy(l => l.At).ThenBy(l => l.Id)
            .ToListAsync(ct);

        if (events.Count == 0 && levels.Count == 0 && !await db.Areas.AnyAsync(a => a.Id == id, ct)) return NotFound();

        // Each row says what the level was from it, and the row before says what it was before: the first has no before.
        var changed = levels.Select((l, i) => new ProjectEventDto(
            -l.Id, l.ProjectId, l.AreaId, l.CapabilityId, "board", EfHatchProjectEvent.LevelChanged,
            IssueEventPayload.Parse(JsonSerializer.Serialize(new { from = i == 0 ? (int?)null : levels[i - 1].Level, to = l.Level, cause = l.Cause })),
            l.At));

        return events.Select(CapabilityWrites.MapEvent).Concat(changed)
            .OrderByDescending(e => e.At).ThenByDescending(e => Math.Abs(e.Id)) // a level row's id is negated, so by size, not sign
            .ToArray();
    }

    private Task<bool> IsVisibleBoardAsync(int id, CancellationToken ct) =>
        db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct);
}
