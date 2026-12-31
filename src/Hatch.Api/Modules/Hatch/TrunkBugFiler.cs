using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files the bug for a failing trunk and names it as the trunk's fix: the body the bug route and the board's own
/// sweep both call, so a bug is filed the same way whoever asks.
/// </summary>
/// <remarks>
/// What belongs to a request alone - the project's choice, the role, what a person named - stays with the caller.
/// This takes the priority, the pre-approval and the column already chosen, and the caller's identity, which the
/// ordinary filing asks who is writing.
/// </remarks>
public sealed class TrunkBugFiler(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, TimeProvider time)
{
    /// <summary>
    /// The priority, pre-approval level and column a project's own settings give a bug it files for a failing trunk
    /// without a person at the wheel. The pre-approval setting has no inherit of its own: none there is the old "no
    /// level", which a bug born under an epic still inherits from.
    /// </summary>
    public static (int Priority, int? PreApproval, int? StatusId) SettingsOf(EfHatchProject project) => (
        project.AutoHealBugPriority,
        project.AutoHealBugPreApproval == PreApprovalLevels.None ? null : project.AutoHealBugPreApproval,
        project.AutoHealBugStatusId);

    /// <summary>
    /// Files the bug for <paramref name="row"/>, which must be tracked, and names it as the trunk's fix. Where filing is
    /// refused, answers the refusal and names nothing.
    /// </summary>
    internal async Task<ActionResult<IssueDto>> FileAsync(
        EfHatchTrunkBuild row, EfHatchProject project, string projectKey, int priority, int? preApproval, int? statusId,
        ICallerIdentity caller, ControllerContext? context, CancellationToken ct)
    {
        var failingChecks = EfHatchBuildCheck.ReadFailing(row.Failing);
        var description = string.Join("\n\n",
        [
            $"{row.Remote} ({row.Canonical})",
            $"Sha: {row.Sha}",
            .. failingChecks.Select(f => f.Url is { } url ? $"[{f.Name}]({url})" : f.Name),
            TrunkBugBrief.Ask,
        ]);

        var issues = new IssuesController(db, ranks, actors, claims, caller, time, new ProjectAccess(db, actors))
        {
            ControllerContext = context ?? new ControllerContext(),
        };
        var created = await issues.CreateIssueAsync(
            new IssueCreateRequest(project.Id, "bug", $"Build failing on {row.Trunk}", null, null, null, null, Specification: description),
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
}
