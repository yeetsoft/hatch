using System.Text.Json.Serialization;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// What the print view of the progress report draws from: the C# twin of the
/// hatch app's <c>PrintedReport</c> (<c>lib/printedReport.ts</c>), and spelt the
/// same, so a field renamed there is renamed here. It is handed to the page as
/// <c>window.__hatchReport</c> before the page's own script runs.
/// </summary>
/// <param name="Report"><c>GET /api/ambitions/report</c>'s answer, as it came.</param>
/// <param name="Statuses"><c>GET /api/statuses</c>'s answer: the columns say where each open epic stands.</param>
/// <param name="Projects">The scope's projects in order: every project where no scope is chosen.</param>
/// <param name="IsScoped">Whether the reader chose some projects.</param>
/// <param name="ScopeKeys">The keys of the projects chosen.</param>
/// <param name="Covering">The period, as the app spells it: <c>2w</c>, <c>4w</c>, <c>start</c> or <c>dates</c>. A string, as the app reads it.</param>
/// <param name="Dates">The two instants the period is named by, where <paramref name="Covering"/> is <c>dates</c>; null otherwise.</param>
/// <param name="Reader">Who reads it: <c>client</c> or <c>team</c>.</param>
/// <param name="Written">The instant the report is written at, ISO 8601: Report mode's <c>now</c>.</param>
/// <param name="OffsetMinutes">The reader's offset from UTC in minutes, east positive.</param>
/// <param name="Images">
/// The pictures a release note in the report names, by the id its address carries, read by the server for
/// this render. It never reaches the page as data (it is not in the JSON): the print sandbox answers the
/// page's request for <c>/api/images/&lt;id&gt;</c> from it, so the page makes no request of its own that
/// the network or a credential answers. Null where there are none.
/// </param>
public record PrintedReport(
    AmbitionReportDto Report,
    IReadOnlyList<StatusDto> Statuses,
    IReadOnlyList<PrintedProject> Projects,
    bool IsScoped,
    IReadOnlyList<string> ScopeKeys,
    string Covering,
    PrintedDates? Dates,
    string Reader,
    string Written,
    int OffsetMinutes,
    [property: JsonIgnore] IReadOnlyDictionary<Guid, PrintedImage>? Images = null);

/// <summary>A picture the print sandbox answers a request with.</summary>
/// <param name="ContentType">What the upload was accepted as: one of the image types <c>/api/images</c> serves.</param>
/// <param name="Bytes">The file exactly as it was stored.</param>
public record PrintedImage(string ContentType, byte[] Bytes);

/// <summary>One of the scope's projects, as the masthead and the notes name it.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Name">Its name.</param>
/// <param name="Color">Its colour, or null.</param>
/// <param name="Logo">What the logo's <c>img</c> reads: a data URL, since the page may fetch nothing, or null for a project with none.</param>
public record PrintedProject(string Key, string Name, string? Color, string? Logo);

/// <summary>The instants a <c>dates</c> period runs between, ISO 8601.</summary>
public record PrintedDates(string From, string To);
