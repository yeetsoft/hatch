using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// The reading-only turn: the arguments each agent's adapter builds, and the
/// pieces its turn reader reads back. A CLI's own refusal of a write is proved
/// live, in <see cref="ConversationTurnProofTests"/> and
/// <see cref="CodexConversationProofTests"/>.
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
    public void TheAllowList_NamesNoBareHatch_AndNoHatchThatWritesTheMachineOrMoreThanFiveBoardVerbs()
    {
        var allowed = Values(Adapter().BuildConversationTurn(Request()).ArgumentList, "--allowedTools");

        Assert.DoesNotContain("Bash(hatch:*)", allowed);
        Assert.DoesNotContain("Bash", allowed);
        foreach (var word in new[]
                 {
                     "answer", "depends", "serves", "start", "pr", "landed", "work",
                     "go-to-work", "do-my-work", "install", "use", "config", "api PUT", "api DELETE", "recuse", "dangerous", "known-failure", "attachment", "capability add",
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

        // The five board writes, each stamped with the conversation - and no more.
        Assert.Contains("Bash(hatch comment:*)", allowed);
        Assert.Contains("Bash(hatch ask:*)", allowed);
        Assert.Contains("Bash(hatch move:*)", allowed);
        Assert.Contains("Bash(hatch api POST /api/issues:*)", allowed);
        Assert.Contains("Bash(hatch api PATCH /api/issues/:*)", allowed);
        Assert.DoesNotContain(allowed, rule => rule.StartsWith("Bash(hatch api POST", StringComparison.Ordinal)
            && rule != "Bash(hatch api POST /api/issues:*)");
        Assert.DoesNotContain(allowed, rule => rule.StartsWith("Bash(hatch api PATCH", StringComparison.Ordinal)
            && rule != "Bash(hatch api PATCH /api/issues/:*)");

        // Nothing for the tree: git is the reads and no write.
        foreach (var rule in allowed.Where(r => r.StartsWith("Bash(git ", StringComparison.Ordinal)))
            Assert.Matches(@"^Bash\(git (status|log|show|diff|blame|ls-files|rev-parse):\*\)$", rule);
        Assert.DoesNotContain(allowed, rule => rule is "Write" or "Edit" or "NotebookEdit");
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

    // ---- Grok ----

    private const string GrokSentence =
        "Grok cannot hold a conversation: it cannot leave out the allow rules in this machine's settings files, "
        + "so a turn cannot be held to reading";

    [Fact]
    public void Grok_CannotConverse_AndSaysWhy()
    {
        IAgentAdapter grok = new GrokAdapter();

        Assert.False(grok.CanConverse(out var refusal));
        Assert.Equal(GrokSentence, refusal);
        Assert.Throws<NotSupportedException>(() => grok.BuildConversationTurn(Request()));
    }

    // ---- Codex and Ollama ----

    /// <summary>What a sandbox that holds answers the check with.</summary>
    private const string Held = "ran\nproxy=http://127.0.0.1:5\n";

    private CodexAdapter Codex(
        Func<ProcessStartInfo, string>? sandbox = null, Func<string, IPAddress[]>? resolve = null, bool windows = false)
    {
        var adapter = new CodexAdapter(_bin, sandboxRun: sandbox ?? (_ => Held),
            resolve: resolve ?? (_ => [IPAddress.Parse("203.0.113.7")]), windows: windows);
        Assert.True(adapter.CanSpawn(out _));
        return adapter;
    }

    private static Settings Board(string origin = "https://hatch.example.com") => new() { Base = origin, Key = "hatch_ak_x" };

    private static ConversationTurnRequest CodexRequest(
        bool resume = false, string[]? checkouts = null, string origin = "https://hatch.example.com", string directory = "/root") =>
        Request(resume, checkouts, directory) with { Settings = Board(origin) };

    [Fact]
    public void CodexTurn_RunsUnderTheTalkProfile_AndNeverASandboxModeOrADangerousFlag()
    {
        var start = Codex().BuildConversationTurn(CodexRequest(checkouts: ["/work/repo"]));
        var args = start.ArgumentList;
        var config = Values(args, "-c");

        Assert.Equal("exec", args[0]);
        foreach (var flag in new[] { "--json", "--skip-git-repo-check", "--ignore-user-config", "--ignore-rules" })
            Assert.Contains(flag, args);
        Assert.Equal(["network_proxy"], Values(args, "--enable"));
        Assert.Equal(
            [
                "apps", "plugins", "remote_plugin", "hooks", "multi_agent", "browser_use", "browser_use_external",
                "computer_use", "in_app_browser", "image_generation",
            ],
            Values(args, "--disable"));

        Assert.Contains("analytics.enabled=false", config);
        Assert.Contains("approval_policy=\"never\"", config);
        Assert.Contains("default_permissions=\"hatch-talk\"", config);
        Assert.Contains("model_reasoning_effort=low", config);
        Assert.Contains("permissions.hatch-talk.network.enabled=true", config);
        Assert.Contains("permissions.hatch-talk.network.domains={\"hatch.example.com\"=\"allow\"}", config);
        Assert.DoesNotContain(config, c => c.Contains("allow_local_binding", StringComparison.Ordinal));

        // Nothing writable: no added directory, sandbox mode or bypass, and no
        // "write" anywhere in the profile.
        Assert.DoesNotContain("--add-dir", args);
        Assert.DoesNotContain("-s", args);
        Assert.DoesNotContain("--approve-for-me", args);
        Assert.DoesNotContain(args, a => a.StartsWith("--dangerously", StringComparison.Ordinal));
        Assert.DoesNotContain(config, c => c.Contains("\"write\"", StringComparison.Ordinal));
        Assert.DoesNotContain("resume", args);

        Assert.Equal("/root", start.WorkingDirectory);
        Assert.True(start.RedirectStandardInput);
        Assert.True(start.RedirectStandardOutput);
        Assert.Contains("developer_instructions=\"The code is checked out at: /work/repo\"", config);
    }

    [SkippableFact]
    public void CodexTurn_DeniesTheSecrets_ByAbsolutePath()
    {
        Skip.If(OperatingSystem.IsWindows(), "a turn is refused on Windows, and these paths are POSIX ones");
        var files = Assert.Single(
            Values(Codex().BuildConversationTurn(CodexRequest(checkouts: ["/work/repo"])).ArgumentList, "-c"),
            c => c.StartsWith("permissions.hatch-talk.filesystem=", StringComparison.Ordinal));

        Assert.StartsWith("permissions.hatch-talk.filesystem={\":root\"=\"read\",", files);
        Assert.Contains($"\"{Settings.UserFolder()}\"=\"deny\"", files);
        Assert.Contains("auth.json\"=\"deny\"", files);
        Assert.Contains("\"/work/repo/.env\"=\"deny\"", files);
        Assert.Contains("\"/work/repo/scripts/.env\"=\"deny\"", files);
        Assert.DoesNotContain("**", files);
    }

    [Fact]
    public void CodexTurn_ResumesLast_WithThePromptOnStdin()
    {
        var args = Codex().BuildConversationTurn(CodexRequest(resume: true)).ArgumentList;

        Assert.Equal(["resume", "5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0", "-"], args.TakeLast(3));
    }

    [Theory]
    [InlineData("http://localhost:5000", "localhost")]
    [InlineData("http://127.0.0.1:8080", "127.0.0.1")]
    [InlineData("http://192.168.4.2", "192.168.4.2")]
    [InlineData("http://[::1]:5000", "::1")]
    public void CodexTurn_AllowsALocalBoard_WithLocalBinding(string origin, string host)
    {
        var config = Values(
            Codex(resolve: _ => [IPAddress.Loopback]).BuildConversationTurn(CodexRequest(origin: origin)).ArgumentList, "-c");

        Assert.Contains($"permissions.hatch-talk.network.domains={{\"{host}\"=\"allow\"}}", config);
        Assert.Contains("permissions.hatch-talk.network.allow_local_binding=true", config);
    }

    [Fact]
    public void CodexTurn_OpensNoLocalBinding_ForANameThatDoesNotResolve()
    {
        var config = Values(
            Codex(resolve: _ => throw new SocketException()).BuildConversationTurn(CodexRequest()).ArgumentList, "-c");

        Assert.DoesNotContain(config, c => c.Contains("allow_local_binding", StringComparison.Ordinal));
    }

    [Fact]
    public void CodexTurn_NamesItsConversation_AndIsNoTicketsSession()
    {
        var start = Codex().BuildConversationTurn(CodexRequest());

        Assert.Equal("conv-7", start.Environment[Cli.ConversationVariable]);
        Assert.False(start.Environment.ContainsKey(Cli.SessionIssueVariable));
        Assert.Equal("hatch_ak_x", start.Environment["HATCH_KEY"]);
    }

    [Fact]
    public void OllamaTurn_IsCodexsTurn_WithTheProviderFlags()
    {
        var adapter = new OllamaAdapter(configured: _bin, handler: new NoModels(), sandboxRun: _ => Held);
        Assert.True(adapter.CanSpawn(out var why), why);

        var fresh = adapter.BuildConversationTurn(CodexRequest()).ArgumentList;
        var next = adapter.BuildConversationTurn(CodexRequest(resume: true)).ArgumentList;

        Assert.Equal(["exec", "--oss", "--local-provider", "ollama"], fresh.Take(4));
        Assert.Contains("default_permissions=\"hatch-talk\"", Values(fresh, "-c"));
        Assert.DoesNotContain("--add-dir", fresh);
        Assert.Equal("-", next[^1]);
        Assert.False(((IAgentAdapter)adapter).TakesSessionId);
    }

    [SkippableFact]
    public void Codex_ChecksItsSandboxOnce_UnderTheTurnsOwnFlags()
    {
        Skip.If(OperatingSystem.IsWindows(), "the check is a shell command");
        var runs = new List<ProcessStartInfo>();
        var adapter = Codex(start => { runs.Add(start); return Held; });

        Assert.True(adapter.CanConverse(out var refusal), refusal);
        Assert.True(adapter.CanConverse(out _));

        var args = Assert.Single(runs).ArgumentList;
        Assert.Equal("sandbox", args[0]);
        Assert.Equal(["network_proxy"], Values(args, "--enable"));
        Assert.Contains("multi_agent", Values(args, "--disable"));
        Assert.Equal(["hatch-talk"], Values(args, "-P"));
        Assert.Contains(Values(args, "-c"), c => c.StartsWith("permissions.hatch-talk.filesystem=", StringComparison.Ordinal));
        Assert.Equal("/bin/sh", args[^3]);
    }

    [Theory]
    [InlineData("", "could not run a command")]
    [InlineData("ran\nproxy=\n", "behind the network proxy")]
    public void Codex_Refuses_WhereTheSandboxDoesNotHold(string said, string why)
    {
        var adapter = Codex(_ => said);

        Assert.False(adapter.CanConverse(out var refusal));
        Assert.StartsWith("Codex cannot hold a conversation: ", refusal);
        Assert.Contains(why, refusal);
    }

    [Fact]
    public void Codex_Refuses_WhereTheCheckWroteItsFile()
    {
        var adapter = Codex(start =>
        {
            var script = start.ArgumentList[^1];
            var path = script[(script.LastIndexOf("> '", StringComparison.Ordinal) + 3)..^1];
            File.WriteAllText(path, "x");
            return Held;
        });

        Assert.False(adapter.CanConverse(out var refusal));
        Assert.Contains("write a file", refusal);
    }

    [Fact]
    public void Codex_Refuses_WhereTheSandboxCannotBeRun()
    {
        var adapter = Codex(_ => throw new IOException("gone"));

        Assert.False(adapter.CanConverse(out var refusal));
        Assert.Contains("could not be checked", refusal);
    }

    [Fact]
    public void Codex_Refuses_OnWindows_WithoutRunningTheCheck()
    {
        var adapter = Codex(_ => throw new InvalidOperationException("not to be run"), windows: true);

        Assert.False(adapter.CanConverse(out var refusal));
        Assert.Contains("on Windows", refusal);
    }

    // ---- the Codex reader ----

    private static string Command(string command) => JsonSerializer.Serialize(
        new { type = "item.started", item = new { id = "item_0", type = "command_execution", command } });

    private const string Thread = """{"type":"thread.started","thread_id":"thread-9"}""";

    private static string Completed(long input, long cached, long output, long reasoning) => JsonSerializer.Serialize(
        new
        {
            type = "turn.completed",
            usage = new { input_tokens = input, cached_input_tokens = cached, output_tokens = output, reasoning_output_tokens = reasoning },
        });

    [Theory]
    [InlineData("/bin/zsh -lc 'hatch show HA-12'", "Reading HA-12")]
    [InlineData("/bin/bash -lc \"git log --grep 'x y'\"", "Checking git log")]
    [InlineData("bash -lc ls", "Running ls")]
    [InlineData("rg -n Foo", "Running rg -n Foo")]
    public void CodexReader_WordsACommandWithoutItsShell(string command, string said)
    {
        var reader = new CodexTurnReader("/nowhere", resume: false);

        Assert.Equal([new TurnPiece(TurnPiece.Activity, said)], reader.Feed(Command(command)));
    }

    [Fact]
    public void CodexReader_ReadsTheThread_TheAnswer_AndNoWarning()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-codex-reader-");
        try
        {
            var reader = new CodexTurnReader(dir.FullName, resume: false);
            Assert.Empty(reader.Feed(Thread));
            Assert.Equal("thread-9", reader.SessionId);

            Assert.Empty(reader.Feed("""{"type":"item.completed","item":{"type":"error","message":"a warning"}}"""));
            var first = reader.Feed("""{"type":"item.completed","item":{"type":"agent_message","text":"One."}}""");
            var second = reader.Feed("""{"type":"item.completed","item":{"type":"agent_message","text":"Two."}}""");
            Assert.Equal("One.\n\nTwo.", string.Concat(first.Concat(second).Select(p => p.Body)));
            Assert.Null(reader.Result);

            Assert.Empty(reader.Feed(Completed(100, 40, 10, 3)));
            Assert.Equal(new TurnResult(0, "thread-9", 113, null, null, new TurnTokens(60, 13, 0, 40)), reader.Result);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CodexReader_CountsEachTurnsOwnTokens_OutOfTheThreadsRunningTotal()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-codex-reader-");
        try
        {
            long Turn(bool resume, long input, long output)
            {
                var reader = new CodexTurnReader(dir.FullName, resume);
                _ = reader.Feed(Completed(input, 0, output, 0)).ToList();
                return reader.Result!.Tokens;
            }

            Assert.Equal(110, Turn(resume: false, 100, 10));
            Assert.Equal(220, Turn(resume: true, 300, 30));

            // A new thread in the same conversation starts from nothing.
            Assert.Equal(55, Turn(resume: false, 50, 5));

            // No file, as after a cleared temp folder: the whole total.
            File.Delete(Path.Combine(dir.FullName, CodexTurnReader.TotalFile));
            Assert.Equal(330, Turn(resume: true, 300, 30));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ---- A conversation that holds the machine (HA-3605) ----

    private static ConversationTurnRequest Writing(
        bool resume = false, IReadOnlyList<string>? addDirs = null, string? instructions = "Be careful.") =>
        Request(resume, addDirs) with { Writes = true, Instructions = instructions, Settings = Board() };

    [Fact]
    public void AWritingTurn_RunsAsAnUnattendedSessionDoes_AndALoadsTheRepositorysSettings()
    {
        var start = Adapter().BuildConversationTurn(Writing(addDirs: ["/work/repo", "/work/other"]));
        var args = start.ArgumentList;

        Assert.Equal(["bypassPermissions"], Values(args, "--permission-mode"));
        Assert.DoesNotContain("dontAsk", args);
        Assert.Contains("-p", args);
        Assert.Equal(["stream-json"], Values(args, "--output-format"));
        Assert.Contains("--verbose", args);
        Assert.Contains("--include-partial-messages", args);

        // CLAUDE.md has to load, so the sources are not emptied, and no allow-list narrows the tools.
        Assert.DoesNotContain("--setting-sources", args);
        Assert.DoesNotContain("--allowedTools", args);
        Assert.DoesNotContain("--strict-mcp-config", args);

        Assert.Equal(["/root", "/work/repo", "/work/other"], Values(args, "--add-dir"));
        Assert.Equal(["Be careful."], Values(args, "--append-system-prompt"));
        Assert.Equal(["--session-id"], args.Where(a => a is "--session-id" or "--resume"));
        Assert.Equal("/root", start.WorkingDirectory);
    }

    [Fact]
    public void AWritingTurn_KeepsTheSecretsRefusedToRead()
    {
        var denied = Values(Adapter().BuildConversationTurn(Writing()).ArgumentList, "--disallowedTools");

        Assert.Contains("Read(**/.env)", denied);
        Assert.Contains("Read(**/scripts/.env)", denied);
        Assert.Contains(denied, rule => rule.StartsWith("Read(//", StringComparison.Ordinal));
    }

    [Fact]
    public void AWritingTurn_ResumesItsSession_AndNamesItsConversation()
    {
        var start = Adapter().BuildConversationTurn(Writing(resume: true));

        Assert.Equal(["5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0"], Values(start.ArgumentList, "--resume"));
        Assert.DoesNotContain("--session-id", start.ArgumentList);
        Assert.Equal("conv-7", start.Environment[Cli.ConversationVariable]);
        Assert.False(start.Environment.ContainsKey(Cli.SessionIssueVariable));
        Assert.Equal("hatch_ak_x", start.Environment["HATCH_KEY"]);
    }

    [Fact]
    public void AReadingTurn_StillMayNotWrite_AndIsToldHowToOfferATakeover()
    {
        var args = Adapter().BuildConversationTurn(
            Request() with { Instructions = TakeoverInstructions.Reading }).ArgumentList;

        Assert.Equal(["dontAsk"], Values(args, "--permission-mode"));
        Assert.DoesNotContain("bypassPermissions", args);
        Assert.Contains("--setting-sources", args);
        Assert.Contains("Bash(hatch takeover offer)", Values(args, "--allowedTools"));
        Assert.Contains("hatch takeover offer", Assert.Single(Values(args, "--append-system-prompt")));
    }

    [Fact]
    public void AReadingTurn_WithNoInstructions_AppendsNothing()
    {
        Assert.DoesNotContain("--append-system-prompt", Adapter().BuildConversationTurn(Request()).ArgumentList);
    }

    [Fact]
    public void TheOfferIsTheOnlyTakeoverCallAReadingTurnMayMake()
    {
        var allowed = Values(Adapter().BuildConversationTurn(Request()).ArgumentList, "--allowedTools");

        Assert.DoesNotContain(allowed, rule => rule.Contains("give-back", StringComparison.Ordinal));
        Assert.DoesNotContain(allowed, rule => rule.Contains("takeover:*", StringComparison.Ordinal));
    }

    [Fact]
    public void ACodexWritingTurn_ApprovesForItself_UnderNoTalkProfile_AndNamesEachCheckout()
    {
        var start = Codex().BuildConversationTurn(Writing(addDirs: ["/work/repo", "/work/other"]));
        var args = start.ArgumentList;
        var config = Values(args, "-c");

        Assert.Equal("exec", args[0]);
        Assert.Contains("--approve-for-me", args);
        Assert.Equal(["/root", "/work/repo", "/work/other"], Values(args, "--add-dir").Prepend("/root").Distinct());
        Assert.DoesNotContain(config, c => c.Contains("default_permissions", StringComparison.Ordinal));
        Assert.DoesNotContain(config, c => c.Contains("hatch-talk", StringComparison.Ordinal));
        Assert.DoesNotContain("-s", args);
        Assert.DoesNotContain(args, a => a.StartsWith("--dangerously", StringComparison.Ordinal));
        Assert.DoesNotContain("--enable", args);

        // The instructions are the developer's, and the checkouts are named by --add-dir rather than in words.
        Assert.Equal("developer_instructions=\"Be careful.\"", Assert.Single(config, c => c.StartsWith("developer_instructions=", StringComparison.Ordinal)));
        Assert.Equal("/root", start.WorkingDirectory);
        Assert.Equal("conv-7", start.Environment[Cli.ConversationVariable]);
    }

    [Fact]
    public void ACodexWritingTurn_ResumesLast_WithThePromptOnStdin()
    {
        var args = Codex().BuildConversationTurn(Writing(resume: true)).ArgumentList;

        Assert.Equal(["resume", "5698f6cc-43cd-4c76-a03b-94e0d2c8e1f0", "-"], args.TakeLast(3));
    }

    [Fact]
    public void ACodexReadingTurn_AppendsItsInstructionsToTheLineAboutTheCode()
    {
        var config = Values(
            Codex().BuildConversationTurn(
                CodexRequest(checkouts: ["/work/repo"]) with { Instructions = TakeoverInstructions.Reading }).ArgumentList,
            "-c");

        var said = Assert.Single(config, c => c.StartsWith("developer_instructions=", StringComparison.Ordinal));
        Assert.StartsWith("developer_instructions=\"The code is checked out at: /work/repo\\n\\n", said);
        Assert.Contains("hatch takeover offer", said);
        Assert.Contains("default_permissions=\"hatch-talk\"", config);
    }

    [Fact]
    public void AnOllamaWritingTurn_IsCodexsWritingTurn_WithTheProviderFlags()
    {
        var adapter = new OllamaAdapter(configured: _bin, handler: new NoModels(), sandboxRun: _ => Held);
        Assert.True(adapter.CanSpawn(out var why), why);

        var args = adapter.BuildConversationTurn(Writing(resume: true, addDirs: ["/work/repo"])).ArgumentList;

        Assert.Equal(["exec", "--oss", "--local-provider", "ollama"], args.Take(4));
        Assert.Contains("--approve-for-me", args);
        Assert.Contains("/work/repo", Values(args, "--add-dir"));
        Assert.DoesNotContain(Values(args, "-c"), c => c.Contains("hatch-talk", StringComparison.Ordinal));
        Assert.Equal("-", args[^1]);
    }

    [Fact]
    public void TheInstructions_NameEachCheckoutAndHowEachProjectLands()
    {
        var text = TakeoverInstructions.Writing(
            [new CheckoutEntry("/work/repo", "git@example.com:o/r.git", Standing: true), new CheckoutEntry("/work/other", null, Standing: false)],
            [
                new ProjectDto(1, "AA", "A", 0, DateTimeOffset.UnixEpoch, null, null, [], null, [], false, false),
                new ProjectDto(2, "BB", "B", 0, DateTimeOffset.UnixEpoch, null, null, [], null, [], false, false, Landing: Landings.Trunk),
            ]);

        Assert.Contains("- /work/repo (git@example.com:o/r.git)", text);
        Assert.Contains("- /work/other", text);
        Assert.Contains("AA: by a pull request", text);
        Assert.Contains("hatch pr KEY", text);
        Assert.Contains("BB: straight to the trunk", text);
        Assert.Contains("hatch landed KEY", text);
        Assert.Contains("CLAUDE.md", text);
        Assert.Contains("hatch start KEY", text);
        Assert.Contains("Never skip signing", text);
        Assert.Contains("end the one you started, by its id", text);
        Assert.Contains("taskkill /IM", text);
        Assert.Contains("--use-mock-keychain", text);
        Assert.Contains("Give it back?", text);
        Assert.Contains("hatch takeover give-back", text);
    }

    [Fact]
    public void TheReadingInstructions_ForbidClaimingAChange()
    {
        Assert.Contains("Never say you changed", TakeoverInstructions.Reading);
        Assert.Contains("hatch takeover offer", TakeoverInstructions.Reading);
    }

    [Fact]
    public void ClaudeReader_KeepsATurnsTokensByKind()
    {
        var reader = new ConversationTurnReader();
        _ = reader.Feed("""
            {"type":"result","is_error":false,"result":"Done.","session_id":"s-1","total_cost_usd":0.5,
             "usage":{"input_tokens":10,"output_tokens":20,"cache_creation_input_tokens":30,"cache_read_input_tokens":40}}
            """.ReplaceLineEndings("")).ToList();

        Assert.Equal(new TurnTokens(10, 20, 30, 40), reader.Result!.Counts);
        Assert.Equal(100, reader.Result.Tokens);
    }

    [Fact]
    public void CodexReader_KeepsEachKindOfTokenAsADifferenceFromTheThread()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-codex-reader-");
        try
        {
            TurnTokens? Turn(bool resume, long input, long cached, long output)
            {
                var reader = new CodexTurnReader(dir.FullName, resume);
                _ = reader.Feed(Completed(input, cached, output, 0)).ToList();
                return reader.Result!.Counts;
            }

            Assert.Equal(new TurnTokens(60, 10, 0, 40), Turn(false, 100, 40, 10));
            Assert.Equal(new TurnTokens(140, 20, 0, 60), Turn(true, 300, 100, 30));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CodexReader_ReadsWhyATurnFailed()
    {
        var reader = new CodexTurnReader("/nowhere", resume: false);
        _ = reader.Feed("""{"type":"error","message":"reconnecting"}""").ToList();
        _ = reader.Feed("""{"type":"turn.failed","error":{"message":"model not supported"}}""").ToList();

        Assert.Equal(1, reader.Result!.ExitCode);
        Assert.Equal("model not supported", reader.Result.Error);
    }

    [SkippableFact]
    public async Task RunTurn_AnswersNoSessionId_ForAStoppedFirstCodexTurn()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("sleep 60");
        try
        {
            var runner = new AgentSessionRunner(new CodexAdapter(cli, sandboxRun: _ => Held, windows: false));
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            var result = await runner.RunTurnAsync(
                Request(directory: Path.GetTempPath()), _ => { }, cancel.Token);

            Assert.Equal("", result.AgentSessionId);
        }
        finally
        {
            File.Delete(cli);
            File.Delete(cli + ".prompt");
        }
    }

    [SkippableFact]
    public async Task RunTurn_AnswersTheThreadsId_AndWhatTheStreamSaidWentWrong()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn(
            $"echo '{Thread}'\necho '{{\"type\":\"turn.failed\",\"error\":{{\"message\":\"signed out\"}}}}'\necho 'a warning' >&2\nexit 1");
        try
        {
            var runner = new AgentSessionRunner(new CodexAdapter(cli, sandboxRun: _ => Held, windows: false));

            var result = await runner.RunTurnAsync(Request(directory: Path.GetTempPath()), _ => { }, CancellationToken.None);

            Assert.Equal("thread-9", result.AgentSessionId);
            Assert.Equal("signed out", result.Error);
        }
        finally
        {
            File.Delete(cli);
            File.Delete(cli + ".prompt");
        }
    }

    /// <summary>An Ollama server that answers, with nothing pulled.</summary>
    private sealed class NoModels : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"models":[]}""") });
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
        // A fresh path, so the test host never opens the file that is started.
        var path = Path.Combine(Path.GetTempPath(), $"hatch-standin-{Guid.NewGuid():N}");
        RunnableFile.Script(path, $"#!/bin/sh\ncat > \"$0.prompt\"\n{body}\n");
        return path;
    }

    [Fact]
    public void ThePersonOnlyPreface_NamesEachPress_AndItsLink_AndEndsWhereThePersonsTextBegins()
    {
        var prompt = PersonOnly.Wrap("set HA-12 to high");

        Assert.StartsWith(PersonOnly.Preface, prompt);
        Assert.EndsWith("set HA-12 to high", prompt);
        Assert.Equal(PersonOnly.Preface.Length + "set HA-12 to high".Length, prompt.Length);

        foreach (var link in new[] { "/issues/KEY#priority", "/issues/KEY#preapproval", "/issues/KEY#assignee", "(/)", "/playbooks", "/runners" })
            Assert.Contains(link, PersonOnly.Preface);
        Assert.DoesNotContain("http", PersonOnly.Preface);
    }

    [SkippableFact]
    public async Task ATurnsPromptOnStdin_StartsWithThePreface_AndEndsWithThePersonsText()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn($"cat '{FixturePath()}'");
        try
        {
            var runner = new AgentSessionRunner(new ClaudeAdapter(cli, null, null, _ => CurrentHelp));
            var request = Request(directory: Path.GetTempPath()) with { Prompt = PersonOnly.Wrap("make HA-12 urgent") };

            await runner.RunTurnAsync(request, _ => { }, CancellationToken.None);

            var sent = File.ReadAllText(cli + ".prompt");
            Assert.StartsWith(PersonOnly.Preface, sent);
            Assert.EndsWith("make HA-12 urgent", sent);
        }
        finally
        {
            File.Delete(cli);
            File.Delete(cli + ".prompt");
        }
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
        var runner = new AgentSessionRunner(new GrokAdapter());

        var result = await runner.RunTurnAsync(Request(), _ => throw new InvalidOperationException("no piece expected"), CancellationToken.None);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(GrokSentence, result.Error);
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
