using System.Globalization;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// One Codex conversation turn, read back from <c>codex exec --json</c> into
/// <see cref="TurnPiece"/>s. Plain: it spawns nothing, so a recorded stream
/// tests it.
/// </summary>
/// <remarks>
/// <c>turn.completed.usage</c> on a resumed thread is the thread's running
/// total, so the total counted so far is kept in the conversation's directory
/// and taken off. With no file there (a first turn, or a temp folder cleared
/// since) the whole total is this turn's.
/// </remarks>
/// <param name="directory">The conversation's own directory, where the running total is kept.</param>
/// <param name="resume">Whether the turn rejoins a thread; a new thread starts from nothing.</param>
internal sealed class CodexTurnReader(string directory, bool resume) : ITurnReader
{
    /// <summary>The file in the conversation's directory that holds the thread's total so far.</summary>
    internal const string TotalFile = "codex-tokens";

    private bool _spoke;

    public TurnResult? Result { get; private set; }

    public string? SessionId { get; private set; }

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

        // Eager, so a caller that never enumerates still sees the result.
        switch (Text(e, "type"))
        {
            case "thread.started":
                SessionId = Text(e, "thread_id");
                return [];
            case "item.started":
                return Started(e);
            case "item.completed":
                return Completed(e);
            case "turn.completed":
                Result = new TurnResult(0, SessionId ?? "", Tokens(e), null, null);
                return [];
            case "turn.failed":
                Fail(e.TryGetProperty("error", out var error) ? Text(error, "message") : null);
                return [];
            case "error":
                Fail(Text(e, "message"));
                return [];
            default:
                return [];
        }
    }

    private void Fail(string? message) => Result = new TurnResult(1, SessionId ?? "", 0, null, message);

    private static List<TurnPiece> Started(JsonElement e) =>
        e.TryGetProperty("item", out var item) && Text(item, "type") == "command_execution" &&
        Text(item, "command") is { } command
            ? [new TurnPiece(TurnPiece.Activity, ConversationTurnReader.DescribeCommand(Unwrap(command)))]
            : [];

    /// <summary>
    /// An <c>error</c> item is a warning the turn goes on past, so only an
    /// <c>agent_message</c> says anything here.
    /// </summary>
    private List<TurnPiece> Completed(JsonElement e)
    {
        if (!e.TryGetProperty("item", out var item) || Text(item, "type") != "agent_message" ||
            Text(item, "text") is not { Length: > 0 } said)
            return [];

        var body = _spoke ? "\n\n" + said : said;
        _spoke = true;
        return [new TurnPiece(TurnPiece.Text, body)];
    }

    /// <summary>
    /// The command inside <c>&lt;shell&gt; -lc '...'</c>, which is how Codex reports
    /// every one. Anything else is answered as it came.
    /// </summary>
    internal static string Unwrap(string command)
    {
        var parts = command.Split(' ', 3);
        if (parts.Length < 3 || parts[1] is not ("-lc" or "-c") || !parts[0].EndsWith("sh", StringComparison.Ordinal))
            return command;

        var script = parts[2];
        if (script.Length >= 2 && script[0] == '\'' && script[^1] == '\'')
            return script[1..^1].Replace("'\\''", "'");
        if (script.Length >= 2 && script[0] == '"' && script[^1] == '"')
            return script[1..^1].Replace("\\\"", "\"").Replace("\\$", "$").Replace("\\`", "`").Replace("\\\\", "\\");
        return script;
    }

    /// <summary>This turn's tokens: the four kinds <see cref="CodexStreamReader"/> counts, less what earlier turns were counted for.</summary>
    private long Tokens(JsonElement e)
    {
        if (!e.TryGetProperty("usage", out var usage)) return 0;

        // input_tokens already holds the cached ones, which that reader takes off and adds back.
        var total = Long(usage, "input_tokens") + Long(usage, "cache_write_input_tokens")
            + Long(usage, "output_tokens") + Long(usage, "reasoning_output_tokens");

        var file = Path.Combine(directory, TotalFile);
        long before = 0;
        try
        {
            if (resume && File.Exists(file))
                _ = long.TryParse(File.ReadAllText(file), NumberStyles.None, CultureInfo.InvariantCulture, out before);
            File.WriteAllText(file, total.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            // The count is the one thing lost: the next turn takes its whole total.
        }

        // A total below what was counted is a thread that started over.
        return total >= before ? total - before : total;
    }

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
}
