using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Every change a person's phone is holding, in one request. A change the same sender has sent before is not written again. Each is applied in the order sent through the route that makes that
/// write on its own, saved on its own, and answered under its own id.
/// </summary>
/// <remarks>
/// The whole request is refused in three cases only, and nothing is written: the caller is not let in (<c>401</c>), the
/// body cannot be read (<c>400</c>), and it carries more than <see cref="MaxChanges"/> changes (<c>400</c>). Anything
/// else is answered <c>200</c>, change by change - a refusal of one change is an entry in the answer and never a status.
/// Who may do what is the single routes' own: this route checks no role beyond theirs. The route is Peck's alone, so the class wears
/// <see cref="RequirePeckAttribute"/>: while Peck is off it refuses, and nothing is written.
/// </remarks>
[ApiController]
[Route("api/todos")]
[RequirePeck]
public class TodoChangesController(TodoChangeQueue queue) : ControllerBase
{
    /// <summary>The most changes one request may carry. Far past what a phone holds, and low enough that a request built by a loop is not a write nobody is watching.</summary>
    public const int MaxChanges = 500;

    /// <summary>
    /// Applies the queue of <c>changes</c> in order and answers one entry for each, in the order sent: <c>written</c> or <c>already_written</c>, with the
    /// key, or <c>refused</c>, with the reason in a sentence. Each change is saved on its own.
    /// </summary>
    [HttpPost("changes")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    [TakesHeldTodos]
    public async Task<ActionResult<TodoChangesAnswer>> PostChanges(TodoChangesRequest request, CancellationToken ct)
    {
        if (request.Changes is not { } sent) return BadRequest("send { \"changes\": [ ... ] } - the changes, in the order they were made");
        if (sent.Count > MaxChanges)
            return BadRequest($"a request carries at most {MaxChanges} changes - this one carries {sent.Count}; send them in more than one request");

        var changes = new List<TodoChange>(sent.Count);
        for (var position = 0; position < sent.Count; position++)
        {
            if (!TodoChange.TryRead(sent[position], out var change, out var problem))
                return BadRequest($"change {position + 1} {problem}");

            changes.Add(change!);
        }

        // [RequireRole] lets in nobody it cannot name, so this is the backstop.
        if (await queue.RunAsync(changes, ControllerContext, ct) is not { } results) return Unauthorized();

        return new TodoChangesAnswer(results);
    }
}
