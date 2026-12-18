using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hatch.Cli;

/// <summary>
/// What one run said about itself, out of the events it emitted.
/// </summary>
/// <remarks>
/// The shell carried these back through the pipe wearing a control character,
/// because every stage of a pipeline is a subshell and nothing set in one comes
/// back. Here they are simply an object the renderer writes to.
/// </remarks>
public sealed class RunFacts
{
    /// <summary>What <c>claude --resume</c> takes.</summary>
    public string? SessionId { get; set; }

    /// <summary>What it cost, out of the result event.</summary>
    public decimal? CostUsd { get; set; }

    /// <summary>The whole work log entry, or null on a run that ended before it could report.</summary>
    public WorkLogEntryRequest? Result { get; set; }

    /// <summary>
    /// The row a run that ended with no <see cref="Result"/> still gets, built
    /// from the tokens its stream counted along the way - see HA-3555. Null on
    /// a run that reported a result, on one that never counted a token, or on
    /// one the stream never attached a session id to. The runner posts this in
    /// <see cref="Result"/>'s place when <see cref="Result"/> is null.
    /// </summary>
    public WorkLogEntryRequest? Unfinished { get; set; }

    private bool _started;

    /// <summary>
    /// Whether the agent got as far as its first stream event - Claude's
    /// <c>init</c>, Codex's <c>thread.started</c>, Grok's first JSON line. A
    /// <see cref="Result"/> counts as well: a quiet run prints one result object
    /// and no <c>init</c>, and still ran. <see cref="LastAssistantText"/> does
    /// not, since quiet mode fills it from crash output.
    /// </summary>
    public bool Started
    {
        get => _started || Result is not null;
        set => _started = value;
    }

    /// <summary>The session's <c>release-note</c> block, lifted for the runner to post under its claim; null when it wrote none.</summary>
    public string? ReleaseNote { get; set; }

    /// <summary>The issue that block's fence line names, <c>```release-note AER-12</c>; null for a plain block, which is the session's own ticket's.</summary>
    public string? ReleaseNoteFor { get; set; }

    /// <summary>
    /// The result event's own <c>result</c> field, raw - what <see cref="UsageLimit"/>
    /// reads, because a limit's sentence is not always inside the work-log fence
    /// <see cref="Result"/> was parsed out of.
    /// </summary>
    public string? ResultText { get; set; }

    /// <summary>
    /// The last thing the assistant said, for a run that ended before a result
    /// event arrived at all - the one place a limit hit mid-stream shows up.
    /// </summary>
    public string? LastAssistantText { get; set; }

    /// <summary>The cumulative tokens the session had spent when its playbook's budget was crossed, read back from <see cref="SessionHooks.Clamp"/>.</summary>
    public long? ClampedAtTokens { get; set; }

    /// <summary>The requests the session had made when its playbook's budget was crossed.</summary>
    public int? ClampedAtRequests { get; set; }

    /// <summary>The cumulative tokens the session had spent when its hard limit was crossed, read back in <see cref="Increment.SpawnAsync"/>.</summary>
    public long? HardLimitedAtTokens { get; set; }

    /// <summary>The requests the session had made when its hard limit was crossed.</summary>
    public int? HardLimitedAtRequests { get; set; }

    /// <summary>
    /// How long the claim had gone without a word when the quiet watcher in
    /// <see cref="Increment.SpawnAsync"/> stopped the session - null for a run
    /// the watcher never had cause to stop.
    /// </summary>
    public TimeSpan? QuietStoppedAfter { get; set; }

    /// <summary>The quiet window the watcher was timing against, alongside <see cref="QuietStoppedAfter"/>.</summary>
    public TimeSpan? QuietLimit { get; set; }

    /// <summary>
    /// How long the claim had run from its take when the run-time watcher in
    /// <see cref="Increment.SpawnAsync"/> stopped the session - null for a run
    /// the watcher never had cause to stop.
    /// </summary>
    public TimeSpan? RunStoppedAfter { get; set; }

    /// <summary>The playbook's run limit the watcher was timing against, alongside <see cref="RunStoppedAfter"/>.</summary>
    public TimeSpan? RunLimit { get; set; }

    /// <summary>
    /// The latest <c>rate_limit_event</c>'s windows, out of the session's own
    /// stream - null on a run that never saw one, or a quiet run, where
    /// <see cref="Increment.SpawnAsync"/> never sets this. Read by the usage-limit
    /// correction in <see cref="Increment.SpawnAsync"/> to prefer the stream's own
    /// reset instant over the sentence's.
    /// </summary>
    public IReadOnlyList<UsageWindow>? Usage { get; set; }

