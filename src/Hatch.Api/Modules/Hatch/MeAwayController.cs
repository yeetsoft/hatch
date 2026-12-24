using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The two writes on <c>/api/me/away</c>: a person says they are away until a time,
/// or says they are back.
/// </summary>
/// <remarks>
/// Its own controller, with no class-level attribute, for the reason
/// <see cref="MeHomeController"/> is one: <see cref="MeController"/> is open to a
/// key, and being away is a person's own say, never an agent's. While every owner
/// of a project is away its questions wait for the project's away times; see
/// <see cref="QuestionOwnersAway"/>.
/// </remarks>
[ApiController]
[Route("api/me")]
public class MeAwayController(
    HatchContext db,
    ICallerIdentity caller,
    IActorDirectory directory,
    TimeProvider time,
    ISiteSettingsService settings,
    ICallerScope callerScope,
    IOptions<AuthOptions> options) : ControllerBase
{
    /// <summary>
    /// Saves the time the caller is away until and answers what <c>GET /api/me</c>
    /// would now say. The checks run person, then principal, then the time, so a
    /// key never learns which times are valid.
    /// </summary>
    [HttpPut("away")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<MeDto>> PutAway([FromBody] PutAwayRequest body, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (await directory.PrincipalAsync(ct) is not { } principal)
            return new ObjectResult("saying you are away needs somebody signed in")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };

        var now = time.GetUtcNow();

        if (body?.Until is not { } until)
            return BadRequest("away needs an until: the time you are away until");

        if (until <= now)
            return BadRequest("away until must be a time after now; to say you are back, clear it");

        if (until > now.AddDays(PersonAway.MaxDays))
            return BadRequest($"away until must be no more than {PersonAway.MaxDays} days from now");

        var row = await db.PersonAways.FirstOrDefaultAsync(a => a.PersonId == principal.Id, ct);
        if (row is null)
        {
            db.PersonAways.Add(new EfHatchPersonAway
            {
                PersonId = principal.Id, Until = until, SetAt = now, SpellStartedAt = now,
            });
        }
        else
        {
            // Still away: the same stretch goes on, so its start is kept (null, for a row from before this
            // column, stays null). Not away: a fresh stretch begins now.
            if (row.Until <= now) row.SpellStartedAt = now;
            row.Until = until;
            row.SetAt = now;
            row.ReturnToldAt = null;
        }

        await db.SaveChangesAsync(ct);

        // One place composes the answer: the same call GET /api/me makes.
        return await new MeController(caller, settings, callerScope, options, db, time).GetMe(ct);
    }

    /// <summary>
    /// Says the caller is back: ends the row's stretch now rather than removing it, so
    /// <see cref="AwayReturnJob"/> still has when it began. Answers what <c>GET /api/me</c> would now say -
    /// nothing, since every read of <see cref="EfHatchPersonAway.Until"/> is strictly after now - and does
    /// the same when there was no row.
    /// </summary>
    [HttpDelete("away")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<MeDto>> DeleteAway(CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (await directory.PrincipalAsync(ct) is not { } principal)
            return new ObjectResult("saying you are back needs somebody signed in")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };

        var row = await db.PersonAways.FirstOrDefaultAsync(a => a.PersonId == principal.Id, ct);
        if (row is not null)
        {
            row.Until = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return await new MeController(caller, settings, callerScope, options, db, time).GetMe(ct);
    }

    /// <summary>
    /// A person, not a key - checked in the action as well as declared in the
    /// attribute, for <see cref="RunnersController"/>'s reason:
    /// <see cref="RoleGate"/> is dormant wherever the wall is off, and a
    /// guarantee that evaporates under a switch is not a guarantee.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("saying you are away is a person's own, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
