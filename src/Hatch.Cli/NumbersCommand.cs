using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch numbers</c>: the numbers posted on a project's areas - read, posted one at a time or from a file, and
/// removed by name.
/// </summary>
/// <remarks>
/// Calls the routes of <c>AreaNumbersController</c> and the readiness read; adds none. A rule broken is the API's
/// to say, so its sentence is printed as it came. Only what would change which route a request reaches is refused
/// here: a name of <c>.</c> or <c>..</c> in a path, a day that is not a day, and a file the server could not read.
/// </remarks>
public sealed class NumbersCommand(Cli cli)
{
    public static readonly string[] NumbersUsage =
    [
        "usage: hatch numbers [--project <key>]",
        "       hatch numbers history <area> [--name <name>] [--from <day>] [--to <day>] [--project <key>]",
        "       hatch numbers post <area> <name> <value> [--day <day>] [--project <key>]",
        "       hatch numbers post --file <path | -> [--project <key>]",
        "       hatch numbers remove <name> [--project <key>]",
        "",
        "  hatch numbers                  each area's numbers, one line for each name: the latest value, its",
        "                                 day, and the values 7 and 28 days before it where there are any",
        "  hatch numbers history <area>   every value of the area, oldest first, and who posted it;",
        "                                 --name, --from and --to narrow it (days are YYYY-MM-DD, both inclusive)",
        "  hatch numbers post <area> <name> <value>",
        "                                 store one value, for today on this machine's clock unless --day says",
        "                                 otherwise; a value posted again for the same day replaces it",
        "  hatch numbers post --file <path>",
        "                                 store a CSV file, or standard input with -, all or none; at most 1,000 rows",
        "  hatch numbers remove <name>    remove the name from every area of the project, and say how many went",
        "",
        "  An area is named as `hatch area list` prints it, in any case. A name is 1 to 40 lower-case letters,",
        "  digits and hyphens, and starts with a letter. --project is needed where the key sees more than one project.",
        "",
        "  The CSV has a header of name, day, value and one of area or areaId, in any case and any order:",
        "      area,name,day,value",
        "      Pricing,visits,2026-12-22,412",
    ];