    private (string? Title, string? Summary) _workLog;

    /// <summary>
    /// Looks for a <c>work-log</c> fence in one assistant message as it arrives, and
    /// keeps the latest one that names a title. A session that writes its fence and
    /// then makes one more call (a comment, a push) ends on whatever it says after,
    /// so the fence is read from every message and not only the last.
    /// </summary>
    internal void Scan(string said)
    {
        if (StreamRender.WorkLog(said) is { Title: not null } found) _workLog = found;
    }

    /// <summary>
    /// The work-log fence the session ended on: the final message's own when it
    /// has one, else the latest <see cref="Scan"/> found. The last fence wins, and
    /// a final message with none never erases an earlier one.
    /// </summary>
    internal (string? Title, string? Summary) WorkLogFrom(string finalText)
    {
        var last = StreamRender.WorkLog(finalText);
        return last.Title is null ? _workLog : last;
    }
}

/// <summary>
/// The CLI's <c>stream-json</c>, as lines somebody can read at a terminal.
/// </summary>
/// <remarks>
/// <para>Every event, rather than the CLI's own live rendering: this runs in
/// print mode, where there is no live rendering to have. What it draws is
/// deliberately thin - a tool call is one line naming the one field of it worth
/// a line of terminal, and a tool result is drawn only when it failed, because
/// a tool that worked is told by the next line happening at all.</para>
///
/// <para>An event that will not parse is skipped rather than fatal. The CLI is
/// entitled to say something on stdout that is not an event - a warning, an
/// update notice - and a log that ended on one would be a log lost for a line
/// nobody needed.</para>
/// </remarks>
public sealed partial class StreamRender : IAgentStreamReader
{
    private const int Width = 96;
    private const int ThinkingStep = 3_000;

    private readonly string _root;
    private readonly RunFacts _facts;
    private readonly Func<string, string> _resumeCommand;
    private readonly string? _spawnModel;

    /// <param name="resumeCommand">
    /// What <see cref="Resume"/> builds the join-back line from, given a
    /// session id - defaulting to today's literal so every existing caller
    /// keeps compiling unchanged. <see cref="ClaudeAdapter"/> is the first
    /// caller to thread its own through.
    /// </param>
    /// <param name="spawnModel">
    /// What the session was spawned with, read onto a message that names
    /// none of its own - see <see cref="ModelsSoFar"/>.
    /// </param>
    internal StreamRender(string root, RunFacts facts, Func<string, string>? resumeCommand = null, string? spawnModel = null)
    {
        _root = root;
        _facts = facts;
        _resumeCommand = resumeCommand ?? (id => $"claude --resume {id}");
        _spawnModel = spawnModel;
    }

    private long _thinking;
    private long _said;
    private readonly HashSet<string> _counted = [];
    private long _peakContext;
    private long _durationMsSoFar;
    private int _turnsSoFar;
    private readonly ReadsLedger _reads = new();
    private readonly OpenCalls _open = new();

    /// <summary>The tool call that has started and not returned, newest first - see <see cref="IAgentStreamReader.Open"/>.</summary>
    public OpenCall? Open => _open.Current;

    /// <summary>Whether the session is between turns - see <see cref="IAgentStreamReader.TurnEnded"/>.</summary>
    public bool TurnEnded { get; private set; }

    /// <summary>
    /// The four counts added up, over every assistant message seen so far in
    /// this session - the live version of the figure the work log eventually
    /// answers with, read by the readout while the session is still running.
    /// </summary>
    public long TokensSoFar { get; private set; }

    /// <summary>One request per distinct assistant message id seen so far.</summary>
    public int Requests => _counted.Count;

    private readonly Dictionary<string, (long Input, long Output, long CacheCreate, long CacheRead)> _byModel = [];

    /// <summary>
    /// The four counts added up so far, by model - see <see
    /// cref="IAgentStreamReader.ModelsSoFar"/>. A model with all four counts
    /// still at zero is left out, the row endpoint's own rule for <see
    /// cref="WorkLogEntryRequest.Models"/>.
    /// </summary>
    public IReadOnlyList<WorkLogModelUseDto> ModelsSoFar => _byModel
        .Where(kv => kv.Value is not (0, 0, 0, 0))
        .Select(kv => new WorkLogModelUseDto(kv.Key, kv.Value.Input, kv.Value.Output, kv.Value.CacheCreate, kv.Value.CacheRead, CostUsd: null))
        .ToList();

