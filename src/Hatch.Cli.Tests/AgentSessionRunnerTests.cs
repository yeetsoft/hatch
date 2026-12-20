using System.Collections.Concurrent;
using System.Diagnostics;

namespace Hatch.Cli.Tests;

/// <summary>
/// The spawn itself, against a real child: <c>git stripspace</c> reads stdin and
/// echoes it, which is the one child that proves whether a prompt arrived.
/// </summary>
public sealed class AgentSessionRunnerTests
{
    private static SessionRequest Request(string prompt = "hello") =>
        new("/checkout", "opus", "high", prompt, Quiet: true);

    private static FakeAdapter Echo(bool promptOnStdin) => new()
    {
        PromptOnStdin = promptOnStdin,
        Spawn = _ =>
        {
            var start = new ProcessStartInfo
            {
                FileName = "git",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            };
            start.ArgumentList.Add("stripspace");
            return start;
        },
    };

    [Fact]
    public async Task A_prompt_on_stdin_reaches_the_child_and_the_spawn_is_released_once()
    {
        var adapter = Echo(promptOnStdin: true);
        var request = Request();

        var result = await new AgentSessionRunner(adapter).RunAsync(request, null, default);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello", result.Output);
        Assert.Same(request, Assert.Single(adapter.Released));
    }

