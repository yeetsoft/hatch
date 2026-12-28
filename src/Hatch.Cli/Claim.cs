using System.Net;

namespace Hatch.Cli;

/// <summary>
/// The last line the runner printed, shared between whoever is printing and the
/// heartbeat that carries it to the board.
/// </summary>
/// <remarks>
/// A field and not a file. The shell needed one because its renderer ran inside
/// a pipeline stage, which is a subshell, and nothing set in there survives -
/// so the line had to leave the process to come back into it. One process needs
/// no such trip, and losing the file also loses the truncated-mid-write read it
/// forced the heartbeat to defend against.
/// </remarks>
public sealed class Chatter(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private string? _line;
    private long _said;
    private long _saidAtTicks;

    /// <summary>What the run is inside of right now, or null if it has not said.</summary>
    public string? Line
    {
        get => Volatile.Read(ref _line);
        set
        {
            Volatile.Write(ref _line, value);
            Interlocked.Increment(ref _said);
            Interlocked.Exchange(ref _saidAtTicks, _clock.GetUtcNow().UtcTicks);
        }
    }

    /// <summary>When <see cref="Line"/> was last set, or null if it never has been.</summary>
    public DateTimeOffset? SaidAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _saidAtTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>
    /// How many times <see cref="Line"/> has been set, whatever it was set to.
    /// </summary>
    /// <remarks>
    /// Why the line is not enough on its own: a run printed at a fixed width says
    /// the same thing every time it makes the same kind of call - a long
    /// directory prefix clips every <c>Bash</c> line to the same text - and a
    /// line compared by its text is then silence however often the run speaks.
    /// The board's quiet window moves only on a word said, so a session making a
    /// short call every minute was stopped as quiet. The count is what says a
    /// line was printed again.
    /// </remarks>
    public long Said => Interlocked.Read(ref _said);
}

/// <summary>Why a claim was not taken, and whether the reason was that somebody else holds it.</summary>
/// <param name="Held">
/// True for the <c>409</c>: an answer rather than a fault, and the one a pass
/// walks on from. Anything else is a board that would not answer.
/// </param>
public sealed record NotClaimed(string Sentence, bool Held);

/// <summary>
/// A lease on one issue: taken before an increment, refreshed while it runs,
/// let go of on the way out.
/// </summary>
/// <remarks>
/// <para>Everything about the lease that is a policy - how long it lasts, when
/// it is over, who is refused - lives on the server. What lives here is the
/// three calls and the clock between them.</para>
///
/// <para>Releasing is idempotent by construction on both sides: this clears its
/// own state before it calls, so a second release is a no-op even if the first
/// died mid-flight, and the endpoint accepts a release of nothing. Being called
/// twice is not a case to handle - which matters, because on an interrupt it
/// will be.</para>
/// </remarks>
public sealed class Claim : IAsyncDisposable
{
    /// <summary>The release's own budget - see <see cref="ReleaseAsync"/>.</summary>
    private static readonly TimeSpan ReleaseBudget = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A value set at most once, delivered to its handler exactly once - whichever
    /// of the two arrives second is what triggers the call, so it no longer
    /// matters whether the background heartbeat or the caller wiring up a handler
    /// wins the race between them.
    /// </summary>
    private sealed class Signal<T> where T : class
    {
        private readonly Lock _gate = new();
        private Action<T>? _handler;
        private bool _delivered;

        public T? Value { get; private set; }

        public Action<T>? Handler
        {
            set
            {
                lock (_gate)
                {
                    _handler = value;
                    if (Value is { } v && !_delivered) { _delivered = true; value?.Invoke(v); }
                }
            }
        }

        /// <summary>False if already set - the lost/preempted "first one wins" guard, preserved.</summary>
        public bool Set(T value)
        {
            lock (_gate)
            {
                if (Value is not null) return false;
                Value = value;
                if (_handler is { } h && !_delivered) { _delivered = true; h.Invoke(value); }
                return true;
            }
        }
    }

    private readonly HatchClient _client;
    private readonly HatchClient _quiet;
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeSpan _interval;
    private long _stallLapseTicks;
    private long _runLimitTicks;
    private Task? _heartbeat;
    private int _released;

