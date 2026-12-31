using System.Globalization;
using System.Text.Json;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What an action needs to read the board, ask a person's right and do the thing: the parts a request or a job holds.</summary>
/// <remarks>The last four are for the kinds that need them: a lift of a runner's pause, a filed bug, and the clock.</remarks>
public sealed record PartActionHost(
    HatchContext Db, ChatLinkRoster Roster, IOptions<AuthOptions> Auth, IssueMoves Moves, IActorDirectory Actors,
    ChatOutbox? ChatOutbox = null, ChatLinks? Links = null, IAuthService? Keys = null, RunnerStateLog? StateLog = null,
    FindingBugFiler? Filer = null, TimeProvider? Time = null)
{
    public DateTimeOffset Now => (Time ?? TimeProvider.System).GetUtcNow();
}

/// <summary>
/// One kind of thing the part may propose, and the rules that are the same whoever asks: whether a person
/// may do it, whether it still fits what it is about, how it is done and how it is put back. Code decides each of
/// these; a model only names the kind, the subject and, where the kind takes them, its arguments.
/// </summary>
/// <remarks>
/// <para>An action may stage its change on what it is given, for the caller to save together with the
/// proposal's own state, or save it itself inside the caller's transaction, so the two cannot disagree.</para>
/// <para>An action that cannot be <see cref="Undoable"/> is held at <c>propose</c>: what the part does alone,
/// a person can put back in one press.</para>
/// <para><c>with</c> is the proposal's arguments as its row keeps them, a JSON object that
/// <see cref="CheckWith"/> has passed; <c>basis</c> is <see cref="BasisAsync"/>'s answer.</para>
/// <para>What a proposal is about is a <see cref="PartTarget"/>, in the form <see cref="CheckSubject"/> takes: a ticket's
/// key unless the kind says otherwise (<see cref="SubjectShape"/>).</para>
/// </remarks>
public abstract class PartAction
{
    /// <summary>The name a pass proposes it by.</summary>
    public abstract string Kind { get; }

    /// <summary>What the button says.</summary>
    public abstract string Words { get; }

    /// <summary>What in a pass's text justifies proposing it: one line of the part's instructions.</summary>
    public abstract string Grounds { get; }

    /// <summary>The shape <c>with</c> takes, for the part's instructions, or null where the kind takes none.</summary>
    public virtual string? WithShape => null;

    /// <summary>The form the proposal's <c>ticket</c> takes for this kind, for the part's instructions.</summary>
    public virtual string SubjectShape => "a ticket key such as AER-1";

    /// <summary>Whether <see cref="UndoAsync"/> puts it back.</summary>
    public abstract bool Undoable { get; }

    /// <summary>The route the action's write goes through, as text: <c>METHOD /path</c>. A test refuses a key there.</summary>
    public abstract string Writes { get; }

    /// <summary>What a person needs to press it, as the end of "it takes ...".</summary>
    public virtual string Right => "the User role, and the ticket's project in your scope";

    /// <summary>
    /// Whether <see cref="DoAsync"/> runs before the proposal is claimed, with no transaction open, instead of inside the
    /// press's own. For a write that holds its own connection or saves more than once, and cannot be carried in one.
    /// </summary>
    public virtual bool DoesBeforeClaim => false;

    /// <summary>Null where the subject is in this kind's form, else why not.</summary>
    public virtual string? CheckSubject(string subject) =>
        PartSubjects.IsTicket(subject) ? null : $"{Kind} takes {SubjectShape}";

    /// <summary>Null where a proposal's arguments are what this kind takes, else why not. A kind with none takes nothing.</summary>
    public virtual string? CheckWith(JsonElement? with) =>
        with is null || (with.Value.ValueKind == JsonValueKind.Object && !with.Value.EnumerateObject().Any())
            ? null
            : $"{Kind} takes no with";

    /// <summary>
    /// What it would do, starting with the thing to do. <paramref name="key"/> and <paramref name="title"/> are the ticket's;
    /// for a kind with no ticket, <paramref name="key"/> is the subject as the proposal names it and the rest is read from
    /// <paramref name="basis"/>, so a list of proposals reads no more rows to say it.
    /// </summary>
    public abstract string Sentence(string key, string title, string with, string basis);

