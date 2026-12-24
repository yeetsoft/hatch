using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// One turn of a conversation with an agent that may read the board and the
/// code and may not write either. <paramref name="Resume"/> rejoins the agent
/// session <paramref name="AgentSessionId"/> already holds; without it the turn
/// starts that session under the id.
/// </summary>
/// <param name="Directory">The checkout the turn stands in.</param>
/// <param name="ConversationId">Exported as <c>HATCH_CONVERSATION</c> so a call the turn makes can tell which conversation it is in.</param>
/// <param name="Writes">
/// The conversation holds this machine (HA-3605): the turn may change the checkouts and the board, as an
/// unattended session may. Without it the turn reads and no more. The directory stays the temporary folder
/// either way, which a resume depends on.
/// </param>
/// <param name="Instructions">What the agent is told beside the person's message, appended to its own system prompt.</param>
public sealed record ConversationTurnRequest(
    string Directory, string Model, string Effort, string Prompt, string ConversationId,
    string AgentSessionId, bool Resume, IReadOnlyList<string> AddDirs, Settings? Settings,
    bool Writes = false, string? Instructions = null);

/// <summary>
/// One text put to an agent that has no tools, no connector, no settings files, no key and no checkout, and
/// answers it. See <see cref="IAgentAdapter.BuildPass"/>.
/// </summary>
public sealed record PassRequest(string Model, string Prompt);

/// <summary>One thing a turn said or did, as the reader of a conversation sees it.</summary>
/// <param name="Kind"><see cref="TurnPiece.Activity"/> or <see cref="TurnPiece.Text"/>.</param>
public sealed record TurnPiece(string Kind, string Body)
{
    /// <summary>A step the agent took, worded for a person: "Reading HA-12".</summary>
    public const string Activity = "activity";

    /// <summary>A fragment of the answer, in the order it was written.</summary>
    public const string Text = "text";
}

/// <summary>How a turn ended.</summary>
/// <param name="Error">The last lines the CLI wrote to stderr, where it exited non-zero. Otherwise null.</param>
/// <param name="Counts">What <paramref name="Tokens"/> was made of, this turn's alone. Null where the stream did not say.</param>
/// <param name="Said">The whole answer, from a stream's closing event. Null where the turn failed or has none.</param>
public sealed record TurnResult(
    int ExitCode, string AgentSessionId, long Tokens, decimal? Cost, string? Error, TurnTokens? Counts = null, string? Said = null);

/// <summary>One turn's tokens by kind, as the work log keeps them.</summary>
public sealed record TurnTokens(long Input, long Output, long CacheCreation, long CacheRead)
{
    public long Total => Input + Output + CacheCreation + CacheRead;

    public static TurnTokens operator +(TurnTokens a, TurnTokens b) =>
        new(a.Input + b.Input, a.Output + b.Output, a.CacheCreation + b.CacheCreation, a.CacheRead + b.CacheRead);
}

/// <summary>One turn's stream, read back a raw line at a time.</summary>
public interface ITurnReader
{
    /// <summary>The pieces one line turns into, in order. The line is read even where nobody enumerates them.</summary>
    IEnumerable<TurnPiece> Feed(string line);

    /// <summary>How the turn ended, or null where the stream has not said.</summary>
    TurnResult? Result { get; }

    /// <summary>The agent session's id, as soon as the stream names it. Null until then.</summary>
    string? SessionId { get; }
}

/// <summary>
/// Turns the lines a Claude turn streams - <c>stream-json</c> with partial
/// messages - into <see cref="TurnPiece"/>s, one raw line at a time, and keeps
/// the facts its closing <c>result</c> event carries. Plain: it spawns nothing,
/// so a recorded stream tests it.
/// </summary>
/// <param name="root">The checkout the turn stands in; paths under it are worded relative to it.</param>
public sealed class ConversationTurnReader(string root = "") : ITurnReader
{
    private readonly HashSet<string> _announced = [];
    private bool _spoke;

    /// <summary>Set by the closing <c>result</c> event; null until the turn has ended.</summary>
    public TurnResult? Result { get; private set; }

    /// <summary>Only the closing event is read for it: the caller named this id before the turn.</summary>
    public string? SessionId => Result?.AgentSessionId;

