namespace Hatch.Cli;

/// <summary>
/// <c>hatch area</c>: a project's areas, each with the capabilities placed in it by level.
/// </summary>
/// <remarks>
/// Read only. Area writes are a person's, in the browser, and a key is refused them.
/// </remarks>
public sealed class AreaCommands(Cli cli)
{
    public static readonly string[] AreaUsage =
    [
        "usage: hatch area list [--project <key>]",
        "",
        "  hatch area list                the only project the key can see: each area, with",
        "                                 its capabilities by level, an area under another indented",
        "  hatch area list --project HA   ...a project named by its key",
        "",
        "  Area writes are a person's, in the browser. This key is refused them.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, AreaUsage);
        if (args.Length == 0) return Usage.Refuse(cli.Say, "area takes a verb", AreaUsage);

        var verb = args[0];
        var rest = args[1..];
        if (Usage.Wanted(rest)) return Usage.Print(cli.Say, AreaUsage);

        return verb switch
        {
            "list" => await ListAsync(rest, ct),
            _ => Usage.Refuse(cli.Say, $"area does not do {verb}", AreaUsage),
        };
    }

    private async Task<int> ListAsync(string[] args, CancellationToken ct)
    {
        string? projectKey = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--project")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    return Usage.Refuse(cli.Say, "--project takes a key", AreaUsage);
                projectKey = args[++i].Trim();
                continue;
            }

            return Usage.Refuse(cli.Say, $"area list does not take \"{arg}\"", AreaUsage);
        }

        if (await ProjectChoice.ResolveAsync(cli, projectKey, ct) is not { } project) return 1;

        var areas = await cli.Board.ProjectAreasAsync(project.Id, ct);
        if (areas.Count == 0)
        {
            cli.Say.Line($"{project.Key} has no areas");
            return 0;
        }

        var capabilities = await cli.Board.ProjectCapabilitiesAsync(project.Id, false, ct);
        cli.Say.Line($"{project.Key} areas");
        cli.Say.Lines(Draw(areas, capabilities));
        return 0;
    }

    /// <summary>
    /// The areas as the server ordered them (a top-level area, then those under it), each with
    /// its own capabilities by level, then id. An area under another is indented two spaces.
    /// </summary>
    public static IReadOnlyList<string> Draw(IReadOnlyList<AreaDto> areas, IReadOnlyList<CapabilityDto> capabilities)
    {
        var byArea = capabilities
            .Where(c => c.AreaId is not null)
            .GroupBy(c => c.AreaId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Level).ThenBy(c => c.Id).ToList());

        var lines = new List<string>();
        foreach (var area in areas)
        {
            var indent = area.ParentId is null ? "" : "  ";
            var held = byArea.GetValueOrDefault(area.Id) ?? [];

            lines.Add($"{indent}{area.Name}  #{area.Id}{(held.Count == 0 ? "  (no capabilities)" : "")}");
            foreach (var c in held)
                lines.Add($"{indent}  level {c.Level}  #{c.Id}  {c.State}  {Folded(c.ShortName)}");
        }

        return lines;
    }

    private static string Folded(string text) => text.ReplaceLineEndings(" ");
}
