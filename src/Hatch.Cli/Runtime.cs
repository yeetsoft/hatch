namespace Hatch.Cli;

/// <summary>
/// Everything a command needs that is not one of its own flags: where Hatch is,
/// where the tree is, what this runner is called, and how to spawn a session.
/// </summary>
/// <param name="Heartbeat">
/// How often a claim says it is still here. Null takes the server's TTL, which
/// is what every real run does; a test sets it so a heartbeat happens inside a
/// test rather than in five minutes' time.
/// </param>
public sealed partial record Runtime(
    Settings Settings,
    Board Board,
    ISessionRunner Sessions,
    IAgentAdapter Adapter,
    Terminal Say,
    string Root,
    string RunnerName,
    string Where,
    string TempDirectory,
    IReadOnlyList<CheckoutEntry> Checkouts,
    TimeSpan? Heartbeat = null)
{
    /// <summary>The clock, so a test can put the loop at a particular hour.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// How long a tool call may stay open before the runner stops saying it is
    /// still running, so a test can drive it in short spans. Null is the
    /// agent's own <see cref="IAgentAdapter.ToolCeiling"/>.
    /// </summary>
    public TimeSpan? ToolCeiling { get; init; }

    /// <summary>
    /// Looks for a <c>global.json</c> pin the machine lacks before a development session starts. Null
    /// - nothing checked - unless the process sets one, so a test that does not ask is unchanged. One
    /// reference, so a pin attempted once is not attempted again on the next increment.
    /// </summary>
    public GlobalJson? Pins { get; init; }

    /// <summary>
    /// The install that last failed, or the last one that was fine. A reference, so it survives
    /// <c>runtime with { ... }</c>, and the one <see cref="Provision"/> records in too.
    /// </summary>
    public InstallSlot Installs { get; init; } = new();

    /// <summary>
    /// What a beat says about installing: the id, and why it fails where it does. Null until
    /// something has been checked.
    /// </summary>
    public (string Id, string? Why)? InstallAnswer() => Installs.Answer();

    /// <summary>The model families a pinned id is judged against, so a test can run a second agent.</summary>
    public ModelFamilies Families { get; init; } = ModelFamilies.Default;

    /// <summary>The models this runner has stopped offering. A reference, so it survives <c>runtime with { ... }</c>.</summary>
    public ModelNarrowing Narrowing { get; init; } = new();

    /// <summary>The checkouts that could not sign, held thirty minutes. A reference, so it survives <c>runtime with { ... }</c>.</summary>
    public SigningCache SigningCache { get; init; } = new();

    /// <summary>What each checkout's forge said about this runner's sign-in. A reference, so it survives <c>runtime with { ... }</c>.</summary>
    public ForgeSignInCache ForgeCache { get; init; } = new();

    /// <summary>
    /// Whether this increment's git calls and session are making commits
    /// unsigned: set by the gate, cleared when the pass ends. A reference, so
    /// every workspace the runtime makes reads the one flag.
    /// </summary>
    public UnsignedCommits Unsigned { get; init; } = new();

    /// <summary>
    /// How a checkout is asked whether git can sign there. Replaceable so a test
    /// can say what a machine answered without a signing program to run.
    /// </summary>
    public Func<string, CancellationToken, Task<SigningCheck>> SigningProbe { get; init; } =
        (root, ct) => GitSigning.CheckAsync(root, GitSigning.Limit, ct);

    /// <summary>
    /// Can git sign in <paramref name="root"/>? A checkout that answered
    /// <see cref="Signing.Fails"/> in the last thirty minutes is not asked
    /// again unless <paramref name="fresh"/> says to - the start-up line is.
    /// </summary>
    public async Task<SigningCheck> CanSignAsync(string root, CancellationToken ct, bool fresh = false)
    {
        if (!fresh && SigningCache.Failed(root, Clock.GetUtcNow()) is { } remembered) return remembered;

        var check = await SigningProbe(root, ct);
        SigningCache.Record(root, check, Clock.GetUtcNow());
        return check;
    }

    /// <summary>
    /// Whether this runner's commits are signed, as the board is told on every
    /// beat: the worst over the checkouts it serves that have been asked, and
    /// any clone made under the workspace since. Null until one has been - the
    /// start-up line asks every served checkout, so that is only a runner with
    /// no checkout. The reason is one line, masked and at most
    /// <see cref="RunnerSigning.MaxWhyLength"/> characters.
    /// </summary>
    public (string State, string? Why)? SigningAnswer()
    {
        var served = Checkouts.Select(c => SigningCache.Latest(c.Path)).OfType<SigningCheck>();
        var cloned = Settings.Workspace is { } workspace && !Settings.IsWorkspaceOff(workspace)
            ? SigningCache.LatestUnder(workspace)
            : [];

        return Fold(served.Concat(cloned));
    }

    /// <summary>
    /// The worst of some signing checks, as the board is told: <c>fails</c>, then
    /// <c>off</c>, then <c>works</c>. Null with no check. The reason, beside
    /// <c>fails</c> only, is one line, masked and at most
    /// <see cref="RunnerSigning.MaxWhyLength"/> characters.
    /// </summary>
    public static (string State, string? Why)? Fold(IEnumerable<SigningCheck> checks)
    {
        var answer = RunnerSigning.Worst(checks.Select(c => (
            (string?)(c.State switch { Signing.Works => RunnerSigning.Works, Signing.Fails => RunnerSigning.Fails, _ => RunnerSigning.Off }),
            (string?)c.Why)));
        if (answer is not { } worst) return null;

        // Scrub appends an ellipsis past its own cap, which would make 201.
        var first = (worst.Why ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        var why = worst.State == RunnerSigning.Fails ? Scrub.Lines([first]).FirstOrDefault() : null;
        if (why is { Length: > RunnerSigning.MaxWhyLength }) why = why[..RunnerSigning.MaxWhyLength];
        return (worst.State, why);
    }

    /// <summary>
    /// This process's own build identity, read once off the entry assembly -
    /// see CliRevision.cs. Replaceable so a test can assert what a heartbeat
    /// sends without a stamped assembly to build.
    /// </summary>
    public ICliRevision CliRevision { get; init; } = new CliRevision();

    /// <summary>
    /// What a pinned readout would draw, kept current whether or not a
    /// terminal is actually drawing one - see <see cref="ReadoutState"/>.
    /// </summary>
    public ReadoutState Readout { get; init; } = new();

    /// <summary>
    /// What the keyboard has decided so far - always constructed, nothing has
    /// to ask who is listening, the same remark as <see cref="Readout"/>'s
    /// own. Keys off by default, which keeps every existing test compiling
    /// with the keyboard simply out of the picture.
    /// </summary>
    public Controls Controls { get; init; } = new(keysOn: false);

    /// <summary>
    /// The resolved active-or-named profile's name, not its file. Null with no
    /// profile.
    /// </summary>
    public string? ProfileName { get; init; }

    /// <summary>
    /// The pointer this run follows between increments. Null when
    /// <c>--profile</c> or <c>HATCH_PROFILE</c> pinned the run, and null by
    /// default so a test never reads the machine's own.
    /// </summary>
    public string? ActiveProfilePath { get; init; }

    /// <summary>
    /// Where the named profiles live. Replaceable so a test reads its own
    /// directory rather than the machine's.
    /// </summary>
    public string ProfilesDirectory { get; init; } = Settings.ProfilesDirectory();

    /// <summary>
    /// Where the night's running totals are handed from one incarnation of the
    /// loop to the next. Set by the supervisor in <c>scripts/hatch.sh</c> or
    /// <c>scripts/hatch.ps1</c> and by nobody else, so its absence is how the
    /// runner knows there is no supervisor standing over it and therefore
    /// nothing to restart it.
    /// </summary>
    public string? NightStatePath { get; init; }

    /// <summary>
    /// The launcher above this process, when a downloaded build started it - from
    /// <c>HATCH_LAUNCHER_VERSION</c>. Null under <c>scripts/hatch.sh</c>, which
    /// rebuilds from source, and for a loop started by hand. A loop with a
    /// launcher restarts for <c>hatch use</c> and nothing that needs source.
    /// </summary>
    public LauncherLink? Launcher { get; init; }

    /// <summary>
    /// The builds the launcher will not take just now, from <c>HATCH_BUILD_HOLD</c>.
    /// Empty when there are none, which is every loop but one that has just
    /// been through a failed change of build.
    /// </summary>
    public BuildHold BuildHold { get; init; } = new();

    /// <summary>One line from the launcher about what it decided at the last change of build, from <c>HATCH_BUILD_NOTE</c>; said once at the start.</summary>
    public string? BuildNote { get; init; }

    /// <summary>
    /// The launcher version of this build - what a launcher must be at least for
    /// this child to count it current. A test sets it higher to make the child
    /// newer than its launcher, which <c>Launcher.Version</c> cannot be made.
    /// </summary>
    public int BuildLauncherVersion { get; init; } = Hatch.Contracts.LauncherVersion.Current;

    /// <summary>The file this run's log is being written to, or null where there is none - handed to the next incarnation in the night's state, so a restart appends to it.</summary>
    public string? LogPath { get; init; }

    /// <summary>The directory a runner set's host owns, from <c>HATCH_SET_DIR</c>; null outside a set.</summary>
    public string? SetDir { get; init; }

    /// <summary>This member's slot in a runner set, from <c>HATCH_SET_SLOT</c>; null for slot 1 and for a lone runner.</summary>
    public int? Slot { get; init; }

    /// <summary>What this runner advertises: detected once at start, merged with what it declares.</summary>
    public IReadOnlyList<string> Has { get; init; } = [];

    /// <summary>
    /// Installs what a repository declares and this runner lacks, and holds the set that results; null where
    /// nothing installs (a test, or a command that only reads). Shared by every copy of this record, so a
    /// copy made before an install still sees it.
    /// </summary>
    public Provision? Provision { get; init; }

    /// <summary>What this runner advertises now: <see cref="Has"/> as detected at start, or what <see cref="Provision"/> has made of it since.</summary>
    public IReadOnlyList<string> AdvertisedHas => Provision?.Has ?? Has;

    /// <summary>This process's own OS, arch, agent version, container, username and start time, read once at start.</summary>
    public MachineFacts Machine { get; init; } = MachineFacts.None;

    public int OffsetMinutes => Board.OffsetMinutes(Clock.GetLocalNow());

    public Picker Picker() => new(Board, RunnerName, Where, Say, Checkouts, Root, Settings.BaseBranch, Settings.Workspace, MakeClone, Settings.Agent, Families, Adapter, Narrowing, Clock);

    public Idle Idle(bool mine = false) => new(Board, Say, Checkouts, Settings.Workspace is not null, mine, RunnerName);

    public Increment Increment() => new(Board, Sessions, Adapter, Settings, Say, Checkouts, Readout, TempDirectory, Controls, Workspace, QuietBoard, Clock, ToolCeiling, Pins, Installs);

    /// <summary>
    /// This process, on the board: where it says it is alive and reads back
    /// what it has been asked to do. The key names the runner and the session
    /// is <see cref="Where"/>, the checkout; its claims carry <see cref="Where"/>
    /// too, since one runner's several sessions each hold at most one ticket
    /// at a different <see cref="Where"/>.
    /// </summary>
    public Runners Runners() => new(Board.Client);

    /// <summary>This runner's side of a conversation (HA-3601): take a turn, post pieces, end it.</summary>
    public Conversations Conversations() => new(Board.Client);

    /// <summary>This runner's side of the part's work (HA-4008): take a pass, run it, end it.</summary>
    public Passes Passes() => new(Board.Client);

    /// <summary>
    /// The models a beat advertises: <c>HATCH_MODELS</c> where it was set and
    /// validated for the agent the adapter is, else the adapter's own list,
    /// less any <see cref="Narrowing"/> in force. Null where that list is empty,
    /// so the beat leaves the row's models be - but empty, not null, where every
    /// model is narrowed, since an empty list clears the row's models and null
    /// would leave the stale ones.
    /// </summary>
    public IReadOnlyList<string>? AdvertisedModels() => Advertised(Settings, Adapter, Narrowing, Clock.GetUtcNow());

    /// <summary>
    /// <see cref="AdvertisedModels"/>'s rule without a <see cref="Runtime"/>, for
    /// the commands that read the queue but spawn nothing.
    /// </summary>
    public static IReadOnlyList<string>? Advertised(
        Settings settings, IAgentAdapter adapter, ModelNarrowing narrowing, DateTimeOffset now)
    {
        var chosen = settings.Models is not null && adapter.Id == settings.Agent ? settings.Models : adapter.Models;
        return chosen.Count > 0 ? narrowing.Offered(chosen, now) : null;
    }

    /// <summary>
    /// Asks every checkout this run serves whether git can sign there, at once and
    /// afresh, so <see cref="SigningAnswer"/> has something to say before the first
    /// read a dispatch is judged on.
    /// </summary>
    public async Task<IReadOnlyList<(string Path, SigningCheck Check)>> AskSigningAsync(CancellationToken ct) =>
        await Task.WhenAll(Checkouts.Select(async c => (c.Path, Check: await CanSignAsync(c.Path, ct, fresh: true))));

    /// <summary>
    /// One line for each checkout this run serves where git cannot sign, said at
    /// the start: what git said, and that commits there will be unsigned where a
    /// project allows it. A checkout git can sign in, or is not set to sign in,
    /// is not mentioned. Asked at once rather than in turn, since each failing
    /// one may take the whole limit to answer. Returns every answer, so the start
    /// can ask whether any project could be worked at all.
    /// </summary>
    public async Task<IReadOnlyList<(string Path, SigningCheck Check)>> SayCannotSignAsync(CancellationToken ct)
    {
        var asked = await AskSigningAsync(ct);
        foreach (var (path, check) in asked.Where(a => a.Check.Fails))
            Say.Complain($"hatch: {path} - git cannot sign commits here ({check.Why}), so commits will be unsigned where a project allows it");

        return asked;
    }

    /// <summary>
    /// The same board, quiet - what the idle poll reads with, since it says
    /// nothing about weather today, the way a claim's own heartbeat does not
    /// either. See <see cref="HatchClient.Quiet"/>.
    /// </summary>
    public Board QuietBoard => new(Board.Client.Quiet());

    /// <summary>
    /// How a checkout is made current between increments - one path, and the
    /// base branch to reset it to. Replaceable so a test can assert the order a
    /// pass does things in - the claim, then the reset, then the spawn - without
    /// a remote to fetch from.
    /// </summary>
    public Func<string, string?, IWorkspace> Workspace { get; init; } = (_, _) =>
        throw new InvalidOperationException("no workspace was configured");

    /// <summary>
    /// Where the build on a branch's tip is read from - the checkout's path, then
    /// the board's canonical identity for the repository, null where the project
    /// binds none. Replaceable so a test can say what a build came to without a
    /// forge to ask.
    /// </summary>
    public Func<string, string?, IForge> Forge =>
        (path, canonical) => new WatchedForge(MakeForge(path, canonical), this, path, canonical);

    /// <summary>
    /// The forge as it is made, with nothing watching it: <see cref="Forge"/> wraps what this makes so that
    /// a call that comes back with a reason asks again whether the runner is signed in. Replaceable for
    /// the same reason <see cref="Forge"/> was. <c>Cli.Forge</c> (<c>hatch pr</c> and the commands that
    /// read a forge once) is another seam and stays unwrapped: a command that runs once has no beat to
    /// tell the board on.
    /// </summary>
    public Func<string, string?, IForge> MakeForge { get; init; } = (_, _) =>
        throw new InvalidOperationException("no forge was configured");

    /// <summary>
    /// How a repository this runner has no checkout of is cloned into <see
    /// cref="Hatch.Cli.Settings.Workspace"/> - remote, then path. Replaceable
    /// so a test can assert what a clone was asked for without a network to
    /// clone from.
    /// </summary>
    public Func<string, string, IClone> MakeClone { get; init; } = (_, _) =>
        throw new InvalidOperationException("no clone seam was configured");

    /// <summary>
    /// How the loop reads its own source. Replaceable for the same reason
    /// <see cref="Workspace"/> is: a test says the loop changed underneath
    /// itself without having to change the files it is running from.
    /// </summary>
    public Func<ISelf> Self { get; init; } = () =>
        throw new InvalidOperationException("no source reader was configured");

    /// <summary>
    /// How the checkout's own git history is read, for the narrower check
    /// against the newest commit under its own source (src/Hatch.Cli,
    /// src/Hatch.Contracts) rather than the board. Replaceable so a test can
    /// say what the checkout's history looks like without a real repository
    /// to ask.
    /// </summary>
    public Func<ISourceRevision> SourceRevision { get; init; } = () =>
        throw new InvalidOperationException("no source revision reader was configured");

    /// <summary>
    /// A fresh <see cref="Board"/> over the same key - what <c>--repo</c>
    /// rebuilds when it changes <see cref="Where"/> after this client already
    /// exists. Replaceable so a test can keep talking to its own stub wire
    /// rather than a real one.
    /// </summary>
    public Func<Board> NewBoard { get; init; } = () =>
        throw new InvalidOperationException("no board factory was configured");

    /// <summary>The real ones, over whichever checkout each call names.</summary>
    public Runtime WithGit() => this with
    {
        // A git the checkout's credential refuses is the forge sign-in failing there, said at once:
        // the next beat carries it, and the board stops electing this runner.
        Workspace = (path, baseBranch) => new Workspace(path, baseBranch, Say.Line, Say.Complain, unsigned: Unsigned,
            refused: why => ForgeCache.Record(path, new ForgeSignInAnswer(ForgeSignInStates.Fails, why), Clock.GetUtcNow())),
        MakeForge = (path, canonical) => new GhForge(path, canonical, limits: ForgeLimits, say: Say.Complain),
        Self = () => new LoopSource(Root),
        SourceRevision = () => new GitSourceRevision(Root),
        NewBoard = () => new Board(new HatchClient(Settings, onWaiting: Say.Complain), refusesDangerous: Settings.RefusesDangerous)
        {
            Has = AdvertisedHas,
            Models = () => AdvertisedModels() ?? [],
            Signing = () => SigningAnswer(),
            Forge = () => ForgeAnswer(),
            Agent = Adapter.Id,
        },
        MakeClone = (remote, path) => new GitClone(remote, path),
    };
}