    /// <summary>Prints <c>$HATCH_SESSION_ISSUE</c>, or "absent": git's own shell runs the alias, so it is the same on every platform.</summary>
    private static FakeAdapter EchoSessionIssue() => new()
    {
        PromptOnStdin = false,
        Spawn = _ =>
        {
            var start = new ProcessStartInfo
            {
                FileName = "git",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("alias.echoissue=!echo \"${HATCH_SESSION_ISSUE-absent}\"");
            start.ArgumentList.Add("echoissue");
            return start;
        },
    };

    [Fact]
    public async Task A_session_spawned_for_an_issue_has_its_key_in_the_environment()
    {
        var result = await new AgentSessionRunner(EchoSessionIssue())
            .RunAsync(Request() with { Issue = "AER-12" }, null, default);

        Assert.Equal("AER-12", result.Output.Trim());
    }

    [Fact]
    public async Task A_session_with_no_issue_has_the_variable_removed_even_when_the_parent_holds_it()
    {
        var before = Environment.GetEnvironmentVariable("HATCH_SESSION_ISSUE");
        Environment.SetEnvironmentVariable("HATCH_SESSION_ISSUE", "AER-99");
        try
        {
            var result = await new AgentSessionRunner(EchoSessionIssue()).RunAsync(Request(), null, default);

            Assert.Equal("absent", result.Output.Trim());
        }
        finally
        {
            Environment.SetEnvironmentVariable("HATCH_SESSION_ISSUE", before);
        }
    }

    [Fact]
    public async Task An_attached_session_has_its_key_in_the_environment_too()
    {
        ProcessStartInfo? built = null;
        var adapter = new FakeAdapter
        {
            Spawn = _ => built = new ProcessStartInfo { FileName = "git", UseShellExecute = false, RedirectStandardOutput = true, ArgumentList = { "version" } },
        };

        Assert.Equal(0, await new AgentSessionRunner(adapter).AttachAsync(Request() with { Issue = "AER-12" }, default));

        Assert.Equal("AER-12", built!.Environment["HATCH_SESSION_ISSUE"]);
    }

    [Fact]
    public async Task An_adapter_that_delivers_the_prompt_itself_leaves_stdin_at_end_of_file()
    {
        var adapter = Echo(promptOnStdin: false);

        var result = await new AgentSessionRunner(adapter).RunAsync(Request(), null, default);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("", result.Output.Trim());
        Assert.Single(adapter.Released);
    }

    /// <summary>Redirects stdin and stdout but not stderr, so the runner is what has to.</summary>
    private static FakeAdapter UsageOnStderr() => new()
    {
        PromptOnStdin = false,
        Spawn = _ =>
        {
            var start = new ProcessStartInfo
            {
                FileName = "git",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            };
            start.ArgumentList.Add("--no-such-option");
            return start;
        },
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_childs_standard_error_arrives_line_by_line_through_the_callback(bool streamed)
    {
        var errors = new ConcurrentQueue<string>();
        var lines = new ConcurrentQueue<string>();

        var result = await new AgentSessionRunner(UsageOnStderr(), errors.Enqueue)
            .RunAsync(Request(), streamed ? lines.Enqueue : null, default);

        Assert.NotEqual(0, result.ExitCode);
        Assert.NotEmpty(errors);
        Assert.Contains(errors, line => line.Contains("usage", StringComparison.OrdinalIgnoreCase)
            || line.Contains("unknown option", StringComparison.OrdinalIgnoreCase));
        Assert.All(errors, line => Assert.DoesNotContain('\n', line));
        Assert.Equal("", result.Output);
        Assert.Empty(lines);
    }

    [Fact]
    public async Task A_childs_standard_error_is_kept_in_the_result_and_its_stdout_has_no_stray_lines()
    {
        var result = await new AgentSessionRunner(UsageOnStderr()).RunAsync(Request(), null, default);

        Assert.NotEmpty(result.Stderr);
        Assert.Empty(result.Stray);
    }

    [Fact]
    public async Task A_stdout_line_that_is_not_an_event_is_kept_as_stray_and_still_streamed()
    {
        var lines = new ConcurrentQueue<string>();

        var result = await new AgentSessionRunner(Echo(promptOnStdin: true))
            .RunAsync(Request("boom\n{\"type\":\"x\"}"), lines.Enqueue, default);

        Assert.Equal(["boom"], result.Stray);
        Assert.Contains("boom", lines);
        Assert.Contains("{\"type\":\"x\"}", lines);
    }

    [Fact]
    public async Task A_childs_standard_error_is_dropped_without_a_callback_and_stdout_is_untouched()
    {
        var adapter = Echo(promptOnStdin: true);
        var lines = new ConcurrentQueue<string>();

        var result = await new AgentSessionRunner(adapter).RunAsync(Request(), lines.Enqueue, default);
        var quiet = await new AgentSessionRunner(UsageOnStderr()).RunAsync(Request(), null, default);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello", lines);
        Assert.NotEqual(0, quiet.ExitCode);
        Assert.Equal("", quiet.Output);
    }

    [Fact]
    public async Task A_cancelled_run_still_releases_the_spawn()
    {
        var adapter = Echo(promptOnStdin: true);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await new AgentSessionRunner(adapter).RunAsync(Request(), null, cts.Token);

        Assert.Single(adapter.Released);
    }

    [Fact]
    public async Task A_child_that_cannot_start_still_releases_what_the_build_wrote()
    {
        var adapter = new FakeAdapter
        {
            Spawn = _ => new ProcessStartInfo { FileName = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), UseShellExecute = false },
        };

        await Assert.ThrowsAnyAsync<Exception>(() => new AgentSessionRunner(adapter).RunAsync(Request(), null, default));

        Assert.Single(adapter.Released);
    }

    [Fact]
    public async Task An_attached_spawn_is_released_after_it_ends()
    {
        var adapter = new FakeAdapter
        {
            Spawn = _ =>
            {
                var start = new ProcessStartInfo { FileName = "git", UseShellExecute = false, RedirectStandardOutput = true };
                start.ArgumentList.Add("--version");
                return start;
            },
        };

        var code = await new AgentSessionRunner(adapter).AttachAsync(Request(), default);

        Assert.Equal(0, code);
        Assert.Single(adapter.Released);
    }

    /// <summary>
    /// An agent that starts a <c>ping</c> and prints its pid; with <paramref name="stayAlive"/>
    /// it then sleeps, so it is still running when the test stops it.
    /// </summary>
    private static FakeAdapter StartsAChild(bool stayAlive) => new()
    {
        PromptOnStdin = false,
        Spawn = _ =>
        {
            var start = new ProcessStartInfo
            {
                FileName = "powershell",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add(
                "$p = Start-Process -PassThru ping -ArgumentList '-n','60','127.0.0.1' -WindowStyle Hidden; "
                + "Write-Output $p.Id" + (stayAlive ? "; Start-Sleep 60" : ""));
            return start;
        },
    };

    private static bool Gone(int pid)
    {
        try
        {
            using var child = Process.GetProcessById(pid);
            return child.WaitForExit(5000);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void Kill(int pid)
    {
        try
        {
            using var child = Process.GetProcessById(pid);
            child.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    [SkippableFact]
    public async Task On_Windows_a_process_the_agent_left_running_is_ended_when_it_exits()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "jobs are Windows only");

        var pid = 0;
        try
        {
            var result = await new AgentSessionRunner(StartsAChild(stayAlive: false)).RunAsync(Request(), null, default);
            pid = int.Parse(result.Output.Trim());

            Assert.Equal(0, result.ExitCode);
            Assert.True(Gone(pid), $"the child (pid {pid}) was left running");
        }
        finally
        {
            if (pid != 0) Kill(pid);
        }
    }

    [SkippableFact]
    public async Task On_Windows_a_session_stopped_mid_run_ends_its_whole_tree()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "jobs are Windows only");

        var pid = 0;
        using var cts = new CancellationTokenSource();
        try
        {
            await new AgentSessionRunner(StartsAChild(stayAlive: true)).RunAsync(Request(), line =>
            {
                if (int.TryParse(line.Trim(), out var seen))
                {
                    pid = seen;
                    cts.Cancel();
                }
            }, cts.Token);

            Assert.NotEqual(0, pid);
            Assert.True(Gone(pid), $"the child (pid {pid}) was left running");
        }
        finally
        {
            if (pid != 0) Kill(pid);
        }
    }
}
