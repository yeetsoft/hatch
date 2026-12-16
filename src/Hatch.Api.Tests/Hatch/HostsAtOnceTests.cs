using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The classes that boot a host run beside each other, so two hosts exist at once and one is
/// disposed while the other serves. This is that, once, on purpose: each host has a scheduler of its
/// own, and the first one stopping takes nothing from the second, nor stops a third from starting.
/// </summary>
public class HostsAtOnceTests
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TwoHostsAtOnce_EachHaveTheirOwnScheduler_AndTheFirstStoppingLeavesTheRest()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        var (hatchA, quartzA) = await deadline.BoundAsync("creating the first databases", MinimalDatabases.CreateMigratedAsync);
        var (hatchB, quartzB) = await deadline.BoundAsync("creating the second databases", MinimalDatabases.CreateMigratedAsync);

        MinimalFactory? first = null, second = null, third = null;
        try
        {
            first = new MinimalFactory(hatchA, quartzA, logs);
            second = new MinimalFactory(hatchB, quartzB, logs);

            // Both are started before either is stopped: the second is the one that used to find
            // the first's scheduler, or a logger factory the first had disposed.
            using var firstClient = await deadline.BoundAsync("starting the first host", () => Task.Run(() => first.CreateClient()));
            using var secondClient = await deadline.BoundAsync("starting the second host", () => Task.Run(() => second.CreateClient()));

            var firstScheduler = first.Services.GetRequiredService<IScheduler>();
            var secondScheduler = second.Services.GetRequiredService<IScheduler>();
            await deadline.BoundAsync("waiting for both schedulers to start", () => Task.WhenAll(Started(firstScheduler), Started(secondScheduler)));
            Assert.StartsWith("HatchTests-", firstScheduler.SchedulerName);
            Assert.NotEqual(firstScheduler.SchedulerName, secondScheduler.SchedulerName);
            Assert.NotSame(firstScheduler, secondScheduler);
            Assert.All(new[] { firstScheduler, secondScheduler }, s => Assert.True(s.IsStarted && !s.IsShutdown, $"{s.SchedulerName} is not running"));

            await deadline.BoundAsync("letting the first host's jobs' first firings finish", () => FirstFirings.SettleAsync(firstScheduler));
            await deadline.BoundAsync("stopping the first host", () => first.DisposeAsync().AsTask());
            first = null;

            // The first is gone. The second still answers, with its scheduler running...
            var health = await deadline.BoundAsync("serving /health/ready from the second host", () => secondClient.GetAsync("/health/ready"));
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            Assert.True(secondScheduler.IsStarted && !secondScheduler.IsShutdown, "the second host's scheduler went with the first");

            // ...and a third starts, on the first's databases, with the second still up.
            third = new MinimalFactory(hatchA, quartzA, logs);
            using var thirdClient = await deadline.BoundAsync("starting the third host", () => Task.Run(() => third.CreateClient()));
            Assert.Equal(HttpStatusCode.OK, (await deadline.BoundAsync("serving /health/ready from the third host", () => thirdClient.GetAsync("/health/ready"))).StatusCode);
            var thirdScheduler = third.Services.GetRequiredService<IScheduler>();
            Assert.NotEqual(secondScheduler.SchedulerName, thirdScheduler.SchedulerName);

            await deadline.BoundAsync("letting the second host's jobs' first firings finish", () => FirstFirings.SettleAsync(secondScheduler));
            await deadline.BoundAsync("letting the third host's jobs' first firings finish", () => FirstFirings.SettleAsync(thirdScheduler));
        }
        finally
        {
            if (third is not null) await deadline.BoundAsync("stopping the third host", () => third.DisposeAsync().AsTask());
            if (second is not null) await deadline.BoundAsync("stopping the second host", () => second.DisposeAsync().AsTask());
            if (first is not null) await deadline.BoundAsync("stopping the first host", () => first.DisposeAsync().AsTask());
            await MinimalDatabases.DropAsync(hatchA, quartzA);
            await MinimalDatabases.DropAsync(hatchB, quartzB);
        }
    }

    // The hosted service starts the scheduler in the background and does not wait, so a client can
    // be handed back while the scheduler is still in standby. The case's deadline bounds the wait;
    // a scheduler that was shut down is let through, for the running check below to name.
    private static async Task Started(IScheduler s)
    {
        while (!s.IsShutdown && !(s.IsStarted && !s.InStandbyMode)) await Task.Delay(25);
    }
}
