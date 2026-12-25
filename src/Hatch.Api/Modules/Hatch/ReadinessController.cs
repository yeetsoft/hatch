using System.Globalization;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Printing;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What TRL each area of a project stands at, and what stops it reaching the next level. Read only,
/// and open to a key: see <see cref="ReadinessReads"/> for the rule and the cost.
/// </summary>
[ApiController]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class ReadinessController(HatchContext db, IActorDirectory actors, ICallerIdentity caller, TimeProvider time, ChatLinkRoster roster) : ControllerBase
{
    /// <summary>
    /// Every area of every project in the caller's scope, or of the one project named. A project the
    /// caller cannot see, or that is not a board, answers 404.
    /// </summary>
    /// <param name="since">
    /// An ISO 8601 instant, read as UTC where it names no offset: each area then answers the level it stood at
    /// then (<c>levelThen</c>) and when it moved off it (<c>movedAt</c>). Left out, a person's read takes the last
    /// visit <c>PUT /api/me/visits/readiness</c> stored, and a key's, or a first visit's, takes the last seven
    /// days: the answer's <c>basis</c> says which.
    /// </param>
    [HttpGet("api/readiness")]
    public async Task<ActionResult<ReadinessDto>> Get(int? projectId, [FromQuery] string? since, CancellationToken ct)
    {
        if (projectId is { } id && !await db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct)) return NotFound();

        var (from, basis, refusal) = await SinceAndBasisAsync(since, ct);
        if (refusal is not null) return BadRequest(refusal);

        return await ReadinessReads.ReadAsync(db, actors, time, projectId, from, basis!, foot: roster, ct, withCost: true);
    }

    /// <summary>
    /// One page of area rows for every area of every project in the caller's scope, or of the one project named, and every
    /// waiting pitch of those projects, with or without a ladder, as a row of the same shape (no level where there is no
    /// ladder): see <see cref="ReadinessAreaRows"/>. A project the caller
    /// cannot see, or that is not a board, answers 404, and a bad value a 400 with a sentence.
    /// </summary>
    /// <param name="filter">A narrowing, repeated for each and all of them holding: <c>waiting-on-person</c>, <c>climbing</c>, <c>waiting-to-climb</c>, <c>at-rest</c>, <c>has-proposal</c> (the proposals alone: no area rows), <c>started-by-agent</c>, <c>much-used-at-rest</c>.</param>
    /// <param name="used">The name of the number that counts as use, for <c>much-used-at-rest</c>, which is a 400 without it.</param>
    /// <param name="search">Keeps the areas whose name, or the name of an area above them, holds this text in any case.</param>
    /// <param name="order"><c>name</c> (the default: the chart's order), <c>level</c>, <c>goal</c>, <c>cost</c> or <c>moved</c>; a row with nothing to compare comes last.</param>
    /// <param name="desc">True to reverse the order.</param>
    /// <param name="offset">Rows to skip, 0 or more.</param>
    /// <param name="limit">Rows in a page, 1 to 200; 50 where left out.</param>
    [HttpGet("api/readiness/areas")]
    public async Task<ActionResult<ReadinessAreaListDto>> GetAreas(
        int? projectId, [FromQuery] List<string>? filter, [FromQuery] string? used, [FromQuery] string? search, [FromQuery] string? order,
        [FromQuery] bool desc = false, [FromQuery] int offset = 0, [FromQuery] int limit = ReadinessAreaRows.DefaultPerPage, CancellationToken ct = default)
    {
        if (projectId is { } id && !await db.Projects.BoardsOnly().AnyAsync(p => p.Id == id, ct)) return NotFound();

        var tokens = filter ?? [];
        if (ReadinessAreaRows.Refusal(tokens, used, order, offset, limit) is { } refusal) return BadRequest(refusal);

        // Read as of now, with the cost and the foot: the rows draw both, and so does no other read here take them once for every area.
        var now = time.GetUtcNow();
        var stood = await ReadinessReads.StandAsync(
            db, actors, time, projectId, now, AmbitionChangeBasis.Given, foot: roster, ct, withCost: true, proposalsListed: int.MaxValue, everyPitch: true);

        return ReadinessAreaRows.Page(stood, new ReadinessAreaRows.Ask(tokens, used, search, order ?? "name", desc, offset, limit));
    }

    /// <summary>
    /// Everything one area's page draws: the area and its project as <see cref="Get"/> reads them, the names of the areas
    /// above it and the pitch it was made from. An area that is not there, one the caller cannot see and one whose project
    /// is not a board all answer the same 404.
    /// </summary>
    /// <param name="id">The area's id.</param>
    [HttpGet("api/readiness/areas/{id:long}")]
    public async Task<ActionResult<ReadinessAreaPageDto>> GetAreaPage(long id, [FromServices] IProjectAccess access, CancellationToken ct)
    {
        // The query filter hides an area in a project outside the caller's scope.
        var found = await db.Areas.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.ProjectId, a.PitchId }).SingleOrDefaultAsync(ct);
        if (found is null || !await db.Projects.BoardsOnly().AnyAsync(p => p.Id == found.ProjectId, ct)) return NotFound();

        // No foot: the page draws no proposals, allowance or agent starts.
        var stood = await ReadinessReads.StandAsync(
            db, actors, time, found.ProjectId, time.GetUtcNow(), AmbitionChangeBasis.Given, foot: null, ct, withCost: true);

        // Either can have been removed since the lookup above.
        var project = stood.Read.Projects.SingleOrDefault();
        var area = project?.Areas.SingleOrDefault(a => a.Id == id);
        if (project is null || area is null) return NotFound();

        var pitch = found.PitchId is { } pitchId ? await PitchesController.ReadAsync(db, access, pitchId, ct) : null;

        return new ReadinessAreaPageDto(
            stood.Read.ReadAt, stood.Read.Levels, stood.Read.Stages, area, project,
            ReadinessAreaRows.PathOf(area, project.Areas.ToDictionary(a => a.Id)), pitch);
    }

    /// <summary>
    /// The readiness file for one project, as a Letter-size PDF: see <see cref="ReadinessPdf"/> for the
    /// narrowing, the Client/Team split and the pipeline. Every refusal of an argument is a plain-text
    /// <c>400</c>, as the page needs a sentence to show; a printer that cannot print is a plain-text
    /// <c>503</c>, logged once.
    /// </summary>
    /// <param name="projectId">The project the file is of. Required: left out, <c>400</c>; one the caller cannot see, <c>404</c>.</param>
    /// <param name="since">As <see cref="Get"/> takes it.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, between -1440 and 1440. It decides every day in the file and in its name.</param>
    /// <param name="written"><c>client</c> or <c>team</c>, in any case; <c>client</c> where left out.</param>
    /// <param name="leaveOut">An area's id, repeated for each left out of the file, with every area under it.</param>
    [HttpGet("api/readiness.pdf")]
    [Produces("application/pdf")]
    public async Task<IActionResult> GetReadinessPdf(
        [FromServices] ReadinessPdf pdfs, [FromServices] ILogger<ReadinessController> logger,
        int? projectId, [FromQuery] string? since, [FromQuery] int offsetMinutes = 0, [FromQuery] string? written = null,
        [FromQuery] List<long>? leaveOut = null, CancellationToken ct = default)
    {
        if (!ReportPdf.TryReader(written, out _))
            return Refused(StatusCodes.Status400BadRequest, ReportPdf.ReaderRefusal(written));
        if (projectId is null) return Refused(StatusCodes.Status400BadRequest, "projectId is required");
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal) return Refused(StatusCodes.Status400BadRequest, offsetRefusal);
        if (!await db.Projects.BoardsOnly().AnyAsync(p => p.Id == projectId, ct)) return NotFound();

        var (from, basis, refusal) = await SinceAndBasisAsync(since, ct);
        if (refusal is not null) return Refused(StatusCodes.Status400BadRequest, refusal);

        var printed = await pdfs.RenderAsync(projectId.Value, from, basis!, offsetMinutes, written, (leaveOut ?? []).Distinct().ToList(), ct);
        if (!printed.Made)
        {
            if (printed.Status == StatusCodes.Status503ServiceUnavailable)
                logger.LogWarning("The readiness file did not print: {Sentence}", printed.Sentence);
            return Refused(printed.Status, printed.Sentence!);
        }

        return File(printed.Pdf!, "application/pdf", printed.FileName!);
    }

    /// <summary>A refusal, as plain text. Not an object result: the route produces <c>application/pdf</c>, and a string
    /// cannot be formatted as that, so the framework would answer 406 with no body and the page would have no sentence.</summary>
    private static ContentResult Refused(int status, string sentence) =>
        new() { StatusCode = status, ContentType = "text/plain; charset=utf-8", Content = sentence };

    /// <summary>
    /// <c>since</c> resolved as <see cref="Get"/> describes: given outright, else the caller's stored
    /// visit, else the last seven days. The third item is the refusal where <paramref name="since"/> does
    /// not parse; the first two are meaningless where it is not null.
    /// </summary>
    private async Task<(DateTimeOffset From, string? Basis, string? Refusal)> SinceAndBasisAsync(string? since, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(since))
        {
            // Not IssueMoment: that cuts to the second, and a visit is stored to the tick.
            if (!DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var from))
                return (default, null, "since is not a time: send an ISO 8601 instant such as 2026-11-20T09:00:00Z");

            return (from, AmbitionChangeBasis.Given, null);
        }

        if (await StoredVisitAsync(ct) is { } visited) return (visited, AmbitionChangeBasis.Visit, null);

        return (time.GetUtcNow().AddDays(-AmbitionChangeBasis.WeekDays), AmbitionChangeBasis.Week, null);
    }

    /// <summary>The caller's last visit to this page, or null for a key, a caller nobody signed in as, and a first visit.</summary>
    private async Task<DateTimeOffset?> StoredVisitAsync(CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct)) return null;
        if (await actors.PrincipalAsync(ct) is not { } principal) return null;

        return await db.PersonVisits.AsNoTracking()
            .Where(v => v.PersonId == principal.Id && v.Page == PersonVisitPage.Readiness)
            .Select(v => (DateTimeOffset?)v.VisitedAt)
            .FirstOrDefaultAsync(ct);
    }
}
