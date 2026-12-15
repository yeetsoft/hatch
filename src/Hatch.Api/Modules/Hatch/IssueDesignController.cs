using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether an issue is marked for design - see <see cref="EfHatchIssue.Design"/>.
/// Set by a person; nothing in dispatch reads it yet.
/// </summary>
/// <remarks>
/// <para>Its own controller, cut the way <see cref="IssueLocalModelController"/>
/// is: no class-level attribute, so the write below inherits no key acceptance
/// from anything. Deciding that an idea wants designing is a person's call, not
/// an agent's.</para>
///
/// <para>A plain on-or-off toggle. It opens no gate, needs no approver and
/// inherits from nothing: a child under a designed parent is not designed.</para>
///
/// <para>Reading is open: <see cref="IssueDto"/> and <see cref="IssueCardDto"/>
/// carry the mark and when it was set.</para>
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueDesignController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Turn the mark on or off - see <see cref="DesignRequest"/>.
    /// </summary>
    /// <remarks>
    /// <para><see cref="NotAPerson"/> first and unconditionally, so a key, or a
    /// keyless runner where the wall is off, is refused before the issue is
    /// looked up.</para>
    ///
    /// <para>Setting the value the issue already holds writes nothing and does
    /// not move <c>UpdatedAt</c>. Turning it on stamps
    /// <see cref="EfHatchIssue.DesignedAt"/>; turning it off clears it, in the
    /// same save.</para>
    /// </remarks>
    [HttpPut("{key}/design")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PutIssueDesign(string key, DesignRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (request.On != issue.Design)
        {
            var now = time.GetUtcNow();

            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = await caller.ActorNameAsync(ct),
                Kind = EfHatchIssueEvent.DesignChanged,
                Payload = JsonSerializer.Serialize(new { from = issue.Design, to = request.On }),
                At = now,
            });

            issue.Design = request.On;
            issue.DesignedAt = request.On ? now : null;
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }

    /// <summary>
    /// A person, not a key - see <see cref="IssuePreApprovalController"/>.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("marking an issue for design is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
