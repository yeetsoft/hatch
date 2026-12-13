using System.Linq.Expressions;

namespace Hatch.Api.Modules.Hatch.Hql;

/// <summary>
/// One field an <c>order by</c> sorts on: what it is called, and how it adds
/// its key - or keys - to a query already ordered up to it.
/// </summary>
/// <remarks>
/// Its own list, separate from <see cref="HqlFields"/>: <c>created</c>,
/// <c>updated</c>, <c>closed</c>, <c>ready</c> and <c>due</c> are not filter
/// fields yet, and sorting by them must not wait until they are.
/// </remarks>
internal sealed class HqlSort
{
    public required string[] Names { get; init; }

    /// <summary><paramref name="first"/> is true for the first field an <c>order by</c> names, which orders the query rather than refining it.</summary>
    public required Func<IQueryable<EfHatchIssue>, bool, bool, IOrderedQueryable<EfHatchIssue>> Apply { get; init; }
}

/// <summary>The fields an <c>order by</c> may sort on: the one list.</summary>
internal static class HqlSorts
{
    public static readonly IReadOnlyList<HqlSort> All =
    [
        new()
        {
            Names = ["key"],
            Apply = (query, desc, first) =>
            {
                var ordered = By(query, first, desc, i => i.Project!.Key);
                return desc ? ordered.ThenByDescending(i => i.Number) : ordered.ThenBy(i => i.Number);
            },
        },
        new()
        {
            Names = ["created"],
            Apply = (query, desc, first) => By(query, first, desc, i => i.CreatedAt),
        },
        new()
        {
            Names = ["updated"],
            Apply = (query, desc, first) => By(query, first, desc, i => i.UpdatedAt),
        },
        new()
        {
            Names = ["closed"],
            Apply = (query, desc, first) =>
            {
                var ordered = By(query, first, false, i => i.ClosedAt == null);
                return desc ? ordered.ThenByDescending(i => i.ClosedAt) : ordered.ThenBy(i => i.ClosedAt);
            },
        },
        new()
        {
            Names = ["ready"],
            Apply = (query, desc, first) =>
            {
                var ordered = By(query, first, false, i => i.ReadyAt == null);
                return desc ? ordered.ThenByDescending(i => i.ReadyAt) : ordered.ThenBy(i => i.ReadyAt);
            },
        },
        new()
        {
            Names = ["due"],
            Apply = (query, desc, first) =>
            {
                var ordered = By(query, first, false, i => i.DueAt == null);
                return desc ? ordered.ThenByDescending(i => i.DueAt) : ordered.ThenBy(i => i.DueAt);
            },
        },
        new()
        {
            Names = ["status", "column"],
            Apply = (query, desc, first) =>
            {
                var ordered = By(query, first, desc, i => i.Status!.SortOrder);
                return desc ? ordered.ThenByDescending(i => i.StatusId) : ordered.ThenBy(i => i.StatusId);
            },
        },
    ];

    /// <summary>The field called this, in any case, or null.</summary>
    public static HqlSort? Find(string name) =>
        All.FirstOrDefault(s => s.Names.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Every name a sort field answers to, for the sentence that lists them.</summary>
    public const string Names = "key, created, updated, closed, ready, due and status (or column)";

    /// <summary>
    /// <paramref name="key"/> first, ordering the query where <paramref name="first"/>
    /// is true and refining it with a tie-break where it is false - the one
    /// generic helper every field's <c>Apply</c> is built from, so none of them
    /// boxes a key to <c>object</c>, which EF may not translate.
    /// </summary>
    private static IOrderedQueryable<EfHatchIssue> By<TKey>(
        IQueryable<EfHatchIssue> query, bool first, bool descending, Expression<Func<EfHatchIssue, TKey>> key) =>
        first
            ? descending ? query.OrderByDescending(key) : query.OrderBy(key)
            : descending ? ((IOrderedQueryable<EfHatchIssue>)query).ThenByDescending(key) : ((IOrderedQueryable<EfHatchIssue>)query).ThenBy(key);
}
