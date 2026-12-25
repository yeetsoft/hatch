using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The readiness file for one project: assembles the <see cref="PrintedReadiness"/> from a read of
/// <c>GET /api/readiness</c>, narrows it, strips it for the Client reader where asked, names it and
/// prints it. The route hands it the caller's own read; HA-3828's post, with no request, names its
/// project to <see cref="ForProjectAsync"/>, which makes the same read bounded to it.
/// </summary>
public sealed class ReadinessPdf(
    HatchContext db, IReportPrinter printer, DbContextOptions<HatchContext> options, IActorDirectory actors, TimeProvider time)
{
    private const string Client = "client";

    /// <summary>The sentence for a request, or a project, left with no area to print.</summary>
    public const string NoAreaSentence = "The file was not printed: it leaves out every area.";

    /// <summary>
    /// The project's readiness as a file, through the caller's own scope: the route's entry point.
    /// </summary>
    /// <param name="projectId">The project the file is of. The caller has already checked it can see it.</param>
    /// <param name="since">The instant each area's <c>levelThen</c> is read at, as <c>GET /api/readiness</c> takes it.</param>
    /// <param name="basis"><c>given</c>, <c>visit</c> or <c>week</c>: which of those decided <paramref name="since"/>.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, between -1440 and 1440. It decides every day in the file and in its name.</param>
    /// <param name="written"><c>client</c> or <c>team</c>, in any case: who the file is written for.</param>
    /// <param name="leaveOut">The ids of the areas left out of the file, and every area under one of them.</param>
    /// <param name="ct">Cancels the read and the print.</param>
    public Task<ReportFile> RenderAsync(
        int projectId, DateTimeOffset since, string basis, int offsetMinutes, string? written, IReadOnlyList<long> leaveOut, CancellationToken ct) =>
        PipelineAsync(db, projectId, since, basis, offsetMinutes, written, leaveOut, ct);

    /// <summary>
    /// The file for one project, with no request and nobody signed in: for HA-3828's post. The basis is
    /// always <c>given</c>, since <paramref name="since"/> is named outright and not worked out from a visit.
    /// </summary>
    /// <remarks>
    /// The read goes through a context of its own, bounded to the one project, because a job's context
    /// reads every project. The caller's own scope is not changed. <paramref name="offsetMinutes"/> is
    /// checked here too, since there is no controller in front of this entry point to catch a bad one.
    /// </remarks>
    public async Task<ReportFile> ForProjectAsync(
        int projectId, DateTimeOffset since, int offsetMinutes, string? written, IReadOnlyList<long> leaveOut, CancellationToken ct)
    {
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal)
            return ReportFile.Failed(offsetRefusal, StatusCodes.Status400BadRequest);

        var scope = new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { projectId }) };
        await using var bounded = new HatchContext(options, scope);

        return await PipelineAsync(bounded, projectId, since, AmbitionChangeBasis.Given, offsetMinutes, written, leaveOut, ct);
    }

    private async Task<ReportFile> PipelineAsync(
        HatchContext bounded, int projectId, DateTimeOffset since, string basis, int offsetMinutes, string? written,
        IReadOnlyList<long> leaveOut, CancellationToken ct)
    {
        if (!ReportPdf.TryReader(written, out var reader))
            return ReportFile.Failed(ReportPdf.ReaderRefusal(written), StatusCodes.Status400BadRequest);
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal)
            return ReportFile.Failed(offsetRefusal, StatusCodes.Status400BadRequest);

        var read = await ReadinessReads.ReadAsync(bounded, actors, time, projectId, since, basis, withProposals: false, ct);
        var project = read.Projects.SingleOrDefault(p => p.Id == projectId) ?? new ReadinessProjectDto(projectId, "", "", []);

        if (leaveOut.Count > 0)
        {
            var known = project.Areas.Select(a => a.Id).ToHashSet();
            var unknown = leaveOut.Where(id => !known.Contains(id)).Cast<long?>().FirstOrDefault();
            if (unknown is { } badId)
                return ReportFile.Failed($"leaveOut names an area that is not of the project: {badId}", StatusCodes.Status400BadRequest);
        }

        var narrowed = Narrow(project, leaveOut);
        if (narrowed.Areas.Count == 0) return ReportFile.Failed(NoAreaSentence, StatusCodes.Status400BadRequest);

        var final = string.Equals(reader, Client, StringComparison.Ordinal) ? StripForClient(narrowed) : narrowed;
        var finalRead = read with { Projects = [final] };

        var info = await bounded.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Key, p.Name, p.Color })
            .SingleAsync(ct);
        var logo = await bounded.ProjectLogos.AsNoTracking()
            .Where(l => l.ProjectId == projectId)
            .Select(l => new { l.ContentType, l.Bytes })
            .SingleOrDefaultAsync(ct);
        var printedProject = new PrintedProject(
            info.Key, info.Name, info.Color,
            logo is null ? null : $"data:{logo.ContentType};base64,{Convert.ToBase64String(logo.Bytes)}");

        var printed = new PrintedReadiness(finalRead, printedProject, reader, offsetMinutes);
        var result = await printer.RenderAsync(PrintJob.ForReadiness(printed), OffsetZone.IdFor(offsetMinutes, read.ReadAt), ct);

        return result.Printed ? ReportFile.Of(result.Pdf!, FileName(printedProject, read.ReadAt, offsetMinutes)) : ReportFile.Failed(result.Sentence!);
    }

    /// <summary>
    /// <paramref name="project"/> without every area in <paramref name="leaveOut"/>, and every area under
    /// one of them. The project it is given is not changed.
    /// </summary>
    private static ReadinessProjectDto Narrow(ReadinessProjectDto project, IReadOnlyList<long> leaveOut)
    {
        if (leaveOut.Count == 0) return project;

        var leftOut = leaveOut.ToHashSet();

        return project with
        {
            Areas = project.Areas.Where(a => !leftOut.Contains(a.Id) && (a.ParentId is null || !leftOut.Contains(a.ParentId.Value))).ToList(),
        };
    }

    /// <summary>What the Client reader never sees of a project's areas and their capabilities.</summary>
    private static ReadinessProjectDto StripForClient(ReadinessProjectDto project) =>
        project with { Areas = project.Areas.Select(StripArea).ToList() };

    private static ReadinessAreaDto StripArea(ReadinessAreaDto area) =>
        area with
        {
            Note = null, NoteBy = null, NoteAt = null, NoteStale = false, Stops = null,
            Capabilities = area.Capabilities.Select(StripCapability).ToList(),
            Goal = area.Goal is null ? null : area.Goal with { Board = null },
            Climb = null,
        };

    private static ReadinessCapabilityDto StripCapability(ReadinessCapabilityDto capability) =>
        capability with { Statement = "", HowToTell = "", NewestVerdict = null, AmbitionKey = null, AmbitionTitle = null, ServedBy = [] };

    /// <summary>The file's name: the project's name, <c>readiness</c>, and the read's day in the reader's offset.</summary>
    private static string FileName(PrintedProject project, DateTimeOffset readAt, int offsetMinutes) =>
        FileNames.Safe($"{project.Name} readiness {AmbitionProgress.DayOf(readAt, offsetMinutes):yyyy-MM-dd}.pdf");
}
