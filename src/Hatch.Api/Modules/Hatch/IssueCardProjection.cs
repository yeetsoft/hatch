using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The cards for a query, in the order the query gives them. What a search answers,
/// what a list answers for its todos, and what a read by key answers for a named
/// handful, so a card reads the same wherever it is drawn.
/// </summary>
internal static class IssueCardProjection
{
    public static async Task<List<IssueCardDto>> ForAsync(
        HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time,
        IQueryable<EfHatchIssue> query, CancellationToken ct, int offsetMinutes = 0)
    {
        var rows = await query
            .Select(i => new
            {
                i.Id,
                i.ProjectId,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                ParentProjectKey = i.Parent == null ? null : i.Parent.Project!.Key,
                ParentNumber = i.Parent == null ? (int?)null : i.Parent.Number,
                i.ReadyAt,
                i.ReadyAtHasTime,
                i.DueAt,
                i.DueAtHasTime,
                i.AssigneePersonId,
                i.AssigneeApiKeyId,
                i.GivenByPersonId,
                i.GivenByApiKeyId,
                i.GivenAt,
                i.GivenCommentId,
                i.Priority,
                i.PreApproval,
                i.LocalModel,
                i.Design,
                i.DesignedAt,
                i.DesignDoneAt,
                i.SplitAskedAt,
                i.SplitAskedQuestionId,
                i.RunnerTags,
                i.Dangerous,
                i.StalledAt,
                i.StalledWhy,
                i.Held,
                i.PullRequestUrl,
                i.PullRequestRecordedBy,
                i.PullRequestRecordedByKind,
                i.ClosedAt,
                i.InboxAt,
                i.NoCode,
                i.CreatedBy,
                i.Category,
                i.CreatedAt,
                i.ActivityAt,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
            })
            .ToListAsync(ct);

        var now = time.GetUtcNow();
        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);

        var contributions = await IssueContributions.ForIssuesAsync(db, actors, rows.Select(r => r.Id).ToList(), ct);
        var trunkFixes = await TrunkOutages.FixesAsync(db, rows.Select(r => r.Id).ToList(), ct);
        // Why a ticket is parked, for the cards that are: nothing is read for a page with none.
        var parked = await ParkedRead.ForAsync(
            db, actors, priorities, priorities.Statuses,
            rows.Select(r => new ParkedRead.Subject(r.Id, r.StatusId, r.CreatedAt)), ct);
        // The waits of the open human work, read once and only for a page that holds some.
        var openHuman = rows
            .Where(r => priorities.Statuses.FirstOrDefault(s => s.Id == r.StatusId) is { } column
                && HumanWorkStates.IsOpen(priorities, r.Id, column))
            .Select(r => r.Id)
            .ToHashSet();
        var gate = openHuman.Count == 0
            ? null
            : await DependencyGate.ForAsync(db, actors, priorities.Statuses, ct, priorities);
        var today = Dispatch.DayNumber(now, offsetMinutes);
        var columns = rows.Any(r => r.Type == EfHatchIssue.Todo)
            ? await db.Statuses.AsNoTracking().ToDictionaryAsync(s => s.Id, ct)
            : new Dictionary<int, EfHatchStatus>();

        // A todo held by a key reads as nobody's once the key no longer reaches its list; asked once for the whole page.
        var assignees = await IssueProjection.AssigneesOfAsync(db, actors,
            rows.Select(r => new IssueProjection.AssigneeRow(r.Id, r.ProjectId, r.Type == EfHatchIssue.Todo, r.AssigneePersonId, r.AssigneeApiKeyId)), ct);

        // The words of the question a mark to split names: read only where some card here is marked.
        var splitAskedTexts = await SplitRequests.TextsAsync(
            db, rows.Where(r => r.SplitAskedQuestionId is not null).Select(r => r.SplitAskedQuestionId!.Value).Distinct().ToList(), ct);

