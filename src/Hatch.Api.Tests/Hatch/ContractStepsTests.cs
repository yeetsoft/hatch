using Hatch.Api.Ef;
using Hatch.Api.Modules;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3514's migrate-step runner over destructive contract steps
/// (<see cref="IModuleContractStep"/>): each case a deploy can be in is seeded in
/// the real database as a row in <see cref="HatchContext.ServingBuilds"/>, the
/// runner is run, and what it did or left alone is read back.
/// </summary>
public class ContractStepsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task Waits_WhileAServingRowHasANullContractStep()
    {
        await using var h = await NewAsync();
        var step = await h.NewDropStepAsync();
        await h.AddBuildAsync("old-host", contractStep: null);

        await h.RunAsync(step);

        Assert.True(await h.ColumnExistsAsync());
        Assert.Empty(await h.AppliedAsync());
        Assert.Contains(h.Logger.Warnings, w => w.Contains(step.Id, StringComparison.Ordinal)
            && w.Contains(step.Removes, StringComparison.Ordinal) && w.Contains("old-host", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task Waits_WhileAServingRowCarriesAnOlderContractStep()
    {
        await using var h = await NewAsync();
        var step = await h.NewDropStepAsync();
        await h.AddBuildAsync("behind-host", contractStep: Older(step.Id));

        await h.RunAsync(step);

        Assert.True(await h.ColumnExistsAsync());
        Assert.Empty(await h.AppliedAsync());
    }

    [SkippableFact]
    public async Task Applies_WhenEveryServingRowCarriesItOrNewer()
    {
        await using var h = await NewAsync();
        var step = await h.NewDropStepAsync();
        await h.AddBuildAsync("equal-host", contractStep: step.Id);
        await h.AddBuildAsync("newer-host", contractStep: Newer(step.Id));

        await h.RunAsync(step);

        Assert.False(await h.ColumnExistsAsync());
        var row = Assert.Single(await h.AppliedAsync());
        Assert.Equal(step.Id, row.Id);
        Assert.Equal(step.Removes, row.Removes);
        Assert.Equal(Now, row.AppliedAt);
    }

    [SkippableFact]
    public async Task Applies_WithOnlyStoppedOrStaleRows()
    {
        await using var h = await NewAsync();
        var step = await h.NewDropStepAsync();
        await h.AddBuildAsync("stopped-host", contractStep: null, stopped: true);
        await h.AddBuildAsync("stale-host", contractStep: null, staleBy: ServingBuilds.ServingWithin + TimeSpan.FromMinutes(1));

        await h.RunAsync(step);

        Assert.False(await h.ColumnExistsAsync());
        Assert.Single(await h.AppliedAsync());
    }

    [SkippableFact]
    public async Task Waits_OnADatabaseNoCopyHasEverCheckedInTo()
    {
        await using var h = await NewAsync();
        var step = await h.NewDropStepAsync();

        await h.RunAsync(step);

        Assert.True(await h.ColumnExistsAsync());
        Assert.Empty(await h.AppliedAsync());
        Assert.Contains(h.Logger.Warnings, w => w.Contains(step.Id, StringComparison.Ordinal) && w.Contains("No copy has ever checked in", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task AFailingStep_RollsBack_RecordsNothing_AndThrows()
    {
        await using var h = await NewAsync();
        var marker = "m_" + Guid.NewGuid().ToString("N");
        var step = new FixedStep(
            Id("Fails"), "a column that never exists", $"CREATE TABLE \"{marker}\" (id int); SELECT 1/0;");
        await h.AddBuildAsync("current-host", contractStep: step.Id);

        await Assert.ThrowsAsync<PostgresException>(() => h.RunAsync(step));

        Assert.Empty(await h.AppliedAsync());
        Assert.False(await h.TableExistsAsync(marker));
    }

    [SkippableFact]
    public async Task AppliedStep_NeverRunsTwice()
    {
        await using var h = await NewAsync();
        var step = await h.NewCountingStepAsync();
        await h.AddBuildAsync("current-host", contractStep: step.Id);

        await h.RunAsync(step);
        await h.RunAsync(step);

        Assert.Equal(1, await h.CounterRowsAsync());
        Assert.Single(await h.AppliedAsync());
    }

    [SkippableFact]
    public async Task ALaterStep_DoesNotRunWhileAnEarlierOneWaits()
    {
        await using var h = await NewAsync();
        var early = await h.NewDropStepAsync();
        var late = await h.NewCountingStepAsync(idSuffix: Newer(early.Id));
        await h.AddBuildAsync("behind-host", contractStep: null);

        await h.RunAsync(early, late);

        Assert.True(await h.ColumnExistsAsync());
        Assert.Equal(0, await h.CounterRowsAsync());
        Assert.Empty(await h.AppliedAsync());
    }

    /// <summary>Walks one column out across two releases: nullable in the first, dropped in the second.</summary>
    [SkippableFact]
    public async Task AColumnLeavesAcrossTwoReleases_NullableFirst_ThenDropped()
    {
        await using var h = await NewAsync();
        await h.CreateScratchTableAsync();
        var step = h.DropColumnStep();

        // Release 1: the migration makes the column nullable. An old build - the
        // one release 0 still runs, which never heard of the step - keeps serving.
        await h.MakeHeldColumnNullableAsync();
        await h.InsertWithNoHeldValueAsync();
        await h.AddBuildAsync("release-0", contractStep: null);

        await h.RunAsync(step);

        Assert.True(await h.ColumnExistsAsync());
        Assert.Empty(await h.AppliedAsync());

        // Release 2: release 0 is gone. The only copy serving already knows the
        // step, so this run drops the column.
        await h.ReplaceBuildsAsync("release-1", contractStep: step.Id);

        await h.RunAsync(step);

        Assert.False(await h.ColumnExistsAsync());
        Assert.Single(await h.AppliedAsync());
    }

    // ---- Plain, no database ----

    [Fact]
    public void Newest_ReturnsTheOrdinalMax_AndNullForNone()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IModuleContractStep>(new FixedStep(Id("A"), "a", ""));
        services.AddSingleton<IModuleContractStep>(new FixedStep(Older(Id("A")), "older", ""));
        using var provider = services.BuildServiceProvider();

        Assert.Equal(Id("A"), ContractSteps.Newest(provider));
        using var empty = new ServiceCollection().BuildServiceProvider();
        Assert.Null(ContractSteps.Newest(empty));
    }

    [Fact]
    public void EveryRegisteredStep_HasAWellFormedAndUniqueId()
    {
        using var provider = HostServices().BuildServiceProvider();
        using var scope = provider.CreateScope();

        var ids = scope.ServiceProvider.GetServices<IModuleContractStep>().Select(s => s.Id).ToList();

        Assert.All(ids, id => Assert.Matches("^\\d{14}_\\w+$", id));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ContractStepsStep_RunsLastAmongTheModulesMigrationSteps()
    {
        using var provider = HostServices().BuildServiceProvider();
        using var scope = provider.CreateScope();

        var steps = scope.ServiceProvider.GetServices<IModuleMigrationStep>().ToList();

        Assert.NotEmpty(steps);
        Assert.IsType<ContractStepsStep>(steps[^1]);
    }

    private static ServiceCollection HostServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Hatch"] = "Host=unused" })
            .Build();

        var services = new ServiceCollection();

        // The way Program.cs registers it (AddPooledDbContextFactory, not
        // AddDbContext): AppDbContext's constructor takes a bare
        // DbContextOptions, and a second AddDbContext<T> in the same
        // collection - HatchContext's, inside AddHatchModule below - makes
        // that ambiguous.
        services.AddPooledDbContextFactory<AppDbContext>(o => o.UseNpgsql("Host=unused"));
        services.AddScoped<AppDbContext>(sp => sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());
        services.AddSingleton<ISiteSettingsService>(new StubSiteSettings());
        services.AddSingleton<IHatchRevision>(new StubRevision());
        services.AddHatchModule(configuration);
        return services;
    }

    private static string Id(string name) => $"20261217000000_{name}";

    private static string Older(string id) => id.Replace("20261217", "20261216");

    private static string Newer(string id) => id.Replace("20261217", "20261218");

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;
        var db = new HatchContext(options);

        // A table name of its own per harness: HatchDatabase truncates the EF
        // model's own tables between cases in this class, but nothing here is
        // part of that model, so a fixed name would carry a row from the case
        // before it.
        var suffix = Guid.NewGuid().ToString("N")[..8];
        return new Harness { Db = db, ConnectionString = connectionString, Suffix = suffix };
    }

    private sealed record FixedStep(string Id, string Removes, string Sql) : IModuleContractStep;

    private sealed class StubRevision : IHatchRevision
    {
        public string Revision => "stub";
        public int Sequence => 1;
        public DateTimeOffset? BuiltAt => null;
        public bool IsDevelopment => true;
    }

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<(LogLevel Level, string Message)> lines = [];

        public IEnumerable<string> Warnings => lines.Where(l => l.Level == LogLevel.Warning).Select(l => l.Message);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Add((logLevel, formatter(state, exception)));
    }

    private sealed class Harness : IAsyncDisposable
    {
        public required HatchContext Db { get; init; }
        public required string ConnectionString { get; init; }
        public required string Suffix { get; init; }
        public CapturingLogger Logger { get; } = new();

        private string StepTable => $"scratch_contract_step_{Suffix}";
        private string CounterTable => $"scratch_contract_counter_{Suffix}";

        public async Task AddBuildAsync(string host, string? contractStep, bool stopped = false, TimeSpan? staleBy = null)
        {
            var lastBeat = Now - (staleBy ?? TimeSpan.Zero);
            Db.ServingBuilds.Add(new EfHatchServingBuild
            {
                Id = Guid.NewGuid(),
                Host = host,
                ContractStep = contractStep,
                StartedAt = lastBeat,
                LastBeatAt = lastBeat,
                StoppedAt = stopped ? lastBeat : null,
            });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Drops every serving-builds row and writes one in its place, as a deploy that stopped every old copy would.</summary>
        public async Task ReplaceBuildsAsync(string host, string? contractStep)
        {
            await Db.Database.ExecuteSqlRawAsync("DELETE FROM hatch.\"ServingBuilds\"");
            Db.ChangeTracker.Clear();
            await AddBuildAsync(host, contractStep);
        }

        public async Task RunAsync(params IModuleContractStep[] steps)
        {
            Db.ChangeTracker.Clear();
            await ContractSteps.RunAsync(Db, steps, revision: null, Now, Logger, default);
            Db.ChangeTracker.Clear();
        }

        public Task<List<EfHatchContractStep>> AppliedAsync() => Db.ContractSteps.AsNoTracking().ToListAsync();

        public async Task<FixedStep> NewDropStepAsync()
        {
            await CreateScratchTableAsync();
            return DropColumnStep();
        }

        public FixedStep DropColumnStep() =>
            new(Id("DropHeld"), "the held column on a scratch table", $"ALTER TABLE {StepTable} DROP COLUMN IF EXISTS held");

        public async Task<FixedStep> NewCountingStepAsync(string? idSuffix = null)
        {
            await ExecuteAsync($"CREATE TABLE IF NOT EXISTS {CounterTable} (n serial PRIMARY KEY)");
            return new FixedStep(idSuffix ?? Id("Count"), "a marker row", $"INSERT INTO {CounterTable} DEFAULT VALUES");
        }

        public Task<int> CounterRowsAsync() => ScalarIntAsync($"SELECT count(*) FROM {CounterTable}");

        public async Task CreateScratchTableAsync()
        {
            await ExecuteAsync($"CREATE TABLE {StepTable} (id int PRIMARY KEY, held text NOT NULL DEFAULT 'x')");
        }

        public Task MakeHeldColumnNullableAsync() => ExecuteAsync($"ALTER TABLE {StepTable} ALTER COLUMN held DROP NOT NULL");

        public Task InsertWithNoHeldValueAsync() => ExecuteAsync($"INSERT INTO {StepTable} (id, held) VALUES (1, NULL)");

        public Task<bool> ColumnExistsAsync() => ScalarBoolAsync(
            $"SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = '{StepTable}' AND column_name = 'held')");

        public Task<bool> TableExistsAsync(string table) => ScalarBoolAsync(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = @t)", ("t", table));

        public async Task ExecuteAsync(string sql) => await Db.Database.ExecuteSqlRawAsync(sql);

        private async Task<bool> ScalarBoolAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            return (bool)(await command.ExecuteScalarAsync())!;
        }

        private async Task<int> ScalarIntAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        public async ValueTask DisposeAsync() => await Db.DisposeAsync();
    }
}