    /// <summary>
    /// The largest <c>input + cache creation + cache read</c> carried by any one
    /// message so far - output tokens excluded, since they do not weigh on the
    /// next turn's context the way the other three do.
    /// </summary>
    public long PeakContextTokens => _peakContext;

    /// <summary>What the session read, by path or endpoint, heaviest first - see <see cref="ReadsLedger"/>.</summary>
    public IReadOnlyList<WorkLogReadDto> Reads => _reads.Ranked();

    /// <summary>
    /// The account's usage windows, out of the session's own stream - the
    /// latest <c>rate_limit_event</c> seen, or empty before the first one
    /// arrives. See HA-124 and the decisions on HA-120: this is the account
    /// this runner's sessions actually spend, not Hatch's own battery.
    /// </summary>
    public IReadOnlyList<UsageWindow> Usage { get; private set; } = [];

    /// <summary>When <see cref="Usage"/> was last taken - this runner's own word for it, and the heartbeat's to carry unchanged.</summary>
    public DateTimeOffset? UsageReadAt { get; private set; }

    /// <summary>The lines one event turns into, in order. Empty for the events that draw nothing.</summary>
    public IEnumerable<string> Read(string raw)
    {
        var line = raw.TrimStart();
        if (!line.StartsWith('{')) return [];

        JsonElement e;
        try
        {
            e = JsonDocument.Parse(line).RootElement;
        }
        catch (JsonException)
        {
            return [];
        }

        var type = Text(e, "type");
        Track(type, e);
        return type switch
        {
            "system" when Text(e, "subtype") == "init" => Init(e),
            "system" when Text(e, "subtype") == "thinking_tokens" => Thinking(e),
            "assistant" => Assistant(e),
            "user" => Failures(e),
            "result" => Result(e),
            "rate_limit_event" => RateLimit(e),
            _ => [],
        };
    }

    /// <summary>
    /// Which tool calls are in flight. Eager, like <see cref="RateLimit"/>: the
    /// lines are lazy iterators, and a caller that never enumerates an event's
    /// lines must still see its calls open and close. A sub-agent's calls count
    /// as any other, and the call that spawned it stays open until its own result.
    /// </summary>
    private void Track(string? type, JsonElement e)
    {
        switch (type)
        {
            case "system" when Text(e, "subtype") == "init":
                _facts.Started = true;
                TurnEnded = false;
                break;

            case "assistant":
                foreach (var part in Content(e))
                    if (Text(part, "type") == "tool_use")
                        _open.Begin(Text(part, "id"), $"{Text(part, "name")}  {Summarise(part)}");
                break;

            case "user":
                foreach (var part in Content(e))
                    if (Text(part, "type") == "tool_result")
                        _open.End(Text(part, "tool_use_id"));
                break;

            case "result":
                _open.Clear();
                TurnEnded = true;
                break;
        }
    }

    /// <summary>
    /// Draws nothing - the account's usage is read by the readout and the
    /// closing banner, not printed into the transcript. Not an iterator, so
    /// <see cref="Usage"/> is current the moment this returns, whether or not
    /// the caller enumerates the (always empty) result.
    /// </summary>
    private IEnumerable<string> RateLimit(JsonElement e)
    {
        if (e.TryGetProperty("rate_limit_info", out var info) &&
            info.TryGetProperty("unifiedWindows", out var windows) && windows.ValueKind == JsonValueKind.Object)
        {
            Usage = windows.EnumerateObject()
                .Select(w => new UsageWindow(
                    Window(w.Name), Label(w.Name), Double(w.Value, "utilization") ?? 0, ResetsAt(w.Value)))
                .ToList();
            UsageReadAt = DateTimeOffset.UtcNow;
        }

        return [];
    }

    /// <summary>
    /// Hatch's own vocabulary for the window key, so the heartbeat hands the
    /// server a key rather than a label to parse back.
    /// </summary>
    private static string Window(string key) => key switch
    {
        "five_hour" => "session",
        "seven_day" => "weekly",
        _ => "weeklyModel",
    };

    /// <summary>
    /// The two windows the source is known to report, and the label for
    /// anything else it sends - a per-model weekly window, which arrives with
    /// no display name of its own. See the decisions on HA-120.
    /// </summary>
    private static string Label(string key) => key switch
    {
        "five_hour" => "Session",
        "seven_day" => "Weekly",
        _ => "Weekly (model)",
    };

