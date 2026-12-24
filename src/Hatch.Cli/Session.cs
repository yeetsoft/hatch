namespace Hatch.Cli;

/// <summary>What to spawn, and where.</summary>
/// <param name="Quiet">
/// No live rendering. The facts then come from the CLI's own summary instead -
/// one object at the end carrying the session id, the cost, and the last thing
/// the session said.
/// </param>
/// <param name="AddDirs">
/// Every other checkout the dispatch's project binds and this runner holds, so
/// a session can reach a sibling repository without leaving <see cref="Root"/>.
/// </param>
/// <param name="HookSettings">
/// A settings file, outside every checkout, declaring the hooks that carry a
/// message sent while the session works into its context. Null where nobody is
/// to be spoken to that way - an attached session has a person at the keyboard.
/// </param>
/// <param name="DeniedTools">
/// The playbook's own limit on what the session may reach for, carried to the
/// spawned process as one <c>--disallowedTools</c> rule per entry. Empty where
/// the playbook denies nothing.
/// </param>
/// <param name="SessionId">
/// A session id the agent is to use, minted by its stream reader before the
/// spawn. Null for an agent that chooses its own (Claude).
/// </param>
/// <param name="Settings">
/// The settings this runner resolved for itself, carried in so
/// <see cref="Reach.ToHatch"/> can export <c>HATCH_BASE</c>/<c>HATCH_KEY</c>
/// to the spawned process, which is how the session is the same runner. Null
/// exports nothing.
/// </param>
public sealed record SessionRequest(
    string Root, string Model, string Effort, string Prompt, bool Quiet,
    IReadOnlyList<string>? AddDirs = null, string? HookSettings = null,
    IReadOnlyList<string>? DeniedTools = null, string? SessionId = null,
    Settings? Settings = null)
{
    public IReadOnlyList<string> AddDirs { get; init; } = AddDirs ?? [];
    public IReadOnlyList<string> DeniedTools { get; init; } = DeniedTools ?? [];

    /// <summary>
    /// The commits this session makes are to be unsigned, because the machine
    /// cannot sign and the project allows it: the adapter sets <c>commit.gpgsign</c>
    /// and <c>tag.gpgsign</c> false in the session's environment - see <see cref="Reach.Unsigned"/>.
    /// </summary>
    public bool Unsigned { get; init; }

    /// <summary>
    /// The key of the issue this session was spawned for, exported as
    /// <c>HATCH_SESSION_ISSUE</c> so the <c>hatch</c> the session runs can tell
    /// it is a loop session and not a person's shell. Null for a spawn with no
    /// issue (the agent health check): the variable is removed there.
    /// </summary>
    public string? Issue { get; init; }
}

/// <param name="Output">Everything the CLI wrote, on a quiet run. Empty on a streamed one, which was rendered as it arrived.</param>
/// <param name="Stderr">The last lines the CLI wrote to its standard error, raw. Null reads as none.</param>
/// <param name="Stray">The last lines of its standard output that were not a JSON object - what a CLI says when it dies before it streams anything. Null reads as none.</param>
public sealed record SessionResult(
    int ExitCode, string Output, IReadOnlyList<string>? Stderr = null, IReadOnlyList<string>? Stray = null)
{
    public IReadOnlyList<string> Stderr { get; init; } = Stderr ?? [];
    public IReadOnlyList<string> Stray { get; init; } = Stray ?? [];
}

/// <summary>
/// The spawn, behind an interface so that everything around it - the claim, the
/// heartbeat, what happens when a lease is lost - can be tested without a CLI,
/// an API key or four minutes of wall clock.
/// </summary>
public interface ISessionRunner
{
    /// <summary>
    /// Runs one increment's session. Cancelling kills it, which is what a
    /// refused heartbeat does.
    /// </summary>
    /// <param name="onStarted">
    /// Called once, with the child's pid and when that process started, as soon
    /// as it is running - the only place either is visible, since the process
    /// is local to the spawn. Not called where the child's start time cannot be
    /// read, which is a child that has already gone.
    /// </param>
    Task<SessionResult> RunAsync(
        SessionRequest request, Action<string>? onLine, CancellationToken ct, Action<int, DateTime>? onStarted = null);

