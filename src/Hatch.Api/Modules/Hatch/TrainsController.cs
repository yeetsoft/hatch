using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Every merge train in one read: the trunk, the driver, what happens next and each approved ticket in
/// merge order, for every project the caller may see.
/// </summary>
/// <remarks>
/// No class-level attribute, the way <see cref="ProjectsController"/> has none:
/// <see cref="RequireRoleAttribute"/> is <c>AllowMultiple = false</c>, so a method's own attribute would
/// replace the class's, and <see cref="Restart"/> must stay closed to a key whatever else is added beside it.
/// </remarks>
[ApiController]
[Route("api/trains")]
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
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<TrainsDto>> Get(CancellationToken ct)
    {
        var reach = await RunnerReach.OfAsync(auth.Value.Enabled, caller, actors, ct);
        var reachKey = reach.All ? "*" : reach.PersonId?.ToString() ?? "";

        var answer = share is null
            ? (await BuildAsync(0, ct)).Answer
            : await share.GetAsync($"{db.ScopeKey}|{reachKey}", token => BuildAsync((int)share.Life.TotalSeconds, token), ct);

        return await WithPressAsync(answer, ct);
    }

    /// <summary>
    /// Restarts one project's merge train: the watch forgets its head and its pass-overs, one restart is left
    /// outstanding for the loops to hear, and the head ticket, where there is one, records who asked.
    /// </summary>
    /// <remarks>
    /// <para>An owner of the project or an admin, signed in as a person - never a key, which is why this carries its own
    /// plain <see cref="RequireRoleAttribute"/>, as <see cref="ProjectsController.PutLanding"/> does: its
    /// neighbours accept one. A second press replaces the first and clears who heard it. It merges nothing, approves
    /// nothing, moves nothing and skips no check.</para>
    /// <para>With no head the restart is still outstanding and the answer is still <c>200</c>; there is only no ticket
    /// to write the event on.</para>
    /// </remarks>
    [HttpPost("{projectKey}/restart")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<TrainRestartDto>> Restart(string projectKey, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Key == projectKey, ct);
        if (project is null) return NotFound();

        if (!await driverPress.MayAsync(project.Id, ct))
            return StatusCode(StatusCodes.Status403Forbidden, (await driverPress.ForAsync(ct)).Refusal(project.Key, "restart its train"));

        var now = time.GetUtcNow();
        var by = (await actors.MeAsync(ct))!.Name;

        TrainWatch.Forget(project);
        project.TrainRestartSeq++;
        project.TrainRestartBy = by;
        project.TrainRestartAt = now;
        project.TrainRestartHeard = "[]";

        var head = (await _dispatch.TrainHeadsAsync(now, ct)).FirstOrDefault(h => h.ProjectId == project.Id);
        if (head is not null && await db.Issues.FirstOrDefaultAsync(i => i.Id == head.IssueId, ct) is { } issue)
        {
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = await caller.ActorNameAsync(ct),
                Kind = EfHatchIssueEvent.TrainRestarted,
                Payload = JsonSerializer.Serialize(new { project = project.Key, sequence = project.TrainRestartSeq }),
                At = now,
            });
            issue.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        return new TrainRestartDto(project.TrainRestartSeq, by, now, [], false, null);
    }

    /// <summary>
    /// A loop saying it heard the project's newest restart, so it is not told again. Only a runner's key hears; the
    /// runner is the key's own name and never anything the body carries. A number other than the current one - a
    /// press has replaced it since - writes nothing, and a runner already heard writes nothing a second time.
    /// </summary>
    [HttpPost("{projectKey}/restart/heard")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<IActionResult> RestartHeard(string projectKey, TrainRestartHeardRequest request, CancellationToken ct)
    {
        // The project first, so an unknown, hidden or list key reads as absent to a person as to a key; only then is a
        // person told that hearing is a runner's.
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Key == projectKey, ct);
        if (project is null) return NotFound();

        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Key } me)
            return StatusCode(StatusCodes.Status403Forbidden, "only a runner's own key says it heard a restart");

        if (request.Sequence != project.TrainRestartSeq || project.TrainRestartSeq <= 0) return NoContent();

        if (TrainRestarts.Hear(project, me.Name, time.GetUtcNow())) await db.SaveChangesAsync(ct);

        return NoContent();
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
