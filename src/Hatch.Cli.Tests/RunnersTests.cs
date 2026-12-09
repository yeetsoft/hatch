using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>
/// The runner on the board: what it says about itself between increments, and
/// what it does about what comes back.
/// </summary>
/// <remarks>
/// The heartbeat is at the top of a pass, which is the one moment no claim is
/// held - so every one of these is really a test that an instruction lands
/// <em>between</em> increments and never inside one.
/// </remarks>
public sealed class RunnersTests
{
    private const string Queue = "/api/work/queue";
    private const string Review = "/api/work/review";

    /// <summary>Where every heartbeat lands: the key names the runner, so no name rides the path.</summary>
    private const string Beat = "/api/runners/sessions";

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

    /// <summary>What the board answers a heartbeat with, when it has anything to say.</summary>
    private static void Instructs(
        Harness h, string state, string? under = null, int? maxRuns = null,
        decimal? maxSpend = null, DateTimeOffset? untilAt = null, long? maxTokens = null, long? maxTokensPerHour = null) =>
        h.Wire.Json("POST", Beat, new RunnerInstructionDto(state, under, maxRuns, maxSpend, untilAt, MaxTokens: maxTokens, MaxTokensPerHour: maxTokensPerHour));

    private static IReadOnlyList<Call> Beats(Harness h) => h.Wire.To("POST", Beat);

    // ---- Saying hello ----

