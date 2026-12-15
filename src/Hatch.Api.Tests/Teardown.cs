using System.Diagnostics;
using System.Text;

namespace Hatch.Api.Tests;

/// <summary>
/// One step of a case's teardown: what it is called, the budget it alone may
/// spend, and the work. <paramref name="Diagnose"/>, if given, is asked what
/// the world looks like when this phase times out, so the failure explains the
/// stall rather than only reporting it.
/// </summary>
internal sealed record TeardownPhase(string Name, TimeSpan Budget, Func<Task> Work, Func<Task<string>>? Diagnose = null);

/// <summary>
/// A teardown in which at least one phase failed. The message names the first
/// phase that failed, then how long every phase took, then each failure; the
/// failures themselves are the inner exceptions, first first.
/// </summary>
internal sealed class TeardownFailedException(string message, IReadOnlyList<Exception> failures)
    : AggregateException(message, failures);

/// <summary>
/// Runs a case's teardown phases one after another, each on a budget of its
/// own. A phase that throws or stalls does not stop the ones after it - the
/// last of them is what drops the scratch databases, and that must happen
/// however an earlier one went - and the failure that is finally thrown names
/// the phase that failed first, not whichever phase happened to fail last.
/// </summary>
internal static class Teardown
{
    /// <summary>How long a phase's diagnosis may take. It runs while the case is failing and must not hold it up.</summary>
    private static readonly TimeSpan DiagnoseBudget = TimeSpan.FromSeconds(5);

    public static async Task RunAsync(IReadOnlyList<TeardownPhase> phases, Func<string> logsSoFar)
    {
        var timings = new List<string>();
        var failures = new List<Exception>();
        string? firstFailed = null;

        foreach (var phase in phases)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                await new Deadline(phase.Budget, logsSoFar).BoundAsync(phase.Name, phase.Work);
                timings.Add($"{phase.Name}: {watch.Elapsed.TotalSeconds:0.0}s");
            }
            catch (Exception ex)
            {
                var stalled = ex is DeadlineExceededException;
                timings.Add($"{phase.Name}: {watch.Elapsed.TotalSeconds:0.0}s {(stalled ? "STALLED" : "FAILED")}");
                firstFailed ??= phase.Name;
                failures.Add(stalled && phase.Diagnose is not null
                    ? new InvalidOperationException(await DiagnoseAsync(phase), ex)
                    : ex);
            }
        }

        if (failures.Count == 0) return;

        var message = new StringBuilder()
            .AppendLine($"Teardown failed in '{firstFailed}'. Phases: {string.Join("; ", timings)}.");
        foreach (var failure in failures)
            message.AppendLine().AppendLine(failure.InnerException is DeadlineExceededException ? failure.Message + Environment.NewLine + failure.InnerException.Message : failure.Message);
        throw new TeardownFailedException(message.ToString(), failures);
    }

    /// <summary>What the phase's diagnosis says, or why it could not - never a throw, since it is only ever the second thing wrong.</summary>
    private static async Task<string> DiagnoseAsync(TeardownPhase phase)
    {
        var header = $"'{phase.Name}' stalled. State at the stall:";
        try
        {
            var diagnosis = phase.Diagnose!();
            if (await Task.WhenAny(diagnosis, Task.Delay(DiagnoseBudget)) != diagnosis)
            {
                _ = diagnosis.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return $"{header} not read - the diagnosis itself took over {DiagnoseBudget.TotalSeconds:0}s.";
            }
            return $"{header}{Environment.NewLine}{await diagnosis}";
        }
        catch (Exception ex)
        {
            return $"{header} not read - {ex.GetType().Name}: {ex.Message}";
        }
    }
}
