using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The mark that an issue's plan only buys time, and the issue that fixes the
/// cause. See <see cref="EfHatchIssue.Stopgap"/>.
/// </summary>
/// <remarks>
/// Its own controller, and open to a key the same way <see
/// cref="IssueNoCodeController"/> is: it records a statement about the plan
/// and gives a key no power over the board. What the mark does is withhold
/// something - express stops carrying a stopgap with no cause, so a person
/// approves it (<see cref="Stopgap"/>) - and a person's own move of the ticket
/// is untouched. `PATCH`, create and the bulk endpoint carry nothing for it;
/// this route is the only way in.
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueStopgapController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Set the reason, trimmed, and the cause issue beside it; empty or
    /// whitespace clears both, and an absent or null reason is refused so
    /// clearing is something the caller says. A cause with no reason is
    /// refused, and so is a cause that does not exist, is the issue itself, or
    /// stands at a different priority. Setting what the issue already holds
    /// writes nothing and does not move <c>UpdatedAt</c>, the same as every
    /// other edit in Hatch.
    /// </summary>
    [HttpPut("{key}/stopgap")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IssueDto>> PutIssueStopgap(string key, StopgapRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (request.Reason is null) return BadRequest("reason is required - send \"\" to clear");

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is { Length: > StopgapRequest.MaxLength })
            return BadRequest($"a stopgap reason is at most {StopgapRequest.MaxLength} characters");

        var causeKey = request.CauseKey?.Trim();
        if (string.IsNullOrEmpty(causeKey)) causeKey = null;

        EfHatchIssue? cause = null;
        if (causeKey is not null)
        {
            if (reason is null) return BadRequest("a cause needs a stopgap reason - send the reason with it");

            if (!IssueKey.TryParse(causeKey, out var causeProject, out var causeNumber))
                return BadRequest($"\"{causeKey}\" is not an issue key");

            cause = await db.Issues.Include(i => i.Project)
                .WithKey(causeProject, causeNumber).FirstOrDefaultAsync(ct);
            if (cause is null) return BadRequest($"there is no {causeKey}");

            if (cause.Id == issue.Id) return BadRequest("an issue cannot be the cause of its own stopgap");

            if (cause.Priority != issue.Priority)
                return BadRequest(
                    $"the cause must stand at the stopgap's own priority: {key} is {PriorityLevels.OwnName(issue.Priority)}, " +
                    $"{IssueKey.Format(causeProject, causeNumber)} is {PriorityLevels.OwnName(cause.Priority)}");
        }

        var causeId = cause?.Id;
        if (reason != issue.Stopgap || causeId != issue.StopgapCauseId)
        {
            var from = issue.StopgapCauseId is null ? null : await KeyOfAsync(issue.StopgapCauseId.Value, ct);

            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = await caller.ActorNameAsync(ct),
                Kind = EfHatchIssueEvent.StopgapChanged,
                Payload = JsonSerializer.Serialize(new
                {
                    from = issue.Stopgap,
                    to = reason,
                    cause = cause is null ? null : IssueKey.Format(cause.Project!.Key, cause.Number),
                    causeFrom = from,
                }),
                At = time.GetUtcNow(),
            });

            issue.Stopgap = reason;
            issue.StopgapCauseId = causeId;
            issue.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }

    private async Task<string?> KeyOfAsync(long id, CancellationToken ct)
    {
        var row = await db.Issues.AsNoTracking().Where(i => i.Id == id)
            .Select(i => new { ProjectKey = i.Project!.Key, i.Number }).FirstOrDefaultAsync(ct);
        return row is null ? null : IssueKey.Format(row.ProjectKey, row.Number);
    }
}
