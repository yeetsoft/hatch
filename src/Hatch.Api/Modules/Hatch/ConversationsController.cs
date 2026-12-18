using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person's side of a conversation with an agent on a runner they own (HA-3601): start one,
/// send a message, read the transcript as it grows, stop a turn. The runner's side is
/// <see cref="ConversationTurnsController"/>.
/// </summary>
/// <remarks>
/// <para>A person only: a key is refused, since a runner talking to itself is no conversation.
/// A conversation is its person's alone - not even an admin reads another's - and one that is
/// not the caller's reads as missing, so the route does not say which ids exist.</para>
///
/// <para>The one-open-turn rule lives in the database, on a filtered unique index, so two sends
/// that race cannot both succeed whatever the code does around them.</para>
/// </remarks>
[ApiController]
[Route("api/conversations")]
[RequireRole(PersonRole.User)]
public class ConversationsController(
    HatchContext db, ICallerIdentity caller, IOptions<AuthOptions> auth, IAuthService keys,
    RunnerSessions sessions, TimeProvider time) : ControllerBase
{
    /// <summary>The longest a read may wait for a new line.</summary>
    public const int MaxWaitSeconds = 25;

    /// <summary>How often a waiting read looks again.</summary>
    internal static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    private const int EventPage = 500;

    /// <summary>
    /// Starts a conversation on <c>runner</c>, which must be the caller's own and have a live
    /// session that offers conversations. Answers 201 with the new id.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ConversationStartedDto>> Start([FromBody] ConversationStartRequest? request, CancellationToken ct)
    {
        var name = request?.Runner?.Trim();
        if (string.IsNullOrEmpty(name)) return BadRequest("runner is required");

        var wallEnabled = auth.Value.Enabled;
        var callerPerson = wallEnabled ? await caller.PersonAsync(ct) : null;

        var aggregate = (await Runner.JoinAsync(db, keys, ct)).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
        if (aggregate?.Key is not { } key || !RunnersController.Yours(key.OwnerPersonId, wallEnabled, callerPerson))
            return NotFound();

        var now = time.GetUtcNow();
        if (!key.IsLive(now)) return Conflict($"{name}'s key is revoked");

        var live = (aggregate.Sessions ?? []).Where(s => sessions.IsLive(s, now)).OrderBy(s => s.Id).ToList();
        if (!live.Any(s => s.Conversations == true))
            return Conflict(live.Select(s => s.ConversationsWhy).FirstOrDefault(w => !string.IsNullOrEmpty(w))
                ?? "this runner does not offer conversations");

        var conversation = new EfHatchConversation
        {
            Id = Guid.NewGuid(),
            PersonId = callerPerson?.Id,
            ApiKeyId = key.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new ConversationStartedDto(conversation.Id));
    }

    /// <summary>The caller's own conversations, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ConversationDto>>> List(CancellationToken ct)
    {
        var wallEnabled = auth.Value.Enabled;
        var callerPerson = wallEnabled ? await caller.PersonAsync(ct) : null;

        var rows = db.Conversations.AsNoTracking().AsQueryable();
        if (wallEnabled)
        {
            if (callerPerson is null) return new List<ConversationDto>();
            var me = callerPerson.Id;
            rows = rows.Where(c => c.PersonId == me);
        }

        var list = await rows.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).ToListAsync(ct);
        var ids = list.Select(c => c.Id).ToList();
        var open = await db.ConversationTurns.AsNoTracking()
            .Where(t => ids.Contains(t.ConversationId) && t.State != EfHatchConversationTurn.Ended)
            .ToDictionaryAsync(t => t.ConversationId, ct);
        var names = await RunnerNamesAsync(ct);

        return list.Select(c => ToDto(c, open.GetValueOrDefault(c.Id), names, null)).ToList();
    }

    /// <summary>One conversation: its state, its totals and every line of it.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ConversationDto>> Get(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();

        var open = await OpenTurnAsync(id, ct);
        var events = await db.ConversationEvents.AsNoTracking()
            .Where(e => e.ConversationId == id)
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        return ToDto(conversation, open, await RunnerNamesAsync(ct), events.Select(ToEventDto).ToList());
    }

    /// <summary>
    /// The lines after <c>after</c>, oldest first. With <c>wait</c> (seconds, at most
    /// <see cref="MaxWaitSeconds"/>) it holds the request until one arrives, then answers at once;
    /// where none does, it answers an empty list.
    /// </summary>
    [HttpGet("{id:guid}/events")]
    public async Task<ActionResult<IReadOnlyList<ConversationEventDto>>> Events(
        Guid id, [FromQuery] long after = 0, [FromQuery] int wait = 0, CancellationToken ct = default)
    {
        if (await OwnAsync(id, ct) is null) return NotFound();

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Clamp(wait, 0, MaxWaitSeconds));

        while (true)
        {
            var rows = await db.ConversationEvents.AsNoTracking()
                .Where(e => e.ConversationId == id && e.Id > after)
                .OrderBy(e => e.Id)
                .Take(EventPage)
                .ToListAsync(ct);
            if (rows.Count > 0) return rows.Select(ToEventDto).ToList();

            var left = limit - waited.Elapsed;
            if (left <= TimeSpan.Zero) return new List<ConversationEventDto>();

            try { await Task.Delay(left < Poll ? left : Poll, ct); }
            catch (OperationCanceledException) { return new List<ConversationEventDto>(); }
        }
    }

    /// <summary>
    /// Sends a message: it joins the transcript and becomes a turn a runner takes. Refused 409 while
    /// a turn is open - and before that, a turn whose runner has no live session left is ended as
    /// failed, so a runner that went away does not hold the conversation shut.
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    public async Task<IActionResult> Send(Guid id, [FromBody] ConversationMessageRequest? request, CancellationToken ct)
    {
        var text = request?.Text;
        if (string.IsNullOrWhiteSpace(text)) return BadRequest("text is required");
        if (text.Length > EfHatchConversationTurn.MaxPromptLength)
            return BadRequest($"text is at most {EfHatchConversationTurn.MaxPromptLength} characters");

        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();

        var now = time.GetUtcNow();

        var open = await OpenTurnAsync(id, ct);
        if (open is not null)
        {
            var anyLive = (await db.RunnerSessions.AsNoTracking().Where(s => s.ApiKeyId == conversation.ApiKeyId).ToListAsync(ct))
                .Any(s => sessions.IsLive(s, now));
            if (!anyLive)
            {
                var ended = await db.ConversationTurns
                    .Where(t => t.Id == open.Id && t.State != EfHatchConversationTurn.Ended)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.State, EfHatchConversationTurn.Ended)
                        .SetProperty(t => t.Outcome, EfHatchConversationTurn.Failed)
                        .SetProperty(t => t.EndedAt, (DateTimeOffset?)now), ct);
                if (ended == 1)
                {
                    db.ConversationEvents.Add(new EfHatchConversationEvent
                    {
                        ConversationId = id,
                        TurnId = open.Id,
                        Kind = EfHatchConversationEvent.Error,
                        Body = "the runner stopped answering",
                        At = now,
                    });
                    await db.SaveChangesAsync(ct);
                }
            }
        }

        var turn = new EfHatchConversationTurn
        {
            Id = Guid.NewGuid(),
            ConversationId = id,
            Prompt = text,
            CreatedAt = now,
        };
        db.ConversationTurns.Add(turn);
        db.ConversationEvents.Add(new EfHatchConversationEvent
        {
            ConversationId = id,
            TurnId = turn.Id,
            Kind = EfHatchConversationEvent.User,
            Body = text,
            At = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The filtered unique index: another turn is open. Anything else surfaces as it would.
            if (await OpenTurnAsync(id, ct) is null) throw;
            return Conflict("a turn is running");
        }

        await db.Conversations.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UpdatedAt, now), ct);

        return NoContent();
    }

    /// <summary>
    /// Asks the open turn to stop. A queued turn ends at once; a claimed one is told on the runner's
    /// next post. Refused 409 where nothing is open.
    /// </summary>
    [HttpPost("{id:guid}/stop")]
    public async Task<IActionResult> Stop(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is null) return NotFound();
        if (await OpenTurnAsync(id, ct) is not { } open) return Conflict("no turn is running");

        var now = time.GetUtcNow();

        await db.ConversationTurns
            .Where(t => t.Id == open.Id && t.State != EfHatchConversationTurn.Ended)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.StopRequested, true), ct);

        var ended = await db.ConversationTurns
            .Where(t => t.Id == open.Id && t.State == EfHatchConversationTurn.Queued)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.State, EfHatchConversationTurn.Ended)
                .SetProperty(t => t.Outcome, EfHatchConversationTurn.Stopped)
                .SetProperty(t => t.EndedAt, (DateTimeOffset?)now), ct);

        if (ended == 1)
        {
            db.ConversationEvents.Add(new EfHatchConversationEvent
            {
                ConversationId = id,
                TurnId = open.Id,
                Kind = EfHatchConversationEvent.Stopped,
                Body = "stopped",
                At = now,
            });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    /// <summary>The conversation, if it is the caller's: the wall off, or the caller's own. An admin has no more access than anyone.</summary>
    private async Task<EfHatchConversation?> OwnAsync(Guid id, CancellationToken ct)
    {
        var wallEnabled = auth.Value.Enabled;
        var callerPerson = wallEnabled ? await caller.PersonAsync(ct) : null;

        var conversation = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        return conversation is not null && RunnersController.Yours(conversation.PersonId, wallEnabled, callerPerson)
            ? conversation
            : null;
    }

    private Task<EfHatchConversationTurn?> OpenTurnAsync(Guid id, CancellationToken ct) =>
        db.ConversationTurns.AsNoTracking()
            .FirstOrDefaultAsync(t => t.ConversationId == id && t.State != EfHatchConversationTurn.Ended, ct);

    private async Task<Dictionary<Guid, string>> RunnerNamesAsync(CancellationToken ct) =>
        (await keys.ListApiKeysAsync(ct)).ToDictionary(k => k.Id, k => k.Name);

    private static ConversationDto ToDto(
        EfHatchConversation c, EfHatchConversationTurn? open, Dictionary<Guid, string> names,
        IReadOnlyList<ConversationEventDto>? events) =>
        new(
            c.Id,
            names.GetValueOrDefault(c.ApiKeyId) ?? "",
            open is null ? "idle" : open.State == EfHatchConversationTurn.Queued ? "queued" : "running",
            open?.StopRequested == true,
            c.Tokens,
            c.Cost,
            c.CreatedAt,
            c.UpdatedAt,
            events);

    internal static ConversationEventDto ToEventDto(EfHatchConversationEvent e) => new(e.Id, e.TurnId, e.Kind, e.Body, e.At);
}
