using Hatch.Api.Jobs;
using Npgsql;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Keeps true what lets the classes that build a scheduler by hand run at the same time: each
/// such scheduler registers its database with Quartz under a name of its own, by way of
/// <see cref="QuartzOwnDataSource.UseOwnPostgres"/>. One built without it takes the place of every
/// other built without it, so a running scheduler moves to another case's scratch database, at
/// random, and only when the two happen to overlap.
/// </summary>
public class QuartzOwnDataSourceTests
{
    private const int CaseBudgetSeconds = 60;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly TimeSpan StopBudget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DropBudget = TimeSpan.FromSeconds(30);

    /// <summary>A job that does nothing. No scheduler here is started, so nothing runs it either.</summary>
    private sealed class IdleJob : IJob
    {
        public Task Execute(IJobExecutionContext context) => Task.CompletedTask;
    }

    /// <summary>
    /// Only the helper calls <c>UsePostgres</c>. Every other file in this project is read for the
    /// call, bar this one, which spells it out to look for it. A new file that makes the call is
    /// named here, before it has made anybody's run fail. No database is needed.
    /// </summary>
    [Fact]
    public void EveryFileThatPutsASchedulerOnADatabaseCallsUseOwnPostgres()
    {
        var project = Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests");
        var own = new[] { nameof(QuartzOwnDataSourceTests), nameof(QuartzOwnDataSource) }.Select(n => n + ".cs").ToHashSet();

        var offenders = Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(project, path) && !own.Contains(Path.GetFileName(path)))
            .Where(path => File.ReadAllText(path).Contains(".UsePostgres(", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(project, path))
            .Order()
            .ToList();

        Assert.True(offenders.Count == 0,
            $"call UseOwnPostgres where a scheduler's store would call UsePostgres: {string.Join(", ", offenders)}");
    }

    /// <summary>
    /// The name does what it is for, against a real store: a scheduler on one scratch database
    /// goes on writing to it, and reading from it, once a second scheduler has been built on
    /// another. Under one shared name the second job's trigger lands in the second database and
    /// the first job's can no longer be found, which is how HA-3809 lost a job that should have
    /// fired. Skippable on the same variable as <see cref="HatchDatabase"/>.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AScheduler_KeepsItsOwnDatabase_WhenAnotherIsBuiltOnASecond()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => "");

        // How to undo what the case has made, newest first: both schedulers stop before either
        // pair of databases is dropped.
        var undo = new Stack<TeardownPhase>();
        var passed = false;
        try
        {
            var one = await ScratchAsync("first");
            var two = await ScratchAsync("second");

            var first = await BuildAsync("first", one);
            var before = await deadline.BoundAsync("scheduling a job on the first scheduler",
                () => ScheduleAsync(first, "before"));

            // The registration that used to take the first one's place.
            await BuildAsync("second", two);
            await deadline.BoundAsync("scheduling another job on the first scheduler",
                () => ScheduleAsync(first, "after"));

            var inOne = await deadline.BoundAsync("counting the first database's triggers", () => TriggersAsync(one));
            var inTwo = await deadline.BoundAsync("counting the second database's triggers", () => TriggersAsync(two));
            var state = await deadline.BoundAsync("reading the first trigger's state", () => first.GetTriggerState(before));

            Assert.True(inOne == 2 && inTwo == 0 && state == TriggerState.Normal,
                "A scheduler should keep to its own database when another is built on a second: its own holds " +
                $"{inOne} of its 2 triggers, the second's holds {inTwo}, and it reads its first trigger as {state}.");
            passed = true;
        }
        finally
        {
            try
            {
                // Each step on a budget of its own, and every one run however the one before went.
                await Teardown.RunAsync([.. undo], () => "");
            }
            catch (TeardownFailedException) when (!passed)
            {
                // The case's own failure came first, and is the one to report.
            }
        }

        async Task<string> ScratchAsync(string which)
        {
            var (hatch, quartz) = await deadline.BoundAsync($"creating the {which} scratch databases", MinimalDatabases.CreateAsync);
            undo.Push(new TeardownPhase($"dropping the {which} scratch databases", DropBudget,
                () => MinimalDatabases.DropAsync(hatch, quartz)));
            return quartz;
        }

        async Task<IScheduler> BuildAsync(string which, string quartz)
        {
            var scheduler = await deadline.BoundAsync($"building the {which} scheduler", () => NewSchedulerAsync(quartz));
            undo.Push(new TeardownPhase($"shutting the {which} scheduler down", StopBudget, () => scheduler.Shutdown()));
            return scheduler;
        }
    }

    /// <summary>
    /// A clustered scheduler on a scratch database, its store configured the way Program.cs
    /// configures the one that ships. Not started.
    /// </summary>
    private static Task<IScheduler> NewSchedulerAsync(string quartz) =>
        SchedulerBuilder.Create()
            .WithId(QuartzInstanceId.New())
            .WithName($"QuartzOwnDataSourceTests-{Guid.NewGuid():N}")
            .UsePersistentStore(store =>
            {
                store.UseProperties = true;
                store.UseClustering();
                store.UseOwnPostgres(quartz);
                store.UseSystemTextJsonSerializer();
            })
            .BuildScheduler();

    /// <summary>A job on a trigger an hour off, since only its row in the store is wanted.</summary>
    private static async Task<TriggerKey> ScheduleAsync(IScheduler scheduler, string name)
    {
        var trigger = TriggerBuilder.Create().WithIdentity(name).StartAt(DateTimeOffset.UtcNow.AddHours(1)).Build();
        await scheduler.ScheduleJob(JobBuilder.Create<IdleJob>().WithIdentity(name).Build(), trigger);

        return trigger.Key;
    }

    private static async Task<long> TriggersAsync(string quartz)
    {
        await using var db = new NpgsqlConnection(quartz);
        await db.OpenAsync();

        await using var command = new NpgsqlCommand("SELECT count(*) FROM qrtz_triggers", db);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static bool IsBuildOutput(string project, string path)
    {
        var first = Path.GetRelativePath(project, path).Split(Path.DirectorySeparatorChar)[0];
        return first is "obj" or "bin";
    }
}
