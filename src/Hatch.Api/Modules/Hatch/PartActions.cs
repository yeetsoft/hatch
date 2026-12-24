using System.Text.Json;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What an action needs to ask a person's right and read a ticket: the parts a request or a job holds.</summary>
public sealed record PartActionHost(HatchContext Db, ChatLinkRoster Roster, IOptions<AuthOptions> Auth);

/// <summary>
/// One kind of thing the part may propose, and the rules that are the same whoever asks: whether a person
/// may do it, whether it still fits the ticket, how it is done and how it is put back. Code decides each of
/// these; a model only names the kind and the ticket.
/// </summary>
/// <remarks>
/// <para>An action stages its change on the ticket it is given and never saves: the caller saves the change
/// together with the proposal's own state, so the two cannot disagree.</para>
/// <para>An action that cannot be <see cref="Undoable"/> is held at <c>propose</c>: what the part does alone,
/// a person can put back in one press.</para>
/// </remarks>
public abstract class PartAction
{
    /// <summary>The name a pass proposes it by.</summary>
    public abstract string Kind { get; }

    /// <summary>What the button says.</summary>
    public abstract string Words { get; }

    /// <summary>Whether <see cref="UndoAsync"/> puts it back.</summary>
    public abstract bool Undoable { get; }

    /// <summary>The route the action's write goes through, as text: <c>METHOD /path</c>. A test refuses a key there.</summary>
    public abstract string Writes { get; }

    /// <summary>What it would do, starting with the thing to do.</summary>
    public abstract string Sentence(string key, string title);

    /// <summary>What the ticket holds now that <see cref="StillFitsAsync"/> and <see cref="UndoAsync"/> need later, as JSON.</summary>
    public abstract string Basis(EfHatchIssue issue);

    /// <summary>Null where the ticket is still as it was when the action was proposed, else why not.</summary>
    public abstract Task<string?> StillFitsAsync(EfHatchIssue issue, string basis);

    /// <summary>Whether the ticket already is as the action would leave it.</summary>
    public abstract Task<bool> AlreadySoAsync(EfHatchIssue issue);

    /// <summary>Whether the person may do it to this ticket: the role its route asks, and the project in their scope.</summary>
    public abstract Task<bool> MayAsync(PartActionHost host, Guid personId, EfHatchIssue issue, CancellationToken ct);

    /// <summary>Stages the action on the ticket, in <paramref name="actorName"/>'s name.</summary>
    public abstract Task DoAsync(EfHatchIssue issue, string actorName, DateTimeOffset now);

    /// <summary>Stages the action's undo, or says why it cannot be put back.</summary>
    public abstract Task<string?> UndoAsync(EfHatchIssue issue, string basis, string actorName, DateTimeOffset now);
}

/// <summary>The actions there are.</summary>
public static class PartActions
{
    /// <summary>The start of the actor the part writes under. A pass is not woken by what the part itself wrote.</summary>
    public const string ActorPrefix = "Chief of Staiff";

    public static IReadOnlyList<PartAction> All { get; } = [new SetHumanWork()];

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

    public override bool Undoable => true;

    public override string Writes => "PUT /api/issues/{key}/human-work";

    public override string Sentence(string key, string title) => $"Set {key}, \"{title}\", as human work";

    public override string Basis(EfHatchIssue issue) =>
        JsonSerializer.Serialize(new HumanBasis(Held(issue)));

    public override Task<string?> StillFitsAsync(EfHatchIssue issue, string basis) =>
        Task.FromResult(Read(basis) is { } before && before.From != Held(issue)
            ? $"its human work has changed since: it is {Held(issue)} now"
            : null);

    public override Task<bool> AlreadySoAsync(EfHatchIssue issue) => Task.FromResult(Held(issue) == HumanWorkValues.Human);

    public override async Task<bool> MayAsync(PartActionHost host, Guid personId, EfHatchIssue issue, CancellationToken ct) =>
        await host.Roster.MaySetHumanWorkAsync(personId, ct)
        && await PersonScope.SeesAsync(host.Db, host.Auth, personId, issue.ProjectId, ct);

    public override Task DoAsync(EfHatchIssue issue, string actorName, DateTimeOffset now)
    {
        HumanWorkWrites.Stage(issue, true, actorName, now);
        return Task.CompletedTask;
    }

    public override Task<string?> UndoAsync(EfHatchIssue issue, string basis, string actorName, DateTimeOffset now)
    {
        if (Held(issue) != HumanWorkValues.Human)
            return Task.FromResult<string?>($"its human work is {Held(issue)} now, not what the part set");
        if (Read(basis) is not { } before || !HumanWorkValues.TryParse(before.From, out var value, out var local))
            return Task.FromResult<string?>("what it held before was not kept");

        HumanWorkWrites.Stage(issue, value, actorName, now, local);
        return Task.FromResult<string?>(null);
    }

    private sealed record HumanBasis(string From);

    private static string Held(EfHatchIssue issue) => HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true);

    private static HumanBasis? Read(string basis)
    {
        try
        {
            return JsonSerializer.Deserialize<HumanBasis>(basis, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
