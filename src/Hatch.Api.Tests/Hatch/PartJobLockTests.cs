using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="PostgresPartLock"/> against a real database, because in-memory EF
/// has no lock to take. <see cref="PartJobTests"/> proves the job writes
/// nothing without the lock; this proves the lock is the one that keeps two
/// real jobs on two contexts apart.
/// </summary>
public class PartJobLockTests
{
    private const int CaseBudgetSeconds = 90;

    [SkippableFact(Timeout = (CaseBudgetSeconds + 10) * 1000)]
    public async Task TwoServersLookingAtOnce_MakeOnePass()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);

        await using var factory = new MinimalFactory(hatch, quartz, logs);
        using var client = await deadline.BoundAsync("starting the host", () => Task.Run(() => factory.CreateClient()));

        // The host's own first look is waited out, and no later one begins: only the case's jobs run.
        await deadline.BoundAsync("letting the jobs' first firings finish",
            () => FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>()));

        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var db = first.ServiceProvider.GetRequiredService<HatchContext>();
        db.Parts.Add(new EfHatchPart
        {
            Name = EfHatchPart.Board, ApiKeyId = Guid.NewGuid(), AskedAt = DateTimeOffset.UtcNow, AskedBy = "Sam",
        });
        await db.SaveChangesAsync();

        // Whoever takes the lock waits holding it, so the other has to find it
        // held rather than win a race it would have lost anyway.
        var gate = new BlockingLock();
        var a = Task.Run(() => Job(first.ServiceProvider, gate).RunAsync(CancellationToken.None));
        var b = Task.Run(() => Job(second.ServiceProvider, gate).RunAsync(CancellationToken.None));

        await deadline.BoundAsync("one job taking the lock", () => gate.Entered.Task);
        await deadline.BoundAsync("the other job finding it held", async () => await await Task.WhenAny(a, b));

        gate.Release.SetResult();
        await deadline.BoundAsync("both jobs finishing", () => Task.WhenAll(a, b));

        await using var read = factory.Services.CreateAsyncScope();
        var after = read.ServiceProvider.GetRequiredService<HatchContext>();
        Assert.Single(await after.PartPasses.ToListAsync());
        Assert.Empty(await after.PartLooks.ToListAsync());
        Assert.Equal(1, gate.Taken);

        // And the lock is free once its holder is done with it.
        var lockbox = new PostgresPartLock();
        var held = await lockbox.TryAcquireAsync(after, CancellationToken.None);
        Assert.NotNull(held);
        Assert.Null(await lockbox.TryAcquireAsync(after, CancellationToken.None));
        await held.DisposeAsync();
    }

    private static PartJob Job(IServiceProvider services, IPartLock gate) => new(
        services.GetRequiredService<HatchContext>(), services.GetRequiredService<Waiting>(), gate,
        Options.Create(new HatchOptions()), TimeProvider.System, NullLogger<PartJob>.Instance,
        services.GetRequiredService<PartProposals>());

    /// <summary>The real lock, held until the case lets go.</summary>
    private sealed class BlockingLock : IPartLock
    {
        private readonly PostgresPartLock real = new();
        private int taken;

        public int Taken => taken;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct)
        {
            var held = await real.TryAcquireAsync(db, ct);
            if (held is null) return null;

            Interlocked.Increment(ref taken);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return held;
        }
    }
}
