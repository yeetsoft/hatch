namespace Hatch.Cli;

/// <summary>What the readout's first two rows say about the increment in progress, or null between them.</summary>
public sealed record IncrementSnapshot(
    string Key, string Title, string What, string? IssueUrl,
    DateTimeOffset StartedAt, long TokensSoFar, DateTimeOffset LastActivityAt, string? LastTool,
    long? BudgetTokens = null);

/// <summary>What the readout says between increments, or null while one is running.</summary>
public sealed record IdleSnapshot(string Line, DateTimeOffset? NextLookAt);

/// <summary>
/// One usage window - the session's own, the weekly one, or a model-scoped
/// weekly one where the source reports one.
/// </summary>
/// <param name="Window">
/// <c>session</c>, <c>weekly</c> or <c>weeklyModel</c> - Hatch's own
/// vocabulary, so the heartbeat hands the server a key rather than a label to
/// parse back.
/// </param>
public sealed record UsageWindow(string Window, string Label, double Utilization, DateTimeOffset? ResetsAt);

/// <summary>The wire shape of the windows, for the runner heartbeat and the claim heartbeat alike.</summary>
public static class UsageWindowExtensions
{
    public static List<RunnerUsageWindowDto> ToDtos(this IReadOnlyList<UsageWindow> windows) =>
        windows
            .Select(w => new RunnerUsageWindowDto(
                w.Window, w.Label, (int)Math.Round(w.Utilization * 100), w.ResetsAt))
            .ToList();
}

/// <summary>Whose runner this is, and how its night is going.</summary>
public sealed record RunnerSnapshot(
    string RunnerName, string? ForName, int NightRuns, TimeSpan NightElapsed, decimal NightSpent, string? Bound, int NightUnpriced = 0,
    string? Waiting = null)
{
    public static readonly RunnerSnapshot Empty = new("", null, 0, TimeSpan.Zero, 0m, null);
}

/// <summary>Everything the readout draws, at one instant.</summary>
public sealed record ReadoutSnapshot(
    IncrementSnapshot? Increment, IdleSnapshot? Idle, RunnerSnapshot Runner,
    IReadOnlyList<UsageWindow> UsageWindows, DateTimeOffset? UsageReadAt, ControlsSnapshot Controls,
    string? UsageSource = null, string? UsageProbeOff = null);

/// <summary>
/// The one object a live increment and the idle loop between them both write
/// to, and the one the terminal's clock reads from on its own - so the footer
/// never has to ask which of the two states the loop is currently in.
/// </summary>
/// <remarks>
/// Always constructed, whether or not anything is watching it: writing a few
/// fields under a lock on every rendered line costs nothing worth branching
/// around, and a <see cref="Readout"/> that had to ask "is anyone drawing me"
/// would be a second source of truth about that question.
/// </remarks>
public sealed class ReadoutState
{
    private readonly Lock _gate = new();
    private IncrementSnapshot? _increment;
    private IdleSnapshot? _idle;
    private RunnerSnapshot _runner = RunnerSnapshot.Empty;
    private IReadOnlyList<UsageWindow> _usage = [];
    private DateTimeOffset? _usageReadAt;
    private string? _usageSource;
    private string? _usageProbeOff;
    private IReadOnlySet<string>? _drives;
    private DateTimeOffset _drivesAt;
    private TimeSpan _driveBound = DefaultDriveBound;
    private TaskCompletionSource _projectNamed = NewNamed();
    private readonly TimeProvider _clock;

    private static TaskCompletionSource NewNamed() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// How long a list of driven projects is good for when the board has not said:
    /// the board's own default for how long a runner may go unheard from.
    /// </summary>
    public static readonly TimeSpan DefaultDriveBound = TimeSpan.FromSeconds(90);

