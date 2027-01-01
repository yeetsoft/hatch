using System.Runtime.InteropServices;
using System.Text;
using Hatch.Cli;

// The whole CLI, as one program.
//
// It began as the two commands that spawn an agent - `work` and `go-to-work` -
// because a claim is a lease with a clock on it and none of that could be tested
// in a shell script. AERIE-934 brought the other fifteen across for a different
// reason: an operator who is not in this repository has no scripts/hatch.sh, and
// a tracker that can only be reached from one clone is a tracker for one person.
// So this is `hatch`, installed once and run anywhere, and hatch.sh is a door
// into it. See docs/hatch.md, "Where the loop lives".

try
{
    // The renderer draws a few characters that are not ASCII, and a Windows
    // console left on its default code page turns them into question marks.
    Console.OutputEncoding = Encoding.UTF8;
}
catch (IOException)
{
    // No console attached - a redirected log, or a service. Nothing to set.
}

var say = new Terminal();

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    say.Lines(Usage);
    return args.Length == 0 ? 1 : 0;
}

var command = args[0];
var rest = args[1..];

if (!Program.Commands.Contains(command))
{
    say.Complain($"hatch: no such command \"{command}\" - `hatch --help` lists them.");
    return 1;
}

// What a launcher checking a downloaded build runs - before anything is
// resolved, read or configured, so it answers on a build that has nothing set
// up yet.
if (command == "version") return new VersionCommand(say, new CliRevision()).Run(rest);

// The readme for an agent that has never heard of Hatch: printed or written with
// no key and no board, so it answers before anything is read, like version.
if (command == "readme") return new ReadmeCommand(say).Run(rest);

// A page rendered to a picture needs a browser and nothing from the board, so it
// answers before settings are read, like readme.
if (command == "render") return await new RenderCommand(say, Environment.GetEnvironmentVariable).RunAsync(rest, default);

var environment = Environment.GetEnvironmentVariables()
    .Cast<System.Collections.DictionaryEntry>()
    .ToDictionary(e => (string)e.Key, e => e.Value as string);

// What `hatch install` has put on this machine goes first on PATH - this process's
// own, so the agent, git and every probe inherit it, and `hatch queue` advertises
// a tool installed a moment ago with no restart. Nothing installed, nothing changed.
Detect.ToolchainDirectories = Toolchain.ApplyToProcess(environment);

if (!Program.TryExtractProfile(rest, out var withoutProfile, out var profileArg, out var extractRefusal))
{
    say.Complain(extractRefusal);
    return 1;
}

// Which board a call is aimed at, asked again wherever it matters because `hatch
// use` can move it. It reads settings the way the command will and prints nothing
// when it cannot: the command is the one that says so. Null where nothing names a
// board.
LauncherBoard? LauncherBoardNow()
{
    if (!Settings.TryResolveProfile(profileArg, environment, out _, out var launcherProfile, out _)) return null;

    var launcherRoot = Checkout.Find(environment.GetValueOrDefault("HATCH_ROOT"), Directory.GetCurrentDirectory());
    var launcherEnv = launcherRoot is null ? null : Path.Combine(launcherRoot, "scripts", ".env");

    return Settings.TryLoad(launcherEnv, environment, out var launcherSettings, out _, profileFile: launcherProfile)
        ? new LauncherBoard(launcherSettings.Base, launcherSettings)
        : null;
}

var builtAsLauncher = Launcher.BuildLaunches(typeof(Program).Assembly);

// A download supervises its own loop: before any setting is read or any board is
// called, it runs this same file as the child, hands it the whole argument list
// as it came, and starts it again when it exits 75. See docs/hatch.md, "Where
// the loop lives". Nothing stamped, nothing above it and no -h means no launcher.
if (Launcher.Applies(command, withoutProfile, environment, builtAsLauncher))
    return await Launcher.RunProcessAsync(args, say.Complain, LauncherBoardNow);

// Every other command runs on the build this board was last on, so a person
// typing `hatch` outside a loop gets the build the loop is running. Nothing is
// downloaded, recorded or asked of the network to decide; where there is no
// build to hand on to, or it will not start, this build answers the command.
if (Launcher.HandsOn(command, environment, builtAsLauncher))
{
    string? chosen = null;

    if (Environment.ProcessPath is { } ownFile)
    {
        try
        {
            chosen = Launcher.ChooseBuild(
                LauncherBoardNow(), new BuildStore(Settings.UserFolder()), new CliRevision().Revision, ownFile,
                out var chooseNote);
            if (chooseNote is not null) say.Complain(chooseNote);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Not being able to look is not a reason to refuse the command.
            chosen = null;
        }
    }

    if (chosen is not null && await Launcher.HandOnProcessAsync(args, chosen, say.Complain) is { } handedCode)
        return handedCode;
}

rest = withoutProfile;

string? profileFile = null;
string? profileName = null;
// `use` is how a pointer naming a missing profile gets repaired, so it cannot
// be refused on that pointer; it reads no settings, so it has no layer to build.
if (command is not ("config" or "use"))
{
    if (!Settings.TryResolveProfile(profileArg, environment, out profileName, out profileFile, out var profileRefusal))
    {
        // Mirrors the origin-refusal shape below (the TryLoad check further
        // down), inbox exception included - a hook that cannot resolve its
        // profile fails the same silent way one that cannot load settings does.
        if (command == "inbox") return 0;
        say.Complain(profileRefusal);
        return 1;
    }
}
else if (command == "config" && profileArg is not null && Settings.ValidProfileName(profileArg))
{
    // config never calls TryResolveProfile - an explicit name here may not
    // exist yet (HA-1464 creates it) and TryResolveProfile refuses exactly
    // that case on purpose. Guard the shape only, never existence.
    profileFile = Settings.ProfilePath(profileArg);
}

// Where the increment happens. hatch.sh names it, because it knows where it
// lives; a runner started by hand finds it by walking up from wherever it was
// started, which is what every other tool in a repository does. Not every
// runner has one: a loop with no checkout of its own is served entirely by
// --repo or HATCH_REPOS, discovered below once Settings has loaded.
var here = Directory.GetCurrentDirectory();
var root = Checkout.Find(environment.GetValueOrDefault("HATCH_ROOT"), here);

