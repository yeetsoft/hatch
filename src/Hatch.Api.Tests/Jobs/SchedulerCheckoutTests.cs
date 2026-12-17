using Hatch.Api.Jobs;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Quartz;
using Quartz.Impl;

namespace Hatch.Api.Tests.Jobs;

/// <summary>
/// A clean stop frees this node's cluster row, asserted against the store
/// rather than inferred from the absence of a warning.
///
/// <para>A real clustered scheduler against a real Postgres, configured the way
/// Program.cs configures the one that ships, because the row is written by
/// Quartz's own first check-in and nothing short of that writes it. Skippable
/// on the same variable as <see cref="HatchDatabase"/>, for the same reason.</para>
/// </summary>
public class SchedulerCheckoutTests
{
    [SkippableFact]
    public async Task ACleanShutdown_DeletesThisSchedulersClusterRow()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateAsync();
        try
        {
            var scheduler = await SchedulerBuilder.Create()
                .WithId(QuartzInstanceId.New())
                .WithName($"SchedulerCheckoutTests-{Guid.NewGuid():N}")
                .UsePersistentStore(store =>
                {
                    store.UseProperties = true;
                    store.UseClustering();
                    store.UsePostgres(quartz);
                    store.UseSystemTextJsonSerializer();
                })
                .BuildScheduler();

            scheduler.ListenerManager.AddSchedulerListener(
                new SchedulerCheckout(scheduler, quartz, NullLogger<SchedulerCheckout>.Instance));

            // Awaited to the end, which is the point: the first check-in has
            // written the row by the time Start() returns. Asserting it is there is
            // what keeps the assertion after Shutdown() from passing vacuously.
            await scheduler.Start();
            Assert.Equal(1, await StateRowsAsync(quartz, scheduler.SchedulerName));

            await scheduler.Shutdown();
            Assert.Equal(0, await StateRowsAsync(quartz, scheduler.SchedulerName));
        }
        finally
        {
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    /// <summary>
    /// HA-304's regression case: proves the deadline at the mechanism a stalled
    /// MinimalStartupTests run's thread dump pointed at, rather than by rerunning
    /// that test and hoping. A second connection holds the row's own lock open
    /// exactly the way Quartz's ClusterManager check-in does, mid-transaction;
    /// without SchedulerShutdown's own deadline this hangs until the held lock is
    /// released, which this test never does until after its own assertion.
    /// </summary>
    [SkippableFact]
    public async Task AShutdownRacingAHeldRowLock_ReturnsRatherThanHanging()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateAsync();
        try
        {
            var scheduler = await SchedulerBuilder.Create()
                .WithId(QuartzInstanceId.New())
                .WithName($"SchedulerCheckoutTests-{Guid.NewGuid():N}")
                .UsePersistentStore(store =>
                {
                    store.UseProperties = true;
                    store.UseClustering();
                    store.UsePostgres(quartz);
                    store.UseSystemTextJsonSerializer();
                })
                .BuildScheduler();

            scheduler.ListenerManager.AddSchedulerListener(
                new SchedulerCheckout(scheduler, quartz, NullLogger<SchedulerCheckout>.Instance));

            await scheduler.Start();

            await using var locker = new NpgsqlConnection(quartz);
            await locker.OpenAsync();
            await using var tx = await locker.BeginTransactionAsync();
            await using (var lockRow = new NpgsqlCommand(
                "UPDATE qrtz_scheduler_state SET last_checkin_time = last_checkin_time WHERE sched_name = @name",
                locker, tx))
            {
                lockRow.Parameters.AddWithValue("name", scheduler.SchedulerName);
                await lockRow.ExecuteNonQueryAsync();
            }
            // tx is left open - holding the row lock SchedulerShutdown's own DELETE needs.

            var shutdown = scheduler.Shutdown();
            var finished = await Task.WhenAny(shutdown, Task.Delay(TimeSpan.FromSeconds(15))) == shutdown;

            await tx.RollbackAsync(); // release the lock either way, so the connection pool is clean after

            Assert.True(finished, "SchedulerShutdown should return once its own deadline elapses, not hang on the held lock");
        }
        finally
        {
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    /// <summary>
    /// Two copies sharing one cluster - same scheduler name, each its own
    /// instance id, the shape a rolling update's overlap takes. Stopping one
    /// cleanly deletes only its own row; the other's stays.
    /// </summary>
    [SkippableFact]
    public async Task TwoSchedulersSharingOneName_ACleanShutdownOfOne_LeavesTheOthersRowAlone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateAsync();
        try
        {
            var name = $"SchedulerCheckoutTests-{Guid.NewGuid():N}";

            async Task<IScheduler> BuildAsync() => await SchedulerBuilder.Create(QuartzInstanceId.New(), name)
                .UsePersistentStore(store =>
                {
                    store.UseProperties = true;
                    store.UseClustering();
                    store.UsePostgres(quartz);
                    store.UseSystemTextJsonSerializer();
                })
                .BuildScheduler();

            var first = await BuildAsync();
            first.ListenerManager.AddSchedulerListener(
                new SchedulerCheckout(first, quartz, NullLogger<SchedulerCheckout>.Instance));
            await first.Start();

            // StdSchedulerFactory hands back an already-bound scheduler for a name it
            // already has one for, so the second instance needs the first's binding
            // removed first - exactly what a second process starting up gets for free.
            SchedulerRepository.Instance.Remove(name);

            var second = await BuildAsync();
            second.ListenerManager.AddSchedulerListener(
                new SchedulerCheckout(second, quartz, NullLogger<SchedulerCheckout>.Instance));
            await second.Start();

            Assert.NotEqual(first.SchedulerInstanceId, second.SchedulerInstanceId);
            Assert.Equal(2, await StateRowsAsync(quartz, name));

            await first.Shutdown();
            Assert.Equal(1, await StateRowsAsync(quartz, name));

            await second.Shutdown();
            Assert.Equal(0, await StateRowsAsync(quartz, name));
        }
        finally
        {
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    private static async Task<long> StateRowsAsync(string quartz, string schedulerName)
    {
        await using var db = new NpgsqlConnection(quartz);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand("SELECT count(*) FROM qrtz_scheduler_state WHERE sched_name = @name", db);
        command.Parameters.AddWithValue("name", schedulerName);

        return (long)(await command.ExecuteScalarAsync())!;
    }
}
