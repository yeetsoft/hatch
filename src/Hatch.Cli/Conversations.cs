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

    /// <summary>
    /// The takeover this machine is under (HA-3605). <c>Heard</c> is false where the call failed or
    /// <paramref name="ct"/> was cancelled - weather, which says nothing about whether a takeover is open, and
    /// is never read as none: a loop that took it for the end would give a machine back in the middle of a
    /// conversation. A <c>204</c> is heard, as a null takeover. With <paramref name="wait"/> seconds the call
    /// holds until the answer differs from <paramref name="seen"/> - <see cref="Mark"/> of the last one, empty
    /// for none.
    /// </summary>
    public async Task<(bool Heard, RunnerTakeoverDto? Takeover)> TakeoverAsync(
        string where, string seen, int wait, CancellationToken ct)
    {
        try
        {
            var takeover = await client.GetAsync<RunnerTakeoverDto>(
                $"{Base}/takeover?where={Uri.EscapeDataString(where)}&seen={Uri.EscapeDataString(seen)}&wait={wait}", ct);
            return (true, takeover);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return (false, null);
        }
    }

    /// <summary>What <c>seen</c> says of a takeover: <c>{id}:{state}:{when}</c>, empty for none.</summary>
    public static string Mark(RunnerTakeoverDto? takeover) =>
        takeover is null ? "" : $"{takeover.Id}:{takeover.State}:{takeover.When}";

    /// <summary>Says this loop has stood down, and answers whether the board took it. Never throws.</summary>
    public async Task<bool> StandingAsync(Guid takeoverId, string where, CancellationToken ct)
    {
        try
        {
            var answer = await client.Send(
                HttpMethod.Post, $"{Base}/takeover/{takeoverId}/standing",
                new ConversationTakeoverStandingRequest(where), ct);
            return answer.Ok;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return false;
        }
    }

    /// <summary>
    /// Says this loop has gone back to its own work, and what it left. The board takes it after the
    /// takeover has ended too. Answers whether it did; never throws.
    /// </summary>
    public async Task<bool> ReturnedAsync(Guid takeoverId, string where, string? report, CancellationToken ct)
    {
        try
        {
            var answer = await client.Send(
                HttpMethod.Post, $"{Base}/takeover/{takeoverId}/returned",
                new ConversationTakeoverReturnedRequest(where, report), ct);
            return answer.Ok;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or HatchException)
        {
            return false;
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

    /// <summary>The checkouts a turn is told about and given: this runner's, and any the stand-down cloned.</summary>
    private IReadOnlyList<CheckoutEntry> _checkouts = runtime.Checkouts;

    public IReadOnlyList<CheckoutEntry> Checkouts
    {
        get => Volatile.Read(ref _checkouts);
        set => Volatile.Write(ref _checkouts, value);
    }

    /// <summary>The tickets a conversation that holds the machine has started, each under the claim that keeps other runners off it.</summary>
    private readonly Dictionary<string, Claim> _claims = [];

    /// <summary>Every key already read from the conversation's tickets file, so each is taken once.</summary>
    private readonly HashSet<string> _read = [];

    private string? _lastKey;

    /// <summary>What the conversation last said, so a claim taken a moment later starts on it rather than on nothing.</summary>
    private string _line = "held by a conversation";

    /// <summary>What the writing turns have used since the claims were taken: the work log's running totals.</summary>
    private TurnTokens _spent = new(0, 0, 0, 0);

    private decimal? _cost;
    private int _turns;
    private DateTimeOffset? _startedAt;
    private string? _agentSession;
    private Guid? _conversation;
    private CancellationTokenSource? _turnCts;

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
            Keep("held by a conversation");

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

            var checkouts = Checkouts;
            var request = new ConversationTurnRequest(
                directory, Model, Effort, PersonOnly.Wrap(turn.Prompt), turn.ConversationId.ToString(), agentSessionId, resume,
                AddDirs: [.. checkouts.Select(c => c.Path)], Settings: runtime.Settings,
                Writes: turn.Writes,
                Instructions: turn.Writes
                    ? TakeoverInstructions.Writing(checkouts, await ProjectsAsync())
                    : TakeoverInstructions.Reading);

            using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Volatile.Write(ref _turnCts, turnCts);
            var turnStarted = runtime.Clock.GetUtcNow();
            if (turn.Writes)
            {
                _conversation = turn.ConversationId;
                _startedAt ??= turnStarted;
            }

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

                // A word said moves the board's quiet window, on every ticket the conversation holds.
                if (turn.Writes) Keep(piece.Kind == TurnPiece.Activity ? piece.Body : "answering in a conversation");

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
                        if (turn.Writes) await TakeTicketsAsync(directory);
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

            if (turn.Writes)
            {
                await TakeTicketsAsync(directory);
                await LogAsync(result, turnStarted);
            }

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
            Volatile.Write(ref _turnCts, null);
            Busy = false;
        }
    }

    /// <summary>Ends the turn in flight, if any: what a takeover that has already ended does to a turn nobody will read.</summary>
    public void Abandon()
    {
        try
        {
            Volatile.Read(ref _turnCts)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Whether any ticket is held on a conversation's behalf.</summary>
    public bool HoldsTickets
    {
        get { lock (_claims) return _claims.Count > 0; }
    }

    /// <summary>
    /// Every project, for the landing rule each is told. A board that cannot be read leaves the turn without
    /// them, which it says: better told nothing than told wrongly.
    /// </summary>
    private async Task<IReadOnlyList<ProjectDto>> ProjectsAsync()
    {
        try
        {
            return await runtime.QuietBoard.ProjectsAsync(ct);
        }
        catch (Exception e) when (e is HatchException or HttpRequestException or OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>
    /// Takes the claim on each ticket the conversation has started since the last look - the keys
    /// <c>hatch start</c> wrote to its file. The claim is on this loop's own checkout, as every claim
    /// it takes is, so no other runner takes the ticket while a person works it.
    /// </summary>
    private async Task TakeTicketsAsync(string directory)
    {
        foreach (var key in ConversationTickets.Read(directory))
        {
            lock (_claims)
            {
                if (!_read.Add(key)) continue;
                _lastKey = key;
            }

            try
            {
                var (claim, refused) = await Claim.TakeAsync(runtime.Board.Client, key, runtime.Where, ct, runtime.Heartbeat);
                if (claim is null)
                {
                    runtime.Say.Complain($"hatch: {key} - a conversation started it, and the claim was not taken: {refused?.Sentence}");
                    continue;
                }

                lock (_claims)
                {
                    claim.Chatter.Line = _line;
                    _claims[key] = claim;
                }
            }
            catch (Exception e) when (e is HatchException or HttpRequestException or OperationCanceledException)
            {
                runtime.Say.Complain($"hatch: {key} - a conversation started it, and the claim was not taken: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Says a line on every held ticket's claim, so the board's quiet window moves while the conversation
    /// works. A claim the board has taken back is let go of here; its key is read again, so a start that
    /// is said a second time takes it.
    /// </summary>
    private void Keep(string line)
    {
        lock (_claims)
        {
            _line = line;
            foreach (var (key, claim) in _claims.ToList())
            {
                if (claim.Lost is not null)
                {
                    _claims.Remove(key);
                    _read.Remove(key);
                    continue;
                }

                claim.Chatter.Line = line;
            }
        }
    }

    /// <summary>
    /// The work log for the last ticket the conversation started, as the session that worked it: one row,
    /// kept current with the running totals, since the board updates it on the ticket and the session.
    /// </summary>
    private async Task LogAsync(TurnResult result, DateTimeOffset turnStarted)
    {
        string? key;
        lock (_claims) key = _lastKey;
        if (key is null || _startedAt is not { } started) return;

        _turns++;
        if (result.Counts is { } counts) _spent += counts;
        if (result.Cost is { } cost) _cost = (_cost ?? 0) + cost;
        if (result.AgentSessionId is { Length: > 0 } session) _agentSession = session;
        if (_agentSession is null) return;

        var now = runtime.Clock.GetUtcNow();
        try
        {
            await runtime.QuietBoard.WorkLogAsync(
                key,
                new WorkLogEntryRequest(
                    SessionId: _agentSession,
                    StartedAt: started,
                    EndedAt: now,
                    DurationMs: (long)(now - started).TotalMilliseconds,
                    Title: "Worked from a conversation",
                    Summary: null,
                    IsError: result.ExitCode != 0,
                    Turns: _turns,
                    CostUsd: _cost,
                    Models: [new WorkLogModelUseDto(Model, _spent.Input, _spent.Output, _spent.CacheCreation, _spent.CacheRead, _cost)],
                    Agent: runtime.Adapter.Id),
                CancellationToken.None);
        }
        catch (Exception e) when (e is HatchException or HttpRequestException)
        {
            runtime.Say.Complain($"hatch: the work log for {key} was not written: {e.Message}");
        }
    }

    /// <summary>
    /// Lets go of every ticket the conversation held, as worked: its work is where it left it, and the
    /// tree is put right by the give-back. The totals start over for the next takeover.
    /// </summary>
    public async Task ReleaseTicketsAsync()
    {
        List<Claim> held;
        lock (_claims)
        {
            held = [.. _claims.Values];
            _claims.Clear();
            _read.Clear();
            _lastKey = null;
        }

        foreach (var claim in held) await claim.ReleaseAsync(ClaimOutcomes.Worked, sessionId: _agentSession);

        _spent = new TurnTokens(0, 0, 0, 0);
        _cost = null;
        _turns = 0;
        _startedAt = null;
        _agentSession = null;
    }
}

/// <summary>
/// The tickets a conversation has started: a file in its own folder, one key a line, which <c>hatch start</c>
/// appends to inside the conversation and the loop reads while a writing turn runs. A file and not a call,
/// because the loop is the one that holds a claim, and the agent's process cannot hand it one.
/// </summary>
public static class ConversationTickets
{
    private const string FileName = "tickets";

    /// <summary>A conversation's folder under <paramref name="temp"/> - the one the loop makes for its turns.</summary>
    public static string Folder(string temp, Guid conversation) => Path.Combine(temp, "conversations", conversation.ToString());

    public static void Add(string temp, Guid conversation, string key)
    {
        var folder = Folder(temp, conversation);
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, FileName), key + "\n");
    }

    /// <summary>The keys in the folder's file, in the order started, each once.</summary>
    public static IReadOnlyList<string> Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            return File.Exists(path)
                ? [.. File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal)]
                : [];
        }
        catch (IOException)
        {
            // Being written as it is read: the next look has it.
            return [];
        }
    }
}

/// <summary>
/// What the agent in a conversation is told, beside the person's words, about the machine it is on (HA-3605).
/// Appended to the agent's own system prompt, on every turn, since it is short and a resumed session may have
/// dropped it. A reading turn is told it cannot change code and how to offer a takeover; a writing one is
/// told where the code is, how each project lands, and what it owes a ticket on the way.
/// </summary>
public static class TakeoverInstructions
{
    public const string Reading =
        """
        This conversation can read the board and the code, and it cannot change either beyond what the board's commands allow. Never say you changed, fixed, committed or pushed anything: you did not, and you cannot here. When what the person asks needs code changed, say so in a sentence, then run `hatch takeover offer`. It offers the person the choice to hand you this machine; it changes nothing by itself. After that, wait for them.
        """;

    public static string Writing(IReadOnlyList<CheckoutEntry> checkouts, IReadOnlyList<ProjectDto> projects)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine("The person has handed you this machine, and this conversation may now change the code and the board, as an unattended session working a ticket may.");
        text.AppendLine();
        text.AppendLine("The checkouts here:");
        foreach (var checkout in checkouts)
            text.AppendLine($"- {checkout.Path}{(checkout.Remote is { Length: > 0 } remote ? $" ({remote})" : "")}");

        text.AppendLine();
        text.AppendLine("How each project lands its work:");
        foreach (var project in projects)
        {
            text.AppendLine(project.Landing == Landings.Trunk
                ? $"- {project.Key}: straight to the trunk, with no pull request. After the push, run `hatch landed KEY`."
                : $"- {project.Key}: by a pull request. Push the branch, then open it with `hatch pr KEY`.");
        }

        if (projects.Count == 0) text.AppendLine("- not known just now: read the project's own rule before pushing.");

        text.AppendLine();
        text.AppendLine(
            """
            Before you change a checkout, read its CLAUDE.md or AGENTS.md and follow it.
            Run `hatch start KEY` before you work a ticket. It moves the ticket, and tells this runner to hold it so that no other runner takes it. Never work a ticket you have not started.
            Test before you push. Push what you commit. Never skip signing: no --no-gpg-sign, and no change to commit.gpgsign. If a commit cannot be signed, say so and stop.
            To end a process that hung, end the one you started, by its id: `taskkill /F /PID <id>` on Windows, `kill <id>` elsewhere. Never end every process with a program's name - `taskkill /IM`, `pkill`, `killall` - since that ends the operator's own windows and programs too.
            If you start a browser yourself, not through a test driver or `hatch render`, pass --use-mock-keychain so macOS does not ask for the login keychain password, and close it when the check ends, even when the check fails.
            When the work is pushed, open the pull request or record the landing as above, then move the ticket to review with `hatch move KEY "In Review"`.
            Say what you did and what you could not. When you are done, ask the person: "Give it back?" Run `hatch takeover give-back` only when they say yes. Giving it back puts every checkout on the trunk and stashes anything uncommitted.
            """);

        return text.ToString();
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
