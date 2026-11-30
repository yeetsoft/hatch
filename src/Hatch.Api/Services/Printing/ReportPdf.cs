using System.Text;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The progress report as a file: assembles the <see cref="PrintedReport"/> from a read of
/// <c>GET /api/ambitions/report</c>, names it and prints it. The route hands it the caller's read;
/// a scheduled post, with no request, names its projects to <see cref="ForProjectsAsync"/>, which
/// makes the same read. Either way the file holds exactly what the page would show for it.
/// </summary>
public sealed class ReportPdf(
    HatchContext db, IReportPrinter printer, DbContextOptions<HatchContext> options, IActorDirectory actors, TimeProvider time)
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

    /// <summary>The sentence for a list that names no project: an empty one never means every project here.</summary>
    public const string NoProjectSentence = "The report was not printed: it names no project.";

    /// <summary>
    /// The file for these projects, with no request and nobody signed in: what Report mode shows an
    /// administrator whose scope is exactly those projects, under the name <c>Download PDF</c> gives
    /// it. It never throws for a file it cannot make; it answers one sentence saying why.
    /// </summary>
    /// <param name="projectIds">The projects the file is about. An id naming no project is left out.</param>
    /// <param name="from">The first instant of the period, kept to the tick.</param>
    /// <param name="to">The last instant of the period, and the one the figures are read at.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, between -1440 and 1440. It decides every day in the file and in its name.</param>
    /// <param name="written"><c>client</c> or <c>team</c>, in any case: who the report is written for.</param>
    /// <param name="ct">Cancels the read and the print.</param>
    /// <remarks>
    /// The read goes through a context of its own, bounded to those projects, because a job's context
    /// reads every project: an epic filed elsewhere under one of their ambitions would reach the file.
    /// The scope of whoever calls is not changed.
    /// </remarks>
    public async Task<ReportFile> ForProjectsAsync(
        IReadOnlyList<int> projectIds, DateTimeOffset from, DateTimeOffset to, int offsetMinutes, string written, CancellationToken ct)
    {
        if (!TryReader(written, out var reader)) return ReportFile.Failed(ReaderRefusal(written));
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal) return ReportFile.Failed(offsetRefusal);
        if (from > to) return ReportFile.Failed(RangeBounds.EndsBeforeItBegins);

        var scope = new RequestScope { Current = new VisibleProjects(false, projectIds.ToHashSet()) };
        await using var bounded = new HatchContext(options, scope);

        var ids = await bounded.Projects.AsNoTracking().Select(p => p.Id).ToListAsync(ct);
        if (ids.Count == 0) return ReportFile.Failed(NoProjectSentence);

        // In UTC, since Postgres takes no other offset. The instant is the same one.
        var read = await new AmbitionReads(bounded, actors, time).ReportBetweenAsync(
            ids, from.ToUniversalTime(), to.ToUniversalTime(), AmbitionReportRead.Dates, offsetMinutes, time.GetUtcNow(), ct);

        var report = await AssembleAsync(bounded, read, reader, offsetMinutes, ct);
        var printed = await RenderAsync(report, ct);

        return printed.Printed ? ReportFile.Of(printed.Pdf!, FileName(report)) : ReportFile.Failed(printed.Sentence!);
    }

    /// <summary>The sentence refusing a wording that <see cref="TryReader"/> does not take.</summary>
    public static string ReaderRefusal(string? written) => $"written is client or team - not \"{written}\"";

    /// <summary>
    /// What the print view draws from. The projects are read through the caller's own scope, so one the
    /// caller cannot see is not in them, nor in the logos; the rows and the notes are the read's.
    /// </summary>
    public Task<PrintedReport> AssembleAsync(AmbitionReportRead read, string reader, int offsetMinutes, CancellationToken ct) =>
        AssembleAsync(db, read, reader, offsetMinutes, ct);

    private static async Task<PrintedReport> AssembleAsync(
        HatchContext db, AmbitionReportRead read, string reader, int offsetMinutes, CancellationToken ct)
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

        // Through the same context that read the report, so its scope decides which pictures are seen.
        var images = await PrintedImages.ReadAsync(db, PrintedImages.NamedIn(read.Report), ct);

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
            offsetMinutes,
            Images: images);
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
