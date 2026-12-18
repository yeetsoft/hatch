using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What TRL each area of a project stands at, and what stops it reaching the next level. Read only,
/// and open to a key: see <see cref="ReadinessReads"/> for the rule and the cost.
/// </summary>
[ApiController]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class ReadinessController(HatchContext db, IActorDirectory actors, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Every area of every project in the caller's scope, or of the one project named. A project the
    /// caller cannot see, or that is not a board, answers 404.
    /// </summary>
    [HttpGet("api/readiness")]
    public async Task<ActionResult<ReadinessDto>> Get(int? projectId, CancellationToken ct)
    {
        if (projectId is { } id && !await db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct)) return NotFound();

        return await ReadinessReads.ReadAsync(db, actors, time, projectId, ct);
    }
}
