using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rules of a takeover (HA-3605): a conversation taking a runner's machine from its loop. The
/// person's routes are <see cref="ConversationTakeoverController"/>'s, the loop's are on
/// <see cref="ConversationTurnsController"/>.
/// </summary>
/// <remarks>
/// <para>Nothing here sweeps. A takeover is moved on by whoever reads it next, through
/// <see cref="SettleAsync"/>.</para>
///
/// <para>Every stamp is one conditional <c>UPDATE</c> that repeats "and not yet stamped", and the line
/// it puts in the transcript is added only by the call whose count was one, so two readers that race
/// write it once.</para>
/// </remarks>
public sealed class RunnerTakeovers(HatchContext db, RunnerSessions sessions, TimeProvider time, RunnerWake? wake = null)
{
    /// <summary>How long a held takeover may go with nothing said before it is given back.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(30);

    public const string Asked = "asked";
    public const string Held = "held";
    public const string Returning = "returning";

    /// <summary>Where an open takeover stands, in one word.</summary>
    public static string StateOf(EfHatchRunnerTakeover t) =>
        t.EndingAt is not null ? Returning : t.HeldAt is not null ? Held : Asked;

    /// <summary>The machine a session runs on; empty where it named none.</summary>
    public static string HostOf(EfHatchRunnerSession s) => s.Host ?? "";

    /// <summary>This key's loop sessions that are still answering, oldest first.</summary>
    public async Task<List<EfHatchRunnerSession>> LiveLoopsAsync(Guid apiKeyId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var open = await db.RunnerSessions.AsNoTracking()
            .Where(s => s.ApiKeyId == apiKeyId && s.EndedAt == null && s.Kind == EfHatchRunner.LoopKind)
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

        return open.Where(s => sessions.IsLive(s, now)).ToList();
    }

    /// <summary>
    /// The machine a press would take: the conversation's own where it has one, else one a live session
    /// offering conversations is free on, else any such session's. Null where no session offers them.
    /// </summary>
    /// <param name="pinned">The conversation's machine.</param>
    /// <param name="loops">The runner's live loop sessions.</param>
    /// <param name="busy">Whether the session at a <c>where</c> holds a ticket.</param>
    public static string? MachineFor(string? pinned, IReadOnlyList<EfHatchRunnerSession> loops, Func<string, bool> busy)
    {
        if (pinned is not null) return pinned;

        var offering = loops.Where(s => s.Conversations == true && !string.IsNullOrEmpty(s.Where)).ToList();
        return (offering.FirstOrDefault(s => !busy(s.Where!)) ?? offering.FirstOrDefault())?.Where;
    }

    /// <summary>
    /// The ticket longest held by any loop on the host <paramref name="machine"/> belongs to, or null
    /// where none holds one or no live loop is there.
    /// </summary>
    public static (string Key, DateTimeOffset? ClaimedAt)? OldestClaim(
        string? machine, IReadOnlyList<EfHatchRunnerSession> loops, string runner,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> held)
    {
        if (machine is null || loops.LastOrDefault(s => s.Where == machine) is not { } at) return null;

        var claims = loops
            .Where(s => HostOf(s) == HostOf(at) && held.ContainsKey((runner, s.Where ?? "")))
            .Select(s => held[(runner, s.Where ?? "")])
            .OrderBy(c => c.Claim.ClaimedAt)
            .ToList();

        return claims.Count == 0 ? null : (claims[0].Key, claims[0].Claim.ClaimedAt);
    }

    /// <summary>The ticket a takeover of this conversation's runner would take its loop off, or null.</summary>
    public (string Key, DateTimeOffset? ClaimedAt)? HostClaimFor(
        EfHatchConversation conversation, Dictionary<Guid, Runner> keyed,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> held, DateTimeOffset now)
    {
        if (!keyed.TryGetValue(conversation.ApiKeyId, out var runner) || !runner.Key!.IsLive(now)) return null;

        var name = runner.Key.Name;
        var loops = (runner.Sessions ?? [])
            .Where(s => s.Kind == EfHatchRunner.LoopKind && sessions.IsLive(s, now))
            .OrderBy(s => s.Id)
            .ToList();
        var machine = MachineFor(conversation.Machine, loops, where => held.ContainsKey((name, where)));

        return OldestClaim(machine, loops, name, held);
    }

