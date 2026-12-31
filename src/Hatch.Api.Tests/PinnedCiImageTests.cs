using Hatch.Api.Tests.Hatch;
using System.Text.RegularExpressions;

namespace Hatch.Api.Tests;

/// <summary>
/// CI pulls its Postgres service from a registry that does not limit anonymous
/// pulls by address, fixed to a version and a digest, and runs nothing from a
/// floating tag. A <c>postgres:18</c> or a <c>rhysd/actionlint:latest</c> put
/// back is a job that can fail on a rate limit before any check runs, or change
/// under a green build.
///
/// <para>Needs no database - it reads text files from the repository.</para>
/// </summary>
public class PinnedCiImageTests
{
    private static readonly Regex ImageLine = new(@"^\s*image:\s*(?<ref>\S+)", RegexOptions.Multiline);

    private static readonly Regex PinnedPostgres = new(@"^public\.ecr\.aws/docker/library/postgres:(?<version>[\w.]+)@sha256:[0-9a-f]{64}$");

    private static readonly Regex DockerfileFrom = new(@"^FROM\s+postgres:(?<version>\S+)\s*$", RegexOptions.Multiline);

    // A repository the job built itself: `hatch-runner:ci`, `hatch-image-cli:ci`.
    private static readonly Regex BuiltHere = new(@"^hatch-[\w-]*$");

    private static readonly Regex Token = new(@"""[^""]*""|'[^']*'|\S+");

    // `docker run` options that take the next token as their value.
    private static readonly HashSet<string> ValueOptions =
    [
        "--entrypoint", "-v", "--volume", "-w", "--workdir", "-e", "--env", "--env-file",
        "--name", "-u", "--user", "-p", "--publish", "--network", "--mount", "-l", "--label",
    ];

    [Fact]
    public async Task EveryPostgresServiceIsThePinnedDigestAtTheVersionTheDatabaseImageShips()
    {
        var root = MinimalDatabases.RepositoryRoot();
        var ci = await File.ReadAllTextAsync(Path.Combine(root, ".github", "workflows", "ci.yml"));
        var dockerfile = await File.ReadAllTextAsync(Path.Combine(root, "containers", "hatch-db", "Dockerfile.db"));

        var from = DockerfileFrom.Match(dockerfile);
        Assert.True(from.Success, $"containers/hatch-db/Dockerfile.db has no line matching {DockerfileFrom}; this test expects `FROM postgres:<version>`.");

        var postgres = ImageLines(ci).Where(r => r.Contains("postgres", StringComparison.Ordinal)).ToList();
        Assert.True(postgres.Count > 0, ".github/workflows/ci.yml has no non-comment `image:` line naming postgres.");

        foreach (var reference in postgres)
        {
            var match = PinnedPostgres.Match(reference);
            Assert.True(
                match.Success,
                $".github/workflows/ci.yml names the Postgres image `{reference}`; it must be `public.ecr.aws/docker/library/postgres:<version>@sha256:<64 hex digits>`.");
            Assert.True(
                match.Groups["version"].Value == from.Groups["version"].Value,
                $".github/workflows/ci.yml runs Postgres {match.Groups["version"].Value} but containers/hatch-db/Dockerfile.db ships {from.Groups["version"].Value} - bump them together.");
        }
    }

    [Fact]
    public async Task NoWorkflowPullsAnImageFromNoRegistryOrAFloatingTag()
    {
        var root = MinimalDatabases.RepositoryRoot();
        var dir = Path.Combine(root, ".github", "workflows");
        var files = Directory.EnumerateFiles(dir, "*.yml").Concat(Directory.EnumerateFiles(dir, "*.yaml")).ToList();
        Assert.NotEmpty(files);

        var problems = new List<string>();
        foreach (var file in files)
        {
            var text = await File.ReadAllTextAsync(file);
            var references = ImageLines(text).Concat(DockerRunImages(text));
            foreach (var reference in references)
            {
                var problem = Problem(reference);
                if (problem is not null)
                {
                    problems.Add($"{Path.GetFileName(file)}: `{reference}` {problem}");
                }
            }
        }

        Assert.True(
            problems.Count == 0,
            "These images are not pinned: name a registry (a first segment with a `.` or a `:`) and a tag other than `latest`, or build the image in the job as `hatch-...:ci`.\n" + string.Join("\n", problems));
    }

    private static string? Problem(string reference)
    {
        // A shell variable or an expression is resolved at run time and not ours to read.
        if (reference.Contains('$'))
        {
            return null;
        }

        // Drop a digest, then split a tag off the last segment (a `:` earlier is a registry port).
        var withoutDigest = reference.Split('@')[0];
        var segments = withoutDigest.Split('/');
        var last = segments[^1];
        var colon = last.IndexOf(':');
        var tag = colon < 0 ? null : last[(colon + 1)..];
        segments[^1] = colon < 0 ? last : last[..colon];
        var repository = string.Join('/', segments);

        if (BuiltHere.IsMatch(repository))
        {
            return null;
        }

        var hasRegistry = segments.Length > 1 && (segments[0].Contains('.') || segments[0].Contains(':'));
        if (!hasRegistry)
        {
            return "names no registry";
        }

        if (string.IsNullOrEmpty(tag) || tag == "latest")
        {
            return "has no tag, or the tag `latest`";
        }

        return null;
    }

    // Every non-comment `image:` value, with a trailing comment and quotes removed.
    private static IEnumerable<string> ImageLines(string text) =>
        text.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => !line.TrimStart().StartsWith('#'))
            .Select(line => ImageLine.Match(line))
            .Where(m => m.Success)
            .Select(m => m.Groups["ref"].Value.Trim('"', '\''));

    // The image argument of every `docker run`, across `\` continuations.
    private static IEnumerable<string> DockerRunImages(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Where(line => !line.TrimStart().StartsWith('#'));
        var joined = Regex.Replace(string.Join('\n', lines), @"\\\n\s*", " ");

        foreach (Match run in Regex.Matches(joined, @"docker run\b(?<rest>[^\n]*)"))
        {
            var tokens = Token.Matches(run.Groups["rest"].Value).Select(m => m.Value).ToList();
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.StartsWith('-'))
                {
                    if (!token.Contains('=') && ValueOptions.Contains(token))
                    {
                        i++;
                    }
                    continue;
                }

                yield return token.Trim('"', '\'');
                break;
            }
        }
    }
}
