using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// What <c>gh</c> is asked and what its answers come to. The classification and
/// the excerpt are pure functions over the text <c>gh</c> prints, so they are
/// tested without a process; the calls are tested against a runner that says
/// what it was asked.
/// </summary>
public sealed class ForgeTests
{
    private static string Run(string name, string status, string? conclusion, long id = 1) =>
        conclusion is null
            ? $$"""{"id":{{id}},"name":"{{name}}","status":"{{status}}","conclusion":null,"url":"https://forge.example/checks/{{id}}"}"""
            : $$"""{"id":{{id}},"name":"{{name}}","status":"{{status}}","conclusion":"{{conclusion}}","url":"https://forge.example/checks/{{id}}"}""";

    private static string RunIn(string name, string status, string? conclusion, long id, long suite, long app, string started)
    {
        var concluded = conclusion is null ? "null" : $"\"{conclusion}\"";
        return $$"""{"id":{{id}},"name":"{{name}}","status":"{{status}}","conclusion":{{concluded}},"url":"https://forge.example/checks/{{id}}","suite":{{suite}},"app":{{app}},"started":"{{started}}"}""";
    }

    private static string Workflows(params (long Suite, long Workflow)[] runs) =>
        Workflows(runs.Select(r => (r.Suite, r.Workflow, "completed")).ToArray());

    private static string Workflows(params (long Suite, long Workflow, string Status)[] runs) =>
        string.Join("\n", runs.Select(r => $$"""{"suite":{{r.Suite}},"workflow":{{r.Workflow}},"status":"{{r.Status}}"}"""));

    // A workflow run with the event that started it; a null event writes none, as an older answer does.
    private static string WorkflowsOn(params (long Suite, long Workflow, string? Event)[] runs) =>
        string.Join("\n", runs.Select(r => r.Event is null
            ? $$"""{"suite":{{r.Suite}},"workflow":{{r.Workflow}}}"""
            : $$"""{"suite":{{r.Suite}},"workflow":{{r.Workflow}},"event":"{{r.Event}}"}"""));

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    private static string Status(string context, string state) =>
        $$"""{"context":"{{context}}","state":"{{state}}","url":"https://forge.example/statuses/{{context}}"}""";

    // ---- The four verdicts ----

    [Theory]
    [InlineData("failure")]
    [InlineData("timed_out")]
    [InlineData("startup_failure")]
    public void A_check_run_that_failed_says_failed_and_names_itself(string conclusion)
    {
        var read = GhForge.Classify(Run("api", "completed", "success", 1) + "\n" + Run("CI", "completed", conclusion, 2), "");

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal("CI", failing.Name);
        Assert.Equal("https://forge.example/checks/2", failing.Url);
        Assert.Equal(2, failing.JobId);
    }

    [Theory]
    [InlineData("success")]
    [InlineData("cancelled")]
    [InlineData("skipped")]
    [InlineData("neutral")]
    [InlineData("stale")]
    [InlineData("action_required")]
    public void A_check_run_that_ended_any_other_way_is_not_a_failure(string conclusion)
    {
        var read = GhForge.Classify(Run("api", "completed", conclusion), "");

        Assert.Equal(BuildVerdicts.Passed, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("error")]
    public void A_status_that_failed_says_failed_and_has_no_job(string state)
    {
        var read = GhForge.Classify("", Status("ci/other", state));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal("ci/other", failing.Name);
        Assert.Null(failing.JobId);
    }

    [Fact]
    public void A_status_that_succeeded_is_a_pass()
    {
        Assert.Equal(BuildVerdicts.Passed, GhForge.Classify("", Status("ci/other", "success")).Verdict);
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("in_progress")]
    [InlineData("waiting")]
    [InlineData("pending")]
    public void A_check_run_that_has_not_completed_is_pending(string status)
    {
        Assert.Equal(BuildVerdicts.Pending, GhForge.Classify(Run("api", status, null), "").Verdict);
    }

    [Fact]
    public void A_status_that_is_pending_is_pending()
    {
        Assert.Equal(BuildVerdicts.Pending, GhForge.Classify("", Status("ci/other", "pending")).Verdict);
    }

    /// <summary>The runner waits for every check to conclude before calling the verdict failed, so one increment sees every failure - but a check that has already failed is visible on the pending verdict too.</summary>
    [Fact]
    public void A_check_still_running_does_not_hide_one_that_already_failed()
    {
        var read = GhForge.Classify(Run("api", "completed", "failure", 1) + "\n" + Run("CI", "in_progress", null, 2), "");

        Assert.Equal(BuildVerdicts.Pending, read.Verdict);
        Assert.Equal(["api"], read.Failing.Select(f => f.Name));
    }

    [Fact]
    public void A_check_still_running_and_nothing_failed_is_pending_with_nothing_named()
    {
        var read = GhForge.Classify(Run("api", "in_progress", null, 1) + "\n" + Run("CI", "in_progress", null, 2), "");

        Assert.Equal(BuildVerdicts.Pending, read.Verdict);
        Assert.Empty(read.Failing);
    }

    /// <summary>
    /// The endpoint's own <c>state</c> says <c>pending</c> for a sha with no
    /// statuses at all, and is never read: only the list counts, so an empty one
    /// is none.
    /// </summary>
    [Fact]
    public void No_check_runs_and_no_statuses_is_none()
    {
        var read = GhForge.Classify("", "");

        Assert.Equal(BuildVerdicts.None, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Fact]
    public void Two_checks_of_one_name_are_one_failure_and_the_failures_are_sorted()
    {
        var read = GhForge.Classify(
            Run("zeta", "completed", "failure", 1) + "\n" + Run("api", "completed", "failure", 2) + "\n" + Run("api", "completed", "failure", 3),
            Status("mid", "failure"));

        Assert.Equal(["api", "mid", "zeta"], read.Failing.Select(f => f.Name));
    }

    [Fact]
    public void A_check_that_failed_and_passed_when_its_workflow_started_again_is_passed()
    {
        var read = GhForge.Classify(
            Lines(RunIn("release", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("release", "completed", "success", 2, 11, 5, "2026-01-01T10:30:00Z")),
            "", Workflows((10, 100), (11, 100)));

        Assert.Equal(BuildVerdicts.Passed, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Fact]
    public void A_check_that_passed_and_then_failed_in_one_workflow_is_failed_at_the_newer_run()
    {
        var read = GhForge.Classify(
            Lines(RunIn("release", "completed", "success", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("release", "completed", "failure", 2, 11, 5, "2026-01-01T10:30:00Z")),
            "", Workflows((10, 100), (11, 100)));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal("release", failing.Name);
        Assert.Equal(2, failing.JobId);
        Assert.Equal("https://forge.example/checks/2", failing.Url);
    }

    [Fact]
    public void Two_workflows_each_with_a_build_job_count_separately_and_a_failure_is_named_once()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("build", "completed", "success", 2, 20, 5, "2026-01-01T10:30:00Z")),
            "", Workflows((10, 100), (20, 200)));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal("build", failing.Name);
        Assert.Equal(1, failing.JobId);
    }

    [Fact]
    public void Two_workflows_that_both_fail_a_build_job_are_one_row_at_the_newest_run()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("build", "completed", "failure", 2, 20, 5, "2026-01-01T10:30:00Z")),
            "", Workflows((10, 100), (20, 200)));

