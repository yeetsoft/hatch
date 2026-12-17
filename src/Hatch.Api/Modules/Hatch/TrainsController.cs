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
/// merge order, for every project the caller may see, and where a person sets a runner aside from one.
/// </summary>
/// <remarks>
/// No class-level attribute, the way <see cref="ProjectsController"/> has none:
/// <see cref="RequireRoleAttribute"/> is <c>AllowMultiple = false</c>, so a method's own attribute would
/// replace the class's, and <see cref="Restart"/>, <see cref="SetAside"/>, <see cref="PutBack"/>, <see cref="PutDriver"/> and <see cref="ClearDriver"/> must stay closed to a key
/// whatever else is added beside it. Each carries its own.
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

    /// <summary>
    /// Chooses the runner that drives one project's train: while it passes every test it drives, whoever has run
    /// longer. When it fails one the usual rule fills in and the choice stays, so it drives again the moment it passes.
    /// </summary>
    /// <remarks>
    /// Only a person may call it, by the rule <see cref="SetAside"/> keeps, and never a key. A project the caller
    /// cannot see is a 404, a name no runner has a 400. A runner that fails any test now, being set aside or passed
    /// over included, is a 409 whose body names the test, and nothing is written. Choosing the runner already chosen
    /// writes nothing. Otherwise one <c>driver_chosen</c> event is written on the project's head ticket, the person its
    /// actor; with no head, none. Answers with the project's entry as <c>GET</c> gives it.
    /// </remarks>
    [HttpPut("{projectKey}/driver")]
    [RequireRole(PersonRole.User)]
    public Task<ActionResult<TrainDto>> PutDriver(string projectKey, TrainDriverRequest request, CancellationToken ct) =>
        ChooseAsync(projectKey, request?.Runner ?? "", ct);

    /// <summary>
    /// Clears the chosen driver, so the project returns to the able runner that has run longest. The same refusals as
    /// <see cref="PutDriver"/>; with nobody chosen it writes nothing. Otherwise one <c>driver_cleared</c> event is
    /// written on the head ticket, where there is one.
    /// </summary>
    [HttpDelete("{projectKey}/driver")]
    [RequireRole(PersonRole.User)]
    public Task<ActionResult<TrainDto>> ClearDriver(string projectKey, CancellationToken ct) =>
        ChooseAsync(projectKey, null, ct);

    private async Task<ActionResult<TrainDto>> ChooseAsync(string projectKey, string? runner, CancellationToken ct)
    {
        var wanted = (projectKey ?? "").Trim().ToUpperInvariant();
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Key == wanted, ct);
        if (project is null) return NotFound();

        var press = await driverPress.ForAsync(ct);
        if (!press.May(project.Id))
            return new ObjectResult(press.Refusal(project.Key)) { StatusCode = StatusCodes.Status403Forbidden };

        var clearing = runner is null;
        var name = (runner ?? "").Trim();

        if (!clearing)
        {
            if (!(await Runner.JoinAsync(db, keys, ct)).Any(r => string.Equals(r.Name, name, StringComparison.Ordinal)))
                return BadRequest($"{(name.Length == 0 ? "That" : $"\"{name}\"")} is not a runner the board knows. Names are the runners' key names; see GET /api/runners.");

            // Only the runner already chosen is let through unjudged: sending what the board holds writes nothing,
            // whether or not it can drive today.
            if (!string.Equals(project.TrainChosenDriver, name, StringComparison.Ordinal))
            {
                var election = await runners.ElectionAsync(db, keys, time.GetUtcNow(), ct);
                var row = election.GetValueOrDefault(project.Id, []).FirstOrDefault(r => r.Name == name);
                if (row is null || row.Tests.Any(t => t.Result != WalkResult.Passed))
                    return Conflict(await RefusalAsync(project, name, ct));
            }
        }

        var held = project.TrainChosenDriver;
        if (clearing ? held is not null : !string.Equals(held, name, StringComparison.Ordinal))
        {
            var now = time.GetUtcNow();
            var person = await caller.ActorNameAsync(ct);

            project.TrainChosenDriver = clearing ? null : name;
            project.TrainChosenBy = clearing ? null : person;
            project.TrainChosenAt = clearing ? null : now;

            if (project.TrainWatchedIssueId is { } headId && await db.Issues.FirstOrDefaultAsync(i => i.Id == headId, ct) is { } head)
            {
                head.Events.Add(new EfHatchIssueEvent
                {
                    Actor = person,
                    Kind = clearing ? EfHatchIssueEvent.DriverCleared : EfHatchIssueEvent.DriverChosen,
                    Payload = JsonSerializer.Serialize(new { runner = clearing ? held : name }),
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

    /// <summary>Why a runner cannot be chosen to drive a project, in the read's own words: the sentence its row carries, after "Cannot drive.".</summary>
    private async Task<string> RefusalAsync(EfHatchProject project, string name, CancellationToken ct)
    {
        const string cannot = "Cannot drive. ";
        var built = await TrainsRead.BuildAsync(db, _dispatch, runners, keys, actors, caller, auth, time, 0, ct);
        var result = built.Answer.Trains.FirstOrDefault(t => t.Project == project.Key)?.Election.Runners.FirstOrDefault(r => r.Name == name)?.Result
                     ?? $"{cannot}It has never been heard from.";

        return $"{name} cannot drive {project.Key}. {(result.StartsWith(cannot, StringComparison.Ordinal) ? result[cannot.Length..] : result)}";
    }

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
