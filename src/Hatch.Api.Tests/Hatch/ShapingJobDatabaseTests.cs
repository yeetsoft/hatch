using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The half of shaping the database owns: the filer's queries in real SQL, two copies of Hatch looking at one
/// waiting ask filing it once, and asks, filings and withdrawals for one project taking turns for a lock on
/// its row, which EF's in-memory provider has no way to take. Skips without a Postgres; run it with
/// <c>make test-api-db</c>.
/// </summary>
public class ShapingJobDatabaseTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TheJob_FilesWhatTheLimitAllows_InRealSql_AndTheRestOnceTheDayIsUp()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        await SeedAsync(seedDb, areas: 3, limit: 2);

        var time = new FakeTimeProvider(Start);
        await using (var db = Open(connection))
            await new ShapingJob(db, new RankService(db), time, NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None);

        await using (var read = Open(connection))
        {
            Assert.Equal(["Area 1: next levels", "Area 2: next levels"], await Shapings(read));
            Assert.Equal(2, await read.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ShapingFiled));
        }

        time.Advance(TimeSpan.FromHours(25));
        await using (var db = Open(connection))
            await new ShapingJob(db, new RankService(db), time, NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None);

        await using var after = Open(connection);
        Assert.Equal(["Area 1: next levels", "Area 2: next levels", "Area 3: next levels"], await Shapings(after));
        Assert.Equal(0, await after.AreaShapings.CountAsync(s => s.IssueId == null));
    }

    [SkippableFact]
    public async Task TwoCopiesOnOneWaitingAsk_FileItOnce()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        await SeedAsync(seedDb, areas: 1, limit: 5);

        await using var first = Open(connection);
        await using var second = Open(connection);
        var time = new FakeTimeProvider(Start);
        await Task.WhenAll(
            Task.Run(() => new ShapingJob(first, new RankService(first), time, NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None)),
            Task.Run(() => new ShapingJob(second, new RankService(second), time, NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None)));

        await using var read = Open(connection);
        Assert.Equal(["Area 1: next levels"], await Shapings(read));
        Assert.Equal(1, await read.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ShapingFiled));
        Assert.Equal(1, await read.AreaShapings.CountAsync(s => s.IssueId != null));
    }

    [SkippableFact]
    public async Task TwoFilingsAtOnce_FileTheDaysLimit_AndNoMore()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        await SeedAsync(seedDb, areas: 12, limit: 5);

        await using var holder = Open(connection);
        await using var held = await HoldShapingWritesAsync(holder);

        await using var first = Open(connection);
        await using var second = Open(connection);
        var runs = new[] { first, second }.Select(db => Task.Run(() => RunJobAsync(db))).ToArray();

        await AssertStillWaitingAsync(runs);
        await held.CommitAsync();
        await Task.WhenAll(runs);

        await using var read = Open(connection);
        Assert.Equal(5, (await Shapings(read)).Count);
        Assert.Equal(5, await read.AreaShapings.CountAsync(s => s.IssueId != null));
        Assert.Equal(7, await read.AreaShapings.CountAsync(s => s.IssueId == null));
        Assert.Equal(5, await read.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ShapingFiled));
    }

    [SkippableFact]
    public async Task TwoAsksAtOnce_ForOneArea_MakeOneAskAndOneTicket()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        await SeedAsync(seedDb, areas: 1, limit: 5, asked: false);
        var area = await seedDb.Areas.SingleAsync();

        await using var holder = Open(connection);
        await using var held = await HoldShapingWritesAsync(holder);

        await using var first = Open(connection);
        await using var second = Open(connection);
        var asks = new[] { first, second }.Select(db => Task.Run(() =>
            Controller(db).PostShape(area.ProjectId, new([area.Id]), new RankService(db), CancellationToken.None))).ToArray();

        await AssertStillWaitingAsync(asks);
        await held.CommitAsync();
        var answers = await Task.WhenAll(asks);

        Assert.Equal(["already", "filed"], answers.Select(a => Assert.Single(a.Value!).Outcome).Order());
        await using var read = Open(connection);
        Assert.Equal(1, await read.AreaShapings.CountAsync());
        Assert.Equal(["Area 1: next levels"], await Shapings(read));
        Assert.Equal(1, await read.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.ShapingAsked));
    }

    [SkippableFact]
    public async Task AWithdrawalRacingAFiling_IsToldTheTicket()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        await SeedAsync(seedDb, areas: 1, limit: 5);
        var area = await seedDb.Areas.SingleAsync();

        await using var holder = Open(connection);
        await using var held = await HoldShapingWritesAsync(holder);

        await using var filing = Open(connection);
        var run = Task.Run(() => RunJobAsync(filing));
        await AssertStillWaitingAsync(run);

        await using var withdrawing = Open(connection);
        var delete = Task.Run(() => Controller(withdrawing).DeleteShape(area.Id, CancellationToken.None));
        await AssertStillWaitingAsync(run, delete);

        await held.CommitAsync();
        await run;

        var conflict = Assert.IsType<ConflictObjectResult>(await delete);
        Assert.StartsWith("HA-1 is already filed for Area 1", (string)conflict.Value!);
    }

    [SkippableFact]
    public async Task WithNothingAsked_TheJobSendsOneStatement()
    {
        var connection = await PrepareAsync();
        await using var seedDb = Open(connection);
        await SeedAsync(seedDb, areas: 0, limit: 5);

        var time = new FakeTimeProvider(Start);
        var measured = await ReadCounter.MeasureAsync(
            connection, db => new ShapingJob(db, new RankService(db), time, NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None));

        Assert.Equal(1, measured.Cost.Statements);
    }

    private static async Task<List<string>> Shapings(HatchContext db) =>
        await db.Issues.Where(i => i.Type == "shaping").OrderBy(i => i.Number).Select(i => i.Title).ToListAsync();

    private static Task RunJobAsync(HatchContext db) =>
        new ShapingJob(db, new RankService(db), new FakeTimeProvider(Start), NullLogger<ShapingJob>.Instance).RunAsync(CancellationToken.None);

    private static AreasController Controller(HatchContext db) => new(
        db,
        new StubActorDirectory(),
        new StubCallerIdentity { Person = new EfPerson { Name = "Ada", CreatedAt = Start, UpdatedAt = Start } },
        new FakeTimeProvider(Start));

    /// <summary>
    /// Holds every write to the asks until the returned transaction commits, while reads of them pass. Two calls
    /// started under it have both read all they are going to read before either writes, unless they take turns.
    /// </summary>
    private static async Task<IDbContextTransaction> HoldShapingWritesAsync(HatchContext db)
    {
        var held = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE hatch.\"AreaShapings\" IN SHARE MODE");
        return held;
    }

    private static async Task AssertStillWaitingAsync(params Task[] calls)
    {
        var finished = Task.WhenAny(calls);
        Assert.NotSame(finished, await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(2))));
    }

    private static async Task SeedAsync(HatchContext db, int areas, int limit, bool asked = true)
    {
        var draft = new EfHatchStatus { Name = "draft", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        db.AddRange(draft, review);
        var project = new EfHatchProject { Key = "HA", Name = "HA", CreatedAt = Start, ShapingDailyLimit = limit };
        db.Add(project);
        await db.SaveChangesAsync();

        db.Playbooks.Add(new EfHatchPlaybook
        {
            FromStatusId = draft.Id, ToStatusId = review.Id, Types = "shaping", Shape = EfHatchPlaybook.AnyShape,
            Model = "sonnet", Effort = "medium", CreatedAt = Start, UpdatedAt = Start,
        });
        for (var i = 1; i <= areas; i++)
        {
            var area = new EfHatchArea { ProjectId = project.Id, Position = i, Name = $"Area {i}", CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start };
            db.Add(area);
            await db.SaveChangesAsync();
            if (!asked) continue;
            db.AreaShapings.Add(new EfHatchAreaShaping { ProjectId = project.Id, AreaId = area.Id, RequestedBy = "Ada", RequestedAt = Start.AddMinutes(i - 10) });
            await db.SaveChangesAsync();
        }
    }

    private static async Task<string> PrepareAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        return await HatchDatabase.PrepareAsync();
    }

    private static HatchContext Open(string connection) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
}
