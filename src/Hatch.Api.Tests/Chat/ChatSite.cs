using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>The site settings a chat controller reads and writes: an in-memory table and the real service over it.</summary>
internal sealed record ChatSite(AppDbContext Db, ISiteSettingsService Settings)
{
    public static ChatSite New()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var settings = new SiteSettingsService(new Factory(options), new FakeTimeProvider(),
            new SecretProtector(new SecretCipher(null, null)), NullLogger<SiteSettingsService>.Instance);
        return new ChatSite(new AppDbContext(options), settings);
    }

    private sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(new AppDbContext(options));
    }
}
