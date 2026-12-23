using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What kind of refusal a conversation rule gave; a caller maps it to its own answer.</summary>
public enum ConversationRefusalKind
{
    /// <summary>No such runner or conversation for this person.</summary>
    NotFound,

    /// <summary>The runner or the conversation is in a state that cannot take it now.</summary>
    Conflict,

    /// <summary>The request itself is wrong.</summary>
    BadRequest,
}

/// <summary>A conversation rule said no: the kind, and the sentence a person reads.</summary>
public sealed record ConversationRefusal(ConversationRefusalKind Kind, string Words);

/// <summary>A runner as a conversation sees it; the one rule behind the runners route and each conversation's own state.</summary>
/// <remarks><c>KeyId</c> names the runner's key, which does not change when the runner is renamed.</remarks>
public sealed record ConversationRunnerView(
    string Name, string State, string? Where, string? Agent, string? ClaimKey, string? Why,
    DateTimeOffset? LastSeenAt, bool Live, bool Paused, DateTimeOffset? ExhaustedUntil, string? AgentDownKind, bool Revoked,
    Guid KeyId);

/// <summary>
/// The rules of a conversation with an agent on a runner, for a person the caller names: which runners
/// are theirs and what state each is in, starting a conversation, and sending a message. The
/// Assistant page reaches them through <see cref="ConversationsController"/>; a chat handler passes
/// the person a link belongs to. Nothing here reads a caller.
/// </summary>
/// <remarks>
/// The wall is read from <see cref="AuthOptions"/>. With it off, every runner is the person's, as
/// <see cref="RunnersController.Yours"/> says.
/// </remarks>
public class ConversationService(
    HatchContext db, IOptions<AuthOptions> auth, IAuthService keys,
    RunnerSessions sessions, TimeProvider time, Runners runners, IssueClaims claims, RunnerWake? wake = null)
{
    /// <summary>
    /// The runners this person can talk to: their own, with a live key, each one <c>idle</c> where a
    /// live session that offers conversations is free, <c>working</c> where every such session is
    /// on a ticket, and <c>off</c> where none offers them or the owner switched them off. Idle
    /// first, then working, then off, by name.
    /// </summary>
    public async Task<IReadOnlyList<ConversationRunnerView>> RunnersOfAsync(EfPerson? person, CancellationToken ct)
    {
        var wallEnabled = auth.Value.Enabled;
        var now = time.GetUtcNow();

        var held = await runners.HeldAsync(db, claims, now, ct);
        var joined = await Runner.JoinAsync(db, keys, ct);

        return joined
            .Where(r => r.Key is { } k && RunnersController.Yours(k.OwnerPersonId, wallEnabled, person) && k.IsLive(now))
            .Select(r => ViewOf(r, null, held, now))
            .OrderBy(v => v.State == "idle" ? 0 : v.State == "working" ? 1 : 2)
            .ThenBy(v => v.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The live keys this person owns, by key id, each with its current name: the runners a person may
    /// choose, whether or not a session is up. With the wall off every live key is theirs. A rename
    /// shows here and a revoked key does not.
    /// </summary>
    public async Task<Dictionary<Guid, string>> LiveRunnerNamesAsync(Guid personId, CancellationToken ct)
    {
        var wallEnabled = auth.Value.Enabled;
        var now = time.GetUtcNow();

        return (await keys.ListApiKeysAsync(ct))
            .Where(k => k.IsLive(now) && (!wallEnabled || k.OwnerPersonId == personId))
            .ToDictionary(k => k.Id, k => k.Name);
    }

    /// <summary>
    /// Starts a conversation on <c>runner</c>, which must be the person's own and have a live
    /// session that offers conversations. Answers the new id, or a refusal: not found for a runner
    /// that is not theirs, a conflict for one whose key is revoked or whose owner switched
    /// conversations off for it.
    /// </summary>
    public async Task<(Guid? Id, ConversationRefusal? Refusal)> StartAsync(EfPerson? person, string runner, CancellationToken ct)
    {
        var name = runner.Trim();
        var wallEnabled = auth.Value.Enabled;

        var aggregate = (await Runner.JoinAsync(db, keys, ct)).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
        if (aggregate?.Key is not { } key || !RunnersController.Yours(key.OwnerPersonId, wallEnabled, person))
            return (null, new(ConversationRefusalKind.NotFound, ""));

        var now = time.GetUtcNow();
        if (!key.IsLive(now)) return (null, new(ConversationRefusalKind.Conflict, $"{name}'s key is revoked"));
        if (aggregate.Config?.ConversationsOff == true) return (null, new(ConversationRefusalKind.Conflict, SwitchedOffFor(name)));

        var live = (aggregate.Sessions ?? []).Where(s => sessions.IsLive(s, now)).OrderBy(s => s.Id).ToList();
        if (!live.Any(s => s.Conversations == true))
            return (null, new(ConversationRefusalKind.Conflict,
                live.Select(s => s.ConversationsWhy).FirstOrDefault(w => !string.IsNullOrEmpty(w))
                ?? "this runner does not offer conversations"));

        var conversation = new EfHatchConversation
        {
            Id = Guid.NewGuid(),
            PersonId = person?.Id,
            ApiKeyId = key.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync(ct);

        return (conversation.Id, null);
    }

    /// <summary>
    /// Sends a message into a conversation the caller has already shown to be the person's: it joins
    /// the transcript and becomes a turn a runner takes. Refused as a conflict where the runner's key
    /// is revoked or its conversations are switched off, and while a turn is open - but first, an open
    /// turn that is cut off, or whose runner has no live session left, is ended as failed, so a runner
    /// that went away does not hold the conversation shut. <c>subject</c> - the key of the issue the
    /// person has in view - is added to the first turn's prompt only: the transcript and the title
    /// keep what was typed, and a later message carries nothing. Null where it was sent.
    /// </summary>
    public async Task<ConversationRefusal?> SendAsync(EfHatchConversation c, string text, string? subject, CancellationToken ct)
    {
        var id = c.Id;

        // Only the first message of a conversation says what the person is looking at.
        var first = subject is not null && !await db.ConversationTurns.AnyAsync(t => t.ConversationId == id, ct);
        var prompt = first ? $"{text}\n\nThe person is looking at {subject} on the board." : text;
        if (prompt.Length > EfHatchConversationTurn.MaxPromptLength)
            return new(ConversationRefusalKind.BadRequest, $"text is at most {EfHatchConversationTurn.MaxPromptLength} characters");

        var now = time.GetUtcNow();

        var runnerKey = await KeyOfAsync(c, ct);
        if (runnerKey is { } key)
        {
            if (!key.IsLive(now)) return new(ConversationRefusalKind.Conflict, $"{key.Name}'s key is revoked");
            if (await db.RunnerConfigs.AnyAsync(rc => rc.ApiKeyId == key.Id && rc.ConversationsOff, ct))
                return new(ConversationRefusalKind.Conflict, SwitchedOffFor(key.Name));
        }

        if (await OpenTurnAsync(id, ct) is { } open)
        {
            var own = await SessionsOfAsync(c, ct);
            if (!own.Any(s => sessions.IsLive(s, now)) || (await CutOffAsync([(c, open)], own, now, ct)).Contains(id))
            {
                // A turn a runner had reads as cut off; one that was never taken just went wrong.
                var kind = open.State == EfHatchConversationTurn.Claimed ? EfHatchConversationEvent.Cut : EfHatchConversationEvent.Error;
                await ConversationTurnRules.EndAsync(
                    db, open, EfHatchConversationTurn.Failed, kind, ConversationTurnRules.RunnerGone, now, ct);
            }
        }

        var turn = new EfHatchConversationTurn
        {
            Id = Guid.NewGuid(),
            ConversationId = id,
            Prompt = prompt,
            CreatedAt = now,
        };
        var said = new EfHatchConversationEvent
        {
            ConversationId = id,
            TurnId = turn.Id,
            Kind = EfHatchConversationEvent.User,
            Body = text,
            At = now,
        };
        db.ConversationTurns.Add(turn);
        db.ConversationEvents.Add(said);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The filtered unique index: another turn is open. Anything else surfaces as it would.
            if (await OpenTurnAsync(id, ct) is null) throw;

            // Let go of what was refused, or the next save on this context would make the turn after all.
            db.Entry(turn).State = EntityState.Detached;
            db.Entry(said).State = EntityState.Detached;
            return new(ConversationRefusalKind.Conflict, "a turn is running");
        }

        // The turn is committed: wake a runner waiting for one on this copy.
        if (runnerKey is not null) wake?.Raise(runnerKey.Id, RunnerWaitKind.Turns);

        await db.Conversations.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, now), ct);

        // The first message names the conversation; a rename, or a second message, never reaches it.
        var title = TitleFrom(text);
        await db.Conversations.Where(x => x.Id == id && x.Title == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Title, title), ct);

        return null;
    }

    /// <summary>The verb a receipt shows for each kind of change a turn can make to the board.</summary>
    private static readonly (string Kind, string Verb)[] ReceiptVerbs =
    [
        (EfHatchIssueEvent.Created, "Filed"),
        (EfHatchIssueEvent.Commented, "Commented on"),
        (EfHatchIssueEvent.Asked, "Asked a question on"),
        (EfHatchIssueEvent.Respecified, "Wrote the Specification of"),
        (EfHatchIssueEvent.StatusChanged, "Moved"),
    ];

    /// <summary>
    /// What a conversation's turns did to the board, oldest first, from the board's own events. A ticket
    /// that is gone, or that the context's reader cannot see, has no row. <c>projectIds</c> narrows it
    /// further to tickets in those projects, for a reader the context knows nothing of, such as a chat
    /// channel; null narrows nothing.
    /// </summary>
    public async Task<List<ConversationReceiptDto>> ReceiptsAsync(
        Guid id, IReadOnlyCollection<int>? projectIds, CancellationToken ct)
    {
        var kinds = ReceiptVerbs.Select(v => v.Kind).ToArray();
        var events = db.IssueEvents.AsNoTracking().Where(e => e.ConversationId == id && kinds.Contains(e.Kind));
        if (projectIds is not null) events = events.Where(e => projectIds.Contains(e.Issue!.ProjectId));

        var rows = await events
            .OrderBy(e => e.Id)
            .Select(e => new
            {
                e.Id, e.Kind, e.At,
                ProjectKey = e.Issue!.Project!.Key, e.Issue.Number, e.Issue.Type, e.Issue.Title,
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var now = time.GetUtcNow();
        var turns = await db.ConversationTurns.AsNoTracking()
            .Where(t => t.ConversationId == id)
            .Select(t => new { t.Id, t.CreatedAt, t.EndedAt })
            .ToListAsync(ct);

        // A turn's span does not overlap another's, so the first that holds the moment is the one.
        Guid? TurnAt(DateTimeOffset at) =>
            turns.Where(t => t.CreatedAt <= at && at <= (t.EndedAt ?? now)).Select(t => (Guid?)t.Id).FirstOrDefault();

        return rows
            .Select(r => new ConversationReceiptDto(
                r.Id, TurnAt(r.At), ReceiptVerbs.First(v => v.Kind == r.Kind).Verb,
                IssueKey.Format(r.ProjectKey, r.Number), r.Type, r.Title, r.At))
            .ToList();
    }

    /// <summary>Every keyed runner, by key id. Joins once.</summary>
    public async Task<Dictionary<Guid, Runner>> KeyedRunnersAsync(CancellationToken ct) =>
        (await Runner.JoinAsync(db, keys, ct)).Where(r => r.Key is not null).ToDictionary(r => r.Key!.Id);

    /// <summary>The conversation's runner as it sees it, or null where no key answers to it.</summary>
    public ConversationRunnerView? ViewFor(
        EfHatchConversation conversation, Dictionary<Guid, Runner> keyed,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> held, DateTimeOffset now) =>
        keyed.TryGetValue(conversation.ApiKeyId, out var runner) ? ViewOf(runner, conversation.Machine, held, now) : null;

    /// <summary>
    /// A runner judged by the sessions at <c>machine</c>, or by all of them where it is null: a
    /// conversation pinned to a machine can run nowhere else. In order: off where the key is
    /// revoked; off with the session's own reason where live sessions offer no conversations; off
    /// where the owner switched them off; else idle where an offering session holds no ticket,
    /// working where each holds one, and off where none is live.
    /// </summary>
    /// <remarks>
    /// Paused, exhausted and agent-down are said only where every offering session says so, since
    /// one that does not can still take the turn. A pause the board wrote is not a pause here.
    /// </remarks>
    public ConversationRunnerView ViewOf(
        Runner runner, string? machine,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> held, DateTimeOffset now)
    {
        var key = runner.Key!;
        var revoked = !key.IsLive(now);
        var there = (runner.Sessions ?? []).Where(s => machine is null || s.Where == machine).ToList();
        var live = revoked ? [] : there.Where(s => sessions.IsLive(s, now)).OrderBy(s => s.Id).ToList();
        var offering = live.Where(s => s.Conversations == true).ToList();
        var switchedOff = runner.Config?.ConversationsOff == true;

        var idle = offering.FirstOrDefault(s => !held.ContainsKey((key.Name, s.Where ?? "")));
        var shown = idle ?? offering.FirstOrDefault() ?? live.FirstOrDefault();

        (string State, string? ClaimKey, string? Why) said =
            revoked ? ("off", null, null)
            : live.Count > 0 && offering.Count == 0
                ? ("off", null, live.Select(s => s.ConversationsWhy).FirstOrDefault(w => !string.IsNullOrEmpty(w)))
            : switchedOff ? ("off", null, "switched off on the Runners page")
            : idle is not null ? ("idle", null, null)
            : offering.Count > 0 ? ("working", held[(key.Name, offering[0].Where ?? "")].Key, null)
            : ("off", null, null);

        var exhausted = offering.Count > 0 && offering.All(s => s.ExhaustedUntil > now);
        var agentDown = offering.Count > 0 && offering.All(s =>
            s.AgentDownKind is RunnerAgentDownKinds.SignedOut or RunnerAgentDownKinds.NotStarting && s.AgentDownUntil > now);

        return new(
            key.Name, said.State, shown?.Where, shown?.Agent, said.ClaimKey, said.Why,
            LastSeenAt: machine is null ? runner.LastSeenAt : there.Max(s => (DateTimeOffset?)s.LastSeenAt),
            Live: live.Count > 0,
            Paused: offering.Count > 0 && offering.All(s => s.State == RunnerStates.Paused),
            ExhaustedUntil: exhausted ? offering.Min(s => s.ExhaustedUntil) : null,
            AgentDownKind: agentDown ? offering[0].AgentDownKind : null,
            Revoked: revoked,
            KeyId: key.Id);
    }

    public static ConversationRunnerDto ToRunnerDto(ConversationRunnerView v) =>
        new(v.Name, v.State, v.Where, v.Agent, v.ClaimKey, v.Why,
            v.LastSeenAt, v.Live, v.Paused, v.ExhaustedUntil, v.AgentDownKind, v.Revoked);

    internal async Task<EfApiKey?> KeyOfAsync(EfHatchConversation conversation, CancellationToken ct) =>
        (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == conversation.ApiKeyId);

    internal Task<EfHatchConversationTurn?> OpenTurnAsync(Guid id, CancellationToken ct) =>
        db.ConversationTurns.AsNoTracking()
            .FirstOrDefaultAsync(t => t.ConversationId == id && t.State != EfHatchConversationTurn.Ended, ct);

    internal Task<List<EfHatchRunnerSession>> SessionsOfAsync(EfHatchConversation conversation, CancellationToken ct) =>
        db.RunnerSessions.AsNoTracking().Where(s => s.ApiKeyId == conversation.ApiKeyId).ToListAsync(ct);

    /// <summary>
    /// Which of these conversations have an open turn that is cut off: a runner took it, no session
    /// of its key at its machine is live, and it has been quiet past the runner-gone limit.
    /// </summary>
    internal async Task<HashSet<Guid>> CutOffAsync(
        IReadOnlyCollection<(EfHatchConversation Conversation, EfHatchConversationTurn Turn)> open,
        IReadOnlyCollection<EfHatchRunnerSession> their, DateTimeOffset now, CancellationToken ct)
    {
        var silent = open
            .Where(o => o.Turn.State == EfHatchConversationTurn.Claimed && !their.Any(s =>
                s.ApiKeyId == o.Conversation.ApiKeyId && s.Where == o.Conversation.Machine && sessions.IsLive(s, now)))
            .Select(o => o.Turn)
            .ToList();
        if (silent.Count == 0) return [];

        var signs = await ConversationTurnRules.LastSignsAsync(db, silent, ct);
        var cutoff = runners.Cutoff(now);

        return silent.Where(t => signs[t.Id] < cutoff).Select(t => t.ConversationId).ToHashSet();
    }

    internal static string SwitchedOffFor(string name) => $"conversations are switched off for {name}";

    /// <summary>
    /// The first non-blank line of a first message, its whitespace collapsed, cut at
    /// <see cref="TitleLength"/> characters on a word with an ellipsis where it was cut.
    /// </summary>
    internal static string TitleFrom(string text)
    {
        var line = text.Split('\n')
            .Select(l => Regex.Replace(l, @"\s+", " ").Trim())
            .FirstOrDefault(l => l.Length > 0) ?? "";
        if (line.Length <= TitleLength) return line;

        var at = line.LastIndexOf(' ', TitleLength);
        if (at <= 0)
        {
            at = TitleLength;
            if (char.IsHighSurrogate(line[at - 1])) at--;
        }
        return line[..at].TrimEnd() + "…";
    }

    /// <summary>How much of a first message names its conversation.</summary>
    internal const int TitleLength = 60;
}