        var cards = new List<IssueCardDto>(rows.Count);
        foreach (var i in rows)
        {
            var (effective, effectiveFrom) = priorities.Effective(i.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
            var passedOver = priorities.PassedOver(i.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(i.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(i.Id);
            var (effectiveRunnerTags, effectiveRunnerTagsFrom) = priorities.EffectiveRunnerTags(i.Id);
            var (dangerous, dangerousFrom) = priorities.EffectiveDangerous(i.Id);
            var omittedRunnersOwn = priorities.OwnOmittedRunners(i.Id);
            var omittedRunners = priorities.EffectiveOmittedRunners(i.Id);
            var disclosed = priorities.Disclose(i.Id);
            var parkedShown = ParkedRead.Shown(parked.GetValueOrDefault(i.Id), disclosed);
            var humanWorkState = openHuman.Contains(i.Id)
                ? HumanWorkStates.Shown(HumanWorkStates.Read(
                    gate!, i.Id, i.ReadyAt, i.ReadyAtHasTime, parked.ContainsKey(i.Id), today, offsetMinutes), disclosed)
                : null;

            cards.Add(new IssueCardDto(
                IssueKey.Format(i.ProjectKey, i.Number),
                i.ProjectKey,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                i.ParentNumber is { } n ? IssueKey.Format(i.ParentProjectKey!, n) : null,
                IssueMoment.Format(i.ReadyAt, i.ReadyAtHasTime),
                IssueMoment.Format(i.DueAt, i.DueAtHasTime),
                // A search result is a card, and a card that read one way here
                // and another on the board is the divergence IssueCardDto's own
                // docstring exists to prevent.
                Assignee: assignees[i.Id],
                Given: await IssueProjection.ToGivenAsync(
                    actors, assignees[i.Id] is not null,
                    i.GivenByPersonId, i.GivenByApiKeyId, i.GivenAt, i.GivenCommentId, ct),
                Claim: claims.Project(i.Claim, now),
                Expedited: effective >= PriorityLevels.Expedited,
                Express: effectivePreApproval >= PreApprovalLevels.Express,
                Priority: PriorityLevels.Name(effective),
                PriorityOwn: PriorityLevels.OwnName(i.Priority),
                RunnerTagsOwn: RunnerTagColumn.Read(i.RunnerTags),
                RunnerTags: effectiveRunnerTags,
                RunnerTagsFrom: disclosed.Tags(effectiveRunnerTagsFrom),
                DangerousOwn: i.Dangerous,
                Dangerous: dangerous,
                DangerousFrom: disclosed.Key(DisclosedValues.Dangerous, dangerousFrom),
                OmittedRunnersOwn: omittedRunnersOwn,
                OmittedRunners: disclosed.Omissions(omittedRunners),
                PriorityFrom: disclosed.Key(DisclosedValues.Priority, effectiveFrom),
                PreApproval: PreApprovalLevels.Name(effectivePreApproval),
                PreApprovalOwn: PreApprovalLevels.OwnName(i.PreApproval),
                PreApprovalFrom: disclosed.Key(DisclosedValues.PreApproval, effectivePreApprovalFrom),
                PreApprovalPassedOver: disclosed.Key(DisclosedValues.PreApprovalPassedOver, passedOver.PreApproval?.Key),
                PriorityPassedOver: disclosed.Key(DisclosedValues.PriorityPassedOver, passedOver.Priority?.Key),
                PullPassedOver: disclosed.Key(DisclosedValues.PullPassedOver, priorities.PullPassedOver(i.Id)),
                PreApprovalPassedOverLevel: passedOver.PreApproval is { } pa ? PreApprovalLevels.Name(pa.Level) : null,
                PriorityPassedOverLevel: passedOver.Priority is { } pr ? PriorityLevels.Name(pr.Level) : null,
                LocalModel: LocalModelLevels.Name(effectiveLocalModel),
                LocalModelOwn: LocalModelLevels.Name(i.LocalModel),
                LocalModelFrom: disclosed.Key(DisclosedValues.LocalModel, effectiveLocalModelFrom),
                HumanWork: humanWork,
                HumanWorkOwn: humanWorkOwn,
                HumanWorkFrom: disclosed.Key(DisclosedValues.HumanWork, humanWorkFrom),
                StalledAt: i.StalledAt,
                StalledWhy: i.StalledWhy,
                Held: i.Held,
                PullRequestUrl: i.PullRequestUrl,
                PullRequestRecordedBy: i.PullRequestRecordedBy,
                PullRequestRecordedByKind: i.PullRequestRecordedByKind,
                OnePr: onePr,
                OnePrOwn: onePrOwn,
                OnePrFrom: disclosed.Key(DisclosedValues.OnePr, onePrFrom),
                ClosedAt: i.ClosedAt,
                NoCode: NoCode.OnCard(i.NoCode, i.Id, priorities),
                Contribution: contributions.GetValueOrDefault(i.Id),
                TrunkFix: trunkFixes.GetValueOrDefault(i.Id),
                CreatedBy: i.CreatedBy,
                Category: Categories.Name(i.Category),
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                HasChildren: priorities.HasChildren(i.Id),
                FromBeyondScope: disclosed.FromBeyondScope,
                State: i.Type == EfHatchIssue.Todo && columns.TryGetValue(i.StatusId, out var column) ? TodoStates.Of(column) : null,
                InboxAt: i.InboxAt,
                Design: i.Design,
                DesignedAt: i.DesignedAt,
                DesignDoneAt: i.DesignDoneAt,
                ActivityAt: i.ActivityAt,
                Parked: parkedShown,
                HumanWorkState: humanWorkState,
                SplitAskedAt: i.SplitAskedAt,
                SplitAskedQuestionId: i.SplitAskedQuestionId,
                SplitAskedQuestion: i.SplitAskedQuestionId is { } asked ? splitAskedTexts.GetValueOrDefault(asked) : null));
        }

        return cards;
    }
}
