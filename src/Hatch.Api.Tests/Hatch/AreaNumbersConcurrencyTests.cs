using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What numbers on an area need a real database for: two batches taking turns for a project's
/// last name, the column's precision, and the rows going with their area.
///
/// <para><b>These run against a real Postgres, and skip without one.</b> The ten names are held
/// by a lock on the project's row, which EF's in-memory provider has no way to take. Point
/// <c>HATCH_TEST_DATABASE_URL</c> at a scratch database, or run <c>make test-api-db</c>.</para>
/// </summary>
public class AreaNumbersConcurrencyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private const string Day = "2026-12-17";

    [SkippableFact]
    public async Task TwoBatchesAtOnce_EachBringingATenthName_LeaveTenNames_AndOneIsRefused()
    {
        await using var h = await NewAsync();
        var nine = Enumerable.Range(1, 9).Select(i => Entry(h.AreaId, $"n{i}", "1")).ToArray();
        Assert.NotNull((await h.NewController().PostNumbers(h.ProjectId, new(nine), default)).Value);

        // A third connection holds the project's row, so both batches are inside their write at once.
        await using var holder = h.NewContext();
        await using var held = await holder.Database.BeginTransactionAsync();
        await holder.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM hatch.\"Projects\" WHERE \"Id\" = {h.ProjectId} FOR NO KEY UPDATE");

        var batches = new[] { "tenth-a", "tenth-b" }.Select(name =>
        {
            var controller = h.NewController();
            return Task.Run(() => controller.PostNumbers(h.ProjectId, new([Entry(h.AreaId, name, "1")]), default));
        }).ToArray();

        var finished = Task.WhenAny(batches);
        Assert.NotSame(finished, await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(2))));
        await held.CommitAsync();

        var answers = await Task.WhenAll(batches);

        Assert.Single(answers, a => a.Value is { Added: 1, Replaced: 0 });
        var refused = Assert.Single(answers, a => a.Result is BadRequestObjectResult);
        Assert.StartsWith("a project holds at most 10 names", (string)((BadRequestObjectResult)refused.Result!).Value!);

        await using var db = h.NewContext();
        Assert.Equal(10, await db.AreaNumbers.Select(n => n.Name).Distinct().CountAsync());
    }

    [SkippableFact]
    public async Task TheWidestValue_IsStoredAndAnsweredExactly_AndReplacedInPlace()
    {
        await using var h = await NewAsync();

        var first = await h.NewController().PutNumber(h.AreaId, "visits", Day, Body("-999999999999999.9999"), default);
        var second = await h.NewController().PutNumber(h.AreaId, "visits", Day, Body("412"), default);

        Assert.Equal(-999999999999999.9999m, first.Value!.Value);
        // Without the zeros the column pads with.
        Assert.Equal("412", JsonSerializer.Serialize(second.Value!.Value));
        await using var db = h.NewContext();
        Assert.Equal(412m, (await db.AreaNumbers.SingleAsync()).Value);
    }

    [SkippableFact]
    public async Task RemovingAName_DeletesInTheDatabase_PastTheQueryFilter_AndWritesOneEvent()
    {
        await using var h = await NewAsync();
        await h.NewController().PutNumber(h.AreaId, "visits", Day, Body("1"), default);
        await h.NewController().PutNumber(h.AreaId, "visits", "2026-12-16", Body("2"), default);
        await h.NewController().PutNumber(h.AreaId, "signups", Day, Body("3"), default);

        // A caller who sees only this project: the filter's subquery rides along into the delete.
        await using var scoped = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(h.ConnectionString).Options,
            new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { h.ProjectId }) });
        var controller = new AreaNumbersController(scoped, Caller(), new FakeTimeProvider(Now));

        Assert.Equal(2, (await controller.DeleteNumbers(h.ProjectId, "visits", default)).Value!.Removed);

        await using var db = h.NewContext();
        Assert.Equal("signups", (await db.AreaNumbers.SingleAsync()).Name);
        Assert.Equal(EfHatchProjectEvent.NumbersRemoved, (await db.ProjectEvents.SingleAsync()).Kind);

        // The prune reads past the filter, and goes through the same delete.
        db.AreaNumbers.Add(new EfHatchAreaNumber
        {
            ProjectId = h.ProjectId, AreaId = h.AreaId, Name = "old", Day = new DateOnly(2025, 1, 1),
            Value = 1, PostedBy = "a person", PostedAt = Now,
        });
        await db.SaveChangesAsync();
        await using var job = h.NewContext();
        await new AreaNumbersPruneJob(job, new FakeTimeProvider(Now), Microsoft.Extensions.Logging.Abstractions.NullLogger<AreaNumbersPruneJob>.Instance)
            .RunAsync(default);
        Assert.Equal(["signups"], await db.AreaNumbers.AsNoTracking().Select(n => n.Name).ToListAsync());
    }

    [SkippableFact]
    public async Task RemovingAnArea_RemovesItsNumbers()
    {
        await using var h = await NewAsync();
        await h.NewController().PutNumber(h.AreaId, "visits", Day, Body("1"), default);

        await using var db = h.NewContext();
        var areas = new AreasController(db, new StubActorDirectory(), Caller(), new FakeTimeProvider(Now));
        Assert.IsType<NoContentResult>(await areas.DeleteArea(h.AreaId, default));

        Assert.Empty(await db.AreaNumbers.ToListAsync());
    }

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    private static AreaNumberRequest Body(string value) => new(Json(value));

    private static AreaNumberEntry Entry(long areaId, string name, string value) => new(areaId, null, name, Day, Json(value));

    private static StubCallerIdentity Caller() => new()
    {
        Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now },
    };

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the ten names are held by a row lock, which EF's in-memory " +
            "provider cannot take. Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();

        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        await db.SaveChangesAsync();

        var area = new EfHatchArea
        {
            ProjectId = project.Id, Name = "pricing", Position = 1, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Add(area);
        await db.SaveChangesAsync();

        return new Harness(connectionString, project.Id, area.Id);
    }

    private sealed class Harness(string connectionString, int projectId, long areaId) : IAsyncDisposable
    {
        private readonly List<HatchContext> contexts = [];

        public string ConnectionString { get; } = connectionString;
        public int ProjectId { get; } = projectId;
        public long AreaId { get; } = areaId;

        /// <summary>A context of its own on the shared database.</summary>
        public HatchContext NewContext() => new(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        public AreaNumbersController NewController()
        {
            var db = NewContext();
            contexts.Add(db);
            return new AreaNumbersController(db, Caller(), new FakeTimeProvider(Now));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in contexts) await db.DisposeAsync();
        }
    }
}
