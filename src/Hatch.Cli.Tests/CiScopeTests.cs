using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>.github/ci-scope.sh</c> decides which CI jobs a pull request needs from
/// the paths it changes (HA-3649), and a wrong answer there is a pull request
/// that merges with a test it never ran. So the script is run here, on the
/// changes that matter, and a guard reads the two test projects for every web
/// or docs file they name and fails if the script would let one be skipped.
/// </summary>
public sealed class CiScopeTests
{
    [Theory]
    // Web files and docs nothing .NET reads: the .NET and Docker jobs both skip.
    [InlineData("src/Hatch.Web/apps/site/src/main.ts", false, false)]
    [InlineData("src/Hatch.Web/apps/hatch/src/pages/Board.tsx", false, false)]
    [InlineData("docs/ethos.md", false, false)]
    [InlineData("docs/plans/version.md", false, false)]
    [InlineData("README.md", false, false)]
    [InlineData("src/Hatch.Web/apps/site/a.ts\ndocs/ethos.md\nCLAUDE.md", false, false)]
    // A web or docs file a .NET test or build reads: only the Docker jobs skip.
    [InlineData("src/Hatch.Web/apps/hatch/docs/cli-reference.md", true, false)]
    [InlineData("src/Hatch.Web/apps/hatch/src/lib/runnerFailureRows.ts", true, false)]
    [InlineData("src/Hatch.Web/apps/hatch/src/lib/readinessWords.fixture.json", true, false)]
    [InlineData("src/Hatch.Web/.nvmrc", true, false)]
    [InlineData("docs/hatch.md", true, false)]
    [InlineData("docs/migrations.md", true, false)]
    [InlineData("docs/hatch-planning.md", true, false)]
    [InlineData("src/Hatch.Web/apps/chrome/src/topbar.ts", true, false)]
    [InlineData("src/Hatch.Web/apps/auth/index.html", true, false)]
    [InlineData("src/Hatch.Web/apps/peck/src/main.ts", true, false)]
    [InlineData("src/Hatch.Web/packages/ui/src/index.ts", true, false)]
    [InlineData("src/Hatch.Web/package-lock.json", true, false)]
    [InlineData("src/Hatch.Web/apps/site/a.ts\ndocs/hatch.md", true, false)]
    // A .NET file the runner image never builds: only the Docker jobs skip.
    [InlineData("src/Hatch.Api/x.cs", true, false)]
    [InlineData("src/Hatch.Api.Tests/E2e/E2eHarness.cs", true, false)]
    [InlineData("src/Hatch.Cli.Tests/CiScopeTests.cs", true, false)]
    [InlineData("containers/hatch-db/pginit.sql", true, false)]
    [InlineData("scripts/hatch.sh", true, false)]
    [InlineData("scripts/old-code-check.cs", true, false)]
    [InlineData("docs/ethos.md\nsrc/Hatch.Api/x.cs", true, false)]
    // Anything else runs everything.
    [InlineData(".github/workflows/ci.yml", true, true)]
    [InlineData(".github/ci-scope.sh", true, true)]
    [InlineData("src/Hatch.Cli/Hatch.Cli.csproj", true, true)]
    [InlineData("containers/hatch-runner/Dockerfile", true, true)]
    [InlineData("containers/hatch-runner/README.md", true, true)]
    [InlineData("src/Hatch.Contracts/Dtos.cs", true, true)]
    [InlineData(".hatch/dependencies.json", true, true)]
    [InlineData("src/Hatch.slnx", true, true)]
    [InlineData("Makefile", true, true)]
    [InlineData(".gitignore", true, true)]
    [InlineData("src/Hatch.Api/x.cs\nsrc/Hatch.Cli/Program.cs", true, true)]
    [InlineData("src/Hatch.Web/apps/site/a.ts\nMakefile", true, true)]
    // A path git quoted, because it is not ASCII, matches no list.
    [InlineData("\"src/Hatch.Web/apps/site/caf\\303\\251.ts\"", true, true)]
    // Nothing to go on.
    [InlineData("", true, true)]
    public void A_change_runs_what_it_reaches(string paths, bool dotnet, bool docker)
    {
        if (OperatingSystem.IsWindows()) return;

        var scope = Run(paths);

        Assert.Equal(dotnet, scope.Dotnet);
        Assert.Equal(docker, scope.Docker);
        // The cli job publishes for the Docker jobs, so they never run without it.
        Assert.True(scope.Dotnet || !scope.Docker);
        // The CI gate refuses this pair, so the script must never say it.
        Assert.True(scope.Dotnet || !scope.Migrations);
    }