    public ReadoutState(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    /// <summary>A session is about to be spawned. Clears whatever idle line was showing.</summary>
    public void BeginIncrement(string key, string title, string what, string? issueUrl, DateTimeOffset startedAt, long? budgetTokens = null)
    {
        lock (_gate)
        {
            _increment = new IncrementSnapshot(key, title, what, issueUrl, startedAt, 0, startedAt, null, budgetTokens);
            _idle = null;
        }
    }

    /// <summary>A line arrived. Read only while an increment is showing - a stray one after it ends is dropped.</summary>
    public void Activity(long tokensSoFar, DateTimeOffset at, string? lastTool)
    {
        lock (_gate)
        {
            if (_increment is not { } inc) return;
            _increment = inc with { TokensSoFar = tokensSoFar, LastActivityAt = at, LastTool = lastTool ?? inc.LastTool };
        }
    }

    /// <summary>The increment is over, whatever it came to. Nothing is left showing until the next one begins.</summary>
    public void EndIncrement()
    {
        lock (_gate) _increment = null;
    }

    /// <summary>Between increments: why, and when the loop looks again.</summary>
    public void SetIdle(string line, DateTimeOffset? nextLookAt)
    {
        lock (_gate) _idle = new IdleSnapshot(line, nextLookAt);
    }

    /// <summary>Whose runner this is and how its night is going, refreshed on every beat.</summary>
    public void SetRunner(RunnerSnapshot runner)
    {
        lock (_gate) _runner = runner;
    }

    /// <summary>
    /// The project keys this runner is elected to drive, refreshed on every real heartbeat
    /// and on the merge train's own ask. Dated: the list is good for the board's bound
    /// (see <see cref="SetDriveBound"/>) and no longer, so a loop the board has stopped
    /// hearing from stops driving rather than going on for as long as the process lives.
    /// </summary>
    public void SetDrives(IReadOnlyList<string> projectKeys)
    {
        TaskCompletionSource? named = null;
        lock (_gate)
        {
            var had = _drives is { Count: > 0 };
            _drives = projectKeys.ToHashSet(StringComparer.Ordinal);
            _drivesAt = _clock.GetUtcNow();
            if (!had && _drives.Count > 0)
            {
                named = _projectNamed;
                _projectNamed = NewNamed();
            }
        }

        // Outside the gate: the continuations run asynchronously, but nothing waiting should ever hold it.
        named?.TrySetResult();
    }

    /// <summary>
    /// Ends when the board next names a project for this runner where it had named none - a list going
    /// from null or empty to non-empty, and no other change. Read the task before the work it should
    /// interrupt, so a project named during that work is not lost: each naming completes the task that
    /// was current just before it, and later reads get a fresh one.
    /// </summary>
    public Task ProjectNamed
    {
        get { lock (_gate) return _projectNamed.Task; }
    }

    private readonly Dictionary<string, int> _restartPending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _restartConfirmed = new(StringComparer.Ordinal);

    /// <summary>
    /// The restarts the board has told this loop of, per project. An entry whose sequence is above what this
    /// loop last confirmed for its project is kept, the highest per project; a lower or equal one is a restart
    /// already heard. Null or empty changes nothing.
    /// </summary>
    public void Hear(IReadOnlyList<TrainRestartToldDto>? told)
    {
        if (told is not { Count: > 0 }) return;
        lock (_gate)
        {
            foreach (var restart in told)
            {
                if (_restartConfirmed.TryGetValue(restart.Project, out var confirmed) && restart.Sequence <= confirmed) continue;
                if (_restartPending.TryGetValue(restart.Project, out var pending) && restart.Sequence <= pending) continue;
                _restartPending[restart.Project] = restart.Sequence;
            }
        }
    }

    /// <summary>The restarts heard and not yet acted on. Clears them: each is taken once.</summary>
    public IReadOnlyList<TrainRestartToldDto> TakeRestarts()
    {
        lock (_gate)
        {
            var taken = _restartPending.Select(p => new TrainRestartToldDto(p.Key, p.Value)).ToList();
            _restartPending.Clear();
            return taken;
        }
    }

    /// <summary>
    /// Records a restart as confirmed to the board. Called only after the board took the call: a failed call
    /// leaves it unconfirmed, so the board tells it again and the loop forgets again, which is harmless.
    /// </summary>
    public void Heard(string project, int sequence)
    {
        lock (_gate)
        {
            if (!_restartConfirmed.TryGetValue(project, out var confirmed) || sequence > confirmed)
                _restartConfirmed[project] = sequence;
        }
    }

    /// <summary>The board's own bound on how long a runner may go unheard from; a non-positive one is ignored.</summary>
    public void SetDriveBound(TimeSpan bound)
    {
        if (bound <= TimeSpan.Zero) return;
        lock (_gate) _driveBound = bound;
    }

    /// <summary>How long a list of driven projects is good for.</summary>
    public TimeSpan DriveBound
    {
        get { lock (_gate) return _driveBound; }
    }

    private bool Aged => _clock.GetUtcNow() - _drivesAt > _driveBound;

    /// <summary>Whether this runner is elected to drive the merge train for a project, by a list not yet aged out.</summary>
    public bool Drives(string projectKey)
    {
        lock (_gate) return _drives?.Contains(projectKey) == true && !Aged;
    }

    /// <summary>
    /// Whether the board has told this runner it drives a project, and has not said so
    /// within the bound. Distinct from "told it drives nothing", which is never aged.
    /// </summary>
    public bool DrivesAgedOut
    {
        get { lock (_gate) return _drives is { Count: > 0 } && Aged; }
    }

    /// <summary>
    /// Whether a heartbeat has answered yet. False until the first
    /// <see cref="SetDrives"/>: "told it drives nothing" and "not told yet"
    /// both make <see cref="Drives"/> false, and only the first is worth a
    /// line in the terminal.
    /// </summary>
    public bool DrivesTold
    {
        get { lock (_gate) return _drives is not null; }
    }

    /// <summary>The project keys the last heartbeat told this runner it drives; empty before one has.</summary>
    public IReadOnlyCollection<string> DrivenProjects
    {
        get { lock (_gate) return _drives is null ? [] : [.. _drives]; }
    }

    /// <summary>
    /// The account's usage windows, refreshed while a session is running, and
    /// the instant they were read - <paramref name="source"/> is
    /// <c>"stream"</c> or <c>"probe"</c>, whichever read them.
    /// </summary>
    public void SetUsage(IReadOnlyList<UsageWindow> windows, DateTimeOffset readAt, string source)
    {
        lock (_gate)
        {
            _usage = windows;
            _usageReadAt = readAt;
            _usageSource = source;
        }
    }

    /// <summary>
    /// Whether probing has latched off for this CLI version, and the
    /// console's own sentence for why - null while it has not, settable
    /// independently of <see cref="SetUsage"/>, since a probe that discovers
    /// it is costly, or one that already is, never calls that at all.
    /// </summary>
    public void SetProbeOff(string? reason)
    {
        lock (_gate) _usageProbeOff = reason;
    }

    /// <summary>
    /// What a snapshot carries for <see cref="ReadoutSnapshot.Controls"/> where
    /// nothing has wired a live <see cref="Hatch.Cli.Controls"/> in - off, so a
    /// caller that never set one draws no legend rather than a stale one.
    /// </summary>
    public static readonly ControlsSnapshot NoControls = new(KeysOn: false, StopArmed: false, Paused: false, LongLegend: false, Confirming.None);

    public ReadoutSnapshot Snapshot(ControlsSnapshot? controls = null)
    {
        lock (_gate) return new ReadoutSnapshot(_increment, _idle, _runner, _usage, _usageReadAt, controls ?? NoControls, _usageSource, _usageProbeOff);
    }
}

/// <summary>
/// What the readout says, as of one instant - a pure function of a snapshot and
/// the clock, so the drawing terminal that calls it stays thin. See
/// <c>docs/hatch.md</c>, "The console".
/// </summary>
public static class Readout
{
    private const int BarWidth = 20;
    private const string Green = "\x1b[32m";
    private const string Yellow = "\x1b[33m";
    private const string Red = "\x1b[31m";
    private const string Reset = "\x1b[0m";

