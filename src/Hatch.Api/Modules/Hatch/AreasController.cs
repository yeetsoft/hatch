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

    /// <summary>The most areas one call to <see cref="PutGoals"/> may name.</summary>
    public const int MaxGoalAreas = 500;

    /// <summary>
    /// Sets, raises or clears the goal of many areas in one call: <c>level</c> null, or left out, clears. Each area
    /// follows the rules of <see cref="PutGoal"/>; one that refuses is left as it was and named in <c>failures</c> with
    /// the same sentence, and the rest are written, in one save. An id the caller cannot see is a failure, as one that
    /// does not exist; where none is visible the call answers <c>404</c>. A level outside 1 to 9, no area named, more
    /// than 500, or a day with no level is a <c>400</c> for the whole call. A key is refused with <c>403</c>.
    /// </summary>
    [HttpPut("api/areas/goals")]
    public async Task<ActionResult<AreaGoalsResultDto>> PutGoals(AreaGoalsRequest request, CancellationToken ct)
    {
        var ids = (request.AreaIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return BadRequest("name at least one area");
        if (ids.Count > MaxGoalAreas)
            return BadRequest($"a bulk goal covers at most {MaxGoalAreas} areas at once - this one named {ids.Count}");
        if (request.Level is null && request.By is not null) return BadRequest("a day needs a level");
        if (request.Level is { } asked && AreaWrites.GoalLevelRefusal(asked) is { } badLevel) return badLevel;

        var areas = await db.Areas.Where(a => ids.Contains(a.Id)).ToListAsync(ct);
        if (areas.Count == 0) return NotFound();
        if (await caller.IsProgramAsync(ct)) return GoalForbidden();

        return request.Level is { } level
            ? await AreaWrites.SetGoalsAsync(db, caller, time, ids, areas, level, request.By, await RaiserAsync(ct), ct)
            : await AreaWrites.ClearGoalsAsync(db, caller, time, ids, areas, ct);
    }

    private async Task<ClimbRaiser> RaiserAsync(CancellationToken ct) =>
        new(await SetterAuthority.CallerAsync(actors, ct), await caller.ActorNameAsync(ct));

    private static ObjectResult GoalForbidden() => CapabilityWrites.Forbidden("setting a goal is a person's call, not an agent's");

    /// <summary>
    /// A person asking for the next levels of these areas to be shaped. Each area, in the order sent, answers
    /// <c>filed</c> (with its ticket's key), <c>waiting</c> for the project's daily limit, <c>already</c> in flight, or
    /// <c>refused</c> with a sentence: not in this project, a heading, or already at the top of the scale. A key is
    /// refused whole; so is a project no playbook row would run a shaping for.
    /// </summary>
    [HttpPost("api/projects/{id:int}/areas/shape")]
    public async Task<ActionResult<AreaShapeOutcomeDto[]>> PostShape(
        int id, AreaShapeRequest request, [FromServices] RankService ranks, CancellationToken ct)
    {
        if (!await IsVisibleBoardAsync(id, ct)) return NotFound();
        if (await caller.IsProgramAsync(ct)) return AreaWrites.Forbidden("asking for next levels is a person's call, not an agent's");

        var areaIds = (request.AreaIds ?? []).Distinct().ToList();
        if (areaIds.Count == 0) return BadRequest("name at least one area to shape");

        var project = await db.Projects.FirstAsync(p => p.Id == id, ct);
        var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == id).ToListAsync(ct);
        if (Dispatch.MatchAreaShaping(playbooks, id) is null)
            return BadRequest($"{project.Key} has no shaping playbook row - add one on the Playbooks page first");

        // Held from before the read of what is in flight until the answer is read, so no other ask adds a
        // row for the same area and no filer takes one of these and leaves the answer saying it waits.
        await using var transaction = await ShapingFiler.TakeTurnAsync(db, id, ct);

        var areas = await db.Areas.Where(a => a.ProjectId == id).ToListAsync(ct);
        var inFlight = await ShapingStanding.InFlightAreaIdsAsync(db, id, ct);

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        var answers = new Dictionary<long, AreaShapeOutcomeDto>();
        var asked = new List<(EfHatchArea Area, EfHatchAreaShaping Row)>();

        foreach (var areaId in areaIds)
        {
            var area = areas.FirstOrDefault(a => a.Id == areaId);
            if (area is null)
            {
                answers[areaId] = new(areaId, "refused", Sentence: $"area {areaId} is not an area of this project");
                continue;
            }

            if (inFlight.Contains(area.Id))
            {
                answers[areaId] = new(areaId, "already", Sentence: $"{area.Name} already has a shaping on its way");
                continue;
            }

            // A heading has no level of its own: nothing written on it, and areas under it.
            var standing = await AreaWrites.StandingAsync(db, area.Id, ct);
            if (standing is null)
            {
                answers[areaId] = new(areaId, "refused", Sentence: $"{area.Name} is a heading - it has no level, so there is nothing to shape");
                continue;
            }

            if (Math.Max(area.GoalLevel ?? 0, standing.Value) >= ReadinessScale.MaxLevel)
            {
                answers[areaId] = new(areaId, "refused", Sentence: $"{area.Name} stands or aims at TRL {ReadinessScale.MaxLevel}, so there is nothing left to shape");
                continue;
            }

            var row = new EfHatchAreaShaping { ProjectId = id, AreaId = area.Id, RequestedBy = actor, RequestedAt = now };
            db.AreaShapings.Add(row);
            asked.Add((area, row));
        }

        if (asked.Count > 0)
        {
            // The rows first, so their ids are there for the events.
            await db.SaveChangesAsync(ct);
            foreach (var (area, row) in asked)
                AreaWrites.Record(db, area, actor, EfHatchProjectEvent.ShapingAsked, new { shapingId = row.Id, by = actor }, now);
            await db.SaveChangesAsync(ct);

            var shapingIds = asked.ToDictionary(a => a.Row.Id, a => a.Area.Id);
            var filings = await ShapingFiler.FileDueAsync(db, ranks, project, now, ct);
            var byShaping = filings.ToDictionary(f => f.ShapingId);

            var verdictSentence = (await ShapingStanding.ReadAsync(db, project, now, ct)).Verdict.Sentence;
            foreach (var (shapingId, areaId) in shapingIds)
            {
                answers[areaId] = byShaping.GetValueOrDefault(shapingId) switch
                {
                    { Kind: ShapingFilingKind.Filed } filed => new(areaId, "filed", filed.IssueKey),
                    { Kind: ShapingFilingKind.Withdrawn } => new(areaId, "refused", Sentence: "there is nothing left to shape in this area"),
                    _ => new(areaId, "waiting", Sentence: verdictSentence),
                };
            }
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return areaIds.Select(a => answers[a]).ToArray();
    }

    /// <summary>
    /// Withdraws an ask for the area's next levels that has not been filed yet. An area with none waiting answers
    /// <c>204</c> and writes nothing; one whose ticket is already on its way answers <c>409</c> naming the ticket.
    /// </summary>
    [HttpDelete("api/areas/{id:long}/shape")]
    public async Task<IActionResult> DeleteShape(long id, CancellationToken ct)
    {
        if (await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();
        if (await caller.IsProgramAsync(ct)) return AreaWrites.Forbidden("withdrawing a request for next levels is a person's call, not an agent's");

        // A filing under way finishes first, so the ask it took reads as filed.
        await using var transaction = await ShapingFiler.TakeTurnAsync(db, area.ProjectId, ct);

        var waiting = await db.AreaShapings.FirstOrDefaultAsync(s => s.AreaId == id && s.IssueId == null, ct);
        if (waiting is null)
        {
            var inFlight = await ShapingStanding.InFlightAreaIdsAsync(db, area.ProjectId, ct);
            if (!inFlight.Contains(id)) return NoContent();

            var number = await db.AreaShapings.AsNoTracking()
                .Where(s => s.AreaId == id && s.IssueId != null)
                .OrderByDescending(s => s.FiledAt)
                .Select(s => s.Issue!.Number)
                .FirstAsync(ct);
            var key = await db.Projects.AsNoTracking().Where(p => p.Id == area.ProjectId).Select(p => p.Key).FirstAsync(ct);
            return Conflict($"{key}-{number} is already filed for {area.Name}, so the ask cannot be withdrawn");
        }

        AreaWrites.Record(db, area, await caller.ActorNameAsync(ct), EfHatchProjectEvent.ShapingWithdrawn,
            new { shapingId = waiting.Id, why = "person" }, time.GetUtcNow());
        db.AreaShapings.Remove(waiting);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return NoContent();
    }

    /// <summary>
    /// What happened to the area, newest first: its events, and one <c>level_changed</c> for each row of its
    /// level history. Answers for one that has since been removed: 404 only where there is no event, no row and no area.
    /// </summary>
    [HttpGet("api/areas/{id:long}/events")]
    public async Task<ActionResult<ProjectEventDto[]>> GetEvents(long id, CancellationToken ct)
    {
        var events = await AreaWrites.EventsAsync(db, id, null, ct);

        if (events.Length == 0 && !await db.Areas.AnyAsync(a => a.Id == id, ct)) return NotFound();

        return events;
    }

    private Task<bool> IsVisibleBoardAsync(int id, CancellationToken ct) =>
        db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct);
}