    /// <summary>Where a message about a proposal with no ticket links to, or null: the kind says what its subject is.</summary>
    public virtual ChatLink? LinkFor(ChatLinks links, string subject) => null;

    /// <summary>
    /// The key of the project a proposal with no ticket belongs to, read from its subject and basis, or null where it
    /// belongs to none. It is who a message is for: the project's owner.
    /// </summary>
    public virtual string? ProjectKeyOf(string subject, string basis) => null;

    /// <summary>What the action needs later to tell whether it still fits and to put it back, as JSON, read now.</summary>
    public abstract Task<string> BasisAsync(PartActionHost host, PartTarget target, CancellationToken ct);

    /// <summary>Null where this may be proposed on the subject with these arguments at all, else why not.</summary>
    public virtual Task<string?> ProposableAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        Task.FromResult<string?>(null);

    /// <summary>Null where the board is still as it was when the action was proposed, else why not.</summary>
    public abstract Task<string?> StillFitsAsync(PartActionHost host, PartTarget target, string with, string basis, CancellationToken ct);

    /// <summary>Whether the subject already is as the action would leave it.</summary>
    public abstract Task<bool> AlreadySoAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct);

    /// <summary>Whether the person's scope reaches the subject: the project it is in, where it has one.</summary>
    public virtual async Task<bool> SeesAsync(PartActionHost host, Guid personId, PartTarget target, CancellationToken ct) =>
        target.ProjectId is not { } project || await PersonScope.SeesAsync(host.Db, host.Auth, personId, project, ct);

    /// <summary>Whether the person may do it to this subject: the role its route asks, and the subject in their scope.</summary>
    public virtual async Task<bool> MayAsync(PartActionHost host, Guid personId, PartTarget target, CancellationToken ct) =>
        await host.Roster.MaySetHumanWorkAsync(personId, ct) && await SeesAsync(host, personId, target, ct);

    /// <summary>
    /// Does the action to the subject, in <paramref name="actorName"/>'s name and with <paramref name="personId"/>'s
    /// right. Null where it did, else the sentence of the rule that refused it, with nothing changed.
    /// </summary>
    public abstract Task<string?> DoAsync(
        PartActionHost host, PartTarget target, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct);

    /// <summary>Puts the action back, or says why it cannot be.</summary>
    public abstract Task<string?> UndoAsync(
        PartActionHost host, PartTarget target, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private protected static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    private protected static T? Read<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private protected static Task<List<EfHatchStatus>> StatusesAsync(PartActionHost host, CancellationToken ct) =>
        host.Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
}

/// <summary>
/// An action whose subject is a ticket: the five that came first. It reads the ticket from the target and hands it to the
/// methods below, which are the ones those kinds write.
/// </summary>
public abstract class TicketAction : PartAction
{
    public abstract Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct);

    public virtual Task<string?> ProposableAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct) =>
        Task.FromResult<string?>(null);

    public abstract Task<string?> StillFitsAsync(PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct);

    public abstract Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct);

    /// <summary>Whether the person may do it to this ticket: the role its route asks, and the project in their scope.</summary>
    public virtual async Task<bool> MayAsync(PartActionHost host, Guid personId, EfHatchIssue issue, CancellationToken ct) =>
        await host.Roster.MaySetHumanWorkAsync(personId, ct)
        && await PersonScope.SeesAsync(host.Db, host.Auth, personId, issue.ProjectId, ct);

    public abstract Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct);

    public abstract Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct);

    public sealed override Task<string> BasisAsync(PartActionHost host, PartTarget target, CancellationToken ct) =>
        BasisAsync(host, target.Issue!, ct);

    public sealed override Task<string?> ProposableAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        ProposableAsync(host, target.Issue!, with, ct);

    public sealed override Task<string?> StillFitsAsync(
        PartActionHost host, PartTarget target, string with, string basis, CancellationToken ct) =>
        StillFitsAsync(host, target.Issue!, with, basis, ct);

    public sealed override Task<bool> AlreadySoAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        AlreadySoAsync(host, target.Issue!, with, ct);

    public sealed override Task<bool> MayAsync(PartActionHost host, Guid personId, PartTarget target, CancellationToken ct) =>
        MayAsync(host, personId, target.Issue!, ct);

    public sealed override Task<string?> DoAsync(
        PartActionHost host, PartTarget target, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct) =>
        DoAsync(host, target.Issue!, with, personId, actorName, now, ct);

    public sealed override Task<string?> UndoAsync(
        PartActionHost host, PartTarget target, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct) =>
        UndoAsync(host, target.Issue!, with, basis, actorName, now, ct);
}

