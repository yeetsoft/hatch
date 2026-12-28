using Hatch.Api.Ef;
using System.Globalization;
using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a proposal is about, as its action reads it: a ticket, a project, a goose finding or one session of a runner.
/// Exactly one of <see cref="Issue"/>, <see cref="Project"/> (for a project's own kind), <see cref="Finding"/> and
/// <see cref="Session"/> is the subject; the rest are what it hangs on.
/// </summary>
/// <param name="Subject">The subject as the answer named it: a ticket key, <c>project:KEY</c>, <c>finding:ID</c> or <c>runner:NAME:SESSIONID</c>.</param>
/// <param name="Name">What a sentence calls it: the ticket's key, the project's key, the finding's id or the runner's name.</param>
/// <param name="Title">What a person would read it as: the ticket's title, the project's name, the finding's bug title.</param>
public sealed record PartTarget(string Subject, string Name, string Title)
{
    public EfHatchIssue? Issue { get; init; }

    /// <summary>The project it is about, or the one it would be filed in, where it has one.</summary>
    public EfHatchProject? Project { get; init; }

    public EfHatchGooseFinding? Finding { get; init; }

    public EfApiKey? Key { get; init; }

    public EfHatchRunnerSession? Session { get; init; }

    /// <summary>The project a person's scope must see for them to act on it, or null where it has none.</summary>
    public int? ProjectId => Issue?.ProjectId ?? Project?.Id;
}

/// <summary>The forms of a proposal's subject, and what each names.</summary>
public static class PartSubjects
{
    public const string ProjectPrefix = "project:";
    public const string FindingPrefix = "finding:";
    public const string RunnerPrefix = "runner:";

    private const int MostRunnerName = 200;

    public static string OfProject(string key) => ProjectPrefix + key;

    public static string OfFinding(long id) => FindingPrefix + id.ToString(CultureInfo.InvariantCulture);

    public static string OfRunner(string name, int sessionId) =>
        $"{RunnerPrefix}{name}:{sessionId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Whether it is a ticket's key, in the form <see cref="IssueKey.TryParse"/> reads.</summary>
    public static bool IsTicket(string? subject) => IssueKey.TryParse(subject, out _, out _);

    public static bool TryProject(string? subject, out string key)
    {
        key = "";
        if (subject is null || !subject.StartsWith(ProjectPrefix, StringComparison.Ordinal)) return false;

        key = subject[ProjectPrefix.Length..];
        return EfHatchProject.IsValidKey(key);
    }

    public static bool TryFinding(string? subject, out long id)
    {
        id = 0;
        return subject is not null && subject.StartsWith(FindingPrefix, StringComparison.Ordinal)
            && subject[FindingPrefix.Length..] is { Length: > 0 and <= 18 } digits && digits.All(c => c is >= '0' and <= '9')
            && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    /// <summary>The name is everything between the prefix and the last colon, so a name may hold one.</summary>
    public static bool TryRunner(string? subject, out string name, out int sessionId)
    {
        name = "";
        sessionId = 0;
        if (subject is null || !subject.StartsWith(RunnerPrefix, StringComparison.Ordinal)) return false;

        var rest = subject[RunnerPrefix.Length..];
        var colon = rest.LastIndexOf(':');
        if (colon <= 0) return false;

        name = rest[..colon];
        var session = rest[(colon + 1)..];
        return name.Length <= MostRunnerName && !name.Any(char.IsControl) && name.Trim() == name
            && session.Length is > 0 and <= 9 && session.All(c => c is >= '0' and <= '9')
            && int.TryParse(session, NumberStyles.None, CultureInfo.InvariantCulture, out sessionId) && sessionId > 0;
    }

    /// <summary>
    /// The thing a subject names, read past the query filters (who may act on it is <see cref="PartAction.MayAsync"/>'s),
    /// or null where there is none. <paramref name="args"/> is the proposal's <c>with</c>: a finding with no project is
    /// filed in the one it names.
    /// </summary>
    public static async Task<PartTarget?> ResolveAsync(PartActionHost host, string subject, string args, CancellationToken ct)
    {
        var db = host.Db;
        if (IssueKey.TryParse(subject, out var projectKey, out var number))
        {
            var issue = await db.Issues.IgnoreQueryFilters().BoardsOnly().Include(i => i.Project)
                .WithKey(projectKey, number).FirstOrDefaultAsync(ct);
            return issue is null ? null : new PartTarget(subject, IssueKey.Format(issue.Project!.Key, issue.Number), issue.Title) { Issue = issue };
        }

        if (TryProject(subject, out var key))
        {
            var project = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Key == key && p.Kind == ProjectKinds.Board, ct);
            return project is null ? null : new PartTarget(subject, project.Key, project.Name) { Project = project };
        }

        if (TryFinding(subject, out var findingId))
        {
            var finding = await db.GooseFindings.IgnoreQueryFilters().Include(f => f.Project).FirstOrDefaultAsync(f => f.Id == findingId, ct);
            if (finding is null) return null;

            // One with no project of its own is filed where the proposal says.
            var project = finding.Project;
            if (project is null && NamedProject(args) is { } named)
                project = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Key == named && p.Kind == ProjectKinds.Board, ct);

            return new PartTarget(subject, $"finding {findingId.ToString(CultureInfo.InvariantCulture)}", FindingBugs.Title(finding))
                { Finding = finding, Project = project };
        }

        if (TryRunner(subject, out var name, out var sessionId) && host.Keys is { } keys)
        {
            var runner = (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.Ordinal));
            if (runner is null) return null;

            var session = await db.RunnerSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.ApiKeyId == runner.Id, ct);
            return session is null ? null : new PartTarget(subject, runner.Name, $"session {sessionId.ToString(CultureInfo.InvariantCulture)}")
                { Key = runner, Session = session };
        }

        return null;
    }

    /// <summary>The project key a <c>with</c> names, upper-cased, or null.</summary>
    public static string? NamedProject(string args)
    {
        try
        {
            using var doc = JsonDocument.Parse(args);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("projectKey", out var named) && named.ValueKind == JsonValueKind.String
                    ? named.GetString()?.Trim().ToUpperInvariant()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
