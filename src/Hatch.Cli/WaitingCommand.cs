using System.Globalization;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch waiting</c>: everything that waits on a person, one line for each item.
/// </summary>
/// <remarks>
/// Prints what <c>GET /api/waiting</c> answers and works nothing out again: the order, <c>Holds</c>,
/// <c>Frees</c> and the minutes are the route's own. The one thing worked out here is how long an item
/// has waited, from its <c>Since</c> and this machine's clock.
/// </remarks>
public sealed class WaitingCommand(Cli cli)
{
    public static readonly string[] WaitingUsage =
    [
        "usage: hatch waiting [--mine] [--project <KEY>] [--json]",
        "",
        "  What waits on a person, one line for each item, most freed for least time",
        "  first. A line reads: rank, ticket (or the kind, where there is none), kind,",
        "  how many tickets it holds and frees, minutes it takes, how long it has",
        "  waited, and what to do.",
        "",
        "  --mine           only what you can clear; for a key, what its owner can",
        "  --project <KEY>  narrow it to one project; every project by default",
        "  --json           the endpoint's own answer, and nothing else",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, WaitingUsage);

        var mine = false;
        var json = false;
        string? projectKey = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg == "--mine") { mine = true; continue; }
            if (arg == "--json") { json = true; continue; }

            if (arg == "--project")
            {
                if (i + 1 >= args.Length || args[i + 1].Length == 0 || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    return Usage.Refuse(cli.Say, "--project takes a key", WaitingUsage);
                projectKey = args[++i];
                continue;
            }

            return Usage.Refuse(cli.Say, $"waiting does not take \"{arg}\"", WaitingUsage);
        }

        var query = new List<string>();
        if (mine) query.Add("for=me");

        // The route takes only an id, and hatch speaks keys.
        if (projectKey is not null)
        {
            var projects = await cli.Board.ProjectsAsync(ct);
            var match = projects.FirstOrDefault(p => p.Key.Equals(projectKey, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                cli.Say.Complain($"hatch: there is no project {projectKey}");
                return 1;
            }

            query.Add($"projectId={match.Id}");
        }

        var path = query.Count == 0 ? "/api/waiting" : $"/api/waiting?{string.Join('&', query)}";
        var answer = await cli.Board.Client.Send(HttpMethod.Get, path, null, ct);
        if (!answer.Ok)
        {
            cli.Say.Complain(cli.Board.Client.Refusal(answer, path));
            return 1;
        }

        if (json)
        {
            if (answer.Body.Length > 0) cli.Say.Lines(answer.Body.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'));
            return 0;
        }

        WaitingDto? waiting;
        try
        {
            waiting = JsonSerializer.Deserialize(answer.Body, HatchJson.Default.WaitingDto);
        }
        catch (JsonException e)
        {
            cli.Say.Complain($"hatch: {path} answered with something that is not a waiting list: {e.Message}");
            return 1;
        }

        if (waiting?.Items is not { } items)
        {
            cli.Say.Complain($"hatch: {path} answered with something that is not a waiting list");
            return 1;
        }

        cli.Say.Lines(Render(items, cli.Clock.GetUtcNow()));
        return 0;
    }

    /// <summary>One line for each item, in the order the route sent them.</summary>
    public static IReadOnlyList<string> Render(IReadOnlyList<WaitingItemDto> items, DateTimeOffset now) =>
        items.Count == 0
            ? ["nothing waits on anyone"]
            : items.Select((item, at) => Line(at + 1, item, now)).ToList();

    private static string Line(int rank, WaitingItemDto item, DateTimeOffset now)
    {
        // A group of tickets done in one sitting is named by all its keys.
        var name = item.Tickets is { Count: > 1 } tickets ? string.Join("+", tickets.Select(t => t.Key)) : item.Key ?? item.Kind;
        if (item.Also.Count > 0) name += $" +{item.Also.Count} more";

        var fields = new List<string> { rank.ToString(CultureInfo.InvariantCulture), name };

        // Where there is no ticket the kind already stands in the key's place.
        if (item.Key is not null) fields.Add(item.Kind);

        fields.Add($"Holds {item.Holds} {(item.Holds == 1 ? "ticket" : "tickets")}, frees {item.Frees}");
        fields.Add($"{item.Minutes}m");
        fields.Add(Waited(now - item.Since));
        fields.Add(item.Do);

        return string.Join("  ", fields);
    }

    /// <summary>The largest whole unit: <c>3d</c>, <c>5h</c>, <c>12m</c>, and <c>0m</c> under a minute.</summary>
    private static string Waited(TimeSpan waited)
    {
        if (waited.TotalDays >= 1) return $"{(int)waited.TotalDays}d";
        if (waited.TotalHours >= 1) return $"{(int)waited.TotalHours}h";

        // A clock behind the server's would otherwise read less than nothing.
        return $"{Math.Max(0, (int)waited.TotalMinutes)}m";
    }
}