// This checkout's own settings, at higher precedence than the per-user file, so
// a repository that pins its own origin keeps it. Absent outside one - a loop
// with no standing checkout reads the exported layer and the per-user file
// only.
var checkoutEnv = root is null ? null : Path.Combine(root, "scripts", ".env");

// A member of a set (HATCH_SET_SLOT of 2 or more) stands in no checkout of its
// own: it serves the workspace it is handed and nothing else. It still reads
// this checkout's scripts/.env above - that is where the origin and key live.
var memberSlot = RunnerSet.SlotFrom(environment);

// `config` is the one command that has to run before there is anything to
// require, so it reads the layers itself rather than through a load that would
// refuse for want of the origin it is there to ask for.
if (command == "config")
{
    return await new ConfigCommand(
            say, new Input(), environment, checkoutEnv, Root: root,
            ProfileName: profileArg, ProfilePath: profileFile)
        .RunAsync(rest, CancellationToken.None);
}

// Two local files and no board, so it too has to work with nothing configured.
if (command == "use") return new UseCommand(say).Run(rest);

// Reads the checkout and the machine-bound layers and nothing on the board, so
// a bare machine with no origin configured can still render a Dockerfile.
if (command == "image")
{
    return new ImageCommand(say)
    {
        Root = root,
        Fold = Settings.Layers(checkoutEnv, environment, profileFile: profileFile),
    }.Run(rest);
}

// Reads the machine-bound layers and nothing on the board, so a bare machine can
// install a toolchain. It refuses a bad HATCH_INSTALL itself, in the words TryLoad uses.
if (command == "install")
{
    return await new InstallCommand(say)
    {
        Fold = Settings.Layers(checkoutEnv, environment, profileFile: profileFile),
    }.RunAsync(rest, CancellationToken.None);
}

if (!Settings.TryLoad(checkoutEnv, environment, out var settings, out var missing, profileFile: profileFile))
{
    // A hook that fails is a session that is told so. Nothing to ask, nothing
    // said: the message stays unread and a later step asks again.
    if (command == "inbox") return 0;

    say.Complain(missing);
    return 1;
}

// A loop's name is its key's, so a loop without a key has none to run as. Said
// here, before the host branch below, so a set is refused as a lone runner is,
// and before any lock, claim or request.
if (LoopKey.Refuses(command, rest, settings))
{
    say.Complain(LoopKey.Refusal);
    return 1;
}

// Before the checkouts are discovered, because that says things - a stray
// under HATCH_REPOS is a line on standard output - and a hook's standard output
// is a document the session parses. `inbox` prints JSON or nothing.
if (command == "inbox")
{
    if (!Agents.Resolve(
        settings.Agent, settings, say.Complain, out _,
        out var inboxAdapter, out var inboxRefusal))
        return 0;

    using var hooked = new HatchClient(settings);
    return await new InboxCommand(new Board(hooked), say, Console.In, TimeProvider.System, inboxAdapter.HookOutput)
        .RunAsync(rest, CancellationToken.None);
}

// After `inbox`, whose output is a document the session parses.
if (settings.KeyNote is { } keyNote) say.Complain(keyNote);

// The handed --workspace is applied before the first discovery, not left for
// go-to-work to apply: discovery names the checkout, and the default workspace
// would be slot 1's, claimed by a member that never served it.
if (memberSlot is { } slot)
{
    settings = RunnerSet.ForMember(settings);
    if (RunnerSet.WorkspaceFrom(rest) is { } handed)
        settings = settings.WithWorkspace(settings.WorkspaceFor(handed).Workspace, defaulted: false);
    say.Line($"hatch: runner {slot} of a set - serves its own workspace only");
}

// Every way out through one door. A signal that is not handled kills the
// process outright, and the increment that ends in an interrupt is exactly the
// one whose claim most needs letting go of - so both are caught, the token is
// cancelled, and the release happens on the way out of the `finally` the
// commands already have. A second one is left to the runtime: somebody pressing
// it twice means now.
using var cancelling = new CancellationTokenSource();
var caught = 0;
long caughtAt = 0;
var launchedBy = LauncherLink.From(environment);

using var interrupt = Handle(PosixSignal.SIGINT);
using var terminate = Handle(PosixSignal.SIGTERM);

// The terminal a loop runs in closing - a window shut, a session hung up on -
// raises this on the platforms that have it, and .NET raises it for a closed
// console window on Windows too. Handled the same way SIGINT is: the claim
// most needs letting go of is the one held when nobody is watching any more.
using var hangup = Handle(PosixSignal.SIGHUP);

// A set: `--runners <n>` of 2 or more makes this process the host of n runners
// on this machine, the first this checkout as it is today and the rest clones of
// their own, and it ends them together. It holds no lock, claim or board client
// itself - each child does - so it returns before any of that is built. -h goes
// on to go-to-work's own usage, and a member never hosts a set of its own.
var runners = 1;

// What the incarnation before this one handed on, if there was one: here only
// the log it was writing, so a restart appends to the same file.
var nightStatePath = environment.GetValueOrDefault("HATCH_NIGHT_STATE");
var carried = NightState.Read(nightStatePath);

if (command is "go-to-work" or "do-my-work")
{
    if (!RunnerSet.TryExtract(rest, out rest, out runners, out var runnersRefusal))
    {
        say.Complain(runnersRefusal);
        return 1;
    }

    if (runners > 1 && memberSlot is null && !Hatch.Cli.Usage.Wanted(rest))
    {
        // The host writes the set's one log; the members write none, and their
        // lines reach it prefixed with their slot. A restart hands the path on
        // through the bare state path, which no member uses.
        using var hostLog = RunLog.Open(say, settings.LogDirectory, command, "set", TimeProvider.System, carried?.LogPath);
        if (hostLog is not null) say = hostLog;

        var code = await RunnerSet.RunAsync(
            command, runners, rest, profileArg, settings, environment, new ProcessSetLauncher(), say.Line,
            cancelling.Token);

        if (code == GoToWorkCommand.RestartExitCode)
            new NightState { LogPath = hostLog?.Path }.Write(nightStatePath);

        return code;
    }
}