    /// <summary>The runner's open takeover as it stands, unjudged.</summary>
    public Task<EfHatchRunnerTakeover?> OpenAsync(Guid apiKeyId, CancellationToken ct) =>
        db.RunnerTakeovers.AsNoTracking().FirstOrDefaultAsync(t => t.ApiKeyId == apiKeyId && t.EndedAt == null, ct);

    /// <summary>Moves the runner's open takeover on as far as the facts now allow, and returns it, or null where none is left open.</summary>
    public async Task<EfHatchRunnerTakeover?> SettleAsync(Guid apiKeyId, CancellationToken ct)
    {
        if (await OpenAsync(apiKeyId, ct) is not { } takeover) return null;

        var now = time.GetUtcNow();
        var id = takeover.Id;
        var loops = (await LiveLoopsAsync(apiKeyId, ct)).Where(s => HostOf(s) == takeover.Host).ToList();
        var machine = await db.Conversations.AsNoTracking()
            .Where(c => c.Id == takeover.ConversationId)
            .Select(c => c.Machine)
            .FirstOrDefaultAsync(ct);

        // The conversation's own checkout stopped answering: nothing can run its turns.
        if (!loops.Any(s => s.Where == machine))
        {
            var gone = await db.RunnerTakeovers
                .Where(t => t.Id == id && t.EndedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.EndedAt, (DateTimeOffset?)now)
                    .SetProperty(t => t.EndWhy, EfHatchRunnerTakeover.Gone), ct);
            if (gone == 1)
            {
                await AppendAsync(takeover.ConversationId, EfHatchConversationEvent.Returned,
                    "The runner stopped answering, so the takeover ended.", ct);
                Changed(apiKeyId);
            }
            return null;
        }

