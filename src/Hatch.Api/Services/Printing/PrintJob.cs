namespace Hatch.Api.Services.Printing;

/// <summary>Which app's bundle a render is drawn from.</summary>
public enum PrintApp
{
    Board,
    Peck,
}

/// <summary>
/// One page to print: which app's bundle it is drawn from, the route to open,
/// what to put on the window before the page's own script runs, and under what
/// name. <paramref name="Images"/> are answered at <c>/api/images/&lt;id&gt;</c>,
/// as they are for the Ambitions report.
/// </summary>
public record PrintJob(
    PrintApp App, string PagePath, object Data, string WindowProperty, IReadOnlyDictionary<Guid, PrintedImage>? Images = null)
{
    public static PrintJob ForAmbitions(PrintedReport report) =>
        new(PrintApp.Board, PrintSandbox.PagePath, report, "__hatchReport", report.Images);

    /// <summary>The flow charts' page: up to three charts of one window each, drawn from what is on the window.</summary>
    public static PrintJob ForFlow(PrintedFlow flow) =>
        new(PrintApp.Board, "/flow/print", flow, "__hatchFlow");

    /// <summary>The readiness file's page. No images: the logo is a data URL on <see cref="PrintedProject"/>.</summary>
    public static PrintJob ForReadiness(PrintedReadiness readiness) =>
        new(PrintApp.Board, "/readiness/print", readiness, "__hatchReadiness");
}
