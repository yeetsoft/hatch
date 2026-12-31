using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// The tally, accumulated as the loop goes rather than reconstructed at the end
/// - because an interrupted run has to be able to print it too, and an
/// interrupted run is exactly the one with nothing left to reconstruct from.
/// </summary>
public sealed class Tally
{
    private readonly TimeProvider _clock;
    private readonly List<string> _moved;
    private readonly List<string> _clamped;
    private readonly List<string> _stalled;
    private readonly List<string> _letGo;
    private readonly List<string> _interrupted;
    private readonly List<string> _preempted;
    private readonly List<string> _failed = [];
    private readonly Dictionary<string, (DateTimeOffset At, string Reason)> _pullRetries;
    private readonly SortedSet<string> _spilled = new(StringComparer.Ordinal);
    private readonly List<TokenEntry> _window;
    private readonly DateTimeOffset _started;
    private readonly Action<string>? _log;

    /// <summary>
    /// A fresh night, or one already part-spent - <paramref name="carried"/>
    /// being what the incarnation before a restart handed forward. Everything a
    /// bound is measured against is seeded from it, which is what stops a
    /// restart from being a way to start the budget over.
    /// </summary>
    public Tally(TimeProvider clock, NightState? carried = null, Action<string>? log = null)
    {
        _clock = clock;
        _log = log;
        _moved = [.. carried?.Moved ?? []];
        _clamped = [.. carried?.Clamped ?? []];
        _stalled = [.. carried?.Stalled ?? []];
        _letGo = [.. carried?.LetGo ?? []];
        _interrupted = [.. carried?.Interrupted ?? []];
        _preempted = [.. carried?.Preempted ?? []];
        _pullRetries = new(StringComparer.Ordinal);
        foreach (var retry in carried?.PullRetries ?? []) _pullRetries[retry.Model] = (retry.At, retry.Reason);

        var now = clock.GetUtcNow();
        _window = [.. (carried?.Window ?? []).Where(e => Live(e, now))];
        PeakHour = carried?.PeakHour ?? 0;

        // The night's start and not this process's, so the elapsed time in the
        // morning covers the whole of it. A state file with no start in it is
        // taken as starting now rather than in the year zero.
        _started = carried is { Started.Year: > 1 } ? carried.Started : clock.GetUtcNow();

        Runs = carried?.Runs ?? 0;
        Spent = carried?.Spent ?? 0m;
        Unpriced = carried?.Unpriced ?? 0;
        Tokens = carried?.Tokens ?? 0;
        Unreported = carried?.Unreported ?? 0;
        Fails = carried?.Fails ?? 0;
        Restarts = carried?.Restarts ?? 0;
        ExhaustedUntil = carried?.ExhaustedUntil;
        ExhaustedKnown = carried?.ExhaustedKnown ?? true;
        ExhaustedAt = carried?.ExhaustedAt ?? (carried?.ExhaustedUntil is not null ? clock.GetUtcNow() : null);
        ExhaustedWindow = carried?.ExhaustedWindow;
        ExhaustedReported = carried?.ExhaustedReported ?? false;
        UnstartedStreak = carried?.UnstartedStreak ?? 0;
        UnstartedRuns = carried?.UnstartedRuns ?? 0;
        AgentDownUntil = carried?.AgentDownUntil;
        AgentDownKind = carried?.AgentDownKind;
        AgentDownLine = carried?.AgentDownLine;
        AgentDownStep = Math.Clamp(carried?.AgentDownStep ?? 0, 0, Ladder.Length - 1);
        AgentDownSince = carried?.AgentDownSince;
        AgentDownSeconds = carried?.AgentDownSeconds ?? 0;
        Fresh = carried is null;
    }

    /// <summary>
    /// True until the board has answered a beat of this loop's first start: no
    /// night state was carried in, so the bounds this process holds are the
    /// flags somebody typed and not a page edit a restart must keep. Sent as
    /// <c>fresh</c> so the server writes them onto the row.
    /// </summary>
    public bool Fresh { get; set; }

    /// <summary>
    /// <c>--standby</c> was typed. Sent as <c>standby</c> beside <c>fresh</c>, so
    /// the server starts the row paused; it rides <see cref="Fresh"/> and so is
    /// resent after a beat that threw and never after one that was answered.
    /// </summary>
    public bool Standby { get; init; }

    public int Runs { get; private set; }
    public decimal Spent { get; private set; }

    /// <summary>Increments that reported tokens and no price - in neither <see cref="Spent"/> nor the <c>--max-spend</c> cap.</summary>
    public int Unpriced { get; private set; }

    /// <summary>Tokens the increments reported, the total the <c>--max-tokens</c> cap is judged against. Nothing is estimated for an increment that reported none.</summary>
    public long Tokens { get; private set; }

    /// <summary>Increments that reported no token count - in neither <see cref="Tokens"/> nor the <c>--max-tokens</c> cap.</summary>
    public int Unreported { get; private set; }

    /// <summary>When the night began - carried across a restart, the same as everything else it is judged against.</summary>
    public DateTimeOffset Started => _started;

    /// <summary>Increments that exited non-zero, in a row.</summary>
    public int Fails { get; private set; }

    /// <summary>How many times the loop has come back as a newer version of itself.</summary>
    public int Restarts { get; }

    /// <summary>
    /// Guards the handful of members a conversation turn, running on its own
    /// task, reads or writes beside a pass - <see cref="ExhaustedUntil"/> and
    /// what <see cref="Spend"/> touches. Everything else on this type is the
    /// pass thread's alone, as it always was.
    /// </summary>
    private readonly Lock _gate = new();

    private DateTimeOffset? _exhaustedUntil;

    /// <summary>
    /// The last increment ran out of Claude usage, and this is when it expects
    /// to reset - null on an ordinary night, and cleared the moment an
    /// increment finishes without hitting one.
    /// </summary>
    public DateTimeOffset? ExhaustedUntil
    {
        get { lock (_gate) return _exhaustedUntil; }
        private set { lock (_gate) _exhaustedUntil = value; }
    }

    /// <summary>Whether <see cref="ExhaustedUntil"/> came from the session, or is the one-hour backstop.</summary>
    public bool ExhaustedKnown { get; private set; } = true;

    /// <summary>The instant the limit behind <see cref="ExhaustedUntil"/> was first hit - what <see cref="ClampExhausted"/> measures against.</summary>
    public DateTimeOffset? ExhaustedAt { get; private set; }

    /// <summary>"session" or "weekly" - which window the limit behind <see cref="ExhaustedUntil"/> belongs to.</summary>
    public string? ExhaustedWindow { get; private set; }

    /// <summary>
    /// Whether <see cref="ExhaustedUntil"/> is the reset a session, or a check
    /// the account refused, reported in its own words - rather than one a probe
    /// read before any claim. A probe reading room in the named window
    /// does not end such a wait: the limit may bind only what the probe does
    /// not read, a model the cheap check does not run on, and the claim that
    /// follows would hit it again within a minute. Only the clamp does.
    /// </summary>
    public bool ExhaustedReported { get; private set; }

    /// <summary>
    /// A usage wait has ended - however it did - and the one cheap check
    /// session that proves the account answers has not yet passed. Set by
    /// <see cref="ClearExhausted"/> when a wait was set; cleared by
    /// <see cref="UsageCheckDone"/> and by <see cref="Record"/>. Not carried
    /// across a restart: a past <see cref="ExhaustedUntil"/> re-enters through
    /// the same clear, which sets it again.
    /// </summary>
    public bool UsageCheckPending { get; private set; }

    /// <summary>The check session after a usage wait passed, so nothing more is owed.</summary>
    public void UsageCheckDone() => UsageCheckPending = false;

    /// <summary>
    /// A check session was refused for usage: the wait starts again from the
    /// reset the refusal named. The check stays owed.
    /// </summary>
    public void Exhaust(UsageLimit.Recognised hit, DateTimeOffset now)
    {
        _log?.Invoke($"hatch: Tally.Exhaust set ExhaustedUntil {hit.ResetAt:O} ({hit.Window}) after a check refused for usage");
        ExhaustedUntil = hit.ResetAt;
        ExhaustedKnown = hit.ResetKnown;
        ExhaustedAt = now;
        ExhaustedWindow = hit.Window;
        ExhaustedReported = true;
    }

    /// <summary>The <see cref="AgentDownKind"/> of a runner whose agent starts no session.</summary>
    public const string NotStarting = "not-starting";

    /// <summary>The <see cref="AgentDownKind"/> of a runner whose agent is signed out of its account.</summary>
    public const string SignedOut = "signed-out";

    /// <summary>How long each pause lasts, by rung: the first wait, then what each failed health check lengthens it to. The last rung repeats.</summary>
    private static readonly TimeSpan[] Ladder = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    /// <summary>Runs in a row whose agent never started. A run that started, whatever its exit code, ends it.</summary>
    public int UnstartedStreak { get; private set; }

    /// <summary>Runs the night over whose agent never started, whether or not they paused the runner.</summary>
    public int UnstartedRuns { get; private set; }

    /// <summary>
    /// Two runs in a row never started, and this is when the runner may check
    /// its agent again - null on an ordinary night. Cleared by <see cref="AgentUp"/>.
    /// </summary>
    public DateTimeOffset? AgentDownUntil { get; private set; }

    /// <summary>Why <see cref="AgentDownUntil"/> is set - <see cref="NotStarting"/> or <see cref="SignedOut"/>.</summary>
    public string? AgentDownKind { get; private set; }

    /// <summary>What the CLI last said, scrubbed - the line the terminal repeats while the runner waits.</summary>
    public string? AgentDownLine { get; private set; }

    /// <summary>The rung of the back-off the next pause takes.</summary>
    public int AgentDownStep { get; private set; }

    /// <summary>When the open pause began, so the tally can count a pause still running.</summary>
    public DateTimeOffset? AgentDownSince { get; private set; }

    /// <summary>Seconds spent paused in spells already closed.</summary>
    public long AgentDownSeconds { get; private set; }

    /// <summary>Starts or lengthens a pause: the wait of the current rung, then the rung moves on.</summary>
    private void Pause(DateTimeOffset now, string? line, string kind = NotStarting)
    {
        AgentDownUntil = now + Ladder[AgentDownStep];
        AgentDownStep = Math.Min(AgentDownStep + 1, Ladder.Length - 1);
        AgentDownKind = kind;
        AgentDownLine = line;
        AgentDownSince ??= now;
    }

    /// <summary>
    /// A health check found the agent still not starting, or still signed out
    /// - <paramref name="kind"/> says which, and is what the terminal and the
    /// board read back while the runner waits.
    /// </summary>
    public void AgentStillDown(DateTimeOffset now, string why, string kind = NotStarting)
    {
        Pause(now, why, kind);
        _log?.Invoke($"hatch: Tally.AgentStillDown set AgentDownUntil {AgentDownUntil:O}");
    }

    /// <summary>
    /// A health check found the agent starting. The spell closes and its time
    /// counts, but the streak and the rung stay: an agent that passes the check
    /// and then fails a real run goes to the next rung, not back to the first.
    /// </summary>
    public void AgentUp(DateTimeOffset now)
    {
        CloseSpell(now);
        _log?.Invoke("hatch: Tally.AgentUp cleared AgentDownUntil");
    }

    private void CloseSpell(DateTimeOffset now)
    {
        if (AgentDownSince is { } since) AgentDownSeconds += Math.Max(0, (long)(now - since).TotalSeconds);

        AgentDownUntil = null;
        AgentDownKind = null;
        AgentDownLine = null;
        AgentDownSince = null;
    }

    /// <summary>How long a model whose pull failed is left alone before the loop asks for it again.</summary>
    public static readonly TimeSpan PullRetryAfter = TimeSpan.FromHours(1);

    /// <summary>A pull of <paramref name="model"/> failed: it is not tried again until an hour after <paramref name="at"/>.</summary>
    public void PullFailed(string model, string reason, DateTimeOffset at) =>
        _pullRetries[model] = (at + PullRetryAfter, reason);

    /// <summary>A pull of <paramref name="model"/> finished, so whatever was held against it is forgotten.</summary>
    public void PullDone(string model) => _pullRetries.Remove(model);

    /// <summary>Whether <paramref name="model"/> failed a pull and its retry time is still ahead of <paramref name="now"/>.</summary>
    public bool PullBlocked(string model, DateTimeOffset now) =>
        _pullRetries.TryGetValue(model, out var held) && held.At > now;

    /// <summary>
    /// The failed pulls still waiting out their hour, as one note to lead the
    /// runner's line with - the server cuts a line from its end, so the reason
    /// is what survives. Empty where none is waiting.
    /// </summary>
    public string PullNote(DateTimeOffset now) =>
        string.Concat(_pullRetries
            .Where(e => e.Value.At > now)
            .OrderBy(e => e.Value.At)
            .Select(e => $"pulling {e.Key} failed: {e.Value.Reason} - trying again after {e.Value.At.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}; "));

    /// <summary>A session found <paramref name="model"/> spilled off the accelerator, so the loop refused it.</summary>
    public void Spilled(string model) => _spilled.Add(model);

    /// <summary>
    /// The models this loop refused for not fitting, as one note to lead the
    /// runner's line with, so the row says why for as long as the loop runs and
    /// the next increment's line does not wipe it. One per model, sorted. Empty
    /// where none was.
    /// </summary>
    public string SpilledNote() =>
        string.Concat(_spilled.Select(id => $"{id} did not fit on the accelerator - refused; "));

    /// <summary>What a health check cost, joined to the night's spend. Not a run: <c>--max-runs</c> counts increments.</summary>
    public void SpendOnCheck(AgentCheck.Verdict verdict) => Spend(verdict.Cost, false, verdict.Tokens);

    /// <summary>
    /// The reset instant has passed - told rather than let expire on its own,
    /// so the very next heartbeat says this runner is not out any more instead
    /// of repeating a stale instant until the next increment happens to clear it.
    /// </summary>
    public void ClearExhausted()
    {
        if (ExhaustedUntil is { } was)
        {
            _log?.Invoke($"hatch: Tally.ClearExhausted cleared ExhaustedUntil {was:O}");
            UsageCheckPending = true;
        }

        ExhaustedUntil = null;
        ExhaustedKnown = true;
        ExhaustedAt = null;
        ExhaustedWindow = null;
        ExhaustedReported = false;
    }

    /// <summary>
    /// The probe's own window - the one the limit named, "session" unless
    /// <see cref="ExhaustedWindow"/> says otherwise - read back against the
    /// carried instant while the wait is already running. The probe is the
    /// authority and the sentence that started the wait was only ever the first
    /// guess. Room left in that window ends the wait outright; a disagreeing
    /// reset instant replaces the carried one; no such window at all touches
    /// nothing. A weekly limit is not ended by a session window with room.
    /// </summary>
    /// <remarks>
    /// A wait that a session or a refused check reported
    /// (<see cref="ExhaustedReported"/>) is the exception while its reset is
    /// still ahead: the account said it is out, and a window the probe reads
    /// with room may not be the one that binds. The probe never ends such a
    /// wait and never moves it earlier - only later - and
    /// <see cref="ClampExhausted"/> still bounds a wrong reset.
    /// </remarks>
    public void CorrectExhausted(IEnumerable<UsageWindow>? windows)
    {
        if (ExhaustedUntil is not { } current || windows is null) return;

        var held = ExhaustedReported && _clock.GetUtcNow() < current;

        var name = ExhaustedWindow ?? "session";
        var window = windows.FirstOrDefault(w => w.Window == name);
        if (window is null)
        {
            _log?.Invoke($"hatch: Tally.CorrectExhausted - probe carried no {name} window while the wait is running");
            return;
        }

        if (window.Utilization < 1)
        {
            if (held)
            {
                _log?.Invoke($"hatch: Tally.CorrectExhausted kept the wait - ExhaustedUntil {current:O} was reported by the account, {name}.Utilization {window.Utilization} < 1 does not end it");
                return;
            }

            _log?.Invoke($"hatch: Tally.CorrectExhausted clearing - ExhaustedUntil was {current:O}, {name}.Utilization {window.Utilization} < 1");
            ClearExhausted();
            return;
        }

        if (window.ResetsAt is { } resetsAt && resetsAt != ExhaustedUntil)
        {
            if (held && resetsAt < current)
            {
                _log?.Invoke($"hatch: Tally.CorrectExhausted kept ExhaustedUntil {current:O} - the account reported it, and the probe's {name} reset {resetsAt:O} is earlier");
                return;
            }

            _log?.Invoke($"hatch: Tally.CorrectExhausted correcting ExhaustedUntil {current:O} -> {resetsAt:O}, {name}.Utilization {window.Utilization}");
            ExhaustedUntil = TimeZoneInfo.ConvertTime(resetsAt, _clock.LocalTimeZone);
            ExhaustedKnown = true;
            return;
        }

        if (window.ResetsAt is null)
            _log?.Invoke($"hatch: Tally.CorrectExhausted - probe's {name} window carried no reset time while the wait is running");
    }

    /// <summary>
    /// A probe's own reading, read for the first time: a "session" or "weekly"
    /// window already at or over full, with a reset still ahead, starts the
    /// usage wait before anything is claimed - the same wait <see cref="Exhaust"/>
    /// starts after a check refuses, just reached without spending a check to
    /// find out. Touches nothing while a wait is already running: that one is
    /// <see cref="CorrectExhausted"/>'s and <see cref="ClampExhausted"/>'s to
    /// judge. Never reads "weeklyModel" or "extra" - a per-model weekly window
    /// still only narrows that model, through <see cref="ModelNarrowing.Spent"/>.
    /// When both "session" and "weekly" read full at once, "weekly" wins: it is
    /// the one still blocking after the session window resets.
    /// </summary>
    public void ExhaustIfFull(IEnumerable<UsageWindow> windows, DateTimeOffset now)
    {
        if (ExhaustedUntil is not null) return;

        var full = windows
            .Where(w => w.Window is "session" or "weekly")
            .Where(w => w.Utilization >= 1)
            .Where(w => w.ResetsAt is { } resetsAt && resetsAt > now)
            .OrderByDescending(w => w.Window == "weekly")
            .FirstOrDefault();
        if (full is null) return;

        var resetsAt = full.ResetsAt!.Value;
        _log?.Invoke($"hatch: Tally.ExhaustIfFull set ExhaustedUntil {resetsAt:O} ({full.Window}) - a probe read it full before any check or claim");
        ExhaustedUntil = TimeZoneInfo.ConvertTime(resetsAt, _clock.LocalTimeZone);
        ExhaustedKnown = true;
        ExhaustedAt = now;
        ExhaustedWindow = full.Window;
        ExhaustedReported = false;
    }

    /// <summary>
    /// The wait's own backstop, independent of <see cref="ExhaustedUntil"/> and
    /// of whatever the probe does or does not confirm meanwhile: once the limit
    /// has sat for its own window's length, it no longer stands, no matter how
    /// far out a drifted reset time read. Separate from <see cref="CorrectExhausted"/>
    /// on purpose - if the probe this precedes turns out not to answer while an
    /// account is spent, this still gets the runner back to work.
    /// </summary>
    public void ClampExhausted(DateTimeOffset now)
    {
        if (ExhaustedUntil is not { } until || ExhaustedAt is not { } at) return;

        var length = ExhaustedWindow is { } window && UsageLimit.WindowLengths.TryGetValue(window, out var known)
            ? known
            : UsageLimit.WindowLengths["session"];

        if (now - at < length) return;

        _log?.Invoke($"hatch: Tally.ClampExhausted clamping - ExhaustedUntil {until:O} has sat {now - at} past its own window ({ExhaustedWindow ?? "session"} length {length})");
        ClearExhausted();
    }

    /// <summary>The sentence naming what ended the run.</summary>
    public string? StopWhy { get; set; }

    /// <summary>
    /// Set alongside <see cref="StopWhy"/> on the two ways a pass ends
    /// <see cref="Pass.Fatal"/> - a workspace that cannot be reset, or a pick
    /// the board refused outright - so <see cref="GoToWork.RunAsync"/> can
    /// tell that end from an ordinary one and exit 1 for it.
    /// </summary>
    public bool Fatal { get; set; }

