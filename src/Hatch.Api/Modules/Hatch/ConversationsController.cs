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
    RunnerSessions sessions, TimeProvider time, Runners runners, IssueClaims claims,
    RunnerTakeovers takeovers) : ControllerBase
{
    /// <summary>The longest a read may wait for a new line.</summary>
    public const int MaxWaitSeconds = 25;

    /// <summary>How often a waiting read looks again.</summary>
    internal static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    private const int EventPage = 500;

    private readonly ConversationService service = new(db, auth, keys, sessions, time, runners, claims);

    /// <summary>
    /// Starts a conversation on <c>runner</c>, which must be the caller's own and have a live
    /// session that offers conversations. Answers 201 with the new id. Refused 409 for a runner
    /// whose key is revoked or whose owner switched conversations off for it.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ConversationStartedDto>> Start([FromBody] ConversationStartRequest? request, CancellationToken ct)
    {
        var name = request?.Runner?.Trim();
        if (string.IsNullOrEmpty(name)) return BadRequest("runner is required");

        var callerPerson = auth.Value.Enabled ? await caller.PersonAsync(ct) : null;

        var (id, refusal) = await service.StartAsync(callerPerson, name, ct);
        if (refusal is not null) return Refuse(refusal);

        return StatusCode(StatusCodes.Status201Created, new ConversationStartedDto(id!.Value));
    }

    /// <summary>The caller's own conversations, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ConversationDto>>> List(CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } rows) return new List<ConversationDto>();

        var list = await rows.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).ToListAsync(ct);
        var ids = list.Select(c => c.Id).ToList();
        var taken = await TakeoversAsync(list, ct);
        var open = await db.ConversationTurns.AsNoTracking()
            .Where(t => ids.Contains(t.ConversationId) && t.State != EfHatchConversationTurn.Ended)
            .ToDictionaryAsync(t => t.ConversationId, ct);
        var now = time.GetUtcNow();
        var held = await runners.HeldAsync(db, claims, now, ct);
        var keyed = await service.KeyedRunnersAsync(ct);
        var unseen = await UnseenAsync(list, ct);
        var cut = await service.CutOffAsync(
            list.Where(c => open.ContainsKey(c.Id)).Select(c => (c, open[c.Id])).ToList(),
            keyed.Values.SelectMany(r => r.Sessions ?? []).ToList(), now, ct);

        return list.Select(c => ToDto(
            c, open.GetValueOrDefault(c.Id), service.ViewFor(c, keyed, held, now), unseen.Contains(c.Id), cut.Contains(c.Id), null,
            taken.GetValueOrDefault(c.Id), HostClaimFor(c, keyed, held, now))).ToList();
    }

    /// <summary>One conversation: its state, its totals and every line of it.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ConversationDto>> Get(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();

        // Before the lines, so that what settling writes is among them.
        var taken = await TakeoversAsync([conversation], ct);
        var open = await OpenTurnAsync(id, ct);
        var events = await db.ConversationEvents.AsNoTracking()
            .Where(e => e.ConversationId == id)
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        var now = time.GetUtcNow();
        var held = await runners.HeldAsync(db, claims, now, ct);
        var keyed = await service.KeyedRunnersAsync(ct);
        var unseen = await UnseenAsync([conversation], ct);
        var cut = await service.CutOffAsync(
            open is null ? [] : [(conversation, open)], keyed.GetValueOrDefault(conversation.ApiKeyId)?.Sessions ?? [], now, ct);

        return ToDto(
            conversation, open, service.ViewFor(conversation, keyed, held, now), unseen.Contains(id), cut.Contains(id),
            events.Select(ToEventDto).ToList(), taken.GetValueOrDefault(id), HostClaimFor(conversation, keyed, held, now));
    }

    /// <summary>
    /// How many of the caller's conversations have a turn that finished, done or failed, since they
    /// last marked it seen. A stopped turn is the person's own doing and does not count.
    /// </summary>
    [HttpGet("unseen")]
    public async Task<ActionResult<ConversationUnseenDto>> Unseen(CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } rows) return new ConversationUnseenDto(0, []);

        var materialized = await rows.ToListAsync(ct);
        var unseen = await UnseenAsync(materialized, ct);
        var holding = await HoldingAsync(materialized, ct);

        return new ConversationUnseenDto(unseen.Count, holding);
    }

    /// <summary>
    /// The runners the caller can talk to: their own, with a live key, each one <c>idle</c> where a
    /// live session that offers conversations is free, <c>working</c> where every such session is
    /// on a ticket, and <c>off</c> where none offers them or the owner switched them off. Idle
    /// first, then working, then off, by name.
    /// </summary>
    [HttpGet("runners")]
    public async Task<ActionResult<IReadOnlyList<ConversationRunnerDto>>> Runners(CancellationToken ct)
    {
        var callerPerson = auth.Value.Enabled ? await caller.PersonAsync(ct) : null;

        return (await service.RunnersOfAsync(callerPerson, ct)).Select(ConversationService.ToRunnerDto).ToList();
    }

    /// <summary>Renames a conversation. A blank title, or one over <see cref="EfHatchConversation.MaxTitleLength"/> characters, is refused.</summary>
    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Rename(Guid id, [FromBody] ConversationRenameRequest? request, CancellationToken ct)
    {
        var title = request?.Title?.Trim();
        if (string.IsNullOrEmpty(title)) return BadRequest("title is required");
        if (title.Length > EfHatchConversation.MaxTitleLength)
            return BadRequest($"title is at most {EfHatchConversation.MaxTitleLength} characters");

        if (await OwnAsync(id, ct) is null) return NotFound();

        await db.Conversations.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Title, title), ct);

        return NoContent();
    }

    /// <summary>
    /// Deletes a conversation with its transcript and turns. Refused 409 while a turn is open: a
    /// runner holds it, and would post into nothing. Allowed where the open turn is cut off or the
    /// runner's key is revoked, since nothing is coming.
    /// </summary>
    /// <remarks>
    /// Events and turns go by the database's cascade. Nothing else references a conversation, so a
    /// ticket the agent touched stays. A later table that stamps a conversation's events onto
    /// something else (HA-3604) must not cascade from here: deleting a talk must not delete what it did.
    /// </remarks>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();
        if (await OpenTurnAsync(id, ct) is { } open && !await NothingIsComingAsync(conversation, open, time.GetUtcNow(), ct))
            return Conflict("a turn is running");

        await db.Conversations.Where(c => c.Id == id).ExecuteDeleteAsync(ct);

        return NoContent();
    }

    /// <summary>Marks a conversation seen: what has finished in it so far is no longer unseen.</summary>
    [HttpPost("{id:guid}/seen")]
    public async Task<IActionResult> Seen(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is null) return NotFound();

        var now = time.GetUtcNow();
        await db.Conversations.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.SeenAt, (DateTimeOffset?)now), ct);

        return NoContent();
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
        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();

        var waited = System.Diagnostics.Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Clamp(wait, 0, MaxWaitSeconds));

        while (true)
        {
            await takeovers.SettleAsync(conversation.ApiKeyId, ct);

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
    /// What the conversation's turns did to the board, oldest first: one receipt per filing, comment, question,
    /// Specification or move that the board stamped with this conversation (HA-3705). Read from the board's own
    /// events, so it is true whatever the agent said. A ticket the reader cannot see, or that is gone, has no row
    /// here: the issue and its events are filtered to the reader's projects.
    /// </summary>
    [HttpGet("{id:guid}/receipts")]
    public async Task<ActionResult<IReadOnlyList<ConversationReceiptDto>>> Receipts(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is null) return NotFound();

        var kinds = ReceiptVerbs.Select(v => v.Kind).ToArray();
        var rows = await db.IssueEvents.AsNoTracking()
            .Where(e => e.ConversationId == id && kinds.Contains(e.Kind))
            .OrderBy(e => e.Id)
            .Select(e => new
            {
                e.Id, e.Kind, e.At,
                ProjectKey = e.Issue!.Project!.Key, e.Issue.Number, e.Issue.Type, e.Issue.Title,
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return new List<ConversationReceiptDto>();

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

    /// <summary>
    /// Sends a message: it joins the transcript and becomes a turn a runner takes. Refused 409 where
    /// the runner's key is revoked or its conversations are switched off, and while a turn is open -
    /// but first, an open turn that is cut off, or whose runner has no live session left, is ended as
    /// failed, so a runner that went away does not hold the conversation shut. A <c>subject</c> - the key
    /// of the issue the person has in view - is added to the first turn's prompt only: the transcript and
    /// the title keep what was typed, and a later message carries nothing. Refused 400 where it is no key.
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    public async Task<IActionResult> Send(Guid id, [FromBody] ConversationMessageRequest? request, CancellationToken ct)
    {
        var text = request?.Text;
        if (string.IsNullOrWhiteSpace(text)) return BadRequest("text is required");
        if (text.Length > EfHatchConversationTurn.MaxPromptLength)
            return BadRequest($"text is at most {EfHatchConversationTurn.MaxPromptLength} characters");

        string? subject = null;
        if (!string.IsNullOrWhiteSpace(request?.Subject))
        {
            if (!IssueKey.TryParse(request.Subject.Trim(), out var projectKey, out var number)
                || !projectKey.All(char.IsAsciiLetterOrDigit))
                return BadRequest("subject is not an issue key");
            subject = IssueKey.Format(projectKey, number);
        }

        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();

        if (await service.SendAsync(conversation, text, subject, ct) is { } refusal) return Refuse(refusal);

        return NoContent();
    }

    /// <summary>
    /// Asks the open turn to stop. A queued turn ends at once; a claimed one is told on the runner's
    /// next post, or ends at once where it is cut off or the runner's key is revoked. Refused 409
    /// where nothing is open.
    /// </summary>
    [HttpPost("{id:guid}/stop")]
    public async Task<IActionResult> Stop(Guid id, CancellationToken ct)
    {
        if (await OwnAsync(id, ct) is not { } conversation) return NotFound();
        if (await OpenTurnAsync(id, ct) is not { } open) return Conflict("no turn is running");

        var now = time.GetUtcNow();
        await StopTurnAsync(db, id, open.Id, now, ct);

        if (open.State == EfHatchConversationTurn.Claimed && await NothingIsComingAsync(conversation, open, now, ct))
        {
            await ConversationTurnRules.EndAsync(
                db, open, EfHatchConversationTurn.Stopped, EfHatchConversationEvent.Stopped, "stopped", now, ct);
        }

        return NoContent();
    }

    /// <summary>Asks an open turn to stop, ending it at once where no runner has taken it.</summary>
    internal static async Task StopTurnAsync(
        HatchContext db, Guid conversationId, Guid turnId, DateTimeOffset now, CancellationToken ct)
    {
        await db.ConversationTurns
            .Where(t => t.Id == turnId && t.State != EfHatchConversationTurn.Ended)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.StopRequested, true), ct);

        var ended = await db.ConversationTurns
            .Where(t => t.Id == turnId && t.State == EfHatchConversationTurn.Queued)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.State, EfHatchConversationTurn.Ended)
                .SetProperty(t => t.Outcome, EfHatchConversationTurn.Stopped)
                .SetProperty(t => t.EndedAt, (DateTimeOffset?)now), ct);

        if (ended == 1)
        {
            db.ConversationEvents.Add(new EfHatchConversationEvent
            {
                ConversationId = conversationId,
                TurnId = turnId,
                Kind = EfHatchConversationEvent.Stopped,
                Body = "stopped",
                At = now,
            });
            await db.SaveChangesAsync(ct);
        }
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

    private Task<EfHatchConversationTurn?> OpenTurnAsync(Guid id, CancellationToken ct) => service.OpenTurnAsync(id, ct);

    private ActionResult Refuse(ConversationRefusal refusal) => refusal.Kind switch
    {
        ConversationRefusalKind.NotFound => NotFound(),
        ConversationRefusalKind.BadRequest => BadRequest(refusal.Words),
        _ => Conflict(refusal.Words),
    };

    /// <summary>The caller's own conversations, or null where the wall is on and there is no caller.</summary>
    private async Task<IQueryable<EfHatchConversation>?> MineAsync(CancellationToken ct)
    {
        var wallEnabled = auth.Value.Enabled;
        var callerPerson = wallEnabled ? await caller.PersonAsync(ct) : null;

        var rows = db.Conversations.AsNoTracking().AsQueryable();
        if (!wallEnabled) return rows;
        if (callerPerson is null) return null;

        var me = callerPerson.Id;
        return rows.Where(c => c.PersonId == me);
    }

    /// <summary>
    /// Which of these conversations are unseen: the newest ended turn finished, done or failed,
    /// after the person last marked it seen (or, never having, after it began). One grouped read.
    /// </summary>
    private async Task<HashSet<Guid>> UnseenAsync(IReadOnlyCollection<EfHatchConversation> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];

        var ids = rows.Select(c => c.Id).ToList();
        var newest = await db.ConversationTurns.AsNoTracking()
            .Where(t => ids.Contains(t.ConversationId) && t.State == EfHatchConversationTurn.Ended && t.EndedAt != null)
            .GroupBy(t => t.ConversationId)
            .Select(g => g.OrderByDescending(t => t.EndedAt).Select(t => new { t.ConversationId, t.Outcome, t.EndedAt }).First())
            .ToListAsync(ct);
        var byId = rows.ToDictionary(c => c.Id);

        return newest
            .Where(t => t.Outcome is EfHatchConversationTurn.Done or EfHatchConversationTurn.Failed
                && t.EndedAt > (byId[t.ConversationId].SeenAt ?? byId[t.ConversationId].CreatedAt))
            .Select(t => t.ConversationId)
            .ToHashSet();
    }

    /// <summary>The names of the runners held on these conversations' keys, if any.</summary>
    private async Task<IReadOnlyList<string>> HoldingAsync(IReadOnlyCollection<EfHatchConversation> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];

        var keyIds = rows.Select(c => c.ApiKeyId).Distinct().ToList();
        var heldKeyIds = await db.RunnerTakeovers.AsNoTracking()
            .Where(t => keyIds.Contains(t.ApiKeyId) && t.HeldAt != null && t.EndedAt == null)
            .Select(t => t.ApiKeyId)
            .Distinct()
            .ToListAsync(ct);
        if (heldKeyIds.Count == 0) return [];

        var allKeys = await keys.ListApiKeysAsync(ct);
        return heldKeyIds
            .Select(id => allKeys.FirstOrDefault(k => k.Id == id)?.Name)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToList();
    }

    /// <summary>Settles the takeovers on these conversations' runners, and answers each conversation's open one.</summary>
    private async Task<Dictionary<Guid, EfHatchRunnerTakeover>> TakeoversAsync(
        IReadOnlyCollection<EfHatchConversation> rows, CancellationToken ct)
    {
        var keyIds = rows.Select(c => c.ApiKeyId).Distinct().ToList();
        var openOn = await db.RunnerTakeovers.AsNoTracking()
            .Where(t => keyIds.Contains(t.ApiKeyId) && t.EndedAt == null)
            .Select(t => t.ApiKeyId)
            .ToListAsync(ct);

        var taken = new Dictionary<Guid, EfHatchRunnerTakeover>();
        foreach (var keyId in openOn)
            if (await takeovers.SettleAsync(keyId, ct) is { } open)
                taken[open.ConversationId] = open;

        return taken;
    }

    /// <summary>The ticket a takeover of this conversation's runner would take its loop off, or null.</summary>
    private (string Key, DateTimeOffset? ClaimedAt)? HostClaimFor(
        EfHatchConversation conversation, Dictionary<Guid, Runner> keyed,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> held, DateTimeOffset now)
    {
        if (!keyed.TryGetValue(conversation.ApiKeyId, out var runner) || !runner.Key!.IsLive(now)) return null;

        var name = runner.Key.Name;
        var loops = (runner.Sessions ?? [])
            .Where(s => s.Kind == EfHatchRunner.LoopKind && sessions.IsLive(s, now))
            .OrderBy(s => s.Id)
            .ToList();
        var machine = RunnerTakeovers.MachineFor(conversation.Machine, loops, where => held.ContainsKey((name, where)));

        return RunnerTakeovers.OldestClaim(machine, loops, name, held);
    }

    /// <summary>Whether no answer can arrive for this open turn: it is cut off, or the runner's key is revoked.</summary>
    private async Task<bool> NothingIsComingAsync(
        EfHatchConversation conversation, EfHatchConversationTurn open, DateTimeOffset now, CancellationToken ct) =>
        await service.KeyOfAsync(conversation, ct) is { } key && !key.IsLive(now)
        || (await service.CutOffAsync([(conversation, open)], await service.SessionsOfAsync(conversation, ct), now, ct)).Contains(conversation.Id);

    internal static string SwitchedOffFor(string name) => ConversationService.SwitchedOffFor(name);

    internal static string TitleFrom(string text) => ConversationService.TitleFrom(text);

    internal const int TitleLength = ConversationService.TitleLength;

    private static ConversationDto ToDto(
        EfHatchConversation c, EfHatchConversationTurn? open, ConversationRunnerView? view, bool unseen, bool cutOff,
        IReadOnlyList<ConversationEventDto>? events, EfHatchRunnerTakeover? takeover,
        (string Key, DateTimeOffset? ClaimedAt)? claim) =>
        new(
            c.Id,
            view?.Name ?? "",
            open is null ? "idle" : open.State == EfHatchConversationTurn.Queued ? "queued" : "running",
            open?.StopRequested == true,
            c.Tokens,
            c.Cost,
            c.CreatedAt,
            c.UpdatedAt,
            events,
            c.Title ?? "",
            view?.State ?? "off",
            view?.ClaimKey,
            c.Machine,
            view?.Agent,
            unseen,
            view is null ? null : ConversationService.ToRunnerDto(view),
            cutOff,
            takeover is null
                ? null
                : new ConversationTakeoverDto(
                    RunnerTakeovers.StateOf(takeover), takeover.When, takeover.AskedAt, takeover.HeldAt),
            claim?.Key,
            claim?.ClaimedAt);

    internal static ConversationEventDto ToEventDto(EfHatchConversationEvent e) => new(e.Id, e.TurnId, e.Kind, e.Body, e.At);
}
