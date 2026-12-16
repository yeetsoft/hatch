using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Every merge train in one read: the trunk, the driver, what happens next and each approved ticket in
/// merge order, for every project the caller may see.
/// </summary>
[ApiController]
[Route("api/trains")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class TrainsController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time, Runners runners,
    IAuthService keys, RunnerSessions sessions, TrainShare? share = null) : ControllerBase
{
    private readonly Dispatch _dispatch = new(db, actors, claims, time, keys, sessions, runners);

    /// <summary>
    /// What every project's merge train holds, in the order the merge trains dialog draws them: standing, waiting,
    /// moving, then empty, and by project key inside each.
    /// </summary>
    /// <remarks>
    /// <para>Callers with the same scope share one answer while nothing it reads has been written, and for no
    /// longer than <see cref="TrainShare.Life"/> (see <see cref="TrainShare"/>). A driver's liveness and its last
    /// words may be that old. <c>bounds</c> says how long.</para>
    /// </remarks>
    [HttpGet]
    public async Task<ActionResult<TrainsDto>> Get(CancellationToken ct)
    {
        if (share is null) return (await BuildAsync(0, ct)).Answer;

        return await share.GetAsync(db.ScopeKey, token => BuildAsync((int)share.Life.TotalSeconds, token), ct);
    }

    private Task<TrainShare.Built> BuildAsync(int shareSeconds, CancellationToken ct) =>
        TrainsRead.BuildAsync(db, _dispatch, runners, keys, time, shareSeconds, ct);
}
