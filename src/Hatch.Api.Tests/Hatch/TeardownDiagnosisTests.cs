using Microsoft.Extensions.Hosting;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="TeardownDiagnosis"/> without a database: the host line that says
/// which side of the hosted services a stall is on, and a section for each of
/// the two databases. What a session read says needs Postgres, and a walled
/// host's own stall is where it is read for real.
/// </summary>
public class TeardownDiagnosisTests
{
    [Fact]
    public async Task TheHostLine_SaysWhichSideOfTheHostedServicesTheStallIsOn()
    {
        var lifetime = new FakeLifetime();

        Assert.Contains(
            "Host: ApplicationStopping=False, ApplicationStopped=False - the stop was never signalled.",
            await DescribeAsync(lifetime), StringComparison.Ordinal);

        lifetime.StopApplication();
        Assert.Contains(
            "Host: ApplicationStopping=True, ApplicationStopped=False - no Host.StopAsync has got its hosted services to the end.",
            await DescribeAsync(lifetime), StringComparison.Ordinal);

        lifetime.Stopped.Cancel();
        Assert.Contains(
            "Host: ApplicationStopping=True, ApplicationStopped=True - a Host.StopAsync has run its hosted services to the end.",
            await DescribeAsync(lifetime), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutALifetimeOrAScheduler_TheLinesSaySo_AndBothDatabasesAreListed()
    {
        var text = await DescribeAsync(lifetime: null);

        Assert.StartsWith("Host: not reached", text, StringComparison.Ordinal);
        Assert.Contains("Scheduler: not reached", text, StringComparison.Ordinal);
        Assert.Contains("Hatch database sessions:", text, StringComparison.Ordinal);
        Assert.Contains("Quartz database sessions:", text, StringComparison.Ordinal);
    }

    /// <summary>No scheduler and no server: both database lines say they could not be read, and say so at once.</summary>
    private static Task<string> DescribeAsync(IHostApplicationLifetime? lifetime) =>
        TeardownDiagnosis.DescribeAsync(scheduler: null, lifetime, hatch: "", quartz: "");

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource stopping = new();

        public CancellationTokenSource Stopped { get; } = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => stopping.Token;

        public CancellationToken ApplicationStopped => Stopped.Token;

        public void StopApplication() => stopping.Cancel();
    }
}