/// <summary>The actions there are.</summary>
public static class PartActions
{
    /// <summary>The start of the actor the part writes under. A pass is not woken by what the part itself wrote.</summary>
    public const string ActorPrefix = "Chief of Staiff";

    public static IReadOnlyList<PartAction> All { get; } =
        [
            new SetHumanWork(), new ReorderCard(), new StartAmbition(), new AskQuestion(), new SetPriority(),
            new SetProjectPriority(), new LiftRunnerPause(), new FileBug(),
        ];

    public static PartAction? Find(string? kind) => All.FirstOrDefault(a => a.Kind == kind);

    /// <summary>Why a level cannot be set for the action, or null where it can: a level there is not, or one above propose for a kind with no undo.</summary>
    public static string? LevelRefusal(PartAction action, string? level)
    {
        if (level is null || !EfHatchPartLevel.All.Contains(level))
            return $"level is {string.Join(", ", EfHatchPartLevel.All)}";

        return !action.Undoable && level is EfHatchPartLevel.DoAndReport or EfHatchPartLevel.Do
            ? $"{action.Kind} has no undo, so its level is {EfHatchPartLevel.Say} or {EfHatchPartLevel.Propose}"
            : null;
    }

    /// <summary>The actor the part writes under when it acts for an admin whose level lets it.</summary>
    public static string ActorFor(string admin) => $"{ActorPrefix}, for {admin}";

    /// <summary>Whether an actor is the part's own.</summary>
    public static bool IsThePart(string actor) => actor.StartsWith(ActorPrefix, StringComparison.Ordinal);
}

/// <summary>Sets a ticket's own human work to <c>human</c>, as <c>PUT /api/issues/{key}/human-work</c> does for a person.</summary>
public sealed class SetHumanWork : TicketAction
{
    public const string Name = "set-human-work";

    public override string Kind => Name;

    public override string Words => "Set as human work";

    public override string Grounds => "make the ticket human work, where the text shows that only a person can do it";

    public override bool Undoable => true;

    public override string Writes => "PUT /api/issues/{key}/human-work";

    public override string Sentence(string key, string title, string with, string basis) =>
        $"Set {key}, \"{title}\", as human work";

    public override Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct) =>
        Task.FromResult(Write(new HumanBasis(Held(issue))));

    public override Task<string?> StillFitsAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct) =>
        Task.FromResult(Read<HumanBasis>(basis) is { } before && before.From != Held(issue)
            ? $"its human work has changed since: it is {Held(issue)} now"
            : null);

    public override Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct) =>
        Task.FromResult(Held(issue) == HumanWorkValues.Human);

    public override Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        HumanWorkWrites.Stage(issue, true, actorName, now);
        return Task.FromResult<string?>(null);
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (Held(issue) != HumanWorkValues.Human)
            return Task.FromResult<string?>($"its human work is {Held(issue)} now, not what the part set");
        if (Read<HumanBasis>(basis) is not { } before || !HumanWorkValues.TryParse(before.From, out var value, out var local))
            return Task.FromResult<string?>("what it held before was not kept");

        HumanWorkWrites.Stage(issue, value, actorName, now, local);
        return Task.FromResult<string?>(null);
    }

    private sealed record HumanBasis(string From);

    private static string Held(EfHatchIssue issue) => HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true);
}

/// <summary>
/// Moves a card up or down its own column, as <c>POST /api/issues/{key}/move</c> does for a drag. A rank change
/// leaves no event on the ticket, so the proposal's own record is what names the person who pressed.
/// </summary>
public sealed class ReorderCard : TicketAction
{
    public const string Name = "reorder-card";

