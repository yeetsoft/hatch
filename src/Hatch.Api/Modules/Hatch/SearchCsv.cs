using System.Globalization;
using System.Text;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The issues a search matched, as a CSV body - the spreadsheet-facing sibling of
/// <c>GET /api/search</c>.
///
/// Pure, the way <see cref="ConsumptionCsv"/> is: no database, no clock, no BOM.
/// The controller resolves names and flags into a <see cref="Row"/>; a byte-order
/// mark is a byte concern it adds, while this returns a string a test reads directly.
/// </summary>
public static class SearchCsv
{
    /// <summary>The fourteen columns, in the order every row lists them.</summary>
    public static readonly string[] Header =
    [
        "key", "type", "title", "status", "project", "created", "closed", "matched",
        "parentKey", "assignee", "priority", "ready", "due", "updated",
    ];

    /// <summary>One hit, every name already resolved.</summary>
    /// <param name="Matched">The hit's flags joined by a space; empty when nothing was typed.</param>
    /// <param name="Assignee">The name the card shows; empty for nobody.</param>
    public sealed record Row(
        string Key,
        string Type,
        string Title,
        string Status,
        string Project,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ClosedAt,
        string Matched,
        string? ParentKey,
        string Assignee,
        string Priority,
        DateTimeOffset? ReadyAt,
        DateTimeOffset? DueAt,
        DateTimeOffset UpdatedAt);

    /// <summary>The header record, then one per row, each ending <c>\r\n</c> per RFC 4180.</summary>
    public static string Write(IReadOnlyList<Row> rows)
    {
        var text = new StringBuilder();

        text.Append(Record(Header));
        foreach (var row in rows) text.Append(Record(Fields(row)));

        return text.ToString();
    }

    private static IEnumerable<string> Fields(Row row)
    {
        yield return row.Key;
        yield return row.Type;
        yield return WorkSessionCsv.Guard(row.Title);
        yield return row.Status;
        yield return row.Project;
        yield return Instant(row.CreatedAt);
        yield return Instant(row.ClosedAt);
        yield return row.Matched;
        yield return row.ParentKey ?? "";
        yield return WorkSessionCsv.Guard(row.Assignee);
        yield return row.Priority;
        yield return Instant(row.ReadyAt);
        yield return Instant(row.DueAt);
        yield return Instant(row.UpdatedAt);
    }

    /// <summary><see cref="ConsumptionCsv"/>'s own instant format; empty where there is none.</summary>
    private static string Instant(DateTimeOffset? at) =>
        at is { } when ? when.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) : "";

    private static string Record(IEnumerable<string> fields) => string.Join(',', fields.Select(Quote)) + "\r\n";

    private static string Quote(string field) =>
        field.IndexOfAny(['"', ',', '\r', '\n']) < 0 ? field : $"\"{field.Replace("\"", "\"\"")}\"";
}
