using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a split copies from the ticket it cuts: every setting of the original
/// that the tickets below inherit, or that limits it, with who set it, so the
/// new ticket behaves as the old one did until a person says otherwise.
/// </summary>
/// <remarks>
/// <para>It sets properties on an unsaved copy and adds child rows to the
/// context. It saves nothing: the caller saves the copy and its rows together
/// with the rest of the split. The caller has already given the copy what is
/// its own: project, number, title, rank, creator and the clock's readings.</para>
///
/// <para>It takes any type, so it serves the new epic and, for a story cut in
/// two, the second story.</para>
///
/// <para>Every property of <see cref="EfHatchIssue"/> is either copied here or
/// named as left out in <c>SplitCopiesTests</c>, and the test fails on a new
/// property that is neither: add it to one or the other when it does.</para>
/// </remarks>
internal static class SplitCopies
{
    public static async Task StageAsync(
        HatchContext db, EfHatchIssue original, EfHatchIssue copy, CancellationToken ct)
    {
        // Where it stands.
        copy.ProjectId = original.ProjectId;
        copy.ParentId = original.ParentId;
        copy.Type = original.Type;
        copy.StatusId = original.StatusId;
        copy.AssigneePersonId = original.AssigneePersonId;
        copy.AssigneeApiKeyId = original.AssigneeApiKeyId;
        copy.StartedBy = original.StartedBy;
        copy.StartedAt = original.StartedAt;

        // What the tickets below inherit.
        copy.PreApproval = original.PreApproval;
        copy.PreApprovalSetBy = original.PreApprovalSetBy;
        copy.Dangerous = original.Dangerous;
        copy.HumanWork = original.HumanWork;
        copy.HumanWorkLocal = original.HumanWorkLocal;
        copy.RunnerTags = original.RunnerTags;
        copy.LocalModel = original.LocalModel;

        // What limits it.
        copy.WipLimit = original.WipLimit;
        copy.BudgetUsd = original.BudgetUsd;
        copy.ModelOverride = original.ModelOverride;
        copy.EffortOverride = original.EffortOverride;
        copy.PlanningModel = original.PlanningModel;
        copy.PlanningEffort = original.PlanningEffort;
        copy.PlanningPickBy = original.PlanningPickBy;
        copy.CodingModel = original.CodingModel;
        copy.CodingEffort = original.CodingEffort;
        copy.CodingPickBy = original.CodingPickBy;
        copy.OnePullRequest = original.OnePullRequest;
        copy.TitleLevel = original.TitleLevel;
        copy.Category = original.Category;

        // Read by the issue's id, never through a navigation: the caller may
        // not have loaded them. The scope filter on issues reaches these rows
        // through their required issue; the caller has already read the
        // original, so what it may see is settled and the filter is let go.
        var omissions = await db.RunnerOmissions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => o.IssueId == original.Id)
            .ToListAsync(ct);

        foreach (var o in omissions)
        {
            db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission
            {
                IssueId = 0, // the copy's key is set when the caller saves
                Issue = copy,
                RunnerName = o.RunnerName,
                Reason = o.Reason,
                By = o.By,
                At = o.At,
            });
        }

        // What it serves.
        var links = await db.CapabilityLinks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => l.IssueId == original.Id)
            .ToListAsync(ct);

        foreach (var l in links)
        {
            db.CapabilityLinks.Add(new EfHatchCapabilityLink
            {
                CapabilityId = l.CapabilityId,
                IssueId = 0, // the copy's key is set when the caller saves
                Issue = copy,
                Actor = l.Actor,
                At = l.At,
            });
        }
    }
}