// The standing checkout, if there is one, then every checkout HATCH_REPOS
// names - refused here, before any lock is taken and before anything is
// claimed, uniformly for all sixteen commands: a misconfigured HATCH_REPOS is
// exactly as broken for `hatch board` as for the loop. `work` and
// `go-to-work` may override this list with their own --repo, below.
if (!Checkouts.TryDiscoverServing(
        memberSlot is null ? root : null, settings.Repos, settings.Workspace, settings.WorkspaceDefaulted,
        out var checkouts, out var strays, out var badRepo, out var servedWorkspace, out var workspaceNote))
{
    say.Complain(badRepo);
    return 1;
}

if (workspaceNote is not null) say.Complain(workspaceNote);
settings = settings.WithWorkspace(servedWorkspace, settings.WorkspaceDefaulted);

foreach (var stray in strays)
    say.Line($"hatch: {stray} - not a checkout, and nothing under it is one either; left alone");

// The standing checkout's path when there is one, otherwise the first named
// checkout's - not "the checkout the process is standing in" any more.
var primaryRoot = Checkouts.NamingRoot(checkouts, settings.Workspace, here);
var readsName = command is "work" or "go-to-work" or "do-my-work" or "queue" or "recuse" or "standby";
string? runnerName;
var isLoop = command is "work" or "go-to-work" or "do-my-work";
try
{
    // A loop waits for a board that is not answering rather than exiting: the
    // supervisor ends the night on anything but 75, so an exit here is a night
    // lost to an outage. The rest read once - a person is at the terminal.
    runnerName = readsName
        ? await LoopKey.NameAsync(settings, cancelling.Token, say: say.Complain, waits: isLoop)
        : "";
}
catch (OperationCanceledException)
{
    return 130;
}

// A loop that cannot name itself would claim as nobody. The rest only print or
// post the name, and say nothing where there is none.
if (runnerName is null && isLoop)
{
    say.Complain("hatch: could not read this key's name from /api/me - check the key with `hatch config --show`");
    return 1;
}

runnerName ??= "";

// A lambda rather than say.Complain directly: `say` is reassigned below to a
// LiveTerminal once the readout is known to apply, and a call made after that
// point should still say "waiting" through whichever terminal is current
// rather than the plain one this line started with.
using var client = new HatchClient(
    settings, onWaiting: line => say.Complain(line),
    conversation: HatchClient.ConversationFrom(Environment.GetEnvironmentVariable(Cli.ConversationVariable)));
var board = new Board(client, refusesDangerous: settings.RefusesDangerous);

LiveTerminal? live = null;
KeyReader? keys = null;
LogTerminal? log = null;

