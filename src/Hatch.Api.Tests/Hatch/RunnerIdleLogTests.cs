using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The write behind the idle cell's reason: kept only when it changes, and
/// ended by a claim so the same reason after one is a change again.
/// </summary>
public class RunnerIdleLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private static HatchContext NewDb() =>
        new(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Task<List<EfHatchRunnerIdleReason>> RowsAsync(HatchContext db, string runner) =>
        db.RunnerIdleReasons.AsNoTracking().Where(r => r.Runner == runner).OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task Record_TheFirstReason_WritesARow()
    {
        var db = NewDb();

        Assert.True(await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleNothingClear, Now, default));

        var row = Assert.Single(await RowsAsync(db, "r1"));
        Assert.Equal((RunnerLanes.IdleNothingClear, Now), (row.Why, row.At));
    }

    [Fact]
    public async Task Record_TheSameReasonAgain_WritesNothing()
    {
        var db = NewDb();
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now, default);

        Assert.False(await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now.AddMinutes(1), default));

        Assert.Single(await RowsAsync(db, "r1"));
    }

    [Fact]
    public async Task Record_ADifferentReason_WritesARow()
    {
        var db = NewDb();
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now, default);
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleNothingClear, Now.AddMinutes(1), default);

        Assert.Equal([RunnerLanes.IdleWip, RunnerLanes.IdleNothingClear], (await RowsAsync(db, "r1")).Select(r => r.Why));
    }

    [Fact]
    public async Task Record_IsPerRunner()
    {
        var db = NewDb();
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now, default);

        Assert.True(await RunnerIdleLog.RecordAsync(db, "r2", RunnerLanes.IdleWip, Now, default));
        Assert.Single(await RowsAsync(db, "r2"));
    }

    [Fact]
    public async Task End_WritesANullRowOnlyWhenTheNewestIsAReason()
    {
        var db = NewDb();

        Assert.False(await RunnerIdleLog.EndAsync(db, "r1", Now, default));
        Assert.Empty(await RowsAsync(db, "r1"));

        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now, default);
        Assert.True(await RunnerIdleLog.EndAsync(db, "r1", Now.AddMinutes(1), default));
        Assert.False(await RunnerIdleLog.EndAsync(db, "r1", Now.AddMinutes(2), default));

        Assert.Equal([RunnerLanes.IdleWip, null], (await RowsAsync(db, "r1")).Select(r => r.Why));
    }

    [Fact]
    public async Task Record_TheSameReasonAfterAClaim_WritesAgain()
    {
        var db = NewDb();
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now, default);
        await RunnerIdleLog.EndAsync(db, "r1", Now.AddMinutes(1), default);

        Assert.True(await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now.AddMinutes(2), default));

        Assert.Equal([RunnerLanes.IdleWip, null, RunnerLanes.IdleWip], (await RowsAsync(db, "r1")).Select(r => r.Why));
    }

    [Fact]
    public async Task ARowIsNeverEarlierThanTheLast()
    {
        var db = NewDb();
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleWip, Now, default);
        await RunnerIdleLog.RecordAsync(db, "r1", RunnerLanes.IdleNothingClear, Now.AddMinutes(-3), default);

        Assert.Equal([Now, Now], (await RowsAsync(db, "r1")).Select(r => r.At));
    }
}
