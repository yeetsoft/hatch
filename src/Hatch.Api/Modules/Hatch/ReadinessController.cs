using System.Globalization;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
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
public class ReadinessController(HatchContext db, IActorDirectory actors, ICallerIdentity caller, TimeProvider time) : ControllerBase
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

        DateTimeOffset from;
        string basis;

        if (!string.IsNullOrWhiteSpace(since))
        {
            // Not IssueMoment: that cuts to the second, and a visit is stored to the tick.
            if (!DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out from))
                return BadRequest("since is not a time: send an ISO 8601 instant such as 2026-11-20T09:00:00Z");
            basis = AmbitionChangeBasis.Given;
        }
        else if (await StoredVisitAsync(ct) is { } visited)
        {
            from = visited;
            basis = AmbitionChangeBasis.Visit;
        }
        else
        {
            from = time.GetUtcNow().AddDays(-AmbitionChangeBasis.WeekDays);
            basis = AmbitionChangeBasis.Week;
        }

        return await ReadinessReads.ReadAsync(db, actors, time, projectId, from, basis, ct);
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
