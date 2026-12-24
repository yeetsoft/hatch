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
/// The write on <c>/api/me</c> that turns a person's Peck clock on or off.
/// </summary>
/// <remarks>
/// Its own controller, with no class-level attribute, for the reason
/// <see cref="MeHomeController"/> is one: <see cref="MeController"/> is open
/// to a key, and the clock is a person's own setting, never an agent's. Peck's
/// alone, so it wears <see cref="RequirePeckAttribute"/> as a route; the
/// <c>clock</c> change in the todo queue is covered by the queue's own.
/// </remarks>
[ApiController]
[Route("api/me")]
public class MeClockController(
    HatchContext db,
    ICallerIdentity caller,
    IActorDirectory directory,
    TimeProvider time,
    ISiteSettingsService settings,
    ICallerScope callerScope,
    IOptions<AuthOptions> options) : ControllerBase
{
    /// <summary>
    /// Saves the caller's clock setting and answers what <c>GET /api/me</c> would
    /// now say. The checks run person, then principal, then the body, so a key
    /// never learns what is valid.
    /// </summary>
    [HttpPut("clock")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<MeDto>> PutClock([FromBody] PutClockRequest body, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (await directory.PrincipalAsync(ct) is not { } principal)
            return new ObjectResult("turning the clock off needs somebody signed in")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            };

        if (body?.On is not { } on)
            return BadRequest("the clock is set with on: true or on: false");

        var now = time.GetUtcNow();

        var row = await db.PersonClocks.FirstOrDefaultAsync(c => c.PersonId == principal.Id, ct);
        if (row is null)
            db.PersonClocks.Add(new EfHatchPersonClock { PersonId = principal.Id, ClockOn = on, UpdatedAt = now });
        else
        {
            row.ClockOn = on;
            row.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        // One place composes the answer: the same call GET /api/me makes.
        return await new MeController(caller, settings, callerScope, options, db, time).GetMe(ct);
    }

    /// <summary>
    /// A person, not a key - checked in the action as well as declared in the
    /// attribute, for the reason <see cref="MeHomeController"/> does it:
    /// <see cref="RoleGate"/> is dormant wherever the wall is off. A keyless
    /// runner that named itself with the runner header is refused too.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("turning the clock off is a person's own, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
