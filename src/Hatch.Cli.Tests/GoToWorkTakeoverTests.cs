using System.Net;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// A loop stands down for a conversation's takeover, runs its writing turns, and puts every tree right when
/// it gives back (HA-3605). The board's side is stubbed: one takeover, and whatever state a test says it is in.
/// </summary>
public sealed class GoToWorkTakeoverTests
{
    private const string Beat = "/api/runners/sessions";
    private const string Queue = "/api/work/queue";
    private const string Claim = "/api/issues/AER-1/claim";
    private const string Next = "/api/conversation-turns/next";
    private const string TakeoverRoute = "/api/conversation-turns/takeover";

    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _conversation = Guid.NewGuid();
    private RunnerTakeoverDto? _current;
    private string _beatState = "running";

    private string Standing => $"{TakeoverRoute}/{_id}/standing";

    private string Returned => $"{TakeoverRoute}/{_id}/returned";

    private RunnerTakeoverDto Takeover(string state = "asked", string when = "after") => new(_id, _conversation, state, when);

    private void Set(RunnerTakeoverDto? takeover) => Volatile.Write(ref _current, takeover);

    /// <summary>The board with one ticket on it, a takeover that answers whatever <see cref="Set"/> says, and nothing to say to a conversation.</summary>
    private void Board(Harness h, bool ticket = true)
    {
        h.Wire.Json("GET", Queue, ticket ? new[] { Fixtures.Row("AER-1") } : Array.Empty<QueueEntryDto>());
        h.Wire.Reply("POST", Claim, HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", $"{Claim}/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", Claim, HttpStatusCode.NoContent);
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", from: "In Review"));
        h.Wire.Json("GET", "/api/issues/AER-1", Fixtures.Issue("AER-1"));
        h.Wire.Json("POST", "/api/issues/AER-1/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", "/api/issues/AER-1/questions", Array.Empty<QuestionDto>());
        h.Wire.Reply("POST", "/api/issues/AER-1/comments", HttpStatusCode.OK, JsonSerializer.Serialize(Fixtures.Comment(), Fixtures.Json));

        h.Wire.Serve("GET", TakeoverRoute, _ =>
            Volatile.Read(ref _current) is { } open ? JsonSerializer.Serialize(open, Fixtures.Json) : "");
        h.Wire.Reply("POST", Standing, HttpStatusCode.NoContent);
        h.Wire.Reply("POST", Returned, HttpStatusCode.NoContent);

        h.Wire.Serve("POST", Beat, _ =>
            JsonSerializer.Serialize(new RunnerInstructionDto(_beatState, null, null, null, null, SessionId: 7), Fixtures.Json));
        h.Wire.Reply("POST", "/api/runners/sessions/7/end", HttpStatusCode.NoContent);
    }

    private static Runtime Conversing(Harness h) => h.Runtime with { Adapter = new FakeAdapter { ConverseAnswer = (true, "") } };

    private static async Task<int> Stop(CancellationTokenSource cts, Task<int> running)
    {
        cts.Cancel();
        return await running;
    }

    private static bool Said(Harness h, string fragment) => h.Say.Mentions(fragment);

    // ---- Standing down ----

    [Fact]
    public async Task A_loop_asked_to_take_over_stands_down_says_so_and_takes_no_claim()
    {
        using var h = new Harness();
        Board(h);
        Set(Takeover());

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to say it stood down");

        // Every checkout is put on the trunk first, and the board is told where from.
        Assert.Contains(h.Root, h.Workspace.Prepared);
        Assert.Equal("test:/checkout", Assert.Single(h.Wire.To("POST", Standing)).Read<ConversationTakeoverStandingRequest>().Where);
        Assert.True(Said(h, "stood down"));

        // A ticket is on the board, and it is not taken.
        Assert.Empty(h.Wire.To("POST", Claim));

        // A loop says it can stand down on every beat, conversations or not.
        Assert.Contains(h.Wire.To("POST", Beat), c => c.Read<RunnerHeartbeatRequest>().Takeovers == true);

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_loop_that_holds_no_conversations_still_stands_down_and_says_it_can()
    {
        using var h = new Harness();
        Board(h);
        Set(Takeover());

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600", "--no-conversations"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to say it stood down");

        Assert.Empty(h.Wire.To("GET", Next));
        Assert.All(h.Wire.To("POST", Beat), c => Assert.True(c.Read<RunnerHeartbeatRequest>().Takeovers));
        Assert.Contains(h.Wire.To("POST", Beat), c => c.Read<RunnerHeartbeatRequest>().Conversations == false);

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_once_run_beats_no_takeovers_and_never_asks()
    {
        using var h = new Harness();
        Board(h);
        Set(Takeover());

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Wire.To("GET", TakeoverRoute));
        Assert.DoesNotContain(h.Wire.To("POST", Beat), c => c.Read<RunnerHeartbeatRequest>().Takeovers is not null);
    }

    [Fact]
    public async Task A_held_loop_takes_no_order_either()
    {
        using var h = new Harness();
        Board(h);
        Set(Takeover(state: "held"));
        h.Wire.Serve("POST", Beat, _ => JsonSerializer.Serialize(
            new RunnerInstructionDto("running", null, null, null, null, Order: new RunnerOrderDto(RunnerOrderKinds.Work, "AER-1", "someone"), SessionId: 7),
            Fixtures.Json));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down");
        await Task.Delay(200);

        Assert.Empty(h.Wire.To("POST", Claim));

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_press_for_after_lets_the_ticket_in_hand_finish_and_then_takes_nothing_more()
    {
        using var h = new Harness();
        Board(h);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var normal = h.Sessions.Behaviour;
        h.Sessions.Behaviour = async (request, onLine, ct) =>
        {
            started.TrySetResult();
            await gate.Task.WaitAsync(ct);
            return await normal(request, onLine, ct);
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Set(Takeover(when: "after"));

        // Asked while the ticket is in hand: it is not put down, and the loop does not stand down yet.
        await Task.Delay(400);
        Assert.Empty(h.Wire.To("POST", Standing));
        Assert.Empty(h.Wire.To("DELETE", Claim));

        gate.SetResult();
        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down once the ticket was finished");

        // The one ticket was worked and released as ever; no second is taken.
        Assert.Single(h.Wire.To("POST", Claim));
        Assert.DoesNotContain("outcome=preempted", Assert.Single(h.Wire.To("DELETE", Claim)).Query, StringComparison.Ordinal);

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_press_for_now_puts_the_ticket_down_and_the_loop_then_stands_down()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => new BranchEntry
        {
            Path = path, Kind = BranchKind.Entered, Branch = "aer-1-thing", Sha = "abc123def", Head = "fed321cba",
            Ahead = 3, Merge = MergeOutcome.Clean, Conflicted = [],
        };
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Sessions.Behaviour = FakeSessions.UntilStopped(() => started.TrySetResult());

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Set(Takeover(when: "now"));

        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down after putting the ticket down");

        // Committed and pushed, commented, and released as put down.
        Assert.Contains(h.Workspace.Calls, c => c == $"push {h.Root}");
        var comment = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments")).Read<CommentCreateRequest>();
        Assert.StartsWith("A conversation took the runner.", comment.Body, StringComparison.Ordinal);
        Assert.Contains("outcome=preempted", Assert.Single(h.Wire.To("DELETE", Claim)).Query, StringComparison.Ordinal);

        // And that was the only claim.
        Assert.Single(h.Wire.To("POST", Claim));
        Assert.True(Said(h, "a conversation took this runner"));

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_press_for_now_that_comes_after_after_hurries_the_ticket_in_hand()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => new BranchEntry
        {
            Path = path, Kind = BranchKind.Entered, Branch = "aer-1-thing", Sha = "abc123def", Head = "fed321cba",
            Ahead = 3, Merge = MergeOutcome.Clean, Conflicted = [],
        };
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Nothing, null, null, null);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Sessions.Behaviour = FakeSessions.UntilStopped(() => started.TrySetResult());

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Set(Takeover(when: "after"));
        await Task.Delay(300);
        Assert.Empty(h.Wire.To("DELETE", Claim));

        Set(Takeover(when: "now"));
        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down once hurried");
        Assert.Contains("outcome=preempted", Assert.Single(h.Wire.To("DELETE", Claim)).Query, StringComparison.Ordinal);

        await Stop(cts, running);
    }

    // ---- Giving back ----

    [Fact]
    public async Task A_takeover_that_ends_while_held_is_given_back_and_the_loop_goes_on_to_work()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.GiveBackNotes.Add("2 uncommitted file(s) were stashed");
        Set(Takeover(state: "held"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);

        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down");
        Assert.Empty(h.Wire.To("POST", Claim));

        // The board answers none - cancelled, or gone.
        Set(null);
        await Harness.Eventually(() => h.Wire.To("POST", Returned).Count > 0, "the loop to say it gave back");

        Assert.Equal([(h.Root, "takeover")], h.Workspace.GivenBack);
        var report = Assert.Single(h.Wire.To("POST", Returned)).Read<ConversationTakeoverReturnedRequest>();
        Assert.Equal("test:/checkout", report.Where);
        Assert.Contains("2 uncommitted file(s) were stashed", report.Report, StringComparison.Ordinal);

        // And it is back at its own work.
        await Harness.Eventually(() => h.Wire.To("POST", Claim).Count > 0, "the loop to claim the ticket again");

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_takeover_being_given_back_is_put_right_once_and_never_stood_down_for_again()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        Set(Takeover(state: "held"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down");

        Set(Takeover(state: "returning"));
        await Harness.Eventually(() => h.Wire.To("POST", Returned).Count > 0, "the loop to say it gave back");

        // The board goes on saying "returning" for a moment; that is not a new takeover.
        await Task.Delay(700);
        Assert.Single(h.Wire.To("POST", Returned));
        Assert.Single(h.Wire.To("POST", Standing));
        Assert.Single(h.Workspace.GivenBack);

        await Stop(cts, running);
    }

    [Fact]
    public async Task A_board_that_cannot_be_reached_is_never_read_as_the_end_of_a_takeover()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        Set(Takeover(state: "held"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down");

        h.Wire.Replace("GET", TakeoverRoute, HttpStatusCode.ServiceUnavailable, "\"weather\"");
        await Harness.Eventually(() => h.Wire.To("GET", TakeoverRoute).Count >= 4, "the weather to be asked about");

        Assert.Empty(h.Wire.To("POST", Returned));
        Assert.Empty(h.Workspace.GivenBack);

        await Stop(cts, running);
    }

    [Fact]
    public async Task Ctrl_C_gives_a_held_machine_back_on_the_way_out()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        Set(Takeover(state: "held"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down");

        await Stop(cts, running);

        Assert.Equal([(h.Root, "takeover")], h.Workspace.GivenBack);
        Assert.Single(h.Wire.To("POST", Returned));
    }

    [Fact]
    public async Task A_loop_the_board_stops_gives_a_held_machine_back_first()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        Set(Takeover(state: "held"));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Wire.To("POST", Standing).Count > 0, "the loop to stand down");

        _beatState = "stopping";
        Set(Takeover(state: "held", when: "now"));
        var exit = await running.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(0, exit);
        Assert.Equal([(h.Root, "takeover")], h.Workspace.GivenBack);
        Assert.Single(h.Wire.To("POST", Returned));
    }

    [Fact]
    public async Task A_loop_that_is_asked_before_it_ever_stood_down_and_then_cancelled_gives_nothing_back()
    {
        using var h = new Harness();
        Board(h, ticket: false);

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(h.Runtime).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Wire.To("POST", Beat).Count > 0, "the loop to beat");

        await Stop(cts, running);

        Assert.Empty(h.Workspace.GivenBack);
        Assert.Empty(h.Wire.To("POST", Returned));
    }

    // ---- A conversation that holds the machine ----

    private static string Tickets(Guid conversation) =>
        Path.Combine(ConversationTickets.Folder(Path.GetTempPath(), conversation), "tickets");

    private void Writing(Harness h, params (string Prompt, TurnTokens Counts, string[] Starts)[] turns)
    {
        foreach (var (prompt, _, _) in turns)
        {
            var turnId = Guid.NewGuid();
            h.Wire.Once(
                "GET", Next, HttpStatusCode.OK,
                JsonSerializer.Serialize(new ConversationTurnDto(turnId, _conversation, prompt, null, Writes: true), Fixtures.Json));
            h.Wire.Json("POST", $"/api/conversation-turns/{turnId}/pieces", new ConversationPiecesResponse(false));
            h.Wire.Reply("POST", $"/api/conversation-turns/{turnId}/end", HttpStatusCode.OK);
        }

        h.Wire.Reply("GET", Next, HttpStatusCode.NoContent);

        var next = 0;
        h.Sessions.TurnBehaviour = async (_, onPiece, _) =>
        {
            var (_, counts, starts) = turns[next++];

            // What `hatch start` does inside the turn, and then some work the claim's line carries.
            foreach (var key in starts) ConversationTickets.Add(Path.GetTempPath(), _conversation, key);
            onPiece(new TurnPiece(TurnPiece.Activity, "Running make test"));
            await Task.Delay(150);

            return new TurnResult(0, "agent-session-1", counts.Total, 0.5m, null, counts);
        };
    }

    private static void Ticket(Harness h, string key)
    {
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
    }

    [Fact]
    public async Task A_turn_in_a_held_conversation_may_write_and_a_turn_outside_one_may_not()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        Set(Takeover(state: "held"));
        Writing(h, ("fix it", new TurnTokens(1, 2, 3, 4), []));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Sessions.Turns.Count > 0, "the writing turn");

        var turn = Assert.Single(h.Sessions.Turns);
        Assert.True(turn.Writes);
        Assert.Contains(h.Root, turn.AddDirs);
        Assert.Contains(h.Root, turn.Instructions!, StringComparison.Ordinal);
        Assert.Contains("hatch start KEY", turn.Instructions!, StringComparison.Ordinal);

        await Stop(cts, running);

        // The same loop with nobody holding it: a turn that reads.
        using var reading = new Harness();
        Board(reading, ticket: false);
        Set(null);
        var turnId = Guid.NewGuid();
        reading.Wire.Once(
            "GET", Next, HttpStatusCode.OK,
            JsonSerializer.Serialize(new ConversationTurnDto(turnId, _conversation, "what is left?", null), Fixtures.Json));
        reading.Wire.Json("POST", $"/api/conversation-turns/{turnId}/pieces", new ConversationPiecesResponse(false));
        reading.Wire.Reply("POST", $"/api/conversation-turns/{turnId}/end", HttpStatusCode.OK);
        reading.Wire.Reply("GET", Next, HttpStatusCode.NoContent);

        using var readingCts = new CancellationTokenSource();
        var readingRun = new GoToWorkCommand(Conversing(reading)).RunAsync(["--interval", "3600"], readingCts.Token);
        await Harness.Eventually(() => reading.Sessions.Turns.Count > 0, "the reading turn");

        var read = Assert.Single(reading.Sessions.Turns);
        Assert.False(read.Writes);
        Assert.Equal(TakeoverInstructions.Reading, read.Instructions);

        await Stop(readingCts, readingRun);
    }

    [Fact]
    public async Task A_ticket_a_conversation_starts_is_claimed_kept_alive_logged_and_released_when_given_back()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        Ticket(h, "AER-2");
        Set(Takeover(state: "held"));
        Writing(h,
            ("start AER-2", new TurnTokens(1, 2, 3, 4), ["AER-2"]),
            ("carry on", new TurnTokens(10, 20, 30, 40), []));

        // The second turn, the first to run with the claim held, stays open until its line has been seen. Once
        // it ends the line reads "held by a conversation" again, so a beat that ran late would never carry it.
        var writing = h.Sessions.TurnBehaviour!;
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ran = 0;
        h.Sessions.TurnBehaviour = async (request, onPiece, ct) =>
        {
            var result = await writing(request, onPiece, ct);
            if (++ran == 2) await seen.Task.WaitAsync(ct);
            return result;
        };

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "3600"], cts.Token);

        // Its line moves with what the turn does, so the board's quiet window does too.
        await Harness.Eventually(
            () => h.Wire.To("POST", "/api/issues/AER-2/claim/heartbeat").Any(c => c.Body.Contains("Running make test", StringComparison.Ordinal)),
            "a heartbeat carrying what the turn did");
        seen.SetResult();

        await Harness.Eventually(() => h.Wire.To("POST", "/api/issues/AER-2/work-log").Count >= 2, "both turns' work log rows");

        // Held for the conversation, so no other runner takes it: the claim is this loop's, from its own checkout.
        var claim = Assert.Single(h.Wire.To("POST", "/api/issues/AER-2/claim")).Read<ClaimRequest>();
        Assert.Equal("test:/checkout", claim.Runner);

        // One row, kept current: the same session, the running totals, and the title the board shows.
        var rows = h.Wire.To("POST", "/api/issues/AER-2/work-log").Select(c => c.Read<WorkLogEntryRequest>()).ToList();
        Assert.Equal(["agent-session-1", "agent-session-1"], rows.Select(r => r.SessionId));
        Assert.All(rows, r => Assert.Equal("Worked from a conversation", r.Title));
        Assert.Equal(1, rows[0].Turns);
        Assert.Equal(2, rows[1].Turns);
        var first = Assert.Single(rows[0].Models!);
        Assert.Equal((1, 2, 3, 4), (first.InputTokens, first.OutputTokens, first.CacheCreationTokens, first.CacheReadTokens));
        var second = Assert.Single(rows[1].Models!);
        Assert.Equal((11, 22, 33, 44), (second.InputTokens, second.OutputTokens, second.CacheCreationTokens, second.CacheReadTokens));
        Assert.Equal(1.0m, rows[1].CostUsd);
        Assert.Empty(h.Wire.To("DELETE", "/api/issues/AER-2/claim"));

        // The person says give it back.
        Set(Takeover(state: "returning"));
        await Harness.Eventually(() => h.Wire.To("POST", Returned).Count > 0, "the loop to give back");

        var release = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-2/claim"));
        Assert.Contains("outcome=worked", release.Query, StringComparison.Ordinal);
        Assert.Contains("sessionId=agent-session-1", release.Query, StringComparison.Ordinal);
        Assert.Equal([(h.Root, "takeover")], h.Workspace.GivenBack);

        await Stop(cts, running);
        File.Delete(Tickets(_conversation));
    }

    [Fact]
    public async Task A_ticket_someone_else_holds_is_reported_and_not_claimed()
    {
        using var h = new Harness();
        Board(h, ticket: false);
        h.Wire.Reply("POST", "/api/issues/AER-3/claim", HttpStatusCode.Conflict, "\"held by another runner\"");
        Set(Takeover(state: "held"));
        Writing(h, ("start AER-3", new TurnTokens(1, 1, 1, 1), ["AER-3"]));

        using var cts = new CancellationTokenSource();
        var running = new GoToWorkCommand(Conversing(h)).RunAsync(["--interval", "3600"], cts.Token);
        await Harness.Eventually(() => h.Wire.To("POST", "/api/issues/AER-3/claim").Count > 0, "the claim to be asked for");
        await Harness.Eventually(() => h.Say.Complained.Any(l => l.Contains("AER-3", StringComparison.Ordinal)), "the refusal to be said");

        await Stop(cts, running);
        File.Delete(Tickets(_conversation));
    }
}
