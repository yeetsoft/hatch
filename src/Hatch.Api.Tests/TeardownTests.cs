using System.Reflection;
using Hatch.Api.Jobs;
using Microsoft.Extensions.DependencyInjection;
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
        var services = new ServiceCollection().AddSingleton(scheduler).BuildServiceProvider();

        // WaitAsync is the test's own guard: without the token reaching the calls, this never returns.
        await FirstFirings.SettleAsync(services, TimeSpan.FromMilliseconds(200)).WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AJobAddedToTheHost_IsWaitedFor_WithoutFirstFiringsNamingIt()
    {
        var scheduler = DispatchProxy.Create<IScheduler, ScriptedScheduler>();
        var script = (ScriptedScheduler)(object)scheduler;
        var services = new ServiceCollection()
            .AddSingleton(scheduler)
            .AddScoped<IAppJob, AddedJob>()
            .BuildServiceProvider();
        script.Unfired = JobsInit.TriggerKeyFor(new AddedJob());

        var settling = FirstFirings.SettleAsync(services, Plenty);

        // Long enough for the idle samples to have all been taken, were the added job not being waited for.
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.False(settling.IsCompleted, "the helper returned while the added job had not fired");
        Assert.Equal(0, script.Standbys);

        script.Unfired = null;
        await settling.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(script.Standbys >= 1, "the scheduler was not put on standby");
    }

    [Fact]
    public async Task AStoreThatCancelsAsQuartzDoes_LetsGoAtTheCap_AndStillAsksForStandby()
    {
        var scheduler = DispatchProxy.Create<IScheduler, QuartzStyleStuckScheduler>();
        var stuck = (QuartzStyleStuckScheduler)(object)scheduler;
        var services = new ServiceCollection().AddSingleton(scheduler).BuildServiceProvider();

        // The test's own guard again: a wrapped cancellation that escapes fails here, with the wrapper.
        await FirstFirings.SettleAsync(services, TimeSpan.FromMilliseconds(200)).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(stuck.Standbys >= 1, "the scheduler was not put on standby");
    }

    [Fact]
    public async Task AStoreThatFailsForAnotherReason_StillFailsTheTest()
    {
        var scheduler = DispatchProxy.Create<IScheduler, QuartzStyleStuckScheduler>();
        var stuck = (QuartzStyleStuckScheduler)(object)scheduler;
        stuck.FailWith = new JobPersistenceException("Couldn't retrieve trigger: connection refused", new InvalidOperationException("connection refused"));
        var services = new ServiceCollection().AddSingleton(scheduler).BuildServiceProvider();

        var ex = await Assert.ThrowsAsync<JobPersistenceException>(() => FirstFirings.SettleAsync(services, Plenty));
        Assert.Contains("connection refused", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A job a test adds to a host: in a group and under a name no helper has been told.</summary>
    private sealed class AddedJob : IAppJob
    {
        public string Name => "Added";

        public string Group => "TeardownTests";

        public TimeSpan Interval => TimeSpan.FromSeconds(1);

        public Task Execute(IJobExecutionContext context) => Task.CompletedTask;
    }

    /// <summary>A scheduler that reports every trigger as fired but one, and counts the standby calls it gets.</summary>
    public class ScriptedScheduler : DispatchProxy
    {
        private int standbys;

        /// <summary>The trigger that has not fired yet; null once it has.</summary>
        public volatile TriggerKey? Unfired;

        public int Standbys => Volatile.Read(ref standbys);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IScheduler.GetTrigger):
                    var fired = !Equals(args![0], Unfired);
                    var trigger = DispatchProxy.Create<ITrigger, FiredTrigger>();
                    ((FiredTrigger)(object)trigger).Fired = fired;
                    return Task.FromResult<ITrigger?>(trigger);
                case nameof(IScheduler.GetCurrentlyExecutingJobs):
                    return Task.FromResult<IReadOnlyCollection<IJobExecutionContext>>([]);
                case nameof(IScheduler.Standby):
                    Interlocked.Increment(ref standbys);
                    return Task.CompletedTask;
                default:
                    throw new NotSupportedException(targetMethod.Name);
            }
        }
    }

    /// <summary>A trigger that knows only whether it has fired.</summary>
    public class FiredTrigger : DispatchProxy
    {
        public bool Fired;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(ITrigger.GetPreviousFireTimeUtc)
                ? (Fired ? DateTimeOffset.UtcNow : (DateTimeOffset?)null)
                : throw new NotSupportedException(targetMethod.Name);
    }

    /// <summary>
    /// <see cref="StuckScheduler"/> with the failure a real store gives: Quartz catches the
    /// cancellation inside its Postgres store and rethrows it as a <see cref="JobPersistenceException"/>.
    /// Counts the standby calls it gets, and fails every call with <see cref="FailWith"/> when that is set.
    /// </summary>
    public class QuartzStyleStuckScheduler : DispatchProxy
    {
        private int standbys;

        public Exception? FailWith;

        public int Standbys => Volatile.Read(ref standbys);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IScheduler.Standby)) Interlocked.Increment(ref standbys);

            var token = args!.OfType<CancellationToken>().Single();
            if (targetMethod.ReturnType == typeof(Task)) return Stuck<object?>(token);

            var result = targetMethod.ReturnType.GetGenericArguments()[0];
            return typeof(QuartzStyleStuckScheduler).GetMethod(nameof(Stuck), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(result).Invoke(this, [token]);
        }

        private async Task<T> Stuck<T>(CancellationToken token)
        {
            if (FailWith is not null) throw FailWith;

            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException ex)
            {
                throw new JobPersistenceException($"Couldn't retrieve trigger: {ex.Message}", ex);
            }

            return default!;
        }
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