    private static DateTimeOffset? ResetsAt(JsonElement e)
    {
        var seconds = Long(e, "resetsAt");
        return seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }

    private IEnumerable<string> Init(JsonElement e)
    {
        var id = Text(e, "session_id");
        if (id is null) yield break;

        _facts.SessionId = id;
        yield return $"hatch: session {id}";
        yield return Resume(id);
    }

    /// <summary>
    /// Thinking is the longest silence a run produces and the one most often
    /// mistaken for a hang. Reported every few thousand tokens: often enough to
    /// be a pulse, rarely enough not to become the transcript.
    /// </summary>
    private IEnumerable<string> Thinking(JsonElement e)
    {
        if (e.TryGetProperty("estimated_tokens", out var tokens) && tokens.TryGetInt64(out var estimated))
            _thinking = estimated;

        if (_thinking < _said + ThinkingStep) yield break;

        _said = _thinking;
        yield return $"  ✻ thinking… {_thinking / 1000}k tokens";
    }

    private IEnumerable<string> Assistant(JsonElement e)
    {
        Count(e);

        // A sub-agent's message carries its parent's tool use id; its fence is not the session's.
        var own = Text(e, "parent_tool_use_id") is null;

        foreach (var part in Content(e))
        {
            switch (Text(part, "type"))
            {
                case "tool_use":
                    Tally(part);
                    yield return $"  ⏺ {Text(part, "name")}  {Summarise(part)}";
                    break;

                case "text" when Flat(Text(part, "text") ?? "") is { Length: > 0 } text:
                    _facts.LastAssistantText = text;
                    if (own) _facts.Scan(Text(part, "text") ?? "");
                    yield return "";
                    foreach (var said in (Text(part, "text") ?? "").ReplaceLineEndings("\n").Split('\n'))
                        yield return said;
                    break;
            }
        }
    }

    /// <summary>
    /// One message's usage, added in once. The stream repeats a message's
    /// <c>usage</c> on every content block it carries - a message with a
    /// thinking block and two tool calls arrives with the same usage three
    /// times - so a message already counted, by its id, is skipped rather than
    /// summed again.
    /// </summary>
    private void Count(JsonElement e)
    {
        if (!e.TryGetProperty("message", out var message)) return;

        var id = Text(message, "id");
        if (id is null || !_counted.Add(id)) return;

        if (!message.TryGetProperty("usage", out var usage)) return;

        TokensSoFar += Long(usage, "input_tokens") + Long(usage, "output_tokens")
            + Long(usage, "cache_creation_input_tokens") + Long(usage, "cache_read_input_tokens");

        var context = Long(usage, "input_tokens") + Long(usage, "cache_creation_input_tokens")
            + Long(usage, "cache_read_input_tokens");
        if (context > _peakContext) _peakContext = context;

        var model = Text(message, "model") ?? _spawnModel ?? "";
        var (input, output, cacheCreate, cacheRead) = _byModel.GetValueOrDefault(model);
        _byModel[model] = (
            input + Long(usage, "input_tokens"),
            output + Long(usage, "output_tokens"),
            cacheCreate + Long(usage, "cache_creation_input_tokens"),
            cacheRead + Long(usage, "cache_read_input_tokens"));
    }

    /// <summary>
    /// Only failures. Echoing every tool result would bury the calls under their
    /// own output, and a call that worked is told by the next one happening.
    /// </summary>
    private IEnumerable<string> Failures(JsonElement e)
    {
        foreach (var part in Content(e))
        {
            if (Text(part, "type") != "tool_result") continue;
            if (!part.TryGetProperty("is_error", out var failed) || failed.ValueKind != JsonValueKind.True) continue;

            var said = part.TryGetProperty("content", out var content)
                ? content.ValueKind switch
                {
                    JsonValueKind.Array => string.Join(' ', content.EnumerateArray().Select(c => Text(c, "text") ?? "")),
                    JsonValueKind.String => content.GetString() ?? "",
                    _ => content.ToString(),
                }
                : "";

            yield return $"  ✗ {Clip(Flat(said))}";
        }
    }