try
{
    if (command is "work" or "go-to-work" or "do-my-work")
    {
        // The readout is absent on a redirected log, on TERM=dumb, and on
        // `hatch work -i` - the terminal there belongs to the interactive
        // session, not to this process. Constructed only this late, and inside
        // this try: everything before it can still return without a footer
        // there was never anything to erase.
        var readoutState = new ReadoutState(TimeProvider.System);
        var attached = command == "work" && (rest.Contains("-i") || rest.Contains("--interactive"));
        var noKeys = rest.Contains("--no-keys");

        // Whether a footer is drawn here at all - read once, since it decides
        // both whether a LiveTerminal is built and whether keys are read: a
        // process with no readout has nowhere for a legend to live.
        var drawsReadout = !attached && !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("TERM") != "dumb" &&
            (!OperatingSystem.IsWindows() || WindowsConsole.TryEnableVirtualTerminalProcessing());

        // Constructed unconditionally, same as readoutState - nothing has to
        // ask who is listening. Keys are read only where the readout draws
        // and only when this process's own standard input is itself a
        // terminal - a pipe, a service, or --no-keys reads none.
        var controls = new Controls(keysOn: drawsReadout && !Console.IsInputRedirected && !noKeys);

        if (drawsReadout)
        {
            // A buffer larger than any frame, flushed once per frame, so the
            // terminal is handed a whole redraw at a time; Console.Out would
            // hand it over 256 characters at a time.
            var frames = new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding, bufferSize: 1 << 16)
            {
                AutoFlush = false,
            };

            say = live = new LiveTerminal(
                readoutState, TimeProvider.System, color: Environment.GetEnvironmentVariable("NO_COLOR") is null,
                controls: controls, stdout: frames);
        }

        // The log wraps whichever terminal this run is about to use - the
        // readout's or the plain one - so the screen is unchanged and the file
        // gets every line, the keys-off notice included. Never on `work -i`:
        // the terminal there belongs to the interactive session.
        if (!attached)
        {
            log = RunLog.Open(say, settings.LogDirectory, command, runnerName, TimeProvider.System, carried?.LogPath);
            if (log is not null) say = log;
        }

        if (drawsReadout)
        {
            if (controls.KeysOn) keys = new KeyReader(controls, say, cancelling);
            else if (!noKeys) say.Line("hatch: keys are off — use Ctrl-C or --stop-file to stop this runner");
        }

        if (!Agents.Resolve(
            settings.Agent, settings, say.Complain, out var sessions, out var adapter,
            out var agentRefusal))
        {
            say.Complain(agentRefusal);
            return 1;
        }

        // Once at start, concurrently - a supervisor restart is a new process,
        // so it detects again with no code of its own. An id nobody declared
        // says why once; one an operator declared with HATCH_HAS does not.
        var detection = await Detect.RunAsync(
            Environment.GetEnvironmentVariable("PATH"), Detect.CurrentOs(), Detect.Lookup(environment), Detect.RealProbe, cancelling.Token);
        var baked = Detect.ReadDeclared(ImageCommand.BakedPath, out var bakedProblem);
        if (bakedProblem is not null) say.Complain($"hatch: {bakedProblem}");
        var declaredHas = settings.Has.Concat(baked).ToArray();
        foreach (var id in detection.Missing(declaredHas))
            say.Complain($"hatch: {id} not detected - {detection.Results.First(result => result.Id == id).Why}");
        foreach (var note in detection.FallbackNotes())
            say.Complain($"hatch: {note}");
        var has = detection.Merge(declaredHas);
        board.Has = has;

        // What a repository declares and this machine lacks is installed where there is a recipe, before the
        // first beat advertises the set - so the board does not fold the runner off work it could do. `queue`
        // only reads, so it never gets here. Anything that goes wrong is a line; the board's fold still holds.
        var installs = new InstallSlot();
        var provision = new Provision(say, declaredHas, detection)
        {
            Installs = installs,
            Off = settings.RefusesInstall,
            Environment = environment,
            OnChange = changed => board.Has = changed,
        };
        await ProvisionDeclaredAsync(provision, board, checkouts, say, cancelling.Token);
        has = provision.Has;

        // Once per process, same as detection above - a supervisor restart
        // reads it again rather than carrying it over.
        var machine = await MachineFacts.ReadAsync(adapter, Detect.RealProbe, settings.OllamaHost.IsLocal, cancelling.Token);
        if (adapter is ClaudeAdapter claude) claude.NoteCliVersion(machine.AgentVersion);

        var runtime = new Runtime(
            Settings: settings,
            Board: board,
            Sessions: sessions,
            Adapter: adapter,
            Say: say,
            Root: primaryRoot,
            RunnerName: runnerName,
            Where: Checkout.Where(Checkout.Host(), primaryRoot),
            TempDirectory: Path.GetTempPath(),
            Checkouts: checkouts)
        {
            // Set by the supervisor in scripts/hatch.sh or scripts/hatch.ps1 and
            // by nobody else, which is how a runner started by hand knows there
            // is nothing standing over it to build the new source and run it
            // again. See docs/hatch.md, "What it stops for".
            ProfileName = profileName,
            ActiveProfilePath = Settings.Pinned(profileArg, environment) ? null : Settings.ActiveProfilePath(),
            NightStatePath = nightStatePath,
            Launcher = LauncherLink.From(environment),
            BuildHold = BuildHold.Parse(environment.GetValueOrDefault(BuildHandoff.HoldVariable)),
            BuildNote = environment.GetValueOrDefault(BuildHandoff.NoteVariable),
            LogPath = log?.Path,
            SetDir = environment.GetValueOrDefault(RunnerSet.DirVariable),
            Slot = memberSlot,
            Has = has,
            Provision = provision,
            Installs = installs,
            Machine = machine,
            Readout = readoutState,
            Controls = controls,
            Pins = new GlobalJson(say) { Refusal = GlobalJson.RefusalFor(settings) },
        }.WithGit();

        board.Models = () => runtime.AdvertisedModels() ?? [];
        board.Signing = () => runtime.SigningAnswer();
        board.Forge = () => runtime.ForgeAnswer();
        board.Agent = adapter.Id;

        return command switch
        {
            "work" => await new WorkCommand(runtime).RunAsync(rest, cancelling.Token),
            "go-to-work" => await new GoToWorkCommand(runtime).RunAsync(rest, cancelling.Token),
            // Exactly go-to-work --mine, so the two can never drift apart in
            // which flags they accept. -h is asked of go-to-work's own usage
            // rather than answered by prepending a flag in front of it - Usage.Wanted
            // reads only the first argument, and --mine there would hide the ask.
            _ => await new GoToWorkCommand(runtime).RunAsync(
                Hatch.Cli.Usage.Wanted(rest) ? rest : ["--mine", .. rest], cancelling.Token),
        };
    }

    // `queue` makes no beat; the merged set rides on its dispatch read, so the
    // board folds what this machine cannot run. The other fourteen commands have
    // no use for it.
    Detection? queueDetection = null;
    IReadOnlyList<string> queueDeclaredHas = settings.Has;
    if (command == "queue")
    {
        queueDetection = await Detect.RunAsync(
            Environment.GetEnvironmentVariable("PATH"), Detect.CurrentOs(), Detect.Lookup(environment), Detect.RealProbe, cancelling.Token);
        var baked = Detect.ReadDeclared(ImageCommand.BakedPath, out var bakedProblem);
        if (bakedProblem is not null) say.Complain($"hatch: {bakedProblem}");
        queueDeclaredHas = settings.Has.Concat(baked).ToArray();
    }
    board.Has = queueDetection?.Merge(queueDeclaredHas) ?? [];

    // `queue` and `next` read what a pass would, so they declare what this
    // runner can spawn the way `work` does - without a Runtime, since they spawn
    // nothing. An agent id that does not resolve declares nothing: `work` is
    // where a bad one is refused.
    if (command is "queue" or "next"
        && Agents.Resolve(settings.Agent, settings, null, out _, out var readAdapter, out _))
    {
        var narrowing = new ModelNarrowing();
        board.Models = () => Runtime.Advertised(settings, readAdapter, narrowing, TimeProvider.System.GetUtcNow()) ?? [];
        board.Agent = readAdapter.Id;
    }

    // They read it too, and signing needs no agent: each checkout is asked once,
    // at once, and the worst answer rides on the read. A checkout git is not set
    // to sign in costs nothing; one it is costs a trial signature.
    if (command is "queue" or "next")
    {
        var checks = await Task.WhenAll(checkouts.Select(c => GitSigning.CheckAsync(c.Path, GitSigning.Limit, cancelling.Token)));
        var answer = Runtime.Fold(checks);
        board.Signing = () => answer;

        // And the forge, the same way: once, at once. The board is read quietly for each
        // repository's identity, and a board that cannot be read leaves gh to resolve it
        // from the remotes. A host that cannot be reached is no answer, and sends nothing.
        IReadOnlyList<ProjectDto> bound = [];
        try { bound = await new Board(board.Client.Quiet()).ProjectsAsync(cancelling.Token); }
        catch (HatchException) { }

        var forges = await Task.WhenAll(checkouts.Select(c =>
            new GhForge(c.Path, Runtime.CanonicalOf(c, bound)).CheckSignInAsync(GhForge.Limit, cancelling.Token)));
        var forgeAnswer = Runtime.FoldForge(forges.Where(f => f.State is not null));
        board.Forge = () => forgeAnswer;
    }

    var cli = new Cli(board, say, new Input(), settings, runnerName)
    {
        Checkouts = checkouts,
        Clones = settings.Workspace is not null,
        Has = queueDetection?.Merge(queueDeclaredHas) ?? [],
        SessionIssue = Environment.GetEnvironmentVariable(Cli.SessionIssueVariable) is { } sessionIssue
            && !string.IsNullOrWhiteSpace(sessionIssue) ? sessionIssue.Trim() : null,
        Conversation = HatchClient.ConversationFrom(Environment.GetEnvironmentVariable(Cli.ConversationVariable)),
    };

    return command switch
    {
        "board" => await new BoardCommands(cli).BoardAsync(rest, cancelling.Token),
        "next" => await new BoardCommands(cli).NextAsync(rest, cancelling.Token),
        "queue" => await new BoardCommands(cli).QueueAsync(rest, cancelling.Token),
        "changelog" => await new ChangelogCommand(cli).RunAsync(rest, cancelling.Token),
        "activity" => await new ActivityCommand(cli).RunAsync(rest, cancelling.Token),
        "runners" => await new RunnersCommand(cli).RunAsync(rest, cancelling.Token),
        "standby" => await new StandbyCommand(cli, profileArg, StandbyHosts.ForThisMachine(StandbyHosts.RunProcess)) { LauncherPath = launchedBy?.Path }.RunAsync(rest, cancelling.Token),
        "show" => await new IssueCommands(cli).ShowAsync(rest, cancelling.Token),
        "comments" => await new IssueCommands(cli).CommentsAsync(rest, cancelling.Token),
        "todos" => await new TodosCommand(cli).RunAsync(rest, cancelling.Token),
        "start" => await new IssueCommands(cli).StartAsync(rest, cancelling.Token),
        "takeover" => await new TakeoverCommand(cli).RunAsync(rest, cancelling.Token),
        "local" => await new IssueCommands(cli).LocalAsync(rest, cancelling.Token),
        "move" => await new IssueCommands(cli).MoveAsync(rest, cancelling.Token),
        "comment" => await new IssueCommands(cli).CommentAsync(rest, cancelling.Token),
        "pr" => await new IssueCommands(cli).PrAsync(rest, cancelling.Token),
        "landed" => await new IssueCommands(cli).LandedAsync(rest, cancelling.Token),
        "designed" => await new IssueCommands(cli).DesignedAsync(rest, cancelling.Token),
        "verdict" => await new IssueCommands(cli).VerdictAsync(rest, cancelling.Token),
        "depends" => await new DependsCommand(cli).RunAsync(rest, cancelling.Token),
        "split" => await new SplitCommand(cli).RunAsync(rest, cancelling.Token),
        "area" => await new AreaCommands(cli).RunAsync(rest, cancelling.Token),
        "readiness" => await new ReadinessCommand(cli).RunAsync(rest, cancelling.Token),
        "ladder" => await new LadderCommand(cli).RunAsync(rest, cancelling.Token),
        "numbers" => await new NumbersCommand(cli).RunAsync(rest, cancelling.Token),
        "waiting" => await new WaitingCommand(cli).RunAsync(rest, cancelling.Token),
        "capability" => await new CapabilityCommands(cli).CapabilityAsync(rest, cancelling.Token),
        "serves" => await new CapabilityCommands(cli).ServesAsync(rest, cancelling.Token),
        "attachment" => await new AttachmentCommands(cli).AttachmentAsync(rest, cancelling.Token),
        "change" => await new ChangeCommands(cli).ChangeAsync(rest, cancelling.Token),
        "one-pr" => await new OnePrCommand(cli).RunAsync(rest, cancelling.Token),
        "dangerous" => await new DangerousCommand(cli).RunAsync(rest, cancelling.Token),
        "stopgap" => await new StopgapCommand(cli).RunAsync(rest, cancelling.Token),
        "human-note" => await new HumanNoteCommand(cli).RunAsync(rest, cancelling.Token),
        "pick" => await new PickCommand(cli).RunAsync(rest, cancelling.Token),
        "omit" => await new OmitCommand(cli).RunAsync(rest, cancelling.Token),
        "recuse" => await new RecuseCommand(cli).RunAsync(rest, cancelling.Token),
        "dream" => await new DreamCommand(cli).RunAsync(rest, cancelling.Token),
        "known-failure" => await new KnownFailureCommand(cli).RunAsync(rest, cancelling.Token),
        "trunk" => await new TrunkCommand(cli).RunAsync(rest, cancelling.Token),
        "ask" => await new QuestionCommands(cli).AskAsync(rest, cancelling.Token),
        "questions" => await new QuestionCommands(cli).QuestionsAsync(rest, cancelling.Token),
        "answer" => await new QuestionCommands(cli).AnswerAsync(rest, cancelling.Token),
        "api" => await new ApiCommand(cli).RunAsync(rest, cancelling.Token),
        "runner-credential" => await new CredentialCommand(cli).RunAsync(rest, cancelling.Token),

        // Unreachable: the name was checked against the same table above.
        _ => 1,
    };
}
catch (OperationCanceledException)
{
    return 130;
}
catch (HatchException e)
{
    say.Complain(e.Message);
    return 1;
}
catch (Exception e)
{
    // Everything above this line has already let go of whatever claim it held
    // - every `work` and `go-to-work` path releases in its own `finally`, and
    // a pass in the loop catches its own exceptions before this is ever
    // reached. What is left to do is say what broke, in one line and with no
    // stack trace, and leave with the exit code a supervisor watches for.
    say.Complain($"hatch: {e.GetType().Name}: {e.Message}");
    return 1;
}
finally
{
    // The night is over, one way or another - Ctrl-C, the board asking this
    // runner to stop, a restart onto a newer build, or the run simply ending.
    // Erase the footer so whatever prints after this - the closing tally, the
    // shell's own prompt - scrolls normally with nothing pinned below it.
    live?.Stop();
    keys?.Stop();

    // Last, so nothing above writes to a closed file.
    log?.Dispose();
}

