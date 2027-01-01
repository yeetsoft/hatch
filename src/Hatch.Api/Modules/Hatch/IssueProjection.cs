using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One issue, rendered whole for the wire.
///
/// A static rather than a method on <see cref="IssuesController"/> because two
/// controllers now hand out an <see cref="IssueDto"/> - the issue endpoints and
/// the work endpoints - and an issue that reads one way through one route and
/// another way through the other is the kind of divergence nobody notices until
/// a client trusts the wrong one.
/// </summary>
public static class IssueProjection
{
    /// <summary>The branch the issue's pull request is on - its contribution's while that is the pull request recorded, else the one a runner read off the forge. See <see cref="EfHatchIssue.RecordedBranch"/>.</summary>
    private static string? RecordedBranchOf(ContributionDto? contribution, EfHatchIssue issue) =>
        RecordedBranches.Of(issue.PullRequestUrl, contribution?.PullRequestUrl, contribution?.HeadBranch, issue.PullRequestHeadBranch);

    /// <summary>
    /// One issue. The single-issue case of <see cref="ToDtosAsync"/> rather
    /// than a second projection beside it: the endpoint that hands out one
    /// issue and the scan that hands out a hundred should not be able to
    /// disagree about what an issue looks like.
    /// </summary>
    /// <remarks>
    /// The one read that carries <see cref="IssueDto.Todos"/>: a card, the work scan and the dispatch prompt go through
    /// <see cref="ToDtosAsync"/> and never name a todo. Nor do they carry <see cref="IssueDto.PitchId"/> or
    /// <see cref="IssueDto.ClimbLevel"/>, which no scan should pay a query for.
    /// </remarks>
    public static async Task<IssueDto> ToDtoAsync(
        HatchContext db, IActorDirectory actors, EfHatchIssue issue, IssueClaims claims, DateTimeOffset now,
        CancellationToken ct, int offsetMinutes = 0, bool splitLineage = true) =>
        (await ToDtosAsync(db, actors, [issue], claims, now, ct, family: true, parked: true, splitLineage: splitLineage, offsetMinutes: offsetMinutes))[issue.Id]
        with
        {
            Todos = await LinkedTodos.ForAsync(db, issue, ct),
            FailingTrunks = await FailingTrunksAsync(db, issue.ProjectId, ct),
            // The pitch a yes filed this issue from, or the one whose area a climb filed it for. One statement.
            PitchId = await db.Pitches.AsNoTracking()
                .Where(p => p.IssueId == issue.Id)
                .Select(p => (long?)p.Id)
                .Concat(db.AreaClimbIssues
                    .Where(f => f.IssueId == issue.Id)
                    .Join(db.Areas.Where(a => a.PitchId != null), f => f.AreaId, a => a.Id, (_, a) => a.PitchId))
                .FirstOrDefaultAsync(ct),
            ClimbLevel = await IssueClimbLevels.ReadAsync(db, issue.Id, issue.ProjectId, ct),
        };

    /// <summary>
    /// Every failing trunk of the issue's project, whoever fixes it - null where
    /// none fails, not an empty list. The single read only: a batch carries none.
    /// </summary>
    private static async Task<IReadOnlyList<TrunkFixDto>?> FailingTrunksAsync(HatchContext db, int projectId, CancellationToken ct)
    {
        var rows = await TrunkOutages.FailingAsync(db, projectId, tracked: false, ct);
        return rows.Count == 0 ? null : rows.Select(TrunkOutages.FixDto).ToList();
    }

