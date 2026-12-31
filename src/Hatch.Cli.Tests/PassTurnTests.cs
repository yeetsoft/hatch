using System.Diagnostics;
using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>
/// A pass: one text answered by a Claude agent with no tools, no settings files, no connector and no Hatch key.
/// What the adapter builds and how the runner keeps its folder and its clock are pinned here; that the real CLI
/// starts bare is proved live, in <see cref="PassProofTests"/>.
/// </summary>
public sealed class PassTurnTests : IDisposable
{
    private readonly string _bin = Path.GetTempFileName();

    public void Dispose() => File.Delete(_bin);

    private const string CurrentHelp = """
        Options:
          --disable-slash-commands              Disable all skills
          --exclude-dynamic-system-prompt-sections
                                                Move per-machine sections out of the system prompt.
          --no-session-persistence              Disable session persistence
          --setting-sources <sources>           Comma-separated list of setting sources to load
          --strict-mcp-config                   Only use MCP servers from --mcp-config
          --tools <tools...>                    Specify the list of available tools from
                                                the built-in set. Use "default" for all.
        """;

    private ClaudeAdapter Adapter(string help = CurrentHelp, string? bin = null)
    {
        var adapter = new ClaudeAdapter(bin ?? _bin, null, null, _ => help);
        Assert.True(adapter.CanSpawn(out _));
        return adapter;
    }

    private static PassRequest Request() => new("haiku", "say one word");

    private static string After(IList<string> args, string flag) => args[args.IndexOf(flag) + 1];

    [Fact]
    public void APass_IsStartedWithNoToolsAndNoSettings_AndEveryOtherBareFlag()
    {
        var args = Adapter().BuildPass(Request(), "/empty").ArgumentList;

        Assert.Equal("", After(args, "--tools"));
        Assert.Equal("", After(args, "--setting-sources"));
        Assert.Equal("haiku", After(args, "--model"));
        Assert.Equal("dontAsk", After(args, "--permission-mode"));
        Assert.Equal("stream-json", After(args, "--output-format"));
        Assert.Contains("-p", args);
        Assert.Contains("--strict-mcp-config", args);
        Assert.Contains("--disable-slash-commands", args);
        Assert.Contains("--no-session-persistence", args);
        Assert.Contains("--verbose", args);
    }

    [Fact]
    public void APass_NamesNoToolRule_NoFolder_NoEffort_AndNoSession()
    {
        var args = Adapter().BuildPass(Request(), "/empty").ArgumentList;

        foreach (var flag in new[] { "--allowedTools", "--disallowedTools", "--add-dir", "--effort", "--resume", "--session-id" })
            Assert.DoesNotContain(flag, args);

        // The text goes on stdin, never as an argument.
        Assert.DoesNotContain("say one word", args);
    }

    [Fact]
    public void APass_StandsInTheFolderItIsGiven_AndTakesItsPromptOnStdin()
    {
        var start = Adapter().BuildPass(Request(), "/empty");

        Assert.Equal("/empty", start.WorkingDirectory);
        Assert.Equal(_bin, start.FileName);
        Assert.True(start.RedirectStandardInput);
        Assert.True(start.RedirectStandardOutput);
    }

    [Fact]
    public void APass_IsGivenNoHatchKeyAndNoForgeToken_ButKeepsItsOwnSignIn()
    {
        var names = new[]
        {
            "HATCH_KEY", "HATCH_BASE", "HATCH_SESSION_ISSUE", "hatch_conversation", "GH_TOKEN", "GITHUB_TOKEN",
            "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN", "ANTHROPIC_API_KEY", "CLAUDE_CODE_OAUTH_TOKEN",
        };
        var before = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in names) Environment.SetEnvironmentVariable(name, "secret");

            var env = Adapter().BuildPass(Request(), "/empty").Environment;

            foreach (var name in names.Take(8))
                Assert.DoesNotContain(env.Keys, k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            Assert.Equal("secret", env["ANTHROPIC_API_KEY"]);
            Assert.Equal("secret", env["CLAUDE_CODE_OAUTH_TOKEN"]);
            Assert.Equal("false", env[ClaudeAdapter.ConnectorsVariable]);
            Assert.DoesNotContain(env.Keys, k => k.StartsWith("HATCH_", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value);
        }
    }