        var failing = Assert.Single(read.Failing);
        Assert.Equal(2, failing.JobId);
    }

    // ---- Scheduled runs are not the build ----

    [Fact]
    public void A_scheduled_runs_failure_beside_a_passing_build_is_passed()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "success", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("nightly", "completed", "failure", 2, 20, 5, "2026-01-01T10:30:00Z")),
            "", WorkflowsOn((10, 100, "push"), (20, 200, "schedule")));

        Assert.Equal(BuildVerdicts.Passed, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Fact]
    public void A_scheduled_run_still_going_does_not_hold_the_verdict_pending()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "success", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("nightly", "in_progress", null, 2, 20, 5, "2026-01-01T10:30:00Z")),
            "", WorkflowsOn((10, 100, "push"), (20, 200, "schedule")));

        Assert.Equal(BuildVerdicts.Passed, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Fact]
    public void A_failed_build_beside_a_scheduled_pass_is_failed_and_names_the_build()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("nightly", "completed", "success", 2, 20, 5, "2026-01-01T10:30:00Z")),
            "", WorkflowsOn((10, 100, "push"), (20, 200, "schedule")));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal("build", failing.Name);
    }

    [Theory]
    [InlineData("completed", "failure")]
    [InlineData("completed", "success")]
    [InlineData("in_progress", null)]
    public void A_commit_with_only_scheduled_checks_is_none(string status, string? conclusion)
    {
        var read = GhForge.Classify(
            RunIn("nightly", status, conclusion, 1, 20, 5, "2026-01-01T10:30:00Z"),
            "", WorkflowsOn((20, 200, "schedule")));

        Assert.Equal(BuildVerdicts.None, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Fact]
    public void A_failed_check_from_a_run_started_by_hand_still_counts()
    {
        var read = GhForge.Classify(
            RunIn("build", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
            "", WorkflowsOn((10, 100, "workflow_dispatch")));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        Assert.Equal("build", Assert.Single(read.Failing).Name);
    }

    [Fact]
    public void A_failed_check_from_a_run_with_no_event_still_counts()
    {
        var read = GhForge.Classify(
            RunIn("build", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
            "", WorkflowsOn((10, 100, null)));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        Assert.Equal("build", Assert.Single(read.Failing).Name);
    }

    [Fact]
    public void A_scheduled_run_and_a_push_run_of_one_workflow_leave_the_push_run_to_judge()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("build", "completed", "success", 2, 20, 5, "2026-01-01T10:30:00Z")),
            "", WorkflowsOn((10, 100, "push"), (20, 100, "schedule")));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal(1, failing.JobId);
    }

    [Fact]
    public void A_failed_status_beside_only_scheduled_checks_is_failed()
    {
        var read = GhForge.Classify(
            RunIn("nightly", "completed", "success", 1, 20, 5, "2026-01-01T10:30:00Z"),
            Status("deploy", "failure"), WorkflowsOn((20, 200, "schedule")));

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        Assert.Equal("deploy", Assert.Single(read.Failing).Name);
    }

    [Fact]
    public void Failed_then_passed_in_two_suites_with_no_workflow_runs_is_failed_as_before()
    {
        var read = GhForge.Classify(
            Lines(RunIn("release", "completed", "failure", 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("release", "completed", "success", 2, 11, 5, "2026-01-01T10:30:00Z")),
            "");

        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        Assert.Equal("release", Assert.Single(read.Failing).Name);
    }

    [Fact]
    public void A_run_no_workflow_claims_counts_at_its_apps_newest_run_of_that_name()
    {
        var read = GhForge.Classify(
            Lines(RunIn("scan", "completed", "failure", 1, 30, 9, "2026-01-01T10:00:00Z"),
                  RunIn("scan", "completed", "success", 2, 31, 9, "2026-01-01T10:30:00Z"),
                  RunIn("scan", "completed", "failure", 3, 32, 8, "2026-01-01T10:10:00Z"),
                  RunIn("build", "completed", "success", 4, 10, 5, "2026-01-01T10:00:00Z")),
            "", Workflows((10, 100)));

        // App 9 ends on a pass; app 8 is a different check and its one run failed.
        Assert.Equal(BuildVerdicts.Failed, read.Verdict);
        var failing = Assert.Single(read.Failing);
        Assert.Equal(3, failing.JobId);
    }

    [Fact]
    public void An_older_unfinished_run_no_longer_holds_a_workflows_verdict_pending()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "in_progress", null, 1, 10, 5, "2026-01-01T10:00:00Z"),
                  RunIn("build", "completed", "success", 2, 11, 5, "2026-01-01T10:30:00Z")),
            "", Workflows((10, 100), (11, 100)));

        Assert.Equal(BuildVerdicts.Passed, read.Verdict);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("queued")]
    [InlineData("requested")]
    [InlineData("waiting")]
    public void A_run_waiting_its_turn_with_no_check_run_reads_pending_and_not_none(string status)
    {
        var read = GhForge.Classify("", "", Workflows((10, 100, status)));

        Assert.Equal(BuildVerdicts.Pending, read.Verdict);
    }

    [Fact]
    public void A_waiting_run_beside_another_workflows_passed_check_runs_reads_pending_and_not_passed()
    {
        var read = GhForge.Classify(
            Lines(RunIn("build", "completed", "success", 1, 20, 5, "2026-01-01T10:00:00Z"),
                  RunIn("deploy", "completed", "success", 2, 20, 5, "2026-01-01T10:01:00Z")),
            "", Workflows((20, 200, "completed"), (10, 100, "pending")));

        Assert.Equal(BuildVerdicts.Pending, read.Verdict);
        Assert.Empty(read.Failing);
    }

    [Fact]
    public void A_run_that_ended_cancelled_with_no_check_run_reads_as_it_did()
    {
        Assert.Equal(BuildVerdicts.None, GhForge.Classify("", "", Workflows((10, 100, "completed"))).Verdict);

        var read = GhForge.Classify(
            RunIn("build", "completed", "success", 1, 20, 5, "2026-01-01T10:00:00Z"),
            "", Workflows((20, 200, "completed"), (10, 100, "completed")));
        Assert.Equal(BuildVerdicts.Passed, read.Verdict);
    }

    [Fact]
    public void Something_that_is_not_json_throws_for_the_caller_to_say_so()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => GhForge.Classify("not json", ""));
    }

    // ---- The calls ----

    private sealed class Runs
    {
        public List<(string Dir, IReadOnlyDictionary<string, string> Env, string[] Args)> Calls { get; } = [];
        public Func<string[], GhForge.Ran> Answer { get; set; } = _ => new GhForge.Ran(0, "", "");

        public GhForge Forge(string path = "/checkout", string? canonical = "forge.example/owner/repo") =>
            new(path, canonical, (dir, env, args, _) =>
            {
                Calls.Add((dir, env, [.. args]));
                return Task.FromResult(Answer([.. args]));
            });
    }

    [Fact]
    public async Task It_asks_for_check_runs_and_statuses_with_the_repository_and_host_the_board_named()
    {
        var runs = new Runs
        {
            Answer = args => args.Any(a => a.Contains("/check-runs", StringComparison.Ordinal))
                ? new GhForge.Ran(0, Run("api", "completed", "failure", 7) + "\n", "")
                : new GhForge.Ran(0, "", ""),
        };

        var answer = await runs.Forge().ReadAsync("abc123", default);

        Assert.Equal(BuildVerdicts.Failed, answer.Read!.Verdict);
        Assert.Null(answer.Why);
        Assert.Equal(3, runs.Calls.Count);

        var first = runs.Calls[0];
        Assert.Equal("/checkout", first.Dir);
        Assert.Equal("forge.example/owner/repo", first.Env["GH_REPO"]);
        Assert.Equal("1", first.Env["GH_PROMPT_DISABLED"]);
        Assert.Equal(["api", "--paginate", "--hostname", "forge.example"], first.Args[..4]);
        Assert.Contains("repos/{owner}/{repo}/commits/abc123/check-runs?per_page=100", first.Args);
        Assert.Contains("--jq", first.Args);
        Assert.Contains("repos/{owner}/{repo}/commits/abc123/status?per_page=100", runs.Calls[1].Args);

        var third = runs.Calls[2];
        Assert.Equal("forge.example/owner/repo", third.Env["GH_REPO"]);
        Assert.Equal(["api", "--paginate", "--hostname", "forge.example"], third.Args[..4]);
        Assert.Contains("repos/{owner}/{repo}/actions/runs?head_sha=abc123&per_page=100", third.Args);
        Assert.Contains("--jq", third.Args);
    }

    [Fact]
    public async Task A_refused_workflow_read_still_gives_a_verdict_and_no_reason()
    {
        var runs = new Runs
        {
            Answer = args => args.Any(a => a.Contains("/actions/runs", StringComparison.Ordinal))
                ? new GhForge.Ran(4, "", "refused")
                : args.Any(a => a.Contains("/check-runs", StringComparison.Ordinal))
                    ? new GhForge.Ran(0, Run("api", "completed", "failure", 7) + "\n", "")
                    : new GhForge.Ran(0, "", ""),
        };

        var answer = await runs.Forge().ReadAsync("abc123", default);

        Assert.Equal(BuildVerdicts.Failed, answer.Read!.Verdict);
        Assert.Null(answer.Why);
    }

    [Fact]
    public async Task A_host_with_a_port_is_handed_over_as_it_is()
    {
        var runs = new Runs();

        await runs.Forge(canonical: "forge.example:8443/owner/repo").ReadAsync("abc", default);

        Assert.Equal("forge.example:8443", runs.Calls[0].Args[3]);
        Assert.Equal("forge.example:8443/owner/repo", runs.Calls[0].Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_project_that_binds_nothing_sets_neither_the_repository_nor_the_host()
    {
        var runs = new Runs();

        await runs.Forge(canonical: null).ReadAsync("abc", default);

        Assert.DoesNotContain("GH_REPO", runs.Calls[0].Env.Keys);
        Assert.DoesNotContain("--hostname", runs.Calls[0].Args);
    }

    [Fact]
    public async Task A_local_path_has_no_forge_and_no_call_is_made()
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: "/srv/git/repo.git").ReadAsync("abc", default);

        Assert.Null(answer.Read);
        Assert.Contains("local path", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    [Fact]
    public async Task A_missing_gh_is_said_in_one_line()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(-1, "", "") };

        var answer = await runs.Forge().ReadAsync("abc", default);

        Assert.Null(answer.Read);
        Assert.Equal("gh is not installed", answer.Why);
        Assert.Single(runs.Calls);
    }

    [Fact]
    public async Task A_gh_that_refuses_says_the_first_line_it_said()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(4, "", "\nTo get started with GitHub CLI, please run:  gh auth login\nmore\n") };

        var answer = await runs.Forge().ReadAsync("abc", default);

        Assert.Null(answer.Read);
        Assert.Equal("To get started with GitHub CLI, please run:  gh auth login", answer.Why);
    }

    // ---- The body of a pull request ----

    [Fact]
    public async Task A_pull_requests_body_is_read_with_pr_view_json_body()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"body":"intro\n\nnotes"}""", "") };

        var answer = await runs.Forge().ReadBodyAsync("https://forge.example/o/r/pull/3", default);

        Assert.Equal("intro\n\nnotes", answer.Body);
        Assert.Null(answer.Why);
        Assert.Equal(["pr", "view", "https://forge.example/o/r/pull/3", "--json", "body"], Assert.Single(runs.Calls).Args);
    }

    [Fact]
    public async Task An_empty_body_is_a_body()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"body":""}""", "") };

        var answer = await runs.Forge().ReadBodyAsync("https://forge.example/o/r/pull/3", default);

        Assert.Equal("", answer.Body);
        Assert.Null(answer.Why);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"body":null}""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task A_read_that_is_not_a_pull_request_is_said_in_one_line(string printed)
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, printed, "") };

        var answer = await runs.Forge().ReadBodyAsync("https://forge.example/o/r/pull/3", default);

        Assert.Null(answer.Body);
        Assert.Equal("gh answered with something that is not a pull request", answer.Why);
    }

    [Fact]
    public async Task A_body_is_written_from_a_file_without_a_byte_order_mark_and_the_file_is_removed()
    {
        string? file = null;
        byte[]? bytes = null;
        var runs = new Runs
        {
            Answer = args =>
            {
                file = args[^1];
                bytes = File.ReadAllBytes(file);
                return new GhForge.Ran(0, "", "");
            },
        };
        const string body = "intro é\n\n<!-- marker -->\n";

        var answer = await runs.Forge().EditBodyAsync("https://forge.example/o/r/pull/3", body, default);

        Assert.True(answer.Edited);
        Assert.Null(answer.Why);
        var args = Assert.Single(runs.Calls).Args;
        Assert.Equal(["pr", "edit", "https://forge.example/o/r/pull/3", "--body-file", file], args);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(body), bytes);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Commenting_runs_gh_pr_comment_from_a_body_file_and_removes_the_file()
    {
        string? file = null;
        byte[]? bytes = null;
        var runs = new Runs
        {
            Answer = args =>
            {
                file = args[^1];
                bytes = File.ReadAllBytes(file);
                return new GhForge.Ran(0, "", "");
            },
        };
        const string body = "[HA-1](https://hatch.example/issues/HA-1) é";

        var answer = await runs.Forge().CommentAsync("https://forge.example/o/r/pull/3", body, default);

        Assert.True(answer.Commented);
        Assert.Null(answer.Why);
        var args = Assert.Single(runs.Calls).Args;
        Assert.Equal(["pr", "comment", "https://forge.example/o/r/pull/3", "--body-file", file], args);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(body), bytes);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task A_comment_that_gh_refuses_says_the_first_line_and_still_removes_the_file()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "\nGraphQL: Resource not accessible\nmore\n") };

        var answer = await runs.Forge().CommentAsync("https://forge.example/o/r/pull/3", "body", default);

        Assert.False(answer.Commented);
        Assert.Equal("GraphQL: Resource not accessible", answer.Why);
        Assert.False(File.Exists(Assert.Single(runs.Calls).Args[^1]));
    }

    [Fact]
    public async Task A_body_that_gh_refuses_says_the_first_line_and_still_removes_the_file()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "\nGraphQL: must have admin rights\nmore\n") };

        var answer = await runs.Forge().EditBodyAsync("https://forge.example/o/r/pull/3", "body", default);

        Assert.False(answer.Edited);
        Assert.Equal("GraphQL: must have admin rights", answer.Why);
        Assert.False(File.Exists(Assert.Single(runs.Calls).Args[^1]));
    }

    [Fact]
    public async Task Opening_a_pull_request_runs_gh_pr_create_from_a_body_file_and_answers_the_last_line()
    {
        string? file = null;
        byte[]? bytes = null;
        var runs = new Runs
        {
            Answer = args =>
            {
                file = args[^1];
                bytes = File.ReadAllBytes(file);
                return new GhForge.Ran(0, "Creating pull request for ha-1 into main\nhttps://forge.example/o/r/pull/9\n", "");
            },
        };
        const string body = "intro é\n\nsecond\n";

        var answer = await runs.Forge().OpenPullRequestAsync("ha-1-a-branch", "main", "AER-1 Area: a thing", body, default);

        Assert.Equal("https://forge.example/o/r/pull/9", answer.Url);
        Assert.Null(answer.Why);
        var args = Assert.Single(runs.Calls).Args;
        Assert.Equal(
            ["pr", "create", "--head", "ha-1-a-branch", "--base", "main", "--title", "AER-1 Area: a thing", "--body-file", file], args);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(body), bytes);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task A_pull_request_that_already_stands_on_the_branch_answers_its_url()
    {
        var runs = new Runs
        {
            Answer = _ => new GhForge.Ran(1, "",
                "a pull request for branch \"ha-1-a-branch\" into branch \"main\" already exists:\nhttps://forge.example/o/r/pull/4\n"),
        };

        var answer = await runs.Forge().OpenPullRequestAsync("ha-1-a-branch", "main", "AER-1 Area: a thing", "body", default);

        Assert.Equal("https://forge.example/o/r/pull/4", answer.Url);
        Assert.Null(answer.Why);
        Assert.False(File.Exists(Assert.Single(runs.Calls).Args[^1]));
    }

    [Fact]
    public async Task A_pull_request_gh_cannot_open_says_the_first_line_and_removes_the_file()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(4, "", "\nTo get started with GitHub CLI, please run:  gh auth login\nmore\n") };

        var answer = await runs.Forge().OpenPullRequestAsync("ha-1-a-branch", "main", "AER-1 Area: a thing", "body", default);

        Assert.Null(answer.Url);
        Assert.Equal("To get started with GitHub CLI, please run:  gh auth login", answer.Why);
        Assert.False(File.Exists(Assert.Single(runs.Calls).Args[^1]));
    }

    [Fact]
    public async Task A_gh_that_opens_nothing_it_can_name_is_a_reason_and_not_a_url()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "done\n", "") };

        var answer = await runs.Forge().OpenPullRequestAsync("ha-1-a-branch", "main", "AER-1 Area: a thing", "body", default);

        Assert.Null(answer.Url);
        Assert.NotNull(answer.Why);
    }

    [Theory]
    [InlineData("/srv/repo.git")]
    [InlineData("./repo")]
    public async Task A_local_path_has_no_forge_to_open_a_pull_request_on(string canonical)
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: canonical).OpenPullRequestAsync("b", "main", "AER-1 t", "body", default);

        Assert.Null(answer.Url);
        Assert.NotNull(answer.Why);
        Assert.Empty(runs.Calls);
    }

    [Theory]
    [InlineData("/srv/repo.git")]
    [InlineData("./repo")]
    public async Task A_local_path_has_no_forge_to_read_or_write_a_body_on(string canonical)
    {
        var runs = new Runs();

        var read = await runs.Forge(canonical: canonical).ReadBodyAsync("https://forge.example/o/r/pull/3", default);
        var edit = await runs.Forge(canonical: canonical).EditBodyAsync("https://forge.example/o/r/pull/3", "body", default);
        var comment = await runs.Forge(canonical: canonical).CommentAsync("https://forge.example/o/r/pull/3", "body", default);

        Assert.Null(read.Body);
        Assert.NotNull(read.Why);
        Assert.False(edit.Edited);
        Assert.NotNull(edit.Why);
        Assert.False(comment.Commented);
        Assert.NotNull(comment.Why);
        Assert.Empty(runs.Calls);
    }

    [Fact]
    public async Task A_gh_that_answers_nonsense_is_a_reason_and_not_an_exception()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "<html>", "") };

        var answer = await runs.Forge().ReadAsync("abc", default);

        Assert.Null(answer.Read);
        Assert.NotNull(answer.Why);
    }

    [Fact]
    public async Task A_log_is_read_by_job_with_the_repository_and_no_host()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "api\tstep\t2026-09-28T13:00:00.0000000Z boom\n", "") };

        var text = await runs.Forge().LogAsync(new FailingCheck("api", null, 42), default);

        Assert.Equal("boom", text);
        Assert.Equal(["run", "view", "--job", "42", "--log-failed"], runs.Calls[0].Args);
        Assert.Equal("forge.example/owner/repo", runs.Calls[0].Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_status_has_no_log_and_a_failed_call_is_no_log()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "failed to get job: HTTP 404") };

        Assert.Null(await runs.Forge().LogAsync(new FailingCheck("ci/other", null), default));
        Assert.Empty(runs.Calls);

        Assert.Null(await runs.Forge().LogAsync(new FailingCheck("api", null, 5), default));
        Assert.Single(runs.Calls);
    }

    // ---- The excerpt ----

    private static string Line(string step, string text, int second = 0, string job = "api") =>
        $"{job}\t{step}\t2026-09-28T13:00:{second:00}.0000000Z {text}";

    /// <summary>
    /// The test failures sit before the job's <c>##[error]</c> line, and what
    /// follows it is post-job cleanup - the wrong lines to send.
    /// </summary>
    [Fact]
    public void The_excerpt_ends_at_the_last_error_line_and_drops_the_cleanup_after_it()
    {
        var log = string.Join('\n',
            Line("Run tests", "  Failed Some.Test", 1),
            Line("Run tests", "  Assert.Equal() Failure", 2),
            Line("Run tests", "##[error]Process completed with exit code 1.", 3),
            Line("Post Run actions/checkout@v4", "Post job cleanup.", 4),
            Line("Post Run actions/checkout@v4", "removing credentials", 5));

        Assert.Equal(
            "  Failed Some.Test\n  Assert.Equal() Failure\n##[error]Process completed with exit code 1.",
            GhForge.Excerpt(log));
    }

    [Fact]
    public void A_log_with_no_error_line_ends_where_it_ends()
    {
        var log = string.Join('\n', Line("Run tests", "one", 1), Line("Run tests", "two", 2));

        Assert.Equal("one\ntwo", GhForge.Excerpt(log));
    }

    /// <summary>The first line of a real log begins with a byte-order mark before its timestamp, and a step's name can hold spaces.</summary>
    [Fact]
    public void The_prefix_is_stripped_across_a_byte_order_mark_and_a_step_with_spaces()
    {
        var log = "api\tUNKNOWN STEP\t﻿2026-09-28T13:00:00.0000000Z first\n"
                  + "api\tRun the unit tests\t2026-09-28T13:00:01.0000000Z second\n"
                  + "﻿api\tstep\t2026-09-28T13:00:02.0000000Z third";

        Assert.Equal("first\nsecond\nthird", GhForge.Excerpt(log));
    }

    [Fact]
    public void A_line_with_fewer_than_two_tabs_is_kept_as_it_is()
    {
        Assert.Equal("no prefix at all\nsome\tthing", GhForge.Excerpt("no prefix at all\nsome\tthing"));
    }

    [Fact]
    public void Tabs_inside_the_text_survive_the_prefix()
    {
        Assert.Equal("a\tb", GhForge.Excerpt(Line("step", "a\tb")));
    }

    [Fact]
    public void The_excerpt_is_the_last_hundred_and_fifty_lines_before_the_error()
    {
        var lines = Enumerable.Range(1, 400).Select(i => Line("Run tests", $"line {i}", i % 60)).ToList();
        lines.Insert(300, Line("Run tests", "##[error]boom", 1));

        var excerpt = GhForge.Excerpt(string.Join('\n', lines))!.Split('\n');

        Assert.Equal(GhForge.MaxExcerptLines, excerpt.Length);
        Assert.Equal("##[error]boom", excerpt[^1]);
        Assert.Equal("line 152", excerpt[0]);
    }

    [Fact]
    public void The_excerpt_is_capped_in_bytes_and_keeps_the_end_that_is_nearest_the_failure()
    {
        var fat = new string('x', 500);
        var lines = Enumerable.Range(1, 100).Select(i => Line("Run tests", $"{i:000} {fat}", i % 60)).ToList();

        var excerpt = GhForge.Excerpt(string.Join('\n', lines))!;

        Assert.True(System.Text.Encoding.UTF8.GetByteCount(excerpt) <= GhForge.MaxExcerptBytes);
        Assert.EndsWith(fat, excerpt, StringComparison.Ordinal);
        Assert.Contains("100 ", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("001 ", excerpt, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    public void An_empty_log_is_no_log(string log)
    {
        Assert.Null(GhForge.Excerpt(log));
    }

    // ---- Reading a pull request ----

    [Theory]
    [InlineData("MERGED", PullRequestStates.Merged)]
    [InlineData("OPEN", PullRequestStates.Open)]
    [InlineData("CLOSED", PullRequestStates.Closed)]
    [InlineData("merged", PullRequestStates.Merged)]
    [InlineData("Open", PullRequestStates.Open)]
    [InlineData("closed", PullRequestStates.Closed)]
    public void A_state_gh_prints_reads_as_the_matching_verdict_regardless_of_case(string printed, string verdict)
    {
        Assert.Equal(verdict, GhForge.ClassifyState(printed));
    }

    [Fact]
    public void A_state_gh_has_never_printed_reads_unknown_rather_than_throwing()
    {
        Assert.Equal(PullRequestStates.Unknown, GhForge.ClassifyState("DRAFT"));
    }

    [Fact]
    public async Task It_asks_gh_pr_view_with_the_url_as_given_and_no_hostname()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"MERGED","headRefOid":"abc123"}""", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Equal(PullRequestStates.Merged, answer.State);
        Assert.Equal("abc123", answer.HeadSha);
        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["pr", "view", "https://forge.example/owner/repo/pull/7", "--json", "state,headRefOid,headRefName,number,mergeStateStatus,reviewDecision,isDraft,baseRefName,baseRefOid,changedFiles,isCrossRepository,body"], call.Args);
        Assert.DoesNotContain("--hostname", call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_missing_gh_is_said_in_one_line_for_a_pull_request_too()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(-1, "", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Null(answer.State);
        Assert.Equal("gh is not installed", answer.Why);
    }

    [Fact]
    public async Task A_gh_that_refuses_the_pull_request_says_the_first_line_it_said()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(4, "", "\nTo get started with GitHub CLI, please run:  gh auth login\nmore\n") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Null(answer.State);
        Assert.Equal("To get started with GitHub CLI, please run:  gh auth login", answer.Why);
    }

    [Fact]
    public async Task Output_that_is_not_json_is_a_why_and_not_an_exception()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "<html>", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Null(answer.State);
        Assert.NotNull(answer.Why);
    }

    [Fact]
    public async Task A_local_path_asks_gh_nothing_for_a_pull_request()
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: "/srv/git/repo.git").ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Null(answer.State);
        Assert.Contains("local path", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    // ---- ReadOpenPullRequestsAsync ----

    private const string TwoOpen = """
        [
          {"url":"https://forge.example/owner/repo/pull/7","state":"OPEN","headRefOid":"abc123","number":7,"mergeStateStatus":"CLEAN","reviewDecision":"APPROVED","isDraft":false},
          {"url":"https://forge.example/owner/repo/pull/8","state":"OPEN","headRefOid":"def456","number":8,"mergeStateStatus":"BLOCKED","reviewDecision":"","isDraft":true},
          {"state":"OPEN","number":9}
        ]
        """;

    [Fact]
    public async Task It_asks_gh_pr_list_once_for_every_open_pull_request_and_no_hostname()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "[]", "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        Assert.Null(answer.Why);
        Assert.Empty(answer.Open!);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["pr", "list", "--state", "open", "--limit", "100", "--json", "url,state,headRefOid,number,mergeStateStatus,reviewDecision,isDraft,baseRefName,baseRefOid,headRefName,author,isCrossRepository,title,body,createdAt,changedFiles"], call.Args);
        Assert.DoesNotContain("--hostname", call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_listed_pull_request_carries_its_branch_author_fork_title_body_and_when()
    {
        const string One = """
            [
              {"url":"https://forge.example/owner/repo/pull/7","state":"OPEN","headRefOid":"abc123","number":7,"mergeStateStatus":"CLEAN","reviewDecision":"","isDraft":false,
               "baseRefName":"main","headRefName":"feature/x","author":{"login":"octocat"},"isCrossRepository":false,
               "title":"Fix the thing","body":"line one\n\nline three","createdAt":"2026-11-11T09:30:00Z"},
              {"url":"https://forge.example/owner/repo/pull/8","state":"OPEN","number":8,"author":null,"isCrossRepository":true}
            ]
            """;
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, One, "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        var seven = answer.Find("https://forge.example/owner/repo/pull/7")!;
        Assert.Equal("feature/x", seven.HeadBranch);
        Assert.Equal("octocat", seven.AuthorLogin);
        Assert.False(seven.IsCrossRepository);
        Assert.Equal("Fix the thing", seven.Title);
        Assert.Equal("line one\n\nline three", seven.Body);
        Assert.Equal(new DateTimeOffset(2026, 11, 11, 9, 30, 0, TimeSpan.Zero), seven.CreatedAt);

        var eight = answer.Find("https://forge.example/owner/repo/pull/8")!;
        Assert.True(eight.IsCrossRepository);
        Assert.Null(eight.AuthorLogin);
        Assert.Null(eight.CreatedAt);
    }

    [Fact]
    public async Task A_listed_pull_request_the_forge_did_not_say_was_a_fork_about_reads_as_null_not_false()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, TwoOpen, "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        Assert.Null(answer.Find("https://forge.example/owner/repo/pull/7")!.IsCrossRepository);
    }

    [Fact]
    public async Task Each_listed_pull_request_is_classified_as_a_single_read_would_and_one_with_no_url_is_skipped()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, TwoOpen, "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        Assert.Equal(2, answer.Open!.Count);
        Assert.Equal(
            new PullRequestAnswer(PullRequestStates.Open, null, "abc123", 7, MergeStates.Clean, ReviewDecisions.Approved),
            answer.Find("https://forge.example/owner/repo/pull/7"));
        Assert.Equal(
            new PullRequestAnswer(PullRequestStates.Open, null, "def456", 8, MergeStates.Draft, ReviewDecisions.None),
            answer.Find("https://forge.example/owner/repo/pull/8"));
    }

    [Fact]
    public async Task A_listed_pull_request_is_found_whatever_its_case_or_trailing_slash()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, TwoOpen, "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        Assert.NotNull(answer.Find("HTTPS://Forge.Example/Owner/Repo/pull/7/"));
        Assert.Null(answer.Find("https://forge.example/owner/repo/pull/9"));
        Assert.Null(new PullRequestListAnswer(null, "why").Find("https://forge.example/owner/repo/pull/7"));
    }

    [Fact]
    public async Task A_missing_gh_is_said_in_one_line_for_the_list_too()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(-1, "", "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        Assert.Null(answer.Open);
        Assert.Equal("gh is not installed", answer.Why);
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("""{"url":"https://forge.example/owner/repo/pull/7"}""")]
    public async Task A_list_that_is_not_a_json_array_is_a_why_and_not_an_exception(string printed)
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, printed, "") };

        var answer = await runs.Forge().ReadOpenPullRequestsAsync(default);

        Assert.Null(answer.Open);
        Assert.NotNull(answer.Why);
    }

    [Fact]
    public async Task A_local_path_asks_gh_nothing_for_the_list()
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: "/srv/git/repo.git").ReadOpenPullRequestsAsync(default);

        Assert.Null(answer.Open);
        Assert.Contains("local path", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    // ---- MergeAsync ----

    [Fact]
    public async Task It_asks_gh_pr_merge_with_the_url_and_sha_and_no_hostname()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "", "") };

        var answer = await runs.Forge().MergeAsync("https://forge.example/owner/repo/pull/7", "abc123", default);

        Assert.True(answer.Merged);
        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["pr", "merge", "https://forge.example/owner/repo/pull/7", "--merge", "--admin", "--match-head-commit", "abc123"], call.Args);
        Assert.DoesNotContain("--hostname", call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_gh_that_refuses_the_merge_says_the_first_line_it_said()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "\nthe base branch was modified\nmore\n") };

        var answer = await runs.Forge().MergeAsync("https://forge.example/owner/repo/pull/7", "abc123", default);

        Assert.False(answer.Merged);
        Assert.Equal("the base branch was modified", answer.Why);
    }

    // ---- Changed files and CloseAsync ----

    [Fact]
    public async Task Both_reads_carry_how_many_files_a_pull_request_changes()
    {
        var viewed = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"OPEN","changedFiles":0,"isCrossRepository":false}""", "") };
        var listed = new Runs
        {
            Answer = _ => new GhForge.Ran(0, """[{"url":"https://forge.example/owner/repo/pull/7","state":"OPEN","changedFiles":3}]""", ""),
        };

        var one = await viewed.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);
        var many = await listed.Forge().ReadOpenPullRequestsAsync(default);

        Assert.Equal(0, one.ChangedFiles);
        Assert.False(one.IsCrossRepository);
        Assert.Equal(3, many.Find("https://forge.example/owner/repo/pull/7")!.ChangedFiles);
    }

    [Fact]
    public async Task A_pull_request_read_with_no_count_of_files_reads_as_not_read_and_not_as_none()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"OPEN"}""", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Null(answer.ChangedFiles);
    }

    [Fact]
    public async Task It_asks_gh_pr_close_with_the_url_and_keeps_the_branch()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "", "") };

        var answer = await runs.Forge().CloseAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.True(answer.Closed);
        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["pr", "close", "https://forge.example/owner/repo/pull/7"], call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_gh_that_refuses_the_close_says_the_first_line_it_said()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "\nnot allowed to close it\nmore\n") };

        var answer = await runs.Forge().CloseAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.False(answer.Closed);
        Assert.Equal("not allowed to close it", answer.Why);
    }

    [Fact]
    public async Task A_missing_gh_is_said_in_one_line_for_a_merge_too()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(-1, "", "") };

        var answer = await runs.Forge().MergeAsync("https://forge.example/owner/repo/pull/7", "abc123", default);

        Assert.False(answer.Merged);
        Assert.Equal("gh is not installed", answer.Why);
    }

    [Fact]
    public async Task A_local_path_asks_gh_nothing_for_a_merge()
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: "/srv/git/repo.git").MergeAsync("https://forge.example/owner/repo/pull/7", "abc123", default);

        Assert.False(answer.Merged);
        Assert.Contains("local path", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    // ---- ReadAssociationAsync ----

    [Fact]
    public async Task The_association_is_read_from_the_pulls_route_with_the_host_the_board_named()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "COLLABORATOR\n", "") };

        var answer = await runs.Forge().ReadAssociationAsync(7, default);

        Assert.Equal("COLLABORATOR", answer.Association);
        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["api", "--hostname", "forge.example", "repos/{owner}/{repo}/pulls/7", "--jq", ".author_association"], call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_refused_association_read_says_why_and_reads_nothing()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "HTTP 403: Resource not accessible\n") };

        var answer = await runs.Forge().ReadAssociationAsync(7, default);

        Assert.Null(answer.Association);
        Assert.Equal("HTTP 403: Resource not accessible", answer.Why);
    }

    [Fact]
    public async Task An_empty_association_is_not_an_association()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "\n", "") };

        var answer = await runs.Forge().ReadAssociationAsync(7, default);

        Assert.Null(answer.Association);
        Assert.NotNull(answer.Why);
    }

    [Fact]
    public async Task A_local_path_asks_gh_nothing_for_an_association()
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: "/srv/git/repo.git").ReadAssociationAsync(7, default);

        Assert.Null(answer.Association);
        Assert.Contains("local path", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    // ---- UpdateAsync ----

    [Fact]
    public async Task It_asks_the_update_branch_route_by_number_with_the_expected_head_sha_and_the_host_the_board_named()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "", "") };

        var answer = await runs.Forge().UpdateAsync(7, "abc123", default);

        Assert.Equal(UpdateOutcomes.Updated, answer.Outcome);
        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(
            [
                "api", "--method", "PUT", "--hostname", "forge.example",
                "repos/{owner}/{repo}/pulls/7/update-branch", "-f", "expected_head_sha=abc123",
            ],
            call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
    }

    [Fact]
    public async Task A_project_that_binds_nothing_asks_the_update_branch_route_with_no_hostname()
    {
        var runs = new Runs();

        await runs.Forge(canonical: null).UpdateAsync(7, "abc123", default);

        Assert.DoesNotContain("--hostname", runs.Calls[0].Args);
        Assert.DoesNotContain("GH_REPO", runs.Calls[0].Env.Keys);
    }

    [Fact]
    public async Task A_merge_conflict_from_the_update_branch_route_answers_conflicted()
    {
        var runs = new Runs
        {
            Answer = _ => new GhForge.Ran(1, "", "\ngh: merge conflict between base and head (HTTP 422)\n"),
        };

        var answer = await runs.Forge().UpdateAsync(7, "abc123", default);

        Assert.Equal(UpdateOutcomes.Conflicted, answer.Outcome);
        Assert.Contains("merge conflict between base and head", answer.Why, StringComparison.Ordinal);
    }

    [Theory]
    // GitHub's answer to a gh token without the workflow scope, word for word as the route gave it.
    [InlineData("\ngh: refusing to allow an OAuth App to create or update workflow `.github/workflows/ci.yml` without `workflow` scope (HTTP 403)\n")]
    // The same refusal as an app is given it.
    [InlineData("\ngh: refusing to allow a GitHub App to create or update workflow `.github/workflows/ci.yml` without `workflows` permission (HTTP 403)\n")]
    public async Task A_workflow_refusal_from_the_update_branch_route_answers_workflow_refused(string stderr)
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", stderr) };

        var answer = await runs.Forge().UpdateAsync(7, "abc123", default);

        Assert.Equal(UpdateOutcomes.WorkflowRefused, answer.Outcome);
        Assert.Contains("refusing to allow", answer.Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stale_expected_head_sha_from_the_update_branch_route_answers_no_outcome_and_the_reason()
    {
        var runs = new Runs
        {
            Answer = _ => new GhForge.Ran(1, "", "\ngh: expected head sha didn't match current head ref. (HTTP 422)\n"),
        };

        var answer = await runs.Forge().UpdateAsync(7, "abc123", default);

        Assert.Null(answer.Outcome);
        Assert.Contains("expected head sha didn't match current head ref.", answer.Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_gh_is_said_in_one_line_for_an_update_too()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(-1, "", "") };

        var answer = await runs.Forge().UpdateAsync(7, "abc123", default);

        Assert.Null(answer.Outcome);
        Assert.Equal("gh is not installed", answer.Why);
    }

    [Fact]
    public async Task A_local_path_asks_gh_nothing_for_an_update()
    {
        var runs = new Runs();

        var answer = await runs.Forge(canonical: "/srv/git/repo.git").UpdateAsync(7, "abc123", default);

        Assert.Null(answer.Outcome);
        Assert.Contains("local path", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    // ---- RerunAsync ----

    [Fact]
    public async Task It_asks_gh_run_rerun_by_job_id_with_the_repository_and_no_host()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "", "") };

        var answer = await runs.Forge().RerunAsync(new FailingCheck("CI", null, 42), default);

        Assert.Equal(RerunOutcomes.Reran, answer.Outcome);
        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["run", "rerun", "--job", "42"], call.Args);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
        Assert.DoesNotContain("--hostname", call.Args);
    }

    [Fact]
    public async Task A_refused_rerun_answers_no_outcome_and_the_reason()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "HTTP 403: Resource not accessible by integration") };

        var answer = await runs.Forge().RerunAsync(new FailingCheck("CI", null, 42), default);

        Assert.Null(answer.Outcome);
        Assert.Contains("HTTP 403: Resource not accessible by integration", answer.Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_with_no_job_id_cannot_be_rerun_and_says_so()
    {
        var runs = new Runs();

        var answer = await runs.Forge().RerunAsync(new FailingCheck("ci/other", null), default);

        Assert.Null(answer.Outcome);
        Assert.Contains("no job to re-run", answer.Why, StringComparison.Ordinal);
        Assert.Empty(runs.Calls);
    }

    [Fact]
    public async Task A_missing_gh_is_said_in_one_line_for_a_rerun_too()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(-1, "", "") };

        var answer = await runs.Forge().RerunAsync(new FailingCheck("CI", null, 42), default);

        Assert.Null(answer.Outcome);
        Assert.Equal("gh is not installed", answer.Why);
    }

    // ---- ReadPullRequestAsync's number ----

    [Fact]
    public async Task A_pull_request_read_carries_its_own_number()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"OPEN","headRefOid":"abc123","number":42}""", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/42", default);

        Assert.Equal(42, answer.Number);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["pr", "view", "https://forge.example/owner/repo/pull/42", "--json", "state,headRefOid,headRefName,number,mergeStateStatus,reviewDecision,isDraft,baseRefName,baseRefOid,changedFiles,isCrossRepository,body"], call.Args);
    }

    [Fact]
    public async Task A_pull_request_read_carries_the_branch_it_comes_from()
    {
        var runs = new Runs
        {
            Answer = _ => new GhForge.Ran(
                0, """{"state":"OPEN","headRefOid":"abc123","headRefName":"feature/not-named-for-the-key"}""", ""),
        };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Equal("feature/not-named-for-the-key", answer.HeadBranch);
    }

    [Fact]
    public async Task A_pull_request_read_carries_its_base_branch_and_sha()
    {
        var runs = new Runs
        {
            Answer = _ => new GhForge.Ran(
                0, """{"state":"OPEN","headRefOid":"abc123","baseRefName":"main","baseRefOid":"def456"}""", ""),
        };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Equal("main", answer.Base);
        Assert.Equal("def456", answer.BaseSha);
    }

    // ---- ReadPullRequestAsync's merge state and review decision ----

    [Theory]
    [InlineData("CLEAN", MergeStates.Clean)]
    [InlineData("HAS_HOOKS", MergeStates.Clean)]
    [InlineData("BLOCKED", MergeStates.Blocked)]
    [InlineData("BEHIND", MergeStates.Behind)]
    [InlineData("DIRTY", MergeStates.Dirty)]
    [InlineData("UNSTABLE", MergeStates.Unstable)]
    [InlineData("DRAFT", MergeStates.Draft)]
    [InlineData("UNKNOWN", MergeStates.Unknown)]
    [InlineData("clean", MergeStates.Clean)]
    [InlineData("blocked", MergeStates.Blocked)]
    [InlineData(null, MergeStates.Unknown)]
    [InlineData("", MergeStates.Unknown)]
    [InlineData("SOMETHING_NEW", MergeStates.Unknown)]
    public void A_merge_state_status_gh_prints_reads_as_the_matching_merge_state(string? printed, string expected)
    {
        Assert.Equal(expected, GhForge.ClassifyMergeState(printed, isDraft: false));
    }

    [Theory]
    [InlineData("CLEAN")]
    [InlineData("DIRTY")]
    [InlineData(null)]
    public void A_draft_reads_draft_whatever_the_status_says(string? printed)
    {
        Assert.Equal(MergeStates.Draft, GhForge.ClassifyMergeState(printed, isDraft: true));
    }

    [Theory]
    [InlineData("APPROVED", ReviewDecisions.Approved)]
    [InlineData("CHANGES_REQUESTED", ReviewDecisions.ChangesRequested)]
    [InlineData("REVIEW_REQUIRED", ReviewDecisions.ReviewRequired)]
    [InlineData("approved", ReviewDecisions.Approved)]
    [InlineData(null, ReviewDecisions.None)]
    [InlineData("", ReviewDecisions.None)]
    [InlineData("SOMETHING_NEW", ReviewDecisions.None)]
    public void A_review_decision_gh_prints_reads_as_the_matching_decision(string? printed, string expected)
    {
        Assert.Equal(expected, GhForge.ClassifyReviewDecision(printed));
    }

    [Fact]
    public async Task A_pull_request_read_carries_its_merge_state_and_review_decision_in_hatchs_words()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"OPEN","headRefOid":"abc","number":7,"mergeStateStatus":"BLOCKED","reviewDecision":"REVIEW_REQUIRED","isDraft":false}""", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Equal(MergeStates.Blocked, answer.MergeState);
        Assert.Equal(ReviewDecisions.ReviewRequired, answer.ReviewDecision);
        Assert.Single(runs.Calls);
    }

    [Fact]
    public async Task A_draft_pull_request_reads_draft_even_where_gh_says_clean()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"OPEN","headRefOid":"abc","number":7,"mergeStateStatus":"CLEAN","reviewDecision":"","isDraft":true}""", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Equal(MergeStates.Draft, answer.MergeState);
        Assert.Equal(ReviewDecisions.None, answer.ReviewDecision);
    }

    [Fact]
    public async Task A_pull_request_read_without_the_new_fields_reads_unknown_and_none_not_null()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, """{"state":"OPEN","headRefOid":"abc","number":7}""", "") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Equal(MergeStates.Unknown, answer.MergeState);
        Assert.Equal(ReviewDecisions.None, answer.ReviewDecision);
    }

    [Fact]
    public async Task A_failed_pull_request_read_leaves_the_merge_state_and_review_decision_null()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", "boom") };

        var answer = await runs.Forge().ReadPullRequestAsync("https://forge.example/owner/repo/pull/7", default);

        Assert.Null(answer.MergeState);
        Assert.Null(answer.ReviewDecision);
    }

    // ---- FileUrlAsync ----

    [Fact]
    public async Task The_browse_link_is_asked_for_with_the_repository_and_no_host()
    {
        var runs = new Runs
        {
            Answer = _ => new GhForge.Ran(0, "https://forge.example/owner/repo/blob/main/playbooks/x.md\n", ""),
        };

        var url = await runs.Forge().FileUrlAsync("playbooks/x.md", "main", default);

        Assert.Equal("https://forge.example/owner/repo/blob/main/playbooks/x.md", url);
        var call = Assert.Single(runs.Calls);
        Assert.Equal(["browse", "--no-browser", "playbooks/x.md", "-b", "main"], call.Args);
        Assert.Equal("/checkout", call.Dir);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);
        Assert.Equal("1", call.Env["GH_PROMPT_DISABLED"]);
        Assert.Equal("1", call.Env["NO_COLOR"]);
        Assert.DoesNotContain("--hostname", call.Args);
    }

    [Fact]
    public async Task A_project_that_binds_nothing_asks_for_the_browse_link_with_no_repository()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "https://forge.example/o/r/blob/main/x.md\n", "") };

        await runs.Forge(canonical: null).FileUrlAsync("x.md", "main", default);

        var call = Assert.Single(runs.Calls);
        Assert.Equal(["browse", "--no-browser", "x.md", "-b", "main"], call.Args);
        Assert.DoesNotContain("GH_REPO", call.Env.Keys);
    }

    [Theory]
    [InlineData(1, "boom")]
    [InlineData(-1, "")]
    public async Task A_browse_link_that_gh_refuses_is_null(int code, string err)
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(code, "", err) };

        Assert.Null(await runs.Forge().FileUrlAsync("playbooks/x.md", "main", default));
    }

    [Fact]
    public async Task A_browse_link_for_a_local_path_makes_no_call()
    {
        var runs = new Runs();

        Assert.Null(await runs.Forge(canonical: "/srv/git/repo.git").FileUrlAsync("playbooks/x.md", "main", default));
        Assert.Empty(runs.Calls);
    }

    [Fact]
    public async Task A_browse_link_with_no_output_is_null()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, "\n", "") };

        Assert.Null(await runs.Forge().FileUrlAsync("playbooks/x.md", "main", default));
    }

    // ---- GitHub's rate limit ----

    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-23T20:00:00Z");

    private const string Refused = "gh: API rate limit exceeded for user ID 1. If you reach out to GitHub Support for help, please include the request ID. (HTTP 403)";

    private static string Resources(params (string Name, long Remaining, DateTimeOffset Reset)[] resources) =>
        "{\"resources\":{" + string.Join(",", resources.Select(r =>
            $"\"{r.Name}\":{{\"limit\":5000,\"used\":0,\"remaining\":{r.Remaining},\"reset\":{r.Reset.ToUnixTimeSeconds()}}}")) + "}}";

    /// <summary>A forge over a fake <c>gh</c>, a fake clock and a folder of its own, removed after.</summary>
    private sealed class Limited : IDisposable
    {
        public string Folder { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forge-limit-" + Guid.NewGuid().ToString("N"));
        public FakeTimeProvider Clock { get; } = new(Start);
        public List<string[]> Calls { get; } = [];
        public List<string> Said { get; } = [];
        public Func<string[], GhForge.Ran> Answer { get; set; } = _ => new GhForge.Ran(0, "{}", "");

        /// <summary>What <c>gh api rate_limit</c> prints. Refused by default, which is a read that failed.</summary>
        public Func<GhForge.Ran> RateLimit { get; set; } = () => new GhForge.Ran(1, "", "gh: nope");

        public string File => System.IO.Path.Combine(Folder, "forge-limits.json");

        public GhForge Forge(string? canonical = "forge.example/owner/repo", string path = "/checkout") =>
            new(path, canonical, (_, _, args, _) =>
            {
                Calls.Add([.. args]);
                return Task.FromResult(args.Contains("rate_limit") ? RateLimit() : Answer([.. args]));
            }, limits: new ForgeLimit(Folder), clock: Clock, say: Said.Add);

        public int Asked(string word) => Calls.Count(c => c.Contains(word));

        public void Dispose()
        {
            try { Directory.Delete(Folder, recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task A_rate_limited_answer_is_followed_by_no_gh_call_before_the_reset_and_one_after_it()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        l.RateLimit = () => new GhForge.Ran(0, Resources(("core", 0, Start.AddMinutes(30)), ("search", 30, Start.AddMinutes(1))), "");
        var forge = l.Forge();

        var first = await forge.ReadPullRequestAsync("https://forge.example/owner/repo/pull/1", default);

        Assert.Equal("GitHub's rate limit for this account is used up until 20:30 UTC", first.Why);
        Assert.Equal(2, l.Calls.Count);
        Assert.Equal(["api", "rate_limit", "--hostname", "forge.example"], l.Calls[1]);

        l.Clock.Advance(TimeSpan.FromMinutes(29));
        var pull = await forge.ReadPullRequestAsync("https://forge.example/owner/repo/pull/1", default);
        var read = await forge.ReadAsync("abc", default);
        var signIn = await forge.CheckSignInAsync(GhForge.Limit, default);
        var merge = await forge.MergeAsync("https://forge.example/owner/repo/pull/1", "abc", default);

        Assert.Equal("GitHub's rate limit for this account is used up until 20:30 UTC", pull.Why);
        Assert.Equal("GitHub's rate limit for this account is used up until 20:30 UTC", read.Why);
        Assert.Equal("GitHub's rate limit for this account is used up until 20:30 UTC", merge.Why);
        Assert.Null(signIn.State);
        Assert.Equal("GitHub's rate limit for this account is used up until 20:30 UTC", signIn.Why);
        Assert.Equal(2, l.Calls.Count);

        l.Answer = _ => new GhForge.Ran(0, "{\"state\":\"OPEN\"}", "");
        l.Clock.Advance(TimeSpan.FromMinutes(2));
        var after = await forge.ReadPullRequestAsync("https://forge.example/owner/repo/pull/1", default);

        Assert.Equal(3, l.Calls.Count);
        Assert.Null(after.Why);
    }

    [Fact]
    public async Task The_hold_is_until_the_latest_reset_among_the_resources_at_zero()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        l.RateLimit = () => new GhForge.Ran(0, Resources(
            ("core", 0, Start.AddMinutes(10)), ("graphql", 0, Start.AddMinutes(45)), ("search", 12, Start.AddMinutes(55))), "");

        var answer = await l.Forge().ReadPullRequestAsync("u", default);

        Assert.Equal("GitHub's rate limit for this account is used up until 20:45 UTC", answer.Why);
        Assert.Equal(Start.AddMinutes(45), new ForgeLimit(l.Folder).Until("forge.example", Start));
    }

    [Fact]
    public async Task With_no_resource_at_zero_as_for_a_secondary_limit_the_hold_is_one_minute()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", "You have exceeded a secondary rate limit.");
        l.RateLimit = () => new GhForge.Ran(0, Resources(("core", 4000, Start.AddMinutes(30))), "");
        var forge = l.Forge();

        await forge.ReadPullRequestAsync("u", default);
        l.Clock.Advance(TimeSpan.FromSeconds(59));
        await forge.ReadPullRequestAsync("u", default);
        Assert.Equal(2, l.Calls.Count);

        l.Answer = _ => new GhForge.Ran(0, "{}", "");
        l.Clock.Advance(TimeSpan.FromSeconds(2));
        await forge.ReadPullRequestAsync("u", default);
        Assert.Equal(3, l.Calls.Count);
        Assert.Equal("pr", l.Calls[2][0]);
    }

    [Fact]
    public async Task Where_rate_limit_cannot_be_read_the_hold_is_five_minutes()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        var forge = l.Forge();

        var first = await forge.ReadPullRequestAsync("u", default);
        Assert.Equal("GitHub's rate limit for this account is used up until 20:05 UTC", first.Why);

        l.Clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        await forge.ReadPullRequestAsync("u", default);
        Assert.Equal(2, l.Calls.Count);

        l.Answer = _ => new GhForge.Ran(0, "{}", "");
        l.Clock.Advance(TimeSpan.FromSeconds(2));
        await forge.ReadPullRequestAsync("u", default);
        Assert.Equal(3, l.Calls.Count);
        Assert.Equal("pr", l.Calls[2][0]);
    }

    [Fact]
    public async Task A_second_forge_over_the_same_file_honours_the_hold()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        l.RateLimit = () => new GhForge.Ran(0, Resources(("graphql", 0, Start.AddMinutes(20))), "");
        await l.Forge().ReadPullRequestAsync("u", default);
        l.Calls.Clear();

        var other = await l.Forge(path: "/another/checkout").ReadPullRequestAsync("u", default);
        var signIn = await l.Forge().CheckSignInAsync(GhForge.Limit, default);

        Assert.Equal("GitHub's rate limit for this account is used up until 20:20 UTC", other.Why);
        Assert.Equal("GitHub's rate limit for this account is used up until 20:20 UTC", signIn.Why);
        Assert.Empty(l.Calls);
        Assert.True(File.Exists(l.File));
    }

    [Fact]
    public async Task A_hold_is_for_its_host_alone()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        await l.Forge().ReadPullRequestAsync("u", default);
        l.Calls.Clear();
        l.Answer = _ => new GhForge.Ran(0, "{}", "");

        var elsewhere = await l.Forge("other.example/owner/repo").ReadPullRequestAsync("u", default);

        Assert.Single(l.Calls);
        Assert.NotEqual("GitHub's rate limit for this account is used up until 20:05 UTC", elsewhere.Why);
    }

    [Theory]
    [InlineData("gh: API rate limit exceeded for user ID 1", "")]
    [InlineData("API rate limit already exceeded for user ID 1", "")]
    [InlineData("You have exceeded a secondary rate limit", "")]
    [InlineData("gh: Too many requests (HTTP 429)", "")]
    [InlineData("", "{\"message\":\"API Rate Limit Exceeded\"}")]
    [InlineData("gh: SECONDARY RATE LIMIT", "")]
    public async Task Each_of_the_rate_limit_words_is_known_in_either_stream_whatever_the_case(string err, string output)
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, output, err);

        await l.Forge().ReadPullRequestAsync("u", default);

        Assert.Equal(1, l.Asked("rate_limit"));
        Assert.NotNull(new ForgeLimit(l.Folder).Until("forge.example", Start));
    }

    [Fact]
    public async Task A_call_that_worked_is_no_refusal_however_its_output_reads()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(0, "the build logged: API rate limit exceeded, HTTP 429", "");

        var log = await l.Forge().LogAsync(new FailingCheck("ci", null, 5), default);

        Assert.NotNull(log);
        Assert.Equal(0, l.Asked("rate_limit"));
        Assert.False(File.Exists(l.File));
    }

    [Fact]
    public async Task A_new_hold_is_said_once_with_the_host_and_the_time()
    {
        using var l = new Limited();
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        l.RateLimit = () => new GhForge.Ran(0, Resources(("core", 0, Start.AddMinutes(75))), "");
        var forge = l.Forge();

        await forge.ReadPullRequestAsync("u", default);
        await forge.ReadPullRequestAsync("u", default);
        await forge.CheckSignInAsync(GhForge.Limit, default);

        Assert.Equal(
            ["hatch: forge.example - GitHub's rate limit for this account is used up; no call goes there until 21:15 UTC"],
            l.Said);
    }

    [Fact]
    public async Task A_hold_another_loop_already_set_is_not_said_again()
    {
        using var l = new Limited();
        new ForgeLimit(l.Folder).Hold("forge.example", Start.AddMinutes(30), Start);
        l.Answer = _ => new GhForge.Ran(1, "", Refused);

        var forge = l.Forge();
        await forge.ReadPullRequestAsync("u", default);

        Assert.Empty(l.Said);
        Assert.Empty(l.Calls);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_no_hold()
    {
        using var l = new Limited();
        Directory.CreateDirectory(l.Folder);
        await File.WriteAllTextAsync(l.File, "{ not json");

        var answer = await l.Forge().ReadPullRequestAsync("u", default);

        Assert.Single(l.Calls);
        Assert.Null(answer.Why);
    }

    [Fact]
    public void An_entry_past_its_time_is_ignored_and_dropped_on_the_next_write()
    {
        using var l = new Limited();
        var store = new ForgeLimit(l.Folder);
        Assert.True(store.Hold("old.example", Start.AddMinutes(5), Start));
        Assert.True(store.Hold("forge.example", Start.AddMinutes(60), Start));

        Assert.Null(store.Until("old.example", Start.AddMinutes(5)));
        Assert.True(store.Hold("new.example", Start.AddMinutes(90), Start.AddMinutes(10)));

        var text = File.ReadAllText(l.File);
        Assert.DoesNotContain("old.example", text);
        Assert.Contains("forge.example", text);
        Assert.Contains("new.example", text);
    }

    [Fact]
    public void A_hold_is_news_only_where_none_stood_or_this_one_is_later_and_hosts_compare_without_case()
    {
        using var l = new Limited();
        var store = new ForgeLimit(l.Folder);

        Assert.True(store.Hold("Forge.Example", Start.AddMinutes(30), Start));
        Assert.False(store.Hold("forge.example", Start.AddMinutes(30), Start));
        Assert.False(store.Hold("forge.example", Start.AddMinutes(10), Start));
        Assert.True(store.Hold("forge.example", Start.AddMinutes(40), Start));
        Assert.Equal(Start.AddMinutes(40), store.Until("FORGE.EXAMPLE", Start));
    }

    [Fact]
    public void A_store_whose_folder_cannot_be_written_holds_nothing_and_throws_nothing()
    {
        using var l = new Limited();
        Directory.CreateDirectory(l.Folder);

        // A file where the folder should be.
        var blocked = System.IO.Path.Combine(l.Folder, "in-the-way");
        File.WriteAllText(blocked, "");
        var store = new ForgeLimit(System.IO.Path.Combine(blocked, "inside"));

        Assert.True(store.Hold("forge.example", Start.AddMinutes(5), Start));
        Assert.Null(store.Until("forge.example", Start));
    }

    [Fact]
    public async Task A_forge_built_with_no_store_over_a_fake_gh_makes_the_calls_it_always_did()
    {
        var runs = new Runs();

        await runs.Forge().ReadAsync("abc", default);
        await runs.Forge().ReadAsync("abc", default);

        Assert.Equal(6, runs.Calls.Count);
        Assert.DoesNotContain(runs.Calls, c => c.Args.Contains("rate_limit"));
    }

    [Fact]
    public async Task A_forge_built_with_no_store_still_waits_out_a_limit_but_keeps_it_to_itself()
    {
        var clock = new FakeTimeProvider(Start);
        var calls = 0;
        var forge = new GhForge("/checkout", "forge.example/owner/repo", (_, _, args, _) =>
        {
            calls++;
            return Task.FromResult(args.Contains("rate_limit")
                ? new GhForge.Ran(1, "", "")
                : new GhForge.Ran(1, "", Refused));
        }, clock: clock);

        await forge.ReadPullRequestAsync("u", default);
        await forge.ReadPullRequestAsync("u", default);
        Assert.Equal(2, calls);

        // Another forge does not see it, and no file in the user's folder was asked.
        calls = 0;
        await new GhForge("/checkout", "forge.example/owner/repo", (_, _, _, _) => { calls++; return Task.FromResult(new GhForge.Ran(0, "{}", "")); }, clock: clock)
            .ReadPullRequestAsync("u", default);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Where_the_board_gave_no_canonical_the_host_is_the_checkouts_origin()
    {
        using var l = new Limited();
        var repo = System.IO.Path.Combine(l.Folder, "repo");
        Directory.CreateDirectory(repo);
        GitIn(repo, "init", "-q");
        GitIn(repo, "remote", "add", "origin", "git@origin-host.example:owner/repo.git");
        l.Answer = _ => new GhForge.Ran(1, "", Refused);
        var forge = l.Forge(canonical: null, path: repo);

        await forge.ReadPullRequestAsync("u", default);
        l.Calls.Clear();
        var again = await forge.ReadPullRequestAsync("u", default);

        Assert.Empty(l.Calls);
        Assert.StartsWith("GitHub's rate limit for this account is used up until", again.Why);
        Assert.NotNull(new ForgeLimit(l.Folder).Until("origin-host.example", Start));
    }

    [Theory]
    [InlineData("git@github.example:owner/repo.git", "github.example")]
    [InlineData("github.example:owner/repo.git", "github.example")]
    [InlineData("https://github.example/owner/repo.git", "github.example")]
    [InlineData("https://user:token@github.example:8443/owner/repo", "github.example")]
    [InlineData("ssh://git@github.example:22/owner/repo.git", "github.example")]
    [InlineData("https://[::1]:8443/owner/repo", "[::1]")]
    [InlineData("/srv/git/repo.git", null)]
    [InlineData("./repo", null)]
    [InlineData("C:\\work\\repo", null)]
    [InlineData("file:///srv/git/repo.git", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_host_of_a_remote_is_read_from_either_way_of_writing_it(string? remote, string? host)
    {
        Assert.Equal(host, GhForge.HostOf(remote));
    }

    [Fact]
    public async Task A_local_path_is_held_nowhere()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(1, "", Refused) };
        var forge = runs.Forge(canonical: "/srv/git/repo.git");

        await forge.LogAsync(new FailingCheck("ci", null, 5), default);
        await forge.LogAsync(new FailingCheck("ci", null, 5), default);

        Assert.Equal(2, runs.Calls.Count);
        Assert.DoesNotContain(runs.Calls, c => c.Args.Contains("rate_limit"));
    }

    // ---- ReadFinishedRunsAsync and ReadRunMarksAsync ----

    private static string RunLine(long id, string? head = "forge.example/owner/repo", string repo = "forge.example/owner/repo", string at = "2026-12-01T10:00:00Z", int attempt = 1) =>
        $$"""{"id":{{id}},"suite":{{id + 1000}},"attempt":{{attempt}},"url":"https://forge.example/owner/repo/actions/runs/{{id}}","branch":"feature/x","at":"{{at}}","head":{{(head is null ? "null" : $"\"{head}\"")}},"repo":"{{repo}}"}""";

    [Fact]
    public async Task Finished_runs_are_one_page_of_a_hundred_asked_of_the_host_the_board_named()
    {
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, RunLine(7) + "\n" + RunLine(8, at: "2026-12-02T10:00:00Z", attempt: 2) + "\n", "") };

        var answer = await runs.Forge().ReadFinishedRunsAsync(default);

        Assert.Null(answer.Why);
        var call = Assert.Single(runs.Calls);
        Assert.Equal("api", call.Args[0]);
        Assert.DoesNotContain("--paginate", call.Args);
        Assert.Equal(["--hostname", "forge.example"], call.Args[1..3]);
        Assert.Equal("repos/{owner}/{repo}/actions/runs?status=completed&per_page=100", call.Args[3]);
        Assert.Equal("forge.example/owner/repo", call.Env["GH_REPO"]);

        Assert.Equal(2, answer.Runs!.Count);
        var first = answer.Runs[0];
        Assert.Equal(7, first.Id);
        Assert.Equal(1007, first.Suite);
        Assert.Equal(1, first.Attempt);
        Assert.Equal("https://forge.example/owner/repo/actions/runs/7", first.Url);
        Assert.Equal("feature/x", first.Branch);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), first.RanAt);
        Assert.Equal(2, answer.Runs[1].Attempt);
    }

    [Fact]
    public async Task A_run_from_a_fork_or_with_no_head_repository_is_left_out()
    {
        var out_ = RunLine(1) + "\n" + RunLine(2, head: "someone/repo") + "\n" + RunLine(3, head: null) + "\n" + RunLine(4);
        var runs = new Runs { Answer = _ => new GhForge.Ran(0, out_, "") };

        var answer = await runs.Forge().ReadFinishedRunsAsync(default);

        Assert.Equal([1L, 4L], answer.Runs!.Select(r => r.Id));
    }

    [Fact]
    public async Task A_failed_call_or_something_that_is_not_json_is_a_reason_and_no_runs()
    {
        var failed = await new Runs { Answer = _ => new GhForge.Ran(1, "", "HTTP 502") }.Forge().ReadFinishedRunsAsync(default);
        Assert.Null(failed.Runs);
        Assert.Equal("HTTP 502", failed.Why);

        var garbled = await new Runs { Answer = _ => new GhForge.Ran(0, "not json", "") }.Forge().ReadFinishedRunsAsync(default);
        Assert.Null(garbled.Runs);
        Assert.NotNull(garbled.Why);
    }

    [Fact]
    public async Task A_local_path_has_no_runs_to_read_and_nothing_is_asked()
    {
        var runs = new Runs();
        var forge = runs.Forge(canonical: "/srv/git/repo.git");

        Assert.NotNull((await forge.ReadFinishedRunsAsync(default)).Why);
        Assert.NotNull((await forge.ReadRunMarksAsync(1, default)).Why);
        Assert.Empty(runs.Calls);
    }

    [Fact]
    public async Task Marks_are_the_messages_titled_exactly_passed_on_the_second_try_or_nightly_run_failed_of_the_checks_that_have_annotations()
    {
        var runs = new Runs
        {
            Answer = args => args.Any(a => a.Contains("/check-suites/", StringComparison.Ordinal))
                ? new GhForge.Ran(0, "{\"id\":11,\"count\":2}\n{\"id\":12,\"count\":0}\n{\"id\":13,\"count\":null}\n", "")
                : new GhForge.Ran(0,
                    "{\"title\":\"Passed on the second try\",\"message\":\"A.B.Case\\nit broke\"}\n"
                    + "{\"title\":\"Passed on the second try (again)\",\"message\":\"nope\"}\n"
                    + "{\"title\":\"Nightly run failed\",\"message\":\"Runner image\\nit broke\"}\n"
                    + "{\"title\":\"Nightly run failed (x)\",\"message\":\"nope\"}\n"
                    + "{\"title\":null,\"message\":\"untitled\"}\n", ""),
        };

        var answer = await runs.Forge().ReadRunMarksAsync(5, default);

        Assert.Null(answer.Why);
        Assert.Equal(["A.B.Case\nit broke"], answer.Messages);
        Assert.Equal(["Runner image\nit broke"], answer.Nightly);

        Assert.Equal(2, runs.Calls.Count);
        var suites = runs.Calls[0].Args;
        Assert.Contains("--paginate", suites);
        Assert.Equal(["--hostname", "forge.example"], suites.Where(a => a is "--hostname" or "forge.example"));
        Assert.Contains("repos/{owner}/{repo}/check-suites/5/check-runs?per_page=100&filter=all", suites);
        var notes = runs.Calls[1].Args;
        Assert.Contains("--paginate", notes);
        Assert.Contains("--hostname", notes);
        Assert.Contains("repos/{owner}/{repo}/check-runs/11/annotations?per_page=100", notes);
    }

    [Fact]
    public async Task Any_failed_call_fails_the_whole_read_of_marks()
    {
        var runs = new Runs
        {
            Answer = args => args.Any(a => a.Contains("/annotations", StringComparison.Ordinal))
                ? new GhForge.Ran(1, "", "HTTP 502")
                : new GhForge.Ran(0, "{\"id\":11,\"count\":1}\n", ""),
        };

        var answer = await runs.Forge().ReadRunMarksAsync(5, default);

        Assert.Null(answer.Messages);
        Assert.Equal("HTTP 502", answer.Why);
    }

    private static void GitIn(string dir, params string[] args)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        process.WaitForExit();
    }
}