PosixSignalRegistration? Handle(PosixSignal signal)
{
    try
    {
        return PosixSignalRegistration.Create(signal, context =>
        {
            if (Interlocked.Increment(ref caught) > 1)
            {
                // Under a launcher a terminal's Ctrl-C arrives twice, once from the
                // terminal and once passed on by the launcher, and the second must
                // not end a loop that is letting go of a claim.
                if (Launcher.IsRepeat(launchedBy, Interlocked.Read(ref caughtAt), Environment.TickCount64))
                    context.Cancel = true;

                return;
            }

            Interlocked.Exchange(ref caughtAt, Environment.TickCount64);
            context.Cancel = true;
            say.Complain("");
            say.Complain("hatch: stopping - letting go of the ticket first");
            cancelling.Cancel();
        });
    }
    catch (Exception e) when (e is PlatformNotSupportedException or ArgumentOutOfRangeException)
    {
        // Not every signal exists on every platform. The ones that do are
        // caught; the ones that do not were never going to arrive.
        return null;
    }
}

internal partial class Program
{
    /// <summary>
    /// Reads what the board holds of every repository's declared dependencies, keeps the parsed rows of the
    /// checkouts this runner serves, and has <paramref name="provision"/> meet them. A board that will not
    /// answer is one line and the runner carries on: the fold still protects every step.
    /// </summary>
    internal static async Task ProvisionDeclaredAsync(
        Provision provision, Board board, IReadOnlyList<CheckoutEntry> checkouts, Terminal say, CancellationToken ct)
    {
        var remotes = checkouts.Where(c => c.Remote is not null).Select(c => c.Remote!).ToHashSet(StringComparer.Ordinal);
        if (remotes.Count == 0) return;

        DependencyFilesDto stored;
        try
        {
            stored = await new Board(board.Client.Quiet()).DependencyFilesAsync(ct);
        }
        catch (HatchException e)
        {
            say.Complain($"hatch: could not read the board's dependency files, so nothing was installed - {e.Message}");
            return;
        }

        var wanted = stored.Files
            .Where(file => file.State == Provision.ParsedState && remotes.Contains(file.Remote))
            .SelectMany(file => file.Entries)
            .Select(entry => new DeclaredDependency(entry.Id, entry.Version))
            .ToList();

        await provision.EnsureAsync(wanted, ct);
    }