    /// <summary>
    /// A batch of issues, in a fixed number of queries rather than a fixed
    /// number *per issue*.
    /// </summary>
    /// <remarks>
    /// The six things an <see cref="IssueDto"/> needs beyond its own row -
    /// its project's key, its parent's key, its children's keys, what it waits
    /// on, what waits on it and its merge verdicts - are each one query for the whole batch. That is
    /// what makes a whole-board read affordable: <see cref="WorkController"/>'s scan projects every issue the
    /// dispatcher would consider, and a per-row parent lookup would turn one
    /// answer into a few hundred round trips.
    /// </remarks>
    /// <param name="claims">
    /// The rule a claim is judged by. Passed in rather than held, because this
    /// is a static and the alternative is every caller re-deriving whether a
    /// lease is still alive.
    /// </param>
    /// <param name="now">
    /// The instant the whole batch is judged against, so a scan cannot fold one
    /// card and not its neighbour because the clock moved between them.
    /// </param>
    public static async Task<Dictionary<long, IssueDto>> ToDtosAsync(
        HatchContext db, IActorDirectory actors, IReadOnlyList<EfHatchIssue> issues, IssueClaims claims,
        DateTimeOffset now, CancellationToken ct, bool family = false, PriorityTree? tree = null, bool parked = false,
        int offsetMinutes = 0, bool splitLineage = false)
    {
        if (issues.Count == 0) return [];

        var ids = issues.Select(i => i.Id).Distinct().ToList();

        var projectIds = issues.Select(i => i.ProjectId).Distinct().ToList();
        var projects = await db.Projects.AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => (p.Key, p.ChecksRequired, p.OnePullRequestPolicy, p.UpdateBeforeMerge, p.RunnerTags, p.Priority, p.PriorityBy, p.PriorityAt), ct);

