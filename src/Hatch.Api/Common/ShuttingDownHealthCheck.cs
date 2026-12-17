using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hatch.Api.Common;

// Backs /health/ready alongside DatabaseHealthCheck, tagged "ready" so
// /health/live - which maps no checks at all - keeps answering 200 while the
// process finishes the requests it already holds. A copy that is stopping has
// to leave the proxy's rotation by readiness, not by being restarted: the
// answer flips the moment ApplicationStopping fires, before the host waits
// for the requests in flight.
public class ShuttingDownHealthCheck(IHostApplicationLifetime lifetime) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(lifetime.ApplicationStopping.IsCancellationRequested
            ? HealthCheckResult.Unhealthy("Stopping")
            : HealthCheckResult.Healthy());
}
