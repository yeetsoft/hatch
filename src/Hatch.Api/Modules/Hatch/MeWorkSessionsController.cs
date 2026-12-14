using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's work sessions: list a stretch of days, add one after the fact, start one, read the one running or any one, end it,
/// change its times or purpose after the fact, delete it, and write, change or delete the notes in it.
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
    [TakesLists]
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
        var todos = await Rules.TodosOfAsync(sessions, ct);
        var tickets = await Rules.TicketsOfAsync(sessions, ct);
        var focus = await Rules.FocusOfAsync(sessions, Principal.Id, time.GetUtcNow(), ct);
        return new WorkSessionsDto(sessions.Select(w => WorkSessions.Dto(w, step, todos, tickets, focus)).ToList(), step);
    }

    /// <summary>
    /// The board tickets the caller's sessions that started in <paramref name="month"/> (<c>YYYY-MM</c>) named, each once,
    /// with the days it was named, and how many the caller may not see. The month and its days are read by
    /// <paramref name="offsetMinutes"/> (minutes east of UTC). Stores nothing.
    /// </summary>
    [HttpGet("tickets")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<WorkSessionMonthTicketsDto>> MonthTickets(
        [FromQuery] string? month, [FromQuery] int offsetMinutes = 0, CancellationToken ct = default)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        if (MonthRefusal(month, offsetMinutes, out var start, out var end) is { } sentence) return BadRequest(sentence);

        return await Rules.MonthTicketsAsync(Principal!.Id, start, end, offsetMinutes, month!, ct);
    }

    /// <summary>
    /// The caller's ended sessions that started in <paramref name="month"/> (<c>YYYY-MM</c>, read by
    /// <paramref name="offsetMinutes"/> east of UTC) as a CSV file: Date, Time, Hours, Purpose. Oldest
    /// first; a running session is not in it. It stores nothing.
    /// </summary>
    [HttpGet("month.csv")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult> MonthCsv([FromQuery] string? month, [FromQuery] int offsetMinutes = 0, CancellationToken ct = default)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        if (MonthRefusal(month, offsetMinutes, out var start, out var end) is { } sentence) return BadRequest(sentence);

        var sessions = await db.WorkSessions
            .Where(w => w.PersonId == Principal!.Id && w.EndedAt != null && w.StartedAt >= start && w.StartedAt < end)
            .Include(w => w.Entries)
            .ToListAsync(ct);
        var step = await Rules.StepAsync(Principal!.Id, ct);

        var bytes = System.Text.Encoding.UTF8.GetPreamble()
            .Concat(System.Text.Encoding.UTF8.GetBytes(WorkSessionCsv.Write(sessions, step, offsetMinutes)))
            .ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"work-sessions-{month}.csv");
    }

    /// <summary>The caller's running session, or <c>{ "session": null }</c>. Never a 404.</summary>
    [HttpGet("running")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<RunningWorkSessionDto>> GetRunning(CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        var running = await Rules.RunningAsync(Principal!.Id, ct);
        var step = await Rules.StepAsync(Principal.Id, ct);
        var todos = running is null ? WorkSessions.NoTodos : await Rules.TodosOfAsync([running], ct);
        var tickets = running is null ? WorkSessions.NoTickets : await Rules.TicketsOfAsync([running], ct);
        var focus = running is null ? WorkSessions.NoFocus : await Rules.FocusOfAsync([running], Principal.Id, time.GetUtcNow(), ct);
        return new RunningWorkSessionDto(running is null ? null : WorkSessions.Dto(running, step, todos, tickets, focus));
    }

    /// <summary>
    /// Adds a whole session after the fact, with its notes, in one save. The body's <c>id</c> is the
    /// session's; sent again, it answers the session already written with 200 and writes nothing.
    /// </summary>
    [HttpPost("")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionAnswerDto>> Add([FromBody] AddWorkSessionRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        if (body is not null && AmbitionReads.OffsetRefusal(body.OffsetMinutes) is { } offsetRefusal)
            return BadRequest(offsetRefusal);

        var outcome = await Rules.AddAsync(Principal!.Id, body, ct);
        if (!outcome.Created || outcome.Session is not { } session) return await Answer(outcome, ct);

        // A session made after the fact holds notes only, so there is no todo to name - but its
        // purpose and its notes can still name tickets. It was never run through Focus, so it has none yet.
        var tickets = await Rules.TicketsOfAsync([session], ct);
        var answer = new WorkSessionAnswerDto(WorkSessions.Dto(
            session, await Rules.StepAsync(Principal.Id, ct), WorkSessions.NoTodos, tickets, WorkSessions.NoFocus));
        return StatusCode(StatusCodes.Status201Created, answer);
    }

    /// <summary>Starts a session, now or at <c>startedAt</c>. With one running, answers that one.</summary>
    [HttpPost("clock-in")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<WorkSessionAnswerDto>> ClockIn([FromBody] ClockInRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.ClockInAsync(Principal!.Id, body?.StartedAt, ct), ct);
    }

    /// <summary>Ends the running session, now or at <c>endedAt</c>.</summary>
    [HttpPost("clock-out")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<WorkSessionAnswerDto>> ClockOut([FromBody] ClockOutRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.ClockOutAsync(Principal!.Id, body?.EndedAt, ct), ct);
    }

    /// <summary>One of the caller's sessions, with its entries.</summary>
    [HttpGet("{id:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<WorkSessionAnswerDto>> Get(Guid id, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.GetAsync(Principal!.Id, id, ct), ct);
    }

    /// <summary>
    /// Changes a session's start, its end, its purpose, or any of them. Fields it does not
    /// name are left alone.
    /// </summary>
    [HttpPatch("{id:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    [TakesLists]
    public async Task<ActionResult<WorkSessionAnswerDto>> Patch(Guid id, [FromBody] WorkSessionPatchRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return await Answer(await Rules.PatchAsync(Principal!.Id, id, body, ct), ct);
    }

    /// <summary>Deletes a session, running or ended, and its entries.</summary>
    [HttpDelete("{id:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        var outcome = await Rules.DeleteAsync(Principal!.Id, id, ct);
        return outcome.IsOk ? NoContent() : Refused(outcome.Status, outcome.Message);
    }

    /// <summary>
    /// Adds a note to a session, running or ended. The body's <c>id</c> is the note's; sent again,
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

        return EntryAnswer(await Rules.AddNoteAsync(Principal!.Id, id, entryId, body.Text, body.At, ct));
    }

    /// <summary>Changes a note's text, its time, or both.</summary>
    [HttpPatch("{id:guid}/entries/{entryId:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult<WorkSessionEntryAnswerDto>> PatchEntry(
        Guid id, Guid entryId, [FromBody] WorkSessionEntryPatchRequest? body, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        return EntryAnswer(await Rules.PatchEntryAsync(Principal!.Id, id, entryId, body?.Text, body?.At, ct));
    }

    /// <summary>Deletes one entry of a session.</summary>
    [HttpDelete("{id:guid}/entries/{entryId:guid}")]
    [RequireRole(PersonRole.User)]
    [RequirePeck]
    public async Task<ActionResult> DeleteEntry(Guid id, Guid entryId, CancellationToken ct)
    {
        if (await Refusal(ct) is { } refusal) return refusal;

        var outcome = await Rules.DeleteEntryAsync(Principal!.Id, id, entryId, ct);
        return outcome.Entry is not null ? NoContent() : Refused(outcome.Status, outcome.Message);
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

    /// <summary>
    /// The sentence refusing a <c>month</c>/<c>offsetMinutes</c>: the month missing, not exactly
    /// <c>YYYY-MM</c> (or a year whose next month or UTC instant cannot be built), then an offset
    /// outside a day. Null where they are good, with the window as UTC instants: the month's first
    /// local midnight to the next month's.
    /// </summary>
    private static string? MonthRefusal(string? month, int offsetMinutes, out DateTimeOffset start, out DateTimeOffset end)
    {
        start = default;
        end = default;

        if (string.IsNullOrWhiteSpace(month)) return "the month is needed - write it like 2026-11";
        if (month.Length != 7
            || !DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var first)
            || first.Year is < 1001 or > 9998)
            return $"'{month}' is not a month - write it like 2026-11";
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal) return offsetRefusal;

        var offset = TimeSpan.FromMinutes(offsetMinutes);
        start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        end = new DateTimeOffset(first.AddMonths(1).ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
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
            ? new WorkSessionAnswerDto(WorkSessions.Dto(
                session, await Rules.StepAsync(Principal!.Id, ct), await Rules.TodosOfAsync([session], ct),
                await Rules.TicketsOfAsync([session], ct), await Rules.FocusOfAsync([session], Principal.Id, time.GetUtcNow(), ct)))
            : Refused(outcome.Status, outcome.Message);

    private ActionResult<WorkSessionEntryAnswerDto> EntryAnswer(WorkSessionEntryOutcome outcome) =>
        outcome.Entry is { } entry
            ? new WorkSessionEntryAnswerDto(WorkSessions.EntryDto(entry, WorkSessions.NoTodos))
            : Refused(outcome.Status, outcome.Message);

    private ObjectResult Refused(int status, string? message) => status switch
    {
        StatusCodes.Status404NotFound => NotFound(message),
        StatusCodes.Status400BadRequest => BadRequest(message),
        StatusCodes.Status409Conflict => Conflict(message),
        _ => new ObjectResult(message) { StatusCode = status },
    };
}
