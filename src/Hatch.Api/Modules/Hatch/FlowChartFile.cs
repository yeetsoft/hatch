using System.Globalization;
using Hatch.Api.Ef;
using Hatch.Api.Services.Printing;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The flow charts as the file that goes under a flow post: one picture of the cumulative flow of the room's
/// projects over the last 4 hours and the last 2 days, and the last 7 days where asked, drawn by the print
/// view. Whatever stops it, the answer is a sentence and the message goes without it.
/// </summary>
public sealed class FlowChartFile(DbContextOptions<HatchContext> options, IReportPrinter printer)
{
    private const string NotMade = "the charts could not be drawn: ";

    /// <summary>The picture is this many pixels wide.</summary>
    internal const int Width = 1200;

    /// <summary>The windows, shortest first, each with its heading; the page draws them in this order.</summary>
    private static readonly (string Title, TimeSpan Span)[] Windows =
    [
        ("Last 4 hours", TimeSpan.FromHours(4)),
        ("Last 2 days", TimeSpan.FromDays(2)),
        ("Last 7 days", TimeSpan.FromDays(7)),
    ];

    /// <summary>
    /// The file for the projects <paramref name="carried"/> names, with every window ending at
    /// <paramref name="end"/>, drawn in <paramref name="zone"/>. The read is bounded to those projects, as the
    /// flow post's own is: the caller's scope would hide some. Never throws, but for <paramref name="ct"/>
    /// being cancelled.
    /// </summary>
    public async Task<ChatFile> MakeAsync(
        IReadOnlyList<int> carried, DateTimeOffset end, bool includeWeek, TimeZoneInfo zone, ILogger logger, CancellationToken ct)
    {
        try
        {
            var scope = new RequestScope { Current = new VisibleProjects(false, carried.ToHashSet()) };
            await using var bounded = new HatchContext(options, scope);

            var keys = (await bounded.Projects.AsNoTracking().Select(p => p.Key).ToListAsync(ct)).ToHashSet();
            var shown = Windows.Take(includeWeek ? Windows.Length : Windows.Length - 1).ToList();

            var (statuses, answers) = await CumulativeFlowRead.ReadAsync(
                bounded, shown.Select(w => (end - w.Span, end)).ToList(), end, keys, ct);

            var flow = new PrintedFlow(
                shown.Select((w, i) => new PrintedFlowChart(w.Title, answers[i])).ToList(),
                statuses.Select(StatusesController.ToDto).ToList(),
                ReportMessage.OffsetAt(zone, end),
                end.ToString("o", CultureInfo.InvariantCulture));

            var drawn = await printer.RenderPictureAsync(PrintJob.ForFlow(flow), zone.Id, Width, ct);

            return drawn.Drawn
                ? ChatFile.Of(FileNames.Safe(string.Create(CultureInfo.InvariantCulture, $"Flow charts {end:yyyy-MM-dd}.png")), drawn.Png!)
                : ChatFile.NotMade(NotMade + drawn.Sentence);
        }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            // The printer answers a sentence; the read before it can throw. What it threw is for the
            // log alone, since it may name the database.
            logger.LogWarning(e, "The flow charts could not be made");
            return ChatFile.NotMade(NotMade + "the charts could not be read");
        }
    }
}
