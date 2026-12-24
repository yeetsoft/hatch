using System.Globalization;
using System.Text.Json;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What an action needs to read the board, ask a person's right and do the thing: the parts a request or a job holds.</summary>
public sealed record PartActionHost(
    HatchContext Db, ChatLinkRoster Roster, IOptions<AuthOptions> Auth, IssueMoves Moves, IActorDirectory Actors);

/// <summary>
/// One kind of thing the part may propose, and the rules that are the same whoever asks: whether a person
/// may do it, whether it still fits the ticket, how it is done and how it is put back. Code decides each of
/// these; a model only names the kind, the ticket and, where the kind takes them, its arguments.
/// </summary>
/// <remarks>
/// <para>An action may stage its change on the ticket it is given, for the caller to save together with the
/// proposal's own state, or save it itself inside the caller's transaction, so the two cannot disagree.</para>
/// <para>An action that cannot be <see cref="Undoable"/> is held at <c>propose</c>: what the part does alone,
/// a person can put back in one press.</para>
/// <para><c>with</c> is the proposal's arguments as its row keeps them, a JSON object that
/// <see cref="CheckWith"/> has passed; <c>basis</c> is <see cref="BasisAsync"/>'s answer.</para>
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

    /// <summary>Whether <see cref="UndoAsync"/> puts it back.</summary>
    public abstract bool Undoable { get; }

    /// <summary>The route the action's write goes through, as text: <c>METHOD /path</c>. A test refuses a key there.</summary>
    public abstract string Writes { get; }

    /// <summary>What a person needs to press it, as the end of "it takes ...".</summary>
    public virtual string Right => "the User role, and the ticket's project in your scope";

    /// <summary>Null where a proposal's arguments are what this kind takes, else why not. A kind with none takes nothing.</summary>
    public virtual string? CheckWith(JsonElement? with) =>
        with is null || (with.Value.ValueKind == JsonValueKind.Object && !with.Value.EnumerateObject().Any())
            ? null
            : $"{Kind} takes no with";

    /// <summary>What it would do, starting with the thing to do.</summary>
    public abstract string Sentence(string key, string title, string with, string basis);

    /// <summary>What the board holds now that <see cref="StillFitsAsync"/> and <see cref="UndoAsync"/> need later, as JSON.</summary>
    public abstract Task<string> BasisAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct);

    /// <summary>Null where this may be proposed on the ticket at all, else why not.</summary>
    public virtual Task<string?> ProposableAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct) =>
        Task.FromResult<string?>(null);

    /// <summary>Null where the board is still as it was when the action was proposed, else why not.</summary>
    public abstract Task<string?> StillFitsAsync(PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct);

    /// <summary>Whether the ticket already is as the action would leave it.</summary>
    public abstract Task<bool> AlreadySoAsync(PartActionHost host, EfHatchIssue issue, string with, CancellationToken ct);

    /// <summary>Whether the person may do it to this ticket: the role its route asks, and the project in their scope.</summary>
    public virtual async Task<bool> MayAsync(PartActionHost host, Guid personId, EfHatchIssue issue, CancellationToken ct) =>
        await host.Roster.MaySetHumanWorkAsync(personId, ct)
        && await PersonScope.SeesAsync(host.Db, host.Auth, personId, issue.ProjectId, ct);

    /// <summary>
    /// Does the action on the ticket, in <paramref name="actorName"/>'s name and with <paramref name="personId"/>'s
    /// right. Null where it did, else the sentence of the rule that refused it, with nothing changed.
    /// </summary>
    public abstract Task<string?> DoAsync(
        PartActionHost host, EfHatchIssue issue, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct);

    /// <summary>Puts the action back, or says why it cannot be.</summary>
    public abstract Task<string?> UndoAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct);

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

/// <summary>The actions there are.</summary>
public static class PartActions
{
    /// <summary>The start of the actor the part writes under. A pass is not woken by what the part itself wrote.</summary>
    public const string ActorPrefix = "Chief of Staiff";

    public static IReadOnlyList<PartAction> All { get; } = [new SetHumanWork(), new ReorderCard(), new StartAmbition()];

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
public sealed class SetHumanWork : PartAction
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
public sealed class ReorderCard : PartAction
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
public sealed class StartAmbition : PartAction
{
    public const string Name = "start-ambition";

    private const string Ambition = "ambition";

    /// <summary>The most of a title the sentence carries, so a message's title still holds what starting it means.</summary>
    private const int MostTitle = 120;

    public override string Kind => Name;

    public override string Words => "Start the ambition";

    public override string Grounds => "start an ambition that is ready, where the text shows that nothing is left to decide first";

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

    public override async Task<string?> ProposableAsync(PartActionHost host, EfHatchIssue issue, CancellationToken ct)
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
            budgetSpent: false, passFold: null);

        return stage == AmbitionStage.Ready
            ? null
            : $"it is not ready to start: {why.TrimEnd('.')}";
    }

    public override async Task<string?> StillFitsAsync(
        PartActionHost host, EfHatchIssue issue, string with, string basis, CancellationToken ct)
    {
        if (await ProposableAsync(host, issue, ct) is { } why) return why;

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
