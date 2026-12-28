using System.Globalization;
using System.Text.Json;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Pauses a project, or lifts its pause, as <c>PUT /api/projects/{id}/priority</c> does for a person. A pause only, as a
/// ticket's: the part never raises a project, so lifting is proposed only on one that is paused, and puts it at normal.
/// An owner of the project may press it, and the change is theirs: their name, and the time of the press.
/// </summary>
/// <remarks>
/// Its name is not <c>set-priority</c>, which is the ticket kind's, because levels are kept per kind and a pause on a
/// project stops every ticket in it: an admin may want a different level for it than for one ticket.
/// </remarks>
public sealed class SetProjectPriority : PartAction
{
    public const string Name = "set-project-priority";

    public const string Pause = ProjectPriorities.Paused;
    public const string Lift = ProjectPriorities.Normal;

    private static readonly string[] Levels = [Pause, Lift];

    public override string Kind => Name;

    public override string Words => "Set the project's level";

    public override string Grounds =>
        "pause a whole project whose work should wait, or lift its pause where the text shows the wait is over";

    public override string WithShape => $"{{\"level\":\"{string.Join('|', Levels)}\"}}";

    public override string SubjectShape => "project:KEY, as project:AER";

    public override bool Undoable => true;

    // The route takes no key, so a key gets a refusal there.
    public override string Writes => "PUT /api/projects/{id}/priority";

    public override string Right => "the User role and to be an owner of the project";

    public override string? CheckSubject(string subject) =>
        PartSubjects.TryProject(subject, out _) ? null : $"{Kind} takes {SubjectShape}";

    public override string? CheckWith(JsonElement? with) =>
        with is { ValueKind: JsonValueKind.Object } given
        && given.EnumerateObject().Count() == 1
        && given.TryGetProperty("level", out var level)
        && level.ValueKind == JsonValueKind.String
        && Levels.Contains(level.GetString())
            ? null
            : $"{Kind} takes with as {WithShape}";

    public override string Sentence(string key, string title, string with, string basis)
    {
        var project = PartSubjects.TryProject(key, out var projectKey) ? projectKey : key;
        var named = Read<ProjectBasis>(basis)?.Name is { Length: > 0 } name ? $"{project}, \"{name}\"" : project;
        return LevelOf(with) == Lift ? $"Lift the pause on project {named}" : $"Pause project {named}";
    }

    public override string? ProjectKeyOf(string subject, string basis) => PartSubjects.TryProject(subject, out var key) ? key : null;

    public override Task<string> BasisAsync(PartActionHost host, PartTarget target, CancellationToken ct) =>
        Task.FromResult(Write(new ProjectBasis(target.Project!.Priority, target.Project.PriorityBy, target.Project.PriorityAt, target.Title)));

    // Lifting only undoes a pause: from any other level it could raise a project, even to the front.
    public override Task<string?> ProposableAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        Task.FromResult<string?>(LevelOf(with) == Lift && target.Project!.Priority != ProjectPriorities.Paused ? "it is not paused" : null);

    public override Task<string?> StillFitsAsync(PartActionHost host, PartTarget target, string with, string basis, CancellationToken ct) =>
        Task.FromResult(Read<ProjectBasis>(basis) is { } before && before.Level != target.Project!.Priority
            ? $"its level has changed since: it is {target.Project.Priority} now"
            : null);

    public override Task<bool> AlreadySoAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        Task.FromResult(target.Project!.Priority == Target(with));

    public override async Task<bool> MayAsync(PartActionHost host, Guid personId, PartTarget target, CancellationToken ct) =>
        await base.MayAsync(host, personId, target, ct)
        && await host.Db.ProjectMembers.AsNoTracking()
            .AnyAsync(m => m.ProjectId == target.Project!.Id && m.PersonId == personId && m.Role == ProjectMemberRole.Owner, ct);

    public override Task<string?> DoAsync(
        PartActionHost host, PartTarget target, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        var project = target.Project!;
        if (Target(with) == Lift && project.Priority != ProjectPriorities.Paused)
            return Task.FromResult<string?>("it is not paused, so there is no pause to lift");

        // The ambient caller of a press is not who the press names, so the actor is the one given.
        ProjectPriorityWrites.Stage(host.Db, project, Target(with), actorName, now);
        return Task.FromResult<string?>(null);
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, PartTarget target, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        var project = target.Project!;
        if (project.Priority != Target(with))
            return Task.FromResult<string?>($"its level is {project.Priority} now, not what the part set");
        if (Read<ProjectBasis>(basis) is not { } before) return Task.FromResult<string?>("what it held before was not kept");

        ProjectPriorityWrites.Stage(host.Db, project, before.Level, actorName, now, (before.By, before.At));
        return Task.FromResult<string?>(null);
    }

