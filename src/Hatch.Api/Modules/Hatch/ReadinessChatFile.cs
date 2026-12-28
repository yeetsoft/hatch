using Hatch.Api.Services.Printing;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One project's readiness as the file that goes under its chat message, for the
/// scheduled post and the one posted now alike. Whatever stops it, the answer is
/// a sentence and the message goes without it.
/// </summary>
internal static class ReadinessChatFile
{
    private const string NotMade = "the PDF could not be made: ";

    /// <summary>
    /// The file for this project, reading what moved from <paramref name="since"/>, with its days counted in
    /// <paramref name="zone"/> at <paramref name="at"/>. <paramref name="leaveOut"/> names this project's areas
    /// alone: see <see cref="LeftOutOfAsync"/>. Never throws, but for <paramref name="ct"/> being cancelled.
    /// </summary>
    public static async Task<ChatFile> MakeAsync(
        ReadinessPdf pdfs, int projectId, DateTimeOffset since, TimeZoneInfo zone, DateTimeOffset at, string writtenFor,
        IReadOnlyList<long> leaveOut, ILogger logger, CancellationToken ct)
    {
        try
        {
            var made = await pdfs.ForProjectAsync(projectId, since, ReportMessage.OffsetAt(zone, at), writtenFor, leaveOut, ct);

            return made.Made ? ChatFile.Of(made.FileName!, made.Pdf!) : ChatFile.NotMade(NotMade + made.Sentence);
        }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            // The printer answers a sentence; the read before it can throw. What it threw is for the
            // log alone, since it may name the database.
            logger.LogWarning(e, "A readiness post's PDF could not be made");
            return ChatFile.NotMade(NotMade + "the readiness could not be read");
        }
    }

    /// <summary>
    /// Those of <paramref name="leaveOut"/> that are areas of <paramref name="projectId"/>, whoever may see them.
    /// A room leaves out areas of every project it carries, and the file of one project refuses another's.
    /// </summary>
    public static async Task<IReadOnlyList<long>> LeftOutOfAsync(
        HatchContext db, int projectId, IReadOnlyList<long> leaveOut, CancellationToken ct)
    {
        if (leaveOut.Count == 0) return [];

        return await db.Areas.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.ProjectId == projectId && leaveOut.Contains(a.Id))
            .Select(a => a.Id)
            .OrderBy(a => a)
            .ToListAsync(ct);
    }
}