    private Claim(
        HatchClient client, string key, Guid token, int ttlSeconds, TimeSpan interval, TimeSpan? stallLapse,
        TimeSpan? runLimit, DateTimeOffset takenAt)
    {
        _client = client;
        _quiet = client.Quiet();
        _interval = interval;
        _stallLapseTicks = stallLapse?.Ticks ?? -1;
        _runLimitTicks = runLimit?.Ticks ?? -1;
        Key = key;
        Token = token;
        TtlSeconds = ttlSeconds;
        TakenAt = takenAt;
        Chatter = new Chatter(client.Clock);
    }

    /// <summary>The issue this runner holds.</summary>
    public string Key { get; }

    /// <summary>The capability. Presented by every heartbeat and by the release, and printed nowhere.</summary>
    public Guid Token { get; }

    /// <summary>What the server said the lease is worth, in seconds.</summary>
    public int TtlSeconds { get; }

    /// <summary>The line the heartbeat carries. Written by whoever is rendering the session.</summary>
    public Chatter Chatter { get; }

    /// <summary>
    /// The <see cref="SessionRecord"/> the increment wrote for this claim, once
    /// it has - set by whoever spawns the session, and deleted by <see
    /// cref="ReleaseAsync"/> on every outcome, since a claim that is let go has
    /// no session left for another loop to end.
    /// </summary>
    public string? RecordPath { get; set; }

    /// <summary>The client clock, read just before the take's POST - never later than the server's own <c>ClaimedAt</c>.</summary>
    public DateTimeOffset TakenAt { get; }

    /// <summary>
    /// The window a heartbeat that cannot reach Hatch at all gives up after - see <see cref="BeatAsync"/>.
    /// What the take said, until <see cref="UseQuietLimit"/> follows the playbook the dispatch matched.
    /// </summary>
    public TimeSpan? StallLapse => Volatile.Read(ref _stallLapseTicks) is var ticks and >= 0 ? new TimeSpan(ticks) : null;

    /// <summary>
    /// Follows the matched playbook's quiet limit, for a claim that was taken before the playbook
    /// was attached. Counts only when positive, as the server's own rule does: a zero or negative
    /// limit leaves the window as it was. Read by the heartbeat on its own thread, hence the atomic write.
    /// </summary>
    public void UseQuietLimit(int seconds)
    {
        if (seconds > 0)
            Volatile.Write(ref _stallLapseTicks, TimeSpan.FromSeconds(seconds).Ticks);
    }

    /// <summary>
    /// The playbook's run-time cap, timed from <see cref="TakenAt"/> - null for
    /// no cap. What the take said, until <see cref="UseRunLimit"/> follows the
    /// playbook the dispatch matched.
    /// </summary>
    public TimeSpan? RunLimit => Volatile.Read(ref _runLimitTicks) is var ticks and >= 0 ? new TimeSpan(ticks) : null;

    /// <summary>
    /// Follows the matched playbook's run limit, for a claim that was taken
    /// before the playbook was attached. Counts only when positive, as <see
    /// cref="UseQuietLimit"/> does.
    /// </summary>
    public void UseRunLimit(int seconds)
    {
        if (seconds > 0)
            Volatile.Write(ref _runLimitTicks, TimeSpan.FromSeconds(seconds).Ticks);
    }

    private ReadoutState? _readout;

    /// <summary>
    /// The readout whose usage reading the heartbeat carries, set by the
    /// increment once it has one. A property over a volatile field for the
    /// reason <see cref="Chatter"/> is: the heartbeat reads it on its own thread.
    /// </summary>
    public ReadoutState? Readout
    {
        get => Volatile.Read(ref _readout);
        set => Volatile.Write(ref _readout, value);
    }

    private readonly Signal<string> _lost = new();
    private readonly Signal<ClaimPreemptedDto> _preempted = new();
    private long _lostReasonSet;
    private string? _lostReason;

    /// <summary>
    /// The server's sentence, once a heartbeat has been refused - the lease
    /// expired underneath us, was taken over, or was cleared by the operator.
    /// Null while the lease is good.
    /// </summary>
    public string? Lost => _lost.Value;