    private const string NotAName = "a name is 1 to 40 lower-case letters, digits and hyphens, and starts with a letter";
    private const string NotADay = "a day is written YYYY-MM-DD";
    private const int ErrorsShown = 20;

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, NumbersUsage);

        var verb = args is [("history" or "post" or "remove") and var word, ..] ? word : null;
        var rest = verb is null ? args : args[1..];
        if (verb is not null && Usage.Wanted(rest)) return Usage.Print(cli.Say, NumbersUsage);

        var heading = verb is null ? "numbers" : $"numbers {verb}";
        string? projectKey = null, name = null, from = null, to = null, day = null, source = null;
        var positionals = new List<string>();

        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];

            // Only --word is a flag: a value such as -3.5 is a positional.
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (verb is null) return Usage.Refuse(cli.Say, $"numbers does not take \"{arg}\"", NumbersUsage);
                positionals.Add(arg);
                continue;
            }

            var takes = arg switch
            {
                "--project" => "a key",
                "--name" when verb == "history" => "a name",
                "--from" when verb == "history" => "a day",
                "--to" when verb == "history" => "a day",
                "--day" when verb == "post" => "a day",
                "--file" when verb == "post" => "a path, or - for standard input",
                _ => null,
            };
            if (takes is null) return Usage.Refuse(cli.Say, $"{heading} does not take \"{arg}\"", NumbersUsage);
            if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[i + 1]))
                return Usage.Refuse(cli.Say, $"{arg} takes {takes}", NumbersUsage);

            var value = rest[++i].Trim();
            switch (arg)
            {
                case "--project": projectKey = value; break;
                case "--name": name = value; break;
                case "--from": from = value; break;
                case "--to": to = value; break;
                case "--day": day = value; break;
                default: source = value; break;
            }
        }

        if (verb == "history" && positionals.Count != 1)
            return Usage.Refuse(cli.Say, "numbers history takes one area", NumbersUsage);
        if (verb == "remove" && positionals.Count != 1)
            return Usage.Refuse(cli.Say, "numbers remove takes one name", NumbersUsage);
        if (verb == "post" && source is not null)
        {
            if (positionals.Count > 0)
                return Usage.Refuse(cli.Say, "numbers post --file takes no area, name or value: the file has them", NumbersUsage);
            if (day is not null)
                return Usage.Refuse(cli.Say, "numbers post --file takes no --day: each row has its own", NumbersUsage);
        }
        else if (verb == "post" && positionals.Count != 3)
            return Usage.Refuse(cli.Say, "numbers post takes an area, a name and a value, or --file", NumbersUsage);

        // Everything that can be refused without asking anyone is refused before the project is resolved.
        IReadOnlyList<NumbersCsv.Row> rows = [];
        if (verb == "post" && source is not null)
        {
            if (await ReadFileAsync(source, ct) is not { } read) return 1;
            rows = read;
        }
        else if (verb == "post")
        {
            if (!IsAPathSegment(positionals[1])) return Complained(NotAName);
            day ??= cli.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return Complained(NotADay);
        }
        else if (verb == "remove" && !IsAPathSegment(positionals[0]))
            return Complained(NotAName);

        // Resolved with no flag too: one visible project is the default, several refuse.
        if (await ProjectChoice.ResolveAsync(cli, projectKey, ct) is not { } project) return 1;

        return verb switch
        {
            "history" => await HistoryAsync(project, positionals[0], name, from, to, ct),
            "post" when source is not null => await PostFileAsync(project, rows, ct),
            "post" => await PostOneAsync(project, positionals[0], positionals[1], positionals[2], day!, ct),
            "remove" => await RemoveAsync(project, positionals[0], ct),
            _ => await ReadAsync(project, ct),
        };
    }

    private int Complained(string sentence)
    {
        cli.Say.Complain($"hatch: {sentence}");
        return 1;
    }

    /// <summary>
    /// Whether a name may go in a URL path as it is. <c>.</c> and <c>..</c> are not escaped by
    /// <see cref="Uri.EscapeDataString"/> and are resolved away as path segments, which would call another route.
    /// </summary>
    private static bool IsAPathSegment(string name) => !string.IsNullOrWhiteSpace(name) && name is not ("." or "..");

    private async Task<IReadOnlyList<NumbersCsv.Row>?> ReadFileAsync(string source, CancellationToken ct)
    {
        string text;
        try
        {
            // UTF-8 both ways, on every machine: a curly quote arrives as written.
            text = source == "-" ? cli.In.ReadAll() : await File.ReadAllTextAsync(source, new UTF8Encoding(false), ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Complained($"the file could not be read - {e.Message}");
            return null;
        }

        var parsed = NumbersCsv.Parse(text);
        if (!parsed.Refused) return parsed.Rows;

        foreach (var error in parsed.Errors.Take(ErrorsShown)) cli.Say.Complain($"hatch: {error}");
        if (parsed.Errors.Count > ErrorsShown) cli.Say.Complain($"hatch: ...and {parsed.Errors.Count - ErrorsShown} more");
        cli.Say.Complain("hatch: nothing was written");
        return null;
    }

    private async Task<int> ReadAsync(ProjectDto project, CancellationToken ct)
    {
        var read = await cli.Board.ReadinessAsync(project.Id, null, ct);
        var areas = read?.Projects.FirstOrDefault(p => p.Id == project.Id)?.Areas ?? [];

        var lines = new List<string>();
        foreach (var area in areas)
        foreach (var n in area.Numbers ?? [])
        {
            var line = $"{area.Name}  {n.Name}  {Num(n.Value)} on {Day(n.Day)}";
            if (n.SevenDaysBefore is { } seven) line += $"  7 days before: {Num(seven)}";
            if (n.TwentyEightDaysBefore is { } twentyEight) line += $"  28 days before: {Num(twentyEight)}";
            lines.Add(line);
        }

        if (lines.Count == 0) cli.Say.Line($"{project.Key} has no numbers");
        else cli.Say.Lines(lines);
        return 0;
    }

    private async Task<int> HistoryAsync(ProjectDto project, string areaName, string? name, string? from, string? to, CancellationToken ct)
    {
        if (await FindAreaAsync(project, areaName, ct) is not { } area) return 1;

        var query = new List<string>();
        if (name is not null) query.Add($"name={Uri.EscapeDataString(name)}");
        if (from is not null) query.Add($"from={Uri.EscapeDataString(from)}");
        if (to is not null) query.Add($"to={Uri.EscapeDataString(to)}");

        var path = $"/api/areas/{area.Id}/numbers{(query.Count == 0 ? "" : "?" + string.Join("&", query))}";
        var answer = await cli.Board.Client.Send(HttpMethod.Get, path, null, ct);
        if (answer.Status == HttpStatusCode.BadRequest) return Complained(answer.Sentence);
        if (answer.Status != HttpStatusCode.OK) throw new HatchException(cli.Board.Client.Refusal(answer, path), answer.Status);

        var values = JsonSerializer.Deserialize(answer.Body, HatchJson.Default.ListAreaNumberDto) ?? [];
        if (values.Count == 0)
        {
            cli.Say.Line(query.Count == 0 ? $"{area.Name} has no numbers" : $"{area.Name} has no numbers that match");
            return 0;
        }

        cli.Say.Lines(values.Select(v => $"{Day(v.Day)}  {v.Name}  {Num(v.Value)}  by {v.PostedBy}"));
        return 0;
    }

    private async Task<int> PostOneAsync(ProjectDto project, string areaName, string name, string value, string day, CancellationToken ct)
    {
        if (await FindAreaAsync(project, areaName, ct) is not { } area) return 1;

        var path = $"/api/areas/{area.Id}/numbers/{Uri.EscapeDataString(name)}/{Uri.EscapeDataString(day)}";
        var answer = await cli.Board.Client.Send(HttpMethod.Put, path, new AreaNumberRequest(ValueOf(value)), ct);
        if (answer.Status == HttpStatusCode.BadRequest) return Complained(answer.Sentence);
        if (answer.Status != HttpStatusCode.OK) throw new HatchException(cli.Board.Client.Refusal(answer, path), answer.Status);

        var stored = answer.Body.Length == 0 ? null : JsonSerializer.Deserialize(answer.Body, HatchJson.Default.AreaNumberDto);
        cli.Say.Line($"posted {name} {(stored is null ? value : Num(stored.Value))} on {area.Name} for {(stored is null ? day : Day(stored.Day))}");
        return 0;
    }

    private async Task<int> PostFileAsync(ProjectDto project, IReadOnlyList<NumbersCsv.Row> rows, CancellationToken ct)
    {
        var entries = rows
            .Select(r => (AreaNumberEntry?)new AreaNumberEntry(r.AreaId, r.Area, r.Name, r.Day, ValueOf(r.Value)))
            .ToList();

        var path = $"/api/projects/{project.Id}/numbers";
        var answer = await cli.Board.Client.Send(HttpMethod.Post, path, new AreaNumberBatchRequest(entries), ct);

        if (answer.Status == HttpStatusCode.BadRequest)
        {
            if (Refused(answer.Body) is not { } refused) return Complained(answer.Sentence);

            foreach (var entry in refused)
            {
                // The position stays beside the line: one sentence of the API's names positions.
                var where = entry.Position >= 1 && entry.Position <= rows.Count
                    ? $"line {rows[entry.Position - 1].Line} (position {entry.Position})"
                    : $"position {entry.Position}";
                cli.Say.Complain($"hatch: {where}: {entry.Sentence}");
            }

            cli.Say.Complain("hatch: nothing was written");
            return 1;
        }

        if (answer.Status != HttpStatusCode.OK) throw new HatchException(cli.Board.Client.Refusal(answer, path), answer.Status);

        var wrote = JsonSerializer.Deserialize(answer.Body, HatchJson.Default.AreaNumberBatchDto) ?? new AreaNumberBatchDto(0, 0);
        var count = wrote.Added + wrote.Replaced;
        cli.Say.Line($"posted {count} {(count == 1 ? "number" : "numbers")} on {project.Key}: {wrote.Added} added, {wrote.Replaced} replaced");
        return 0;
    }

    /// <summary>The entries a <c>400</c> refused, where it is the batch's own refusal; null for any other.</summary>
    private static IReadOnlyList<AreaNumberRefusalDto>? Refused(string body)
    {
        try
        {
            var refused = JsonSerializer.Deserialize(body, HatchJson.Default.AreaNumbersRefusedDto)?.Refused;
            return refused is { Count: > 0 } ? refused : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<int> RemoveAsync(ProjectDto project, string name, CancellationToken ct)
    {
        var path = $"/api/projects/{project.Id}/numbers/{Uri.EscapeDataString(name)}";
        var answer = await cli.Board.Client.Send(HttpMethod.Delete, path, null, ct);
        if (answer.Status == HttpStatusCode.BadRequest) return Complained(answer.Sentence);
        if (answer.Status != HttpStatusCode.OK) throw new HatchException(cli.Board.Client.Refusal(answer, path), answer.Status);

        var removed = JsonSerializer.Deserialize(answer.Body, HatchJson.Default.AreaNumbersRemovedDto)?.Removed ?? 0;
        cli.Say.Line($"removed {removed} {(removed == 1 ? "value" : "values")} of {name} from {project.Key}");
        return 0;
    }

    private async Task<AreaDto?> FindAreaAsync(ProjectDto project, string name, CancellationToken ct)
    {
        var areas = await cli.Board.ProjectAreasAsync(project.Id, ct);
        var found = areas.FirstOrDefault(a => string.Equals(a.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (found is null) Complained($"{project.Key} has no area named \"{name}\"");
        return found;
    }

    /// <summary>
    /// The text as the JSON it is, where it is JSON, and else as a JSON string, so the API says what is wrong with
    /// it in its own words. Never read as a <see cref="decimal"/>: what was typed is what is sent.
    /// </summary>
    private static JsonElement ValueOf(string text)
    {
        try
        {
            using var parsed = JsonDocument.Parse(text);
            return parsed.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var quoted = JsonDocument.Parse($"\"{JsonEncodedText.Encode(text)}\"");
            return quoted.RootElement.Clone();
        }
    }

    /// <summary>A value without a thousands separator or a trailing zero, the same on every machine.</summary>
    private static string Num(decimal value) =>
        (value / 1.000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
