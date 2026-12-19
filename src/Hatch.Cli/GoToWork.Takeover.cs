namespace Hatch.Cli;

/// <summary>The states and moments a takeover is spoken of in, as the board words them.</summary>
public static class TakeoverWords
{
    public const string Asked = "asked";
    public const string Held = "held";
    public const string Returning = "returning";
    public const string After = "after";
    public const string Now = "now";
}

/// <summary>
/// The loop's side of a takeover (HA-3605): hear that a conversation wants this machine, finish the ticket in
/// hand, stand down, and, when the conversation gives the machine back, put every tree right and go on.
/// </summary>
/// <remarks>
/// A takeover changes what the loop does at the top of each pass and nowhere else. While one is open it claims
/// nothing, takes no order and restarts for nothing - it only beats, and naps. The one thing it may do in
/// the middle of a pass is, for a press that asked for now, put the ticket down.
/// </remarks>
public sealed partial class GoToWorkCommand
{
    /// <summary>How long one poll for a takeover waits before asking again - the server clamps this too.</summary>
    private const int TakeoverWaitSeconds = 20;

    /// <summary>How long a turn still open is given to end before a give-back stops waiting for it.</summary>
    private static readonly TimeSpan TurnGrace = TimeSpan.FromSeconds(120);

    /// <summary>How soon a stand-down the board did not hear is told again.</summary>
    private const int RetryStandingSeconds = 15;

    private Conversations? _conversations;

    /// <summary>The takeover the board last said this machine is under, or null for none. Read by the loop at the top of a pass.</summary>
    private RunnerTakeoverDto? _takeover;

    /// <summary>The takeover this loop has stood down for and not yet given back.</summary>
    private Guid? _standing;

    /// <summary>Takeovers already given back, so a stale answer that still names one is read as none.</summary>
    private readonly HashSet<Guid> _givenBack = [];

    /// <summary>What <see cref="_takeover"/> was when the loop last looked, so a nap that began after a change still wakes.</summary>
    private string _takeoverSeenAtTop = "";

    /// <summary>Cancelled, and replaced, whenever the takeover changes: what wakes a nap early.</summary>
    private CancellationTokenSource _takeoverMoved = new();

    /// <summary>The claim the pass in flight holds, or null between passes - what a press for now puts down.</summary>
    private Claim? _passClaim;

    private Task? _watchingTakeover;

    /// <summary>
    /// Asks once, and then starts the long poll that keeps <see cref="_takeover"/> current. The first answer is
    /// waited for, so a loop started - or restarted - while a conversation holds the machine stands down at
    /// the top of its first turn and claims nothing in the meantime. Never under <c>--once</c>, which shares
    /// the loop's row and is gone before one could matter.
    /// </summary>
    private async Task StartTakeoverWatchAsync(bool once, CancellationToken ct)
    {
        _conversations = runtime.Conversations();
        if (once)
        {
            _watchingTakeover = Task.CompletedTask;
            return;
        }

        var seen = "";
        var (heard, first) = await _conversations.TakeoverAsync(runtime.Where, "", 0, ct);
        if (heard)
        {
            seen = Conversations.Mark(first);
            Volatile.Write(ref _takeover, first);
        }

        _watchingTakeover = Task.Run(() => WatchTakeoverAsync(seen, ct), CancellationToken.None);
    }

