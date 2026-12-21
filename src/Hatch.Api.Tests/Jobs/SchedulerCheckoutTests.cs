using System.Diagnostics;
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
    private const int CaseBudgetSeconds = 60;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const int RacedStops = 300;
    private const int RacingSeconds = 60;
    private const int RaceBudgetSeconds = 120;
    private const int RaceTimeoutMs = (RaceBudgetSeconds + 10) * 1000;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ACleanShutdown_DeletesThisSchedulersClusterRow()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var deadline = StartDeadline(CaseBudgetSeconds);
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateAsync);
        try
        {
            var scheduler = await deadline.BoundAsync("building the scheduler", () => BuildCheckedOutAsync(quartz));

            // Awaited to the end, which is the point: the first check-in has
            // written the row by the time Start() returns. Asserting it is there is
            // what keeps the assertion after Shutdown() from passing vacuously.
            await deadline.BoundAsync("starting the scheduler", () => scheduler.Start());
            Assert.Equal(1, await deadline.BoundAsync("counting the rows after the start",
                () => StateRowsAsync(quartz, scheduler.SchedulerName)));

            await deadline.BoundAsync("shutting the scheduler down", () => scheduler.Shutdown());
            Assert.Equal(0, await deadline.BoundAsync("counting the rows after the shutdown",
                () => StateRowsAsync(quartz, scheduler.SchedulerName)));
        }
        finally
        {
            await DropAsync(hatch, quartz);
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
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AShutdownRacingAHeldRowLock_ReturnsRatherThanHanging()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var deadline = StartDeadline(CaseBudgetSeconds);
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateAsync);
        try
        {
            var scheduler = await deadline.BoundAsync("building the scheduler", () => BuildCheckedOutAsync(quartz));

            await deadline.BoundAsync("starting the scheduler", () => scheduler.Start());

            await using var locker = new NpgsqlConnection(quartz);
            await deadline.BoundAsync("opening the locking connection", () => locker.OpenAsync());
            await using var tx = await deadline.BoundAsync("beginning the locking transaction",
                () => locker.BeginTransactionAsync().AsTask());
            await using (var lockRow = new NpgsqlCommand(
                "UPDATE qrtz_scheduler_state SET last_checkin_time = last_checkin_time WHERE sched_name = @name",
                locker, tx))
            {
                lockRow.Parameters.AddWithValue("name", scheduler.SchedulerName);
                await deadline.BoundAsync("locking the scheduler's row", () => lockRow.ExecuteNonQueryAsync());
            }
            // tx is left open - holding the row lock SchedulerShutdown's own DELETE needs.

            var shutdown = scheduler.Shutdown();
            var finished = await Task.WhenAny(shutdown, Task.Delay(TimeSpan.FromSeconds(15))) == shutdown;

            await deadline.BoundAsync("releasing the row lock", () => tx.RollbackAsync()); // release the lock either way, so the connection pool is clean after

            Assert.True(finished, "SchedulerShutdown should return once its own deadline elapses, not hang on the held lock");
        }
        finally
        {
            await DropAsync(hatch, quartz);
        }
    }

    /// <summary>
    /// Two copies sharing one cluster - same scheduler name, each its own
    /// instance id, the shape a rolling update's overlap takes. Stopping one
    /// cleanly deletes only its own row; the other's stays.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TwoSchedulersSharingOneName_ACleanShutdownOfOne_LeavesTheOthersRowAlone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var deadline = StartDeadline(CaseBudgetSeconds);
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateAsync);
        try
        {
            var name = $"SchedulerCheckoutTests-{Guid.NewGuid():N}";

            var first = await deadline.BoundAsync("building the first scheduler", () => BuildCheckedOutAsync(quartz, name));
            await deadline.BoundAsync("starting the first scheduler", () => first.Start());

            // StdSchedulerFactory hands back an already-bound scheduler for a name it
            // already has one for, so the second instance needs the first's binding
            // removed first - exactly what a second process starting up gets for free.
            SchedulerRepository.Instance.Remove(name);

            var second = await deadline.BoundAsync("building the second scheduler", () => BuildCheckedOutAsync(quartz, name));
            await deadline.BoundAsync("starting the second scheduler", () => second.Start());

            Assert.NotEqual(first.SchedulerInstanceId, second.SchedulerInstanceId);
            Assert.Equal(2, await deadline.BoundAsync("counting both rows", () => StateRowsAsync(quartz, name)));

            await deadline.BoundAsync("shutting the first scheduler down", () => first.Shutdown());
            Assert.Equal(1, await deadline.BoundAsync("counting the rows after the first shutdown",
                () => StateRowsAsync(quartz, name)));

            await deadline.BoundAsync("shutting the second scheduler down", () => second.Shutdown());
            Assert.Equal(0, await deadline.BoundAsync("counting the rows after the second shutdown",
                () => StateRowsAsync(quartz, name)));
        }
        finally
        {
            await DropAsync(hatch, quartz);
        }
    }

    /// <summary>
    /// HA-3563's regression case: a stop straight after a start, with nothing in
    /// between. Quartz before 3.17.0 could wait forever there
    /// (quartznet/quartznet#2133): the misfire handler's task was still queued on
    /// its new thread when the stop disposed that thread's scheduler. It is a
    /// race, so one round proves little, and this runs many. A raced stop can
    /// take a second even when it returns, so a busy machine runs fewer rounds
    /// rather than spending the whole budget.
    /// </summary>
    [SkippableFact(Timeout = RaceTimeoutMs)]
    public async Task AShutdownStraightAfterStart_AlwaysReturns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var deadline = StartDeadline(RaceBudgetSeconds);
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateAsync);
        try
        {
            var racing = Stopwatch.StartNew();
            for (var round = 1; round <= RacedStops && racing.Elapsed < TimeSpan.FromSeconds(RacingSeconds); round++)
            {
                var scheduler = await deadline.BoundAsync($"building the scheduler, round {round}",
                    () => BuildCheckedOutAsync(quartz));

                // Its own short budget, so a stuck round is named rather than
                // left to spend what remains of the whole case's.
                await StartDeadline(10).BoundAsync($"starting then stopping, round {round}", async () =>
                {
                    await scheduler.Start();
                    await scheduler.Shutdown();
                });
            }
        }
        finally
        {
            await DropAsync(hatch, quartz);
        }
    }

    private static Deadline StartDeadline(int seconds) => new(TimeSpan.FromSeconds(seconds), () => "");

    /// <summary>A clustered scheduler with the listener that frees its row, as Program.cs builds it.</summary>
    private static async Task<IScheduler> BuildCheckedOutAsync(string quartz, string? name = null)
    {
        var scheduler = await SchedulerBuilder.Create()
            .WithId(QuartzInstanceId.New())
            .WithName(name ?? $"SchedulerCheckoutTests-{Guid.NewGuid():N}")
            .UsePersistentStore(store =>
            {
                store.UseProperties = true;
                store.UseClustering();
                store.UseOwnPostgres(quartz);
                store.UseSystemTextJsonSerializer();
            })
            .BuildScheduler();

        scheduler.ListenerManager.AddSchedulerListener(
            new SchedulerCheckout(scheduler, quartz, NullLogger<SchedulerCheckout>.Instance));

        return scheduler;
    }

    // A budget of its own: the case's may be the thing that just ran out, and a
    // spent Deadline throws without running the drop at all.
    private static Task DropAsync(string hatch, string quartz) =>
        StartDeadline(30).BoundAsync("dropping the scratch databases", () => MinimalDatabases.DropAsync(hatch, quartz));

    private static async Task<long> StateRowsAsync(string quartz, string schedulerName)
    {
        await using var db = new NpgsqlConnection(quartz);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand("SELECT count(*) FROM qrtz_scheduler_state WHERE sched_name = @name", db);
        command.Parameters.AddWithValue("name", schedulerName);

        return (long)(await command.ExecuteScalarAsync())!;
    }
}
