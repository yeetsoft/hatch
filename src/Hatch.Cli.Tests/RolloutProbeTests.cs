using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>
/// HA-3771: scripts/rollout-probe.sh runs against a board with the wall up.
/// The script is run for real, against a listener that answers each path as
/// the case says, and stopped with SIGINT after a few rounds.
/// </summary>
public sealed class RolloutProbeTests
{
    private const string Revision = "Hatch-Revision";

    [Fact]
    public async Task A_walled_board_is_probed_and_its_sign_in_bundle_asked_for()
    {
        if (OperatingSystem.IsWindows()) return;

        await using var board = Board.Start(path => path switch
        {
            "/" => new Answer(401, "", Revision: "abc"),
            "/api/hatch-revision" => new Answer(200, "{}"),
            "/auth/" => new Answer(200, "<html><script type=\"module\" crossorigin src=\"/auth/assets/index-x.js\"></script></html>"),
            "/auth/assets/index-x.js" => new Answer(200, "x"),
            _ => new Answer(404, ""),
        });

        var run = await Run(board.Base, runFor: TimeSpan.FromSeconds(3));

        Assert.Equal(0, run.Exit);
        Assert.Matches(@"sent \d+, failed 0\s*$", run.Output);
        Assert.True(Sent(run.Output) >= 6, run.Output);
        Assert.Contains("/auth/assets/index-x.js", board.Asked);
        Assert.Contains("the wall is up", run.Error);
    }

    [Fact]
    public async Task A_walled_board_with_no_sign_in_page_still_runs_and_says_it_skips_the_asset()
    {
        if (OperatingSystem.IsWindows()) return;

        await using var board = Board.Start(path => path switch
        {
            "/" => new Answer(302, "", Revision: "abc"),
            "/api/hatch-revision" => new Answer(200, "{}"),
            _ => new Answer(404, ""),
        });

        var run = await Run(board.Base, runFor: TimeSpan.FromSeconds(3));

        Assert.Equal(0, run.Exit);
        Assert.Matches(@"sent \d+, failed 0\s*$", run.Output);
        Assert.Contains("not asking for an asset", run.Error);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(302)]
    [InlineData(503)]
    public async Task A_refusal_with_no_revision_header_at_the_start_fails_with_exit_two(int status)
    {
        if (OperatingSystem.IsWindows()) return;

        await using var board = Board.Start(_ => new Answer(status, ""));

        var run = await Run(board.Base, runFor: TimeSpan.FromSeconds(10));

        Assert.Equal(2, run.Exit);
        Assert.Contains($"answered {status}", run.Error);
    }

    [Fact]
    public async Task A_board_that_is_not_there_fails_with_exit_two()
    {
        if (OperatingSystem.IsWindows()) return;

        var run = await Run($"http://127.0.0.1:{ClosedPort()}", runFor: TimeSpan.FromSeconds(10));

        Assert.Equal(2, run.Exit);
    }

