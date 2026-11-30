using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The pictures the print view draws: those a release note in the report names, read by the server
/// for this render. The page's browser may fetch nothing, so the sandbox answers its request for each
/// from these bytes (<see cref="PrintSandbox"/>). A team note is plain text and has no picture, so only
/// release notes are scanned: they are the only markdown the page draws.
/// </summary>
internal static partial class PrintedImages
{
    [GeneratedRegex(
        "/api/images/(?<id>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ImageAddress();

    /// <summary>
    /// The ids of the images the report's landed epics and stories name in their release notes, once
    /// each. An address with a host (<c>https://host/api/images/&lt;id&gt;</c>) is not this server's,
    /// so it names nothing.
    /// </summary>
    public static IReadOnlyList<Guid> NamedIn(AmbitionReportDto report)
    {
        var found = new List<Guid>();

        foreach (var note in ReleaseNotes(report))
            foreach (Match match in ImageAddress().Matches(note))
                if (!HasHost(note, match) && Guid.TryParse(match.Groups["id"].Value, out var id) && !found.Contains(id))
                    found.Add(id);

        return found;
    }

    private static IEnumerable<string> ReleaseNotes(AmbitionReportDto report) =>
        report.Ambitions
            .SelectMany(row => row.Progress.Period.Epics.Select(e => e.ReleaseNote)
                .Concat(row.Progress.Period.Stories.Select(s => s.ReleaseNote)))
            .OfType<string>();

    /// <summary>
    /// Whether the path is the tail of an address that has a host: what stands before it is part of
    /// an address, not the open parenthesis, quote, space or start of text a path follows.
    /// </summary>
    private static bool HasHost(string note, Match match)
    {
        if (match.Index == 0) return false;

        var before = note[match.Index - 1];
        return !(before is '(' or '"' or '\'' or '<' or '=' || char.IsWhiteSpace(before));
    }

    /// <summary>
    /// The stored images among <paramref name="ids"/>, through <paramref name="db"/>: the scope of that
    /// context decides which the reader may see, so one outside it is simply absent. A file that is not
    /// an image is absent too, as <c>/api/images</c> would answer it.
    /// </summary>
    public static async Task<Dictionary<Guid, PrintedImage>> ReadAsync(
        HatchContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];

        var found = await db.Attachments.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && ImagesController.ImageContentTypes.Contains(a.ContentType))
            .Select(a => new { a.Id, a.ContentType, a.Bytes })
            .ToListAsync(ct);

        return found.ToDictionary(a => a.Id, a => new PrintedImage(a.ContentType, a.Bytes));
    }
}
