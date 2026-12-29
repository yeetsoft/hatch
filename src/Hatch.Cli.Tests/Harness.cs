using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// The claude CLI, replaced by whatever the test wants it to be: a run that
/// finishes, one that fails, one that sits there long enough for a heartbeat to
/// be refused underneath it.
/// </summary>
public sealed class FakeSessions : ISessionRunner
{
    /// <summary>Every spawn, in order - so a test can assert that there was not one.</summary>
    public List<SessionRequest> Spawned { get; } = [];

    /// <summary>Every attached spawn.</summary>
    public List<SessionRequest> Attached { get; } = [];

    /// <summary>Set once the session is under way, so a test can act while it runs.</summary>
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Why there is nothing to spawn, when that is the path under test. Null is a CLI that is there.</summary>
    public string? Missing { get; set; }

    /// <summary>
    /// Waits for a session to be under way, and fails saying so rather than
    /// hanging when none ever is. A bare await on <see cref="Started"/> never
    /// returns if the thing under test declines to spawn, and it takes the rest
    /// of its class down with it.
    /// </summary>
    public async Task StartedWithin(int withinMs = 10_000)
    {
        try
        {
            await Started.Task.WaitAsync(TimeSpan.FromMilliseconds(withinMs));
        }
        catch (TimeoutException)
        {
            Assert.Fail($"waited {withinMs}ms for a session to start, and none did");
        }
    }

    /// <summary>
    /// What a session does. The default emits a few events and finishes well; the cheap check session
    /// (<see cref="AgentCheck.Prompt"/>) answers on its result, as the check reads it, and passes.
    /// </summary>
    public Func<SessionRequest, Action<string>?, CancellationToken, Task<SessionResult>> Behaviour { get; set; } =
        (request, onLine, _) =>
        {
            if (request.Prompt == AgentCheck.Prompt) return Task.FromResult(new SessionResult(0, Fixtures.Result()));

            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-api"));
            onLine?.Invoke(Fixtures.Result(said: "```work-log\nDid a thing\n\nIn detail.\n```"));
            return Task.FromResult(new SessionResult(0, ""));
        };

    /// <summary>A session that runs until its token is cancelled, which is what a lost lease does to one.</summary>
    public static Func<SessionRequest, Action<string>?, CancellationToken, Task<SessionResult>> UntilStopped(
        Action? onceRunning = null) =>
        async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-api"));
            onceRunning?.Invoke();

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                // Killed, which is the outcome under test. A killed run reports
                // nothing, exactly as a TERM'd CLI does not get to write a
                // result event.
                return new SessionResult(143, "");
            }

            return new SessionResult(0, "");
        };

    /// <summary>
    /// A session that keeps saying something every ~5ms until its token is
    /// cancelled - the run-time watcher's own counterpart to <see
    /// cref="UntilStopped"/>: this one never goes quiet, so a test driving it
    /// exercises the run-time cap and not the quiet one.
    /// </summary>
    public static Func<SessionRequest, Action<string>?, CancellationToken, Task<SessionResult>> Chattering() =>
        async (_, onLine, ct) =>
        {
            onLine?.Invoke(Fixtures.Init());

            try
            {
                while (true)
                {
                    onLine?.Invoke(Fixtures.ToolUse("Bash", "make test-api"));
                    await Task.Delay(TimeSpan.FromMilliseconds(5), ct);
                }
            }
            catch (OperationCanceledException)
            {
                return new SessionResult(143, "");
            }
        };

    /// <summary>
    /// What a spawned child's pid and start time would be, reported through
    /// <c>onStarted</c> before the behaviour runs. Null is a runner that
    /// reports nothing, which is what every test before the session record
    /// assumed.
    /// </summary>
    public (int Pid, DateTime StartedAt)? Child { get; set; }

    public Task<SessionResult> RunAsync(
        SessionRequest request, Action<string>? onLine, CancellationToken ct, Action<int, DateTime>? onStarted = null)
    {
        Spawned.Add(request);
        Started.TrySetResult();
        if (Child is { } child) onStarted?.Invoke(child.Pid, child.StartedAt);
        return Behaviour(request, onLine, ct);
    }

    public Task<int> AttachAsync(SessionRequest request, CancellationToken ct)
    {
        Attached.Add(request);
        Started.TrySetResult();
        return Task.FromResult(0);
    }

    /// <summary>Every turn asked for, in order - so a test can assert what it was given.</summary>
    public List<ConversationTurnRequest> Turns { get; } = [];

    /// <summary>
    /// What a turn does. The default says one line and ends well, with the
    /// request's own agent session id kept.
    /// </summary>
    public Func<ConversationTurnRequest, Action<TurnPiece>, CancellationToken, Task<TurnResult>> TurnBehaviour { get; set; } =
        (request, onPiece, _) =>
        {
            onPiece(new TurnPiece(TurnPiece.Text, "hello"));
            return Task.FromResult(new TurnResult(0, request.AgentSessionId, 10, 0.01m, null));
        };

    public Task<TurnResult> RunTurnAsync(ConversationTurnRequest request, Action<TurnPiece> onPiece, CancellationToken ct)
    {
        Turns.Add(request);
        return TurnBehaviour(request, onPiece, ct);
    }

    /// <summary>The passes put to this runner, in order.</summary>
    public List<PassRequest> Passes { get; } = [];

    /// <summary>What a pass answers. The default says one word and ends well.</summary>
    public Func<PassRequest, CancellationToken, Task<TurnResult>> PassBehaviour { get; set; } =
        (_, _) => Task.FromResult(new TurnResult(0, "", 10, 0.01m, null, Said: "hello"));

    public Task<TurnResult> RunPassAsync(PassRequest request, CancellationToken ct)
    {
        Passes.Add(request);
        return PassBehaviour(request, ct);
    }

    public bool CanSpawn(out string refusal)
    {
        refusal = Missing ?? "";
        return Missing is null;
    }
}

/// <summary>
/// A build identity a test can set, rather than whatever this run's own
/// assembly happens to carry - see <see cref="CliRevision"/>.
/// </summary>
public sealed record FakeCliRevision(
    string Revision = "dev", int Sequence = 0, DateTimeOffset? BuiltAt = null) : ICliRevision
{
    public bool IsDevelopment => Revision == CliRevision.Development;
}

/// <summary>
/// A second agent, standing in for whatever one that is not Claude would be -
/// its own id, its own resume wording, its own stream format, its own hook
/// shape - so a call site that only works by accident of Claude's own
/// vocabulary leaking through <see cref="IAgentAdapter"/> fails under this one
/// instead of passing by coincidence.
/// </summary>
public sealed class FakeAdapter : IAgentAdapter
{
    public string Id => "fake-agent";

    public string DisplayName => "Fake Agent";

    /// <summary>
    /// What <see cref="CanConverse"/> answers; null takes the interface's own
    /// default (false, "cannot hold a conversation yet"), the same as every
    /// agent that has not said otherwise.
    /// </summary>
    public (bool Can, string Why)? ConverseAnswer { get; set; }

