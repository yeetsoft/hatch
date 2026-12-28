namespace Hatch.Cli;

/// <summary>
/// This runner's side of the part's own work (HA-3970, HA-4008): take the next pass queued for the
/// runner the board has named, run it, end it with what the model said. The board's own side is
/// <c>/api/parts/passes</c>.
/// </summary>
/// <remarks>
/// Weather-tolerant like <see cref="Conversations"/>: an origin that is down or a Hatch too old to have
/// the route answers as "nothing to do" rather than ending the night.
/// </remarks>
public sealed class Passes(HatchClient client)
{
    private const string Base = "/api/parts/passes";

    /// <summary>
    /// The oldest open pass this runner may take, or null where there is none, the call failed, or
    /// <paramref name="ct"/> was cancelled. <paramref name="wait"/> is seconds; the server clamps it.
    /// </summary>
    public async Task<PartPassDto?> NextAsync(int wait, CancellationToken ct)
    {
        try
        {
            return await client.GetAsync<PartPassDto>($"{Base}/next?wait={wait}", ct);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return null;
        }
    }

    /// <summary>Ends the pass's current stage. Null on a call that failed.</summary>
    public async Task<PartPassEndDto?> EndAsync(long id, PartPassEndRequest request, CancellationToken ct)
    {
        try
        {
            return await client.PostAsync<PartPassEndDto>($"{Base}/{id}/end", request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return null;
        }
    }
}

/// <summary>
/// The one machine a turn and a pass share. A turn never waits on anything but this (<see
/// cref="EnterTurnAsync"/> has no limit), and a turn that is waiting or holding the gate always wins it
/// over a pass that is also waiting - the decision on HA-4008 that the two never run at once, and that a
/// turn in flight is worth a pass waiting out. A pass gives up after its own limit, rather than wait
/// forever on a turn that may still be minutes off.
/// </summary>
public sealed class PassGate
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _machine = new(1, 1);
    private readonly Lock _gate = new();
    private int _turnsWaiting;

    public async Task EnterTurnAsync(CancellationToken ct)
    {
        lock (_gate) _turnsWaiting++;
        try
        {
            await _machine.WaitAsync(ct);
        }
        finally
        {
            lock (_gate) _turnsWaiting--;
        }
    }

    public void ExitTurn() => _machine.Release();

    /// <summary>
    /// True once the gate is held. False where <paramref name="timeout"/> passed first - a turn that was
    /// waiting or running the whole time, included. A cancelled <paramref name="ct"/> answers false too and
    /// never throws: the machine is asked for with no token, since a wait of nothing cannot be cancelled.
    /// </summary>
    public async Task<bool> TryEnterPassAsync(TimeSpan timeout, TimeProvider clock, CancellationToken ct)
    {
        var deadline = clock.GetUtcNow() + timeout;
        while (true)
        {
            if (ct.IsCancellationRequested) return false;

            bool turnWaiting;
            lock (_gate) turnWaiting = _turnsWaiting > 0;

            if (!turnWaiting && await _machine.WaitAsync(0, CancellationToken.None)) return true;

            var remaining = deadline - clock.GetUtcNow();
            if (remaining <= TimeSpan.Zero) return false;

            try
            {
                await Task.Delay(remaining < PollEvery ? remaining : PollEvery, clock, ct);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    public void ExitPass() => _machine.Release();
}

/// <summary>
/// One pass at a time, taken off the board and run through <see cref="ISessionRunner.RunPassAsync"/>
/// while a runner this loop's part names is wanted - started where the board's heartbeat answer says
/// <c>part: true</c>, stopped from asking again, never mid-pass, where it says otherwise. Holds <see
/// cref="PassGate"/> for the length of a pass, since the machine runs one agent at a time and a
/// conversation turn always wins it when both want it.
/// </summary>
public sealed class PassListener(Runtime runtime, Passes passes, Tally tally, PassGate gate, CancellationToken ct)
{
    /// <summary>How long one poll for the next pass waits before asking again - the server clamps this too.</summary>
    private const int WaitSeconds = 20;

    /// <summary>How long a pass waits for the gate before it gives up on the machine and ends itself lost.</summary>
    private static readonly TimeSpan GateTimeout = TimeSpan.FromMinutes(5);

    private const string OutcomeAnswered = "answered";
    private const string OutcomeFailed = "failed";
    private const string OutcomeLost = "lost";

    private readonly object _gate = new();
    private bool _busy;
    private volatile bool _stopAsking;

    /// <summary>Whether a pass is in flight right now - a restart waits for this to clear.</summary>
    public bool Busy
    {
        get { lock (_gate) return _busy; }
        private set { lock (_gate) _busy = value; }
    }

    /// <summary>
    /// Tells the loop to ask for no further pass once whatever is open now has ended. Never cancels a
    /// pass already in flight - the board un-naming this runner is not a reason to cut one short.
    /// </summary>
    public void StopAsking() => _stopAsking = true;

    /// <summary>Runs until <paramref name="ct"/> is cancelled or <see cref="StopAsking"/> is called, one pass at a time.</summary>
    public async Task RunAsync()
    {
        while (!ct.IsCancellationRequested && !_stopAsking)
        {
            if (tally.ExhaustedUntil is { } until && runtime.Clock.GetUtcNow() < until)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(WaitSeconds), runtime.Clock, ct);
                }
                catch (OperationCanceledException)
                {
                }

                continue;
            }

            // A taken pass is run into the gate, which answers false at once on a stop, so it ends lost
            // with "the loop stopped" rather than being dropped. A null pass still leaves the loop, through the cancelled delay.
            var pass = await passes.NextAsync(WaitSeconds, ct);
            if (pass is null)
            {
                // The server's own long poll paces this in the ordinary case;
                // this is the floor under it, the same reason ConversationListener has one.
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(200), runtime.Clock, ct);
                }
                catch (OperationCanceledException)
                {
                }

                continue;
            }

