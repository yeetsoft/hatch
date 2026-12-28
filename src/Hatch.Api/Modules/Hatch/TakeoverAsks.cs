using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What asking for a runner's machine came to.</summary>
public enum TakeoverAsked
{
    /// <summary>A takeover was opened.</summary>
    Started,

    /// <summary>One this conversation asked <c>after</c> was changed to <c>now</c>.</summary>
    Hurried,

    /// <summary>This conversation's takeover was already open, and the ask changed nothing.</summary>
    Unchanged,

    /// <summary>The board would not: <see cref="TakeoverAsk.Words"/> says why.</summary>
    Refused,
}

/// <summary>The answer to <see cref="TakeoverAsks.AskAsync"/>. <paramref name="Words"/> is a sentence where the ask was refused.</summary>
public sealed record TakeoverAsk(TakeoverAsked Result, string? Words = null)
{
    public static TakeoverAsk Refuse(string words) => new(TakeoverAsked.Refused, words);
}

/// <summary>
/// Asking for the machine a conversation's runner is on (HA-3605), for a person already judged to
/// be the runner's owner. The page's button and a chat button both come here, so the board says the
/// same thing to each.
/// </summary>
public sealed class TakeoverAsks(
    HatchContext db, TimeProvider time, Runners runners, IssueClaims claims, RunnerTakeovers takeovers,
    RunnerWake? wake = null)
{
    /// <summary>
    /// Asks for the machine, <c>after</c> the ticket its loop holds or <c>now</c>. Asking again with
    /// <c>now</c> hurries one that was asked <c>after</c>; any other repeat changes nothing.
    /// </summary>
    /// <param name="key">The conversation's runner key, which the caller has found live or not.</param>
    public async Task<TakeoverAsk> AskAsync(EfHatchConversation conversation, EfApiKey? key, string when, CancellationToken ct)
    {
        var id = conversation.Id;
        var now = time.GetUtcNow();
        if (key is null || !key.IsLive(now)) return TakeoverAsk.Refuse("the runner's key is revoked");

        if (await takeovers.SettleAsync(key.Id, ct) is { } open)
        {
            if (open.ConversationId != id) return TakeoverAsk.Refuse("another conversation has taken over this runner");
            if (open.EndingAt is not null) return TakeoverAsk.Refuse("the runner is still going back to its loop");

            if (when == EfHatchRunnerTakeover.Now && open.When != EfHatchRunnerTakeover.Now)
            {
                var hurried = await db.RunnerTakeovers.Where(t => t.Id == open.Id && t.EndedAt == null && t.When != EfHatchRunnerTakeover.Now)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.When, EfHatchRunnerTakeover.Now), ct);
                if (hurried == 1) wake?.Raise(key.Id, RunnerWaitKind.Takeover);
                return new(hurried == 1 ? TakeoverAsked.Hurried : TakeoverAsked.Unchanged);
            }

            return new(TakeoverAsked.Unchanged);
        }

        if (await db.RunnerConfigs.AnyAsync(c => c.ApiKeyId == key.Id && c.ConversationsOff, ct))
            return TakeoverAsk.Refuse($"conversations are switched off for {key.Name}");

        var loops = await takeovers.LiveLoopsAsync(key.Id, ct);
        var held = await runners.HeldAsync(db, claims, now, ct);

        // With no session offering conversations, any live one says why.
        var machine = RunnerTakeovers.MachineFor(conversation.Machine, loops, where => held.ContainsKey((key.Name, where)))
            ?? loops.FirstOrDefault(s => !string.IsNullOrEmpty(s.Where))?.Where;
        if (Refusal(machine, loops) is { } refusal) return TakeoverAsk.Refuse(refusal);

        if (conversation.Machine is null)
        {
            await db.Conversations.Where(c => c.Id == id && c.Machine == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Machine, machine), ct);

            // A turn taken in the meantime may have pinned it elsewhere.
            var pinned = await db.Conversations.AsNoTracking().Where(c => c.Id == id).Select(c => c.Machine).FirstOrDefaultAsync(ct);
            if (pinned != machine)
            {
                machine = pinned;
                if (Refusal(machine, loops) is { } elsewhere) return TakeoverAsk.Refuse(elsewhere);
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
            db.ChangeTracker.Clear();
            if (await takeovers.OpenAsync(key.Id, ct) is null) throw;
            return TakeoverAsk.Refuse("another conversation has taken over this runner");
        }

        wake?.Raise(key.Id, RunnerWaitKind.Takeover);
        return new(TakeoverAsked.Started);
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
}
