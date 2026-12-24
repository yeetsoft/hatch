using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Puts an area's goal on the board: files one ambition for the gap to it and joins the capabilities in the gap that have
/// nothing behind them. What has nothing behind it is <see cref="ReadinessReads.HasWorkBehind"/>'s to say, the same rule the
/// readiness page draws, so the dialog and this route cannot disagree.
/// </summary>
/// <remarks>
/// A class of its own, as <see cref="DreamShapeController"/> is, for the reason it has no class-level
/// <see cref="RequireRoleAttribute"/>: the attribute is <c>AllowMultiple = false</c>, so one that accepts a key would replace
/// the action's tighter, person-only one. <see cref="AreasController"/> also has no <see cref="RankService"/> or
/// <see cref="IssueClaims"/> to file an issue with.
/// </remarks>
[ApiController]
public class AreaSlotController(
    HatchContext db, TimeProvider time, ICallerIdentity caller,
    IActorDirectory actors, RankService ranks, IssueClaims claims) : ControllerBase
{
    /// <summary>
    /// Files one ambition, in the leftmost column and due on the goal's day, and joins to it each capability in the gap
    /// with nothing behind it, in gap order. Answers <c>201</c> with the ambition and the ids joined. Refuses, in this
    /// order and with <c>400</c>: an area with no goal, a goal already met, an area with an open climb (in a project with a
    /// ladder), a gap with nothing left to take on.
    /// </summary>
    [HttpPost("api/areas/{id:long}/goal/slot")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<AreaSlotDto>> PostSlot(long id, CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
            return CapabilityWrites.Forbidden("putting a gap on the board is a person's call, not an agent's");

        if (await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct) is not { } area) return NotFound();

        var now = time.GetUtcNow();
        var read = await ReadinessReads.ReadAsync(db, actors, time, area.ProjectId, since: now, basis: "slot", ct);
        var standing = read.Projects.SelectMany(p => p.Areas).FirstOrDefault(a => a.Id == id);
        if (standing is null) return NotFound();

        if (standing.Goal is not { } goal)
            return BadRequest($"{area.Name} has no goal to put on the board");
        if (goal.Met)
            return BadRequest($"{area.Name} already meets its goal of TRL {goal.Level}");
        if (await AreaWrites.HasLadderAsync(db, area.ProjectId, ct)
            && await db.AreaClimbs.AnyAsync(c => c.AreaId == area.Id && c.EndedAt == null, ct))
            return BadRequest($"{area.Name} is climbing to Level {goal.Level}, so the climb files its work");

        var byId = standing.Capabilities.ToDictionary(c => c.Id);
        var lines = goal.Gap
            .Select(g => (Gap: g, Capability: byId[g.CapabilityId]))
            .Select(g => (g.Gap, g.Capability, Behind: ReadinessReads.HasWorkBehind(g.Capability)
                ? GoalSlot.BehindOf(g.Capability.AmbitionKey, g.Capability.ServedBy.Select(e => e.Key).ToList())
                : null))
            .ToList();
        var carry = lines.Where(l => l.Behind is null).Select(l => l.Gap.CapabilityId).ToList();
        if (carry.Count == 0)
            return BadRequest($"every capability in the gap to TRL {goal.Level} already has work behind it - there is nothing to put on the board");

        // The house name, not the read's: the ambition says TRL, so the name beside it is the house scale's.
        var specification = GoalSlot.Specification(
            area.Name, goal.Level, ReadinessScale.Levels[goal.Level].Name, goal.By,
            lines.Select(l => new GoalSlot.Line(l.Gap.Level, l.Gap.ShortName, l.Behind)).ToList());

        var actor = await caller.ActorNameAsync(ct);

        // The filing and the joins commit together.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        var issues = new IssuesController(db, ranks, actors, claims, caller, time, new ProjectAccess(db, actors)) { ControllerContext = ControllerContext };
        var created = await issues.CreateIssueAsync(
            new IssueCreateRequest(area.ProjectId, "ambition", GoalSlot.Title(area.Name, goal.Level), null, null, null, GoalSlot.Due(goal.By))
            { Specification = specification },
            priority: null, ct, boardWrote: true);
        if (created.Result is not CreatedAtActionResult { Value: IssueDto dto }) return created.Result!;

        // Read after the filing, tracked: a retried mint clears the change tracker, so nothing is loaded before it.
        IssueKey.TryParse(dto.Key, out _, out var number);
        var ambition = await db.Issues.FirstAsync(i => i.ProjectId == dto.ProjectId && i.Number == number, ct);
        var rows = (await db.Capabilities.Where(c => carry.Contains(c.Id) && c.IssueId == null).ToListAsync(ct))
            .OrderBy(c => carry.IndexOf(c.Id))
            .ToList();
        if (rows.Count == 0)
            return BadRequest($"every capability in the gap to TRL {goal.Level} already has work behind it - there is nothing to put on the board");

        var position = 1;
        foreach (var row in rows)
        {
            row.IssueId = ambition.Id;
            row.Position = position++;
            row.UpdatedAt = now;
            ambition.Events.Add(CapabilityWrites.IssueEvent(actor, EfHatchIssueEvent.CapabilityAdded,
                new { id = row.Id, position = row.Position, statement = row.Statement, howToTell = row.HowToTell, name = row.Name }, now));
        }
        ambition.UpdatedAt = now;

        var carried = rows.Select(r => r.Id).ToList();
        db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = area.ProjectId,
            AreaId = area.Id,
            Actor = actor,
            Kind = EfHatchProjectEvent.GoalSlotted,
            Payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                id = area.Id,
                ambition = dto.Key,
                carried,
                staying = lines.Where(l => l.Behind is not null).Select(l => l.Gap.CapabilityId).ToList(),
            }),
            At = now,
        });

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return Created($"/api/issues/{dto.Key}", new AreaSlotDto(dto.Key, dto.Title, carried));
    }
}
