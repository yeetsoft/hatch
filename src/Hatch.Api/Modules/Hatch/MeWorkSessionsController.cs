using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's work sessions: start one, read the one running, end it, and move its
/// start or end after the fact.
/// </summary>
/// <remarks>
/// Its own controller with no class-level attribute, for the reason
/// <see cref="MeClockController"/> is one: the sessions are a person's own, never an
/// agent's, and Peck's alone, so each action wears <see cref="RequirePeckAttribute"/>.
/// Each action checks a program first, then the principal, then the body, so a key
/// never learns what is valid. The rules live in <see cref="WorkSessions"/>.
/// </remarks>
[ApiController]
[Route("api/me/work-sessions")]
public class MeWorkSessionsController(
    HatchContext db,
    ICallerIdentity caller,
    IActorDirectory directory,
    TimeProvider time) : ControllerBase
{
    public const string NotAnAgent = "work sessions are a person's own, not an agent's";
    public const string NeedsSomebody = "work sessions need somebody signed in";

    /// <summary>The caller's running session, or <c>{ "session": null }</c>. Never a 404.</summary>
    [HttpGet("running")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<RunningWorkSessionDto>> GetRunning(CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        var running = await Rules.RunningAsync(Principal!.Id, ct);
        return new RunningWorkSessionDto(running is null ? null : WorkSessions.Dto(running));
    }

    /// <summary>Starts a session, now or at <c>startedAt</c>. With one running, answers that one.</summary>
    [HttpPost("clock-in")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> ClockIn([FromBody] ClockInRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return Answer(await Rules.ClockInAsync(Principal!.Id, body?.StartedAt, ct));
    }

    /// <summary>Ends the running session, now or at <c>endedAt</c>.</summary>
    [HttpPost("clock-out")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> ClockOut([FromBody] ClockOutRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return Answer(await Rules.ClockOutAsync(Principal!.Id, body?.EndedAt, ct));
    }

    /// <summary>Moves a session's start, its end, or both. Fields it does not name are ignored.</summary>
    [HttpPatch("{id:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> Patch(Guid id, [FromBody] WorkSessionPatchRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return Answer(await Rules.PatchAsync(Principal!.Id, id, body?.StartedAt, body?.EndedAt, ct));
    }

    /// <summary>
    /// Adds a note to a running session. The body's <c>id</c> is the note's; sent again,
    /// it answers the note already written.
    /// </summary>
    [HttpPost("{id:guid}/entries")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionEntryAnswerDto>> AddEntry(
        Guid id, [FromBody] AddWorkSessionEntryRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        if (body?.Id is not { } entryId || entryId == Guid.Empty)
            return BadRequest("give an id for the note: a GUID the device made");

        var outcome = await Rules.AddNoteAsync(Principal!.Id, id, entryId, body.Text, body.At, ct);
        return outcome.Entry is { } entry
            ? new WorkSessionEntryAnswerDto(WorkSessions.EntryDto(entry))
            : outcome.Status switch
            {
                StatusCodes.Status404NotFound => NotFound(outcome.Message),
                StatusCodes.Status400BadRequest => BadRequest(outcome.Message),
                StatusCodes.Status409Conflict => Conflict(outcome.Message),
                _ => new ObjectResult(outcome.Message) { StatusCode = outcome.Status },
            };
    }

    private WorkSessions Rules => new(db, time);

    private Actor? Principal { get; set; }

    /// <summary>
    /// A person, not a key - checked in the action as well as declared in the
    /// attribute, for the reason <see cref="MeClockController"/> does it:
    /// <see cref="RoleGate"/> is dormant wherever the wall is off. Then somebody
    /// signed in. Sets <see cref="Principal"/> when it answers none.
    /// </summary>
    private async Task<ObjectResult?> Refusal(CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
            return new ObjectResult(NotAnAgent) { StatusCode = StatusCodes.Status403Forbidden };

        Principal = await directory.PrincipalAsync(ct);
        return Principal is null
            ? new ObjectResult(NeedsSomebody) { StatusCode = StatusCodes.Status403Forbidden }
            : null;
    }

    private ActionResult<WorkSessionAnswerDto> Answer(WorkSessionOutcome outcome) =>
        outcome.Session is { } session
            ? new WorkSessionAnswerDto(WorkSessions.Dto(session))
            : outcome.Status switch
            {
                StatusCodes.Status404NotFound => NotFound(outcome.Message),
                StatusCodes.Status400BadRequest => BadRequest(outcome.Message),
                StatusCodes.Status409Conflict => Conflict(outcome.Message),
                _ => new ObjectResult(outcome.Message) { StatusCode = outcome.Status },
            };
}
