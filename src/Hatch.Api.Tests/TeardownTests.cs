using System.Reflection;
using Quartz;

namespace Hatch.Api.Tests;

/// <summary>
/// <see cref="Teardown"/> and <see cref="FirstFirings"/>' cap, with no test host
/// and no Postgres: HA-3109's two promises, that a stalled teardown fails
/// naming the phase that stalled and still drops the databases.
/// </summary>
public class TeardownTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task APhaseThatNeverReturns_StillRunsTheDrop_AndTheFailureNamesIt()
    {
        var dropped = false;
        var neverReturns = new TaskCompletionSource();

        var ex = await Assert.ThrowsAsync<TeardownFailedException>(() => Teardown.RunAsync(
        [
            new TeardownPhase("stopping the host", Short, () => neverReturns.Task),
            new TeardownPhase("dropping the scratch databases", Plenty, () => { dropped = true; return Task.CompletedTask; }),
        ], () => ""));

        Assert.True(dropped);
        Assert.StartsWith("Teardown failed in 'stopping the host'.", ex.Message, StringComparison.Ordinal);
        Assert.Contains("stopping the host:", ex.Message, StringComparison.Ordinal);
        Assert.Contains("STALLED", ex.Message, StringComparison.Ordinal);
        Assert.Contains("dropping the scratch databases:", ex.Message, StringComparison.Ordinal);
        Assert.Single(ex.InnerExceptions);
        Assert.IsType<DeadlineExceededException>(ex.InnerExceptions[0]);
    }

    [Fact]
    public async Task APhaseThatThrows_StillRunsTheDrop_AndTheOriginalExceptionSurvives()
    {
        var dropped = false;
        var original = new InvalidOperationException("the host would not stop");

        var ex = await Assert.ThrowsAsync<TeardownFailedException>(() => Teardown.RunAsync(
        [
            new TeardownPhase("stopping the host", Plenty, () => throw original),
            new TeardownPhase("dropping the scratch databases", Plenty, () => { dropped = true; return Task.CompletedTask; }),
        ], () => ""));

        Assert.True(dropped);
        Assert.Same(original, Assert.Single(ex.InnerExceptions));
        Assert.Contains("the host would not stop", ex.Message, StringComparison.Ordinal);
        Assert.Contains("FAILED", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALaterFailure_DoesNotReplaceTheFirst()
    {
        var first = new InvalidOperationException("first");
        var second = new InvalidOperationException("second");

        var ex = await Assert.ThrowsAsync<TeardownFailedException>(() => Teardown.RunAsync(
        [
            new TeardownPhase("settling", Plenty, () => throw first),
            new TeardownPhase("stopping", Plenty, () => Task.CompletedTask),
            new TeardownPhase("dropping", Plenty, () => throw second),
        ], () => ""));

        Assert.StartsWith("Teardown failed in 'settling'.", ex.Message, StringComparison.Ordinal);
        Assert.Equal<Exception>([first, second], ex.InnerExceptions);
        Assert.Contains("second", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryPhaseGetsABudgetOfItsOwn()
    {
        var ranAfter = false;

        // The first phase spends its whole budget; the second's is not the same stopwatch.
        var ex = await Assert.ThrowsAsync<TeardownFailedException>(() => Teardown.RunAsync(
        [
            new TeardownPhase("stalls", Short, () => new TaskCompletionSource().Task),
            new TeardownPhase("takes a while", Plenty, async () => { await Task.Delay(Short * 3); ranAfter = true; }),
        ], () => ""));

        Assert.True(ranAfter);
        Assert.Single(ex.InnerExceptions);
    }

    [Fact]
    public async Task PhasesThatAllPass_ThrowNothing() =>
        await Teardown.RunAsync([new TeardownPhase("one", Plenty, () => Task.CompletedTask), new TeardownPhase("two", Plenty, () => Task.CompletedTask)], () => "");

    [Fact]
    public async Task AStalledPhase_PutsItsDiagnosisAndTheLogInTheFailure()
    {
        var ex = await Assert.ThrowsAsync<TeardownFailedException>(() => Teardown.RunAsync(
        [
            new TeardownPhase("stopping the host", Short, () => new TaskCompletionSource().Task, () => Task.FromResult("Scheduler: IsShutdown=False")),
        ], () => "a line the host logged"));

        Assert.Contains("Scheduler: IsShutdown=False", ex.Message, StringComparison.Ordinal);
        Assert.Contains("a line the host logged", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADiagnosisThatThrowsOrHangs_NeverReplacesTheStall()
    {
        var throws = await Assert.ThrowsAsync<TeardownFailedException>(() => Teardown.RunAsync(
        [
            new TeardownPhase("stopping the host", Short, () => new TaskCompletionSource().Task, () => throw new InvalidOperationException("no scheduler")),
        ], () => ""));
        Assert.StartsWith("Teardown failed in 'stopping the host'.", throws.Message, StringComparison.Ordinal);
        Assert.Contains("no scheduler", throws.Message, StringComparison.Ordinal);
        Assert.Contains("did not finish inside", throws.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASettleWhoseStoreCallsNeverReturn_LetsGoAtItsCap()
    {
        var scheduler = DispatchProxy.Create<IScheduler, StuckScheduler>();

        // WaitAsync is the test's own guard: without the token reaching the calls, this never returns.
        await FirstFirings.SettleAsync(scheduler, TimeSpan.FromMilliseconds(200)).WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>A scheduler whose store never answers, and which stops waiting only when the token it was handed fires.</summary>
    public class StuckScheduler : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var token = args!.OfType<CancellationToken>().Single();
            if (targetMethod!.ReturnType == typeof(Task)) return StuckVoid(token);

            var result = targetMethod.ReturnType.GetGenericArguments()[0];
            return typeof(StuckScheduler).GetMethod(nameof(Stuck), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(result).Invoke(null, [token]);
        }

        private static async Task StuckVoid(CancellationToken token) => await Task.Delay(Timeout.Infinite, token);

        private static async Task<T> Stuck<T>(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return default!;
        }
    }
}
