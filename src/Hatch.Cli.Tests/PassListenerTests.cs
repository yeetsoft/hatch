using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// The part's own work (HA-4008): a loop the board names takes a pass, runs it, ends it - and the
/// machine the gate shares with a conversation turn.
/// </summary>
public sealed class PassListenerTests
{
    private const string Queue = "/api/work/queue";
    private const string Beat = "/api/runners/sessions";
    private const string PassesNext = "/api/parts/passes/next";

    private static string PassEnd(long id) => $"/api/parts/passes/{id}/end";

    /// <summary>The queue cleared, and the board naming this runner for the part, persistently.</summary>
    private static void NamedForThePart(Harness h)
    {
        h.Wire.Replace("GET", Queue, HttpStatusCode.OK, "[]");
        h.Wire.Json("POST", Beat, new RunnerInstructionDto("running", null, null, null, null, Part: true));
    }

    /// <summary>One queued pass, taken on the first poll and nothing on every one after.</summary>
    private static long OnePass(Harness h, long id = 1, string stage = "glance", string model = "small", string text = "glance text")
    {
        h.Wire.Once(
            "GET", PassesNext, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new PartPassDto(id, stage, model, text), Fixtures.Json));
        h.Wire.Reply("GET", PassesNext, HttpStatusCode.NoContent);
        h.Wire.Reply("POST", PassEnd(id), HttpStatusCode.OK);

