using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the board did by itself - see <see cref="GooseActions"/>. A separate controller from
/// <see cref="GooseController"/> so that one keeps its short constructor.
/// </summary>
[ApiController]
[Route("api/goose")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class GooseActionsController(
    HatchContext db, IAuthService keys, ICallerIdentity caller, IActorDirectory actors,
    IOptions<AuthOptions> auth, IOptions<HatchOptions> options, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Every pause and human-work question the board made, newest first. A pause on a runner the caller may not see is
    /// left out, as the Runners page leaves it out; a question on a ticket in a project the caller may not see is left
    /// out by the comment query filter.
    /// </summary>
    [HttpGet("actions")]
    public async Task<ActionResult<IReadOnlyList<GooseActionDto>>> ListActions(CancellationToken ct)
    {
        var reach = await RunnerReach.OfAsync(auth.Value.Enabled, caller, actors, ct);
        return Ok(await GooseActions.ReadAsync(db, keys, reach, options.Value, time.GetUtcNow(), ct));
    }
}
