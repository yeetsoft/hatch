using Hatch.Api.Common;
using Hatch.Api.Ef;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything that waits on a person, as one list: the thing that frees the most work for the least time
/// first. Each row is what a read that already exists says - see <see cref="Waiting"/>.
/// </summary>
[ApiController]
[Route("api/waiting")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class WaitingController(Waiting waiting) : ControllerBase
{
    /// <param name="for">
    /// <c>me</c> keeps the items the caller can clear; for a key, those its owner can. Absent is every item the
    /// caller can see.
    /// </param>
    /// <param name="projectId">
    /// Repeatable, as <c>/api/ballot</c> takes it: narrows the list to the items of the projects named. Absent is
    /// every project.
    /// </param>
    [HttpGet]
    public async Task<ActionResult<WaitingDto>> GetWaiting(
        [FromQuery(Name = "for")] string? forWhom, [FromQuery] List<int>? projectId, CancellationToken ct)
    {
        if (forWhom is not null && !string.Equals(forWhom, "me", StringComparison.OrdinalIgnoreCase))
            return BadRequest($"\"{forWhom}\" is not who to read for - me, or leave it out");

        return await waiting.ReadAsync(forWhom is not null, (projectId ?? []).Distinct().ToList(), ct);
    }
}