    public IEnumerable<TurnPiece> Feed(string line)
    {
        var text = line.TrimStart();
        if (!text.StartsWith('{')) return [];

        JsonElement e;
        try
        {
            e = JsonDocument.Parse(text).RootElement;
        }
        catch (JsonException)
        {
            return [];
        }

        if (e.ValueKind != JsonValueKind.Object) return [];

        // Eager, so a caller that never enumerates still sees the result.
        return Text(e, "type") switch
        {
            "stream_event" => Delta(e),
            "assistant" => Activities(e),
            "result" => Finish(e),
            _ => [],
        };
    }

    private List<TurnPiece> Delta(JsonElement e)
    {
        if (e.TryGetProperty("event", out var inner) && inner.ValueKind == JsonValueKind.Object &&
            Text(inner, "type") == "content_block_delta" &&
            inner.TryGetProperty("delta", out var delta) && Text(delta, "type") == "text_delta" &&
            Text(delta, "text") is { Length: > 0 } said)
        {
            _spoke = true;
            return [new TurnPiece(TurnPiece.Text, said)];
        }

        return [];
    }

    /// <summary>
    /// One piece per tool call. The stream repeats a message on every content
    /// block it carries, so a call is announced by its own id, once.
    /// </summary>
    private List<TurnPiece> Activities(JsonElement e)
    {
        var pieces = new List<TurnPiece>();
        if (!e.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return pieces;

        foreach (var part in content.EnumerateArray())
        {
            if (Text(part, "type") != "tool_use") continue;
            if (Text(part, "id") is { } id && !_announced.Add(id)) continue;

            var input = part.TryGetProperty("input", out var i) ? i : default;
            pieces.Add(new TurnPiece(TurnPiece.Activity, Describe(Text(part, "name") ?? "", input, root)));
        }

        return pieces;
    }

    private List<TurnPiece> Finish(JsonElement e)
    {
        var failed = e.TryGetProperty("is_error", out var flag) && flag.ValueKind == JsonValueKind.True;
        var said = Text(e, "result");
        long tokens = 0;
        TurnTokens? counts = null;
        if (e.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            counts = new TurnTokens(
                Long(usage, "input_tokens"), Long(usage, "output_tokens"),
                Long(usage, "cache_creation_input_tokens"), Long(usage, "cache_read_input_tokens"));
            tokens = counts.Total;
        }

        decimal? cost = e.TryGetProperty("total_cost_usd", out var spent) && spent.ValueKind == JsonValueKind.Number
            ? spent.GetDecimal()
            : null;

        Result = new TurnResult(failed ? 1 : 0, Text(e, "session_id") ?? "", tokens, cost, failed ? said : null, counts, failed ? null : said);

        // A CLI that streamed no deltas still answers in its result.
        return !_spoke && !failed && said is { Length: > 0 }
            ? [new TurnPiece(TurnPiece.Text, said)]
            : [];
    }

    /// <summary>
    /// A tool call in words a person reads, not the terminal's
    /// <c>⏺ Bash  &lt;command&gt;</c>. Every wording is flat and clipped.
    /// </summary>
    internal static string Describe(string tool, JsonElement input, string root = "")
    {
        string? Field(string name) =>
            input.ValueKind == JsonValueKind.Object && Text(input, name) is { } value
                ? StreamRender.Here(root, value)
                : null;

        string Say(string lead, string? what) =>
            what is { Length: > 0 } ? StreamRender.Clip(StreamRender.Flat($"{lead} {what}")) : lead.TrimEnd();

        switch (tool)
        {
            case "Read": return Say("Reading", Field("file_path"));
            case "Grep": return Say("Searching for", Field("pattern"));
            case "Glob": return Say("Listing", Field("pattern"));
            case "Bash": return DescribeCommand(Field("command") ?? "");
            default: return Say("Using", tool);
        }
    }

    internal static string DescribeCommand(string command)
    {
        var words = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string Rest(int from) => string.Join(' ', words.Skip(from));

        string Clipped(string said) => StreamRender.Clip(StreamRender.Flat(said));

        if (words.Length >= 2 && words[0] == "hatch")
        {
            return words[1] switch
            {
                "show" when words.Length >= 3 => Clipped($"Reading {words[2]}"),
                "comments" when words.Length >= 3 => Clipped($"Reading the comments on {words[2]}"),
                var word => Clipped($"Asking the board: {word}"),
            };
        }

        if (words.Length >= 2 && words[0] == "git") return Clipped($"Checking git {words[1]}");

        return words.Length == 0 ? "Running a command" : Clipped($"Running {Rest(0)}");
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n)
            ? n
            : 0;
}
