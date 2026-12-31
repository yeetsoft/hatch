using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The level above the board: what a subtree adds up to, and what each of its
/// direct children adds up to.
///
/// Its own route rather than a wider board payload, because the board refetches
/// after every drag and already carries every card in the house - and because
/// this is the one read that answers "which project is nearest the line", which
/// is a different question from "what is on the board".
///
/// All of the arithmetic lives in <see cref="Rollup"/>. This controller resolves
/// a key, asks the tree, and shapes the answer.
/// </summary>
[ApiController]
[Route("api/plan")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PlanController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// The types the Plan page is a list of: an epic, an ambition above its
    /// epics, and a <c>work</c> ticket that has children. Everything else is
    /// what they are a total over.
    /// </summary>
    private const string Epic = "epic";

    private const string Ambition = "ambition";

    private const string Work = "work";

    /// <summary>
    /// One issue's progress and its children's, in one request - what the issue
    /// page draws under an epic or a story.
    /// </summary>
    [HttpGet("{key}")]
    public async Task<ActionResult<IssueRollupDto>> GetIssuePlan(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.AsNoTracking()
            .WithKey(projectKey, number)
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, ProjectRunnerTags = i.Project!.RunnerTags })
            .FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        // One issue's own answer reads one issue's own part of the tracker:
        // the subtree for what it adds up to, and the issue, its ancestors and
        // its children for the levels each child's card shows. The whole fold
        // is what GetPlan reads, because it answers every epic.
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var tree = await Rollup.LoadSubtreeAsync(db, issue.Id, statuses, ct);
        var priorities = await PriorityTree.ForFamilyAsync(
            db, actors, statuses, issue.Id, issue.ProjectRunnerTags, ct, childrenInFull: true);

        return await ShapeAsync(issue.Id, IssueKey.Format(issue.ProjectKey, issue.Number), tree, priorities, ct);
    }

    /// <summary>
    /// One issue's answer, off whichever trees the caller loaded. The route
    /// loads only the issue's own part of the tracker; the whole trees give
    /// the same answer, which is what the tests hold it to.
    /// </summary>
    internal async Task<IssueRollupDto> ShapeAsync(
        long issueId, string parentKey, Rollup.Tree tree, PriorityTree priorities, CancellationToken ct)
    {
        var children = await db.Issues.AsNoTracking()
            .Where(i => i.ParentId == issueId)
            .OrderBy(i => i.Rank)
            .ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                i.ReadyAt,
                i.ReadyAtHasTime,
                i.DueAt,
                i.DueAtHasTime,
                i.AssigneePersonId,
                i.AssigneeApiKeyId,
                i.Priority,
                i.PreApproval,
                i.LocalModel,
                i.StalledAt,
                i.StalledWhy,
                i.Held,
                i.PullRequestUrl,
                i.PullRequestRecordedBy,
                i.PullRequestRecordedByKind,
                i.ClosedAt,
                i.NoCode,
                i.CreatedBy,
                i.Category,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
            })
            .ToListAsync(ct);

        var now = time.GetUtcNow();

        var rows = new List<ChildRollupDto>(children.Count);
        foreach (var c in children)
        {
            var (effective, effectiveFrom) = priorities.Effective(c.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(c.Id);
            var passedOver = priorities.PassedOver(c.Id);
            var disclosed = priorities.Disclose(c.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(c.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(c.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(c.Id);
            rows.Add(new ChildRollupDto(
                new IssueCardDto(
                    IssueKey.Format(c.ProjectKey, c.Number),
                    c.ProjectKey,
                    c.Type,
                    c.Title,
                    c.StatusId,
                    c.Rank,
                    parentKey,
                    IssueMoment.Format(c.ReadyAt, c.ReadyAtHasTime),
                    IssueMoment.Format(c.DueAt, c.DueAtHasTime),
                    Assignee: await IssueProjection.ToAssigneeAsync(actors, c.AssigneePersonId, c.AssigneeApiKeyId, ct),
                    Claim: claims.Project(c.Claim, now),
                    Expedited: effective >= PriorityLevels.Expedited,
                    Express: effectivePreApproval >= PreApprovalLevels.Express,
                    Priority: PriorityLevels.Name(effective),
                    PriorityOwn: PriorityLevels.OwnName(c.Priority),
                    PriorityFrom: disclosed.Key(DisclosedValues.Priority, effectiveFrom),
                    PreApproval: PreApprovalLevels.Name(effectivePreApproval),
                    PreApprovalOwn: PreApprovalLevels.OwnName(c.PreApproval),
                    PreApprovalFrom: disclosed.Key(DisclosedValues.PreApproval, effectivePreApprovalFrom),
                    PreApprovalPassedOver: disclosed.Key(DisclosedValues.PreApprovalPassedOver, passedOver.PreApproval?.Key),
                    PriorityPassedOver: disclosed.Key(DisclosedValues.PriorityPassedOver, passedOver.Priority?.Key),
                    PullPassedOver: disclosed.Key(DisclosedValues.PullPassedOver, priorities.PullPassedOver(c.Id)),
                    PreApprovalPassedOverLevel: passedOver.PreApproval is { } pa ? PreApprovalLevels.Name(pa.Level) : null,
                    PriorityPassedOverLevel: passedOver.Priority is { } pr ? PriorityLevels.Name(pr.Level) : null,
                    LocalModel: LocalModelLevels.Name(effectiveLocalModel),
                    LocalModelOwn: LocalModelLevels.Name(c.LocalModel),
                    LocalModelFrom: disclosed.Key(DisclosedValues.LocalModel, effectiveLocalModelFrom),
                    HumanWork: humanWork,
                    HumanWorkOwn: humanWorkOwn,
                    HumanWorkFrom: disclosed.Key(DisclosedValues.HumanWork, humanWorkFrom),
                    StalledAt: c.StalledAt,
                    StalledWhy: c.StalledWhy,
                    Held: c.Held,
                    PullRequestUrl: c.PullRequestUrl,
                    PullRequestRecordedBy: c.PullRequestRecordedBy,
                    PullRequestRecordedByKind: c.PullRequestRecordedByKind,
                    OnePr: onePr,
                    OnePrOwn: onePrOwn,
                    OnePrFrom: disclosed.Key(DisclosedValues.OnePr, onePrFrom),
                    ClosedAt: c.ClosedAt,
                    NoCode: NoCode.OnCard(c.NoCode, c.Id, priorities),
                    CreatedBy: c.CreatedBy,
                    Category: Categories.Name(c.Category),
                    ParentBeyondScope: disclosed.ParentBeyondScope,
                    ChildBeyondScope: disclosed.ChildBeyondScope,
                    HasChildren: priorities.HasChildren(c.Id),
                    FromBeyondScope: disclosed.FromBeyondScope),
                tree.IsLeaf(c.Id),
                tree.Of(c.Id)));
        }

        return new IssueRollupDto(parentKey, tree.Of(issueId), rows);
    }

    /// <summary>
    /// Every epic, ambition and work ticket with children in the tracker, with
    /// what it adds up to: the Plan page's one request, so a screen of
    /// twenty-eight meters is not twenty-eight questions.
    /// </summary>
    /// <param name="projectId">
    /// Whose epics to list, or every project's when absent or empty; repeatable
    /// to name several. Both halves of the answer are scoped by it. An id
    /// naming no project contributes nothing and is not a refusal - an empty
    /// project is a legal thing to look at, and so is one another tab has just
    /// deleted.
    /// </param>
    /// <remarks>
    /// One tree load answers the whole page. <see cref="Rollup.Tree"/> folds on
    /// demand and remembers, so asking it about every epic in the house costs
    /// one walk of the tracker rather than one per epic - which is the only
    /// reason this can be a single request at all.
    /// </remarks>
    [HttpGet]
    public async Task<ActionResult<PlanDto>> GetPlan([FromQuery] List<int>? projectId, CancellationToken ct)
    {
        var tree = await Rollup.LoadAsync(db, ct);
        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var projectIds = (projectId ?? []).Distinct().ToList();

        // A work ticket is a row only when it has children, which the tree
        // knows and a query cannot ask. A child the reader cannot see counts:
        // the ticket is still a row, and says its tree goes on.
        var workIds = await InProject(db.Issues.AsNoTracking().Where(i => i.Type == Work), projectIds)
            .Select(i => i.Id)
            .ToListAsync(ct);
        var workRows = workIds.Where(priorities.HasChildren).ToList();

        var epics = await InProject(
                db.Issues.AsNoTracking().Where(i => i.Type == Epic || i.Type == Ambition || workRows.Contains(i.Id)), projectIds)
            .Select(i => new
            {
                i.Id,
                i.ParentId,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                i.ReadyAt,
                i.ReadyAtHasTime,
                i.DueAt,
                i.DueAtHasTime,
                i.AssigneePersonId,
                i.AssigneeApiKeyId,
                i.Priority,
                i.PreApproval,
                i.LocalModel,
                i.StalledAt,
                i.StalledWhy,
                i.Held,
                i.PullRequestUrl,
                i.PullRequestRecordedBy,
                i.PullRequestRecordedByKind,
                i.ClosedAt,
                i.NoCode,
                i.CreatedBy,
                i.Category,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
            })
            .ToListAsync(ct);

        // The work hanging under no row at all, which is the parentless issues
        // that are not listed above - a bug filed on its own, a story somebody
        // forgot to parent, and everything beneath them.
        var looseRoots = await InProject(
                db.Issues.AsNoTracking().Where(i =>
                    i.ParentId == null && i.Type != Epic && i.Type != Ambition && !workRows.Contains(i.Id)),
                projectIds)
            .Select(i => i.Id)
            .ToListAsync(ct);

        var now = time.GetUtcNow();
        var byId = epics.ToDictionary(e => e.Id);
        var keys = epics.ToDictionary(e => e.Id, e => IssueKey.Format(e.ProjectKey, e.Number));

        // An epic or ambition whose parent is not among those listed: a parent in
        // another project when the page is narrowed, a story the type rules
        // would refuse (imported or hand-edited data), or one the reader's
        // scope hides. One query for all of them, and none at all in the
        // ordinary case - a card whose parentKey came back null for a parent
        // the reader may see would send the page to no issue rather than to
        // the wrong one, which is the worse of the two. A parent the scope
        // hides is not found here, and Disclose says so instead.
        var strangers = epics.Select(e => e.ParentId).OfType<long>().Where(id => !keys.ContainsKey(id)).Distinct().ToList();
        if (strangers.Count > 0)
        {
            var found = await db.Issues.AsNoTracking()
                .Where(i => strangers.Contains(i.Id))
                .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
                .ToListAsync(ct);

            foreach (var row in found) keys[row.Id] = IssueKey.Format(row.ProjectKey, row.Number);
        }

        // Drawn once, wherever it is first reached. A single parent column
        // cannot put an epic in two places, but a cycle written around
        // parenting - a restored backup, a hand-written UPDATE - could
        // otherwise recurse forever, and a wrong tree beats one that never
        // finishes.
        var drawn = new HashSet<long>();

        // Resolved up front rather than inside Entries, which is a synchronous
        // recursive walk and the wrong place to await anything. The directory is
        // memoized either way, so this is a dictionary build and not a second
        // read.
        var assignees = new Dictionary<long, AssigneeDto?>();
        foreach (var e in epics)
            assignees[e.Id] = await IssueProjection.ToAssigneeAsync(actors, e.AssigneePersonId, e.AssigneeApiKeyId, ct);

        // The roots are the epics that no other listed epic draws, and that
        // are not counted under a loose root. An epic with no parent is the
        // ordinary one; the rest are an epic whose parent lies outside the
        // answer - in another project, when the page is narrowed, or beyond
        // the reader's scope - which would otherwise be drawn nowhere. An epic
        // under a loose root is counted there already, and is not drawn on a
        // meter of its own as well.
        var nestedUnder = byId.Keys.SelectMany(Nested).ToHashSet();
        var underLoose = looseRoots.SelectMany(tree.DescendantIds).ToHashSet();

        return new PlanDto(
            Entries(epics.Where(e => !nestedUnder.Contains(e.Id) && !underLoose.Contains(e.Id)).Select(e => e.Id).ToList()),
            tree.Of(looseRoots));

        List<PlanEntryDto> Entries(List<long> ids)
        {
            var entries = new List<PlanEntryDto>();

            foreach (var id in ids
                         .OrderBy(id => byId[id].ProjectKey, StringComparer.Ordinal)
                         .ThenBy(id => byId[id].Number))
            {
                if (!drawn.Add(id)) continue;

                var row = byId[id];
                var (effective, effectiveFrom) = priorities.Effective(id);
                var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(id);
                var passedOver = priorities.PassedOver(id);
                var disclosed = priorities.Disclose(id);
                var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(id);
                var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(id);
                var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(id);

                entries.Add(new PlanEntryDto(
                    new IssueCardDto(
                        keys[id],
                        row.ProjectKey,
                        row.Type,
                        row.Title,
                        row.StatusId,
                        row.Rank,
                        row.ParentId is { } parent ? keys.GetValueOrDefault(parent) : null,
                        IssueMoment.Format(row.ReadyAt, row.ReadyAtHasTime),
                        IssueMoment.Format(row.DueAt, row.DueAtHasTime),
                        Assignee: assignees[id],
                        Claim: claims.Project(row.Claim, now),
                        Expedited: effective >= PriorityLevels.Expedited,
                        Express: effectivePreApproval >= PreApprovalLevels.Express,
                        Priority: PriorityLevels.Name(effective),
                        PriorityOwn: PriorityLevels.OwnName(row.Priority),
                        PriorityFrom: disclosed.Key(DisclosedValues.Priority, effectiveFrom),
                        PreApproval: PreApprovalLevels.Name(effectivePreApproval),
                        PreApprovalOwn: PreApprovalLevels.OwnName(row.PreApproval),
                        PreApprovalFrom: disclosed.Key(DisclosedValues.PreApproval, effectivePreApprovalFrom),
                        PreApprovalPassedOver: disclosed.Key(DisclosedValues.PreApprovalPassedOver, passedOver.PreApproval?.Key),
                        PriorityPassedOver: disclosed.Key(DisclosedValues.PriorityPassedOver, passedOver.Priority?.Key),
                        PullPassedOver: disclosed.Key(DisclosedValues.PullPassedOver, priorities.PullPassedOver(id)),
                        PreApprovalPassedOverLevel: passedOver.PreApproval is { } pa ? PreApprovalLevels.Name(pa.Level) : null,
                        PriorityPassedOverLevel: passedOver.Priority is { } pr ? PriorityLevels.Name(pr.Level) : null,
                        LocalModel: LocalModelLevels.Name(effectiveLocalModel),
                        LocalModelOwn: LocalModelLevels.Name(row.LocalModel),
                        LocalModelFrom: disclosed.Key(DisclosedValues.LocalModel, effectiveLocalModelFrom),
                        HumanWork: humanWork,
                        HumanWorkOwn: humanWorkOwn,
                        HumanWorkFrom: disclosed.Key(DisclosedValues.HumanWork, humanWorkFrom),
                        StalledAt: row.StalledAt,
                        StalledWhy: row.StalledWhy,
                        Held: row.Held,
                        PullRequestUrl: row.PullRequestUrl,
                        PullRequestRecordedBy: row.PullRequestRecordedBy,
                        PullRequestRecordedByKind: row.PullRequestRecordedByKind,
                        OnePr: onePr,
                        OnePrOwn: onePrOwn,
                        OnePrFrom: disclosed.Key(DisclosedValues.OnePr, onePrFrom),
                        ClosedAt: row.ClosedAt,
                        NoCode: NoCode.OnCard(row.NoCode, id, priorities),
                        CreatedBy: row.CreatedBy,
                        Category: Categories.Name(row.Category),
                        ParentBeyondScope: disclosed.ParentBeyondScope,
                        ChildBeyondScope: disclosed.ChildBeyondScope,
                        HasChildren: priorities.HasChildren(id),
                        FromBeyondScope: disclosed.FromBeyondScope),
                    tree.IsLeaf(id),
                    // The whole subtree, not the epics below it: an epic's
                    // meter is its stories and their tasks, and the nested
                    // epics are only the part of it that is drawn again.
                    tree.Of(id),
                    Entries(Nested(id))));
            }

            return entries;
        }

        // The epics below this one whose nearest epic ancestor it is. A
        // generation at a time, stopping at each epic rather than descending
        // through it, because that epic draws its own subtree - so every epic
        // lands in exactly one list and the page draws the tree once.
        List<long> Nested(long id)
        {
            var seen = new HashSet<long> { id };
            var found = new List<long>();
            var generation = new List<long> { id };

            while (generation.Count > 0)
            {
                var next = new List<long>();

                foreach (var parent in generation)
                foreach (var child in tree.ChildrenOf(parent))
                {
                    if (!seen.Add(child)) continue;

                    if (byId.ContainsKey(child)) found.Add(child);
                    else next.Add(child);
                }

                generation = next;
            }

            return found;
        }
    }

    /// <summary>The optional project filter, applied the once for both halves of the plan.</summary>
    private static IQueryable<EfHatchIssue> InProject(IQueryable<EfHatchIssue> issues, List<int> projectIds) =>
        projectIds.Count > 0 ? issues.Where(i => projectIds.Contains(i.ProjectId)) : issues;
}