    public const string Top = "top";
    public const string Bottom = "bottom";
    public const string Up = "up";
    public const string Down = "down";

    private static readonly string[] Places = [Top, Bottom, Up, Down];

    public override string Kind => Name;

    public override string Words => "Move the card";

    public override string Grounds =>
        "move a card within its column, where the text gives a reason the list's order is wrong";

    public override string WithShape => $"{{\"place\":\"{string.Join('|', Places)}\"}}";

    public override bool Undoable => true;

    public override string Writes => "POST /api/issues/{key}/move";

    public override string? CheckWith(JsonElement? with) =>
        with is { ValueKind: JsonValueKind.Object } given
        && given.EnumerateObject().Count() == 1
        && given.TryGetProperty("place", out var place)
        && place.ValueKind == JsonValueKind.String
        && Places.Contains(place.GetString())
            ? null
            : $"{Kind} takes with as {WithShape}";

    public override string Sentence(string key, string title, string with, string basis) =>
        $"Move {key}, \"{title}\", " + PlaceOf(with) switch
        {
            Top => "to the top of its column",
            Bottom => "to the bottom of its column",
            Up => "up one place in its column",
            Down => "down one place in its column",
            _ => "within its column",
        };

    public override async Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct)
    {
        var (others, at) = await ColumnAsync(host, issue, ct);
        return Write(new ReorderBasis(issue.StatusId, Above(others, at), Below(others, at)));
    }

    public override async Task<string?> StillFitsAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct) =>
        Read<ReorderBasis>(basis) is { } before && before == Read<ReorderBasis>(await BasisAsync(host, issue, ct))
            ? null
            : "the cards around it have changed since it was proposed";

    public override async Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct)
    {
        var (others, at) = await ColumnAsync(host, issue, ct);
        return PlaceOf(with) switch
        {
            Top or Up => at == 0,
            Bottom or Down => at == others.Count,
            _ => false,
        };
    }

    public override async Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        var (others, at) = await ColumnAsync(host, issue, ct);
        long? At(int index) => index >= 0 && index < others.Count ? others[index] : null;

        var (after, before) = PlaceOf(with) switch
        {
            Top => (null, At(0)),
            Bottom => (At(others.Count - 1), null),
            Up => (At(at - 2), At(at - 1)),
            Down => (At(at), At(at + 1)),
            _ => ((long?)null, (long?)null),
        };

        return await PlaceAsync(host, issue, actorName, after, before, ct);
    }

    public override async Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (Read<ReorderBasis>(basis) is not { } before) return "where it was before was not kept";
        if (issue.StatusId != before.Column) return "it has moved to another column since";

        var (others, at) = await ColumnAsync(host, issue, ct);
        var asLeft = PlaceOf(with) switch
        {
            Top => at == 0,
            Bottom => at == others.Count,
            // It passed one neighbour, which is now on its other side.
            Up => Below(others, at) == before.Above,
            Down => Above(others, at) == before.Below,
            _ => false,
        };
        if (!asLeft) return "it has been moved again since, so it is not where the part put it";

        var above = before.Above is { } a && others.Contains(a) ? a : (long?)null;
        var below = before.Below is { } b && others.Contains(b) ? b : (long?)null;
        if (above is null && below is null && (before.Above ?? before.Below) is not null)
            return "the cards it was between have left the column";

        return await PlaceAsync(host, issue, actorName, above, below, ct);
    }

    private sealed record ReorderBasis(long Column, long? Above, long? Below);

    private static string? PlaceOf(string with) => Read<Args>(with)?.Place;

    private sealed record Args(string? Place);

    private static long? Above(List<long> others, int at) => at > 0 ? others[at - 1] : null;

    private static long? Below(List<long> others, int at) => at < others.Count ? others[at] : null;

    /// <summary>
    /// The other cards of the ticket's column, top first, in the order <see cref="RankService"/> keeps, and the index
    /// among them the ticket stands at. Every project's, as a column is shared; a list's rows are on no board.
    /// </summary>
    private static async Task<(List<long> Others, int At)> ColumnAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct)
    {
        var column = await host.Db.Issues.IgnoreQueryFilters().BoardsOnly()
            .Where(i => i.StatusId == issue.StatusId)
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(ct);

        var at = column.IndexOf(issue.Id);
        column.Remove(issue.Id);
        return (column, at < 0 ? column.Count : at);
    }

    /// <summary>
    /// The move route's own body, for a move that stays in the column: it reads nobody's right to approve, so the
    /// person here is a name. The move saves itself.
    /// </summary>
    private static async Task<string?> PlaceAsync(
        PartActionHost host, EfHatchIssue issue, string actorName, long? after, long? before, CancellationToken ct)
    {
        var column = await host.Db.Statuses.AsNoTracking().FirstAsync(s => s.Id == issue.StatusId, ct);
        var moved = await host.Moves.MoveAsync(
            issue, column, column.Id, MovingPerson.Of(actorName, null, false), wipOverride: false, after, before, ct);

        return moved switch
        {
            MoveResult.Refused refused => refused.Words,
            MoveResult.Stale stale => stale.Words,
            _ => null,
        };
    }
}

