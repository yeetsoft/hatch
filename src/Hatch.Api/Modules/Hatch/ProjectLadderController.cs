using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's ladder: read by anyone who can see the project, a key included, and written whole by an owner.
/// </summary>
/// <remarks>
/// Every action is decorated, with no class-level attribute, for <see cref="ProjectsController"/>'s reason. A project
/// the caller cannot see is a 404, from the filtered <c>db.Projects</c> lookup.
/// </remarks>
[ApiController]
[Route("api/projects")]
public class ProjectLadderController(
    HatchContext db, TimeProvider time, ICallerIdentity caller, IProjectAccess access,
    Dispatch dispatch, ILogger<ProjectLadderController> logger) : ControllerBase
{
    /// <summary>How many changes the history answers where it is not told.</summary>
    public const int DefaultHistory = 20;

    /// <summary>The most it answers, whatever it is told.</summary>
    public const int MaxHistory = 100;

    [HttpGet("{id:int}/ladder")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<ProjectLadderDto>> GetLadder(int id, CancellationToken ct)
    {
        if (await BoardProjectAsync(id, ct) is null) return NotFound();

        return await AnswerAsync(id, ct);
    }

    /// <summary>
    /// Replaces the whole ladder. Every fault is answered at once and nothing is written where there is one; a
    /// <c>basedOn</c> that is not the current version is a 409; the ladder already held writes nothing; an empty
    /// one clears it.
    /// </summary>
    /// <remarks>
    /// An owner only, and a key is refused in the action as well as by the attribute, since <c>RoleGate</c> is off
    /// wherever the wall is.
    /// </remarks>
    [HttpPut("{id:int}/ladder")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectLadderDto>> PutLadder(int id, ProjectLadderWriteRequest request, CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
            return Forbidden("a project's ladder is an owner's to set, not an agent's");

        if (await BoardProjectAsync(id, ct) is not { } project) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return Forbidden($"only an owner of {project.Key} may set its ladder");

        var asFields = request.Stages is not null || request.Levels is not null;
        if (asFields == (request.Yaml is not null))
            return BadRequest("a ladder is written as \"stages\" and \"levels\" or as \"yaml\" - send one of the two");

        LadderDto ladder;
        if (request.Yaml is { } yaml)
        {
            var (parsed, problem) = LadderFile.Parse(yaml);
            if (problem is not null) return BadRequest(problem);
            ladder = parsed!;
        }
        else
        {
            ladder = new LadderDto(request.Stages ?? [], request.Levels ?? []);
        }

        // Asked here too, so a stale write is told it is stale and not what is wrong with its ladder.
        var version = await db.ProjectLadders.Where(l => l.ProjectId == id).Select(l => l.Version).FirstOrDefaultAsync(ct);
        if (request.BasedOn != version) return Conflict(LadderWrites.Stale);

        var faults = LadderChecks.Check(ladder, await dispatch.PlaybooksForLadderAsync(project, ct), project);
        if (faults.Count > 0) return BadRequest(new { faults });

        var actor = await caller.ActorNameAsync(ct);
        if (!await LadderWrites.WriteAsync(db, project, ladder, request.BasedOn, actor, time.GetUtcNow(), null, ct))
            return Conflict(LadderWrites.Stale);

        logger.LogInformation("Project {ProjectKey} ladder written by {Actor}", project.Key, actor);
        return await AnswerAsync(id, ct);
    }

    /// <summary>Every change to the ladder, newest first.</summary>
    [HttpGet("{id:int}/ladder/history")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<LadderHistoryEntryDto>>> GetHistory(
        int id, [FromQuery] int? limit, CancellationToken ct)
    {
        if (await BoardProjectAsync(id, ct) is null) return NotFound();

        if (limit < 1) return BadRequest("a limit is at least 1");

        var events = await db.ProjectEvents.AsNoTracking()
            .Where(e => e.ProjectId == id && e.Kind == EfHatchProjectEvent.LadderChanged)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Take(Math.Min(limit ?? DefaultHistory, MaxHistory))
            .ToListAsync(ct);

        return events.Select(LadderWrites.ReadEntry).ToList();
    }

    /// <summary>
    /// The project, with the repositories <see cref="Dispatch.PlaybooksForLadderAsync"/> reads. A list is already
    /// filtered out on a route that does not take lists; the kind check only holds that if one ever does.
    /// </summary>
    private Task<EfHatchProject?> BoardProjectAsync(int id, CancellationToken ct) =>
        db.Projects.AsNoTracking().Include(p => p.Repositories)
            .FirstOrDefaultAsync(p => p.Id == id && p.Kind == ProjectKinds.Board, ct);

    private async Task<ProjectLadderDto> AnswerAsync(int id, CancellationToken ct)
    {
        var row = await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == id, ct);
        var ladder = LadderWrites.Read(row);
        return new ProjectLadderDto(
            row?.Version ?? 0, ladder.Stages, ladder.Levels, LadderFile.Write(ladder), row?.UpdatedAt, row?.UpdatedBy);
    }

    private static ObjectResult Forbidden(string why) => new(why) { StatusCode = StatusCodes.Status403Forbidden };
}
