using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's known pre-existing failures: checks that fail on the trunk and are not the
/// fault of a change. See <see cref="EfHatchProjectKnownFailure"/>. A session records one so
/// the next need not rediscover it; the work item carries the active ones.
/// </summary>
/// <remarks>
/// Unlike the report note, a key may write here: a session is the one that finds these. Any
/// person whose scope holds the project may too, whatever their role on it.
/// </remarks>
[ApiController]
[Route("api/projects/{id:int}/known-failures")]
public class ProjectKnownFailuresController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// The project's failures, newest confirmed first. <c>retired</c> is <c>false</c> (the
    /// default, the active ones), <c>true</c> (the retired ones) or <c>all</c>.
    /// </summary>
    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<KnownFailureDto>>> GetKnownFailures(
        int id, [FromQuery] string? retired, CancellationToken ct)
    {
        var filter = (retired ?? "false").Trim().ToLowerInvariant();
        if (filter is not ("false" or "true" or "all"))
            return BadRequest("retired is false, true or all");

        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        var rows = db.ProjectKnownFailures.AsNoTracking().Where(f => f.ProjectId == id);
        rows = filter switch
        {
            "false" => rows.Where(f => f.RetiredAt == null),
            "true" => rows.Where(f => f.RetiredAt != null),
            _ => rows,
        };

        var list = await rows.OrderByDescending(f => f.ConfirmedAt).ThenByDescending(f => f.Id).ToListAsync(ct);

        return list.Select(ToDto).ToList();
    }

    /// <summary>
    /// Records a failure: <c>201</c> with the new record, or <c>200</c> where an active record
    /// of the same name (ignoring case) already stands - that one is re-confirmed, its summary,
    /// where and evidence replaced and who and when stamped. A retired name recorded again is
    /// a new record.
    /// </summary>
    [HttpPost]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<KnownFailureDto>> PostKnownFailure(
        int id, KnownFailureRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim();
        var summary = request.Summary?.Trim();
        var evidence = request.Evidence?.Trim();
        var where = string.IsNullOrWhiteSpace(request.Where) ? null : request.Where.Trim();

        if (string.IsNullOrEmpty(name)) return BadRequest("a known failure needs a name");
        if (name.Contains('\n') || name.Contains('\r')) return BadRequest("a name is one line");
        if (string.IsNullOrEmpty(summary)) return BadRequest("a known failure needs a summary");
        if (string.IsNullOrEmpty(evidence)) return BadRequest("a known failure needs evidence");
        if (name.Length > KnownFailureRequest.MaxName)
            return BadRequest($"a name is at most {KnownFailureRequest.MaxName} characters");
        if (summary.Length > KnownFailureRequest.MaxSummary)
            return BadRequest($"a summary is at most {KnownFailureRequest.MaxSummary} characters");
        if (where is { Length: > KnownFailureRequest.MaxWhere })
            return BadRequest($"where is at most {KnownFailureRequest.MaxWhere} characters");
        if (evidence.Length > KnownFailureRequest.MaxEvidence)
            return BadRequest($"evidence is at most {KnownFailureRequest.MaxEvidence} characters");

        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        var by = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();
        var lowered = name.ToLower();

        var existing = await db.ProjectKnownFailures
            .FirstOrDefaultAsync(f => f.ProjectId == id && f.RetiredAt == null && f.Name.ToLower() == lowered, ct);

        if (existing is not null)
        {
            existing.Summary = summary;
            existing.Where = where;
            existing.Evidence = evidence;
            existing.ConfirmedBy = by;
            existing.ConfirmedAt = now;
            await db.SaveChangesAsync(ct);

            return ToDto(existing);
        }

        var record = new EfHatchProjectKnownFailure
        {
            ProjectId = id,
            Name = name,
            Summary = summary,
            Where = where,
            Evidence = evidence,
            ConfirmedBy = by,
            ConfirmedAt = now,
        };
        db.ProjectKnownFailures.Add(record);
        await db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, ToDto(record));
    }

    /// <summary>
    /// Retires a record, stamping who, when and the optional note. Retiring a retired record
    /// answers <c>200</c> and changes nothing. Another project's record is <c>404</c>.
    /// </summary>
    [HttpPost("{failureId:int}/retire")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<KnownFailureDto>> RetireKnownFailure(
        int id, int failureId, KnownFailureRetireRequest? request, CancellationToken ct)
    {
        var note = string.IsNullOrWhiteSpace(request?.Note) ? null : request.Note.Trim();
        if (note is { Length: > KnownFailureRetireRequest.MaxNote })
            return BadRequest($"a retirement note is at most {KnownFailureRetireRequest.MaxNote} characters");

        var record = await db.ProjectKnownFailures.FirstOrDefaultAsync(f => f.Id == failureId && f.ProjectId == id, ct);
        if (record is null) return NotFound();

        if (record.RetiredAt is null)
        {
            record.RetiredBy = await caller.ActorNameAsync(ct);
            record.RetiredAt = time.GetUtcNow();
            record.RetiredNote = note;
            await db.SaveChangesAsync(ct);
        }

        return ToDto(record);
    }

    internal static KnownFailureDto ToDto(EfHatchProjectKnownFailure f) =>
        new(f.Id, f.Name, f.Summary, f.Where, f.Evidence, f.ConfirmedBy, f.ConfirmedAt, f.RetiredBy, f.RetiredAt, f.RetiredNote);
}