    private async Task WatchTakeoverAsync(string seen, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (heard, raw) = await _conversations!.TakeoverAsync(runtime.Where, seen, TakeoverWaitSeconds, ct);
            if (ct.IsCancellationRequested) return;

            if (heard)
            {
                seen = Conversations.Mark(raw);

                // One this loop has already given back may still be what the board says for a moment.
                var next = raw is { } open && _givenBack.Contains(open.Id) ? null : raw;
                if (Conversations.Mark(next) != Conversations.Mark(_takeover))
                {
                    Volatile.Write(ref _takeover, next);
                    TakeoverMoved();
                }

                PutDownForTakeover();
            }

            // The server's own long poll is what paces this; this is the floor under it, so weather, an
            // older Hatch with no route and an answer that came back early are a slow loop and never a tight one.
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(heard ? 200 : 2_000), runtime.Clock, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void TakeoverMoved()
    {
        // Cancelled and not disposed: a nap may be linked to it this moment.
        Interlocked.Exchange(ref _takeoverMoved, new CancellationTokenSource()).Cancel();
    }

    /// <summary>
    /// A press for now: the ticket in hand is put down - committed, pushed, commented and released - rather
    /// than finished. Called when the board's answer changes, and again when a pass takes its claim, since a
    /// press can fall between the two.
    /// </summary>
    private void PutDownForTakeover()
    {
        if (Volatile.Read(ref _takeover) is { When: TakeoverWords.Now, State: TakeoverWords.Asked or TakeoverWords.Held }
            && Volatile.Read(ref _passClaim) is { } claim)
            claim.PutDown("a conversation took the runner");
    }

    private enum Takeover
    {
        /// <summary>Nothing is held: the pass goes on.</summary>
        Free,

        /// <summary>The loop held this turn of the loop, and napped.</summary>
        Held,

        /// <summary>The night ends here, the machine given back first.</summary>
        Stop,
    }

    /// <summary>
    /// The first thing a turn of the loop does. Where a takeover is open it stands down if it has not, beats,
    /// naps and answers <see cref="Takeover.Held"/> - so it never reaches the restart, build, order, age or
    /// pause checks, and takes no claim. Where one has ended, or is being given back, or the night is, it puts
    /// every tree right and answers <see cref="Takeover.Free"/> or <see cref="Takeover.Stop"/>.
    /// </summary>
    private async Task<Takeover> TakeoverStepAsync(
        Chatter line, string? under, bool mine, Tally tally, bool once, int interval, Func<int, Task<bool>> nap,
        Func<Task> stopped, CancellationToken ct)
    {
        var takeover = Volatile.Read(ref _takeover);
        _takeoverSeenAtTop = Conversations.Mark(takeover);
        if (once) return Takeover.Free;

        if (takeover is null or { State: TakeoverWords.Returning })
        {
            if (_standing is { } held)
            {
                await GiveBackAsync(held, line);
                return Takeover.Free;
            }

            if (takeover is null) return Takeover.Free;

            // Asked to give back what was never taken: say so, and resume.
            await GiveBackAsync(takeover.Id, line);
            return Takeover.Free;
        }

        if (_standing != takeover.Id) await StandDownAsync(takeover, line, ct);

        var told = await BeatAsync(line, under, mine, tally, once, ct);
        if (told is { State: RunnerStates.Stopping })
        {
            tally.StopWhy = "the board asked this runner to stop";
            await GiveBackHeldAsync(line);
            return Takeover.Stop;
        }

        if (told is not null) under = Fold(told, tally, under);

        // A stand-down the board did not hear is tried again soon, not an interval from now.
        if (!await nap(_standing == takeover.Id ? interval : Math.Min(interval, RetryStandingSeconds)))
        {
            await GiveBackHeldAsync(line);
            await stopped();
            return Takeover.Stop;
        }

        return Takeover.Held;
    }

    /// <summary>Gives back whatever this loop stood down for, if it did: the way out of every ending that is not the board's own.</summary>
    private async Task GiveBackHeldAsync(Chatter? line = null)
    {
        if (_standing is { } held) await GiveBackAsync(held, line);
    }

    /// <summary>
    /// Puts every tree on the trunk, clones what the runner serves and the machine lacks, and tells the board
    /// this loop has stood down. Where the board did not hear, the next turn of the loop asks again.
    /// </summary>
    private async Task StandDownAsync(RunnerTakeoverDto takeover, Chatter line, CancellationToken ct)
    {
        line.Line = "standing down for a conversation";
        runtime.Say.Line("hatch: a conversation has asked for this machine - standing down");

        var checkouts = runtime.Checkouts.ToList();
        foreach (var checkout in checkouts)
            runtime.Workspace(checkout.Path, runtime.Settings.BaseBranch).Prepare();

        if (runtime.Settings.Workspace is { } workspace)
        {
            try
            {
                var projects = (await runtime.QuietBoard.ProjectsAsync(ct))
                    .Where(p => runtime.Board.Projects.Count == 0 || runtime.Board.Projects.Contains(p.Key, StringComparer.OrdinalIgnoreCase));

                foreach (var repository in projects.SelectMany(p => p.Repositories))
                {
                    if (checkouts.Any(c => c.Remote == repository.Remote)) continue;

                    var path = Checkouts.PathFor(workspace, repository.Canonical);
                    if (runtime.MakeClone(repository.Remote, path).Run() is { } error)
                    {
                        runtime.Say.Complain($"hatch: could not clone {repository.Remote} for the conversation - {error}");
                        continue;
                    }

                    checkouts.Add(new CheckoutEntry(path, repository.Remote, Standing: false));
                }
            }
            catch (Exception e) when (e is HatchException or HttpRequestException)
            {
                runtime.Say.Complain($"hatch: could not read the projects to clone for the conversation - {e.Message}");
            }
        }

        if (_listener is { } listener) listener.Checkouts = checkouts;

        if (await _conversations!.StandingAsync(takeover.Id, runtime.Where, ct))
        {
            _standing = takeover.Id;
            line.Line = "stood down for a conversation";
            runtime.Say.Line("hatch: stood down - no claims, orders or restarts until the conversation gives this machine back");
        }
    }

    /// <summary>
    /// Waits for the turn in flight, then puts every checkout right, lets go of the tickets the conversation
    /// started, tells the board what was left and where, and clears the takeover. Safe to call twice, and
    /// after a cancel: it uses no token of the loop's.
    /// </summary>
    private async Task GiveBackAsync(Guid id, Chatter? line)
    {
        if (line is not null) line.Line = "giving this machine back";
        runtime.Say.Line("hatch: the conversation is giving this machine back - putting every checkout right");

        await WaitForTurnAsync();

        var report = new List<string>();
        foreach (var checkout in _listener?.Checkouts ?? runtime.Checkouts)
        {
            var notes = runtime.Workspace(checkout.Path, runtime.Settings.BaseBranch).GiveBack("takeover");
            var name = Path.GetFileName(checkout.Path.TrimEnd('/', '\\'));
            foreach (var note in notes) report.Add($"{name}: {note}");
        }

        if (_listener is { } listener)
        {
            await listener.ReleaseTicketsAsync();
            listener.Checkouts = runtime.Checkouts;
        }

        await _conversations!.ReturnedAsync(id, runtime.Where, report.Count == 0 ? null : string.Join('\n', report), CancellationToken.None);

        _givenBack.Add(id);
        _standing = null;
        if (Volatile.Read(ref _takeover) is { } open && open.Id == id) Volatile.Write(ref _takeover, null);
        _takeoverSeenAtTop = "";
        if (line is not null) line.Line = "given back - resuming";
        runtime.Say.Line("hatch: given back - resuming");
    }

    /// <summary>
    /// Waits for an open turn to end, never cancelling it at once: the agent that gives a machine back is still
    /// saying so. A turn that has not ended in <see cref="TurnGrace"/> is stopped, since the person it is for is gone.
    /// </summary>
    private async Task WaitForTurnAsync()
    {
        if (_listener is not { } listener) return;

        var waited = TimeSpan.Zero;
        var abandoned = false;
        while (listener.Busy)
        {
            if (!abandoned && waited >= TurnGrace)
            {
                listener.Abandon();
                abandoned = true;
            }

            if (abandoned && waited >= TurnGrace + TimeSpan.FromSeconds(30)) return;

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), runtime.Clock, CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            waited += TimeSpan.FromMilliseconds(500);
        }
    }
}
