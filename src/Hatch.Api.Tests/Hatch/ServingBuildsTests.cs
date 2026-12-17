using System.Reflection;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Which builds are serving: the row a started host writes, what a beat and a
/// stop move, who counts as serving by the clock, the daily prune, and the
/// admin's read. Against the in-memory provider and a fake clock.
/// </summary>
public sealed class ServingBuildsTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public ServingBuildsTests()
    {
        var services = new ServiceCollection();
        services.AddDbContext<HatchContext>(o => o.UseInMemoryDatabase(_database));
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_database + "-core"));
        services.AddScoped<IModuleContext>(sp => sp.GetRequiredService<HatchContext>());
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    private ServingBuilds NewWriter(IHatchRevision? revision = null) =>
        new(_services.GetRequiredService<IServiceScopeFactory>(), revision ?? new StampedRevision(), _time,
            NullLogger<ServingBuilds>.Instance);

    private async Task<List<EfHatchServingBuild>> RowsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<HatchContext>().ServingBuilds.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task Register_WritesARowForThisBuild()
    {
        await NewWriter().RegisterAsync(default);

        var row = Assert.Single(await RowsAsync());
        Assert.Equal(Environment.MachineName, row.Host);
        Assert.Equal(StampedRevision.Sha, row.Revision);
        Assert.Equal(1234, row.Sequence);
        Assert.Equal(StampedRevision.Built, row.BuiltAt);
        Assert.Equal(_time.GetUtcNow(), row.StartedAt);
        Assert.Equal(_time.GetUtcNow(), row.LastBeatAt);
        Assert.Null(row.StoppedAt);
        Assert.Null(row.ContractStep);
    }

    [Fact]
    public async Task Beat_MovesOnlyTheLastBeat_AndStopRecordsTheStop()
    {
        var writer = NewWriter();
        await writer.RegisterAsync(default);
        var started = _time.GetUtcNow();

        _time.Advance(TimeSpan.FromSeconds(30));
        await writer.BeatAsync(default);

        var beaten = Assert.Single(await RowsAsync());
        Assert.Equal(started, beaten.StartedAt);
        Assert.Equal(started.AddSeconds(30), beaten.LastBeatAt);
        Assert.Null(beaten.StoppedAt);

        _time.Advance(TimeSpan.FromSeconds(5));
        await writer.RecordStopAsync();

        var stopped = Assert.Single(await RowsAsync());
        Assert.Equal(started.AddSeconds(35), stopped.StoppedAt);
        Assert.Equal(started.AddSeconds(30), stopped.LastBeatAt);
    }

    [Fact]
    public async Task Beat_BeforeAnyRow_WritesOneInstead()
    {
        await NewWriter().BeatAsync(default);

        Assert.Single(await RowsAsync());
    }

    [Fact]
    public async Task Stop_WithNoRow_DoesNothing()
    {
        await NewWriter().RecordStopAsync();

        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task ABuildFromSource_WritesNoRevisionNoSequenceAndNoBuildTime()
    {
        // An assembly with no stamp on it, exactly as a local build has none.
        var unstamped = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("unstamped"), System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var revision = new global::Hatch.Api.Services.HatchRevision(unstamped);
        Assert.True(revision.IsDevelopment);

        await NewWriter(revision).RegisterAsync(default);

        var row = Assert.Single(await RowsAsync());
        Assert.Null(row.Revision);
        Assert.Null(row.Sequence);
        Assert.Null(row.BuiltAt);
    }

    [Fact]
    public void TheNewestMigrationOfEachContext_IsReadFromTheAssembly()
    {
        // A relational provider, never connected: the migrations are the assembly's.
        var services = new ServiceCollection();
        services.AddDbContext<HatchContext>(o => o.UseNpgsql("Host=unused"));
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql("Host=unused"));
        services.AddScoped<IModuleContext>(sp => sp.GetRequiredService<HatchContext>());
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var found = ServingBuilds.NewestMigrations(scope.ServiceProvider);

        var hatch = Assert.Single(found, m => m.StartsWith("HatchContext=", StringComparison.Ordinal));
        var newest = scope.ServiceProvider.GetRequiredService<HatchContext>().Database.GetMigrations().Last();
        Assert.Equal($"HatchContext={newest}", hatch);
        Assert.Single(found, m => m.StartsWith("AppDbContext=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Serving_StopsCountingTwoMinutesAfterTheLastBeat()
    {
        var writer = NewWriter();
        await writer.RegisterAsync(default);
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        _time.Advance(ServingBuilds.ServingWithin - TimeSpan.FromSeconds(1));
        Assert.Single(await ServingBuilds.Serving(db.ServingBuilds, _time.GetUtcNow()).ToListAsync());

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(await ServingBuilds.Serving(db.ServingBuilds, _time.GetUtcNow()).ToListAsync());

        // A process that died is not brought back by the clock moving on, but a beat does it.
        await writer.BeatAsync(default);
        Assert.Single(await ServingBuilds.Serving(db.ServingBuilds, _time.GetUtcNow()).AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task Serving_DropsAStoppedRowAtOnce()
    {
        var writer = NewWriter();
        await writer.RegisterAsync(default);
        await writer.RecordStopAsync();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        Assert.Empty(await ServingBuilds.Serving(db.ServingBuilds, _time.GetUtcNow()).ToListAsync());
    }

    [Fact]
    public async Task Prune_RemovesRowsOlderThanThirtyDays_AndKeepsTheYoung()
    {
        var now = _time.GetUtcNow();
        await using (var scope = _services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.ServingBuilds.Add(Row("old", now - ServingBuilds.Keep - TimeSpan.FromMinutes(1)));
            db.ServingBuilds.Add(Row("young", now - ServingBuilds.Keep + TimeSpan.FromMinutes(1)));
            await db.SaveChangesAsync();
        }

        await using (var scope = _services.CreateAsyncScope())
        {
            var job = new ServingBuildsPruneJob(
                scope.ServiceProvider.GetRequiredService<HatchContext>(), _time, NullLogger<ServingBuildsPruneJob>.Instance);
            await job.RunAsync(default);
        }

        Assert.Equal("young", Assert.Single(await RowsAsync()).Host);
    }

    [Fact]
    public async Task TheRoute_ListsServingAndRecentlyStopped_NewestFirst_AndLeavesOutTheOld()
    {
        var now = _time.GetUtcNow();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        db.ServingBuilds.Add(Row("serving-old", now, started: now.AddHours(-5)));
        db.ServingBuilds.Add(Row(
            "serving-new", now, started: now.AddHours(-1),
            migrations: ["HatchContext=20261217_X", "AppDbContext=20260101_Y"], contractStep: "20261201000000_DropX"));
        db.ServingBuilds.Add(Row("stopped", now.AddHours(-2), started: now.AddHours(-3), stoppedAt: now.AddHours(-2)));
        db.ServingBuilds.Add(Row("died", now.AddDays(-1), started: now.AddDays(-2)));
        db.ServingBuilds.Add(Row("ancient", now.AddDays(-8), started: now.AddDays(-9), stoppedAt: now.AddDays(-8)));
        await db.SaveChangesAsync();

        var controller = new ServingBuildsController(db, _time) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var dto = (await controller.Get(default)).Value!;

        Assert.Equal(["serving-new", "serving-old"], dto.Serving.Select(b => b.Host));
        Assert.Equal(["stopped", "died"], dto.Stopped.Select(b => b.Host));
        Assert.Equal("20261217_X", dto.Serving[0].Migrations["HatchContext"]);
        Assert.Equal("20260101_Y", dto.Serving[0].Migrations["AppDbContext"]);
        Assert.Equal("20261201000000_DropX", dto.Serving[0].ContractStep);
        Assert.Null(dto.Serving[1].ContractStep);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public void TheRoute_IsAnAdmins_AndNoKeysEither()
    {
        var method = typeof(ServingBuildsController).GetMethod(nameof(ServingBuildsController.Get))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(PersonRole.Admin, attribute!.Minimum);
        Assert.False(attribute.AcceptKey);
    }

    [Fact]
    public async Task TheGate_RefusesAKey_AndAPlainUser_AndLetsAnAdminThrough()
    {
        var method = typeof(ServingBuildsController).GetMethod(nameof(ServingBuildsController.Get))!;
        var attribute = method.GetCustomAttribute<RequireRoleAttribute>()!;
        var now = _time.GetUtcNow();

        var key = new EfApiKey { Id = Guid.NewGuid(), Name = "Claude", Prefix = "hatch_ak_abc", Hash = AuthTokens.Hash("h"), CreatedAt = now };
        var refusedKey = await Gate(key: key).EvaluateAsync("GET", "/api/serving-builds", null, attribute.Minimum, attribute.AcceptKey, default);
        Assert.False(refusedKey.IsAllowed);
        Assert.Equal(RoleDecision.KeyNotAccepted, refusedKey.Reason);

        var user = new EfPerson { Name = "Ada", Role = PersonRole.User, CreatedAt = now, UpdatedAt = now };
        var refusedUser = await Gate(grant: Grant(user)).EvaluateAsync("GET", "/api/serving-builds", null, attribute.Minimum, attribute.AcceptKey, default);
        Assert.False(refusedUser.IsAllowed);

        var admin = new EfPerson { Name = "Grace", Role = PersonRole.Admin, CreatedAt = now, UpdatedAt = now };
        var allowed = await Gate(grant: Grant(admin)).EvaluateAsync("GET", "/api/serving-builds", null, attribute.Minimum, attribute.AcceptKey, default);
        Assert.True(allowed.IsAllowed);
    }

    private EfHatchServingBuild Row(
        string host, DateTimeOffset lastBeat, DateTimeOffset? started = null, DateTimeOffset? stoppedAt = null,
        string[]? migrations = null, string? contractStep = null) => new()
    {
        Id = Guid.NewGuid(),
        Host = host,
        StartedAt = started ?? lastBeat,
        LastBeatAt = lastBeat,
        StoppedAt = stoppedAt,
        Migrations = migrations ?? [],
        ContractStep = contractStep,
    };

    private EfAuthGrant Grant(EfPerson person) => new()
    {
        TokenHash = AuthTokens.Hash("a-token"),
        Label = "a phone",
        PersonId = person.Id,
        Person = person,
        Kind = AuthGrantKind.Interactive,
        CreatedAt = _time.GetUtcNow(),
        CookieIssuedAt = _time.GetUtcNow(),
    };

    private static RoleGate Gate(EfApiKey? key = null, EfAuthGrant? grant = null)
    {
        var context = new DefaultHttpContext();
        if (key is not null) context.SetApiKey(key);
        if (grant is not null) context.SetAuthGrant(grant);
        var options = Options.Create(new AuthOptions { Enabled = true });
        var caller = new CallerIdentity(new HttpContextAccessor { HttpContext = context }, new StubAuthService(null), options, new StubSiteSettings());
        return new RoleGate(caller, options, NullLogger<RoleGate>.Instance);
    }

    private sealed class StampedRevision : IHatchRevision
    {
        public const string Sha = "0123456789abcdef0123456789abcdef01234567";
        public static readonly DateTimeOffset Built = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

        public string Revision => Sha;
        public int Sequence => 1234;
        public DateTimeOffset? BuiltAt => Built;
        public bool IsDevelopment => false;
    }
}
