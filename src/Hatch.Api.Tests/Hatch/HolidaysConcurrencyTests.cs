using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Hatch.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Hatch.Api.Models.Auth;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Two admins choosing different holidays at once, which needs a real database: the lock that
/// makes the second wait for the first is a Postgres advisory lock, and EF's in-memory provider
/// has none to take. Skips without <c>HATCH_TEST_DATABASE_URL</c>; run <c>make test-api-db</c>.
/// </summary>
public class HolidaysConcurrencyTests
{
    [SkippableFact]
    public async Task TwoWritesAtOnce_EachNamingADifferentHoliday_AreBothKept()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the writes are serialized by an advisory lock, which EF's in-memory " +
            "provider cannot take. Run `make test-api-db`, or point the variable at a scratch database.");

        var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(hatch).Options;
            var settings = new SiteSettingsService(
                new Factory(options), new FakeTimeProvider(), new SecretProtector(new SecretCipher(null, null)), NullLogger<SiteSettingsService>.Instance);

            // A third connection holds the lock, so both writes are inside their call at once.
            await using var holder = new AppDbContext(options);
            await using var held = await holder.Database.BeginTransactionAsync();
            await holder.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({HolidaysController.LockClass}, 0)");

            var writes = new[] { "halloween", "mlk-day" }.Select(id => Task.Run(async () =>
            {
                await using var db = new AppDbContext(options);
                var controller = new HolidaysController(
                    db, settings, Options.Create(new AuthOptions { Enabled = false }), new StubCallerIdentity());
                return await controller.PatchHolidays(new(null, new() { [id] = id == "halloween" }), default);
            })).ToArray();

            var finished = Task.WhenAny(writes);
            Assert.NotSame(finished, await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(2))));
            await held.CommitAsync();

            foreach (var answer in await Task.WhenAll(writes)) Assert.NotNull(answer.Value);

            await using var read = new AppDbContext(options);
            var stored = HolidaySettings.Parse(await read.SiteSettings.Where(s => s.Key == SiteSettingKeys.Holidays).Select(s => s.Value).SingleAsync());
            Assert.Equal(new Dictionary<string, bool> { ["halloween"] = true, ["mlk-day"] = false }, stored.Choices);
        }
        finally
        {
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    private sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(new AppDbContext(options));
    }
}
