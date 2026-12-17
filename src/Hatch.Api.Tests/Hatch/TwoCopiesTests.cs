using System.Collections.Concurrent;
using Hatch.Api.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Quartz;
using Quartz.Impl;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A rolling update's own overlap: two copies of the host, sharing one Quartz
/// database and one cluster (same scheduler name), each with its own instance
/// id. A recurring job fires once per interval rather than twice, each copy
/// has its own row in <c>qrtz_scheduler_state</c>, and stopping one cleanly
/// leaves the other's row - and its jobs - alone.
/// </summary>
public class TwoCopiesTests
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TwoCopiesSharingOneCluster_EachOwnRow_AndOneJobFiresOnce()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var name = $"HatchTests-{Guid.NewGuid():N}";
        var firings = new ConcurrentBag<(DateTimeOffset? Fired, string InstanceId)>();

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        var (hatch, quartz) = await deadline.BoundAsync("creating the shared databases", MinimalDatabases.CreateMigratedAsync);

        MinimalFactory? first = null, second = null;
        try
        {
            CountingJob.Firings = firings;

            // Each copy gets its own Npgsql connection pool, even though both point
            // at the same database: two real processes never share one, and a pool
            // shared between two in-process hosts here would let a connection one
            // left mid-transaction (its own clustered lock still held) starve the
            // other - a test artifact this ticket's own fix has nothing to do with.
            first = new MinimalFactory(hatch, WithApplicationName(quartz, "copy-a"), logs, schedulerName: name,
                services: s => s.AddTransient<IAppJob, CountingJob>());
            using var firstClient = await deadline.BoundAsync("starting the first copy", () => Task.Run(() => first.CreateClient()));
            var firstScheduler = first.Services.GetRequiredService<IScheduler>();
            await deadline.BoundAsync("waiting for the first copy's scheduler to start", () => Started(firstScheduler));

            // Quartz hands back the scheduler already bound to this name rather
            // than building a second one, so the second copy's own instance id
            // (set by Program.cs) never gets a scheduler of its own unless the
            // binding is removed first - exactly what a second process starting
            // up does for free, by not sharing this one's static state.
            SchedulerRepository.Instance.Remove(name);

            second = new MinimalFactory(hatch, WithApplicationName(quartz, "copy-b"), logs, schedulerName: name,
                services: s => s.AddTransient<IAppJob, CountingJob>());
            using var secondClient = await deadline.BoundAsync("starting the second copy", () => Task.Run(() => second.CreateClient()));
            var secondScheduler = second.Services.GetRequiredService<IScheduler>();
            await deadline.BoundAsync("waiting for the second copy's scheduler to start", () => Started(secondScheduler));

            Assert.Equal(name, firstScheduler.SchedulerName);
            Assert.Equal(name, secondScheduler.SchedulerName);
            Assert.NotEqual(firstScheduler.SchedulerInstanceId, secondScheduler.SchedulerInstanceId);
            Assert.NotSame(firstScheduler, secondScheduler);

            var rows = await StateRowsAsync(quartz, name);
            Assert.Equal(2, rows.Count);
            Assert.Contains(firstScheduler.SchedulerInstanceId, rows);
            Assert.Contains(secondScheduler.SchedulerInstanceId, rows);

            // About six intervals' worth, so a double-fire has room to show up.
            await deadline.BoundAsync("letting the counting job fire several times", () => Task.Delay(TimeSpan.FromSeconds(6)));

            var seen = firings.ToList();
            Assert.True(seen.Count >= 3, $"expected at least 3 firings in 6 seconds, saw {seen.Count}");
            var fireTimes = seen.Select(f => f.Fired).ToList();
            Assert.Equal(fireTimes.Distinct().Count(), fireTimes.Count);

            // Stop the first copy cleanly: its own row goes, the second's does not.
            await deadline.BoundAsync("letting the first copy's other jobs settle", () => FirstFirings.SettleAsync(firstScheduler));
            await deadline.BoundAsync("stopping the first copy", () => first.DisposeAsync().AsTask());
            first = null;

            var afterFirst = await StateRowsAsync(quartz, name);
            Assert.Single(afterFirst);
            Assert.Contains(secondScheduler.SchedulerInstanceId, afterFirst);

            firings.Clear();
            var tookOver = await deadline.BoundAsync("waiting for the second copy to carry the job alone",
                () => WaitForFiringAsync(firings, secondScheduler.SchedulerInstanceId, TimeSpan.FromSeconds(15)));
            Assert.True(tookOver, "the second copy never fired the job after the first stopped");
        }
        finally
        {
            CountingJob.Firings = null;
            if (second is not null) await deadline.BoundAsync("stopping the second copy", () => second.DisposeAsync().AsTask());
            if (first is not null) await deadline.BoundAsync("stopping the first copy", () => first.DisposeAsync().AsTask());
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    private static string WithApplicationName(string connectionString, string applicationName) =>
        new NpgsqlConnectionStringBuilder(connectionString) { ApplicationName = applicationName }.ConnectionString;

    private static async Task Started(IScheduler s)
    {
        while (!s.IsShutdown && !(s.IsStarted && !s.InStandbyMode)) await Task.Delay(25);
    }

    private static async Task<bool> WaitForFiringAsync(ConcurrentBag<(DateTimeOffset? Fired, string InstanceId)> firings, string instanceId, TimeSpan within)
    {
        using var cts = new CancellationTokenSource(within);
        while (!cts.IsCancellationRequested)
        {
            if (firings.Any(f => f.InstanceId == instanceId)) return true;
            await Task.Delay(50);
        }

        return firings.Any(f => f.InstanceId == instanceId);
    }

    private static async Task<IReadOnlyList<string>> StateRowsAsync(string quartz, string schedulerName)
    {
        await using var db = new NpgsqlConnection(quartz);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand(
            "SELECT instance_name FROM qrtz_scheduler_state WHERE sched_name = @name", db);
        command.Parameters.AddWithValue("name", schedulerName);

        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));

        return names;
    }

    /// <summary>
    /// A job with no purpose but to be fired and counted. In a group of its
    /// own, so <see cref="FirstFirings"/>'s wait for the five jobs a host
    /// starts with never has to know about it.
    /// </summary>
    private sealed class CountingJob : IAppJob
    {
        public static ConcurrentBag<(DateTimeOffset? Fired, string InstanceId)>? Firings;

        public string Name => "Counting";

        public string Group => "TwoCopiesTests";

        public TimeSpan Interval => TimeSpan.FromSeconds(1);

        public Task Execute(IJobExecutionContext context)
        {
            Firings?.Add((context.ScheduledFireTimeUtc, context.Scheduler.SchedulerInstanceId));
            return Task.CompletedTask;
        }
    }
}
