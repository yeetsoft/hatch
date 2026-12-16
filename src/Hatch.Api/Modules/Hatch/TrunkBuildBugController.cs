using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files the bug the Human half's *File a bug* button asks for (HA-95) - HA-30's
/// shape, built from what the trunk build already carries rather than typed by
/// hand from the forge's page.
/// </summary>
/// <remarks>
/// The method below accepts a key, so a key may take it too -
/// gated at runtime per project, since the attribute itself cannot vary by
/// project: expediting at a project's own standing permission (turned on by
/// the project's owner, on that project alone) is not the same choice as a
/// stranger expediting one ticket, the choice <see cref="IssueExpediteController"/>
/// still keeps a person's alone. Filing itself goes through
/// <see cref="IssuesController.CreateIssueAsync"/>, so the bug's number, rank,
/// first column and <c>created</c> event are the ordinary ones - this route's
/// own work is choosing the project, writing the description, and attaching
/// the row to what it filed.
/// </remarks>
[ApiController]
public class TrunkBuildBugController(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Files the bug, or - if this row already has one - answers that bug
    /// again and files nothing: a second press, or a second call, never gets
    /// a second bug. <paramref name="request"/> is optional and, field by
    /// field, lets a person choose the pre-approval level, the priority, and
    /// the column the bug is born in - absent means file exactly as this route
    /// always has. <c>preapproved</c> asks what filing an issue at that level
    /// asks: an owner or approver of the bound project. A key chooses none of
    /// the fields: they come off the project's auto-heal settings instead, and
    /// only where that project has auto-filing on.
    /// </summary>
    [HttpPost("api/trunk-builds/{id:long}/bug")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IssueDto>> PostBug(long id, TrunkBuildBugRequest? request, CancellationToken ct)
    {
        var row = await db.TrunkBuilds.Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row is null) return NotFound();

        if (row.FixIssue is { } already)
            return await IssueProjection.ToDtoAsync(db, actors, already, claims, time.GetUtcNow(), ct);

        // The row that offered the button a moment ago is not this call's to
        // act on once a later build has passed - the same rule the attention
        // read lists it by.
        var failing = row.Verdict == BuildVerdicts.Failed
            || (row.Verdict == BuildVerdicts.Pending && row.Failing != null);
        if (!failing) return Conflict("this trunk is not failing any more");

        var winner = await ProjectRepositoryBinding.WinnerAsync(db, row.Canonical, ct);
        if (winner is not { Id: var projectId, Key: var projectKey })
            return BadRequest($"no project binds {row.Canonical} - bind it on the Projects page");

        var key = await caller.ApiKeyAsync(ct);
        var access = new ProjectAccess(db, actors);

        // Read once for both paths: a key takes its settings from it, a person
        // takes only the model and effort, and the pre-approval check below
        // asks it who may approve.
        var project = await db.Projects.AsNoTracking().FirstAsync(p => p.Id == projectId, ct);

        int priority;
        int? preApproval;
        int? statusId;
        if (key is not null)
        {
            if (!project.AutoHealBugEnabled)
                return BadRequest($"{projectKey} has auto-filing off - turn it on from the Projects page");

            // A pre-approved issue already in flight carries the fix, and no
            // bug is filed beside it. A project that lands on the trunk has no
            // pull request for it to ride, so it files the bug as ever.
            if (project.Landing != Landings.Trunk
                && await TrunkFixElection.ElectAsync(db, actors, projectId, time.GetUtcNow(), ct) is { } elected)
                return await CarryAsync(row, elected, projectKey, ct);

            priority = project.AutoHealBugPriority;
            // The project setting has no inherit of its own: None there is the old
            // "no level", which a bug born under an epic still inherits from.
            preApproval = project.AutoHealBugPreApproval == PreApprovalLevels.None ? null : project.AutoHealBugPreApproval;
            statusId = project.AutoHealBugStatusId;
        }
        else
        {
            priority = PriorityLevels.Expedited;
            if (request?.Priority is { } priorityName && !PriorityLevels.TryParse(priorityName, out priority))
                return BadRequest($"\"{priorityName}\" is not a priority - paused, economy, low, normal, expedited or emergency");

            // The level named wins over the older boolean, which still means
            // express or inherit where no level is named.
            preApproval = (request?.Express ?? false) ? PreApprovalLevels.Express : null;
            if (request?.PreApproval is { } levelName && !PreApprovalLevels.TryParseOwn(levelName, out preApproval))
                return BadRequest(IssuePreApprovalController.UnknownLevel(levelName));

            if (preApproval == PreApprovalLevels.PreApproved)
            {
                if (await IssuePreApprovalController.LevelRefusalAsync(db, access, project, null, preApproval, ct) is { } forbidden)
                    return forbidden;
            }

            statusId = request?.StatusId;
        }

        var failingChecks = EfHatchBuildCheck.ReadFailing(row.Failing);
        var description = string.Join("\n\n",
        [
            $"{row.Remote} ({row.Canonical})",
            $"Sha: {row.Sha}",
            .. failingChecks.Select(f => f.Url is { } url ? $"[{f.Name}]({url})" : f.Name),
            TrunkBugBrief.Ask,
        ]);

        var issues = new IssuesController(db, ranks, actors, claims, caller, time, access) { ControllerContext = ControllerContext };
        var created = await issues.CreateIssueAsync(
            new IssueCreateRequest(projectId, "bug", $"Build failing on {row.Trunk}", null, null, null, null, Specification: description),
            priority, ct,
            preApproval: preApproval,
            statusId: statusId, boardWrote: true, titleStandIn: true);

        if (created.Result is not CreatedAtActionResult { Value: IssueDto dto }) return created.Result!;

        IssueKey.TryParse(dto.Key, out var dtoProjectKey, out var number);
        var bug = await db.Issues.WithKey(dtoProjectKey, number).SingleAsync(ct);

        // The model and effort the project chose, on the ticket itself: a trunk
        // failure is the hardest bug to find a cause for, so it does not run on
        // whatever the playbook for its column happens to say. Written here
        // rather than through IssuePlaybookController, which refuses a key on
        // purpose - the project's owner already chose these.
        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        TrunkFixes.Name(db, row, bug, dtoProjectKey, TrunkFixReasons.Filed, actor, now);
        bug.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.ModelOverrideChanged,
            Payload = JsonSerializer.Serialize(new { from = (string?)null, to = project.AutoHealBugModel }),
            At = now,
        });
        bug.ModelOverride = project.AutoHealBugModel;
        bug.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.EffortOverrideChanged,
            Payload = JsonSerializer.Serialize(new { from = (string?)null, to = project.AutoHealBugEffort }),
            At = now,
        });
        bug.EffortOverride = project.AutoHealBugEffort;
        bug.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        return (await IssueProjection.ToDtoAsync(db, actors, bug, claims, now, ct)) with { TrunkFixWhy = TrunkFixReasons.Filed };
    }

    /// <summary>
    /// Names the elected issue as the fix for <paramref name="row"/>, with the
    /// comment that says why, and files nothing.
    /// </summary>
    private async Task<ActionResult<IssueDto>> CarryAsync(EfHatchTrunkBuild row, TrunkFixElected elected, string projectKey, CancellationToken ct)
    {
        var issue = await db.Issues.Include(i => i.Project).SingleAsync(i => i.Id == elected.Issue.Id, ct);
        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        TrunkFixes.Name(db, row, issue, projectKey, TrunkFixReasons.Elected, actor, now);

        var sha = row.Sha.Length > 7 ? row.Sha[..7] : row.Sha;
        var checks = EfHatchBuildCheck.ReadFailing(row.Failing).Select(f => f.Name).ToList();
        var failed = checks.Count == 0 ? "" : $" ({string.Join(", ", checks)})";
        var body =
            $"This issue carries the fix for the failing {row.Trunk} build, and no bug was filed. "
            + $"The build on {row.Trunk} failed at {sha}{failed} on {row.Canonical}. "
            + "That fix is wanted first.";
        if (!elected.InReview)
            body += " This issue is still being built, so it carries the fix only when its own pull request merges.";

        db.Comments.Add(new EfHatchComment { IssueId = issue.Id, Author = actor, Body = body, CreatedAt = now });
        issue.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        return (await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct)) with { TrunkFixWhy = TrunkFixReasons.Elected };
    }
}