    /// <summary>False for an agent that makes its own session ids, as Codex does.</summary>
    public bool TakesSessionId { get; set; } = true;

    public bool CanConverse(out string refusal)
    {
        if (ConverseAnswer is { } answer)
        {
            refusal = answer.Why;
            return answer.Can;
        }

        refusal = $"{DisplayName} cannot hold a conversation yet";
        return false;
    }

    /// <summary>
    /// What <see cref="CanTakePass"/> answers; null takes the interface's own
    /// default (false, naming this agent as unable to take a pass), the same
    /// as every agent but Claude.
    /// </summary>
    public (bool Can, string Why)? PassAnswer { get; set; }

    public bool CanTakePass(out string refusal)
    {
        if (PassAnswer is { } answer)
        {
            refusal = answer.Why;
            return answer.Can;
        }

        refusal = $"{DisplayName} cannot take a pass: only Claude can be started with no tools, no settings files and no connector";
        return false;
    }

    public IHookOutputWriter HookOutput { get; } = new FakeHookOutputWriter();

    public IUsageProbe? Probe => null;

    public bool CanSpawn(out string refusal)
    {
        refusal = "";
        return true;
    }

    /// <summary>How many times the loop asked this adapter to re-read its list.</summary>
    public int Refreshed { get; private set; }

    public void Refresh()
    {
        Refreshed++;

        // A pulled model is on the server's list the next time it is read.
        Models = [.. Models, .. _held.Where(id => !Models.Contains(id))];
    }

    private readonly List<string> _held = [];

    /// <summary>Every id the loop asked this adapter to pull, in order.</summary>
    public List<string> Pulled { get; } = [];

    /// <summary>The reason <see cref="PullAsync"/> answers with; null pulls.</summary>
    public string? PullFailure { get; set; }

    /// <summary>When set, a pull waits on this task before it answers - a pull held open.</summary>
    public Task? PullGate { get; set; }

    public async Task<string?> PullAsync(string model, CancellationToken ct)
    {
        Pulled.Add(model);
        if (PullGate is { } gate) await gate.WaitAsync(ct);
        if (PullFailure is not null) return PullFailure;

        _held.Add(model);
        return null;
    }

    /// <summary>The digest each model name answers, as a server's list would; absent is null.</summary>
    public Dictionary<string, string> Digests { get; } = [];

    public string? Digest(string? model) => model is not null && Digests.TryGetValue(model, out var d) ? d : null;

    /// <summary>The Ollama id a model name spilled as, as a server's loaded list would say; absent fit or is not loaded.</summary>
    public Dictionary<string, string> Spills { get; } = [];

    /// <summary>Every model name the loop asked <see cref="SpilledAsync"/> about, in order.</summary>
    public List<string?> Asked { get; } = [];

    public Task<string?> SpilledAsync(string? model, CancellationToken ct)
    {
        Asked.Add(model);
        return Task.FromResult(model is not null && Spills.TryGetValue(model, out var id) ? id : null);
    }

    /// <summary>
    /// Set to make <see cref="CanDeny"/> refuse a row carrying at least one
    /// denied-tools rule, with this sentence; null, or a row with no rules at
    /// all, takes it.
    /// </summary>
    public string? CanDenyRefusal { get; set; }

    public bool CanDeny(IReadOnlyList<string> rules, out string refusal)
    {
        if (rules.Count > 0 && CanDenyRefusal is { } why)
        {
            refusal = why;
            return false;
        }

        refusal = "";
        return true;
    }

    /// <summary>
    /// Set to make <see cref="CanServe"/> refuse a row pinned to any model at
    /// all, with this sentence; null, or a row with no model, takes it.
    /// </summary>
    public string? CanServeRefusal { get; set; }

    public bool CanServe(string? model, out string refusal)
    {
        if (!string.IsNullOrEmpty(model) && CanServeRefusal is { } why)
        {
            refusal = why;
            return false;
        }

        refusal = "";
        return true;
    }

    /// <summary>What this agent says it can spawn; set it empty to say it can name nothing.</summary>
    public IReadOnlyList<string> Models { get; set; } = ModelFamilies.Aliases;

    public bool PromptOnStdin { get; set; } = true;

    public bool CanHook { get; set; } = true;

    /// <summary>Every request <see cref="Release"/> was called with, in order.</summary>
    public List<SessionRequest> Released { get; } = [];

    /// <summary>Makes <see cref="WriteHooks"/> return null, as a write that failed would.</summary>
    public bool HooksFail { get; set; }

    /// <summary>The child a spawn runs, where a test wants a real one; otherwise a name nothing answers to.</summary>
    public Func<SessionRequest, ProcessStartInfo>? Spawn { get; set; }

    /// <summary>Run inside <see cref="CreateReader"/>, where a reader that mints a session id would write it.</summary>
    public Action<RunFacts>? OnReader { get; set; }

    public ProcessStartInfo BuildHeadless(SessionRequest request) => Spawn?.Invoke(request) ?? new() { FileName = "fake-agent" };

    public ProcessStartInfo BuildAttached(SessionRequest request) => Spawn?.Invoke(request) ?? new() { FileName = "fake-agent" };

    public void Release(SessionRequest request) => Released.Add(request);

    public IAgentStreamReader CreateReader(string root, RunFacts facts, string model)
    {
        OnReader?.Invoke(facts);
        return new FakeStreamReader(facts, ResumeCommand, StreamUsage);
    }

    public string? ReadClosing(string json) => null;

    public string ResumeCommand(string sessionId) => $"fake-agent --resume {sessionId}";

    public IAgentHooks? WrittenHooks { get; private set; }

    public IAgentHooks? WriteHooks(string temp, string key, string hatch, string? rtk) =>
        HooksFail ? null : WrittenHooks = SessionHooks.Write(temp, key, hatch, rtk);

    public UsageLimit.Recognised? Limit { get; set; }

    /// <summary>What <see cref="RecogniseLimit"/> was last asked about - the run's last words, as the increment settled on them.</summary>
    public string? LimitAskedAbout { get; private set; }

    public UsageLimit.Recognised? RecogniseLimit(string? said, DateTimeOffset endedAt, TimeZoneInfo? runnerZone = null)
    {
        LimitAskedAbout = said;
        return Limit;
    }

    public ModelRefusal.Recognised? ModelRefused { get; set; }

    /// <summary>The usage windows the reader reports once the stream ends - empty unless a test sets them.</summary>
    public IReadOnlyList<UsageWindow> StreamUsage { get; set; } = [];

    public ModelRefusal.Recognised? RecogniseModelRefusal(string? said, DateTimeOffset endedAt, TimeZoneInfo? runnerZone = null) =>
        ModelRefused;

    /// <summary>What <see cref="RecogniseAuthFailure"/> was last asked about.</summary>
    public string? AuthAskedAbout { get; private set; }