/// <summary>
/// Starts a ready ambition, as the Ambitions page's <b>Start it</b> does: a move into the column where passes run.
/// It has no undo, since a runner may take a pass at once, so it is only ever proposed.
/// </summary>
/// <remarks>Everything the proposal says of the start is read by code, never written by the model.</remarks>
public sealed class StartAmbition : TicketAction
{
    public const string Name = "start-ambition";

    private const string Ambition = "ambition";

    /// <summary>The most of a title the sentence carries, so a message's title still holds what starting it means.</summary>
    private const int MostTitle = 120;

    public override string Kind => Name;

    public override string Words => "Start the ambition";

    public override string Grounds => "start an ambition that is ready, where somebody has written that nothing is left to decide first;"
        + " that the list says it is ready and waiting is not enough";

    public override bool Undoable => false;

    public override string Writes => "POST /api/issues/{key}/move";

    public override string Right =>
        "the User role, the ticket's project in your scope, and an owner or approver where the column it starts in is protected";

    public override string Sentence(string key, string title, string with, string basis)
    {
        var shown = title.Length > MostTitle ? title[..(MostTitle - 1)].TrimEnd() + "…" : title;
        var start = $"Start {key}, \"{shown}\"";

        return Read<StartBasis>(basis) is { PreApproval: not null } held
            ? $"{start}. {string.Join(' ', Lines(held.Capabilities, held.Limit, held.BudgetUsd, held.PreApproval))}"
            : start;
    }

