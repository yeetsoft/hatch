using System.Text;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The progress report as a file: assembles the <see cref="PrintedReport"/> from a read of
/// <c>GET /api/ambitions/report</c>, names it and prints it. It reads no tickets itself, so
/// whoever has the read - the route, or a scheduled post with no request - prints exactly what the
/// page would show for it.
/// </summary>
public sealed class ReportPdf(HatchContext db, IReportPrinter printer)
{
    private const string Client = "client";
    private const string Team = "team";

    /// <summary>Whether a reader is the one asked for: <c>client</c> or <c>team</c> in any case, <c>client</c> where nothing is asked.</summary>
    public static bool TryReader(string? written, out string reader)
    {
        reader = Client;
        if (written is null) return true;

        foreach (var known in new[] { Client, Team })
            if (string.Equals(written, known, StringComparison.OrdinalIgnoreCase))
            {
                reader = known;
                return true;
            }

        return false;
    }

    /// <summary>
    /// What the print view draws from. The projects are read through the caller's own scope, so one the
    /// caller cannot see is not in them, nor in the logos; the rows and the notes are the read's.
    /// </summary>
    public async Task<PrintedReport> AssembleAsync(AmbitionReportRead read, string reader, int offsetMinutes, CancellationToken ct)
    {
        var chosen = read.ProjectIds;
        var projects = await db.Projects.AsNoTracking()
            .Where(p => chosen.Count == 0 || chosen.Contains(p.Id))
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name, p.Color })
            .ToListAsync(ct);

        var ids = projects.Select(p => p.Id).ToList();
        var logos = await db.ProjectLogos.AsNoTracking()
            .Where(l => ids.Contains(l.ProjectId))
            .Select(l => new { l.ProjectId, l.ContentType, l.Bytes })
            .ToDictionaryAsync(l => l.ProjectId, ct);

        var printedProjects = projects
            .Select(p => new PrintedProject(
                p.Key, p.Name, p.Color,
                logos.TryGetValue(p.Id, out var logo) ? $"data:{logo.ContentType};base64,{Convert.ToBase64String(logo.Bytes)}" : null))
            .ToList();

        var dates = read.Covering == AmbitionReportRead.Dates
            ? new PrintedDates(read.Start.ToString("O"), read.End.ToString("O"))
            : null;

        return new PrintedReport(
            read.Report,
            read.Statuses.Select(StatusesController.ToDto).ToList(),
            printedProjects,
            IsScoped: chosen.Count > 0,
            ScopeKeys: printedProjects.Select(p => p.Key).ToList(),
            read.Covering,
            dates,
            reader,
            read.Report.ReadAt.ToString("O"),
            offsetMinutes);
    }

    /// <summary>Prints it in the zone its offset comes from.</summary>
    public Task<PrintResult> RenderAsync(PrintedReport report, CancellationToken ct) =>
        printer.RenderAsync(report, OffsetZone.IdFor(report.OffsetMinutes, report.Report.ReadAt), ct);

    /// <summary>
    /// The file's name: the masthead's title words, <c>progress</c>, and the period's last day in the
    /// reader's offset. A character a file system refuses becomes a hyphen - the same set on every
    /// platform, not the one this machine's file system happens to refuse.
    /// </summary>
    public static string FileName(PrintedReport report)
    {
        var day = AmbitionProgress.DayOf(report.Report.To, report.OffsetMinutes).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var name = $"{Title(report.Projects.Select(p => p.Name).ToList(), report.IsScoped)} progress {day}.pdf";

        var clean = new StringBuilder(name.Length);
        foreach (var c in name)
            clean.Append(c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? '-' : c);

        return clean.ToString();
    }

    /// <summary>The masthead's title words: <c>reportTitle</c> in the app's <c>lib/ambitionReport.ts</c>.</summary>
    private static string Title(IReadOnlyList<string> names, bool isScoped)
    {
        if (names.Count == 1) return names[0];
        if (!isScoped || names.Count == 0) return "Every project";

        return $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
    }
}