    /// <summary>
    /// Delegates to the real <see cref="AuthFailure.Claude"/> patterns, rather
    /// than answering a settable property the way <see cref="ModelRefused"/>
    /// does - so the increment is exercised against the real recogniser, not
    /// a fake's own say-so.
    /// </summary>
    public AuthFailure.Recognised? RecogniseAuthFailure(string? said)
    {
        AuthAskedAbout = said;
        return AuthFailure.Claude(said);
    }

    /// <summary>Where <see cref="OutputLastMessagePath"/> answers from - null unless a test sets it.</summary>
    public string? OutputLastMessageFile { get; set; }

    public string? OutputLastMessagePath(SessionRequest request) => OutputLastMessageFile;
}

/// <summary>
/// The fake's own stream format - a line read back by nothing Claude ever
/// wrote: <c>FAKE-RESULT sessionId|title|summary|turns|costUsd|durationMs</c>,
/// pipe-delimited, with none of <see cref="StreamRender"/>'s stream-json.
/// </summary>
internal sealed class FakeStreamReader(RunFacts facts, Func<string, string> resumeCommand, IReadOnlyList<UsageWindow> usage) : IAgentStreamReader
{
    private const string Prefix = "FAKE-RESULT ";

    /// <summary>
    /// <c>FAKE-ERROR-RESULT sessionId|text</c> - a session that started (a
    /// result counts as started, same as a real one) and ended with an
    /// errored result, carrying <c>text</c> as both the result's own text and
    /// its summary. A second, narrower format from the plain one above
    /// because most tests want <c>IsError: false</c> and no readers of this
    /// one care about turns, cost or duration.
    /// </summary>
    private const string ErrorPrefix = "FAKE-ERROR-RESULT ";

    public long TokensSoFar => 0;

    public int Requests => 0;

    public long PeakContextTokens => 0;

    public IReadOnlyList<WorkLogReadDto> Reads => [];

    public IReadOnlyList<UsageWindow> Usage => usage;

    public DateTimeOffset? UsageReadAt => null;

    public OpenCall? Open => null;

    public IEnumerable<string> Read(string raw)
    {
        if (raw.StartsWith(ErrorPrefix, StringComparison.Ordinal))
        {
            var errorFields = raw[ErrorPrefix.Length..].Split('|');
            var errorSessionId = errorFields[0];
            var text = errorFields[1];

            facts.SessionId = errorSessionId;
            facts.ResultText = text;
            facts.Result = new WorkLogEntryRequest(
                SessionId: errorSessionId,
                StartedAt: default,
                EndedAt: default,
                DurationMs: 0,
                Title: null,
                Summary: text,
                IsError: true,
                Turns: 0,
                CostUsd: null,
                Models: null);

            yield return $"fake-agent: ended with an error - {text}";
            yield break;
        }

        if (!raw.StartsWith(Prefix, StringComparison.Ordinal)) yield break;

        var fields = raw[Prefix.Length..].Split('|');
        var sessionId = fields[0];
        var title = fields[1];
        var summary = fields[2];
        var turns = int.Parse(fields[3], CultureInfo.InvariantCulture);
        var costUsd = decimal.Parse(fields[4], CultureInfo.InvariantCulture);
        var durationMs = long.Parse(fields[5], CultureInfo.InvariantCulture);

        facts.SessionId = sessionId;
        facts.CostUsd = costUsd;
        facts.Result = new WorkLogEntryRequest(
            SessionId: sessionId,
            StartedAt: default,
            EndedAt: default,
            DurationMs: durationMs,
            Title: title,
            Summary: summary,
            IsError: false,
            Turns: turns,
            CostUsd: costUsd,
            Models: null);

        yield return $"fake-agent: done in {turns} turns";
        yield return $"hatch:   join it with  {resumeCommand(sessionId)}";
    }
}

/// <summary>
/// The fake's own hook-answer shape - a <c>Kind</c>/<c>Text</c> record, plainly
/// serialised, obviously not <see cref="StopBlock"/>/<see cref="PostToolUseOutput"/>
/// (neither "decision" nor "hookSpecificOutput" appear in it) and never
/// mentioning Claude.
/// </summary>
internal sealed class FakeHookOutputWriter : IHookOutputWriter
{
    public string WriteStop(string text) => JsonSerializer.Serialize(new FakeHookLine("stop", text));

    public string WritePostToolUse(string text) => JsonSerializer.Serialize(new FakeHookLine("post-tool-use", text));
}

internal sealed record FakeHookLine(string Kind, string Text);

/// <summary>The tree between increments, without a remote to fetch from.</summary>
/// <remarks>
/// A factory rather than one <see cref="IWorkspace"/>, since <see
/// cref="Runtime.Workspace"/> takes a path and a base branch and can be asked
/// for more than one checkout in a pass. <see cref="Prepared"/> is the paths
/// asked for, in order - both the count a single-checkout test wants and the
/// sequence a multi-checkout one does.
/// </remarks>
public sealed class FakeWorkspace
{
    /// <summary>What any checkout not named in <see cref="AnswerFor"/> resets to.</summary>
    public Reset Answer { get; set; } = Reset.Ready;

    /// <summary>
    /// Answers for the next calls to <see cref="IWorkspace.Prepare"/>, in
    /// order - dequeued ahead of <see cref="AnswerFor"/> and <see cref="Answer"/>,
    /// for a test where the same checkout is prepared more than once in a pass
    /// (a merge cleared by <c>--abort-merge</c>, say, and then found ready).
    /// </summary>
    public Queue<Reset> PrepareAnswers { get; } = [];

    /// <summary>What one particular checkout resets to, overriding <see cref="Answer"/>.</summary>
    public Dictionary<string, Reset> AnswerFor { get; } = [];

    /// <summary>Every path a pass asked to be made current, in the order it asked.</summary>
    public List<string> Prepared { get; } = [];

    /// <summary>
    /// Run at the moment a reset is asked for, so a test can look at what had
    /// already happened by then. The order is the acceptance criterion: a ticket
    /// is claimed before the fetch, not after it.
    /// </summary>
    public Action? Watching { get; set; }

    /// <summary>
    /// Everything a pass asked of any checkout, in order and in one list -
    /// <c>prepare</c>, <c>enter</c>, <c>plan</c>, <c>leave</c> and <c>return</c>,
    /// each with the path - so the order between them can be asserted, and not
    /// only the order within each.
    /// </summary>
    public List<string> Calls { get; } = [];

    /// <summary>What a checkout not named in <see cref="EntryFor"/> finds: no branch, and a name to cut.</summary>
    public Func<string, string, BranchEntry>? Entry { get; set; }

    /// <summary>One checkout's own answer to branch entry.</summary>
    public Dictionary<string, BranchEntry> EntryFor { get; } = [];

    /// <summary>The lines <see cref="IWorkspace.Leave"/> answers with, for every checkout.</summary>
    public List<string> LeaveNotes { get; } = [];

    /// <summary>What <c>Heads</c> answers for a checkout - null, like an origin that did not answer, unless a test says.</summary>
    public Dictionary<string, RemoteHeads?> HeadsFor { get; } = [];

