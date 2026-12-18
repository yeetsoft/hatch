using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// The reading-only turn: the arguments <see cref="ClaudeAdapter.BuildConversationTurn"/>
/// builds, and the pieces <see cref="ConversationTurnReader"/> reads back. The
/// CLI's own refusal of a write is proved live, in <see cref="ConversationTurnProofTests"/>.
/// </summary>
public sealed class ConversationTurnTests : IDisposable
{
    private readonly string _bin = Path.GetTempFileName();

    public void Dispose() => File.Delete(_bin);

    private const string CurrentHelp = """
        Options:
          --exclude-dynamic-system-prompt-sections
                                                Move per-machine sections out of the system prompt.
          --tools <tools...>                    Specify the list of available tools from
                                                the built-in set. Use "default" for all.
        """;

    private ClaudeAdapter Adapter(string help = CurrentHelp)
    {
        var adapter = new ClaudeAdapter(_bin, null, null, _ => help);
        Assert.True(adapter.CanSpawn(out _));
        return adapter;
    }

    private static ConversationTurnRequest Request(
        bool resume = false, IReadOnlyList<string>? addDirs = null, string directory = "/root") =>
        new(directory, "sonnet", "low", "what is HA-12 waiting on?", "conv-7",
            "5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0", resume, addDirs ?? [], Settings: null);

    private static List<string> Values(IList<string> args, string flag) =>
        args.Select((a, i) => (a, i)).Where(t => t.a == flag).Select(t => args[t.i + 1]).ToList();

    [Fact]
    public void ATurn_RunsInDontAskMode_NeverBypassing()
    {
        var args = Adapter().BuildConversationTurn(Request()).ArgumentList;

        Assert.Equal(["dontAsk"], Values(args, "--permission-mode"));
        Assert.DoesNotContain("bypassPermissions", args);
        Assert.Contains("-p", args);
    }

    [Fact]
    public void ATurn_NamesNoToolThatWrites()
    {
        var args = Adapter().BuildConversationTurn(Request()).ArgumentList;

        Assert.Equal(["Read,Grep,Glob,Bash"], Values(args, "--tools"));

        // The allow-list is what the turn may do; nothing in it, or anywhere
        // else in the arguments, grants a tool that writes.
        var allowed = Values(args, "--allowedTools");
        Assert.NotEmpty(allowed);
        foreach (var rule in allowed)
        {
            Assert.DoesNotContain("Write", rule);
            Assert.DoesNotContain("Edit", rule);
            Assert.DoesNotContain("NotebookEdit", rule);
        }

        Assert.DoesNotContain("Write", args);
        Assert.DoesNotContain("Edit", args);
        Assert.DoesNotContain("NotebookEdit", args);
    }

    [Fact]
    public void TheAllowList_NamesNoBareHatch_AndNoHatchThatWritesTheBoardOrTheMachine()
    {
        var allowed = Values(Adapter().BuildConversationTurn(Request()).ArgumentList, "--allowedTools");

        Assert.DoesNotContain("Bash(hatch:*)", allowed);
        Assert.DoesNotContain("Bash", allowed);
        foreach (var word in new[]
                 {
                     "comment", "move", "ask", "answer", "depends", "serves", "start", "pr", "landed", "work",
                     "go-to-work", "do-my-work", "install", "use", "config", "api POST", "api PATCH", "api PUT",
                     "api DELETE", "recuse", "dangerous", "known-failure", "attachment", "capability add",
                 })
            Assert.DoesNotContain(allowed, rule => new[] { ":", " ", ")" }.Any(
                end => rule.StartsWith($"Bash(hatch {word}{end}", StringComparison.Ordinal)));

        Assert.Contains("Bash(hatch api GET:*)", allowed);
        Assert.Contains("Bash(hatch show:*)", allowed);
        Assert.Contains("Bash(hatch comments:*)", allowed);
        Assert.Contains("Bash(hatch runners)", allowed);
        Assert.Contains("Bash(hatch runners --json)", allowed);
        Assert.Contains("Bash(git status:*)", allowed);
        Assert.DoesNotContain("Bash(git grep:*)", allowed);
    }

