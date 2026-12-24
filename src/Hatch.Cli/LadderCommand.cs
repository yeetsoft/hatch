using System.Net;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch ladder</c>: a project's ladder, and a session's proposal to change it.
/// </summary>
/// <remarks>
/// The bare form reads. <c>propose</c> files a proposal, which changes nothing live; <c>proposals</c> lists them.
/// There is no write and no decide: both are an owner's, in the project dialog.
/// </remarks>
public sealed class LadderCommand(Cli cli)
{
    public static readonly string[] LadderUsage =
    [
        "usage: hatch ladder [--project <key>]",
        "       hatch ladder propose --project <key> --reason \"...\" [--issue <key>] <file | ->",
        "       hatch ladder proposals [--project <key>] [--state pending|approved|rejected|all]",
        "",
        "  hatch ladder                   the project's ladder as YAML; one line saying its version and who last",
        "                                 changed it goes to standard error, so > file holds the YAML alone",
        "  hatch ladder propose ...       read a YAML ladder from the file, or from standard input with -,",
        "                                 and file it as a proposal; it changes nothing live",
        "  hatch ladder proposals         the proposals, oldest first: id, state, whether the ladder has",
        "                                 moved since, author, day, ticket, reason (default state: pending)",
        "",
        "  --project is needed where the key sees more than one project. --issue names the ticket the",
        "  proposal works. An owner writes a ladder and approves or rejects a proposal in the browser,",
        "  in the project dialog; this command does neither.",
    ];

