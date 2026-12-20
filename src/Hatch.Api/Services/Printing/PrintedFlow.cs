namespace Hatch.Api.Services.Printing;

/// <summary>
/// What the print view of the flow charts draws from: the C# twin of the hatch app's <c>PrintedFlow</c>
/// (<c>lib/printedFlow.ts</c>), and spelt the same, so a field renamed there is renamed here. It is handed
/// to the page as <c>window.__hatchFlow</c> before the page's own script runs.
/// </summary>
/// <param name="Charts">One chart per window, newest window first: 4 hours, 2 days, then 7 days where it is asked for.</param>
/// <param name="Statuses"><c>GET /api/statuses</c>'s answer: the board's columns the charts' bands are drawn in.</param>
/// <param name="OffsetMinutes">The offset from UTC of the zone the charts are drawn in, in minutes, east positive.</param>
/// <param name="Written">The instant the charts are written at, ISO 8601: the charts' <c>now</c>.</param>
public record PrintedFlow(
    IReadOnlyList<PrintedFlowChart> Charts,
    IReadOnlyList<StatusDto> Statuses,
    int OffsetMinutes,
    string Written);

/// <summary>One chart on the sheet: its heading in plain words, and the answer it draws.</summary>
/// <param name="Title">The heading, such as "Last 4 hours".</param>
/// <param name="Answer"><c>GET /api/reports/cumulative-flow</c>'s answer for the chart's window.</param>
public record PrintedFlowChart(string Title, CumulativeFlowDto Answer);
