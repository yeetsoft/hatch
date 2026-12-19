using System.Diagnostics;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// The codex CLI pointed at an Ollama server instead of the vendor's cloud:
/// <see cref="CodexAdapter"/>'s spawn, stream and closing, plus the provider
/// flags, the operator's host and whose model table it is.
/// </summary>
/// <remarks>
/// Probe, hooks, the stream reader, <c>CanSpawn</c> and the binary lookup
/// (<c>HATCH_CODEX_BIN</c>, else <c>codex</c> on <c>PATH</c>) are all
/// <see cref="CodexAdapter"/>'s, untouched. <c>CanDeny</c> is not overridden
/// either: Codex has none and takes the interface default, and a denied rule
/// its read-only sandbox cannot carry is an <see cref="InvalidOperationException"/>
/// from both builds, inherited as it stands.
/// </remarks>
// Names the interface again so Refresh, which CodexAdapter has no member for,
// is the one an IAgentAdapter caller reaches rather than the default no-op.
public sealed class OllamaAdapter : CodexAdapter, IAgentAdapter
{
    /// <summary>Every alias null: no model id is shipped here, the operator names theirs.</summary>
    private static readonly IReadOnlyDictionary<string, string?> DefaultTiers = new Dictionary<string, string?>
    {
        ["haiku"] = null,
        ["sonnet"] = null,
        ["opus"] = null,
        ["fable"] = null,
    };

    /// <summary>How long <see cref="CanSpawn"/> waits on <c>/api/tags</c> before giving up on it.</summary>
    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(3);

    private readonly OllamaHost _host;
    private readonly IReadOnlyDictionary<string, string?> _tiers;
    private readonly HttpClient _http;

    /// <summary>The same handler as <see cref="_http"/>, with no timeout: a pull takes as long as the download does.</summary>
    private readonly HttpClient _pullHttp;

    private readonly Action<string>? _warn;

    /// <summary>
    /// The model names the last good read of <c>/api/tags</c> found, each with the
    /// digest it reported (null where it reported none), and null until one has succeeded.
    /// </summary>
    private Dictionary<string, string?>? _models;

    /// <summary>True once a failed <see cref="Refresh"/> has said so, until a read succeeds again.</summary>
    private bool _staleSaid;

