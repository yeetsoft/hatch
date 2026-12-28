using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rules of a saved view of the Steer list: its name, the query string it holds, and the choice of which view the
/// list opens with. A view holds nothing <c>GET /api/readiness/areas</c> would refuse, since its values are checked by
/// that read's own <see cref="ReadinessAreaRows.Refusal"/>.
/// </summary>
internal static partial class ReadinessViewQuery
{
    /// <summary>The most characters a name holds, once trimmed.</summary>
    internal const int MostName = 60;

    /// <summary>The most characters a query holds, once normalised.</summary>
    internal const int MostQuery = 2000;

    /// <summary>The most views one person keeps.</summary>
    internal const int MostViews = 50;

    /// <summary>The keys a view holds, in the order it is stored. It holds no page and no scope.</summary>
    private static readonly string[] Keys = ["filter", "used", "search", "order", "desc"];

    /// <summary>The sentence refusing an already trimmed name, or null where it is good.</summary>
    internal static string? NameRefusal(string name)
    {
        if (name.Length is < 1 or > MostName) return $"a view's name is from 1 to {MostName} characters";
        if (name.Any(char.IsControl)) return "a view's name holds no line breaks or control characters";

        return null;
    }

    /// <summary>
    /// The query as a view stores it: keys in <see cref="Keys"/>' order, filters and order lower-cased, filters sorted
    /// and said once, no empty value, and <c>desc</c> only where it is true. Or the sentence refusing it.
    /// </summary>
    internal static (string Query, string? Refusal) Normalise(string? query)
    {
        var given = Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (var (key, values) in QueryHelpers.ParseQuery(query ?? ""))
        {
            if (!given.TryGetValue(key, out var held))
                return Refused($"a view cannot hold '{key}'; it holds only: {string.Join(", ", Keys)}");

            held.AddRange(values.Select(v => v?.Trim() ?? "").Where(v => v.Length > 0));
        }

        foreach (var key in Keys.Skip(1))
            if (given[key].Count > 1)
                return Refused($"a view holds one {key}, not {given[key].Count}");

        if (given.Values.SelectMany(v => v).Any(v => v.Any(char.IsControl)))
            return Refused("a view's query holds no line breaks or control characters");

        var filters = given["filter"].Select(f => f.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).ToList();
        var used = given["used"].SingleOrDefault();
        var search = given["search"].SingleOrDefault();
        var order = given["order"].SingleOrDefault()?.ToLowerInvariant();

        var desc = false;
        if (given["desc"].SingleOrDefault() is { } word && !bool.TryParse(word, out desc))
            return Refused($"desc '{word}' is not one of: true, false");

        // The page is not held, so the read's own first page stands in for it.
        if (ReadinessAreaRows.Refusal(filters, used, order, 0, ReadinessAreaRows.DefaultPerPage) is { } refusal)
            return Refused(refusal);

        var parts = filters.Select(f => ("filter", f)).ToList();
        if (used is not null) parts.Add(("used", used));
        if (search is not null) parts.Add(("search", search));
        if (order is not null) parts.Add(("order", order));
        if (desc) parts.Add(("desc", "true"));

        var normalised = string.Join('&', parts.Select(p => $"{p.Item1}={Uri.EscapeDataString(p.Item2)}"));

        return normalised.Length > MostQuery
            ? Refused($"a view's query is at most {MostQuery} characters")
            : (normalised, null);
    }

    /// <summary>
    /// The sentence refusing a choice that is neither <c>saved:&lt;id&gt;</c> nor <c>built:&lt;slug&gt;</c>, or null. The
    /// built-in views are code in the web app, so only a slug's shape is checked; whose a saved one is, the caller checks.
    /// </summary>
    internal static string? OpensRefusal(string open) =>
        Built().IsMatch(open) || SavedId(open) is not null
            ? null
            : "the list opens with saved:<id>, built:<slug> or null";

    /// <summary>The id a <c>saved:&lt;id&gt;</c> choice names, or null where it is not one.</summary>
    internal static Guid? SavedId(string open) =>
        open.StartsWith("saved:", StringComparison.Ordinal) && Guid.TryParseExact(open["saved:".Length..], "D", out var id)
            ? id
            : null;

    /// <summary>The choice that names a saved view, as it is stored.</summary>
    internal static string Saved(Guid id) => $"saved:{id}";

    private static (string, string?) Refused(string sentence) => ("", sentence);

    [GeneratedRegex(@"^built:[a-z-]{1,40}\z")]
    private static partial Regex Built();
}
