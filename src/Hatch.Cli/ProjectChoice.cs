namespace Hatch.Cli;

/// <summary>
/// Which project a command is about, where it takes <c>--project</c> and the
/// key may see more than one. Shared by the commands that name a project by its
/// key rather than by a ticket.
/// </summary>
public static class ProjectChoice
{
    /// <summary>
    /// The project, by <paramref name="projectKey"/> or else the only one the key
    /// can see; null after saying why not.
    /// </summary>
    public static async Task<ProjectDto?> ResolveAsync(Cli cli, string? projectKey, CancellationToken ct)
    {
        var projects = await cli.Board.ProjectsAsync(ct);

        if (projectKey is not null)
        {
            var match = projects.FirstOrDefault(p => p.Key.Equals(projectKey, StringComparison.OrdinalIgnoreCase));
            if (match is null) cli.Say.Complain($"hatch: there is no project {projectKey}");
            return match;
        }

        if (projects.Count == 1) return projects[0];

        cli.Say.Complain(projects.Count == 0
            ? "hatch: this key can see no project - pass --project KEY"
            : $"hatch: this key can see {projects.Count} projects - pass --project KEY ({string.Join(", ", projects.Select(p => p.Key))})");
        return null;
    }
}