    /// <summary>What <c>BranchHolds</c> answers for a branch, for every checkout. Absent is a branch that holds.</summary>
    public Dictionary<string, BranchHolding> HoldingFor { get; } = [];

    /// <summary>What <c>Fetch</c> answers, for every checkout.</summary>
    public bool FetchAnswer { get; set; } = true;

    /// <summary>Whether a sha is on the trunk in one checkout. Absent is not on the trunk.</summary>
    public Dictionary<(string Path, string Sha), bool> OnTrunkFor { get; } = [];

    /// <summary>What <c>Check</c> answers for one issue in one checkout. Absent is a check that could not be made.</summary>
    public Dictionary<(string Path, string Key), Verdict?> Verdicts { get; } = [];

    /// <summary>What <c>Sync</c> answers for one issue in one checkout. Absent is a branch already current.</summary>
    public Dictionary<(string Path, string Key), Synced> SyncedFor { get; } = [];

    /// <summary>What <c>Leave</c> hands back as the verdict on origin's branch, per checkout.</summary>
    public Dictionary<string, Verdict?> FoundFor { get; } = [];

    /// <summary>Each <c>Leave</c>, with whether the pull request was to be synced and the recorded branch it was given.</summary>
    public List<(string Path, string Key, bool Sync, string? RecordedBranch)> Left { get; } = [];

    /// <summary>What each <c>Leave</c> was given to carry, in the same order as <see cref="Left"/>.</summary>
    public List<Carrying?> LeftCarrying { get; } = [];

    /// <summary>What each <c>Enter</c> was given as the answer to a which-branch question.</summary>
    public List<string?> Answers { get; } = [];

    /// <summary>What each <c>Enter</c> was given as the branch of the recorded pull request.</summary>
    public List<string?> Preferred { get; } = [];

    /// <summary>Whether <see cref="IWorkspace.Prepare"/> was told to stash, per call.</summary>
    public List<bool> Stashed { get; } = [];

    /// <summary>
    /// Thrown out of <see cref="IWorkspace.Prepare"/> the next time it is
    /// called, instead of answering - what a git command failing outright, and
    /// not merely coming back <see cref="Reset.Never"/>, looks like.
    /// </summary>
    public Exception? PrepareThrows { get; set; }

    /// <summary>The same, for <see cref="IWorkspace.Enter"/>.</summary>
    public Exception? EnterThrows { get; set; }

    /// <summary>What <c>PushForLimit</c> answers, per checkout - nothing to push unless a test says.</summary>
    public Dictionary<string, LimitPushed> PushFor { get; } = [];

    /// <summary>Every <c>PushForLimit</c>, as <c>path key</c>, in order.</summary>
    public List<string> Pushed { get; } = [];

    /// <summary>What <c>DiffStat</c> answers, per checkout - null unless a test says.</summary>
    public Dictionary<string, string?> DiffStatFor { get; } = [];

    /// <summary>What <c>Since</c> answers, per checkout - nothing unless a test says.</summary>
    public Dictionary<string, IReadOnlyList<PathCommits>> SinceFor { get; } = [];

    /// <summary>Every <c>Since</c>, as the paths it was asked about, in order.</summary>
    public List<IReadOnlyList<string>> SinceAsked { get; } = [];

    /// <summary>Every <c>Since</c>, as the date it was asked from, in order.</summary>
    public List<DateTimeOffset> SinceAt { get; } = [];

    /// <summary>What <c>ReadBlob</c> answers, per checkout/trunk/path - absent unless a test says.</summary>
    public Dictionary<(string Path, string Trunk, string BlobPath), BlobRead> BlobsFor { get; } = [];

    /// <summary>What <c>TreeUnchanged</c> answers, for every checkout - clean unless a test says otherwise.</summary>
    public bool TreeUnchangedAnswer { get; set; } = true;

    /// <summary>What <c>Presence</c> answers for one issue in one checkout. Absent is no branch on origin at all.</summary>
    public Dictionary<(string Path, string Key), BranchPresence> PresenceFor { get; } = [];

    /// <summary>What <c>AbortMerge</c> answers, for every checkout - a clean abort unless a test says otherwise.</summary>
    public ForcedAbort AbortMergeAnswer { get; set; } = new(AbortOutcome.Aborted, false, 0, null, null);

    /// <summary>What <c>MergeBlocked</c> reads, for every checkout - null unless a test says what the reset stopped on.</summary>
    public MergeBlock? MergeBlockAnswer { get; set; }

    /// <summary>Every <c>GiveBack</c>: the checkout and what the stash would say left the tree as it was.</summary>
    public List<(string Path, string Left)> GivenBack { get; } = [];

    /// <summary>The notes every <c>GiveBack</c> answers with.</summary>
    public List<string> GiveBackNotes { get; } = [];

    public IWorkspace For(string path, string? baseBranch) => new Bound(this, path);

    private sealed class Bound(FakeWorkspace owner, string path) : IWorkspace
    {
        public Reset Prepare(bool stash = true)
        {
            owner.Prepared.Add(path);
            owner.Calls.Add($"prepare {path}");
            owner.Stashed.Add(stash);
            owner.Watching?.Invoke();
            if (owner.PrepareThrows is { } thrown) throw thrown;
            if (owner.PrepareAnswers.Count > 0) return owner.PrepareAnswers.Dequeue();
            return owner.AnswerFor.GetValueOrDefault(path, owner.Answer);
        }

        public BranchEntry Enter(string key, string title, string? answer, bool trunkLanding = false, string? prefer = null)
        {
            owner.Calls.Add($"enter {path}");
            owner.Answers.Add(answer);
            owner.Preferred.Add(prefer);
            if (owner.EnterThrows is { } thrown) throw thrown;
            return Answer(key, title, trunkLanding);
        }

        public BranchEntry Plan(string key, string title, string? answer, bool trunkLanding = false, string? prefer = null)
        {
            owner.Calls.Add($"plan {path}");
            return Answer(key, title, trunkLanding) is var entry
                ? new BranchEntry
                {
                    Path = entry.Path, Kind = entry.Kind, Branch = entry.Branch, Sha = entry.Sha, Ahead = entry.Ahead,
                    Merge = entry.Merge, Conflicted = entry.Conflicted, Candidates = entry.Candidates,
                    Merged = entry.Merged, Cut = entry.Cut, Planned = true,
                    Held = entry.Held, PullRequestLeftOn = entry.PullRequestLeftOn,
                    Trunk = entry.Trunk, TrunkLanding = entry.TrunkLanding, AsksReadme = entry.AsksReadme,
                }
                : entry;
        }

        public BranchPresence Presence(string key)
        {
            owner.Calls.Add($"presence {path} {key}");
            return owner.PresenceFor.GetValueOrDefault((path, key));
        }

