using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The half of <see cref="ShapingJob"/> the database owns: the filer's queries in real SQL, and two copies of
/// Hatch looking at one waiting ask filing it once, because the filed stamp is a concurrency token. Skips
/// without a Postgres; run it with <c>make test-api-db</c>.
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

    private static async Task SeedAsync(HatchContext db, int areas, int limit)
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