    /// <summary>How long a quiet increment reads as the warn colour, then the danger one.</summary>
    private static readonly TimeSpan Warn = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Danger = TimeSpan.FromMinutes(10);

    /// <summary>Every row, in the order the report asked for, each already clipped to <paramref name="width"/>.</summary>
    public static IReadOnlyList<string> Draw(ReadoutSnapshot snapshot, DateTimeOffset now, int width, bool color)
    {
        var rows = new List<string>();

        if (snapshot.Increment is { } inc)
        {
            rows.Add(Clip(IssueRow(inc), width));
            rows.Add(AliveRow(inc, now, width, color));
        }

        foreach (var window in snapshot.UsageWindows) rows.Add(Clip(UsageRow(window, now, color), width));

        rows.Add(Clip(RunnerRow(snapshot.Runner), width));

        if (snapshot.Idle is { } idle) rows.Add(Clip(IdleRow(idle, now), width));

        if (snapshot.Controls.KeysOn) rows.AddRange(LegendRows(snapshot.Controls, width, color));

        return rows;
    }

    private static string IssueRow(IncrementSnapshot inc)
    {
        var url = inc.IssueUrl is { Length: > 0 } u ? $"  {u}" : "";
        return $"{inc.Key}  {inc.Title}  {inc.What}{url}";
    }

    /// <summary>
    /// Whether the agent is alive: elapsed time, tokens, and how long it has
    /// been quiet - coloured, past the two thresholds the report asks for.
    /// Coloured after clipping, not before: the escape codes are zero-width and
    /// clipping the plain text first is what keeps a narrow terminal from ever
    /// cutting one in half.
    /// </summary>
    private static string AliveRow(IncrementSnapshot inc, DateTimeOffset now, int width, bool color)
    {
        var elapsed = Format.Duration((long)Math.Max(0, (now - inc.StartedAt).TotalSeconds));
        var tokens = inc.BudgetTokens is { } b
            ? $"{Format.Compact(inc.TokensSoFar)} / {Format.Compact(b)}"
            : Format.Compact(inc.TokensSoFar);
        var quietFor = now - inc.LastActivityAt;
        var quiet = "quiet " + Format.Duration((long)Math.Max(0, quietFor.TotalSeconds))
            + (inc.LastTool is { Length: > 0 } tool ? $" — {tool}" : "");

        var row = Clip($"{elapsed} elapsed, {tokens} tokens, {quiet}", width);
        if (!color || !row.Contains(quiet, StringComparison.Ordinal)) return row;

        var tone = quietFor >= Danger ? Red : quietFor >= Warn ? Yellow : null;
        return tone is null ? row : row.Replace(quiet, tone + quiet + Reset, StringComparison.Ordinal);
    }