    /// <summary>
    /// One of <see cref="ClaimLostReasons"/>, or null for the stall-lapse
    /// give-up or a legacy bare-string refusal - neither names a reason, and
    /// both read as <see cref="LostToOthers"/>. Written before <see
    /// cref="Lost"/> is set, so a handler sees it already in place the
    /// moment it is called.
    /// </summary>
    public string? LostReason => Volatile.Read(ref _lostReasonSet) != 0 ? Volatile.Read(ref _lostReason) : null;

    /// <summary>
    /// Lost, and not to <see cref="ClaimLostReasons.Quiet"/> or <see
    /// cref="ClaimLostReasons.RunTime"/> - the two reasons this runner let go
    /// of its own lease rather than having it taken. A legacy bare-string
    /// refusal or the stall-lapse give-up carries no reason at all, which
    /// reads as true: neither of those is this runner going quiet on purpose.
    /// </summary>
    public bool LostToOthers => Lost is not null && LostReason is not (ClaimLostReasons.Quiet or ClaimLostReasons.RunTime);

    /// <summary>
    /// What to do the moment the lease goes: stop the session, so that nothing
    /// is spent on a ticket this runner no longer holds. Set by the increment,
    /// because the increment is what owns the process. Attaching this after the
    /// lease has already been lost still calls it once, carrying the lease
    /// already recorded - see <see cref="Signal{T}"/>.
    /// </summary>
    public Action<string>? OnLost { set => _lost.Handler = value; }

    /// <summary>
    /// The board's notice that this runner is the one an emergency ticket is
    /// preempting - the emergency issue's key and title. Null while the lease
    /// is good and nobody has been asked to stand down.
    /// </summary>
    public ClaimPreemptedDto? Preempted => _preempted.Value;

    /// <summary>
    /// What to do the moment a preemption notice arrives: stop the session, the
    /// same as <see cref="OnLost"/> - but the lease is still good, so the
    /// heartbeat keeps beating past it, which is what lets the put-down that
    /// follows push and write its own comment. Attaching this after the notice
    /// has already arrived still calls it once - see <see cref="Signal{T}"/>.
    /// </summary>
    public Action<ClaimPreemptedDto>? OnPreempted { set => _preempted.Handler = value; }

    /// <summary>
    /// A conversation's takeover asked for the machine now (HA-3605): raises the same notice an emergency
    /// ticket's preemption does, with no emergency key, so the increment puts the ticket down the way
    /// that path does - commits, pushes, comments, releases. False where a notice was already raised.
    /// </summary>
    public bool PutDown(string title) => _preempted.Set(new ClaimPreemptedDto("", title));

    /// <summary>
    /// How often to say "still here". A fifth of the lease, so four heartbeats
    /// may go missing before the board gives the ticket to somebody else, and
    /// a third of the time the board waits before it reads the runner's row as
    /// gone, so one beat may fail without the row reaching it. A server that
    /// does not say that time is taken to mean 30 seconds a beat, the figure
    /// the default 90 gives. Never less often than every five seconds - a TTL
    /// short enough to make that a busy loop is a misconfiguration this should
    /// not amplify.
    /// </summary>
    public static TimeSpan Interval(int ttlSeconds, int goneAfterSeconds = 0)
    {
        var rowBeat = goneAfterSeconds > 0 ? goneAfterSeconds / 3 : 30;
        var leaseBeat = ttlSeconds > 0 ? ttlSeconds / 5 : rowBeat;
        return TimeSpan.FromSeconds(Math.Max(5, Math.Min(leaseBeat, rowBeat)));
    }