        public Leaving Leave(string key, bool syncPullRequest, string? recordedBranch = null, Carrying? carry = null)
        {
            owner.Calls.Add($"leave {path}");
            owner.Left.Add((path, key, syncPullRequest, recordedBranch));
            owner.LeftCarrying.Add(carry);
            return new Leaving(path, [.. owner.LeaveNotes], owner.FoundFor.GetValueOrDefault(path));
        }

        public IReadOnlyList<string> GiveBack(string left)
        {
            owner.Calls.Add($"give-back {path}");
            owner.GivenBack.Add((path, left));
            return [.. owner.GiveBackNotes];
        }

        public RemoteHeads? Heads()
        {
            owner.Calls.Add($"heads {path}");
            return owner.HeadsFor.GetValueOrDefault(path);
        }

        public bool Fetch()
        {
            owner.Calls.Add($"fetch {path}");
            return owner.FetchAnswer;
        }

        public BranchHolding BranchHolds(string branch, string sha)
        {
            owner.Calls.Add($"branch-holds {path} {branch}");
            return owner.HoldingFor.GetValueOrDefault(branch, BranchHolding.Holds);
        }

        public (string? Full, bool OnTrunk) ResolveOnTrunk(string sha, string trunk)
        {
            owner.Calls.Add($"resolve {path} {sha}");
            return (sha, owner.OnTrunkFor.GetValueOrDefault((path, sha)));
        }

        public Verdict? Check(string key, string? playbookFilePath = null, string? recordedBranch = null)
        {
            owner.Calls.Add($"check {path} {key}{(recordedBranch is null ? "" : $" {recordedBranch}")}");
            return owner.Verdicts.GetValueOrDefault((path, key));
        }

        public Synced Sync(string key, string? recordedBranch = null)
        {
            owner.Calls.Add($"sync {path} {key}{(recordedBranch is null ? "" : $" {recordedBranch}")}");
            return owner.SyncedFor.GetValueOrDefault((path, key), new Synced(SyncOutcome.Current));
        }

        public void Return() => owner.Calls.Add($"return {path}");

        public LimitPushed PushForLimit(string key, string title)
        {
            owner.Calls.Add($"push {path}");
            owner.Pushed.Add($"{path} {key}");
            return owner.PushFor.GetValueOrDefault(path, new LimitPushed(LimitPush.Nothing, null, null, null));
        }

        public string? DiffStat(string branch)
        {
            owner.Calls.Add($"diff {path}");
            return owner.DiffStatFor.GetValueOrDefault(path);
        }

        public IReadOnlyList<PathCommits> Since(DateTimeOffset at, IReadOnlyList<string> paths)
        {
            owner.Calls.Add($"since {path}");
            owner.SinceAsked.Add(paths);
            owner.SinceAt.Add(at);
            return owner.SinceFor.GetValueOrDefault(path) ?? [];
        }

        public bool TreeUnchanged(string head)
        {
            owner.Calls.Add($"tree-unchanged {path}");
            return owner.TreeUnchangedAnswer;
        }

        public BlobRead ReadBlob(string trunk, string blobPath)
        {
            owner.Calls.Add($"read-blob {path} {trunk} {blobPath}");
            return owner.BlobsFor.GetValueOrDefault((path, trunk, blobPath), new BlobRead(BlobOutcome.Absent, null, null));
        }

        public ForcedAbort AbortMerge()
        {
            owner.Calls.Add($"abort-merge {path}");
            return owner.AbortMergeAnswer;
        }

        public MergeBlock? MergeBlocked => owner.MergeBlockAnswer;

        private BranchEntry Answer(string key, string title, bool trunkLanding) =>
            owner.EntryFor.TryGetValue(path, out var one) ? one
            : owner.Entry?.Invoke(path, key)
              ?? new BranchEntry { Path = path, Kind = BranchKind.None, Cut = Branches.Cut(key, title), TrunkLanding = trunkLanding };
    }
}

/// <summary>
/// The forge, without one to ask: a test says what the build on a sha came to,
/// and reads back every question. Silent until told - a forge that cannot answer
/// and does not say why, so a test that is not about builds hears nothing of them.
/// </summary>
public sealed class FakeForge
{
    /// <summary>Every read asked for, as <c>path sha</c>, in order.</summary>
    public List<string> Reads { get; } = [];

    /// <summary>Every log asked for, by the check's name.</summary>
    public List<string> Logs { get; } = [];

    /// <summary>What every read answers, unless <see cref="ReadFor"/> says otherwise.</summary>
    public ForgeAnswer Answer { get; set; } = new(null, null);

    /// <summary>What a read of one sha answers.</summary>
    public Dictionary<string, ForgeAnswer> ReadFor { get; } = [];

    /// <summary>What a read answers, given the path and the sha - for a test that has to say something different the second time.</summary>
    public Func<string, string, ForgeAnswer?>? Reading { get; set; }

    /// <summary>The excerpt a failing check's log gives, by the check's name. Absent is no log.</summary>
    public Dictionary<string, string> Excerpts { get; } = [];

    /// <summary>Every canonical identity a forge was made for, in order.</summary>
    public List<string?> Canonicals { get; } = [];

    /// <summary>Every pull request asked for, as <c>path url</c>, in order.</summary>
    public List<string> PullRequestReads { get; } = [];

    /// <summary>What every pull request read answers, unless <see cref="PullRequestFor"/> says otherwise.</summary>
    public PullRequestAnswer PullRequestAnswer { get; set; } = new(null, null);

    /// <summary>What a read of one pull request's url answers.</summary>
    public Dictionary<string, PullRequestAnswer> PullRequestFor { get; } = [];

    /// <summary>Every list of open pull requests asked for, as the path, in order.</summary>
    public List<string> PullRequestListReads { get; } = [];

    /// <summary>Every list of finished runs asked for, as the path, in order.</summary>
    public List<string> FinishedRunReads { get; } = [];

    /// <summary>What every read of finished runs answers.</summary>
    public FinishedRunsAnswer FinishedRuns { get; set; } = new([], null);

    /// <summary>Every read of a run's marks, as <c>path suite</c>, in order.</summary>
    public List<string> RunMarkReads { get; } = [];

    /// <summary>What every read of a run's marks answers, unless <see cref="RunMarksFor"/> says otherwise.</summary>
    public RunMarksAnswer RunMarks { get; set; } = new([], null);

    /// <summary>What a read of one check suite's marks answers.</summary>
    public Dictionary<long, RunMarksAnswer> RunMarksFor { get; } = [];

    /// <summary>What every list of open pull requests answers. By default it accounts for no row, so each falls back to its own read.</summary>
    public PullRequestListAnswer PullRequestList { get; set; } = new(new Dictionary<string, PullRequestAnswer>(), null);

    /// <summary>
    /// What a pull request read answers, given the path, the url and the
    /// 1-based call number for that url - for a test that has to say
    /// something different the second time, the way <see cref="Reading"/>
    /// does for a build. Consulted before <see cref="PullRequestFor"/> and
    /// <see cref="PullRequestAnswer"/>; a null result falls through to them.
    /// </summary>
    public Func<string, string, int, PullRequestAnswer?>? PullRequestReading { get; set; }