    /// <summary>
    /// The commands something other than a person runs, and no session is ever
    /// told about.
    /// </summary>
    /// <remarks>
    /// Real commands, in <see cref="Commands"/> and in <see cref="Usage"/> like
    /// every other - there is no hidden verb here. What this list is for is the
    /// block in src/Hatch.Web/apps/hatch/docs/the-claudemd-block.md that a friend pastes into their own
    /// repository's <c>CLAUDE.md</c> or <c>AGENTS.md</c>: that block is the contract an agent
    /// works to, and <c>runner-credential</c> is the container entrypoint's
    /// own plumbing (containers/hatch-runner/entrypoint.sh). Naming it there
    /// would be telling every session in the house about a command that prints
    /// a credential, for no work it could ever do with it. <c>inbox</c> is what a
    /// session's hooks call to be handed a message, and marks it read: a session
    /// that knew of it could mark its operator's messages read without reading
    /// them. DocsContractTests
    /// holds both halves of that: the rest are named in the block, and these
    /// are deliberately not.
    /// </remarks>
    public static readonly string[] Internal =
    [
        "runner-credential",
        "inbox",
    ];

    /// <summary>
    /// Every command, in one place - so a name that is not one of them is
    /// refused before anything is loaded, and so the dispatch below and this
    /// list cannot drift apart.
    /// </summary>
    public static readonly string[] Commands =
    [
        "config", "use", "image", "install", "version", "standby", "board", "next", "queue", "changelog", "readme", "render", "activity", "runners", "show", "comments", "todos", "start", "local", "move", "comment", "pr", "landed", "designed",
        "verdict", "depends", "split", "area", "readiness", "ladder", "numbers", "waiting", "capability", "serves", "attachment", "change", "one-pr", "dangerous", "stopgap", "human-note", "pick", "omit", "recuse", "dream", "known-failure", "trunk", "ask", "questions", "answer", "takeover", "api", "work", "go-to-work", "do-my-work",
        .. Internal,
    ];

    /// <summary>
    /// Strips <c>--profile &lt;name&gt;</c> out of <paramref name="args"/> wherever it
    /// appears - before, between or after every other flag - the same way
    /// <c>ConfigCommand.RunAsync</c> strips <c>--here</c>, but value-taking, closer
    /// in shape to <c>WorkCommand</c>'s <c>--repo</c>/<c>--workspace</c> pairs. A
    /// trailing bare <c>--profile</c> with nothing after it is a refusal rather
    /// than a silent drop; repeated <c>--profile</c> leaves the last one standing,
    /// the same as <c>--model</c>/<c>--agent</c> elsewhere.
    /// </summary>
    internal static bool TryExtractProfile(string[] args, out string[] rest, out string? profile, out string refusal)
    {
        var kept = new List<string>(args.Length);
        profile = null;
        refusal = "";

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != "--profile")
            {
                kept.Add(args[i]);
                continue;
            }

            if (i + 1 >= args.Length)
            {
                rest = args;
                refusal = "hatch: --profile takes a name";
                return false;
            }