    /// <summary>
    /// Take the lease, and start saying so. Answers the claim, or the reason it
    /// was refused.
    /// </summary>
    /// <param name="stallLapse">
    /// Overrides what the take answered in <c>StallLapseSeconds</c> - null
    /// takes that, so a test can hand the heartbeat a window measured in
    /// milliseconds rather than waiting out real minutes. See <see
    /// cref="BeatAsync"/>.
    /// </param>
    public static async Task<(Claim? Held, NotClaimed? Refused)> TakeAsync(
        HatchClient client, string key, string runner, CancellationToken ct, TimeSpan? interval = null,
        TimeSpan? stallLapse = null, int? playbookId = null)
    {
        // Read just before the POST, so TakenAt is never later than the
        // server's own ClaimedAt.
        var takenAt = client.Clock.GetUtcNow();
        var answer = await client.Send(
            HttpMethod.Post, $"/api/issues/{key}/claim", new ClaimRequest(runner, playbookId), ct);

        if (answer.Conflict) return (null, new NotClaimed(answer.Sentence, Held: true));
        if (!answer.Ok) return (null, new NotClaimed($"the claim was refused - {answer.Sentence}", Held: false));

        ClaimTakenDto? taken;
        try
        {
            taken = System.Text.Json.JsonSerializer.Deserialize(answer.Body, HatchJson.Default.ClaimTakenDto);
        }
        catch (System.Text.Json.JsonException e)
        {
            throw new HatchException($"hatch: the claim answered with something that is not a claim: {e.Message}");
        }

        if (taken is null || taken.Token == Guid.Empty)
            return (null, new NotClaimed("the claim came back without a token", Held: false));

        var claim = new Claim(
            client, key, taken.Token, taken.TtlSeconds, interval ?? Interval(taken.TtlSeconds, taken.RunnerGoneAfterSeconds),
            stallLapse ?? (taken.StallLapseSeconds > 0 ? TimeSpan.FromSeconds(taken.StallLapseSeconds) : null),
            taken.MaxRunSeconds > 0 ? TimeSpan.FromSeconds(taken.MaxRunSeconds) : null,
            takenAt);
        claim._heartbeat = Task.Run(() => claim.BeatAsync(claim._stop.Token), CancellationToken.None);
        return (claim, null);
    }

