using System.Diagnostics;
using System.Text;

namespace Hatch.Cli;

/// <summary>
/// The spawn, generic over which agent's CLI is being run - see <see
/// cref="IAgentAdapter"/> for the half of this that differs by agent.
/// <paramref name="onError"/> takes each line the child writes to its standard
/// error, exactly as written; with none, those lines are dropped.
/// </summary>
public sealed class AgentSessionRunner(
    IAgentAdapter adapter, Action<string>? onError = null, TimeSpan? passCap = null) : ISessionRunner, IUsageProbe
{
    /// <summary>How long a pass is given before it is killed.</summary>
    public static readonly TimeSpan PassCeiling = TimeSpan.FromMinutes(10);

    public bool CanSpawn(out string refusal) => adapter.CanSpawn(out refusal);

    /// <summary>
    /// Names the issue the session was spawned for in <c>HATCH_SESSION_ISSUE</c>.
    /// A spawn with no issue has the variable removed, since the start info's
    /// environment begins as a copy of the parent's and a person's shell may
    /// hold it. Nothing else sets it.
    /// </summary>
    private static void MarkSession(ProcessStartInfo start, SessionRequest request)
    {
        if (request.Issue is { Length: > 0 } key)
            start.Environment[Cli.SessionIssueVariable] = key;
        else
            start.Environment.Remove(Cli.SessionIssueVariable);
    }

    public async Task<SessionResult> RunAsync(
        SessionRequest request, Action<string>? onLine, CancellationToken ct, Action<int, DateTime>? onStarted = null)
    {
        var start = adapter.BuildHeadless(request);
        MarkSession(start, request);

        // The adapters build their own start info and none redirects this. Left
        // alone, the child's stderr is the runner's own console, under the
        // readout and outside its row count.
        start.RedirectStandardError = true;

        try
        {
            using var process = new Process { StartInfo = start };
            process.Start();

            // On Windows the session goes in a job, so what it started and left
            // running can be ended once it is done. Not kill-on-close: a loop that
            // dies leaves its session running, for the next loop to end.
            using var job = OperatingSystem.IsWindows() ? WindowsJob.TryCreate() : null;
            job?.TryAdd(process);

            if (onStarted is not null)
            {
                try
                {
                    onStarted(process.Id, process.StartTime.ToUniversalTime());
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // A child that exited at once has no start time to read,
                    // and nothing left running to leave a record of.
                }
            }

            // The prompt goes in on stdin rather than as an argument - it is long,
            // and an argument list is the one place where "long" has a limit worth
            // avoiding. An adapter that delivers it another way is left with a
            // stdin that reads EOF rather than the terminal.
            Task writing;
            if (adapter.PromptOnStdin)
            {
                writing = Task.Run(async () =>
                {
                    try
                    {
                        await process.StandardInput.WriteAsync(request.Prompt);
                        process.StandardInput.Close();
                    }
                    catch (IOException)
                    {
                        // The child ended - or was stopped - before it read the
                        // prompt. That is its exit code's to report, not a reason
                        // for the spawn to throw and lose it.
                    }
                }, CancellationToken.None);
            }
            else
            {
                if (start.RedirectStandardInput) process.StandardInput.Close();
                writing = Task.CompletedTask;
            }

            var collected = new StringBuilder();
            var stderr = new Tail();
            var stray = new Tail();
            var reading = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                {
                    // Not an event: what a CLI says on stdout when it dies before
                    // it streams anything. A cheap test rather than parsing every
                    // line twice, and a line cut off mid-write lands here too.
                    var trimmed = line.Trim();
                    if (!(trimmed.StartsWith('{') && trimmed.EndsWith('}'))) stray.Add(line);

                    if (onLine is null) collected.AppendLine(line);
                    else onLine(line);
                }
            }, CancellationToken.None);

            // Read beside stdout, so a child that fills either pipe cannot stall
            // on the other.
            var errors = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line)
                {
                    onError?.Invoke(line);
                    stderr.Add(line);
                }
            }, CancellationToken.None);

            try
            {
                await process.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Stop(process);
            }

            // The agent CLI is done, or was stopped. Whatever it left running goes
            // now, before the readers are awaited: a leftover that holds the
            // session's output open would otherwise hold them.
            job?.End();

            // Whatever was written before the kill is still worth having, and the
            // reader ends of its own accord once the pipe closes.
            await Task.WhenAll(writing, reading, errors).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            await process.WaitForExitAsync(CancellationToken.None);

            return new SessionResult(process.ExitCode, collected.ToString(), stderr.ToList(), stray.ToList());
        }
        finally
        {
            adapter.Release(request);
        }
    }

    /// <summary>
    /// One reading-only conversation turn: spawned through the adapter, its
    /// stream read back as pieces. Cancelling kills the process tree. No
    /// <c>HATCH_SESSION_ISSUE</c>: a turn is no ticket's session, and holds no claim.
    /// </summary>
    public async Task<TurnResult> RunTurnAsync(
        ConversationTurnRequest request, Action<TurnPiece> onPiece, CancellationToken ct)
    {
        // An id the caller made up names nothing for an agent that makes its own.
        var named = adapter.TakesSessionId || request.Resume ? request.AgentSessionId : "";

        if (!adapter.CanConverse(out var refusal))
            return new TurnResult(1, named, 0, null, refusal);

        var start = adapter.BuildConversationTurn(request);
        start.RedirectStandardError = true;

        using var process = new Process { StartInfo = start };
        process.Start();

        var writing = Task.Run(async () =>
        {
            try
            {
                await process.StandardInput.WriteAsync(request.Prompt);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The child ended before it read the prompt: its exit code's to report.
            }
        }, CancellationToken.None);

        var reader = adapter.CreateTurnReader(request);
        var stderr = new Tail();
        var reading = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                foreach (var piece in reader.Feed(line)) onPiece(piece);
        }, CancellationToken.None);

        var errors = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line)
            {
                onError?.Invoke(line);
                stderr.Add(line);
            }
        }, CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            Stop(process);
        }

        await Task.WhenAll(writing, reading, errors).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);

        var exit = process.ExitCode;
        var said = reader.Result;
        var wrote = exit == 0 ? null : string.Join('\n', stderr.ToList());

        // What the stream says went wrong beats stderr, where a CLI also writes warnings.
        var error = said?.Error is { Length: > 0 } why ? why : wrote is { Length: > 0 } ? wrote : null;

        return new TurnResult(
            exit, reader.SessionId is { Length: > 0 } id ? id : named,
            said?.Tokens ?? 0, said?.Cost, error);
    }

    /// <summary>
    /// One pass: the agent is started in a new empty folder, handed the text on stdin, and read to its closing
    /// answer. Capped at <see cref="PassCeiling"/>, then killed with its tree; so is a cancel. The folder is
    /// removed whatever happens. An agent that cannot be started bare returns its refusal and makes no folder.
    /// </summary>
    public async Task<TurnResult> RunPassAsync(PassRequest request, CancellationToken ct)
    {
        if (!adapter.CanTakePass(out var refusal))
            return new TurnResult(1, "", 0, null, refusal);

        var cap = passCap ?? PassCeiling;
        var folder = Path.Combine(Path.GetTempPath(), "passes", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            var start = adapter.BuildPass(request, folder);
            start.RedirectStandardError = true;

            using var process = new Process { StartInfo = start };
            process.Start();

            var writing = Task.Run(async () =>
            {
                try
                {
                    await process.StandardInput.WriteAsync(request.Prompt);
                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // The child ended before it read the prompt: its exit code's to report.
                }
            }, CancellationToken.None);

            var reader = adapter.CreatePassReader(request);
            var stderr = new Tail();
            var reading = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                    reader.Feed(line);
            }, CancellationToken.None);

            var errors = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line)
                {
                    onError?.Invoke(line);
                    stderr.Add(line);
                }
            }, CancellationToken.None);

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(cap);
            var overran = false;
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                overran = !ct.IsCancellationRequested;
                Stop(process);
            }

            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(writing, reading, errors).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);

            var exit = process.ExitCode;
            var result = reader.Result;
            var wrote = exit == 0 ? null : string.Join("\n", stderr.ToList());
            var error = result?.Error is { Length: > 0 } why ? why : wrote is { Length: > 0 } ? wrote : null;

            if (overran)
                return new TurnResult(
                    exit == 0 ? 1 : exit, "", result?.Tokens ?? 0, result?.Cost,
                    "the pass ran over 10 minutes and was stopped", result?.Counts);

            if (exit == 0 && result is null)
                return new TurnResult(1, "", 0, null, "the agent ended without an answer");

            return new TurnResult(exit, "", result?.Tokens ?? 0, result?.Cost, error, result?.Counts, result?.Said);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A folder that will not go is a temp folder; nothing in it was a secret.
            }
        }
    }

    public async Task<int> AttachAsync(SessionRequest request, CancellationToken ct)
    {
        var start = adapter.BuildAttached(request);
        MarkSession(start, request);

        try
        {
            using var process = new Process { StartInfo = start };
            process.Start();

            try
            {
                await process.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Stop(process);
                await process.WaitForExitAsync(CancellationToken.None);
            }

            return process.ExitCode;
        }
        finally
        {
            adapter.Release(request);
        }
    }

    public Task<IReadOnlyList<string>?> ProbeAsync(string tempDirectory, CancellationToken ct) =>
        adapter.Probe?.ProbeAsync(tempDirectory, ct) ?? Task.FromResult<IReadOnlyList<string>?>(null);

    public string? OffReason => adapter.Probe?.OffReason;

    /// <summary>
    /// The whole tree, because a session has spawned tools of its own and a
    /// lease that is over should not leave a `make test` running for four more
    /// minutes on a ticket somebody else now holds.
    /// </summary>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or SystemException)
        {
            // It ended between the question and the answer, which is the
            // outcome that was being asked for.
        }
    }
}