        return id;
    }

    private static Runtime TakingPasses(Harness h) => h.Runtime with { Adapter = new FakeAdapter { PassAnswer = (true, "") } };

    [Fact]
    public async Task A_glance_then_a_longer_look_are_both_ended_with_their_stage_tokens_and_cost()
    {
        using var h = new Harness();
        NamedForThePart(h);

        h.Wire.Once(
            "GET", PassesNext, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new PartPassDto(1, "glance", "small", "glance text"), Fixtures.Json));
        h.Wire.Once(
            "GET", PassesNext, HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new PartPassDto(2, "look", "big", "look text"), Fixtures.Json));
        h.Wire.Reply("GET", PassesNext, HttpStatusCode.NoContent);

        h.Wire.Json("POST", PassEnd(1), new PartPassEndDto(null, null, true));
        h.Wire.Reply("POST", PassEnd(2), HttpStatusCode.OK);

        h.Sessions.PassBehaviour = (request, _) =>
            Task.FromResult(new TurnResult(0, "", request.Model == "small" ? 10 : 20, 0.01m, null, Said: "hello"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(TakingPasses(h)).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", PassEnd(2)).Count > 0, "the longer look's own end");
        cts.Cancel();
        await running;

        var glance = Assert.Single(h.Wire.To("POST", PassEnd(1))).Read<PartPassEndRequest>();
        Assert.Equal("glance", glance.Stage);
        Assert.Equal("answered", glance.Outcome);
        Assert.Equal(10, glance.Tokens);
        Assert.Equal(0.01m, glance.Cost);

        var look = Assert.Single(h.Wire.To("POST", PassEnd(2))).Read<PartPassEndRequest>();
        Assert.Equal("look", look.Stage);
        Assert.Equal("answered", look.Outcome);
        Assert.Equal(20, look.Tokens);
    }

    [Fact]
    public async Task An_unnamed_runner_asks_for_no_pass()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(TakingPasses(h)).RunAsync(["--max-runs", "1"], default));

        Assert.Empty(h.Wire.To("GET", PassesNext));
    }

    [Fact]
    public async Task A_once_run_asks_for_no_pass_even_when_named()
    {
        using var h = new Harness();
        NamedForThePart(h);

        Assert.Equal(0, await new GoToWorkCommand(TakingPasses(h)).RunAsync(["--once"], default));

        Assert.Empty(h.Wire.To("GET", PassesNext));
    }

    [Fact]
    public async Task A_loop_beat_says_it_can_take_a_pass()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(TakingPasses(h)).RunAsync(["--max-runs", "1"], default));

        var last = h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>();
        Assert.Equal(true, last.Passes);
        Assert.Null(last.PassesWhy);
    }

    [Fact]
    public async Task A_once_beat_says_nothing_about_passes()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(TakingPasses(h)).RunAsync(["--once"], default));

        var last = h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>();
        Assert.Null(last.Passes);
        Assert.Null(last.PassesWhy);
    }

    [Fact]
    public async Task A_refusing_adapter_says_false_with_its_why()
    {
        using var h = new Harness();
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row("AER-1") });
        h.Wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", "/api/issues/AER-1/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime with { Adapter = new FakeAdapter() }).RunAsync(["--max-runs", "1"], default));

        var last = h.Wire.To("POST", Beat).Last().Read<RunnerHeartbeatRequest>();
        Assert.Equal(false, last.Passes);
        Assert.Equal("Fake Agent cannot take a pass: only Claude can be started with no tools, no settings files and no connector", last.PassesWhy);
    }

    [Fact]
    public async Task A_stop_mid_pass_ends_it_lost()
    {
        using var h = new Harness();
        NamedForThePart(h);
        var passId = OnePass(h);

        var passStarted = new TaskCompletionSource();
        h.Sessions.PassBehaviour = async (_, ct) =>
        {
            passStarted.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                return new TurnResult(143, "", 0, null, null);
            }

            return new TurnResult(0, "", 0, null, null, Said: "hello");
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(TakingPasses(h)).RunAsync(["--interval", "3600"], cts.Token);

        await passStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        await running;

        var ended = Assert.Single(h.Wire.To("POST", PassEnd(passId))).Read<PartPassEndRequest>();
        Assert.Equal("lost", ended.Outcome);
        Assert.Equal("the loop stopped", ended.Error);
    }

    [Fact]
    public async Task A_usage_limit_ends_the_pass_with_that_reason_and_the_loop_carries_on()
    {
        using var h = new Harness();
        NamedForThePart(h);
        var passId = OnePass(h);

        h.Sessions.PassBehaviour = (_, _) => Task.FromResult(new TurnResult(1, "", 3, 0.02m, "usage limit hit"));

        var resetAt = DateTimeOffset.UtcNow.AddHours(1);
        var adapter = new FakeAdapter { PassAnswer = (true, ""), Limit = new UsageLimit.Recognised(resetAt, true, "session") };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime with { Adapter = adapter }).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", PassEnd(passId)).Count > 0, "the pass's own end");

        var ended = Assert.Single(h.Wire.To("POST", PassEnd(passId))).Read<PartPassEndRequest>();
        Assert.Equal("failed", ended.Outcome);
        Assert.Equal(3, ended.Tokens);
        Assert.Equal(0.02m, ended.Cost);
        Assert.Contains("out of Fake Agent usage until", ended.Error);

        // The loop is still up afterwards - beating, not crashed.
        await Task.Delay(100);
        Assert.False(running.IsCompleted, "the loop must carry on after a pass ends on a usage limit");

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task A_pass_that_waits_5_minutes_for_a_turns_gate_ends_lost()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        NamedForThePart(h);

        var turnId = Guid.NewGuid();
        var conversationId = Guid.NewGuid();
        h.Wire.Once(
            "GET", "/api/conversation-turns/next", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(new ConversationTurnDto(turnId, conversationId, "hold the machine", null), Fixtures.Json));
        h.Wire.Reply("GET", "/api/conversation-turns/next", HttpStatusCode.NoContent);
        h.Wire.Json("POST", $"/api/conversation-turns/{turnId}/pieces", new ConversationPiecesResponse(false));
        h.Wire.Reply("POST", $"/api/conversation-turns/{turnId}/end", HttpStatusCode.OK);

        var release = new TaskCompletionSource();
        var turnStarted = new TaskCompletionSource();
        h.Sessions.TurnBehaviour = async (request, _, _) =>
        {
            turnStarted.TrySetResult();
            await release.Task;
            return new TurnResult(0, request.AgentSessionId, 0, 0, null);
        };
        h.Sessions.PassBehaviour = (_, _) => Task.FromResult(new TurnResult(0, "", 1, 0.01m, null, Said: "hi"));

        var runtime = h.Runtime with { Adapter = new FakeAdapter { ConverseAnswer = (true, ""), PassAnswer = (true, "") } };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(runtime).RunAsync(["--interval", "3600"], cts.Token);

        // The turn is holding the gate before the pass becomes visible at all,
        // so the race between the two is decided before it could begin.
        await turnStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var passId = OnePass(h);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (h.Wire.To("POST", PassEnd(passId)).Count == 0 && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            clock.Advance(TimeSpan.FromSeconds(20));
            await Task.Delay(5);
        }

        var ended = Assert.Single(h.Wire.To("POST", PassEnd(passId))).Read<PartPassEndRequest>();
        Assert.Equal("lost", ended.Outcome);

        release.SetResult();
        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task A_restart_waits_for_an_open_pass_before_it_comes_back()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var h = new Harness(clock: clock);
        NamedForThePart(h);
        var passId = OnePass(h);

        var release = new TaskCompletionSource();
        h.Sessions.PassBehaviour = async (_, _) =>
        {
            await release.Task;
            return new TurnResult(0, "", 10, 0.01m, null, Said: "hello");
        };

        var runtime = h.Supervised with { Clock = clock, Adapter = new FakeAdapter { PassAnswer = (true, "") } };
        var running = new GoToWorkCommand(runtime).RunAsync(["--interval", "1", "--restart-after", "1"], default);

        await Harness.Eventually(() => h.Wire.To("GET", PassesNext).Count > 0, "the pass taken");

        // Pumped forward for a bounded real budget: past the restart's own age
        // limit and every poll this is waiting on, without ever completing,
        // since the pass it is waiting for is still open.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!running.IsCompleted && watch.Elapsed < TimeSpan.FromMilliseconds(300))
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(5);
        }

        Assert.False(running.IsCompleted, "the restart must wait for the open pass to end");

        release.SetResult();

        watch.Restart();
        while (!running.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(5);
        }

        Assert.Equal(GoToWorkCommand.RestartExitCode, await running.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(h.Wire.To("POST", PassEnd(passId)));
    }
}

/// <summary>The machine a turn and a pass share - HA-4008's own decision that the two never run at once.</summary>
public sealed class PassGateTests
{
    [Fact]
    public async Task A_turn_and_a_pass_waiting_together_the_turn_enters_first()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var gate = new PassGate();

        await gate.EnterTurnAsync(default); // the first turn already holds the gate

        var secondTurn = gate.EnterTurnAsync(default); // waits, but is a turn
        var pass = gate.TryEnterPassAsync(TimeSpan.FromMinutes(5), clock, default); // turnsWaiting is already set by then

        gate.ExitTurn(); // frees what the first turn held

        await secondTurn.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(pass.IsCompleted, "a pass must not enter ahead of a turn that is also waiting");

        gate.ExitTurn(); // the second turn, done with the machine, lets it go

        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!pass.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5);
        }

        Assert.True(await pass);
    }

    [Fact]
    public async Task A_pass_that_waits_5_minutes_gives_up()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var gate = new PassGate();

        await gate.EnterTurnAsync(default); // holds the gate the whole time - never released

        var pass = gate.TryEnterPassAsync(TimeSpan.FromMinutes(5), clock, default);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!pass.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(5);
        }

        Assert.False(await pass);
    }
}
