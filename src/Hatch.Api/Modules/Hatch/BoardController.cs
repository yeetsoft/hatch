using System.Linq.Expressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch.Hql;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The board, in one request: every column and every card in the house.
///
/// One endpoint rather than a column-at-a-time read because the board is the
/// screen the operator lives on (docs/hatch.md, "Goals") and it is refetched
/// after every action - two round trips per drag would be felt, and a board
/// assembled from separate reads can show a card in two columns at once.
/// The board is still one request when it is limited: <c>terminalCards</c> trims each terminal
/// column, and the past-horizon list per terminal column, to its newest cards, and the answer then
/// says how many each column holds in all and how many stories each epic lost. A read that asks
/// for no limit is answered exactly as it always was. <c>columnCards</c> does the same for the
/// queued columns (not terminal, not deferred, not WIP): each is cut to its first cards in the order
/// the board draws it, a read that asks for it sends no card from a deferred column, and the answer
/// says how many each cut column holds in all (<c>columnCounts</c>). A story, or a work ticket with no
/// children, under an epic or a work ticket, in a project that draws stories on epics, is never left out: the
/// parent draws it as a dot. A work ticket with children runs as an epic, and a work ticket without them as a story,
/// by the priority tree's own child test and never by a count the reader's scope would filter. <c>fullColumns</c> names status ids no limit touches.
///
/// This is also where the WIP meter is read: <see cref="Wip.LoadAsync"/> runs
/// against the same status list and the same instant the cards are drawn
/// against, so the board and its meter never disagree about what is claimed.
/// </summary>
[ApiController]
[Route("api/board")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class BoardController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, TimeProvider time, DoneHorizon horizon,
    ColumnNormals? normals = null, Dispatch? dispatch = null, TreeShare? treeShare = null) : ControllerBase
{
    /// <summary>
    /// One row, shared by <see cref="GetBoard"/>'s two card queries - the board
    /// list and the past-horizon list - so a column added to one card's shape
    /// cannot drift from the other's.
    /// </summary>
    private sealed record CardRow(
        long Id,
        string ProjectKey,
        int Number,
        string Type,
        string Title,
        int StatusId,
        long Rank,
        string? ParentProjectKey,
        int? ParentNumber,
        DateTimeOffset? ReadyAt,
        bool ReadyAtHasTime,
        DateTimeOffset? DueAt,
        bool DueAtHasTime,
        Guid? AssigneePersonId,
        Guid? AssigneeApiKeyId,
        int? Priority,
        int? PreApproval,
        int LocalModel,
        bool Design,
        DateTimeOffset? DesignedAt,
        DateTimeOffset? DesignDoneAt,
        string? Dangerous,
        DateTimeOffset? StalledAt,
        string? StalledWhy,
        bool Held,
        string? PullRequestUrl,
        string? PullRequestRecordedBy,
        string? PullRequestRecordedByKind,
        DateTimeOffset? ClosedAt,
        string? NoCode,
        ClaimSnapshot Claim,
        string CreatedBy,
        DateTimeOffset CreatedAt,
        string? ParentType,
        bool StoriesOnEpics,
        DateTimeOffset ActivityAt,
        int Category,
        DateTimeOffset? SplitAskedAt,
        long? SplitAskedQuestionId);

    /// <summary>
    /// The projection itself, as an expression tree so it translates to SQL -
    /// the same pattern as <c>PeopleController.ToDto</c>.
    /// </summary>
    private static readonly Expression<Func<EfHatchIssue, CardRow>> Row = i => new CardRow(
        i.Id,
        i.Project!.Key,
        i.Number,
        i.Type,
        i.Title,
        i.StatusId,
        i.Rank,
        i.Parent == null ? null : i.Parent.Project!.Key,
        i.Parent == null ? (int?)null : i.Parent.Number,
        i.ReadyAt,
        i.ReadyAtHasTime,
        i.DueAt,
        i.DueAtHasTime,
        i.AssigneePersonId,
        i.AssigneeApiKeyId,
        i.Priority,
        i.PreApproval,
        i.LocalModel,
        i.Design,
        i.DesignedAt,
        i.DesignDoneAt,
        i.Dangerous,
        i.StalledAt,
        i.StalledWhy,
        i.Held,
        i.PullRequestUrl,
        i.PullRequestRecordedBy,
        i.PullRequestRecordedByKind,
        i.ClosedAt,
        i.NoCode,
        new ClaimSnapshot(
            i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
            i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
            i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
        i.CreatedBy,
        i.CreatedAt,
        i.Parent == null ? null : i.Parent.Type,
        i.Project!.StoriesOnEpics,
        i.ActivityAt,
        i.Category,
        i.SplitAskedAt,
        i.SplitAskedQuestionId);

    /// <summary>
    /// The type rule for a card its parent draws as a dot, as a query: a story, or a work ticket with no children,
    /// under an epic or a work ticket. A query cannot call <see cref="IssueTypeKinds.RunsAs"/>, so the work tickets
    /// that have children come in as ids. A parent has a child, so a work parent needs no id test. The same rule as
    /// <see cref="UnderAnEpic(string, bool, string?)"/>: change one and change the other.
    /// </summary>
    private static Expression<Func<EfHatchIssue, bool>> UnderAnEpic(List<long> workParents) => i =>
        (i.Type == "story" || (i.Type == "work" && !workParents.Contains(i.Id)))
        && i.Parent != null && (i.Parent.Type == "epic" || i.Parent.Type == "work");

    /// <summary>The type rule of <see cref="UnderAnEpic(List{long})"/>, run over a card already read.</summary>
    private static bool UnderAnEpic(string type, bool hasChildren, string? parentType) =>
        IssueTypeKinds.RunsAs(type, hasChildren) == "story"
        && parentType != null && IssueTypeKinds.RunsAs(parentType, true) == "epic";

    /// <summary>
    /// The WIP section as the board draws it, with what each project that has a
    /// decisions limit owes. The count is read once here, over the tree the board
    /// already holds, and never in <see cref="Wip.LoadAsync"/>, which every scan
    /// calls. A project the reader cannot see is left out of what is shown, not
    /// out of what was counted. With no WIP-flagged column the section is empty
    /// and unlimited, but still carries the projects.
    /// </summary>
    private async Task<WipDto?> WipWithDecisionsAsync(
        WipSection? wip, PriorityTree priorities,
        IReadOnlyDictionary<long, (string Key, string Title)> visible, CancellationToken ct)
    {
        var owed = await DecisionsOwed.ReadAsync(db, priorities, ct);
        if (owed.Count == 0) return wip?.ToDto(visible);

        var seen = (await db.Projects.AsNoTracking().Select(p => p.Id).ToListAsync(ct)).ToHashSet();
        var projects = owed
            .Where(p => seen.Contains(p.Key))
            .Select(p => p.Value)
            .OrderBy(p => p.ProjectKey, StringComparer.Ordinal)
            .Select(p => p.ToDto())
            .ToList();

        if (wip is not null) return wip.ToDto(visible) with { Projects = projects };
        if (projects.Count == 0) return null;

        return new WipDto(
            [],
            EfHatchWipLimit.Slices.Select(types => new WipSliceLoadDto(EfHatchPlaybook.SplitTypes(types), null, 0, 0)).ToList(),
            projects);
    }

    [HttpGet]
    public async Task<ActionResult<BoardDto>> GetBoard(
        CancellationToken ct, [FromQuery] int? terminalCards = null,
        [FromQuery] int? columnCards = null, [FromQuery] string? fullColumns = null, [FromQuery] string? parked = null,
        [FromQuery] int offsetMinutes = 0)
    {
        if (terminalCards is < 1) return BadRequest($"terminalCards is 1 or more - not {terminalCards}");
        if (columnCards is < 1) return BadRequest($"columnCards is 1 or more - not {columnCards}");
        if (parked is not (null or "counts" or "cards")) return BadRequest($"parked is counts or cards - not '{parked}'");

        var fullIds = new HashSet<int>();
        foreach (var piece in (fullColumns ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(piece, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var fullId))
                return BadRequest($"fullColumns is a comma list of status ids - not '{piece}'");
            fullIds.Add(fullId);
        }

        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var statusDtos = statuses
            .Select(StatusesController.ToDto)
            .ToList();

        // One instant for the whole board, so two cards claimed a second apart
        // are not judged against two different clocks - and so the WIP load
        // below is judged against the same clock as every card's own claim.
        var now = time.GetUtcNow();

        var terminalStatusIds = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();
        // A limited column is one nothing else already speaks for: not terminal (terminalCards),
        // not deferred (never drawn) and not WIP (always whole). Named by what the status says.
        var deferredIds = statuses.Where(s => s.IsDeferred && !s.IsTerminal).Select(s => s.Id).ToHashSet();
        var limitedIds = statuses.Where(s => !s.IsTerminal && !s.IsDeferred && !s.IsWip && !fullIds.Contains(s.Id))
            .Select(s => s.Id).ToHashSet();
        var cutoff = horizon.Cutoff(now);

        // Ordered by (StatusId, effective priority desc, Rank, Id) so the client can
        // slice the one list into columns without sorting, and so two cards
        // sharing a rank do not trade places between refetches.
        //
        // The float is here rather than in the browser, and that is the whole
        // of it: a higher-priority card is served above every lower-priority
        // card in its column whatever its rank - emergency above expedited
        // above the rest - two cards at the same level keep the board's own
        // (Rank, Id) between them, and the client still slices one ordered
        // list. Sorting in the client would have been a second opinion about
        // where a card sits, and the board, the plan and the queue disagreeing
        // about that is exactly what the server's ordering exists to rule out.
        // One grouped read for the whole board rather than a count per card.
        // A card that is waiting on somebody has to say so here: the board is
        // where the operator looks, and a question they cannot see is a question
        // they never answer.
        var waiting = await Questions.WaitingCountsAsync(db, ct);

        // The tree the attention panel, the health strip and the queue read too, kept for a few seconds (HA-3890), with this
        // reader's scope laid over it. Each card's own row, rank, column and claim are read fresh below, not from it. Read
        // before the cards, since the work tickets that have children decide which of them a query may carry.
        var priorities = treeShare is null
            ? await PriorityTree.ForReaderAsync(db, actors, ct)
            : await treeShare.ForReaderAsync(db, actors, ct);

        // The work tickets with children, by the tree and not by a child count the reader's scope would filter.
        var workParents = priorities.WorkWithChildren();

        var issuesQuery = db.Issues.AsNoTracking().AsQueryable();
        if (cutoff is { } notBefore)
            issuesQuery = issuesQuery.Where(i =>
                !terminalStatusIds.Contains(i.StatusId) || i.ClosedAt == null || i.ClosedAt >= notBefore);

        // Newest closed first, and a card with no closing time counts as the oldest: Postgres
        // sorts NULL first on a descending sort, so the boolean comes first.
        static IQueryable<EfHatchIssue> Newest(IQueryable<EfHatchIssue> q) => q
            .OrderByDescending(i => i.ClosedAt != null)
            .ThenByDescending(i => i.ClosedAt)
            .ThenByDescending(i => i.Id);

        // A read that asks for columnCards draws no deferred column, unless it names the column in
        // fullColumns - or the card is a story its epic draws as a dot. Added only then, so the
        // other reads send the same statement they always did.
        var queued = issuesQuery;
        if (columnCards is not null && deferredIds.Count > 0)
        {
            var dropped = deferredIds.Where(id => !fullIds.Contains(id)).ToList();
            var underAnEpic = UnderAnEpic(workParents);
            var issue = underAnEpic.Parameters[0];
            Expression<Func<EfHatchIssue, bool>> notDropped = i => !dropped.Contains(i.StatusId);
            Expression<Func<EfHatchIssue, bool>> drawnSo = i => i.Project!.StoriesOnEpics;
            queued = queued.Where(Expression.Lambda<Func<EfHatchIssue, bool>>(
                Expression.OrElse(
                    new HqlCheck.Rebind(notDropped.Parameters[0], issue).Visit(notDropped.Body)!,
                    Expression.AndAlso(underAnEpic.Body, new HqlCheck.Rebind(drawnSo.Parameters[0], issue).Visit(drawnSo.Body)!)),
                issue));
        }

        List<CardRow> issues;
        if (terminalCards is not { } limit)
        {
            issues = await queued
                .OrderBy(i => i.StatusId)
                .ThenBy(i => i.Rank)
                .ThenBy(i => i.Id)
                .Select(Row)
                .ToListAsync(ct);
        }
        else
        {
            issues = await queued
                .Where(i => !terminalStatusIds.Contains(i.StatusId))
                .Select(Row)
                .ToListAsync(ct);
            foreach (var terminalId in terminalStatusIds.Order())
            {
                var id = terminalId;
                var newest = Newest(issuesQuery.Where(i => i.StatusId == id));
                issues.AddRange(await (fullIds.Contains(id) ? newest : newest.Take(limit))
                    .Select(Row)
                    .ToListAsync(ct));
            }
        }

        // The exact complement of the horizon filter above: a story closed
        // before the cutoff, in a terminal column, whose parent epic is still
        // on the board and not itself dropped by the horizon or sitting in a
        // deferred column. One query for the whole board, run only where the
        // horizon is on - with it off there is nothing for it to find.
        IQueryable<EfHatchIssue>? pastQuery = cutoff is { } pastNotBefore
            ? db.Issues.AsNoTracking()
                .Where(UnderAnEpic(workParents))
                .Where(i => terminalStatusIds.Contains(i.StatusId)
                    && i.ClosedAt != null && i.ClosedAt < pastNotBefore
                    && !i.Parent!.Status!.IsDeferred
                    && (!terminalStatusIds.Contains(i.Parent!.StatusId)
                        || i.Parent.ClosedAt == null || i.Parent.ClosedAt >= pastNotBefore))
            : null;

        List<CardRow> pastRows = [];
        if (pastQuery is not null)
        {
            if (terminalCards is not { } pastLimit)
            {
                pastRows = await pastQuery
                    .OrderBy(i => i.StatusId)
                    .ThenBy(i => i.Rank)
                    .ThenBy(i => i.Id)
                    .Select(Row)
                    .ToListAsync(ct);
            }
            else
            {
                foreach (var terminalId in terminalStatusIds.Order())
                {
                    var id = terminalId;
                    var newest = Newest(pastQuery.Where(i => i.StatusId == id));
                    pastRows.AddRange(await (fullIds.Contains(id) ? newest : newest.Take(pastLimit))
                        .Select(Row)
                        .ToListAsync(ct));
                }
            }
        }

        // Only for a limited read: how many cards each terminal column holds in all, and how many
        // stories each epic lost. Both are grouped in SQL, so the cards that were cut never come back.
        List<TerminalCountDto>? terminalCounts = null;
        Dictionary<string, int>? trimmedStories = null;
        if (terminalCards is not null)
        {
            var counted = await issuesQuery
                .Where(i => terminalStatusIds.Contains(i.StatusId))
                .GroupBy(i => new { i.StatusId, ProjectKey = i.Project!.Key })
                .Select(g => new { g.Key.StatusId, g.Key.ProjectKey, Count = g.Count() })
                .ToListAsync(ct);
            terminalCounts = counted
                .OrderBy(c => c.StatusId)
                .ThenBy(c => c.ProjectKey, StringComparer.Ordinal)
                .Select(c => new TerminalCountDto(c.StatusId, c.ProjectKey, c.Count))
                .ToList();

            var keptIds = issues.Concat(pastRows)
                .Where(r => terminalStatusIds.Contains(r.StatusId))
                .Select(r => r.Id)
                .ToList();

            var storiesInTerminal = issuesQuery
                .Where(UnderAnEpic(workParents))
                .Where(i => terminalStatusIds.Contains(i.StatusId) && !keptIds.Contains(i.Id));
            var lost = (await storiesInTerminal
                .GroupBy(i => i.ParentId!.Value)
                .Select(g => new { ParentId = g.Key, Count = g.Count() })
                .ToListAsync(ct)).ToDictionary(g => g.ParentId, g => g.Count);
            if (pastQuery is not null)
                foreach (var g in await pastQuery
                    .Where(i => !keptIds.Contains(i.Id))
                    .GroupBy(i => i.ParentId!.Value)
                    .Select(g => new { ParentId = g.Key, Count = g.Count() })
                    .ToListAsync(ct))
                    lost[g.ParentId] = lost.GetValueOrDefault(g.ParentId) + g.Count;

            trimmedStories = [];
            if (lost.Count > 0)
            {
                var parentIds = lost.Keys.ToList();
                var parents = await db.Issues.AsNoTracking()
                    .Where(i => parentIds.Contains(i.Id))
                    .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
                    .ToListAsync(ct);
                foreach (var p in parents)
                    trimmedStories[IssueKey.Format(p.ProjectKey, p.Number)] = lost[p.Id];
            }
        }

        // The trunks each card is fixing, read once for the whole board and
        // before the sort: the issue a failing trunk names goes first among
        // its own priority in its column. The priority itself is untouched.
        var trunkFixes = await TrunkOutages.FixesAsync(db, issues.Concat(pastRows).Select(i => i.Id).ToList(), ct);

        List<CardRow> Sort(List<CardRow> rows) => rows
            .OrderBy(r => r.StatusId)
            .ThenBy(r => Dispatch.TierRank(priorities.Effective(r.Id).Level, priorities.ProjectLevel(r.Id)))
            .ThenBy(r => trunkFixes.ContainsKey(r.Id) ? 0 : 1)
            .ThenBy(r => r.Rank)
            .ThenBy(r => r.Id)
            .ToList();

        issues = Sort(issues);
        var past = Sort(pastRows);

        // A card its parent draws as a dot: by the project's setting, and by the type rule the queries above used.
        bool StoryOnEpic(CardRow r) =>
            r.StoriesOnEpics && UnderAnEpic(r.Type, priorities.HasChildren(r.Id), r.ParentType);

        // Which cards are parked, and why: paused, and in a column the board draws that is not a done one. Read for
        // every card the board holds, so each says so, but only parked ones cost a statement - at most two.
        var parkedRaw = await ParkedRead.ForAsync(
            db, actors, priorities, statuses,
            issues.Concat(past).Select(r => new ParkedRead.Subject(r.Id, r.StatusId, r.CreatedAt)), ct);

        // A read that asks for `parked` leaves parked cards out of the columns and says how many, and with `cards`
        // sends them apart. A story its epic draws as a dot goes where its epic goes - never counted, never cut,
        // its done and past-horizon ones too - and stays in the columns where its epic is not parked, paused or not.
        // The split is made before the counts and the cut, so neither holds a parked card.
        List<CardRow> leaving = [];
        List<CardRow> parkedRows = [];
        List<TerminalCountDto>? parkedCounts = null;
        if (parked is not null)
        {
            var parkedEpics = issues
                .Where(r => r.Type is "epic" or "work" && parkedRaw.ContainsKey(r.Id))
                .Select(r => (r.ProjectKey, r.Number))
                .ToHashSet();

            bool Leaves(CardRow r) => StoryOnEpic(r)
                ? r.ParentNumber is { } parentNumber && parkedEpics.Contains((r.ParentProjectKey!, parentNumber))
                : parkedRaw.ContainsKey(r.Id);

            leaving = issues.Where(Leaves).ToList();
            var leavingPast = past.Where(r => StoryOnEpic(r) && Leaves(r)).ToList();
            issues = issues.Where(r => !Leaves(r)).ToList();
            past = past.Where(r => !(StoryOnEpic(r) && Leaves(r))).ToList();

            parkedCounts = leaving
                .Where(r => !StoryOnEpic(r))
                .GroupBy(r => (r.StatusId, r.ProjectKey))
                .Select(g => new TerminalCountDto(g.Key.StatusId, g.Key.ProjectKey, g.Count()))
                .OrderBy(c => c.StatusId)
                .ThenBy(c => c.ProjectKey, StringComparer.Ordinal)
                .ToList();

            if (parked == "cards")
            {
                // Every column that holds a parked card is cut, WIP columns too, unless fullColumns names it.
                var keptParked = new Dictionary<int, int>();
                parkedRows = Sort(leaving.Concat(leavingPast).ToList()).Where(r =>
                {
                    if (columnCards is not { } parkedLimit || StoryOnEpic(r) || fullIds.Contains(r.StatusId)) return true;
                    var n = keptParked.GetValueOrDefault(r.StatusId);
                    if (n >= parkedLimit) return false;
                    keptParked[r.StatusId] = n + 1;
                    return true;
                }).ToList();
            }
        }

        // Only for a read that asks for columnCards: how many cards each limited column holds per
        // project, counted from the rows already read - before the cut, so the whole is told - and
        // then each limited column cut to its first cards in the order it is drawn. A story its epic
        // draws as a dot is counted but never cut, and does not use up the limit.
        List<TerminalCountDto>? columnCounts = null;
        if (columnCards is { } columnLimit)
        {
            columnCounts = issues
                .Where(r => limitedIds.Contains(r.StatusId))
                .GroupBy(r => (r.StatusId, r.ProjectKey))
                .Select(g => new TerminalCountDto(g.Key.StatusId, g.Key.ProjectKey, g.Count()))
                .OrderBy(c => c.StatusId)
                .ThenBy(c => c.ProjectKey, StringComparer.Ordinal)
                .ToList();

            var kept = new Dictionary<int, int>();
            issues = issues.Where(r =>
            {
                if (!limitedIds.Contains(r.StatusId) || StoryOnEpic(r)) return true;
                var n = kept.GetValueOrDefault(r.StatusId);
                if (n >= columnLimit) return false;
                kept[r.StatusId] = n + 1;
                return true;
            }).ToList();
        }

        // Two more queries for the whole board, however many cards it holds:
        // the directory is memoized per request, so this is not a lookup a card.
        // An id whose person has been deleted or whose key has been revoked
        // resolves to null and the card draws nothing - the same answer the
        // issue page and the dispatcher give, at the same instant.
        var assignees = new Dictionary<long, AssigneeDto?>();
        foreach (var i in issues.Concat(past).Concat(parkedRows))
            assignees[i.Id] = await IssueProjection.ToAssigneeAsync(actors, i.AssigneePersonId, i.AssigneeApiKeyId, ct);

        // The live fleet, once: parked work is judged against what the runners
        // declare, never by running a scan. None where there is no dispatcher.
        var fleet = dispatch is null ? [] : await dispatch.LiveFleetAsync(ct);

        // What the board asks of the family is whether a card is a leaf, and that is the tree's own
        // structure, which the tree above already holds: no statement, whatever the board holds.
        // The full gate would build a second tree and read the changelog tasks and the work log.
        var family = await FamilyGate.ForAsync(db, actors, statuses, ct, priorities, structureOnly: true);
        var wip = await Wip.LoadAsync(db, actors, claims, statuses, now, ct, fleet, priorities, family);
        // The count is the house's; the list names only the cards this reader may see.
        // A parked card is still a card of the house: the list names it where it is claimed.
        var visibleCards = issues.Concat(leaving).ToDictionary(i => i.Id, i => (IssueKey.Format(i.ProjectKey, i.Number), i.Title));
        var wipDto = await WipWithDecisionsAsync(wip, priorities, visibleCards, ct);

        var contributions = await IssueContributions.ForIssuesAsync(
            db, actors, issues.Concat(past).Concat(parkedRows).Select(i => i.Id).ToList(), ct);

        // When each card last changed column: its newest status change. A rank
        // move writes no such event, so it changes nothing. One grouped read for
        // the cards on the board, by id, so it reads their moves and not the
        // house's; a card with no move entered at its creation.
        var onBoard = issues.Concat(past).Concat(parkedRows).Select(i => i.Id).ToList();
        var moved = await db.IssueEvents.AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && onBoard.Contains(e.IssueId))
            .GroupBy(e => e.IssueId)
            .Select(g => new { g.Key, At = g.Max(e => e.At) })
            .ToDictionaryAsync(g => g.Key, g => g.At, ct);

        DateTimeOffset EnteredAt(CardRow i) => moved.TryGetValue(i.Id, out var at) ? at : i.CreatedAt;

        // The normals, over every project and at most once in five minutes. A
        // card is a candidate for aged when its column has a normal and it has
        // stood there strictly longer.
        IReadOnlyList<ColumnNormals.Normal> table = normals is null ? [] : await normals.ForAsync(db, statuses, now, priorities, ct);
        var normalOf = table.Where(n => n.Seconds is not null).ToDictionary(n => n.StatusId, n => n.Seconds!.Value);

        bool Candidate(CardRow i) => ColumnNormals.PastNormal(normalOf, i.StatusId, EnteredAt(i), now);

        var candidates = issues.Concat(past).Where(Candidate).ToList();

        // A card in a paused project is paused too, as the dispatcher reads it.
        bool PausedNow(CardRow i) => priorities.Pause(i.Id) is not null;

        // A paused card shows no age, and one that was paused leaves that time
        // out of it. Leaving time out only makes a card younger, so the trail is
        // read for the candidates alone, and not for one that is paused now.
        var unpaused = candidates.Where(i => !PausedNow(i)).Select(i => i.Id).ToHashSet();
        var pauses = await PauseTrail.ForAsync(db, priorities, unpaused, ct);

        var pausedFor = new Dictionary<long, TimeSpan>();
        foreach (var i in candidates)
            if (unpaused.Contains(i.Id))
                pausedFor[i.Id] = pauses.Between(i.Id, EnteredAt(i), now);

        bool PastNormalUnpaused(CardRow i) =>
            !PausedNow(i)
            && ColumnNormals.PastNormal(normalOf, i.StatusId, EnteredAt(i), now, pausedFor.GetValueOrDefault(i.Id));

        // The waits of the open human work, read once and only for a board that holds some.
        var statusById = statuses.ToDictionary(s => s.Id);
        var openHuman = issues.Concat(parkedRows)
            .Where(r => statusById.TryGetValue(r.StatusId, out var column) && HumanWorkStates.IsOpen(priorities, r.Id, column))
            .Select(r => r.Id)
            .ToHashSet();
        var gate = openHuman.Count == 0 ? null : await DependencyGate.ForAsync(db, actors, statuses, ct, priorities);
        var today = Dispatch.DayNumber(now, offsetMinutes);

        // The words of each question a mark to split names, one read and only where a card here is marked.
        var splitAskedTexts = await SplitRequests.TextsAsync(
            db,
            issues.Concat(past).Concat(parkedRows).Where(r => r.SplitAskedQuestionId is not null)
                .Select(r => r.SplitAskedQuestionId!.Value).Distinct().ToList(),
            ct);

        IssueCardDto Card(CardRow i)
        {
            var (effective, effectiveFrom) = priorities.Effective(i.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
            var passedOver = priorities.PassedOver(i.Id);
            var disclosed = priorities.Disclose(i.Id);
            var parkedShown = ParkedRead.Shown(parkedRaw.GetValueOrDefault(i.Id), disclosed);
            var humanWorkState = openHuman.Contains(i.Id)
                ? HumanWorkStates.Shown(HumanWorkStates.Read(
                    gate!, i.Id, i.ReadyAt, i.ReadyAtHasTime, parkedRaw.ContainsKey(i.Id), today, offsetMinutes), disclosed)
                : null;
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(i.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(i.Id);
            var (dangerous, dangerousFrom) = priorities.EffectiveDangerous(i.Id);
            return new IssueCardDto(
                IssueKey.Format(i.ProjectKey, i.Number),
                i.ProjectKey,
                i.Type,
                i.Title,
                i.StatusId,
                i.Rank,
                i.ParentNumber is { } number ? IssueKey.Format(i.ParentProjectKey!, number) : null,
                IssueMoment.Format(i.ReadyAt, i.ReadyAtHasTime),
                IssueMoment.Format(i.DueAt, i.DueAtHasTime),
                waiting.GetValueOrDefault(i.Id),
                assignees[i.Id],
                claims.Project(i.Claim, now),
                effective >= PriorityLevels.Expedited,
                effectivePreApproval >= PreApprovalLevels.Express,
                PriorityLevels.Name(effective),
                PriorityLevels.OwnName(i.Priority),
                disclosed.Key(DisclosedValues.Priority, effectiveFrom),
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
                DangerousOwn: i.Dangerous,
                Dangerous: dangerous,
                DangerousFrom: disclosed.Key(DisclosedValues.Dangerous, dangerousFrom),
                NoCode: NoCode.OnCard(i.NoCode, i.Id, priorities),
                Contribution: contributions.GetValueOrDefault(i.Id),
                TrunkFix: trunkFixes.GetValueOrDefault(i.Id),
                CreatedBy: i.CreatedBy,
                Category: Categories.Name(i.Category),
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                HasChildren: priorities.HasChildren(i.Id),
                FromBeyondScope: disclosed.FromBeyondScope,
                ProjectPriority: priorities.ProjectLevel(i.Id),
                EnteredColumnAt: EnteredAt(i),
                Aged: PastNormalUnpaused(i) && family.IsLeaf(i.Id, i.Type, statuses),
                Design: i.Design,
                DesignedAt: i.DesignedAt,
                DesignDoneAt: i.DesignDoneAt,
                PausedSeconds: (long)pausedFor.GetValueOrDefault(i.Id).TotalSeconds,
                ActivityAt: i.ActivityAt,
                Parked: parkedShown,
                HumanWorkState: humanWorkState,
                SplitAskedAt: i.SplitAskedAt,
                SplitAskedQuestionId: i.SplitAskedQuestionId,
                SplitAskedQuestion: i.SplitAskedQuestionId is { } asked ? splitAskedTexts.GetValueOrDefault(asked) : null);
        }

        var cards = issues.Select(Card).ToList();
        var pastCards = past.Select(Card).ToList();
        var parkedCards = parked == "cards" ? parkedRows.Select(Card).ToList() : null;

        return new BoardDto(
            statusDtos, cards, wipDto, horizon.Hours > 0 ? horizon.Hours : (int?)null, pastCards,
            Normals: table.Select(n => new ColumnNormalDto(n.StatusId, n.Seconds)).ToList(), At: now,
            TerminalCounts: terminalCounts, TrimmedStories: trimmedStories, ColumnCounts: columnCounts,
            ParkedCounts: parkedCounts, ParkedCards: parkedCards);
    }

    /// <summary>
    /// How many keys <see cref="GetCards"/> answers for at a time. Far past what
    /// a page drawing a handful of named issues ever asks for, and low enough
    /// that a request built by a loop somewhere cannot turn into a read nobody
    /// is watching.
    /// </summary>
    private const int MaxKeys = 100;

    /// <summary>
    /// The card for each of a comma-joined list of issue keys, in no particular
    /// order - what an issue page draws for a dependency, a filed-from issue, an
    /// origin ancestor or a capability's served-by epic, without reading the
    /// whole board. A key that does not parse, does not exist, or sits outside
    /// the caller's scope is left out rather than refused.
    /// </summary>
    [HttpGet("cards")]
    public async Task<ActionResult<IReadOnlyList<IssueCardDto>>> GetCards(
        [FromQuery] string? keys, CancellationToken ct, [FromQuery] int offsetMinutes = 0)
    {
        var entries = (keys ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length > MaxKeys) return BadRequest($"That is {entries.Length} keys - {MaxKeys} at a time is the limit.");

        var parsed = new List<(string ProjectKey, int Number)>();
        foreach (var entry in entries)
            if (IssueKey.TryParse(entry, out var projectKey, out var number)) parsed.Add((projectKey, number));
        if (parsed.Count == 0) return new List<IssueCardDto>();

        var byProject = parsed.GroupBy(p => p.ProjectKey).ToList();
        var projectKeys = byProject.Select(g => g.Key).ToList();
        var projectIds = await db.Projects.AsNoTracking()
            .Where(p => projectKeys.Contains(p.Key)).ToDictionaryAsync(p => p.Key, p => p.Id, ct);

        IQueryable<EfHatchIssue>? query = null;
        foreach (var group in byProject)
        {
            if (!projectIds.TryGetValue(group.Key, out var projectId)) continue;
            var numbers = group.Select(g => g.Number).ToList();
            var branch = db.Issues.AsNoTracking().Where(i => i.ProjectId == projectId && numbers.Contains(i.Number));
            query = query is null ? branch : query.Concat(branch);
        }
        if (query is null) return new List<IssueCardDto>();

        return await IssueCardProjection.ForAsync(db, actors, claims, time, query, ct, offsetMinutes);
    }
}
