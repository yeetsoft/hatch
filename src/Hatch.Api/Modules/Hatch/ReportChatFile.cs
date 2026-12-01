using Hatch.Api.Services.Printing;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The progress report as the file that goes under its chat message, for the
/// scheduled post and the one posted now alike. Whatever stops it, the answer is
/// a sentence and the message goes without it.
/// </summary>
internal static class ReportChatFile
{
    private const string NotMade = "the PDF could not be made: ";

    /// <summary>
    /// The file for these projects and this period, with its days counted as the
    /// message counts them. Never throws, but for <paramref name="ct"/> being cancelled.
    /// </summary>
    public static async Task<ChatFile> MakeAsync(
        ReportPdf pdfs, IReadOnlyList<int> projectIds, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone,
        string writtenFor, ILogger logger, CancellationToken ct)
    {
        try
        {
            var made = await pdfs.ForProjectsAsync(projectIds, from, to, ReportMessage.OffsetAt(zone, to), writtenFor, ct);

            return made.Made ? ChatFile.Of(made.FileName!, made.Pdf!) : ChatFile.NotMade(NotMade + made.Sentence);
        }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            // The printer answers a sentence; the read before it can throw. What it threw is for the
            // log alone, since it may name the database.
            logger.LogWarning(e, "A progress report's PDF could not be made");
            return ChatFile.NotMade(NotMade + "the report could not be read");
        }
    }
}
