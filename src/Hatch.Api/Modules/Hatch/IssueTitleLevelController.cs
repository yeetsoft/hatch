using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How far a session may change an issue's title - see
/// <see cref="EfHatchIssue.TitleLevel"/>. Set by a person, here or by naming it
/// when filing (<see cref="IssueCreateRequest.TitleLevel"/>); nothing keeps to
/// it yet.
/// </summary>
/// <remarks>
/// <para>Its own controller, cut the way <see cref="IssueLocalModelController"/>
/// is: no class-level attribute, so the write below inherits no key acceptance
/// from anything. How far a session may touch what a person titled is the
/// person's call, not an agent's.</para>
///
/// <para>Any person who may edit the issue may set it. It opens no gate and
/// needs no approver.</para>
///
/// <para>Reading is open: <see cref="IssueDto.TitleLevel"/> carries it. The
/// level is the issue's own and is never inherited, so the read carries one
/// field where the local-model level carries three.</para>
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueTitleLevelController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Set the level, by name - see <see cref="TitleLevels"/> and
    /// <see cref="TitleLevelRequest"/>.
    /// </summary>
    /// <remarks>
    /// <para><see cref="NotAPerson"/> first and unconditionally, so a key, or a
    /// keyless runner where the wall is off, is refused before the issue is
    /// looked up and learns nothing from the answer.</para>
    ///
    /// <para>Setting the level the issue already holds writes nothing and does
    /// not move <c>UpdatedAt</c>, the same as every other edit in Hatch.</para>
    /// </remarks>
    [HttpPut("{key}/title-level")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PutIssueTitleLevel(string key, TitleLevelRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!TitleLevels.TryParse(request.Level, out var level))
            return BadRequest(UnknownLevel(request.Level));

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (level != issue.TitleLevel)
        {
            var now = time.GetUtcNow();

            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = await caller.ActorNameAsync(ct),
                Kind = EfHatchIssueEvent.TitleLevelChanged,
                Payload = JsonSerializer.Serialize(new
                {
                    from = TitleLevels.Name(issue.TitleLevel),
                    to = TitleLevels.Name(level),
                }),
                At = now,
            });

            issue.TitleLevel = level;
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }

    /// <summary>The 400's sentence - it names the three levels.</summary>
    internal static string UnknownLevel(string? name) =>
        $"\"{name}\" is not a title level - rewrite, tidy or locked";

    /// <summary>
    /// A person, not a key - see <see cref="IssueLocalModelController"/>.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("setting an issue's title level is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