    /// <summary>
    /// The four lines the Ambitions page asks over before a start, in its own words
    /// (<c>startSentences</c> in the web's <c>ambitionPresses.ts</c>).
    /// </summary>
    public static IReadOnlyList<string> Lines(int capabilities, int limit, decimal? budgetUsd, string preApproval) =>
    [
        $"A pass will check {capabilities} {(capabilities == 1 ? "capability" : "capabilities")}.",
        $"{limit} {(limit == 1 ? "epic runs" : "epics run")} at once.",
        budgetUsd is { } usd ? $"Budget: {Money(usd)}." : "No budget is set.",
        $"Pre-approval: {preApproval switch
        {
            PreApprovalLevels.PreApprovedName => "Pre-approved",
            PreApprovalLevels.ExpressName => "Express",
            _ => "None",
        }}.",
    ];

    // As the web's moneyPhrase: four places under a cent.
    private static string Money(decimal usd) =>
        usd <= 0 ? "$0" : "$" + usd.ToString(usd >= 0.01m ? "F2" : "F4", CultureInfo.InvariantCulture);

    public override async Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct)
    {
        var capabilities = await host.Db.Capabilities.AsNoTracking().CountAsync(c => c.IssueId == issue.Id, ct);
        var tree = await PriorityTree.ForFamilyAsync(
            host.Db, host.Actors, await StatusesAsync(host, ct), issue.Id, issue.Project!.RunnerTags, ct);

        return Write(new StartBasis(
            capabilities, issue.WipLimit ?? 1, issue.BudgetUsd,
            PreApprovalLevels.Name(tree.EffectivePreApproval(issue.Id).Level)));
    }

    public override async Task<string?> ProposableAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct)
    {
        if (issue.Type != Ambition) return "it is not an ambition";

        var statuses = await StatusesAsync(host, ct);
        var capabilities = await host.Db.Capabilities.AsNoTracking().CountAsync(c => c.IssueId == issue.Id, ct);
        var playbooks = await host.Db.Playbooks.AsNoTracking()
            .Where(p => p.ProjectId == null || p.ProjectId == issue.ProjectId)
            .ToListAsync(ct);

        // A ready ambition has no verdicts, budget or pass to ask about: Of answers before it reads them.
        var (stage, why) = AmbitionStage.Of(
            statuses.Single(s => s.Id == issue.StatusId), statuses, capabilities, holds: 0,
            Dispatch.MatchShapingPress(playbooks, issue.ProjectId)?.FromStatusId,
            budgetSpent: false, passFold: null, nothingToShape: Dispatch.NothingToShape(issue.CreatedBy, issue.StartedAt));

        return stage == AmbitionStage.Ready
            ? null
            : $"it is not ready to start: {why.TrimEnd('.')}";
    }

    public override async Task<string?> StillFitsAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct)
    {
        if (await ProposableAsync(host, issue, with, ct) is { } why) return why;

        return Read<StartBasis>(basis) == Read<StartBasis>(await BasisAsync(host, issue, ct))
            ? null
            : "what starting it means has changed since: its capabilities, its limit, its budget or its pre-approval";
    }

    public override async Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct) =>
        issue.Type == Ambition && Columns.Implementation(await StatusesAsync(host, ct))?.Id == issue.StatusId;

    public override async Task<bool> MayAsync(PartActionHost host, Guid personId, EfHatchIssue issue, CancellationToken ct)
    {
        if (!await base.MayAsync(host, personId, issue, ct)) return false;

        return Columns.Implementation(await StatusesAsync(host, ct)) is not { } start
            || SetterAuthority.MayMoveInto(start, await MoveFinisher.ApprovesAsync(host.Db, personId, issue.ProjectId, ct));
    }

    public override async Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (Columns.Implementation(await StatusesAsync(host, ct)) is not { } start)
            return "no column on this board is one a pass runs in";

        var approves = await MoveFinisher.ApprovesAsync(host.Db, personId, issue.ProjectId, ct);
        var moved = await host.Moves.MoveAsync(
            issue, start, issue.StatusId, MovingPerson.Of(actorName, personId, approves),
            wipOverride: false, after: null, before: null, ct);

        return moved switch
        {
            MoveResult.Refused refused => refused.Words,
            MoveResult.Stale stale => stale.Words,
            _ => null,
        };
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult<string?>("it cannot be undone");

    private sealed record StartBasis(int Capabilities, int Limit, decimal? BudgetUsd, string PreApproval);
}

/// <summary>
/// Asks a question on a ticket, as <c>POST /api/issues/{key}/comments</c> does for a person: a question at the
/// strictest level, so nothing builds or merges on the ticket until a person answers it. It has no undo, so it is
/// only ever proposed. The question is asked as the person who pressed.
/// </summary>
/// <remarks>
/// Unlike the board's own question about human work, an answer has no effect of its own: a person reads it.
/// The bounds are the comments route's own (<c>IssueThreadController.InvalidOptions</c>), with the question held
/// to what every other text the part writes is held to.
/// </remarks>
public sealed class AskQuestion : TicketAction
{
    public const string Name = "ask-question";

    public override string Kind => Name;

    public override string Words => "Ask the question";

    public override string Grounds =>
        "ask a person a question on the ticket, where the text shows a decision only a person can make, and name the choices";

    public override string WithShape =>
        "{\"question\":\"\",\"options\":[{\"label\":\"\",\"detail\":\"\"}],\"recommend\":0}"
        + $" (2 to {QuestionOptionDto.MaxPerQuestion} options; recommend is the index of the one you would take)";

    public override bool Undoable => false;

    // A key's question comment is accepted there today. The part never sends one: only a person's press reaches DoAsync.
    public override string Writes => "POST /api/issues/{key}/comments";

