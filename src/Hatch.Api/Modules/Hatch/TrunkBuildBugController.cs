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
                && await TrunkFixElection.ElectAsync(db, actors, projectId, row, time.GetUtcNow(), ct) is { } elected)
                return await CarryAsync(row, elected, projectKey, ct);

            (priority, preApproval, statusId) = TrunkBugFiler.SettingsOf(project);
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

        var filer = new TrunkBugFiler(db, ranks, actors, claims, time);
        return await filer.FileAsync(row, project, projectKey, priority, preApproval, statusId, caller, ControllerContext, ct);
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
            + "That fix is wanted first. Its own build fails the same "
            + (checks.Count == 1 ? "check" : "checks")
            + ", so the session that mends it mends the trunk. If no runner works it for "
            + $"{(int)TrunkFixQuiet.Window.TotalMinutes} minutes, the board lets it go and files a bug instead.";

        db.Comments.Add(new EfHatchComment { IssueId = issue.Id, Author = actor, Body = body, CreatedAt = now });
        issue.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        return (await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct)) with { TrunkFixWhy = TrunkFixReasons.Elected };
    }
}
