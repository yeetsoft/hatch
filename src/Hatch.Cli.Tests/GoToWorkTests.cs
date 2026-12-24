using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// The loop: what a pass does in what order, what it waits for, and what it
/// stops for.
/// </summary>
public sealed class GoToWorkTests
{
    private const string Queue = "/api/work/queue";
    private const string Review = "/api/work/review";

    private static string Held(string runner) =>
        $"\"hatch is working this from {runner}, last heard from 8 seconds ago\"";

    /// <summary>A board with one clear ticket on it, and everything an increment on it reads.</summary>
    private static Guid OneTicket(Harness h, string key = "AER-1")
    {
        var token = Guid.NewGuid();

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row(key) });
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", $"/api/work/{key}", Fixtures.Work(key, from: "In Review"));
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());

        return token;
    }

    [Fact]
    public async Task A_pass_claims_before_it_resets_the_workspace_and_before_it_spawns()
    {
        using var h = new Harness();
        OneTicket(h);

        // What had already happened by the time the tree was asked to make
        // itself current. A ticket held is a ticket nothing else will start, and
        // a reset before the claim would be a fetch spent on an increment that
        // never happens.
        var claimedByThen = false;
        var spawnedByThen = false;
        h.Workspace.Watching = () =>
        {
            claimedByThen = h.Wire.Count("POST", "/api/issues/AER-1/claim") == 1;
            spawnedByThen = h.Sessions.Spawned.Count > 0;
        };

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.True(claimedByThen, "the ticket was claimed before the workspace was reset");
        Assert.False(spawnedByThen, "nothing was spawned before the workspace was reset");
        Assert.Single(h.Workspace.Prepared);
        Assert.Single(h.Sessions.Spawned);

        // ...and let go of when the increment ended.
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_session_a_dead_loop_left_is_cleaned_up_before_the_first_claim()
    {
        using var h = new Harness();
        OneTicket(h);
        var dead = Guid.NewGuid();

        // A pid no process has, so the clean-up finds it gone and kills nothing.
        new SessionRecord(int.MaxValue, DateTime.UtcNow.Ticks, "AER-9", dead, DateTimeOffset.UtcNow, "https://hatch.example", "old-session")
            .Write(SessionRecord.PathFor(h.Root, h.Temp));
        h.Wire.Reply("DELETE", "/api/issues/AER-9/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-9/comments", Fixtures.Comment());

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-9/claim"));
        Assert.Contains($"token={dead}", released.Query, StringComparison.Ordinal);
        Assert.Contains("outcome=abandoned", released.Query, StringComparison.Ordinal);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-9/comments"));

        var calls = h.Wire.Calls.Select(c => $"{c.Method} {c.Path}").ToList();
        Assert.True(
            calls.IndexOf("DELETE /api/issues/AER-9/claim") < calls.IndexOf("POST /api/issues/AER-1/claim"),
            "the dead loop's claim was released before this loop took one of its own");
        Assert.False(File.Exists(SessionRecord.PathFor(h.Root, h.Temp)));
    }

    [Fact]
    public async Task A_loop_with_no_record_claims_as_it_always_has_and_a_once_run_leaves_none_behind()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Sessions.Child = (4242, DateTime.UtcNow);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("a loop died", StringComparison.Ordinal));
        Assert.False(File.Exists(SessionRecord.PathFor(h.Root, h.Temp)));
    }

    [Fact]
    public async Task A_record_for_another_board_is_left_where_it_was_through_a_whole_run()
    {
        using var h = new Harness();
        OneTicket(h);
        var path = SessionRecord.PathFor(h.Root, h.Temp);
        new SessionRecord(int.MaxValue, DateTime.UtcNow.Ticks, "AER-9", Guid.NewGuid(), DateTimeOffset.UtcNow, "https://elsewhere.example")
            .Write(path);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(h.Wire.To("DELETE", "/api/issues/AER-9/claim"));
        Assert.True(File.Exists(path));
        Assert.Contains(h.Say.Complained, l => l.Contains("another board", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-1612: the log is a wrapper around whichever terminal the run was
    /// handed, so a pass says what it always said and the file gets the same.
    /// </summary>
    [Fact]
    public async Task A_run_whose_terminal_keeps_a_log_writes_its_pass_lines_to_the_file()
    {
        using var h = new Harness();
        OneTicket(h);
        var path = Path.Combine(h.Temp, "logs", "night.log");

        using (var log = new LogTerminal(h.Say, path, TimeProvider.System))
        {
            var runtime = h.Runtime with { Say = log };
            Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));
        }

        var kept = File.ReadAllLines(path);
        Assert.NotEmpty(h.Say.Said);
        Assert.All(
            h.Say.Said.SelectMany(l => l.Split('\n')).Select(l => l.TrimEnd('\r')),
            piece => Assert.Contains(kept, k => k.EndsWith("  " + piece, StringComparison.Ordinal)));
        Assert.DoesNotContain("\x1b", string.Join('\n', kept), StringComparison.Ordinal);
    }

    /// <summary>
    /// HA-118: the claim's own verdict rides along with the release - dropped
    /// for the ticket a pass leaves where it found it, so the board's own
    /// count of consecutive let-goes is what decides whether the next one is
    /// let go quietly again or flagged.
    /// </summary>
    [Fact]
    public async Task A_pass_that_leaves_its_ticket_where_it_found_it_releases_the_claim_dropped()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    // ---- A stalled local attempt steps off the ticket (HA-2412) ----

    /// <summary>One ticket whose dispatch ran on a local model at <paramref name="level"/>, and which the session leaves where it found it.</summary>
    private static void LocalTicket(Harness h, string level, int letGo = 0)
    {
        OneTicket(h);
        h.Wire.Replace(
            "GET", "/api/work/AER-1", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                Fixtures.Work("AER-1", from: "In Review", model: "qwen3-coder", modelIsLocal: true, localModel: level, letGo: letGo), Fixtures.Json));
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        h.Wire.Json("PUT", "/api/issues/AER-1/stall", Fixtures.Issue("AER-1"));
    }

    private static IReadOnlyList<Call> Omissions(Harness h) =>
        h.Wire.Calls.Where(c => c.Method == "PUT" && c.Path.Contains("/omitted-runners/", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task A_stalled_local_attempt_under_prefer_steps_the_runner_off_the_ticket()
    {
        using var h = new Harness();
        LocalTicket(h, LocalModelLevels.PreferName);
        h.Wire.Json("PUT", $"/api/issues/AER-1/omitted-runners/{Uri.EscapeDataString(h.Runtime.RunnerName)}", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var omitted = Assert.Single(Omissions(h));
        Assert.Contains("qwen3-coder", omitted.Body, StringComparison.Ordinal);

        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("This attempt ran locally on qwen3-coder.", comment.Body, StringComparison.Ordinal);
        Assert.Contains($"{h.Runtime.RunnerName} has stepped off this ticket", comment.Body, StringComparison.Ordinal);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_stalled_local_attempt_under_prefer_steps_off_and_says_so_on_the_flag()
    {
        using var h = new Harness();
        LocalTicket(h, LocalModelLevels.PreferName, letGo: 1);
        h.Wire.Json("PUT", $"/api/issues/AER-1/omitted-runners/{Uri.EscapeDataString(h.Runtime.RunnerName)}", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(Omissions(h));
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("This attempt ran locally on qwen3-coder.", comment.Body, StringComparison.Ordinal);
        Assert.Contains("has stepped off this ticket", comment.Body, StringComparison.Ordinal);
        Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    [Fact]
    public async Task A_stalled_local_attempt_under_require_leaves_the_runner_on_the_ticket()
    {
        using var h = new Harness();
        LocalTicket(h, LocalModelLevels.RequireName);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(Omissions(h));
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.DoesNotContain("stepped off", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("ran locally", comment.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_step_off_still_writes_the_stall_comment_and_does_not_claim_one()
    {
        using var h = new Harness();
        LocalTicket(h, LocalModelLevels.PreferName);
        h.Wire.Reply("PUT", $"/api/issues/AER-1/omitted-runners/{Uri.EscapeDataString(h.Runtime.RunnerName)}", HttpStatusCode.Forbidden, "no");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(Omissions(h));
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("let it go", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("stepped off", comment.Body, StringComparison.Ordinal);
        Assert.Contains(h.Say.Complained, l => l.Contains("could not step off", StringComparison.Ordinal));
    }

    /// <summary>The same release, for a pass that actually moved the ticket.</summary>
    [Fact]
    public async Task A_pass_that_moves_its_ticket_releases_the_claim_worked()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        // The dispatch starts in progress; the post-run read (the second call
        // to this route - the first is the pick itself) says it landed in
        // review, the ordinary shape of an increment that did its job.
        h.Wire.Once(
            "GET", "/api/work/AER-1", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(Fixtures.Work("AER-1", from: "In Progress", to: "In Review"), Fixtures.Json));
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review", to: "In Review"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    /// <summary>The playbook's limit reaches the session a go-to-work pass spawns - HA-453.</summary>
    [Fact]
    public async Task A_pass_carries_the_playbooks_denied_tools_to_the_spawned_session()
    {
        using var h = new Harness();
        var token = Guid.NewGuid();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json(
            "GET", "/api/work/AER-1",
            Fixtures.Work("AER-1", from: "In Review") with { Playbook = Fixtures.Playbook(deniedTools: ["Bash", "WebFetch"]) });
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Equal(["Bash", "WebFetch"], Assert.Single(h.Sessions.Spawned).DeniedTools);
    }

    [Fact]
    public async Task A_tree_that_will_not_reset_ends_the_night_and_gives_the_ticket_back()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.Answer = Reset.Never;

        // A refusal, so exit 1 - a supervisor reading the code can tell this
        // night from one that ended on its own.
        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync([], default));

        // Nothing was spawned onto a tree the loop could not make current, and
        // the lease did not sit there until its TTL.
        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("the workspace could not be reset", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tree_that_will_not_reset_exits_1_under_once_too_and_still_prints_the_tally()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.Answer = Reset.Never;

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("the workspace could not be reset", StringComparison.Ordinal));
    }

    // ---- --abort-merge ----

    [Fact]
    public async Task Abort_merge_clears_a_merge_somebody_else_started_and_goes_to_work()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Merging);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Ready);
        h.Workspace.AbortMergeAnswer = new ForcedAbort(AbortOutcome.Aborted, OwnMarker: false, Discarded: 0, null, null);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--abort-merge"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Equal(
            [$"prepare {h.Root}", $"abort-merge {h.Root}", $"prepare {h.Root}"],
            h.Workspace.Calls.Where(c => c.StartsWith("prepare ", StringComparison.Ordinal) || c.StartsWith("abort-merge ", StringComparison.Ordinal)));
        Assert.Contains(
            h.Say.Said,
            l => l.Contains("--abort-merge: aborted a merge hatch did not start", StringComparison.Ordinal) &&
                 l.Contains("0 uncommitted file(s) discarded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Abort_merge_names_the_loops_own_merge_differently()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Merging);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Ready);
        h.Workspace.AbortMergeAnswer = new ForcedAbort(AbortOutcome.ResetHard, OwnMarker: true, Discarded: 3, null, null);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--abort-merge"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(
            h.Say.Said,
            l => l.Contains("--abort-merge: aborted a merge the loop started", StringComparison.Ordinal) &&
                 l.Contains("3 uncommitted file(s) discarded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Abort_merge_that_still_refuses_ends_the_night_like_a_tree_that_cannot_reset()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.Answer = Reset.Merging;
        h.Workspace.AbortMergeAnswer = new ForcedAbort(AbortOutcome.Refused, OwnMarker: true, Discarded: 1, "reset --hard", "fatal: could not reset");

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--abort-merge"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Complained, l => l.Contains("--abort-merge", StringComparison.Ordinal) && l.Contains("reset --hard refused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_the_flag_a_merge_in_the_way_still_ends_the_night()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.Answer = Reset.Merging;
        h.Workspace.MergeBlockAnswer = new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 1);

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("abort-merge ", StringComparison.Ordinal));

        // Keys are off by default in the harness - the same "nobody can press a
        // key on a pipe" door this command and `hatch work` both go through -
        // so the banner still prints and the run falls through with no wait.
        Assert.Contains(h.Say.Said, l => l.Contains("A MERGE IS IN THE WAY", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("no key in 30s", StringComparison.Ordinal) && l.Contains("--abort-merge", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pressing_a_during_the_wait_aborts_the_merge_and_goes_to_work()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        var controls = new Controls(keysOn: true);
        var runtime = h.Runtime with { Clock = clock, Controls = controls };

        h.Workspace.PrepareAnswers.Enqueue(Reset.Merging);
        h.Workspace.PrepareAnswers.Enqueue(Reset.Ready);
        h.Workspace.MergeBlockAnswer = new MergeBlock(OwnMarker: false, Why: null, Uncommitted: 2);
        h.Workspace.AbortMergeAnswer = new ForcedAbort(AbortOutcome.Aborted, OwnMarker: false, Discarded: 2, null, null);

        var running = new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        await Harness.Eventually(
            () => controls.Snapshot().Confirming == Confirming.AbortMerge,
            "the merge-blocked wait armed");

        controls.Press('a');

        Assert.Equal(0, await running);

        Assert.Single(h.Sessions.Spawned);
        Assert.Equal(
            [$"prepare {h.Root}", $"abort-merge {h.Root}", $"prepare {h.Root}"],
            h.Workspace.Calls.Where(c => c.StartsWith("prepare ", StringComparison.Ordinal) || c.StartsWith("abort-merge ", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Said, l => l.Contains("A MERGE IS IN THE WAY", StringComparison.Ordinal));
        Assert.Contains(
            h.Say.Said,
            l => l.Contains("aborted a merge hatch did not start", StringComparison.Ordinal) &&
                 l.Contains("2 uncommitted file(s) discarded", StringComparison.Ordinal));
        Assert.Equal(Confirming.None, controls.Snapshot().Confirming);
    }

    [Fact]
    public async Task No_press_during_the_wait_refuses_after_30_seconds_and_ends_the_night()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        var controls = new Controls(keysOn: true);
        var runtime = h.Runtime with { Clock = clock, Controls = controls };

        h.Workspace.Answer = Reset.Merging;
        h.Workspace.MergeBlockAnswer = new MergeBlock(OwnMarker: true, Why: "fatal: no merge to abort", Uncommitted: 0);

        var running = new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        await Harness.Eventually(
            () => controls.Snapshot().Confirming == Confirming.AbortMerge,
            "the merge-blocked wait armed");

        clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(1, await running);

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("abort-merge ", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("no key in 30s", StringComparison.Ordinal));
        Assert.Equal(Confirming.None, controls.Snapshot().Confirming);
    }

    [Fact]
    public async Task A_fetch_that_did_not_answer_is_a_wait_and_the_ticket_still_goes_back()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Workspace.Answer = Reset.Later;

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Complained, l => l.Contains("the workspace is not ready", StringComparison.Ordinal));
    }

    // ---- --mine ----

    [Fact]
    public async Task Mine_is_sent_on_the_queue_read()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--mine"], default);

        Assert.Contains("mine=true", h.Wire.To("GET", Queue).Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_flag_mine_is_never_sent()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.DoesNotContain("mine=true", h.Wire.To("GET", Queue).Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_heartbeat_carries_mine()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--mine"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.True(beat.Mine);
    }

    [Fact]
    public async Task The_heartbeat_carries_the_machine()
    {
        var machine = new MachineFacts("linux", "x64", "2.1.5", true, "runner", DateTimeOffset.UnixEpoch, "ghcr.io/o/r:1", 24L << 30, 2, "cuda");
        using var h = new Harness(machine: machine);
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(machine.Os, beat.Os);
        Assert.Equal(machine.Arch, beat.Arch);
        Assert.Equal(machine.AgentVersion, beat.AgentVersion);
        Assert.Equal(machine.Container, beat.Container);
        Assert.Equal(machine.Username, beat.Username);
        Assert.Equal(machine.ProcessStartedAt, beat.ProcessStartedAt);
        Assert.Equal(machine.Image, beat.Image);
        Assert.Equal(machine.AcceleratorMemoryBytes, beat.AcceleratorMemoryBytes);
        Assert.Equal(machine.AcceleratorDeviceCount, beat.AcceleratorDeviceCount);
        Assert.Equal(machine.AcceleratorBackend, beat.AcceleratorBackend);
    }

    [Fact]
    public async Task A_default_harness_sends_all_ten_machine_facts_null()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.Os);
        Assert.Null(beat.Arch);
        Assert.Null(beat.AgentVersion);
        Assert.Null(beat.Container);
        Assert.Null(beat.Username);
        Assert.Null(beat.ProcessStartedAt);
        Assert.Null(beat.Image);
        Assert.Null(beat.AcceleratorMemoryBytes);
        Assert.Null(beat.AcceleratorDeviceCount);
        Assert.Null(beat.AcceleratorBackend);
    }

    // ---- The heartbeat says whether this runner signs ----

    [Fact]
    public async Task A_loop_beat_carries_what_the_start_up_check_found()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Fails, "gpg failed to sign the data") };
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default);

        Assert.NotEmpty(Beats(h));
        var first = Beats(h)[0];
        Assert.Equal(RunnerSigning.Fails, first.Signing);
        Assert.Equal("gpg failed to sign the data", first.SigningWhy);
    }

    [Theory]
    [InlineData(Signing.Works, "works")]
    [InlineData(Signing.Off, "off")]
    public async Task A_loop_beat_carries_the_good_readings_with_no_reason(Signing found, string word)
    {
        using var h = new Harness { CanSign = new SigningCheck(found) };
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default);

        var first = Beats(h)[0];
        Assert.Equal(word, first.Signing);
        Assert.Null(first.SigningWhy);
    }

    [Fact]
    public async Task A_once_beat_carries_no_signing_so_it_cannot_overwrite_the_loops()
    {
        using var h = new Harness { CanSign = new SigningCheck(Signing.Fails, "locked") };
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(RunnerKinds.Once, beat.Kind);
        Assert.Null(beat.Signing);
        Assert.Null(beat.SigningWhy);
    }

    [Fact]
    public async Task A_loop_beat_carries_the_tallys_runs_and_spend_and_this_machine()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Restarts = 1, Runs = 3, Spent = 1.25m });
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 4, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "4"], default));

        var first = Beats(h)[0];
        Assert.Equal(3, first.Runs);
        Assert.Equal(1.25m, first.Spent);
        Assert.Equal(Checkout.Host(), first.Host);
    }

    [Fact]
    public async Task The_loop_has_the_adapter_re_read_its_list_before_each_beat()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        var adapter = new FakeAdapter();
        var runtime = h.Runtime with { Adapter = adapter };
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.True(adapter.Refreshed >= 2);
    }

    // ---- The loop pulls what the board asks it to hold (HA-2427) ----

    private const string HeldModel = "qwen3-coder:30b";

    private static void Holding(Harness h, int? maxRuns = 1) =>
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, maxRuns, null, null, Hold: [HeldModel]));

    [Fact]
    public async Task The_loop_pulls_a_held_model_the_adapter_lacks_and_says_pulling_on_its_beat()
    {
        using var h = new Harness();
        OneTicket(h);
        var adapter = new FakeAdapter { Models = [] };
        Holding(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime with { Adapter = adapter }).RunAsync(["--max-runs", "1"], default));

        Assert.Equal([HeldModel], adapter.Pulled);
        var beats = Beats(h);
        var at = beats.ToList().FindIndex(b => b.Line == $"pulling {HeldModel}");
        Assert.True(at >= 0, "a beat said what it was pulling");
        Assert.True(beats[at].Pulling);

        // After the pull the list was read again, and a beat with `pulling` cleared carries it.
        var after = beats.Skip(at + 1).First(b => b.Pulling is not true);
        Assert.Contains(HeldModel, after.Models!);
        Assert.True(adapter.Refreshed >= 2);
        Assert.False(beats[^1].Pulling);
        Assert.Contains(h.Say.Said, l => l.Contains($"pulling {HeldModel}", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l == $"hatch: pulled {HeldModel}");
    }

    [Fact]
    public async Task A_failed_pull_is_said_with_its_reason_and_not_asked_again_inside_the_hour()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        var adapter = new FakeAdapter { Models = [], PullFailure = "pull model manifest: file does not exist" };
        Holding(h, maxRuns: null);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand((h.Supervised with { Clock = clock }) with { Adapter = adapter }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1),
            () => Beats(h).Any(b => b.Line!.Contains("pulling " + HeldModel + " failed: pull model manifest", StringComparison.Ordinal)),
            "a beat that carries the reason");
        Assert.Contains(h.Say.Complained, l => l.Contains("pull model manifest: file does not exist", StringComparison.Ordinal));
        Assert.StartsWith($"pulling {HeldModel} failed: pull model manifest: file does not exist - trying again after ",
            Beats(h).Last(b => b.Line!.Contains("failed", StringComparison.Ordinal)).Line);

        // A few more passes inside the hour pull nothing.
        var beatsSoFar = Beats(h).Count;
        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1), () => Beats(h).Count >= beatsSoFar + 3, "three more beats");
        Assert.Single(adapter.Pulled);

        // Past the hour it asks again.
        clock.Advance(TimeSpan.FromHours(1));
        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1), () => adapter.Pulled.Count >= 2, "a second ask");

        cts.Cancel();
        await running;
        Assert.Equal([HeldModel, HeldModel], adapter.Pulled.Take(2));
    }

    [Fact]
    public async Task A_pull_that_outlasts_the_interval_beats_again_with_pulling_set()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        var gate = new TaskCompletionSource();
        var adapter = new FakeAdapter { Models = [], PullGate = gate.Task };
        Holding(h, maxRuns: null);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand((h.Supervised with { Clock = clock }) with { Adapter = adapter }).RunAsync(
            ["--interval", "5", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(5),
            () => Beats(h).Count(b => b.Pulling is true) >= 2, "two beats while the pull is open");
        Assert.Single(adapter.Pulled);
        Assert.All(Beats(h).Where(b => b.Pulling is true), b => Assert.Equal($"pulling {HeldModel}", b.Line));

        gate.SetResult();
        await DriveUntilAsync(clock, TimeSpan.FromSeconds(5), () => Beats(h).Any(b => b.Pulling is false) && adapter.Refreshed >= 2, "the beat that clears it");

        cts.Cancel();
        await running;
    }

    // ---- A model that does not fit is refused (HA-2417) ----

    private const string Spilling = "qwen3-coder:30b";

    private static string RefusedRoute(Harness h) =>
        $"/api/runners/{Uri.EscapeDataString(h.Runtime.RunnerName)}/refused-models";

    /// <summary>One pass whose ticket ran <c>opus</c>, which the adapter says spilled as <see cref="Spilling"/> where <paramref name="spills"/>.</summary>
    private static async Task<(Harness H, FakeAdapter Adapter)> OnePassThatSpilled(bool spills, IReadOnlyList<string>? held = null)
    {
        var h = new Harness();
        OneTicket(h);
        var adapter = new FakeAdapter();
        if (spills) adapter.Spills["opus"] = Spilling;
        if (held is not null) h.Runtime.Board.Refused = held;
        h.Wire.Json("PUT", RefusedRoute(h), RunnersCommandTests.ARunner(refusedModels: [.. held ?? [], Spilling]));
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime with { Adapter = adapter }).RunAsync(["--max-runs", "2"], default));
        return (h, adapter);
    }

    [Fact]
    public async Task A_model_that_fit_writes_nothing_and_leaves_the_line_alone()
    {
        var (h, adapter) = await OnePassThatSpilled(spills: false);
        using var _ = h;

        Assert.Equal(["opus"], adapter.Asked.Distinct());
        Assert.Empty(h.Wire.To("PUT", RefusedRoute(h)));
        Assert.All(Beats(h), b => Assert.DoesNotContain("did not fit", b.Line ?? "", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("did not fit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_model_that_spilled_is_refused_merged_with_the_list_held_and_the_line_says_so()
    {
        var (h, _) = await OnePassThatSpilled(spills: true, held: ["fable"]);
        using var _ = h;

        var put = Assert.Single(h.Wire.To("PUT", RefusedRoute(h))).Read<RunnerRefusedModelsWriteRequest>();
        Assert.Equal(["fable", Spilling], put.Models);
        Assert.Equal(["fable", Spilling], h.Runtime.Board.Refused);
        Assert.Contains(h.Say.Complained, l => l == $"hatch: {Spilling} did not fit on the accelerator - refusing it from now on");

        // Our own write is not the board's: Fold has nothing to announce.
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("the board set refuses", StringComparison.Ordinal));

        // The next beat, and every one after, still says why.
        Assert.StartsWith($"{Spilling} did not fit on the accelerator - refused", Beats(h)[^1].Line);
    }

    [Fact]
    public async Task A_model_already_refused_is_not_written_again()
    {
        var (h, _) = await OnePassThatSpilled(spills: true, held: [Spilling]);
        using var _ = h;

        Assert.Empty(h.Wire.To("PUT", RefusedRoute(h)));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("did not fit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_model_no_longer_loaded_is_not_judged_and_writes_nothing()
    {
        // The adapter answers null for a model it cannot find loaded, as it does for one that fit.
        var (h, adapter) = await OnePassThatSpilled(spills: false);
        using var _ = h;

        Assert.NotEmpty(adapter.Asked);
        Assert.Empty(h.Wire.To("PUT", RefusedRoute(h)));
    }

    [Fact]
    public async Task A_refused_write_is_said_and_does_not_fail_the_pass()
    {
        using var h = new Harness();
        OneTicket(h);
        var adapter = new FakeAdapter();
        adapter.Spills["opus"] = Spilling;
        h.Wire.Reply("PUT", RefusedRoute(h), HttpStatusCode.Forbidden, "\"not a route a key may take\"");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime with { Adapter = adapter }).RunAsync(["--max-runs", "1"], default));

        Assert.Single(h.Wire.To("PUT", RefusedRoute(h)));
        Assert.Contains(h.Say.Complained, l => l.Contains("refusing it failed", StringComparison.Ordinal));
        Assert.Empty(h.Runtime.Board.Refused);
        Assert.All(Beats(h), b => Assert.DoesNotContain("did not fit", b.Line ?? "", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_model_the_adapter_already_has_pulls_nothing()
    {
        using var h = new Harness();
        OneTicket(h);
        var adapter = new FakeAdapter { Models = [HeldModel] };
        Holding(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime with { Adapter = adapter }).RunAsync(["--max-runs", "1"], default));

        Assert.Empty(adapter.Pulled);
        Assert.All(Beats(h), b => Assert.NotEqual(true, b.Pulling));
    }

    [Fact]
    public async Task A_paused_runner_pulls_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        var adapter = new FakeAdapter { Models = [] };
        h.Wire.Json("POST", Beat, new RunnerInstructionDto(RunnerStates.Paused, null, null, null, null, Hold: [HeldModel]));

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand((h.Supervised with { Clock = clock }) with { Adapter = adapter }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1), () => Beats(h).Count >= 3, "a few passes of a paused runner");
        cts.Cancel();
        await running;

        Assert.Empty(adapter.Pulled);
    }

    [Fact]
    public async Task A_once_run_pulls_nothing()
    {
        using var h = new Harness();
        OneTicket(h);
        var adapter = new FakeAdapter { Models = [] };
        Holding(h);

        await new GoToWorkCommand(h.Runtime with { Adapter = adapter }).RunAsync(["--once"], default);

        Assert.Empty(adapter.Pulled);
    }

    [Fact]
    public async Task A_once_beat_carries_this_machine_but_not_runs_or_spend()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h));
        Assert.Equal(Checkout.Host(), beat.Host);
        Assert.Null(beat.Runs);
        Assert.Null(beat.Spent);
    }

    [Fact]
    public async Task The_heartbeat_carries_standing()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.True(beat.Standing);
    }

    [Fact]
    public async Task The_heartbeat_carries_this_runners_build_identity()
    {
        using var h = new Harness();
        OneTicket(h);
        var builtAt = DateTimeOffset.Parse("2026-01-02T03:04:05Z");
        var runtime = h.Runtime with
        {
            CliRevision = new FakeCliRevision("b465267d5809bc0c672d250a1e7cc81b8714ed92", 4127, builtAt),
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal("b465267d5809bc0c672d250a1e7cc81b8714ed92", beat.Revision);
        Assert.Equal(4127, beat.Sequence);
        Assert.Equal(builtAt, beat.BuiltAt);
    }

    [Fact]
    public async Task An_unstamped_build_reports_dev_on_the_heartbeat()
    {
        using var h = new Harness();
        OneTicket(h);
        var runtime = h.Runtime with { CliRevision = new FakeCliRevision() };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal("dev", beat.Revision);
        Assert.Equal(0, beat.Sequence);
    }

    [Fact]
    public async Task Inside_a_checkout_of_its_own_source_the_heartbeat_carries_the_newest_commit_touching_it()
    {
        using var h = new Harness();
        OneTicket(h);
        Directory.CreateDirectory(Path.Combine(h.Runtime.Root, "src", "Hatch.Cli"));
        h.SourceRevision.Info = new SourceRevisionInfo("b465267d5809bc0c672d250a1e7cc81b8714ed92", 4127);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal("b465267d5809bc0c672d250a1e7cc81b8714ed92", beat.SourceRevision);
        Assert.Equal(4127, beat.SourceSequence);
    }

    [Fact]
    public async Task Outside_a_checkout_of_its_own_source_the_heartbeat_sends_neither_field()
    {
        using var h = new Harness();
        OneTicket(h);
        h.SourceRevision.Info = new SourceRevisionInfo("b465267d5809bc0c672d250a1e7cc81b8714ed92", 4127);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.SourceRevision);
        Assert.Null(beat.SourceSequence);
    }

    [Fact]
    public async Task Under_a_launcher_every_heartbeat_carries_its_version()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime with { Launcher = Launched(3) }).RunAsync(["--once"], default);

        var beats = h.Wire.Calls
            .Where(c => c.Path == "/api/runners/sessions")
            .Select(c => c.Read<RunnerHeartbeatRequest>())
            .ToList();
        Assert.NotEmpty(beats);
        Assert.All(beats, b => Assert.Equal(3, b.LauncherVersion));
    }

    [Fact]
    public async Task With_no_launcher_the_heartbeat_sends_no_version()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.LauncherVersion);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_heartbeat_carries_no_tags_and_the_queue_read_carries_the_boards(bool tagged)
    {
        string[] tags = tagged ? ["gpu", "linux"] : [];
        using var h = new Harness(tags: tags);
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.Tags);

        var call = h.Wire.To("GET", Queue)[0];
        Assert.Contains("remote=", call.Query);
        if (tagged)
        {
            Assert.Contains("tag=gpu", call.Query);
            Assert.Contains("tag=linux", call.Query);
        }
        else
        {
            Assert.DoesNotContain("tag=", call.Query);
        }
    }

    [Fact]
    public async Task The_queue_and_work_reads_carry_the_models_this_runner_offers_and_its_agent()
    {
        using var h = new Harness(models: ["haiku", "sonnet"]);
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var reads = h.Wire.To("GET", Queue).Concat(h.Wire.To("GET", "/api/work/AER-1")).ToList();
        Assert.Contains(reads, r => r.Path == "/api/work/AER-1");
        foreach (var read in reads)
        {
            Assert.Contains("model=haiku", read.Query);
            Assert.Contains("model=sonnet", read.Query);
            Assert.Contains("agent=claude", read.Query);
            Assert.DoesNotContain("model=opus", read.Query);
        }
    }

    [Fact]
    public async Task The_queue_and_work_reads_carry_one_has_per_entry_this_runner_has()
    {
        using var h = new Harness(has: ["dotnet@10.0.100", "pwsh"]);
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var reads = h.Wire.To("GET", Queue).Concat(h.Wire.To("GET", "/api/work/AER-1")).ToList();
        Assert.Contains(reads, r => r.Path == "/api/work/AER-1");
        foreach (var read in reads)
        {
            Assert.Contains("has=dotnet%4010.0.100", read.Query);
            Assert.Contains("has=pwsh", read.Query);
            Assert.Equal(2, read.Query.Split('&').Count(p => p.StartsWith("has=", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task With_nothing_this_runner_has_the_reads_carry_no_has()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.All(h.Wire.To("GET", Queue), c => Assert.DoesNotContain("has=", c.Query));
    }

    [Fact]
    public async Task The_named_work_read_declares_the_specification_and_the_queue_read_does_not()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.All(h.Wire.To("GET", Queue), c => Assert.DoesNotContain("specification=", c.Query));
        Assert.All(h.Wire.To("GET", "/api/work/AER-1"), c => Assert.Contains("specification=true", c.Query));
    }

    [Fact]
    public async Task With_no_models_given_the_reads_carry_everything_the_agent_offers()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var query = h.Wire.To("GET", Queue)[0].Query;
        foreach (var alias in ModelFamilies.Aliases) Assert.Contains($"model={alias}", query);
        Assert.Contains("agent=claude", query);
    }

    [Fact]
    public async Task A_model_narrowed_mid_run_drops_off_the_next_read()
    {
        // Not through a pass: the loop loads its carried narrowing at start,
        // which is none here, so a model narrowed beforehand is cleared.
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());

        await h.Board.QueueAsync([], null, 0, default);
        h.Runtime.Narrowing.Narrow("opus", null, DateTimeOffset.UtcNow);
        await h.Board.QueueAsync([], null, 0, default);

        var reads = h.Wire.To("GET", Queue);
        Assert.Contains("model=opus", reads[0].Query);
        Assert.DoesNotContain("model=opus", reads[1].Query);
        Assert.Contains("model=sonnet", reads[1].Query);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_heartbeat_carries_has(bool has)
    {
        string[] dependencies = has ? ["dotnet@10.0.100", "pwsh"] : [];
        using var h = new Harness();
        var runtime = h.Runtime with { Has = dependencies };
        OneTicket(h);

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.NotNull(beat.Has);
        Assert.Equal(dependencies, beat.Has);
    }

    /// <summary>
    /// One pass of a loop that is not <c>--once</c>, answered with <paramref name="told"/>
    /// - the only shape in which a heartbeat answer is applied back. MaxRuns
    /// echoes the flag so the answer ends the loop and says no <c>--max-runs</c>.
    /// </summary>
    private static async Task<Harness> OnePassTold(string[] started, IReadOnlyList<string>? told)
    {
        var h = new Harness(tags: started);
        OneTicket(h);
        h.Wire.Json("POST", "/api/runners/sessions",
            new RunnerInstructionDto("running", null, 1, null, null, Tags: told));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default));
        return h;
    }

    /// <summary>
    /// One pass of a loop started with <paramref name="started"/>, answered with
    /// the token bounds <paramref name="maxTokens"/> and <paramref name="maxTokensPerHour"/>.
    /// </summary>
    private static async Task<Harness> OnePassTokensTold(string[] started, long? maxTokens, long? maxTokensPerHour)
    {
        var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat,
            new RunnerInstructionDto("running", null, 1, null, null, MaxTokens: maxTokens, MaxTokensPerHour: maxTokensPerHour));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1", .. started], default));
        return h;
    }

    [Fact]
    public async Task The_board_setting_a_token_cap_the_loop_started_without_says_so()
    {
        using var h = await OnePassTokensTold([], 2_000_000, null);

        Assert.Single(h.Say.Said, l => l == "hatch: the board set --max-tokens 2M");
    }

    [Fact]
    public async Task The_board_clearing_the_token_cap_says_off()
    {
        using var h = await OnePassTokensTold(["--max-tokens", "2M"], null, null);

        Assert.Single(h.Say.Said, l => l == "hatch: the board set --max-tokens off");
    }

    [Fact]
    public async Task The_board_setting_an_hourly_token_cap_the_loop_started_without_says_so()
    {
        using var h = await OnePassTokensTold([], null, 200_000);

        Assert.Single(h.Say.Said, l => l == "hatch: the board set --max-tokens-per-hour 200k");
    }

    [Fact]
    public async Task The_board_clearing_the_hourly_token_cap_says_off()
    {
        using var h = await OnePassTokensTold(["--max-tokens-per-hour", "200k"], null, null);

        Assert.Single(h.Say.Said, l => l == "hatch: the board set --max-tokens-per-hour off");
    }

    [Fact]
    public async Task Token_bounds_the_board_answers_with_as_the_loop_has_them_say_nothing()
    {
        using var h = await OnePassTokensTold(["--max-tokens", "2M", "--max-tokens-per-hour", "200k"], 2_000_000, 200_000);

        Assert.DoesNotContain(h.Say.Said, l => l.StartsWith("hatch: the board set", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_token_cap_the_board_lowers_below_what_the_night_has_used_stops_that_same_pass()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Tokens = 1_200_000, Restarts = 1 });
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, null, null, null, MaxTokens: 1_000_000));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-tokens", "5M"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l == "hatch: the board set --max-tokens 1M");
        Assert.Contains(h.Say.Said, l => l.Contains("--max-tokens 1M reached at 1.2M", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_board_s_tags_replace_the_loops_own_and_the_next_read_carries_them()
    {
        using var h = await OnePassTold([], ["gpu"]);

        Assert.All(h.Wire.To("GET", Queue), c => Assert.Contains("tag=gpu", c.Query));
        Assert.Single(h.Say.Said, l => l == "hatch: the board set --tag gpu");
        Assert.Equal(new[] { "gpu" }, h.Runtime.Board.Tags);
    }

    [Fact]
    public async Task The_board_clearing_the_tags_clears_the_next_read()
    {
        using var h = await OnePassTold(["gpu"], []);

        Assert.All(h.Wire.To("GET", Queue), c => Assert.DoesNotContain("tag=", c.Query));
        Assert.Single(h.Say.Said, l => l == "hatch: the board set --tag off");
        Assert.Empty(h.Runtime.Board.Tags);
    }

    [Fact]
    public async Task An_older_hatch_that_answers_no_tags_leaves_them_alone()
    {
        using var h = await OnePassTold(["linux"], null);

        Assert.All(h.Wire.To("GET", Queue), c => Assert.Contains("tag=linux", c.Query));
        Assert.Equal(new[] { "linux" }, h.Runtime.Board.Tags);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("--tag", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_board_whose_tags_match_the_loops_says_nothing()
    {
        using var h = await OnePassTold(["gpu"], ["gpu"]);

        Assert.All(h.Wire.To("GET", Queue), c => Assert.Contains("tag=gpu", c.Query));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("--tag", StringComparison.Ordinal));
    }

    /// <summary>
    /// One pass answered with <paramref name="told"/> refused models, the
    /// loop having started holding <paramref name="started"/> - the same
    /// shape <see cref="OnePassTold"/> uses for tags.
    /// </summary>
    private static async Task<Harness> OnePassToldRefused(IReadOnlyList<string> started, IReadOnlyList<string>? told)
    {
        var h = new Harness();
        h.Runtime.Board.Refused = started;
        OneTicket(h);
        h.Wire.Json("POST", "/api/runners/sessions",
            new RunnerInstructionDto("running", null, 1, null, null, RefusedModels: told));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default));
        return h;
    }

    [Fact]
    public async Task The_board_setting_a_refused_model_the_loop_started_without_says_so()
    {
        using var h = await OnePassToldRefused([], ["fable"]);

        Assert.Single(h.Say.Said, l => l == "hatch: the board set refuses fable");
        Assert.Equal(new[] { "fable" }, h.Runtime.Board.Refused);
    }

    [Fact]
    public async Task The_board_clearing_the_refused_models_says_none()
    {
        using var h = await OnePassToldRefused(["fable"], []);

        Assert.Single(h.Say.Said, l => l == "hatch: the board set refuses none");
        Assert.Empty(h.Runtime.Board.Refused);
    }

    [Fact]
    public async Task An_older_hatch_that_answers_no_refused_models_leaves_them_alone()
    {
        using var h = await OnePassToldRefused(["fable"], null);

        Assert.Equal(new[] { "fable" }, h.Runtime.Board.Refused);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("refuses", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_board_whose_refused_models_match_the_loops_says_nothing()
    {
        using var h = await OnePassToldRefused(["fable"], ["fable"]);

        Assert.DoesNotContain(h.Say.Said, l => l.Contains("refuses", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_heartbeat_and_the_queue_read_carry_the_dangerous_refusal(bool refuses)
    {
        using var h = new Harness(refusesDangerous: refuses);
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(refuses, beat.RefusesDangerous);

        var call = h.Wire.To("GET", Queue)[0];
        Assert.Contains("remote=", call.Query);
        if (refuses) Assert.Contains("dangerous=false", call.Query);
        else Assert.DoesNotContain("dangerous=", call.Query);
    }

    // ---- --project: the projects a runner is bound to ----

    private static RunnerHeartbeatRequest OnlyBeat(Harness h) =>
        h.Wire.To("POST", Beat).Single().Read<RunnerHeartbeatRequest>();

    [Fact]
    public async Task Project_flags_ride_the_heartbeat_and_the_queue_read_upper_cased()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(
            ["--once", "--project", "FIL", "--project", "aer", "--project", "fil"], default));

        Assert.Equal(new[] { "FIL", "AER" }, OnlyBeat(h).Projects);
        var query = h.Wire.To("GET", Queue)[0].Query;
        Assert.Contains("project=FIL", query);
        Assert.Contains("project=AER", query);
    }

    [Fact]
    public async Task No_project_flag_sends_an_empty_list_and_reads_with_none()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(OnlyBeat(h).Projects);
        Assert.DoesNotContain("project=", h.Wire.To("GET", Queue)[0].Query);
    }

    [Theory]
    [InlineData("fil1x9z")]
    [InlineData("")]
    [InlineData("1AB")]
    public async Task A_malformed_project_is_refused_before_anything_is_sent(string bad)
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--project", bad], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("names a project, like AER", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_project_flag_with_no_value_is_refused()
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--project"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("--project takes a project key", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_project_flag_survives_the_board_being_rebuilt_for_a_repo_override()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        var tree = Tree(h, "bound", "https://example.test/bound.git");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(
            ["--once", "--repo", tree, "--project", "FIL"], default));

        Assert.Contains("project=FIL", h.Wire.To("GET", Queue)[0].Query);
        var beat = h.Wire.Calls.Single(c => c.Method == "POST" && c.Path == "/api/runners/sessions");
        Assert.Equal(new[] { "FIL" }, beat.Read<RunnerHeartbeatRequest>().Projects);
    }

    [Fact]
    public async Task Dangerous_and_project_are_never_moved_by_the_answer()
    {
        using var h = new Harness(refusesDangerous: true);
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(
            ["--max-runs", "2", "--project", "FIL"], default));

        Assert.True(h.Runtime.Board.RefusesDangerous);
        Assert.Equal(new[] { "FIL" }, h.Runtime.Board.Projects);

        var reads = h.Wire.To("GET", Queue);
        Assert.True(reads.Count >= 2);
        Assert.All(reads, c => Assert.Contains("dangerous=false", c.Query));
        Assert.All(reads, c => Assert.Contains("project=FIL", c.Query));

        var beats = Beats(h);
        Assert.True(beats.Count >= 2);
        Assert.All(beats, b => Assert.True(b.RefusesDangerous));
        Assert.All(beats, b => Assert.Equal(new[] { "FIL" }, b.Projects));

        Assert.DoesNotContain(h.Say.Said, l => l.Contains("--dangerous", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("--project", StringComparison.Ordinal));
    }

    // ---- A fresh loop says so on its first answered beat ----

    private static IReadOnlyList<RunnerHeartbeatRequest> Beats(Harness h) =>
        [.. h.Wire.To("POST", Beat).Select(c => c.Read<RunnerHeartbeatRequest>())];

    [Fact]
    public async Task A_loop_with_no_carried_state_sends_fresh_on_its_first_beat_with_its_bounds()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, 20m, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-spend", "20", "--max-runs", "1"], default));

        var first = Beats(h)[0];
        Assert.True(first.Fresh);
        Assert.Equal(20m, first.MaxSpend);
        Assert.Equal(1, first.MaxRuns);
        Assert.DoesNotContain(h.Say.Said, l => l.StartsWith("hatch: the board set", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_loop_restarted_with_carried_state_never_sends_fresh()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Restarts = 1 });
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1"], default));

        Assert.NotEmpty(Beats(h));
        Assert.All(Beats(h), b => Assert.NotEqual(true, b.Fresh));
    }

    [Fact]
    public async Task A_model_narrowed_for_the_run_and_carried_across_a_restart_is_left_off_the_beat()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Restarts = 1, Narrowed = [new("opus", null)] });
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1"], default));

        Assert.NotEmpty(Beats(h));
        Assert.All(Beats(h), b => Assert.Equal(["haiku", "sonnet", "fable"], b.Models));
    }

    [Fact]
    public async Task A_fresh_start_forgets_what_was_narrowed_and_offers_every_model()
    {
        using var h = new Harness();
        OneTicket(h);
        var runtime = h.Runtime;
        runtime.Narrowing.Narrow("opus", null, DateTimeOffset.UtcNow);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1"], default));

        Assert.Contains("opus", Beats(h)[0].Models!);
    }

    [Fact]
    public async Task A_narrowing_that_ran_out_before_the_restart_is_not_carried_back_in()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Restarts = 1, Narrowed = [new("opus", DateTimeOffset.UtcNow.AddHours(-1))] });
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1"], default));

        Assert.Contains("opus", Beats(h)[0].Models!);
    }

    /// <summary>
    /// HA-1990: a session that reports <c>Unservable</c> says the terminal
    /// line once, narrows the model from that moment, and releases the claim
    /// unservable - never a stall, since <see cref="Lifecycle.LeaveAsync"/>
    /// takes the one-comment branch instead of the tidy one.
    /// </summary>
    [Fact]
    public async Task A_model_refusal_says_the_terminal_line_once_and_releases_unservable_not_stalled()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Replace("GET", "/api/work/AER-1", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                Fixtures.Work("AER-1", from: "In Review") with { Playbook = Fixtures.Playbook(model: "fable") },
                Fixtures.Json));
        var runtime = h.Runtime with { Adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised(null, null) } };
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Single(h.Say.Said, l => l == "hatch: fable is off this runner's list for the rest of this run");

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=unservable", released.Query, StringComparison.Ordinal);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/stall"));
    }

    /// <summary>
    /// HA-1990/HA-1988 end to end: once a model is narrowed, the next pass's
    /// own <see cref="Picker"/> folds a row pinned to it into the skip list
    /// rather than claiming it.
    /// </summary>
    [Fact]
    public async Task A_narrowed_model_is_skipped_by_the_pickers_own_pass()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1", model: "fable") });
        // A fresh start forgets anything narrowed before it began (as
        // A_fresh_start_forgets_what_was_narrowed_and_offers_every_model
        // proves), so the narrowing has to arrive the way a real one would -
        // carried across a restart - rather than being set directly on this
        // runtime just before the run.
        Carrying(h, new NightState { Restarts = 1, Narrowed = [new("fable", null)] });

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Said, l => l.Contains("skipped - one this agent cannot take", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("no longer offers it", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path.EndsWith("/claim", StringComparison.Ordinal));
    }

    /// <summary>
    /// <see cref="ModelNarrowing.Narrow"/>'s own "true only when changed"
    /// contract, read through the terminal: two increments refused on the
    /// same model with the same <c>Until</c> say the one line only once.
    /// </summary>
    [Fact]
    public async Task A_model_refused_twice_with_the_same_until_says_the_terminal_line_once()
    {
        using var h = new Harness();
        // No model pinned on the row itself, so narrowing after the first
        // refusal does not fold the second pass's claim into the skip list -
        // the same ticket is picked up, refused, and released unservable
        // again, and it is Narrow()'s own dedupe this test is after.
        OneTicket(h);
        h.Wire.Replace("GET", "/api/work/AER-1", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                Fixtures.Work("AER-1", from: "In Review") with { Playbook = Fixtures.Playbook(model: "fable") },
                Fixtures.Json));
        var runtime = h.Runtime with { Adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised(null, null) } };
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        // Both within the one run, so the loop's own "fresh start forgets
        // everything" reset only happens once, before the first pass.
        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Single(h.Say.Said, l => l == "hatch: fable is off this runner's list for the rest of this run");
    }

    [Fact]
    public async Task A_loop_restarted_from_a_state_file_written_before_narrowing_offers_every_model()
    {
        using var h = new Harness();
        OneTicket(h);
        File.WriteAllText(h.NightState, "{\"restarts\":1}");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1"], default));

        Assert.All(Beats(h), b => Assert.Equal(["haiku", "sonnet", "opus", "fable"], b.Models));
    }

    [Fact]
    public async Task Only_the_first_answered_beat_of_a_fresh_loop_is_fresh()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        var beats = Beats(h);
        Assert.True(beats.Count >= 2);
        Assert.True(beats[0].Fresh);
        Assert.All(beats.Skip(1), b => Assert.NotEqual(true, b.Fresh));
    }

    [Fact]
    public async Task A_once_beat_is_never_fresh()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.All(Beats(h), b => Assert.NotEqual(true, b.Fresh));
    }

    private const string StandingBy = "hatch: standing by - the board's Go to Work starts this runner";

    [Fact]
    public async Task A_standby_start_sends_standby_on_its_first_beat_only()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--standby", "--max-runs", "2"], default));

        var beats = Beats(h);
        Assert.True(beats.Count >= 2);
        Assert.True(beats[0].Fresh);
        Assert.True(beats[0].Standby);
        Assert.All(beats.Skip(1), b => Assert.Null(b.Standby));
    }

    [Fact]
    public async Task A_standby_start_says_it_is_standing_by_once()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--standby", "--max-runs", "2"], default));

        Assert.Single(h.Say.Said, l => l == StandingBy);
    }

    [Fact]
    public async Task A_restarted_standby_loop_sends_no_standby_and_says_nothing()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Restarts = 1 });
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--standby", "--max-runs", "1"], default));

        Assert.NotEmpty(Beats(h));
        Assert.All(Beats(h), b => Assert.Null(b.Standby));
        Assert.All(Beats(h), b => Assert.NotEqual(true, b.Fresh));
        Assert.DoesNotContain(h.Say.Said, l => l == StandingBy);
    }

    [Fact]
    public async Task Standby_with_once_is_refused_before_any_beat()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--standby", "--once"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("--standby", StringComparison.Ordinal) && l.Contains("--once", StringComparison.Ordinal));
        Assert.Empty(Beats(h));
    }

    [Fact]
    public async Task Without_standby_the_beat_carries_none()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default));

        Assert.NotEmpty(Beats(h));
        Assert.All(Beats(h), b => Assert.Null(b.Standby));
        Assert.DoesNotContain(h.Say.Said, l => l == StandingBy);
    }

    [Fact]
    public async Task A_standby_start_answered_paused_takes_no_ticket()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("paused", null, null, null, null));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--standby", "--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.Count("POST", Beat) > 0, "the first heartbeat");
        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("the board has this runner paused", StringComparison.Ordinal)),
            "the board's paused line");
        await Task.Delay(50);

        Assert.True(Beats(h)[0].Standby);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task The_heartbeat_carries_standing_false_when_no_checkout_is_standing()
    {
        using var h = new Harness();
        OneTicket(h);
        var path = h.Runtime.Checkouts[0].Path;
        var runtime = h.Runtime with { Checkouts = [new CheckoutEntry(path, "https://example.test/repo.git", Standing: false)] };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.False(beat.Standing);
    }

    [Fact]
    public async Task The_heartbeat_carries_the_readouts_reading()
    {
        using var h = new Harness();
        OneTicket(h);
        var readAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        h.Runtime.Readout.SetUsage([new UsageWindow("session", "Session", 0.42, null)], readAt, "stream");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(readAt, beat.UsageReadAt);
        var window = Assert.Single(beat.Usage!);
        Assert.Equal("session", window.Window);
        Assert.Equal("Session", window.Label);
        Assert.Equal(42, window.Percent);

        // HA-2561: a rate_limit_event's own reading rides the beat as "stream".
        Assert.Equal("stream", beat.UsageSource);
    }

    [Fact]
    public async Task A_loop_with_no_reading_yet_sends_none()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.Usage);
        Assert.Null(beat.UsageReadAt);
    }

    // ---- The one row that outranked the ticket about to be spawned (HA-369) ----

    /// <summary>A board with one row folded above the spawned ticket's priority, plus the clear row <see cref="OneTicket"/> wires.</summary>
    private static Guid WithRowAbove(
        Harness h, string blockedKey, string blockedSentence, string blockedPriority, string key = "AER-1")
    {
        var token = Guid.NewGuid();

        h.Wire.Json("GET", Queue, new[]
        {
            Fixtures.Row(blockedKey, blockedSentence, priority: blockedPriority),
            Fixtures.Row(key),
        });
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", $"/api/work/{key}", Fixtures.Work(key, from: "In Review"));
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());

        return token;
    }

    [Fact]
    public async Task A_row_above_the_spawned_priority_is_named_on_its_own_ungrouped_line()
    {
        using var h = new Harness();
        const string sentence = "bound to a repository, and this runner has no checkout of it";
        WithRowAbove(h, "AER-2", sentence, PriorityLevels.EmergencyName);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains($"AER-2  {sentence}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains($"1  {sentence}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_row_at_the_spawned_tickets_own_priority_still_goes_through_the_grouped_digest()
    {
        using var h = new Harness();
        const string aboveSentence = "bound to a repository, and this runner has no checkout of it";
        const string sameSentence = "AER-9 has not merged";
        WithRowAbove(h, "AER-2", aboveSentence, PriorityLevels.EmergencyName);
        h.Wire.Replace("GET", Queue, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(
            new[]
            {
                Fixtures.Row("AER-2", aboveSentence, priority: PriorityLevels.EmergencyName),
                Fixtures.Row("AER-3", sameSentence, priority: PriorityLevels.NormalName),
                Fixtures.Row("AER-1"),
            },
            Fixtures.Json));

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains($"AER-2  {aboveSentence}", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains($"1  {sameSentence}", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("folded past 2 issue(s)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_above_the_spawned_priority_prints_exactly_what_today_prints()
    {
        using var h = new Harness();
        const string sentence = "AER-2 has not merged";
        h.Wire.Json("GET", Queue, new[]
        {
            Fixtures.Row("AER-2", sentence, priority: PriorityLevels.LowName),
            Fixtures.Row("AER-1"),
        });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains($"1  {sentence}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains($"AER-2  {sentence}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_folded_above_sentence_reaches_the_next_beat_not_only_the_terminal()
    {
        using var h = new Harness();
        const string sentence = "bound to a repository, and this runner has no checkout of it";
        WithRowAbove(h, "AER-2", sentence, PriorityLevels.EmergencyName);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default);

        var beats = h.Wire.Calls
            .Where(c => c.Path == "/api/runners/sessions")
            .ToList();
        Assert.True(beats.Count >= 2, "at least two beats were sent");
        Assert.Equal($"AER-2  {sentence}", beats[1].Read<RunnerHeartbeatRequest>().Line);
    }

    // ---- The usage probe - HA-173 ----

    /// <summary>
    /// A session runner that can also answer the CLI's own <c>/usage</c> - what
    /// the sealed <see cref="FakeSessions"/> is not, since most facts in this
    /// file never ask it. Delegates every ordinary spawn to one, and mimics
    /// <see cref="ClaudeSessionRunner"/>'s own guard: once a probe is told it
    /// cost a turn, every later call is a free no-op.
    /// </summary>
    private sealed class FakeProbingSessions : ISessionRunner, IUsageProbe
    {
        public FakeSessions Inner { get; } = new();

        /// <summary>Every temp directory a probe was asked to run in, in order - so a test can assert how many times, and only that.</summary>
        public List<string> Probed { get; } = [];

        /// <summary>What the next probe answers with. Null is a probe that answered nothing.</summary>
        public Func<IReadOnlyList<string>?> Behaviour { get; set; } = () => null;

        /// <summary>Runs inside every probe before it answers - a test's way to make one take as long as a real one that hangs.</summary>
        public Action? OnProbe { get; set; }

        public string? OffReason { get; set; }

        private bool _costly;

        public Task<IReadOnlyList<string>?> ProbeAsync(string tempDirectory, CancellationToken ct)
        {
            Probed.Add(tempDirectory);
            OnProbe?.Invoke();
            if (_costly) return Task.FromResult<IReadOnlyList<string>?>(null);

            var lines = Behaviour();
            if (lines is not null && UsageReport.Turns(lines) > 0)
            {
                _costly = true;
                return Task.FromResult<IReadOnlyList<string>?>(null);
            }

            return Task.FromResult(lines);
        }

        public Task<SessionResult> RunAsync(
            SessionRequest request, Action<string>? onLine, CancellationToken ct, Action<int, DateTime>? onStarted = null) =>
            Inner.RunAsync(request, onLine, ct, onStarted);

        public Task<int> AttachAsync(SessionRequest request, CancellationToken ct) => Inner.AttachAsync(request, ct);

        public Task<TurnResult> RunTurnAsync(ConversationTurnRequest request, Action<TurnPiece> onPiece, CancellationToken ct) =>
            Inner.RunTurnAsync(request, onPiece, ct);

        public Task<TurnResult> RunPassAsync(PassRequest request, CancellationToken ct) => Inner.RunPassAsync(request, ct);

        public bool CanSpawn(out string refusal) => Inner.CanSpawn(out refusal);
    }

    [Fact]
    public async Task A_probes_reading_is_what_the_beat_carries()
    {
        using var h = new Harness();
        OneTicket(h);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 42, null)]), Fixtures.Result(turns: 0)],
        };
        var runtime = h.Runtime with { Sessions = fake };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        var window = Assert.Single(beat.Usage!);
        Assert.Equal("session", window.Window);
        Assert.Equal(42, window.Percent);
        Assert.Single(fake.Probed);

        // HA-1457: the caller says whether the probe's own answer carried a
        // session window, every time it asks.
        Assert.Contains(h.Say.Said, l => l.Contains("probe found a session window", StringComparison.Ordinal));

        // HA-2561: a /usage probe's own reading rides the beat as "probe".
        Assert.Equal("probe", beat.UsageSource);
    }

    /// <summary>
    /// HA-2561: once a probe has latched off for this CLI version, every
    /// later heartbeat's <c>usageProbeOff</c> carries the same sentence - and
    /// a CLI running a version the latch never caught clears it again, with
    /// <c>usageSource</c> still sent.
    /// </summary>
    [Fact]
    public async Task UsageProbeOff_carries_the_latched_reason_and_clears_once_the_probe_works_again()
    {
        using var h = new Harness();
        OneTicket(h);
        const string reason = "the CLI took /usage as a model turn rather than a local command";
        var fake = new FakeProbingSessions();
        var calls = 0;
        fake.Behaviour = () =>
        {
            calls++;
            if (calls > 1) fake.OffReason = null;
            return [Fixtures.UsageReport([("session", 42, null)]), Fixtures.Result(turns: 0)];
        };
        fake.OffReason = reason;
        var runtime = h.Runtime with { Sessions = fake };

        await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default);

        var beats = h.Wire.Calls
            .Where(c => c.Path == "/api/runners/sessions")
            .Select(c => c.Read<RunnerHeartbeatRequest>())
            .ToList();
        Assert.Contains(beats, b => b.UsageProbeOff == reason);

        var lastBeat = beats.Last();
        Assert.Null(lastBeat.UsageProbeOff);
        Assert.Equal("probe", lastBeat.UsageSource);
    }

    // ---- HA-1991: a spent per-model weekly window narrows that model ----

    private async Task<Harness> RunProbedAsync(
        double percent, DateTimeOffset reset, string? scopedName, string[] args)
    {
        var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));
        var fake = new FakeProbingSessions
        {
            Behaviour = () =>
                [Fixtures.UsageReport([("weekly_scoped", percent, reset.ToString("O"))], scopedName: scopedName), Fixtures.Result(turns: 0)],
        };

        await new GoToWorkCommand(h.Runtime with { Sessions = fake }).RunAsync(args, default);
        return h;
    }

    [Fact]
    public async Task A_spent_model_week_in_the_probe_is_left_off_the_beat()
    {
        using var h = await RunProbedAsync(100, DateTimeOffset.UtcNow.AddDays(2), "Opus", ["--once"]);

        Assert.Equal(["haiku", "sonnet", "fable"], Beats(h)[0].Models);
    }

    [Fact]
    public async Task A_spent_model_week_is_said_once_across_probes()
    {
        using var h = await RunProbedAsync(100, DateTimeOffset.UtcNow.AddDays(2), "Opus", ["--max-runs", "2"]);

        Assert.Single(h.Say.Said, l => l.Contains("opus is off this runner's list until", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_model_week_under_the_limit_leaves_the_model_on_the_beat()
    {
        using var h = await RunProbedAsync(99, DateTimeOffset.UtcNow.AddDays(2), "Opus", ["--once"]);

        Assert.Contains("opus", Beats(h)[0].Models!);
    }

    [Fact]
    public async Task A_model_week_already_past_its_reset_leaves_the_model_on_the_beat()
    {
        using var h = await RunProbedAsync(100, DateTimeOffset.UtcNow.AddHours(-1), "Opus", ["--once"]);

        Assert.Contains("opus", Beats(h)[0].Models!);
    }

    [Fact]
    public async Task A_model_week_naming_no_tier_narrows_nothing_and_says_nothing()
    {
        using var h = await RunProbedAsync(100, DateTimeOffset.UtcNow.AddDays(2), null, ["--once"]);

        Assert.Equal(["haiku", "sonnet", "opus", "fable"], Beats(h)[0].Models);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("off this runner's list", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_probe_leaves_the_streams_reading_on_the_beat()
    {
        using var h = new Harness();
        OneTicket(h);
        var fake = new FakeProbingSessions { Behaviour = () => null };
        var runtime = h.Runtime with { Sessions = fake };
        var readAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        runtime.Readout.SetUsage([new UsageWindow("weekly", "Weekly", 0.10, null)], readAt, "probe");

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = h.Wire.Calls
            .Single(c => c.Path == "/api/runners/sessions")
            .Read<RunnerHeartbeatRequest>();
        Assert.Equal(readAt, beat.UsageReadAt);
        var window = Assert.Single(beat.Usage!);
        Assert.Equal("weekly", window.Window);
        Assert.Equal(10, window.Percent);

        // HA-1457: a probe that answered nothing says why, once, rather than
        // leaving a reader to guess from the readout alone.
        Assert.Contains(h.Say.Said, l => l.Contains("probe found no session window", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("probe returned nothing", StringComparison.Ordinal));
    }

    /// <summary>
    /// An idle loop - nothing ever claimed - probes once and then leaves the
    /// reading alone for two minutes, rather than asking again every
    /// <c>--interval</c>.
    /// </summary>
    [Fact]
    public async Task No_second_probe_inside_two_minutes_on_an_idle_loop()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 5, null)]), Fixtures.Result(turns: 0)],
        };
        var runtime = h.Runtime with { Sessions = fake };

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(2_500));
        await new GoToWorkCommand(runtime).RunAsync(["--interval", "1"], cts.Token);

        Assert.Single(fake.Probed);
    }

    /// <summary>
    /// Pinned to <see cref="GoToWorkCommand.Pass.Worked"/>: a session's own
    /// stream has just replaced the readout with whatever it carried, so the
    /// very next pass probes again however fresh the last one still is.
    /// </summary>
    [Fact]
    public async Task A_probe_runs_after_every_increment_however_recent_the_last_one()
    {
        using var h = new Harness();
        OneTicket(h);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 5, null)]), Fixtures.Result(turns: 0)],
        };
        var runtime = h.Runtime with { Sessions = fake };

        await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default);

        // Two increments run, plus the top of the iteration that then finds
        // --max-runs satisfied and stops before claiming a third - the probe
        // runs before that discovery, not after it.
        Assert.Equal(3, fake.Probed.Count);
    }

    /// <summary>
    /// HA-2605: an increment that itself hits a usage limit sets
    /// <c>ExhaustedUntil</c> in the same pass that returns
    /// <see cref="GoToWorkCommand.Pass.Worked"/>. The reprobe that pass would
    /// otherwise force must not run - a reading taken at the very instant of
    /// the hit is the account's own telemetry still catching up, not evidence
    /// of room, and a forced probe answering under full utilisation would
    /// clear the wait it had just set, letting the very next pass claim the
    /// same ticket again.
    /// </summary>
    [Fact]
    public async Task A_pass_that_hits_a_usage_limit_does_not_force_the_reprobe_that_follows_it()
    {
        using var h = new Harness();
        OneTicket(h);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 30, null)]), Fixtures.Result(turns: 0)],
        };
        var adapter = new FakeAdapter { Limit = new UsageLimit.Recognised(DateTimeOffset.UtcNow.AddHours(1), true, "session") };
        var runtime = h.Runtime with { Sessions = fake, Adapter = adapter };

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(2_500));
        await new GoToWorkCommand(runtime).RunAsync(["--interval", "1"], cts.Token);

        // Claimed once, not re-claimed: the wait the increment set stood
        // through the iterations after it, rather than being cleared by a
        // reprobe racing the hit it would otherwise be trusted to arbitrate.
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
    }

    /// <summary>
    /// HA-1588: the idle pass is not the only thing that asks. A session that
    /// is running re-probes on the same <see cref="UsageReport.ProbeMaxAge"/>
    /// clock, so the readout the claim heartbeat carries does not age while the
    /// stream is silent - and the reading lands in the readout.
    /// </summary>
    [Fact]
    public async Task A_running_session_is_probed_again_every_probe_max_age()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        using var interrupting = new CancellationTokenSource();
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 61, null)]), Fixtures.Result(turns: 0)],
        };
        fake.Inner.Behaviour = FakeSessions.UntilStopped();
        var runtime = h.Runtime with { Sessions = fake, Clock = clock };

        var running = new GoToWorkCommand(runtime).RunAsync([], interrupting.Token);
        await fake.Inner.StartedWithin();

        // The one probe taken at the top of the pass, before the claim.
        Assert.Single(fake.Probed);

        clock.Advance(UsageReport.ProbeMaxAge + TimeSpan.FromSeconds(1));
        await Harness.Eventually(() => fake.Probed.Count >= 2, "a probe while the session runs");

        var snapshot = runtime.Readout.Snapshot();
        Assert.Equal(clock.GetUtcNow(), snapshot.UsageReadAt);
        Assert.Equal(0.61, Assert.Single(snapshot.UsageWindows).Utilization, 2);

        await interrupting.CancelAsync();
        await running;
    }

    /// <summary>
    /// What a nap is made of: a loop with nothing on the board, a clock the
    /// test drives, and a probe whose answer it chooses.
    /// </summary>
    private sealed class Nap : IDisposable
    {
        public Harness H { get; } = new();
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        public FakeProbingSessions Fake { get; }
        public CancellationTokenSource Interrupting { get; } = new();
        public Task<int> Running { get; }
        public DateTimeOffset Start { get; }

        public Nap(Func<IReadOnlyList<string>?> behaviour, int interval = 600)
        {
            H.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
            H.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
            Fake = new FakeProbingSessions { Behaviour = behaviour };
            Start = Clock.GetUtcNow();

            var runtime = H.Runtime with { Sessions = Fake, Clock = Clock };
            Running = new GoToWorkCommand(runtime).RunAsync(
                ["--interval", interval.ToString(CultureInfo.InvariantCulture)], Interrupting.Token);
        }

        public IReadOnlyList<RunnerHeartbeatRequest> Beats() => H.Wire.Calls
            .Where(c => c.Path == "/api/runners/sessions")
            .Select(c => c.Read<RunnerHeartbeatRequest>())
            .ToList();

        /// <summary>
        /// Five seconds at a time - the nap's own slice - until the condition
        /// holds, so a step that outruns the nap delays a probe rather than
        /// losing it. Answers how long the clock was driven for.
        /// </summary>
        public async Task<TimeSpan> DriveUntilAsync(Func<bool> until, string what)
        {
            var from = Clock.GetUtcNow();
            for (var i = 0; !until(); i++)
            {
                Assert.True(i < 60, $"the clock was driven five minutes and {what} did not happen");
                Clock.Advance(TimeSpan.FromSeconds(5));
                await Task.Delay(10);
            }
            return Clock.GetUtcNow() - from;
        }

        public async Task SettleAsync()
        {
            await Harness.Eventually(() => H.Wire.Calls.Any(c => c.Path == "/api/runners/sessions"), "the pass's own beat");
            await Task.Delay(50);
        }

        public void Dispose()
        {
            Interrupting.Cancel();
            try { Running.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            Interrupting.Dispose();
            H.Dispose();
        }
    }

    /// <summary>
    /// HA-2537: with --interval 600 the loop naps ten minutes, and the nap is
    /// not a plain sleep. The probe keeps its own two-minute clock through it,
    /// and each answer is beaten at once, so the board's reading never ages
    /// past what it trusts - without ending the nap or starting a pass.
    /// </summary>
    [Fact]
    public async Task A_napping_loop_probes_every_probe_max_age_and_beats_each_answer()
    {
        using var nap = new Nap(() => [Fixtures.UsageReport([("session", 61, null)]), Fixtures.Result(turns: 0)]);
        await nap.SettleAsync();

        // The pass's own probe and beat, before the nap.
        Assert.Single(nap.Fake.Probed);
        Assert.Single(nap.Beats());

        for (var round = 1; round <= 4; round++)
        {
            var driven = await nap.DriveUntilAsync(
                () => nap.Fake.Probed.Count == round + 1, $"probe {round + 1}");
            Assert.InRange(driven, UsageReport.ProbeMaxAge - TimeSpan.FromSeconds(10), UsageReport.ProbeMaxAge + TimeSpan.FromSeconds(30));

            // The answer goes out at once. Beats on the loop's own thirty-second clock
            // may come between probes, so it is the beat carrying this reading that is waited for.
            await Harness.Eventually(() => nap.Beats()[^1].UsageReadAt == nap.Clock.GetUtcNow(), $"a beat after probe {round + 1}");
            var beat = nap.Beats()[^1];
            Assert.Equal(61, Assert.Single(beat.Usage!).Percent);
        }

        // No pass started: the nap was never ended, so the board was not read again.
        Assert.Equal(1, nap.H.Wire.Count("GET", Queue));
    }

    [Fact]
    public async Task A_nap_under_the_probe_clock_asks_for_nothing_beyond_the_passes_own()
    {
        using var nap = new Nap(() => [Fixtures.UsageReport([("session", 61, null)]), Fixtures.Result(turns: 0)]);
        await nap.SettleAsync();

        for (var i = 0; i < 18; i++)
        {
            nap.Clock.Advance(TimeSpan.FromSeconds(5));
            await Task.Delay(10);
        }
        await Task.Delay(50);

        Assert.Single(nap.Fake.Probed);

        // Ninety seconds of nap beat on the loop's own clock, and none of those beats
        // carries a reading the pass's own probe did not take.
        var beats = nap.Beats();
        Assert.True(beats.Count > 1, "a nap that long beats on its own clock");
        Assert.All(beats, b => Assert.Equal(nap.Start, b.UsageReadAt));
    }

    [Fact]
    public async Task A_probe_that_answers_nothing_during_a_nap_still_beats_and_reads_nothing_new()
    {
        using var nap = new Nap(() => null);
        await nap.SettleAsync();

        await nap.DriveUntilAsync(() => nap.Fake.Probed.Count >= 3, "two probes in the nap");
        await Task.Delay(50);

        // A probe that answers nothing is no reason to stop beating - HA-3477 - and
        // none of the beats carries a reading.
        var beats = nap.Beats();
        Assert.True(beats.Count > 1, "a nap beats on its own clock whatever its probe answers");
        Assert.All(beats, b =>
        {
            Assert.Null(b.Usage);
            Assert.Null(b.UsageReadAt);
        });
    }

    [Fact]
    public async Task A_latched_off_probe_does_nothing_new_during_a_nap()
    {
        using var nap = new Nap(() => [Fixtures.UsageReport([("session", 99, null)]), Fixtures.Result(turns: 1)]);
        await nap.SettleAsync();

        // The one probe that cost a turn latched the guard: every later one answers nothing.
        await nap.DriveUntilAsync(() => nap.Fake.Probed.Count >= 3, "two probes in the nap");
        await Task.Delay(50);

        Assert.All(nap.Beats(), b => Assert.Null(b.UsageReadAt));
        Assert.Empty(nap.H.Runtime.Readout.Snapshot().UsageWindows);
    }

    /// <summary>
    /// The guard belongs to the runner, not the loop: the loop keeps checking
    /// in every pass it is due, but a probe that has already cost a turn once
    /// answers nothing for the rest of the process, never handing the loop a
    /// reading again.
    /// </summary>
    [Fact]
    public async Task A_probe_that_cost_a_turn_is_never_asked_again()
    {
        using var h = new Harness();
        OneTicket(h);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 99, null)]), Fixtures.Result(turns: 1)],
        };
        var runtime = h.Runtime with { Sessions = fake };

        await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default);

        Assert.Equal(3, fake.Probed.Count);
        Assert.Empty(runtime.Readout.Snapshot().UsageWindows);
    }

    /// <summary>
    /// The same path "the workspace could not be reset" takes: nothing was
    /// spawned, so this ends the night without counting toward the
    /// three-failures tally - the sentence printed is the server's own, not
    /// "three increments in a row failed".
    /// </summary>
    [Fact]
    public async Task A_400_on_the_pick_ends_the_run_and_claims_nothing()
    {
        using var h = new Harness();
        h.Wire.Reply("GET", Queue, HttpStatusCode.BadRequest,
            "\"this key belongs to nobody, so it has no tickets of its own\"");

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--mine"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.Calls.Where(c => c.Path.EndsWith("/claim", StringComparison.Ordinal)));
        Assert.Contains(h.Say.Said, l => l.Contains("this key belongs to nobody", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("three increments in a row failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_busy_board_waits_rather_than_ending_and_does_not_read_like_an_empty_one()
    {
        using var h = new Harness();
        var rows = Enumerable.Range(1, 5).Select(n => Fixtures.Row($"AER-{n}")).ToArray();

        h.Wire.Json("GET", Queue, rows);
        foreach (var row in rows)
            h.Wire.Reply("POST", $"/api/issues/{row.Issue.Key}/claim", HttpStatusCode.Conflict,
                Held("other:/tree"));

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains("being worked by another runner", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("other:/tree", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("nothing on the board", StringComparison.Ordinal));

        // Nothing was spawned, and the tree was never touched for a pass that
        // had nothing to do.
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Workspace.Prepared);
        Assert.Contains(h.Say.Said, l => l.Contains("--once, and the pass is done", StringComparison.Ordinal));
    }

    /// <summary>Claude's family and one more, so a row can be pinned to an agent the runner is not.</summary>
    private static readonly ModelFamilies TwoAgents = new([
        ModelFamilies.Default.Rows[0], new ModelFamily("fake-agent", "^fake-[a-z0-9-]+$", "fake-1")]);

    [Fact]
    public async Task A_board_whose_only_clear_row_is_pinned_to_another_agent_waits_and_says_why()
    {
        using var h = new Harness();
        var runtime = h.Runtime with { Families = TwoAgents };

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1", model: "fake-1") });

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains("skipped - one this agent cannot take", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains(
            "AER-1  pinned to fake-1, a fake-agent model - this runner's agent is claude", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path.EndsWith("/claim", StringComparison.Ordinal));
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Workspace.Prepared);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("nothing on the board", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("--once, and the pass is done", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_claimed_row_behind_a_skipped_one_prints_what_it_skipped_on_the_way()
    {
        using var h = new Harness();
        var runtime = h.Runtime with { Families = TwoAgents };
        OneTicket(h, "AER-2");
        h.Wire.Replace("GET", Queue, HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(
            new[] { Fixtures.Row("AER-1", model: "fake-1"), Fixtures.Row("AER-2") },
            Fixtures.Json));

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains(
            "hatch:   skipped  AER-1  pinned to", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_empty_board_reads_like_an_empty_board()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains("nothing on the board is an agent's to move", StringComparison.Ordinal));

        // `--once` is one pass and out, so it does not promise to ask again.
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("waiting, and asking again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_board_saving_usage_reads_as_saving_usage()
    {
        using var h = new Harness();
        const string sentence = "saving usage: 84% of the session window used, past the 80% heavy rows wait under";
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1", sentence, blockedKind: BlockedKinds.Usage) });
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains($"hatch: {sentence}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("nothing on the board is an agent's to move", StringComparison.Ordinal));
        Assert.Equal(sentence, h.Runtime.Readout.Snapshot().Idle!.Line);
    }

    [Fact]
    public async Task A_row_with_the_words_but_not_the_kind_still_reads_as_nothing_to_move()
    {
        using var h = new Harness();
        const string sentence = "saving usage: 84% of the session window used, past the 80% heavy rows wait under";
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1", sentence, blockedKind: BlockedKinds.Other) });
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains("nothing on the board is an agent's to move", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.StartsWith($"hatch: {sentence}", StringComparison.Ordinal));
        Assert.Equal("nothing on the board is an agent's to move", h.Runtime.Readout.Snapshot().Idle!.Line);
    }

    [Fact]
    public async Task Rows_folded_for_their_tag_are_grouped_and_counted_on_the_servers_sentence()
    {
        using var h = new Harness();
        const string sentence = "AER-7 is worked only by a runner advertising macos and xcode - this runner advertises linux";
        h.Wire.Json("GET", Queue, new[]
        {
            Fixtures.Row("AER-7", sentence),
            Fixtures.Row("AER-8", sentence),
            Fixtures.Row("AER-9", "AER-7 has not merged"),
        });
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Contains(h.Say.Said, l => l.Contains("3 issue(s) were on the dispatcher's path", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains($"2  {sentence}", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("1  AER-7 has not merged", StringComparison.Ordinal));
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_night_with_no_CLI_to_spawn_ends_before_it_reads_the_board()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Sessions.Missing = "hatch: no claude CLI on PATH.";

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("no claude CLI on PATH", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("there is no claude CLI to spawn", StringComparison.Ordinal));
        Assert.Empty(h.Sessions.Spawned);

        // Nothing was read and nothing was claimed: the question is asked before
        // the board, because a night that cannot spend should not take a ticket
        // off it to find that out. The merge train starts before this check and
        // is no exception to it - merging an approved pull request needs no
        // Claude CLI - so its own independent read of review is not this
        // invariant's concern, and neither is the start's one read of the
        // projects, which asks whether signing could ever let it work any.
        Assert.Empty(h.Wire.Calls.Where(c => c.Path != Review && c.Path != "/api/me" && c.Path != "/api/projects"));
    }

    /// <summary>The StopWhy sentence names whichever agent was asked for, not always claude.</summary>
    [Fact]
    public async Task A_night_with_no_grok_CLI_to_spawn_names_grok_rather_than_claude()
    {
        using var h = new Harness();
        OneTicket(h);
        var missing = Path.Combine(h.Temp, "nowhere", "grok");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { GrokBin = missing } };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once", "--agent", "grok"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains($"HATCH_GROK_BIN is not there: {missing}", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("there is no grok CLI to spawn", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Path != Review && c.Path != "/api/me" && c.Path != "/api/projects"));
    }

    /// <summary>Ollama spawns through the codex binary, so a missing one refuses the same way codex itself does.</summary>
    [Fact]
    public async Task A_night_with_no_ollama_CLI_to_spawn_names_ollama_rather_than_claude()
    {
        using var h = new Harness();
        OneTicket(h);
        var missing = Path.Combine(h.Temp, "nowhere", "codex");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { CodexBin = missing } };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once", "--agent", "ollama"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains($"HATCH_CODEX_BIN is not there: {missing}", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("there is no ollama CLI to spawn", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Path != Review && c.Path != "/api/me" && c.Path != "/api/projects"));
    }

    [Fact]
    public async Task An_interrupt_gives_the_ticket_back_and_still_prints_the_tally()
    {
        using var h = new Harness();
        OneTicket(h);
        using var interrupting = new CancellationTokenSource();

        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        var running = new GoToWorkCommand(h.Runtime).RunAsync([], interrupting.Token);
        await h.Sessions.StartedWithin();
        await interrupting.CancelAsync();
        await running;

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("increment(s) in", StringComparison.Ordinal));
    }

    // ---- A pass that fails lets its ticket go and the night goes on (HA-115) ----

    [Fact]
    public async Task A_tree_that_cannot_be_prepared_lets_the_ticket_go_and_the_loop_takes_the_next_one()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");

        // Both clear at first. The board would not really offer AER-1 straight
        // back the moment its claim was released, so the swap below - made the
        // instant the first reset falls over - stands in for that: what matters
        // to this test is what the loop does next, not how the board gets there.
        h.Wire.Replace(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1"), Fixtures.Row("AER-2") }, Fixtures.Json));
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        // Only the first reset throws - a git command that failed outright,
        // rather than the ordinary Reset.Never a bad tree answers with.
        var thrown = false;
        h.Workspace.Watching = () =>
        {
            if (!thrown)
            {
                thrown = true;
                h.Workspace.PrepareThrows = new InvalidOperationException("git blew up");
                h.Wire.Replace(
                    "GET", Queue, HttpStatusCode.OK,
                    System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-2") }, Fixtures.Json));
            }
            else h.Workspace.PrepareThrows = null;
        };

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-2/claim"));
        Assert.Single(h.Sessions.Spawned);

        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("git blew up", comment.Body);
        Assert.Contains(h.Say.Complained, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("git blew up", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_session_runner_that_throws_lets_the_ticket_go_and_puts_the_tree_back_on_the_trunk()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        h.Sessions.Behaviour = (_, _, _) => throw new InvalidOperationException("the CLI fell over");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));

        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("the CLI fell over", comment.Body);

        // Back on the trunk - the same door a lost lease leaves through.
        Assert.Contains($"return {h.Root}", h.Workspace.Calls);
    }

    [Fact]
    public async Task Three_failed_passes_in_a_row_end_the_night_the_same_way_three_failed_sessions_do()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());
        h.Sessions.Behaviour = (_, _, _) => throw new InvalidOperationException("the CLI fell over");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("three increments in a row failed", StringComparison.Ordinal));
        Assert.Equal(3, h.Wire.To("DELETE", "/api/issues/AER-1/claim").Count);
        Assert.Equal(3, h.Wire.To("POST", "/api/issues/AER-1/comments").Count);
    }

    // ---- More than one checkout in play ----

    private static (CheckoutEntry Primary, CheckoutEntry Other, WorkRepositoryDto[] Repositories) TwoCheckouts(Harness h)
    {
        var other = Path.Combine(h.Temp, "other");
        Directory.CreateDirectory(other);

        var primary = h.Runtime.Checkouts[0];
        var entry = new CheckoutEntry(other, "https://example.test/other.git", Standing: false);

        var repos = new[]
        {
            Fixtures.Repository(primary.Remote!, primary: true, matchedRemote: primary.Remote),
            Fixtures.Repository(entry.Remote!, matchedRemote: entry.Remote),
        };

        return (primary, entry, repos);
    }

    [Fact]
    public async Task Two_checkouts_reset_in_order_before_one_spawn()
    {
        using var h = new Harness();
        var (primary, other, repos) = TwoCheckouts(h);
        var runtime = h.Runtime with { Checkouts = [primary, other] };

        var token = Guid.NewGuid();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review", repositories: repos));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Equal([primary.Path, other.Path], h.Workspace.Prepared);
        var spawned = Assert.Single(h.Sessions.Spawned);
        Assert.Equal(primary.Path, spawned.Root);
        Assert.Equal([other.Path], spawned.AddDirs);
    }

    [Fact]
    public async Task Never_on_the_second_checkout_ends_the_increment_with_nothing_spawned()
    {
        using var h = new Harness();
        var (primary, other, repos) = TwoCheckouts(h);
        var runtime = h.Runtime with { Checkouts = [primary, other] };
        h.Workspace.AnswerFor[other.Path] = Reset.Never;

        var token = Guid.NewGuid();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(token));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: repos));

        Assert.Equal(1, await new GoToWorkCommand(runtime).RunAsync([], default));

        Assert.Equal([primary.Path, other.Path], h.Workspace.Prepared);
        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("the workspace could not be reset", StringComparison.Ordinal));
    }

    // ---- --repo: checkouts a person names, rather than the one standing in ----

    private static string Tree(Harness h, string name, string origin)
    {
        var path = Path.Combine(h.Temp, name);
        Directory.CreateDirectory(path);
        Git(path, "init", "--quiet");
        Git(path, "remote", "add", "origin", origin);
        return path;
    }

    private static void Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        process.WaitForExit();
    }

    [Fact]
    public async Task Repo_twice_serves_three_checkouts_with_the_standing_one_first_and_declares_three_remotes()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        // The standing checkout's origin is re-read from git, same as every
        // other checkout's - Harness's own bare .git directory has none set,
        // so this test gives it the remote it already claims to have.
        Git(h.Root, "init", "--quiet");
        Git(h.Root, "remote", "add", "origin", h.Runtime.Checkouts[0].Remote!);

        var b = Tree(h, "b", "https://example.test/b.git");
        var c = Tree(h, "c", "https://example.test/c.git");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--repo", b, "--repo", c], default));

        var call = Assert.Single(h.Wire.To("GET", Queue));
        Assert.Contains($"remote={Uri.EscapeDataString(h.Runtime.Checkouts[0].Remote!)}", call.Query);
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/b.git")}", call.Query);
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/c.git")}", call.Query);
        Assert.Contains("standing=true", call.Query);
    }

    /// <summary>
    /// The runner is its key's and <c>--repo</c> does not choose another: the
    /// beat goes out for the checkout the override named, over the same key.
    /// </summary>
    [Fact]
    public async Task A_repo_override_beats_for_the_new_checkout()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        var tree = Tree(h, "overridden", "https://example.test/overridden.git");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--repo", tree], default));

        var beat = h.Wire.Calls
            .Where(c => c.Method == "POST" && c.Path == "/api/runners/sessions")
            .Select(c => c.Read<RunnerHeartbeatRequest>())
            .First();
        Assert.Equal(Checkout.Where(Checkout.Host(), h.Root), beat.Where);
    }

    [Fact]
    public async Task A_loop_with_no_checkout_beats_for_the_workspace_it_serves()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        var workspace = Path.Combine(h.Temp, "empty-workspace");
        Directory.CreateDirectory(workspace);
        var runtime = h.Runtime with { Checkouts = [] };

        Assert.Equal(
            0, await new GoToWorkCommand(runtime).RunAsync(["--once", "--workspace", workspace], default));

        var beat = h.Wire.Calls
            .Where(c => c.Method == "POST" && c.Path == "/api/runners/sessions")
            .Select(c => c.Read<RunnerHeartbeatRequest>())
            .First();
        Assert.Equal(Checkout.Where(Checkout.Host(), workspace), beat.Where);
    }

    [Fact]
    public async Task Two_members_over_two_workspaces_beat_apart_and_a_second_over_the_same_one_is_refused()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        var a = Path.Combine(h.Temp, "member-2");
        var b = Path.Combine(h.Temp, "member-3");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        var none = h.Runtime with { Checkouts = [] };

        Assert.Equal(0, await new GoToWorkCommand(none).RunAsync(["--once", "--workspace", a], default));
        Assert.Equal(0, await new GoToWorkCommand(none).RunAsync(["--once", "--workspace", b], default));

        var wheres = h.Wire.Calls
            .Where(c => c.Method == "POST" && c.Path == "/api/runners/sessions")
            .Select(c => c.Read<RunnerHeartbeatRequest>().Where)
            .Distinct()
            .ToList();
        Assert.Equal(2, wheres.Count);
        Assert.NotEqual(WorkspaceLock.PathFor(a, h.Temp), WorkspaceLock.PathFor(b, h.Temp));

        // A second member over a workspace the first still holds is refused.
        using var held = WorkspaceLock.Take(a, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(1, await new GoToWorkCommand(none).RunAsync(["--once", "--workspace", a], default));

        Assert.Contains(h.Say.Complained, l => l.Contains(a, StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains(Environment.ProcessId.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Repo_given_on_the_command_line_ignores_whatever_HATCH_REPOS_produced()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var fromSettings = new CheckoutEntry(
            Path.Combine(h.Temp, "from-settings"), "https://example.test/from-settings.git", Standing: false);
        var runtime = h.Runtime with { Checkouts = [h.Runtime.Checkouts[0], fromSettings] };

        var fromFlag = Tree(h, "from-flag", "https://example.test/from-flag.git");

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once", "--repo", fromFlag], default));

        var call = Assert.Single(h.Wire.To("GET", Queue));
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/from-flag.git")}", call.Query);
        Assert.DoesNotContain("from-settings.git", call.Query);
    }

    [SkippableFact]
    public async Task Two_spellings_of_one_repo_path_is_one_checkout_and_one_lock()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var tree = Tree(h, "Named", "https://example.test/named.git");
        var lowered = Path.Combine(h.Temp, "named");
        Skip.IfNot(Directory.Exists(lowered), "this filesystem is case-sensitive, so there is one spelling");

        // If the two spellings were taken as two checkouts, the second
        // LoopLock.Take would refuse itself - the pid file the first left
        // behind is this same process's.
        Assert.Equal(
            0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--repo", tree, "--repo", lowered], default));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("already running", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_lock_held_on_the_second_named_checkout_refuses_naming_it_and_releases_the_first()
    {
        using var h = new Harness();
        var other = Tree(h, "other", "https://example.test/other.git");

        using var held = LoopLock.Take(other, h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--repo", other], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("already running in", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains(other, StringComparison.Ordinal));

        // The standing checkout's lock - taken first - was released rather
        // than left behind: a second loop can take it.
        using var retaken = LoopLock.Take(h.Root, h.Temp, out var refusal);
        Assert.NotNull(retaken);
        Assert.Equal("", refusal);

        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));
    }

    [Fact]
    public async Task A_missing_repo_path_refuses_before_any_lock_and_before_any_claim()
    {
        using var h = new Harness();
        var missing = Path.Combine(h.Temp, "does-not-exist");

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--repo", missing], default));

        Assert.Contains(h.Say.Complained, l => l.Contains(missing, StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));

        using var takeable = LoopLock.Take(h.Root, h.Temp, out var refusal);
        Assert.NotNull(takeable);
        Assert.Equal("", refusal);
    }

    [Fact]
    public async Task An_unknown_agent_refuses_before_any_lock_and_before_any_claim()
    {
        using var h = new Harness();
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Agent = "nope" } };

        Assert.Equal(1, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("nope", StringComparison.Ordinal) && l.Contains("claude", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));
    }

    [Fact]
    public async Task Started_outside_a_checkout_with_repo_is_named_after_the_first_and_sends_no_standing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var elsewhere = Tree(h, "elsewhere", "https://example.test/elsewhere.git");
        var runtime = h.Runtime with { Checkouts = [] };
        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once", "--repo", elsewhere], default));

        Assert.Contains(h.Wire.Calls, c => c.Path == "/api/runners/sessions");

        var call = Assert.Single(h.Wire.To("GET", Queue));
        Assert.DoesNotContain("standing=true", call.Query);
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/elsewhere.git")}", call.Query);
    }

    [Fact]
    public async Task A_second_loop_in_this_checkout_is_refused_and_the_first_keeps_its_lock()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        using var held = LoopLock.Take(h.Root, h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("already running in", StringComparison.Ordinal));

        // Nothing was read and nothing was spawned: the refusal is before the
        // board, because a loop that cannot run should not be asking.
        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));
    }

    [Fact]
    public async Task Two_loops_in_two_checkouts_both_get_going()
    {
        using var first = new Harness();
        using var second = new Harness();

        foreach (var h in (Harness[])[first, second])
        {
            h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
            h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        }

        Assert.Equal(0, await new GoToWorkCommand(first.Runtime).RunAsync(["--once"], default));
        Assert.Equal(0, await new GoToWorkCommand(second.Runtime).RunAsync(["--once"], default));

        Assert.DoesNotContain(first.Say.Complained, l => l.Contains("already running", StringComparison.Ordinal));
        Assert.DoesNotContain(second.Say.Complained, l => l.Contains("already running", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_loop_carries_no_flag_of_its_own_across_a_night()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // `work --model` is one operator's opinion about one increment; what the
        // loop carries is the playbook's, which already has the ticket's own
        // overrides folded into it.
        var spawned = Assert.Single(h.Sessions.Spawned);
        Assert.Equal("opus", spawned.Model);
        Assert.Equal("high", spawned.Effort);
        Assert.Equal(h.Root, spawned.Root);
    }

    [Fact]
    public async Task It_takes_where_to_look_or_a_ticket_and_a_ticket_is_never_the_answer()
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["AER-1"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("does not take a ticket", StringComparison.Ordinal));

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["AER-1", "--under", "AER-9"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("not both", StringComparison.Ordinal));

        // Zero is refused rather than clamped: it reads as "as fast as possible"
        // and means a board asked the same question thousands of times a minute.
        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "0"], default));
        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--until", "tea time"], default));

        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));
    }

    [Fact]
    public async Task A_stop_file_that_is_already_there_is_refused_rather_than_read_as_an_empty_board()
    {
        using var h = new Harness();
        var stop = Path.Combine(h.Temp, "stop");
        File.WriteAllText(stop, "");

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--stop-file", stop], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("already exists", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Max_runs_bounds_the_night()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default);

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.Equal(2, h.Wire.To("DELETE", "/api/issues/AER-1/claim").Count);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-runs 2 reached", StringComparison.Ordinal));
    }

    // ---- The keyboard (HA-132) ----

    [Fact]
    public async Task A_keyboard_stop_pressed_during_the_first_ticket_ends_the_night_before_a_second_is_claimed()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");

        // No real keyboard in a test: the same press a KeyReader would make,
        // called directly once the first ticket is claimed (Prepare() runs
        // after the claim and before the spawn) and before the loop asks
        // the board again.
        h.Workspace.Watching = () => h.Runtime.Controls.Press('s');

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync([], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("keyboard", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("--stop-file", StringComparison.Ordinal));
    }

    // ---- The keyboard: p, k and ? (HA-133) ----

    [Fact]
    public async Task A_keyboard_pause_claims_nothing_and_resumes_before_the_interval_elapses()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        var runtime = h.Runtime with { Clock = clock };

        // Pressed before the loop's first beat - exactly the keyboard's own
        // read, not the board's.
        runtime.Controls.Press('p');

        var running = new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1", "--interval", "3600"], default);

        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("paused from the keyboard", StringComparison.Ordinal)),
            "the paused line");
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));

        // A second press resumes it, and the nap wakes on the very next slice
        // rather than waiting out the rest of the hour-long interval.
        runtime.Controls.Press('p');
        clock.Advance(TimeSpan.FromSeconds(5));

        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task N_ends_the_idle_nap_at_once_and_the_next_pass_claims_without_the_clock_moving()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        var runtime = h.Runtime with { Clock = clock };

        // The first pass finds nothing, so the loop settles into its idle nap.
        h.Wire.Replace("GET", Queue, HttpStatusCode.OK, "[]");

        var running = new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1", "--interval", "3600"], default);

        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("waiting, and asking again", StringComparison.Ordinal)),
            "the idle line");

        h.Wire.Replace(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1") }, Fixtures.Json));

        // An n before the nap begins is a no-op, so pressing until the claim
        // lands cannot race the moment the nap says it is napping. The clock
        // never moves: only n can have ended the hour.
        await Harness.Eventually(
            () =>
            {
                runtime.Controls.Press('n');
                return h.Wire.To("POST", "/api/issues/AER-1/claim").Count > 0;
            },
            "the claim after n");

        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task N_does_not_end_a_keyboard_pause()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
        var runtime = h.Runtime with { Clock = clock };

        runtime.Controls.Press('p');

        var running = new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1", "--interval", "3600"], default);

        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("paused from the keyboard", StringComparison.Ordinal)),
            "the paused line");

        for (var i = 0; i < 3; i++)
        {
            runtime.Controls.Press('n');
            await Task.Delay(20);
        }

        // A paused loop never runs a pass, so the queue is never read.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Empty(h.Wire.To("GET", Queue));

        runtime.Controls.Press('p');
        clock.Advance(TimeSpan.FromSeconds(5));

        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_board_pause_outranks_a_local_resume_and_the_idle_line_still_names_the_board()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", "/api/runners/sessions", new RunnerInstructionDto("paused", null, null, null, null));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(
            () => h.Wire.Count("POST", "/api/runners/sessions") > 0, "the first heartbeat");
        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("the board has this runner paused", StringComparison.Ordinal)),
            "the board's own paused line");

        // A local p cannot read as having un-paused a board-paused runner.
        h.Runtime.Controls.Press('p');
        await Task.Delay(50);

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("the board has this runner paused", StringComparison.Ordinal));

        cts.Cancel();
        await running;
    }

    // ---- HA-1359: an order, read once from the heartbeat and acted on between increments ----

    private const string Beat = "/api/runners/sessions";

    /// <summary>
    /// The board answering a heartbeat with an order, <paramref name="times"/> beats in a row, and then
    /// with the same state and no order - which is what the real server does, since it clears an order
    /// in the beat that reads it. Registered in that order because the wire matches rules first-added-first.
    /// </summary>
    private static void Ordering(
        Harness h, string state, RunnerOrderDto order, int? maxRuns = null, int times = 1, long? maxTokensPerHour = null)
    {
        for (var i = 0; i < times; i++)
            h.Wire.Once("POST", Beat, HttpStatusCode.OK,
                System.Text.Json.JsonSerializer.Serialize(
                    new RunnerInstructionDto(state, null, maxRuns, null, null, Order: order, MaxTokensPerHour: maxTokensPerHour), Fixtures.Json));

        h.Wire.Json("POST", Beat, new RunnerInstructionDto(state, null, maxRuns, null, null, MaxTokensPerHour: maxTokensPerHour));
    }

    private static string[] Claims(Harness h) =>
        h.Wire.Calls
            .Where(c => c.Method == "POST" && c.Path.EndsWith("/claim", StringComparison.Ordinal))
            .Select(c => c.Path)
            .ToArray();

    [Fact]
    public async Task A_paused_loop_given_a_work_order_works_that_ticket_once_and_reads_paused_again()
    {
        using var h = new Harness();
        OneTicket(h, "AER-2");
        Ordering(h, "paused", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(
            () => h.Wire.Count("DELETE", "/api/issues/AER-2/claim") == 1, "the ordered ticket's claim let go");
        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("the board has this runner paused", StringComparison.Ordinal)),
            "the paused line, on the beat after the order");

        cts.Cancel();
        await running;

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Single(h.Sessions.Spawned);

        // The queue is never walked for a named ticket.
        Assert.Empty(h.Wire.To("GET", Queue));
    }

    [Fact]
    public async Task A_running_loop_takes_the_ordered_ticket_ahead_of_the_queues_first_clear_row()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        Ordering(h, "running", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"), maxRuns: 2);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        // The ordered increment is the first of the two the cap allows, and
        // the queue's own pick is the second.
        Assert.Equal(new[] { "/api/issues/AER-2/claim", "/api/issues/AER-1/claim" }, Claims(h));
        Assert.Equal(2, h.Sessions.Spawned.Count);
    }

    [Fact]
    public async Task A_pass_order_on_a_paused_loop_runs_one_ordinary_pass_and_pauses_again()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        Ordering(h, "paused", new RunnerOrderDto(RunnerOrderKinds.Pass, null, "Nathan"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(
            () => h.Wire.Count("DELETE", "/api/issues/AER-1/claim") == 1, "the ordinary pass's claim let go");
        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("the board has this runner paused", StringComparison.Ordinal)),
            "the paused line, on the beat after the pass");

        cts.Cancel();
        await running;

        // One ordinary pass: the queue read once, the row it offered claimed once.
        Assert.Equal(1, h.Wire.Count("GET", Queue));
        Assert.Equal(new[] { "/api/issues/AER-1/claim" }, Claims(h));
        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_work_order_the_dispatcher_folds_is_spent_with_the_folds_own_sentence_and_runs_nothing()
    {
        using var h = new Harness();
        var fold = Held("other:/tree").Trim('"');
        h.Wire.Json("GET", "/api/work/AER-2", Fixtures.Work("AER-2", blocked: fold));
        Ordering(h, "paused", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.Count("POST", Beat) >= 2, "the beat after the order");
        cts.Cancel();
        await running;

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains($"AER-2 - {fold}", StringComparison.Ordinal));
        Assert.Equal($"AER-2 - {fold}", h.Wire.To("POST", Beat)[1].Read<RunnerHeartbeatRequest>().Line);
    }

    [Fact]
    public async Task An_ordered_increment_counts_toward_the_three_failures_stop_like_any_other()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        h.Wire.Json("POST", "/api/issues/AER-2/comments", Fixtures.Comment());
        h.Sessions.Behaviour = (_, _, _) => throw new InvalidOperationException("the CLI fell over");
        Ordering(h, "running", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"), times: 3);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("three increments in a row failed", StringComparison.Ordinal));
        Assert.Equal(3, h.Wire.To("DELETE", "/api/issues/AER-2/claim").Count);

        // The stop is asked before the queue's own pick, so the board's first row was never taken.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task Once_never_reads_an_order()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        Ordering(h, "running", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"), maxTokensPerHour: 200_000);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Equal(new[] { "/api/issues/AER-1/claim" }, Claims(h));
    }

    [Fact]
    public async Task A_loop_out_of_usage_spends_an_order_with_a_sentence_and_claims_nothing()
    {
        using var h = new Harness();
        OneTicket(h, "AER-2");
        Carrying(h, new NightState { ExhaustedUntil = DateTimeOffset.UtcNow.AddDays(1) });
        Ordering(h, "running", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"), maxTokensPerHour: 200_000);

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("order spent - out of Claude usage until", StringComparison.Ordinal)),
            "the sentence the order was spent with");

        cts.Cancel();
        await running;

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Empty(h.Sessions.Spawned);
    }

    // ---- HA-2289: two unstarted runs in a row pause the runner ----

    /// <summary>The wires an unstarted increment writes to: the comment it leaves and the stall it declines.</summary>
    private static void UnstartedWires(Harness h, string key = "AER-1")
    {
        h.Wire.Json("POST", $"/api/issues/{key}/comments",
            new CommentDto(1, "hatch", "…", "comment", null, null, DateTimeOffset.UnixEpoch));
        h.Wire.Json("PUT", $"/api/issues/{key}/stall", Fixtures.Issue(key));
    }

    /// <summary>
    /// A carried night one minute into a pause, on the second rung - what the
    /// loop would have written had a restart come between a failed check and the
    /// next one.
    /// </summary>
    internal static NightState PausedAt(DateTimeOffset start) => new()
    {
        UnstartedStreak = 2,
        UnstartedRuns = 2,
        AgentDownUntil = start.AddMinutes(1),
        AgentDownKind = Tally.NotStarting,
        AgentDownLine = "boom",
        AgentDownStep = 1,
        AgentDownSince = start,
    };

    private static bool IsCheck(SessionRequest request) => request.Prompt == AgentCheck.Prompt;

    /// <summary>Steps a fake clock until <paramref name="until"/> holds - a small step, so a five-minute pause is not crossed by accident.</summary>
    private static async Task DriveUntilAsync(FakeTimeProvider clock, TimeSpan step, Func<bool> until, string what, int withinMs = 10_000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!until())
        {
            Assert.True(watch.ElapsedMilliseconds < withinMs, $"waited {withinMs}ms for {what}, and it did not happen");
            clock.Advance(step);
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task Two_unstarted_runs_leave_the_loop_waiting_and_claiming_nothing_with_the_check_time_on_the_terminal()
    {
        using var h = new Harness();
        OneTicket(h);
        UnstartedWires(h);
        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(0, "", Stderr: ["boom"]));

        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromMilliseconds(100),
            () => h.Say.Said.Any(l => l.Contains("claiming nothing until a check session starts", StringComparison.Ordinal)),
            "the sentence the pause is said with");

        var claimed = Claims(h).Length;
        clock.Advance(TimeSpan.FromMinutes(2));
        await Task.Delay(50);

        cts.Cancel();
        await running;

        // Two runs, then nothing: neither a third claim nor a check before the wait is over.
        Assert.Equal(2, claimed);
        Assert.Equal(2, Claims(h).Length);
        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.DoesNotContain(h.Sessions.Spawned, IsCheck);
        Assert.Contains(h.Say.Said, l => l == "hatch: the agent is not starting - the CLI said \"boom\"");
        Assert.Contains(h.Say.Said, l => l.Contains("claiming nothing until a check session starts - checking again at ", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.StartsWith("hatch: 2 run(s) never started their agent; paused ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_carried_pause_that_is_due_checks_once_and_the_next_pass_claims_when_the_agent_starts()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, PausedAt(start));

        var normal = h.Sessions.Behaviour;
        h.Sessions.Behaviour = (request, onLine, ct) =>
            IsCheck(request) ? Task.FromResult(new SessionResult(0, Fixtures.Result())) : normal(request, onLine, ct);

        var clock = new FakeTimeProvider(start);
        var run = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--max-runs", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(1));

        Assert.Equal(0, await run);

        // The check first, and it claimed nothing; then the one ordinary run.
        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.True(IsCheck(h.Sessions.Spawned[0]));
        Assert.False(IsCheck(h.Sessions.Spawned[1]));
        Assert.Single(Claims(h));
        Assert.Equal("haiku", h.Sessions.Spawned[0].Model);

        // The beat at the top of the pass that runs the check still carries
        // the carried pause; the first beat after AgentUp clears it at once.
        var beats = Beats(h);
        Assert.True(beats[0].AgentDown);
        Assert.Equal(PausedAt(start).AgentDownUntil, beats[0].AgentDownUntil);
        Assert.Equal(Tally.NotStarting, beats[0].AgentDownKind);
        Assert.Equal("boom", beats[0].AgentDownLine);
        Assert.False(beats[^1].AgentDown);

        var said = h.Say.Said.ToList();
        Assert.Contains(said, l => l.StartsWith("hatch: checking whether the agent starts", StringComparison.Ordinal));
        Assert.Contains(said, l => l.StartsWith("hatch:   the check cost $", StringComparison.Ordinal));
        Assert.Contains("hatch: the agent starts again - taking tickets", said);
    }

    [Fact]
    public async Task A_once_beat_sends_no_exhausted_fact_even_with_a_carried_wait()
    {
        using var h = new Harness();
        OneTicket(h);
        var now = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = now.AddHours(3), ExhaustedAt = now, ExhaustedReported = true });

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // HA-3477: absent, not false and not the date - the board treats a false as the
        // account being back, and a once beat shares the loop's own row name, so it
        // must neither clear the loop's wait nor speak for it.
        var beats = Beats(h);
        Assert.NotEmpty(beats);
        Assert.All(beats, b =>
        {
            Assert.Null(b.Exhausted);
            Assert.Null(b.ExhaustedUntil);
        });
    }

    [Fact]
    public async Task A_once_beat_sends_no_agent_down_fact_even_with_a_carried_pause()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, PausedAt(DateTimeOffset.UtcNow));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        // Absent, not false - a once beat shares the loop's own row name and
        // must never clear the loop's own pause out from under it.
        Assert.All(Beats(h), b => Assert.Null(b.AgentDown));
    }

    [Fact]
    public async Task A_check_that_keeps_failing_is_repeated_at_fifteen_minutes_and_then_at_sixty()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, PausedAt(start));

        var clock = new FakeTimeProvider(start);
        var checks = new List<DateTimeOffset>();
        h.Sessions.Behaviour = (request, _, _) =>
        {
            Assert.True(IsCheck(request), "something other than the check was spawned");
            lock (checks) checks.Add(clock.GetUtcNow());
            return Task.FromResult(new SessionResult(0, "", Stderr: ["still down"]));
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromMinutes(1), () => { lock (checks) return checks.Count >= 3; }, "three checks", withinMs: 20_000);

        cts.Cancel();
        await running;

        Assert.InRange(checks[1] - checks[0], TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(17));
        Assert.InRange(checks[2] - checks[1], TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(62));
        Assert.Empty(Claims(h));
        Assert.Contains(h.Say.Said, l => l == "hatch: the agent is still not starting - the agent never started - the CLI said \"still down\"");
    }

    [Fact]
    public async Task A_loop_with_its_agent_not_starting_spends_an_order_with_a_sentence_and_claims_nothing()
    {
        using var h = new Harness();
        OneTicket(h, "AER-2");
        Carrying(h, PausedAt(DateTimeOffset.UtcNow) with { AgentDownUntil = DateTimeOffset.UtcNow.AddDays(1) });
        Ordering(h, "running", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"), maxTokensPerHour: 200_000);

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("order spent - agent not starting until", StringComparison.Ordinal)),
            "the sentence the order was spent with");

        cts.Cancel();
        await running;

        Assert.Empty(Claims(h));
        Assert.Empty(h.Sessions.Spawned);
    }

    // ---- HA-2290: a signed-out agent pauses the loop at once ----

    [Fact]
    public async Task A_signed_out_run_pauses_the_loop_at_once_with_one_run_not_two()
    {
        using var h = new Harness();
        OneTicket(h);
        UnstartedWires(h);
        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(1, "", Stderr: ["Not logged in"]));

        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromMilliseconds(100),
            () => h.Say.Said.Any(l => l.Contains("sign in on this machine", StringComparison.Ordinal)),
            "the sign-in sentence");

        var claimed = Claims(h).Length;
        clock.Advance(TimeSpan.FromMinutes(2));
        await Task.Delay(50);

        cts.Cancel();
        await running;

        // One run is enough to pause - no second one waited for, the way an
        // unstarted run's streak is.
        Assert.Equal(1, claimed);
        Assert.Equal(1, Claims(h).Length);
        Assert.Equal(1, h.Sessions.Spawned.Count);
        Assert.Contains(h.Say.Said, l => l == "hatch: the agent is signed out (Not logged in) - sign in on this machine");
        Assert.Contains(h.Say.Said, l => l.Contains("claiming nothing until a check session starts - checking again at ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_signed_out_pause_says_so_in_full_once_then_quietly_while_it_waits()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, PausedAt(start) with
        {
            AgentDownKind = Tally.SignedOut,
            AgentDownLine = "Not logged in",
            AgentDownUntil = start.AddMinutes(20),
        });

        var clock = new FakeTimeProvider(start);
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(30),
            () => h.Say.Said.Any(l => l == "hatch: the agent is signed out (Not logged in) - sign in on this machine"),
            "the in-full sign-in sentence");

        await DriveUntilAsync(clock, TimeSpan.FromMinutes(1),
            () => h.Say.Said.Any(l => l.StartsWith("hatch: still waiting on", StringComparison.Ordinal)
                && l.Contains("the agent is signed out", StringComparison.Ordinal)),
            "the quiet repeat", withinMs: 20_000);

        cts.Cancel();
        await running;

        Assert.Single(h.Say.Said, l => l == "hatch: the agent is signed out (Not logged in) - sign in on this machine");
        Assert.Empty(Claims(h));
    }

    // ---- HA-1685: over --max-tokens-per-hour the loop waits, it does not stop ----

    [Fact]
    public async Task A_loop_restarted_over_its_hourly_cap_still_waits_on_the_window_it_carried()
    {
        using var h = new Harness();
        OneTicket(h);
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        Carrying(h, new NightState { Window = [new TokenEntry(at, 200_000)] });

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised).RunAsync(
            ["--interval", "1", "--max-tokens-per-hour", "200k", "--restart-after", "0"], cts.Token);

        await Harness.Eventually(
            () => Beats(h).Count >= 2 && Beats(h)[^1].Line?.StartsWith("over 200k tokens/hour until", StringComparison.Ordinal) == true,
            "a beat saying why nothing is taken");

        cts.Cancel();
        await running;

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(Claims(h));
        Assert.Contains(h.Say.Said, l => l.Contains("this runner is over 200k tokens/hour - taking no tickets until", StringComparison.Ordinal));
        Assert.Equal(at + TimeSpan.FromHours(1), Beats(h)[^1].ThrottledUntil);
    }

    [Fact]
    public async Task A_loop_over_its_hourly_cap_spends_an_order_with_a_sentence_and_claims_nothing()
    {
        using var h = new Harness();
        OneTicket(h, "AER-2");
        Carrying(h, new NightState { Window = [new TokenEntry(DateTimeOffset.UtcNow.AddMinutes(-1), 200_000)] });
        Ordering(h, "running", new RunnerOrderDto(RunnerOrderKinds.Work, "AER-2", "Nathan"), maxTokensPerHour: 200_000);

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised).RunAsync(
            ["--interval", "3600", "--max-tokens-per-hour", "200k"], cts.Token);

        await Harness.Eventually(
            () => h.Say.Said.Any(l => l.Contains("order spent - over 200k tokens/hour until", StringComparison.Ordinal)),
            "the sentence the order was spent with");

        cts.Cancel();
        await running;

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_night_capped_by_max_tokens_stops_at_it_rather_than_waiting_out_the_hourly_cap()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState
        {
            Tokens = 5_000_000,
            Window = [new TokenEntry(DateTimeOffset.UtcNow.AddMinutes(-1), 200_000)],
        });

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(
            ["--max-tokens", "1M", "--max-tokens-per-hour", "200k"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-tokens 1M reached", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_skipped_increment_is_followed_immediately_by_the_next_queued_ticket()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");

        // Both offered at first - the same swap-the-queue technique the
        // tree-that-cannot-be-prepared test above uses, standing in for a
        // board that would not really offer AER-1 straight back once it has
        // been skipped.
        h.Wire.Replace(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1"), Fixtures.Row("AER-2") }, Fixtures.Json));

        var skippedFirst = false;
        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            if (!skippedFirst && request.Prompt.Contains("AER-1", StringComparison.Ordinal))
            {
                skippedFirst = true;
                h.Wire.Replace(
                    "GET", Queue, HttpStatusCode.OK,
                    System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-2") }, Fixtures.Json));

                // The keyboard's k, confirmed with y - the equivalent
                // injection HA-132 used for s, one key further.
                h.Runtime.Controls.Press('k');
                h.Runtime.Controls.Press('y');
            }
            else
            {
                onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            }

            return Task.FromResult(new SessionResult(0, ""));
        };

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        // Neither claim stall ended the night - the first ticket's own skip
        // is followed straight on by the second, queued ticket.
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-2/claim"));
    }

    // ---- HA-370: one queue read per increment, nothing carried from the last ----

    /// <summary>
    /// `LoopAsync` beats, polls, runs one `PassAsync` and goes straight back to
    /// the top - so nothing stands between two increments to cache a manifest
    /// across them. This is the clamp: a future change that reintroduced one
    /// would show up here as a third increment running on a second read.
    /// </summary>
    [Fact]
    public async Task Two_increments_read_the_queue_exactly_once_each()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Equal(2, h.Wire.Count("GET", Queue));
    }

    [Fact]
    public async Task A_ticket_promoted_mid_increment_is_claimed_by_the_very_next_one()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");

        // Only AER-1 on the read the first increment picks from - AER-2 does
        // not exist on the board yet, standing in for a ticket raised to the
        // top while the first increment is still running.
        h.Wire.Replace(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1") }, Fixtures.Json));

        var ran = false;
        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            if (!ran && request.Prompt.Contains("AER-1", StringComparison.Ordinal))
            {
                ran = true;

                // Promoted onto the board while AER-1's own increment is in
                // flight - the second increment's read is the first one that
                // ever offers it.
                h.Wire.Replace(
                    "GET", Queue, HttpStatusCode.OK,
                    System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-2") }, Fixtures.Json));
            }

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-2/claim"));
    }

    [Fact]
    public async Task A_pass_claims_the_first_clear_row_of_its_own_read_not_one_the_last_read_left_behind()
    {
        using var h = new Harness();
        OneTicket(h, "AER-1");
        OneTicket(h, "AER-2");
        OneTicket(h, "AER-3");

        h.Wire.Replace(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1"), Fixtures.Row("AER-2") }, Fixtures.Json));

        var ran = false;
        h.Sessions.Behaviour = (request, onLine, _) =>
        {
            if (!ran && request.Prompt.Contains("AER-1", StringComparison.Ordinal))
            {
                ran = true;

                // AER-1 is done and gone; AER-2 - second on the read just
                // spent - is first on this one, ahead of a new AER-3. A pass
                // that carried any position from the read before would walk
                // past AER-2, the row it actually owes a claim to, and reach
                // for AER-3 instead.
                h.Wire.Replace(
                    "GET", Queue, HttpStatusCode.OK,
                    System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-2"), Fixtures.Row("AER-3") }, Fixtures.Json));
            }

            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-3/claim"));
    }

    // ---- The hop ----

    [Fact]
    public async Task A_hop_spawns_nothing_and_the_loop_reads_the_board_again()
    {
        using var h = new Harness();
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true) }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        // `--once` waits for the pass that actually is one: a hop is not a
        // session, so the loop reads the board again rather than stopping on
        // it, and stops on the idle pass that follows instead.
        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Workspace.Calls);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        Assert.Equal(2, h.Wire.Count("GET", Queue));
        Assert.Single(h.Wire.To("POST", "/api/work/AER-1/hop"));
        Assert.Contains(h.Say.Said, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("express, no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_hop_declares_neither_models_nor_agent()
    {
        using var h = new Harness();
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true) }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var call = h.Wire.To("POST", "/api/work/AER-1/hop")[0];
        Assert.DoesNotContain("model=", call.Query);
        Assert.DoesNotContain("agent=", call.Query);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hop_carries_the_tags(bool tagged)
    {
        string[] tags = tagged ? ["gpu", "linux"] : [];
        using var h = new Harness(tags: tags);
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true) }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var call = h.Wire.To("POST", "/api/work/AER-1/hop")[0];
        if (tagged)
        {
            Assert.Contains("tag=gpu", call.Query);
            Assert.Contains("tag=linux", call.Query);
        }
        else
        {
            Assert.DoesNotContain("tag=", call.Query);
        }
    }

    [Fact]
    public async Task A_hop_carries_no_has()
    {
        using var h = new Harness(has: ["dotnet@10.0.100", "pwsh"]);
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true) }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Contains("has=pwsh", h.Wire.To("GET", Queue)[0].Query);
        Assert.DoesNotContain("has=", h.Wire.To("POST", "/api/work/AER-1/hop")[0].Query);
    }

    [Fact]
    public async Task The_queue_read_and_a_hop_carry_what_this_machine_signs()
    {
        using var h = new Harness();
        h.CanSign = new SigningCheck(Signing.Fails, "no secret key");
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Approve) }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.All(h.Wire.To("GET", Queue), c => Assert.Contains("signing=fails&signingWhy=no%20secret%20key", c.Query));
        Assert.Contains("signing=fails&signingWhy=no%20secret%20key", h.Wire.To("POST", "/api/work/AER-1/hop")[0].Query);
    }

    [Fact]
    public async Task A_pre_approved_hop_spawns_nothing_and_the_loop_reads_the_board_again()
    {
        using var h = new Harness();
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Approve) }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Workspace.Calls);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/work-log"));
        Assert.Equal(2, h.Wire.Count("GET", Queue));
        Assert.Single(h.Wire.To("POST", "/api/work/AER-1/hop"));
        Assert.Contains(h.Say.Said, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("pre-approved, no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_hop_under_a_running_epic_names_it()
    {
        using var h = new Harness();
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Under, hopUnder: "HA-86") }, Fixtures.Json));
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Said, l => l.Contains("AER-1", StringComparison.Ordinal) && l.Contains("under HA-86, no session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Max_runs_1_with_a_hop_then_a_session_runs_exactly_one_session()
    {
        using var h = new Harness();
        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1", hop: true) }, Fixtures.Json));
        h.Wire.Json("POST", "/api/work/AER-1/hop", Fixtures.Issue("AER-1"));
        OneTicket(h, "AER-2");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default);

        // The hop did not advance --max-runs, so the cap is spent on the one
        // pass that actually spawned something.
        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("POST", "/api/work/AER-1/hop"));
        Assert.Contains(h.Say.Said, l => l.Contains("--max-runs 1 reached", StringComparison.Ordinal));
    }

    // ---- Coming back as a newer version of itself ----

    /// <summary>The totals one incarnation left for the next.</summary>
    internal static void Carrying(Harness h, NightState state) => Assert.True(state.Write(h.NightState));

    [Fact]
    public async Task A_loop_whose_own_source_changed_at_the_reset_comes_back_as_the_new_one()
    {
        using var h = new Harness();
        OneTicket(h);

        // The change lands exactly where a real one would: inside the reset,
        // which is the moment the new source arrives on disk.
        var resets = 0;
        h.Workspace.Watching = () =>
        {
            if (++resets == 2) h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));
        };

        Assert.Equal(
            GoToWorkCommand.RestartExitCode,
            await new GoToWorkCommand(h.Supervised).RunAsync([], default));

        // Nothing was spawned on the pass that decided to restart, and the
        // ticket it had claimed went back before the process exited: a restart
        // holds no claim, or the version coming back would find its own work
        // being worked by a runner that no longer exists.
        Assert.Single(h.Sessions.Spawned);
        Assert.Equal(2, h.Wire.To("DELETE", "/api/issues/AER-1/claim").Count);

        Assert.Contains(h.Say.Said, l => l.Contains("the loop's own source changed", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("src/Hatch.Cli/GoToWork.cs", StringComparison.Ordinal));

        // And the one increment that did run is counted once, in the file the
        // next incarnation reads.
        var carried = NightState.Read(h.NightState);
        Assert.NotNull(carried);
        Assert.Equal(1, carried.Runs);
        Assert.Equal(1.5m, carried.Spent);
        Assert.Equal(1, carried.Restarts);
        // The one ticket a pass spent money on was left where it found it -
        // the first time in a row, so it is let go of quietly rather than
        // flagged, and carried in its own list.
        Assert.Empty(carried.Stalled);
        Assert.Single(carried.LetGo);
    }

    // ---- Under a downloaded build's launcher ----

    internal static LauncherLink Launched(int version = 1) =>
        LauncherLink.From(new Dictionary<string, string?> { [Launcher.VersionVariable] = version.ToString(CultureInfo.InvariantCulture) })!;

    /// <summary>A child that is this loop, run in this process: a launcher starts it and reads what it exits with.</summary>
    private sealed class InProcessChild(Func<string[], IReadOnlyDictionary<string, string>, Task<int>> run) : ILaunchedChild
    {
        public ILaunchedProcess Start(string program, string[] args, IReadOnlyDictionary<string, string> environment) =>
            new Running(run(args, environment));

        private sealed class Running(Task<int> exited) : ILaunchedProcess
        {
            public Task<int> Exited => exited;

            public void Forward(System.Runtime.InteropServices.PosixSignal signal) { }

            public void WaitForExit(TimeSpan limit) { }

            public void Dispose() { }
        }
    }

    [Fact]
    public async Task A_loop_restarted_through_a_launcher_carries_the_night_to_the_far_side()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Replace(
            "POST", "/api/issues/AER-1/work-log", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(Fixtures.WorkLogRow(tokens: 250_000), Fixtures.Json));

        var (following, pointer) = Following(h);
        var log = Path.Combine(h.Temp, "night.log");

        // The first increment fails, so the streak is 1 when the pointer moves.
        var sessions = 0;
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(++sessions == 1 ? 1 : 0, ""));
        };
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        var until = DateTime.Now.AddHours(3).ToString("HH:mm", CultureInfo.InvariantCulture);
        string[] args = ["go-to-work", "--max-runs", "2", "--until", until];

        var starts = 0;
        NightState? farSide = null;
        var child = new InProcessChild((given, env) =>
        {
            starts++;
            var state = env[Launcher.StateVariable];
            var link = LauncherLink.From(env.ToDictionary(e => e.Key, e => (string?)e.Value));

            // What the first incarnation left is what the second one reads - the
            // file the launcher named, read before the second incarnation starts.
            if (starts == 2) farSide = NightState.Read(state);

            var runtime = following with
            {
                NightStatePath = state,
                Launcher = link,
                LogPath = starts == 1 ? log : farSide?.LogPath,
                ProfileName = starts == 1 ? "day" : "night",
            };

            return new GoToWorkCommand(runtime).RunAsync(given[1..], default);
        });

        var code = await Launcher.RunAsync(
            args, child, "/somewhere/hatch", new LaunchSignals(), forwards: true, Launcher.Version, h.Temp, _ => { });

        Assert.Equal(0, code);
        Assert.Equal(2, starts);
        Assert.Equal(2, h.Sessions.Spawned.Count);

        Assert.NotNull(farSide);
        Assert.Equal(1, farSide.Runs);
        Assert.True(farSide.Spent > 0);
        Assert.Equal(250_000, farSide.Tokens);
        Assert.Single(farSide.Window);
        Assert.Equal(250_000, farSide.Window[0].Tokens);
        Assert.NotNull(farSide.UntilAt);
        Assert.Equal(1, farSide.Fails);
        Assert.Equal(log, farSide.LogPath);
        Assert.Equal(1, farSide.Restarts);

        // The night ended once, and its tally counts the restart.
        Assert.Contains(h.Say.Said, l => l.Contains("1 restart(s)", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("no supervisor", StringComparison.Ordinal));

        // And the launcher took its state away with it.
        Assert.Empty(Directory.GetDirectories(h.Temp, "hatch-night-*"));
    }

    [Fact]
    public async Task A_loop_under_a_launcher_restarts_onto_the_board_the_pointer_moved_to()
    {
        using var h = new Harness();
        OneTicket(h);
        var (following, pointer) = Following(h);
        var runtime = following with { NightStatePath = h.NightState, Launcher = Launched() };
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("changed from day to night", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("cannot restart onto it", StringComparison.Ordinal));
        Assert.Equal(1, NightState.Read(h.NightState)?.Restarts);
    }

    [Fact]
    public async Task A_loop_under_a_launcher_does_not_restart_for_a_changed_source_or_for_age()
    {
        using var h = new Harness();
        OneTicket(h);

        // The source changes inside the reset, where a checkout's loop would see
        // it, and the clock runs past the thirty minutes a checkout's loop gives up at.
        h.Workspace.Watching = () => h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero))
        {
            AutoAdvanceAmount = TimeSpan.FromMinutes(40),
        };

        var runtime = h.Supervised with { Clock = clock, Launcher = Launched() };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("the loop's own source changed", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("has been running", StringComparison.Ordinal));

        // The source was never read, since there is none beside a download.
        Assert.Equal(0, h.Self.Taken);
    }

    [Fact]
    public async Task A_loop_under_a_launcher_never_reads_its_source_even_when_that_would_fail()
    {
        using var h = new Harness();
        OneTicket(h);
        var runtime = h.Supervised with
        {
            Launcher = Launched(),
            Self = () => throw new InvalidOperationException("there is no source beside a download"),
        };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1", "--restart-after", "5"], default));

        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_loop_in_a_checkout_still_restarts_on_age_as_it_always_did()
    {
        using var h = new Harness();
        OneTicket(h);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero))
        {
            AutoAdvanceAmount = TimeSpan.FromMinutes(40),
        };

        // No launcher: the wrapper script is what stands over it.
        Assert.Equal(
            GoToWorkCommand.RestartExitCode,
            await new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync([], default));
    }

    [Theory]
    [InlineData("--no-restart")]
    [InlineData("--once")]
    public async Task A_loop_told_not_to_restart_never_does_under_a_launcher(string flag)
    {
        using var h = new Harness();
        OneTicket(h);
        var (following, pointer) = Following(h);
        var runtime = following with { NightStatePath = h.NightState, Launcher = Launched() };
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync([flag], default));

        Assert.False(File.Exists(h.NightState));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("restarting", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_line_about_no_supervisor_is_said_where_it_is_true_and_not_under_a_launcher()
    {
        using var byHand = new Harness();
        OneTicket(byHand);
        await new GoToWorkCommand(byHand.Runtime).RunAsync(["--max-runs", "1"], default);
        Assert.Contains(byHand.Say.Said, l => l.Contains("this run has no supervisor", StringComparison.Ordinal));

        using var launched = new Harness();
        OneTicket(launched);
        await new GoToWorkCommand(launched.Supervised with { Launcher = Launched() }).RunAsync(["--max-runs", "1"], default);
        Assert.DoesNotContain(launched.Say.Said, l => l.Contains("no supervisor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_first_start_under_a_launcher_older_than_its_own_build_says_so_once_naming_the_launcher()
    {
        using var h = new Harness();
        OneTicket(h);
        var link = LauncherLink.From(new Dictionary<string, string?>
        {
            [Launcher.VersionVariable] = "1",
            [Launcher.PathVariable] = "/opt/somewhere/hatch",
        })!;

        await new GoToWorkCommand(h.Supervised with { Launcher = link, BuildLauncherVersion = 2 })
            .RunAsync(["--max-runs", "1"], default);

        var line = Assert.Single(h.Say.Said, l => l.Contains("the launcher at", StringComparison.Ordinal));
        Assert.Contains("/opt/somewhere/hatch", line, StringComparison.Ordinal);
        Assert.Contains("version 1", line, StringComparison.Ordinal);
        Assert.Contains("download hatch again", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_restart_in_the_same_night_does_not_say_the_launcher_is_old_again()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Restarts = 1 });

        await new GoToWorkCommand(h.Supervised with { Launcher = Launched(1), BuildLauncherVersion = 2 })
            .RunAsync(["--max-runs", "1"], default);

        Assert.DoesNotContain(h.Say.Said, l => l.Contains("the launcher at", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_launcher_level_with_its_build_or_no_launcher_says_nothing()
    {
        using var level = new Harness();
        OneTicket(level);
        await new GoToWorkCommand(level.Supervised with { Launcher = Launched(2), BuildLauncherVersion = 2 })
            .RunAsync(["--max-runs", "1"], default);
        Assert.DoesNotContain(level.Say.Said, l => l.Contains("the launcher at", StringComparison.Ordinal));

        using var none = new Harness();
        OneTicket(none);
        await new GoToWorkCommand(none.Supervised with { BuildLauncherVersion = 2 })
            .RunAsync(["--max-runs", "1"], default);
        Assert.DoesNotContain(none.Say.Said, l => l.Contains("the launcher at", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stop_that_lands_as_the_loop_asks_to_restart_ends_the_night_and_prints_the_tally()
    {
        using var h = new Harness();
        OneTicket(h);
        var (following, pointer) = Following(h);
        using var cts = new CancellationTokenSource();
        var runtime = following with { NightStatePath = h.NightState, Launcher = Launched() };

        // The pointer moves and a stop arrives in the same instant.
        AfterTheFirstSession(h, () =>
        {
            File.WriteAllText(pointer, "night");
            cts.Cancel();
        });

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync([], cts.Token));

        Assert.False(File.Exists(h.NightState));
        Assert.Contains(h.Say.Said, l => l.Contains("interrupted", StringComparison.Ordinal));
    }

    // ---- Following the active profile ----

    /// <summary>
    /// A runtime that follows the active-profile pointer rather than naming its
    /// profile: the pointer says <c>day</c>, and both profiles have a file.
    /// </summary>
    private static (Runtime Runtime, string Pointer) Following(Harness h, bool supervised = true)
    {
        var pointer = Path.Combine(h.Temp, "profile");
        var profiles = Path.Combine(h.Temp, "profiles");
        Directory.CreateDirectory(profiles);
        File.WriteAllText(pointer, "day");
        File.WriteAllText(Path.Combine(profiles, "day"), "");
        File.WriteAllText(Path.Combine(profiles, "night"), "");

        var runtime = (supervised ? h.Supervised : h.Runtime) with
        {
            ProfileName = "day",
            ActiveProfilePath = pointer,
            ProfilesDirectory = profiles,
        };

        return (runtime, pointer);
    }

    /// <summary>Runs <paramref name="then"/> once the first session has finished, as <c>hatch use</c> would from another terminal.</summary>
    private static void AfterTheFirstSession(Harness h, Action then)
    {
        var finished = h.Sessions.Behaviour;
        var seen = 0;
        h.Sessions.Behaviour = async (request, onLine, ct) =>
        {
            var result = await finished(request, onLine, ct);
            if (++seen == 1) then();
            return result;
        };
    }

    private static bool Restarted(Harness h) =>
        h.Say.Said.Any(l => l.Contains("restarting", StringComparison.Ordinal));

    [Fact]
    public async Task A_loop_following_the_active_profile_restarts_when_the_pointer_moves_mid_increment()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h);
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(runtime).RunAsync([], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("changed from day to night", StringComparison.Ordinal));

        var carried = NightState.Read(h.NightState);
        Assert.NotNull(carried);
        Assert.Equal(1, carried.Runs);
        Assert.Equal(1, carried.Restarts);
        Assert.Equal(1.5m, carried.Spent);
    }

    [Fact]
    public async Task A_pointer_that_moves_during_an_increment_is_not_acted_on_until_the_next_pass()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h);
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        // The cap would have allowed a second increment; the move is found at
        // the top of the next pass, before one starts.
        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_restart_for_a_moved_profile_carries_the_totals_of_the_night()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Runs = 3, Spent = 4m });
        var (runtime, pointer) = Following(h);
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(runtime).RunAsync([], default));

        var carried = NightState.Read(h.NightState);
        Assert.NotNull(carried);
        Assert.Equal(4, carried.Runs);
    }

    [Fact]
    public async Task A_pinned_loop_ignores_the_pointer_moving()
    {
        using var h = new Harness();
        OneTicket(h);
        var (followed, pointer) = Following(h);
        var runtime = followed with { ActiveProfilePath = null };
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.False(Restarted(h));
    }

    [Fact]
    public async Task An_unsupervised_loop_stops_saying_why_when_the_pointer_moves()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h, supervised: false);
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync([], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("cannot restart onto it", StringComparison.Ordinal));
        Assert.False(File.Exists(h.NightState));
    }

    [Fact]
    public async Task A_loop_run_with_no_restart_stops_saying_why_when_the_pointer_moves()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h);
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "night"));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--no-restart"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("cannot restart onto it", StringComparison.Ordinal));
        Assert.False(File.Exists(h.NightState));
    }

    [Fact]
    public async Task A_pointer_removed_by_use_none_restarts_the_loop_onto_no_profile()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h);
        AfterTheFirstSession(h, () => File.Delete(pointer));

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("to <none>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pointer_that_has_not_moved_leaves_the_loop_alone()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, _) = Following(h);

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.False(Restarted(h));
    }

    [Fact]
    public async Task A_pointer_naming_a_profile_with_no_file_is_said_once_and_ignored()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h);
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "ghost"));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "3"], default));

        Assert.Equal(3, h.Sessions.Spawned.Count);
        Assert.False(Restarted(h));
        Assert.Single(h.Say.Said, l => l.Contains("no profile file has that name", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pointer_that_is_not_a_profile_name_is_ignored()
    {
        using var h = new Harness();
        OneTicket(h);
        var (runtime, pointer) = Following(h);
        File.WriteAllText(Path.Combine(h.Temp, "x"), "");
        AfterTheFirstSession(h, () => File.WriteAllText(pointer, "../x"));

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.False(Restarted(h));
    }

    [Fact]
    public async Task Two_loops_sharing_a_pointer_move_only_the_one_that_follows_it()
    {
        using var a = new Harness();
        using var b = new Harness();
        OneTicket(a, "AER-1");
        OneTicket(b, "AER-2");

        var (following, pointer) = Following(a);
        var (pinnedFrom, _) = Following(b);
        var pinned = pinnedFrom with { ActiveProfilePath = null };
        AfterTheFirstSession(a, () => File.WriteAllText(pointer, "night"));

        var first = new GoToWorkCommand(following).RunAsync(["--max-runs", "2"], default);
        var second = new GoToWorkCommand(pinned).RunAsync(["--max-runs", "2"], default);
        var exits = await Task.WhenAll(first, second);

        Assert.Equal(GoToWorkCommand.RestartExitCode, exits[0]);
        Assert.Single(a.Sessions.Spawned);
        Assert.Equal(0, exits[1]);
        Assert.Equal(2, b.Sessions.Spawned.Count);
        Assert.Empty(a.Wire.To("POST", "/api/issues/AER-2/claim"));
        Assert.Empty(b.Wire.To("POST", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_loop_whose_source_did_not_change_carries_on_and_leaves_nothing_behind()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "2"], default));

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("restarting", StringComparison.Ordinal));

        // A state file on disk means "somebody is coming back". A night that
        // ended does not leave one for the next night to read.
        Assert.False(File.Exists(h.NightState));
    }

    [Fact]
    public async Task A_loop_that_has_been_up_long_enough_restarts_without_having_claimed_anything()
    {
        using var h = new Harness();
        OneTicket(h);

        // The backstop, and the reason there is one: an idle loop never resets,
        // so it never sees a change, and would run the version it started with
        // until somebody came and stopped it.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero))
        {
            AutoAdvanceAmount = TimeSpan.FromMinutes(40),
        };

        var runtime = h.Supervised with { Clock = clock };

        Assert.Equal(
            GoToWorkCommand.RestartExitCode,
            await new GoToWorkCommand(runtime).RunAsync([], default));

        Assert.Contains(h.Say.Said, l => l.Contains("this loop has been running", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("restarting to pick up anything that landed", StringComparison.Ordinal));

        // Read where no claim is held, so there is nothing to give back and
        // nothing half-started.
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_loop_in_a_set_whose_host_asked_for_a_restart_comes_back_without_having_claimed_anything()
    {
        using var h = new Harness();
        OneTicket(h);

        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "restart"), "");

            Assert.Equal(
                GoToWorkCommand.RestartExitCode,
                await new GoToWorkCommand(h.Supervised with { SetDir = dir.FullName }).RunAsync([], default));

            Assert.True(File.Exists(h.NightState));
            Assert.Empty(h.Sessions.Spawned);
            Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_loop_in_a_set_whose_host_asked_it_to_stop_ends_the_night_and_leaves_nothing_behind()
    {
        using var h = new Harness();
        OneTicket(h);

        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "stop"), "");

            Assert.Equal(0, await new GoToWorkCommand(h.Supervised with { SetDir = dir.FullName }).RunAsync([], default));

            Assert.Empty(h.Sessions.Spawned);
            Assert.False(File.Exists(h.NightState));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ---- A usage limit's own wait ----

    /// <summary>
    /// The probe is the authority over the sentence that started the wait:
    /// still exhausted, since the window is still at 100%, but the reset
    /// instant it names replaces the one carried in - and the "out of Claude
    /// usage" sentence prints once for the correction, not once per probe that
    /// lands on the same corrected reading afterwards.
    /// </summary>
    [Fact]
    public async Task A_probed_reset_that_disagrees_with_the_carried_instant_replaces_it_and_says_so_once()
    {
        // HA-1107: the probe's resets_at carries no zone of its own - usually
        // Z - so the printed reading must come out in the runner's own zone,
        // not the one the probe answered in. A FrozenClock cannot stand in
        // for the runner here (see the real-time note below), so this is a
        // LiveZoneClock: real GetUtcNow(), a fixed offset for LocalTimeZone.
        var offset = TimeSpan.FromHours(-4);
        using var h = new Harness(clock: new LiveZoneClock(offset));
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        var carriedUntil = start.AddHours(1);
        Carrying(h, new NightState { ExhaustedUntil = carriedUntil });

        // Real time rather than a FakeTimeProvider: the exhausted wait's own
        // nap is a Task.Delay against the runtime clock, and a fake clock only
        // ever advances when something reads it - it does not drive a pending
        // timer forward on its own, so a delay against one just hangs. A few
        // real seconds, polled every --interval 1, is what the existing
        // until/reset tests above already use for the same reason.
        var correctedAt = start.AddSeconds(3);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 100, correctedAt.ToString("O"))]), Fixtures.Result(turns: 0)],
        };

        var runtime = h.Supervised with { Sessions = fake };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--max-runs", "1"], default));

        Assert.Single(fake.Inner.Spawned, r => !IsCheck(r));

        // A literal built by hand from correctedAt and the fixed offset,
        // rather than through UsageLimit.Clock(correctedAt, known: true) -
        // that call reads correctedAt's own carried (UTC) offset and would
        // say the same thing whether or not the conversion this ticket adds
        // ever ran.
        var shownInRunnersZone = correctedAt.ToOffset(offset).ToString("h:mmtt", CultureInfo.InvariantCulture).ToLowerInvariant();
        Assert.Contains(h.Say.Said, l => l.Contains(shownInRunnersZone, StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains(UsageLimit.Clock(carriedUntil, known: true), StringComparison.Ordinal));
        Assert.Single(h.Say.Said, l => l.Contains("out of Claude usage until", StringComparison.Ordinal));
    }

    /// <summary>A session window with room left ends the wait outright, the moment the probe says so - never waiting on the stale instant.</summary>
    [Fact]
    public async Task A_probed_session_with_room_ends_the_wait_at_once()
    {
        using var h = new Harness();
        OneTicket(h);

        Carrying(h, new NightState { ExhaustedUntil = DateTimeOffset.UtcNow.AddDays(1) });

        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 42, null)]), Fixtures.Result(turns: 0)],
        };

        var runtime = h.Supervised with { Sessions = fake };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Single(fake.Inner.Spawned, r => !IsCheck(r));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("out of Claude usage", StringComparison.Ordinal));
    }

    /// <summary>No session window in the probe's answer - or no answer at all - touches nothing; the carried sentence still stands.</summary>
    [Fact]
    public async Task A_probe_that_answers_nothing_leaves_the_sentence_standing()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        var carriedUntil = start.AddSeconds(3);
        Carrying(h, new NightState { ExhaustedUntil = carriedUntil });

        var fake = new FakeProbingSessions { Behaviour = () => null };
        var runtime = h.Supervised with { Sessions = fake };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--max-runs", "1"], default));

        Assert.Single(fake.Inner.Spawned, r => !IsCheck(r));
        Assert.Contains(h.Say.Said, l => l.Contains(UsageLimit.Clock(carriedUntil, known: true), StringComparison.Ordinal));
    }

    /// <summary>
    /// Drives a fake clock forward by hand rather than through
    /// <c>AutoAdvanceAmount</c>: the exhausted wait's own nap is
    /// <c>Task.Delay(slice, runtime.Clock, ct)</c> (GoToWork.cs around line
    /// 1740), so nothing about it ever elapses on its own - a read of
    /// <c>AutoAdvanceAmount</c>'s clock advances it, but nothing reads the
    /// clock while a pending <c>Task.Delay</c> is the only thing waiting on
    /// it, which is exactly the shape of this wait. Advancing it from outside
    /// is what lets that delay - and the loop behind it - complete without
    /// an actual multi-hour wait.
    /// </summary>
    private static async Task DriveAsync(FakeTimeProvider clock, Task run, TimeSpan step)
    {
        for (var i = 0; !run.IsCompleted; i++)
        {
            Assert.True(i < 1_000, "the clock-driven run never finished");
            clock.Advance(step);

            // A real tick rather than Task.Yield(): what is left after the
            // clamp clears is ordinary async work (claiming, spawning) with
            // nothing left to drive by hand, and a bare yield never gives the
            // thread pool behind it an actual turn. 5ms, not 1ms, so the
            // production continuation has enough real wall-clock time to
            // resume before the next Advance() fires under thread-pool
            // contention - matches HatchClientTests.DriveAsync.
            await Task.Delay(5);
        }
    }

    // ---- HA-3195: a usage wait ends in a check, never a claim ----

    /// <summary>
    /// The CLI's session-limit sentence, naming a reset two hours after <paramref name="from"/>.
    /// A fixed clock time is only a live reset within the session window of it, so the
    /// same sentence would read as already passed at other hours of the day.
    /// </summary>
    private static string SessionLimitResultFrom(DateTimeOffset from)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var reset = TimeZoneInfo.ConvertTime(from.AddHours(2), zone);
        var clock = reset.ToString("h:mmtt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
        return $"You've hit your session limit · resets {clock} (America/New_York)";
    }

    /// <summary>A fake that answers the check with <paramref name="onCheck"/> and every other session as an ordinary good run.</summary>
    private static void AnswerCheck(FakeSessions sessions, Func<SessionResult> onCheck, Action<string>? onCheckLine = null)
    {
        var normal = sessions.Behaviour;
        sessions.Behaviour = (request, onLine, ct) =>
        {
            if (!IsCheck(request)) return normal(request, onLine, ct);

            onLine?.Invoke(Fixtures.Init());
            onCheckLine?.Invoke("");
            return Task.FromResult(onCheck());
        };
    }

    [Fact]
    public async Task A_wait_that_runs_out_checks_once_before_any_claim_and_the_next_pass_claims()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddMinutes(1) });

        var claimsAtCheck = -1;
        var normal = h.Sessions.Behaviour;
        h.Sessions.Behaviour = (request, onLine, ct) =>
        {
            if (!IsCheck(request)) return normal(request, onLine, ct);

            claimsAtCheck = Claims(h).Length;
            return Task.FromResult(new SessionResult(0, Fixtures.Result()));
        };

        var clock = new FakeTimeProvider(start);
        var run = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--max-runs", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(1));

        Assert.Equal(0, await run);

        Assert.Equal(2, h.Sessions.Spawned.Count);
        Assert.True(IsCheck(h.Sessions.Spawned[0]));
        Assert.False(IsCheck(h.Sessions.Spawned[1]));
        Assert.Equal(0, claimsAtCheck);
        Assert.Single(Claims(h));

        var said = h.Say.Said.ToList();
        Assert.Contains(said, l => l.StartsWith("hatch: checking whether Claude usage is back", StringComparison.Ordinal));
        Assert.Contains(said, l => l.StartsWith("hatch:   the check cost $", StringComparison.Ordinal));
        Assert.Contains("hatch: back within Claude usage - taking tickets again", said);
        Assert.True(
            said.IndexOf("hatch: back within Claude usage - taking tickets again")
                > said.FindIndex(l => l.StartsWith("hatch:   the check cost $", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_check_refused_for_usage_starts_the_wait_again_and_claims_nothing()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddMinutes(1) });
        AnswerCheck(h.Sessions, () => new SessionResult(1, Fixtures.Result(error: true, said: SessionLimitResultFrom(start))));

        var clock = new FakeTimeProvider(start);
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(30),
            () => h.Say.Said.Any(l => l.StartsWith("hatch: still out of Claude usage - checking again at ", StringComparison.Ordinal)),
            "the sentence a refused check is said with");

        cts.Cancel();
        await running;

        // Exactly the check: nothing was claimed, released or commented on.
        Assert.Single(h.Sessions.Spawned);
        Assert.True(IsCheck(h.Sessions.Spawned[0]));
        Assert.Empty(Claims(h));
        Assert.DoesNotContain(h.Wire.Calls, c => c.Path.EndsWith("/comments", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.StartsWith("hatch:   the check cost $", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("taking tickets again", StringComparison.Ordinal));

        // The wait stands again, from the reset the refusal named: later than the one it carried.
        var last = Beats(h).Last(b => b.ExhaustedUntil is not null);
        Assert.True(last.ExhaustedUntil > start.AddMinutes(1));
    }

    [Fact]
    public async Task A_check_that_fails_for_another_reason_pauses_the_agent_and_claims_nothing()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddMinutes(1) });
        h.Sessions.Behaviour = (_, _, _) => Task.FromResult(new SessionResult(0, "", Stderr: ["boom"]));

        var clock = new FakeTimeProvider(start);
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised with { Clock = clock }).RunAsync(
            ["--interval", "1", "--restart-after", "0"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(30),
            () => h.Say.Said.Any(l => l.StartsWith("hatch: the agent is still not starting", StringComparison.Ordinal)),
            "the sentence a failed check is said with");

        cts.Cancel();
        await running;

        Assert.Single(h.Sessions.Spawned);
        Assert.True(IsCheck(h.Sessions.Spawned[0]));
        Assert.Empty(Claims(h));
        Assert.Contains(Beats(h), b => b.AgentDown == true);
    }

    [Fact]
    public async Task A_probe_that_reads_room_ends_the_wait_and_a_check_runs_before_the_claim()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddDays(1), ExhaustedAt = start });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 20, start.AddHours(3).ToString("O"))]), Fixtures.Result(turns: 0)],
        };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        var run = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--max-runs", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(1));

        Assert.Equal(0, await run);

        Assert.Equal(2, fake.Inner.Spawned.Count);
        Assert.True(IsCheck(fake.Inner.Spawned[0]));
        Assert.False(IsCheck(fake.Inner.Spawned[1]));
    }

    [Fact]
    public async Task A_weekly_wait_is_not_ended_by_a_probe_reading_room_in_the_session_window()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddDays(3), ExhaustedWindow = "weekly", ExhaustedAt = start });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions
        {
            Behaviour = () =>
            [
                Fixtures.UsageReport([("session", 20, start.AddHours(3).ToString("O")), ("weekly_all", 100, start.AddDays(3).ToString("O"))]),
                Fixtures.Result(turns: 0),
            ],
        };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--restart-after", "0"], cts.Token);

        for (var i = 0; i < 20; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            await Task.Delay(5);
        }

        cts.Cancel();
        await running;

        Assert.Empty(fake.Inner.Spawned);
        Assert.Empty(Claims(h));
    }

    [Fact]
    public async Task A_reset_rolled_a_day_out_is_clamped_to_the_sessions_own_window()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddDays(1) });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions { Behaviour = () => null };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        var run = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--max-runs", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(15));

        Assert.Equal(0, await run);

        // Spawned at all, while the carried ExhaustedUntil (a day out) was
        // nowhere near reached, is only possible through the clamp.
        Assert.Single(fake.Inner.Spawned, r => !IsCheck(r));
        Assert.Contains(h.Say.Said, l => l.Contains("back within Claude usage", StringComparison.Ordinal));
    }

    // ---- HA-3368: a session that ends on a limit takes no claim before the reset it reported ----

    /// <summary>
    /// A loop whose first ticket session ends on <c>resets 11:16pm (UTC)</c>, three hours after it
    /// started, and every later one runs clean. The clock is driven in ten-minute steps to just
    /// before the reset, so any claim made in the meantime is one the wait let through.
    /// </summary>
    private static async Task<(FakeTimeProvider Clock, FakeProbingSessions Fake, Task<int> Run, CancellationTokenSource Cts)>
        RunUntilJustBeforeTheReportedResetAsync(Harness h, bool probeReadsRoom)
    {
        OneTicket(h);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        var start = DateTimeOffset.Parse("2026-12-14T20:16:00+00:00");
        var reset = start.AddHours(3);
        var clock = new FakeTimeProvider(start);

        var fake = new FakeProbingSessions
        {
            Behaviour = () => probeReadsRoom
                ? [Fixtures.UsageReport([("session", 20, reset.ToString("O"))]), Fixtures.Result(turns: 0)]
                : null,
        };

        var calls = 0;
        fake.Inner.Behaviour = (request, onLine, _) =>
        {
            if (IsCheck(request)) return Task.FromResult(new SessionResult(0, Fixtures.Result()));

            onLine?.Invoke(Fixtures.Init());
            if (++calls == 1)
            {
                onLine?.Invoke(Fixtures.Result(
                    error: true, said: "You've hit your session limit · resets 11:16pm (UTC)"));
                return Task.FromResult(new SessionResult(1, ""));
            }

            onLine?.Invoke(Fixtures.Result());
            return Task.FromResult(new SessionResult(0, ""));
        };

        var cts = new CancellationTokenSource();
        var run = new GoToWorkCommand(h.Supervised with { Clock = clock, Sessions = fake })
            .RunAsync(["--interval", "1", "--restart-after", "0"], cts.Token);

        // The first session has ended and let go of its claim before the clock moves at all.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (h.Wire.Count("DELETE", "/api/issues/AER-1/claim") < 1)
        {
            Assert.True(watch.ElapsedMilliseconds < 10_000, "the first session never ended and released its claim");
            await Task.Delay(5);
        }

        for (var i = 0; i < 17; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            await Task.Delay(5);
        }

        Assert.True(clock.GetUtcNow() < reset);
        return (clock, fake, run, cts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_session_that_ended_on_a_limit_claims_nothing_before_the_reset_it_reported(bool probeReadsRoom)
    {
        using var h = new Harness();
        var (_, fake, run, cts) = await RunUntilJustBeforeTheReportedResetAsync(h, probeReadsRoom);
        using var _ = cts;

        cts.Cancel();
        await run;

        Assert.Single(fake.Inner.Spawned);
        Assert.False(IsCheck(fake.Inner.Spawned[0]));
        Assert.Single(Claims(h));
        Assert.Contains(h.Wire.Calls, c => c.Method == "DELETE" && c.Path == "/api/issues/AER-1/claim" &&
            c.Query.Contains("outcome=usage-limited", StringComparison.Ordinal));
    }

    /// <summary>A fake clock that counts the timers asked of it, so a test can tell the loop has gone back to sleep.</summary>
    private sealed class TimerCountingClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _timers);
            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

    /// <summary>
    /// HA-3477: a runner waiting out its usage limit reads <c>gone</c> on the board
    /// when no beat arrives for 90 seconds. A probe on an out-of-usage account can
    /// hang for half a minute and answer nothing, so a wait that beat only after its
    /// probe let a 60-second nap plus a 35-second probe pass the horizon.
    /// </summary>
    [Fact]
    public async Task A_runner_waiting_out_a_limit_beats_inside_the_gone_horizon_however_long_its_probe_takes()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        // Twenty minutes from the limit to the reset keeps the drive short.
        var start = DateTimeOffset.Parse("2026-12-14T22:56:00+00:00");
        var reset = start.AddMinutes(20);
        var clock = new TimerCountingClock(start);

        var beats = new List<(DateTimeOffset At, RunnerHeartbeatRequest Request)>();
        var answer = System.Text.Json.JsonSerializer.Serialize(new RunnerInstructionDto("running", null, null, null, null), Fixtures.Json);
        h.Wire.Serve("POST", Beat, call =>
        {
            lock (beats) beats.Add((clock.GetUtcNow(), call.Read<RunnerHeartbeatRequest>()));
            return answer;
        });

        // A probe that hangs for 35 seconds and answers nothing.
        var fake = new FakeProbingSessions { Behaviour = () => null, OnProbe = () => clock.Advance(TimeSpan.FromSeconds(35)) };

        var calls = 0;
        fake.Inner.Behaviour = (request, onLine, _) =>
        {
            if (IsCheck(request)) return Task.FromResult(new SessionResult(0, Fixtures.Result()));

            onLine?.Invoke(Fixtures.Init());
            if (++calls == 1)
            {
                onLine?.Invoke(Fixtures.Result(error: true, said: "You've hit your session limit · resets 11:16pm (UTC)"));
                return Task.FromResult(new SessionResult(1, ""));
            }

            onLine?.Invoke(Fixtures.Result());
            return Task.FromResult(new SessionResult(0, ""));
        };

        using var cts = new CancellationTokenSource();
        var run = new GoToWorkCommand(h.Supervised with { Clock = clock, Sessions = fake })
            .RunAsync(["--interval", "60", "--restart-after", "0"], cts.Token);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (h.Wire.Count("DELETE", "/api/issues/AER-1/claim") < 1)
        {
            Assert.True(watch.ElapsedMilliseconds < 10_000, "the first session never ended and released its claim");
            await Task.Delay(5);
        }

        // In step with the loop: five seconds on, then wait for the loop to start its
        // next slice. Driven faster than it can answer, a slice would span minutes of
        // fake time and the gaps measured below would be the driver's, not the loop's.
        while (clock.GetUtcNow() < reset - TimeSpan.FromSeconds(30))
        {
            var timers = clock.Timers;
            clock.Advance(TimeSpan.FromSeconds(5));
            await Harness.Eventually(() => clock.Timers > timers, $"the loop to start its next slice (at {clock.GetUtcNow():O}, done {run.IsCompleted}, probes {fake.Probed.Count}, beats {beats.Count}, said {string.Join(" | ", h.Say.Said.TakeLast(6))})");
        }

        cts.Cancel();
        await run;

        List<(DateTimeOffset At, RunnerHeartbeatRequest Request)> told;
        lock (beats) told = [.. beats];

        var waiting = told.SkipWhile(b => b.Request.Exhausted != true).ToList();
        Assert.True(waiting.Count >= 10, $"only {waiting.Count} beats reached the board from the release to the reset");

        // Every beat of the wait says so, and says the same reset.
        Assert.All(waiting, b => Assert.True(b.Request.Exhausted));
        Assert.Single(waiting.Select(b => b.Request.ExhaustedUntil).Distinct());

        // And no gap between two of them is one the board could read as gone.
        var gaps = waiting.Zip(waiting.Skip(1), (a, b) => b.At - a.At).ToList();
        Assert.True(gaps.Max() <= TimeSpan.FromSeconds(60), $"the longest gap between beats in the wait was {gaps.Max()}");
    }

    [Fact]
    public async Task A_restart_mid_wait_still_holds_a_reported_wait_against_a_probe_reading_room()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { ExhaustedUntil = start.AddHours(3), ExhaustedAt = start, ExhaustedReported = true });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 20, start.AddHours(3).ToString("O"))]), Fixtures.Result(turns: 0)],
        };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--restart-after", "0"], cts.Token);

        for (var i = 0; i < 17; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            await Task.Delay(5);
        }

        cts.Cancel();
        await running;

        Assert.Empty(fake.Inner.Spawned);
        Assert.Empty(Claims(h));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_the_reported_reset_passes_one_check_runs_and_then_a_claim_is_taken(bool probeReadsRoom)
    {
        using var h = new Harness();
        var (clock, fake, run, cts) = await RunUntilJustBeforeTheReportedResetAsync(h, probeReadsRoom);
        using var _ = cts;

        await DriveUntilAsync(clock, TimeSpan.FromMinutes(1),
            () => fake.Inner.Spawned.Count(r => !IsCheck(r)) >= 2, "the claim after the reset");

        cts.Cancel();
        await run;

        // The limited session, then the one check, then the claim - in that order.
        var spawned = fake.Inner.Spawned.ToArray();
        Assert.False(IsCheck(spawned[0]));
        Assert.True(IsCheck(spawned[1]), "the check runs before the claim");
        Assert.False(IsCheck(spawned[2]));
        Assert.Single(spawned, IsCheck);
        Assert.True(Claims(h).Length >= 2);
    }

    /// <summary>
    /// A loop carrying <paramref name="window"/> against <c>--max-tokens-per-hour 200k</c> and one
    /// ticket, driven a minute at a time through the hour until its one allowed increment has run.
    /// </summary>
    private static async Task<(FakeTimeProvider Clock, DateTimeOffset Start, FakeProbingSessions Fake)> RunThroughTheHourAsync(
        Harness h, Func<DateTimeOffset, TokenEntry[]> window, int fails = 0)
    {
        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState { Window = window(start), Fails = fails });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions { Behaviour = () => null };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        var run = new GoToWorkCommand(runtime).RunAsync(
            ["--interval", "1", "--max-runs", "1", "--restart-after", "0", "--max-tokens-per-hour", "200k"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(1));

        Assert.Equal(0, await run);
        return (clock, start, fake);
    }

    [Fact]
    public async Task A_loop_over_its_hourly_cap_resumes_by_itself_when_the_hour_has_passed()
    {
        using var h = new Harness();
        OneTicket(h);

        var (_, _, fake) = await RunThroughTheHourAsync(h, start => [new TokenEntry(start.AddMinutes(-1), 200_000)]);

        Assert.Single(fake.Inner.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("back under 200k tokens/hour - taking tickets again", StringComparison.Ordinal));

        // The last beat that said so, and a later one that no longer does.
        var beats = Beats(h);
        var lastThrottled = beats.ToList().FindLastIndex(b => b.ThrottledUntil is not null);
        Assert.True(lastThrottled >= 0, "no beat carried ThrottledUntil");
        Assert.True(lastThrottled < beats.Count - 1, "no beat after the wait said it was over");
    }

    [Fact]
    public async Task A_loop_over_its_hourly_cap_on_two_entries_resumes_when_the_first_leaves_the_window()
    {
        using var h = new Harness();
        OneTicket(h);
        TokenEntry[] entries = [];

        var (clock, start, fake) = await RunThroughTheHourAsync(h, t0 =>
            entries = [new TokenEntry(t0.AddMinutes(-40), 100_000), new TokenEntry(t0.AddMinutes(-20), 100_000)]);

        // Either alone is under the cap; together they are not, until the older one is an hour old.
        Assert.Single(fake.Inner.Spawned);
        Assert.All(
            Beats(h).Where(b => b.ThrottledUntil is not null),
            b => Assert.Equal(entries[0].At + TimeSpan.FromHours(1), b.ThrottledUntil));
        Assert.True(clock.GetUtcNow() - start < TimeSpan.FromMinutes(40), "the wait ran to the second entry's hour");
    }

    [Fact]
    public async Task A_wait_over_the_hourly_cap_does_not_count_as_a_failure()
    {
        using var h = new Harness();
        OneTicket(h);

        var (_, _, fake) = await RunThroughTheHourAsync(
            h, start => [new TokenEntry(start.AddMinutes(-1), 200_000)], fails: 2);

        Assert.Single(fake.Inner.Spawned);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("three increments in a row failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refusal_a_minute_after_the_named_reset_retries_in_minutes_and_not_a_day()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        // 7:41pm in New York: the wait cleared at 7:40pm and the account's own
        // reset trailed it, so the sentence names a minute already gone.
        var start = DateTimeOffset.Parse("2026-09-28T23:41:00+00:00");
        var clock = new FakeTimeProvider(start);

        var calls = 0;
        var fake = new FakeProbingSessions { Behaviour = () => null };
        fake.Inner.Behaviour = (request, onLine, _) =>
        {
            if (IsCheck(request)) return Task.FromResult(new SessionResult(0, Fixtures.Result()));

            onLine?.Invoke(Fixtures.Init());
            if (++calls == 1)
            {
                onLine?.Invoke(Fixtures.Result(
                    error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
                return Task.FromResult(new SessionResult(1, ""));
            }

            onLine?.Invoke(Fixtures.Result());
            return Task.FromResult(new SessionResult(0, ""));
        };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        // A minute a tick, not the quarter hour the clamp tests use: every real
        // tick moves the clock a whole step, so a coarse one lets the run's own
        // async work eat the hour this asserts it stays inside.
        var run = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--max-runs", "2", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(1));

        Assert.Equal(0, await run);

        // Rolled to tomorrow it would be 23h out and only the five-hour clamp
        // would free the runner; read as just passed it is back in minutes.
        Assert.Equal(2, fake.Inner.Spawned.Count(r => !IsCheck(r)));
        Assert.True(clock.GetUtcNow() - start < TimeSpan.FromHours(1), "the retry waited as long as a day's roll would");
        Assert.Contains(h.Say.Said, l => l.Contains("just passed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_weekly_limits_seven_day_window_is_not_clamped_to_the_sessions_five_hours()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState
        {
            ExhaustedUntil = start.AddDays(6),
            ExhaustedWindow = "weekly",
            UntilAt = start.AddHours(12), // well past 5h, nowhere near 7d
        });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions { Behaviour = () => null };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        var run = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromMinutes(15));

        Assert.Equal(0, await run);

        // Never spawned: by the time --until ended the night, well past the
        // session's own 5 hours had elapsed on the fake clock, and the wait
        // was still standing - proof the clamp used the weekly length.
        Assert.Empty(fake.Inner.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("has come", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-1457: the exhausted-wait's own reminder names the window it is
    /// waiting on and when the wait was set, so a stuck wait's own log line
    /// says more than "still out of usage" on its way past.
    /// </summary>
    [Fact]
    public async Task The_exhausted_reminder_names_its_window_and_when_it_was_set()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        Carrying(h, new NightState
        {
            ExhaustedUntil = start.AddDays(6),
            ExhaustedWindow = "weekly",
            ExhaustedAt = start,
            UntilAt = start.AddSeconds(2),
        });

        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions { Behaviour = () => null };
        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        var run = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromSeconds(1));

        Assert.Equal(0, await run);

        Assert.Contains(h.Say.Said, l =>
            l.Contains("taking no tickets until then", StringComparison.Ordinal) &&
            l.Contains("(weekly)", StringComparison.Ordinal) &&
            l.Contains("set ", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-1457, AC4: a wait that outlasts its sentence's reset time by more
    /// than one reminder interval logs why - judged against the probe's own
    /// last-known session reset, since the carried ExhaustedUntil is exactly
    /// the value an incident can show was wrong. Here the probe's one good
    /// reading (at the start) goes stale while a fresh increment's own
    /// sentence sets a much later ExhaustedUntil behind it - the real
    /// incident's shape.
    /// </summary>
    [Fact]
    public async Task A_wait_set_past_the_probes_own_last_known_reset_says_why()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        // The driven clock runs a second per real millisecond, so --until is a
        // budget for the one increment's real time: eight seconds left a slow
        // machine's increment outlasting it, and the loop stopped before it
        // reached the wait it is here to read. Ten minutes is 600 drive steps.
        Carrying(h, new NightState { UntilAt = start.AddMinutes(10) });

        var clock = new FakeTimeProvider(start);
        var probeCalls = 0;
        var fake = new FakeProbingSessions
        {
            // The one good probe, at the start - its own session window never
            // moves again, because every later call answers nothing.
            Behaviour = () => ++probeCalls == 1
                ? [Fixtures.UsageReport([("session", 100, start.ToString("O"))]), Fixtures.Result(turns: 0)]
                : null,
        };

        var sessionCalls = 0;
        fake.Inner.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            if (++sessionCalls == 1)
            {
                // The sentence's own reset, two hours out - set well behind
                // the probe's own reading above, which never moves again.
                onLine?.Invoke(Fixtures.RateLimitEvent(("five_hour", 1.0, start.AddHours(2).ToUnixTimeSeconds())));
                onLine?.Invoke(Fixtures.Result(error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
                return Task.FromResult(new SessionResult(1, ""));
            }

            onLine?.Invoke(Fixtures.Result());
            return Task.FromResult(new SessionResult(0, ""));
        };

        var runtime = h.Supervised with { Clock = clock, Sessions = fake };

        var run = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--restart-after", "0"], default);
        await DriveAsync(clock, run, TimeSpan.FromSeconds(1));

        Assert.Equal(0, await run);

        Assert.Single(fake.Inner.Spawned, r => !IsCheck(r));
        Assert.Contains(h.Say.Said, l => l.Contains("probe's own session window reset", StringComparison.Ordinal) && l.Contains("still waiting", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-1457: nothing can print during a single nap, however long - so the
    /// watchdog checks the moment execution resumes. An idle loop with an
    /// interval longer than twice the reminder spacing naps clean through
    /// that window in one call, and the only way the stall still surfaces is
    /// this check firing right after.
    /// </summary>
    [Fact]
    public async Task A_single_nap_past_twice_the_reminder_spacing_prints_on_waking()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var start = DateTimeOffset.UtcNow;
        var longInterval = 1_300; // > twice the 600s reminder spacing

        // Generous headroom past one nap's own length: a single driven clock
        // jump can overshoot mid-nap, and a bound too close behind the nap's
        // own duration catches that overshoot as --until itself, before the
        // nap ever returns and gives the watchdog its turn.
        Carrying(h, new NightState { UntilAt = start.AddSeconds(longInterval * 3) });

        var clock = new FakeTimeProvider(start);
        var runtime = h.Supervised with { Clock = clock };

        var run = new GoToWorkCommand(runtime).RunAsync(
            ["--interval", longInterval.ToString(CultureInfo.InvariantCulture), "--restart-after", "0"], default);

        // Five seconds a tick - NapAsync's own slice size - rather than the
        // coarser minute this file's other drives use: a long nap chains many
        // of those 5s slices internally, and a bigger jump races ahead of
        // that chain, landing --until's own check on an already-advanced
        // clock before the nap it was meant to outlast ever returns.
        await DriveAsync(clock, run, TimeSpan.FromSeconds(5));

        Assert.Equal(0, await run);

        Assert.Contains(h.Say.Said, l => l.Contains("still waiting - nothing printed in", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Source_changed_during_the_wait_restarts_the_loop_and_carries_the_instant_forward()
    {
        using var h = new Harness();

        // The change lands where the wait's own self-check reads it - the very
        // first pass through the wait, since nothing has been checked yet.
        h.Workspace.Watching = () => h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));

        var resetAt = DateTimeOffset.UtcNow.AddHours(1);
        Assert.True(new NightState { ExhaustedUntil = resetAt }.Write(h.Supervised.NightStatePath));

        Assert.Equal(
            GoToWorkCommand.RestartExitCode,
            await new GoToWorkCommand(h.Supervised).RunAsync([], default));

        // No ticket was ever picked up: the restart came from the wait itself.
        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("the loop's own source changed", StringComparison.Ordinal));

        // And the incarnation coming back is still out of usage until the same
        // instant - a restart is the middle of the wait, not the end of it.
        var carried = NightState.Read(h.NightState);
        Assert.NotNull(carried);
        Assert.Equal(resetAt, carried.ExhaustedUntil);
    }

    [Fact]
    public async Task Stopping_from_the_board_ends_the_wait_rather_than_carrying_it_through()
    {
        using var h = new Harness();
        h.Wire.Json("POST", "/api/runners/sessions", new RunnerInstructionDto("stopping", null, null, null, null));

        Assert.True(new NightState { ExhaustedUntil = DateTimeOffset.UtcNow.AddHours(1) }.Write(h.Supervised.NightStatePath));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync([], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("the board asked this runner to stop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_until_earlier_than_the_reset_ends_the_night_at_until()
    {
        using var h = new Harness();

        // The reset is an hour out; --until is a second out - carried directly
        // rather than typed, so the test is not chasing a minute boundary.
        Assert.True(new NightState
        {
            ExhaustedUntil = DateTimeOffset.UtcNow.AddHours(1),
            UntilAt = DateTimeOffset.UtcNow.AddSeconds(1),
        }.Write(h.Supervised.NightStatePath));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--interval", "1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("has come", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_age_of_zero_turns_the_backstop_off_and_a_negative_one_is_refused()
    {
        using var h = new Harness();
        OneTicket(h);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero))
        {
            AutoAdvanceAmount = TimeSpan.FromHours(4),
        };

        var runtime = h.Supervised with { Clock = clock };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--restart-after", "0", "--max-runs", "1"], default));
        Assert.Single(h.Sessions.Spawned);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("has been running", StringComparison.Ordinal));

        // Refused rather than clamped: a loop that is always too old is a loop
        // that does nothing but restart.
        Assert.Equal(1, await new GoToWorkCommand(h.Supervised).RunAsync(["--restart-after", "-1"], default));
        Assert.Contains(h.Say.Complained, l => l.Contains("--restart-after takes a number of minutes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_a_restart_carried_counts_against_the_bounds_that_were_typed()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Runs = 2, Spent = 5m, Restarts = 1 });

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "3"], default));

        // Two increments were already spent before this process existed, so
        // --max-runs 3 buys one more and not three.
        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-runs 3 reached", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_restart_cannot_outspend_the_budget_by_restarting()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Runs = 2, Spent = 5m });

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-spend", "6"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-spend 6 reached at $6.50", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Max_tokens_stops_the_night_at_the_top_of_the_first_pass_after_the_reported_total_reaches_it()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Replace(
            "POST", "/api/issues/AER-1/work-log", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(Fixtures.WorkLogRow(tokens: 1_200_000), Fixtures.Json));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens", "1M"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-tokens 1M reached at 1.2M", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_restart_cannot_outspend_the_token_cap_by_restarting()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Tokens = 1_000_000, Restarts = 1 });

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--max-tokens", "1M"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-tokens 1M reached at 1M", StringComparison.Ordinal));
    }

    // ---- HA-3196: a full usage reading stops claims before they start ----

    [Fact]
    public async Task A_full_session_reading_starts_the_wait_before_any_claim()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        var reset = start.AddHours(3);
        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("session", 100, reset.ToString("O"))]), Fixtures.Result(turns: 0)],
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime with { Clock = clock, Sessions = fake }).RunAsync(
            ["--interval", "1"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1),
            () => Beats(h).Any(b => b.Exhausted == true), "the beat that carries the fresh wait");

        cts.Cancel();
        await running;

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        var beat = Beats(h).First(b => b.Exhausted == true);
        Assert.Equal(reset, beat.ExhaustedUntil);
        Assert.Equal("session", beat.ExhaustedWindow);
    }

    [Fact]
    public async Task A_full_weekly_reading_starts_the_wait_before_any_claim()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        var reset = start.AddDays(2);
        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions
        {
            Behaviour = () => [Fixtures.UsageReport([("weekly_all", 100, reset.ToString("O"))]), Fixtures.Result(turns: 0)],
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime with { Clock = clock, Sessions = fake }).RunAsync(
            ["--interval", "1"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1),
            () => Beats(h).Any(b => b.Exhausted == true), "the beat that carries the fresh wait");

        cts.Cancel();
        await running;

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        var beat = Beats(h).First(b => b.Exhausted == true);
        Assert.Equal(reset, beat.ExhaustedUntil);
        Assert.Equal("weekly", beat.ExhaustedWindow);
    }

    /// <summary>Both windows read full at once: the wait is the weekly one's, since it still blocks after the session window resets.</summary>
    [Fact]
    public async Task Both_windows_full_at_once_waits_on_the_weekly_reset_not_the_sessions()
    {
        using var h = new Harness();
        OneTicket(h);

        var start = DateTimeOffset.UtcNow;
        var sessionReset = start.AddHours(3);
        var weeklyReset = start.AddDays(2);
        var clock = new FakeTimeProvider(start);
        var fake = new FakeProbingSessions
        {
            Behaviour = () =>
            [
                Fixtures.UsageReport([("session", 100, sessionReset.ToString("O")), ("weekly_all", 100, weeklyReset.ToString("O"))]),
                Fixtures.Result(turns: 0),
            ],
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime with { Clock = clock, Sessions = fake }).RunAsync(
            ["--interval", "1"], cts.Token);

        await DriveUntilAsync(clock, TimeSpan.FromSeconds(1),
            () => Beats(h).Any(b => b.Exhausted == true), "the beat that carries the fresh wait");

        cts.Cancel();
        await running;

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        var beat = Beats(h).First(b => b.Exhausted == true);
        Assert.Equal(weeklyReset, beat.ExhaustedUntil);
        Assert.Equal("weekly", beat.ExhaustedWindow);
    }

    [Fact]
    public async Task A_beat_with_no_wait_carries_no_window()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default));

        var beats = Beats(h);
        Assert.NotEmpty(beats);
        Assert.All(beats, b => { Assert.Null(b.ExhaustedUntil); Assert.Null(b.ExhaustedWindow); });
    }

    // ---- The last beat of a night that ended on its own bounds ----

    private static bool SaidStopped(RunnerHeartbeatRequest b) =>
        b.Line?.StartsWith("Stopped:", StringComparison.Ordinal) == true;

    [Fact]
    public async Task A_loop_stopped_by_max_runs_ends_on_a_beat_saying_why()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default));

        Assert.Equal("Stopped: --max-runs 1 reached", Beats(h)[^1].Line);
    }

    [Fact]
    public async Task A_loop_stopped_by_max_tokens_ends_on_a_beat_saying_why()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Replace(
            "POST", "/api/issues/AER-1/work-log", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(Fixtures.WorkLogRow(tokens: 1_200_000), Fixtures.Json));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens", "1M"], default));

        Assert.Equal("Stopped: --max-tokens 1M reached at 1.2M", Beats(h)[^1].Line);
    }

    [Fact]
    public async Task A_nap_ended_by_until_ends_on_a_beat_saying_why()
    {
        using var h = new Harness();
        Assert.True(new NightState
        {
            ExhaustedUntil = DateTimeOffset.UtcNow.AddHours(1),
            UntilAt = DateTimeOffset.UtcNow.AddSeconds(1),
        }.Write(h.Supervised.NightStatePath));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--interval", "1"], default));

        Assert.StartsWith("Stopped: --until", Beats(h)[^1].Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_once_run_sends_no_stopped_beat()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.DoesNotContain(Beats(h), SaidStopped);
    }

    [Fact]
    public async Task A_board_stop_sends_no_stopped_beat()
    {
        using var h = new Harness();
        h.Wire.Json("POST", "/api/runners/sessions", new RunnerInstructionDto("stopping", null, null, null, null));

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync([], default));

        Assert.NotEmpty(Beats(h));
        Assert.DoesNotContain(Beats(h), SaidStopped);
    }

    [Fact]
    public async Task A_restart_sends_no_stopped_beat()
    {
        using var h = new Harness();
        OneTicket(h);
        var resets = 0;
        h.Workspace.Watching = () =>
        {
            if (++resets == 2) h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));
        };

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(h.Supervised).RunAsync([], default));

        Assert.DoesNotContain(Beats(h), SaidStopped);
    }

    [Fact]
    public async Task An_interrupt_sends_no_stopped_beat()
    {
        using var h = new Harness();
        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.Count("POST", Beat) >= 1, "the first beat");
        cts.Cancel();
        await running;

        Assert.DoesNotContain(Beats(h), SaidStopped);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("lots")]
    [InlineData("1.25M")]
    public async Task A_bad_max_tokens_is_refused_before_any_lock_or_beat(string value)
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens", value], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("--max-tokens takes a token count, like 500k or 2M", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_max_tokens_flag_with_no_value_is_refused()
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("--max-tokens takes a token count, like 500k or 2M", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("lots")]
    [InlineData("1.25M")]
    public async Task A_bad_max_tokens_per_hour_is_refused_before_any_lock_or_beat(string value)
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens-per-hour", value], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("--max-tokens-per-hour takes a token count, like 500k or 2M", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_max_tokens_per_hour_flag_with_no_value_is_refused()
    {
        using var h = new Harness();

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens-per-hour"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("--max-tokens-per-hour takes a token count, like 500k or 2M", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_max_tokens_per_hour_is_accepted()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-tokens-per-hour", "200k", "--max-runs", "1"], default));

        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("takes a token count", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_members_siblings_count_against_the_set_budget()
    {
        using var h = new Harness();
        OneTicket(h);
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "ledger.1"), "2 5 0");
            var member = h.Supervised with { SetDir = dir.FullName, Slot = 2 };

            Assert.Equal(0, await new GoToWorkCommand(member).RunAsync(["--max-spend", "6"], default));

            Assert.Single(h.Sessions.Spawned);
            Assert.Contains(h.Say.Said, l => l.Contains("--max-spend 6 reached across the set at $6.50", StringComparison.Ordinal));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_members_siblings_count_against_the_set_run_cap()
    {
        using var h = new Harness();
        OneTicket(h);
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "ledger.1"), "2 5 0");
            var member = h.Supervised with { SetDir = dir.FullName, Slot = 2 };

            Assert.Equal(0, await new GoToWorkCommand(member).RunAsync(["--max-runs", "3"], default));

            Assert.Single(h.Sessions.Spawned);
            Assert.Contains(h.Say.Said, l => l.Contains("--max-runs 3 reached across the set at 3", StringComparison.Ordinal));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_restarted_member_puts_what_it_carried_back_in_the_sets_ledger()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Runs = 1, Spent = 0.5m });
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            // The host recreated the directory, so only the sibling that already
            // re-seeded is in it: 2 + 1 carried is 3, and one more increment is 4.
            File.WriteAllText(Path.Combine(dir.FullName, "ledger.1"), "2 5 0");
            var member = h.Supervised with { SetDir = dir.FullName, Slot = 2 };

            Assert.Equal(0, await new GoToWorkCommand(member).RunAsync(["--max-runs", "4"], default));

            Assert.Single(h.Sessions.Spawned);
            Assert.Contains(h.Say.Said, l => l.Contains("--max-runs 4 reached across the set at 4", StringComparison.Ordinal));
            Assert.Equal((2, 2m, 12_345L), RunnerSet.ReadLedgerTotal(dir.FullName, 1));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_restarted_member_puts_the_tokens_it_carried_back_in_the_sets_ledger()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState { Runs = 1, Tokens = 400_000 });
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            var member = h.Supervised with { SetDir = dir.FullName, Slot = 2 };

            await new GoToWorkCommand(member).RunAsync(["--max-runs", "1"], default);

            Assert.Equal(400_000L, RunnerSet.ReadLedgerTotal(dir.FullName, 1).Tokens);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_restarted_member_puts_the_last_hour_it_carried_back_in_the_sets_ledger()
    {
        using var h = new Harness();
        OneTicket(h);
        var now = new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var recent = new TokenEntry(now - TimeSpan.FromMinutes(10), 400_000);
        Carrying(h, new NightState
        {
            Runs = 1,
            Tokens = 500_000,
            Window = [new TokenEntry(now - TimeSpan.FromMinutes(70), 100_000), recent],
        });
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            var member = h.Supervised with { SetDir = dir.FullName, Slot = 2, Clock = clock };

            await new GoToWorkCommand(member).RunAsync(["--max-runs", "1"], default);

            // The entry an hour and ten minutes old is already out of the window.
            Assert.Equal(new TokenEntry[] { recent }, RunnerSet.ReadLedgerWindow(dir.FullName, 1));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_hour_a_night_was_given_is_the_hour_it_was_given_and_not_one_re_read_after_midnight()
    {
        using var h = new Harness();
        OneTicket(h);

        // `--until 23:59` typed at 23:58 and restarted at 00:01 re-reads as
        // 23:59 tomorrow, which adds a day to the night. The instant is carried,
        // so it is the one it always was - and it has now gone by.
        Carrying(h, new NightState
        {
            Runs = 1,
            UntilAt = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
        });

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync(["--until", "23:59"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--until 23:59 has come", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_tally_at_the_end_is_the_whole_night_and_says_how_many_times_it_came_back()
    {
        using var h = new Harness();
        OneTicket(h);
        Carrying(h, new NightState
        {
            Runs = 2,
            Spent = 5m,
            Restarts = 1,
            Started = DateTimeOffset.UtcNow.AddHours(-2),
            Moved = ["hatch:   moved    AER-9  landed earlier"],
        });

        await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "3"], default);

        // Every increment, the whole spend, and the elapsed time measured from
        // the first incarnation's start rather than this one's.
        Assert.Contains(h.Say.Said, l => l.Contains("3 increment(s) in 2h", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("$6.50, 12k tokens, 1 restart(s)", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("moved    AER-9", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("let go   AER-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_night_with_no_restarts_in_it_reads_exactly_as_it_always_did()
    {
        using var h = new Harness();
        OneTicket(h);

        await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1"], default);

        Assert.Contains(h.Say.Said, l => l.Contains("1 increment(s) in", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("restart(s)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Three_ways_of_not_restarting_at_all()
    {
        // The source changes under every one of these, and none of them comes
        // back as the new version.
        foreach (var (what, args, supervised, warns) in (ValueTuple<string, string[], bool, bool>[])
                 [
                     ("--no-restart", ["--no-restart", "--max-runs", "1"], true, false),
                     ("--once", ["--once"], true, false),
                     ("no supervisor", ["--max-runs", "1"], false, true),
                 ])
        {
            using var h = new Harness();
            OneTicket(h);
            h.Workspace.Watching = () => h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));

            var runtime = supervised ? h.Supervised : h.Runtime;

            Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(args, default));
            Assert.Single(h.Sessions.Spawned);
            Assert.DoesNotContain(h.Say.Said, l => l.Contains("restarting", StringComparison.Ordinal));
            Assert.False(File.Exists(h.NightState));

            // A runner started by hand never even reads its own source: there is
            // nobody standing over it to build the new one.
            if (!supervised) Assert.Equal(0, h.Self.Taken);

            var mentionsWarning = h.Say.Said.Any(l => l.Contains("will not rebuild or restart itself", StringComparison.Ordinal));
            Assert.Equal(warns, mentionsWarning);
        }
    }

    // ---- --workspace: cloning what the board binds (HA-19) ----

    private static Runtime WithWorkspace(Harness h, string workspace) =>
        h.Runtime with { Settings = h.Runtime.Settings with { Workspace = workspace } };

    [Fact]
    public async Task A_default_workspace_held_by_another_loop_is_served_around_not_refused()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var workspace = Path.Combine(h.Temp, "default-workspace");
        using var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        var runtime = h.Runtime with { Settings = h.Runtime.Settings.WithWorkspace(workspace, defaulted: true) };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Contains(
            h.Say.Complained,
            l => l.Contains("this run will not clone", StringComparison.Ordinal)
                 && l.Contains(Environment.ProcessId.ToString(), StringComparison.Ordinal)
                 && l.Contains("elsewhere-checkout", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("already running", StringComparison.Ordinal));
        Assert.DoesNotContain("clones=true", Assert.Single(h.Wire.To("GET", Queue)).Query);

        // The heartbeat says the same: a run that gave way declares no clones.
        var beat = h.Wire.To("POST", "/api/runners/sessions")[0];
        Assert.False(beat.Read<RunnerHeartbeatRequest>().Clones);
    }

    [Fact]
    public async Task A_workspace_somebody_chose_that_another_loop_holds_is_still_refused()
    {
        using var h = new Harness();

        var workspace = Path.Combine(h.Temp, "chosen-workspace");
        using var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        var runtime = h.Runtime with { Settings = h.Runtime.Settings.WithWorkspace(workspace, defaulted: false) };

        Assert.Equal(1, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains(workspace, StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains(Environment.ProcessId.ToString(), StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("elsewhere-checkout", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("hatch config --here --workspace", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));
    }

    [Fact]
    public async Task Workspace_off_on_the_command_line_declares_no_clones_even_where_a_workspace_is_set()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var workspace = Path.Combine(h.Temp, "set-workspace");
        Directory.CreateDirectory(workspace);

        Assert.Equal(
            0, await new GoToWorkCommand(WithWorkspace(h, workspace)).RunAsync(["--once", "--workspace", "off"], default));

        Assert.DoesNotContain("clones=true", Assert.Single(h.Wire.To("GET", Queue)).Query);
        Assert.Empty(h.Clone.Requested);
    }

    [Fact]
    public async Task A_default_workspace_that_the_standing_checkout_sits_in_gives_way_to_a_named_repo()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        // --repo names a clone that lives under the default workspace: a
        // conflict the person never made, so the run serves it and goes on.
        var workspace = Path.Combine(h.Temp, "default-workspace");
        var clone = Path.Combine(workspace, "example.test", "owner", "repo");
        Directory.CreateDirectory(clone);
        Git(clone, "init", "--quiet");
        Git(clone, "remote", "add", "origin", "https://example.test/owner/repo.git");

        var runtime = h.Runtime with { Settings = h.Runtime.Settings.WithWorkspace(workspace, defaulted: true) };

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once", "--repo", clone], default));

        Assert.DoesNotContain(h.Say.Complained, l => l.Contains("one contains the other", StringComparison.Ordinal));
        var query = Assert.Single(h.Wire.To("GET", Queue)).Query;
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/owner/repo.git")}", query);
        Assert.DoesNotContain("clones=true", query);
    }

    [Fact]
    public async Task A_workspace_holding_two_prior_clones_is_served_and_their_remotes_declared_with_clones_true()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var workspace = Path.Combine(h.Temp, "clones");
        var a = Path.Combine(workspace, "example.test", "owner", "a");
        var b = Path.Combine(workspace, "example.test", "owner", "b");
        Directory.CreateDirectory(a);
        Git(a, "init", "--quiet");
        Git(a, "remote", "add", "origin", "https://example.test/owner/a.git");
        Directory.CreateDirectory(b);
        Git(b, "init", "--quiet");
        Git(b, "remote", "add", "origin", "https://example.test/owner/b.git");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once", "--workspace", workspace], default));

        var call = Assert.Single(h.Wire.To("GET", Queue));
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/owner/a.git")}", call.Query);
        Assert.Contains($"remote={Uri.EscapeDataString("https://example.test/owner/b.git")}", call.Query);
        Assert.Contains("clones=true", call.Query);

        // Nothing was cloned: both were already there.
        Assert.Empty(h.Clone.Requested);
    }

    [Fact]
    public async Task Clones_is_absent_from_the_queue_read_without_a_workspace()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var call = Assert.Single(h.Wire.To("GET", Queue));
        Assert.DoesNotContain("clones=true", call.Query);
    }

    [Fact]
    public async Task A_primary_with_no_local_checkout_is_cloned_after_the_claim_and_before_the_reset_then_spawned_there()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = WithWorkspace(h, workspace);

        var repo = Fixtures.Repository(
            "https://example.test/owner/repo.git", canonical: "example.test/owner/repo", primary: true, matchedRemote: null);

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        var claimedByThen = false;
        h.Workspace.Watching = () => claimedByThen = h.Wire.Count("POST", "/api/issues/AER-1/claim") == 1;

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        var expected = Checkouts.PathFor(workspace, "example.test/owner/repo");
        var cloned = Assert.Single(h.Clone.Requested);
        Assert.Equal("https://example.test/owner/repo.git", cloned.Remote);
        Assert.Equal(expected, cloned.Path);

        Assert.True(claimedByThen, "the clone happened before the workspace was reset, but after the claim");
        Assert.Contains(expected, h.Workspace.Prepared);

        var spawned = Assert.Single(h.Sessions.Spawned);
        Assert.Equal(expected, spawned.Root);
    }

    [Fact]
    public async Task A_remote_bound_by_two_projects_across_a_whole_night_is_cloned_once()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = WithWorkspace(h, workspace);

        var repo = Fixtures.Repository(
            "https://example.test/owner/shared.git", canonical: "example.test/owner/shared", primary: true, matchedRemote: null);

        h.Wire.Once(
            "GET", Queue, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Row("AER-1"), Fixtures.Row("AER-2") }, Fixtures.Json));
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-2") });

        foreach (var key in new[] { "AER-1", "AER-2" })
        {
            h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
            h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
            h.Wire.Json("GET", $"/api/work/{key}", Fixtures.Work(key, repositories: [repo]));
            h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
            h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
            h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());
        }

        Assert.Equal(0, await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "2"], default));

        Assert.Single(h.Clone.Requested);
        Assert.Equal(2, h.Sessions.Spawned.Count);
    }

    [Fact]
    public async Task A_failed_clone_releases_the_lease_comments_the_ticket_walks_on_and_three_end_the_night()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = WithWorkspace(h, workspace);

        h.Clone.Error = "fatal: could not read from remote repository.";

        // All three clear at once, so the walk inside a single PickAsync call
        // (Attempts = 5) tries all of them - no interval wait needed between
        // passes to reach three failures.
        var keys = new[] { "AER-1", "AER-2", "AER-3" };
        h.Wire.Json("GET", Queue, keys.Select(k => Fixtures.Row(k)).ToArray());

        foreach (var key in keys)
        {
            var repo = Fixtures.Repository(
                $"https://example.test/owner/{key}.git", canonical: $"example.test/owner/{key}",
                primary: true, matchedRemote: null);

            h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
            h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
            h.Wire.Json("GET", $"/api/work/{key}", Fixtures.Work(key, repositories: [repo]));
            h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
            h.Wire.Json($"POST", $"/api/issues/{key}/comments",
                new CommentDto(1, "hatch", "noted", "comment", null, null, DateTimeOffset.UnixEpoch));
        }

        // A short interval: the walk records all three failures inside its one
        // pass, so only the wait before the loop notices `ShouldStop` is real.
        await new GoToWorkCommand(runtime).RunAsync(["--interval", "1"], default);

        Assert.Empty(h.Sessions.Spawned);
        foreach (var key in keys)
        {
            Assert.Single(h.Wire.To("POST", $"/api/issues/{key}/claim"));
            Assert.Single(h.Wire.To("DELETE", $"/api/issues/{key}/claim"));

            var comment = Assert.Single(h.Wire.To("POST", $"/api/issues/{key}/comments"));
            var body = comment.Read<CommentCreateRequest>().Body;
            Assert.Contains("could not clone", body, StringComparison.Ordinal);
            Assert.Contains("fatal: could not read from remote repository.", body, StringComparison.Ordinal);
        }

        Assert.Equal(3, h.Clone.Requested.Count);
        Assert.Contains(h.Say.Said, l => l.Contains("three increments in a row failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_lock_held_on_the_workspace_itself_refuses_a_second_loop_naming_it()
    {
        using var h = new Harness();
        var workspace = Path.Combine(h.Temp, "clones");
        Directory.CreateDirectory(workspace);
        var runtime = WithWorkspace(h, workspace);

        using var held = WorkspaceLock.Take(workspace, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(1, await new GoToWorkCommand(runtime).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Complained, l => l.Contains(workspace, StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains(Environment.ProcessId.ToString(), StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("elsewhere-checkout", StringComparison.Ordinal));
        Assert.Contains(h.Say.Complained, l => l.Contains("hatch config --here --workspace", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Route != "GET /api/me"));

        // The standing checkout's own lock was released on the way out, same as
        // any other refusal before a claim: this loop never got past the door.
        using var retaken = LoopLock.Take(h.Root, h.Temp, out var refusal);
        Assert.NotNull(retaken);
        Assert.Equal("", refusal);
    }

    [Fact]
    public async Task A_workspace_lock_whose_owner_is_gone_is_cleared_and_the_run_clones()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var workspace = Path.Combine(h.Temp, "clones");
        Directory.CreateDirectory(workspace);

        // A pid no process can have: the lock a crashed loop left behind.
        var stale = WorkspaceLock.PathFor(workspace, h.Temp);
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "pid"), int.MaxValue.ToString());

        Assert.Equal(0, await new GoToWorkCommand(WithWorkspace(h, workspace)).RunAsync(["--once"], default));

        Assert.Contains("clones=true", Assert.Single(h.Wire.To("GET", Queue)).Query);
        using var retaken = WorkspaceLock.Take(workspace, h.Root, h.Temp, out _);
        Assert.NotNull(retaken);
    }

    [Fact]
    public async Task Two_loops_on_two_workspaces_do_not_meet()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var first = Path.Combine(h.Temp, "clones-a");
        var second = Path.Combine(h.Temp, "clones-b");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);

        using var held = WorkspaceLock.Take(first, "elsewhere-checkout", h.Temp, out _);
        Assert.NotNull(held);

        Assert.Equal(0, await new GoToWorkCommand(WithWorkspace(h, second)).RunAsync(["--once"], default));

        Assert.DoesNotContain(h.Say.Complained, l => l.Contains(first, StringComparison.Ordinal));
        Assert.DoesNotContain(h.Say.Complained, l => l.Contains(second, StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_loop_on_one_workspace_takes_the_lock_for_the_night_and_releases_it()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        var workspace = Path.Combine(h.Temp, "clones");
        Directory.CreateDirectory(workspace);

        Assert.Equal(0, await new GoToWorkCommand(WithWorkspace(h, workspace)).RunAsync(["--once"], default));

        Assert.Contains("clones=true", Assert.Single(h.Wire.To("GET", Queue)).Query);
        using var retaken = WorkspaceLock.Take(workspace, h.Root, h.Temp, out _);
        Assert.NotNull(retaken);
    }

    [Fact]
    public async Task A_loop_that_restarts_into_its_new_source_releases_the_workspace_lock()
    {
        using var h = new Harness();
        OneTicket(h);

        var workspace = Path.Combine(h.Temp, "clones");
        Directory.CreateDirectory(workspace);

        var resets = 0;
        h.Workspace.Watching = () =>
        {
            if (++resets == 2) h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));
        };

        var runtime = h.Supervised with { Settings = h.Supervised.Settings with { Workspace = workspace } };

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(runtime).RunAsync([], default));

        // The exit that hands the night to the next incarnation is a way out
        // like any other: the lock is gone before the process is.
        using var retaken = WorkspaceLock.Take(workspace, h.Root, h.Temp, out _);
        Assert.NotNull(retaken);
    }

    [Fact]
    public async Task Without_a_workspace_a_primary_matching_nothing_ends_changed_under_us_with_no_clone_attempted()
    {
        using var h = new Harness();
        var repo = Fixtures.Repository("https://example.test/elsewhere.git", primary: true, matchedRemote: null);

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Clone.Requested);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    // ---- The banners and the readout's facts (HA-121, HA-122) ----

    [Fact]
    public async Task An_increment_opens_and_closes_with_a_banner_and_the_readout_learns_who_it_works_for()
    {
        using var h = new Harness();
        OneTicket(h);

        // Not --once: that sends one heartbeat and reads nothing back, which is
        // no place to see the "for" name arrive. MaxRuns echoes the flag this
        // process started with, the way a real server's first-seen seed does -
        // folding back a bare null would clear the cap this test relies on to
        // end the loop.
        h.Wire.Json("POST", "/api/runners/sessions",
            new RunnerInstructionDto("running", null, 1, null, null, "Nathan", Drives: ["AER"]));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], default));

        // OneTicket's own stub answers the same "In Review" for the picked
        // ticket and for the reread, so this increment is a stall rather than a
        // move - the glyph logic itself has its own tests in BannerTests.cs;
        // this one is only about the wiring, that a banner opened and closed
        // and that the readout heard who the runner works for.
        Assert.Contains(h.Say.Said, l => l.StartsWith("🥚🥚🥚🥚🥚 STARTING WORK ON AER-1", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("STOPPING WORK ON AER-1", StringComparison.Ordinal));

        var snapshot = h.Runtime.Readout.Snapshot();
        Assert.Equal("Nathan", snapshot.Runner.ForName);
        Assert.Equal(1, snapshot.Runner.NightRuns);
        Assert.Null(snapshot.Increment);
        Assert.True(h.Runtime.Readout.Drives("AER"));
    }

    // ---- HA-245: a branch on origin nobody can find a pull request for ----

    /// <summary>
    /// The same shape <see cref="A_pass_that_moves_its_ticket_releases_the_claim_worked"/>
    /// uses - a dispatch that starts in progress and a post-run read that
    /// lands wherever the test wants - plus the branch and pull request
    /// HA-245's guard is judged by.
    /// </summary>
    private static void UnpublishedBoard(
        Harness h, string key = "AER-1", string endsIn = "In Review", bool endsInReview = true,
        bool branchOnOrigin = true, string? pullRequest = null, int letGo = 0,
        string? landing = null, IReadOnlyList<LandingDto>? landings = null, bool waiting = false,
        WaitingPullRequestDto? waitingPullRequest = null)
    {
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row(key) });
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);

        h.Wire.Once(
            "GET", $"/api/work/{key}", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                Fixtures.Work(key, from: "In Progress", to: "In Review", letGo: letGo, landing: landing), Fixtures.Json));
        h.Wire.Json("GET", $"/api/work/{key}", Fixtures.Work(key, from: endsIn, to: endsIn, inReview: endsInReview));

        h.Wire.Json("GET", $"/api/issues/{key}", Fixtures.Issue(key, pullRequestUrl: pullRequest, landings: landings) with
        {
            WaitingPullRequest = waitingPullRequest ?? (waiting
                ? new WaitingPullRequestDto("AER-1 Pr: a thing", "body", "aer-1-thing", new string('b', 40), null, "a runner", "gh is signed out", DateTimeOffset.UnixEpoch)
                : null),
        });
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", $"/api/issues/{key}/comments", Fixtures.Comment());
        h.Wire.Json("PUT", $"/api/issues/{key}/merge-check", Fixtures.MergeCheck());

        if (branchOnOrigin)
            h.Workspace.FoundFor[h.Root] =
                new Verdict(MergeVerdicts.Clean, "main", new string('a', 40), "aer-1-thing", new string('b', 40), []);
    }

    private static List<CommentCreateRequest> UnpublishedComments(Harness h, string key = "AER-1") =>
        h.Wire.To("POST", $"/api/issues/{key}/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();

    [Fact]
    public async Task A_branch_on_origin_with_no_pull_request_is_noted_once_and_released_dropped()
    {
        using var h = new Harness();
        UnpublishedBoard(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var written = UnpublishedComments(h);
        Assert.Single(written);
        Assert.DoesNotContain(written, c => c.Kind == "question");
        Assert.Contains("no pull request recorded", written[0].Body, StringComparison.Ordinal);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_second_occurrence_in_a_row_adds_a_question_whose_labels_are_not_the_stall_pair()
    {
        using var h = new Harness();
        UnpublishedBoard(h, letGo: 1);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var written = UnpublishedComments(h);
        Assert.Equal(2, written.Count);
        Assert.Equal("question", written[1].Kind);

        var options = written[1].Options!;
        Assert.Contains(options, o => o.Label == Unpublished.Recorded);
        Assert.Contains(options, o => o.Label == Unpublished.NotNeeded);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_waiting_pull_request_counts_as_published_and_the_increment_is_worked()
    {
        using var h = new Harness();
        UnpublishedBoard(h, waiting: true);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(UnpublishedComments(h));
        Assert.DoesNotContain(UnpublishedComments(h), c => c.Kind == "question");
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    private static WaitingPullRequestDto WrittenBy(string runner, DateTimeOffset at) =>
        new("AER-1 Pr: a thing", "body", "aer-1-thing", new string('b', 40), null, runner, "gh said: bad credentials", at);

    [Fact]
    public async Task A_pull_request_this_runner_left_waiting_names_the_forge_on_the_release()
    {
        using var h = new Harness();
        UnpublishedBoard(h, waitingPullRequest: WrittenBy(h.Runtime.RunnerName, DateTimeOffset.UtcNow.AddHours(1)));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
        Assert.Contains("failure=forge", released.Query, StringComparison.Ordinal);
        Assert.Contains($"failureWhy={Uri.EscapeDataString("gh said: bad credentials")}", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_waiting_pull_request_from_an_earlier_increment_names_no_failure()
    {
        using var h = new Harness();
        UnpublishedBoard(h, waitingPullRequest: WrittenBy(h.Runtime.RunnerName, DateTimeOffset.UnixEpoch));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("failure", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_waiting_pull_request_another_runner_wrote_names_no_failure()
    {
        using var h = new Harness();
        UnpublishedBoard(h, waitingPullRequest: WrittenBy("another:/checkout", DateTimeOffset.UtcNow.AddHours(1)));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.DoesNotContain("failure", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pull_request_already_recorded_means_the_guard_never_fires()
    {
        using var h = new Harness();
        UnpublishedBoard(h, pullRequest: "https://forge.example/pulls/1");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_trunk_landing_ticket_with_no_landing_recorded_is_noted_once_and_released_dropped()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false, landing: Landings.Trunk);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var written = UnpublishedComments(h);
        Assert.Single(written);
        Assert.DoesNotContain(written, c => c.Kind == "question");
        Assert.Contains("no landing recorded", written[0].Body, StringComparison.Ordinal);
        Assert.Contains("hatch landed", written[0].Body, StringComparison.Ordinal);
        Assert.DoesNotContain("pull request", written[0].Body, StringComparison.Ordinal);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_second_occurrence_in_a_row_on_a_trunk_landing_ticket_asks_with_landing_labelled_options()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false, landing: Landings.Trunk, letGo: 1);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var written = UnpublishedComments(h);
        Assert.Equal(2, written.Count);
        Assert.Equal("question", written[1].Kind);

        var options = written[1].Options!;
        Assert.Contains(options, o => o.Label == Unpublished.Landed);
        Assert.Contains(options, o => o.Label == Unpublished.LandingNotNeeded);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_trunk_landing_ticket_with_a_landing_recorded_means_the_guard_never_fires()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false, landing: Landings.Trunk, landings: [Fixtures.Landing()]);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_trunk_landing_ticket_with_a_landing_recorded_is_never_flagged_even_with_a_branch_on_origin()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: true, landing: Landings.Trunk, landings: [Fixtures.Landing()]);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    /// <summary>Acceptance criterion 5: a ticket with no branch at all never reaches this guard.</summary>
    [Fact]
    public async Task No_branch_on_origin_at_all_means_the_guard_never_fires()
    {
        using var h = new Harness();
        UnpublishedBoard(h, branchOnOrigin: false);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Moving_somewhere_that_is_not_the_review_column_never_fires_the_guard()
    {
        using var h = new Harness();
        UnpublishedBoard(h, endsIn: "Backlog", endsInReview: false);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Empty(UnpublishedComments(h));
        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=worked", released.Query, StringComparison.Ordinal);
    }

    /// <summary>A conflict increment that resolves is judged by its branch exactly like an ordinary move.</summary>
    [Fact]
    public async Task A_resolved_conflict_with_a_branch_on_origin_and_no_pull_request_fires_the_guard_too()
    {
        using var h = new Harness();
        const string key = "AER-1";
        h.Wire.Json("GET", Queue, new[] { Fixtures.ConflictRow(key) });
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", $"/api/work/{key}", Fixtures.ConflictWork(key) with { InReview = true });
        h.Wire.Json("GET", $"/api/issues/{key}", Fixtures.Issue(key));
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());
        h.Wire.Json("POST", $"/api/issues/{key}/comments", Fixtures.Comment());
        h.Wire.Json("PUT", $"/api/issues/{key}/merge-check", Fixtures.MergeCheck());

        // Conflicted before the session, clean after it - a session that
        // resolved the merge and pushed, but never opened a pull request.
        h.Workspace.Verdicts[(h.Root, key)] =
            new Verdict(MergeVerdicts.Conflicted, "main", new string('a', 40), "aer-1-thing", new string('b', 40), ["a.txt"]);
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            h.Workspace.Verdicts[(h.Root, key)] =
                new Verdict(MergeVerdicts.Clean, "main", new string('c', 40), "aer-1-thing", new string('b', 40), []);
            return Task.FromResult(new SessionResult(0, ""));
        };
        h.Workspace.FoundFor[h.Root] =
            new Verdict(MergeVerdicts.Clean, "main", new string('c', 40), "aer-1-thing", new string('b', 40), []);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Contains(h.Say.Said, l => l.Contains("conflicts with main resolved", StringComparison.Ordinal));

        var written = UnpublishedComments(h, key);
        Assert.Single(written);

        var released = Assert.Single(h.Wire.To("DELETE", $"/api/issues/{key}/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    /// <summary>
    /// An ordinary stall - the ticket left where it found it - must never
    /// also trip this guard, even with a branch on origin and no pull
    /// request: the two guards' conditions are mutually exclusive, and the
    /// existing stall guard owns this case on its own.
    /// </summary>
    [Fact]
    public async Task A_genuine_stall_never_also_trips_the_unpublished_guard()
    {
        using var h = new Harness();

        // An ordinary advance that starts and ends in review - the same
        // column both before and after, which is a stall - with a branch on
        // origin and no pull request all the same.
        UnpublishedBoard(h, endsIn: "In Review", endsInReview: true);
        h.Wire.Replace(
            "GET", "/api/work/AER-1", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(
                Fixtures.Work("AER-1", from: "In Review", to: "In Review", inReview: true), Fixtures.Json));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        var written = UnpublishedComments(h);
        Assert.Single(written);
        Assert.Contains("where it found it and let it go", written[0].Body, StringComparison.Ordinal);
        Assert.DoesNotContain("pull request", written[0].Body, StringComparison.Ordinal);

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=dropped", released.Query, StringComparison.Ordinal);
    }

    /// <summary>
    /// A key whose owner's scope reaches no project has no board to ask: one
    /// sentence, a clean exit, and nothing taken - no queue read, no claim, no
    /// workspace reset, no session.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_whose_scope_reaches_no_project_says_so_and_takes_nothing(bool mine)
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("GET", "/api/me", new MeDto("key", "Riker", null, true, false, false, null, new MeScopeDto("none", [])));

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(mine ? ["--once", "--mine"] : ["--once"], default));

        Assert.Contains(NoScope.Sentence, h.Say.Complained);
        Assert.Equal(["GET /api/me"], h.Wire.Calls.Select(c => c.Route));
        Assert.Empty(h.Wire.To("GET", Queue));
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Empty(h.Workspace.Prepared);
        Assert.Empty(h.Sessions.Spawned);
    }

    // ---- Following the board's build (HA-2634) ----

    private static readonly string BoardRevision = new('b', 40);

    internal static RunnerInstructionDto OnBuild(
        string compare = RunnerBuildComparisons.Behind, string? revision = null, int? maxRuns = 1,
        string? download = "/api/runner/download/linux-x64", string? sha = "abc123") =>
        new("running", null, maxRuns, null, null, BoardBuild: new RunnerBoardBuildDto(revision ?? BoardRevision, 4127, compare, download, sha));

    internal static Runtime Downloaded(Harness h, int version = Launcher.Version) =>
        h.Supervised with { Launcher = Launched(version), CliRevision = new FakeCliRevision(new string('a', 40), 4000) };

    private static bool Claimed(Harness h) => h.Wire.To("POST", "/api/issues/AER-1/claim").Count > 0;

    [Fact]
    public async Task A_loop_told_it_is_behind_asks_for_the_board_build_and_exits_75_taking_no_ticket()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild());

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(Downloaded(h)).RunAsync([], default));

        var request = BuildHandoff.Take(h.Temp);
        Assert.NotNull(request);
        Assert.Equal(h.Runtime.Settings.Base, request.Origin);
        Assert.Equal(BoardRevision, request.Revision);
        Assert.Equal(4127, request.Sequence);
        Assert.Equal("/api/runner/download/linux-x64", request.Download);
        Assert.Equal("abc123", request.Sha256);
        Assert.False(string.IsNullOrEmpty(request.Rid));

        Assert.NotNull(NightState.Read(h.NightState));
        Assert.Empty(h.Wire.To("GET", Queue));
        Assert.False(Claimed(h));
        Assert.Empty(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("the board is on build bbbbbbbb (4127) - restarting to come back as it", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_paused_loop_follows_its_board_too()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild() with { State = RunnerStates.Paused });

        Assert.Equal(GoToWorkCommand.RestartExitCode, await new GoToWorkCommand(Downloaded(h)).RunAsync([], default));

        Assert.NotNull(BuildHandoff.Take(h.Temp));
    }

    [Fact]
    public async Task A_loop_that_is_not_behind_takes_its_ticket()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h)).RunAsync([], default));

        Assert.Null(BuildHandoff.Take(h.Temp));
        Assert.True(Claimed(h));
    }

    [Fact]
    public async Task A_board_that_is_ahead_is_followed_only_after_ten_minutes()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild(RunnerBuildComparisons.Ahead));

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h)).RunAsync([], default));

        Assert.Null(BuildHandoff.Take(h.Temp));
        Assert.True(Claimed(h));
    }

    [Fact]
    public async Task A_loop_with_no_launcher_never_asks_whatever_it_is_told()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild());

        Assert.Equal(0, await new GoToWorkCommand(h.Supervised).RunAsync([], default));

        Assert.Null(BuildHandoff.Take(h.Temp));
        Assert.True(Claimed(h));
        Assert.Null(BuildHandoff.Answered(h.Temp));
    }

    [Fact]
    public async Task A_loop_run_with_no_restart_never_asks()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild());

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h)).RunAsync(["--no-restart"], default));

        Assert.Null(BuildHandoff.Take(h.Temp));
        Assert.True(Claimed(h));
    }

    [Fact]
    public async Task A_once_run_never_asks()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild());

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h)).RunAsync(["--once"], default));

        Assert.Null(BuildHandoff.Take(h.Temp));
    }

    [Fact]
    public async Task A_launcher_too_old_to_change_build_is_told_of_once_and_the_loop_carries_on()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild(maxRuns: 2));

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h, version: 1)).RunAsync(["--max-runs", "2"], default));

        Assert.Null(BuildHandoff.Take(h.Temp));
        Assert.True(Claimed(h));
        Assert.Single(h.Say.Said, l => l.Contains("changing build needs 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_build_the_launcher_holds_is_not_asked_for_until_the_hold_lapses()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild());

        var held = new BuildHold();
        held.Never(BoardRevision);
        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h) with { BuildHold = held }).RunAsync([], default));
        Assert.Null(BuildHandoff.Take(h.Temp));
        Assert.True(Claimed(h));

        using var later = new Harness();
        OneTicket(later);
        later.Wire.Json("POST", Beat, OnBuild());
        var lapsed = new BuildHold();
        lapsed.Until(BoardRevision, DateTimeOffset.UtcNow.AddMinutes(-1));

        Assert.Equal(
            GoToWorkCommand.RestartExitCode,
            await new GoToWorkCommand(Downloaded(later) with { BuildHold = lapsed }).RunAsync([], default));
        Assert.NotNull(BuildHandoff.Take(later.Temp));
    }

    [Fact]
    public async Task A_request_that_cannot_be_written_is_one_line_and_no_restart()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, OnBuild());
        // A directory where the request file goes: the write cannot succeed.
        Directory.CreateDirectory(Path.Combine(h.Temp, BuildHandoff.RequestFileName));

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h)).RunAsync([], default));

        Assert.Contains(h.Say.Complained, l => l.Contains("could not be written", StringComparison.Ordinal));
        Assert.True(Claimed(h));
    }

    [Fact]
    public async Task The_first_answered_beat_marks_the_build_answered_once()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));
        // Gone after the first pass: a second write would bring it back.
        AfterTheFirstSession(h, () => File.Delete(Path.Combine(h.Temp, BuildHandoff.AnsweredFileName)));

        Assert.Equal(0, await new GoToWorkCommand(Downloaded(h)).RunAsync(["--max-runs", "2"], default));

        Assert.Null(BuildHandoff.Answered(h.Temp));
        Assert.True(h.Wire.To("POST", Beat).Count > 1);
    }

    [Fact]
    public async Task An_answered_beat_names_the_revision_running()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

        await new GoToWorkCommand(Downloaded(h)).RunAsync([], default);

        Assert.Equal(new string('a', 40), BuildHandoff.Answered(h.Temp));
    }

    [Fact]
    public async Task A_refused_first_beat_still_counts_as_answered()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Reply("POST", Beat, HttpStatusCode.Conflict, "someone is already the runner here");

        await new GoToWorkCommand(Downloaded(h)).RunAsync([], default);

        Assert.Equal(new string('a', 40), BuildHandoff.Answered(h.Temp));
    }

    [Fact]
    public async Task A_beat_that_got_no_answer_is_not_marked_answered()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Reply("POST", Beat, HttpStatusCode.NoContent);

        await new GoToWorkCommand(Downloaded(h)).RunAsync(["--max-runs", "1"], default);

        Assert.Null(BuildHandoff.Answered(h.Temp));
    }

    [Fact]
    public async Task The_launchers_note_is_said_once_at_the_start()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 2, null, null));

        await new GoToWorkCommand(Downloaded(h) with { BuildNote = "hatch: could not move to build bbbbbbbb - a reason" })
            .RunAsync(["--max-runs", "2"], default);

        Assert.Single(h.Say.Said, l => l.Contains("could not move to build bbbbbbbb", StringComparison.Ordinal));
    }

    /// <summary>Starts a program and records which one, so a test sees a launcher change it.</summary>
    private sealed class RecordingChild(Func<int, IReadOnlyDictionary<string, string>, Task<int>> run) : ILaunchedChild
    {
        public List<string> Programs { get; } = [];

        public ILaunchedProcess Start(string program, string[] args, IReadOnlyDictionary<string, string> environment)
        {
            Programs.Add(program);
            return new Done(run(Programs.Count, environment));
        }

        private sealed class Done(Task<int> exited) : ILaunchedProcess
        {
            public Task<int> Exited => exited;

            public void Forward(System.Runtime.InteropServices.PosixSignal signal) { }

            public void WaitForExit(TimeSpan limit) { }

            public void Dispose() { }
        }
    }

    private sealed class KeptBytes(string revision, byte[] bytes) : IBuildFetch
    {
        public int Calls;

        public async Task<Download> DownloadAsync(LauncherBoard board, string path, string destination, CancellationToken ct)
        {
            Calls++;
            await File.WriteAllBytesAsync(destination, bytes, ct);
            return new Download(HttpStatusCode.OK, revision, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), bytes.Length, null);
        }
    }

    [Fact]
    public async Task A_launcher_brings_a_behind_loop_back_as_the_board_build_with_no_ticket_taken_before_it()
    {
        using var h = new Harness();
        OneTicket(h);

        var bytes = "a build"u8.ToArray();
        var first = new string('a', 40);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        var root = Directory.CreateTempSubdirectory("hatch-follow-").FullName;
        try
        {
            var store = new BuildStore(root);
            var fetch = new KeptBytes(BoardRevision, bytes);
            var builds = new LauncherBuilds(
                () => new LauncherBoard(h.Runtime.Settings.Base, h.Runtime.Settings), store, fetch,
                (_, _) => Task.FromResult<string?>(null), TimeProvider.System, TimeSpan.FromMilliseconds(10));

            // The board tells the first build it is behind, and the second nothing.
            h.Wire.Once("POST", Beat, HttpStatusCode.OK,
                System.Text.Json.JsonSerializer.Serialize(OnBuild(sha: sha), Fixtures.Json));
            h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, 1, null, null));

            var ticketsWhenFirstEnded = -1;
            var child = new RecordingChild((n, env) =>
            {
                var runtime = h.Runtime with
                {
                    NightStatePath = env[Launcher.StateVariable],
                    Launcher = LauncherLink.From(env.ToDictionary(e => e.Key, e => (string?)e.Value)),
                    CliRevision = new FakeCliRevision(n == 1 ? first : BoardRevision, 4000 + n),
                };

                return Task.Run(async () =>
                {
                    var code = await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1"], default);
                    if (n == 1) ticketsWhenFirstEnded = h.Wire.To("POST", "/api/issues/AER-1/claim").Count;
                    return code;
                });
            });

            var code = await Launcher.RunAsync(
                ["go-to-work", "--max-runs", "1"], child, "/somewhere/hatch", new LaunchSignals(), forwards: true,
                Launcher.Version, h.Temp, _ => { }, builds);

            Assert.Equal(0, code);
            Assert.Equal(2, child.Programs.Count);
            Assert.Equal("/somewhere/hatch", child.Programs[0]);
            Assert.Equal(Path.Combine(root, "versions", BoardRevision, BuildStore.BinaryName), child.Programs[1]);
            Assert.Equal(1, fetch.Calls);
            Assert.Equal(0, ticketsWhenFirstEnded);
            Assert.Single(h.Sessions.Spawned);

            for (var i = 0; i < 500 && store.Read(h.Runtime.Settings.Base)?.Current != BoardRevision; i++)
                await Task.Delay(10);
            Assert.Equal(BoardRevision, store.Read(h.Runtime.Settings.Base)!.Current);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
        }
    }

    // ---- HA-3653: the loop answers conversations ----

    private const string ConversationsNext = "/api/conversation-turns/next";

    private static string Pieces(Guid turnId) => $"/api/conversation-turns/{turnId}/pieces";

    private static string End(Guid turnId) => $"/api/conversation-turns/{turnId}/end";

    /// <summary>
    /// One queued turn, taken on the first poll and nothing on every one after -
    /// an idle queue too, so the pass itself never has anything to claim.
    /// </summary>
    private static Guid OneTurn(Harness h, string prompt = "what's left on this ticket?")
    {
        h.Wire.Replace("GET", Queue, HttpStatusCode.OK, "[]");

        var turnId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        h.Wire.Once(
            "GET", ConversationsNext, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new ConversationTurnDto(turnId, conversationId, prompt, null), Fixtures.Json));
        h.Wire.Reply("GET", ConversationsNext, HttpStatusCode.NoContent);
        h.Wire.Json("POST", Pieces(turnId), new ConversationPiecesResponse(false));
        h.Wire.Reply("POST", End(turnId), HttpStatusCode.OK);

        return turnId;
    }

    private static Runtime Conversing(Harness h) => h.Runtime with { Adapter = new FakeAdapter { ConverseAnswer = (true, "") } };

    [Fact]
    public async Task A_turn_is_taken_and_its_pieces_and_end_are_posted()
    {
        using var h = new Harness();
        var turnId = OneTurn(h);

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", End(turnId)).Count > 0, "the turn's own end");
        cts.Cancel();
        await running;

        var posted = Assert.Single(h.Wire.To("POST", Pieces(turnId)));
        var pieces = posted.Read<ConversationPiecesRequest>();
        Assert.Contains(pieces.Pieces!, p => p.Kind == TurnPiece.Text && p.Body == "hello");

        var ended = Assert.Single(h.Wire.To("POST", End(turnId))).Read<ConversationEndRequest>();
        Assert.Equal("done", ended.Outcome);
        Assert.Equal(10, ended.Tokens);
        Assert.Equal(0.01m, ended.Cost);
    }

    [Fact]
    public async Task An_agent_that_makes_its_own_session_id_has_none_posted_for_it()
    {
        using var h = new Harness();
        var turnId = OneTurn(h);
        h.Sessions.TurnBehaviour = (_, onPiece, _) =>
        {
            onPiece(new TurnPiece(TurnPiece.Text, "hello"));
            return Task.FromResult(new TurnResult(0, "thread-1", 10, null, null));
        };
        var runtime = h.Runtime with { Adapter = new FakeAdapter { ConverseAnswer = (true, ""), TakesSessionId = false } };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", End(turnId)).Count > 0, "the turn's own end");
        cts.Cancel();
        await running;

        // The board keeps the first id it is given, so a made-up one would stick.
        Assert.Null(Assert.Single(h.Wire.To("POST", Pieces(turnId))).Read<ConversationPiecesRequest>().AgentSessionId);
        Assert.Equal("thread-1", Assert.Single(h.Wire.To("POST", End(turnId))).Read<ConversationEndRequest>().AgentSessionId);
    }

    [Fact]
    public async Task A_paused_loop_still_answers_a_conversation()
    {
        using var h = new Harness();
        var turnId = OneTurn(h);
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("paused", null, null, null, null));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", End(turnId)).Count > 0, "the turn's own end, while paused");
        Assert.Empty(h.Wire.To("GET", Queue));

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task No_conversations_opens_no_read_and_says_why_on_the_beat()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(Conversing(h)).RunAsync(["--no-conversations", "--max-runs", "1"], default));

        Assert.Empty(h.Wire.To("GET", ConversationsNext));
        var last = h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>();
        Assert.Equal(false, last.Conversations);
        Assert.Equal("switched off on this machine (--no-conversations)", last.ConversationsWhy);
    }

    [Fact]
    public async Task An_agent_that_cannot_converse_says_why_on_the_beat_and_opens_no_read()
    {
        using var h = new Harness();
        OneTicket(h);

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime with { Adapter = new FakeAdapter() }).RunAsync(["--max-runs", "1"], default));

        Assert.Empty(h.Wire.To("GET", ConversationsNext));
        var last = h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>();
        Assert.Equal(false, last.Conversations);
        Assert.Equal("Fake Agent cannot hold a conversation yet", last.ConversationsWhy);
    }

    [Fact]
    public async Task Stop_true_cancels_the_turn_and_it_ends_stopped()
    {
        using var h = new Harness();
        var turnId = OneTurn(h);
        h.Wire.Replace("POST", Pieces(turnId), HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new ConversationPiecesResponse(true), Fixtures.Json));

        h.Sessions.TurnBehaviour = async (request, onPiece, ct) =>
        {
            onPiece(new TurnPiece(TurnPiece.Activity, "doing a thing"));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                return new TurnResult(143, request.AgentSessionId, 5, 0.02m, null);
            }

            return new TurnResult(0, request.AgentSessionId, 5, 0.02m, null);
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", End(turnId)).Count > 0, "the stopped turn's own end");
        cts.Cancel();
        await running;

        var ended = Assert.Single(h.Wire.To("POST", End(turnId))).Read<ConversationEndRequest>();
        Assert.Equal("stopped", ended.Outcome);
    }

    [Fact]
    public async Task A_turns_tokens_and_cost_are_carried_on_the_next_beat_and_no_run_is_counted()
    {
        using var h = new Harness();
        var turnId = OneTurn(h);

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "1"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", End(turnId)).Count > 0, "the turn's own end");
        await Harness.Eventually(() => h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>().TokensUsed == 10, "a beat after the turn", withinMs: 10_000);

        cts.Cancel();
        await running;

        var last = h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>();
        Assert.Equal(0, last.Runs);
        Assert.Equal(10, last.TokensUsed);
        Assert.Equal(0.01m, last.Spent);
    }
}
