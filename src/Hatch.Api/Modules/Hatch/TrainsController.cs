using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Every merge train in one read: the trunk, the driver, what happens next and each approved ticket in
/// merge order, for every project the caller may see, and where a person sets a runner aside from one.
/// </summary>
/// <remarks>
/// No class-level attribute: a method-level one does not replace it but runs beside it, so the read that a key may
/// take and the two routes only a person may call each carry their own.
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

    private Task<TrainShare.Built> BuildAsync(int shareSeconds, CancellationToken ct) =>
        TrainsRead.BuildAsync(db, _dispatch, runners, keys, actors, caller, auth, time, shareSeconds, ct);

    /// <summary>Fills <see cref="TrainElectionDto.Press"/> on every train, the one part of the answer that is never shared.</summary>
    private async Task<TrainsDto> WithPressAsync(TrainsDto answer, CancellationToken ct)
    {
        var press = await driverPress.ForAsync(ct);
        var ids = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Key, p => p.Id, StringComparer.Ordinal, ct);

        return answer with { Trains = [.. answer.Trains.Select(t => WithPress(t, press, ids[t.Project]))] };
    }

    private static TrainDto WithPress(TrainDto train, DriverPress.Reach press, int projectId) => train with
    {
        Election = train.Election with
        {
            Press = press.May(projectId) ? new TrainPressDto(true, null) : new TrainPressDto(false, press.Refusal(train.Project)),
        },
    };

    /// <summary>
    /// Sets a runner aside from one project's train: it cannot drive that project until a person puts it back, a
    /// different thing from the board's own pass-over, which it forgets when the head changes and hands back when
    /// nobody else can drive. The runner still drives its other projects and still takes work. The loop learns of it
    /// on its next beat.
    /// </summary>
    /// <remarks>
    /// Only a person may call it - a signed-in owner of the project, an admin, or the person at a board with no
    /// sign-in - and never a key. A project the caller cannot see is a 404, a name no runner has a 400. Asking for what
    /// the board already holds writes nothing. Otherwise one <c>runner_set_aside</c> event is written on the project's
    /// head ticket, the person its actor; with no head, none. Answers with the project's entry as <c>GET</c> gives it.
    /// </remarks>
    [HttpPut("{projectKey}/aside/{runner}")]
    [RequireRole(PersonRole.User)]
    public Task<ActionResult<TrainDto>> SetAside(string projectKey, string runner, CancellationToken ct) =>
        PressAsync(projectKey, runner, aside: true, ct);

    /// <summary>
    /// Puts a runner set aside back, so it may drive the project again. The same refusals as <see cref="SetAside"/>;
    /// putting back a runner that is not set aside writes nothing. Writes one <c>runner_put_back</c> event on the
    /// head ticket where it changed something and there is a head.
    /// </summary>
    [HttpDelete("{projectKey}/aside/{runner}")]
    [RequireRole(PersonRole.User)]
    public Task<ActionResult<TrainDto>> PutBack(string projectKey, string runner, CancellationToken ct) =>
        PressAsync(projectKey, runner, aside: false, ct);

    private async Task<ActionResult<TrainDto>> PressAsync(string projectKey, string runner, bool aside, CancellationToken ct)
    {
        var wanted = (projectKey ?? "").Trim().ToUpperInvariant();
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Key == wanted, ct);
        if (project is null) return NotFound();

        var press = await driverPress.ForAsync(ct);
        if (!press.May(project.Id))
            return new ObjectResult(press.Refusal(project.Key)) { StatusCode = StatusCodes.Status403Forbidden };

        var name = (runner ?? "").Trim();
        var held = await db.ProjectRunnerAsides.FirstOrDefaultAsync(a => a.ProjectId == project.Id && a.Runner == name, ct);

        // A row already there passes either way, so a runner whose key is gone can still be put back.
        if (held is null && !(await Runner.JoinAsync(db, keys, ct)).Any(r => string.Equals(r.Name, name, StringComparison.Ordinal)))
            return BadRequest($"{(name.Length == 0 ? "That" : $"\"{name}\"")} is not a runner the board knows. Names are the runners' key names; see GET /api/runners.");

        if (aside != (held is not null))
        {
            var now = time.GetUtcNow();
            var person = await caller.ActorNameAsync(ct);

            if (aside) db.ProjectRunnerAsides.Add(new EfHatchProjectRunnerAside { ProjectId = project.Id, Runner = name, SetBy = person, SetAt = now });
            else db.ProjectRunnerAsides.Remove(held!);

            if (project.TrainWatchedIssueId is { } headId && await db.Issues.FirstOrDefaultAsync(i => i.Id == headId, ct) is { } head)
            {
                head.Events.Add(new EfHatchIssueEvent
                {
                    Actor = person,
                    Kind = aside ? EfHatchIssueEvent.RunnerSetAside : EfHatchIssueEvent.RunnerPutBack,
                    Payload = JsonSerializer.Serialize(new { runner = name }),
                    At = now,
                });
                head.UpdatedAt = now;
            }

            await db.SaveChangesAsync(ct);
        }

        var built = await TrainsRead.BuildAsync(db, _dispatch, runners, keys, actors, caller, auth, time, 0, ct);
        var entry = built.Answer.Trains.FirstOrDefault(t => t.Project == project.Key);
        return entry is null ? NotFound() : WithPress(entry, press, project.Id);
    }
}