    private readonly Dictionary<string, int> _pullRequestCalls = [];

    /// <summary>Every author association asked for, as <c>path number</c>, in order.</summary>
    public List<string> AssociationReads { get; } = [];

    /// <summary>What every author association read answers, unless <see cref="AssociationFor"/> says otherwise.</summary>
    public AssociationAnswer AssociationAnswer { get; set; } = new("MEMBER", null);

    /// <summary>What the association read of one pull request's number answers.</summary>
    public Dictionary<long, AssociationAnswer> AssociationFor { get; } = [];

    /// <summary>Every merge asked for, with the sha it carried, in order.</summary>
    public List<(string Path, string Url, string Sha)> MergeCalls { get; } = [];

    /// <summary>What every merge attempt answers, unless <see cref="MergeFor"/> says otherwise.</summary>
    public MergeAnswer MergeAnswer { get; set; } = new(false, null);

    /// <summary>What a merge of one pull request's url answers.</summary>
    public Dictionary<string, MergeAnswer> MergeFor { get; } = [];

    /// <summary>Every close asked for, in order.</summary>
    public List<(string Path, string Url)> CloseCalls { get; } = [];

    /// <summary>What every close attempt answers. By default it closes.</summary>
    public CloseAnswer CloseAnswer { get; set; } = new(true, null);

    /// <summary>The body each pull request holds, by url. A url with none reads as empty; a successful edit stores here.</summary>
    public Dictionary<string, string> Bodies { get; } = [];

    /// <summary>Every body read asked for, by url, in order.</summary>
    public List<string> BodyReads { get; } = [];

    /// <summary>Every body edit asked for, in order.</summary>
    public List<(string Path, string Url, string Body)> BodyEdits { get; } = [];

    /// <summary>When set, what every body read answers instead of the stored body.</summary>
    public PullRequestBodyAnswer? BodyAnswer { get; set; }

    /// <summary>When set, what every body edit answers instead of storing the body.</summary>
    public BodyEditAnswer? EditAnswer { get; set; }

    /// <summary>Every comment on a pull request asked for, in order.</summary>
    public List<(string Path, string Url, string Body)> Comments { get; } = [];

    /// <summary>When set, what every pull request comment answers instead of storing it.</summary>
    public CommentAnswer? CommentAnswer { get; set; }

    /// <summary>When set, what the next pull request comments answer, one each, before <see cref="CommentAnswer"/> is looked at.</summary>
    public Queue<CommentAnswer> CommentAnswers { get; } = new();

    /// <summary>Every pull request asked to be opened, in order.</summary>
    public List<(string Path, string Head, string Trunk, string Title, string Body)> Opened { get; } = [];

    /// <summary>What every attempt to open a pull request answers, unless <see cref="OpenFor"/> says otherwise. By default it opens one.</summary>
    public PullRequestOpenAnswer OpenAnswer { get; set; } = new("https://forge.example.test/pull/1", null);

    /// <summary>What opening from one head branch answers.</summary>
    public Dictionary<string, PullRequestOpenAnswer> OpenFor { get; } = [];

    /// <summary>Every update asked for, with the number and sha it carried, in order.</summary>
    public List<(string Path, long Number, string Sha)> UpdateCalls { get; } = [];

    /// <summary>What every update attempt answers, unless <see cref="UpdateFor"/> says otherwise.</summary>
    public UpdateAnswer UpdateAnswer { get; set; } = new(null, null);

    /// <summary>What an update of one pull request's number answers.</summary>
    public Dictionary<long, UpdateAnswer> UpdateFor { get; } = [];

    /// <summary>Every re-run asked for, with the job id it carried (null for a check with none), in order.</summary>
    public List<(string Path, long? JobId)> RerunCalls { get; } = [];

    /// <summary>What every re-run attempt answers, unless <see cref="RerunFor"/> says otherwise.</summary>
    public RerunAnswer RerunAnswer { get; set; } = new(null, null);

    /// <summary>What a re-run of one job id answers.</summary>
    public Dictionary<long, RerunAnswer> RerunFor { get; } = [];

    /// <summary>Every file link asked for, as the path, the file and the trunk, in order.</summary>
    public List<(string Path, string FilePath, string Trunk)> FileUrlCalls { get; } = [];

    /// <summary>What every file link answers, unless <see cref="FileUrlFor"/> says otherwise. Null is no link.</summary>
    public string? FileUrl { get; set; }

    /// <summary>What the link for one file path answers.</summary>
    public Dictionary<string, string?> FileUrlFor { get; } = [];

    /// <summary>Every sign-in check asked for, as the path and the canonical identity it was given, in order.</summary>
    public List<(string Path, string? Canonical)> SignInAsked { get; } = [];

    /// <summary>What every sign-in check answers. By default no answer, so a test that is not about the forge hears nothing of it.</summary>
    public ForgeSignInAnswer SignIn { get; set; } = new(null, null);

    public IForge For(string path, string? canonical)
    {
        Canonicals.Add(canonical);
        return new Bound(this, path);
    }

    private sealed class Bound(FakeForge owner, string path) : IForge
    {
        public Task<ForgeAnswer> ReadAsync(string sha, CancellationToken ct)
        {
            owner.Reads.Add($"{path} {sha}");
            return Task.FromResult(
                owner.Reading?.Invoke(path, sha) ?? owner.ReadFor.GetValueOrDefault(sha, owner.Answer));
        }

        public Task<string?> LogAsync(FailingCheck check, CancellationToken ct)
        {
            owner.Logs.Add(check.Name);
            return Task.FromResult(owner.Excerpts.GetValueOrDefault(check.Name));
        }

        public Task<PullRequestAnswer> ReadPullRequestAsync(string url, CancellationToken ct)
        {
            owner.PullRequestReads.Add($"{path} {url}");
            var call = owner._pullRequestCalls[url] = owner._pullRequestCalls.GetValueOrDefault(url) + 1;
            return Task.FromResult(
                owner.PullRequestReading?.Invoke(path, url, call)
                ?? owner.PullRequestFor.GetValueOrDefault(url, owner.PullRequestAnswer));
        }

        public Task<PullRequestListAnswer> ReadOpenPullRequestsAsync(CancellationToken ct)
        {
            owner.PullRequestListReads.Add(path);
            return Task.FromResult(owner.PullRequestList);
        }

        public Task<FinishedRunsAnswer> ReadFinishedRunsAsync(CancellationToken ct)
        {
            owner.FinishedRunReads.Add(path);
            return Task.FromResult(owner.FinishedRuns);
        }

        public Task<RunMarksAnswer> ReadRunMarksAsync(long suite, CancellationToken ct)
        {
            owner.RunMarkReads.Add($"{path} {suite}");
            return Task.FromResult(owner.RunMarksFor.GetValueOrDefault(suite, owner.RunMarks));
        }

        public Task<AssociationAnswer> ReadAssociationAsync(long number, CancellationToken ct)
        {
            owner.AssociationReads.Add($"{path} {number}");
            return Task.FromResult(owner.AssociationFor.GetValueOrDefault(number, owner.AssociationAnswer));
        }