            profile = args[++i].Trim();
        }

        rest = kept.ToArray();
        return true;
    }

    public static readonly string[] Usage =
    [
        "hatch - the house tracker, from a terminal",
        "",
        "  hatch config                 ask for the origin and the key, and write them",
        "  hatch config --show          what is set, and which layer it came from",
        "  hatch use <name>             make a saved profile the active one",
        "  hatch use                    which profile is active, or <none>",
        "  hatch use --none             ...clear it",
        "  hatch image dockerfile       the Dockerfile this checkout's declared dependencies render to",
        "  hatch image build            build and tag the image that Dockerfile describes",
        "  hatch install dotnet@10.0.100  put a .NET SDK on this machine, with no administrator",
        "  hatch install node@22        put Node.js 22 (with npm) on this machine, the same way",
        "  hatch version                one line of JSON: this build's revision, sequence and launcher version",
        "  hatch board                  the columns, and how many cards in each",
        "  hatch next                   top workable card of \"todo\"",
        "  hatch next \"in progress\"      ...or of any column",
        "  hatch queue                  every card a pass would look at, and why",
        "  hatch queue AER-1            ...under one epic",
        "  hatch queue --mine           ...only your own",
        "  hatch changelog              what shipped, as markdown - the newest 7 days that shipped something",
        "  hatch changelog --days 30 --before 2026-09-01 --project AER --json",
        "  hatch changelog --file       write .hatch/changelog.yml, and say whether it changed",
        "  hatch readme                 print the short readme for an agent new to Hatch",
        "  hatch readme --file          write it to .hatch/README.md, and say whether it changed",
        "  hatch render page.html       render a page to a PNG with the Playwright Chromium, and print its path",
        "  hatch render <url> --out shot.png --width 600 --height 300 --full-page",
        "  hatch activity               one actor's rundown, as markdown - the key's owner, the last 14 days",
        "  hatch activity --actor <name> --days 7 --before 2026-09-12T17:00:00Z --project AER --json",
        "  hatch runners                one line per runner that has spoken lately, most recently heard from first",
        "  hatch runners --json          the endpoint's own answer",
        "  hatch runners refuse          the calling key's own runner's refused models, one per line",
        "  hatch runners refuse <model>...        add each to the list",
        "  hatch runners refuse --lift <model>...  take each off the list",
        "  hatch show AER-12            the brief, plus its comments",
        "  hatch comments AER-12        the thread alone, without the brief you already have",
        "  hatch todos                  the open todos the calling key has, across every list it reaches",
        "  hatch start AER-12           work it yourself: mark it local (no runner takes it), then move it to the implementation column",
        "  hatch local AER-12 [--clear] mark it local; --clear hands it back to the runners",
        "  hatch move AER-12 todo       ...or to any non-terminal column",
        "  hatch comment AER-12 \"sha abc123 on branch aer-12-thing\"",
        "  hatch pr AER-12              where it is being reviewed",
        "  hatch pr AER-12 https://...  ...or say where, having opened one",
        "  hatch pr AER-12 --clear      ...or take it off the one it has",
        "  hatch landed AER-12 [<sha>] [--repo <path>]  on a project that lands on the trunk, the sha it reached",
        "  hatch designed AER-12        end a design session: the design is on the ticket",
        "  hatch verdict AER-12 pass|fail [\"findings\"]  a check session's own verdict",
        "  hatch depends AER-12         what it waits on, and what waits on it",
        "  hatch depends AER-12 AER-11  AER-12 waits on AER-11",
        "  hatch depends AER-12 --remove AER-11        ...no longer",
        "  hatch split AER-12 --waits-for \"question\"  split an epic at its blocker; --plan only looks",
        "  hatch split AER-12 --keep 1,2 --park 3     cut one ticket in two; --plan numbers its criteria",
        "  hatch capability list AER-1  what an ambition needs to be true, and whether it is",
        "  hatch capability list --project AER [--loose]  ...a project's capabilities, with or without an ambition",
        "  hatch capability add AER-1 \"<statement>\" --how \"<how to tell>\" [--name \"<short name>\"]  ...add one; edit, move and remove change it",
        "  hatch capability judge AER-1 <id> holds|does_not_hold|cannot_tell --looked-at \"...\"  record a verdict",
        "  hatch serves AER-5           the capabilities an epic serves",
        "  hatch serves AER-5 7 9       ...replace the set; --none clears it",
        "  hatch attachment add <file> --issue AER-1  upload a file onto an issue, and print the line",
        "  hatch attachment get <id> [--out <path>]   save a file from the board, and print where",
        "  hatch change list AER-1      an ambition's newest change, and its outcomes",
        "  hatch change outcome AER-1 AER-5 carries_on \"...\" --change 412  record one",
        "  hatch one-pr AER-5           whether the story's tasks share its branch and one PR",
        "  hatch one-pr AER-5 on        ...turn it on for this story (or off, or inherit)",
        "  hatch dangerous AER-12 \"why\"  flag it: running its work could destabilise a machine",
        "  hatch dangerous AER-12 --clear  ...clear the flag",
        "  hatch stopgap AER-12 \"what it is\" --cause AER-13  mark a plan that only buys time, with the issue that fixes the cause",
        "  hatch stopgap AER-12 --clear  ...remove the mark (no argument reads it)",
        "  hatch human-note AER-12 --do \"...\" --minutes 20 --with \"...\"  say what a person will do, how long it takes, and what it is done with",
        "  hatch human-note AER-12       ...read the note (--clear removes it)",
        "  hatch pick AER-12 --planning sonnet --coding sonnet:low  the model and effort picked for its moves",
        "  hatch pick AER-12             ...read both picks",
        "  hatch omit AER-12              the runners omitted from it, and where each came from",
        "  hatch omit AER-12 <runner> \"why\"  ...omit one; --lift <runner> lifts it",
        "  hatch recuse AER-12 \"why\"    this runner is wrong for it: not handed it again until it changes column",
        "  hatch dream \"<words>\"        put a half-thought on the Dream Board",
        "  hatch dream \"<words>\" --source <ref> --project AER  ...say where it came from, and which project it leans toward",
        "  hatch area list              the project's areas, each with its capabilities by level (--project)",
        "  hatch area add \"<name>\"      add an area, last among its siblings (--project, --under <id>, --summary)",
        "  hatch area edit <id>         rename an area, or set its summary (--name, --summary)",
        "  hatch readiness              each area's TRL and what stops the next level (--project, --since)",
        "  hatch ladder                 the project's ladder (--project); `ladder propose <file|->` and `ladder proposals` too",
        "  hatch numbers                the numbers posted on each area (--project); `numbers history|post|remove` too",
        "  hatch waiting                what waits on a person, most freed for least time first (--mine, --json, --project)",
        "  hatch known-failure          the project's known failures: checks already failing before any change",
        "  hatch known-failure add \"<name>\" --summary \"...\" --evidence \"...\"  ...record one (--where, --project)",
        "  hatch known-failure retire <id> [\"note\"]  ...retire one that no longer fails",
        "  hatch trunk                  the project's trunk builds, and who is fixing a failing one",
        "  hatch ask AER-12 \"how should retries be scoped?\" --reason user-sees \\",
        "      --recommend \"Per-node: one budget per node, so a slow node cannot starve\" \\",
        "      --option \"Global: one budget for the drain, simpler to reason about\"",
        "  hatch questions              everything waiting on an answer",
        "  hatch questions AER-12       ...or just this ticket's",
        "  hatch answer                 answer them, one at a time, here",
        "  hatch takeover offer         (in a conversation) offer the person this runner's machine, for a fix that needs code",
        "  hatch takeover give-back     (in a conversation) give the machine back, once the person says so",
        "  hatch api GET /api/issues?statusId=2",
        "  hatch api PATCH /api/issues/AER-12 '{\"dueAt\":\"2026-10-01\"}'",
        "  hatch standby install        start this checkout's loop at every sign-in",
        "  hatch standby show           whether that is installed, what it runs, and whether a loop holds the checkout now",
        "  hatch standby remove         forget the login item (a loop already running is not stopped)",
        "",
        "The one the container runner's entrypoint calls, and nobody types:",
        "",
        "  hatch runner-credential <agent>   the credential this Hatch holds for an agent, as NAME=value",
        "",
        "And the one a session's hooks call, and nobody types:",
        "",
        "  hatch inbox AER-12 --hook stop    what was said to the session on it, marked read",
        "",
        "The three that spawn an agent, and the only three that need a checkout or a",
        "workspace to clone into - the one you are standing in, one named with --repo",
        "or HATCH_REPOS, or --workspace or HATCH_WORKSPACE to clone what is missing:",
        "",
        "  hatch work                   one increment on the next thing due",
        "  hatch work AER-12            ...or on this one",
        "  hatch work --under AER-1     ...or on the next thing under one epic",
        "  hatch work --mine            ...or on the next of your own - AER-12 with this is refused",
        "  hatch work -i AER-12         ...in a session you sit in",
        "  hatch work --quiet           ...saying nothing until it is finished",
        "  hatch work --model opus --effort xhigh AER-12",
        "  hatch work --dry-run         print the prompt, spawn nothing",
        "  hatch work --repo /path/to/a/checkout    ...also serve that checkout, repeatable",
        "  hatch work --workspace /clones           ...clone what the board binds, into /clones",
        "  hatch go-to-work             increments, back to back, until told to stop",
        "  hatch go-to-work --once      ...one pass, and out",
        "  hatch go-to-work --standby   ...start paused, until the board's Go to Work runs it",
        "  hatch go-to-work --under AER-1 --interval 300",
        "  hatch go-to-work --max-runs 5 --max-spend 20 --until 08:00",
        "  hatch go-to-work --max-tokens 2M",
        "  hatch go-to-work --max-tokens-per-hour 200k   ...wait, not stop, while the last hour is over it",
        "  hatch go-to-work --stop-file /tmp/stop",
        "  hatch go-to-work --restart-after 60   ...a checkout's loop coming back as a newer build that often",
        "  hatch go-to-work --restart-after 0    ...only when its own source changed",
        "  hatch go-to-work --no-restart         ...never coming back, for any reason",
        "  hatch go-to-work --repo /path/to/a/checkout    ...also serve that checkout, repeatable",
        "  hatch go-to-work --workspace /clones           ...clone what the board binds, into /clones",
        "  hatch go-to-work --mine      ...take only your own tickets, the whole night through",
        "  hatch do-my-work             ...exactly go-to-work --mine, every flag above included",
        "",
        "Every command takes -h for its own usage block.",
        "",
        "Settings, highest first: an exported variable, then scripts/.env in the",
        "checkout you are standing in, then the per-user file `config` writes.",
        "",
        "  HATCH_BASE         https://hatch.<your domain>",
        "  HATCH_KEY          hatch_ak_... A runner's name is its key's, so a loop needs one;",
        "                     the reading commands go without against a Hatch with its wall off",
        "  HATCH_CLAUDE_BIN   the claude CLI, if it is not on PATH",
        "  HATCH_CLAUDE_TOOLS the tools an unattended claude session starts with (default: Bash,Read,",
        "                     Edit,Write,Grep,Glob,Monitor,TaskStop; `default` is claude's full set).",
        "                     With a list, account connectors are off for the session",
        "                     (ENABLE_CLAUDEAI_MCP_SERVERS=false); export it as true to restore them",
        "  HATCH_CODEX_BIN    the codex CLI, if it is not on PATH",
        "  HATCH_GROK_BIN     the grok CLI, if it is not on PATH",
        "  HATCH_AGENT        which agent spawns a session: claude, codex, grok or ollama (default: claude)",
        "  HATCH_BASE_BRANCH  the trunk go-to-work resets to between increments",
        "  HATCH_ROOT         the checkout to work in (default: upwards from here)",
        "  HATCH_REPOS        checkouts a loop with no checkout of its own serves, joined on",
        "                     the platform's path separator (: on Unix, ; on Windows)",
        "  HATCH_WORKSPACE    a directory this runner owns entirely, where it clones every",
        "                     repository the board binds that it has no checkout of;",
        "                     unset means a per-user default, `off` means never clone",
        "  HATCH_LOG          where this runner's log goes: `on` for the `logs` folder beside the",
        "                     per-user file, a directory, or `off`; unset means no log",
        "  HATCH_DANGEROUS    `off` makes this runner refuse work flagged dangerous; `on`, or",
        "                     unset, takes it. Seeds the runner's row once, then the board owns it",
        "  HATCH_INSTALL      `off` makes `hatch install` refuse on this machine; `on`, or unset,",
        "                     lets it put toolchains in the folder beside the per-user file",
        "  HATCH_MODELS       comma-separated models this runner advertises; unset means the",
        "                     agent's default",
        "  HATCH_HAS          comma-separated dependencies (id or id@version) this machine has that",
        "                     detection cannot see; adds to what detection finds, never removes",
        "  HATCH_HEARTBEAT    seconds of silence before the renderer says what it is waiting on",
        "  HATCH_RETRY_SECONDS  seconds a call keeps retrying Hatch, 90 by default, 0 for one try",
        "  HATCH_NIGHT_STATE  where a night's totals are handed to the loop that restarts into;",
        "                     set by scripts/hatch.sh and scripts/hatch.ps1, and by a downloaded",
        "                     hatch's launcher, never by a person",
        "  HATCH_LAUNCHER_VERSION  which version of the launcher started this loop; the launcher sets it",
        "  HATCH_LAUNCHER_PATH     the launcher's own file; the launcher sets it, and a person never does",
        "  HATCH_BUILD_HOLD        builds the launcher will not move to, sha=unix seconds or sha=never; the launcher sets it",
        "  HATCH_BUILD_NOTE        one line the launcher has the child say at start; the launcher sets it",
        "  HATCH_LAUNCHER_HANDOFF  1 on the process a launcher started in its own place, so it does not look again; the launcher sets it",
        "  HATCH_LAUNCHER_RESUME   the night's directory, for a launcher that took over from another; the launcher sets it",
        "  HATCH_RTK          off to keep RTK's Bash hook out of a session where rtk is on PATH",
        "                     (exported only: scripts/.env and `config` are not read for it)",
        "",
        "A go-to-work is restarted by whatever stands over it: a checkout's scripts/hatch.sh",
        "or scripts/hatch.ps1 rebuild its source and run it again when that changes, and a",
        "downloaded hatch launches itself and runs it again when `hatch use` moves the",
        "profile it follows. A hatch started with nothing standing over it restarts nothing:",
        "it is the loop it started as.",
    ];
}
