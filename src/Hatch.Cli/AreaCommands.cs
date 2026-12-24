using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch area</c>: a project's areas, each with the capabilities placed in it by level; a key
/// may add an area and rename one.
/// </summary>
/// <remarks>
/// Removing, moving, ordering, notes and goals are a person's, in the browser. The server refuses a
/// key those, and an add or a rename where an area has a goal. Neither verb here ever sends a
/// parent on an edit, so a rename can never be read as a move.
/// </remarks>
public sealed class AreaCommands(Cli cli)
{
    public static readonly string[] AreaUsage =
    [
        "usage: hatch area list [--project <key>]",
        "       hatch area add \"<name>\" [--project <key>] [--under <id>] [--summary \"...\"]",
        "       hatch area edit <id> [--name \"...\"] [--summary \"...\"]",
        "",
        "  hatch area list                the only project the key can see: each area, with",
        "                                 its capabilities by level, an area under another indented",
        "  hatch area list --project HA   ...a project named by its key",
        "",
        "  hatch area add \"Billing\"      a new area, last among its siblings, with no goal",
        "  hatch area add \"Invoices\" --under 12 --summary \"what it is\"",
        "                                 ...under a top-level area (its id is the # in list)",
        "  hatch area edit 12 --name \"Payments\"      rename an area",
        "  hatch area edit 12 --summary \"\"          ...--summary \"\" clears the summary",
        "",
        "  A key adds and renames; removing, moving, ordering, notes and goals are a person's, in the",
        "  browser. An area with a goal takes no new area under it and no rename: the goal ordered them.",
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
            "add" => await AddAsync(rest, ct),
            "edit" => await EditAsync(rest, ct),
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

    private async Task<int> AddAsync(string[] args, CancellationToken ct)
    {
        string? projectKey = null, summary = null, name = null;
        long? under = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--project":
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                        return Usage.Refuse(cli.Say, "--project takes a key", AreaUsage);
                    projectKey = args[++i].Trim();
                    continue;
                case "--under":
                    if (i + 1 >= args.Length || !long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var parent) || parent < 1)
                        return Usage.Refuse(cli.Say, "--under takes an area's id, a number above 0", AreaUsage);
                    under = parent;
                    i++;
                    continue;
                case "--summary":
                    if (i + 1 >= args.Length) return Usage.Refuse(cli.Say, "--summary takes some words", AreaUsage);
                    summary = args[++i];
                    continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal) || name is not null)
                return Usage.Refuse(cli.Say, $"area add does not take \"{arg}\"", AreaUsage);
            name = arg;
        }

        if (string.IsNullOrWhiteSpace(name)) return Usage.Refuse(cli.Say, "area add takes the new area's name", AreaUsage);
        if (await ProjectChoice.ResolveAsync(cli, projectKey, ct) is not { } project) return 1;

        var added = await cli.Board.AddAreaAsync(project.Id, new AreaCreateRequest(name, summary, under), ct);
        if (added is not null) cli.Say.Line($"{project.Key}: added area {added.FullName}  #{added.Id}");
        return 0;
    }

    private async Task<int> EditAsync(string[] args, CancellationToken ct)
    {
        string? name = null, summary = null, idText = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--name":
                    if (i + 1 >= args.Length) return Usage.Refuse(cli.Say, "--name takes the new name", AreaUsage);
                    name = args[++i];
                    continue;
                case "--summary":
                    if (i + 1 >= args.Length) return Usage.Refuse(cli.Say, "--summary takes some words", AreaUsage);
                    summary = args[++i];
                    continue;
            }

            if (arg.StartsWith("--", StringComparison.Ordinal) || idText is not null)
                return Usage.Refuse(cli.Say, $"area edit does not take \"{arg}\"", AreaUsage);
            idText = arg;
        }

        if (idText is null) return Usage.Refuse(cli.Say, "area edit takes the area's id", AreaUsage);
        if (!long.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
            return Usage.Refuse(cli.Say, "area edit takes an area's id, a number above 0", AreaUsage);
        if (name is null && summary is null)
            return Usage.Refuse(cli.Say, "area edit needs --name or --summary", AreaUsage);

        // The constructor, never ParentId =: a parent set at all, even null, would read as a move.
        var edited = await cli.Board.EditAreaAsync(id, new AreaPatchRequest(name, summary), ct);
        if (edited is not null) cli.Say.Line($"edited area {edited.FullName}  #{edited.Id}");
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
