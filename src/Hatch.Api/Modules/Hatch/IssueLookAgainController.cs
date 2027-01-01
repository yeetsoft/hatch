using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The day a person means to look at a parked ticket again: set, changed or cleared, and read back as
/// <c>parked.lookAgainOn</c> on the issue, the card, the board and the work queue.
/// </summary>
/// <remarks>
/// <para>Its own controller, cut the same way <see cref="IssueExpediteController"/> is: no class-level attribute,
/// so the write below inherits key acceptance from nothing and a key gets a 403 with nothing written. The day is
/// a person's note about a pause a person made.</para>
///
/// <para>The day belongs to a ticket's own pause that waits for a question, and is read only there - see
/// <see cref="EfHatchIssue.LookAgainOn"/>. A ticket parked only by an ancestor or its project has no day of its
/// own: it is set on the ticket that waits. Clearing is never refused, so a day left behind where the question's
/// comment was deleted can still be cleared. Setting the value already held writes nothing and does not move
/// <c>UpdatedAt</c>.</para>
///
/// <para>"Today" is the UTC date, and the day is stored at UTC midnight, as a date with no time is everywhere
/// else (<see cref="IssueMoment"/>). An instant is refused: what is meant is a day.</para>
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueLookAgainController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>Set the day to look again, or clear it with an empty <c>on</c> - see <see cref="LookAgainRequest"/>.</summary>
    [HttpPut("{key}/look-again")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PutIssueLookAgain(string key, LookAgainRequest request, CancellationToken ct)
    {
        var clearing = string.IsNullOrWhiteSpace(request.On);
        var day = default(IssueMoment);
        if (!clearing)
        {
            if (!IssueMoment.TryParse(request.On, out day))
                return BadRequest($"\"{request.On}\" is not a day to look again - write it as a date, like 2026-09-12");
            if (day.HasTime)
                return BadRequest($"\"{request.On}\" has a time of day - a day to look again is a date, like 2026-09-12");
        }

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var id = await db.Issues.AsNoTracking().WithKey(projectKey, number)
            .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
        if (id is null) return NotFound();

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        // Two presses queue on the row, and the second reads the day already set.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM hatch.\"Issues\" WHERE \"Id\" = {id} FOR UPDATE", ct);

        var issue = await db.Issues.Include(i => i.Project).FirstAsync(i => i.Id == id, ct);
        var label = IssueKey.Format(projectKey, number);
        var now = time.GetUtcNow();

        if (clearing)
        {
            if (issue.LookAgainOn is not null) await WriteAsync(issue, null, now, ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
        }

        var tree = await PriorityTree.ForReaderAsync(db, actors, ct);
        var parked = await ParkedRead.ForAsync(
            db, actors, tree, tree.Statuses, [new ParkedRead.Subject(issue.Id, issue.StatusId, issue.CreatedAt)], ct);
        if (!parked.ContainsKey(issue.Id))
            return Conflict($"{label} is not parked, so there is no day to look again");

        if (issue.Priority != PriorityLevels.Paused || issue.WaitsForQuestionId is null)
            return Conflict(
                $"{label} is not paused by a question of its own - " +
                "the day to look again is set on the ticket that waits for the question");

        if (day.At != issue.LookAgainOn)
        {
            var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
            if (day.At < today)
                return BadRequest($"{IssueMoment.Format(day.At, false)} is before today, so it is not a day to look again");
            await WriteAsync(issue, day.At, now, ct);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, now, ct);
    }

    private async Task WriteAsync(EfHatchIssue issue, DateTimeOffset? to, DateTimeOffset now, CancellationToken ct)
    {
        issue.Events.Add(IssueMoves.Event(
            await caller.ActorNameAsync(ct), EfHatchIssueEvent.LookAgainChanged,
            new { from = IssueMoment.Format(issue.LookAgainOn, false), to = IssueMoment.Format(to, false) }, now));
        issue.LookAgainOn = to;
        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }
}
