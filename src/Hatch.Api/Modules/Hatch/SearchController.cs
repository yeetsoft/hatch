using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch.Hql;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Search: the issues whose words, or whose comments' or work log's words, match
/// what someone typed, narrowed by the same filters the issue list takes and by
/// when they were made and closed.
/// </summary>
/// <remarks>
/// A read, and reads in this module carry no project-membership check - so there
/// is no caller identity here, only the actor directory and claims the cards need.
/// </remarks>
[ApiController]
[Route("api/search")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class SearchController(
    HatchContext db,
    IActorDirectory actors,
    IssueClaims claims,
    TimeProvider time) : ControllerBase
{
    /// <summary>What a caller who named no limit gets.</summary>
    private const int DefaultLimit = 50;

    /// <summary>The most one page may hold.</summary>
    public const int MaxLimit = 200;

    /// <summary>
    /// The issues matching every filter given, a page at a time.
    /// </summary>
    /// <remarks>
    /// Every parameter is optional and they combine with AND. With words
    /// (<paramref name="q"/>) the best match comes first, closed issues ahead of
    /// open ones among equals; without, newest first, where newest means closed,
    /// or created where still open. A <paramref name="q"/>
    /// that reduces to no terms is no <paramref name="q"/> at all, because an
    /// empty search box means the whole list rather than none of it. A query
    /// (<c>hql</c>) is newest first too, unless it holds a <c>~</c> clause that
    /// is not under a <c>not</c>: then the words of every such clause rank the
    /// hits and mark where they were found, exactly as the same words in
    /// <c>text</c> mode would - unless the query ends in its own <c>order by</c>,
    /// which then orders the hits instead, by the fields it names
    /// (see <see cref="Hql.HqlSorts"/>), with newest-made then id breaking every tie.
    /// </remarks>
    /// <param name="q">
    /// Words to find, each a prefix, all of which must be present; or a query in the
    /// Hatch Query Language. <paramref name="mode"/> says which; left out, it is read as
    /// a query when it is one and as words when it is not.
    /// </param>
    /// <param name="createdFrom">
    /// Made at or after this. A bare date is the start of that day, in UTC.
    /// </param>
    /// <param name="createdTo">
    /// Made at or before this. A bare date is through the end of that day, in UTC;
    /// an instant is used exactly.
    /// </param>
    /// <param name="closedFrom">Closed at or after this; an open issue never matches.</param>
    /// <param name="closedTo">Closed at or before this; an open issue never matches.</param>
    /// <param name="limit">How many hits to list, 1 to <see cref="MaxLimit"/>.</param>
    /// <param name="offset">How many hits, best first, to skip before the page starts.</param>
    /// <param name="mode">
    /// How <paramref name="q"/> is read: <c>text</c> for words, <c>hql</c> for a query, or
    /// <c>auto</c> (the default, and what a blank one means) for whichever it is - a query
    /// when it parses as one and every field it names is a field. Any other value is refused.
    /// The answer's <c>readAs</c> says which reading was made.
    /// </param>
    [HttpGet]
    public async Task<ActionResult<SearchDto>> GetSearch(
        [FromQuery] string? q,
        [FromQuery] List<int>? projectId,
        [FromQuery] string? type,
        [FromQuery] int? statusId,
        [FromQuery] string? createdFrom,
        [FromQuery] string? createdTo,
        [FromQuery] string? closedFrom,
        [FromQuery] string? closedTo,
        [FromQuery] int limit = DefaultLimit,
        [FromQuery] int offset = 0,
        CancellationToken ct = default,
        [FromQuery] string? mode = null)
    {
        var (search, refusal) = await PrepareAsync(
            q, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo, mode, limit, offset, ct);
        if (refusal is not null) return BadRequest(refusal);

        var query = search!.Query;
        var ordered = search.Ordered;
        var tsquery = search.Tsquery;
        var readAs = search.ReadAs;
        var hint = search.Hint;
        var LoadPriorities = search.LoadPriorities;

        // Without words the page and the count are two cheap reads of the board
        // as it is. With words the match runs once, for the ids of every hit in
        // order: that list is the total, and its slice is the page. The rows,
        // and the flags that say where each was found, are then read for the
        // page alone (HA-3220).
        int total;
        List<long>? pageIds = null;
        IQueryable<EfHatchIssue> page;

        if (tsquery is null)
        {
            total = await query.CountAsync(ct);
            page = ordered.Skip(offset).Take(limit);
        }
        else
        {
            var matchIds = await ordered.Select(i => i.Id).ToListAsync(ct);
            total = matchIds.Count;
            pageIds = matchIds.Skip(offset).Take(limit).ToList();
            page = db.Issues.AsNoTracking().Where(i => pageIds.Contains(i.Id));
        }

        // Both arms project the same columns, and so are one type. The match
        // flags are the only difference: without words they are constants, so
        // nothing off the InMemory provider's model (SearchVector is not on it)
        // is touched and the loop below reads one shape.
        var rowQuery = (tsquery is null
            ? page.Select(i => new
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
                i.Priority,
                i.PreApproval,
                i.LocalModel,
                i.RunnerTags,
                i.Dangerous,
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
                i.PreviousTitles,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
                i.CreatedAt,
                i.ActivityAt,
                TitleMatched = false,
                PreviousTitleMatched = false,
                DescriptionMatched = false,
                SpecificationMatched = false,
                CommentMatched = false,
                WorkLogMatched = false,
            })
            : page.Select(i => new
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
                i.Priority,
                i.PreApproval,
                i.LocalModel,
                i.RunnerTags,
                i.Dangerous,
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
                i.PreviousTitles,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
                i.CreatedAt,
                i.ActivityAt,
                TitleMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.Title)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                PreviousTitleMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.PreviousTitles)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                DescriptionMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.Description)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                SpecificationMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.Specification)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                CommentMatched = db.Comments.Any(c => c.IssueId == i.Id &&
                    c.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery))),
                WorkLogMatched = db.WorkLog.Any(w => w.IssueId == i.Id &&
                    w.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery))),
            }));

        // Nothing to read when the words found nothing, or the page is past the end.
        var rows = pageIds is { Count: 0 } ? EmptyLike(rowQuery) : await rowQuery.ToListAsync(ct);

        // The page's rows come back in no order of their own; the ids were ranked.
        if (pageIds is not null)
        {
            var place = new Dictionary<long, int>(pageIds.Count);
            foreach (var id in pageIds) place[id] = place.Count;
            rows = rows.OrderBy(r => place[r.Id]).ToList();
        }

        var now = time.GetUtcNow();
        var priorities = await LoadPriorities();

        // A todo held by a key reads as nobody's once the key no longer reaches its list; asked once for the whole page.
        var assignees = await IssueProjection.AssigneesOfAsync(db, actors,
            rows.Select(r => new IssueProjection.AssigneeRow(r.Id, r.ProjectId, r.Type == EfHatchIssue.Todo, r.AssigneePersonId, r.AssigneeApiKeyId)), ct);

        var trunkFixes = await TrunkOutages.FixesAsync(db, rows.Select(r => r.Id).ToList(), ct);

        var hits = new List<SearchHitDto>(rows.Count);
        foreach (var i in rows)
        {
            var (effective, effectiveFrom) = priorities.Effective(i.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
            var passedOver = priorities.PassedOver(i.Id);
            var disclosed = priorities.Disclose(i.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
            var (humanWork, humanWorkOwn, humanWorkFrom) = priorities.HumanWorkNames(i.Id);
            var (onePr, onePrOwn, onePrFrom) = priorities.EffectiveOnePr(i.Id);
            var (effectiveRunnerTags, effectiveRunnerTagsFrom) = priorities.EffectiveRunnerTags(i.Id);
            var (dangerous, dangerousFrom) = priorities.EffectiveDangerous(i.Id);
            var omittedRunnersOwn = priorities.OwnOmittedRunners(i.Id);
            var omittedRunners = priorities.EffectiveOmittedRunners(i.Id);

            // The same card /issues answers, built the same way - a hit that read
            // one way here and another on the board is the divergence
            // IssueCardDto's own docstring exists to prevent.
            var card = new IssueCardDto(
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
                NoCode: i.NoCode,
                CreatedBy: i.CreatedBy,
                Category: Categories.Name(i.Category),
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                HasChildren: priorities.HasChildren(i.Id),
                FromBeyondScope: disclosed.FromBeyondScope,
                TrunkFix: trunkFixes.GetValueOrDefault(i.Id),
                ActivityAt: i.ActivityAt);

            var matched = new List<string>(6);
            if (i.TitleMatched) matched.Add("title");
            if (i.PreviousTitleMatched) matched.Add("previous-title");
            if (i.DescriptionMatched) matched.Add("description");
            if (i.SpecificationMatched) matched.Add("specification");
            if (i.CommentMatched) matched.Add("comment");
            if (i.WorkLogMatched) matched.Add("work-log");

            IReadOnlyList<string> previousTitles = i.PreviousTitles.Length == 0
                ? []
                : i.PreviousTitles.Split('\n').Reverse().ToList();

            hits.Add(new SearchHitDto(card, i.CreatedAt, i.ClosedAt, matched, previousTitles));
        }

        return new SearchDto(total, hits, readAs, hint);
    }

    /// <summary>How many issues one read of the CSV route's rows holds.</summary>
    private const int CsvBatch = 1000;

    /// <summary>
    /// The same search as <see cref="GetSearch"/>, every match rather than a page,
    /// as one CSV file in the same order.
    /// </summary>
    /// <remarks>
    /// It takes what <see cref="GetSearch"/> takes, less <c>limit</c> and <c>offset</c>,
    /// and refuses what it refuses, in the same order and with the same sentences; a
    /// <c>limit</c> or <c>offset</c> that is given is not read, so a bad one changes nothing.
    /// The file has a byte-order mark and CRLF line ends, and is named for the UTC day.
    /// Its columns are <see cref="SearchCsv.Header"/>. No cap.
    /// </remarks>
    [HttpGet("/api/search.csv")]
    public async Task<IActionResult> GetSearchCsv(
        [FromQuery] string? q,
        [FromQuery] List<int>? projectId,
        [FromQuery] string? type,
        [FromQuery] int? statusId,
        [FromQuery] string? createdFrom,
        [FromQuery] string? createdTo,
        [FromQuery] string? closedFrom,
        [FromQuery] string? closedTo,
        CancellationToken ct = default,
        [FromQuery] string? mode = null)
    {
        var (search, refusal) = await PrepareAsync(
            q, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo, mode, null, null, ct);
        if (refusal is not null) return BadRequest(refusal);

        // The ids of every match, in the order the JSON route lists them.
        var ids = await search!.Ordered.Select(i => i.Id).ToListAsync(ct);

        var statusNames = await db.Statuses.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var priorities = await search.LoadPriorities();

        var rows = new List<SearchCsv.Row>(ids.Count);
        foreach (var batch in ids.Chunk(CsvBatch))
        {
            var batchIds = batch.ToList();

            var read = await db.Issues.AsNoTracking()
                .Where(i => batchIds.Contains(i.Id))
                .Select(i => new
                {
                    i.Id,
                    i.ProjectId,
                    ProjectKey = i.Project!.Key,
                    i.Number,
                    i.Type,
                    i.Title,
                    i.StatusId,
                    ParentProjectKey = i.Parent == null ? null : i.Parent.Project!.Key,
                    ParentNumber = i.Parent == null ? (int?)null : i.Parent.Number,
                    i.CreatedAt,
                    i.ClosedAt,
                    i.ReadyAt,
                    i.DueAt,
                    i.UpdatedAt,
                    i.AssigneePersonId,
                    i.AssigneeApiKeyId,
                })
                .ToListAsync(ct);

            // The batch's rows come back in no order of their own; the ids were ordered.
            var byId = read.ToDictionary(r => r.Id);

            var assignees = await IssueProjection.AssigneesOfAsync(db, actors,
                read.Select(r => new IssueProjection.AssigneeRow(r.Id, r.ProjectId, r.Type == EfHatchIssue.Todo, r.AssigneePersonId, r.AssigneeApiKeyId)), ct);

            var flags = search.Tsquery is { } words ? await MatchedAsync(batchIds, words, ct) : [];

            foreach (var id in batchIds)
            {
                var i = byId[id];

                rows.Add(new SearchCsv.Row(
                    IssueKey.Format(i.ProjectKey, i.Number),
                    i.Type,
                    i.Title,
                    statusNames.GetValueOrDefault(i.StatusId, ""),
                    i.ProjectKey,
                    i.CreatedAt,
                    i.ClosedAt,
                    flags.GetValueOrDefault(id, ""),
                    i.ParentNumber is { } n ? IssueKey.Format(i.ParentProjectKey!, n) : null,
                    assignees[id]?.Name ?? "",
                    PriorityLevels.Name(priorities.Effective(id).Item1),
                    i.ReadyAt,
                    i.DueAt,
                    i.UpdatedAt));
            }
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(SearchCsv.Write(rows))).ToArray();
        var fileName = $"issues-{time.GetUtcNow().ToUniversalTime():yyyy-MM-dd}.csv";

        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    /// <summary>
    /// Where each of <paramref name="ids"/> was found, as the JSON route's flags joined by a
    /// space, in its order. An id nothing matched is not in the answer.
    /// </summary>
    private async Task<Dictionary<long, string>> MatchedAsync(List<long> ids, string tsquery, CancellationToken ct)
    {
        var title = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && EF.Functions.ToTsVector(SearchQuery.Config, i.Title)
                .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(i => i.Id).ToListAsync(ct);
        var previousTitle = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && EF.Functions.ToTsVector(SearchQuery.Config, i.PreviousTitles)
                .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(i => i.Id).ToListAsync(ct);
        var description = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && EF.Functions.ToTsVector(SearchQuery.Config, i.Description)
                .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(i => i.Id).ToListAsync(ct);
        var specification = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && EF.Functions.ToTsVector(SearchQuery.Config, i.Specification)
                .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(i => i.Id).ToListAsync(ct);
        var comment = await db.Comments.AsNoTracking()
            .Where(c => ids.Contains(c.IssueId) && c.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(c => c.IssueId).Distinct().ToListAsync(ct);
        var workLog = await db.WorkLog.AsNoTracking()
            .Where(w => ids.Contains(w.IssueId) && w.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(w => w.IssueId).Distinct().ToListAsync(ct);

        // The order the JSON route lists a hit's flags in.
        var kinds = new (string Name, HashSet<long> Found)[]
        {
            ("title", title.ToHashSet()),
            ("previous-title", previousTitle.ToHashSet()),
            ("description", description.ToHashSet()),
            ("specification", specification.ToHashSet()),
            ("comment", comment.ToHashSet()),
            ("work-log", workLog.ToHashSet()),
        };

        var flags = new Dictionary<long, string>();
        foreach (var id in ids)
        {
            var named = kinds.Where(k => k.Found.Contains(id)).Select(k => k.Name).ToList();
            if (named.Count > 0) flags[id] = string.Join(' ', named);
        }

        return flags;
    }

    /// <summary>What the two routes share: the search as a query, in order, and what was learned reading it.</summary>
    private sealed record PreparedSearch(
        IQueryable<EfHatchIssue> Query,
        IOrderedQueryable<EfHatchIssue> Ordered,
        string? Tsquery,
        string? ReadAs,
        string? Hint,
        Func<Task<PriorityTree>> LoadPriorities);

    private static (PreparedSearch? Search, string? Refusal) Refused(string sentence) => (null, sentence);

    /// <summary>
    /// The refusals in their order, then the filter, the query and the order - everything
    /// <see cref="GetSearch"/> and <see cref="GetSearchCsv"/> read the same way. A null
    /// <paramref name="limit"/> and <paramref name="offset"/> are not asked about, and
    /// neither is refused.
    /// </summary>
    private async Task<(PreparedSearch? Search, string? Refusal)> PrepareAsync(
        string? q, List<int>? projectId, string? type, int? statusId,
        string? createdFrom, string? createdTo, string? closedFrom, string? closedTo,
        string? mode, int? limit, int? offset, CancellationToken ct)
    {
        var reading = mode?.Trim().ToLowerInvariant() switch
        {
            null or "" or "auto" => "auto",
            "text" => "text",
            "hql" => "hql",
            _ => null,
        };
        if (reading is null) return Refused($"a mode is auto, text or hql - not \"{mode}\"");

        if (type is not null && !EfHatchIssue.IsBoardType(type))
            return Refused($"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{type}\"");

        // The CSV route reads neither, so a bad one is no refusal there.
        if (limit is < 1 or > MaxLimit)
            return Refused($"a limit is between 1 and {MaxLimit} - not {limit}");

        if (offset is < 0)
            return Refused($"an offset is not negative - not {offset}");

        if (!ReadBound(createdFrom, nameof(createdFrom), inclusiveUpper: false, out var createdAfter, out var error) ||
            !ReadBound(createdTo, nameof(createdTo), inclusiveUpper: true, out var createdBefore, out error) ||
            !ReadBound(closedFrom, nameof(closedFrom), inclusiveUpper: false, out var closedAfter, out error) ||
            !ReadBound(closedTo, nameof(closedTo), inclusiveUpper: true, out var closedBefore, out error))
            return Refused(error!);

        var query = db.Issues.AsNoTracking().AsQueryable();

        var projectIds = (projectId ?? []).Distinct().ToList();
        if (projectIds.Count > 0) query = query.Where(i => projectIds.Contains(i.ProjectId));
        if (type is not null) query = query.Where(i => i.Type == type);
        if (statusId is { } status) query = query.Where(i => i.StatusId == status);

        if (createdAfter is { } cFrom) query = query.Where(i => i.CreatedAt >= cFrom);
        if (createdBefore is { } cTo) query = query.Where(i => i.CreatedAt <= cTo);

        // An open issue has no ClosedAt, and a comparison against null is false
        // in SQL - so it never matches a closed bound, with nothing to special-case.
        if (closedAfter is { } xFrom) query = query.Where(i => i.ClosedAt >= xFrom);
        if (closedBefore is { } xTo) query = query.Where(i => i.ClosedAt <= xTo);

        // The cards and a priority clause read one tree, built the first time either asks.
        PriorityTree? priorityTree = null;
        async Task<PriorityTree> LoadPriorities() => priorityTree ??= await PriorityTree.ForReaderAsync(db, actors, ct);

        // A query is read into one condition, and no search vector is asked unless
        // it holds a "~" clause. A blank one is the whole list, as a blank box is,
        // and was read as neither.
        string? readAs = null;
        string? hint = null;
        string? queryWords = null;
        var hql = false;
        IReadOnlyList<HqlOrder> order = [];

        if (!string.IsNullOrWhiteSpace(q))
        {
            HqlParsed? hqlQuery = null;

            if (reading == "hql")
            {
                var parsed = HqlSyntax.Parse(q);
                if (parsed.Refusal is { } unread) return Refused(unread.Sentence);

                hqlQuery = parsed;
            }
            else if (reading == "auto")
            {
                var decided = HqlAuto.Decide(q);
                hqlQuery = decided.Query;
                hint = decided.Hint;
            }

            readAs = hqlQuery is null ? "text" : "hql";

            if (hqlQuery is not null)
            {
                hql = true;

                var read = await HqlCheck.RunAsync(db, time, actors, hqlQuery, LoadPriorities, ct);
                if (read.Refusal is { } refused) return Refused(refused.Sentence);

                if (read.Condition is not null) query = query.Where(read.Condition);
                queryWords = read.Words;
                order = read.Order;
            }
        }

        // Null is "no words", which is the whole list - not "no results". For a
        // query it is the words of the "~" clauses that rank, and null where it has none.
        var tsquery = hql ? queryWords : SearchQuery.ToTsQuery(q);

        // A query's "~" clause carries its own match, so only plain search filters here.
        if (tsquery is not null && !hql)
        {
            // The ids of every issue with a match, through the one match plain
            // search and a "~" clause share (HA-3220).
            var matching = SearchMatches.Ids(db, tsquery);

            query = query.Where(i => matching.Contains(i.Id));
        }

        // An "order by" sorts the hits itself, in place of the rank or the
        // newest-first chain below it - so it wins over HA-3237's best-match
        // order even where the query also holds a "~" clause.
        IOrderedQueryable<EfHatchIssue> ordered;
        if (order.Count > 0)
        {
            ordered = HqlSorts.Find(order[0].Field)!.Apply(query, order[0].Descending, true);
            for (var n = 1; n < order.Count; n++)
                ordered = HqlSorts.Find(order[n].Field)!.Apply(ordered, order[n].Descending, false);

            ordered = ordered.ThenByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id);
        }
        else
        {
            ordered = tsquery is not null
                // The rank is read by key from a lookup of its own, once per hit, not through the
                // issue's own Search navigation: that is a LEFT JOIN of the table to itself, which
                // Postgres turns into a hash of the whole table when the hits are many or few
                // are expected, as under an "or" (HA-3880).
                ? query.OrderByDescending(i => db.Issues
                        .Where(r => r.Id == i.Id)
                        .Select(r => r.Search!.SearchVector.Rank(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                        .FirstOrDefault())
                    // The bool key is false before true, so this puts the closed
                    // issues first among equals, and among those, newest-closed first.
                    .ThenBy(i => i.ClosedAt == null)
                    .ThenByDescending(i => i.ClosedAt)
                    .ThenByDescending(i => i.CreatedAt)
                    .ThenByDescending(i => i.Id)
                : query.OrderByDescending(i => i.ClosedAt ?? i.CreatedAt)
                    .ThenByDescending(i => i.CreatedAt)
                    .ThenByDescending(i => i.Id);
        }

        return (new PreparedSearch(query, ordered, tsquery, readAs, hint, LoadPriorities), null);
    }

    /// <summary>An empty list of what <paramref name="query"/> reads, for a read that need not be sent.</summary>
    private static List<T> EmptyLike<T>(IQueryable<T> query) => [];

    /// <summary>
    /// Reads one of the four date bounds off the query string. Blank is "no
    /// bound". A bare date is that day's UTC midnight, which is where a lower
    /// bound wants it; an upper bound wants the day's last instant, so that
    /// "through the 12th" includes the 12th - an instant is used exactly,
    /// on either side.
    /// </summary>
    private static bool ReadBound(
        string? text, string field, bool inclusiveUpper, out DateTimeOffset? at, out string? error)
    {
        at = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text)) return true;

        if (!IssueMoment.TryParse(text, out var moment))
        {
            error = $"\"{text}\" is not {field} - give {IssueMoment.Expected}";
            return false;
        }

        at = inclusiveUpper && !moment.HasTime ? moment.At.AddDays(1).AddTicks(-1) : moment.At;
        return true;
    }
}