        // What the merges column is, so the judgement below is only asked of a
        // row actually sitting there - the same column AttentionRead
        // measures off the board's shape.
        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);
        var mergesId = Columns.Merges(statuses)?.Id;
        var reviewName = Columns.AwaitingReview(statuses)?.Name;

        // The repositories each issue's project binds, for MergeWork.Judge's
        // own "counted" rule - grouped rather than ordered, since the only
        // place Judge reads list order off this is the Pending branch neither
        // surface this field feeds ever draws.
        var bound = (await db.ProjectRepositories.AsNoTracking()
                .Where(r => projectIds.Contains(r.ProjectId))
                .ToListAsync(ct))
            .GroupBy(r => r.ProjectId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchProjectRepository>)g.ToList());

        // The parents of the batch, which are not necessarily in the batch -
        // a story scanned in one column hangs under an epic sitting in another.
        // The issues they were filed from are read in the same query, for the
        // same reason.
        var parentIds = issues.Select(i => i.ParentId).Concat(issues.Select(i => i.FiledFromId))
            .Concat(issues.Select(i => i.StopgapCauseId))
            .OfType<long>().Distinct().ToList();
        // Board rows only, as filedRows below: a ticket filed from a todo has a filed-from, and it never names the todo.
        var parentRows = await db.Issues.AsNoTracking().BoardsOnly()
            .Where(i => parentIds.Contains(i.Id))
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
            .ToListAsync(ct);
        var parentKeys = parentRows.ToDictionary(r => r.Id, r => IssueKey.Format(r.ProjectKey, r.Number));

        // Filled only where the family holds human work: what the single read judges its waits by.
        var unmetRows = family ? new List<UnmetRow>() : null;
        var priorities = family
            ? await PriorityTree.ForFamilyAsync(db, actors, statuses, issues[0].Id, projects[issues[0].ProjectId].RunnerTags, ct, unmet: unmetRows)
            : tree ?? await PriorityTree.ForReaderAsync(db, actors, ct);

        var childRows = await db.Issues.AsNoTracking()
            .Where(i => i.ParentId != null && ids.Contains(i.ParentId!.Value))
            .OrderBy(i => i.Number)
            .Select(i => new { ParentId = i.ParentId!.Value, ProjectKey = i.Project!.Key, i.Number })
            .ToListAsync(ct);

        var childKeys = childRows
            .GroupBy(r => r.ParentId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g
                .Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToList());

        // Board rows only: a todo pulled in from a ticket is filed from it, and a ticket never names one.
        var filedRows = await db.Issues.AsNoTracking().BoardsOnly()
            .Where(i => i.FiledFromId != null && ids.Contains(i.FiledFromId!.Value))
            .OrderBy(i => i.Project!.Key).ThenBy(i => i.Number)
            .Select(i => new { FiledFromId = i.FiledFromId!.Value, ProjectKey = i.Project!.Key, i.Number })
            .ToListAsync(ct);

        var filedKeys = filedRows
            .GroupBy(r => r.FiledFromId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g
                .Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToList());

        // The two directions of the dependency edge, each one query for the
        // batch and each ordered by the *other* end's key, so the two lists a
        // page draws are stable between reads and a scan of the board does not
        // become two queries a row.
        // The far end must be a board's, never a list's: a todo reads what it waits on here, and what waits on a
        // todo is its own to say. The near end is left alone, since it is a todo's own read that carries the wait.
        var dependsOnRows = await db.Dependencies.AsNoTracking()
            .Where(d => ids.Contains(d.IssueId) && d.DependsOn!.Project!.Kind == global::Hatch.Contracts.ProjectKinds.Board)
            .OrderBy(d => d.DependsOn!.Project!.Key).ThenBy(d => d.DependsOn!.Number)
            .Select(d => new { d.IssueId, ProjectKey = d.DependsOn!.Project!.Key, d.DependsOn!.Number })
            .ToListAsync(ct);

        var dependsOnKeys = dependsOnRows
            .GroupBy(r => r.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g
                .Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToList());

        // An edge whose far end the reader's scope does not return is never drawn as a key: the page is told only that
        // one exists. Dependencies has no filter of its own, so the far end is tested against the filtered Issues.
        var dependsOnBeyond = (await db.Dependencies.AsNoTracking()
            .Where(d => ids.Contains(d.IssueId) && !db.Issues.Any(i => i.Id == d.DependsOnId))
            .Select(d => d.IssueId)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();

        // A todo never blocks on a board page: what a list's todo waits on a ticket for is the list's, and is read as its own field.
        var dependentRows = await db.Dependencies.AsNoTracking()
            .Where(d => ids.Contains(d.DependsOnId) && d.Issue!.Type != EfHatchIssue.Todo)
            .OrderBy(d => d.Issue!.Project!.Key).ThenBy(d => d.Issue!.Number)
            .Select(d => new { d.DependsOnId, ProjectKey = d.Issue!.Project!.Key, d.Issue!.Number })
            .ToListAsync(ct);

        var dependentKeys = dependentRows
            .GroupBy(r => r.DependsOnId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g
                .Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToList());

        // The verdicts of the batch, one query for all of it: a fixed number
        // of reads however many issues are scanned, like the edges above. Ordered
        // by canonical remote so the list a page draws is stable between reads.
        var mergeCheckRows = await db.MergeChecks.AsNoTracking()
            .Where(m => ids.Contains(m.IssueId))
            .OrderBy(m => m.Canonical)
            .ToListAsync(ct);
        var mergeChecks = mergeCheckRows
            .GroupBy(m => m.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<MergeCheckDto>)g.Select(IssueMergeChecks.Project).ToList());
        var mergeChecksByIssue = mergeCheckRows
            .GroupBy(m => m.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchMergeCheck>)g.ToList());

        var contributions = await IssueContributions.ForIssuesAsync(db, actors, ids, ct);
        var trunkFixes = await TrunkOutages.FixesAsync(db, ids, ct);
        var trunkOutages = mergeChecksByIssue.Count > 0 ? await TrunkOutages.OpenFixesAsync(db, actors, ct) : TrunkOutageMap.Empty;

        // What each repository holds for the batch, one query for all of it -
        // the same reasoning the verdicts above get. Ordered by canonical
        // remote so the list a page draws is stable between reads. No
        // raw-entity-keyed dictionary alongside it: nothing here feeds a
        // judge the way mergeChecksByIssue feeds MergeWork.Judge.
        var landingRows = await db.Landings.AsNoTracking()
            .Where(l => ids.Contains(l.IssueId))
            .OrderBy(l => l.Canonical)
            .ToListAsync(ct);
        var landings = landingRows
            .GroupBy(l => l.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<LandingDto>)g.Select(IssueLandings.Project).ToList());

        var buildCheckRows = await db.BuildChecks.AsNoTracking()
            .Where(b => ids.Contains(b.IssueId))
            .OrderBy(b => b.Canonical)
            .ToListAsync(ct);
        var buildChecks = buildCheckRows
            .GroupBy(b => b.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<BuildCheckDto>)g.Select(IssueBuildChecks.Project).ToList());
        var buildChecksByIssue = buildCheckRows
            .GroupBy(b => b.IssueId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EfHatchBuildCheck>)g.ToList());

        // The directory rather than a join, because the identity is not in this
        // schema and could not be joined to (Modules/README.md). Memoized for
        // the life of the request, so a hundred issues cost the same two queries
        // as one - and an id naming somebody deleted or a key since revoked
        // resolves to null here, which is how "unassigned" arrives without a
        // sweeper ever having run.
        var assignees = await AssigneesOfAsync(db, actors, issues.Select(AssigneeRow.Of), ct);

        // Who started each issue, by name - resolved here for the same reason
        // the assignee is: the ToDictionary lambda below cannot await. Cached
        // by person id rather than by issue, since the same person starts
        // many issues in one batch and a deleted person resolves to null.
        var startedByNames = new Dictionary<long, string?>();
        var startedByCache = new Dictionary<Guid, string?>();
        foreach (var issue in issues)
        {
            if (issue.StartedBy is not { } startedBy) { startedByNames[issue.Id] = null; continue; }
            if (!startedByCache.TryGetValue(startedBy, out var name))
            {
                name = (await actors.ResolveAsync(ActorKind.Person, startedBy, ct))?.Name;
                startedByCache[startedBy] = name;
            }

            startedByNames[issue.Id] = name;
        }

        // Who asked, for the todos that name a person: one who has since been
        // deleted resolves to nobody, and the read keeps the name alone. Only a
        // todo ever holds an id here, so a board scan asks nothing.
        var askedBy = new Dictionary<long, AskedByDto>();
        foreach (var issue in issues)
        {
            if (issue.AskedByName is not { } askedByName) continue;
            var person = await actors.ResolveAsync(ActorKind.Person, issue.AskedByPersonId, ct);
            askedBy[issue.Id] = new AskedByDto(askedByName, person?.Id);
        }

        // Who gave each issue to whoever has it now: null where there is nobody to
        // have been given it to, or the giver no longer resolves. Resolved from the
        // assignees already read above, for the same reason the assignee itself is
        // cached rather than joined.
        var given = new Dictionary<long, GivenDto?>();
        foreach (var issue in issues)
            given[issue.Id] = await ToGivenAsync(
                actors, assignees[issue.Id] is not null, issue.GivenByPersonId, issue.GivenByApiKeyId, issue.GivenAt, issue.GivenCommentId, ct);

        // Only the single issue read says why a ticket is parked: a scan folds the same rows and asks no such thing.
        // The projects were read above, so a paused project costs no statement of its own here.
        var parkedOf = parked
            ? await ParkedRead.ForAsync(
                db, actors, priorities, statuses,
                issues.Select(i => new ParkedRead.Subject(i.Id, i.StatusId, i.CreatedAt)), ct,
                projects.ToDictionary(p => p.Key, p => (p.Value.Priority, p.Value.PriorityBy, p.Value.PriorityAt)))
            : [];

        // Only the single issue read says where the rest of a split is: a list, a search or a dispatch asks no such thing.
        var splitsOf = splitLineage ? await SplitLineageRead.ForAsync(db, ids, ct) : [];

        // The words of the question a mark to split names: read only where some row here is marked.
        var splitAskedTexts = await SplitRequests.TextsAsync(
            db, issues.Where(i => i.SplitAskedQuestionId is not null).Select(i => i.SplitAskedQuestionId!.Value).Distinct().ToList(), ct);

        // Only the single read says whether human work is ready, off the family tree and its own edges.
        var gate = unmetRows is null ? null : DependencyGate.From(unmetRows, statuses, priorities);
        var today = Dispatch.DayNumber(now, offsetMinutes);

        return issues.ToDictionary(issue => issue.Id, issue =>
        {
            var projectKey = issue.Project?.Key ?? projects[issue.ProjectId].Key;
            var (effective, effectiveFrom) = priorities.Effective(issue.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(issue.Id);
            var passedOver = priorities.PassedOver(issue.Id);
            var pullPassedOver = priorities.PullPassedOver(issue.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(issue.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(issue.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(issue.Id);
            var (effectiveRunnerTags, effectiveRunnerTagsFrom) = priorities.EffectiveRunnerTags(issue.Id);
            var (dangerous, dangerousFrom) = priorities.EffectiveDangerous(issue.Id);
            var omittedRunnersOwn = priorities.OwnOmittedRunners(issue.Id);
            var omittedRunners = priorities.EffectiveOmittedRunners(issue.Id);
            var disclosed = priorities.Disclose(issue.Id);
            var parkedShown = ParkedRead.Shown(parkedOf.GetValueOrDefault(issue.Id), disclosed);
            var humanWorkState = gate is not null
                && statuses.FirstOrDefault(s => s.Id == issue.StatusId) is { } standsIn
                && HumanWorkStates.IsOpen(priorities, issue.Id, standsIn)
                    ? HumanWorkStates.Shown(HumanWorkStates.Read(
                        gate, issue.Id, issue.ReadyAt, issue.ReadyAtHasTime, parkedOf.ContainsKey(issue.Id), today, offsetMinutes), disclosed)
                    : null;

            MergeWorkDto? mergeWork = null;
            if (issue.StatusId == mergesId)
            {
                var j = MergeWork.Judge(
                    bound.TryGetValue(issue.ProjectId, out var repos) ? repos : [],
                    mergeChecksByIssue.TryGetValue(issue.Id, out var mv) ? mv : [],
                    buildChecksByIssue.TryGetValue(issue.Id, out var bv) ? bv : [],
                    issue.PullRequestClosedAt, issue.Project?.ChecksRequired ?? projects[issue.ProjectId].ChecksRequired,
                    issue.PullRequestMergeState, issue.PullRequestHeadSha, now, reviewName,
                    pullRequestHeadSince: issue.PullRequestHeadSince,
                    recordedBranch: RecordedBranchOf(contributions.GetValueOrDefault(issue.Id), issue), updateBeforeMerge: issue.Project?.UpdateBeforeMerge ?? projects[issue.ProjectId].UpdateBeforeMerge,
                    outages: trunkOutages, issueKey: IssueKey.Format(projectKey, issue.Number));
                mergeWork = new MergeWorkDto(j.Kind, j.Sentence);
            }

            return new IssueDto(
                IssueKey.Format(projectKey, issue.Number),
                issue.ProjectId,
                projectKey,
                issue.Type,
                issue.Title,
                issue.Description,
                issue.StatusId,
                issue.Rank,
                issue.ParentId is { } parentId && parentKeys.TryGetValue(parentId, out var found) ? found : null,
                childKeys.TryGetValue(issue.Id, out var children) ? children : [],
                dependsOnKeys.TryGetValue(issue.Id, out var dependsOn) ? dependsOn : [],
                dependentKeys.TryGetValue(issue.Id, out var dependents) ? dependents : [],
                IssueMoment.Format(issue.ReadyAt, issue.ReadyAtHasTime),
                IssueMoment.Format(issue.DueAt, issue.DueAtHasTime),
                issue.PullRequestUrl,
                issue.ModelOverride,
                issue.EffortOverride,
                assignees[issue.Id],
                issue.CreatedBy,
                issue.CreatedAt,
                issue.UpdatedAt,
                claims.Project(ClaimSnapshot.Of(issue), now),
                effective >= PriorityLevels.Expedited,
                mergeChecks.TryGetValue(issue.Id, out var checks) ? checks : [],
                buildChecks.TryGetValue(issue.Id, out var builds) ? builds : [],
                effectivePreApproval >= PreApprovalLevels.Express,
                PriorityLevels.Name(effective),
                PriorityLevels.OwnName(issue.Priority),
                disclosed.Key(DisclosedValues.Priority, effectiveFrom),
                PreApprovalLevels.Name(effectivePreApproval),
                PreApprovalLevels.OwnName(issue.PreApproval),
                disclosed.Key(DisclosedValues.PreApproval, effectivePreApprovalFrom),
                issue.WipLimit,
                issue.StalledAt,
                issue.StalledWhy,
                issue.Held,
                claims.StallResumeSeconds,
                mergeWork,
                landings.TryGetValue(issue.Id, out var landed) ? landed : [],
                onePr,
                onePrOwn,
                disclosed.Key(DisclosedValues.OnePr, onePrFrom),
                issue.PullRequestMergeState,
                issue.PullRequestReviewDecision,
                issue.PullRequestHeadSha,
                issue.PullRequestReadAt,
                issue.ClosedAt,
                issue.ReleaseNote,
                RunnerTagColumn.Read(issue.RunnerTags),
                effectiveRunnerTags,
                disclosed.Tags(effectiveRunnerTagsFrom),
                issue.Dangerous,
                dangerous,
                disclosed.Key(DisclosedValues.Dangerous, dangerousFrom),
                issue.NoCode,
                issue.NoCodeAt,
                omittedRunnersOwn,
                disclosed.Omissions(omittedRunners),
                (issue.Project?.OnePullRequestPolicy ?? projects[issue.ProjectId].OnePullRequestPolicy) == global::Hatch.Contracts.OnePullRequestPolicies.Enforced,
                FiledFromKey: issue.FiledFromId is { } filedFromId && parentKeys.TryGetValue(filedFromId, out var filedFromKey) ? filedFromKey : null,
                FiledKeys: filedKeys.TryGetValue(issue.Id, out var filed) ? filed : [],
                Contribution: contributions.GetValueOrDefault(issue.Id),
                TrunkFix: trunkFixes.GetValueOrDefault(issue.Id),
                LocalModel: LocalModelLevels.Name(effectiveLocalModel),
                LocalModelOwn: LocalModelLevels.Name(issue.LocalModel),
                LocalModelFrom: disclosed.Key(DisclosedValues.LocalModel, effectiveLocalModelFrom),
                HumanWork: humanWork,
                HumanWorkOwn: humanWorkOwn,
                HumanWorkFrom: disclosed.Key(DisclosedValues.HumanWork, humanWorkFrom),
                PullRequestHeadBranch: issue.PullRequestHeadBranch,
                PreApprovalPassedOver: disclosed.Key(DisclosedValues.PreApprovalPassedOver, passedOver.PreApproval?.Key),
                PriorityPassedOver: disclosed.Key(DisclosedValues.PriorityPassedOver, passedOver.Priority?.Key),
                StartedBy: startedByNames[issue.Id],
                StartedAt: issue.StartedAt,
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                DependsOnBeyondScope: dependsOnBeyond.Contains(issue.Id),
                FromBeyondScope: disclosed.FromBeyondScope,
                PullPassedOver: disclosed.Key(DisclosedValues.PullPassedOver, pullPassedOver),
                PreApprovalPassedOverLevel: passedOver.PreApproval is { } pa ? PreApprovalLevels.Name(pa.Level) : null,
                PriorityPassedOverLevel: passedOver.Priority is { } pr ? PriorityLevels.Name(pr.Level) : null,
                PullRequestRecordedBy: issue.PullRequestRecordedBy,
                PullRequestRecordedByKind: issue.PullRequestRecordedByKind,
                WaitingPullRequest: WaitingPullRequest.ToDto(issue),
                Specification: issue.Specification,
                DescriptionWrittenBy: issue.DescriptionWrittenBy,
                DescriptionWrittenByKind: issue.DescriptionWrittenByKind,
                SpecificationWrittenBy: issue.SpecificationWrittenBy,
                SpecificationWrittenByKind: issue.SpecificationWrittenByKind,
                TitleLevel: TitleLevels.Name(issue.TitleLevel),
                TitleStandIn: issue.TitleStandIn,
                Category: Categories.Name(issue.Category),
                LeftWholeReason: issue.LeftWholeReason,
                LeftWholeName: issue.LeftWholeName,
                Stopgap: issue.Stopgap,
                StopgapCauseKey: issue.StopgapCauseId is { } causeId && parentKeys.TryGetValue(causeId, out var causeKey) ? causeKey : null,
                // A todo's state is its column's, read off the same two flags a write picks by; a board issue has none.
                State: issue.Type == EfHatchIssue.Todo && statuses.FirstOrDefault(s => s.Id == issue.StatusId) is { } column
                    ? TodoStates.Of(column) : null,
                AskedBy: askedBy.GetValueOrDefault(issue.Id),
                Source: issue.SourceKind is { } sourceKind ? new SourceDto(sourceKind, issue.SourceQuote, issue.SourceLink, issue.SourceName) : null,
                InboxAt: issue.InboxAt,
                Given: given[issue.Id],
                NeedsTicket: issue.Type == EfHatchIssue.Todo ? issue.NeedsTicket : null,
                LeftOutOfReport: issue.Type == EfHatchIssue.Todo ? issue.LeftOutOfReport : null,
                Design: issue.Design,
                DesignedAt: issue.DesignedAt,
                DesignDoneAt: issue.DesignDoneAt,
                PlanningModel: issue.PlanningModel,
                PlanningEffort: issue.PlanningEffort,
                PlanningPickBy: issue.PlanningPickBy,
                CodingModel: issue.CodingModel,
                CodingEffort: issue.CodingEffort,
                CodingPickBy: issue.CodingPickBy,
                HumanNote: HumanNoteWrites.Of(issue),
                Parked: parkedShown,
                HumanWorkState: humanWorkState,
                SplitLineage: SplitLineageRead.Shown(splitsOf.GetValueOrDefault(issue.Id), disclosed),
                SplitAskedAt: issue.SplitAskedAt,
                SplitAskedQuestionId: issue.SplitAskedQuestionId,
                SplitAskedQuestion: issue.SplitAskedQuestionId is { } asked ? splitAskedTexts.GetValueOrDefault(asked) : null,
                SplitWaiting: issue.SplitAskedAt is null ? null
                    : SplitRequests.Waiting(issue.SplitAskedQuestionId is { } waitingOn ? splitAskedTexts.GetValueOrDefault(waitingOn) : null));
        });
    }

    /// <summary>
    /// The pair of columns an issue carries, rendered as the one thing a client
    /// sees - or null, for nobody and for an identity that is no longer live.
    /// </summary>
    /// <remarks>
    /// Here rather than at each of the six sites that draws a card or an issue,
    /// because the whole point of the liveness rule is that every reader applies
    /// it the same way at the same instant. The person is asked first, arbitrarily
    /// but consistently: the columns are mutually exclusive by a check
    /// constraint and by the only route that writes them, so the order can only
    /// matter for a row somebody wrote by hand.
    /// </remarks>
    public static async Task<AssigneeDto?> ToAssigneeAsync(
        IActorDirectory actors, Guid? personId, Guid? apiKeyId, CancellationToken ct)
    {
        var actor = personId is not null
            ? await actors.ResolveAsync(ActorKind.Person, personId, ct)
            : apiKeyId is not null
                ? await actors.ResolveAsync(ActorKind.Key, apiKeyId, ct)
                : null;

        return actor is null ? null : new AssigneeDto(actor.Kind, actor.Id, actor.Name);
    }

    /// <summary>The columns that say who holds an issue, with what is needed to judge a todo's key: its list and whether it is one.</summary>
    public readonly record struct AssigneeRow(long Id, int ProjectId, bool IsTodo, Guid? PersonId, Guid? KeyId)
    {
        public static AssigneeRow Of(EfHatchIssue issue) =>
            new(issue.Id, issue.ProjectId, issue.Type == EfHatchIssue.Todo, issue.AssigneePersonId, issue.AssigneeApiKeyId);
    }

    /// <summary>
    /// The assignee of each row, as <see cref="ToAssigneeAsync"/> reads it - except that a todo held by a key
    /// reads as nobody's unless that key still reaches the todo's list (<see cref="ListAgents.ReachingAsync"/>).
    /// A board issue holding a key is read as before, and so is a todo held by a person.
    /// </summary>
    /// <remarks>
    /// The reach is asked once for every list in the batch, and not at all when no todo in it holds a key. It
    /// applies to a done todo the same as an open one: the rule is about the key and the list, not the state.
    /// </remarks>
    public static async Task<Dictionary<long, AssigneeDto?>> AssigneesOfAsync(
        HatchContext db, IActorDirectory actors, IEnumerable<AssigneeRow> rows, CancellationToken ct)
    {
        var all = rows.ToList();
        var heldByKey = all.Where(NeedsReach).ToList();

        var reaching = new HashSet<(int ListId, Guid KeyId)>();
        if (heldByKey.Count > 0)
        {
            var lists = heldByKey.Select(r => r.ProjectId).Distinct().ToList();
            foreach (var reach in await ListAgents.ReachingAsync(db, actors, lists, ct))
                reaching.Add((reach.ListId, reach.KeyId));
        }

        var assignees = new Dictionary<long, AssigneeDto?>(all.Count);
        foreach (var row in all)
        {
            var reached = !NeedsReach(row) || reaching.Contains((row.ProjectId, row.KeyId!.Value));
            assignees[row.Id] = reached ? await ToAssigneeAsync(actors, row.PersonId, row.KeyId, ct) : null;
        }

        return assignees;
    }

    /// <summary>A todo held by a key: the one row whose assignee depends on whether the key still reaches the list.</summary>
    private static bool NeedsReach(AssigneeRow row) => row.IsTodo && row.PersonId is null && row.KeyId is not null;

    /// <summary>One issue's assignee, the single-row form of <see cref="AssigneesOfAsync"/>.</summary>
    public static async Task<AssigneeDto?> AssigneeOfAsync(
        HatchContext db, IActorDirectory actors, EfHatchIssue issue, CancellationToken ct) =>
        (await AssigneesOfAsync(db, actors, [AssigneeRow.Of(issue)], ct))[issue.Id];

    /// <summary>
    /// A todo's assignee where the keys that reach its list are already known: null for a key not among
    /// <paramref name="reachingKeys"/>. For the reader that has read the list's agents for another reason.
    /// </summary>
    internal static async Task<AssigneeDto?> ToTodoAssigneeAsync(
        IActorDirectory actors, Guid? personId, Guid? apiKeyId, IReadOnlySet<Guid> reachingKeys, CancellationToken ct)
    {
        if (personId is null && apiKeyId is { } keyId && !reachingKeys.Contains(keyId)) return null;
        return await ToAssigneeAsync(actors, personId, apiKeyId, ct);
    }

    /// <summary>
    /// How a todo reached whoever has it, or null - see <see cref="GivenDto"/>. Null where
    /// <paramref name="hasAssignee"/> is false (there is nobody to have been given the todo to) or the
    /// giver named by <paramref name="byPersonId"/>/<paramref name="byApiKeyId"/> no longer resolves.
    /// </summary>
    public static async Task<GivenDto?> ToGivenAsync(
        IActorDirectory actors, bool hasAssignee, Guid? byPersonId, Guid? byApiKeyId, DateTimeOffset? at, long? commentId,
        CancellationToken ct)
    {
        if (!hasAssignee || (byPersonId is null && byApiKeyId is null)) return null;

        var by = await ToAssigneeAsync(actors, byPersonId, byApiKeyId, ct);
        return by is null || at is null ? null : new GivenDto(by, at.Value, commentId);
    }

    /// <summary>The display key of an issue named by id, or null if it has gone.</summary>
    public static async Task<string?> KeyOfAsync(HatchContext db, long issueId, CancellationToken ct)
    {
        var found = await db.Issues.Where(i => i.Id == issueId)
            .Select(i => new { i.Project!.Key, i.Number })
            .FirstOrDefaultAsync(ct);

        return found is null ? null : IssueKey.Format(found.Key, found.Number);
    }
}