    public override string? CheckWith(JsonElement? with)
    {
        var shape = $"{Kind} takes with as {WithShape}";
        if (with is not { ValueKind: JsonValueKind.Object } given) return shape;

        var known = new[] { "question", "options", "recommend" };
        if (given.EnumerateObject().Any(p => !known.Contains(p.Name))) return shape;

        if (!given.TryGetProperty("question", out var question) || question.ValueKind != JsonValueKind.String) return shape;
        if (string.IsNullOrWhiteSpace(question.GetString())) return "question is required";
        if (question.GetString()!.Trim().Length > PartAnswer.MaxTextLength)
            return $"question is at most {PartAnswer.MaxTextLength} characters";
        if (question.GetString()!.Contains('\0')) return "question holds a zero character";

        if (!given.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array) return shape;
        var offered = options.EnumerateArray().ToList();
        if (offered.Count < 2) return "a question with fewer than two options is not a question - offer two or more";
        if (offered.Count > QuestionOptionDto.MaxPerQuestion) return $"at most {QuestionOptionDto.MaxPerQuestion} options";

        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in offered)
        {
            if (option.ValueKind != JsonValueKind.Object
                || option.EnumerateObject().Any(p => p.Name is not ("label" or "detail"))
                || !option.TryGetProperty("label", out var label) || label.ValueKind != JsonValueKind.String)
                return shape;

            var text = label.GetString()!.Trim();
            if (text.Length == 0) return "every option needs a label";
            if (text.Length > QuestionOptionDto.MaxLabelLength)
                return $"an option label is at most {QuestionOptionDto.MaxLabelLength} characters";
            if (!labels.Add(text)) return $"two options are both called \"{text}\"";
            if (text.Contains('\0')) return "an option label holds a zero character";

            if (!option.TryGetProperty("detail", out var detail) || detail.ValueKind == JsonValueKind.Null) continue;
            if (detail.ValueKind != JsonValueKind.String) return shape;
            if (detail.GetString()!.Length > QuestionOptionDto.MaxDetailLength)
                return $"an option detail is at most {QuestionOptionDto.MaxDetailLength} characters";
            if (detail.GetString()!.Contains('\0')) return "an option detail holds a zero character";
        }

        return given.TryGetProperty("recommend", out var recommend)
            && recommend.ValueKind == JsonValueKind.Number && recommend.TryGetInt32(out var at) && at >= 0 && at < offered.Count
                ? null
                : $"recommend is the index of an option, 0 to {offered.Count - 1}";
    }

    public override string Sentence(string key, string title, string with, string basis)
    {
        var ask = $"Ask on {key}, \"{title}\"";
        return Read<Args>(with) is { Question: { } question, Options: { } options }
            ? $"{ask}: {question.Trim()} Options: {string.Join("; ", options.Select(o => o.Label?.Trim()))}."
            : ask;
    }

    public override async Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct) =>
        Write(new AskBasis((await QuestionAsks.OpenBodiesAsync(host.Db, issue.Id, ct)).Count));

    public override async Task<string?> StillFitsAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct)
    {
        if (Read<AskBasis>(basis) is not { } before) return null;

        var now = (await QuestionAsks.OpenBodiesAsync(host.Db, issue.Id, ct)).Count;
        return now == before.Open ? null : $"the ticket's open questions have changed since: it holds {now} now";
    }

    public override async Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct) =>
        Read<Args>(with)?.Question?.Trim() is { } asked
        && (await QuestionAsks.OpenBodiesAsync(host.Db, issue.Id, ct)).Any(b => string.Equals(b.Trim(), asked, StringComparison.Ordinal));

    public override async Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (Read<Args>(with) is not { Question: { } question, Options: { } options, Recommend: { } at })
            return "what it was to ask was not kept";

        var offered = options.Select((o, i) => new QuestionOptionDto(
            o.Label!.Trim(), string.IsNullOrWhiteSpace(o.Detail) ? null : o.Detail.Trim(), Recommended: i == at)).ToList();

        // At the strictest level, so nothing builds or merges until it is answered. No effect is stored on an answer.
        var asked = QuestionAsks.Stage(
            host.Db, issue.Id, actorName, ActorKind.Person, question.Trim(), Questions.WriteOptions(offered), undo: null, reason: null,
            QuestionLevels.HoldName, now);

        // The message needs the question's id, which it has once saved: still inside the press's own transaction.
        await host.Db.SaveChangesAsync(ct);
        await HumanWorkAsks.QueueChatAsync(host.Db, host.ChatOutbox, host.Links, issue, asked, ct);
        return null;
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult<string?>("it cannot be undone");

    private sealed record AskBasis(int Open);

    private sealed record Args(string? Question, List<ArgOption>? Options, int? Recommend);

    private sealed record ArgOption(string? Label, string? Detail);
}

