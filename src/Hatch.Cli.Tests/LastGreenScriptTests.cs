using System.Diagnostics;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>.github/last-green.sh</c> says which commit a trunk push is measured from
/// (HA-4226), and a wrong answer there skips the jobs that build the runner
/// image. It is run here with a stand-in <c>gh</c> first on <c>PATH</c>.
/// </summary>
public sealed class LastGreenScriptTests : IDisposable
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _dir = Directory.CreateTempSubdirectory("last-green").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void The_last_green_commit_is_printed()
    {
        if (OperatingSystem.IsWindows()) return;

        var run = Run($"echo {Commit}");

        Assert.Equal(0, run.Code);
        Assert.Equal($"{Commit}\n", run.Output);
    }

    [Fact]
    public void No_green_run_prints_nothing_and_succeeds()
    {
        if (OperatingSystem.IsWindows()) return;

        var run = Run("exit 0");

        Assert.Equal(0, run.Code);
        Assert.Equal("", run.Output);
    }

    [Fact]
    public void A_failing_gh_prints_nothing_and_fails()
    {
        if (OperatingSystem.IsWindows()) return;

        var run = Run("echo '{\"message\":\"Not Found\"}'\nexit 1");

        Assert.NotEqual(0, run.Code);
        Assert.Equal("", run.Output);
        Assert.Contains("Not Found", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_answer_that_is_no_commit_prints_nothing_and_fails()
    {
        if (OperatingSystem.IsWindows()) return;

        var run = Run("echo null");

        Assert.NotEqual(0, run.Code);
        Assert.Equal("", run.Output);
    }

    [Fact]
    public void It_asks_for_the_green_push_runs_of_the_branch()
    {
        if (OperatingSystem.IsWindows()) return;

        var asked = Path.Combine(_dir, "asked");

        Run($"printf '%s\\n' \"$@\" > '{asked}'");

        var arguments = File.ReadAllLines(asked);
        Assert.Equal("api", arguments[0]);
        var url = arguments[1];
        Assert.StartsWith("repos/owner/repo/actions/workflows/ci.yml/runs?", url, StringComparison.Ordinal);
        var query = url[(url.IndexOf('?') + 1)..].Split('&');
        Assert.Contains("branch=main", query);
        Assert.Contains("event=push", query);
        Assert.Contains("status=success", query);
    }

    private (int Code, string Output, string Error) Run(string gh)
    {
        RunnableFile.Script(Path.Combine(_dir, "gh"), $"#!/bin/sh\n{gh}\n");

        var info = new ProcessStartInfo("/bin/bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.Combine(Root(), ".github", "last-green.sh"));
        info.ArgumentList.Add("owner/repo");
        info.ArgumentList.Add("ci.yml");
        info.ArgumentList.Add("main");
        info.Environment["PATH"] = $"{_dir}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}";

        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, output, error.Result);
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".github", "last-green.sh"))) return directory.FullName;
        }

        throw new FileNotFoundException($"Could not find .github/last-green.sh above {AppContext.BaseDirectory}.");
    }
}
