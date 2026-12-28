using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The picks on an issue: a model tier and an effort for planning moves, and the
/// same for coding moves.
/// </summary>
/// <remarks>
/// Dispatch runs on them, and a pick only lowers (<see cref="Dispatch.Resolve"/>).
/// Its own controller for one verb, like <see cref="IssuePlaybookController"/>,
/// because it carries no class-level key attribute. Unlike that route it
/// accepts a key, on a narrower rule than a
/// person's: the project's <see cref="EfHatchProject.KeysPickModels"/> has to be
/// on - it is by default, and an owner can turn it off - and a key may then only
/// set a pick where there is none or lower one (<see cref="PickWrites"/>). A caller
/// with no key that is not a browser is refused, as on the override route, or a
/// keyless script could raise a pick.
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssuePicksController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller, TimeProvider time)
    : ControllerBase
{
    /// <summary>
    /// Set, change or clear any of the four fields. Null leaves a field alone
    /// and <c>""</c> - or whitespace - clears it, which a key may not. Every
    /// present value is judged before anything is written, so a refused request
    /// writes nothing.
    /// </summary>
    [HttpPatch("{key}/picks")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IssueDto>> PatchIssuePicks(
        string key, IssuePicksRequest request, CancellationToken ct)
    {
        var program = await caller.IsProgramAsync(ct);
        if (!program && await PlaybookWrites.Refusal(caller, Request, ct) is { } refusal) return refusal;

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (program && !issue.Project!.KeysPickModels) return PickWrites.Off(issue.Project.Key);

        if (PickWrites.Invalid(request) is { } invalid) return BadRequest(invalid);
        if (program && PickWrites.KeyRefusal(request, issue) is { } forbidden) return forbidden;

        if (PickWrites.Stage(issue, request, await caller.ActorNameAsync(ct), time.GetUtcNow()))
            await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }
}