        public Task<MergeAnswer> MergeAsync(string url, string sha, CancellationToken ct)
        {
            owner.MergeCalls.Add((path, url, sha));
            return Task.FromResult(owner.MergeFor.GetValueOrDefault(url, owner.MergeAnswer));
        }

        public Task<CloseAnswer> CloseAsync(string url, CancellationToken ct)
        {
            owner.CloseCalls.Add((path, url));
            return Task.FromResult(owner.CloseAnswer);
        }

        public Task<PullRequestBodyAnswer> ReadBodyAsync(string url, CancellationToken ct)
        {
            owner.BodyReads.Add(url);
            return Task.FromResult(owner.BodyAnswer ?? new PullRequestBodyAnswer(owner.Bodies.GetValueOrDefault(url, ""), null));
        }

        public Task<BodyEditAnswer> EditBodyAsync(string url, string body, CancellationToken ct)
        {
            owner.BodyEdits.Add((path, url, body));
            if (owner.EditAnswer is { } answer) return Task.FromResult(answer);

            owner.Bodies[url] = body;
            return Task.FromResult(new BodyEditAnswer(true, null));
        }

        public Task<CommentAnswer> CommentAsync(string url, string body, CancellationToken ct)
        {
            owner.Comments.Add((path, url, body));
            if (owner.CommentAnswers.TryDequeue(out var next)) return Task.FromResult(next);
            if (owner.CommentAnswer is { } answer) return Task.FromResult(answer);

            return Task.FromResult(new CommentAnswer(true, null));
        }

        public Task<PullRequestOpenAnswer> OpenPullRequestAsync(
            string head, string trunk, string title, string body, CancellationToken ct)
        {
            owner.Opened.Add((path, head, trunk, title, body));
            return Task.FromResult(owner.OpenFor.GetValueOrDefault(head, owner.OpenAnswer));
        }

        public Task<UpdateAnswer> UpdateAsync(long number, string sha, CancellationToken ct)
        {
            owner.UpdateCalls.Add((path, number, sha));
            return Task.FromResult(owner.UpdateFor.GetValueOrDefault(number, owner.UpdateAnswer));
        }

        public Task<RerunAnswer> RerunAsync(FailingCheck check, CancellationToken ct)
        {
            owner.RerunCalls.Add((path, check.JobId));
            return Task.FromResult(check.JobId is { } job
                ? owner.RerunFor.GetValueOrDefault(job, owner.RerunAnswer)
                : owner.RerunAnswer);
        }

        public Task<string?> FileUrlAsync(string filePath, string trunk, CancellationToken ct)
        {
            owner.FileUrlCalls.Add((path, filePath, trunk));
            return Task.FromResult(owner.FileUrlFor.GetValueOrDefault(filePath, owner.FileUrl));
        }

        public Task<ForgeSignInAnswer> CheckSignInAsync(TimeSpan limit, CancellationToken ct) => Task.FromResult(owner.SignIn);
    }
}

/// <summary>
/// A clone, without a network to make one from: a test sets what each attempt
/// answers, and reads back every remote and path asked for.
/// </summary>
public sealed class FakeClone
{
    /// <summary>Every clone asked for, in order.</summary>
    public List<(string Remote, string Path)> Requested { get; } = [];

    /// <summary>What every attempt answers with. Null - the default - is success.</summary>
    public string? Error { get; set; }

    /// <summary>One remote's own answer, overriding <see cref="Error"/> for it alone.</summary>
    public Dictionary<string, string?> ErrorFor { get; } = [];

    /// <summary>Run at the moment a clone is attempted, so a test can look at what had already happened by then.</summary>
    public Action? Watching { get; set; }

    public Func<string, string, IClone> Factory => (remote, path) => new Bound(this, remote, path);

    private sealed class Bound(FakeClone owner, string remote, string path) : IClone
    {
        public string? Run()
        {
            owner.Requested.Add((remote, path));
            owner.Watching?.Invoke();
            return owner.ErrorFor.TryGetValue(remote, out var specific) ? specific : owner.Error;
        }
    }
}

/// <summary>
/// The loop's own source, without a tree to change: a test sets what the next
/// read answers, at the moment a reset would have pulled it.
/// </summary>
public sealed class FakeSelf : ISelf
{
    /// <summary>What the loop is made of, until a test says it is made of something else.</summary>
    public SelfPrint Print { get; set; } = Of(("src/Hatch.Cli/GoToWork.cs", "before"));

    /// <summary>How many times the loop read itself.</summary>
    public int Taken { get; private set; }

    /// <summary>A print over the named files and the hashes they are standing in for.</summary>
    public static SelfPrint Of(params (string Path, string Hash)[] files)
    {
        var map = files.ToDictionary(f => f.Path, f => f.Hash, StringComparer.Ordinal);
        var ordered = map.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}={f.Value}");
        return new SelfPrint(map, string.Join('\n', ordered));
    }

    public SelfPrint Take()
    {
        Taken++;
        return Print;
    }
}

/// <summary>
/// The checkout's own git history, without a repository to ask: a test sets
/// what the next read answers, regardless of which paths it is asked about.
/// </summary>
public sealed class FakeSourceRevision : ISourceRevision
{
    /// <summary>What the next read answers. Null - the default - until a test says otherwise.</summary>
    public SourceRevisionInfo? Info { get; set; }

    public SourceRevisionInfo? Newest(IReadOnlyList<string> paths) => Info;
}

/// <summary>One test's runner: a stub wire, a stub session, a temporary tree.</summary>
public sealed class Harness : IDisposable
{
    /// <summary>
    /// Short enough that a heartbeat happens inside a test rather than in a
    /// minute's time. The interval a real run uses is the server's TTL divided
    /// down - see <see cref="Claim.Interval"/>, which has its own test.
    /// </summary>
    public static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(25);

    public Wire Wire { get; } = new();
    public FakeSessions Sessions { get; } = new();
    public Transcript Say { get; } = new();
    public string Root { get; }
    public string Temp { get; }

    private readonly HatchClient _client;

    /// <summary>
    /// What <see cref="HatchClient.Send"/> measures its own retry window and
    /// waits against - real time unless a test hands it a fake one, which is
    /// what lets a test script a call that fails once or twice before it
    /// answers without actually spending the backoff's own seconds on it.
    /// </summary>
    public TimeProvider Clock { get; }

