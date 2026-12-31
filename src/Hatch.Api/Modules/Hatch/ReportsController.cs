using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads of the trail the board leaves behind, rather than of the board as it
/// stands: when the work happened, not what is where.
///
/// All of the arithmetic lives in <see cref="TimelineReport"/>. This controller
/// loads the rows, asks the fold, and decorates what it answers with cards.
/// </summary>
[ApiController]
[Route("api/reports")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class ReportsController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time,
    IAuthService? keys = null) : ControllerBase
{
    /// <summary>The range when a caller names neither bound: the ninety days ending now.</summary>
    private static readonly TimeSpan DefaultRange = TimeSpan.FromDays(90);

    /// <summary>The range when a caller names neither bound, on this report alone: the changelog feed's own fourteen days.</summary>
    private static readonly TimeSpan DefaultChangelogRange = TimeSpan.FromDays(14);

    /// <summary>The length of one period on the velocity read when a caller names none: four hours.</summary>
    private const int DefaultVelocityBucketMinutes = 240;

    /// <summary>The longest period the velocity read takes: one week.</summary>
    private const int MaxVelocityBucketMinutes = 7 * 24 * 60;

    /// <summary>The range when a caller names neither bound, on the rework report alone: one week, against the week before.</summary>
    private static readonly TimeSpan DefaultReworkRange = TimeSpan.FromDays(7);

    /// <summary>The range when a caller names neither bound, on the decisions report alone: one week.</summary>
    private static readonly TimeSpan DefaultDecisionsRange = TimeSpan.FromDays(7);

    /// <summary>The most rows a consumption read will list, past which the request is an export rather than a table.</summary>
    public const int MaxConsumptionRows = 500;

    /// <summary>What a caller who named no limit gets on the consumption read: more than a page draws, far less than the cap.</summary>
    private const int DefaultConsumptionRows = 100;

    /// <summary>
    /// When the work happened: the top-level epics active in a range, and the
    /// work beneath each, as stretches in the board's active columns.
    /// </summary>
    /// <param name="from">The start of the range; ninety days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="projectId">
    /// Narrows the top-level rows to these projects', repeatable; every project
    /// when absent or empty. An id naming no project contributes nothing and is
    /// not a refusal. What rides beneath the top-level rows is not cut.
    /// </param>
    /// <param name="createdBy">Narrows the top-level rows to one creator's.</param>
    /// <remarks>
    /// The issues are read whole, and by no project: children ride with their
    /// root whatever project they were filed in. The status changes are read for
    /// the range alone (<see cref="LoadTrailAsync"/>): each issue's moves inside
    /// it, the newest before it, and, for an issue that has not moved by the
    /// range's end, its first move after - that move's <c>from</c> is the column
    /// the issue was in during it.
    /// </remarks>
    [HttpGet("timeline")]
    public async Task<ActionResult<TimelineDto>> GetTimeline(
        [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] List<int>? projectId, [FromQuery] string? createdBy, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        var projectIds = (projectId ?? []).Distinct().ToList();

        var (statuses, rows) = await LoadBoardAsync(ct);

        DateTimeOffset? first = rows.Count > 0 ? rows.Min(r => r.CreatedAt) : null;
        start = RangeBounds.ClampStart(start, end, first);

        var changes = await LoadTrailAsync(start, end, null, ct);

        // Read before the fold: it says which work tickets have children, counting the
        // ones the reader cannot see, and the cards below read the same tree.
        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);

        var result = TimelineReport.Fold(rows, changes, statuses, start, end, projectIds, createdBy, priorities.HasChildren);

        // Cards for exactly the issues in the answer, and none of the rest of
        // the tracker.
        var ids = new HashSet<long>();
        foreach (var epic in result.Epics) CollectIds(epic, ids);
        if (result.Other is { } loose) CollectIds(loose, ids);

        var cards = new Dictionary<long, IssueCardDto>();

        if (ids.Count > 0)
        {
            var issues = await db.Issues.AsNoTracking()
                .Where(i => ids.Contains(i.Id))
                .Select(i => new
                {
                    i.Id,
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

            // Resolved up front rather than inside the walk below, which is
            // synchronous. The directory is memoized either way.
            var assignees = new Dictionary<long, AssigneeDto?>();
            foreach (var i in issues)
                assignees[i.Id] = await IssueProjection.ToAssigneeAsync(actors, i.AssigneePersonId, i.AssigneeApiKeyId, ct);

            foreach (var i in issues)
            {
                var (effective, effectiveFrom) = priorities.Effective(i.Id);
                var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
                var passedOver = priorities.PassedOver(i.Id);
                var disclosed = priorities.Disclose(i.Id);
                var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
                var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(i.Id);
                var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(i.Id);

                cards[i.Id] = new IssueCardDto(
                    IssueKey.Format(i.ProjectKey, i.Number),
                    i.ProjectKey,
                    i.Type,
                    i.Title,
                    i.StatusId,
                    i.Rank,
                    i.ParentNumber is { } n ? IssueKey.Format(i.ParentProjectKey!, n) : null,
                    IssueMoment.Format(i.ReadyAt, i.ReadyAtHasTime),
                    IssueMoment.Format(i.DueAt, i.DueAtHasTime),
                    Assignee: assignees[i.Id],
                    Claim: claims.Project(i.Claim, now),
                    Expedited: effective >= PriorityLevels.Expedited,
                    Express: effectivePreApproval >= PreApprovalLevels.Express,
                    Priority: PriorityLevels.Name(effective),
                    PriorityOwn: PriorityLevels.OwnName(i.Priority),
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
                    CreatedBy: i.CreatedBy,
                    Category: Categories.Name(i.Category),
                    ParentBeyondScope: disclosed.ParentBeyondScope,
                    ChildBeyondScope: disclosed.ChildBeyondScope,
                    HasChildren: priorities.HasChildren(i.Id),
                    FromBeyondScope: disclosed.FromBeyondScope);
            }
        }

        return new TimelineDto(
            start,
            end,
            result.Epics.Select(Entry).ToList(),
            result.Other is { } other ? Entry(other) : null,
            result.Creators,
            result.Unresolved);

        TimelineEntryDto Entry(TimelineReport.Node node) => new(
            node.IssueId is { } id ? cards[id] : OtherCard,
            node.CreatedBy,
            node.IsLeaf,
            node.Segments.Select(s => new TimelineSegmentDto(s.StatusId, s.From, s.To)).ToList(),
            node.Children.Select(Entry).ToList());
    }

    /// <summary>
    /// How many issues sat in each board column over time, read off the same
    /// status history as <see cref="GetTimeline"/> and swept once by
    /// <see cref="CumulativeFlowReport.Fold"/> rather than per issue.
    /// </summary>
    /// <param name="from">The start of the range; ninety days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="project">Narrows every count to these projects' issues, repeatable; every project when absent or empty.</param>
    /// <param name="category"><c>feature</c>, <c>bug</c> or <c>none</c>: narrows every count to the tickets that count as it (<see cref="ReportCategory"/>); every ticket when absent.</param>
    [HttpGet("cumulative-flow")]
    public async Task<ActionResult<CumulativeFlowDto>> GetCumulativeFlow(
        [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] List<string>? project, CancellationToken ct, [FromQuery] string? category = null)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        var (asked, categoryRefusal) = ReportCategory.Parse(category);
        if (categoryRefusal is not null) return BadRequest(categoryRefusal);

        var keys = WorkController.ProjectKeys(project);
        if (keys.Count > 0)
        {
            var known = await db.Projects.Select(p => p.Key).ToListAsync(ct);
            var unknown = keys.Where(k => !known.Contains(k)).ToList();
            if (unknown.Count > 0) return BadRequest($"there is no project {string.Join(", ", unknown)}");
        }

        var (_, charts) = await CumulativeFlowRead.ReadAsync(
            db, [(start, end)], now, keys.ToHashSet(), ct, asked);

        return charts[0];
    }

    /// <summary>
    /// How many increments and epics shipped in each period of a range, with the totals and
    /// the mean per period. Shipped is an issue's <c>ClosedAt</c> falling in the period; an
    /// increment has no children of its own; an epic is of type epic, whatever its children.
    /// Counts only; nothing in the answer names an issue.
    /// </summary>
    /// <param name="from">The start of the range; ninety days before <paramref name="to"/> when absent. Clamped forward to the first issue's creation.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="project">Narrows every count to these projects' issues, repeatable; every project the caller may see when absent or empty.</param>
    /// <param name="bucketMinutes">The length of one period, 1 to 10080; 240 when absent.</param>
    /// <remarks>
    /// The closed issues, then which of them have a child (<see cref="VelocityRead"/>).
    /// A range needing more than <see cref="WorkLogController.MaxBuckets"/> periods is refused.
    /// </remarks>
    [HttpGet("velocity")]
    public async Task<ActionResult<VelocityDto>> GetVelocity(
        [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] List<string>? project, [FromQuery] int? bucketMinutes, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        var minutes = bucketMinutes ?? DefaultVelocityBucketMinutes;
        if (minutes is < 1 or > MaxVelocityBucketMinutes)
            return BadRequest($"bucketMinutes is 1 to {MaxVelocityBucketMinutes} - not {minutes}");

        var keys = WorkController.ProjectKeys(project);
        if (keys.Count > 0)
        {
            var known = await db.Projects.BoardsOnly().Select(p => p.Key).ToListAsync(ct);
            var unknown = keys.Where(k => !known.Contains(k)).ToList();
            if (unknown.Count > 0) return BadRequest($"there is no project {string.Join(", ", unknown)}");
        }

        // The scoped board issues' first creation, as the cumulative flow clamps by.
        var scoped = db.Issues.AsNoTracking().BoardsOnly();
        if (keys.Count > 0) scoped = scoped.Where(i => keys.Contains(i.Project!.Key));
        var first = await scoped.MinAsync(i => (DateTimeOffset?)i.CreatedAt, ct);
        start = RangeBounds.ClampStart(start, end, first);

        var periods = VelocityRead.PeriodCount(start, end, TimeSpan.FromMinutes(minutes));
        if (periods > WorkLogController.MaxBuckets)
            return BadRequest(
                $"{periods} buckets is more than the {WorkLogController.MaxBuckets} this answers in " +
                "- ask for a shorter range or a longer bucketMinutes");

        var shipped = await VelocityRead.ReadAsync(db, start, end, keys, ct);

        return VelocityRead.Fold(shipped, start, end, minutes);
    }

    /// <summary>
    /// How work moved through the board over a range: per column, how many
    /// issues entered and left it, how long the ones that left stayed, and how
    /// many stand there at the end - plus the tallies that belong to no one
    /// column, folded by <see cref="FlowReport.Fold"/>. Counts and durations
    /// only; nothing in the answer names an issue.
    /// </summary>
    /// <param name="from">The start of the range; ninety days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="projectId">
    /// Narrows every count to these projects' issues, repeatable; every
    /// project when absent or empty. An id naming no project contributes
    /// nothing and is not a refusal.
    /// </param>
    /// <param name="type">Narrows every count to one issue type.</param>
    /// <param name="category"><c>feature</c>, <c>bug</c> or <c>none</c>: narrows every count to the tickets that count as it (<see cref="ReportCategory"/>); every ticket when absent.</param>
    /// <remarks>
    /// Read for the range alone (<see cref="FlowRead"/>), and answers what a read
    /// of every move and question on the board would. Each issue's moves are the
    /// ones inside the range, the newest before it, and the first after it when
    /// it has none by the end; an issue whose stay that leaves inside the range
    /// may have begun earlier than that cut shows is read back to where it began.
    /// Questions come from the bounded form of <see cref="QuestionTrail.ReadAsync"/>.
    /// Dropped claims, sessions and session errors are counted by the database
    /// and no row comes back for one. A stay's dwell leaves out the time it was
    /// paused.
    /// </remarks>
    [HttpGet("flow")]
    public async Task<ActionResult<FlowDto>> GetFlow(
        [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] List<int>? projectId, [FromQuery] string? type, CancellationToken ct, [FromQuery] string? category = null)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        if (type is not null && !EfHatchIssue.IsBoardType(type))
            return BadRequest($"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{type}\"");

        var (asked, categoryRefusal) = ReportCategory.Parse(category);
        if (categoryRefusal is not null) return BadRequest(categoryRefusal);

        var ids = (projectId ?? []).Distinct().ToList();

        var (statuses, rows) = await LoadBoardAsync(ct);

        DateTimeOffset? first = rows.Count > 0 ? rows.Min(r => r.CreatedAt) : null;
        start = RangeBounds.ClampStart(start, end, first);

        var result = await FlowRead.ReadAsync(db, rows, statuses, start, end, ids, type, actors, ct, asked);

        // Decoration only: the fold answers non-deferred board columns, every
        // one of which is in the board just loaded.
        var names = statuses.ToDictionary(s => s.Id, s => s.Name);

        return new FlowDto(
            start,
            end,
            result.Columns
                .Select(c => new FlowColumnDto(
                    c.StatusId, names[c.StatusId], c.Entered, c.Left, c.Dwelled,
                    c.MedianDwellSeconds, c.P90DwellSeconds, c.Standing))
                .ToList(),
            new FlowWindowDto(
                result.Window.Dropped,
                result.Window.Hops.Select(h => new FlowHopDto(h.Kind, h.Count)).ToList(),
                result.Window.SendBacks,
                result.Window.QuestionsAsked,
                result.Window.QuestionsAnswered,
                result.Window.QuestionsLapsed,
                result.Window.MedianAnswerWaitSeconds,
                result.Window.LongestAnswerWaitSeconds,
                result.Window.Sessions,
                result.Window.SessionErrors),
            result.Unresolved);
    }

    /// <summary>
    /// How much work came back: per project and for the board, tickets done and
    /// the sessions they took, sessions that errored having spent nothing, and
    /// - for a project that lands by pull request - merged pull requests with
    /// their fix-up sessions, builds and conflicts, for a window and the window
    /// before it of the same length. Counts, dollars and issue keys only.
    /// </summary>
    /// <param name="from">The start of the window; seven days before <paramref name="to"/> when absent. Not clamped: the window before is as long.</param>
    /// <param name="to">The end of the window; now when absent.</param>
    /// <param name="projectId">
    /// Narrows the answer to these projects, repeatable; every project the caller
    /// sees when absent or empty. An id naming no project contributes nothing and
    /// is not a refusal.
    /// </param>
    /// <remarks>Read for the two windows alone (<see cref="ReworkRead"/>) and folded by <see cref="ReworkReport"/>.</remarks>
    [HttpGet("rework")]
    public async Task<ActionResult<ReworkDto>> GetRework(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] List<int>? projectId, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultReworkRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        var ids = (projectId ?? []).Distinct().ToList();

        var (statuses, rows) = await LoadBoardAsync(ct);

        var projects = (await db.Projects.AsNoTracking()
                .Where(p => p.Kind == ProjectKinds.Board && (ids.Count == 0 || ids.Contains(p.Id)))
                .Select(p => new { p.Id, p.Key, p.Landing })
                .ToListAsync(ct))
            .Select(p => new ReworkReport.Project(p.Id, p.Key, p.Landing == Landings.Trunk))
            .ToList();

        var result = await ReworkRead.ReadAsync(db, rows, projects, statuses, start, end, ct);

        return new ReworkDto(
            result.From, result.To, result.PreviousFrom, result.PreviousTo,
            result.Projects.Select(ReworkRowOf).ToList(), ReworkRowOf(result.Board));
    }

    /// <summary>
    /// How many decisions a person owed across a window, how long the oldest
    /// waited, and who answered them: per board project and for the board, a step
    /// at a time (hourly up to forty-eight hours, daily past it), then the window's
    /// questions asked, answered and lapsed, wait times, pull requests approved,
    /// and who answered and approved. Counts, seconds and names only.
    /// </summary>
    /// <param name="from">The start of the window; seven days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the window; now when absent.</param>
    /// <param name="projectId">
    /// Narrows the answer to these projects, repeatable; every board project the
    /// caller sees when absent or empty. An id naming no project contributes
    /// nothing and is not a refusal.
    /// </param>
    /// <remarks>
    /// Refused with a 400 for a bound that will not parse, an inverted range, or a
    /// range of more than <see cref="WorkLogController.MaxBuckets"/> steps. Read for
    /// the window alone (<see cref="DecisionsReportRead"/>) and folded by
    /// <see cref="DecisionsReport"/>. A project's limit is today's: no history is kept.
    /// </remarks>
    [HttpGet("decisions")]
    public async Task<ActionResult<DecisionsOwedDto>> GetDecisions(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] List<int>? projectId, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultDecisionsRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        var steps = DecisionsReport.StepCount(start, end);
        if (steps > WorkLogController.MaxBuckets)
            return BadRequest(
                $"{steps} steps is more than the {WorkLogController.MaxBuckets} this answers in " +
                "- ask for a shorter range");

        var ids = (projectId ?? []).Distinct().ToList();

        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var projects = (await db.Projects.AsNoTracking()
                .Where(p => p.Kind == ProjectKinds.Board && (ids.Count == 0 || ids.Contains(p.Id)))
                .OrderBy(p => p.Key)
                .Select(p => new { p.Id, p.Key, p.DecisionsLimit })
                .ToListAsync(ct))
            .Select(p => new DecisionsReport.Project(p.Id, p.Key, p.DecisionsLimit))
            .ToList();

        var scope = ids.Count == 0 ? null : projects.Select(p => p.Key).ToHashSet();

        var result = await DecisionsReportRead.ReadAsync(db, actors, statuses, projects, scope, start, end, ct);

        return new DecisionsOwedDto(
            result.From, result.To, result.StepMinutes,
            result.Projects.Select(DecisionsRowOf).ToList(), DecisionsRowOf(result.Board));
    }

    private static DecisionsOwedRowDto DecisionsRowOf(DecisionsReport.Row row) =>
        new(row.ProjectId, row.Key, row.Limit,
            row.Steps.Select(s => new DecisionsOwedStepDto(s.Start, s.End, s.Questions, s.PullRequests, s.OldestWaitSeconds)).ToList(),
            new DecisionsOwedWindowDto(
                row.Window.Asked, row.Window.Answered, row.Window.Lapsed,
                row.Window.Settled, row.Window.Overturned,
                row.Window.MedianWaitSeconds, row.Window.P90WaitSeconds,
                row.Window.AnsweredBy.Select(a => new DecisionActorDto(a.Name, a.Kind, a.Count)).ToList(),
                row.Window.Approved,
                row.Window.ApprovedBy.Select(a => new DecisionActorDto(a.Name, a.Kind, a.Count)).ToList(),
                row.Window.Reasons.Select(r => new DecisionReasonDto(r.Reason, r.Count)).ToList()));

    private static ReworkRowDto ReworkRowOf(ReworkReport.Row row) =>
        new(row.ProjectId, row.Key, ReworkPeriodOf(row.Current), ReworkPeriodOf(row.Previous));

    private static ReworkPeriodDto ReworkPeriodOf(ReworkReport.Period p) =>
        new(p.TicketsDone, p.SessionsOnDone, p.SessionsPerTicketDone, p.ErroredNoSpend,
            p.ErroredNoSpendTop.Select(e => new ReworkErroredDto(e.Key, e.Count)).ToList(),
            p.PullRequests is { } r
                ? new ReworkPullRequestsDto(
                    r.Merged, r.FixUpSessions, r.FixUpCostUsd, r.FixUpUnpriced, r.Builds, r.Conflicts,
                    r.FixUpSessionsPerPullRequest, r.FixUpCostUsdPerPullRequest, r.BuildsPerPullRequest, r.ConflictsPerPullRequest)
                : null);

    /// <summary>
    /// What shipped, a window at a time, bucketed rather than split by day -
    /// wires <see cref="ChangelogReport.Fold"/> to the database and decorates
    /// what it answers with cards, the way <see cref="GetTimeline"/> does.
    /// </summary>
    /// <param name="from">The start of the range; fourteen days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="projectId">Narrows the closed epics to these projects' own, repeatable; every project when absent or empty.</param>
    /// <param name="bucket">One of <c>hour</c>, <c>day</c>, <c>week</c>, <c>month</c>; day when absent.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, so local is UTC plus this - aligns a bucket to the reader's own wall clock.</param>
    /// <param name="level">The depth this report groups at: absent or <c>epic</c> groups closed top-level epics; <c>story</c> groups closed stories under their nearest epic.</param>
    /// <param name="loose">Whether closed bugs (any parent) and parentless stories ride with the epic buckets, each with its priority; "true"/"false", trimmed/case-insensitive - "false" or absent runs no second query.</param>
    [HttpGet("changelog")]
    public async Task<ActionResult<ChangelogReportDto>> GetChangelogReport(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] List<int>? projectId,
        [FromQuery] string? bucket, [FromQuery] int offsetMinutes = 0,
        [FromQuery] string? level = null, [FromQuery] string? loose = null, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultChangelogRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        if (offsetMinutes is < -1440 or > 1440)
            return BadRequest($"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}");

        var trimmed = bucket?.Trim();
        ChangelogReport.ChangelogBucketSize size;
        if (string.IsNullOrEmpty(trimmed))
        {
            size = ChangelogReport.ChangelogBucketSize.Day;
        }
        else if (string.Equals(trimmed, "hour", StringComparison.OrdinalIgnoreCase))
        {
            size = ChangelogReport.ChangelogBucketSize.Hour;
        }
        else if (string.Equals(trimmed, "day", StringComparison.OrdinalIgnoreCase))
        {
            size = ChangelogReport.ChangelogBucketSize.Day;
        }
        else if (string.Equals(trimmed, "week", StringComparison.OrdinalIgnoreCase))
        {
            size = ChangelogReport.ChangelogBucketSize.Week;
        }
        else if (string.Equals(trimmed, "month", StringComparison.OrdinalIgnoreCase))
        {
            size = ChangelogReport.ChangelogBucketSize.Month;
        }
        else
        {
            return BadRequest($"a bucket is hour, day, week or month - not \"{bucket}\"");
        }

        if (!string.IsNullOrEmpty(level) && level != "epic" && level != "story")
            return BadRequest($"a level is epic or story - not \"{level}\"");

        var looseTrimmed = loose?.Trim();
        bool looseFlag;
        if (string.IsNullOrEmpty(looseTrimmed) || string.Equals(looseTrimmed, "false", StringComparison.OrdinalIgnoreCase))
            looseFlag = false;
        else if (string.Equals(looseTrimmed, "true", StringComparison.OrdinalIgnoreCase))
            looseFlag = true;
        else
            return BadRequest($"loose is true or false - not \"{loose}\"");

        var ids = (projectId ?? []).Distinct().ToList();
        foreach (var id in ids)
            if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
                return BadRequest($"there is no project {id}");

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);

        var first = await db.Issues.AsNoTracking()
            .OrderBy(i => i.CreatedAt)
            .Select(i => (DateTimeOffset?)i.CreatedAt)
            .FirstOrDefaultAsync(ct);
        start = RangeBounds.ClampStart(start, end, first);

        if (level == "story")
        {
            var byId = (await db.Issues.AsNoTracking()
                    .Select(i => new { i.Id, i.ParentId, i.Type })
                    .ToListAsync(ct))
                .ToDictionary(i => i.Id, i => (i.ParentId, i.Type));

            var closedStories = db.Issues.AsNoTracking()
                .Where(i => (i.Type == "story" || i.Type == "work") && i.Status!.IsTerminal && i.ClosedAt != null
                    && i.ClosedAt >= start && i.ClosedAt < end);

            if (ids.Count > 0) closedStories = closedStories.Where(i => ids.Contains(i.ProjectId));

            // A work ticket with children is an epic, not a story: it anchors a group below.
            var storyRows = (await closedStories
                    .Select(i => new { i.Id, i.Type, ClosedAt = i.ClosedAt!.Value })
                    .ToListAsync(ct))
                .Where(i => IssueTypeKinds.RunsAs(i.Type, priorities.HasChildren(i.Id)) == "story")
                .Select(i => new ChangelogReport.StoryRow(i.Id, NearestEpicId(i.Id, byId), i.ClosedAt))
                .ToList();

            var closedEpics = db.Issues.AsNoTracking()
                .Where(i => (i.Type == "epic" || i.Type == "work") && i.Status!.IsTerminal && i.ClosedAt != null
                    && i.ClosedAt >= start && i.ClosedAt < end);

            if (ids.Count > 0) closedEpics = closedEpics.Where(i => ids.Contains(i.ProjectId));

            var epicCandidates = (await closedEpics
                    .Select(i => new { i.Id, i.Type, i.ClosedAt })
                    .ToListAsync(ct))
                .Where(i => IssueTypeKinds.RunsAs(i.Type, priorities.HasChildren(i.Id)) == "epic")
                .Select(i => new ChangelogReport.EpicCandidate(i.Id, i.ClosedAt))
                .ToList();

            var storyBuckets = ChangelogReport.FoldStories(epicCandidates, storyRows, start, end, size, offsetMinutes);

            var storyEpicIds = storyBuckets.SelectMany(b => b.Groups).Select(g => g.EpicId).ToHashSet();
            var (cards, tree) = await LoadCardsAsync(storyEpicIds, now, ct);

            var storyBucketDtos = storyBuckets
                .Select(b => new ChangelogReportBucketDto(
                    b.Start,
                    b.End,
                    b.Groups
                        .Select(g => new ChangelogReportGroupDto(cards[g.EpicId], g.ClosedHere, tree!.DescendantCount(g.EpicId), Stories: []))
                        .ToList(),
                    Loose: []))
                .ToList();

            return new ChangelogReportDto(start, end, ChangelogReport.Name(size), "story", looseFlag, storyBucketDtos);
        }

        var closed = db.Issues.AsNoTracking()
            .Where(i => (i.Type == "epic" || i.Type == "work") && i.Status!.IsTerminal && i.ClosedAt != null
                && i.ClosedAt >= start && i.ClosedAt < end);

        if (ids.Count > 0) closed = closed.Where(i => ids.Contains(i.ProjectId));

        var rows = (await closed
                .Select(i => new
                {
                    i.Id,
                    ParentType = i.Parent == null ? null : i.Parent.Type,
                    i.Type,
                    ClosedAt = i.ClosedAt!.Value,
                })
                .ToListAsync(ct))
            .Select(i => new ChangelogReport.Row(i.Id, i.ParentType, i.Type, i.ClosedAt, priorities.HasChildren(i.Id)))
            .ToList();

        var buckets = ChangelogReport.Fold(rows, start, end, size, offsetMinutes);

        IReadOnlyList<ChangelogReport.LooseBucket> looseBuckets = [];
        if (looseFlag)
        {
            var closedLoose = db.Issues.AsNoTracking()
                .Where(i => i.Status!.IsTerminal && i.ClosedAt != null
                    && i.ClosedAt >= start && i.ClosedAt < end
                    && (i.Type == "bug" || ((i.Type == "story" || i.Type == "work") && i.ParentId == null)));
            if (ids.Count > 0) closedLoose = closedLoose.Where(i => ids.Contains(i.ProjectId));

            var looseRows = (await closedLoose
                    .Select(i => new { i.Id, ParentType = i.Parent == null ? null : i.Parent.Type, i.Type, ClosedAt = i.ClosedAt!.Value })
                    .ToListAsync(ct))
                .Select(i => new ChangelogReport.Row(i.Id, i.ParentType, i.Type, i.ClosedAt, priorities.HasChildren(i.Id)))
                .ToList();
            looseBuckets = ChangelogReport.FoldLoose(looseRows, start, end, size, offsetMinutes);
        }

        var epicIds = buckets.SelectMany(b => b.EpicIds).ToHashSet();
        var (epicCards, epicTree) = await LoadCardsAsync(epicIds, now, ct);
        var looseIssueIds = looseBuckets.SelectMany(b => b.IssueIds).ToHashSet();
        var looseEntries = new Dictionary<long, ChangelogReportEntryDto>();
        if (looseIssueIds.Count > 0)
        {
            var rows2 = await db.Issues.AsNoTracking().Where(i => looseIssueIds.Contains(i.Id))
                .Select(i => new {
                    ProjectKey = i.Project!.Key, i.Id, i.Number, i.Type, i.Title, i.ReleaseNote,
                    ClosedAt = i.ClosedAt!.Value,
                }).ToListAsync(ct);
            foreach (var r in rows2)
                looseEntries[r.Id] = new ChangelogReportEntryDto(
                    IssueKey.Format(r.ProjectKey, r.Number), r.Title, r.Type, r.ProjectKey,
                    r.ReleaseNote, r.ClosedAt, PriorityLevels.Name(priorities.Effective(r.Id).Level));
        }
        var epicByStart = buckets.ToDictionary(b => b.Start);
        var looseByStart = looseBuckets.ToDictionary(b => b.Start);
        var bucketDtos = epicByStart.Keys.Concat(looseByStart.Keys).Distinct()
            .OrderByDescending(s => s)
            .Select(s =>
            {
                epicByStart.TryGetValue(s, out var eb);
                looseByStart.TryGetValue(s, out var lb);
                return new ChangelogReportBucketDto(
                    s, eb?.End ?? lb!.End,
                    (eb?.EpicIds ?? []).Select(id => new ChangelogReportGroupDto(
                        epicCards[id], ClosedHere: true, epicTree!.DescendantCount(id), Stories: [])).ToList(),
                    (lb?.IssueIds ?? []).Select(id => looseEntries[id]).ToList());
            })
            .ToList();

        return new ChangelogReportDto(start, end, ChangelogReport.Name(size), "epic", looseFlag, bucketDtos);
    }

    /// <summary>
    /// One actor's events over a range, as counts by kind, a rundown per issue
    /// touched, and the newest rows - wires <see cref="ActivityReport.Fold"/> to
    /// the database and decorates the issues with cards.
    /// </summary>
    /// <param name="actor">The actor, matched exactly - untrimmed - against the event's own; required.</param>
    /// <param name="from">The start of the range; fourteen days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="projectId">Narrows to events whose issue is in one of these projects, repeatable; every project when absent or empty.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, aligning a daily bucket to the reader's own midnight - the work log's own parameter.</param>
    /// <param name="gap">
    /// The longest stretch, in minutes, between two consecutive events that
    /// still counts as one working session; 1 to 1440, 30 when absent.
    /// </param>
    /// <param name="lead">Added to every session's estimated length, in minutes; 0 to 240, 15 when absent.</param>
    /// <param name="window">How many days the rolling mean in <c>series</c> trails over; 1 to 90, 3 when absent.</param>
    /// <param name="includeKeys">
    /// When <paramref name="actor"/> names a person, also counts the events under the keys that person owns which
    /// a hand typed - see <see cref="ActivityReport.HandTyped"/> - each marked <c>viaKey</c>. False when absent;
    /// no effect when the actor is not a person.
    /// </param>
    /// <remarks>
    /// A name no live row answers to still answers, empty: the trail outlives
    /// the person or key it names. The counts, the issue rundown, the series
    /// and the sessions cover every event in range; only the rows are capped,
    /// at <see cref="ActivityController.MaxEvents"/>, and a payload is read for
    /// only the rows listed.
    /// </remarks>
    [HttpGet("activity")]
    public async Task<ActionResult<ActivityReportDto>> GetActivityReport(
        [FromQuery] string? actor, [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] List<int>? projectId,
        [FromQuery] int offsetMinutes = 0, [FromQuery] int gap = 30, [FromQuery] int lead = 15,
        [FromQuery] int window = 3, [FromQuery] bool includeKeys = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(actor))
            return BadRequest("an actor is required");

        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultChangelogRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        if (offsetMinutes is < -1440 or > 1440)
            return BadRequest($"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}");

        if (gap is < 1 or > 1440)
            return BadRequest($"a gap is between 1 and 1440 minutes - not {gap}");

        if (lead is < 0 or > 240)
            return BadRequest($"a lead is between 0 and 240 minutes - not {lead}");

        if (window is < 1 or > 90)
            return BadRequest($"a window is between 1 and 90 days - not {window}");

        var ids = (projectId ?? []).Distinct().ToList();
        if (ids.Count > 0)
        {
            var known = await db.Projects.AsNoTracking()
                .Where(p => ids.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync(ct);
            var missing = ids.Where(id => !known.Contains(id)).ToList();
            if (missing.Count > 0)
                return BadRequest($"there is no project {string.Join(", ", missing)}");
        }

        var first = await FirstEventAtAsync(db, ct);
        start = RangeBounds.ClampStart(start, end, first);

        var bucketSize = WorkLogRollup.ChooseBucketSize(start, end);
        var seriesWindow = WorkLogRollup.Align(start, end, bucketSize, offsetMinutes);

        if (seriesWindow.Buckets > WorkLogController.MaxBuckets)
            return BadRequest(
                $"{seriesWindow.Buckets} buckets is more than the {WorkLogController.MaxBuckets} this answers in " +
                "- ask for a shorter range");

        var rows = await db.IssueEvents.AsNoTracking()
            .Where(e => e.Actor == actor && e.At >= start && e.At < end)
            .Select(e => new ActivityReport.Row(e.Id, e.IssueId, e.Issue!.ProjectId, e.Kind, e.At))
            .ToListAsync(ct);

        if (includeKeys) rows.AddRange(await HandTypedUnderKeysAsync(actor, start, end, ct));

        var result = ActivityReport.Fold(
            rows, ids, ActivityController.MaxEvents,
            seriesWindow, TimeSpan.FromMinutes(gap), TimeSpan.FromMinutes(lead), window);

        var listed = result.Events.Select(e => e.Id).ToList();
        var payloads = listed.Count == 0
            ? new Dictionary<long, string?>()
            : await db.IssueEvents.AsNoTracking()
                .Where(e => listed.Contains(e.Id))
                .Select(e => new { e.Id, e.Payload })
                .ToDictionaryAsync(e => e.Id, e => e.Payload, ct);

        var issueIds = result.Issues.Select(i => i.IssueId).ToHashSet();
        var (cards, _) = await LoadCardsAsync(issueIds, now, ct, withTree: false);

        var sessionIssueIds = result.Sessions.SelectMany(s => s.IssueIds).ToHashSet();
        var sessionIssueKeys = sessionIssueIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.Issues.AsNoTracking()
                .Where(i => sessionIssueIds.Contains(i.Id))
                .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
                .ToDictionaryAsync(i => i.Id, i => IssueKey.Format(i.ProjectKey, i.Number), ct);

        ActivityKindCountDto[] KindsOf(IReadOnlyList<ActivityReport.KindCount> kinds) =>
            kinds.Select(k => new ActivityKindCountDto(k.Kind, k.Count)).ToArray();

        return new ActivityReportDto(
            actor, start, end, result.Total,
            KindsOf(result.Kinds),
            result.Issues
                .Where(i => cards.ContainsKey(i.IssueId))
                .Select(i => new ActivityIssueDto(cards[i.IssueId], i.First, i.Last, i.Count, KindsOf(i.Kinds)))
                .ToList(),
            result.Events
                .Where(e => cards.ContainsKey(e.IssueId))
                .Select(e => new ActivityEventDto(
                    e.Id, cards[e.IssueId].Key, actor, e.Kind,
                    IssueEventPayload.Parse(payloads.GetValueOrDefault(e.Id)), e.At, e.ViaKey))
                .ToList(),
            result.Truncated,
            WorkLogRollup.Name(bucketSize),
            offsetMinutes,
            result.Series
                .Select(p => new ActivitySeriesPointDto(p.At, p.Events, p.Hours, p.RollingEvents, p.RollingHours))
                .ToList(),
            result.Sessions
                .Select(s => new ActivitySessionDto(
                    s.From, s.To, s.Events,
                    s.IssueIds.Where(sessionIssueKeys.ContainsKey).Select(id => sessionIssueKeys[id]).ToList(),
                    s.EstimatedMinutes))
                .ToList(),
            new ActivityEstimateDto(
                result.Estimate.Sessions, result.Estimate.Minutes, gap, lead, result.Estimate.WindowDays));
    }

    /// <summary>
    /// When the first event this caller can see happened, or none. The oldest by time, read
    /// off the (At, Id) index as one row: <c>MIN(At)</c> says the same, but through the query
    /// filter's join to Issues it reads every event, which grows with the history (HA-2817).
    /// </summary>
    internal static Task<DateTimeOffset?> FirstEventAtAsync(HatchContext db, CancellationToken ct) =>
        db.IssueEvents.AsNoTracking()
            .OrderBy(e => e.At)
            .Select(e => (DateTimeOffset?)e.At)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The events a hand typed under the keys a person owns, in range - none
    /// when <paramref name="actor"/> names no live person or the person owns no key.
    /// </summary>
    private async Task<List<ActivityReport.Row>> HandTypedUnderKeysAsync(
        string actor, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        if (keys is null) return [];

        var person = (await actors.LiveAsync(ct))
            .FirstOrDefault(a => a.Kind == ActorKind.Person && string.Equals(a.Name, actor, StringComparison.Ordinal));
        if (person is null) return [];

        var names = (await keys.ListApiKeysAsync(ct))
            .Where(k => k.OwnerPersonId == person.Id)
            .Select(k => k.Name)
            .ToList();
        if (names.Count == 0) return [];

        var keyRows = (await db.IssueEvents.AsNoTracking()
                .Where(e => names.Contains(e.Actor) && e.At >= start && e.At < end)
                .Select(e => new { e.Id, e.IssueId, e.Issue!.ProjectId, e.Kind, e.At, e.Actor })
                .ToListAsync(ct))
            .Select(e => new ActivityReport.Row(e.Id, e.IssueId, e.ProjectId, e.Kind, e.At, e.Actor))
            .ToList();
        if (keyRows.Count == 0) return [];

        var issueIds = keyRows.Select(r => r.IssueId).Distinct().ToList();
        string[] claimKinds = [EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased, EfHatchIssueEvent.ClaimLapsed];

        var claimEvents = await db.IssueEvents.AsNoTracking()
            .Where(e => issueIds.Contains(e.IssueId) && claimKinds.Contains(e.Kind) && e.At < end)
            .Select(e => new ActivityReport.ClaimEvent(e.Id, e.IssueId, e.Actor, e.Kind, e.At))
            .ToListAsync(ct);

        var spans = await db.WorkLog.AsNoTracking()
            .Where(w => issueIds.Contains(w.IssueId) && w.EndedAt >= start && w.StartedAt < end)
            .Select(w => new ActivityReport.WorkSpan(w.IssueId, w.StartedAt, w.EndedAt))
            .ToListAsync(ct);

        return ActivityReport.HandTyped(keyRows, claimEvents, spans);
    }

    /// <summary>
    /// What each issue matching the filter - and everything beneath it -
    /// consumed in a window: tokens, notional USD and runner time, wired to
    /// <see cref="ConsumptionReport.Fold"/>. No cards: a script reads this,
    /// not a page.
    /// </summary>
    /// <param name="from">The start of the range; ninety days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="type">One of the issue types, or <c>all</c>; <c>epic</c> when absent.</param>
    /// <param name="category"><c>feature</c>, <c>bug</c> or <c>none</c>: counts only the sessions run on tickets that count as it (<see cref="ReportCategory"/>); the rows keep the type filter and lose only cost. A blank value reads as left out.</param>
    /// <param name="sort"><c>activity</c> (default, <c>lastSessionAt</c> descending), <c>tokens</c>, <c>cost</c> (unpriced rows last) or <c>time</c>.</param>
    /// <param name="limit">How many rows to list, 1 to <see cref="MaxConsumptionRows"/>.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, aligning the history's daily buckets to the reader's own midnight.</param>
    /// <param name="statusId">Narrows to issues sitting in any of these columns, repeatable; every column when absent or empty. An id naming no column is a <c>400</c>.</param>
    /// <param name="projectId">Narrows to these projects' issues, repeatable; every project when absent or empty. An id naming no project is a <c>400</c>.</param>
    /// <remarks>
    /// Refused in this order: the bound, the offset, the type, the category, the sort, the
    /// limit, the status, the project - so a request wrong in several places
    /// always comes back with the same sentence.
    /// </remarks>
    [HttpGet("consumption")]
    public async Task<ActionResult<ConsumptionReportDto>> GetConsumption(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? type, [FromQuery] string? sort,
        [FromQuery] int limit = DefaultConsumptionRows, [FromQuery] int offsetMinutes = 0,
        [FromQuery] List<int>? statusId = null, [FromQuery] List<int>? projectId = null,
        [FromQuery] string? category = null, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();

        var (bounds, boundsRefusal) = ParseConsumptionBounds(from, to, type, category, sort, offsetMinutes, now);
        if (boundsRefusal is not null) return BadRequest(boundsRefusal);
        var (start, end, resolvedType, resolvedCategory, resolvedSort) = bounds!.Value;

        if (limit is < 1 or > MaxConsumptionRows)
            return BadRequest($"a limit is between 1 and {MaxConsumptionRows} - not {limit}");

        var (scope, scopeRefusal) = await ResolveConsumptionScopeAsync(statusId, projectId, ct);
        if (scopeRefusal is not null) return BadRequest(scopeRefusal);
        var (statusIds, projectIds) = scope!.Value;

        var inputs = await LoadConsumptionInputsAsync(resolvedType, resolvedCategory, statusIds, projectIds, start, end, offsetMinutes, ct);

        var result = ConsumptionReport.FoldSums(inputs.Sums, inputs.Candidates, inputs.ParentOf, inputs.Window, resolvedSort);

        // Ignores the window and respects the rest of the filter, the same two
        // extra bound reads WorkLogRollup.FirstEndedAsync already makes -
        // scoped to every candidate and everything beneath it, so "nothing has
        // ever run here" reads apart from "nothing ran in the range asked for".
        var candidateIds = inputs.Candidates.Select(c => c.Id).ToHashSet();
        var firstSessionAt = await BoundSessionAsync(inputs.ParentOf, candidateIds, projectIds, resolvedCategory, ascending: true, ct);
        var lastSessionAt = await BoundSessionAsync(inputs.ParentOf, candidateIds, projectIds, resolvedCategory, ascending: false, ct);

        var rows = result.Rows
            .Take(limit)
            .Select(r => new ConsumptionRowDto(
                r.Key, r.Title, r.Type, r.ProjectKey, r.StatusId, r.ParentKey, r.Totals, r.FirstSessionAt, r.LastSessionAt))
            .ToList();

        var bucketSize = WorkLogRollup.ChooseBucketSize(start, end);

        return new ConsumptionReportDto(
            start,
            end,
            resolvedType,
            ConsumptionReport.Name(resolvedSort),
            limit,
            result.Rows.Count,
            result.Totals,
            firstSessionAt,
            lastSessionAt,
            rows,
            new WorkLogHistoryDto(
                inputs.Window.From,
                inputs.Window.From + inputs.Window.Length * inputs.Window.Buckets,
                WorkLogRollup.Name(bucketSize),
                result.Totals,
                firstSessionAt,
                lastSessionAt,
                result.Buckets.Select(b => new WorkLogBucketDto(b.Start, b.End, b.Totals)).ToList()),
            resolvedCategory is { } named ? Categories.Name(named) : null);
    }

    /// <summary>
    /// <see cref="GetConsumption"/>'s whole filter, uncapped, as a file a
    /// spreadsheet opens - sharing its parsing and its fold rather than a
    /// second one, and reading no <c>limit</c> at all, which is how "one
    /// given is ignored" holds with no code written to ignore it.
    /// </summary>
    /// <param name="from">The start of the range; ninety days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the range; now when absent.</param>
    /// <param name="type">One of the issue types, or <c>all</c>; <c>epic</c> when absent.</param>
    /// <param name="category"><c>feature</c>, <c>bug</c> or <c>none</c>: counts only the sessions run on tickets that count as it (<see cref="ReportCategory"/>); the rows keep the type filter and lose only cost. A blank value reads as left out.</param>
    /// <param name="sort"><c>activity</c> (default, <c>lastSessionAt</c> descending), <c>tokens</c>, <c>cost</c> (unpriced rows last) or <c>time</c>.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, the same bound as the JSON route's - this route folds no history, so it affects nothing here but is still refused out of range.</param>
    /// <param name="statusId">Narrows to issues sitting in any of these columns, repeatable; every column when absent or empty. An id naming no column is a <c>400</c>.</param>
    /// <param name="projectId">Narrows to these projects' issues, repeatable; every project when absent or empty. An id naming no project is a <c>400</c>.</param>
    [HttpGet("consumption.csv")]
    public async Task<IActionResult> GetConsumptionCsv(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? type, [FromQuery] string? sort,
        [FromQuery] int offsetMinutes = 0,
        [FromQuery] List<int>? statusId = null, [FromQuery] List<int>? projectId = null,
        [FromQuery] string? category = null, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();

        var (bounds, boundsRefusal) = ParseConsumptionBounds(from, to, type, category, sort, offsetMinutes, now);
        if (boundsRefusal is not null) return BadRequest(boundsRefusal);
        var (start, end, resolvedType, resolvedCategory, resolvedSort) = bounds!.Value;

        var (scope, scopeRefusal) = await ResolveConsumptionScopeAsync(statusId, projectId, ct);
        if (scopeRefusal is not null) return BadRequest(scopeRefusal);
        var (statusIds, projectIds) = scope!.Value;

        var inputs = await LoadConsumptionInputsAsync(resolvedType, resolvedCategory, statusIds, projectIds, start, end, offsetMinutes, ct);

        var result = ConsumptionReport.FoldSums(inputs.Sums, inputs.Candidates, inputs.ParentOf, inputs.Window, resolvedSort);

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(ConsumptionCsv.Write(result.Rows))).ToArray();
        var fileName = $"consumption-{start.ToUniversalTime():yyyy-MM-dd}-{end.ToUniversalTime():yyyy-MM-dd}.csv";

        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    /// <summary>The bound, the offset, the type, the category and the sort - the first of the consumption filter's refusals, shared by <see cref="GetConsumption"/> and <see cref="GetConsumptionCsv"/>.</summary>
    private (ConsumptionBounds? Bounds, string? Refusal) ParseConsumptionBounds(
        string? from, string? to, string? type, string? category, string? sort, int offsetMinutes, DateTimeOffset now)
    {
        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return (null, refusal);

        if (offsetMinutes is < -1440 or > 1440)
            return (null, $"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}");

        var trimmedType = type?.Trim();
        string resolvedType;
        if (string.IsNullOrEmpty(trimmedType))
            resolvedType = "epic";
        else if (string.Equals(trimmedType, "all", StringComparison.OrdinalIgnoreCase))
            resolvedType = "all";
        else if (EfHatchIssue.IsBoardType(trimmedType))
            resolvedType = trimmedType;
        else
            return (null, $"a type is {string.Join(", ", EfHatchIssue.BoardTypes)} or all - not \"{type}\"");

        var (resolvedCategory, categoryRefusal) = ReportCategory.Parse(category, blankIsLeftOut: true);
        if (categoryRefusal is not null) return (null, categoryRefusal);

        var trimmedSort = sort?.Trim();
        ConsumptionReport.ConsumptionSort resolvedSort;
        if (string.IsNullOrEmpty(trimmedSort) || string.Equals(trimmedSort, "activity", StringComparison.OrdinalIgnoreCase))
            resolvedSort = ConsumptionReport.ConsumptionSort.Activity;
        else if (string.Equals(trimmedSort, "tokens", StringComparison.OrdinalIgnoreCase))
            resolvedSort = ConsumptionReport.ConsumptionSort.Tokens;
        else if (string.Equals(trimmedSort, "cost", StringComparison.OrdinalIgnoreCase))
            resolvedSort = ConsumptionReport.ConsumptionSort.Cost;
        else if (string.Equals(trimmedSort, "time", StringComparison.OrdinalIgnoreCase))
            resolvedSort = ConsumptionReport.ConsumptionSort.Time;
        else
            return (null, $"a sort is activity, tokens, cost or time - not \"{sort}\"");

        return (new ConsumptionBounds(start, end, resolvedType, resolvedCategory, resolvedSort), null);
    }

    /// <summary>The status and the project existence checks - the consumption filter's second pair of refusals, shared the same way.</summary>
    private async Task<(ConsumptionScope? Scope, string? Refusal)> ResolveConsumptionScopeAsync(
        List<int>? statusId, List<int>? projectId, CancellationToken ct)
    {
        var statusIds = (statusId ?? []).Distinct().ToList();
        foreach (var id in statusIds)
            if (!await db.Statuses.AnyAsync(s => s.Id == id, ct))
                return (null, $"there is no column {id}");

        var projectIds = (projectId ?? []).Distinct().ToList();
        foreach (var id in projectIds)
            if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
                return (null, $"there is no project {id}");

        return (new ConsumptionScope(statusIds, projectIds), null);
    }

    /// <summary>The candidates, every issue's parent, the work log summed per issue per bucket and the window itself - what <see cref="ConsumptionReport.FoldSums"/> needs, loaded once for both routes.</summary>
    private async Task<ConsumptionInputs> LoadConsumptionInputsAsync(
        string resolvedType, int? category, List<int> statusIds, List<int> projectIds,
        DateTimeOffset start, DateTimeOffset end, int offsetMinutes, CancellationToken ct)
    {
        var candidateQuery = db.Issues.AsNoTracking().AsQueryable();
        if (projectIds.Count > 0) candidateQuery = candidateQuery.Where(i => projectIds.Contains(i.ProjectId));
        // An epic is also a work ticket with children; the childless ones are dropped below, once every issue is read.
        if (resolvedType == "epic") candidateQuery = candidateQuery.Where(i => i.Type == "epic" || i.Type == "work");
        else if (resolvedType != "all") candidateQuery = candidateQuery.Where(i => i.Type == resolvedType);
        if (statusIds.Count > 0) candidateQuery = candidateQuery.Where(i => statusIds.Contains(i.StatusId));

        var candidates = (await candidateQuery
                .Select(i => new { i.Id, i.ParentId, ProjectKey = i.Project!.Key, i.Number, i.Title, i.Type, i.StatusId })
                .ToListAsync(ct))
            .Select(i => new ConsumptionReport.Candidate(
                i.Id, i.ParentId, IssueKey.Format(i.ProjectKey, i.Number), i.Title, i.Type, i.ProjectKey, i.StatusId))
            .ToList();

        // Every issue's parent, not only candidates' - a session or an
        // intervening ancestor need not be a candidate for one further up to
        // earn the credit.
        var everyIssue = await db.Issues.AsNoTracking()
            .Select(i => new { i.Id, i.ParentId, i.Category, i.Type })
            .ToListAsync(ct);
        var parentOf = everyIssue.ToDictionary(i => i.Id, i => i.ParentId);

        if (resolvedType == "epic")
        {
            var parents = everyIssue.Where(i => i.ParentId != null).Select(i => i.ParentId!.Value).ToHashSet();
            candidates = candidates.Where(c => c.Type != "work" || parents.Contains(c.Id)).ToList();
        }

        var bucketSize = WorkLogRollup.ChooseBucketSize(start, end);
        var window = WorkLogRollup.Align(start, end, bucketSize, offsetMinutes);

        var sums = await WorkLogSums.ReadAsync(
            db, start, end, window.From, window.Length, projectIds, groupByIssue: true, ct);

        // A category drops the sessions of tickets that do not count as it; the candidates stay as they are.
        if (category is { } asked)
        {
            var counted = everyIssue.Where(i => ReportCategory.Counts(i.Category, i.Type, asked)).Select(i => i.Id).ToHashSet();
            sums = sums.Where(s => counted.Contains(s.IssueId)).ToList();
        }

        return new ConsumptionInputs(candidates, parentOf, sums, window);
    }

    /// <summary>
    /// The number of sessions one page of a bound read checks before giving up
    /// and moving to the next - small enough that a filter matching nothing in
    /// the earliest or latest sessions still answers in one or two round trips,
    /// and large enough that the ordinary case, a filter some session meets, is
    /// one statement.
    /// </summary>
    private const int ConsumptionBoundPageSize = 25;

    /// <summary>
    /// The earliest or latest session that is a candidate or sits beneath one -
    /// <see cref="GetConsumption"/>'s own replacement for the two id-list bound
    /// reads <see cref="WorkLogRollup.FirstEndedAsync"/> makes for an ancestor,
    /// which this filter cannot express as one: "scope" here is a candidate or
    /// anything beneath one, read off <paramref name="parentOf"/> rather than a
    /// list of every id that counts.
    /// </summary>
    /// <remarks>
    /// Pages <see cref="ConsumptionBoundPageSize"/> sessions at a time, oldest
    /// or newest first, and tests each against <see cref="ConsumptionReport.HasCandidateAbove"/>
    /// in memory - exact, and one statement in the ordinary case where the
    /// filter matches within the first page.
    /// </remarks>
    private async Task<DateTimeOffset?> BoundSessionAsync(
        Dictionary<long, long?> parentOf, HashSet<long> candidateIds, List<int> projectIds, int? category,
        bool ascending, CancellationToken ct)
    {
        var scoped = db.WorkLog.AsNoTracking().AsQueryable();
        if (projectIds.Count > 0) scoped = scoped.Where(w => projectIds.Contains(w.Issue!.ProjectId));

        // In the query and not in the in-memory test below: every ticket filed before categories existed
        // reads none, so asking for features would page through the whole history.
        if (category is { } asked)
        {
            var counted = db.Issues.AsNoTracking().Where(ReportCategory.Matches(asked)).Select(i => i.Id);
            scoped = scoped.Where(w => counted.Contains(w.IssueId));
        }

        var ordered = ascending ? scoped.OrderBy(w => w.EndedAt) : scoped.OrderByDescending(w => w.EndedAt);

        for (var offset = 0; ; offset += ConsumptionBoundPageSize)
        {
            var page = await ordered
                .Skip(offset).Take(ConsumptionBoundPageSize)
                .Select(w => new { w.IssueId, w.EndedAt })
                .ToListAsync(ct);

            foreach (var row in page)
                if (ConsumptionReport.HasCandidateAbove(row.IssueId, candidateIds, parentOf))
                    return row.EndedAt;

            if (page.Count < ConsumptionBoundPageSize) return null;
        }
    }

    /// <summary>The bound, the offset, the type and the sort, resolved - <see cref="ParseConsumptionBounds"/>'s own success shape.</summary>
    private readonly record struct ConsumptionBounds(
        DateTimeOffset Start, DateTimeOffset End, string Type, int? Category, ConsumptionReport.ConsumptionSort Sort);

    /// <summary>The status and project ids, resolved - <see cref="ResolveConsumptionScopeAsync"/>'s own success shape.</summary>
    private readonly record struct ConsumptionScope(List<int> StatusIds, List<int> ProjectIds);

    /// <summary>What <see cref="ConsumptionReport.FoldSums"/> needs - <see cref="LoadConsumptionInputsAsync"/>'s own shape.</summary>
    private readonly record struct ConsumptionInputs(
        List<ConsumptionReport.Candidate> Candidates,
        Dictionary<long, long?> ParentOf,
        List<WorkLogSums.SessionSum> Sums,
        WorkLogWindow Window);

    /// <summary>
    /// The nearest epic above <paramref name="issueId"/>, walking <c>ParentId</c>
    /// through <paramref name="byId"/> - dictionary lookups only, never a query
    /// per step, unlike <see cref="IssuesController.ResolveParentAsync"/>'s own
    /// ancestor walk. A <c>seen</c> set guards a cycle the same way that walk does.
    /// </summary>
    private static long? NearestEpicId(long issueId, Dictionary<long, (long? ParentId, string Type)> byId)
    {
        var seen = new HashSet<long>();
        var ancestor = byId.TryGetValue(issueId, out var self) ? self.ParentId : null;
        while (ancestor is { } id && seen.Add(id))
        {
            if (!byId.TryGetValue(id, out var node)) return null;
            if (node.Type is "epic" or "work") return id;
            ancestor = node.ParentId;
        }

        return null;
    }

    /// <summary>
    /// The card for each of <paramref name="ids"/>, and the rollup tree
    /// <see cref="Rollup.Tree.DescendantCount"/> reads them against - the
    /// decoration <see cref="GetTimeline"/> and <see cref="GetChangelogReport"/>
    /// both want. Empty/<c>null</c> with no ids, so a caller never queries for
    /// nothing. <c>withTree: false</c> skips the rollup load for a caller that
    /// reads no count off it; the tree is then <c>null</c>.
    /// </summary>
    private async Task<(Dictionary<long, IssueCardDto> Cards, Rollup.Tree? Tree)> LoadCardsAsync(
        HashSet<long> ids, DateTimeOffset now, CancellationToken ct, bool withTree = true)
    {
        var cards = new Dictionary<long, IssueCardDto>();
        if (ids.Count == 0) return (cards, null);

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var tree = withTree ? await Rollup.LoadAsync(db, ct) : null;

        var issues = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new
            {
                i.Id,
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

        var assignees = new Dictionary<long, AssigneeDto?>();
        foreach (var i in issues)
            assignees[i.Id] = await IssueProjection.ToAssigneeAsync(actors, i.AssigneePersonId, i.AssigneeApiKeyId, ct);

        foreach (var i in issues)
        {
            var (effective, effectiveFrom) = priorities.Effective(i.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
            var passedOver = priorities.PassedOver(i.Id);
            var disclosed = priorities.Disclose(i.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(i.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(i.Id);

            cards[i.Id] = new IssueCardDto(
                IssueKey.Format(i.ProjectKey, i.Number),
                i.ProjectKey,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                i.ParentNumber is { } n ? IssueKey.Format(i.ParentProjectKey!, n) : null,
                IssueMoment.Format(i.ReadyAt, i.ReadyAtHasTime),
                IssueMoment.Format(i.DueAt, i.DueAtHasTime),
                Assignee: assignees[i.Id],
                Claim: claims.Project(i.Claim, now),
                Expedited: effective >= PriorityLevels.Expedited,
                Express: effectivePreApproval >= PreApprovalLevels.Express,
                Priority: PriorityLevels.Name(effective),
                PriorityOwn: PriorityLevels.OwnName(i.Priority),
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
                CreatedBy: i.CreatedBy,
                Category: Categories.Name(i.Category),
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                HasChildren: priorities.HasChildren(i.Id),
                FromBeyondScope: disclosed.FromBeyondScope);
        }

        return (cards, tree);
    }

    /// <summary>The card the loose work is drawn under: no issue, so nothing on it is real.</summary>
    private static readonly IssueCardDto OtherCard = new("other", "", "epic", "Other", 0, 0, null, null, null);

    private static void CollectIds(TimelineReport.Node node, HashSet<long> ids)
    {
        if (node.IssueId is { } id) ids.Add(id);
        foreach (var child in node.Children) CollectIds(child, ids);
    }

    /// <summary>
    /// The <c>status_changed</c> events a report folding the range
    /// [<paramref name="since"/>, <paramref name="until"/>] needs, as
    /// <see cref="GetTimeline"/> and <see cref="GetCumulativeFlow"/> read them:
    /// per issue, its moves inside the range, the newest one before it, and the
    /// first one after it only when it has none at or before the end. That is
    /// what <see cref="BoardHealthTrail.ReadAsync"/> cuts, so the health poll and
    /// the reports cut a trail the same way, and the fold answers what it would
    /// from every move there is.
    /// </summary>
    /// <param name="scope">Project keys to read the moves of; every project when null.</param>
    private Task<List<TimelineReport.Change>> LoadTrailAsync(
        DateTimeOffset since, DateTimeOffset until, HashSet<string>? scope, CancellationToken ct) =>
        CumulativeFlowRead.LoadTrailAsync(db, since, until, scope, ct);

    /// <summary>The board's statuses in board order, and every issue as the folds want it.</summary>
    private Task<(List<EfHatchStatus> Statuses, List<TimelineReport.Row> Rows)> LoadBoardAsync(CancellationToken ct) =>
        CumulativeFlowRead.LoadBoardAsync(db, ct);
}