    /// <summary>
    /// Set with <see cref="StopWhy"/> and <see cref="Pass.Fatal"/> when a ticket
    /// was let go for want of a signer and no project the runner serves allows
    /// an unsigned commit, so the loop exits <see cref="GoToWorkCommand.CannotSignExitCode"/>
    /// and not 1. <see cref="Fatal"/> does not set it.
    /// </summary>
    public bool CannotSign { get; set; }

    // Everything the loop has to stop for, and none of them set by default. An
    // unattended run that stopped for a reason nobody asked for would be a run
    // somebody has to check on, which is the thing being built away from.
    //
    // Settable rather than fixed at construction, because three of them are
    // also a control on a page: the board answers a heartbeat with the bounds
    // it would like, and the loop folds them in between increments. The
    // counters they are compared against keep counting either way, so a cap
    // moved below what a night has already spent stops it at the next check -
    // which is the honest reading of a cap.
    public int? MaxRuns { get; set; }
    public decimal? MaxSpend { get; set; }
    public long? MaxTokens { get; set; }

    /// <summary>The most tokens any sixty minutes may hold; a flag, and a control on the page like the others.</summary>
    public long? MaxTokensPerHour { get; set; }
    public string? Until { get; set; }
    public DateTimeOffset? UntilAt { get; set; }

    /// <summary>
    /// The seconds the loop waits between looks at the merge trains, as
    /// <c>--merge-interval</c> said. Reported on every beat; not carried in
    /// <see cref="ToState"/>, since a flag is re-read on every start.
    /// </summary>
    public int MergeIntervalSeconds { get; set; }
    public string? StopFile { get; init; }

    /// <summary>
    /// The directory a runner set's host owns, where a <c>stop</c> file says the
    /// whole set is done - null for a runner that belongs to no set.
    /// </summary>
    public string? SetDir { get; init; }

    /// <summary>This runner's slot in its set - null for slot 1, which is started without one, and for a lone runner.</summary>
    public int? Slot { get; init; }

    /// <summary>What the keyboard has decided - null where this run reads no keys at all.</summary>
    public Controls? Controls { get; init; }

    /// <summary>The models the runner has stopped offering - what a restart carries over. Null where nothing narrows.</summary>
    public ModelNarrowing? Narrowing { get; init; }

    /// <summary>
    /// Whether this run is over, and why - asked before every increment and
    /// through every wait. One method, because "every exit path" is not
    /// something several call sites can promise between them.
    /// </summary>
    public bool ShouldStop()
    {
        StopWhy = null;

        // First of all: a key the operator pressed is a more direct answer to
        // "should this stop" than any of the counters below, and the increment
        // in flight has already finished by the time this is asked.
        if (Controls?.Snapshot() is { StopArmed: true })
        {
            StopWhy = "the keyboard asked this runner to stop after this increment";
            return true;
        }

        // Next, because it is the one that says something is wrong rather than
        // something is finished.
        if (Fails >= 3)
        {
            StopWhy = $"three increments in a row failed: {string.Join(", ", _failed)}";
            return true;
        }

        // A file, so that stopping a loop needs nothing but a shell and a path -
        // no pid to find, no signal to send, and nothing that could land in the
        // middle of a push. The increment in flight finishes first; this is only
        // ever read between them.
        if (StopFile is { Length: > 0 } stop && Path.Exists(stop))
        {
            StopWhy = $"{stop} exists";
            return true;
        }

        // The same idea one level up: the set's host drops a file for all of its
        // runners at once, and each reads it between its own increments.
        if (RunnerSet.Signalled(SetDir, RunnerSet.StopFileName))
        {
            StopWhy = "this runner's set was told to stop";
            return true;
        }

        // In a set the three bounds are the set's: this runner's own count plus
        // what its siblings have left in their ledgers. Alone, they are its own.
        var runs = Runs;
        var spent = Spent;
        var tokens = Tokens;
        if (SetDir is not null && (MaxRuns is not null || MaxSpend is not null || MaxTokens is not null))
        {
            var others = RunnerSet.ReadLedgerTotal(SetDir, Slot ?? 1);
            runs += others.Runs;
            spent += others.Spent;
            tokens += others.Tokens;
        }

        if (MaxRuns is { } cap && runs >= cap)
        {
            StopWhy = SetDir is null
                ? $"--max-runs {cap} reached"
                : $"--max-runs {cap} reached across the set at {runs}";
            return true;
        }

        // Spent holds priced increments only, so an unpriced one never counts here.
        if (MaxSpend is { } budget && spent >= budget)
        {
            StopWhy = SetDir is null
                ? $"--max-spend {budget.ToString(CultureInfo.InvariantCulture)} reached at ${Format.Money(spent)}"
                : $"--max-spend {budget.ToString(CultureInfo.InvariantCulture)} reached across the set at ${Format.Money(spent)}";
            return true;
        }

        // Tokens holds reported counts only, so an increment with none never counts here.
        if (MaxTokens is { } tokenCap && tokens >= tokenCap)
        {
            StopWhy = SetDir is null
                ? $"--max-tokens {Format.Compact(tokenCap)} reached at {Format.Compact(tokens)}"
                : $"--max-tokens {Format.Compact(tokenCap)} reached across the set at {Format.Compact(tokens)}";
            return true;
        }

        if (UntilAt is { } hour && _clock.GetUtcNow() >= hour)
        {
            StopWhy = $"--until {Until} has come";
            return true;
        }

        return false;
    }

    private static readonly TimeSpan Hour = TimeSpan.FromMinutes(60);

    /// <summary>An entry exactly sixty minutes old is out.</summary>
    private static bool Live(TokenEntry entry, DateTimeOffset now) => now - entry.At < Hour;

    /// <summary>
    /// This member's own entries, and in a set every sibling's from its ledger, still
    /// inside the hour at <paramref name="now"/>, oldest first - the one place a
    /// set's combined entries are gathered.
    /// </summary>
    private List<TokenEntry> LiveEntries(DateTimeOffset now)
    {
        IEnumerable<TokenEntry> all = _window;
        if (SetDir is not null) all = all.Concat(RunnerSet.ReadLedgerWindow(SetDir, Slot ?? 1));
        return [.. all.Where(e => Live(e, now)).OrderBy(e => e.At)];
    }

    /// <summary>This member's own entries, the window its ledger carries.</summary>
    public IReadOnlyList<TokenEntry> Window => _window;

    /// <summary>The tokens reported in the sixty minutes before <paramref name="now"/>.</summary>
    public long WindowTotal(DateTimeOffset now) => LiveEntries(now).Sum(e => e.Tokens);

    /// <summary>
    /// When the last sixty minutes stop being at or over <see cref="MaxTokensPerHour"/>,
    /// or null when no cap is set or the window is under it. The entries leave
    /// oldest first, so the answer is the hour's end of the entry whose leaving
    /// takes the total below the cap - and one entry larger than the cap waits
    /// out its own hour. Records nothing and touches no counter.
    /// </summary>
    public DateTimeOffset? ThrottledUntil(DateTimeOffset now)
    {
        if (MaxTokensPerHour is not { } cap || cap <= 0) return null;

        var live = LiveEntries(now);
        var total = live.Sum(e => e.Tokens);
        if (total < cap) return null;

        foreach (var entry in live)
        {
            total -= entry.Tokens;
            if (total < cap) return entry.At + Hour;
        }

        return null;
    }

    /// <summary>The money and tokens of one session, added to the night's account.</summary>
    private void Spend(decimal? cost, bool unpriced, long? tokens)
    {
        lock (_gate)
        {
            if (cost is { } spent) Spent += spent;
            if (unpriced) Unpriced++;

            // Before the usage-limit return in Record: those tokens were spent.
            var now = _clock.GetUtcNow();
            if (tokens is { } count)
            {
                Tokens += count;
                _window.Add(new TokenEntry(now, count));
                _window.RemoveAll(e => !Live(e, now));
            }
            else Unreported++;

            // The local counters and window are this slot's cumulative total, carried
            // and new, so the ledger is a mirror of them for the siblings to read.
            if (SetDir is not null) RunnerSet.WriteLedger(SetDir, Slot ?? 1, Runs, Spent, Tokens, _window);

            // Kept whether or not a cap is set, so the peak is reported on every night.
            // After the ledger write, so in a set it is the combined hour this entry joined.
            if (tokens is not null) PeakHour = Math.Max(PeakHour, WindowTotal(now));
        }
    }

    /// <summary>
    /// A conversation turn's own cost and tokens, added to the night's account
    /// the same way an increment's are - but never bumping <see cref="Runs"/>,
    /// since a turn is not one and <c>--max-runs</c> does not count it.
    /// </summary>
    public void RecordTurn(decimal? cost, long? tokens) => Spend(cost, unpriced: cost is null, tokens);

    /// <summary>
    /// A ticket the runner let go without spawning, because it cannot sign and
    /// the project allows only signed commits. Listed as interrupted and
    /// counted nowhere else: it is not a run, so it spends nothing, and it never
    /// reaches the failure streak that ends a night - a machine that cannot sign
    /// is the machine's to fix, not three broken increments.
    /// </summary>
    public void Refused(IncrementReport report) =>
        _interrupted.Add($"hatch:   cannot sign  {report.Key}  {report.Outcome}");

    /// <summary>One increment, added to the run's account.</summary>
    public void Record(IncrementReport report)
    {
        Runs++;
        Spend(report.Cost, report.Unpriced, report.TotalTokens);

        var now = _clock.GetUtcNow();
        var before = ExhaustedUntil;

        // Set on every increment and cleared the moment one finishes without
        // hitting one - a person restarting the loop by hand is the only other
        // way this clears, since a fresh incarnation carries nothing forward.
        ExhaustedUntil = report.UsageLimitResetAt;
        ExhaustedKnown = report.UsageLimitResetKnown;
        ExhaustedAt = report.UsageLimited ? _clock.GetUtcNow() : null;
        ExhaustedWindow = report.UsageLimited ? report.UsageLimitWindow : null;
        ExhaustedReported = report.UsageLimited;

        // An increment that ran is proof enough the account answers.
        UsageCheckPending = false;

        if (before != ExhaustedUntil)
        {
            var was = before is { } o ? o.ToString("O") : "none";
            var becomes = ExhaustedUntil is { } n ? n.ToString("O") : "none";
            _log?.Invoke($"hatch: Tally.Record set ExhaustedUntil {was} -> {becomes} for {report.Key}");
        }

        // Before the early returns below: an unstarted run returns from one,
        // and a run that started must end the streak whatever else it was. Only
        // a run that really spawned an agent is read - Started defaults true,
        // so an early-return report must not forgive anything. Exit codes play
        // no part: a failed run that started still counts toward Fails and
        // nothing else here.
        //
        // A signed-out agent is checked first, ahead of Spawned && Started: a
        // sign-out partway through a stream still has Started true, and
        // tested after that branch would close the very pause it needs to
        // open. One run is enough - no second one waited for, the way an
        // unstarted run's streak is - so this pauses the runner at once.
        if (report.AuthFailed)
        {
            UnstartedStreak = 0;
            Pause(now, report.AuthFailedLine, SignedOut);
        }
        else if (report.Spawned && report.Started)
        {
            UnstartedStreak = 0;
            AgentDownStep = 0;
            CloseSpell(now);
        }
        else if (report.Unstarted)
        {
            UnstartedStreak++;
            UnstartedRuns++;
            if (UnstartedStreak >= 2) Pause(now, report.KeptLast);
        }

        // A third list, because a usage limit is neither: nothing was moved,
        // and nothing is waiting on a person either - the next runner with
        // usage left picks this ticket straight up. It does not touch the
        // failure streak, the same reason a lost lease does not: three of these
        // in a row is the loop working correctly against a spent account, not
        // three broken increments.
        if (report.UsageLimited)
        {
            _interrupted.Add($"hatch:   usage    {report.Key}  {report.Outcome}");
            return;
        }

        // The same for a model the account cannot spawn: the ticket is clean
        // and waiting for a runner that can serve it, and three of these in a
        // row is a runner with the wrong model, not three broken increments.
        if (report.Unservable)
        {
            _interrupted.Add($"hatch:   unservable  {report.Key}  {report.Outcome}");
            return;
        }

        // And for an agent that never started: the ticket was never touched,
        // so it is listed apart and neither resets the failure streak nor
        // advances it. Whether a run of these should pause the runner is a
        // separate decision.
        if (report.Unstarted)
        {
            _interrupted.Add($"hatch:   unstarted  {report.Key}  {report.Outcome}");
            return;
        }

        // And for an agent signed out of its account: the ticket is clean
        // and waiting for a runner that can sign in, so this is listed apart
        // from both the failure streak and the unstarted count - the pause
        // above already decided what happens next, and neither needs this
        // run counted a second time.
        if (report.AuthFailed)
        {
            _interrupted.Add($"hatch:   signed-out  {report.Key}  {report.Outcome}");
            return;
        }

        // A sixth list, and not a failure: the board ordered this ticket put
        // down for an emergency, which says nothing about whether the
        // increment itself was going well - three of these in a row must not
        // arm the three-strikes stop the way three broken increments should.
        if (report.Preempted)
        {
            _preempted.Add($"hatch:   preempt  {report.Key}  {report.Outcome}");
            return;
        }

        // Three lists rather than two, because a let-go ticket is neither of
        // the other mornings: the moved ones are what the night got done, the
        // stalled ones are what is waiting on somebody, and the let-go ones are
        // what nothing needs to be done about yet - the first increment in a
        // row to leave a ticket alone, freed for the next pass rather than
        // flagged. A conflict that was resolved is something the night got
        // done, though the ticket did not move, and so is a fix pushed to a
        // failing build - and so is work filed under the ticket, though it
        // stayed put. A recusal belongs to the same list for the same reason -
        // nothing needs to be done about it either, so it must never reach the
        // stalled list.
        if (report.HardLimited && !report.Moved && !report.Resolved && !report.FixPushed) _clamped.Add($"hatch:   clamped  {report.Key}  {report.Outcome}");
        else if (report.Clamped && report.Filed.Count > 0 && !report.Moved && !report.Resolved && !report.FixPushed) _clamped.Add($"hatch:   clamped  {report.Key}  {report.Outcome}");
        else if (report.Moved || report.Resolved || report.FixPushed || report.Filed.Count > 0 || report.Split) _moved.Add($"hatch:   moved    {report.Key}  {report.Outcome}");
        else if (report.LetGo || report.Recused) _letGo.Add(report.Recused
            ? $"hatch:   recused  {report.Key}  {report.Outcome}"
            : $"hatch:   let go   {report.Key}  {report.Outcome}");
        else _stalled.Add($"hatch:   stalled  {report.Key}  {report.Outcome}");

        // A lost lease is not a failure. It is the loop working correctly on a
        // busy board - the ticket went to somebody who was already further into
        // it - and three of them in a row must not end a night the way three
        // broken increments should. It does not reset the streak either: it says
        // nothing about whether the last increment worked.
        if (report.LostLease) return;

        // Nor is a skip. It is the loop working correctly on an operator's own
        // say-so, and three of them in a row must neither end a night nor
        // reset the streak - the same reasoning a lost lease gets, for the
        // same reason: neither one is a verdict on whether the last increment
        // actually worked.
        if (report.Skipped) return;

        // Nor is a hard limit. The killed CLI process exits non-zero, but the
        // runner stopped it on purpose and published what it left - the same
        // reasoning a lost lease and a skip both get, for the same reason:
        // this says nothing about whether the last increment actually worked.
        if (report.HardLimited) return;

        // Nor is a quiet stop, or a run-time stop. The runner stopped the
        // session itself, on purpose, a beat before the server would have
        // refused its heartbeat for the same reason - this is the ladder
        // holding the ticket for a slow, absent, or simply long-running
        // session, working exactly as designed, and three of them in a row
        // on different tickets must not read as systemic breakage the way
        // three broken increments should.
        if (report.QuietStopped || report.RunTimeStopped) return;

        // A failed increment on its own is not a reason to stop - a ticket can
        // be wrong, or a test can be flaky, and the next ticket is a different
        // question. Three in a row is something else: whatever is broken is
        // broken for every ticket, and the loop is now spending money to prove
        // it.
        if (report.ExitCode != 0)
        {
            Fails++;
            _failed.Add($"{report.Key} (exit {report.ExitCode})");
        }
        else
        {
            Fails = 0;
            _failed.Clear();
        }
    }

    /// <summary>
    /// The night so far, for the incarnation that is about to take it over -
    /// counting the restart that is being asked for, since this is only ever
    /// called on the way out to one.
    /// </summary>
    public NightState ToState() => new()
    {
        Runs = Runs,
        Spent = Spent,
        Unpriced = Unpriced,
        Tokens = Tokens,
        Unreported = Unreported,
        Window = [.. _window],
        PeakHour = PeakHour,
        Started = _started,
        Fails = Fails,
        Restarts = Restarts + 1,
        UntilAt = UntilAt,
        Moved = _moved,
        Clamped = _clamped,
        Stalled = _stalled,
        LetGo = _letGo,
        Interrupted = _interrupted,
        Preempted = _preempted,
        Narrowed = Narrowing?.ToState(_clock.GetUtcNow()) ?? [],
        ExhaustedUntil = ExhaustedUntil,
        ExhaustedKnown = ExhaustedKnown,
        ExhaustedAt = ExhaustedAt,
        ExhaustedWindow = ExhaustedWindow,
        ExhaustedReported = ExhaustedReported,
        UnstartedStreak = UnstartedStreak,
        UnstartedRuns = UnstartedRuns,
        AgentDownUntil = AgentDownUntil,
        AgentDownKind = AgentDownKind,
        AgentDownLine = AgentDownLine,
        AgentDownStep = AgentDownStep,
        AgentDownSince = AgentDownSince,
        AgentDownSeconds = AgentDownSeconds,
        PullRetries = [.. _pullRetries.Select(e => new PullRetry(e.Key, e.Value.At, e.Value.Reason))],
    };

    /// <summary>What the night has come to so far, in one line, on the way to a restart.</summary>
    public string SoFar() => $"{Runs} increment(s), ${Format.Money(Spent)}{UnpricedSuffix}{TokensSuffix} so far, carried forward";

    /// <summary>The dollars are priced increments only; says how many were left out, or nothing when none were.</summary>
    public string UnpricedSuffix => Unpriced > 0 ? $", {Unpriced} unpriced" : "";

    /// <summary>The tokens reported, always, and how many increments reported none when any did not.</summary>
    public string TokensSuffix => $", {Format.Compact(Tokens)} tokens{(Unreported > 0 ? $", {Unreported} unreported" : "")}";

    /// <summary>The most tokens any sixty minutes of the night has held, carried through a restart.</summary>
    public long PeakHour { get; private set; }

    /// <summary>
    /// What the run came to. Printed on the way out and nowhere else, because
    /// the reasons a loop ends include the ones nobody wrote code for - an
    /// interrupt, a failure, a terminal closing - and those are precisely the
    /// runs whose tally somebody needs.
    /// </summary>
    public void Print(Terminal say)
    {
        var elapsed = (long)(_clock.GetUtcNow() - _started).TotalSeconds;

        // Every incarnation's, because the night is the thing somebody wanted
        // counted and a restart is an implementation detail of it. The restarts
        // are named only when there were some, so a night without one reads
        // exactly as it always did.
        var restarts = Restarts > 0 ? $", {Restarts} restart(s)" : "";

        say.Line("");
        if (StopWhy is { Length: > 0 } why) say.Line($"hatch: {why}");
        say.Line($"hatch: {Runs} increment(s) in {Format.Duration(elapsed)}, ${Format.Money(Spent)}{UnpricedSuffix}{TokensSuffix}{restarts}");
        if (PeakHour > 0) say.Line($"hatch: peak hour {Format.Compact(PeakHour)} tokens");
        if (Unpriced > 0)
            say.Line($"hatch: {Unpriced} increment(s) reported no price and are not in the dollars above"
                + (MaxSpend is not null ? "; --max-spend counts only priced increments" : ""));
        if (Unreported > 0)
            say.Line($"hatch: {Unreported} increment(s) reported no token count and are not in the tokens above"
                + (MaxTokens is not null ? "; --max-tokens counts only reported increments" : ""));
        say.Lines(_moved);
        say.Lines(_clamped);
        say.Lines(_stalled);
        say.Lines(_letGo);
        say.Lines(_interrupted);
        if (UnstartedRuns > 0)
        {
            var open = AgentDownSince is { } since ? Math.Max(0, (long)(_clock.GetUtcNow() - since).TotalSeconds) : 0;
            say.Line($"hatch: {UnstartedRuns} run(s) never started their agent; paused {Format.Duration(AgentDownSeconds + open)} for it");
        }
        say.Lines(_preempted);
    }
}

