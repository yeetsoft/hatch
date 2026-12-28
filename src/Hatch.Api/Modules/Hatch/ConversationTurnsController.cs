using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A runner's side of a conversation (HA-3601): take the next turn, post the answer back in pieces,
/// end the turn. The person's side is <see cref="ConversationsController"/>.
/// </summary>
/// <remarks>
/// <para>A key only: a person has no turn to take. A key sees the conversations on its own runner and
/// no others; a turn that is not on the caller's key reads as missing.</para>
///
/// <para>As the message claim (<see cref="IssueMessagesController"/>) does, every change that must
/// happen once is one conditional <c>UPDATE</c> that repeats "and still in the state I read", and a
/// row count of one is the proof this call made it. Two polls racing for one turn hand it out once;
/// an end that arrives twice counts its tokens once.</para>
/// </remarks>
[ApiController]
[Route("api/conversation-turns")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class ConversationTurnsController(
    HatchContext db, ICallerIdentity caller, TimeProvider time, RunnerTakeovers takeovers, RunnerWake? wake = null) : ControllerBase
{
    /// <summary>The most pieces one post takes.</summary>
    public const int MaxPieces = 200;

    private const string NotAKey = "a conversation turn is the runner's key's, not a person's";

    /// <summary>How long a claimed turn is quiet before a listener asking for work shows it was dropped.</summary>
    internal static readonly TimeSpan OrphanAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The oldest queued turn on a conversation of this key that <c>where</c> may take, claimed. A
    /// conversation is pinned to the first machine that takes one of its turns, and only that machine
    /// takes the rest. With <c>wait</c> (seconds, at most <see cref="ConversationsController.MaxWaitSeconds"/>)
    /// it holds the request until a turn is queued; where none is, 204. A key whose conversations
    /// are switched off is handed none, and its wait is held all the same.
    /// </summary>
    /// <remarks>
    /// A listener runs one turn at a time and asks only when it has none, so a turn this machine
    /// still holds that has been quiet past <see cref="OrphanAfter"/> was dropped: it is ended as
    /// cut off.
    /// </remarks>
    [HttpGet("next")]
    [HeldOpen(ConversationsController.MaxWaitSeconds)]
    public async Task<ActionResult<ConversationTurnDto>> Next(
        [FromQuery] string? where = null, [FromQuery] int wait = 0, CancellationToken ct = default)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);

        var machine = where?.Trim();
        if (WhereRefusal(machine) is { } refusal) return BadRequest(refusal);

        await CutOrphansAsync(key.Id, machine, ct);

        // Once, so an older runner that never asks for its takeover still sees one moved on.
        await takeovers.SettleAsync(key.Id, ct);

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Clamp(wait, 0, ConversationsController.MaxWaitSeconds));

        while (true)
        {
            // Taken before the look, so a turn queued during it is not missed.
            var watched = wake?.Watch(key.Id, RunnerWaitKind.Turns);
            if (await TakeAsync(key.Id, machine!, ct) is { } turn) return turn;

            var left = limit - waited.Elapsed;
            if (left <= TimeSpan.Zero) return NoContent();

            try { await RunnerWake.PauseAsync(watched, left, ct); }
            catch (OperationCanceledException) { return NoContent(); }
        }
    }

    /// <summary>
    /// The takeover this loop's machine is under, or 204 for none. With <c>wait</c> it holds the request
    /// until the answer differs from <c>seen</c> - <c>{id}:{state}:{when}</c>, empty for none.
    /// </summary>
    [HttpGet("takeover")]
    [HeldOpen(ConversationsController.MaxWaitSeconds)]
    public async Task<ActionResult<RunnerTakeoverDto>> Takeover(
        [FromQuery] string? where = null, [FromQuery] string? seen = null, [FromQuery] int wait = 0,
        CancellationToken ct = default)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);

        var machine = where?.Trim();
        if (WhereRefusal(machine) is { } refusal) return BadRequest(refusal);

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Clamp(wait, 0, ConversationsController.MaxWaitSeconds));

        while (true)
        {
            var watched = wake?.Watch(key.Id, RunnerWaitKind.Takeover);
            var open = await takeovers.SettleAsync(key.Id, ct);
            var at = open is null ? null : (await takeovers.LiveLoopsAsync(key.Id, ct)).LastOrDefault(s => s.Where == machine);
            var dto = open is not null && at is not null && RunnerTakeovers.HostOf(at) == open.Host
                ? RunnerTakeovers.ToLoopDto(open)
                : null;

            var now = dto is null ? "" : $"{dto.Id}:{dto.State}:{dto.When}";
            var left = limit - waited.Elapsed;
            if (now != (seen ?? "") || left <= TimeSpan.Zero) return dto is null ? NoContent() : dto;

            try { await RunnerWake.PauseAsync(watched, left, ct); }
            catch (OperationCanceledException) { return NoContent(); }
        }
    }

    /// <summary>A loop saying it has stood down. The takeover is held once every live loop on the machine has.</summary>
    [HttpPost("takeover/{id:guid}/standing")]
    public async Task<IActionResult> Standing(
        Guid id, [FromBody] ConversationTakeoverStandingRequest? request, CancellationToken ct)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);

        var machine = request?.Where?.Trim();
        if (WhereRefusal(machine) is { } refusal) return BadRequest(refusal);

        await takeovers.SettleAsync(key.Id, ct);

        var takeover = await db.RunnerTakeovers.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id && t.ApiKeyId == key.Id, ct);
        if (takeover is null) return NotFound();
        if (takeover.EndedAt is not null || takeover.EndingAt is not null) return Conflict("the takeover is ending");

        if ((await takeovers.LiveLoopsAsync(key.Id, ct)).LastOrDefault(s => s.Where == machine) is not { } session)
            return Conflict("no live loop is running there");
        if (RunnerTakeovers.HostOf(session) != takeover.Host) return NotFound();

        await db.RunnerSessions.Where(s => s.Id == session.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.HoldingTakeoverId, (Guid?)id), ct);
        await takeovers.SettleAsync(key.Id, ct);

        return NoContent();
    }

    /// <summary>
    /// A loop saying it has gone back to its own work, with what it left. Accepted after the takeover
    /// has ended, and a repeat writes nothing.
    /// </summary>
    [HttpPost("takeover/{id:guid}/returned")]
    public async Task<IActionResult> Returned(
        Guid id, [FromBody] ConversationTakeoverReturnedRequest? request, CancellationToken ct)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);

        var machine = request?.Where?.Trim();
        if (WhereRefusal(machine) is { } refusal) return BadRequest(refusal);

        // Judged first, so that a quiet one says so on the line.
        await takeovers.SettleAsync(key.Id, ct);

        var takeover = await db.RunnerTakeovers.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id && t.ApiKeyId == key.Id, ct);
        if (takeover is null) return NotFound();

        var cleared = await db.RunnerSessions
            .Where(s => s.ApiKeyId == key.Id && s.Where == machine && s.HoldingTakeoverId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.HoldingTakeoverId, (Guid?)null), ct);

        var report = request?.Report?.Trim();
        if (cleared > 0 && (takeover.HeldAt is not null || !string.IsNullOrEmpty(report)))
        {
            var body = takeover.EndWhy == EfHatchRunnerTakeover.Quiet
                ? $"Given back after {(int)RunnerTakeovers.Quiet.TotalMinutes} quiet minutes."
                    + (string.IsNullOrEmpty(report) ? "" : $"\n{report}")
                : string.IsNullOrEmpty(report) ? "Given back." : report;

            await takeovers.AppendAsync(takeover.ConversationId, EfHatchConversationEvent.Returned,
                Cut(body, EfHatchConversationEvent.MaxBodyLength), ct);
        }

        await takeovers.SettleAsync(key.Id, ct);

        return NoContent();
    }

    /// <summary>
    /// Appends what the agent did and said, and answers whether a person asked the turn to stop. A
    /// turn that already ended is told to stop and takes nothing.
    /// </summary>
    [HttpPost("{turnId:guid}/pieces")]
    public async Task<ActionResult<ConversationPiecesResponse>> Pieces(
        Guid turnId, [FromBody] ConversationPiecesRequest? request, CancellationToken ct)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);

        var pieces = request?.Pieces;
        if (pieces is null) return BadRequest("pieces is required");
        if (pieces.Count > MaxPieces) return BadRequest($"pieces is at most {MaxPieces} at a time");
        foreach (var piece in pieces)
            if (piece.Kind is null || Array.IndexOf(EfHatchConversationEvent.PieceKinds, piece.Kind) < 0 || piece.Body is null)
                return BadRequest($"a piece has a kind of {string.Join(", ", EfHatchConversationEvent.PieceKinds)} and a body");

        if (await OwnTurnAsync(turnId, key.Id, ct) is not { } turn) return NotFound();
        if (turn.State == EfHatchConversationTurn.Ended) return new ConversationPiecesResponse(true);
        if (turn.State != EfHatchConversationTurn.Claimed) return Conflict("the turn has not been taken");

        var now = time.GetUtcNow();
        foreach (var piece in pieces)
            db.ConversationEvents.Add(new EfHatchConversationEvent
            {
                ConversationId = turn.ConversationId,
                TurnId = turn.Id,
                Kind = piece.Kind!,
                Body = Cut(piece.Body!, EfHatchConversationEvent.MaxBodyLength),
                At = now,
            });
        if (pieces.Count > 0) await db.SaveChangesAsync(ct);

        await KeepSessionAsync(turn.ConversationId, request?.AgentSessionId, now, ct);

        // Read again: a person may have asked to stop while the pieces were being written.
        var stop = await db.ConversationTurns.AsNoTracking()
            .Where(t => t.Id == turnId)
            .Select(t => t.StopRequested || t.State == EfHatchConversationTurn.Ended)
            .FirstAsync(ct);

        return new ConversationPiecesResponse(stop);
    }

    /// <summary>
    /// Ends the turn and counts its tokens and cost into the conversation - once. A second call for a
    /// turn that has already ended answers 200 and changes nothing.
    /// </summary>
    [HttpPost("{turnId:guid}/end")]
    public async Task<IActionResult> End(Guid turnId, [FromBody] ConversationEndRequest? request, CancellationToken ct)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key) return StatusCode(403, NotAKey);

        var outcome = request?.Outcome;
        if (outcome is null || Array.IndexOf(EfHatchConversationTurn.Outcomes, outcome) < 0)
            return BadRequest($"outcome is one of {string.Join(", ", EfHatchConversationTurn.Outcomes)}");
        if (request!.Tokens < 0 || request.Cost < 0) return BadRequest("tokens and cost are not negative");

        if (await OwnTurnAsync(turnId, key.Id, ct) is not { } turn) return NotFound();

        var now = time.GetUtcNow();
        var tokens = request.Tokens;
        var cost = request.Cost;

        var ended = await db.ConversationTurns
            .Where(t => t.Id == turnId && t.State != EfHatchConversationTurn.Ended)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.State, EfHatchConversationTurn.Ended)
                .SetProperty(t => t.Outcome, outcome)
                .SetProperty(t => t.Tokens, tokens)
                .SetProperty(t => t.Cost, cost)
                .SetProperty(t => t.EndedAt, (DateTimeOffset?)now), ct);

        // Only the call that ended it counts it.
        if (ended == 1)
        {
            await db.Conversations.Where(c => c.Id == turn.ConversationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Tokens, c => c.Tokens + tokens)
                    .SetProperty(c => c.Cost, c => c.Cost + cost)
                    .SetProperty(c => c.UpdatedAt, now), ct);

            var error = request.Error?.Trim();
            if (!string.IsNullOrEmpty(error))
                db.ConversationEvents.Add(new EfHatchConversationEvent
                {
                    ConversationId = turn.ConversationId,
                    TurnId = turn.Id,
                    Kind = EfHatchConversationEvent.Error,
                    Body = Cut(error, EfHatchConversationEvent.MaxBodyLength),
                    At = now,
                });
            if (outcome == EfHatchConversationTurn.Stopped)
                db.ConversationEvents.Add(new EfHatchConversationEvent
                {
                    ConversationId = turn.ConversationId,
                    TurnId = turn.Id,
                    Kind = EfHatchConversationEvent.Stopped,
                    Body = "stopped",
                    At = now,
                });
            if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        }

        await KeepSessionAsync(turn.ConversationId, request.AgentSessionId, now, ct);

        return Ok();
    }

    /// <summary>Ends the turns this key holds on <c>machine</c> that have been quiet past <see cref="OrphanAfter"/>.</summary>
    private async Task CutOrphansAsync(Guid apiKeyId, string machine, CancellationToken ct)
    {
        var claimed = await (
                from t in db.ConversationTurns.AsNoTracking()
                join c in db.Conversations.AsNoTracking() on t.ConversationId equals c.Id
                where t.State == EfHatchConversationTurn.Claimed && c.ApiKeyId == apiKeyId && c.Machine == machine
                select t)
            .ToListAsync(ct);
        if (claimed.Count == 0) return;

        var now = time.GetUtcNow();
        var signs = await ConversationTurnRules.LastSignsAsync(db, claimed, ct);
        foreach (var turn in claimed.Where(t => now - signs[t.Id] > OrphanAfter))
            await ConversationTurnRules.EndAsync(
                db, turn, EfHatchConversationTurn.Failed, EfHatchConversationEvent.Cut, ConversationTurnRules.RunnerGone, now, ct);
    }

    /// <summary>
    /// One pass of <see cref="Next"/>: the oldest queued turn this machine may take, or null. The claim
    /// is a conditional update, and only a count of one means it is this call's; the pin on the machine
    /// is a second, and a turn whose conversation turns out to be pinned elsewhere is put back.
    /// </summary>
    private async Task<ConversationTurnDto?> TakeAsync(Guid apiKeyId, string machine, CancellationToken ct)
    {
        var candidates = await (
                from t in db.ConversationTurns.AsNoTracking()
                join c in db.Conversations.AsNoTracking() on t.ConversationId equals c.Id
                where t.State == EfHatchConversationTurn.Queued
                      && c.ApiKeyId == apiKeyId
                      && (c.Machine == null || c.Machine == machine)
                      && !db.RunnerConfigs.Any(r => r.ApiKeyId == apiKeyId && r.ConversationsOff)
                orderby t.CreatedAt, t.Id
                select new { t.Id, t.ConversationId, t.Prompt, c.AgentSessionId })
            .Take(10)
            .ToListAsync(ct);

        // An empty look is the one statement above. Settled before any claim, since `writes` is judged from it.
        if (candidates.Count == 0) return null;
        var takeover = await takeovers.SettleAsync(apiKeyId, ct);

        foreach (var candidate in candidates)
        {
            var claimed = await db.ConversationTurns
                .Where(t => t.Id == candidate.Id && t.State == EfHatchConversationTurn.Queued)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.State, EfHatchConversationTurn.Claimed)
                    .SetProperty(t => t.ClaimedAt, (DateTimeOffset?)time.GetUtcNow()), ct);
            if (claimed != 1) continue;

            var pinned = await db.Conversations
                .Where(c => c.Id == candidate.ConversationId && c.Machine == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Machine, machine), ct);
            if (pinned == 0)
            {
                var pin = await db.Conversations.AsNoTracking()
                    .Where(c => c.Id == candidate.ConversationId)
                    .Select(c => c.Machine)
                    .FirstOrDefaultAsync(ct);
                if (pin != machine)
                {
                    await db.ConversationTurns
                        .Where(t => t.Id == candidate.Id && t.State == EfHatchConversationTurn.Claimed)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(t => t.State, EfHatchConversationTurn.Queued)
                            .SetProperty(t => t.ClaimedAt, (DateTimeOffset?)null), ct);
                    wake?.Raise(apiKeyId, RunnerWaitKind.Turns);
                    continue;
                }
            }

            var writes = takeover?.ConversationId == candidate.ConversationId
                && RunnerTakeovers.StateOf(takeover) == RunnerTakeovers.Held;

            return new ConversationTurnDto(
                candidate.Id, candidate.ConversationId, candidate.Prompt, candidate.AgentSessionId, writes);
        }

        return null;
    }

    /// <summary>The turn, if its conversation is on this key; anything else reads as missing.</summary>
    private async Task<EfHatchConversationTurn?> OwnTurnAsync(Guid turnId, Guid apiKeyId, CancellationToken ct) =>
        await (
                from t in db.ConversationTurns.AsNoTracking()
                join c in db.Conversations.AsNoTracking() on t.ConversationId equals c.Id
                where t.Id == turnId && c.ApiKeyId == apiKeyId
                select t)
            .FirstOrDefaultAsync(ct);

    /// <summary>Keeps the agent's session id where the conversation has none, so a later turn can resume it.</summary>
    private async Task KeepSessionAsync(Guid conversationId, string? agentSessionId, DateTimeOffset now, CancellationToken ct)
    {
        var id = agentSessionId?.Trim();
        if (string.IsNullOrEmpty(id)) id = null;
        if (id is not null)
        {
            id = Cut(id, EfHatchConversationTurn.MaxAgentSessionIdLength);
            await db.Conversations
                .Where(c => c.Id == conversationId && c.AgentSessionId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.AgentSessionId, id), ct);
        }

        await db.Conversations.Where(c => c.Id == conversationId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UpdatedAt, now), ct);
    }

    private static string? WhereRefusal(string? where) =>
        string.IsNullOrEmpty(where) ? "where is required"
        : where.Length > EfHatchConversationTurn.MaxMachineLength
            ? $"where is at most {EfHatchConversationTurn.MaxMachineLength} characters"
            : null;

    private static string Cut(string value, int max) => value.Length > max ? value[..max] : value;
}
