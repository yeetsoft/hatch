using Quartz;

namespace Hatch.Api.Jobs;

/// <summary>
/// Puts a job's trigger back when another copy has set it to <c>ERROR</c>.
///
/// <para>During a rollout the old copy shares the job store with the new one, so
/// it can pick up a job whose class only the new build has. Quartz then sets the
/// trigger to <c>ERROR</c> and never fires it again. Every copy looks for that
/// state on its own jobs and resets it. A copy that cannot load the stored class
/// leaves the trigger alone, since a reset would only trip it again.</para>
///
/// <para>Not a Quartz job, which an old copy could stick the same way. Not part
/// of the serving beat, which a hung Quartz call would stop.</para>
/// </summary>
public sealed class StuckTriggerReset(
    IScheduler scheduler, IServiceScopeFactory scopes, TimeProvider time, ILogger<StuckTriggerReset> logger)
    : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    private PeriodicTimer? timer;

    // Made here rather than in ExecuteAsync, which runs on another thread: a
    // fake clock must not be able to move before the timer is on it.
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        timer = new PeriodicTimer(Every, time);
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await timer!.WaitForNextTickAsync(stoppingToken))
                await ResetAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // The stop that ends the loop.
        }
    }

    /// <summary>
    /// One sweep over this build's jobs. A failure is logged and left for the
    /// next one, since an exception out of <see cref="ExecuteAsync"/> stops the
    /// host.
    /// </summary>
    public async Task ResetAsync(CancellationToken ct)
    {
        if (scheduler.IsShutdown) return;

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            foreach (var job in scope.ServiceProvider.GetServices<IAppJob>())
            {
                var trigger = JobsInit.TriggerKeyFor(job);
                if (await scheduler.GetTriggerState(trigger, ct) != TriggerState.Error) continue;

                // Reading the job loads its stored class, which is the test.
                try
                {
                    if (await scheduler.GetJobDetail(new JobKey(job.Name, job.Group), ct) is null) continue;
                }
                catch (JobPersistenceException ex) when (ex.InnerException is TypeLoadException)
                {
                    logger.LogDebug(ex, "The stored class of job {Job} does not load here; leaving its trigger", job.Name);
                    continue;
                }

                await scheduler.ResetTriggerFromErrorState(trigger, ct);
                logger.LogInformation("Reset the trigger of job {Job} from the ERROR state", job.Name);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not look for jobs stuck in the ERROR state");
        }
    }

    public override void Dispose()
    {
        timer?.Dispose();
        base.Dispose();
    }
}