    [Theory]
    [InlineData("src/Hatch.Api/Modules/Hatch/Migrations/20261228000000_X.cs", true)]
    [InlineData("src/Hatch.Api/Migrations/20261228000000_X.cs", true)]
    [InlineData("src/Hatch.Api/Modules/Hatch/ContractSteps.cs", true)]
    [InlineData("src/Hatch.Api/Modules/IModuleContractStep.cs", true)]
    [InlineData("containers/hatch-db/pginit.sql", true)]
    [InlineData("scripts/old-code-check.cs", true)]
    [InlineData(".github/workflows/ci.yml", true)]
    [InlineData(".github/ci-scope.sh", true)]
    [InlineData("docs/ethos.md\nsrc/Hatch.Api/Migrations/20261228000000_X.cs", true)]
    [InlineData("\"src/Hatch.Api/Migrations/caf\\303\\251.cs\"", true)]
    [InlineData("", true)]
    [InlineData("src/Hatch.Api/x.cs", false)]
    [InlineData("src/Hatch.Web/apps/hatch/src/pages/Board.tsx", false)]
    [InlineData("docs/migrations.md", false)]
    public void A_change_runs_the_migration_check_when_it_could_break_it(string paths, bool migrations)
    {
        if (OperatingSystem.IsWindows()) return;

        Assert.Equal(migrations, Run(paths).Migrations);
    }

    [Theory]
    [InlineData("docs/hatch.md", false)]
    [InlineData("README.md\nCLAUDE.md", false)]
    [InlineData("src/Hatch.Web/apps/hatch/docs/cli-reference.md", false)]
    [InlineData("src/Hatch.Web/apps/site/src/main.ts", false)]
    [InlineData("src/Hatch.Web/apps/hatch/src/lib/a.test.ts", false)]
    [InlineData("src/Hatch.Cli/Program.cs\nsrc/Hatch.Cli.Tests/CiScopeTests.cs", false)]
    [InlineData("containers/hatch-runner/Dockerfile", false)]
    [InlineData("src/Hatch.Web/apps/hatch/docs/the-runner.md", true)]
    [InlineData("src/Hatch.Web/apps/hatch/src/pages/Board.tsx", true)]
    [InlineData("src/Hatch.Web/packages/ui/src/index.ts", true)]
    [InlineData("src/Hatch.Web/package-lock.json", true)]
    [InlineData("src/Hatch.Api/x.cs", true)]
    [InlineData("src/Hatch.Contracts/Dtos.cs", true)]
    [InlineData("src/Hatch.Api.Tests/E2e/E2eHarness.cs", true)]
    [InlineData("src/Hatch.Api.Tests/Deadline.cs", true)]
    [InlineData(".github/workflows/ci.yml", true)]
    [InlineData("Makefile", true)]
    [InlineData("docs/hatch.md\nsrc/Hatch.Api/x.cs", true)]
    [InlineData("\"src/Hatch.Web/apps/hatch/src/caf\\303\\251.ts\"", true)]
    [InlineData("", true)]
    public void A_change_runs_the_browser_tests_unless_no_screen_is_drawn_from_it(string paths, bool browser)
    {
        if (OperatingSystem.IsWindows()) return;

        Assert.Equal(browser, Run(paths).Browser);
    }

