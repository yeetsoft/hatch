using System.Globalization;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The client's version of a list's report as a file: assembles the <see cref="PrintedClientReport"/>
/// from <see cref="ListReport.ReadAsync"/>'s client read, names it and prints it through Peck's own
/// print view (<c>/peck/print/client-report</c>). The route hands it the caller's own context, so the
/// file is exactly the member's own read.
/// </summary>
public sealed class ListReportPdf(HatchContext db, IReportPrinter printer, IActorDirectory actors, TimeProvider time)
{
    private const string Week = "week";
    private const string Month = "month";
    private const string Range = "range";

    /// <summary>
    /// The list's report between <paramref name="start"/> and <paramref name="end"/> (exclusive), as a
    /// file, or one sentence saying why there is none. <paramref name="includeHours"/> is whether the
    /// person chose to include the hours - the file holds none where it is false. <paramref name="period"/>
    /// is the page's own period kind (<c>week</c>, <c>month</c> or <c>range</c>), read as <c>range</c>
    /// where the days do not fit it.
    /// </summary>
    public async Task<ReportFile> RenderAsync(
        EfHatchProject list, DateTimeOffset start, DateTimeOffset end, int offsetMinutes, bool includeHours, string? period,
        CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var report = await ListReport.ReadAsync(db, actors, list, start, end, offsetMinutes, now, forClient: true, ct);

        var first = AmbitionProgress.DayOf(start, offsetMinutes);
        var last = AmbitionProgress.DayOf(end.AddTicks(-1), offsetMinutes);
        var owner = await actors.PrincipalAsync(ct);

        // Zero what the print never draws: the per-person and per-todo time, the median and what was
        // left out - none of it is on the page, so none of it reaches the browser that prints it.
        var zeroed = report with
        {
            Time = report.Time with { People = [], Todos = [], CountedSeconds = includeHours ? report.Time.CountedSeconds : 0 },
            Totals = report.Totals with { MedianSecondsToDone = null },
            LeftOut = new ListReportLeftOutDto(0, 0),
        };

        var printed = new PrintedClientReport(
            list.Name, zeroed, new PrintedPeriod(PeriodKind(period, first, last), Day(first), Day(last)),
            now.ToString("O"), owner?.Name, includeHours);

        var job = new PrintJob(PrintApp.Peck, "/peck/print/client-report", printed, "__peckReport");
        var result = await printer.RenderAsync(job, OffsetZone.IdFor(offsetMinutes, now), ct);

        return result.Printed ? ReportFile.Of(result.Pdf!, FileName(list.Name, last)) : ReportFile.Failed(result.Sentence!);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="period"/>, read case-insensitively, where the days fit it - a week is the Monday
    /// and the six after it, a month is the whole of it - else <c>range</c>.
    /// </summary>
    private static string PeriodKind(string? period, DateOnly first, DateOnly last)
    {
        if (string.Equals(period, Week, StringComparison.OrdinalIgnoreCase)
            && first.DayOfWeek == DayOfWeek.Monday && last == first.AddDays(6))
            return Week;

        if (string.Equals(period, Month, StringComparison.OrdinalIgnoreCase)
            && first.Day == 1 && last == first.AddMonths(1).AddDays(-1))
            return Month;

        return Range;
    }

    /// <summary>The file's name: the list's name, <c>report</c>, and the period's last day in the reader's offset.</summary>
    public static string FileName(string listName, DateOnly lastDay) =>
        FileNames.Safe($"{listName} report {Day(lastDay)}.pdf");
}