/// <summary>
/// Something said in full the first time, again whenever the answer changes, and
/// otherwise rarely.
/// </summary>
/// <remarks>
/// An idle loop and a busy board are both things somebody left running; either
/// should be able to say it is alive without filling a scrollback with the same
/// sentence six hundred times - and the one pass whose reasons changed, because
/// somebody answered a question at three in the morning, is exactly the one
/// nobody would find in that.
/// </remarks>
public sealed class SaidOnce
{
    private string? _digest;
    private DateTimeOffset _since;
    private DateTimeOffset _last;

    /// <summary>Whether nothing has happened since this last had something to say.</summary>
    public bool Running => _since != default;

    /// <summary>How long that has been going on.</summary>
    public TimeSpan For(DateTimeOffset now) => now - _since;

    /// <summary>Whether the whole report should go out: the first time, or because it changed.</summary>
    public bool InFull(string digest, DateTimeOffset now)
    {
        if (Running && _digest == digest) return false;

        _digest = digest;
        _last = now;
        if (!Running) _since = now;
        return true;
    }

    /// <summary>Whether it is time for the short reminder that nothing has changed.</summary>
    public bool Again(DateTimeOffset now, TimeSpan after)
    {
        if (now - _last < after) return false;

        _last = now;
        return true;
    }

    /// <summary>Something happened. The next quiet spell starts from scratch.</summary>
    public void Clear()
    {
        _digest = null;
        _since = default;
        _last = default;
    }
}

/// <summary>
/// The instant anything was last printed, shared across <c>LoopAsync</c> and
/// <c>PassAsync</c> - a holder rather than a local, because the idle/busy/skipped
/// prints the watchdog below has to see happen inside the latter. Not
/// <see cref="Chatter"/>, whose own doc comment scopes it to the board
/// heartbeat line alone.
/// </summary>
internal sealed class Printed
{
    public DateTimeOffset At { get; set; }
}

/// <summary>
/// The command this epic is named for: pick the next actionable issue, spend one
/// increment on it, and do it again.
/// </summary>
/// <remarks>
/// The loop is a program and not the model. A fresh context per ticket is
/// cheaper, and a session that has been running for six hours is one whose
/// earliest decisions nobody can audit.
/// </remarks>
public sealed partial class GoToWorkCommand(Runtime runtime)
{
    /// <summary>The session this loop's own beats are answered from, once one has been; see <see cref="EndSessionAsync"/>.</summary>
    private int? _sessionId;

    /// <summary>Whether this process has told its launcher the board answered its build.</summary>
    private bool answeredMarked;

    /// <summary>How long to wait between reminders that nothing has changed.</summary>
    private static readonly TimeSpan StillNothing = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The longest a loop goes between beats while it is up. The board reads a
    /// runner as gone after 90 seconds without one, and the loop does not know
    /// that number, so it beats at a third of it. A nap and a pass's probe both
    /// honour it: a probe that hangs or fails must never be what the beat waits on.
    /// </summary>
    private static readonly TimeSpan BeatEvery = TimeSpan.FromSeconds(30);

    /// <summary>When this process last sent a heartbeat, on the runtime's clock. Null before the first.</summary>
    private DateTimeOffset? lastBeatAt;

    /// <summary>Whether the last beat is older than <see cref="BeatEvery"/>, or none was sent.</summary>
    private bool BeatIsStale() => lastBeatAt is not { } at || runtime.Clock.GetUtcNow() - at >= BeatEvery;

    /// <summary>--no-conversations, read by <see cref="BeatAsync"/> so the flag need not be threaded through every call site that already carries <c>once</c>.</summary>
    private bool _noConversations;

    /// <summary>
    /// One turn at a time, while this incarnation is up - null where
    /// <see cref="_noConversations"/> is set or this agent cannot converse.
    /// </summary>
    private ConversationListener? _listener;

    private Task? _listening;
    private CancellationTokenSource? _listenerCts;

    /// <summary>
    /// One pass at a time, while this incarnation is up - made whether or not
    /// the board has named this runner for the part yet, and started only
    /// once it has (HA-4008). Null under <c>--once</c>, which shares the
    /// loop's own row and is gone before a pass could ever be taken.
    /// </summary>
    private PassListener? _passListener;

    private Task? _passListening;

    /// <summary>
    /// What the runner exits with to ask the supervisor in <c>scripts/hatch.sh</c>
    /// or <c>scripts/hatch.ps1</c> to build the new source and run it again.
    /// </summary>
    /// <remarks>
    /// 75 is <c>EX_TEMPFAIL</c> - "try again" - and collides with nothing else
    /// the runner answers with: 0 for a night that ended, 1 for a refusal, 130
    /// for an interrupt. A process cannot exec itself into a newer build, so
    /// asking to be replaced is the only move available from in here.
    /// </remarks>
    public const int RestartExitCode = 75;

    /// <summary>
    /// 78 is <c>EX_CONFIG</c>: git here cannot sign a commit and no project
    /// this runner serves allows an unsigned one, so it could never work a
    /// ticket. It collides with 0, 1, 2, 75 and 130 in no way, and a supervisor
    /// must not run the loop again on it - nothing it does changes the answer.
    /// </summary>
    public const int CannotSignExitCode = 78;

    /// <summary>How long a loop runs before the backstop restarts it anyway.</summary>
    private const int RestartAfterMinutes = 30;

    /// <summary>Changed paths named on a restart before the rest are counted instead.</summary>
    private const int NamedPaths = 5;