    /// <summary>
    /// Still here, every interval, carrying the last line printed - and only
    /// when it has changed, so that the time on it is when the line was printed
    /// rather than when a heartbeat happened to fire.
    /// </summary>
    /// <remarks>
    /// <para>Nothing in here may take a night's run down. A refused heartbeat is
    /// a lost lease and is reported as one; every other failure is a blip on its
    /// own - each beat already spent up to <see cref="Settings.RetrySeconds"/>
    /// retrying inside <see cref="HatchClient.Send"/> before it came back here
    /// at all - and the next tick tries again.</para>
    ///
    /// <para><b>Unless the blips add up to more than <see cref="StallLapse"/>
    /// altogether.</b> This is a client-side mitigation and not a guarantee -
    /// the server's own quiet-claim rule is what actually lets somebody else
    /// take the ticket - but a runner that cannot reach Hatch has no way to know
    /// whether it still holds the lease, and going quiet on its own, once it has
    /// been that long, is what keeps it from spending real work on a ticket the
    /// board may already have handed to somebody else. Checked before each
    /// attempt rather than only after one fails, so a beat already past the
    /// window gives up without spending another retry's worth of time finding
    /// out the call still fails - which keeps the give-up within about one
    /// heartbeat interval of the window, not the window plus a retry's slack.
    /// A <see cref="StallLapse"/> of zero or null - lapsing off, install-wide -
    /// never gives up this way: every failure reads as weather, as it always
    /// has.</para>
    /// </remarks>
    private async Task BeatAsync(CancellationToken ct)
    {
        string? sent = null;
        long saidSent = 0;
        DateTimeOffset? usageReadAtSent = null;
        var lastGood = _client.Clock.GetUtcNow();

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_interval, _client.Clock, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (StallLapse is { } lapse && lapse > TimeSpan.Zero && _client.Clock.GetUtcNow() - lastGood >= lapse)
            {
                _lost.Set($"no answer from Hatch for over {(int)lapse.TotalSeconds}s");
                return;
            }

            // An empty line is a session that has not said anything yet, not a
            // session that has stopped saying things: the field is cosmetic, and
            // a blank flicker on a card is worse than a line a minute stale.
            //
            // A line printed again is carried again even when its text is the
            // same as the last one's: the board's quiet window moves on a word
            // said, and a run that keeps making the same call has not stopped
            // talking. Read before the line, so a line set in between is
            // carried now or on the next beat and never skipped.
            var said = Chatter.Said;
            var line = Chatter.Line;
            var spoke = said != saidSent && !string.IsNullOrEmpty(line);
            if (string.IsNullOrEmpty(line)) line = sent;

            // The usage reading rides along only when it has moved since the one
            // the board last acknowledged: a probe or a rate_limit_event stamps a
            // new read-at, and an unchanged reading is not worth the bytes.
            var snapshot = Readout?.Snapshot();
            var usageReadAt = snapshot?.UsageReadAt;
            var usageMoved = usageReadAt is { } at && at != usageReadAtSent;

            var body = new ClaimHeartbeatRequest(
                Token, line == sent && !spoke ? null : line,
                Usage: usageMoved ? snapshot!.UsageWindows.ToDtos() : null,
                UsageReadAt: usageMoved ? usageReadAt : null,
                UsageSource: usageMoved ? snapshot!.UsageSource : null,
                UsageProbeOff: snapshot?.UsageProbeOff);

            // Quiet: a heartbeat says nothing about weather today, whatever
            // HatchClient.Send spent retrying underneath it - see docs/hatch.md,
            // "What it stops for".
            var answer = await _quiet.Send(
                HttpMethod.Post, $"/api/issues/{Key}/claim/heartbeat", body, ct);

            if (answer.Ok)
            {
                sent = line;
                saidSent = said;
                usageReadAtSent = usageReadAt ?? usageReadAtSent;
                lastGood = _client.Clock.GetUtcNow();

                // A 200 instead of the ordinary 204: the board has picked this
                // runner to stand down for an emergency. The lease is still
                // good - this is not a lost lease - so the loop keeps beating
                // past it; only the increment above decides what to do about
                // it. A malformed body is swallowed here and not let escape:
                // an uncaught exception would fault the Task.Run this runs on,
                // and nothing observes that fault until ReleaseAsync's `await
                // beat` swallows it - so a bad body would silently kill the
                // heartbeat until release, which is worse than missing one
                // preemption notice.
                if (answer.Status == HttpStatusCode.OK)
                {
                    try
                    {
                        var preempted = System.Text.Json.JsonSerializer.Deserialize(
                            answer.Body, HatchJson.Default.ClaimPreemptedDto);
                        if (preempted is not null) _preempted.Set(preempted);
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        // Not a preemption after all - weather, the same as any
                        // other body this heartbeat does not understand.
                    }
                }

                continue;
            }

            if (answer.Conflict)
            {
                // Written before Set, because Set fires OnLost synchronously
                // and a handler must already see the reason.
                Volatile.Write(ref _lostReason, answer.Reason);
                Volatile.Write(ref _lostReasonSet, 1);
                _lost.Set(answer.Sentence);
                return;
            }

            // Anything else is weather - lastGood is left alone, and the check
            // at the top of the next iteration is what decides whether this
            // stretch of it has gone on long enough to give up.
        }
    }

    /// <summary>
    /// Let go. Stops the heartbeat first, so nothing refreshes a lease that is
    /// on its way out, then presents the token - which is what lets a runner
    /// release its own lease and nobody else's.
    /// </summary>
    /// <param name="outcome">
    /// One of <see cref="ClaimOutcomes"/> - whether this increment moved the
    /// ticket or left it where it found it - or null, which is what every
    /// release sent before this one meant and what a pick's own throwaway
    /// release, a restart, and an attached session's still mean: nothing is
    /// said about how the increment went, because none of them ran one to
    /// completion.
    /// </param>
    /// <param name="reason">
    /// One of <see cref="ClaimLostReasons"/> - the endpoint accepts only
    /// <see cref="ClaimLostReasons.Quiet"/> or <see cref="ClaimLostReasons.RunTime"/>
    /// and 400s anything else. Sent only alongside an outcome, and only when
    /// given, so every release before this one - none of which named a
    /// reason - is unchanged.
    /// </param>
    /// <param name="sessionId">
    /// The session the work-log row being stamped is keyed on. Sent only
    /// alongside an outcome, and only when given, the way the reason is.
    /// </param>
    /// <param name="failure">
    /// The runner failure the increment ended on - see <see cref="ReleaseFailure"/>. Sent only
    /// alongside an outcome, and only on the first attempt: the retries below stay as they were,
    /// since a board too old to know the keys ignores them.
    /// </param>
    public async Task ReleaseAsync(
        string? outcome = null, string? reason = null, string? sessionId = null, ReleaseFailure? failure = null)
    {
        if (Interlocked.Exchange(ref _released, 1) == 1) return;

        // Before the call, so a release that never reaches the board still
        // leaves no record to be read as a dead loop's.
        SessionRecord.Delete(RecordPath);

        await _stop.CancelAsync();
        if (_heartbeat is { } beat)
        {
            try
            {
                await beat;
            }
            catch (Exception)
            {
                // Whatever the heartbeat died of, it is not a reason to fail the
                // release - and the release is on the path out of an increment
                // that has already happened. A cancelled delay is the ordinary
                // case and the rest is weather; both end the same way, with the
                // lease given back below.
            }
        }

        // Its own budget, and not the caller's token: this already runs on the
        // way out of an interrupt, so CancellationToken.None would mean a
        // Ctrl-C against a dead origin sits through the full retry window
        // before the process is free to exit. Ten seconds, not ninety - a
        // best-effort release is worth a short wait and not a long one. Timed
        // against the client's own clock, so a test can drive the same fake
        // one the retries inside Send are waiting on rather than the ten
        // real seconds this would otherwise cost.
        using var budget = new CancellationTokenSource(ReleaseBudget, _client.Clock);

        var path = $"/api/issues/{Key}/claim?token={Token}";
        var outcomePath = path;
        if (outcome is { Length: > 0 })
        {
            path += $"&outcome={Uri.EscapeDataString(outcome)}";
            outcomePath = path;
            if (reason is { Length: > 0 }) path += $"&reason={Uri.EscapeDataString(reason)}";
            if (sessionId is { Length: > 0 })
            {
                path += $"&sessionId={Uri.EscapeDataString(sessionId)}";
                outcomePath += $"&sessionId={Uri.EscapeDataString(sessionId)}";
            }

            if (failure is { Kind.Length: > 0 })
            {
                path += $"&failure={Uri.EscapeDataString(failure.Kind)}";
                if (string.Join(" ", failure.Why.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } line)
                    path += $"&failureWhy={Uri.EscapeDataString(line)}";
            }
        }

        try
        {
            // Not through the throwing lane: a release that was refused is a
            // lease that has already gone, which is the state a DELETE was
            // asking for.
            var answer = await _client.Send(HttpMethod.Delete, path, null, budget.Token);

            // A Hatch too old to know "unservable", "unstarted" or "usage-limited" 400s the value
            // it has never heard of. Asked again with the token alone, it gives the lease
            // back as any plain release does; only this outcome is retried,
            // since a 400 on any other is the endpoint refusing something
            // else. Otherwise the claim would sit out its lease.
            if (answer.Status == HttpStatusCode.BadRequest && outcome is ClaimOutcomes.Unservable or ClaimOutcomes.Unstarted or ClaimOutcomes.UsageLimited)
                await _client.Send(HttpMethod.Delete, $"/api/issues/{Key}/claim?token={Token}", null, budget.Token);

            // A Hatch that already takes "dropped" but has never heard of
            // the "error" reason balks at the reason alone: asked again with
            // the outcome (and the session) kept and the reason dropped.
            else if (answer.Status == HttpStatusCode.BadRequest && reason == ClaimLostReasons.Error)
                await _client.Send(HttpMethod.Delete, outcomePath, null, budget.Token);
        }
        catch (OperationCanceledException)
        {
            // The budget ran out against an origin that never answered - still
            // best-effort, and still not worth failing the release over.
        }
    }

    /// <summary>
    /// Attaches a playbook to this already-held claim, for a caller that
    /// matched one after the take rather than at it - see
    /// <see cref="Picker"/>. Best-effort: a failed attach loses the
    /// move-refusal protection for this one dispatch, not the claim itself,
    /// so the caller keeps the ticket either way and only reads the answer
    /// to decide whether to complain.
    /// </summary>
    public async Task<bool> AttachPlaybookAsync(int playbookId, CancellationToken ct)
    {
        var answer = await _quiet.Send(
            HttpMethod.Post, $"/api/issues/{Key}/claim/heartbeat",
            new ClaimHeartbeatRequest(Token, null, playbookId), ct);
        return answer.Ok;
    }

    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync();
        _stop.Dispose();
    }
}
