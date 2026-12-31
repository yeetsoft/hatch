using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Naming an issue as the fix for its project's failing trunks, and letting go
/// of it - see <see cref="EfHatchTrunkBuild.FixIssueId"/>.
/// </summary>
/// <remarks>
/// <para>Its own controller, cut the way <see cref="IssueDesignController"/>
/// is: no class-level attribute, so the write below inherits no key acceptance
/// from anything. Putting an issue ahead of its peers is a person's call, not
/// an agent's.</para>
///
/// <para>Reading is open: <see cref="IssueDto.TrunkFix"/> lists what the issue
/// fixes, and <see cref="IssueDto.FailingTrunks"/> every failing trunk of its
/// project.</para>
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueTrunkFixController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    private const string Epic = "epic";

    private const string Ambition = "ambition";

    /// <summary>
    /// Tick or clear the issue as the trunk's fix - see <see cref="TrunkFixRequest"/>.
    /// </summary>
    /// <remarks>
    /// <para><see cref="NotAPerson"/> first and unconditionally, so a key, or a
    /// keyless runner where the wall is off, is refused before the issue is
    /// looked up.</para>
    ///
    /// <para>On names the issue for every failing trunk of its project's
    /// repositories, taking the name from any other issue that held it. A trunk
    /// it already fixes is left alone, so ticking twice writes nothing. It is
    /// refused, writing nothing, for an epic or an ambition, for a work ticket that has a child, for an issue in a
    /// finished or deferred column, and where no trunk of the project is
    /// failing.</para>
    ///
    /// <para>Off lets go of every trunk the issue fixes, whatever the issue is
    /// and wherever it stands.</para>
    /// </remarks>
    [HttpPut("{key}/trunk-fix")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PutIssueTrunkFix(string key, TrunkFixRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues
            .Include(i => i.Project).Include(i => i.Status)
            .WithKey(projectKey, number)
            .FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var ticket = IssueKey.Format(projectKey, number);
        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        var changed = false;

        if (request.On)
        {
            if (issue.Type is Epic or Ambition)
                return Conflict($"{ticket} is an {issue.Type}, and no session writes code on one");

            // A work ticket takes the fix as a story does, only while it has no children.
            // The tree reads every project, so a child out of the caller's sight counts.
            if (issue.Type == "work"
                && (await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true)).HasChildren(issue.Id))
                return Conflict($"{ticket} has children, and no session writes code on it");

            if (issue.Status is { IsTerminal: true } or { IsDeferred: true })
                return Conflict($"{ticket} stands in a finished or deferred column, so it cannot fix the trunk");

            var failing = await TrunkOutages.FailingAsync(db, issue.ProjectId, tracked: true, ct);
            if (failing.Count == 0)
                return Conflict($"no trunk of {projectKey} is failing, so there is nothing for {ticket} to fix");

            foreach (var row in failing)
            {
                if (row.FixIssueId == issue.Id) continue;

                if (row.FixIssue is not null) TrunkFixes.LetGo(db, row, TrunkFixReasons.Replaced, actor, now);
                TrunkFixes.Name(db, row, issue, issue.Project!.Key, TrunkFixReasons.Ticked, actor, now);
                changed = true;
            }
        }
        else
        {
            changed = await TrunkFixes.LetGoAsync(db, [issue.Id], TrunkFixReasons.Unticked, actor, now, ct) > 0;
        }

        if (changed)
        {
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    /// <summary>
    /// A person, not a key - see <see cref="IssuePreApprovalController"/>.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("naming the issue that fixes the trunk is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
