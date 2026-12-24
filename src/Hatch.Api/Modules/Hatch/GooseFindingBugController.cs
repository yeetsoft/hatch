using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files the bug a person hands a goose finding to an agent with - HA-2516, in
/// <see cref="TrunkBuildBugController"/>'s shape, built from what the finding
/// already carries (<see cref="FindingBugs"/>).
/// </summary>
/// <remarks>
/// The method below takes no key. A key filing work for itself is the loop the
/// goose must never become: the sweep only ever says what it saw, and a person
/// decides what to do about it. Filing goes through
/// <see cref="IssuesController.CreateIssueAsync"/>, so the bug's number, rank,
/// first column and <c>created</c> event are the ordinary ones. A finding whose
/// query filter hides it from the caller reads as not found, so a caller whose
/// scope is narrowed never reaches a finding that names no project.
/// </remarks>
[ApiController]
public class GooseFindingBugController(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time, IOptions<HatchOptions> options) : ControllerBase
{
    /// <summary>The body a press in a chat run files by too, so the two cannot disagree.</summary>
    private readonly FindingBugFiler filer = new(db, ranks, actors, claims, time, options);

    /// <summary>
    /// Files the bug, or - if this finding already has one - answers that bug
    /// again and files nothing: a second press, or a second call at the same
    /// moment, never gets a second bug. A closed finding is filed like an open
    /// one. <paramref name="request"/> is optional and, field by field, lets a
    /// person choose the priority, the pre-approval level and the column the
    /// bug is born in - absent means expedited, none, the leftmost column.
    /// <c>preapproved</c> asks what filing an issue at that level asks: an owner
    /// or approver of the project. The bug goes to the finding's own project;
    /// a finding that names none needs <c>projectKey</c>.
    /// </summary>
    [HttpPost("api/goose/findings/{id:long}/bug")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PostBug(long id, GooseFindingBugRequest? request, CancellationToken ct)
    {
        var finding = await db.GooseFindings.Include(f => f.Project).Include(f => f.BugIssue).ThenInclude(i => i!.Project)
            .FirstOrDefaultAsync(f => f.Id == id, ct);
        if (finding is null) return NotFound();

        if (finding.BugIssue is { } already)
            return await IssueProjection.ToDtoAsync(db, actors, already, claims, time.GetUtcNow(), ct);

        EfHatchProject project;
        if (finding.Project is { } own)
        {
            project = own;
            if (request?.ProjectKey is { } named && !string.IsNullOrWhiteSpace(named)
                && !string.Equals(named.Trim(), own.Key, StringComparison.OrdinalIgnoreCase))
                return BadRequest($"this finding is about {own.Key}, so its bug goes there, not to {named.Trim()}");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(request?.ProjectKey))
                return BadRequest("this finding names no project - say which one with projectKey");

            var wanted = request.ProjectKey.Trim().ToUpperInvariant();
            var found = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Key == wanted, ct);
            if (found is null) return BadRequest($"{wanted} is not a project you can see");
            project = found;
        }

        var priority = PriorityLevels.Expedited;
        if (request?.Priority is { } priorityName && !PriorityLevels.TryParse(priorityName, out priority))
            return BadRequest($"\"{priorityName}\" is not a priority - paused, economy, low, normal, expedited or emergency");

        int? preApproval = null;
        if (request?.PreApproval is { } levelName && !PreApprovalLevels.TryParseOwn(levelName, out preApproval))
            return BadRequest(IssuePreApprovalController.UnknownLevel(levelName));

        var access = new ProjectAccess(db, actors);
        if (preApproval == PreApprovalLevels.PreApproved
            && await IssuePreApprovalController.LevelRefusalAsync(db, access, project, null, preApproval, ct) is { } forbidden)
            return forbidden;

        var outcome = await filer.FileAsync(id, caller, project, priority, preApproval, request?.StatusId, ControllerContext, ct);
        return outcome switch
        {
            FindingBug.Filed filed => filed.Bug,
            FindingBug.Existing existing => existing.Bug,
            FindingBug.Refused refused => refused.Result,
            _ => throw new InvalidOperationException("an outcome this route does not know"),
        };
    }
}