    /// <summary>
    /// The same ticket, the same playbook, the same budget, in a session
    /// somebody is sitting in front of - stdio is the terminal's.
    /// </summary>
    Task<int> AttachAsync(SessionRequest request, CancellationToken ct);

    /// <summary>
    /// One reading-only conversation turn - see <see
    /// cref="AgentSessionRunner.RunTurnAsync"/>. Cancelling kills the process.
    /// </summary>
    Task<TurnResult> RunTurnAsync(ConversationTurnRequest request, Action<TurnPiece> onPiece, CancellationToken ct);

    /// <summary>
    /// One text put to an agent with no tools, no connector, no settings files, no key and no checkout, and
    /// its answer in <see cref="TurnResult.Said"/>. Capped, then killed; cancelling kills it at once.
    /// An agent that cannot be started that bare answers with a refusal and spawns nothing.
    /// </summary>
    Task<TurnResult> RunPassAsync(PassRequest request, CancellationToken ct);

    /// <summary>
    /// Whether there is anything to spawn, and the sentence saying why not.
    /// Asked before a claim is taken: an increment that cannot start should not
    /// take a ticket off the board to find that out.
    /// </summary>
    bool CanSpawn(out string refusal);
}

/// <summary>
/// Asked between sessions, of the CLI's own login, rather than out of any
/// session's stream - see <see cref="UsageReport"/> and the decisions on
/// HA-173. Its own interface rather than a third method on <see
/// cref="ISessionRunner"/>, so a fake that never probes is not made to answer
/// a question most tests never ask.
/// </summary>
public interface IUsageProbe
{
    /// <summary>
    /// The probe's raw stream-json lines, for <see cref="UsageReport.Parse"/>
    /// to read - or null where there is nothing to read: the guard has already
    /// switched probing off for this process, or the CLI never answered.
    /// </summary>
    Task<IReadOnlyList<string>?> ProbeAsync(string tempDirectory, CancellationToken ct);

    /// <summary>
    /// The console's own sentence for why probing has latched off for this
    /// CLI version, or null while it has not.
    /// </summary>
    string? OffReason { get; }
}

/// <summary>
/// Picks the <see cref="ISessionRunner"/> an agent id names - <c>claude</c>
/// behind <see cref="ClaudeAdapter"/>, <c>codex</c> behind
/// <see cref="CodexAdapter"/>, <c>grok</c> behind <see cref="GrokAdapter"/>
/// and <c>ollama</c> behind <see cref="OllamaAdapter"/>, each wrapped in the
/// generic <see cref="AgentSessionRunner"/>. This is what makes
/// <c>HATCH_AGENT</c> and <c>--agent</c> refuse an unknown id before
/// anything is spawned.
/// </summary>
public static class Agents
{
    public static bool Resolve(
        string id, Settings settings, Action<string>? warn,
        out ISessionRunner runner, out IAgentAdapter adapter, out string refusal)
    {
        if (id == "claude")
        {
            adapter = new ClaudeAdapter(settings.ClaudeBin, warn, settings.ClaudeTools);
            runner = new AgentSessionRunner(adapter, warn);
            refusal = "";
            return true;
        }

        if (id == "codex")
        {
            adapter = new CodexAdapter(settings.CodexBin);
            runner = new AgentSessionRunner(adapter, warn);
            refusal = "";
            return true;
        }

        if (id == "grok")
        {
            adapter = new GrokAdapter(settings.GrokBin, warn);
            runner = new AgentSessionRunner(adapter, warn);
            refusal = "";
            return true;
        }

        if (id == "ollama")
        {
            adapter = new OllamaAdapter(settings.OllamaHost, settings.OllamaTiers, warn, settings.CodexBin);
            runner = new AgentSessionRunner(adapter, warn);
            refusal = "";
            return true;
        }

        runner = null!;
        adapter = null!;
        refusal = $"hatch: no such agent \"{id}\" - known: {string.Join(", ", Settings.KnownAgentIds)}";
        return false;
    }
}
