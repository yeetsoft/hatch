using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The board's part: how it is set, and the notebook of what it is watching -
/// see <see cref="EfHatchPart"/> and <see cref="PartNotebook"/>. A part reads
/// every project, so a caller whose scope is narrower is told there is nothing
/// here. Only an admin sets it; only a person writes to its notebook.
/// </summary>
[ApiController]
[Route("api/parts/board")]
public class PartsController(HatchContext db, IAuthService keys, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<PartDto>> GetPart(CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var part = await db.Parts.AsNoTracking().FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board, ct);
        if (part is null) return Ok(Map(null, null));

        var runner = part.ApiKeyId is { } id ? (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == id)?.Name : null;
        return Ok(Map(part, runner));
    }

    /// <summary>Replaces the settings, and makes the row the first time.</summary>
    [HttpPut]
    [RequireAdmin]
    public async Task<ActionResult<PartDto>> PutPart(PartWriteRequest request, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var glance = Trimmed(request.GlanceModel);
        var look = Trimmed(request.LookModel);
        var gap = request.GapMinutes ?? EfHatchPart.DefaultGapMinutes;
        var passes = request.PassesPerDay ?? EfHatchPart.DefaultPassesPerDay;

        if (glance?.Length > EfHatchPart.MaxModelLength || look?.Length > EfHatchPart.MaxModelLength)
            return BadRequest($"a model name is at most {EfHatchPart.MaxModelLength} characters");
        if (gap is < EfHatchPart.MinGapMinutes or > EfHatchPart.MaxGapMinutes)
            return BadRequest($"gapMinutes is {EfHatchPart.MinGapMinutes} to {EfHatchPart.MaxGapMinutes}");
        if (passes is < EfHatchPart.MinPassesPerDay or > EfHatchPart.MaxPassesPerDay)
            return BadRequest($"passesPerDay is {EfHatchPart.MinPassesPerDay} to {EfHatchPart.MaxPassesPerDay}");

        EfApiKey? runner = null;
        if (Trimmed(request.Runner) is { } name)
        {
            runner = (await keys.ListApiKeysAsync(ct))
                .FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.Ordinal) && k.IsLive(time.GetUtcNow()));
            if (runner is null) return BadRequest($"there is no runner called {name}");
            if (glance is null || look is null) return BadRequest("a runner needs both a glanceModel and a lookModel");
        }

        var part = await db.Parts.FirstOrDefaultAsync(p => p.Name == EfHatchPart.Board, ct);
        if (part is null)
        {
            part = new EfHatchPart { Name = EfHatchPart.Board };
            db.Parts.Add(part);
        }

        part.ApiKeyId = runner?.Id;
        part.GlanceModel = glance;
        part.LookModel = look;
        part.GapMinutes = gap;
        part.PassesPerDay = passes;
        await db.SaveChangesAsync(ct);

        return Ok(Map(part, runner?.Name));
    }

    /// <summary>Open threads, soonest to look first; <paramref name="all"/> adds closed ones. Never a deleted one.</summary>
    [HttpGet("threads")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<PartThreadDto>>> ListThreads([FromQuery] bool? all, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var rows = db.PartThreads.AsNoTracking()
            .Include(t => t.Issue).ThenInclude(i => i!.Project)
            .Where(t => t.DeletedAt == null);
        if (all != true) rows = rows.Where(t => t.ClosedAt == null);

        var list = await rows.OrderBy(t => t.ClosedAt != null).ThenBy(t => t.LookAt).ThenBy(t => t.Id).ToListAsync(ct);
        return Ok(list.Select(MapThread).ToList());
    }

    /// <summary>A person's correction. Their words stand: the part cannot reword them.</summary>
    [HttpPatch("threads/{id:long}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<PartThreadDto>> PatchThread(long id, PartThreadPatchRequest request, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var row = await db.PartThreads.Include(t => t.Issue).ThenInclude(i => i!.Project)
            .FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct);
        if (row is null) return NotFound();
        if (row.ClosedAt is not null) return Conflict("the thread is closed");

        var watching = request.Watching?.Trim();
        var expects = request.Expects?.Trim();
        if (watching is not null && watching.Length is 0 or > EfHatchPartThread.MaxWatchingLength)
            return BadRequest($"watching is 1 to {EfHatchPartThread.MaxWatchingLength} characters");
        if (expects is not null && expects.Length is 0 or > EfHatchPartThread.MaxExpectsLength)
            return BadRequest($"expects is 1 to {EfHatchPartThread.MaxExpectsLength} characters");

        var now = time.GetUtcNow();
        if (request.LookAt is { } lookAt && PartNotebook.LookAtRefusal(lookAt, now) is { } refusal) return BadRequest(refusal);

        if (watching is not null) row.Watching = watching;
        if (expects is not null) row.Expects = expects;
        if (request.LookAt is { } at) row.LookAt = at;

        row.CorrectedBy = await caller.ActorNameAsync(ct);
        row.CorrectedAt = now;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return Ok(MapThread(row));
    }

    /// <summary>Deletes a thread, closed or open, by marking it. The part is kept from opening it again for a while.</summary>
    [HttpDelete("threads/{id:long}")]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> DeleteThread(long id, CancellationToken ct)
    {
        if (!db.ScopeUnbounded) return NotFound();

        var row = await db.PartThreads.FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct);
        if (row is null) return NotFound();

        var now = time.GetUtcNow();
        row.DeletedAt = now;
        row.DeletedBy = await caller.ActorNameAsync(ct);
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static PartDto Map(EfHatchPart? part, string? runner) => new(
        EfHatchPart.Board, runner, part?.GlanceModel, part?.LookModel,
        part?.GapMinutes ?? EfHatchPart.DefaultGapMinutes, part?.PassesPerDay ?? EfHatchPart.DefaultPassesPerDay,
        part?.AskedAt, part?.AskedBy);

    private static PartThreadDto MapThread(EfHatchPartThread t) => new(
        t.Id, t.Issue is { Project: { } p } issue ? IssueKey.Format(p.Key, issue.Number) : null, t.Thing,
        t.Watching, t.Expects, t.LookAt, t.CorrectedBy, t.CorrectedAt, t.ClosedAt);
}