    private sealed record ProjectBasis(string Level, string? By, DateTimeOffset? At, string? Name);

    private sealed record Args(string? Level);

    private static string? LevelOf(string with) => Read<Args>(with)?.Level;

    private static string Target(string with) => LevelOf(with) == Lift ? Lift : Pause;
}

/// <summary>
/// Lifts a pause the board put on one session of a runner, as <c>DELETE /api/runners/{name}/sessions/{id}/pause</c> does
/// for a person. It has no undo: putting a pause back would mean writing the rows and the runner's state log again on a
/// guess, and the pause is there to stop a runner dropping tickets, so a person presses it and nothing does it alone.
/// </summary>
public sealed class LiftRunnerPause : PartAction
{
    public const string Name = "lift-runner-pause";

    public override string Kind => Name;

    public override string Words => "Lift the pause";

    public override string Grounds =>
        "lift a pause the board put on a runner, where the text shows what made it drop its tickets is dealt with";

    public override string SubjectShape => "runner:NAME:SESSIONID, as runner:Alpha:12";

    public override bool Undoable => false;

    // The route is a person's: a key, or a runner with none, is refused there.
    public override string Writes => "DELETE /api/runners/{name}/sessions/{id}/pause";

    public override string Right => "the User role, and to own the runner or be an admin";

    public override string? CheckSubject(string subject) =>
        PartSubjects.TryRunner(subject, out _, out _) ? null : $"{Kind} takes {SubjectShape}";

    public override string Sentence(string key, string title, string with, string basis) =>
        PartSubjects.TryRunner(key, out var name, out var session)
            ? $"Lift the board's pause on {name}, session {session.ToString(CultureInfo.InvariantCulture)}"
            : "Lift the board's pause on a runner";

    public override Task<string> BasisAsync(PartActionHost host, PartTarget target, CancellationToken ct) =>
        Task.FromResult(Write(new PauseBasis(target.Session!.AgentDownUntil)));

    public override ChatLink? LinkFor(ChatLinks links, string subject) =>
        PartSubjects.TryRunner(subject, out var name, out _) && links.Runner(name) is { } url ? new ChatLink(name, url) : null;

    // Only a pause the board set and that is still in force.
    public override Task<string?> ProposableAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        Task.FromResult<string?>(InForce(host, target) ? null : "it is not paused by the board");

    public override Task<string?> StillFitsAsync(PartActionHost host, PartTarget target, string with, string basis, CancellationToken ct) =>
        Task.FromResult<string?>(InForce(host, target) ? null : "the pause is not in force any more");

    public override Task<bool> AlreadySoAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        Task.FromResult(!InForce(host, target));

    public override async Task<bool> MayAsync(PartActionHost host, Guid personId, PartTarget target, CancellationToken ct) =>
        await base.MayAsync(host, personId, target, ct)
        && RunnersController.CanControl(
            target.Key!.OwnerPersonId, host.Auth.Value.Enabled, personId, await host.Roster.RoleAsync(personId, ct));

    public override async Task<string?> DoAsync(
        PartActionHost host, PartTarget target, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (host.Keys is not { } keys || host.StateLog is not { } stateLog) return "a pause cannot be lifted from here";
        if (!RunnerSessions.BoardPausedAt(target.Session!, now)) return "the pause is not in force any more";

        await RunnerPauseWrites.LiftAsync(host.Db, keys, stateLog, target.Key!, target.Session!, now, ct);
        return null;
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, PartTarget target, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult<string?>("it cannot be undone");

    private static bool InForce(PartActionHost host, PartTarget target) => RunnerSessions.BoardPausedAt(target.Session!, host.Now);

    private sealed record PauseBasis(DateTimeOffset? Until);
}

/// <summary>
/// Files a bug for a goose finding, as <c>POST /api/goose/findings/{id}/bug</c> does for a person, by the same body
/// (<see cref="FindingBugFiler"/>) and with the route's own defaults: expedited, no pre-approval, in the first column. It
/// has no undo, and filing is idempotent per finding, so a second press files nothing more.
/// </summary>
/// <remarks>
/// A finding that names no project is proposed only with the project it is to be filed in. The filer holds its own
/// connection and retries a failed save, which a press's transaction cannot carry, so it runs <see cref="DoesBeforeClaim"/>.
/// </remarks>
public sealed class FileBug : PartAction
{
    public const string Name = "file-bug";

