using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Taking over the machine a conversation runs on, and giving it back (HA-3605). The loop's side is on
/// <see cref="ConversationTurnsController"/>; the rules are <see cref="RunnerTakeovers"/>'.
/// </summary>
/// <remarks>
/// A key is accepted because the agent in a conversation offers a takeover and may give one back;
/// each method says who it serves. Taking over is a person's alone, and the person is the runner's owner.
/// </remarks>
[ApiController]
[Route("api/conversations/{id:guid}/takeover")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class ConversationTakeoverController(
    HatchContext db, ICallerIdentity caller, IOptions<AuthOptions> auth, IAuthService keys,
    TimeProvider time, Runners runners, IssueClaims claims, RunnerTakeovers takeovers) : ControllerBase
{
    private const string NoneOpen = "no takeover is open";

    /// <summary>
    /// Asks for the machine, <c>after</c> the ticket its loop holds or <c>now</c>. Asking again with
    /// <c>now</c> hurries one that was asked <c>after</c>; any other repeat changes nothing.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Take(Guid id, [FromBody] ConversationTakeoverRequest? request, CancellationToken ct)
    {
        var when = request?.When;
        if (when is not (EfHatchRunnerTakeover.After or EfHatchRunnerTakeover.Now))
            return BadRequest($"when is {EfHatchRunnerTakeover.After} or {EfHatchRunnerTakeover.Now}");
        if (await caller.ApiKeyAsync(ct) is not null)
            return StatusCode(403, "taking over is a person's to ask, not a key's");

        var wallEnabled = auth.Value.Enabled;
        var person = wallEnabled ? await caller.PersonAsync(ct) : null;

        var conversation = await FindAsync(id, ct);
        if (conversation is null
            || !(RunnersController.Yours(conversation.PersonId, wallEnabled, person) || person?.Role >= PersonRole.Admin))
            return NotFound();

        var key = await KeyAsync(conversation.ApiKeyId, ct);
        if (!RunnersController.Yours(key?.OwnerPersonId, wallEnabled, person))
            return StatusCode(403, "only the runner's owner may take it over");

        var now = time.GetUtcNow();
        if (key is null || !key.IsLive(now)) return Conflict("the runner's key is revoked");

        if (await takeovers.SettleAsync(key.Id, ct) is { } open)
        {
            if (open.ConversationId != id) return Conflict("another conversation has taken over this runner");
            if (open.EndingAt is not null) return Conflict("the runner is still going back to its loop");

            if (when == EfHatchRunnerTakeover.Now)
                await db.RunnerTakeovers.Where(t => t.Id == open.Id && t.EndedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.When, EfHatchRunnerTakeover.Now), ct);

            return NoContent();
        }

        if (await db.RunnerConfigs.AnyAsync(c => c.ApiKeyId == key.Id && c.ConversationsOff, ct))
            return Conflict($"conversations are switched off for {key.Name}");

        var loops = await takeovers.LiveLoopsAsync(key.Id, ct);
        var held = await runners.HeldAsync(db, claims, now, ct);

        // With no session offering conversations, any live one says why.
        var machine = RunnerTakeovers.MachineFor(conversation.Machine, loops, where => held.ContainsKey((key.Name, where)))
            ?? loops.FirstOrDefault(s => !string.IsNullOrEmpty(s.Where))?.Where;
        if (Refusal(machine, loops) is { } refusal) return Conflict(refusal);

        if (conversation.Machine is null)
        {
            await db.Conversations.Where(c => c.Id == id && c.Machine == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Machine, machine), ct);

            // A turn taken in the meantime may have pinned it elsewhere.
            var pinned = (await FindAsync(id, ct))?.Machine;
            if (pinned != machine)
            {
                machine = pinned;
                if (Refusal(machine, loops) is { } elsewhere) return Conflict(elsewhere);
            }
        }

        db.RunnerTakeovers.Add(new EfHatchRunnerTakeover
        {
            Id = Guid.NewGuid(),
            ApiKeyId = key.Id,
            ConversationId = id,
            Host = RunnerTakeovers.HostOf(loops.Last(s => s.Where == machine)),
            When = when,
            AskedKey = RunnerTakeovers.OldestClaim(machine, loops, key.Name, held)?.Key,
            AskedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The filtered unique index: another takeover is open. Anything else surfaces as it would.
            if (await takeovers.OpenAsync(key.Id, ct) is null) throw;
            return Conflict("another conversation has taken over this runner");
        }

        return NoContent();
    }

    /// <summary>
    /// Gives the machine back: at once where no loop had yet stood down for good, else once each has
    /// put its trees right. A person giving it back also stops the open turn.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Give(Guid id, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } conversation) return NotFound();

        var apiKey = await caller.ApiKeyAsync(ct);
        if (apiKey is not null)
        {
            if (apiKey.Id != conversation.ApiKeyId) return NotFound();
        }
        else if (auth.Value.Enabled)
        {
            var person = await caller.PersonAsync(ct);
            var owner = (await KeyAsync(conversation.ApiKeyId, ct))?.OwnerPersonId;
            if (!(RunnersController.Yours(conversation.PersonId, true, person)
                    || RunnersController.Yours(owner, true, person)
                    || person?.Role >= PersonRole.Admin))
                return NotFound();
        }

        var open = await takeovers.SettleAsync(conversation.ApiKeyId, ct);
        if (open is null || open.ConversationId != id) return Conflict(NoneOpen);
        if (open.EndingAt is not null) return NoContent();

        var now = time.GetUtcNow();

        if (open.HeldAt is null)
        {
            var cancelled = await db.RunnerTakeovers
                .Where(t => t.Id == open.Id && t.HeldAt == null && t.EndedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.EndedAt, (DateTimeOffset?)now)
                    .SetProperty(t => t.EndWhy, EfHatchRunnerTakeover.Cancelled), ct);
            if (cancelled == 1) return NoContent();
        }

        await db.RunnerTakeovers
            .Where(t => t.Id == open.Id && t.EndingAt == null && t.EndedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.EndingAt, (DateTimeOffset?)now)
                .SetProperty(t => t.EndWhy, EfHatchRunnerTakeover.Given), ct);

        // The agent giving it back is inside the turn, and finishes it itself.
        if (apiKey is null)
        {
            var turn = await db.ConversationTurns.AsNoTracking()
                .FirstOrDefaultAsync(t => t.ConversationId == id && t.State != EfHatchConversationTurn.Ended, ct);
            if (turn is not null) await ConversationsController.StopTurnAsync(db, id, turn.Id, now, ct);
        }

        return NoContent();
    }

    /// <summary>The agent offering, inside an open turn, to take over. The conversation's runner key only.</summary>
    [HttpPost("offer")]
    public async Task<IActionResult> Offer(Guid id, CancellationToken ct)
    {
        if (await caller.ApiKeyAsync(ct) is not { } key)
            return StatusCode(403, "an offer is the runner's key's, not a person's");

        if (await FindAsync(id, ct) is not { } conversation || conversation.ApiKeyId != key.Id) return NotFound();

        var turn = await db.ConversationTurns.AsNoTracking()
            .FirstOrDefaultAsync(t => t.ConversationId == id && t.State != EfHatchConversationTurn.Ended, ct);
        if (turn is null) return Conflict("no turn is running");
        if (await takeovers.SettleAsync(key.Id, ct) is not null) return Conflict("a takeover is already open");

        await takeovers.AppendAsync(id, EfHatchConversationEvent.Offer, "Offered to take over", ct, turn.Id);

        return NoContent();
    }

    /// <summary>Why a press on <paramref name="machine"/> cannot be taken, in a sentence; null where it can.</summary>
    private static string? Refusal(string? machine, IReadOnlyList<EfHatchRunnerSession> loops)
    {
        if (machine is null || loops.LastOrDefault(s => s.Where == machine) is not { } at)
            return "the runner has stopped answering";
        if (at.Conversations != true)
            return string.IsNullOrEmpty(at.ConversationsWhy) ? "this runner does not offer conversations" : at.ConversationsWhy;

        return loops.Any(s => RunnerTakeovers.HostOf(s) == RunnerTakeovers.HostOf(at) && s.Takeovers != true)
            ? "a loop on that machine is too old to stand down; update it and try again"
            : null;
    }

    private Task<EfHatchConversation?> FindAsync(Guid id, CancellationToken ct) =>
        db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);

    private async Task<EfApiKey?> KeyAsync(Guid id, CancellationToken ct) =>
        (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == id);
}
