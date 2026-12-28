using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Go to: the issues a typed number, key, whole key or title words name, the
/// first few, quickly on a board of a million issues.
/// </summary>
/// <remarks>
/// What a query means is <see cref="GoToQuery"/>'s, which follows the console's
/// own rule. The caller's project scope applies through <see cref="HatchContext"/>'s
/// query filters, as it does on every read.
/// </remarks>
[ApiController]
[Route("api/go-to")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class GoToController(HatchContext db) : ControllerBase
{
    /// <summary>What a caller who named no limit gets.</summary>
    private const int DefaultLimit = 50;

    /// <summary>The most rows one answer may hold.</summary>
    public const int MaxLimit = 50;

    /// <summary>
    /// The most rows a number range may hold and still be read by number and sorted, rather than found by walking the
    /// activity index. A walk is quick when the rows wanted are spread through the activity order, and a whole-table read
    /// when they are not: low numbers are the oldest issues, so a narrow range of them sits at the far end of the index,
    /// and the planner, which does not know that, takes the walk for it. A range that can hold this many rows or fewer
    /// - its width times the projects it is read across - is cheap to read and sort whole, so it is.
    /// </summary>
    private const int BoundedRows = 20_000;

    /// <summary>
    /// The first rows a query names. There is no total, because counting every match
    /// of a short number is the slow part and the console only says "keep typing".
    /// </summary>
    /// <param name="q">
    /// Digits alone are a number prefix in every project. Any other single word is a
    /// key prefix, letters and digits only, any case. Several words are title words -
    /// each the start of a word in the title, every one present, closed issues
    /// included - with key rows first when a single word is also a key prefix. The
    /// issue a whole key names comes first, the out-of-scope one before the one in
    /// scope; key and number rows then run most recently active first, then title
    /// rows the same way, ties by id descending.
    /// </param>
    /// <param name="projectId">
    /// The projects the caller narrowed to; repeat it for several. A whole key naming
    /// an issue outside them is listed first, marked out of scope. None: every project.
    /// </param>
    /// <param name="limit">How many rows to list, 1 to <see cref="MaxLimit"/>.</param>
    [HttpGet]
    public async Task<ActionResult<GoToDto>> GetGoTo(
        [FromQuery] string? q,
        [FromQuery] List<int>? projectId,
        [FromQuery] int limit = DefaultLimit,
        CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxLimit)
            return BadRequest($"a limit is between 1 and {MaxLimit} - not {limit}");

        var query = GoToQuery.Parse(q);
        if (query is GoToQuery.None) return new GoToDto([], false);

        var projectIds = (projectId ?? []).Distinct().ToList();
        var inScope = db.Issues.AsNoTracking().AsQueryable();
        if (projectIds.Count > 0) inScope = inScope.Where(i => projectIds.Contains(i.ProjectId));

        // One more than asked for says whether there were more, without counting.
        var take = limit + 1;

        var rows = query switch
        {
            GoToQuery.Number number => await ByNumberAsync(
                inScope, number.Digits, take, projectIds.Count > 0 ? projectIds.Count : await db.Projects.AsNoTracking().CountAsync(ct), ct),
            GoToQuery.Key key => await ByKeyThenTitleAsync(inScope, key.Wanted, take, ct),
            GoToQuery.Words words => await ByTitleAsync(inScope, SearchQuery.ToTsQuery(words.Typed)!, take, ct),
            _ => [],
        };

        var outside = query is GoToQuery.Key whole && projectIds.Count > 0
            ? await OutOfScopeAsync(whole.Wanted, projectIds, ct)
            : [];

        // The whole key typed, in scope, goes next: it is among the rows by activity somewhere, so it leaves them.
        var named = query is GoToQuery.Key typed ? await WholeKeyAsync(inScope, typed.Wanted, ct) : [];
        var namedIds = named.Select(r => r.Id).ToHashSet();

        var listed = outside.Concat(named).Concat(rows.Where(r => !namedIds.Contains(r.Id))).ToList();
        return new GoToDto(
            [.. listed.Take(limit).Select(r => r.ToDto())],
            listed.Count > limit);
    }

    /// <summary>
    /// Issues whose number starts with <paramref name="digits"/>, most recently active
    /// first, at most <paramref name="take"/>.
    /// </summary>
    /// <remarks>
    /// One read per digit length, each with its own limit, joined with UNION ALL. A
    /// single OR over the ranges would let Postgres walk the number index from the
    /// first number to the last one wanted: for 99999 that is every number between.
    /// Each branch keeps its own first rows by activity, and the join keeps the first
    /// rows of those, so the order holds across the ranges.
    /// </remarks>
    private static async Task<List<Row>> ByNumberAsync(
        IQueryable<EfHatchIssue> issues, string digits, int take, int projects, CancellationToken ct)
    {
        var union = NumberRanges(issues, GoToQuery.Ranges(digits), take, projects);
        return union is null ? [] : await union.ToListAsync(ct);
    }

    /// <param name="projects">
    /// How many projects the read runs across: the most issues a range can hold is its width times this, since a
    /// project holds one issue of each number. See <see cref="BoundedRows"/>.
    /// </param>
    private static IQueryable<Row>? NumberRanges(
        IQueryable<EfHatchIssue> issues, IReadOnlyList<(int Lo, int Hi)> ranges, int take, int projects)
    {
        IQueryable<Row>? union = null;
        foreach (var (lo, hi) in ranges)
        {
            var rows = Read(issues.Where(i => i.Number >= lo && i.Number <= hi));

            // Taking by number first is what makes the subquery one the planner cannot fold into the activity sort. It
            // cuts nothing: the range cannot hold more than the bound.
            if ((long)(hi - lo + 1) * Math.Max(projects, 1) <= BoundedRows)
                rows = rows.OrderBy(r => r.Number).Take(BoundedRows);

            var branch = First(rows, take);
            union = union is null ? branch : union.Concat(branch);
        }

        return union is null || ranges.Count == 1 ? union : First(union, take);
    }

    /// <summary>The SQL for a number prefix read across <paramref name="projects"/> projects, as the database is asked it.</summary>
    public static string NumberQueryString(IQueryable<EfHatchIssue> issues, string digits, int take, int projects = 1) =>
        NumberRanges(issues, GoToQuery.Ranges(digits), take, projects)?.ToQueryString() ?? "";

    /// <summary>
    /// Issues of the projects whose key starts with <paramref name="wanted"/>, and of a
    /// project named by the head of a split, in the range its tail is a number prefix of.
    /// The two kinds cannot overlap: the first reads projects whose key is at least as
    /// long as the word, the second projects whose key is shorter.
    /// </summary>
    private async Task<List<Row>> ByKeyAsync(
        IQueryable<EfHatchIssue> issues, string wanted, int take, CancellationToken ct)
    {
        var upper = wanted.ToUpperInvariant();
        var splits = GoToQuery.Splits(wanted);
        var heads = splits.Select(s => s.Head.ToUpperInvariant()).ToList();

        // Projects are few, and read through the scope filter.
        var projects = await db.Projects.AsNoTracking()
            .Where(p => p.Key.StartsWith(upper) || heads.Contains(p.Key))
            .Select(p => new { p.Id, p.Key })
            .ToListAsync(ct);

        var found = new List<Row>();

        var byPrefix = projects.Where(p => p.Key.StartsWith(upper, StringComparison.Ordinal)).Select(p => p.Id).ToList();
        if (byPrefix.Count > 0)
        {
            found.AddRange(await First(Read(issues.Where(i => byPrefix.Contains(i.ProjectId))), take)
                .ToListAsync(ct));
        }

        foreach (var (head, tail) in splits)
        {
            var project = projects.FirstOrDefault(p => p.Key == head.ToUpperInvariant());
            if (project is null) continue;

            var id = project.Id;
            var union = NumberRanges(issues.Where(i => i.ProjectId == id), GoToQuery.Ranges(tail), take, projects: 1);
            if (union is not null) found.AddRange(await union.ToListAsync(ct));
        }

        return Ordered(found).Take(take).ToList();
    }

    /// <summary>
    /// Key rows, then, when fewer than <paramref name="take"/> of them were found,
    /// title rows for <paramref name="wanted"/> not already among them - a single
    /// word may be a key prefix and the start of a title word both.
    /// </summary>
    private async Task<List<Row>> ByKeyThenTitleAsync(
        IQueryable<EfHatchIssue> issues, string wanted, int take, CancellationToken ct)
    {
        var keyRows = await ByKeyAsync(issues, wanted, take, ct);
        if (keyRows.Count >= take) return keyRows;

        var tsquery = SearchQuery.ToTsQuery(wanted);
        if (tsquery is null) return keyRows;

        var listed = keyRows.Select(r => r.Id).ToHashSet();
        var titleRows = await ByTitleAsync(issues, tsquery, take + keyRows.Count, ct);

        return [.. keyRows, .. titleRows.Where(r => !listed.Contains(r.Id)).Take(take - keyRows.Count)];
    }

    /// <summary>
    /// Issues whose title matches <paramref name="tsquery"/>, most recently active
    /// first. A sort over every match of a common word would mean sorting all of them;
    /// <c>ORDER BY "ActivityAt" DESC, "Id" DESC LIMIT n</c> lets Postgres walk the
    /// activity index for a common word and use the <see cref="EfHatchIssueSearch.TitleVector"/> GIN
    /// index for a rare one, the planner's own choice either way. Matched against
    /// <see cref="EfHatchIssueSearch.TitleVector"/> rather than
    /// <see cref="EfHatchIssueSearch.SearchVector"/> weighted to the title: a weight
    /// check rereads every candidate row from the table, which measured over
    /// 200ms at a million rows for a word whose matches are not spread evenly
    /// through the id order this sorts by - see the pull request for the EXPLAIN.
    /// </summary>
    private static async Task<List<Row>> ByTitleAsync(
        IQueryable<EfHatchIssue> issues, string tsquery, int take, CancellationToken ct) =>
        await TitleRows(issues, tsquery, take).ToListAsync(ct);

    private static IQueryable<Row> TitleRows(IQueryable<EfHatchIssue> issues, string tsquery, int take) =>
        Read(issues.Where(i => i.Search!.TitleVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery))))
            .OrderByDescending(r => r.ActivityAt).ThenByDescending(r => r.Id)
            .Take(take);

    /// <summary>The SQL for a title match, as the database is asked it.</summary>
    public static string TitleQueryString(IQueryable<EfHatchIssue> issues, string tsquery, int take) =>
        TitleRows(issues, tsquery, take).ToQueryString();

    /// <summary>
    /// The issues <paramref name="wanted"/> names whole - <c>ha4</c> is HA-4, and
    /// <c>ha34</c> is HA-34 and HA3-4 - that are not in a project of
    /// <paramref name="projectIds"/>, marked out of scope.
    /// </summary>
    private async Task<List<Row>> OutOfScopeAsync(string wanted, List<int> projectIds, CancellationToken ct)
    {
        var wholes = GoToQuery.Splits(wanted)
            .Select(s => (Head: s.Head.ToUpperInvariant(), Parsed: int.TryParse(s.Tail, out var n) ? n : 0))
            .Where(s => s.Parsed > 0)
            .ToList();

        var found = new List<Row>();
        foreach (var (head, number) in wholes)
        {
            var hit = await Read(db.Issues.AsNoTracking()
                    .Where(i => !projectIds.Contains(i.ProjectId) && i.Project!.Key == head && i.Number == number))
                .FirstOrDefaultAsync(ct);

            if (hit is not null) found.Add(hit with { OutOfScope = true });
        }

        return Ordered(found).ToList();
    }

    /// <summary>
    /// The issues <paramref name="wanted"/> names whole among <paramref name="issues"/> - the same reading as
    /// <see cref="OutOfScopeAsync"/>, for the scope the caller narrowed to. At most a few: one per way the word splits.
    /// </summary>
    private static async Task<List<Row>> WholeKeyAsync(
        IQueryable<EfHatchIssue> issues, string wanted, CancellationToken ct)
    {
        var found = new List<Row>();
        foreach (var (head, tail) in GoToQuery.Splits(wanted))
        {
            if (!int.TryParse(tail, out var number) || number <= 0) continue;

            var key = head.ToUpperInvariant();
            var hit = await Read(issues.Where(i => i.Project!.Key == key && i.Number == number))
                .FirstOrDefaultAsync(ct);
            if (hit is not null) found.Add(hit);
        }

        return Ordered(found).ToList();
    }

    /// <summary>Most recently active first; the same instant, the newest id.</summary>
    private static IEnumerable<Row> Ordered(IEnumerable<Row> rows) =>
        rows.OrderByDescending(r => r.ActivityAt).ThenByDescending(r => r.Id);

    /// <summary>What a row needs from the issue, its project and its column, in one join.</summary>
    private static IQueryable<Row> Read(IQueryable<EfHatchIssue> issues) =>
        issues.Select(i => new Row
        {
            Id = i.Id,
            ProjectKey = i.Project!.Key,
            Number = i.Number,
            Type = i.Type,
            Title = i.Title,
            StatusId = i.StatusId,
            StatusName = i.Status!.Name,
            StatusColor = i.Status.Color,
            ActivityAt = i.ActivityAt,
        });

    /// <summary>The first rows, in the order every reading of a query is: most recently active, then newest id.</summary>
    private static IQueryable<Row> First(IQueryable<Row> rows, int take) =>
        rows.OrderByDescending(r => r.ActivityAt).ThenByDescending(r => r.Id).Take(take);

    /// <remarks>Set by member, not by constructor: EF orders a set of these by a member only when it can see how each was built.</remarks>
    private sealed record Row
    {
        public required long Id { get; init; }
        public required string ProjectKey { get; init; }
        public required int Number { get; init; }
        public required string Type { get; init; }
        public required string Title { get; init; }
        public required int StatusId { get; init; }
        public required string StatusName { get; init; }
        public required string StatusColor { get; init; }
        public required DateTimeOffset ActivityAt { get; init; }
        public bool OutOfScope { get; init; }

        public GoToRowDto ToDto() =>
            new(IssueKey.Format(ProjectKey, Number), ProjectKey, Number, Type, Title, OutOfScope,
                StatusId, StatusName, StatusColor, ActivityAt);
    }
}