    public override string Kind => Name;

    public override string Words => "File a bug";

    public override string Grounds =>
        "file a bug for a goose finding that has none yet, where the text shows a person would want one";

    public override string WithShape =>
        "none for a finding that names its project; {\"projectKey\":\"KEY\"} for one that names none, which the bug is filed in";

    public override string SubjectShape => "finding:ID, as finding:12";

    public override bool Undoable => false;

    public override string Writes => "POST /api/goose/findings/{id}/bug";

    public override string Right => "the User role, and the finding's project in your scope";

    public override bool DoesBeforeClaim => true;

    public override string? CheckSubject(string subject) =>
        PartSubjects.TryFinding(subject, out _) ? null : $"{Kind} takes {SubjectShape}";

    public override string? CheckWith(JsonElement? with)
    {
        if (with is null || (with.Value.ValueKind == JsonValueKind.Object && !with.Value.EnumerateObject().Any())) return null;

        var shape = $"{Kind} takes with as {WithShape}";
        return with.Value is { ValueKind: JsonValueKind.Object } given
            && given.EnumerateObject().Count() == 1
            && given.TryGetProperty("projectKey", out var key)
            && key.ValueKind == JsonValueKind.String
            && EfHatchProject.IsValidKey(key.GetString()?.Trim().ToUpperInvariant())
                ? null
                : shape;
    }

    public override string Sentence(string key, string title, string with, string basis)
    {
        var held = Read<BugBasis>(basis);
        var about = held?.Title is { Length: > 0 } t ? $"File a bug for \"{t}\"" : "File a bug for a goose finding";
        return held?.Project is { Length: > 0 } project ? $"{about} in {project}" : about;
    }

    public override ChatLink? LinkFor(ChatLinks links, string subject) =>
        links.Goose() is { } url ? new ChatLink("the goose", url) : null;

    public override string? ProjectKeyOf(string subject, string basis) => Read<BugBasis>(basis)?.Project;

    public override Task<string> BasisAsync(PartActionHost host, PartTarget target, CancellationToken ct) =>
        Task.FromResult(Write(new BugBasis(target.Title, target.Project?.Key)));

    public override Task<string?> ProposableAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct)
    {
        var finding = target.Finding!;
        var named = PartSubjects.NamedProject(with);
        if (finding.ProjectId is not null)
        {
            return Task.FromResult<string?>(named is not null && named != target.Project?.Key
                ? $"this finding is about {target.Project?.Key}, so its bug goes there: leave with out"
                : null);
        }

        return Task.FromResult<string?>(named is null ? "this finding names no project: say which with projectKey"
            : target.Project is null ? $"{named} is not a project"
            : null);
    }

    // Filing is once per finding: its bug is stored on it.
    public override Task<string?> StillFitsAsync(PartActionHost host, PartTarget target, string with, string basis, CancellationToken ct) =>
        Task.FromResult<string?>(target.Finding!.BugIssueId is null ? null : "it has a bug already");

    public override Task<bool> AlreadySoAsync(PartActionHost host, PartTarget target, string with, CancellationToken ct) =>
        Task.FromResult(target.Finding!.BugIssueId is not null);

    // A finding that names no project is seen only by a caller whose scope is everything, as the route's own filter has it.
    public override async Task<bool> SeesAsync(PartActionHost host, Guid personId, PartTarget target, CancellationToken ct)
    {
        if (target.Finding!.ProjectId is null
            && host.Auth.Value.Enabled && !(await PersonScope.ReadAsync(host.Db, personId, ct)).Unbounded)
            return false;

        return await base.SeesAsync(host, personId, target, ct);
    }

    public override async Task<string?> DoAsync(
        PartActionHost host, PartTarget target, string with, Guid personId, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (host.Filer is not { } filer) return "a bug cannot be filed from here";
        if (target.Project is not { } project) return "a bug needs a project, and this finding names none";

        // Not an owner or approver, and with no pre-approval asked: the route's defaults.
        var who = MovingPerson.Of(actorName, personId, approves: false);
        return await filer.FileAsync(target.Finding!.Id, who, project, PriorityLevels.Expedited, ct) switch
        {
            FindingBug.Refused refused => refused.Words,

            // Somebody filed it a moment ago: the finding has its one bug, which is what was asked.
            _ => null,
        };
    }

    public override Task<string?> UndoAsync(
        PartActionHost host, PartTarget target, string with, string basis, string actorName, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult<string?>("it cannot be undone");

    private sealed record BugBasis(string Title, string? Project);
}
