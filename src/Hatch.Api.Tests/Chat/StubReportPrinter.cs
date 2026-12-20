using System.Text;
using Hatch.Api.Services.Printing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A printer that needs no browser: it records what it was handed and answers
/// bytes that name the print, a sentence, or an exception.
/// </summary>
internal sealed class StubReportPrinter : IReportPrinter
{
    public List<(PrintedReport Report, string? Zone)> Handed { get; } = [];

    /// <summary>Every job handed to the other overload - a list's client report among them, which is never a <see cref="PrintedReport"/>.</summary>
    public List<(PrintJob Job, string? Zone)> HandedJobs { get; } = [];

    /// <summary>Every picture asked for, with the zone and the width.</summary>
    public List<(PrintJob Job, string? Zone, int Width)> HandedPictures { get; } = [];

    /// <summary>Why every print fails, or null for one that works.</summary>
    public string? Sentence { get; set; }

    /// <summary>What every print throws, or null for one that answers.</summary>
    public Exception? Throws { get; set; }

    /// <summary>Awaited inside the print, so a test can change something while it is out.</summary>
    public Func<Task>? While { get; set; }

    public async Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default)
    {
        Handed.Add((report, timeZoneId));
        var number = Handed.Count + HandedJobs.Count;

        if (While is not null) await While();
        if (Throws is not null) throw Throws;

        return Sentence is null ? PrintResult.Of(Pdf(number)) : PrintResult.Failed(Sentence);
    }

    public async Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default)
    {
        HandedJobs.Add((job, timeZoneId));
        var number = Handed.Count + HandedJobs.Count;

        if (While is not null) await While();
        if (Throws is not null) throw Throws;

        return Sentence is null ? PrintResult.Of(Pdf(number)) : PrintResult.Failed(Sentence);
    }

    public async Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default)
    {
        HandedPictures.Add((job, timeZoneId, width));

        if (While is not null) await While();
        if (Throws is not null) throw Throws;

        return Sentence is null ? PictureResult.Of(Png) : PictureResult.Failed(Sentence);
    }

    /// <summary>What every picture answers: the PNG signature and nothing after it.</summary>
    public static byte[] Png { get; } = [0x89, (byte)'P', (byte)'N', (byte)'G'];

    /// <summary>The bytes the <paramref name="number"/>th print answers.</summary>
    public static byte[] Pdf(int number) => Encoding.ASCII.GetBytes($"%PDF-stub-{number}");
}