    [Theory]
    [InlineData("--setting-sources")]
    [InlineData("--strict-mcp-config")]
    [InlineData("--no-session-persistence")]
    [InlineData("--disable-slash-commands")]
    [InlineData("--tools")]
    public void ACli_ThatDoesNotListAFlagItNeeds_CannotTakeAPass_AndNamesTheFlag(string flag)
    {
        var help = string.Join('\n', CurrentHelp.Split('\n').Where(l => !l.Contains(flag + " ") && !l.TrimEnd().EndsWith(flag)));

        Assert.False(Adapter(help).CanTakePass(out var refusal));
        Assert.Contains(flag, refusal);
    }

    [Fact]
    public void ACli_ThatListsThemAll_CanTakeAPass()
    {
        Assert.True(Adapter().CanTakePass(out var refusal), refusal);
    }

    [Fact]
    public void ACli_MissingAPassFlag_WarnsOfNothingItDoesNotNeedForOtherWork()
    {
        var warned = new List<string>();
        var help = CurrentHelp.Replace("--setting-sources", "--something-else");
        var adapter = new ClaudeAdapter(_bin, warned.Add, null, _ => help);

        Assert.True(adapter.CanSpawn(out _));
        Assert.Empty(warned);
    }

    [Fact]
    public void ACliNobodyFound_CannotTakeAPass()
    {
        var adapter = new ClaudeAdapter(Path.Combine(Path.GetTempPath(), "no-such-claude-here"));

        Assert.False(adapter.CanTakePass(out var refusal));
        Assert.NotEmpty(refusal);
    }

    [Fact]
    public void Codex_Ollama_AndGrok_EachRefuseAPass_InASentenceNamingThemselves()
    {
        IAgentAdapter[] others = [new CodexAdapter(_bin), new OllamaAdapter(configured: _bin), new GrokAdapter()];

        foreach (var other in others)
        {
            Assert.False(other.CanTakePass(out var refusal));
            Assert.StartsWith($"{other.DisplayName} cannot take a pass", refusal);
            Assert.Throws<NotSupportedException>(() => other.BuildPass(Request(), "/empty"));
            Assert.Throws<NotSupportedException>(() => other.CreatePassReader(Request()));
        }
    }

    [Fact]
    public void TheReader_GivesTheAnswerAndWhatItCost()
    {
        var reader = new ConversationTurnReader();

        _ = reader.Feed(
            """{"type":"result","is_error":false,"result":"hello there","session_id":"s-1","total_cost_usd":0.0123,"usage":{"input_tokens":3,"output_tokens":5,"cache_creation_input_tokens":7,"cache_read_input_tokens":11}}""")
            .ToList();

        Assert.Equal(0, reader.Result!.ExitCode);
        Assert.Equal("hello there", reader.Result.Said);
        Assert.Equal(26, reader.Result.Tokens);
        Assert.Equal(0.0123m, reader.Result.Cost);
        Assert.Null(reader.Result.Error);
    }

    [Fact]
    public void TheReader_GivesNoAnswer_WhereTheCliSaidItFailed()
    {
        var reader = new ConversationTurnReader();

        _ = reader.Feed("""{"type":"result","is_error":true,"result":"signed out","session_id":"s-1"}""").ToList();

        Assert.Equal(1, reader.Result!.ExitCode);
        Assert.Null(reader.Result.Said);
        Assert.Equal("signed out", reader.Result.Error);
    }

    // ---- the runner ----

    /// <summary>A stand-in for the CLI: it writes where it stood to a file named by <c>$0</c>, then runs <paramref name="body"/>.</summary>
    private static string StandIn(string body)
    {
        // A fresh path, so the test host never opens the file that is started.
        var path = Path.Combine(Path.GetTempPath(), $"hatch-standin-{Guid.NewGuid():N}");
        RunnableFile.Script(path, $"#!/bin/sh\ncat > \"$0.prompt\"\nls -A | wc -l > \"$0.files\"\npwd > \"$0.where\"\n{body}\n");
        return path;
    }

    private static void Clean(string cli)
    {
        foreach (var suffix in new[] { "", ".prompt", ".files", ".where" }) File.Delete(cli + suffix);
    }

    private const string Answer =
        """echo '{"type":"result","is_error":false,"result":"hi","session_id":"s","usage":{"input_tokens":1,"output_tokens":2}}'""";