    [Fact]
    public async Task A_walled_board_that_goes_away_mid_run_prints_refused_lines_and_exits_one()
    {
        if (OperatingSystem.IsWindows()) return;

        var board = Board.Start(path => path switch
        {
            "/" => new Answer(401, "", Revision: "abc"),
            "/api/hatch-revision" => new Answer(200, "{}"),
            "/auth/" => new Answer(200, "<script src=\"/auth/assets/index-x.js\"></script>"),
            "/auth/assets/index-x.js" => new Answer(200, "x"),
            _ => new Answer(404, ""),
        });

        var run = Run(board.Base, runFor: TimeSpan.FromSeconds(4), whileRunning: async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1.5));
            await board.DisposeAsync();
        });

        var result = await run;

        Assert.Equal(1, result.Exit);
        Assert.Contains(" refused ", result.Output);
        Assert.Matches(@"sent \d+, failed [1-9]\d*\s*$", result.Output);
    }

    [Fact]
    public async Task A_board_with_the_wall_off_is_probed_as_before()
    {
        if (OperatingSystem.IsWindows()) return;

        await using var board = Board.Start(path => path switch
        {
            "/" => new Answer(200, "<script type=\"module\" src=\"/assets/index-x.js\"></script>"),
            "/api/hatch-revision" => new Answer(200, "{}"),
            "/assets/index-x.js" => new Answer(200, "x"),
            _ => new Answer(404, ""),
        });

        var run = await Run(board.Base, runFor: TimeSpan.FromSeconds(3));

        Assert.Equal(0, run.Exit);
        Assert.Matches(@"sent \d+, failed 0\s*$", run.Output);
        Assert.Contains("/assets/index-x.js", board.Asked);
        Assert.DoesNotContain("/auth/", string.Join(' ', board.Asked));
    }

    [Fact]
    public async Task A_walled_refusal_on_any_path_but_the_front_page_still_fails()
    {
        if (OperatingSystem.IsWindows()) return;

        await using var board = Board.Start(path => path switch
        {
            "/" => new Answer(401, "", Revision: "abc"),
            "/api/hatch-revision" => new Answer(401, "", Revision: "abc"),
            _ => new Answer(404, ""),
        });

        var run = await Run(board.Base, runFor: TimeSpan.FromSeconds(3));

        Assert.Equal(1, run.Exit);
        Assert.Contains("/api/hatch-revision 401", run.Output);
    }

    private static int Sent(string output)
    {
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last();
        return int.Parse(line.Split(' ')[1].TrimEnd(','));
    }

    private static async Task<(int Exit, string Output, string Error)> Run(string baseAddress, TimeSpan runFor, Func<Task>? whileRunning = null)
    {
        var info = new ProcessStartInfo("/bin/sh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.Combine(Root(), "scripts", "rollout-probe.sh"));
        info.ArgumentList.Add(baseAddress);

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var side = whileRunning?.Invoke() ?? Task.CompletedTask;

        // A probe that fails to start ends by itself; one that runs is stopped, as a person would, with Ctrl-C.
        if (!process.WaitForExit(runFor))
        {
            Signal(process.Id, "INT");
            if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
        }

        await side;
        return (process.ExitCode, await output, await error);
    }

    /// <summary>Ctrl-C to a background-free child: the shell takes INT as a trap, then ends the script.</summary>
    private static void Signal(int pid, string name)
    {
        using var kill = Process.Start(new ProcessStartInfo("/bin/kill", $"-{name} {pid}") { UseShellExecute = false })!;
        kill.WaitForExit();
    }

    /// <summary>A port nothing listens on, for a refused connection only. It is not held, so never bind it.</summary>
    private static int ClosedPort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "rollout-probe.sh"))) return directory.FullName;
        }

        throw new FileNotFoundException($"Could not find scripts/rollout-probe.sh above {AppContext.BaseDirectory}.");
    }

    private sealed record Answer(int Status, string Body, string? Revision = null);

    /// <summary>A board on a free loopback port that answers each path as the case scripts it, and remembers what was asked.</summary>
    private sealed class Board : IAsyncDisposable
    {
        private readonly HttpListener _listener;
        private readonly Task _loop;
        private readonly List<string> _asked = [];

        public string Base { get; }
        public string[] Asked { get { lock (_asked) return [.. _asked]; } }

        private Board(Func<string, Answer> answer)
        {
            (_listener, var url) = LoopbackListener.Start();
            Base = url;
            _loop = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var context = await _listener.GetContextAsync();
                        var path = context.Request.Url!.AbsolutePath;
                        lock (_asked) _asked.Add(path);
                        var reply = answer(path);
                        var bytes = Encoding.UTF8.GetBytes(reply.Body);
                        context.Response.StatusCode = reply.Status;
                        context.Response.ContentType = "text/html";
                        if (reply.Revision is not null) context.Response.AddHeader(Revision, reply.Revision);
                        context.Response.ContentLength64 = bytes.Length;
                        await context.Response.OutputStream.WriteAsync(bytes);
                        context.Response.Close();
                    }
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
            });
        }

        public static Board Start(Func<string, Answer> answer) => new(answer);

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            await _loop;
        }
    }
}
