using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person has seen that a session split this ticket, and leaves it parked: the card goes, the question stays
/// open and the pause stands. See <see cref="SplitUnseen"/>.
/// </summary>
/// <remarks>
/// A class of its own with no key accepted: a session that split a ticket cannot be what says a person has
/// heard of it.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/split/seen")]
public class IssueSplitSeenController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// <b>Leave it parked</b>. <c>404</c> for a key that names nothing the caller may see, else <c>204</c>. Only a
    /// marked ticket is written, so a second press, from this browser or another, writes nothing.
    /// </summary>
    [HttpPost]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> PostSeen(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();
        var id = await db.Issues.AsNoTracking().BoardsOnly().WithKey(projectKey, number)
            .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
        if (id is null) return NotFound();

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        // Two presses queue on the row, and the second reads the mark already gone.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM hatch.\"Issues\" WHERE \"Id\" = {id} FOR UPDATE", ct);

        var issue = await db.Issues.FirstAsync(i => i.Id == id, ct);
        if (issue.SplitUnseenAt is not null)
        {
            var now = time.GetUtcNow();
            issue.SplitUnseenAt = null;
            issue.UpdatedAt = now;
            issue.Events.Add(IssueMoves.Event(await caller.ActorNameAsync(ct), EfHatchIssueEvent.SplitSeen, null, now));
            await db.SaveChangesAsync(ct);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return NoContent();
    }
}
