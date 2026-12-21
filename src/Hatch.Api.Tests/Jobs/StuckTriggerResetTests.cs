using Hatch.Api.Jobs;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Quartz;

namespace Hatch.Api.Tests.Jobs;

/// <summary>
/// The reset of a trigger in <c>ERROR</c>, against a real clustered job store:
/// the state, and the load of a stored class that decides it, are both the
/// store's. Skippable on the same variable as <see cref="HatchDatabase"/>.
/// </summary>
public class StuckTriggerResetTests
{
    private const int CaseBudgetSeconds = 60;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string FiredKey = "fired";

    /// <summary>A job this build has. Quartz makes its own with no arguments to run it.</summary>
    private sealed class FakeJob : IAppJob
    {
        public string Name { get; init; } = "";

        public string Group => "Hatch.Api.Tests";

        public TimeSpan Interval => TimeSpan.FromHours(24);

        public Task Execute(IJobExecutionContext context)
        {
            ((TaskCompletionSource)context.Scheduler.Context[FiredKey]).TrySetResult();
            return Task.CompletedTask;
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ATriggerInError_IsResetOnTheBeat_AndTheJobFires() => WithSchedulerAsync(["Stuck"],
        async (scheduler, quartz, services, logs, deadline) =>
        {
            var key = JobsInit.TriggerKeyFor(new FakeJob { Name = "Stuck" });
            var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            scheduler.Context[FiredKey] = fired;

            await deadline.BoundAsync("tripping the trigger", () => TripAsync(quartz, scheduler, "Stuck"));
            await deadline.BoundAsync("starting the scheduler", () => scheduler.Start());

            var time = new FakeTimeProvider();
            using var reset = new StuckTriggerReset(scheduler, services.GetRequiredService<IServiceScopeFactory>(), time,
                services.GetRequiredService<ILogger<StuckTriggerReset>>());
            await deadline.BoundAsync("starting the reset", () => reset.StartAsync(CancellationToken.None));

            Assert.False(fired.Task.IsCompleted, "a trigger in ERROR should not have fired");
            time.Advance(StuckTriggerReset.Every);

            await deadline.BoundAsync("the job firing", () => fired.Task);
            await deadline.BoundAsync("stopping the reset", () => reset.StopAsync(CancellationToken.None));
            Assert.Equal(TriggerState.Normal, await deadline.BoundAsync("reading the state",
                () => scheduler.GetTriggerState(key)));

            // A second sweep finds nothing to do, so the one reset is one line.
            await deadline.BoundAsync("sweeping again", () => reset.ResetAsync(CancellationToken.None));
            Assert.Contains("Stuck", Assert.Single(logs.AtLevel(LogLevel.Information), OfTheReset));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ATriggerWhoseClassDoesNotLoad_StaysInError_AndTheOthersAreStillReset() =>
        // The stranger goes first, so a sweep it ended early would leave the other stuck.
        WithSchedulerAsync(["Stranger", "Stuck"], async (scheduler, quartz, services, logs, deadline) =>
        {
            await deadline.BoundAsync("tripping the stranger", () => TripAsync(quartz, scheduler, "Stranger"));
            await deadline.BoundAsync("tripping the other", () => TripAsync(quartz, scheduler, "Stuck"));
            await deadline.BoundAsync("renaming the stranger's class", () => ExecuteAsync(quartz,
                "UPDATE qrtz_job_details SET job_class_name = 'Hatch.Api.Tests.NoSuchJob, Hatch.Api.Tests' " +
                "WHERE sched_name = @scheduler AND job_name = 'Stranger'", scheduler));

            using var reset = new StuckTriggerReset(scheduler, services.GetRequiredService<IServiceScopeFactory>(),
                new FakeTimeProvider(), services.GetRequiredService<ILogger<StuckTriggerReset>>());
            await deadline.BoundAsync("sweeping", () => reset.ResetAsync(CancellationToken.None));
            await deadline.BoundAsync("sweeping again", () => reset.ResetAsync(CancellationToken.None));

            Assert.Equal(TriggerState.Error, await deadline.BoundAsync("reading the stranger's state",
                () => scheduler.GetTriggerState(JobsInit.TriggerKeyFor(new FakeJob { Name = "Stranger" }))));
            Assert.Equal(TriggerState.Normal, await deadline.BoundAsync("reading the other's state",
                () => scheduler.GetTriggerState(JobsInit.TriggerKeyFor(new FakeJob { Name = "Stuck" }))));
            Assert.DoesNotContain("Stranger", Assert.Single(logs.AtLevel(LogLevel.Information), OfTheReset));
            Assert.Empty(logs.AtLevel(LogLevel.Warning));
        });

    /// <summary>The reset's own lines, apart from whatever Quartz logs.</summary>
    private static bool OfTheReset(string message) => message.StartsWith("Reset the trigger", StringComparison.Ordinal);

    /// <summary>
    /// A clustered scheduler on scratch databases, not started, with a job of
    /// each name wired by <see cref="JobsInit"/> as a boot wires them.
    /// </summary>
    private static async Task WithSchedulerAsync(
        string[] names, Func<IScheduler, string, IServiceProvider, CapturedLogs, Deadline, Task> test)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds),
            () => string.Join(Environment.NewLine, logs.Messages));
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateAsync);
        try
        {
            var collection = new ServiceCollection();
            collection.AddLogging(b => b.ClearProviders().AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
            foreach (var name in names)
                collection.AddSingleton<IAppJob>(new FakeJob { Name = name });
            await using var services = collection.BuildServiceProvider();

            var builder = SchedulerBuilder.Create()
                .WithId(QuartzInstanceId.New())
                .WithName($"StuckTriggerResetTests-{Guid.NewGuid():N}")
                .UsePersistentStore(store =>
                {
                    store.UseProperties = true;
                    store.UseClustering();
                    store.UseOwnPostgres(quartz);
                    store.UseSystemTextJsonSerializer();
                });
            // The default 30 s is how long a reset trigger could wait to fire.
            builder.SetProperty("quartz.scheduler.idleWaitTime", "1000");

            var scheduler = await deadline.BoundAsync("building the scheduler", () => builder.BuildScheduler());
            try
            {
                await deadline.BoundAsync("wiring the jobs",
                    () => new JobsInit(scheduler, services.GetServices<IAppJob>()).WireUpJobs());
                await test(scheduler, quartz, services, logs, deadline);
            }
            catch
            {
                // A budget of its own, and its failure dropped: a spent Deadline throws without
                // stopping anything, and what it throws would replace the case's own failure.
                try
                {
                    await new Deadline(TimeSpan.FromSeconds(5), () => "")
                        .BoundAsync("shutting the scheduler down", () => scheduler.Shutdown());
                }
                catch (Exception)
                {
                    // Left to finish on its own.
                }

                throw;
            }

            await deadline.BoundAsync("shutting the scheduler down", () => scheduler.Shutdown());
        }
        finally
        {
            // A budget of its own: the case's may be the thing that just ran out.
            await new Deadline(TimeSpan.FromSeconds(30), () => "")
                .BoundAsync("dropping the scratch databases", () => MinimalDatabases.DropAsync(hatch, quartz));
        }
    }

    /// <summary>What another copy's failed load leaves behind.</summary>
    private static Task TripAsync(string quartz, IScheduler scheduler, string job) => ExecuteAsync(quartz,
        "UPDATE qrtz_triggers SET trigger_state = 'ERROR' " +
        $"WHERE sched_name = @scheduler AND trigger_name = '{job}_Trigger'", scheduler);

    private static async Task ExecuteAsync(string quartz, string sql, IScheduler scheduler)
    {
        await using var db = new NpgsqlConnection(quartz);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand(sql, db);
        command.Parameters.AddWithValue("scheduler", scheduler.SchedulerName);

        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }
}