/// <summary>
/// Pauses a ticket, or lifts its pause, as <c>PUT /api/issues/{key}/priority</c> does for a person. A pause only:
/// the part never raises a ticket, so it cannot put work at the front. The change is written as the person who
/// pressed, and a person's undo puts back the level and who set it.
/// </summary>
public sealed class SetPriority : TicketAction
{
    public const string Name = "set-priority";

    public const string Pause = PriorityLevels.PausedName;
    public const string Lift = PriorityLevels.InheritName;

    private static readonly string[] Levels = [Pause, Lift];

    public override string Kind => Name;

    public override string Words => "Set the priority";

    public override string Grounds =>
        "pause a ticket whose work should wait, or lift a pause where the text shows the wait is over";

    public override string WithShape => $"{{\"level\":\"{string.Join('|', Levels)}\"}}";

    public override bool Undoable => true;

    // The route takes no key, so a key gets a refusal there.
    public override string Writes => "PUT /api/issues/{key}/priority";

    public override string? CheckWith(JsonElement? with) =>
        with is { ValueKind: JsonValueKind.Object } given
        && given.EnumerateObject().Count() == 1
        && given.TryGetProperty("level", out var level)
        && level.ValueKind == JsonValueKind.String
        && Levels.Contains(level.GetString())
            ? null
            : $"{Kind} takes with as {WithShape}";

    public override string Sentence(string key, string title, string with, string basis) =>
        LevelOf(with) == Lift ? $"Lift the pause on {key}, \"{title}\"" : $"Pause {key}, \"{title}\"";

    public override Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct) =>
        Task.FromResult(Write(new PriorityBasis(issue.Priority, issue.PrioritySetBy, issue.PrioritySetBySplit)));

    // Lifting only undoes a pause: from any other level it could raise a ticket, even to the front.
    public override Task<string?> ProposableAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct) =>
        Task.FromResult<string?>(LevelOf(with) == Lift && issue.Priority != PriorityLevels.Paused ? "it is not paused" : null);

    public override Task<string?> StillFitsAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct) =>
        Task.FromResult(Read<PriorityBasis>(basis) is { } before && before.Level != issue.Priority
            ? $"its priority has changed since: it is {PriorityLevels.OwnName(issue.Priority)} now"
            : null);

    public override Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct) =>
        Task.FromResult(issue.Priority == Target(with));

    public override Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        var target = Target(with);
        if (target is null && issue.Priority != PriorityLevels.Paused)
            return Task.FromResult<string?>("it is not paused, so there is no pause to lift");

        // Names the person and the actor itself: the ambient caller of a press is not who the press names.
        PriorityWrites.Stage(issue, target, target is null ? null : personId, actorName, now);
        return Task.FromResult<string?>(null);
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (issue.Priority != Target(with))
            return Task.FromResult<string?>($"its priority is {PriorityLevels.OwnName(issue.Priority)} now, not what the part set");
        if (Read<PriorityBasis>(basis) is not { } before) return Task.FromResult<string?>("what it held before was not kept");

        PriorityWrites.Stage(issue, before.Level, before.SetBy, actorName, now);
        // Stage cleared the mark: a split's pause comes back as it was, across project lines too.
        issue.PrioritySetBySplit = before.BySplit;
        return Task.FromResult<string?>(null);
    }

    private sealed record PriorityBasis(int? Level, Guid? SetBy, bool BySplit = false);

    private sealed record Args(string? Level);

    private static string? LevelOf(string with) => Read<Args>(with)?.Level;

    private static int? Target(string with) => LevelOf(with) == Lift ? null : PriorityLevels.Paused;
}