    private static string UsageRow(UsageWindow window, DateTimeOffset now, bool color)
    {
        var filled = (int)Math.Round(Math.Clamp(window.Utilization, 0, 1) * BarWidth);
        var bar = new string('█', filled) + new string('░', BarWidth - filled);
        if (color)
        {
            var tone = window.Utilization >= 0.9 ? Red : window.Utilization >= 0.7 ? Yellow : Green;
            bar = tone + bar + Reset;
        }

        var pct = $"{Math.Round(window.Utilization * 100)}%";
        var resets = window.ResetsAt is { } at
            ? $"resets in {Format.Duration(Math.Max(0, (long)(at - now).TotalSeconds))}"
            : "no reset given";

        return $"{window.Label,-16} [{bar}] {pct,4}  {resets}";
    }

    private static string RunnerRow(RunnerSnapshot runner)
    {
        var who = runner.RunnerName.Length == 0 ? "" : runner.ForName is { Length: > 0 } f ? $"{runner.RunnerName} for {f}" : runner.RunnerName;
        var night = $"{runner.NightRuns} increment(s) in {Format.Duration((long)runner.NightElapsed.TotalSeconds)}, {Format.Spent(runner.NightSpent)} spent{(runner.NightUnpriced > 0 ? $", {runner.NightUnpriced} unpriced" : "")}";
        var bound = runner.Bound is { Length: > 0 } b ? $", stops at {b}" : "";
        if (runner.Waiting is { Length: > 0 } waiting) bound += $", waiting: {waiting}";
        return who.Length == 0 ? $"{night}{bound}" : $"{who} — {night}{bound}";
    }

    private static string IdleRow(IdleSnapshot idle, DateTimeOffset now)
    {
        var next = idle.NextLookAt is { } at
            ? $" — looking again in {Format.Duration(Math.Max(0, (long)(at - now).TotalSeconds))}"
            : "";
        return $"{idle.Line}{next}";
    }

    /// <summary>
    /// The legend row(s), drawn only when <see cref="ControlsSnapshot.KeysOn"/>
    /// is true - first match wins: a question outstanding, the armed warning,
    /// the paused line, the long legend (several rows, one per key), or the
    /// plain one-line legend. Coloured after clipping, the same as <see
    /// cref="AliveRow"/>'s quiet timer - but only the single-row cases, since
    /// nothing in the long legend is a warning.
    /// </summary>
    private static IReadOnlyList<string> LegendRows(ControlsSnapshot controls, int width, bool color)
    {
        string Row(string text) => Clip(text, width);
        string Warn(string text) => color ? Yellow + Row(text) + Reset : Row(text);

        if (controls.Confirming == Confirming.AbortMerge) return [Warn("a abort the merge")];
        if (controls.Confirming == Confirming.Cancel) return [Warn("cancel? y to confirm, any other key to go back")];
        if (controls.Confirming == Confirming.Skip) return [Warn("skip this increment? y to confirm, any other key to go back")];
        if (controls.StopArmed) return [Warn("stopping after this increment — s to undo")];
        if (controls.Paused) return [Warn("paused from the keyboard — p to resume")];

        if (controls.LongLegend)
            return
            [
                Row("n   check now, skips the wait"),
                Row("s   stop after this increment, undo with s"),
                Row("c   cancel, asks first"),
                Row("p   pause and resume"),
                Row("k   skip this increment, asks first"),
                Row("?   back to the short legend"),
            ];

        return [Row("n check now   s stop after this increment   c cancel   p pause   k skip this increment   ? more")];
    }

    private static string Clip(string text, int width) => width > 0 && text.Length > width ? text[..width] : text;

    /// <summary>
    /// The closing banner's usage line: one window per label, compact - or
    /// null where there is no reading, which a quiet run and one that ended
    /// before the CLI's first <c>rate_limit_event</c> both are.
    /// </summary>
    public static string? OneLine(IReadOnlyList<UsageWindow> windows) =>
        windows.Count == 0
            ? null
            : string.Join(", ", windows.Select(w => $"{w.Label} {Math.Round(w.Utilization * 100)}%"));
}