    [Fact]
    public async Task A_pass_says_it_is_here_before_it_takes_anything()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // The order is the point: the board knows this runner exists before it
        // holds a ticket, so a row that is working something can never be a row
        // nobody has seen. The merge train reads review independently, on its
        // own background clock with no ordering promise relative to the
        // heartbeat, so its calls are not this invariant's concern.
        // Nor is the start's one read of the projects, which asks whether
        // signing could ever let it work any.
        var calls = h.Wire.Calls.Where(c => c.Path != Review && c.Path != "/api/me" && c.Path != "/api/projects").ToList();
        Assert.Equal(Beat, calls[0].Path);
        Assert.True(
            calls.TakeWhile(c => c.Path != "/api/issues/AER-1/claim").Any(c => c.Path == Beat),
            "the runner said it was here before it claimed anything");
    }

    [Fact]
    public async Task The_heartbeat_path_names_no_runner()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(h.Wire.Calls, c => c.Method == "POST" && c.Path.StartsWith("/api/runners/", StringComparison.Ordinal));
        Assert.Equal("/api/runners/sessions", beat.Path);
        Assert.DoesNotContain(Uri.EscapeDataString(h.Runtime.RunnerName), beat.Path);
    }

    [Fact]
    public async Task Two_checkouts_of_one_runner_beat_to_one_path_each_with_its_own_where()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime with { Where = "test:/one" }).RunAsync(["--once"], default);
        await new GoToWorkCommand(h.Runtime with { Where = "test:/two" }).RunAsync(["--once"], default);

        var beats = Beats(h);
        Assert.Equal(2, beats.Count);
        Assert.All(beats, c => Assert.Equal("/api/runners/sessions", c.Path));
        Assert.Equal(["test:/one", "test:/two"], beats.Select(c => c.Read<RunnerHeartbeatRequest>().Where).ToArray());
    }

    [Fact]
    public async Task A_beat_carries_every_checkouts_remote_and_says_it_makes_no_clones()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        var runtime = h.Runtime with
        {
            Checkouts =
            [
                new CheckoutEntry(h.Root, "git@example.com:owner/one.git", Standing: true),
                new CheckoutEntry("/tmp/hatch-test-two", "git@example.com:owner/two.git", Standing: false),
                new CheckoutEntry("/tmp/hatch-test-three", null, Standing: false),
            ],
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();

        // Raw, not canonical - folding two spellings into one is the server's
        // job, and a runner that did it first would be a second place that rule
        // could drift from RemoteIdentity.
        Assert.Equal(["git@example.com:owner/one.git", "git@example.com:owner/two.git"], beat.Remotes);
        Assert.False(beat.Clones);
    }

    [Fact]
    public async Task A_beat_carries_the_adapters_models_when_none_are_set()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal(["haiku", "sonnet", "opus", "fable"], beat.Models);
    }

    [Fact]
    public async Task A_beat_carries_HATCH_MODELS_when_it_was_set_for_the_running_agent()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Models = ["haiku", "sonnet"] } };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal(["haiku", "sonnet"], beat.Models);
    }

    [Fact]
    public async Task A_work_beat_carries_the_models_too()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Models = ["haiku", "sonnet"] } };

        await new WorkCommand(runtime).RunAsync(["AER-1"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal("once", beat.Kind);
        Assert.Equal(["haiku", "sonnet"], beat.Models);
    }

    [Fact]
    public async Task A_beat_with_every_model_narrowed_carries_an_empty_list_rather_than_null()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        // Carried, since a fresh start forgets what was narrowed before it.
        Assert.True(new NightState { Restarts = 1, Narrowed = [new("opus", null)] }.Write(h.NightState));
        var runtime = h.Supervised with { Adapter = new FakeAdapter { Models = ["opus"] } };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal([], beat.Models);
    }

    [Fact]
    public async Task A_beat_from_an_adapter_naming_no_models_carries_null()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        var runtime = h.Runtime with { Adapter = new FakeAdapter { Models = [] } };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Null(beat.Models);
    }

    [Fact]
    public async Task A_beat_ignores_HATCH_MODELS_validated_for_another_agent_than_the_adapter()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        // Settings.Agent stays "claude", the agent the list was validated
        // against; the adapter is another one, as a --agent flag leaves it.
        var runtime = h.Runtime with
        {
            Adapter = new FakeAdapter { Models = ["opus"] },
            Settings = h.Runtime.Settings with { Agent = "claude", Models = ["haiku", "sonnet"] },
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal(["opus"], beat.Models);
    }

    [Fact]
    public async Task A_beat_says_Clones_true_when_a_workspace_is_configured()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        var runtime = h.Runtime with
        {
            Settings = h.Runtime.Settings with { Workspace = Path.Combine(h.Temp, "clones") },
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.True(beat.Clones);
    }

    [Fact]
    public async Task A_beat_after_a_successful_clone_carries_its_own_remote()
    {
        using var h = new Harness();

        // maxRuns echoed back, same as the process started with - otherwise the
        // second beat's answer folds the bound away and the loop never stops.
        Instructs(h, "running", maxRuns: 1);

        var workspace = Path.Combine(h.Temp, "clones");
        var runtime = h.Runtime with { Settings = h.Runtime.Settings with { Workspace = workspace } };

        var repo = Fixtures.Repository(
            "https://example.test/owner/repo.git", canonical: "example.test/owner/repo", primary: true, matchedRemote: null);

        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", repositories: [repo]));
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        await new GoToWorkCommand(runtime).RunAsync(["--max-runs", "1"], default);

        // Three beats: one before the pass that claims and clones, one at the
        // top of the next iteration - which is where --max-runs 1 stops the
        // loop, and so is the one that carries what the pass before it grew
        // the checkouts to - and the stop's own last beat, which carries them too.
        var beats = Beats(h);
        Assert.Equal(3, beats.Count);
        Assert.Contains("https://example.test/owner/repo.git", beats[1].Read<RunnerHeartbeatRequest>().Remotes ?? []);
        var last = beats[^1].Read<RunnerHeartbeatRequest>();
        Assert.Contains("https://example.test/owner/repo.git", last.Remotes ?? []);
    }

    [Fact]
    public async Task A_beat_carries_where_it_runs_from()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal(h.Runtime.Where, beat.Where);
        Assert.Equal(h.Runtime.Adapter.Id, beat.Agent);
    }

    [Fact]
    public async Task A_409_on_the_heartbeat_ends_a_loop_with_the_sentence_and_claims_nothing()
    {
        using var h = new Harness();
        h.Wire.Reply(
            "POST", Beat, HttpStatusCode.Conflict,
            "\"test:/checkout is already the runner on elsewhere:/tree\"");

        Assert.Equal(1, await new GoToWorkCommand(h.Runtime).RunAsync([], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.True(h.Say.Mentions("already the runner on elsewhere:/tree"));
    }

    [Fact]
    public async Task A_409_on_the_heartbeat_ends_work_with_the_sentence_and_claims_nothing()
    {
        using var h = new Harness();
        h.Wire.Reply(
            "POST", Beat, HttpStatusCode.Conflict,
            "\"test:/checkout is already the runner on elsewhere:/tree\"");

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.True(h.Say.Mentions("already the runner on elsewhere:/tree"));
    }

    [Fact]
    public async Task A_500_on_the_heartbeat_is_weather_and_does_not_end_the_night()
    {
        using var h = new Harness();
        OneTicket(h);
        h.Wire.Reply("POST", Beat, HttpStatusCode.InternalServerError, "\"boom\"");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_loop_says_it_is_a_loop_and_carries_the_bounds_it_started_with()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(
            ["--once", "--under", "AER-930", "--max-runs", "4", "--max-spend", "12.50"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();

        // Sent on every beat and written by the server only on the first, which
        // is what makes the row show the flags this process actually started
        // with without a restart undoing somebody's edit.
        Assert.Equal("once", beat.Kind);
        Assert.Equal("AER-930", beat.Under);
        Assert.Equal(4, beat.MaxRuns);
        Assert.Equal(12.50m, beat.MaxSpend);
    }

    [Fact]
    public async Task A_beat_carries_the_token_bounds_it_started_with()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(
            ["--once", "--max-tokens", "2M", "--max-tokens-per-hour", "200k"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal(2_000_000, beat.MaxTokens);
        Assert.Equal(200_000, beat.MaxTokensPerHour);

        // A once beat shares its name with the loop's row, and a fresh tally
        // would blank the totals the loop has reported.
        Assert.Null(beat.TokensUsed);
        Assert.Null(beat.TokensLastHour);
    }

    [Fact]
    public async Task A_loop_beat_carries_the_tokens_it_has_used_and_the_hour_it_is_judged_on()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running", maxRuns: 1, maxTokens: 5_000_000);
        Assert.True(new NightState { Tokens = 1_200_000, Window = [new TokenEntry(DateTimeOffset.UtcNow.AddMinutes(-1), 150_000)] }
            .Write(h.Supervised.NightStatePath));

        await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1", "--max-tokens", "5M"], default);

        var first = Beats(h)[0].Read<RunnerHeartbeatRequest>();
        Assert.Equal("loop", first.Kind);
        Assert.Equal(1_200_000, first.TokensUsed);
        Assert.Equal(150_000, first.TokensLastHour);
    }

    [Fact]
    public async Task Every_pass_says_it_is_here_and_says_what_it_last_did()
    {
        using var h = new Harness();
        OneTicket(h);

        // The cap comes back on the answer, because the board is what a loop's
        // bounds live on once it has a row - the flags only ever seeded it.
        Instructs(h, "running", maxRuns: 2);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "2"], default);

        // Four for two increments: one at the top of each pass, one at the top
        // of the pass that read the cap and stopped, and the stop's own last
        // beat - which is what leaves the row saying how the night ended
        // rather than what it was doing an increment ago.
        var beats = Beats(h);
        Assert.Equal(4, beats.Count);
        Assert.Equal("loop", beats[0].Read<RunnerHeartbeatRequest>().Kind);

        // Each beat after the first carries what the pass before it came to, so
        // a page that cannot see a terminal still reads like one.
        Assert.Contains("AER-1", beats[1].Read<RunnerHeartbeatRequest>().Line);
        Assert.Contains("AER-1", beats[2].Read<RunnerHeartbeatRequest>().Line);
        Assert.Equal("Stopped: --max-runs 2 reached", beats[3].Read<RunnerHeartbeatRequest>().Line);
    }

    [Fact]
    public async Task An_idle_pass_says_what_it_is_waiting_for()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());
        Instructs(h, "running");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal("reading the board", Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>().Line);
    }

    [Fact]
    public async Task A_Hatch_too_old_to_have_the_route_changes_nothing()
    {
        using var h = new Harness();
        OneTicket(h);

        // Nothing stubs the heartbeat, so it 404s the way an older Hatch would.
        // A runner with no instruction is a runner on the flags it started with,
        // which is exactly what it was before any of this existed.
        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(h.Sessions.Spawned);
        Assert.Single(Beats(h));
    }

    // ---- Being told to stop ----

    [Fact]
    public async Task Stopping_ends_the_night_without_taking_another_ticket()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "stopping");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync([], default));

        // Nothing spawned, nothing claimed, and the reason said out loud - a
        // loop that went quiet would read like a crash.
        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("the board asked this runner to stop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stopping_waits_for_the_increment_already_in_flight()
    {
        using var h = new Harness();
        OneTicket(h);

        // Running on the first beat, stopping on the second: the increment the
        // first pass started finishes, is billed, and only then does the loop
        // read the second answer and leave.
        h.Wire.Once("POST", Beat, HttpStatusCode.OK, Answer("running"));
        Instructs(h, "stopping");

        await new GoToWorkCommand(h.Runtime).RunAsync([], default);

        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("the board asked this runner to stop", StringComparison.Ordinal));
    }

    // ---- Being told to hold ----

    [Fact]
    public async Task Paused_keeps_saying_it_is_here_and_takes_nothing()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "paused");

        using var interrupting = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "1"], interrupting.Token);

        // Two beats is the property under test: a paused loop that stopped
        // heartbeating would drift from paused to gone while it was doing
        // exactly what it was asked to.
        await Harness.Eventually(() => Beats(h).Count >= 2, "a paused runner to heartbeat twice");
        await interrupting.CancelAsync();
        await running;

        Assert.Empty(h.Sessions.Spawned);
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("has this runner paused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Set_running_again_it_picks_up_where_it_left_off()
    {
        using var h = new Harness();
        OneTicket(h);

        h.Wire.Once("POST", Beat, HttpStatusCode.OK, Answer("paused"));
        Instructs(h, "running", maxRuns: 1);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "1", "--max-runs", "1"], default);

        // The pause cost one interval and nothing else: no ticket was held
        // through it, and the increment ran on the pass after it.
        Assert.Single(h.Sessions.Spawned);
    }

    // ---- Out of Claude usage ----

    private static void HitsTheLimit(Harness h, string reset = "You've hit your session limit · resets 7:40pm (America/New_York)") =>
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(error: true, said: reset));
            return Task.FromResult(new SessionResult(1, ""));
        };

    [Fact]
    public async Task An_exhausted_loop_takes_nothing_further_and_keeps_heartbeating_the_reset_time()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running");
        HitsTheLimit(h);
        h.Wire.Json("POST", "/api/issues/AER-1/comments", Fixtures.Comment());

        using var interrupting = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "1"], interrupting.Token);

        // Three is the property under test: one to hit the limit, and at least
        // two more that keep saying so instead of trying the board again.
        await Harness.Eventually(() => Beats(h).Count >= 3, "an exhausted runner to heartbeat more than once");
        await interrupting.CancelAsync();
        await running;

        Assert.Single(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Said, l => l.Contains("out of Claude usage", StringComparison.Ordinal));

        // Every beat after the limit says so explicitly - not merely a stale
        // instant left over from the one increment that hit it - so the
        // board's own record clears the moment this stops being true.
        var last = Beats(h)[^1].Read<RunnerHeartbeatRequest>();
        Assert.True(last.Exhausted);
        Assert.NotNull(last.ExhaustedUntil);
    }

    [Fact]
    public async Task A_loop_over_its_hourly_cap_beats_the_instant_it_expects_to_be_under_it_and_null_otherwise()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running", maxTokensPerHour: 200_000);

        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        Assert.True(new NightState { Window = [new TokenEntry(at, 200_000)] }.Write(h.Supervised.NightStatePath));

        using var interrupting = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Supervised).RunAsync(
            ["--interval", "1", "--max-tokens-per-hour", "200k", "--restart-after", "0"], interrupting.Token);

        await Harness.Eventually(() => Beats(h).Count >= 2, "a throttled runner to heartbeat more than once");
        await interrupting.CancelAsync();
        await running;

        Assert.All(
            Beats(h).Select(b => b.Read<RunnerHeartbeatRequest>()),
            b => Assert.Equal(at + TimeSpan.FromHours(1), b.ThrottledUntil));
    }

    [Fact]
    public async Task A_loop_with_no_hourly_cap_beats_no_throttle()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running", maxRuns: 1);

        Assert.True(new NightState { Window = [new TokenEntry(DateTimeOffset.UtcNow.AddMinutes(-1), 200_000)] }
            .Write(h.Supervised.NightStatePath));

        await new GoToWorkCommand(h.Supervised).RunAsync(["--max-runs", "1"], default);

        Assert.All(Beats(h).Select(b => b.Read<RunnerHeartbeatRequest>()), b => Assert.Null(b.ThrottledUntil));
    }

    [Fact]
    public async Task An_exhausted_loop_takes_a_ticket_again_once_the_clock_passes_the_reset()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running", maxRuns: 1);

        // A carried instant two seconds out, against the real clock - close
        // enough that the loop's own one-second interval crosses it after a
        // couple of naps, without a fake clock to pump.
        Assert.True(new NightState { ExhaustedUntil = DateTimeOffset.UtcNow.AddSeconds(2) }
            .Write(h.Supervised.NightStatePath));

        // The age backstop is off, so the wait ends for the reason under test
        // and not for an unrelated one.
        Assert.Equal(
            0,
            await new GoToWorkCommand(h.Supervised).RunAsync(
                ["--interval", "1", "--max-runs", "1", "--restart-after", "0"], default));

        Assert.Single(h.Sessions.Spawned, r => r.Prompt != AgentCheck.Prompt);
    }

    // ---- Being told what it may spend ----

    [Fact]
    public async Task A_cap_set_on_the_board_bounds_a_night_that_was_started_without_one()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running", maxRuns: 1);

        await new GoToWorkCommand(h.Runtime).RunAsync([], default);

        Assert.Single(h.Sessions.Spawned);
        Assert.Contains(h.Say.Said, l => l.Contains("--max-runs 1 reached", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cap_taken_off_on_the_board_takes_it_off_the_loop()
    {
        using var h = new Harness();
        OneTicket(h);

        // The row was seeded with --max-runs 1 and somebody cleared it, so the
        // absence in the answer is an instruction and not a silence. Read the
        // other way - "leave the flag alone" - a cap could never be lifted from
        // the page that set it.
        Instructs(h, "running");

        using var interrupting = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--max-runs", "1"], interrupting.Token);

        await Harness.Eventually(() => h.Sessions.Spawned.Count >= 2, "a second increment past the lifted cap");
        await interrupting.CancelAsync();
        await running;
    }

    [Fact]
    public async Task A_scope_set_on_the_board_is_where_the_next_pass_looks()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "running", under: "AER-930", maxRuns: 1);

        await new GoToWorkCommand(h.Runtime).RunAsync([], default);

        // The queue is read under the epic the board named, though no --under
        // was ever typed at this process.
        Assert.Contains(h.Wire.To("GET", Queue), c => c.Query.Contains("ancestorKey=AER-930", StringComparison.Ordinal));
    }

    // ---- One increment, and out ----

    [Fact]
    public async Task Once_sends_one_beat_and_obeys_nothing()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "stopping");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // There is no second pass for an instruction to apply to, so reading
        // one would only mean skipping the single increment that was asked for.
        Assert.Single(h.Sessions.Spawned);
        Assert.Single(Beats(h));
        Assert.Equal("once", Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>().Kind);
        Assert.DoesNotContain(h.Say.Said, l => l.Contains("asked this runner to stop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Work_says_it_is_here_once_and_reads_nothing_back()
    {
        using var h = new Harness();
        OneTicket(h);
        Instructs(h, "stopping");

        await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default);

        var beat = Assert.Single(Beats(h)).Read<RunnerHeartbeatRequest>();
        Assert.Equal("once", beat.Kind);
        Assert.Equal("one increment on AER-1", beat.Line);
        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_dry_run_says_nothing_because_it_spends_nothing()
    {
        using var h = new Harness();
        OneTicket(h);

        await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default);

        // The same argument the dry run makes about the claim: a run that takes
        // nothing and spends nothing has nothing to say it is doing.
        Assert.Empty(Beats(h));
    }

    private static string Answer(string state) =>
        System.Text.Json.JsonSerializer.Serialize(
            new RunnerInstructionDto(state, null, null, null, null), Fixtures.Json);
}
