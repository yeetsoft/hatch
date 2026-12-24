using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The note on a ticket a person will do: what to do, about how many minutes, and what it is done with. See
/// <see cref="HumanNoteDto"/> and <see cref="EfHatchIssue.HumanNoteDo"/>.
/// </summary>
/// <remarks>
/// Information and not permission, so a key may write it as freely as a person, with no claim to hold: it
/// changes nothing about who works the ticket. Who works it stays <see cref="IssueHumanWorkController"/>'s,
/// and a key that writes a note still cannot set or lift a person's <c>human</c>.
/// </remarks>
[ApiController]
[Route("api/issues")]
public class IssueHumanNoteController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Replace the whole note. Each part is trimmed, with newlines and runs of space made one space; all three
    /// blank clears it. A part too long, or minutes out of range, is a 400 and nothing is written. Setting the
    /// note the issue already holds writes nothing and does not move <c>UpdatedAt</c>, so a control pressed
    /// twice leaves one trail entry and not two. Any ticket accepts a note, human work or not.
    /// </summary>
    [HttpPut("{key}/human-note")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IssueDto>> PutIssueHumanNote(string key, HumanNoteDto? request, CancellationToken ct)
    {
        if (!HumanNoteWrites.TryNormalise(request, out var clean, out var refusal)) return BadRequest(refusal);

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var now = time.GetUtcNow();
        if (HumanNoteWrites.Stage(issue, clean, await caller.ActorNameAsync(ct), now))
            await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, issue, claims, time.GetUtcNow(), ct);
    }
}