    public Harness(TimeSpan? heartbeat = null, TimeProvider? clock = null, IReadOnlyList<string>? tags = null, bool refusesDangerous = false, IReadOnlyList<string>? models = null, IReadOnlyList<string>? has = null, MachineFacts? machine = null)
    {
        Temp = Directory.CreateTempSubdirectory("hatch-test-").FullName;
        Root = Path.Combine(Temp, "checkout");
        Directory.CreateDirectory(Path.Combine(Root, ".git"));

        Clock = clock ?? TimeProvider.System;
        var settings = new Settings { Base = "https://hatch.example", Key = "hatch_ak_test", HeartbeatSeconds = 0, RefusesDangerous = refusesDangerous, Models = models, Has = has ?? [] };
        _client = new HatchClient(settings, Wire, Clock);

        // The default checkout's trunk is already settled as passed, at the
        // sha PollTests' own Heads() helper gives "main" - so a test that
        // never mentions a trunk build gets none of the poll's new trunk half:
        // it is vouched for on sight and costs nothing further. A test about
        // the trunk half itself overrides this with its own stub.
        Wire.Json("GET", "/api/trunk-builds", new[] { Fixtures.TrunkBuild() });

        // The default checkout's playbook file is read fresh off
        // Workspace.HeadsFor on every request rather than fixed at setup, so
        // it is always already current at whatever sha the trunk holds - a
        // test that moves the trunk sha mid-test still finds it current and
        // reads nothing further, the free pass the trunk-builds stub above
        // gives by a fixed sha instead. A test about the playbook file itself
        // overrides this with its own stub, and the dependency file likewise.
        Wire.Serve("GET", "/api/playbook-files", _ =>
        {
            var files = Workspace.HeadsFor.GetValueOrDefault(Root)?.TrunkSha is { } sha
                ? new[] { Fixtures.PlaybookFile(sha: sha) }
                : [];
            return JsonSerializer.Serialize(new PlaybookFilesDto(".hatch/playbooks.yaml", files), Fixtures.Json);
        });

        Wire.Serve("GET", "/api/dependency-files", _ =>
        {
            var files = Workspace.HeadsFor.GetValueOrDefault(Root)?.TrunkSha is { } sha
                ? new[] { Fixtures.DependencyFile(sha: sha) }
                : [];
            return JsonSerializer.Serialize(new DependencyFilesDto(".hatch/dependencies.json", files), Fixtures.Json);
        });

        // A board that elects no repository for a changelog, so the changelog
        // half reads nothing and the tests above it are undisturbed; a test
        // about the changelog file itself overrides this.
        Wire.Serve("GET", "/api/changelog-files", _ =>
            JsonSerializer.Serialize(new ChangelogFilesDto(".hatch/changelog.yml", [], [], []), Fixtures.Json));

        Runtime = new Runtime(
            Settings: settings,
            Board: new Board(_client, refusesDangerous: settings.RefusesDangerous) { Has = settings.Has, Tags = tags ?? [] },
            Sessions: Sessions,
            Adapter: new ClaudeAdapter(),
            Say: Say,
            Root: Root,
            RunnerName: "test:/checkout",
            Where: "test:/checkout",
            TempDirectory: Temp,
            Checkouts: [new CheckoutEntry(Root, "https://example.test/repo.git", Standing: true)],
            Heartbeat: heartbeat ?? Beat)
        {
            Readout = new ReadoutState(Clock),
            Workspace = (path, baseBranch) => Workspace.For(path, baseBranch),
            // In memory, so no test reads a hold the developer's own forge-limits.json keeps.
            ForgeLimits = ForgeLimit.InMemory(),
            MakeForge = (path, canonical) => Forge.For(path, canonical),
            ForgeProbe = (path, canonical, _) =>
            {
                Forge.SignInAsked.Add((path, canonical));
                return Task.FromResult(Forge.SignIn);
            },
            Self = () => Self,
            SourceRevision = () => SourceRevision,
            NewBoard = () => new Board(new HatchClient(settings, Wire, Clock), refusesDangerous: settings.RefusesDangerous)
            {
                Has = settings.Has,
                Tags = tags ?? [],
                Models = () => Runtime.AdvertisedModels() ?? [],
                Signing = () => Runtime.SigningAnswer(),
                Forge = () => Runtime.ForgeAnswer(),
                Agent = Runtime.Adapter.Id,
            },
            MakeClone = Clone.Factory,
            Clock = Clock,
            Machine = machine ?? MachineFacts.None,
            SigningProbe = (path, _) =>
            {
                SigningAsked.Add((path, Workspace.Calls.ToList()));
                return Task.FromResult(CanSignLater is { } later && SigningAsked.Count > 1 ? later : CanSign);
            },
        };

        Runtime.Board.Models = () => Runtime.AdvertisedModels() ?? [];
        Runtime.Board.Signing = () => Runtime.SigningAnswer();
        Runtime.Board.Forge = () => Runtime.ForgeAnswer();
        Runtime.Board.Agent = Runtime.Adapter.Id;
    }

    /// <summary>
    /// Where a night's totals would be handed on. Named but not written: the
    /// supervisor makes the path and the runner writes to it only when it is
    /// asking to come back.
    /// </summary>
    public string NightState => Path.Combine(Temp, "night.json");

    /// <summary>A loop that is being watched by a supervisor, and so may ask to restart.</summary>
    public Runtime Supervised => Runtime with { NightStatePath = NightState };

    /// <summary>The loop's own source, as the loop finds it.</summary>
    public FakeSelf Self { get; } = new();

    /// <summary>The checkout's own git history, as the loop finds it.</summary>
    public FakeSourceRevision SourceRevision { get; } = new();

    /// <summary>The tree, as the pass finds it. Ready unless a test says otherwise.</summary>
    public FakeWorkspace Workspace { get; } = new();

    /// <summary>What git answers when asked whether it can sign here: not set to, unless a test says otherwise.</summary>
    public SigningCheck CanSign { get; set; } = new(Signing.Off);

    /// <summary>What git says from the second time it is asked on - the machine's key locked after the start. Null keeps <see cref="CanSign"/> throughout.</summary>
    public SigningCheck? CanSignLater { get; set; }

    /// <summary>Every checkout git was asked about, with what the tree had been asked to do by then.</summary>
    public List<(string Path, List<string> Calls)> SigningAsked { get; } = [];

    /// <summary>Where the build on a tip is read from. Silent - it cannot answer, and says nothing - unless a test says what a build came to.</summary>
    public FakeForge Forge { get; } = new();

    /// <summary>What a clone into a workspace does, when a test configures one at all.</summary>
    public FakeClone Clone { get; } = new();

    public Runtime Runtime { get; }

    public Board Board => Runtime.Board;

    public HatchClient Client => _client;

    /// <summary>
    /// Waits for something to become true, or fails saying what it was waiting
    /// for. Everything here is a race by construction; a fixed sleep would be
    /// either slow or flaky and usually both.
    /// </summary>
    public static async Task Eventually(Func<bool> until, string what, int withinMs = 5_000)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < withinMs)
        {
            if (until()) return;
            await Task.Delay(5);
        }

        Assert.Fail($"waited {withinMs}ms for {what}, and it did not happen");
    }

    public void Dispose()
    {
        _client.Dispose();
        Wire.Dispose();
        try
        {
            Directory.Delete(Temp, recursive: true);
        }
        catch (IOException)
        {
            // A temporary directory that will not go is the operating system's
            // to tidy, not a test failure.
        }
    }
}
