using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>trunk</c> - each trunk build of the project, and for a failing one who is
/// fixing it. It reads and sets nothing.
/// </summary>
public sealed class TrunkCommandTests
{
    private const string Repo = "example.test/o/r";

    private static ProjectDto AProject(string key = "AER", params string[] canonicals) =>
        new(1, key, key, 0, DateTimeOffset.UnixEpoch, null, null,
            (canonicals.Length == 0 ? [Repo] : canonicals).Select(c => new ProjectRepositoryDto($"git@{c}.git", c, null)).ToList(),
            null, [], false, false);

    private static TrunkBuildDto ABuild(
        string verdict = BuildVerdicts.Passed, string trunk = "main", string canonical = Repo,
        string sha = "0123456789abcdef", string[]? failing = null, string? fixer = null,
        string[]? outageChecks = null, DateTimeOffset? since = null, string? projectKey = "AER") =>
        new(
            1, $"git@{canonical}.git", canonical, trunk, sha, DateTimeOffset.UnixEpoch, verdict,
            (failing ?? []).Select(f => new FailingCheckDto(f)).ToList(), DateTimeOffset.UnixEpoch, "runner", "hatch",
            fixer, projectKey, 0, fixer, outageChecks, since);

    private static CliHarness Served(IReadOnlyList<ProjectDto> projects, params TrunkBuildDto[] builds)
    {
        var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", projects);
        h.Wire.Json("GET", "/api/trunk-builds", builds.ToList());
        return h;
    }

    [Fact]
    public async Task One_line_a_trunk_build_and_none_failing_says_so_and_exits_zero()
    {
        using var h = Served([AProject()], ABuild(), ABuild(trunk: "release", sha: "fedcba98"));

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync([], default));

        Assert.Equal(
            $"main on {Repo}  0123456  passed\nrelease on {Repo}  fedcba9  passed\nno trunk is failing", h.Said);
    }

    [Fact]
    public async Task With_no_builds_at_all_it_prints_only_that_no_trunk_is_failing()
    {
        using var h = Served([AProject()]);

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync([], default));
        Assert.Equal("no trunk is failing", h.Said);
    }

    [Fact]
    public async Task A_failing_build_names_its_checks_since_when_and_who_is_fixing_it()
    {
        using var h = Served(
            [AProject()],
            ABuild(
                BuildVerdicts.Failed, failing: ["web"], outageChecks: ["api", "web"], fixer: "AER-9",
                since: new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.FromHours(-5))));

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync([], default));

        Assert.Equal($"main on {Repo}  0123456  failed  api, web  since 2026-12-15 04:30 UTC  fixed by AER-9", h.Said);
    }

    [Fact]
    public async Task A_failing_build_nobody_fixes_says_so_and_falls_back_to_the_checks_failing_now()
    {
        using var h = Served([AProject()], ABuild(BuildVerdicts.Failed, failing: ["web", "api"]));

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync([], default));

        Assert.Equal($"main on {Repo}  0123456  failed  api, web  nobody is fixing it", h.Said);
    }

    [Fact]
    public async Task A_pending_build_with_nothing_failed_reads_still_running_and_one_with_a_failed_check_reads_failing()
    {
        using var running = Served([AProject()], ABuild(BuildVerdicts.Pending));
        Assert.Equal(0, await new TrunkCommand(running.Cli).RunAsync([], default));
        Assert.Equal($"main on {Repo}  0123456  pending  still running\nno trunk is failing", running.Said);

        using var failing = Served([AProject()], ABuild(BuildVerdicts.Pending, failing: ["api"], fixer: "AER-9"));
        Assert.Equal(0, await new TrunkCommand(failing.Cli).RunAsync([], default));
        Assert.Equal($"main on {Repo}  0123456  pending  api  fixed by AER-9", failing.Said);
    }

    [Fact]
    public async Task Builds_are_kept_by_the_projects_repositories_and_not_by_the_project_key_on_the_build()
    {
        using var h = Served(
            [AProject("AER", Repo)],
            ABuild(canonical: Repo, projectKey: "OTH"),
            ABuild(canonical: "example.test/o/other", projectKey: "AER"));

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync([], default));

        Assert.Equal($"main on {Repo}  0123456  passed\nno trunk is failing", h.Said);
    }

    [Fact]
    public async Task Project_names_which_of_several_and_without_it_several_are_refused()
    {
        using var h = Served(
            [AProject("AER", Repo), AProject("OTH", "example.test/o/other")],
            ABuild(canonical: Repo), ABuild(canonical: "example.test/o/other", sha: "aaaaaaaa"));

        Assert.Equal(1, await new TrunkCommand(h.Cli).RunAsync([], default));
        Assert.Contains("pass --project KEY (AER, OTH)", h.Complained, StringComparison.Ordinal);

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync(["--project", "oth"], default));
        Assert.Contains("main on example.test/o/other  aaaaaaa  passed", h.Said, StringComparison.Ordinal);
        Assert.DoesNotContain(Repo, h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_prints_the_filtered_builds_as_data_and_nothing_else()
    {
        using var h = Served(
            [AProject()],
            ABuild(BuildVerdicts.Failed, failing: ["api"], fixer: "AER-9"),
            ABuild(canonical: "example.test/o/other"));

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync(["--json"], default));

        using var doc = JsonDocument.Parse(h.Said);
        var only = Assert.Single(doc.RootElement.EnumerateArray());
        Assert.Equal(Repo, only.GetProperty("canonical").GetString());
        Assert.Equal("AER-9", only.GetProperty("fixIssueKey").GetString());
        Assert.DoesNotContain("no trunk is failing", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_sets_nothing()
    {
        using var h = Served([AProject()], ABuild(BuildVerdicts.Failed, failing: ["api"]));

        await new TrunkCommand(h.Cli).RunAsync([], default);

        Assert.All(h.Wire.Calls, c => Assert.StartsWith("GET ", c.Route, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_flag_it_does_not_take_is_refused_with_the_usage()
    {
        using var h = Served([AProject()]);

        Assert.Equal(1, await new TrunkCommand(h.Cli).RunAsync(["--set", "AER-9"], default));

        Assert.Contains("trunk does not take \"--set\"", h.Complained, StringComparison.Ordinal);
        Assert.Contains("usage: hatch trunk", h.Complained, StringComparison.Ordinal);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Help_prints_the_usage_and_asks_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await new TrunkCommand(h.Cli).RunAsync(["-h"], default));

        Assert.StartsWith("usage: hatch trunk", h.Said, StringComparison.Ordinal);
        Assert.Empty(h.Wire.Calls);
    }
}