    public static readonly string[] GoToWorkUsage =
    [
        "usage: hatch go-to-work [--mine] [--under <epic key>] [--project <key>]...",
        "                        [--once] [--standby] [--quiet]",
        "                        [--interval <seconds>] [--merge-interval <seconds>]",
        "                        [--max-runs <n>]",
        "                        [--max-spend <dollars>] [--max-tokens <count>]",
        "                        [--max-tokens-per-hour <count>]",
        "                        [--until <HH:MM>]",
        "                        [--stop-file <path>] [--no-keys]",
        "                        [--restart-after <minutes> | --no-restart] [--abort-merge]",
        "                        [--no-conversations]",
        "                        [--repo <path>]... [--workspace <dir>] [--runners <n>]",
        "",
        "  `work` in a circle: the next actionable issue, one increment, ask again -",
        "  until nothing on the board is an agent's to move, and then wait and ask",
        "  again every interval. Run inside the checkout the board is about, or name",
        "  one or more with --repo or HATCH_REPOS; one loop per served checkout.",
        "",
        "  It takes no ticket key. One increment on a named ticket is `hatch work",
        "  AER-12`; this command's question is what is next, asked again and again.",
        "",
        "  --mine             take only the caller's own tickets - assigned to the",
        "                     person this key belongs to, or to the key itself. Plain",
        "                     go-to-work still skips every person's tickets, including",
        "                     your own; `hatch do-my-work` is this flag on by default,",
        "                     and the two are otherwise identical",
        "  --under            stay inside one epic's subtree",
        "  --project <key>    take only this project's tickets, repeatable - the whole",
        "                     list for this run",
        "  --once             one pass, and out",
        "  --standby          start paused: the runner reports in and takes nothing until",
        "                     the board's Go to Work sets it running. Ignored by a",
        "                     restarted incarnation; refused with --once",
        "  --quiet            no per-increment stream, only what each one ended as",
        "  --interval         seconds to wait when there was nothing to do (default 60)",
        "  --merge-interval   seconds between the merge train's own checks of what is",
        "                     in review (default 5; at least 30 while this runner",
        "                     drives no project)",
        "  --repo <path>      also serve this checkout, repeatable - the whole list for",
        "                     this run, beside the standing checkout if there is one;",
        "                     HATCH_REPOS is not consulted when this is given",
        "  --workspace <dir>  clone every repository the board binds that this runner",
        "                     has no checkout of, into <dir> - HATCH_WORKSPACE is not",
        "                     consulted when this is given. With none set, <dir> is a",
        "                     per-user default; `--workspace off` serves only the",
        "                     checkouts it has and never clones",
        "  --runners <n>      start n runners on this machine (1 to 16, default 1): the",
        "                     first is this one as today, the others clone into",
        "                     <workspace>.n. Output is prefixed [n], with no footer or",
        "                     keys; Ctrl-C, --stop-file and a restart apply to all",
        "  --agent <id>       beats HATCH_AGENT - resolved once before the loop starts,",
        "                     and carried the whole night, unlike --model and --effort",
        "",
        "  None of the bounds are set by default - an unattended run that stopped for",
        "  a reason nobody asked for is a run somebody has to go and check on. Each is",
        "  read between increments and through every wait, so the increment in flight",
        "  always finishes:",
        "",
        "  --max-runs     stop after this many increments",
        "  --max-spend    stop once the run has cost this much, in dollars",
        "  --max-tokens   stop once the increments have reported this many tokens - 500k, 2M, 1.5M",
        "  --until        stop at this wall-clock hour - tomorrow, if it has gone by",
        "  --stop-file    stop once this path exists. `touch` it from anywhere: no pid",
        "                 to find, and no signal that could land in the middle of a push",
        "",
        "  --max-tokens-per-hour <count>  wait, not stop: take no ticket while the last",
        "                 hour's reported tokens are at or over this - 200k, 1M",
        "",
        "  --no-keys         read no keys from this terminal - Ctrl-C and --stop-file still work",
        "",
        "  A run also ends on three failed increments in a row, on a workspace that",
        "  cannot be reset, and when the board's Runners page asks this runner to stop.",
        "",
        "  A loop restarts when something standing over it starts it again: a checkout's",
        "  scripts/hatch.sh or scripts/hatch.ps1, which rebuild the source first, or a",
        "  downloaded hatch, which launches itself and restarts it only for `hatch use`.",
        "  A loop whose own source changed in a checkout it serves asks to come back as",
        "  the new build. A hatch started by hand has nothing standing over it, and",
        "  restarts nothing. The first two flags below are for a checkout's loop and do",
        "  nothing under a download's launcher, which has no source to rebuild:",
        "",
        "  --restart-after   come back as a newer build at least this often (default 30)",
        "  --restart-after 0 ...only when its own source actually changed",
        "  --no-restart      ...never, for any reason, `hatch use` included",
        "",
        "  --abort-merge     abort any merge in progress in a served checkout, the",
        "                    loop's or not, and carry on - uncommitted edits in that",
        "                    merge are discarded",
        "",
        "  --no-conversations  never hold a conversation on this machine - the board",
        "                      reads why on this runner's heartbeat",
        "",
        "  Exits 0 when the run ended; 1 on a refusal, which includes a workspace",
        "  that cannot be reset; 75 asking whatever stands over it to run it again;",
        "  130 on an interrupt.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(runtime.Say, GoToWorkUsage);

        // What the launcher decided about the last change of build, said the
        // once, so it reaches the log of the build that carries on.
        if (runtime.BuildNote is { Length: > 0 } buildNote) runtime.Say.Line(buildNote);

        string? key = null, under = null, until = null, stopFile = null, agent = null;
        var interval = 60;
        var mergeInterval = 5;
        var once = false;
        var standby = false;
        var quiet = false;
        var mine = false;
        var restartAfter = RestartAfterMinutes;
        var noRestart = false;
        var noConversations = false;
        var abortMerge = false;
        int? maxRuns = null;
        decimal? maxSpend = null;
        long? maxTokens = null;
        long? maxTokensPerHour = null;
        var repoFlags = new List<string>();
        var projectFlags = new List<string>();
        string? workspaceFlag = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mine": mine = true; break;
                case "--under" when i + 1 < args.Length: under = args[++i]; break;
                case "--interval" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out interval) || interval < 1)
                    {
                        // Zero is refused rather than clamped: it reads as "as
                        // fast as possible" and means a board asked the same
                        // question thousands of times a minute.
                        runtime.Say.Complain("hatch: --interval takes a number of seconds, at least one");
                        return 1;
                    }

                    break;
                case "--merge-interval" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out mergeInterval) || mergeInterval < 1)
                    {
                        runtime.Say.Complain("hatch: --merge-interval takes a number of seconds, at least one");
                        return 1;
                    }

                    break;
                case "--once": once = true; break;
                case "--standby": standby = true; break;
                case "--quiet": quiet = true; break;
                case "--max-runs" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out var runs) || runs < 0)
                    {
                        runtime.Say.Complain("hatch: --max-runs takes a count");
                        return 1;
                    }

                    maxRuns = runs;
                    break;
                case "--max-spend" when i + 1 < args.Length:
                    if (!decimal.TryParse(args[++i], CultureInfo.InvariantCulture, out var spend) || spend < 0)
                    {
                        runtime.Say.Complain("hatch: --max-spend takes an amount in dollars");
                        return 1;
                    }

                    maxSpend = spend;
                    break;
                case "--max-tokens" when i + 1 < args.Length:
                    if (!TokenCount.TryParse(args[++i], out var tokens))
                    {
                        runtime.Say.Complain($"hatch: --max-tokens takes {TokenCount.Refusal}");
                        return 1;
                    }

                    maxTokens = tokens;
                    break;
                case "--max-tokens":
                    // Bare, so a missing value is refused as this flag's and not
                    // caught below as an unknown one.
                    runtime.Say.Complain($"hatch: --max-tokens takes {TokenCount.Refusal}");
                    return 1;
                case "--max-tokens-per-hour" when i + 1 < args.Length:
                    if (!TokenCount.TryParse(args[++i], out var perHour))
                    {
                        runtime.Say.Complain($"hatch: --max-tokens-per-hour takes {TokenCount.Refusal}");
                        return 1;
                    }

                    maxTokensPerHour = perHour;
                    break;
                case "--max-tokens-per-hour":
                    // Bare, so a missing value is refused as this flag's and not
                    // caught below as an unknown one.
                    runtime.Say.Complain($"hatch: --max-tokens-per-hour takes {TokenCount.Refusal}");
                    return 1;
                case "--until" when i + 1 < args.Length: until = args[++i]; break;
                case "--stop-file" when i + 1 < args.Length: stopFile = args[++i]; break;
                case "--restart-after" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out restartAfter) || restartAfter < 0)
                    {
                        // Refused rather than clamped, like --interval: a
                        // negative age is a loop that is always too old, which
                        // is a loop that does nothing but restart.
                        runtime.Say.Complain(
                            "hatch: --restart-after takes a number of minutes, at least one - or 0 to turn it off");
                        return 1;
                    }

                    break;
                case "--no-restart": noRestart = true; break;
                case "--no-conversations": noConversations = true; break;
                case "--abort-merge": abortMerge = true; break;
                // Recognised so it is not refused as an unknown flag - Program.cs
                // already acted on it, before this command was ever constructed.
                case "--no-keys": break;
                case "--repo" when i + 1 < args.Length: repoFlags.Add(args[++i]); break;
                case "--repo":
                    return Usage.Refuse(runtime.Say, "go-to-work --repo takes a path", GoToWorkUsage);
                case "--project" when i + 1 < args.Length: projectFlags.Add(args[++i]); break;
                case "--project":
                    return Usage.Refuse(runtime.Say, "go-to-work --project takes a project key", GoToWorkUsage);
                case "--workspace" when i + 1 < args.Length: workspaceFlag = args[++i]; break;
                case "--workspace":
                    return Usage.Refuse(runtime.Say, "go-to-work --workspace takes a directory", GoToWorkUsage);
                case "--agent" when i + 1 < args.Length: agent = args[++i]; break;
                case "--agent":
                    return Usage.Refuse(runtime.Say, "go-to-work --agent takes an id", GoToWorkUsage);
                case var flag when flag.StartsWith('-'):
                    return Usage.Refuse(runtime.Say, $"go-to-work does not take {flag}", GoToWorkUsage);
                default: key = args[i]; break;
            }
        }

        if (!ProjectFlags.Parse(projectFlags, out var projects, out var badProject))
        {
            return Usage.Refuse(
                runtime.Say, $"go-to-work --project names a project, like AER - not \"{badProject}\"", GoToWorkUsage);
        }

        // A key with --under is the refusal `work` makes, for the reason `work`
        // makes it. A key on its own is a refusal too, and a different one: this
        // command's question is "what is next", asked again and again, and one
        // ticket cannot be the answer to it twice.
        if (key is { Length: > 0 } && under is { Length: > 0 })
        {
            runtime.Say.Complain(
                "hatch: go-to-work takes --under or a key, not both - one names where to look, the other names the ticket");
            return 1;
        }

        // Refused here, before any lock or beat: a single pass has no board to
        // wait for, so a standby that never ends would be a hang by another name.
        if (standby && once)
        {
            runtime.Say.Complain(
                "hatch: --standby and --once cannot be used together - a single pass has no board to wait for");
            return 1;
        }

        if (key is { Length: > 0 })
        {
            runtime.Say.Complain(
                "hatch: go-to-work does not take a ticket - it asks the board what is next, until there is nothing.");
            runtime.Say.Complain($"hatch: one increment on {key} is  hatch work {key}");
            return 1;
        }

        // Resolved once, here, before the lock and the loop - never re-read per
        // pass, unlike --model and --effort which the playbook settles fresh
        // each increment. Only an explicit --agent replaces Sessions, the same
        // shape work uses and for the same reason: Harness hands every test a
        // FakeSessions, and an unconditional rebuild would silently swap it out.
        var agentId = agent ?? runtime.Settings.Agent;
        if (!Agents.Resolve(
            agentId, runtime.Settings, runtime.Say.Complain,
            out var agentSessions, out var agentAdapter, out var agentRefusal))
        {
            runtime.Say.Complain(agentRefusal);
            return 1;
        }

        if (agent is not null) runtime = runtime with { Sessions = agentSessions, Adapter = agentAdapter };

        var repoOverridden = repoFlags.Count > 0 || workspaceFlag is not null;
        if (repoOverridden)
        {
            // The whole list for this run, in place of Settings.Repos - the
            // highest layer wins whole, as the settings already fold, rather
            // than a merge nobody can predict from the command line. The
            // standing checkout, if there is one, is still named first. Likewise
            // for the workspace: a flag given here is this run's whole answer,
            // and HATCH_WORKSPACE is not folded in beside it.
            var standing = runtime.Checkouts.FirstOrDefault(c => c.Standing)?.Path;
            var effectiveRepos = repoFlags.Count > 0 ? repoFlags : runtime.Settings.Repos;
            var (effectiveWorkspace, defaulted) = runtime.Settings.WorkspaceFor(workspaceFlag);

            if (!Checkouts.TryDiscoverServing(
                    standing, effectiveRepos, effectiveWorkspace, defaulted,
                    out var repoCheckouts, out var strays, out var badRepo, out var servedWorkspace, out var workspaceNote))
            {
                runtime.Say.Complain(badRepo);
                return 1;
            }

            if (workspaceNote is not null) runtime.Say.Complain(workspaceNote);

            foreach (var stray in strays)
                runtime.Say.Line($"hatch: {stray} - not a checkout, and nothing under it is one either; left alone");

            var root = Checkouts.NamingRoot(repoCheckouts, servedWorkspace, runtime.Root);

            // Not yet named for the new root - that asks the board, and asking
            // is deferred past the lock below, so a lock refusal touches the
            // wire for nothing.
            runtime = runtime with
            {
                Checkouts = repoCheckouts,
                Root = root,
                Settings = runtime.Settings.WithWorkspace(servedWorkspace, defaulted),
            };
        }

        if (runtime.Checkouts.Count == 0 && runtime.Settings.Workspace is null)
        {
            runtime.Say.Complain("hatch: this is not a git repository, and a ticket is about a codebase.");
            runtime.Say.Complain(
                "hatch:   run it inside a checkout, name one with --repo, set HATCH_REPOS, or give a --workspace to clone into.");
            return 1;
        }

        // Read before anything is spawned. A wrong clock discovered at the end
        // of the night is a stop condition that never applied.
        DateTimeOffset? untilAt = null;
        if (until is { Length: > 0 })
        {
            if (AtClock(until, runtime.Clock.GetLocalNow()) is not { } hour)
            {
                runtime.Say.Complain("hatch: --until takes a wall-clock time, as HH:MM");
                return 1;
            }

            untilAt = hour;
        }

        // A stop file that is already there would end the loop before its first
        // increment, silently, and look exactly like a board with nothing on it.
        if (stopFile is { Length: > 0 } && Path.Exists(stopFile))
        {
            runtime.Say.Complain(
                $"hatch: {stopFile} already exists - that is the stop signal, so nothing would run. Remove it, or name another path.");
            return 1;
        }

        // A key whose owner's scope reaches no project has nothing to ask the
        // board for, and a night of "nothing workable" would hide why. Read once,
        // after every refusal that needs no board and before any lock is taken;
        // a scope changed while the loop runs is seen the next time it starts.
        if (await NoScope.EmptyAsync(runtime.Board, ct))
        {
            runtime.Say.Complain(NoScope.Sentence);
            return 0;
        }

        // One lock per checkout this runner serves - a second loop naming any
        // one of them is refused, by the first loop still holding it. And, where
        // a workspace is set, one WorkspaceLock on the workspace directory for
        // the whole night, taken here rather than left implicit in the
        // per-checkout locks below: a clone that appears at three in the morning
        // has no lock of its own yet, so what stops two loops from cloning into
        // the same fresh path at once is the workspace's own lock. Its holder
        // file names the standing checkout, so a refusal can say from where.
        // Taken before the per-checkout locks because giving way prunes clones
        // out of the checkouts, and those locks belong on the pruned list.
        var locks = new List<IDisposable>();
        if (!WorkspaceLock.Serve(runtime, out runtime, out var workspaceHeld, out var workspaceRefusal))
        {
            runtime.Say.Complain(workspaceRefusal);
            return 1;
        }

        if (workspaceHeld is not null) locks.Add(workspaceHeld);

        foreach (var checkout in runtime.Checkouts)
        {
            var held = LoopLock.Take(checkout.Path, runtime.TempDirectory, out var refusal, say: runtime.Say.Complain);
            if (held is null)
            {
                foreach (var taken in locks) taken.Dispose();
                runtime.Say.Complain(refusal);
                return 1;
            }

            locks.Add(held);
        }

        try
        {
            // Named for the new root only once the locks say this loop
            // actually gets to run - so a lock refusal above never touched the
            // wire - and inside this try, so a failure here still releases
            // them in the finally below.
            if (repoOverridden)
            {
                runtime = runtime with
                {
                    Where = Checkout.Where(Checkout.Host(), runtime.Root),
                    Board = runtime.NewBoard(),
                };
            }

            // After the block above, which replaces the board and with it anything set earlier.
            runtime.Board.Projects = projects;

            // Said once, here, and not on every increment: a locked key is a
            // thing to know about before the night, and the board's projects
            // decide per ticket whether it matters.
            var signingAnswers = await runtime.SayCannotSignAsync(ct);

            // Told beside it, and decides nothing: a forge that refuses this runner
            // leaves tickets to be worked, but not their builds or pull requests to be
            // read or merged here. The board is told on every beat from now on.
            await runtime.SayCannotReachForgeAsync(ct);

            // Where git can never sign and no project allows it unsigned, every
            // ticket would be let go again: say so now, before a heartbeat, a
            // claim or anything an earlier session left to end. The finally
            // frees the locks; nothing is claimed and no tally is built.
            if (await CannotSign.RefusalAsync(runtime.Board, projects, signingAnswers, ct) is { } cannotSign)
            {
                foreach (var line in cannotSign) runtime.Say.Complain(line);
                return CannotSignExitCode;
            }

            // The lock is ours, so no live loop holds these checkouts: whatever
            // session a dead one left running in them is nobody's, and the claim
            // it held is a lease on a ticket nobody is working. Before the first
            // heartbeat and the first claim, so the session ended is never one
            // this loop started.
            foreach (var checkout in runtime.Checkouts)
                await Orphaned.EndAsync(
                    checkout.Path, runtime.TempDirectory, runtime.Board, runtime.Settings.Base, runtime.Adapter,
                    runtime.Say, ct);

            // What the incarnation before a restart handed over, if this is one.
            var carried = NightState.Read(runtime.NightStatePath);

            // A restart always carries state in, so no carried state is exactly the
            // first start of the night: the one time to say the launcher is old.
            if (carried is null && runtime.Launcher?.StaleLine(runtime.BuildLauncherVersion) is { } stale)
                runtime.Say.Line(stale);

            var tally = new Tally(runtime.Clock, carried, log: runtime.Say.Line)
            {
                MaxRuns = maxRuns,
                MaxSpend = maxSpend,
                MaxTokens = maxTokens,
                MaxTokensPerHour = maxTokensPerHour,
                Until = until,
                // Carried rather than recomputed, and it is the one bound that
                // would otherwise be wrong: `--until 23:59` typed at 23:58 and
                // restarted at 00:01 re-reads as 23:59 tomorrow, and adds a day
                // to the night.
                UntilAt = carried?.UntilAt ?? untilAt,
                MergeIntervalSeconds = mergeInterval,
                StopFile = stopFile,
                SetDir = runtime.SetDir,
                Slot = runtime.Slot,
                Controls = runtime.Controls,
                Narrowing = runtime.Narrowing,
                Standby = standby,
            };

            // A fresh start has carried nothing, which clears the store.
            runtime.Narrowing.Load(carried?.Narrowed, runtime.Clock.GetUtcNow());

            // The host recreates the set's directory on every start, so after a
            // restart every ledger is gone while this member's night state still
            // holds what it carried: put that back, or the set's total re-opens
            // the cap. A member checking before its siblings have re-seeded sees
            // a partial total, which can only under-count - at worst one extra
            // increment, never a premature stop. A fresh start writes zeros.
            if (runtime.SetDir is not null)
                RunnerSet.WriteLedger(runtime.SetDir, runtime.Slot ?? 1, tally.Runs, tally.Spent, tally.Tokens, tally.Window);

            // Only a fresh start: a restarted incarnation carries the board's
            // own pause or run, and has nothing to announce.
            if (standby && tally.Fresh)
                runtime.Say.Line("hatch: standing by - the board's Go to Work starts this runner");

            var restart = Restarts.Armed(runtime, noRestart, once, restartAfter);

            if (!restart.On && !noRestart && !once)
                runtime.Say.Line(
                    "hatch: this run has no supervisor, so it will not rebuild or restart itself on a source change - " +
                    "run it as scripts/hatch.sh go-to-work (scripts\\hatch.ps1 go-to-work in PowerShell) instead");

            var restarting = false;
            var refused = false;

            try
            {
                restarting = await LoopAsync(under, quiet, mine, once, abortMerge, interval, mergeInterval, tally, restart, noConversations, ct);
                refused |= tally.Fatal;

                // Every restart waits here, once, however the loop came to ask
                // for it: an open turn or pass is let finish and none is taken
                // afterwards. A queued longer look is left for the loop that
                // comes back, so passes cannot hold a restart off. A stop ends
                // the wait, and the finally below ends what is still open.
                if (restarting)
                {
                    _passListener?.StopAsking();
                    await WaitForConversationAsync(ct);
                }

                // A stop that landed as the loop asked to come back ends the
                // night: a supervisor that restarted it would start a loop
                // nobody told to stop, and the tally would never be printed.
                if (restarting && ct.IsCancellationRequested)
                {
                    restarting = false;
                    tally.StopWhy ??= "interrupted";
                }

                // A restart that could not hand the night's totals over would be
                // a fresh night: the budget back to nothing, the streak cleared,
                // the hour re-read. Better the version that is running carries
                // on to its own end than a new one starts with no bounds on it.
                if (restarting && !(tally.ToState() with { LogPath = runtime.LogPath }).Write(runtime.NightStatePath))
                {
                    runtime.Say.Complain(
                        $"hatch: could not write the night's totals to {runtime.NightStatePath} - not restarting, since the next one would start the budget over");
                    tally.StopWhy = "the night's totals could not be handed forward";
                    restarting = false;
                }
            }
            catch (OperationCanceledException)
            {
                // A signal caught while an increment was in flight. The claim has
                // already gone back through the pass's own way out; what is left
                // is to say why the night ended, which is the whole reason the
                // tally is printed from here and not from the loop.
                tally.StopWhy ??= "interrupted";
            }
            catch (HatchException e)
            {
                // The one heartbeat answer that is not weather: this name is
                // already the live runner somewhere else. Nothing was claimed,
                // and this is not an ordinary end of night - it is exit 1, so a
                // supervisor watching the exit code notices.
                runtime.Say.Complain(e.Message);
                refused = true;
            }
            finally
            {
                // A restart has already let its open turn or pass finish, above;
                // this is for every other way out, where one may still be open -
                // cancelling kills it, and its own ending logic reads the
                // cancellation as "the loop stopped".
                if (_listenerCts is { } listenerCts)
                {
                    await listenerCts.CancelAsync();
                    var ending = new List<Task>();
                    if (_listening is { } listening) ending.Add(listening);
                    if (_passListening is { } passListening) ending.Add(passListening);
                    if (ending.Count > 0)
                    {
                        try
                        {
                            await Task.WhenAll(ending).WaitAsync(TimeSpan.FromSeconds(30));
                        }
                        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
                        {
                        }
                    }
                }

                // A machine a conversation held is given back on every way out - Ctrl-C and a stop
                // included - after the turn it was running has ended, so nothing writes to a tree being put right.
                await GiveBackHeldAsync();

                // A restart is the middle of a night and not the end of one: the
                // tally goes into the state file for whoever comes back, and is
                // printed once, by whichever incarnation is the last.
                if (!restarting)
                {
                    await EndSessionAsync();
                    NightState.Forget(runtime.NightStatePath);
                    tally.Print(runtime.Say);
                }
            }

            return tally.CannotSign ? CannotSignExitCode : refused ? 1 : restarting ? RestartExitCode : 0;
        }
        finally
        {
            // The normal way out leaves no record: the increment's own release
            // has deleted it already, and this is for the way out that skipped
            // that. One for another board is not ours to remove.
            foreach (var checkout in runtime.Checkouts)
                SessionRecord.DeleteOurs(
                    SessionRecord.PathFor(checkout.Path, runtime.TempDirectory), runtime.Settings.Base);

            foreach (var held in locks) held.Dispose();
        }
    }

    /// <summary>
    /// Whether this loop may come back as a newer version of itself, when it
    /// should give up waiting for a reason to, and what its own source looked
    /// like when it started.
    /// </summary>
    /// <remarks>
    /// The baseline is taken once, at startup, and deliberately not carried
    /// across a restart. That is what makes a failed rebuild safe: an
    /// incarnation running the old code with the new source already on disk has
    /// the new source as <em>its</em> baseline, and will not ask again for the
    /// same change.
    /// </remarks>
    private sealed record Restarts(bool On, TimeSpan? After, SelfPrint Baseline, DateTimeOffset Born, string? SetDir, bool Source = true)
    {
        public static Restarts Armed(Runtime runtime, bool noRestart, bool once, int afterMinutes)
        {
            // Three ways of being off, and the third is not a flag: no state
            // path means nobody is supervising this process, so exiting 75 would
            // simply end the night. A runner started by hand is today's loop.
            var on = !noRestart && !once && runtime.NightStatePath is { Length: > 0 };

            // Under a launcher - a downloaded build - there is no source beside
            // the binary to rebuild, so neither a change to it nor the clock
            // that backstops one means anything. The loop still restarts for
            // `hatch use`, and with the set it belongs to; --restart-after is
            // accepted and does nothing.
            var source = on && runtime.Launcher is null;

            return new Restarts(
                On: on,
                After: source && afterMinutes > 0 ? TimeSpan.FromMinutes(afterMinutes) : null,
                Baseline: source ? runtime.Self().Take() : SelfPrint.Nothing,
                Born: runtime.Clock.GetUtcNow(),
                SetDir: runtime.SetDir,
                Source: source);
        }

        /// <summary>Whether another runner in this one's set has asked the set to restart.</summary>
        public bool SetRestarting => On && RunnerSet.Signalled(SetDir, RunnerSet.RestartFileName);

        /// <summary>Whether this incarnation - not the night - has been up long enough, or its set is restarting.</summary>
        public bool TooOld(DateTimeOffset now) => On && (After is { } age && now - Born >= age || SetRestarting);
    }

    /// <summary>
    /// Whether a loop that follows the active profile should leave it because
    /// <c>hatch use</c> has moved the pointer: null to carry on, true to restart
    /// onto the new profile's board, false to stop. Read only between
    /// increments, never inside one, and never by a pinned loop, whose
    /// <c>ActiveProfilePath</c> is null.
    /// </summary>
    private bool? ProfileMoved(bool once, Restarts restart, Tally tally, ref string? unusable)
    {
        if (runtime.ActiveProfilePath is not { } pointer || once) return null;

        var now = Settings.ReadActiveProfile(pointer);
        var was = runtime.ProfileName;

        if (string.Equals(now, was, StringComparison.Ordinal))
        {
            unusable = null;
            return null;
        }

        if (now is not null && (!Settings.ValidProfileName(now) || !File.Exists(Path.Combine(runtime.ProfilesDirectory, now))))
        {
            if (!string.Equals(unusable, now, StringComparison.Ordinal))
            {
                unusable = now;
                runtime.Say.Line($"hatch: the active profile is now \"{now}\" but no profile file has that name - staying on \"{was ?? "<none>"}\"");
            }

            return null;
        }

        var from = was ?? "<none>";
        var to = now ?? "<none>";

        if (!restart.On)
        {
            tally.StopWhy = $"the active profile changed from {from} to {to}, and this run cannot restart onto it (no supervisor, or --no-restart)";
            return false;
        }

        runtime.Say.Line("");
        runtime.Say.Line($"hatch: the active profile changed from {from} to {to} - restarting on its board");
        runtime.Say.Line($"hatch:   {tally.SoFar()}");
        return true;
    }

    /// <summary>
    /// Answers whether the loop is asking its launcher for the board's build.
    /// Never for a loop that cannot come back - one with no launcher (a script,
    /// an unstamped build, the image), or one that is not restarting
    /// (<c>--no-restart</c>, <c>--once</c>) - and never while a claim is held,
    /// which is why it is asked at the top of a pass.
    /// </summary>
    /// <remarks>
    /// The watch is judged on every pass it applies to, ordered or not, so its
    /// ten minutes are counted from the beats that began them. A switch due on
    /// a pass that carries an order waits for the next one.
    /// </remarks>
    private bool BuildChange(BoardBuildWatch watch, RunnerInstructionDto? told, Restarts restart, Tally tally, bool ordered)
    {
        if (!restart.On || runtime.Launcher is not { } launcher || runtime.NightStatePath is not { Length: > 0 } statePath)
            return false;

        var now = runtime.Clock.GetUtcNow();
        if (watch.Judge(told?.BoardBuild, told is not null, now) != BuildVerdict.Switch || ordered) return false;

        var build = told!.BoardBuild!;

        // A launcher from before this one cannot take a request, so there is
        // nothing to write and nothing to restart for. It says so once.
        if (!launcher.Needs(2, "changing build", runtime.Say.Line)) return false;

        var request = new BuildRequest(
            runtime.Settings.Base, build.Revision, build.Sequence, build.Download!, build.Sha256!,
            runtime.Machine.Rid ?? MachineFacts.RidOf(
                OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux(),
                System.Runtime.InteropServices.RuntimeInformation.OSArchitecture) ?? "");

        try
        {
            BuildHandoff.Write(Path.GetDirectoryName(statePath)!, request);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            runtime.Say.Complain(
                $"hatch: the board is on build {BoardBuildWatch.Short(build.Revision)} but the request for it could not be written - {e.Message}; staying on this build");
            return false;
        }

        runtime.Say.Line("");
        runtime.Say.Line(
            $"hatch: the board is on build {BoardBuildWatch.Short(build.Revision)} ({build.Sequence}) - restarting to come back as it");
        runtime.Say.Line($"hatch:   {tally.SoFar()}");
        return true;
    }

    /// <summary>Answers whether the loop is asking to come back as a newer version of itself.</summary>
    private async Task<bool> LoopAsync(
        string? under, bool quiet, bool mine, bool once, bool abortMerge, int interval, int mergeInterval, Tally tally,
        Restarts restart, bool noConversations, CancellationToken ct)
    {
        var idle = new SaidOnce();
        var busy = new SaidOnce();
        var paused = new SaidOnce();
        var exhausted = new SaidOnce();
        var throttled = new SaidOnce();
        var agentDown = new SaidOnce();
        var printed = new Printed { At = runtime.Clock.GetUtcNow() };
        var poll = new Poll();
        var watch = new BoardBuildWatch(runtime.BuildHold, runtime.Say.Line);

        // Its own clock, independent of --interval - the three halves it
        // drives are cheap enough, and worth running often enough, to deserve
        // one of their own. Stopped by every exit this method has, since
        // every one of them sits inside this `await using` scope.
        await using var train = MergeTrain.Start(runtime, TimeSpan.FromSeconds(mergeInterval), TimeSpan.FromSeconds(interval));

        // When the loop's own checkout was last made current while waiting out
        // a usage limit - never, at first, so the first pass through the wait
        // checks at once rather than waiting a further ten minutes for news
        // that arrived just before the limit hit.
        var checkedSelfAt = DateTimeOffset.MinValue;

        // The pointer value last found to name no usable profile, so the line
        // saying so is said once per value rather than once per pass.
        string? unusable = null;

        // Who this beat says the runner works for, held here rather than read
        // fresh every time the readout is updated: the board writes it on every
        // beat, but a beat that answered with nothing (an origin gone quiet) is
        // not a beat that said "nobody" - the last name heard stands until a
        // fresh one replaces it.
        string? forName = null;

        if (!runtime.Sessions.CanSpawn(out var missing))
        {
            runtime.Say.Complain(missing);
            tally.StopWhy = $"there is no {runtime.Adapter.Id} CLI to spawn";
            return false;
        }

        // One read held on the board for as long as this incarnation is up -
        // running or paused - taking turns nobody else is asked to wait for.
        // Never inside a pass: a conversation is nobody's claim. Never under
        // --once either: that run shares the loop's own row and is gone
        // before a turn could ever be taken.
        _noConversations = noConversations;
        _listenerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var gate = new PassGate();
        var canConverse = !once && !noConversations && runtime.Adapter.CanConverse(out _);
        _listener = canConverse ? new ConversationListener(runtime, runtime.Conversations(), tally, gate, _listenerCts.Token) : null;
        _listening = _listener?.RunAsync() ?? Task.CompletedTask;

        // Made now, whether or not the board has named this runner for the
        // part yet - started only once a beat below says so (HA-4008).
        // --no-conversations does not stop a pass; --once does, the same
        // reason conversations above has none.
        _passListener = once ? null : new PassListener(runtime, runtime.Passes(), tally, gate, _listenerCts.Token);
        _passListening = null;

        // Beside the listener and not inside it: a loop that holds no conversations (--no-conversations)
        // still stands down for one on its machine's behalf.
        await StartTakeoverWatchAsync(once, _listenerCts.Token);

        // What this loop last did out loud, carried to the board by the next
        // heartbeat so the Runners page reads like the terminal does. A holder
        // rather than a return value, because the sentences worth having are
        // the ones a pass prints on its way past something.
        var line = new Chatter { Line = "reading the board" };

        // The usage probe's own clock, independent of the session stream's -
        // null until the first probe, and read fresh so a loop that has been up
        // a while without a session still asks between beats. See UsageReport
        // and the decisions on HA-173.
        DateTimeOffset? probedAt = null;

        // The probe's own last-known session reset - independent of
        // ExhaustedUntil, which the reminder below cannot trust to judge
        // staleness against, since it is exactly the value an incident can
        // show was wrong.
        DateTimeOffset? lastProbedResetsAt = null;

        // What the previous due probe came back with, when it was not a
        // usable window - null once a probe succeeds. Lets the "why" below
        // print once per change rather than once per poll, the same reason
        // SaidOnce exists.
        string? lastProbeOutcome = null;

        // Set once an increment actually ran, off Pass.Worked, and read at the
        // top of the very next iteration: a session's own rate_limit_event has
        // just replaced the readout's reading with whatever the stream
        // carried, and without a fresh probe here the next heartbeat would
        // send that instead of the fuller account the CLI's own login reports.
        var workedSinceProbe = false;

        bool ProbeIsDue(bool force) =>
            runtime.Sessions is IUsageProbe
            && (probedAt is not { } last || runtime.Clock.GetUtcNow() - last >= UsageReport.ProbeMaxAge || force);

        // One probe, when it is due or forced: the top of a pass asks, and so
        // does every slice of a nap. Answers whether it came back with windows.
        async Task<bool> ProbeAsync(bool force)
        {
            if (runtime.Sessions is not IUsageProbe probe) return false;

            var probeNow = runtime.Clock.GetUtcNow();
            if (!ProbeIsDue(force)) return false;

            probedAt = probeNow;
            var (probed, windows) = await UsageReport.ProbeAndSetUsageAsync(
                probe, runtime.TempDirectory, runtime.Readout, probeNow, ct);

            if (windows is { } found)
            {
                var session = found.FirstOrDefault(w => w.Window == "session");
                var named = tally.ExhaustedWindow ?? "session";
                lastProbedResetsAt = found.FirstOrDefault(w => w.Window == named)?.ResetsAt;
                tally.CorrectExhausted(found);
                tally.ExhaustIfFull(found, runtime.Clock.GetUtcNow());
                var spentAt = runtime.Clock.GetUtcNow();
                foreach (var (model, resetsAt) in ModelNarrowing.Spent(found, spentAt))
                {
                    if (runtime.Narrowing.Narrow(model, resetsAt, spentAt)) SayNarrowed(model, resetsAt);
                }
                runtime.Say.Line(session is not null
                    ? $"hatch: probe found a session window, resetsAt={session.ResetsAt:O}"
                    : "hatch: probe found no session window");
                lastProbeOutcome = null;
                return true;
            }

            runtime.Say.Line("hatch: probe found no session window");

            var outcome = probed is null ? "probe returned nothing" : "the probe's lines did not parse";
            if (outcome != lastProbeOutcome)
            {
                lastProbeOutcome = outcome;
                var joined = probed is null ? "" : UsageReport.Said(probed);
                var preview = joined.Length > 500 ? joined[..500] : joined;
                runtime.Say.Line($"hatch: {outcome} - {preview}");
            }
            return false;
        }

        // One cheap check session, spent on the night's tally and its cost said.
        // Null when the loop was stopped while it ran.
        async Task<AgentCheck.Verdict?> RunCheckAsync()
        {
            AgentCheck.Verdict verdict;
            try
            {
                verdict = await AgentCheck.RunAsync(runtime.Sessions, runtime.Adapter, runtime.Settings, runtime.TempDirectory, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return null;
            }

            tally.SpendOnCheck(verdict);
            var checkCost = verdict.Cost is { } paid ? $"${Format.Money(paid)}" : "no price reported";
            var checkTokens = verdict.Tokens is { } used ? $"{Format.Compact(used)} tokens" : "no token count reported";
            runtime.Say.Line($"hatch:   the check cost {checkCost}, {checkTokens}");
            return verdict;
        }

        // A check that failed for any reason but a usage limit. Reads signed-out
        // from its own result the way an increment does; any other failure is
        // not-starting, even coming off a signed-out pause - the kind a check
        // actually finds always wins.
        void ReportCheckFailed(AgentCheck.Verdict verdict, DateTimeOffset checkedAt)
        {
            var kind = runtime.Adapter.RecogniseAuthFailure(verdict.Why) is not null ? Tally.SignedOut : Tally.NotStarting;
            tally.AgentStillDown(checkedAt, verdict.Why, kind);
            var next = UsageLimit.Clock(tally.AgentDownUntil ?? checkedAt, known: false, runtime.Clock);
            runtime.Say.Line(kind == Tally.SignedOut
                ? $"hatch: the agent is still signed out - {verdict.Why}"
                : $"hatch: the agent is still not starting - {verdict.Why}");
            runtime.Say.Line($"hatch:   checking again at {next}");
            printed.At = runtime.Clock.GetUtcNow();
        }

        // What the nap does between its slices: the loop is up and no increment
        // runs, so the probe keeps its own clock however long --interval is, and
        // an answer is beaten at once so the board's reading does not age. The
        // row keeps State, so the instruction a beat answers with is dropped
        // here and re-sent at the next pass's beat. A probe that fails is said
        // and tried again - it must never end the nap. A HatchException from the
        // beat is the refusal that this name is live elsewhere, and propagates.
        // The beat comes first when it is due on its own clock, and whenever a
        // probe is about to run: a probe that fails can block for half a minute,
        // and an exhausted runner's whole record is its beats, so a probe never
        // starts on a beat that is already old, and a beat never waits on one.
        async Task IdleAsync(CancellationToken napCt)
        {
            try
            {
                if (BeatIsStale() || ProbeIsDue(force: false))
                    await BeatAsync(line, under, mine, tally, once, napCt);

                if (await ProbeAsync(force: false))
                    await BeatAsync(line, under, mine, tally, once, napCt);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
            {
                runtime.Say.Complain($"hatch: a usage probe while idle failed - {e.Message}");
            }
        }

        Task<bool> NapAsync(int seconds, Tally napTally, CancellationToken napCt, Func<bool>? wake = null, bool checkNow = false)
            => this.NapAsync(seconds, napTally, napCt, wake, checkNow, IdleAsync);

        while (!ct.IsCancellationRequested)
        {
            // First, before the profile, the build, an order, the age or a pause: while a conversation holds
            // this machine none of them is reached, and nothing is claimed.
            switch (await TakeoverStepAsync(
                line, under, mine, tally, once, interval, seconds => NapAsync(seconds, tally, ct),
                () => SayStoppedAsync(line, under, mine, tally, once, ct), ct))
            {
                case Takeover.Held: continue;
                case Takeover.Stop: return false;
            }

            if (ProfileMoved(once, restart, tally, ref unusable) is { } moved) return moved;

            var forced = workedSinceProbe;
            workedSinceProbe = false;

            // The probe goes in front of the beat, so the beat carries its windows, only
            // when the reading matters more than the beat's time: the first pass, and the
            // pass after an increment, whose own session has just replaced the readout. A
            // probe that fails can block for half a minute, and in every other pass that
            // must not be what carries a waiting runner past the board's gone horizon:
            // the beat goes first and the windows ride the next one.
            var probeFirst = forced || probedAt is null;
            if (probeFirst) await ProbeAsync(forced);

            // Once per iteration, at the top - which is the one moment in a
            // pass when no claim is held. That is what makes "picked up between
            // increments, after the one in flight has finished" true by
            // construction rather than by a check somewhere.
            // The adapter's server-side list is re-read at the same moment, so
            // the beat and the picker both see what the server holds now.
            runtime.Adapter.Refresh();

            // Before the beat, so it carries what each forge says now: a failing sign-in
            // is asked every pass and a working one every thirty minutes, never twice in
            // a minute. A once beat sends none, and the start has already asked.
            if (!once) await runtime.AskForgesAsync(ct, passTop: true);
            var told = await BeatAsync(line, under, mine, tally, once, ct);
            if (!probeFirst) await ProbeAsync(forced);

            if (told is { State: RunnerStates.Stopping })
            {
                // Not an interrupt and not a failure: the night ends here, with
                // the ticket that was in flight finished and pushed.
                tally.StopWhy = "the board asked this runner to stop";
                return false;
            }

            // Before the stop conditions are asked, so a cap lowered from a
            // page is a cap this pass is judged against rather than the next
            // one.
            if (told is not null) under = Fold(told, tally, under);

            // A beat the board did not answer says nothing about the part:
            // the listener is left exactly as it is. Only an answered
            // instruction says to start or to stop asking (HA-4008).
            if (told is not null && _passListener is not null)
            {
                if (told.Part is true) _passListening ??= _passListener.RunAsync();
                else _passListener.StopAsking();
            }

            if (told?.For is { Length: > 0 } named) forName = named;
            if (told is not null) runtime.Readout.SetDrives(told.Drives ?? []);
            runtime.Readout.Hear(told?.Restarts);

            runtime.Readout.SetRunner(new RunnerSnapshot(
                runtime.RunnerName, forName, tally.Runs, runtime.Clock.GetUtcNow() - tally.Started, tally.Spent,
                Bound(tally), tally.Unpriced,
                tally.ThrottledUntil(runtime.Clock.GetUtcNow()) is { } waitingUntil
                    ? $"over {Format.Compact(tally.MaxTokensPerHour ?? 0)} tokens/hour until {UsageLimit.Clock(waitingUntil, known: false, runtime.Clock)}"
                    : null));

            if (tally.ShouldStop())
            {
                await SayStoppedAsync(line, under, mine, tally, once, ct);
                return false;
            }

            // The board is on another build, and this one was downloaded: ask the
            // launcher for it, now, while no claim is held. After the stop
            // conditions, so a night that is ending does not switch; before the
            // paused branch, so a paused runner follows its board too and no
            // ticket is taken on the build it is leaving. An order is the one
            // thing that waits a pass: the beat that read it has cleared it on
            // the board, so a switch here would drop a person's request.
            if (BuildChange(watch, told, restart, tally, ordered: told?.Order is not null)) return true;

            // A person's order, acted on once: the beat that read it has
            // already cleared it on the board, so a loop that was paused reads
            // paused again on the next one. After the stop conditions, so an
            // order cannot spend an increment past a cap that has been
            // reached - and before the paused branch, which is the point of
            // it. The pass it runs is counted and judged below exactly as an
            // ordinary pass is.
            if (told?.Order is { } ordering)
            {
                idle.Clear();
                busy.Clear();
                var orderedAt = runtime.Clock.GetUtcNow();
                tally.ClampExhausted(orderedAt);

                if (tally.ExhaustedUntil is { } limit && orderedAt < limit)
                {
                    // A spawn would only fail, and the order is spent already.
                    line.Line = $"order spent - out of {runtime.Adapter.DisplayName} usage until {UsageLimit.Clock(limit, tally.ExhaustedKnown, runtime.Clock)}";
                    runtime.Say.Line($"hatch: {line.Line}");
                    printed.At = runtime.Clock.GetUtcNow();
                    continue;
                }

                if (tally.ThrottledUntil(orderedAt) is { } throttle)
                {
                    // Spent the same way: the hour's own cap is no more to be
                    // spent past by an order than the account's is.
                    var orderCap = Format.Compact(tally.MaxTokensPerHour ?? 0);
                    line.Line = $"order spent - over {orderCap} tokens/hour until {UsageLimit.Clock(throttle, known: false, runtime.Clock)}";
                    runtime.Say.Line($"hatch: {line.Line}");
                    printed.At = runtime.Clock.GetUtcNow();
                    continue;
                }

                if (tally.AgentDownUntil is { } downUntil)
                {
                    // Spent the same way again: an order would spawn the agent
                    // the pause is waiting to hear start.
                    line.Line = tally.AgentDownKind == Tally.SignedOut
                        ? $"order spent - agent signed out until {UsageLimit.Clock(downUntil, known: false, runtime.Clock)}"
                        : $"order spent - agent not starting until {UsageLimit.Clock(downUntil, known: false, runtime.Clock)}";
                    runtime.Say.Line($"hatch: {line.Line}");
                    printed.At = runtime.Clock.GetUtcNow();
                    continue;
                }

                var ordered = await PassAsync(under, quiet, mine, tally, idle, busy, printed, interval, once, abortMerge, restart, line, ct,
                    orderedKey: ordering.Kind == RunnerOrderKinds.Work ? ordering.Key : null);
                if (ordered == Pass.Worked && tally.ExhaustedUntil is null) workedSinceProbe = true;
                if (ordered == Pass.Fatal) return false;
                if (ordered == Pass.Restarting) return true;

                continue;
            }

            // The backstop, read here because here is where no claim is held. An
            // idle loop never resets - by design, since a fetch every interval
            // all night against a remote with nothing to say is a fetch for
            // nothing - so it never sees a change, and age is what covers it.
            // The fresh process re-reads scripts/.env, re-resolves the runner,
            // and the first pass with work in it resets and sees the rest.
            var now = runtime.Clock.GetUtcNow();
            if (restart.TooOld(now))
            {
                runtime.Say.Line("");
                runtime.Say.Line(
                    $"hatch: this loop has been running {Format.Duration((long)(now - restart.Born).TotalSeconds)} - restarting to pick up anything that landed");
                runtime.Say.Line($"hatch:   {tally.SoFar()}");
                printed.At = runtime.Clock.GetUtcNow();
                return true;
            }

            var boardPaused = told is { State: RunnerStates.Paused };
            var keyboardPaused = tally.Controls?.Snapshot().Paused ?? false;

            if (boardPaused || keyboardPaused)
            {
                // Still heartbeating, so the row does not drift from idle to
                // gone while it is deliberately doing nothing - a paused loop
                // that read as dead would be a page that could not tell the two
                // apart.
                idle.Clear();
                busy.Clear();
                line.Line = boardPaused
                    ? "paused - waiting to be set running again"
                    : "paused from the keyboard (p to resume)";
                runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));
                if (await SayQuietlyAsync(paused, now, interval, once,
                    digest: boardPaused ? "paused" : "paused-keyboard",
                    still: "hatch: still paused",
                    inFull: () =>
                    {
                        runtime.Say.Line(boardPaused
                            ? "hatch: the board has this runner paused - nothing will be picked up until it is set running"
                            : "hatch: paused from the keyboard - nothing will be picked up until it is set running again (p)");
                        return Task.CompletedTask;
                    }))
                    printed.At = runtime.Clock.GetUtcNow();

                // The board wins the sentence above when both are true, and
                // wins the wake here too: a local p cannot read as having
                // un-paused a board-paused runner, and resumes straight away,
                // without waiting on a stale board answer, when it is the only
                // reason this loop is paused.
                if (!await NapAsync(interval, tally, ct, wake: () => !boardPaused && tally.Controls?.Snapshot() is { Paused: false }))
                {
                    await SayStoppedAsync(line, under, mine, tally, once, ct);
                    return false;
                }

                Watchdog(printed);

                // train is not on this path and keeps ticking regardless - the
                // epic's own decision (HA-463) is that the merge train runs
                // while the runner is paused, unlike the poll below.
                continue;
            }

            paused.Clear();

            tally.ClampExhausted(now);

            if (tally.ExhaustedUntil is { } until && now < until)
            {
                // Still heartbeating, the same reason a paused loop does - and
                // this runner's own row is the one place that says why, on the
                // terms Restart HA-107 gave it: ExhaustedUntil, read back off
                // its own heartbeat by nobody but the page.
                idle.Clear();
                busy.Clear();
                var waiting = $"out of {runtime.Adapter.DisplayName} usage until {UsageLimit.Clock(until, tally.ExhaustedKnown, runtime.Clock)}";
                line.Line = waiting;

                var setAt = tally.ExhaustedAt is { } at ? $", set {at:O}" : "";
                var window = tally.ExhaustedWindow is { } ew ? $" ({ew})" : "";
                var lastProbed = probedAt is { } pa ? $", last probed {pa:O}" : "";
                var still = $"hatch: still out of {runtime.Adapter.DisplayName} usage{window}{setAt}{lastProbed}";

                if (await SayQuietlyAsync(exhausted, now, interval, once,
                    digest: $"exhausted:{until:O}",
                    still: still,
                    inFull: () =>
                    {
                        runtime.Say.Line($"hatch: this runner is {waiting} - taking no tickets until then{window}{setAt}{lastProbed}");
                        return Task.CompletedTask;
                    }))
                    printed.At = runtime.Clock.GetUtcNow();

                // AC4: a wait outlasting its sentence's reset time by more than
                // one reminder interval logs why - judged against the probe's
                // own last-known session reset rather than now/until, since
                // until is ExhaustedUntil itself, exactly the value an
                // incident can show was wrong.
                if (lastProbedResetsAt is { } lastReset && now - lastReset > TimeSpan.FromSeconds(interval))
                {
                    runtime.Say.Line($"hatch: probe's own session window reset {Format.Duration((long)(now - lastReset).TotalSeconds)} ago, still waiting");
                    printed.At = runtime.Clock.GetUtcNow();
                }

                // The one thing a paused wait does not have to do: stay
                // current. Nothing here is ever dispatched against a stale
                // trunk, so a claimed pass fetches on every ticket - but an idle
                // wait that fetched every interval all night would be exactly
                // the fetch-for-nothing the workspace's own remarks already
                // rule out, so this is timed on its own, independently of
                // --interval, at the same ten minutes a quiet reminder waits.
                if (SelfChanged(now, ref checkedSelfAt, restart, tally)) return true;

                if (!await NapAsync(interval, tally, ct))
                {
                    await SayStoppedAsync(line, under, mine, tally, once, ct);
                    return false;
                }

                Watchdog(printed);

                // Same as the paused branch above: train is not on this path
                // either, and keeps ticking through exhaustion too.
                continue;
            }

            if (exhausted.Running)
            {
                runtime.Say.Line("");
                runtime.Say.Line($"hatch: the {runtime.Adapter.DisplayName} usage wait is over");
                printed.At = runtime.Clock.GetUtcNow();
            }

            exhausted.Clear();
            tally.ClearExhausted();

            // However the wait ended - its reset passing, the probe reading room,
            // or the clamp - one cheap session runs before anything is claimed.
            // A person's order (above) runs without one: the increment it spawns
            // is the proof, and Tally.Record clears the flag. When the agent is
            // already down, the agent-down check below answers for both.
            if (tally.UsageCheckPending && tally.AgentDownUntil is null)
            {
                runtime.Say.Line($"hatch: checking whether {runtime.Adapter.DisplayName} usage is back - one {runtime.Adapter.CheapestModel} session, claiming nothing");
                printed.At = runtime.Clock.GetUtcNow();

                var usageVerdict = await RunCheckAsync();
                if (usageVerdict is null)
                {
                    await SayStoppedAsync(line, under, mine, tally, once, ct);
                    return false;
                }

                var usageCheckedAt = runtime.Clock.GetUtcNow();
                if (usageVerdict.Passed)
                {
                    tally.UsageCheckDone();
                    runtime.Say.Line($"hatch: back within {runtime.Adapter.DisplayName} usage - taking tickets again");
                    printed.At = runtime.Clock.GetUtcNow();
                }
                else if (runtime.Adapter.RecogniseLimit(usageVerdict.Why, usageCheckedAt, runtime.Clock.LocalTimeZone) is { } hit)
                {
                    // Refused for usage: the wait starts again. Nothing was
                    // claimed, so nothing is released or commented on.
                    tally.Exhaust(hit, usageCheckedAt);
                    runtime.Say.Line($"hatch: still out of {runtime.Adapter.DisplayName} usage - checking again at {UsageLimit.Clock(hit.ResetAt, hit.ResetKnown, runtime.Clock)}");
                    printed.At = runtime.Clock.GetUtcNow();
                    continue;
                }
                else
                {
                    ReportCheckFailed(usageVerdict, usageCheckedAt);
                    continue;
                }
            }

            // A runner whose last two runs never started, or whose last run
            // ended on a signed-out agent. Behind the usage wait, so an
            // account out of usage says so first, and before the throttle:
            // neither claims anything, and this one ends in a session of its
            // own rather than an instant.
            if (tally.AgentDownUntil is { } agentUntil)
            {
                var signedOut = tally.AgentDownKind == Tally.SignedOut;

                if (now < agentUntil)
                {
                    idle.Clear();
                    busy.Clear();
                    var clock = UsageLimit.Clock(agentUntil, known: false, runtime.Clock);
                    line.Line = signedOut ? $"agent signed out - checking again at {clock}" : $"agent not starting - checking again at {clock}";
                    runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));

                    if (await SayQuietlyAsync(agentDown, now, interval, once,
                        digest: $"agent-down:{agentUntil:O}:{tally.AgentDownKind}",
                        still: signedOut
                            ? $"hatch: still waiting on {runtime.Adapter.DisplayName} - the agent is signed out, checking again at {clock}"
                            : $"hatch: still waiting on {runtime.Adapter.DisplayName} - the agent is not starting, checking again at {clock}",
                        inFull: () =>
                        {
                            if (signedOut)
                            {
                                runtime.Say.Line($"hatch: the agent is signed out ({tally.AgentDownLine}) - sign in on this machine");
                                runtime.Say.Line($"hatch:   claiming nothing until a check session starts - checking again at {clock}");
                            }
                            else
                            {
                                var said = tally.AgentDownLine is { Length: > 0 } last ? $" - the CLI said \"{last}\"" : "";
                                runtime.Say.Line($"hatch: the agent is not starting{said}");
                                runtime.Say.Line($"hatch:   claiming nothing until a check session starts - checking again at {clock}");
                            }
                            return Task.CompletedTask;
                        }))
                        printed.At = runtime.Clock.GetUtcNow();

                    // A loop update may be the fix, so the wait stays current.
                    if (SelfChanged(now, ref checkedSelfAt, restart, tally)) return true;

                    if (!await NapAsync(interval, tally, ct))
                    {
                        await SayStoppedAsync(line, under, mine, tally, once, ct);
                        return false;
                    }

                    Watchdog(printed);
                    continue;
                }

                // The wait is over: one cheap session, before anything is claimed.
                runtime.Say.Line("");
                runtime.Say.Line($"hatch: checking whether the agent starts - one {runtime.Adapter.CheapestModel} session, claiming nothing");
                printed.At = runtime.Clock.GetUtcNow();

                var verdict = await RunCheckAsync();
                if (verdict is null)
                {
                    await SayStoppedAsync(line, under, mine, tally, once, ct);
                    return false;
                }

                var checkedAt = runtime.Clock.GetUtcNow();
                if (verdict.Passed)
                {
                    tally.AgentUp(checkedAt);
                    tally.UsageCheckDone();
                    agentDown.Clear();
                    runtime.Say.Line("hatch: the agent starts again - taking tickets");
                    printed.At = runtime.Clock.GetUtcNow();
                }
                else
                {
                    ReportCheckFailed(verdict, checkedAt);
                    continue;
                }
            }

            // The loop's own hourly cap, which is a wait and not a stop: it
            // records nothing, so no counter, no failure streak and no ledger
            // entry moves, and the first pass the window allows is simply the
            // next one. Behind the usage wait, so an account out of usage says
            // so first.
            var cap = tally.MaxTokensPerHour ?? 0;
            if (tally.ThrottledUntil(now) is { } throttledUntil)
            {
                idle.Clear();
                busy.Clear();
                var clock = UsageLimit.Clock(throttledUntil, known: false, runtime.Clock);
                line.Line = $"over {Format.Compact(cap)} tokens/hour until {clock}";

                if (await SayQuietlyAsync(throttled, now, interval, once,
                    digest: $"throttled:{throttledUntil:O}",
                    still: $"hatch: still over {Format.Compact(cap)} tokens/hour",
                    inFull: () =>
                    {
                        runtime.Say.Line(
                            $"hatch: this runner is over {Format.Compact(cap)} tokens/hour - taking no tickets until {clock}");
                        return Task.CompletedTask;
                    }))
                    printed.At = runtime.Clock.GetUtcNow();

                runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));

                if (SelfChanged(now, ref checkedSelfAt, restart, tally)) return true;

                if (!await NapAsync(interval, tally, ct))
                {
                    await SayStoppedAsync(line, under, mine, tally, once, ct);
                    return false;
                }

                Watchdog(printed);
                continue;
            }

            if (throttled.Running)
            {
                runtime.Say.Line("");
                runtime.Say.Line($"hatch: back under {Format.Compact(cap)} tokens/hour - taking tickets again");
                printed.At = runtime.Clock.GetUtcNow();
            }

            throttled.Clear();

            // The models the board asks this runner to hold and its adapter
            // lacks, pulled one at a time ahead of any ticket. Every wait
            // above has already continued, and `told` is null under `--once`,
            // so neither a paused runner nor a once run pulls.
            if (!await PullHeldAsync(told?.Hold ?? [], line, under, mine, tally, once, interval, ct))
            {
                await SayStoppedAsync(line, under, mine, tally, once, ct);
                return false;
            }

            // Between the heartbeat and the pass, and on every iteration - an
            // idle loop and a busy one alike - so a pull request that stopped
            // merging while a session was running is conflict work as soon as
            // the next pass reads the board. It is timed by the interval and not
            // by the iteration: a loop that finishes an increment and goes
            // straight on asks git nothing more than one that waited.
            await poll.RunAsync(runtime, interval, ct);

            var pass = await PassAsync(under, quiet, mine, tally, idle, busy, printed, interval, once, abortMerge, restart, line, ct);
            if (pass == Pass.Worked && tally.ExhaustedUntil is null) workedSinceProbe = true;
            if (pass == Pass.Fatal) return false;
            if (pass == Pass.Restarting) return true;

            // `--once` is the loop's own dry run against a board that is not a
            // fixture: one pass, whatever it found, and out. A hop is not that
            // pass - it spawns nothing and costs nothing, so `--once` waits for
            // the pass that actually is one.
            if (once && pass is not Pass.Hopped)
            {
                tally.StopWhy = "--once, and the pass is done";
                return false;
            }

            // An increment that ran is followed by the next one immediately. The
            // interval is what to do when there was nothing to do. A hop reads
            // the board again straight away, the same as a cleared conflict.
            if (pass is Pass.Worked or Pass.Asked or Pass.Cleared or Pass.Hopped) continue;
            if (!await NapAsync(interval, tally, ct, checkNow: true))
            {
                await SayStoppedAsync(line, under, mine, tally, once, ct);
                return false;
            }

            Watchdog(printed);
        }

        if (ct.IsCancellationRequested) tally.StopWhy ??= "interrupted";
        return false;
    }

    /// <summary>
    /// Waits for an open conversation turn or pass to end before a restart is
    /// taken - never cancelling it, since a restart is a reason to wait and
    /// not a reason to kill what is in flight. Called once, from where the
    /// loop hands a restart back. Returns at once where there is no listener,
    /// or <paramref name="ct"/> ends the wait instead.
    /// </summary>
    private async Task WaitForConversationAsync(CancellationToken ct)
    {
        while (_listener is { Busy: true } || _passListener is { Busy: true })
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), runtime.Clock, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// The ten-minute check a wait runs on its own clock: make the loop's own
    /// checkout current and answer whether its source changed, which is a
    /// restart. Shared by the usage wait and the throttle wait, since both
    /// would otherwise sit on a stale trunk for as long as they last.
    /// </summary>
    private bool SelfChanged(DateTimeOffset now, ref DateTimeOffset checkedSelfAt, Restarts restart, Tally tally)
    {
        if (now - checkedSelfAt < StillNothing) return false;

        checkedSelfAt = now;

        // Making the checkout current is only for reading its source afresh,
        // and a launcher's loop reads none.
        if (restart.Source) runtime.Workspace(runtime.Root, runtime.Settings.BaseBranch).Prepare();

        if (Changed(restart) is not { Count: > 0 } changed) return false;

        SayChanged(changed, tally);
        return true;
    }

    private enum Pass
    {
        Worked,
        Waited,
        Fatal,

        /// <summary>
        /// The loop's own source changed under it. Nothing was spawned, and the
        /// claim goes back on the way out - a restart holds no ticket.
        /// </summary>
        Restarting,

        /// <summary>
        /// A conflict dispatch whose conflict had gone by the time the claim was
        /// held and the branch checked again. Nothing was spawned and no
        /// increment counted, and the board has taken the verdict that says so -
        /// so the next pass is asked for at once, and does not find it again.
        /// </summary>
        Cleared,

        /// <summary>
        /// The ticket needed a person to say which branch, and the question is
        /// on it. Nothing was spawned; the next pass reads a board that no
        /// longer offers it, so there is nothing to wait for.
        /// </summary>
        Asked,

        /// <summary>
        /// An issue was carried across the column it stood in by a hop - see
        /// <c>HoppedIssue</c> for which kind and why, and docs/hatch.md, "The
        /// hop". No claim, no reset, no session, and no tally: <c>--max-runs</c>
        /// and <c>--once</c> count sessions, and a hop is not one - so the next
        /// pass is asked for at once, the same as <see cref="Cleared"/>.
        /// </summary>
        Hopped,
    }

    /// <summary>
    /// One pass of the board: everything it folds past and why, and then the one
    /// thing it does about the rest.
    /// </summary>
    /// <remarks>
    /// The claim is taken before the workspace is reset and let go of in a
    /// <c>finally</c>, so every way out of a pass - a finished increment, a
    /// session that would not start, a tree that would not reset, an interrupt -
    /// gives the ticket back.
    /// </remarks>
    /// <summary>
    /// Says this runner is here, and answers with what the board would like it
    /// to do - or null, which is every runner's ordinary state against a Hatch
    /// that has nothing to say and against one too old to have the route at
    /// all.
    /// </summary>
    /// <remarks>
    /// The six bounds are sent on every beat and read on none. The server
    /// writes them only on a fresh loop's first beat, so what somebody set at
    /// midnight survives the loop's own half-hourly restart: a restart carries
    /// night state in and is never fresh. <see cref="Tally.Fresh"/> stays true
    /// until a beat is answered, so a beat that throws is tried again.
    /// The tags are never sent; <see cref="Fold"/> adopts the row's list.
    /// <c>Has</c> is sent on every beat, unconditionally, empty list included,
    /// so a machine with nothing clears whatever an older start advertised.
    /// </remarks>
    private async Task<RunnerInstructionDto?> BeatAsync(
        Chatter line, string? under, bool mine, Tally tally, bool once, CancellationToken ct, bool pulling = false)
    {
        var usage = runtime.Readout.Snapshot();

        // Null on a once beat, the same reason Exhausted and AgentDown are:
        // a once run shares the loop's row, and a once beat starts no
        // listener of its own to answer for.
        bool? conversations = null;
        string? conversationsWhy = null;
        bool? passes = null;
        string? passesWhy = null;
        if (!once)
        {
            var cannotConverse = "";
            conversations = !_noConversations && runtime.Adapter.CanConverse(out cannotConverse);
            conversationsWhy = _noConversations
                ? "switched off on this machine (--no-conversations)"
                : conversations is true ? null : cannotConverse;

            var cannotPass = "";
            passes = runtime.Adapter.CanTakePass(out cannotPass);
            passesWhy = passes is true ? null : cannotPass;
        }

        // Inert outside a checkout that actually holds this source - an
        // operator running `hatch` against their own unrelated project has
        // none of it to compare against.
        var source = Directory.Exists(Path.Combine(runtime.Root, "src", "Hatch.Cli"))
            ? runtime.SourceRevision().Newest(["src/Hatch.Cli", "src/Hatch.Contracts"])
            : null;

        // Asked of the cache on every beat, since a later check can change it
        // and the next beat must say so. A once beat shares the loop's row and
        // sends none, so it cannot blank or overwrite what the loop said.
        var signing = once ? null : runtime.SigningAnswer();
        var forge = once ? null : runtime.ForgeAnswer();

        // A once beat says only that an install fails: a fine one would end the
        // row the loop opened, since the board keeps one whatever the tool.
        var install = runtime.InstallAnswer();
        if (once && install?.Why is null) install = null;

        var request = runtime.Machine.Stamp(new RunnerHeartbeatRequest(
                Kind: once ? RunnerKinds.Once : RunnerKinds.Loop,
                Fresh: !once && tally.Fresh ? true : null,
                Standby: tally.Standby && tally.Fresh && !once ? true : null,
                Line: WithPullNote(tally, line.Line),
                Under: under,
                MaxRuns: tally.MaxRuns,
                MaxSpend: tally.MaxSpend,
                MaxTokens: tally.MaxTokens,
                MaxTokensPerHour: tally.MaxTokensPerHour,
                UntilAt: tally.UntilAt,
                MergeIntervalSeconds: tally.MergeIntervalSeconds,
                Remotes: runtime.Checkouts.Where(c => c.Remote is not null).Select(c => c.Remote!).ToList(),
                Has: runtime.AdvertisedHas,
                Models: runtime.AdvertisedModels(),
                RefusesDangerous: runtime.Settings.RefusesDangerous,
                Projects: runtime.Board.Projects,
                Clones: runtime.Settings.Workspace is not null,
                Mine: mine,
                Standing: runtime.Checkouts.Any(c => c.Standing),
                Where: runtime.Where,
                // A once beat joins the session at the same `where`, and a fresh
                // tally's zeros would blank the loop's totals, so it names host only.
                Runs: once ? null : tally.Runs,
                Spent: once ? null : tally.Spent,
                // The tokens follow the same rule, and the hour is the very
                // number ThrottledUntil judges, so the page's figure explains the wait.
                TokensUsed: once ? null : tally.Tokens,
                TokensLastHour: once ? null : tally.WindowTotal(runtime.Clock.GetUtcNow()),
                Host: Checkout.Host(),
                Agent: runtime.Adapter.Id,
                Revision: runtime.CliRevision.Revision,
                Sequence: runtime.CliRevision.Sequence,
                BuiltAt: runtime.CliRevision.BuiltAt,
                SourceRevision: source?.Sha,
                SourceSequence: source?.Sequence,
                // The launcher's own number, on every beat, once ones too: absent
                // for a loop with no launcher. The board decides whether it is behind.
                LauncherVersion: runtime.Launcher?.Version,
                // Null on a once beat, as AgentDown below: a once run shares the
                // loop's row name, and a fresh tally's false would clear the
                // loop's own wait out from under it. The API ignores it as well.
                Exhausted: once ? null : tally.ExhaustedUntil is not null,
                ExhaustedUntil: once ? null : tally.ExhaustedUntil,
                // Which window ran out, while the wait stands; none when there is no wait.
                ExhaustedWindow: once ? null : tally.ExhaustedUntil is not null ? tally.ExhaustedWindow : null,
                // Null on a once beat - same reason: a once run sending
                // false would clear the loop's own pause out from under it.
                AgentDown: once ? null : tally.AgentDownUntil is not null,
                AgentDownUntil: once ? null : tally.AgentDownUntil,
                AgentDownKind: once ? null : tally.AgentDownKind,
                AgentDownLine: once ? null : tally.AgentDownLine,
                Pulling: once ? null : pulling,
                // Read here rather than carried from the last pass, so the beat
                // at the top of a pass is never one pass behind the window.
                ThrottledUntil: tally.ThrottledUntil(runtime.Clock.GetUtcNow()),
                // Absent before this loop's first rate_limit_event - a restart
                // mid-night sends nothing rather than blanking what the server
                // already holds for this account. See RunnerHeartbeatRequest.Usage.
                Usage: usage.UsageReadAt is null ? null : usage.UsageWindows.ToDtos(),
                UsageReadAt: usage.UsageReadAt,
                UsageSource: usage.UsageReadAt is null ? null : usage.UsageSource,
                UsageProbeOff: usage.UsageProbeOff,
                Signing: signing?.State,
                SigningWhy: signing?.Why,
                Forge: forge?.State,
                ForgeWhy: forge?.State == RunnerForge.Fails ? forge?.Why : null,
                ForgeUntil: forge?.State == RunnerForge.Limited ? forge?.Until : null,
                Install: install?.Id,
                InstallWhy: install?.Why,
                Conversations: conversations,
                ConversationsWhy: conversationsWhy,
                Passes: passes,
                PassesWhy: passesWhy,
                // True on every beat of a loop, whether or not it holds conversations: it means "can stand
                // down", and one loop on a machine that cannot blocks every takeover there.
                Takeovers: once ? null : true));

        lastBeatAt = runtime.Clock.GetUtcNow();
        var beat = await runtime.Runners().BeatAsync(request, ct);

        // A fresh start that finds the checkout's session still live may be
        // looking at a loop that died without ending it, so it waits to see
        // whether that session beats again before calling it a second loop.
        if (beat.Held is not null && !once && tally.Fresh)
            beat = await WaitOutHeldAsync(request, beat, ct);

        // The board answered this build, a refusal included: what failed, if
        // anything, is not the build. The launcher is watching for exactly
        // this before it keeps a new build. Written once per process.
        if (!answeredMarked && (beat.Instruction is not null || beat.Refusal is not null)
            && runtime.Launcher is not null && runtime.NightStatePath is { Length: > 0 } answeredPath)
        {
            answeredMarked = BuildHandoff.MarkAnswered(Path.GetDirectoryName(answeredPath)!, runtime.CliRevision.Revision);
        }

        // The one heartbeat answer that ends a run: this name is already the
        // live runner somewhere else, so nothing here is claimed.
        if (beat.Refusal is { Length: > 0 } refusal) throw new HatchException($"hatch: {refusal}");

        // Answered, so the server has the bounds this start was typed with.
        if (beat.Instruction is not null) tally.Fresh = false;

        // The row this loop beats, kept so the way out can end it. Never from a
        // `--once` beat, which may have joined a loop's session that is not its own.
        if (!once && beat.Instruction?.SessionId is { } sessionId) _sessionId = sessionId;

        // `--once` says hello and reads nothing back. There is no second pass
        // to apply an instruction to, and a single increment that acknowledged
        // a `stopping` it could not act on would be a lie on the row.
        return once ? null : beat.Instruction;
    }

    /// <summary>
    /// Pulls each id in <paramref name="hold"/> the adapter does not list and
    /// no failure is holding back, in the board's order, one at a time. The
    /// runner's line reads <c>pulling &lt;id&gt;</c> and every <paramref name="interval"/>
    /// seconds the loop beats again with <c>pulling</c> set until that pull
    /// ends. A failed pull is held against the id for an hour and the next id
    /// is tried. Answers false where the loop was stopped while it pulled.
    /// </summary>
    /// <remarks>
    /// Only the loop pulls, between increments - a session never does.
    /// After any attempt one last beat clears <c>pulling</c>, and where
    /// something was pulled the adapter's list is read again first so that beat
    /// advertises it.
    /// </remarks>
    private async Task<bool> PullHeldAsync(
        IReadOnlyList<string> hold, Chatter line, string? under, bool mine, Tally tally, bool once, int interval,
        CancellationToken ct)
    {
        var wanted = hold
            .Where(id => !runtime.Adapter.Models.Contains(id, StringComparer.Ordinal)
                && !tally.PullBlocked(id, runtime.Clock.GetUtcNow()))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (wanted.Count == 0) return true;

        var pulled = false;
        try
        {
            foreach (var id in wanted)
            {
                line.Line = $"pulling {id}";
                runtime.Say.Line("");
                runtime.Say.Line($"hatch: pulling {id} - the board asked this runner to hold it");

                var pull = runtime.Adapter.PullAsync(id, ct);
                while (true)
                {
                    await BeatAsync(line, under, mine, tally, once, ct, pulling: true);

                    using var between = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var next = Task.Delay(TimeSpan.FromSeconds(interval), runtime.Clock, between.Token);
                    var first = await Task.WhenAny(pull, next);
                    await between.CancelAsync();
                    if (first == pull) break;
                }

                if (await pull is { } reason)
                {
                    tally.PullFailed(id, reason, runtime.Clock.GetUtcNow());
                    runtime.Say.Complain($"hatch: pulling {id} failed - {reason}; trying again in an hour");
                    continue;
                }

                tally.PullDone(id);
                pulled = true;
                runtime.Say.Line($"hatch: pulled {id}");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }

        if (pulled) runtime.Adapter.Refresh();
        line.Line = "";
        await BeatAsync(line, under, mine, tally, once, ct, pulling: false);
        return true;
    }

    /// <summary>
    /// <paramref name="said"/> behind the note of any model refused for not fitting
    /// and of any failed pull still waiting out its hour. The note leads so that
    /// the server's cut of a long line
    /// takes the end of the line and not the reason.
    /// </summary>
    private string? WithPullNote(Tally tally, string? said)
    {
        var note = tally.SpilledNote() + tally.PullNote(runtime.Clock.GetUtcNow());
        return note.Length == 0 ? said : said is { Length: > 0 } ? note + said : note.TrimEnd(';', ' ');
    }

    /// <summary>
    /// Asks the adapter whether <paramref name="ran"/> spilled off the
    /// accelerator, and where it did adds it to this runner's own refused
    /// models, merged with the list the loop holds. Never edits the board's
    /// entry for the model: that stays a person's. A model that fit, is no
    /// longer loaded, or that the server did not answer for writes nothing.
    /// </summary>
    /// <remarks>
    /// A write that fails is said and does not fail the pass: the next
    /// session's check asks again. A runner whose key has no name has no row to
    /// write.
    /// </remarks>
    private async Task RefuseSpilledAsync(string? ran, Tally tally, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(runtime.RunnerName)) return;

        var id = await runtime.Adapter.SpilledAsync(ran, ct);
        if (id is null || RunnerModels.Refuses(runtime.Board.Refused, id)) return;

        IReadOnlyList<string> merged = [.. runtime.Board.Refused, id];
        try
        {
            var written = await runtime.Board.WriteRefusedModelsAsync(runtime.RunnerName, merged, ct);
            runtime.Board.Refused = written?.RefusedModels ?? merged;
        }
        catch (HatchException e)
        {
            runtime.Say.Complain($"hatch: {id} did not fit on the accelerator, and refusing it failed - {e.Message}");
            return;
        }

        tally.Spilled(id);
        runtime.Say.Complain($"hatch: {id} did not fit on the accelerator - refusing it from now on");
    }

    /// <summary>How often a fresh loop asks again while it waits out a session it found live.</summary>
    private static readonly TimeSpan HeldRetry = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A fresh loop was refused because the checkout's session is live. If that
    /// session was left by a loop that crashed, it goes quiet and the server
    /// marks it gone within <c>GoneInSeconds</c>; if it is a real second loop it
    /// beats again. So ask again every few seconds: a <c>LastSeenAt</c> that has
    /// moved is a loop beating, and is refused with the first sentence; a session
    /// that is gone lets the next beat through.
    /// </summary>
    private async Task<RunnerBeat> WaitOutHeldAsync(RunnerHeartbeatRequest request, RunnerBeat first, CancellationToken ct)
    {
        var held = first.Held!;
        var heardAgo = Math.Max(0, (int)(runtime.Clock.GetUtcNow() - held.LastSeenAt).TotalSeconds);
        runtime.Say.Line(
            $"hatch: {runtime.Where}'s last loop has not ended its session (heard {heardAgo}s ago) - " +
            $"waiting up to {held.GoneInSeconds}s for it to go quiet before starting");

        var give = runtime.Clock.GetUtcNow().AddSeconds(held.GoneInSeconds).Add(HeldRetry);
        while (true)
        {
            await Task.Delay(HeldRetry, runtime.Clock, ct);
            var again = await runtime.Runners().BeatAsync(request, ct);
            if (again.Held is not { } now) return again;

            // It beat while we watched: a live loop, not a dead one's leftovers.
            if (now.LastSeenAt > held.LastSeenAt || runtime.Clock.GetUtcNow() >= give) return again;
        }
    }

    /// <summary>
    /// Ends this loop's own session on the server, on the way out of every exit
    /// but a hand-over to a restarted incarnation - which joins the same session
    /// and must find it live. Its own budget, since on Ctrl-C the loop's token is
    /// already cancelled; a session that could not be ended is marked gone by
    /// the server after it has been quiet long enough, as it always was.
    /// </summary>
    private async Task EndSessionAsync()
    {
        if (_sessionId is not { } id) return;
        _sessionId = null;
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10), runtime.Clock);
        await runtime.Runners().EndAsync(id, budget.Token);
    }

    /// <summary>
    /// One last beat when the loop's own bounds end the night, saying why. The
    /// row's <i>Last said</i> is otherwise the last line from before the stop.
    /// Every other exit (<c>--once</c>, the board's stop, a restart, an
    /// interrupt) is either already known to the board or has nothing to say,
    /// and the answer is moot either way.
    /// </summary>
    private async Task SayStoppedAsync(
        Chatter line, string? under, bool mine, Tally tally, bool once, CancellationToken ct)
    {
        if (once || ct.IsCancellationRequested || tally.StopWhy is not { Length: > 0 } why) return;
        line.Line = $"Stopped: {why}";
        await BeatAsync(line, under, mine, tally, once, ct);
    }

    /// <summary>
    /// The board's bounds, folded into this loop's - and its scope, which is
    /// the one that comes back rather than being set. Answers the epic to stay
    /// inside, or null for the whole board.
    /// </summary>
    /// <remarks>
    /// Wholesale, including the absences: the row holds this process's flags
    /// from its fresh beat, or a person's edit, so a field that is empty on it
    /// is a field somebody cleared - the token bounds included, so a Hatch too
    /// old to answer them clears a loop's <c>--max-tokens</c>, as it does the
    /// others. Reading an absence as "leave the flag alone" would
    /// make a cap impossible to take off from the page that set it. An empty
    /// token bound now arrives as the site default where there is one, so what
    /// folds in is the effective cap and not only the row's own. The tags
    /// are the exception in one respect: a null list is an older Hatch that
    /// does not answer with them, so it leaves the loop's own alone, where a
    /// null bound means cleared. The refused models follow the tags' own
    /// rule - a null list leaves <see cref="Board.Refused"/> alone, and a
    /// changed one is held and said once, the board's own list never
    /// subtracted from <c>model=</c> since the board folds it. Dangerous and
    /// the project list are never read back at all - only the tags, the
    /// refused models and the six bounds (<c>--under</c>, <c>--max-runs</c>,
    /// <c>--max-spend</c>, <c>--max-tokens</c>, <c>--max-tokens-per-hour</c>,
    /// <c>--until</c>) are.
    /// </remarks>
    private string? Fold(RunnerInstructionDto told, Tally tally, string? under)
    {
        var scope = told.Under is { Length: > 0 } named ? named : null;

        // Said out loud, because the sentence that ends a night names a flag -
        // "--max-runs 3 reached" - and a terminal that had never seen anybody
        // type one would be a run that stopped for no reason it could show.
        // Nothing is said on the ordinary beat, where what comes back is what
        // this process started with.
        var moved = new List<string>();
        if (scope != under) moved.Add($"--under {scope ?? "off"}");
        if (told.MaxRuns != tally.MaxRuns) moved.Add($"--max-runs {told.MaxRuns?.ToString(CultureInfo.InvariantCulture) ?? "off"}");
        if (told.MaxSpend != tally.MaxSpend) moved.Add($"--max-spend {told.MaxSpend?.ToString(CultureInfo.InvariantCulture) ?? "off"}");
        if (told.MaxTokens != tally.MaxTokens) moved.Add($"--max-tokens {(told.MaxTokens is { } t ? Format.Compact(t) : "off")}");
        if (told.MaxTokensPerHour != tally.MaxTokensPerHour) moved.Add($"--max-tokens-per-hour {(told.MaxTokensPerHour is { } h ? Format.Compact(h) : "off")}");
        if (told.UntilAt != tally.UntilAt) moved.Add($"--until {told.UntilAt?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "off"}");
        if (told.Tags is { } tags && !tags.SequenceEqual(runtime.Board.Tags))
        {
            moved.Add($"--tag {(tags.Count > 0 ? string.Join(",", tags) : "off")}");
            runtime.Board.Tags = tags;
        }

        if (told.RefusedModels is { } refused && !refused.SequenceEqual(runtime.Board.Refused))
        {
            moved.Add($"refuses {(refused.Count > 0 ? string.Join(",", refused) : "none")}");
            runtime.Board.Refused = refused;
        }

        if (moved.Count > 0) runtime.Say.Line($"hatch: the board set {string.Join(", ", moved)}");

        tally.MaxRuns = told.MaxRuns;
        tally.MaxSpend = told.MaxSpend;
        tally.MaxTokens = told.MaxTokens;
        tally.MaxTokensPerHour = told.MaxTokensPerHour;
        tally.UntilAt = told.UntilAt;

        // The hour as somebody would have typed it, because it is printed in
        // the sentence that ends the night and `--until 06:00` is what that
        // sentence has always named.
        tally.Until = told.UntilAt?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

        return scope;
    }

    /// <summary>Whatever the night will stop at, for the readout's runner row - null when nothing is set.</summary>
    private static string? Bound(Tally tally)
    {
        var parts = new List<string>();
        if (tally.MaxRuns is { } runs) parts.Add($"--max-runs {runs.ToString(CultureInfo.InvariantCulture)}");
        if (tally.MaxSpend is { } spend) parts.Add($"--max-spend {spend.ToString(CultureInfo.InvariantCulture)}");
        if (tally.MaxTokens is { } tokens) parts.Add($"--max-tokens {Format.Compact(tokens)}");
        if (tally.MaxTokensPerHour is { } perHour) parts.Add($"--max-tokens-per-hour {Format.Compact(perHour)}");
        if (tally.UntilAt is not null) parts.Add($"--until {tally.Until}");

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private async Task<Pass> PassAsync(
        string? under, bool quiet, bool mine, Tally tally,
        SaidOnce idle, SaidOnce busy, Printed printed, int interval, bool once, bool abortMerge, Restarts restart, Chatter line,
        CancellationToken ct, string? orderedKey = null)
    {
        // Hoisted so the catch below - which has to cover picking, claiming,
        // preparing the tree, the session, judging it and tidying up, in one
        // net - can say which ticket failed and put its tree back, however far
        // this pass got before it did.
        Claim? claim = null;
        WorkDto? work = null;
        Checkouts.Choice? chosen = null;
        Lifecycle? lifecycle = null;
        Increment? increment = null;
        var entered = false;

        // Set when this pass folded past a row that outranked the ticket it
        // spawned - the one thing worth leaving on the row untouched by this
        // same pass's own outcome, so the next beat still names it rather than
        // the routine "did it move" sentence that would otherwise clobber it.
        string? foldedAbove = null;

        // What the release in the `finally` below says about how this pass
        // went - set on the increment's own report when one ran to a verdict,
        // or to dropped when the runner itself fell over. Left null on every
        // other way out: a claim that was never spent on a finished increment
        // has nothing to say about the ticket.
        string? releaseOutcome = null;

        // The report's own reason, carried alongside the outcome above - set
        // only for a quiet stop, dropped or flagged alike.
        string? releaseReason = null;

        // The session the outcome above was reached in, so the work-log row
        // the release stamps is the one for this session.
        string? releaseSessionId = null;

        // The runner failure the increment ended on, carried alongside the
        // outcome above so the board writes it on the release. Null for a pass
        // that ended on nothing of the runner's.
        ReleaseFailure? releaseFailure = null;

        try
        {
            // A person's order names the ticket, so the walk over the queue -
            // and the --under and --mine it applies - is not made at all.
            var picked = orderedKey is { Length: > 0 } ordered
                ? await runtime.Picker().NamedAsync(ordered, ct, runtime.Heartbeat)
                : await runtime.Picker().PickAsync(under, runtime.OffsetMinutes, ct, runtime.Heartbeat, mine);
            var now = runtime.Clock.GetUtcNow();

            // A clone this walk could not make - recorded exactly as a failed spawn
            // would be, so three of them in a row end the night the same way three
            // broken increments do. Declared on the next read either way: the
            // checkouts a clone attempt grew survive past a candidate it gave up on.
            foreach (var failed in picked.CloneFailures ?? []) tally.Record(failed);
            if (picked.Checkouts is { } grown) runtime = runtime with { Checkouts = grown };

            switch (picked.Outcome)
            {
                case Pick.Idle:
                    // An ordered ticket turned away: the order is already
                    // spent server-side, and the sentence is the whole answer.
                    if (picked.Declined is { } declined)
                    {
                        idle.Clear();
                        busy.Clear();
                        line.Line = declined;
                        runtime.Say.Line($"hatch: {declined}");
                        runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));
                        return Pass.Waited;
                    }

                    busy.Clear();
                    var saving = Digest.Saving(picked.Queue);
                    line.Line = saving ?? "nothing on the board is an agent's to move";
                    runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));
                    if (await SayQuietlyAsync(idle, now, interval, once,
                        digest: string.Join('\n', Digest.Of(picked.Queue)),
                        still: saving is null ? "hatch: still nothing an agent may move" : $"hatch: still {saving}",
                        inFull: () => runtime.Idle(mine).ReportAsync(under, picked.Queue, runtime.OffsetMinutes, ct)))
                        printed.At = runtime.Clock.GetUtcNow();
                    return Pass.Waited;

                case Pick.Busy:
                    idle.Clear();
                    line.Line = "every issue an agent could take is being worked elsewhere";
                    runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));
                    if (await SayQuietlyAsync(busy, now, interval, once,
                        digest: string.Join('\n', picked.Busy),
                        still: "hatch: every issue an agent could take is still being worked elsewhere",
                        inFull: () =>
                        {
                            runtime.Say.Lines(Picker.BusyReport(under, picked.Busy));
                            return Task.CompletedTask;
                        }))
                        printed.At = runtime.Clock.GetUtcNow();
                    return Pass.Waited;

                case Pick.Skipped:
                    idle.Clear();
                    line.Line = "every issue an agent could take is one this agent cannot take";
                    runtime.Readout.SetIdle(line.Line, now.AddSeconds(interval));
                    if (await SayQuietlyAsync(busy, now, interval, once,
                        digest: string.Join('\n', picked.Skipped!),
                        still: "hatch: every issue an agent could take is still one this agent cannot take",
                        inFull: () =>
                        {
                            runtime.Say.Lines(Picker.SkippedReport(picked.Skipped!));
                            return Task.CompletedTask;
                        }))
                        printed.At = runtime.Clock.GetUtcNow();
                    return Pass.Waited;

                case Pick.Unreadable:
                    // The client already said what went wrong, in a sentence. This
                    // says what is going to happen about it.
                    line.Line = "the board did not answer";
                    runtime.Say.Complain($"hatch: the board did not answer - asking again in {interval}s");
                    return Pass.Waited;

                case Pick.Refused:
                    // A 400 is the dispatcher saying this will never succeed as
                    // asked - today, a --mine pass whose key belongs to nobody.
                    // The same path "the workspace could not be reset" takes:
                    // nothing was spawned, so this ends the night without going
                    // through the three-failures tally.
                    line.Line = "the board refused this pass";
                    tally.StopWhy = picked.Refusal;
                    tally.Fatal = true;
                    return Pass.Fatal;

                case Pick.Hopped:
                    idle.Clear();
                    busy.Clear();
                    var hop = picked.Hopped!;
                    var hopLine = $"{hop.Key}  {hop.From} -> {hop.To}  {hop.Reason}";
                    line.Line = hopLine;
                    runtime.Say.Line($"hatch: {hopLine}");
                    return Pass.Hopped;
            }

            idle.Clear();
            busy.Clear();

            claim = picked.Claim!;
            work = picked.Work!;
            chosen = picked.Chosen!;

            // Where a takeover asked for now reaches it: the ticket is put down, not waited on. A press that
            // came between the board read and this take is answered here, since its watcher found no claim then.
            Volatile.Write(ref _passClaim, claim);
            PutDownForTakeover();

            // An increment is about to run, so what the pass walked past on the
            // way to it is context rather than noise.
            var foldedCount = picked.Queue.Count(q => q.Blocked is not null);
            if (foldedCount > 0)
            {
                runtime.Say.Line($"hatch:   folded past {foldedCount} issue(s) on the way here:");

                // The row that outranked the ticket about to be spawned is
                // named on its own line, not folded into a grouped count that
                // would hide which key it was.
                var spawnedProject = picked.Queue.FirstOrDefault(q => q.Issue.Key == work.Issue.Key)?.ProjectPriority;
                var above = Digest.Above(picked.Queue, work.Issue.Priority, spawnedProject);
                foreach (var row in above)
                {
                    var sentence = $"{row.Issue.Key}  {row.Blocked}";
                    runtime.Say.Line($"hatch:     {sentence}");
                    line.Line = sentence;
                    foldedAbove = sentence;
                }

                var aboveKeys = above.Select(a => a.Issue.Key).ToHashSet();
                var rest = picked.Queue.Where(q => q.Blocked is not null && !aboveKeys.Contains(q.Issue.Key)).ToList();
                if (Digest.Of(rest) is { Count: > 0 } digest)
                    runtime.Say.Lines(digest);
            }

            foreach (var held in picked.Busy)
                runtime.Say.Line($"hatch:   another runner had{held}");

            foreach (var s in picked.Skipped ?? []) runtime.Say.Line($"hatch:   skipped{s}");

            // Here rather than at the top of the pass, and the difference is
            // only ever visible on an idle board: a reset before the board is
            // read is a fetch every interval all night, against a remote that
            // has nothing to say to a loop with nothing to run. The guarantee is
            // the same either way, because it is about the spawn and not about
            // the pass.
            foreach (var (path, baseBranch) in chosen.Resets)
            {
                var ws = runtime.Workspace(path, baseBranch);
                var reset = ws.Prepare();

                // --abort-merge answers in advance the question a merge in the
                // way would otherwise stop the night to ask: clear it past what
                // the plain abort above already tried, and ask again. A refusal
                // leaves reset at Merging, so it falls into the same case below
                // as a tree that was never forced at all.
                if (reset == Reset.Merging && abortMerge)
                {
                    reset = MergeAbort.Clear(ws, path, () => ws.Prepare(), runtime.Say.Line, out var refusal, "--abort-merge");
                    if (refusal is { Length: > 0 }) runtime.Say.Complain(refusal);
                }
                else if (reset == Reset.Merging)
                {
                    // Nothing has already said "abort it in advance" - the
                    // banner, and up to 30 seconds on `a`, before the same
                    // refusal a tree that cannot be reset at all gets.
                    var (asked, complaint) = await MergeAbort.AskAsync(runtime, ws, path, () => ws.Prepare(), ct);
                    reset = asked;
                    if (complaint is { Length: > 0 }) runtime.Say.Complain(complaint);
                }

                switch (reset)
                {
                    case Reset.Never:
                    case Reset.Merging:
                        line.Line = "the workspace could not be reset";
                        // The one condition that ends a night without an
                        // increment having failed: a tree that cannot be made
                        // current is a tree every ticket would be built wrong
                        // on, and the loop has no way to make it right.
                        tally.StopWhy = $"the workspace could not be reset ({path})";
                        tally.Fatal = true;
                        return Pass.Fatal;

                    case Reset.Later:
                        // Nothing was spawned, nothing was spent, and the tree
                        // is where it was.
                        line.Line = "the workspace is not ready";
                        runtime.Say.Complain($"hatch: the workspace is not ready ({path}) - trying again in {interval}s");
                        return Pass.Waited;
                }
            }

            // The one place the change trigger can fire, because the new source
            // only exists on disk once the reset has pulled it. Inside the `try`
            // on purpose: the outer catch and the loop below both give the ticket
            // back on every other way out of a pass, so a restart holds no claim
            // and the next incarnation finds the ticket free.
            if (Changed(restart) is { Count: > 0 } changed)
            {
                SayChanged(changed, tally);
                return Pass.Restarting;
            }

            // After the change check, and that order is the point: the check
            // reads the loop's own source off the disk, and an issue's branch
            // that edits it would make the loop restart the moment it was
            // checked out. On the trunk, the check sees what the trunk has.
            lifecycle = new Lifecycle(runtime);

            // Which branch the work goes on, now that git has been fetched: the
            // server names the story's for a task that shares one, and a task
            // with a branch of its own, or whose story's has merged, is handed
            // back to its own.
            work = lifecycle.Settle(work, chosen);

            // A conflict is asked about again before anything is spawned, against
            // the refs the reset just fetched: the board's verdict was read
            // before the claim, and the trunk or the branch may have moved since.
            // The tree has not been moved onto the branch yet, so nothing needs
            // undoing if there is nothing to do.
            Rechecked? found = null;
            if (work.Kind == WorkKinds.Conflicts)
            {
                found = await lifecycle.RecheckAsync(work, chosen, ct);

                if (found.Conflicts.Count == 0)
                {
                    if (found.Unknown)
                    {
                        // The board's verdict is not contradicted by a runner
                        // that cannot read one, and a session should not be
                        // spent on a merge that may not exist.
                        line.Line = $"{work.Issue.Key} could not be checked against the trunk";
                        runtime.Say.Complain(
                            $"hatch: {work.Issue.Key} - its branch could not be checked against the trunk, so nothing was spawned - trying again in {interval}s");
                        return Pass.Waited;
                    }

                    var was = found.Trunk ?? Conflicts.Trunk(work.Issue);
                    line.Line = $"{work.Issue.Key} no longer conflicts with {was}";
                    runtime.Say.Line($"hatch: {work.Issue.Key} no longer conflicts with {was} - nothing to do");

                    // Straight on only if the board took the verdicts. One that was
                    // refused still calls the issue conflicted, and a pass that
                    // went straight back would find it again in a tight loop.
                    return found.Reported ? Pass.Cleared : Pass.Waited;
                }
            }

            // A failing build is read again for the same reason, and by the same
            // call `hatch work` makes: the tip may have moved and the build may
            // have gone green since the board was read. Nothing is spawned and no
            // increment is counted for a build there is nothing to fix in.
            BuildFound? built = null;
            if (work.Kind == WorkKinds.Build)
            {
                built = await lifecycle.RecheckBuildAsync(work, chosen, ct);

                if (built.StillFailing.Count == 0)
                {
                    if (built.Unknown)
                    {
                        line.Line = $"{work.Issue.Key} could not have its build read";
                        runtime.Say.Complain(
                            $"hatch: {work.Issue.Key} - its build could not be read, so nothing was spawned - trying again in {interval}s");
                        return Pass.Waited;
                    }

                    line.Line = $"{work.Issue.Key} {built.Nothing()}";
                    runtime.Say.Line($"hatch: {work.Issue.Key} {built.Nothing()} - nothing to do");
                    return built.Reported ? Pass.Cleared : Pass.Waited;
                }
            }

            // Asked of the checkout the session will run in, after the reset and
            // before its branch is prepared - the merge of the trunk into that
            // branch is a commit, and is the first thing a signer can stop.
            var signing = await runtime.CanSignAsync(chosen.Root, ct);

            // Asked of the same checkout, and it decides nothing: dispatch is the board's.
            // The board hears the answer on the next beat and on every read from here.
            await runtime.AskForgeAsync(chosen.Root, Runtime.CanonicalOf(chosen, work.Repositories), ct);
            if (signing.State != Signing.Works && !work.AllowsUnsignedCommits)
            {
                // A project that allows only signed commits is never given an
                // unsigned one, and a session that could not sign would have
                // nothing to do but stop at its first commit. Nothing is spawned
                // and nothing is counted as a run: the ticket goes back to the
                // board, free for a runner that can sign.
                var refused = await runtime.Increment().CannotSignAsync(work, signing, runtime.RunnerName, ct);
                tally.Refused(refused);
                releaseOutcome = refused.ReleaseOutcome;
                releaseFailure = refused.ReleaseFailure;
                line.Line = $"{refused.Key} needs a runner that can sign commits";

                // Asked again here: git may have been able to sign at the start
                // and not now. With no project this runner serves allowing an
                // unsigned commit, every ticket it is offered will be let go the
                // same way, so it stops and says why, holding no claim.
                if (await CannotSign.NoneAllowAsync(runtime.Board, runtime.Board.Projects, ct))
                {
                    tally.CannotSign = true;
                    tally.StopWhy = "git cannot sign and no project this runner serves allows unsigned commits";
                    return Pass.Fatal;
                }

                // Straight on to the next ticket only where the board took the
                // let-go: the one that comes back is then flagged, and waits. A
                // flag that could not be written would be offered again at once,
                // each time costing a claim, so that one waits for the interval.
                return refused.Flag is "let go" or "flagged" or "waiting on a question" ? Pass.Cleared : Pass.Waited;
            }

            if (signing.Fails) runtime.Unsigned.Set(signing.OldGit);
            var commitSigning = new CommitSigning(signing.State, work.AllowsUnsignedCommits, signing.OldGit);

            var entering = await lifecycle.EnterAsync(work, chosen, ct);
            if (entering.Asked)
            {
                // A checkout that did have one branch is on it: back to the
                // trunk, so the restart between increments builds from there.
                await lifecycle.LeaveAsync(work, chosen, ownsTicket: false, ct);
                line.Line = $"{work.Issue.Key} needs to be told which branch to use";
                return Pass.Asked;
            }

            // From here on the tree is on the issue's branch, and not the trunk
            // - so a failure past this point has to be told to put it back.
            entered = true;

            var since = await lifecycle.SinceAsync(work, chosen, ct);

            runtime.Say.Line("");

            // The playbook's, and no flag reaches this: `work --model` is one
            // operator's opinion about one increment, and a loop that carried it
            // across a night would be applying it to tickets nobody looked at.
            // What the loop does carry is the ticket's own model and effort,
            // which arrive folded into the playbook already.
            increment = runtime.Increment();

            // The keyboard's k cancels only this linked source, never the
            // pass's own ct - so lifecycle.LeaveAsync below, which keeps using
            // ct directly, survives a skip rather than being cancelled by it.
            using var skip = CancellationTokenSource.CreateLinkedTokenSource(ct);
            void OnSkip() => skip.Cancel();
            runtime.Controls.Skipped += OnSkip;

            IncrementReport report;
            try
            {
                report = await increment.RunAsync(
                    work, chosen.Root, work.Playbook?.Model ?? "", work.Playbook?.Effort ?? "",
                    quiet, claim, skip.Token, ct, chosen.AddDirs, chosen.Repositories, entering.Entries,
                    found is null ? null : new ConflictRun(found, judge => lifecycle.JudgeAsync(work, chosen, judge)),
                    built is null ? null : new BuildRun(built, judge => lifecycle.JudgeBuildAsync(work.Issue.Key, built, chosen, judge)),
                    work.Playbook?.IsCheck == true ? ct2 => lifecycle.TreeUnchangedAsync(chosen, entering.Entries, ct2) : (Func<CancellationToken, Task<bool>>?)null,
                    runnerName: runtime.RunnerName, incrementNumber: tally.Runs + 1, since: since, signing: commitSigning);
            }
            finally
            {
                runtime.Controls.Skipped -= OnSkip;
            }

            tally.Record(report);

            // Before the lease is let go and before anything else asks the
            // server to load: the model is still resident now, and Ollama only
            // keeps it for minutes.
            await RefuseSpilledAsync(work.Model ?? work.Playbook?.Model, tally, ct);

            releaseOutcome = report.ReleaseOutcome;
            releaseReason = report.ReleaseReason;
            releaseSessionId = report.SessionId;
            releaseFailure = report.ReleaseFailure;

            // A fresh clock read, not the `now` taken before the session ran:
            // the narrowing's own "until" is read against when it actually
            // takes effect.
            if (report.Unservable && report.UnservableModel is { Length: > 0 } unservableModel
                && runtime.Narrowing.Narrow(unservableModel, report.UnservableUntil, runtime.Clock.GetUtcNow()))
                SayNarrowed(unservableModel, report.UnservableUntil);

            try
            {
                // Before the lease is let go, because the ticket is still this
                // runner's to write on: what the session left is said there, and
                // the pull request's branch is brought up to date. A lease that
                // went gets the trees back on the trunk and nothing written.
                var limit = report.UsageLimitResetAt is { } resetAt
                    ? new UsageLimitInfo(resetAt, report.UsageLimitResetKnown, report.SessionId, report.UsageLimitPassed)
                    : null;
                var preempted = report.Preempted
                    ? new PreemptionInfo(report.PreemptedKey!, report.PreemptedTitle!, report.SessionId)
                    : null;
                var hardLimit = report.HardLimited
                    ? new HardLimitInfo(report.HardLimitedAtTokens!.Value, report.HardLimitedAtRequests, report.SessionId)
                    : null;
                var modelRefusal = report.Unservable
                    ? new ModelRefusalInfo(report.UnservableModel!, report.UnservableUntil, report.SessionId)
                    : null;
                var left = await lifecycle.LeaveAsync(
                    work, chosen, ownsTicket: !report.LostLease, ct, limit, preempted, hardLimit, modelRefusal,
                    entering.Entries, commitSigning);

                // The session was killed before it could file anything itself -
                // the filing above is the runner's, done after RunAsync already
                // returned - so the report's own Filed list, read by Outcome in
                // the finally block below, only sees it if it is spliced in here.
                if (hardLimit is not null && left.FiledKey is { } filedKey) report.Filed = [.. report.Filed, filedKey];

                // A pull request this increment left written and waiting is the
                // forge failing this runner. Only one this runner wrote since the
                // session began: the board's clock and this one can differ, so
                // the runner's name is what keeps an old waiting pull request,
                // from a past increment or another runner, from being named again.
                releaseFailure ??= Lifecycle.ForgeFailure(left.Waiting, runtime.RunnerName, now);

                // The release links this ticket to the runner's open install row,
                // and only a beat opens one, so it is sent before the release.
                if (releaseFailure?.Kind == RunnerFailureKinds.Install)
                {
                    try
                    {
                        await BeatAsync(line, under, mine, tally, once, ct);
                    }
                    catch (HatchException e)
                    {
                        runtime.Say.Complain(e.Message);
                    }
                }

                // Something happened - the ticket moved into review, or a
                // conflict resolved, or a build fix pushed, on a branch judged
                // by origin rather than the column - and nobody can find a
                // pull request for it. Never also a stall: the two guards'
                // conditions are mutually exclusive by construction.
                var trunkLanding = work.Landing == Landings.Trunk;
                if ((report.Moved || report.Resolved || report.FixPushed)
                    && report.EndedInReview
                    && (trunkLanding ? !left.HasLanding : left.BranchOnOrigin && !left.HasPullRequest && !left.HasWaitingPullRequest))
                {
                    releaseOutcome = await Unpublished.RefuseAsync(
                        runtime.Board, runtime.Say, report, entering.Entries, work.LetGo, trunkLanding, runtime.Adapter, ct);
                }
            }
            finally
            {
                // Every opening banner has a closing one - in a finally, so a
                // Ctrl-C that lands while the tree is being left still gets one
                // rather than the loop unwinding past it.
                runtime.Say.Lines(Banner.Closing(report, Readout.OneLine(runtime.Readout.Snapshot().UsageWindows)));
            }

            // A conflict that was resolved did not move the ticket, and did not
            // fail to: it stays in review, which is where it belongs.
            var said = report.Moved ? $"{report.Key} moved, {report.Outcome}"
                : report.Resolved || report.FixPushed ? $"{report.Key} {report.Outcome}"
                : report.Filed.Count > 0 || report.Split ? $"{report.Key} {report.Outcome}"
                : $"{report.Key} did not move - {report.Outcome}";

            runtime.Say.Line("");
            runtime.Say.Line($"hatch: {said}  ({tally.Runs} increment(s), ${Format.Money(tally.Spent)}{tally.UnpricedSuffix}{tally.TokensSuffix})");

            // What the next heartbeat carries. In-increment chatter rides the
            // claim, so what this row wants is what happened to the last one -
            // unless this same pass folded past a row that outranked it, which
            // stays on the row rather than being clobbered by the routine verdict.
            line.Line = foldedAbove ?? said;

            return Pass.Worked;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // One failed increment, not the end of the night - whatever stage
            // this pass was in when it fell over: picking, claiming, preparing
            // the tree, the session itself, judging it, or tidying up after.
            var key = e is PickFailedException pf ? pf.Key : work?.Issue.Key;
            var cause = e is PickFailedException { InnerException: { } inner } ? inner : e;
            var why = $"{cause.GetType().Name}: {cause.Message}";

            runtime.Say.Complain(key is { Length: > 0 }
                ? $"hatch: {key} - the runner failed, and is letting it go - {why}"
                : $"hatch: the runner failed, before a ticket was settled on - {why}");

            // Back on the trunk only if it was ever moved off it - a failure
            // during picking or preparing the tree never left the trunk.
            if (entered) await lifecycle!.LeaveAsync(work!, chosen!, ownsTicket: false, CancellationToken.None);

            if (key is { Length: > 0 })
                await LetGo.CommentAsync(runtime.Board, runtime.Say, runtime.Adapter, key, why, increment?.SessionId, CancellationToken.None);

            // The runner fell over rather than the increment running to a
            // verdict, so the claim (where one was ever held) goes back the
            // same way any other stall does.
            releaseOutcome = ClaimOutcomes.Dropped;
            releaseReason = ClaimLostReasons.Error;
            releaseSessionId = increment?.SessionId;
            releaseFailure = null;

            tally.Record(new IncrementReport
            {
                Key = key ?? "?",
                From = work?.FromStatus.Name ?? "?",
                To = work?.ToStatus?.Name ?? "?",
                Ended = work?.FromStatus.Name ?? "?",
                ExitCode = 1,
                Flag = why,
            });

            return Pass.Worked;
        }
        finally
        {
            // The next increment starts without the override: it is asked about
            // its own checkout, and a key unlocked in between is signing again.
            runtime.Unsigned.Clear();

            Volatile.Write(ref _passClaim, null);

            // The lease covers the bookkeeping too, and this is the door every
            // path out of a pass goes through.
            if (claim is not null) await claim.ReleaseAsync(releaseOutcome, releaseReason, releaseSessionId, releaseFailure);
        }
    }

    /// <summary>
    /// What of the loop's own source is not what it was when this incarnation
    /// started. Empty when nothing changed, and when restarts are off - the
    /// print is not even read then.
    /// </summary>
    private IReadOnlyList<string> Changed(Restarts restart) =>
        !restart.On ? [] :
        restart.SetRestarting ? ["(another runner in this set is restarting)"] :
        !restart.Source ? [] :
        runtime.Self().Take().ChangedFrom(restart.Baseline);

    /// <summary>
    /// Which trigger fired and what it saw - because a terminal at three in the
    /// morning that goes quiet and comes back reads as a crash unless something
    /// says otherwise.
    /// </summary>
    private void SayChanged(IReadOnlyList<string> changed, Tally tally)
    {
        var named = string.Join(", ", changed.Take(NamedPaths));
        if (changed.Count > NamedPaths) named += $", and {changed.Count - NamedPaths} more";

        runtime.Say.Line("");
        runtime.Say.Line("hatch: the loop's own source changed on the trunk - restarting as the new version");
        runtime.Say.Line($"hatch:   {named}");
        runtime.Say.Line($"hatch:   {tally.SoFar()}");
    }

    /// <summary>
    /// Said once, the moment <see cref="ModelNarrowing.Narrow"/> actually
    /// changes something - never again for the same model until the narrowing
    /// itself changes. Shared with a spent weekly window's own narrowing, not
    /// only an unservable increment's.
    /// </summary>
    private void SayNarrowed(string model, DateTimeOffset? until) =>
        runtime.Say.Line(until is { } at
            ? $"hatch: {model} is off this runner's list until {UsageLimit.Clock(at, known: true, runtime.Clock)}"
            : $"hatch: {model} is off this runner's list for the rest of this run");

    private async Task<bool> SayQuietlyAsync(
        SaidOnce paced, DateTimeOffset now, int interval, bool once,
        string digest, string still, Func<Task> inFull)
    {
        var first = !paced.Running;

        if (paced.InFull(digest, now))
        {
            await inFull();

            // What the loop is going to do about it, said once. A reprint later
            // is a report about the board having changed, not a fresh
            // explanation of the interval.
            if (first && !once) runtime.Say.Line($"hatch: waiting, and asking again every {interval}s");
            return true;
        }

        if (paced.Again(now, StillNothing))
        {
            runtime.Say.Line($"{still}, {Format.Duration((long)paced.For(now).TotalSeconds)} now");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Called the moment execution resumes after a nap - nothing can print
    /// during the nap itself, so this is what surfaces a stall as soon as the
    /// loop wakes, rather than leaving it to whatever prints next.
    /// </summary>
    private void Watchdog(Printed printed)
    {
        var now = runtime.Clock.GetUtcNow();
        var quiet = now - printed.At;
        if (quiet <= StillNothing + StillNothing) return;

        runtime.Say.Line($"hatch: still waiting - nothing printed in {Format.Duration((long)quiet.TotalSeconds)}");
        printed.At = now;
    }

    /// <summary>
    /// Waiting, in slices, so that a stop file dropped during a wait is noticed
    /// then rather than an interval later, and an <c>--until</c> at three in the
    /// morning lands at three in the morning however long the interval is.
    /// </summary>
    private async Task<bool> NapAsync(
        int seconds, Tally tally, CancellationToken ct, Func<bool>? wake = null, bool checkNow = false,
        Func<CancellationToken, Task>? idle = null)
    {
        // The keyboard's n cancels only this linked source, never ct - so a
        // stop is still told apart from a wake below. Only the idle nap opts
        // in: a pause is left by p alone, and an exhausted runner has nothing
        // to gain from asking again early.
        // A change in the takeover wakes it too, and the one that came between the top of the turn and here.
        using var woken = CancellationTokenSource.CreateLinkedTokenSource(ct, Volatile.Read(ref _takeoverMoved).Token);
        if (Conversations.Mark(Volatile.Read(ref _takeover)) != _takeoverSeenAtTop) return !ct.IsCancellationRequested;
        void OnCheck()
        {
            // Press raises this after its lock is released, so the nap may have
            // ended and disposed the source in between - nothing left to wake.
            try { woken.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        if (checkNow)
        {
            runtime.Controls.CheckNow += OnCheck;
            runtime.Controls.SetNapping(true);
        }

        try
        {
            var left = seconds;
            while (left > 0)
            {
                var slice = Math.Min(5, left);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(slice), runtime.Clock, woken.Token);
                }
                catch (OperationCanceledException)
                {
                    // Woken by n rather than stopped: go around again, the same
                    // answer a finished nap gives.
                    return !ct.IsCancellationRequested;
                }

                left -= slice;
                if (tally.ShouldStop()) return false;

                if (idle is not null) await idle(ct);

                // Finished waiting, go around again - the same answer an ordinary
                // completed nap gives, which is what lets the loop re-evaluate
                // everything from the top rather than only the one condition that
                // just cleared.
                if (wake?.Invoke() == true) return true;
            }

            return true;
        }
        finally
        {
            if (checkNow)
            {
                runtime.Controls.CheckNow -= OnCheck;
                runtime.Controls.SetNapping(false);
            }
        }
    }

    /// <summary>
    /// <c>HH:MM</c> today, or tomorrow if that hour has already gone by -
    /// somebody who says <c>--until 06:00</c> at eleven at night means the
    /// morning, and a loop that read it as "seventeen hours ago" would stop
    /// before it started.
    /// </summary>
    internal static DateTimeOffset? AtClock(string hhmm, DateTimeOffset now)
    {
        if (!TimeOnly.TryParseExact(hhmm, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var hour))
            return null;

        var at = new DateTimeOffset(now.Date.Add(hour.ToTimeSpan()), now.Offset);
        return at > now ? at : at.AddDays(1);
    }
}