    [Fact]
    public void A_help_page_a_browser_test_opens_runs_the_browser_tests()
    {
        if (OperatingSystem.IsWindows()) return;

        var root = Root();
        var pages = Directory.EnumerateFiles(Path.Combine(root, "src", "Hatch.Api.Tests", "E2e"), "*.cs")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), "[\"/]docs/([a-z][a-z0-9-]*)", RegexOptions.CultureInvariant))
            .Select(match => $"src/Hatch.Web/apps/hatch/docs/{match.Groups[1].Value}.md")
            .Distinct(StringComparer.Ordinal)
            .Where(path => File.Exists(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar))))
            .ToList();

        // The guard has to find something, or a changed pattern would pass it empty.
        Assert.Contains("src/Hatch.Web/apps/hatch/docs/the-runner.md", pages);

        var skipped = pages.Where(path => !Run(path).Browser).ToList();
        Assert.True(
            skipped.Count == 0,
            $".github/ci-scope.sh would skip the browser tests for a change to: {string.Join(", ", skipped)}. " +
            "A browser test opens each of them. Add it to the help pages listed there.");
    }

    [Theory]
    [InlineData("src/Hatch.Web/apps/hatch/src/pages/Board.tsx", false)]
    [InlineData("src/Hatch.Api/x.cs", false)]
    [InlineData("docs/ethos.md", false)]
    [InlineData("src/Hatch.Web/apps/site/a.ts\nsrc/Hatch.Api/x.cs", false)]
    [InlineData("src/Hatch.Cli/Program.cs", true)]
    [InlineData("src/Hatch.Contracts/Dtos.cs", true)]
    [InlineData("containers/hatch-runner/Dockerfile", true)]
    [InlineData(".github/workflows/ci.yml", true)]
    [InlineData("", true)]
    public void A_trunk_push_skips_only_the_docker_jobs(string paths, bool docker)
    {
        if (OperatingSystem.IsWindows()) return;

        var scope = Run(paths, "trunk");

        Assert.True(scope.Dotnet);
        Assert.Equal(docker, scope.Docker);
        Assert.True(scope.Migrations);
        Assert.True(scope.Browser);
    }

    [Fact]
    public void Carriage_returns_do_not_change_the_answer()
    {
        if (OperatingSystem.IsWindows()) return;

        var scope = Run("docs/ethos.md\r\nsrc/Hatch.Web/apps/site/a.ts\r\n");

        Assert.False(scope.Dotnet);
        Assert.False(scope.Docker);
    }

    /// <summary>
    /// The files the two test projects name that nothing opens, so a change to
    /// one of them need not run the tests. Each reason is the whole case for it:
    /// a file listed here without one is a file a test may read.
    /// </summary>
    private static readonly Dictionary<string, string> NamedButNotRead = new(StringComparer.Ordinal)
    {
        ["docs/ethos.md"] = "BriefPathsTests compares the path a parser returns; it never opens the file.",
    };

    [Fact]
    public void Every_web_or_docs_file_a_test_names_runs_the_dotnet_jobs()
    {
        if (OperatingSystem.IsWindows()) return;

        var root = Root();
        var named = new SortedSet<string>(StringComparer.Ordinal);
        var literal = new Regex("\"((?:src/Hatch\\.Web/|docs/)[^\"\\\\\\s{}]*)\"", RegexOptions.CultureInvariant);

        foreach (var project in new[] { "src/Hatch.Api.Tests", "src/Hatch.Cli.Tests" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file);
                if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")) continue;

                foreach (Match match in literal.Matches(File.ReadAllText(file)))
                {
                    var path = match.Groups[1].Value;
                    if (File.Exists(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)))) named.Add(path);
                }
            }
        }

        // A few are read through Path.Combine of parts, which no literal gives away.
        named.Add("src/Hatch.Web/apps/hatch/src/lib/runnerFailureRows.ts");

        // The guard has to find something, or a changed pattern would pass it empty.
        Assert.Contains("docs/hatch.md", named);
        Assert.Contains("docs/migrations.md", named);
        Assert.Contains("src/Hatch.Web/.nvmrc", named);

        var skipped = named
            .Where(path => !NamedButNotRead.ContainsKey(path))
            .Where(path => !Run(path).Dotnet)
            .ToList();

        Assert.True(
            skipped.Count == 0,
            $".github/ci-scope.sh would skip the .NET jobs for a change to: {string.Join(", ", skipped)}. " +
            "A test names each of them. Add it to the script, with the test that reads it, or to " +
            "NamedButNotRead here, with why nothing opens it.");

        foreach (var path in NamedButNotRead.Keys)
        {
            Assert.True(File.Exists(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar))), $"{path} is gone: drop it from NamedButNotRead.");
        }
    }

    [Fact]
    public void Every_path_the_runner_image_builds_from_runs_the_docker_jobs()
    {
        if (OperatingSystem.IsWindows()) return;

        var root = Root();
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        var reference = new Regex("<ProjectReference\\s+Include=\"([^\"]+)\"", RegexOptions.CultureInvariant);

        // The projects the image publishes: the CLI and, through it, what it references.
        var projects = new SortedSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        pending.Enqueue("src/Hatch.Cli/Hatch.Cli.csproj");
        while (pending.Count > 0)
        {
            var project = pending.Dequeue();
            if (!projects.Add(project)) continue;

            var file = Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar));
            var folder = Path.GetDirectoryName(file)!;
            foreach (Match match in reference.Matches(File.ReadAllText(file)))
            {
                var target = Path.GetFullPath(Path.Combine(folder, match.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar)));
                pending.Enqueue(Path.GetRelativePath(root, target).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        foreach (var project in projects)
        {
            paths.Add(project);
            paths.Add($"{project[..project.LastIndexOf('/')]}/probe.cs");
        }

        // What the Dockerfile copies from the repository, other than the whole of it.
        var dockerfile = Path.Combine(root, "containers", "hatch-runner", "Dockerfile");
        foreach (var line in File.ReadAllLines(dockerfile))
        {
            if (!line.StartsWith("COPY ", StringComparison.Ordinal) || line.Contains("--from=", StringComparison.Ordinal)) continue;

            var source = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
            if (source != ".") paths.Add(source);
        }

        paths.Add("containers/hatch-runner/Dockerfile");

        // The guard has to find something, or an empty read would pass it.
        Assert.Contains("src/Hatch.Cli/Hatch.Cli.csproj", paths);
        Assert.Contains("src/Hatch.Contracts/Hatch.Contracts.csproj", paths);
        Assert.Contains("containers/hatch-runner/entrypoint.sh", paths);

        var skipped = paths.Where(path => !Run(path).Docker).ToList();
        Assert.True(
            skipped.Count == 0,
            $".github/ci-scope.sh would skip the Docker jobs for a change to: {string.Join(", ", skipped)}. " +
            "The runner image is built from each of them. Take them out of the .NET-only case in .github/ci-scope.sh.");
    }

    private static (bool Dotnet, bool Docker, bool Migrations, bool Browser) Run(string paths, params string[] arguments)
    {
        var info = new ProcessStartInfo("/bin/bash")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.Combine(Root(), ".github", "ci-scope.sh"));
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        using var process = Process.Start(info)!;
        process.StandardInput.Write(paths.Length == 0 ? "" : paths + "\n");
        process.StandardInput.Close();

        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, $"ci-scope.sh exited {process.ExitCode}: {error.Result}");

        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("dotnet=", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("docker=", lines[1], StringComparison.Ordinal);

        Assert.StartsWith("migrations=", lines[2], StringComparison.Ordinal);

        Assert.StartsWith("browser=", lines[3], StringComparison.Ordinal);

        return (Flag(lines[0]), Flag(lines[1]), Flag(lines[2]), Flag(lines[3]));

        static bool Flag(string line) => line[(line.IndexOf('=') + 1)..] switch
        {
            "true" => true,
            "false" => false,
            var other => throw new InvalidOperationException($"'{line}' is not true or false ({other})"),
        };
    }

    /// <summary>The repository, found the way the other tests that open a file in it find it.</summary>
    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".github", "ci-scope.sh"))) return directory.FullName;
        }

        throw new FileNotFoundException($"Could not find .github/ci-scope.sh above {AppContext.BaseDirectory}.");
    }
}
