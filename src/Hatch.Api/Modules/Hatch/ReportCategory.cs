using System.Linq.Expressions;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a report's <c>category</c> filter means, said once for every report that takes one: how a
/// name is read, and what category a ticket counts as.
/// </summary>
/// <remarks>
/// A ticket counts as its own category, or as <see cref="Categories.Bug"/> where it has none and
/// is of the bug type. Nothing walks up the tree: a task filed before categories existed reads
/// none, even under a bug. The category is today's, not the one the ticket had when its work ran.
/// </remarks>
internal static class ReportCategory
{
    /// <summary>
    /// A name to a category, or the sentence <see cref="Categories.Unknown"/> gives. A name left out
    /// (null) is no filter. A blank one is refused, unless <paramref name="blankIsLeftOut"/> - the
    /// consumption routes read a blank as left out, as they do a blank type, and trim it first.
    /// </summary>
    internal static (int? Category, string? Refusal) Parse(string? name, bool blankIsLeftOut = false)
    {
        if (name is null) return (null, null);

        if (blankIsLeftOut)
        {
            name = name.Trim();
            if (name.Length == 0) return (null, null);
        }

        return Categories.TryParse(name, out var category) ? (category, null) : (null, Categories.Unknown(name));
    }

    /// <summary>The category a ticket counts as: its own, or bug where it has none and is of the bug type.</summary>
    internal static int Of(int category, string type) =>
        category != Categories.None ? category : type == "bug" ? Categories.Bug : Categories.None;

    /// <summary>Whether a ticket with this category and type counts as <paramref name="asked"/>.</summary>
    internal static bool Counts(int category, string type, int asked) => Of(category, type) == asked;

    /// <summary>
    /// <see cref="Counts"/> for a query: the tickets that count as <paramref name="asked"/>. A work log
    /// row or an event reaches it through a subquery on the issue's id.
    /// </summary>
    internal static Expression<Func<EfHatchIssue, bool>> Matches(int asked) => asked switch
    {
        Categories.Bug => i => i.Category == Categories.Bug || (i.Category == Categories.None && i.Type == "bug"),
        Categories.Feature => i => i.Category == Categories.Feature,
        _ => i => i.Category == Categories.None && i.Type != "bug",
    };
}