    /// <param name="host">Where the server is; <see cref="OllamaHost.Default"/> when none.</param>
    /// <param name="tiers">
    /// Overrides onto four null defaults, so an alias nobody mapped sends no
    /// <c>-m</c> at all and the CLI's own default applies.
    /// </param>
    /// <param name="warn">
    /// Told which aliases will run on the CLI's default, once from the constructor,
    /// and once per outage when <see cref="Refresh"/> cannot reach the server.
    /// </param>
    public OllamaAdapter(
        OllamaHost? host = null,
        IReadOnlyDictionary<string, string?>? tiers = null,
        Action<string>? warn = null,
        string? configured = null,
        string? path = null,
        HttpMessageHandler? handler = null,
        Func<ProcessStartInfo, string>? sandboxRun = null)
        : base(configured, path, sandboxRun)
    {
        _host = host ?? OllamaHost.Default;
        _warn = warn;

        var merged = new Dictionary<string, string?>(DefaultTiers);
        if (tiers is not null)
            foreach (var (alias, id) in tiers)
                merged[alias] = id;
        _tiers = merged;

        var unmapped = ModelFamilies.Aliases.Where(alias => merged[alias] is null).ToArray();
        if (unmapped.Length > 0)
            warn?.Invoke($"hatch: ollama - {Join(unmapped)} run on the CLI's default model");

        // One handler under two clients: a pull outlasts the three seconds a
        // list read is given, so it has a client with no timeout of its own.
        var inner = handler ?? new HttpClientHandler();
        _http = new HttpClient(inner) { Timeout = ReachTimeout };
        _pullHttp = new HttpClient(inner, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public override string Id => "ollama";

    public override string DisplayName => "Ollama";

    /// <summary>No binary of its own - the server it talks to is not a CLI this process spawns.</summary>
    public override string? Executable => null;

    /// <remarks>
    /// codex-cli 0.163.0, 2026-10-21: <c>--oss</c> and
    /// <c>--local-provider &lt;lmstudio|ollama&gt;</c> are in both
    /// <c>codex exec --help</c> and <c>codex exec resume --help</c>. The names
    /// are in <c>--help</c>; what each does against a real Ollama is HA-1257's
    /// to prove.
    /// </remarks>
    protected override IReadOnlyList<string> ProviderArgs { get; } = ["--oss", "--local-provider", "ollama"];

    /// <summary>
    /// Only an operator-named host is carried. Otherwise nothing is touched -
    /// not even an inherited value is removed - so an <c>oss</c> entry in the
    /// operator's own <c>~/.codex/config.toml</c> still wins as it does from
    /// their terminal.
    /// </summary>
    /// <remarks>
    /// codex-cli 0.163.0, 2026-10-21: <c>CODEX_OSS_BASE_URL</c> is among the
    /// binary's strings. The value, the host with Ollama's OpenAI-compatible
    /// <c>/v1</c>, is per Ollama's Codex page and the vendor README; what the
    /// variable does is HA-1257's to prove, and to correct here if it is wrong.
    /// </remarks>
    protected override void ConfigureEnvironment(IDictionary<string, string?> environment)
    {
        if (_host.Explicit) environment["CODEX_OSS_BASE_URL"] = _host.Url + "/v1";
    }

    /// <summary>
    /// <see cref="CodexAdapter"/>'s own binary lookup, plus a second question
    /// once the binary is found: whether the resolved host is actually
    /// answering. Only the first read is asked here - once one has succeeded
    /// the answer is true without asking, and <see cref="Refresh"/> is what
    /// reads the list again.
    /// </summary>
    /// <remarks>
    /// 2026-10-21: <c>GET /api/tags</c> is Ollama's own list-local-models
    /// route; a 2xx answer's body is <c>{"models":[{"name":"...",...},...]}</c>,
    /// and <see cref="ParseModels"/> reads only the <c>name</c> of each entry.
    /// A malformed body on an otherwise-2xx answer is not one of the three
    /// failure modes the route can name on its own (refused, timed out,
    /// non-2xx) - but crashing the loop on an unparseable reply would be worse
    /// than one more refusal reading the same sentence, so it refuses the same
    /// way instead of throwing.
    /// </remarks>
    public override bool CanSpawn(out string refusal)
    {
        if (_models is not null)
        {
            refusal = "";
            return true;
        }

        if (!base.CanSpawn(out refusal)) return false;

        if (ReadTags() is not { } read)
        {
            refusal = NotAnswering();
            return false;
        }

        _models = read;
        refusal = "";
        return true;
    }

    /// <summary>
    /// Reads <c>/api/tags</c> again, between increments. A list replaces the
    /// last one; a failed read keeps it and says so once, until a read succeeds.
    /// </summary>
    public void Refresh()
    {
        if (ReadTags() is { } read)
        {
            _models = read;
            _staleSaid = false;
            return;
        }

        if (_staleSaid) return;
        _staleSaid = true;
        _warn?.Invoke($"hatch: ollama is not answering at {_host.Url} - keeping the model list from the last read");
    }

    /// <summary>The longest reason <see cref="PullAsync"/> answers with.</summary>
    private const int MaxReason = 200;

    /// <summary>
    /// Pulls <paramref name="model"/> through <c>POST /api/pull</c> with
    /// <c>stream</c> off, so the answer comes once the pull is over. Null
    /// means pulled; text is the server's reason, or ours where it said none.
    /// Never writes the list <see cref="Models"/> reads: the loop calls
    /// <see cref="Refresh"/> afterwards.
    /// </summary>
    /// <remarks>
    /// Per Ollama's documented API, not a live server: a 2xx answer is
    /// <c>{"status":"success"}</c> or <c>{"error":"..."}</c>, and a non-2xx
    /// answer's body is <c>{"error":"..."}</c>.
    /// </remarks>
    public async Task<string?> PullAsync(string model, CancellationToken ct)
    {
        try
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object> { ["model"] = model, ["stream"] = false });
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var response = await _pullHttp.PostAsync($"{_host.Url}/api/pull", content, ct);
            var text = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
                return Cut(ErrorOf(text) ?? $"HTTP {(int)response.StatusCode}");

            using var doc = JsonDocument.Parse(text);
            if (ErrorIn(doc.RootElement) is { } error) return Cut(error);

            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String && status.GetString() == "success"
                ? null
                : "the server did not say the pull finished";
        }
        catch (HttpRequestException)
        {
            return Cut(NotAnswering()["hatch: ".Length..]);
        }
        catch (JsonException)
        {
            return "the server's answer was not JSON";
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Cut(NotAnswering()["hatch: ".Length..]);
        }
    }