    [SkippableFact]
    public async Task RunPass_StartsInAnEmptyFolder_AnswersWhatWasSaid_AndLeavesNoFolder()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn(Answer);
        try
        {
            var runner = new AgentSessionRunner(Adapter(bin: cli));

            var result = await runner.RunPassAsync(Request(), CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("hi", result.Said);
            Assert.Equal(3, result.Tokens);
            Assert.Equal("say one word", File.ReadAllText(cli + ".prompt"));
            Assert.Equal("0", File.ReadAllText(cli + ".files").Trim());

            var where = File.ReadAllText(cli + ".where").Trim();
            Assert.False(Directory.Exists(where), "the pass's folder was left behind");
        }
        finally
        {
            Clean(cli);
        }
    }

    [SkippableFact]
    public async Task RunPass_AnswersAnError_WhereTheCliEndedWithoutAnAnswer()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("exit 0");
        try
        {
            var runner = new AgentSessionRunner(Adapter(bin: cli));

            var result = await runner.RunPassAsync(Request(), CancellationToken.None);

            Assert.Equal(1, result.ExitCode);
            Assert.Null(result.Said);
            Assert.Equal("the agent ended without an answer", result.Error);
        }
        finally
        {
            Clean(cli);
        }
    }

    [SkippableFact]
    public async Task RunPass_AnswersWhatTheCliWroteToStderr_WhereItFailed()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("echo 'signed out' >&2\nexit 3");
        try
        {
            var runner = new AgentSessionRunner(Adapter(bin: cli));

            var result = await runner.RunPassAsync(Request(), CancellationToken.None);

            Assert.Equal(3, result.ExitCode);
            Assert.Null(result.Said);
            Assert.Equal("signed out", result.Error);
        }
        finally
        {
            Clean(cli);
        }
    }

    [SkippableFact]
    public async Task RunPass_ReturnsAtOnceOnACancel_AndLeavesNoProcess()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("echo $$ > \"$0.pid\"\nsleep 60");
        try
        {
            var runner = new AgentSessionRunner(Adapter(bin: cli));
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
            var clock = Stopwatch.StartNew();

            var result = await runner.RunPassAsync(Request(), cancel.Token);

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
            Assert.NotEqual(0, result.ExitCode);
            Assert.NotEqual("the pass ran over 10 minutes and was stopped", result.Error);
            Assert.False(Directory.Exists(File.ReadAllText(cli + ".where").Trim()));
            AssertGone(cli + ".pid");
        }
        finally
        {
            Clean(cli);
            File.Delete(cli + ".pid");
        }
    }

    [SkippableFact]
    public async Task RunPass_StopsAPassThatRunsOverItsCap_AndSaysSo()
    {
        Skip.If(OperatingSystem.IsWindows(), "the stand-in CLI is a shell script");
        var cli = StandIn("echo $$ > \"$0.pid\"\nsleep 60");
        try
        {
            var runner = new AgentSessionRunner(Adapter(bin: cli), passCap: TimeSpan.FromMilliseconds(700));

            var result = await runner.RunPassAsync(Request(), CancellationToken.None);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Null(result.Said);
            Assert.Equal("the pass ran over 10 minutes and was stopped", result.Error);
            Assert.False(Directory.Exists(File.ReadAllText(cli + ".where").Trim()));
            AssertGone(cli + ".pid");
        }
        finally
        {
            Clean(cli);
            File.Delete(cli + ".pid");
        }
    }

    [Fact]
    public async Task RunPass_ForAnAgentThatRefuses_SpawnsNothing_AndMakesNoFolder()
    {
        var passes = Path.Combine(Path.GetTempPath(), "passes");
        var before = Directory.Exists(passes) ? Directory.GetDirectories(passes).Length : 0;
        var runner = new AgentSessionRunner(new GrokAdapter());

        var result = await runner.RunPassAsync(Request(), CancellationToken.None);

        Assert.Equal(1, result.ExitCode);
        Assert.Null(result.Said);
        Assert.StartsWith("Grok cannot take a pass", result.Error);
        Assert.Equal(before, Directory.Exists(passes) ? Directory.GetDirectories(passes).Length : 0);
    }

    /// <summary>The stand-in wrote its pid first; a process that is still there after the pass returned is a leak.</summary>
    private static void AssertGone(string pidFile)
    {
        var pid = int.Parse(File.ReadAllText(pidFile).Trim());
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && Alive(pid)) Thread.Sleep(50);

        Assert.False(Alive(pid), $"process {pid} is still running");
    }

    private static bool Alive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
