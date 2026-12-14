using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's work sessions: list a stretch of days, start one, read the one running, end it, and move its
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

    /// <summary>
    /// The caller's sessions that started on the days <paramref name="from"/> to
    /// <paramref name="to"/>, both inclusive, newest first. The days are read by
    /// <paramref name="offsetMinutes"/> (minutes east of UTC): the window is the first day's
    /// local midnight to the midnight after the last.
    /// </summary>
    [HttpGet("")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionsDto>> List(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int offsetMinutes = 0, CancellationToken ct = default)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        if (DaysRefusal(from, to, offsetMinutes, out var start, out var end) is { } sentence) return BadRequest(sentence);

        var sessions = await db.WorkSessions
            .Where(w => w.PersonId == Principal!.Id && w.StartedAt >= start && w.StartedAt < end)
            .Include(w => w.Entries)
            .OrderByDescending(w => w.StartedAt)
            .ToListAsync(ct);
        var step = await Rules.StepAsync(Principal!.Id, ct);
        return new WorkSessionsDto(sessions.Select(w => WorkSessions.Dto(w, step)).ToList(), step);
    }

    /// <summary>The caller's running session, or <c>{ "session": null }</c>. Never a 404.</summary>
    [HttpGet("running")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<RunningWorkSessionDto>> GetRunning(CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        var running = await Rules.RunningAsync(Principal!.Id, ct);
        var step = await Rules.StepAsync(Principal.Id, ct);
        return new RunningWorkSessionDto(running is null ? null : WorkSessions.Dto(running, step));
    }

    /// <summary>Starts a session, now or at <c>startedAt</c>. With one running, answers that one.</summary>
    [HttpPost("clock-in")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> ClockIn([FromBody] ClockInRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.ClockInAsync(Principal!.Id, body?.StartedAt, ct), ct);
    }

    /// <summary>Ends the running session, now or at <c>endedAt</c>.</summary>
    [HttpPost("clock-out")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> ClockOut([FromBody] ClockOutRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.ClockOutAsync(Principal!.Id, body?.EndedAt, ct), ct);
    }

    /// <summary>Moves a session's start, its end, or both. Fields it does not name are ignored.</summary>
    [HttpPatch("{id:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> Patch(Guid id, [FromBody] WorkSessionPatchRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.PatchAsync(Principal!.Id, id, body?.StartedAt, body?.EndedAt, ct), ct);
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

    /// <summary>
    /// Saves the caller's rounding step: <c>none</c>, <c>quarter</c> or <c>half</c>. It is the
    /// person's own and holds on every device. The checks run program, then principal, then the
    /// body, so a key never learns what is valid.
    /// </summary>
    [HttpPut("rounding")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkRoundingDto>> PutRounding([FromBody] PutWorkRoundingRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        if (!WorkRoundingStep.IsKnown(body?.Step))
            return BadRequest("the rounding is set with step: \"none\", \"quarter\" or \"half\"");

        await Rules.SetStepAsync(Principal!.Id, body!.Step!, ct);
        return new WorkRoundingDto(body.Step!);
    }

    /// <summary>
    /// The sentence refusing a <c>from</c>/<c>to</c>/<c>offsetMinutes</c>, in the order a list's report
    /// refuses: a day missing, a day not <c>YYYY-MM-DD</c>, the last before the first, an offset
    /// outside a day, then more than <see cref="ListReport.MaxDays"/> days. Null where they are good,
    /// with the window as UTC instants.
    /// </summary>
    private static string? DaysRefusal(string? from, string? to, int offsetMinutes, out DateTimeOffset start, out DateTimeOffset end)
    {
        start = default;
        end = default;

        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            return "sessions need both from and to - two days, like 2026-11-01";
        if (!TryDay(to, out var last)) return NotADay(to);
        if (!TryDay(from, out var first)) return NotADay(from);
        if (last < first) return "the last day is before the first";
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal) return offsetRefusal;
        if (last.DayNumber - first.DayNumber + 1 > ListReport.MaxDays)
            return $"sessions can be read for at most {ListReport.MaxDays} days at a time";

        var offset = TimeSpan.FromMinutes(offsetMinutes);
        start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        end = new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        return null;
    }

    private static bool TryDay(string day, out DateOnly parsed) =>
        DateOnly.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out parsed);

    private static string NotADay(string day) => $"'{day}' is not a day - write it like 2026-11-01";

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

    private async Task<ActionResult<WorkSessionAnswerDto>> Answer(WorkSessionOutcome outcome, CancellationToken ct) =>
        outcome.Session is { } session
            ? new WorkSessionAnswerDto(WorkSessions.Dto(session, await Rules.StepAsync(Principal!.Id, ct)))
            : outcome.Status switch
            {
                StatusCodes.Status404NotFound => NotFound(outcome.Message),
                StatusCodes.Status400BadRequest => BadRequest(outcome.Message),
                StatusCodes.Status409Conflict => Conflict(outcome.Message),
                _ => new ObjectResult(outcome.Message) { StatusCode = outcome.Status },
            };
}