    /// <summary>
    /// The id of <paramref name="model"/> where <c>/api/ps</c> lists it loaded with
    /// less of it in video memory than it takes (<c>size_vram</c> under <c>size</c>),
    /// an alias going through the tiers as <see cref="Digest"/> does. Null where it
    /// fit, is not loaded, reports no usable sizes, or the server did not answer.
    /// Never touches the list <see cref="Models"/> reads.
    /// </summary>
    /// <remarks>
    /// Per Ollama's documented API, not a live server:
    /// <c>{"models":[{"name","model","size","size_vram"}]}</c>.
    /// </remarks>
    public async Task<string?> SpilledAsync(string? model, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(model)) return null;

        var id = _tiers.TryGetValue(model, out var mapped) ? mapped : model;
        if (id is null) return null;

        try
        {
            using var response = await _http.GetAsync($"{_host.Url}/api/ps", ct);
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("models", out var list) || list.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || (StringOf(entry, "name") != id && StringOf(entry, "model") != id))
                    continue;

                return entry.TryGetProperty("size", out var size) && size.TryGetInt64(out var total) && total > 0
                    && entry.TryGetProperty("size_vram", out var vram) && vram.TryGetInt64(out var resident)
                    && resident < total
                    ? id
                    : null;
            }

            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? StringOf(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>The <c>error</c> text of a body, or null where it is not JSON or names none.</summary>
    private static string? ErrorOf(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return ErrorIn(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ErrorIn(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error)
            && error.ValueKind == JsonValueKind.String && error.GetString() is { Length: > 0 } said
            ? said
            : null;

    private static string Cut(string reason) => reason.Length > MaxReason ? reason[..MaxReason] : reason;

    /// <summary>The names <c>/api/tags</c> lists with their digests, or null where the server did not answer a list.</summary>
    private Dictionary<string, string?>? ReadTags()
    {
        try
        {
            var response = _http.GetAsync($"{_host.Url}/api/tags").GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) return null;

            return ParseModels(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string NotAnswering() =>
        $"hatch: ollama is not answering at {_host.Url} - start it, or point HATCH_OLLAMA_HOST at one that is";

    private static Dictionary<string, string?> ParseModels(string json)
    {
        var models = new Dictionary<string, string?>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var entry in list.EnumerateArray())
                if (entry.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    && name.GetString() is { Length: > 0 } s)
                {
                    var digest = entry.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String
                        && d.GetString() is { Length: > 0 } text ? text : null;
                    models[s] = digest;
                }
        return models;
    }

    /// <summary>
    /// A mapped alias is the id to send, a pinned id passes through, and an
    /// unmapped alias is null: send no <c>-m</c>, let the CLI choose.
    /// </summary>
    protected override string? ModelFlag(string model) => _tiers.TryGetValue(model, out var id) ? id : model;

    /// <summary>
    /// A pinned id or mapped alias not in the list last read skips the row. A null or empty model, an unmapped alias, and a list never
    /// read all answer true: this never pulls (only the loop does, between
    /// increments, through <see cref="PullAsync"/>), and never guesses at a
    /// list it has not read.
    /// </summary>
    public override bool CanServe(string? model, out string refusal)
    {
        refusal = "";
        if (string.IsNullOrEmpty(model) || _models is null) return true;

        var id = _tiers.TryGetValue(model, out var mapped) ? mapped : model;
        if (id is null || _models.ContainsKey(id)) return true;

        refusal = $"pinned to {id}, which this runner's ollama has not pulled - ollama pull {id} would";
        return false;
    }

    /// <summary>
    /// The digest the last read of <c>/api/tags</c> reported for <paramref name="model"/>,
    /// an alias going through the tiers exactly as <see cref="CanServe"/> sends it.
    /// Null where the model is not in that list, reported no digest, or no list has been read.
    /// </summary>
    /// <remarks>
    /// Answers from the stored list and never reads the server: the loop calls this
    /// after a session, and a tag pushed again during the run would otherwise record
    /// weights that did not run.
    /// </remarks>
    public string? Digest(string? model)
    {
        if (string.IsNullOrEmpty(model) || _models is null) return null;

        var id = _tiers.TryGetValue(model, out var mapped) ? mapped : model;
        return id is not null && _models.TryGetValue(id, out var digest) ? digest : null;
    }

    /// <summary>
    /// The ids this server can run: the mapped tiers in alias order, then the
    /// pulled names sorted, each an Ollama id the API would accept, at most
    /// <see cref="RunnerModels.MaxCount"/>. Empty where nothing is mapped and
    /// nothing has been read.
    /// </summary>
    public override IReadOnlyList<string> Models =>
        ModelFamilies.Aliases
            .Select(alias => _tiers.TryGetValue(alias, out var id) ? id : null)
            .OfType<string>()
            .Concat((_models?.Keys ?? (IEnumerable<string>)[]).Order(StringComparer.Ordinal))
            .Distinct()
            .Where(id => ModelFamilies.Default.AgentOf(id) == "ollama")
            .Take(RunnerModels.MaxCount)
            .ToList();

    /// <summary>
    /// <c>exec resume</c> takes both provider flags; interactive <c>resume</c>
    /// takes neither (codex-cli 0.163.0, 2026-10-21, per <c>--help</c>). The host
    /// is not on the line: it is the operator's environment.
    /// </summary>
    public override string ResumeCommand(string sessionId) =>
        $"codex exec resume --oss --local-provider ollama {sessionId}";

    /// <summary>A local server has no usage window to hit.</summary>
    public override UsageLimit.Recognised? RecogniseLimit(string? said, DateTimeOffset endedAt, TimeZoneInfo? runnerZone = null) => null;

    /// <summary>Overrides Codex's: a local server never speaks the ChatGPT-account sentence, only its own.</summary>
    public override ModelRefusal.Recognised? RecogniseModelRefusal(string? said, DateTimeOffset endedAt, TimeZoneInfo? runnerZone = null) =>
        ModelRefusal.Ollama(said);

    /// <summary>Overrides Codex's: a local server has no account to be signed out of.</summary>
    public override AuthFailure.Recognised? RecogniseAuthFailure(string? said) => null;

    /// <summary>
    /// <c>haiku=&lt;id&gt;,sonnet=&lt;id&gt;,...</c>, in any order and any subset,
    /// as a dictionary keyed by lower-case alias - null or blank answers an
    /// empty <paramref name="tiers"/> with no refusal. Answers the first
    /// refusal in entry order as one sentence naming the entry as typed, with
    /// <paramref name="tiers"/> left empty, or null once every entry is
    /// accepted. The sentence does not name the variable: the caller does, as
    /// it does for <see cref="Settings.ParseModels"/>.
    /// </summary>
    /// <remarks>
    /// Each entry splits on its first <c>=</c> only, so a colon in an id is
    /// never a separator. Within one entry the checks run in order: shape,
    /// alias, repeat, then the id against the <c>ollama</c> model family.
    /// </remarks>
    public static string? ParseTiers(string? raw, out IReadOnlyDictionary<string, string?> tiers)
    {
        var parsed = new Dictionary<string, string?>();
        tiers = parsed;
        if (string.IsNullOrWhiteSpace(raw)) return null;

        foreach (var entry in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var refusal = Accept(entry, parsed);
            if (refusal is null) continue;

            tiers = new Dictionary<string, string?>();
            return refusal;
        }

        return null;
    }

    private static string? Accept(string entry, Dictionary<string, string?> parsed)
    {
        var at = entry.IndexOf('=');
        var alias = at < 0 ? "" : entry[..at].Trim();
        var id = at < 0 ? "" : entry[(at + 1)..].Trim();
        if (alias.Length == 0 || id.Length == 0)
            return $"entry \"{entry}\" is not alias=id";

        var known = ModelFamilies.Aliases.FirstOrDefault(a => a.Equals(alias, StringComparison.OrdinalIgnoreCase));
        if (known is null)
            return $"\"{alias}\" is not an alias ({string.Join(", ", ModelFamilies.Aliases)})";

        if (parsed.ContainsKey(known))
            return $"\"{alias}\" is given twice";

        if (ModelFamilies.Default.AgentOf(id) != "ollama")
            return $"\"{id}\" is not an Ollama model id (name:tag, e.g. qwen3-coder:30b)";

        parsed[known] = id;
        return null;
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    private static string Join(string[] names) =>
        names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];
}