    private static readonly string[] States = ["pending", "approved", "rejected", "all"];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, LadderUsage);

        var form = args is [("propose" or "proposals") and var word, ..] ? word : null;
        var rest = form is null ? args : args[1..];

        string? projectKey = null, reason = null, issue = null, state = null, source = null;

        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            switch (arg)
            {
                case "--project":
                    if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[i + 1]))
                        return Usage.Refuse(cli.Say, "--project takes a key", LadderUsage);
                    projectKey = rest[++i].Trim();
                    continue;

                case "--reason" when form == "propose":
                    if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[i + 1]))
                        return Usage.Refuse(cli.Say, "--reason takes the reason for the change", LadderUsage);
                    reason = rest[++i].Trim();
                    continue;

                case "--issue" when form == "propose":
                    if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[i + 1]))
                        return Usage.Refuse(cli.Say, "--issue takes a ticket key", LadderUsage);
                    issue = rest[++i].Trim();
                    continue;

                case "--state" when form == "proposals":
                    if (i + 1 >= rest.Length || !States.Contains(rest[i + 1], StringComparer.OrdinalIgnoreCase))
                        return Usage.Refuse(cli.Say, "--state is pending, approved, rejected or all", LadderUsage);
                    state = rest[++i].ToLowerInvariant();
                    continue;

                default:
                    if (form == "propose" && source is null && !arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        source = arg;
                        continue;
                    }

                    return Usage.Refuse(cli.Say, $"ladder does not take \"{arg}\"", LadderUsage);
            }
        }

        if (form == "propose")
        {
            if (reason is null) return Usage.Refuse(cli.Say, "a proposal needs --reason", LadderUsage);
            if (source is null) return Usage.Refuse(cli.Say, "a proposal needs a file, or - for standard input", LadderUsage);
        }

        // Resolved with no flag too: one visible project is the default, several refuse.
        if (await ProjectChoice.ResolveAsync(cli, projectKey, ct) is not { } project) return 1;

        return form switch
        {
            "propose" => await ProposeAsync(project, reason!, issue, source!, ct),
            "proposals" => await ProposalsAsync(project, state ?? "pending", ct),
            _ => await ReadAsync(project, ct),
        };
    }

    private async Task<int> ReadAsync(ProjectDto project, CancellationToken ct)
    {
        var ladder = await cli.Board.LadderAsync(project.Id, ct);
        if (ladder is null) return 1;

        // The sentence about the version goes to standard error, so standard output is the YAML alone and
        // `hatch ladder > ladder.yaml` is a file `propose` takes as it stands. On a terminal both show, in order.
        var (heading, yaml) = Draw(project.Key, ladder);
        cli.Say.Complain(heading);
        if (yaml is not null) cli.Say.Line(yaml);
        return 0;
    }

    /// <summary>
    /// The one line saying whose ladder, the version and who changed it last, and the YAML. A ladder nothing is
    /// written in - never written, or cleared - is one sentence and no YAML.
    /// </summary>
    public static (string Heading, string? Yaml) Draw(string key, ProjectLadderDto ladder)
    {
        if (LadderDto.IsEmpty(new LadderDto(ladder.Stages, ladder.Levels)))
            return ($"{key} has no ladder, and reads the house scale", null);

        var by = ladder.UpdatedBy is { Length: > 0 } who ? $", last changed by {who}" : ", last changed";
        var on = ladder.UpdatedAt is { } at ? $" on {Day(at)}" : "";
        return ($"{key} ladder, version {ladder.Version}{by}{on}", ladder.Yaml.TrimEnd('\r', '\n'));
    }

    private async Task<int> ProposeAsync(ProjectDto project, string reason, string? issue, string source, CancellationToken ct)
    {
        string yaml;
        try
        {
            // UTF-8 both ways, on every machine: a curly quote arrives as written.
            yaml = source == "-" ? cli.In.ReadAll() : await File.ReadAllTextAsync(source, new UTF8Encoding(false), ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            cli.Say.Complain($"hatch: the ladder could not be read - {e.Message}");
            return 1;
        }

        if (string.IsNullOrWhiteSpace(yaml))
        {
            cli.Say.Complain("hatch: the ladder is empty - nothing to propose");
            return 1;
        }

        var current = await cli.Board.LadderAsync(project.Id, ct);
        if (current is null) return 1;

        var path = $"/api/projects/{project.Id}/ladder/proposals";
        var request = new LadderProposalRequest(reason, issue, current.Version, null, null, yaml);
        var answer = await cli.Board.Client.Send(HttpMethod.Post, path, request, ct);

        switch (answer.Status)
        {
            case HttpStatusCode.Created:
                var filed = answer.Body.Length == 0 ? null : JsonSerializer.Deserialize(answer.Body, HatchJson.Default.LadderProposalDto);
                var id = filed is null ? "" : $" {filed.Id}";
                cli.Say.Line($"proposal{id} filed on {project.Key}; an owner approves or rejects it in the project dialog");
                return 0;

            case HttpStatusCode.BadRequest:
                foreach (var fault in Faults(answer.Body)) cli.Say.Complain($"hatch: {fault}");
                return 1;

            case HttpStatusCode.Conflict:
                cli.Say.Complain("hatch: the ladder changed while it was being proposed - read it again with hatch ladder");
                return 1;

            default:
                throw new HatchException(cli.Board.Client.Refusal(answer, path), answer.Status);
        }
    }

    /// <summary>The refusals in a <c>400</c>: each of <c>{"faults":[...]}</c>, or the body's one sentence.</summary>
    private static IEnumerable<string> Faults(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("faults", out var faults)
                && faults.ValueKind == JsonValueKind.Array)
            {
                var each = faults.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String)
                    .Select(f => f.GetString()!).ToList();
                if (each.Count > 0) return each;
            }
        }
        catch (JsonException)
        {
            // Not JSON: the sentence as it arrived.
        }

        return [new Answer(HttpStatusCode.BadRequest, body).Sentence];
    }

    private async Task<int> ProposalsAsync(ProjectDto project, string state, CancellationToken ct)
    {
        var proposals = await cli.Board.LadderProposalsAsync(project.Id, state, ct);
        if (proposals.Count == 0)
        {
            cli.Say.Line(state == "all"
                ? $"{project.Key} has no ladder proposals"
                : $"{project.Key} has no {state} ladder proposals");
            return 0;
        }

        foreach (var p in proposals)
        {
            var stale = p.OutOfDate ? "out of date" : "";
            cli.Say.Line(string.Join("  ", new[]
            {
                $"#{p.Id}", p.State, stale, p.Author, p.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                p.IssueKey ?? "-", p.Reason.ReplaceLineEndings(" "),
            }.Where((part, index) => index != 2 || part.Length > 0)));
        }

        return 0;
    }

    /// <summary>The day a change was made, in UTC so the same read prints the same on every machine: <c>13 Dec 2026</c>.</summary>
    private static string Day(DateTimeOffset at) =>
        at.UtcDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
