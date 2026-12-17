using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's override of who works an issue - its own say, over what it
/// would otherwise inherit. See <see cref="EfHatchIssue.HumanWork"/> and
/// <c>PriorityTree.EffectiveHumanWork</c>.
/// </summary>
[ApiController]
[Route("api/issues")]
public class IssueHumanWorkController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller,
    TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Set the override by name - see <see cref="HumanWorkValues"/> and
    /// <see cref="HumanWorkRequest"/>.
    /// </summary>
    /// <remarks>
    /// <para>A key may write two things and only two: <c>local</c>, where the
    /// issue's own value is <c>agent</c> or <c>inherit</c> (or already <c>local</c>),
    /// and <c>inherit</c>, where it is <c>local</c> (or already <c>inherit</c>).
    /// So a key narrows what the loop picks up, and widens it only by undoing
    /// what a session did; it can never set, lift or convert a person's
    /// <c>human</c>. Every other write by a key is <see cref="NotAPersonSentence"/>.
    /// A key naming anything but <c>local</c> or <c>inherit</c> is refused by name
    /// before the issue is looked up, so the answer teaches an agent nothing.</para>
    ///
    /// <para>A key's <c>local</c> is a <c>409</c> while anybody holds a live claim
    /// on the issue, an ancestor or a descendant, the same refusal a second claim
    /// gets; nothing is written. The check cannot tell the caller's own claim
    /// from another's, so a session holding one is refused too. A key's
    /// <c>inherit</c> and a person's write are never refused for a claim.</para>
    ///
    /// <para>Setting the value the issue already holds writes nothing and does
    /// not move <c>UpdatedAt</c>, the same as every other edit in Hatch; for a
    /// key it is checked before the claim, so a no-op under a claim is a <c>200</c>.</para>
    /// </remarks>
    [HttpPut("{key}/human-work")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IssueDto>> PutIssueHumanWork(string key, HumanWorkRequest request, CancellationToken ct)
    {
        var program = await caller.IsProgramAsync(ct);
        if (program && request.Value is not (HumanWorkValues.Local or HumanWorkValues.Inherit))
            return NotAPersonRefusal();

        if (!HumanWorkValues.TryParse(request.Value, out var value, out var local))
            return BadRequest(UnknownValue(request.Value));

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var now = time.GetUtcNow();
        var write = true;
        if (program)
        {
            var own = HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true);
            var allowed = request.Value == HumanWorkValues.Local
                ? own is HumanWorkValues.Agent or HumanWorkValues.Inherit or HumanWorkValues.Local
                : own is HumanWorkValues.Local or HumanWorkValues.Inherit;
            if (!allowed) return NotAPersonRefusal();

            write = request.Value != own;
            if (write && request.Value == HumanWorkValues.Local)
            {
                var ownClaim = ClaimSnapshot.Of(issue);
                if (claims.IsLive(ownClaim, now))
                    return Conflict(claims.Sentence(ownClaim, now));
                if ((await claims.LineageAsync(db, actors, now, ct)).Holder(issue.Id, null) is { } relative)
                    return Conflict(relative);
            }
        }

        if (write && HumanWorkWrites.Stage(issue, value, await caller.ActorNameAsync(ct), now, local))
            await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }

    /// <summary>
    /// The 400's sentence for a value that is none of the four.
    /// </summary>
    internal static string UnknownValue(string? value) =>
        $"\"{value}\" is not a human-work setting - {HumanWorkValues.Human}, {HumanWorkValues.Local}, {HumanWorkValues.Agent} or {HumanWorkValues.Inherit}";

    /// <summary>
    /// The 403's sentence for a key that tries to set who works an issue. One
    /// place, so the route and the filing refuse in the same words.
    /// </summary>
    internal const string NotAPersonSentence = "marking an issue as human work is a person's call, not an agent's";

    /// <summary>
    /// The 403 for a key's write that is not one of the two it may make.
    /// </summary>
    private static ObjectResult NotAPersonRefusal() =>
        new(NotAPersonSentence) { StatusCode = StatusCodes.Status403Forbidden };
}
