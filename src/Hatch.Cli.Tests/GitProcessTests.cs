using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>
/// A loopback server standing in for a forge whose credential for git has lapsed: either it answers
/// every request <c>401</c> asking for a login, or it takes the connection and never says a word.
/// </summary>
internal sealed class LapsedForge : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpClient> _held = [];
    private readonly bool _silent;

    public LapsedForge(bool silent)
    {
        _silent = silent;
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    /// <summary>What a checkout's origin is set to.</summary>
    public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/owner/repo.git";

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                lock (_held) _held.Add(client);
                _ = Task.Run(() => Serve(client));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
    }

    private async Task Serve(TcpClient client)
    {
        try
        {
            if (_silent) return;

            var stream = client.GetStream();
            var buffer = new byte[4096];
            var seen = new StringBuilder();
            while (!seen.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var n = await stream.ReadAsync(buffer, _stop.Token);
                if (n == 0) return;
                seen.Append(Encoding.ASCII.GetString(buffer, 0, n));
            }

            var reply = "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"forge\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), _stop.Token);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or SocketException) { }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        lock (_held) foreach (var c in _held) c.Dispose();
        _stop.Dispose();
    }
}

/// <summary>
/// A checkout whose origin is a <see cref="LapsedForge"/>, with no credential helper of its own - the helper
/// list is reset in the repository's own settings, so the machine's real credential manager is never asked.
/// </summary>
internal sealed class LapsedCheckout : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-lapsed-").FullName;

    public LapsedCheckout(LapsedForge forge)
    {
        Root = Path.Combine(_temp, "work");
        Directory.CreateDirectory(Root);
        Git("init", "--quiet", "-b", "main");
        Git("config", "credential.helper", "");
        Git("remote", "add", "origin", forge.Url);
    }

    public string Root { get; }

    private void Git(params string[] args)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = Root };
        foreach (var a in args) start.ArgumentList.Add(a);
        var result = GitProcess.Run(start);
        Assert.True(result.Ok, $"git {string.Join(' ', args)}: {result.Err}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Git as the runner starts it: with its prompts off and its input closed, ended at a time limit where it
/// talks to a remote, and with a credential refusal told apart from every other way a call can fail. The
/// processes are real git against a loopback server, since what a lapsed credential does to git is git's
/// own behaviour.
/// </summary>
public sealed class GitProcessTests
{
    private static ProcessStartInfo Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir };

        // The machine's own settings are none of this test's business: an empty file for the global
        // ones, and no system ones, so a credential manager installed here is never consulted.
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(Path.GetTempPath(), "hatch-empty-gitconfig");
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        foreach (var a in args) start.ArgumentList.Add(a);
        return start;
    }

    public GitProcessTests() => File.WriteAllText(Path.Combine(Path.GetTempPath(), "hatch-empty-gitconfig"), "");

    // ---- Hardened ----

    [Fact]
    public void Harden_turns_both_prompts_off_closes_the_input_and_opens_no_window()
    {
        var start = new ProcessStartInfo { FileName = "git" };

        GitProcess.Harden(start);

        Assert.Equal("never", start.Environment["GCM_INTERACTIVE"]);
        Assert.Equal("0", start.Environment["GIT_TERMINAL_PROMPT"]);
        Assert.True(start.RedirectStandardInput);
        Assert.True(start.CreateNoWindow);
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public void A_git_that_reads_its_input_reads_the_end_of_it_and_does_not_wait()
    {
        var clock = Stopwatch.StartNew();

        var result = GitProcess.Run(Git(Path.GetTempPath(), "hash-object", "--stdin"), TimeSpan.FromSeconds(30));

        Assert.True(result.Ok, result.Err);
        Assert.Equal("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", result.Out.Trim());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }

    [Fact]
    public void A_git_that_is_not_there_is_minus_one_with_nothing_said()
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = Path.Combine(Path.GetTempPath(), "hatch-no-such-directory") };
        start.ArgumentList.Add("--version");

        var result = GitProcess.Run(start);

        Assert.Equal(new GitProcess.Result(-1, "", "", false), result);
    }

    // ---- A credential that has lapsed ----

    [Fact]
    public void A_git_that_would_prompt_for_a_login_fails_fast_and_says_it_was_refused()
    {
        using var forge = new LapsedForge(silent: false);
        using var checkout = new LapsedCheckout(forge);
        var clock = Stopwatch.StartNew();

        var result = GitProcess.Run(Git(checkout.Root, "ls-remote", "--exit-code", "origin", "HEAD"), TimeSpan.FromSeconds(60));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
        Assert.False(result.TimedOut);
        Assert.NotEqual(0, result.Code);
        Assert.NotNull(GitProcess.Refusal(result.Err));
        Assert.Contains("terminal prompts disabled", GitProcess.Refusal(result.Err), StringComparison.OrdinalIgnoreCase);
    }

    // ---- A git that does not answer ----

    [Fact]
    public void A_git_that_never_hears_back_is_ended_at_its_limit_and_reported_as_a_failure()
    {
        using var forge = new LapsedForge(silent: true);
        using var checkout = new LapsedCheckout(forge);
        var clock = Stopwatch.StartNew();

        var result = GitProcess.Run(Git(checkout.Root, "ls-remote", "origin", "HEAD"), TimeSpan.FromSeconds(1));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.Code);
        Assert.Equal("git did not answer within 1s", result.Err);
        Assert.Null(GitProcess.Refusal(result.Err));
    }

    // ---- Which calls have a limit ----

    [Theory]
    [InlineData(new[] { "fetch", "--quiet", "origin" }, true)]
    [InlineData(new[] { "ls-remote", "--symref", "origin", "HEAD" }, true)]
    [InlineData(new[] { "push", "origin", "main" }, true)]
    [InlineData(new[] { "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", "fetch", "origin" }, true)]
    [InlineData(new[] { "-C", "elsewhere", "push", "origin" }, true)]
    [InlineData(new[] { "status", "--porcelain" }, false)]
    [InlineData(new[] { "-c", "commit.gpgsign=false", "commit", "-m", "fetch" }, false)]
    [InlineData(new[] { "clone", "--quiet", "remote", "path" }, false)]
    [InlineData(new string[0], false)]
    public void Only_a_fetch_an_ls_remote_or_a_push_talks_to_the_remote(string[] args, bool talks) =>
        Assert.Equal(talks, GitProcess.TalksToRemote(args));

    // ---- Told apart from the weather ----

    [Theory]
    [InlineData("fatal: could not read Username for 'https://forge.example': terminal prompts disabled",
        "fatal: could not read Username for 'https://forge.example': terminal prompts disabled")]
    [InlineData("fatal: could not read Password for 'https://u@forge.example': No such file or directory",
        "fatal: could not read Password for 'https://u@forge.example': No such file or directory")]
    [InlineData("remote: Invalid username or password.\nfatal: Authentication failed for 'https://forge.example/o/r.git/'",
        "remote: Invalid username or password.")]
    [InlineData("git@forge.example: Permission denied (publickey).\nfatal: Could not read from remote repository.",
        "git@forge.example: Permission denied (publickey).")]
    [InlineData("fatal: unable to access 'https://forge.example/o/r.git/': The requested URL returned error: 403",
        "fatal: unable to access 'https://forge.example/o/r.git/': The requested URL returned error: 403")]
    [InlineData("fatal: unable to access 'https://forge.example/o/r.git/': The requested URL returned error: 401",
        "fatal: unable to access 'https://forge.example/o/r.git/': The requested URL returned error: 401")]
    [InlineData("Cannot prompt because user interactivity has been disabled.\nfatal: could not read Username",
        "Cannot prompt because user interactivity has been disabled.")]
    public void A_refusal_for_want_of_credentials_reads_as_git_one_reason_line(string err, string line) =>
        Assert.Equal(line, GitProcess.Refusal(err));

    [Theory]
    [InlineData("")]
    [InlineData("fatal: unable to access 'https://forge.example/o/r.git/': Could not resolve host: forge.example")]
    [InlineData("fatal: unable to access 'https://forge.example/o/r.git/': Failed to connect to forge.example port 443: Connection refused")]
    [InlineData("fatal: unable to access 'https://forge.example/o/r.git/': The requested URL returned error: 503")]
    [InlineData("fatal: unable to access 'https://forge.example/o/r.git/': The requested URL returned error: 404")]
    [InlineData("fatal: 'origin' does not appear to be a git repository")]
    [InlineData("git did not answer within 120s")]
    [InlineData("To forge.example:o/r.git\n ! [rejected] main -> main (non-fast-forward)")]
    public void A_network_fault_a_timeout_or_any_other_failure_is_not_a_refusal(string err) =>
        Assert.Null(GitProcess.Refusal(err));

    [Fact]
    public void Nothing_said_is_not_a_refusal() => Assert.Null(GitProcess.Refusal(null));
}
