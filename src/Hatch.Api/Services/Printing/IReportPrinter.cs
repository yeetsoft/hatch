namespace Hatch.Api.Services.Printing;

/// <summary>
/// Turns a report into the bytes of a Letter-size PDF. The caller asks and gets
/// the bytes or one sentence back, never an exception: a browser that is not
/// installed, a page that does not finish or a bundle that is not built are all
/// a sentence a person can act on.
/// </summary>
public interface IReportPrinter
{
    /// <summary>
    /// Prints <paramref name="report"/>. <paramref name="timeZoneId"/> is the IANA
    /// zone the reader's <see cref="PrintedReport.OffsetMinutes"/> came from (the
    /// masthead and the day words are drawn in the browser's zone and the chart in
    /// the offset, so the two must agree); <c>UTC</c> where it is left out.
    /// </summary>
    Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default);

    /// <summary>Prints <paramref name="job"/>'s page from the app it names.</summary>
    Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Draws <paramref name="job"/>'s page and returns the picture of its sheet, in a window <paramref name="width"/>
    /// pixels wide. The page, the zone and the sentences are as for <see cref="RenderAsync(PrintJob, string?, CancellationToken)"/>.
    /// </summary>
    Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default);
}

/// <summary>The PDF's bytes, or one sentence saying why there are none.</summary>
public sealed record PrintResult
{
    private PrintResult() { }

    /// <summary>The printed report, where it printed.</summary>
    public byte[]? Pdf { get; private init; }

    /// <summary>Why it did not print, as one sentence, where it did not.</summary>
    public string? Sentence { get; private init; }

    public bool Printed => Pdf is not null;

    public static PrintResult Of(byte[] pdf) => new() { Pdf = pdf };

    public static PrintResult Failed(string sentence) => new() { Sentence = sentence };
}

/// <summary>The PNG's bytes, or one sentence saying why there are none.</summary>
public sealed record PictureResult
{
    private PictureResult() { }

    /// <summary>The picture, where it was drawn.</summary>
    public byte[]? Png { get; private init; }

    /// <summary>Why it was not drawn, as one sentence, where it was not.</summary>
    public string? Sentence { get; private init; }

    public bool Drawn => Png is not null;

    public static PictureResult Of(byte[] png) => new() { Png = png };

    public static PictureResult Failed(string sentence) => new() { Sentence = sentence };
}
