using System.Linq.Expressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Go to: the issues a typed number, key, whole key or title words name, the
/// first few, quickly on a board of a million issues.
/// </summary>
/// <remarks>
/// What a query means is <see cref="GoToQuery"/>'s, which follows the console's
/// own rule. The caller's project scope applies through <see cref="HatchContext"/>'s
/// query filters, as it does on every read.
///
/// A match is looked for first among the newest <see cref="RecentRows"/> issues
/// (<see cref="RecentAsync"/>), which answers most lookups whatever the size of
/// the board. When that holds too few, an exact read over the whole scope answers,
/// shaped for what the window could not: rare, old, or in a quiet project.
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
    /// - the numbers of it each project has handed out - is cheap to read and sort whole, so it is.
    /// </summary>
    private const int BoundedRows = 20_000;

    /// <summary>How many of the newest issues are searched before the exact read. Tests set it small.</summary>
    public int RecentRows { get; init; } = 5_000;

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

        // The projects this lookup can reach: the caller's scope, narrowed to what they asked for. Projects are few,
        // and read through the scope filter; nothing below walks one that is not here.
        var reach = await db.Projects.AsNoTracking()
            .Select(p => new Reached(p.Id, p.Key, p.NextIssueNumber))
            .ToListAsync(ct);
        if (projectIds.Count > 0) reach = [.. reach.Where(p => projectIds.Contains(p.Id))];

        var rows = reach.Count == 0 ? [] : query switch
        {
            GoToQuery.Number number => await ByNumberAsync(inScope, reach, number.Digits, take, ct),
            GoToQuery.Key key => await ByKeyThenTitleAsync(inScope, reach, key.Wanted, take, ct),
            GoToQuery.Words words => await ByTitleAsync(inScope, reach, SearchQuery.ToTsQuery(words.Typed)!, take, ct),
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
    /// The first <paramref name="take"/> of what matches among the newest <see cref="RecentRows"/> issues, or null when
    /// they hold fewer than that and only an exact read can say what comes next. Everything outside the window is
    /// less recently active than everything in it, so a full page from the window is the answer.
    /// </summary>
    /// <remarks>
    /// The window is read without the query filters: the scope filter joins <c>Projects</c>, which makes Postgres
    /// gather and sort a whole small project before it takes the newest. So it yields ids only, as candidates, and
    /// those are read back through <paramref name="inScope"/>, which applies every filter. Nothing is listed or
    /// counted from the window itself. The title vector is joined here, inside the window: reached through
    /// <see cref="EfHatchIssue.Search"/>, EF joins it outside, and Postgres builds every match first.
    /// </remarks>
    private async Task<List<Row>?> RecentAsync(
        IQueryable<EfHatchIssue> inScope, IReadOnlyList<Reached> reach,
        Expression<Func<Candidate, bool>> match, int take, CancellationToken ct)
    {
        var reached = reach.Select(p => p.Id).ToList();
        var issues = db.Issues.AsNoTracking().IgnoreQueryFilters();
        if (reached.Count == 1) issues = OfOne(issues, reached[0]);

        var candidates = issues.Join(
            db.Set<EfHatchIssueSearch>(), i => i.Id, s => s.Id,
            (i, s) => new Candidate
            {
                Id = i.Id,
                ProjectId = i.ProjectId,
                Number = i.Number,
                ActivityAt = i.ActivityAt,
                TitleVector = s.TitleVector,
            });

        // One project is ordered the way OfOne says; several are one walk of the board's own activity index.
        var newest = reached.Count == 1
            ? candidates.OrderBy(c => c.ProjectId).ThenByDescending(c => c.ActivityAt).ThenByDescending(c => c.Id)
            : candidates.OrderByDescending(c => c.ActivityAt).ThenByDescending(c => c.Id);

        var ids = await newest.Take(RecentRows)
            .Where(c => reached.Contains(c.ProjectId))
            .Where(match)
            .OrderByDescending(c => c.ActivityAt).ThenByDescending(c => c.Id)
            .Take(take)
            .Select(c => c.Id)
            .ToListAsync(ct);
        if (ids.Count < take) return null;

        var rows = await Read(inScope.Where(i => ids.Contains(i.Id))).ToListAsync(ct);
        return rows.Count < take ? null : [.. Ordered(rows)];
    }

    /// <summary>
    /// One project's issues, for a read ordered by project, then activity, then id, which the
    /// (ProjectId, ActivityAt, Id) index answers. Written as a range on purpose: with <c>==</c>, Postgres knows
    /// <c>ProjectId</c> is one value, drops it from the sort, walks the board-wide activity index instead and reads
    /// the whole board for a project nobody has touched lately.
    /// </summary>
    private static IQueryable<EfHatchIssue> OfOne(IQueryable<EfHatchIssue> issues, int projectId) =>
        issues.Where(i => i.ProjectId >= projectId && i.ProjectId <= projectId);

    /// <summary>The first rows of one project's read, from <see cref="OfOne"/>: the same order as <see cref="First"/>.</summary>
    private static IQueryable<Row> FirstOfOne(IQueryable<Row> rows, int take) =>
        rows.OrderBy(r => r.ProjectId).ThenByDescending(r => r.ActivityAt).ThenByDescending(r => r.Id).Take(take);

    /// <summary>
    /// Issues of <paramref name="reach"/> whose number starts with <paramref name="digits"/>, most recently active
    /// first, at most <paramref name="take"/>.
    /// </summary>
    /// <remarks>
    /// Ranges that can hold few rows are read whole. Otherwise the window is tried, and only when it is short are the
    /// ranges read: one per digit length, each with its own limit, joined with UNION ALL. A single OR over the ranges
    /// would let Postgres walk the number index from the first number to the last one wanted: for 99999 that is every
    /// number between. Each branch keeps its own first rows by activity, and the join keeps the first rows of those,
    /// so the order holds across the ranges.
    /// </remarks>
    private async Task<List<Row>> ByNumberAsync(
        IQueryable<EfHatchIssue> inScope, IReadOnlyList<Reached> reach, string digits, int take, CancellationToken ct)
    {
        var ranges = GoToQuery.Ranges(digits);
        if (ranges.Count == 0) return [];

        var nextNumbers = reach.Select(p => p.NextIssueNumber).ToList();
        if (ranges.Sum(r => Holds(r.Lo, r.Hi, nextNumbers)) > BoundedRows)
        {
            var prefix = digits + "%";
            var recent = await RecentAsync(
                inScope, reach, c => EF.Functions.Like(c.Number.ToString(), prefix), take, ct);
            if (recent is not null) return recent;
        }

        int? only = reach.Count == 1 ? reach[0].Id : null;
        return await NumberRanges(inScope, ranges, take, nextNumbers, only)!.ToListAsync(ct);
    }

    /// <summary>
    /// The most issues a range of numbers can hold across the projects with these next numbers: a project holds one
    /// issue of each number it has handed out, and none past it.
    /// </summary>
    private static long Holds(int lo, int hi, IReadOnlyList<int> nextNumbers) =>
        nextNumbers.Sum(next => Math.Max(0L, Math.Min(hi, next - 1L) - lo + 1));

    /// <param name="nextNumbers">The next issue number of each project the read runs across. See <see cref="BoundedRows"/>.</param>
    /// <param name="only">The one project the read is for, or null to read what <paramref name="issues"/> already holds.</param>
    private static IQueryable<Row>? NumberRanges(
        IQueryable<EfHatchIssue> issues, IReadOnlyList<(int Lo, int Hi)> ranges, int take,
        IReadOnlyList<int> nextNumbers, int? only)
    {
        IQueryable<Row>? union = null;
        foreach (var (lo, hi) in ranges)
        {
            IQueryable<Row> branch;
            if (Holds(lo, hi, nextNumbers) <= BoundedRows)
            {
                // Taking by number first is what makes the subquery one the planner cannot fold into the activity
                // sort. It cuts nothing: the range cannot hold more than the bound.
                var held = only is { } id ? issues.Where(i => i.ProjectId == id) : issues;
                branch = First(
                    Read(held.Where(i => i.Number >= lo && i.Number <= hi)).OrderBy(r => r.Number).Take(BoundedRows),
                    take);
            }
            else if (only is { } id)
            {
                branch = FirstOfOne(Read(OfOne(issues, id).Where(i => i.Number >= lo && i.Number <= hi)), take);
            }
            else
            {
                branch = First(Read(issues.Where(i => i.Number >= lo && i.Number <= hi)), take);
            }

            union = union is null ? branch : union.Concat(branch);
        }

        return union is null || ranges.Count == 1 ? union : First(union, take);
    }

    /// <summary>
    /// The SQL for a number prefix read by its ranges across projects with these next numbers, as the database is
    /// asked it.
    /// </summary>
    public static string NumberQueryString(
        IQueryable<EfHatchIssue> issues, string digits, int take, IReadOnlyList<int> nextNumbers) =>
        NumberRanges(issues, GoToQuery.Ranges(digits), take, nextNumbers, only: null)?.ToQueryString() ?? "";

    /// <summary>
    /// Issues of the projects whose key starts with <paramref name="wanted"/>, and of a
    /// project named by the head of a split, in the range its tail is a number prefix of.
    /// The two kinds cannot overlap: the first reads projects whose key is at least as
    /// long as the word, the second projects whose key is shorter.
    /// </summary>
    private async Task<List<Row>> ByKeyAsync(
        IQueryable<EfHatchIssue> issues, IReadOnlyList<Reached> reach, string wanted, int take, CancellationToken ct)
    {
        var upper = wanted.ToUpperInvariant();
        var found = new List<Row>();

        // One read per project, each the first of its own, so that a quiet project costs no more than a busy one.
        IQueryable<Row>? byPrefix = null;
        foreach (var project in reach.Where(p => p.Key.StartsWith(upper, StringComparison.Ordinal)))
        {
            var branch = FirstOfOne(Read(OfOne(issues, project.Id)), take);
            byPrefix = byPrefix is null ? branch : byPrefix.Concat(branch);
        }

        if (byPrefix is not null) found.AddRange(await First(byPrefix, take).ToListAsync(ct));

        foreach (var (head, tail) in GoToQuery.Splits(wanted))
        {
            var project = reach.FirstOrDefault(p => p.Key == head.ToUpperInvariant());
            if (project is null) continue;

            found.AddRange(await ByNumberAsync(issues, [project], tail, take, ct));
        }

        return Ordered(found).Take(take).ToList();
    }

    /// <summary>
    /// Key rows, then, when fewer than <paramref name="take"/> of them were found,
    /// title rows for <paramref name="wanted"/> not already among them - a single
    /// word may be a key prefix and the start of a title word both.
    /// </summary>
    private async Task<List<Row>> ByKeyThenTitleAsync(
        IQueryable<EfHatchIssue> issues, IReadOnlyList<Reached> reach, string wanted, int take, CancellationToken ct)
    {
        var keyRows = await ByKeyAsync(issues, reach, wanted, take, ct);
        if (keyRows.Count >= take) return keyRows;

        var tsquery = SearchQuery.ToTsQuery(wanted);
        if (tsquery is null) return keyRows;

        var listed = keyRows.Select(r => r.Id).ToHashSet();
        var titleRows = await ByTitleAsync(issues, reach, tsquery, take + keyRows.Count, ct);

        return [.. keyRows, .. titleRows.Where(r => !listed.Contains(r.Id)).Take(take - keyRows.Count)];
    }

    /// <summary>
    /// Issues whose title matches <paramref name="tsquery"/>, most recently active
    /// first: from the window when the word is common among the newest, else by
    /// the exact read, <see cref="TitleRows"/>. Matched against
    /// <see cref="EfHatchIssueSearch.TitleVector"/> rather than
    /// <see cref="EfHatchIssueSearch.SearchVector"/> weighted to the title: a weight
    /// check rereads every candidate row from the table, which measured over
    /// 200ms at a million rows for a word whose matches are not spread evenly
    /// through the id order this sorts by.
    /// </summary>
    private async Task<List<Row>> ByTitleAsync(
        IQueryable<EfHatchIssue> issues, IReadOnlyList<Reached> reach, string tsquery, int take, CancellationToken ct) =>
        await RecentAsync(
            issues, reach, c => c.TitleVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)), take, ct)
        ?? await TitleRows(issues, tsquery, take).ToListAsync(ct);

    /// <summary>
    /// Every match, then the first of them. The <c>Skip(0)</c> sends an <c>OFFSET</c>, which keeps Postgres from
    /// folding the match into the sort: folded, it walks the activity index past the whole board for a word few
    /// titles hold. Fenced, the <see cref="EfHatchIssueSearch.TitleVector"/> GIN index finds the matches.
    /// </summary>
    private static IQueryable<Row> TitleRows(IQueryable<EfHatchIssue> issues, string tsquery, int take) =>
        First(
            Read(issues.Where(i => i.Search!.TitleVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                .Skip(0)),
            take);

    /// <summary>The SQL for the exact title match, as the database is asked it.</summary>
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
            ProjectId = i.ProjectId,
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

    /// <summary>A project a lookup can reach.</summary>
    private sealed record Reached(int Id, string Key, int NextIssueNumber);

    /// <summary>What the window is matched and ordered on.</summary>
    private sealed class Candidate
    {
        public long Id { get; init; }
        public int ProjectId { get; init; }
        public int Number { get; init; }
        public DateTimeOffset ActivityAt { get; init; }
        public NpgsqlTsVector TitleVector { get; init; } = null!;
    }

    /// <remarks>Set by member, not by constructor: EF orders a set of these by a member only when it can see how each was built.</remarks>
    private sealed record Row
    {
        public required long Id { get; init; }
        public required int ProjectId { get; init; }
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
