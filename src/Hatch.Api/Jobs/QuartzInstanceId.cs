namespace Hatch.Api.Jobs;

/// <summary>
/// Gives each process its own Quartz scheduler instance id, so two copies
/// sharing one Quartz database during a rolling update each own a distinct
/// row in <c>qrtz_scheduler_state</c> instead of colliding on Quartz's
/// default ("NON_CLUSTERED") id. See <see cref="SchedulerCheckout"/>.
/// </summary>
public static class QuartzInstanceId
{
    public static string New() => $"{Environment.MachineName}-{Guid.NewGuid():N}";
}
