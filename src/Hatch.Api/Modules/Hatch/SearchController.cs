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
    /// empty search box means the whole list rather than none of it.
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
        var reading = mode?.Trim().ToLowerInvariant() switch
        {
            null or "" or "auto" => "auto",
            "text" => "text",
            "hql" => "hql",
            _ => null,
        };
        if (reading is null) return BadRequest($"a mode is auto, text or hql - not \"{mode}\"");

        if (type is not null && !EfHatchIssue.IsBoardType(type))
            return BadRequest($"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{type}\"");

        if (limit is < 1 or > MaxLimit)
            return BadRequest($"a limit is between 1 and {MaxLimit} - not {limit}");

        if (offset < 0)
            return BadRequest($"an offset is not negative - not {offset}");

        if (!ReadBound(createdFrom, nameof(createdFrom), inclusiveUpper: false, out var createdAfter, out var error) ||
            !ReadBound(createdTo, nameof(createdTo), inclusiveUpper: true, out var createdBefore, out error) ||
            !ReadBound(closedFrom, nameof(closedFrom), inclusiveUpper: false, out var closedAfter, out error) ||
            !ReadBound(closedTo, nameof(closedTo), inclusiveUpper: true, out var closedBefore, out error))
            return BadRequest(error);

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

        // A query is not words: it is read into one condition, and no search
        // vector is asked. A blank one is the whole list, as a blank box is, and
        // was read as neither.
        string? readAs = null;
        string? hint = null;
        var hql = false;

        if (!string.IsNullOrWhiteSpace(q))
        {
            HqlNode? tree = null;

            if (reading == "hql")
            {
                var parsed = HqlSyntax.Parse(q);
                if (parsed.Refusal is { } unread) return BadRequest(unread.Sentence);

                tree = parsed.Tree;
            }
            else if (reading == "auto")
            {
                var decided = HqlAuto.Decide(q);
                tree = decided.Tree;
                hint = decided.Hint;
            }

            readAs = tree is null ? "text" : "hql";

            if (tree is not null)
            {
                hql = true;

                var read = await HqlCheck.RunAsync(db, tree, ct);
                if (read.Refusal is { } refused) return BadRequest(refused.Sentence);

                query = query.Where(read.Condition!);
            }
        }

        // Null is "no words", which is the whole list - not "no results".
        var tsquery = hql ? null : SearchQuery.ToTsQuery(q);

        if (tsquery is not null)
        {
            // The ids of every issue with a match, read from each table against
            // its own search index and joined here. One condition across the
            // three tables cannot use them together, so Postgres would judge
            // every issue (HA-3220). Each set keeps its table's query filter -
            // the work log's is narrower than the issue's - so a reader finds
            // through a comment or a work-log entry only what they could read.
            var matching = db.Issues
                    .Where(i => i.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                    .Select(i => i.Id)
                .Concat(db.Comments
                    .Where(c => c.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                    .Select(c => c.IssueId))
                .Concat(db.WorkLog
                    .Where(w => w.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                    .Select(w => w.IssueId));

            query = query.Where(i => matching.Contains(i.Id));
        }

        var ordered = tsquery is not null
            ? query.OrderByDescending(i => i.SearchVector.Rank(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                // The bool key is false before true, so this puts the closed
                // issues first among equals, and among those, newest-closed first.
                .ThenBy(i => i.ClosedAt == null)
                .ThenByDescending(i => i.ClosedAt)
                .ThenByDescending(i => i.CreatedAt)
                .ThenByDescending(i => i.Id)
            : query.OrderByDescending(i => i.ClosedAt ?? i.CreatedAt)
                .ThenByDescending(i => i.CreatedAt)
                .ThenByDescending(i => i.Id);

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
                i.HumanWork,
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
                i.PreviousTitles,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
                i.CreatedAt,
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
                i.HumanWork,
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
                i.PreviousTitles,
                Claim = new ClaimSnapshot(
                    i.ClaimToken, i.ClaimedBy, i.ClaimRunner,
                    i.ClaimedAt, i.ClaimHeartbeatAt, i.ClaimChatter, i.ClaimChatterAt,
                    i.ClaimQuietLimitSeconds, i.ClaimMaxRunSeconds),
                i.CreatedAt,
                TitleMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.Title)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                PreviousTitleMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.PreviousTitles)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                DescriptionMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.Description)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                SpecificationMatched = EF.Functions.ToTsVector(SearchQuery.Config, i.Specification)
                    .Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)),
                CommentMatched = db.Comments.Any(c => c.IssueId == i.Id &&
                    c.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery))),
                WorkLogMatched = db.WorkLog.Any(w => w.IssueId == i.Id &&
                    w.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery))),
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
        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);

        // A todo held by a key reads as nobody's once the key no longer reaches its list; asked once for the whole page.
        var assignees = await IssueProjection.AssigneesOfAsync(db, actors,
            rows.Select(r => new IssueProjection.AssigneeRow(r.Id, r.ProjectId, r.Type == EfHatchIssue.Todo, r.AssigneePersonId, r.AssigneeApiKeyId)), ct);

        var hits = new List<SearchHitDto>(rows.Count);
        foreach (var i in rows)
        {
            var (effective, effectiveFrom) = priorities.Effective(i.Id);
            var (effectivePreApproval, effectivePreApprovalFrom) = priorities.EffectivePreApproval(i.Id);
            var passedOver = priorities.PassedOver(i.Id);
            var disclosed = priorities.Disclose(i.Id);
            var (effectiveLocalModel, effectiveLocalModelFrom) = priorities.EffectiveLocalModel(i.Id);
            var (humanWork, _, humanWorkFrom) = priorities.EffectiveHumanWork(i.Id);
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
                HumanWork: HumanWorkValues.Name(humanWork),
                HumanWorkOwn: HumanWorkValues.Name(i.HumanWork),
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
                ParentBeyondScope: disclosed.ParentBeyondScope,
                ChildBeyondScope: disclosed.ChildBeyondScope,
                FromBeyondScope: disclosed.FromBeyondScope);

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
