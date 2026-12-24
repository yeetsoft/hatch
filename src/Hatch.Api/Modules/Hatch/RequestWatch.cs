namespace Hatch.Api.Modules.Hatch;

/// <summary>One look a <see cref="RequestWatch"/> makes each beat, over the requests in flight or whatever else it keeps.</summary>
public interface IRequestWatchCheck
{
    void Tick();
}

/// <summary>
/// Calls every <see cref="IRequestWatchCheck"/> once a second, so a request that
/// never ends is still looked at: the middleware's own line is written when a
/// request finishes, and this is written while it runs. A check is a class, not
/// a loop: the next one is registered, and this one calls it.
/// </summary>
public sealed class RequestWatch(
    IEnumerable<IRequestWatchCheck> checks, TimeProvider time, ILogger<RequestWatch> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private readonly IRequestWatchCheck[] checks = [.. checks];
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
                Tick();
        }
        catch (OperationCanceledException)
        {
            // The stop that ends the loop.
        }
    }

    /// <summary>
    /// Every check, once. One that throws is logged and does not stop the rest
    /// or the next beat, since an exception out of <see cref="ExecuteAsync"/>
    /// stops the host. A logger that throws too is swallowed.
    /// </summary>
    internal void Tick()
    {
        foreach (var check in checks)
        {
            try
            {
                check.Tick();
            }
            catch (Exception ex)
            {
                try
                {
                    logger.LogWarning(ex, "A request check failed: {Check}", check.GetType().Name);
                }
                catch
                {
                    // Formatting the line needs memory, and an exception out of ExecuteAsync stops the host.
                }
            }
        }
    }

    public override void Dispose()
    {
        timer?.Dispose();
        base.Dispose();
    }
}
