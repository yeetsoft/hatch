namespace Hatch.Cli;

/// <summary>
/// This runner's side of a conversation (HA-3601, HA-3653): take the next turn
/// queued for it, post what the agent does and says back in pieces, end the
/// turn. The person's side is the board's own <c>/api/conversations</c> routes.
/// </summary>
/// <remarks>
/// Weather-tolerant like <see cref="Runners"/>: an origin that is down or a
/// Hatch too old to have the route answers as "nothing to do" rather than
/// ending the night.
/// </remarks>
public sealed class Conversations(HatchClient client)
{
    private const string Base = "/api/conversation-turns";

    /// <summary>
    /// The oldest queued turn this machine may take, or null where there is
    /// none, the call failed, or <paramref name="ct"/> was cancelled.
    /// <paramref name="wait"/> is seconds; the server clamps it.
    /// </summary>
    public async Task<ConversationTurnDto?> NextAsync(string where, int wait, CancellationToken ct)
    {
        try
        {
            return await client.GetAsync<ConversationTurnDto>(
                $"{Base}/next?where={Uri.EscapeDataString(where)}&wait={wait}", ct);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return null;
        }
    }

    /// <summary>Posts what the agent has done and said so far. Null on a call that failed.</summary>
    public async Task<ConversationPiecesResponse?> PiecesAsync(Guid turnId, ConversationPiecesRequest request, CancellationToken ct)
    {
        try
        {
            return await client.PostAsync<ConversationPiecesResponse>($"{Base}/{turnId}/pieces", request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return null;
        }
    }

    /// <summary>Ends the turn. Never throws - an end that could not be sent leaves the turn to be reaped as any dead one is.</summary>
    public async Task EndAsync(Guid turnId, ConversationEndRequest request, CancellationToken ct)
    {
        try
        {
            await client.Send(HttpMethod.Post, $"{Base}/{turnId}/end", request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
        }
    }
}

/// <summary>
/// One turn at a time, taken off the board and run through <see
/// cref="ISessionRunner.RunTurnAsync"/> while the loop is alive - running or
/// paused - until <paramref name="ct"/> ends. Started once, beside the loop
/// itself, never inside a pass: a conversation is nobody's claim and holds no
/// ticket. Cancelling <paramref name="ct"/> while a turn is open kills it and
/// ends it <c>failed</c>, "the loop stopped" - the one way a caller forces a
/// turn to give up rather than waiting for <see cref="Busy"/> to clear.
/// </summary>
public sealed class ConversationListener(
    Runtime runtime, Conversations conversations, Tally tally, CancellationToken ct)
{
    /// <summary>How long one post coalesces a turn's text pieces before sending them.</summary>
    private static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(300);

    /// <summary>How long one poll for the next turn waits before asking again - the server clamps this too.</summary>
    private const int WaitSeconds = 20;

    /// <summary>The most pieces one post takes - <c>ConversationTurnsController.MaxPieces</c>, mirrored here since this project cannot reference the API.</summary>
    private const int MaxPiecesPerPost = 200;

    private const string OutcomeDone = "done";
    private const string OutcomeFailed = "failed";
    private const string OutcomeStopped = "stopped";

    /// <summary>The listener's own model and effort - decided on HA-3653, recorded here rather than left open.</summary>
    private const string Model = "sonnet";

    private const string Effort = "medium";

    private readonly object _gate = new();
    private bool _busy;

    /// <summary>Whether a turn is in flight right now - a restart waits for this to clear.</summary>
    public bool Busy
    {
        get { lock (_gate) return _busy; }
        private set { lock (_gate) _busy = value; }
    }

    /// <summary>Runs until <paramref name="ct"/> is cancelled, one turn at a time.</summary>
    public async Task RunAsync()
    {
        while (!ct.IsCancellationRequested)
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

            var turn = await conversations.NextAsync(runtime.Where, WaitSeconds, ct);
            if (ct.IsCancellationRequested) return;
            if (turn is null)
            {
                // The server's own long poll is what paces this in the
                // ordinary case; this is the floor under it - weather, an
                // older Hatch with no route, or an answer that came back
                // before the wait was up - so a bad answer is a slow loop and
                // never a tight one.
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(200), runtime.Clock, ct);
                }
                catch (OperationCanceledException)
                {
                }

                continue;
            }

            await RunTurnAsync(turn);
        }
    }

    private async Task RunTurnAsync(ConversationTurnDto turn)
    {
        Busy = true;
        try
        {
            // The window between NextAsync claiming this turn and here is
            // short, but a session an exhausted account would only refuse is
            // not worth starting for it: end the turn the same way a skipped
            // one would have read, rather than spawn and fail.
            if (tally.ExhaustedUntil is { } until && runtime.Clock.GetUtcNow() < until)
            {
                await conversations.EndAsync(
                    turn.TurnId,
                    new ConversationEndRequest(
                        OutcomeFailed, 0, 0, turn.AgentSessionId,
                        $"out of {runtime.Adapter.DisplayName} usage until {until:O}"),
                    CancellationToken.None);
                return;
            }

            var directory = Path.Combine(Path.GetTempPath(), "conversations", turn.ConversationId.ToString());
            Directory.CreateDirectory(directory);

            var agentSessionId = turn.AgentSessionId ?? Guid.NewGuid().ToString();
            var resume = turn.AgentSessionId is not null;

            // The board keeps the first id a turn posts, so an agent that makes
            // its own is posted only the one already stored.
            var posted = runtime.Adapter.TakesSessionId ? agentSessionId : turn.AgentSessionId;

            var request = new ConversationTurnRequest(
                directory, Model, Effort, PersonOnly.Wrap(turn.Prompt), turn.ConversationId.ToString(), agentSessionId, resume,
                AddDirs: [.. runtime.Checkouts.Select(c => c.Path)], Settings: runtime.Settings);

            using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pending = new List<TurnPiece>();
            var stopped = false;
            var sendLock = new SemaphoreSlim(1, 1);

            async Task FlushAsync()
            {
                List<TurnPiece> batch;
                lock (pending)
                {
                    if (pending.Count == 0) return;
                    batch = [.. pending];
                    pending.Clear();
                }

                await sendLock.WaitAsync(CancellationToken.None);
                try
                {
                    for (var i = 0; i < batch.Count; i += MaxPiecesPerPost)
                    {
                        var pieces = batch.Skip(i).Take(MaxPiecesPerPost)
                            .Select(p => new ConversationPieceDto(p.Kind, p.Body)).ToList();
                        var response = await conversations.PiecesAsync(
                            turn.TurnId, new ConversationPiecesRequest(posted, pieces), CancellationToken.None);
                        if (response is { Stop: true } && !stopped)
                        {
                            stopped = true;
                            await turnCts.CancelAsync();
                        }
                    }
                }
                finally
                {
                    sendLock.Release();
                }
            }

            void OnPiece(TurnPiece piece)
            {
                lock (pending) pending.Add(piece);

                // An activity is worth saying at once; a run of text fragments
                // coalesces instead, on the periodic flush below.
                if (piece.Kind == TurnPiece.Activity) _ = FlushAsync();
            }

            // The periodic half of the coalescing: a text fragment that arrives
            // and then nothing else for a while is still said within one
            // window, rather than held for the next activity or the turn's end.
            var coalescing = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await Task.Delay(CoalesceWindow, runtime.Clock, turnCts.Token);
                        await FlushAsync();
                    }
                }
                catch (OperationCanceledException)
                {
                }
            });

            TurnResult result;
            try
            {
                result = await runtime.Sessions.RunTurnAsync(request, OnPiece, turnCts.Token);
            }
            finally
            {
                await turnCts.CancelAsync();
                try
                {
                    await coalescing;
                }
                catch (OperationCanceledException)
                {
                }

                await FlushAsync();
            }

            tally.RecordTurn(result.Cost, result.Tokens);

            var shutdown = ct.IsCancellationRequested;
            var outcome = stopped ? OutcomeStopped : shutdown || result.ExitCode != 0 ? OutcomeFailed : OutcomeDone;
            var error = outcome != OutcomeFailed ? null
                : shutdown ? "the loop stopped"
                : result.Error is { Length: > 0 } said ? said : "the agent exited non-zero";

            await conversations.EndAsync(
                turn.TurnId,
                new ConversationEndRequest(outcome, result.Tokens, result.Cost ?? 0, result.AgentSessionId, error),
                CancellationToken.None);
        }
        finally
        {
            Busy = false;
        }
    }
}

/// <summary>
/// What the agent is told before each turn about the board's controls that are a person's presses (HA-3706). A key is
/// refused them, so a call would only fail; the answer that helps names the control and links it. Said on every turn,
/// since it is short and a resumed session may have dropped it. Only what the agent is sent: the board's own
/// transcript keeps the person's words as they typed them.
/// </summary>
internal static class PersonOnly
{
    public const string Preface =
        """
        Some controls on the board are a person's to press, and a key is refused them. When you are asked to set a ticket's priority, its pre-approval, its assignee, to move a ticket into a protected column, to change a playbook, or to change a runner's controls, call nothing. Say which control it is, and give the person its link, written as a relative markdown link:
        - priority: [Priority](/issues/KEY#priority), KEY being the ticket's key
        - pre-approval: [Pre-approval](/issues/KEY#preapproval)
        - assignee: [Assignee](/issues/KEY#assignee)
        - a protected column: the board, [Board](/)
        - a playbook: [Playbooks](/playbooks)
        - a runner's controls: [Runners](/runners)
        Everything else you may do as asked.

        The person's message follows.

        """;

    /// <summary>The prompt a turn sends: the preface, then the person's own text.</summary>
    public static string Wrap(string prompt) => Preface + prompt;
}
