using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Hatch.Cli;

/// <summary>
/// The one way the runner starts git: with every prompt turned off, its input
/// closed, no window, and - for the calls that talk to a remote - a time limit.
/// </summary>
/// <remarks>
/// <para>Git Credential Manager answers a lapsed credential by opening a sign-in
/// window on the desktop and waiting for somebody to use it. The loop is one
/// thread and its fetch had no time limit, so a runner whose git credential
/// lapsed sat on that window for hours, heartbeating all the while. With
/// <c>GCM_INTERACTIVE=never</c> and <c>GIT_TERMINAL_PROMPT=0</c> git fails with
/// an error instead, and the error is what <see cref="Refusal"/> reads.</para>
///
/// <para>A prompt this cannot turn off - an <c>ssh</c> passphrase read from the
/// terminal, a credential helper that ignores both variables - is what the limit
/// is for: a fetch, <c>ls-remote</c> or push that runs past it is ended with
/// everything it started, and reads as a failed call.</para>
/// </remarks>
internal static partial class GitProcess
{
    /// <summary>How long a call that talks to the remote has before it is ended. Two minutes: a slow fetch of a large repository is not a hang.</summary>
    public static readonly TimeSpan RemoteLimit = TimeSpan.FromSeconds(120);

    /// <summary>How long the output is waited for after git has exited, for a grandchild that outlived it and kept a pipe open.</summary>
    private static readonly TimeSpan Drain = TimeSpan.FromSeconds(5);

    /// <summary>What git said and did: the exit code, what it printed, and whether it was ended at its limit.</summary>
    public readonly record struct Result(int Code, string Out, string Err, bool TimedOut)
    {
        public bool Ok => Code == 0;
    }

    /// <summary>The bytes version of <see cref="Result"/>, for the one read that cannot afford a decode.</summary>
    public readonly record struct BytesResult(int Code, byte[] Out, string Err, bool TimedOut);

    /// <summary>
    /// Turns git's prompts off on <paramref name="start"/>: no credential window, no terminal
    /// question, a closed input and no console window. Everything else about the start is the caller's.
    /// </summary>
    public static void Harden(ProcessStartInfo start)
    {
        start.RedirectStandardInput = true;
        start.CreateNoWindow = true;
        start.UseShellExecute = false;
        Prompts(start.Environment);
    }

    /// <summary>The two variables that turn git's prompts off, set over <paramref name="environment"/>.</summary>
    public static void Prompts(IDictionary<string, string?> environment)
    {
        environment["GCM_INTERACTIVE"] = "never";
        environment["GIT_TERMINAL_PROMPT"] = "0";
    }

    /// <summary>
    /// Whether <paramref name="args"/> is a call that talks to the remote - <c>fetch</c>,
    /// <c>ls-remote</c> or <c>push</c> - past any <c>-c name=value</c> pairs and <c>-C dir</c> in front.
    /// </summary>
    public static bool TalksToRemote(IReadOnlyList<string> args)
    {
        var i = 0;
        while (i + 1 < args.Count && (args[i] == "-c" || args[i] == "-C")) i += 2;
        return i < args.Count && args[i] is "fetch" or "ls-remote" or "push";
    }

    /// <summary>
    /// Starts <paramref name="start"/>, hardened, and waits for it. With a <paramref name="limit"/> a git
    /// that runs past it is ended, whole tree, and the answer is <c>-1</c> with
    /// <c>git did not answer within Ns</c> on stderr. A git that is not there is <c>-1</c> and nothing.
    /// </summary>
    public static Result Run(ProcessStartInfo start, TimeSpan? limit = null)
    {
        var r = Drive(start, limit, p => p.StandardOutput.ReadToEndAsync(), "");
        return new Result(r.Code, r.Out, r.Err, r.TimedOut);
    }

    /// <summary>
    /// <see cref="Run"/> where the output is bytes. Reads <see cref="Process.StandardOutput"/>'s
    /// <c>BaseStream</c> directly, and never a read method on <see cref="Process.StandardOutput"/>
    /// itself: the first of those triggers the <c>StreamReader</c>'s BOM/encoding detection, which can
    /// consume leading bytes before <c>BaseStream</c> is ever touched.
    /// </summary>
    public static BytesResult RunBytes(ProcessStartInfo start, TimeSpan? limit = null)
    {
        var r = Drive(start, limit, async p =>
        {
            using var buffer = new MemoryStream();
            await p.StandardOutput.BaseStream.CopyToAsync(buffer);
            return buffer.ToArray();
        }, Array.Empty<byte>());
        return new BytesResult(r.Code, r.Out, r.Err, r.TimedOut);
    }

    private static (int Code, T Out, string Err, bool TimedOut) Drive<T>(
        ProcessStartInfo start, TimeSpan? limit, Func<Process, Task<T>> readOut, T empty)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        Harden(start);

        try
        {
            using var process = Process.Start(start);
            if (process is null) return (-1, empty, "", false);

            // Closed at once: a git that asks something reads the end of its input and gives up,
            // instead of waiting on a person who is not there.
            try { process.StandardInput.Close(); } catch (IOException) { }

            // Both at once: a command with more to say on stderr than a pipe holds would otherwise
            // wait for a reader that is busy on stdout.
            var stdout = readOut(process);
            var stderr = process.StandardError.ReadToEndAsync();

            var ended = limit is { } l
                ? process.WaitForExit((int)Math.Min(l.TotalMilliseconds, int.MaxValue))
                : process.WaitForExit(Timeout.Infinite);
            if (!ended)
            {
                // The readers are not awaited: a grandchild that outlived the kill can hold a pipe
                // open, and a call that is already late must not wait on it.
                try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                return (-1, empty, $"git did not answer within {Seconds(limit!.Value)}s", true);
            }

            try { Task.WaitAll([stdout, stderr], Drain); } catch (AggregateException) { }
            return (process.ExitCode,
                stdout.IsCompletedSuccessfully ? stdout.Result : empty,
                stderr.IsCompletedSuccessfully ? stderr.Result : "",
                false);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return (-1, empty, "", false);
        }
    }

    private static int Seconds(TimeSpan limit) => Math.Max(1, (int)Math.Round(limit.TotalSeconds));

    /// <summary>
    /// The one line of what git said when it was refused for want of credentials, or null: a network
    /// fault, a timeout and every other failure are not a refusal. The line is git's own and is left
    /// for the caller to mask.
    /// </summary>
    public static string? Refusal(string? err)
    {
        if (string.IsNullOrEmpty(err)) return null;

        foreach (var raw in err.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0 && Refused().IsMatch(line)) return line;
        }

        return null;
    }

    [GeneratedRegex(
        @"terminal prompts disabled|could not read (Username|Password)|Authentication failed|Permission denied \(publickey|Invalid username or password|user interactivity has been disabled|returned error: 40[13]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Refused();
}
