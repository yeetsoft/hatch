using Hatch.Api.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Hatch.Api.Tests;

/// <summary>
/// Waits out the first firings of the jobs a host starts with, so a test that
/// boots the real host can stop it with nothing in flight. It asks the running
/// host which jobs it has and keeps no list of its own, so a job added to the
/// app, or to one test's host, is waited for without anyone remembering to say so.
/// </summary>
internal static class FirstFirings
{
    /// <summary>
    /// The group the app's recurring jobs, and so their triggers, are registered
    /// under. For a test that reads the store directly; the wait itself takes the
    /// triggers from the host's jobs and does not use it.
    /// </summary>
    internal const string JobGroup = "Hatch.Api";

    /// <summary>
    /// Every recurring job's trigger starts now, so each job's first firing lands
    /// inside the few hundred milliseconds between /health/ready answering and
    /// the host being disposed. Disposed mid-firing, Quartz fails to build the job
    /// from a service provider that is already gone and says so at Error - the
    /// test's own teardown, not a fault in startup. So the host is not stopped
    /// until all these firings have run their course. Bounded at ten seconds and
    /// then let go, so a firing that never comes is not this case's failure to
    /// report. The bound reaches the scheduler's own calls as a token:
    /// <c>GetTrigger</c> and <c>GetCurrentlyExecutingJobs</c> read the Quartz store
    /// in Postgres, and a query that sticks must not outlast it.
    ///
    /// <para>"Fired" and "executing" are not the same instant: Quartz records
    /// the previous fire time first, then builds the job, and only lists it
    /// among the currently executing jobs once it is running. A single sample
    /// of "fired and nothing executing" can land in that gap - and did, in CI,
    /// with the host disposed underneath the job's construction. So it takes
    /// several samples in a row, spanning far longer than the gap, before the
    /// firing counts as over.</para>
    ///
    /// <para>Once the first firings are over the scheduler is put on standby, so
    /// no trigger can begin a further firing while the host stops: a job that
    /// repeats every few seconds would otherwise begin one as the logger factory
    /// is disposed, which is the error this prevents. A firing already begun is
    /// still waited for by the idle samples below, which is why standby comes
    /// first.</para>
    ///
    /// <para>Quartz reports a cancellation inside its store as a
    /// <see cref="JobPersistenceException"/> wrapping it, so the cap is let go of
    /// however the cancellation arrives. Any other failure still fails the test.</para>
    /// </summary>
    /// <param name="services">The running host's services: the scheduler, and the jobs whose triggers are waited for.</param>
    internal static Task SettleAsync(IServiceProvider services) => SettleAsync(services, TimeSpan.FromSeconds(10));

    /// <param name="services">The running host's services: the scheduler, and the jobs whose triggers are waited for.</param>
    /// <param name="cap">How long to wait before letting go: ten seconds for every caller but the tests of the cap itself.</param>
    internal static async Task SettleAsync(IServiceProvider services, TimeSpan cap)
    {
        const int IdleSamples = 10;

        var scheduler = services.GetRequiredService<IScheduler>();
        var triggers = await TriggersAsync(services);
        using var capped = new CancellationTokenSource(cap);
        var token = capped.Token;
        var idle = 0;
        var standby = false;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var fired = true;
                foreach (var trigger in triggers)
                {
                    fired &= (await scheduler.GetTrigger(trigger, token))?.GetPreviousFireTimeUtc() is not null;
                }

                // Standby once every first firing has begun, and then count idle
                // samples as before: a firing that began a moment before standby
                // is still caught by the executing-jobs check.
                if (fired && !standby)
                {
                    await scheduler.Standby(token);
                    standby = true;
                }

                idle = fired && (await scheduler.GetCurrentlyExecutingJobs(token)).Count == 0 ? idle + 1 : 0;
                if (idle >= IdleSamples) return;
                await Task.Delay(50, token);
            }
        }
        catch (Exception ex) when (token.IsCancellationRequested && IsCancellation(ex))
        {
            // The cap, reached inside a call to the store: let go, as a trigger that never fires is let go.
        }

        // Let go after the bound, but still stop new firings: a firing that never
        // came is not this case's failure to report, and one that does come late is
        // no reason for the host to stop under it. A short budget of its own - the
        // cap above is already spent, and a store that would not answer it in ten
        // seconds is not about to answer a second wait of the same length - and
        // letting go is still letting go if this one also runs out.
        if (!standby)
        {
            using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await scheduler.Standby(closing.Token);
            }
            catch (Exception ex) when (closing.IsCancellationRequested && IsCancellation(ex))
            {
            }
        }
    }

    /// <summary>
    /// The trigger each job the host registers is scheduled on. The jobs are
    /// registered scoped, so they are read inside a scope and never from the root provider.
    /// </summary>
    private static async Task<List<TriggerKey>> TriggersAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return scope.ServiceProvider.GetServices<IAppJob>().Select(JobsInit.TriggerKeyFor).ToList();
    }

    /// <summary>A cancellation, or Quartz's wrapper around one: its store rethrows it as a <see cref="JobPersistenceException"/>.</summary>
    private static bool IsCancellation(Exception ex) => ex is OperationCanceledException || ex.InnerException is OperationCanceledException;
}