            await RunPassAsync(pass);

            // A longer look the board queued on ending a glance is asked for
            // at once: nothing above waits between one pass ending and the
            // next NextAsync call, so it is already the next thing asked.
        }
    }

    private async Task RunPassAsync(PartPassDto pass)
    {
        Busy = true;
        try
        {
            if (!await gate.TryEnterPassAsync(GateTimeout, runtime.Clock, ct))
            {
                await passes.EndAsync(
                    pass.Id,
                    new PartPassEndRequest(pass.Stage, OutcomeLost, Error: ct.IsCancellationRequested ? "the loop stopped" : "waited 5 minutes for the machine"),
                    CancellationToken.None);
                return;
            }

            try
            {
                var result = await runtime.Sessions.RunPassAsync(new PassRequest(pass.Model ?? "", pass.Text), ct);
                tally.RecordTurn(result.Cost, result.Tokens);
                await passes.EndAsync(pass.Id, EndRequest(pass, result), CancellationToken.None);
            }
            finally
            {
                gate.ExitPass();
            }
        }
        finally
        {
            Busy = false;
        }
    }

    private PartPassEndRequest EndRequest(PartPassDto pass, TurnResult result)
    {
        var tokens = result.Tokens;
        var cost = result.Cost ?? 0;

        // A cancel while the pass ran is the loop stopping, whatever the
        // session itself came back saying - the one way a caller forces a
        // pass to give up rather than waiting for Busy to clear.
        if (ct.IsCancellationRequested)
            return new PartPassEndRequest(pass.Stage, OutcomeLost, Error: "the loop stopped", Tokens: tokens, Cost: cost);

        var now = runtime.Clock.GetUtcNow();
        if (runtime.Adapter.RecogniseLimit(result.Error, now, runtime.Clock.LocalTimeZone) is { } hit)
        {
            tally.Exhaust(hit, now);
            return new PartPassEndRequest(
                pass.Stage, OutcomeFailed,
                Error: $"out of {runtime.Adapter.DisplayName} usage until {UsageLimit.Clock(hit.ResetAt, hit.ResetKnown, runtime.Clock)}",
                Tokens: tokens, Cost: cost);
        }

        if (result.ExitCode != 0)
            return new PartPassEndRequest(pass.Stage, OutcomeFailed, Error: result.Error ?? "the agent exited non-zero", Tokens: tokens, Cost: cost);

        if (result.Said is { Length: > 0 } said)
            return new PartPassEndRequest(pass.Stage, OutcomeAnswered, Answer: said, Tokens: tokens, Cost: cost);

        return new PartPassEndRequest(pass.Stage, OutcomeFailed, Error: "the agent said nothing", Tokens: tokens, Cost: cost);
    }
}
