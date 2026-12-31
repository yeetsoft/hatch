using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Stops a question's clock, so the sweep waits for a person instead of settling it - see
/// <see cref="EfHatchComment.ClockStoppedAt"/> and <see cref="QuestionClockStop"/>. Set by a
/// person; a key cannot.
/// </summary>
/// <remarks>
/// Its own controller, cut the way <see cref="QuestionLevelController"/> is: no class-level
/// attribute, so the write below inherits no key acceptance from <see cref="QuestionsController"/>.
/// No owner or approver role is needed - the person is whoever may answer the question, and
/// stopping its clock only widens what that same person could already do by answering.
/// </remarks>
[ApiController]
[Route("api/issues")]
public class QuestionClockController(
    HatchContext db, ICallerIdentity caller, TimeProvider time,
    ChatOutbox? chatOutbox = null, ChatLinks? links = null, IActorDirectory? actors = null) : ControllerBase
{
    /// <summary>
    /// Stop a question's clock - see <see cref="QuestionClockRequest"/>.
    /// </summary>
    /// <remarks>
    /// <para><see cref="NotAPerson"/> first and unconditionally, so a key, or a keyless runner
    /// where the wall is off, is refused before anything is looked up.</para>
    ///
    /// <para><c>Stopped: false</c> is refused outright - a stopped clock is never restarted, so
    /// there is nothing this route can do with it. Refused with a sentence: a comment that is not
    /// a question on the issue, one already answered, and one already settled.</para>
    ///
    /// <para>A clock already stopped is left as it is: 200, with no second event.</para>
    /// </remarks>
    [HttpPut("{key}/questions/{id:long}/clock")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<QuestionDto>> PutQuestionClock(
        string key, long id, QuestionClockRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!request.Stopped)
            return BadRequest("a stopped clock is not restarted - answer the question");

        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        var outcome = await QuestionClockStop.StopAsync(
            db, issue.Id, id, await caller.ActorNameAsync(ct), time.GetUtcNow(), chatOutbox, links, ct);

        if (outcome == QuestionClockStopOutcome.AskedAgain && await QuestionAskedAgain.ForAsync(db, issue.Id, id, ct) is { } gone)
            return Conflict(QuestionAskedAgain.Sentence(gone.Key));

        var sentence = outcome switch
        {
            QuestionClockStopOutcome.NotAQuestion => $"comment {id} is not a question on {key}",
            QuestionClockStopOutcome.Answered => $"question {id} is already answered, so its clock no longer matters",
            QuestionClockStopOutcome.Settled => $"question {id} has already settled, so its clock no longer matters",
            _ => null,
        };
        if (sentence is not null) return BadRequest(sentence);

        return (await Questions.ProjectAsync(db, db.Comments.AsNoTracking().Where(c => c.Id == id), ct, time: time, actors: actors))[0];
    }

    /// <summary>A person, not a key - see <see cref="QuestionLevelController"/>.</summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("stopping a question's clock is a person's call, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
