using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hatch.Cli;

/// <summary>The claude CLI, behind <see cref="IAgentAdapter"/>.</summary>
public sealed class ClaudeAdapter(
    string? configured = null, Action<string>? warn = null, string? tools = null,
    Func<string, string?>? help = null, string? verdictPath = null) : IAgentAdapter, IUsageProbe
{
    /// <summary>
    /// The tools an unattended session is spawned with. Every request a session
    /// makes re-reads its whole context from cache, and Claude Code's full set of
    /// tool definitions is most of what a session starts with before it has done
    /// anything; these are the ones the loop's sessions actually call.
    /// <c>HATCH_CLAUDE_TOOLS</c> widens or replaces them.
    /// </summary>
    public const string DefaultTools = "Bash,Read,Edit,Write,Grep,Glob,Monitor,TaskStop";

    /// <summary>The value of <c>HATCH_CLAUDE_TOOLS</c> that asks for Claude Code's own full set.</summary>
    public const string FullToolSet = "default";

    private const string ToolsFlag = "--tools";

    /// <summary>What a pass is started with besides <c>--tools</c>, each of which has to be listed for it to be the bare agent it is meant to be.</summary>
    private static readonly string[] PassFlags =
        ["--setting-sources", "--strict-mcp-config", "--no-session-persistence", "--disable-slash-commands"];

    /// <summary>The names of the variables a pass is never given, besides every one that starts <c>HATCH_</c>.</summary>
    private static readonly string[] PassStripped =
        ["GH_TOKEN", "GITHUB_TOKEN", "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN"];

    /// <summary>
    /// The variable that turns off the connectors signed in on the account.
    /// </summary>
    internal const string ConnectorsVariable = "ENABLE_CLAUDEAI_MCP_SERVERS";

    /// <summary>
    /// The variable that sets how long Claude Code's prompt cache is written for.
    /// </summary>
    internal const string PromptCacheTtlVariable = "CLAUDE_CODE_PROMPT_CACHE_TTL";

    /// <summary>
    /// The other two ways an operator asks for a cache lifetime. Either one
    /// exported means the choice is the operator's, so Hatch sets nothing.
    /// </summary>
    internal static readonly string[] OtherPromptCacheVariables = ["FORCE_PROMPT_CACHING_5M", "ENABLE_PROMPT_CACHING_1H"];

    private const string StableSystemPromptFlag = "--exclude-dynamic-system-prompt-sections";

    /// <summary>How long a probe is given before it is killed the way a lost lease is.</summary>
    private static readonly TimeSpan ProbeCeiling = TimeSpan.FromSeconds(30);

    /// <summary>The binary <see cref="CanSpawn"/> found, and null until it has.</summary>
    private string? _bin;

    /// <summary>
    /// Set the first time a probe comes back having cost a turn - this CLI did
    /// not take <c>/usage</c> as a local command, so nothing here asks it
    /// again for the life of this process. <c>--max-turns 1</c> is what caps
    /// what that one mistake can cost.
    /// </summary>
    private bool _probeCostly;

    /// <summary>The version <see cref="NoteCliVersion"/> was told, read once at process start.</summary>
    private string? _cliVersion;

    /// <summary>
    /// Set the first time this process says a probe is costly, whether that
    /// came from a remembered verdict or from discovering it itself - so the
    /// sentence is said once per process rather than once per due cycle.
    /// </summary>
    private bool _saidCostly;

    /// <summary>
    /// The sentence <see cref="_saidCostly"/> was first said with, without the
    /// <c>hatch: </c> console prefix - null until <see cref="_probeCostly"/>
    /// has latched on.
    /// </summary>
    private string? _offReason;

    /// <summary>Whether the CLI's <c>--help</c> names <c>--tools</c>. False until <see cref="CanSpawn"/> has looked.</summary>
    private bool _knowsTools;

    /// <summary>Whether the CLI's <c>--help</c> names <c>--exclude-dynamic-system-prompt-sections</c>.</summary>
    private bool _knowsStablePrompt;

    /// <summary>The first flag a pass needs that the CLI's help does not list, or null where it lists all of them.</summary>
    private string? _passMissing;

    public string Id => "claude";

    public string DisplayName => "Claude";

    public string? Executable => _bin ?? (TryFind(configured, out var found, out _) ? found : null);

    public IUsageProbe Probe => this;

    public string? OffReason => _offReason;

    public IHookOutputWriter HookOutput { get; } = new ClaudeHookOutputWriter();

    public bool CanSpawn(out string refusal)
    {
        if (_bin is not null)
        {
            refusal = "";
            return true;
        }

        if (!TryFind(configured, out var found, out refusal)) return false;

        _bin = found;
        DetectFlags(found);
        return true;
    }

    /// <summary>
    /// Asks the CLI once which of the spawn flags this adapter adds it knows. An
    /// unknown option fails the spawn, and a spawn that fails every time ends the
    /// night, so a flag the CLI does not list is left off and said so once.
    /// </summary>
    private void DetectFlags(string bin)
    {
        var text = (help ?? RunHelp)(bin);
        _knowsTools = Lists(text, ToolsFlag);
        _knowsStablePrompt = Lists(text, StableSystemPromptFlag);

        // Said nowhere: a loop that never takes a pass must not start warning.
        _passMissing = PassFlags.FirstOrDefault(flag => !Lists(text, flag));

        var missing = new List<string>();
        if (!_knowsTools) missing.Add(ToolsFlag);
        if (!_knowsStablePrompt) missing.Add(StableSystemPromptFlag);
        if (missing.Count > 0)
            warn?.Invoke($"hatch: this claude CLI does not list {string.Join(" or ", missing)} - spawning without it, so sessions start with a larger context. Update the CLI.");
    }

    /// <summary>Whether <paramref name="flag"/> is an option the help text defines, rather than a word in a description.</summary>
    private static bool Lists(string? help, string flag) =>
        help is not null && Regex.IsMatch(
            help, $@"^\s*(-\w,\s*)?{Regex.Escape(flag)}(?=[\s<\[,]|$)", RegexOptions.Multiline);

    /// <summary>Null when it could not be run, which reads as a CLI that knows neither flag.</summary>
    private static string? RunHelp(string bin)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = bin,
                ArgumentList = { "--help" },
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null) return null;

            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(15)))
            {
                Stop(process);
                return null;
            }

            return output.Wait(TimeSpan.FromSeconds(5)) ? output.Result : null;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>--tools</c> argument, or null for none: the configured list when
    /// there is one, the default otherwise, and nothing at all when it is the
    /// word <c>default</c>.
    /// </summary>
    private string? ToolsArgument()
    {
        if (string.IsNullOrWhiteSpace(tools)) return DefaultTools;

        var list = tools.Trim();
        return string.Equals(list, FullToolSet, StringComparison.OrdinalIgnoreCase) ? null : list;
    }

    public ProcessStartInfo BuildHeadless(SessionRequest request)
    {
        // bypassPermissions because in print mode nothing can answer a prompt:
        // any permission this did not anticipate becomes a silent denial in the
        // middle of a run nobody is watching. That is a deliberate grant, and
        // the reason `work` is a command an operator types rather than
        // something a cron job does.
        var start = Base(request);
        start.ArgumentList.Add("-p");
        start.ArgumentList.Add("--permission-mode");
        start.ArgumentList.Add("bypassPermissions");

        // Only the tools a session calls, so the starting context is not mostly
        // definitions it never uses - see DefaultTools. Not in Base: an operator
        // is present at BuildAttached and may want any of them.
        if (_knowsTools && ToolsArgument() is { } toolList)
        {
            start.ArgumentList.Add(ToolsFlag);
            start.ArgumentList.Add(toolList);

            // Without ToolSearch in the list Claude Code cannot defer connector
            // tools, so it loads every definition in full. The connectors finish
            // connecting after the first request, the tool list changes on turn
            // 2, and the prompt cache is written again from near the start. A
            // value the operator exported is left alone. With the full set,
            // ToolSearch defers them, so nothing is set.
            if (string.IsNullOrEmpty(start.Environment.TryGetValue(ConnectorsVariable, out var exported) ? exported : null))
                start.Environment[ConnectorsVariable] = "false";
        }

        // Nobody is waiting on an unattended session, and each cache read restarts
        // the clock, so a pause over five minutes is rare and the hour's higher
        // write price rarely pays. Outside the tools block: the full tool set gets
        // it too. Not in Base: a person at BuildAttached may step away. A value
        // the operator exported, under any of the three names, is left alone.
        if (!ExportsCacheLifetime(start.Environment)) start.Environment[PromptCacheTtlVariable] = "5m";

        // Keeps the system prompt identical from one session to the next, so it
        // is read from cache rather than written again.
        if (_knowsStablePrompt) start.ArgumentList.Add(StableSystemPromptFlag);

        // Read from a file the runner wrote outside the tree, so that wiring the
        // hooks in leaves the checkout exactly as the session changed it.
        if (request.HookSettings is { Length: > 0 } hooks)
        {
            start.ArgumentList.Add("--settings");
            start.ArgumentList.Add(hooks);
        }

        if (request.Quiet)
        {
            start.ArgumentList.Add("--output-format");
            start.ArgumentList.Add("json");
        }
        else
        {
            start.ArgumentList.Add("--output-format");
            start.ArgumentList.Add("stream-json");
            start.ArgumentList.Add("--verbose");
        }

        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;

        return start;
    }

    /// <summary>
    /// What a conversation turn may do: read files, run the commands that only
    /// read - the board's reads and git's - and write the board in five ways:
    /// file or write a Specification (<c>api POST /api/issues</c>, <c>api PATCH
    /// /api/issues/</c>), <c>comment</c>, <c>ask</c> and <c>move</c>. Each of
    /// those is stamped with the conversation (see <c>Hatch-Conversation</c>).
    /// An allow-list, because a deny list cannot hold a shell to its verbs (see
    /// DeniedToolsProofTests). Nothing for the tree, and nothing for the
    /// machine (<c>work</c>, <c>install</c>, <c>config</c>). Not <c>git grep</c>:
    /// its <c>-O</c> runs a program, and Grep covers it.
    /// </summary>
    internal static readonly string[] ConversationAllowed =
    [
        "Read", "Grep", "Glob",
        "Bash(hatch api GET:*)",
        .. new[]
        {
            "show", "comments", "board", "next", "queue", "changelog", "todos", "questions", "activity",
            "readiness", "area list", "capability list", "trunk", "version",
        }.Select(word => $"Bash(hatch {word}:*)"),
        "Bash(hatch runners)", "Bash(hatch runners --json)",
        "Bash(hatch comment:*)", "Bash(hatch ask:*)", "Bash(hatch move:*)", "Bash(hatch takeover offer)",
        "Bash(hatch api POST /api/issues:*)", "Bash(hatch api PATCH /api/issues/:*)",
        .. new[] { "status", "log", "show", "diff", "blame", "ls-files", "rev-parse" }
            .Select(word => $"Bash(git {word}:*)"),
    ];

    /// <summary>
    /// What a conversation turn is refused even where an allow rule would match.
    /// <c>--output</c> writes a file from diff, log and show; <c>--no-index</c>
    /// lets diff read any file on the machine, the hatch config among them.
    /// Spelled with a wildcard: <c>:*</c> is a prefix only at the end of a rule.
    /// The secrets a checkout or this user keeps are refused to Read.
    /// </summary>
    internal static IReadOnlyList<string> ConversationDenied(string userFolder) =>
    [
        "Bash(git diff *--output*)", "Bash(git log *--output*)", "Bash(git show *--output*)",
        "Bash(git diff *--no-index*)",
        "Read(**/.env)", "Read(**/scripts/.env)",
        $"Read({AbsoluteRule(userFolder)}/**)",
    ];

    /// <summary>
    /// A rule's own spelling of an absolute path: <c>//</c> then the path from
    /// the root, since a single slash means "from the project". A Windows drive
    /// letter becomes its lower-case folder.
    /// </summary>
    internal static string AbsoluteRule(string path)
    {
        var posix = path.Replace('\\', '/');
        if (posix.Length >= 2 && posix[1] == ':') posix = "/" + char.ToLowerInvariant(posix[0]) + posix[2..];
        return "/" + posix.TrimEnd('/');
    }

    public bool CanConverse(out string refusal)
    {
        if (!CanSpawn(out refusal)) return false;
        if (_knowsTools) return true;

        refusal = $"this claude CLI does not list {ToolsFlag}, so a turn cannot be held to reading";
        return false;
    }

    public bool CanTakePass(out string refusal)
    {
        if (!CanSpawn(out refusal)) return false;

        if (!_knowsTools)
            refusal = $"this claude CLI does not list {ToolsFlag}, so a pass cannot be started with no tools";
        else if (_passMissing is not null)
            refusal = $"this claude CLI does not list {_passMissing}, so a pass cannot be started bare";
        else
            return true;

        return false;
    }

    /// <summary>
    /// One text answered by an agent that can do nothing: no tools, no settings files, no connector, no slash
    /// commands, no saved session, and an environment with no Hatch key and no forge token. Deliberately not
    /// <see cref="Base"/>, which adds the checkout, the effort and the way to <c>hatch</c>. The prompt goes on stdin.
    /// </summary>
    public ProcessStartInfo BuildPass(PassRequest request, string directory)
    {
        var start = new ProcessStartInfo
        {
            FileName = Bin,
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };

        foreach (var arg in new[]
        {
            "-p", "--model", request.Model, "--permission-mode", "dontAsk", ToolsFlag, "",
            "--setting-sources", "", "--strict-mcp-config", "--disable-slash-commands",
            "--no-session-persistence", "--output-format", "stream-json", "--verbose",
        })
            start.ArgumentList.Add(arg);

        // The CLI's own sign-in (CLAUDE_CODE_OAUTH_TOKEN, ANTHROPIC_API_KEY) stays: it is how the pass is answered.
        // PATH stays too: with no tools the agent cannot run `hatch`, and that is the guarantee.
        start.Environment[ConnectorsVariable] = "false";
        foreach (var name in start.Environment.Keys.ToList())
            if (name.StartsWith("HATCH_", StringComparison.OrdinalIgnoreCase) ||
                PassStripped.Contains(name, StringComparer.OrdinalIgnoreCase))
                start.Environment.Remove(name);

        return start;
    }

    public ITurnReader CreatePassReader(PassRequest request) => new ConversationTurnReader();

    public ProcessStartInfo BuildConversationTurn(ConversationTurnRequest request)
    {
        if (request.Writes) return BuildWritingTurn(request);

        // dontAsk, never bypassPermissions: print mode has nobody to answer a
        // prompt, so anything the allow-list does not name is refused outright.
        var start = Base(new SessionRequest(
            request.Directory, request.Model, request.Effort, request.Prompt, Quiet: false,
            AddDirs: request.AddDirs, DeniedTools: ConversationDenied(Settings.UserFolder()),
            Settings: request.Settings));

        start.ArgumentList.Add("-p");
        start.ArgumentList.Add("--permission-mode");
        start.ArgumentList.Add("dontAsk");

        // Variadic flags: each its own flag and value, and nothing positional
        // after them - the prompt goes on stdin.
        start.ArgumentList.Add(ToolsFlag);
        start.ArgumentList.Add("Read,Grep,Glob,Bash");
        foreach (var rule in ConversationAllowed)
        {
            start.ArgumentList.Add("--allowedTools");
            start.ArgumentList.Add(rule);
        }

        // The checkout's own settings allow commands that write the board, and a
        // person's settings merge in the same way: load none, and no connector.
        start.ArgumentList.Add("--setting-sources");
        start.ArgumentList.Add("");
        start.ArgumentList.Add("--strict-mcp-config");
        start.Environment[ConnectorsVariable] = "false";

        start.ArgumentList.Add(request.Resume ? "--resume" : "--session-id");
        start.ArgumentList.Add(request.AgentSessionId);

        start.ArgumentList.Add("--output-format");
        start.ArgumentList.Add("stream-json");
        start.ArgumentList.Add("--verbose");
        start.ArgumentList.Add("--include-partial-messages");

        AppendInstructions(start, request);

        start.Environment[Cli.ConversationVariable] = request.ConversationId;
        start.Environment.Remove(Cli.SessionIssueVariable);

        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;

        return start;
    }

    /// <summary>
    /// A turn in a conversation that holds the machine (HA-3605): an unattended session's own start,
    /// <see cref="BuildHeadless"/>, which loads the repository's settings so each CLAUDE.md is read,
    /// with the conversation's flags on top. The <c>.env</c> files and the settings folder stay
    /// refused to Read. The working directory is still the temporary folder, so a resume finds its session.
    /// </summary>
    private ProcessStartInfo BuildWritingTurn(ConversationTurnRequest request)
    {
        var start = BuildHeadless(new SessionRequest(
            request.Directory, request.Model, request.Effort, request.Prompt, Quiet: false,
            AddDirs: request.AddDirs, DeniedTools: ConversationDenied(Settings.UserFolder()),
            Settings: request.Settings));

        start.ArgumentList.Add(request.Resume ? "--resume" : "--session-id");
        start.ArgumentList.Add(request.AgentSessionId);
        start.ArgumentList.Add("--include-partial-messages");

        AppendInstructions(start, request);

        start.Environment[Cli.ConversationVariable] = request.ConversationId;
        start.Environment.Remove(Cli.SessionIssueVariable);

        return start;
    }

    private static void AppendInstructions(ProcessStartInfo start, ConversationTurnRequest request)
    {
        if (request.Instructions is not { Length: > 0 } instructions) return;

        start.ArgumentList.Add("--append-system-prompt");
        start.ArgumentList.Add(instructions);
    }

    public ITurnReader CreateTurnReader(ConversationTurnRequest request) => new ConversationTurnReader(request.Directory);

    private static bool ExportsCacheLifetime(IDictionary<string, string?> environment) =>
        OtherPromptCacheVariables.Prepend(PromptCacheTtlVariable).Any(name =>
            !string.IsNullOrEmpty(environment.TryGetValue(name, out var value) ? value : null));

    public ProcessStartInfo BuildAttached(SessionRequest request)
    {
        // No bypassPermissions - there is somebody here to answer a prompt, and
        // the grant the unattended path makes exists only because in print mode
        // there is not.
        //
        // And the prompt is an argument rather than stdin, because stdin is the
        // terminal: it is what the operator is about to type into.
        var start = Base(request);
        start.ArgumentList.Add(request.Prompt);
        return start;
    }

    public IAgentStreamReader CreateReader(string root, RunFacts facts, string model) => new StreamRender(root, facts, ResumeCommand, model);

    public string? ReadClosing(string json) => StreamRender.Closing(json);

    public string ResumeCommand(string sessionId) => $"claude --resume {sessionId}";

    public IAgentHooks? WriteHooks(string temp, string key, string hatch, string? rtk) => SessionHooks.Write(temp, key, hatch, rtk);

    public UsageLimit.Recognised? RecogniseLimit(string? said, DateTimeOffset endedAt, TimeZoneInfo? runnerZone = null) =>
        UsageLimit.Recognise(said, endedAt, runnerZone);

    public ModelRefusal.Recognised? RecogniseModelRefusal(string? said, DateTimeOffset endedAt, TimeZoneInfo? runnerZone = null) =>
        ModelRefusal.Claude(said, endedAt, runnerZone);

    public AuthFailure.Recognised? RecogniseAuthFailure(string? said) => AuthFailure.Claude(said);

    /// <summary>
    /// What <see cref="MachineFacts.ReadAsync"/> read once at process start.
    /// Where a verdict from an earlier process already names this version, the
    /// latch is set from it rather than left for a probe to rediscover - see
    /// HA-2205.
    /// </summary>
    public void NoteCliVersion(string? version)
    {
        _cliVersion = version;
        if (version is null) return;

        var path = verdictPath ?? UsageProbeVerdict.Path();
        if (UsageProbeVerdict.Read(path) is not { } verdict || !string.Equals(verdict.Version, version, StringComparison.Ordinal))
            return;

        _probeCostly = true;
        _saidCostly = true;
        var cost = verdict.CostUsd is { } usd ? $", {Format.Spent(usd)}" : ", no cost recorded";
        _offReason = $"/usage already known to cost a turn on {version}{cost} - remembered from a previous run, no probe this run";
        warn?.Invoke($"hatch: {_offReason}");
    }

    public async Task<IReadOnlyList<string>?> ProbeAsync(string tempDirectory, CancellationToken ct)
    {
        if (_probeCostly)
        {
            if (!_saidCostly)
            {
                warn?.Invoke("hatch: probe skipped - /usage was taken as a model turn earlier this run");
                _saidCostly = true;
            }

            return null;
        }

        using var process = new Process { StartInfo = ProbeStart(tempDirectory) };
        process.Start();

        // Nothing is written to it - the prompt is the `-p` argument - so it
        // is closed at once, which is what saves the seconds the CLI would
        // otherwise spend waiting on a stdin nobody closed.
        process.StandardInput.Close();

        var lines = new List<string>();
        var reading = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                lines.Add(line);
        }, CancellationToken.None);

        // Its stderr is the runner's console otherwise, under the readout.
        var errors = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line)
                warn?.Invoke(line);
        }, CancellationToken.None);

        using var timeout = new CancellationTokenSource(ProbeCeiling);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            Stop(process);
        }

        await Task.WhenAll(reading, errors).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);

        warn?.Invoke($"hatch: /usage probe exited {process.ExitCode}, {lines.Count} line(s)");

        if (UsageReport.Turns(lines) > 0)
        {
            _probeCostly = true;
            _saidCostly = true;
            var cost = UsageReport.Cost(lines);
            _offReason = $"the CLI took /usage as a model turn rather than a local command, {Format.Spent(cost)} - no further probes this run";
            warn?.Invoke($"hatch: {_offReason}");
            if (_cliVersion is not null) new UsageProbeVerdict(_cliVersion, cost).Write(verdictPath ?? UsageProbeVerdict.Path());
            return null;
        }

        return lines;
    }

    /// <summary>The <c>/usage</c> spawn <see cref="ProbeAsync"/> starts, pinned here so its argv can be read without actually spawning the CLI.</summary>
    internal ProcessStartInfo ProbeStart(string tempDirectory)
    {
        var start = new ProcessStartInfo
        {
            FileName = Bin,
            WorkingDirectory = tempDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("-p");
        start.ArgumentList.Add("/usage");
        start.ArgumentList.Add("--output-format");
        start.ArgumentList.Add("stream-json");
        start.ArgumentList.Add("--verbose");
        start.ArgumentList.Add("--max-turns");
        start.ArgumentList.Add("1");
        return start;
    }

    /// <summary>
    /// The binary to spawn, which is only known once <see cref="CanSpawn"/> has
    /// said there is one. A caller that skipped the question is a bug, and
    /// spawning whatever <c>PATH</c> happens to offer would hide it.
    /// </summary>
    private string Bin => _bin
        ?? throw new InvalidOperationException("CanSpawn was never asked, so there is no claude CLI to spawn");

    internal ProcessStartInfo Base(SessionRequest request)
    {
        var start = new ProcessStartInfo
        {
            FileName = Bin,
            WorkingDirectory = request.Root,
            UseShellExecute = false,
        };

        // The prompt this session is about to be handed names `hatch` commands,
        // so the word has to resolve inside it. See Reach. Its calls name the
        // runner that dispatched it, not the person the checkout belongs to.
        Reach.OnPath(start.Environment, Reach.OwnDirectory(Environment.ProcessPath));
        Reach.ToHatch(start.Environment, request.Settings);
        if (request.Unsigned) Reach.Unsigned(start.Environment);

        start.ArgumentList.Add("--model");
        start.ArgumentList.Add(request.Model);
        start.ArgumentList.Add("--effort");
        start.ArgumentList.Add(request.Effort);
        start.ArgumentList.Add("--add-dir");
        start.ArgumentList.Add(request.Root);
        foreach (var dir in request.AddDirs)
        {
            start.ArgumentList.Add("--add-dir");
            start.ArgumentList.Add(dir);
        }

        foreach (var rule in request.DeniedTools)
        {
            start.ArgumentList.Add("--disallowedTools");
            start.ArgumentList.Add(rule);
        }

        return start;
    }

    /// <summary>
    /// The whole tree, because a session has spawned tools of its own and a
    /// lease that is over should not leave a `make test` running for four more
    /// minutes on a ticket somebody else now holds.
    /// </summary>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or SystemException)
        {
            // It ended between the question and the answer, which is the
            // outcome that was being asked for.
        }
    }

    /// <summary>
    /// The CLI that runs the increment.
    /// </summary>
    /// <remarks>
    /// No search of an editor extension's bundle, though a binary does live in
    /// one: it is an implementation detail of a program that updates itself
    /// weekly, and a loop built on that path breaks on somebody else's release
    /// schedule. Install the CLI, or name it once in <c>HATCH_CLAUDE_BIN</c>.
    /// </remarks>
    private static bool TryFind(string? configured, out string bin, out string refusal)
    {
        refusal = "";

        if (!string.IsNullOrWhiteSpace(configured))
        {
            bin = configured;
            if (File.Exists(bin)) return true;

            refusal = $"hatch: HATCH_CLAUDE_BIN is not there: {bin}";
            return false;
        }

        bin = "claude";
        if (Reach.Find("claude", Environment.GetEnvironmentVariable("PATH")) is { } found)
        {
            bin = found;
            return true;
        }

        refusal = string.Join('\n',
            "hatch: no claude CLI on PATH.",
            "",
            "  Install it, or point at one you have:",
            "      export HATCH_CLAUDE_BIN=/path/to/claude",
            "",
            "  The binary inside an editor extension's directory will work, but it moves",
            "  with every update - name it here and expect to rename it, or install the",
            "  standalone CLI and forget about it.");
        return false;
    }
}

/// <summary>Claude's own hook-answer shapes, reproduced from <see cref="InboxCommand"/>.</summary>
internal sealed class ClaudeHookOutputWriter : IHookOutputWriter
{
    public string WriteStop(string text) =>
        JsonSerializer.Serialize(new StopBlock("block", text), HatchJson.Default.StopBlock);

    public string WritePostToolUse(string text) =>
        JsonSerializer.Serialize(
            new PostToolUseOutput(new PostToolUseContext("PostToolUse", text)), HatchJson.Default.PostToolUseOutput);
}