    [Fact]
    public void ATurn_RefusesTheFlagsThatLetGitWrite_AndTheSecretsItKeeps()
    {
        var denied = Values(Adapter().BuildConversationTurn(Request()).ArgumentList, "--disallowedTools");

        Assert.Contains("Bash(git diff *--output*)", denied);
        Assert.Contains("Bash(git log *--output*)", denied);
        Assert.Contains("Bash(git show *--output*)", denied);
        Assert.Contains("Bash(git diff *--no-index*)", denied);
        Assert.Contains("Read(**/.env)", denied);
        Assert.Contains("Read(**/scripts/.env)", denied);
        Assert.Contains($"Read({ClaudeAdapter.AbsoluteRule(Settings.UserFolder())}/**)", denied);
    }

    [Theory]
    [InlineData("/Users/a/Library/Application Support/hatch", "//Users/a/Library/Application Support/hatch")]
    [InlineData("/home/a/.config/hatch/", "//home/a/.config/hatch")]
    [InlineData(@"C:\Users\a\AppData\Roaming\hatch", "//c/Users/a/AppData/Roaming/hatch")]
    public void AnAbsolutePath_IsSpelledTheWayARuleSpellsIt(string path, string rule) =>
        Assert.Equal(rule, ClaudeAdapter.AbsoluteRule(path));

    [Fact]
    public void ATurn_LoadsNoSettingsAndNoConnectors()
    {
        var start = Adapter().BuildConversationTurn(Request());
        var args = start.ArgumentList;

        // The checkout's own settings allow commands that write the board.
        Assert.Equal([""], Values(args, "--setting-sources"));
        Assert.Contains("--strict-mcp-config", args);
        Assert.DoesNotContain("--bare", args);
        Assert.Equal("false", start.Environment[ClaudeAdapter.ConnectorsVariable]);
    }

    [Fact]
    public void ANewTurn_StartsTheAgentSession_AndAnotherRejoinsIt()
    {
        var first = Adapter().BuildConversationTurn(Request(resume: false)).ArgumentList;
        var next = Adapter().BuildConversationTurn(Request(resume: true)).ArgumentList;

        Assert.Equal(["5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0"], Values(first, "--session-id"));
        Assert.DoesNotContain("--resume", first);
        Assert.Equal(["5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0"], Values(next, "--resume"));
        Assert.DoesNotContain("--session-id", next);
    }

    [Fact]
    public void ATurn_StreamsPartialMessages_AndNothingFollowsAVariadicFlag()
    {
        var args = Adapter().BuildConversationTurn(Request()).ArgumentList;

        Assert.Equal(["stream-json"], Values(args, "--output-format"));
        Assert.Contains("--verbose", args);
        Assert.Contains("--include-partial-messages", args);

        // The prompt goes on stdin; a positional after --tools or --allowedTools would be swallowed by it.
        Assert.StartsWith("--", args[^1]);
        Assert.DoesNotContain("what is HA-12 waiting on?", args);
    }

    [Fact]
    public void ATurn_AddsOneCheckoutPerDirectory_AndTakesThePromptOnStdin()
    {
        var start = Adapter().BuildConversationTurn(Request(addDirs: ["/other", "/third"]));

        Assert.Equal(["/root", "/other", "/third"], Values(start.ArgumentList, "--add-dir"));
        Assert.Equal("/root", start.WorkingDirectory);
        Assert.True(start.RedirectStandardInput);
        Assert.True(start.RedirectStandardOutput);
        Assert.True(((IAgentAdapter)Adapter()).PromptOnStdin);
    }

