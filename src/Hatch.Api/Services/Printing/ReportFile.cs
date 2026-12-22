using Microsoft.AspNetCore.Http;

namespace Hatch.Api.Services.Printing;

/// <summary>A report as a file: its bytes and its name, or one sentence saying why there is none.</summary>
public sealed record ReportFile
{
    private ReportFile() { }

    /// <summary>The printed report, where it was made.</summary>
    public byte[]? Pdf { get; private init; }

    /// <summary>The name the file goes by, where it was made.</summary>
    public string? FileName { get; private init; }

    /// <summary>Why it was not made, as one sentence, where it was not.</summary>
    public string? Sentence { get; private init; }

    /// <summary>
    /// The status a refusal answers with: <c>503</c> unless the caller names another, as an argument
    /// refusal does. Unused where the file was made.
    /// </summary>
    public int Status { get; private init; } = StatusCodes.Status503ServiceUnavailable;

    public bool Made => Pdf is not null;

    public static ReportFile Of(byte[] pdf, string fileName) => new() { Pdf = pdf, FileName = fileName };

    public static ReportFile Failed(string sentence, int status = StatusCodes.Status503ServiceUnavailable) =>
        new() { Sentence = sentence, Status = status };
}