        // Given back, and every loop has let go of it.
        if (takeover.EndingAt is not null && !loops.Any(s => s.HoldingTakeoverId == id))
        {
            var ended = await db.RunnerTakeovers
                .Where(t => t.Id == id && t.EndedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.EndedAt, (DateTimeOffset?)now), ct);
            if (ended == 1) Changed(apiKeyId);
            return null;
        }

        if (takeover.HeldAt is null && takeover.EndingAt is null && loops.All(s => s.HoldingTakeoverId == id))
        {
            var held = await db.RunnerTakeovers
                .Where(t => t.Id == id && t.HeldAt == null && t.EndingAt == null && t.EndedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.HeldAt, (DateTimeOffset?)now), ct);
            if (held == 1)
            {
                await AppendAsync(takeover.ConversationId, EfHatchConversationEvent.Takeover, TookOver(takeover), ct);
                Changed(apiKeyId);
            }
        }
        else if (takeover.HeldAt is { } heldAt && takeover.EndingAt is null
            && await IsQuietAsync(takeover.ConversationId, heldAt, now, ct))
        {
            var ending = await db.RunnerTakeovers
                .Where(t => t.Id == id && t.EndingAt == null && t.EndedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.EndingAt, (DateTimeOffset?)now)
                    .SetProperty(t => t.EndWhy, EfHatchRunnerTakeover.Quiet), ct);
            if (ending == 1) Changed(apiKeyId);
        }

        return await OpenAsync(apiKeyId, ct);
    }

    /// <summary>
    /// Gives the runner's open takeover back: at once where no loop had yet stood down for good, else
    /// once each has put its trees right. False where none is open, or where it is not
    /// <paramref name="conversationId"/>'s (null names no conversation, so any open one is given back).
    /// Giving back again while it is returning changes nothing and is true.
    /// </summary>
    /// <param name="stopsTurn">Whether the open turn is stopped too: a person giving it back does; the agent inside the turn finishes it itself.</param>
    public async Task<bool> GiveBackAsync(Guid apiKeyId, Guid? conversationId, bool stopsTurn, CancellationToken ct)
    {
        var open = await SettleAsync(apiKeyId, ct);
        if (open is null || (conversationId is { } id && open.ConversationId != id)) return false;
        if (open.EndingAt is not null) return true;

        var now = time.GetUtcNow();

        if (open.HeldAt is null)
        {
            var cancelled = await db.RunnerTakeovers
                .Where(t => t.Id == open.Id && t.HeldAt == null && t.EndedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.EndedAt, (DateTimeOffset?)now)
                    .SetProperty(t => t.EndWhy, EfHatchRunnerTakeover.Cancelled), ct);
            if (cancelled == 1)
            {
                Changed(apiKeyId);
                return true;
            }
        }

        var ending = await db.RunnerTakeovers
            .Where(t => t.Id == open.Id && t.EndingAt == null && t.EndedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.EndingAt, (DateTimeOffset?)now)
                .SetProperty(t => t.EndWhy, EfHatchRunnerTakeover.Given), ct);
        if (ending == 1) Changed(apiKeyId);

        if (stopsTurn)
        {
            var turn = await db.ConversationTurns.AsNoTracking()
                .FirstOrDefaultAsync(t => t.ConversationId == open.ConversationId && t.State != EfHatchConversationTurn.Ended, ct);
            if (turn is not null) await ConversationsController.StopTurnAsync(db, open.ConversationId, turn.Id, now, ct);
        }

        return true;
    }

    /// <summary>
    /// Tells a runner's waiting <c>takeover</c> on this copy that the answer changed. Called only
    /// once the stamp that changed it has committed (each is its own statement, not a transaction).
    /// </summary>
    internal void Changed(Guid apiKeyId) => wake?.Raise(apiKeyId, RunnerWaitKind.Takeover);

    /// <summary>Adds a line that belongs to the takeover rather than to a turn, unless it is an offer.</summary>
    public async Task AppendAsync(Guid conversationId, string kind, string body, CancellationToken ct, Guid turnId = default)
    {
        db.ConversationEvents.Add(new EfHatchConversationEvent
        {
            ConversationId = conversationId,
            TurnId = turnId,
            Kind = kind,
            Body = body,
            At = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    public static RunnerTakeoverDto ToLoopDto(EfHatchRunnerTakeover t) => new(t.Id, t.ConversationId, StateOf(t), t.When);

    private static string TookOver(EfHatchRunnerTakeover t) => t.AskedKey switch
    {
        null => "Took over",
        { } key when t.When == EfHatchRunnerTakeover.Now => $"Took over, {key} set aside · asked by you",
        { } key => $"Took over after {key} finished · asked by you",
    };

    /// <summary>No turn is open, and <see cref="Quiet"/> has passed since it was held, spoken to or last answered.</summary>
    private async Task<bool> IsQuietAsync(Guid conversationId, DateTimeOffset heldAt, DateTimeOffset now, CancellationToken ct)
    {
        var turns = db.ConversationTurns.AsNoTracking().Where(t => t.ConversationId == conversationId);
        if (await turns.AnyAsync(t => t.State != EfHatchConversationTurn.Ended, ct)) return false;

        var answered = await turns.MaxAsync(t => t.EndedAt, ct);
        var spoken = await db.ConversationEvents.AsNoTracking()
            .Where(e => e.ConversationId == conversationId && e.Kind == EfHatchConversationEvent.User)
            .MaxAsync(e => (DateTimeOffset?)e.At, ct);

        var last = heldAt;
        if (answered > last) last = answered.Value;
        if (spoken > last) last = spoken.Value;

        return now - last >= Quiet;
    }
}