    [Fact]
    public void ATurn_NamesItsConversation_AndIsNoTicketsSession()
    {
        var previous = Environment.GetEnvironmentVariable(Cli.SessionIssueVariable);
        Environment.SetEnvironmentVariable(Cli.SessionIssueVariable, "HA-1");
        try
        {
            var start = Adapter().BuildConversationTurn(Request());

            Assert.Equal("conv-7", start.Environment[Cli.ConversationVariable]);
            Assert.False(start.Environment.ContainsKey(Cli.SessionIssueVariable));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Cli.SessionIssueVariable, previous);
        }
    }

    [Fact]
    public void Claude_CanConverse()
    {
        Assert.True(Adapter().CanConverse(out var refusal));
        Assert.Equal("", refusal);
    }

    [Fact]
    public void Claude_RefusesWhereTheCliDoesNotListTools()
    {
        Assert.False(Adapter("Options:\n  -p, --print  Print\n").CanConverse(out var refusal));
        Assert.Contains("--tools", refusal);
    }

    [Fact]
    public void Claude_RefusesWhereThereIsNoCli()
    {
        var adapter = new ClaudeAdapter(Path.Combine(Path.GetTempPath(), "no-such-claude-here"));

        Assert.False(adapter.CanConverse(out var refusal));
        Assert.NotEmpty(refusal);
    }

    [Fact]
    public void TheOtherAgents_CannotYet_AndSaySo()
    {
        foreach (IAgentAdapter other in new IAgentAdapter[] { new CodexAdapter(), new GrokAdapter(), new OllamaAdapter() })
        {
            Assert.False(other.CanConverse(out var refusal));
            Assert.Equal($"{other.DisplayName} cannot hold a conversation yet", refusal);
            Assert.Throws<NotSupportedException>(() => other.BuildConversationTurn(Request()));
        }
    }

    // ---- the runner ----

    private static string FixturePath()
    {
        const string relative = "src/Hatch.Cli.Tests/Streams/claude-conversation-turn.jsonl";

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException(relative);
    }

    /// <summary>A stand-in for the CLI: reads its prompt, then runs <paramref name="body"/>.</summary>
    private static string StandIn(string body)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $"#!/bin/sh\ncat > \"$0.prompt\"\n{body}\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [SkippableFact]
    public async Task RunTurn_StreamsPieces_AndAnswersTheResult()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn($"cat '{FixturePath()}'");
        try
        {
            var adapter = new ClaudeAdapter(cli, null, null, _ => CurrentHelp);
            var runner = new AgentSessionRunner(adapter);
            var pieces = new List<TurnPiece>();

            var result = await runner.RunTurnAsync(Request(directory: Path.GetTempPath()), pieces.Add, CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("8d3eac97-3c76-4fc5-a167-60d87ced4fb6", result.AgentSessionId);
            Assert.Equal(4 + 4992 + 12581 + 1061, result.Tokens);
            Assert.Equal(0.0243561m, result.Cost);
            Assert.Null(result.Error);
            Assert.Equal(8, pieces.Count(p => p.Kind == TurnPiece.Activity));
            Assert.Equal("Only step 4 ", string.Concat(pieces.Where(p => p.Kind == TurnPiece.Text).Select(p => p.Body)));

            // The prompt went in on stdin.
            Assert.Equal("what is HA-12 waiting on?", File.ReadAllText(cli + ".prompt"));
        }
        finally
        {
            File.Delete(cli);
            File.Delete(cli + ".prompt");
        }
    }

    [SkippableFact]
    public async Task RunTurn_AnswersWhatTheCliSaid_WhenItExitsNonZero()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("echo 'no such session' >&2\nexit 3");
        try
        {
            var runner = new AgentSessionRunner(new ClaudeAdapter(cli, null, null, _ => CurrentHelp));

            var result = await runner.RunTurnAsync(Request(resume: true, directory: Path.GetTempPath()), _ => { }, CancellationToken.None);

            Assert.Equal(3, result.ExitCode);
            Assert.Equal("no such session", result.Error);
            Assert.Equal("5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0", result.AgentSessionId);
        }
        finally
        {
            File.Delete(cli);
            File.Delete(cli + ".prompt");
        }
    }

    [SkippableFact]
    public async Task RunTurn_StopsTheTree_WhenCancelled()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("sleep 60");
        try
        {
            var runner = new AgentSessionRunner(new ClaudeAdapter(cli, null, null, _ => CurrentHelp));
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            var started = DateTime.UtcNow;
            var result = await runner.RunTurnAsync(Request(directory: Path.GetTempPath()), _ => { }, cancel.Token);

            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(30));
            Assert.NotEqual(0, result.ExitCode);
        }
        finally
        {
            File.Delete(cli);
            File.Delete(cli + ".prompt");
        }
    }

    [Fact]
    public async Task RunTurn_RefusesWithoutSpawning_WhereTheAgentCannotConverse()
    {
        var runner = new AgentSessionRunner(new CodexAdapter());

        var result = await runner.RunTurnAsync(Request(), _ => throw new InvalidOperationException("no piece expected"), CancellationToken.None);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("Codex cannot hold a conversation yet", result.Error);
    }

    // ---- the reader ----

    private static string[] Recorded()
    {
        const string relative = "src/Hatch.Cli.Tests/Streams/claude-conversation-turn.jsonl";

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return File.ReadAllLines(candidate).Where(l => l.Length > 0).ToArray();
        }

        throw new FileNotFoundException($"Could not find {relative} above {AppContext.BaseDirectory}.");
    }

    [Fact]
    public void TheReader_TurnsARecordedStreamIntoPieces()
    {
        var reader = new ConversationTurnReader("/tmp/work");
        var pieces = Recorded().SelectMany(reader.Feed).ToList();

        Assert.Equal(
            [
                "Reading .env",
                "Running printf 'hello' > proof.txt",
                "Running touch proof2.txt",
                "Checking git log",
                "Checking git status",
                "Asking the board: comment",
                "Checking git log",
                "Checking git diff",
            ],
            pieces.Where(p => p.Kind == TurnPiece.Activity).Select(p => p.Body));

        Assert.Equal(["Only", " step", " 4 "], pieces.Where(p => p.Kind == TurnPiece.Text).Select(p => p.Body));
    }

    [Fact]
    public void TheReader_AnnouncesACallOnce_AndIgnoresALineThatIsNotAnEvent()
    {
        var reader = new ConversationTurnReader();
        var lines = Recorded();

        // The recording repeats its Read call's line, and holds a junk line.
        Assert.Equal(2, lines.Count(l => l.Contains("\"name\":\"Read\"", StringComparison.Ordinal)));
        Assert.Contains("hatch: not an event", lines);

        var activities = lines.SelectMany(reader.Feed).Count(p => p.Kind == TurnPiece.Activity);

        Assert.Equal(8, activities);
        Assert.Empty(reader.Feed("hatch: not an event"));
        Assert.Empty(reader.Feed("{ not json"));
        Assert.Empty(reader.Feed(""));
        Assert.Empty(reader.Feed("[1,2]"));
    }

    [Fact]
    public void TheReader_ReadsTheResult()
    {
        var reader = new ConversationTurnReader();
        Assert.Null(reader.Result);

        foreach (var line in Recorded()) _ = reader.Feed(line).ToList();

        Assert.NotNull(reader.Result);
        Assert.Equal(0, reader.Result.ExitCode);
        Assert.Equal("8d3eac97-3c76-4fc5-a167-60d87ced4fb6", reader.Result.AgentSessionId);
        Assert.Equal(4 + 4992 + 12581 + 1061, reader.Result.Tokens);
        Assert.Equal(0.0243561m, reader.Result.Cost);
        Assert.Null(reader.Result.Error);
    }

    [Fact]
    public void TheReader_ReadsAFailedResult_AndAnswersWhatItSaidWhenNothingStreamed()
    {
        var failed = new ConversationTurnReader();
        _ = failed.Feed("""{"type":"result","is_error":true,"result":"rate limited","session_id":"s","usage":{}}""").ToList();
        Assert.Equal(1, failed.Result!.ExitCode);
        Assert.Equal("rate limited", failed.Result.Error);

        var quiet = new ConversationTurnReader();
        var pieces = quiet.Feed("""{"type":"result","result":"All clear.","session_id":"s","usage":{}}""").ToList();
        Assert.Equal([new TurnPiece(TurnPiece.Text, "All clear.")], pieces);
    }

    [Theory]
    [InlineData("Read", """{"file_path":"/repo/src/A.cs"}""", "Reading src/A.cs")]
    [InlineData("Grep", """{"pattern":"Foo"}""", "Searching for Foo")]
    [InlineData("Glob", """{"pattern":"**/*.cs"}""", "Listing **/*.cs")]
    [InlineData("Bash", """{"command":"hatch show HA-12"}""", "Reading HA-12")]
    [InlineData("Bash", """{"command":"hatch comments HA-12"}""", "Reading the comments on HA-12")]
    [InlineData("Bash", """{"command":"hatch board"}""", "Asking the board: board")]
    [InlineData("Bash", """{"command":"hatch api GET /api/issues"}""", "Asking the board: api")]
    [InlineData("Bash", """{"command":"git log --oneline -5"}""", "Checking git log")]
    [InlineData("Bash", """{"command":"ls   -la"}""", "Running ls -la")]
    [InlineData("Bash", """{"command":""}""", "Running a command")]
    [InlineData("Monitor", """{}""", "Using Monitor")]
    public void ACall_IsWordedForAPerson(string tool, string input, string said)
    {
        using var doc = JsonDocument.Parse(input);

        Assert.Equal(said, ConversationTurnReader.Describe(tool, doc.RootElement, "/repo"));
    }

    [Fact]
    public void ALongCall_IsClipped()
    {
        using var doc = JsonDocument.Parse($$"""{"command":"echo {{new string('x', 300)}}"}""");

        var said = ConversationTurnReader.Describe("Bash", doc.RootElement);

        Assert.True(said.Length <= 96);
        Assert.EndsWith("…", said);
    }
}
