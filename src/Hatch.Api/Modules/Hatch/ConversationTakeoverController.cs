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
    TimeProvider time, Runners runners, IssueClaims claims, RunnerTakeovers takeovers,
    RunnerWake? wake = null) : ControllerBase
{
    // The page's buttons and the chat's both ask through this one, so the board answers each the same way.
    private readonly TakeoverAsks asks = new(db, time, runners, claims, takeovers, wake);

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

        var asked = await asks.AskAsync(conversation, key, when, ct);
        return asked.Result == TakeoverAsked.Refused ? Conflict(asked.Words) : NoContent();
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

        return await takeovers.GiveBackAsync(conversation.ApiKeyId, id, apiKey is null, ct)
            ? NoContent()
            : Conflict(NoneOpen);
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

    private Task<EfHatchConversation?> FindAsync(Guid id, CancellationToken ct) =>
        db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);

    private async Task<EfApiKey?> KeyAsync(Guid id, CancellationToken ct) =>
        (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == id);
}