    private IEnumerable<string> Result(JsonElement e)
    {
        var id = Text(e, "session_id") ?? _facts.SessionId ?? "";
        var cost = Decimal(e, "total_cost_usd");
        var duration = Long(e, "duration_ms");
        var turns = (int)Long(e, "num_turns");
        var failed = e.TryGetProperty("is_error", out var flag) && flag.ValueKind == JsonValueKind.True;

        _facts.SessionId = id;
        if (cost is { } spent) _facts.CostUsd = spent;

        var resultText = Text(e, "result") ?? "";
        var (title, summary) = _facts.WorkLogFrom(resultText);
        _facts.ReleaseNote = ReleaseNote(resultText);
        _facts.ReleaseNoteFor = ReleaseNoteTarget(resultText);

        _durationMsSoFar += duration;
        _turnsSoFar += turns;

        _facts.ResultText = resultText;
        _facts.Result = new WorkLogEntryRequest(
            SessionId: id,
            StartedAt: default,
            EndedAt: default,
            DurationMs: _durationMsSoFar,
            Title: title,
            Summary: summary,
            IsError: failed,
            Turns: _turnsSoFar,
            CostUsd: cost ?? 0m,
            Models: Models(e));

        yield return "";
        yield return "hatch: " + (failed ? "ended with an error" : "done")
            + $" in {Clock(duration / 1000)}, {turns} turns"
            + (cost is { } money ? $", ${money.ToString("0.##", CultureInfo.InvariantCulture)}" : "");
        yield return Resume(id);
    }

    /// <summary>
    /// The per-model breakdown, in Hatch's names rather than the CLI's.
    /// </summary>
    /// <remarks>
    /// Two things about the source are worth knowing and neither is the obvious
    /// reading. First, <c>usage</c> is not the total for the session and
    /// <c>modelUsage</c> is: the latter is the per-model aggregate over the
    /// whole run, and its <c>costUSD</c> sums to <c>total_cost_usd</c> to the
    /// last digit - so the four counts are the sum over <c>modelUsage</c> and
    /// <c>usage</c> is not read at all. Second, <c>usage</c> is snake_case while
    /// the values inside <c>modelUsage</c> are camelCase, in the same object.
    /// </remarks>
    private static List<WorkLogModelUseDto> Models(JsonElement e)
    {
        var models = new List<WorkLogModelUseDto>();
        if (!e.TryGetProperty("modelUsage", out var usage) || usage.ValueKind != JsonValueKind.Object) return models;

        foreach (var model in usage.EnumerateObject())
            models.Add(new WorkLogModelUseDto(
                Model: model.Name,
                InputTokens: Long(model.Value, "inputTokens"),
                OutputTokens: Long(model.Value, "outputTokens"),
                CacheCreationTokens: Long(model.Value, "cacheCreationInputTokens"),
                CacheReadTokens: Long(model.Value, "cacheReadInputTokens"),
                CostUsd: Decimal(model.Value, "costUSD") ?? 0m));

        return models;
    }

    /// <summary>
    /// The prose a run ended with, out of the one object a quiet run answers
    /// with. Printed as it is, because on a run nobody watched it is the only
    /// account of what happened there is.
    /// </summary>
    internal static string? Closing(string json)
    {
        try
        {
            return JsonDocument.Parse(json).RootElement is { ValueKind: JsonValueKind.Object } e
                ? Text(e, "result")
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the session said it did, out of the fenced block it was asked to
    /// end with - see <see cref="Prompt"/>, which is where that instruction is
    /// written.
    /// </summary>
    /// <remarks>
    /// The first non-empty line is the title (a leading <c>title:</c> comes off,
    /// for the session that writes one), and everything after it is the summary.
    /// The <em>last</em> block wins, so a session that quotes the format earlier
    /// in its own prose does not talk itself out of a title. No block, or one
    /// with nothing in it, leaves both null and the row goes up undescribed -
    /// which is a mark the page draws rather than an entry lost.
    /// </remarks>
    internal static (string? Title, string? Summary) WorkLog(string said)
    {
        var blocks = Fence().Matches(said);
        if (blocks.Count == 0) return (null, null);

        var lines = blocks[^1].Groups[1].Value
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => l.TrimEnd())
            .ToList();

        var head = lines.FindIndex(l => l.Trim().Length > 0);
        if (head < 0) return (null, null);

        var title = TitlePrefix().Replace(lines[head].TrimStart(), "");
        if (title.Length > 200) title = title[..200];

        var body = string.Join('\n', lines.Skip(head + 1)).Trim();
        if (body.Length > 2000) body = body[..2000];

        return (title, body.Length == 0 ? null : body);
    }

    /// <summary>
    /// The note the session was asked to leave for the people who will read the
    /// release notes, out of its <c>release-note</c> block.
    /// </summary>
    /// <remarks>
    /// Like <see cref="WorkLog"/>, the <em>last</em> block wins. The text is kept
    /// whole - the first line is simply where the note starts, and the server
    /// stores the markdown as it comes - trimmed and clipped to
    /// <see cref="ReleaseNoteRequest.MaxLength"/>. No block, or an empty one, is null.
    /// </remarks>
    internal static string? ReleaseNote(string said)
    {
        var blocks = ReleaseNoteFence().Matches(said);
        if (blocks.Count == 0) return null;

        var note = blocks[^1].Groups[2].Value.ReplaceLineEndings("\n").Trim();
        if (note.Length == 0) return null;

        return note.Length > ReleaseNoteRequest.MaxLength
            ? note[..ReleaseNoteRequest.MaxLength].TrimEnd()
            : note;
    }

    [GeneratedRegex(@"```work-log[^\n]*\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Fence();

    /// <summary>
    /// The issue the last <c>release-note</c> block names on its fence line,
    /// <c>```release-note AER-12</c>, or null when that block names none - a
    /// plain block is the session's own ticket's. Read from the same block
    /// <see cref="ReleaseNote"/> reads, so the two never disagree.
    /// </summary>
    internal static string? ReleaseNoteTarget(string said)
    {
        var blocks = ReleaseNoteFence().Matches(said);
        return blocks.Count == 0 || !blocks[^1].Groups[1].Success ? null : blocks[^1].Groups[1].Value;
    }

    [GeneratedRegex(@"```release-note(?:[ \t]+([A-Za-z][A-Za-z0-9]*-\d+))?[^\n]*\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex ReleaseNoteFence();

    [GeneratedRegex(@"^title:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TitlePrefix();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    // ---- Odds and ends ----

    private string Resume(string id) => $"hatch:   join it with  {_resumeCommand(id)}";

    private static IEnumerable<JsonElement> Content(JsonElement e) =>
        e.TryGetProperty("message", out var message) &&
        message.TryGetProperty("content", out var content) &&
        content.ValueKind == JsonValueKind.Array
            ? content.EnumerateArray()
            : [];

    /// <summary>
    /// The one field of a tool call worth a line of terminal. Ordered by how
    /// much it says about what is happening: a command, then a path, then
    /// whatever the call was actually about.
    /// </summary>
    private string Summarise(JsonElement call)
    {
        if (!call.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object)
            return "";

        foreach (var field in (string[])["command", "file_path", "pattern", "description", "url", "path", "key"])
            if (Text(input, field) is { Length: > 0 } value)
                return Clip(Flat(Here(_root, value)));

        return Clip(Flat(Here(_root, input.ToString())));
    }

    /// <summary>
    /// What one tool call read, into the ledger. Separate from <see cref="Summarise"/>
    /// because that line may show free text and the ledger may not. A sub-agent's
    /// calls count too: what it reads costs context all the same.
    /// </summary>
    private void Tally(JsonElement call)
    {
        if (!call.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object) return;

        switch (Text(call, "name"))
        {
            case "Read":
                _reads.Add(Text(input, "file_path") is { } file ? Here(_root, file) : null);
                break;

            case "Grep" or "Glob":
                _reads.Add(Text(input, "path") is { } path ? Here(_root, path) : ".");
                break;

            case "WebFetch":
                _reads.Add(ReadsLedger.FromUrl(Text(input, "url")));
                break;

            case "Bash":
                _reads.Add(ReadsLedger.FromCommand(Text(input, "command")));
                break;
        }
    }

    /// <summary>
    /// Paths as the repository says them. An absolute path to a file in this
    /// tree is most of a terminal line spent on the part that never changes.
    /// </summary>
    internal static string Here(string root, string said) =>
        root.Length > 0 ? said.Replace(root.TrimEnd('/') + "/", "") : said;

    internal static string Flat(string said) => Whitespace().Replace(said, " ").Trim();

    internal static string Clip(string said) => said.Length > Width ? said[..(Width - 1)] + "…" : said;

    /// <summary>Minutes and seconds, as somebody reads them off a terminal.</summary>
    public static string Clock(long seconds) => $"{seconds / 60}m{seconds % 60:00}s";

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : 0;

    private static decimal? Decimal(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)
            ? number
            : null;

    private static double? Double(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;
}
