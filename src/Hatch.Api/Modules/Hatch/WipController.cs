using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which columns are work in progress, and how much of one slice of the board
/// may sit across them at once.
/// </summary>
/// <remarks>
/// Its own controller for the same reason <see cref="IssueExpediteController"/>
/// is, and cut the same way: no class-level attribute, so the write below
/// inherits no key acceptance from anything. A key that could raise the limit or empty
/// the section could pull more of its own work in overnight - the dispatcher
/// stalls at a full WIP section, and a key that could widen the section it is
/// stalled behind would be an agent lifting its own ceiling.
///
/// <para>Reading is open to a key, like <see cref="RunnersController"/>'s read
/// is: an agent that is refused a dispatch because the section is full is
/// entitled to be told why. Writing carries the second check <see cref="NotAPerson"/>
/// makes, for <see cref="IssueClaimController.NotAPerson"/>'s reason:
/// <c>RoleGate</c> is dormant wherever the wall is off, and a keyless runner
/// there is a program too.</para>
/// </remarks>
[ApiController]
[Route("api/wip")]
public class WipController(
    HatchContext db, ICallerIdentity caller,
    IActorDirectory? actors = null, IssueClaims? claims = null, Dispatch? dispatch = null, TimeProvider? time = null) : ControllerBase
{
    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<WipSectionDto>> GetWip(CancellationToken ct) => await SectionAsync(ct);

    /// <summary>
    /// Set the limit, the section, or both - under the bulk rule every other
    /// clearable field in Hatch follows: a field left out is left alone.
    /// </summary>
    /// <remarks>
    /// Everything is validated before anything is touched, so a request naming
    /// a good limit and a bad column changes neither. <paramref name="request"/>'s
    /// <c>StatusIds</c>, when sent, is the whole section: every column in the
    /// house is set to <see cref="EfHatchStatus.IsWip"/> true if it is named and
    /// false otherwise, which is what lets a flag stranded on a column that has
    /// since become deferred or terminal be cleared by the next write that
    /// touches the section at all.
    /// </remarks>
    [HttpPut]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<WipSectionDto>> PutWip(WipSectionRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var limit = WipLimitSpec.Parse(request.Limit, "a WIP limit");
        if (limit.Error is not null) return BadRequest(limit.Error);
        var epicLimit = WipLimitSpec.Parse(request.EpicLimit, "an epic limit");
        if (epicLimit.Error is not null) return BadRequest(epicLimit.Error);

        var ids = request.StatusIds?.Distinct().ToList();
        if (ids is not null)
        {
            var named = await db.Statuses.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
            foreach (var id in ids)
            {
                if (!named.TryGetValue(id, out var status)) return BadRequest($"there is no column {id}");
                if (status.IsDeferred) return BadRequest($"\"{status.Name}\" is deferred - shelved work is never in progress");
                if (status.IsTerminal) return BadRequest($"\"{status.Name}\" is a done column - shipped work is never in progress");
            }
        }

        var changed = false;

        if (await ApplyLimitAsync(EfHatchWipLimit.StoriesAndBugs, limit, ct)) changed = true;
        if (await ApplyLimitAsync(EfHatchWipLimit.Epics, epicLimit, ct)) changed = true;

        if (ids is not null)
        {
            var wanted = ids.ToHashSet();
            foreach (var status in await db.Statuses.ToListAsync(ct))
            {
                var isWip = wanted.Contains(status.Id);
                if (status.IsWip != isWip)
                {
                    status.IsWip = isWip;
                    changed = true;
                }
            }
        }

        if (changed) await db.SaveChangesAsync(ct);

        return await SectionAsync(ct);
    }

    /// <summary>
    /// The section as the read says it. Where a slice holds a multiple of
    /// runners, it is resolved against the live fleet, so the number read is the
    /// number the gate holds the slice to.
    /// </summary>
    private async Task<WipSectionDto> SectionAsync(CancellationToken ct) =>
        await Wip.SectionAsync(db, ct, actors, claims, dispatch, time?.GetUtcNow());

    /// <summary>
    /// Writes one slice's limit as <see cref="WipLimitSpec.Parse"/> read it. A
    /// multiple of runners stores the multiple in both <c>Limit</c> and
    /// <c>PerRunner</c>, so a reader that ignores <c>PerRunner</c> reads a real
    /// number. True where anything changed.
    /// </summary>
    private async Task<bool> ApplyLimitAsync(string types, WipLimitSpec.Parsed spec, CancellationToken ct)
    {
        if (!spec.Clearing && !spec.Sets) return false;

        var row = await db.WipLimits.FirstOrDefaultAsync(w => w.Types == types, ct);
        if (spec.Clearing)
        {
            if (row is null) return false;
            db.WipLimits.Remove(row);
            return true;
        }

        if (row is null)
        {
            db.WipLimits.Add(new EfHatchWipLimit { Types = types, Limit = spec.Number, PerRunner = spec.PerRunner });
            return true;
        }

        if (row.Limit == spec.Number && row.PerRunner == spec.PerRunner) return false;
        row.Limit = spec.Number;
        row.PerRunner = spec.PerRunner;
        return true;
    }

    // ---- The one narrowing ----

    /// <summary>
    /// A person, not a key. Which columns are work in progress, and how much of
    /// it, is the operator's to set - not an agent's, for
    /// <see cref="RunnersController.NotAPerson"/>'s reason: a key that could
    /// raise its own ceiling could dispatch through it.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("which columns are work in progress, and how much of it, is the operator's to set - not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
