using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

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
    IAuthService keys, RunnerSessions sessions, ICallerIdentity caller, IOptions<AuthOptions> auth, DriverPress driverPress,
    TrainShare? share = null) : ControllerBase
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
    /// <para>Who may see which runner on <c>election.runners</c> is part of that shared answer too, so the share
    /// key also carries <see cref="RunnerReach"/>'s own answer - every caller or just this one's own. Whether the
    /// caller may press the election is never part of it: it is filled in by <see cref="WithPressAsync"/> after
    /// the shared answer is in hand, so one caller's own permission is never handed to another.</para>
    /// </remarks>
    [HttpGet]
    public async Task<ActionResult<TrainsDto>> Get(CancellationToken ct)
    {
        var reach = await RunnerReach.OfAsync(auth.Value.Enabled, caller, actors, ct);
        var reachKey = reach.All ? "*" : reach.PersonId?.ToString() ?? "";

        var answer = share is null
            ? (await BuildAsync(0, ct)).Answer
            : await share.GetAsync($"{db.ScopeKey}|{reachKey}", token => BuildAsync((int)share.Life.TotalSeconds, token), ct);

        return await WithPressAsync(answer, ct);
    }

    private Task<TrainShare.Built> BuildAsync(int shareSeconds, CancellationToken ct) =>
        TrainsRead.BuildAsync(db, _dispatch, runners, keys, actors, caller, auth, time, shareSeconds, ct);

    /// <summary>Fills <see cref="TrainElectionDto.Press"/> on every train, the one part of the answer that is never shared.</summary>
    private async Task<TrainsDto> WithPressAsync(TrainsDto answer, CancellationToken ct)
    {
        var press = await driverPress.ForAsync(ct);
        var ids = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Key, p => p.Id, StringComparer.Ordinal, ct);

        return answer with
        {
            Trains = [.. answer.Trains.Select(t => t with
            {
                Election = t.Election with
                {
                    Press = press.May(ids[t.Project]) ? new TrainPressDto(true, null) : new TrainPressDto(false, press.Refusal(t.Project)),
                },
            })],
        };
    }
}
