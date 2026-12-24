using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Which holidays an installation keeps: the read, the admin's write, and what a write may not do.
/// Backed by the real <see cref="SiteSettingsService"/>, so a write followed by a read shows the
/// new value. With the wall up a key is refused by the role attribute before the action runs;
/// that is held by AdminSurfaceTests, and these cases cover the action's own rule.
/// </summary>
public class HolidaysControllerTests
{
    [Fact]
    public async Task AFreshInstallation_AnswersOn_WithNoChoices()
    {
        var answer = (await NewFixture().Controller.GetHolidays(default)).Value!;

        Assert.True(answer.Enabled);
        Assert.Empty(answer.Choices);
    }

    [Fact]
    public async Task AnUnreadableRow_ReadsAsTheDefault()
    {
        foreach (var stored in new[] { "", "not json", "[1,2]", "{\"enabled\":\"yes\"}", "{\"choices\":{\"a\":1}}", "null" })
        {
            var answer = (await NewFixture(stored).Controller.GetHolidays(default)).Value!;

            Assert.True(answer.Enabled, stored);
            Assert.Empty(answer.Choices);
        }
    }

    [Fact]
    public async Task AnAdmin_WritesChoices_AndTheReadSeesThem()
    {
        var fixture = NewFixture(true, new StubCallerIdentity { Person = APerson(PersonRole.Admin) });

        var written = await fixture.PatchAsync(new(null, new() { ["halloween"] = false, ["mlk-day"] = true }));

        Assert.True(written.Enabled);
        Assert.Equal(new Dictionary<string, bool> { ["halloween"] = false, ["mlk-day"] = true }, written.Choices);
        var read = (await fixture.Controller.GetHolidays(default)).Value!;
        Assert.Equal(written.Choices, read.Choices);
        Assert.Single(fixture.Db.SiteSettings);
    }

    [Fact]
    public async Task AFieldLeftOut_IsLeftAlone()
    {
        var fixture = NewFixture();
        await fixture.PatchAsync(new(null, new() { ["halloween"] = false }));

        var off = await fixture.PatchAsync(new(false));
        Assert.False(off.Enabled);
        Assert.Equal(new Dictionary<string, bool> { ["halloween"] = false }, off.Choices);

        var named = await fixture.PatchAsync(new(null, new() { ["mlk-day"] = true }));
        Assert.False(named.Enabled);
        Assert.Equal(2, named.Choices.Count);
    }

    [Fact]
    public async Task Null_ForgetsAChoice_AndForgettingOneThatIsNotThereIsFine()
    {
        var fixture = NewFixture();
        await fixture.PatchAsync(new(null, new() { ["halloween"] = false, ["mlk-day"] = true }));

        var answer = await fixture.PatchAsync(new(null, new() { ["halloween"] = null, ["never-set"] = null }));

        Assert.Equal(new Dictionary<string, bool> { ["mlk-day"] = true }, answer.Choices);
    }

    [Fact]
    public async Task AnIdTheBrowserHasNoLookFor_IsKept()
    {
        var answer = await NewFixture().PatchAsync(new(null, new() { ["a-holiday-from-next-year"] = true, ["day-2"] = false }));

        Assert.Equal(2, answer.Choices.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Halloween")]
    [InlineData("-halloween")]
    [InlineData("halloween-")]
    [InlineData("hallo--ween")]
    [InlineData("hallo ween")]
    [InlineData("hallo_ween")]
    [InlineData("halloween\n")]
    public async Task ABadId_IsRefused_AndNothingIsWritten(string id)
    {
        var fixture = NewFixture();

        var answer = await fixture.Controller.PatchHolidays(new(null, new() { ["fine"] = true, [id] = true }), default);

        Assert.IsType<BadRequestObjectResult>(answer.Result);
        Assert.Empty(fixture.Db.SiteSettings);
    }

    [Fact]
    public async Task AnIdOf64_IsKept_AndOneOf65_IsRefused()
    {
        var fixture = NewFixture();

        var kept = await fixture.PatchAsync(new(null, new() { [new string('a', 64)] = true }));
        Assert.Single(kept.Choices);

        var answer = await fixture.Controller.PatchHolidays(new(null, new() { [new string('b', 65)] = true }), default);
        Assert.IsType<BadRequestObjectResult>(answer.Result);
        Assert.Equal(kept.Choices, (await fixture.Controller.GetHolidays(default)).Value!.Choices);
    }

    [Fact]
    public async Task A65thChoice_IsRefused_AndNothingIsWritten_ButForgettingOneInTheSameCallMakesRoom()
    {
        var fixture = NewFixture();
        var sixtyFour = Enumerable.Range(0, 64).ToDictionary(i => $"day-{i}", _ => (bool?)true);
        await fixture.PatchAsync(new(null, sixtyFour));
        var stored = fixture.Db.SiteSettings.Single().Value;

        var refused = await fixture.Controller.PatchHolidays(new(false, new() { ["one-more"] = true }), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal(stored, fixture.Db.SiteSettings.AsNoTracking().Single().Value);

        var swapped = await fixture.PatchAsync(new(null, new() { ["one-more"] = true, ["day-0"] = null }));
        Assert.Equal(64, swapped.Choices.Count);
    }

    [Fact]
    public async Task WithTheWallUp_AnAdminMayWrite()
    {
        var fixture = NewFixture(true, new StubCallerIdentity { Person = APerson(PersonRole.Admin) });

        Assert.False((await fixture.PatchAsync(new(false))).Enabled);
    }

    [Fact]
    public async Task WithTheWallUp_APersonWhoIsNotAnAdmin_AndNobodyAtAll_AreRefused_AndNothingIsWritten()
    {
        await AssertRefused(NewFixture(true, new StubCallerIdentity { Person = APerson(PersonRole.User) }));
        await AssertRefused(NewFixture(true));
    }

    [Fact]
    public async Task WithTheWallDown_ThePersonAtTheMachineMayWrite()
    {
        Assert.False((await NewFixture().PatchAsync(new(false))).Enabled);
    }

    [Fact]
    public async Task WithTheWallDown_AKeyOrARunner_IsRefused_AndNothingIsWritten()
    {
        await AssertRefused(NewFixture(false, new StubCallerIdentity { ApiKey = AKey() }));
        await AssertRefused(NewFixture(false, new StubCallerIdentity { Local = new Actor(ActorKind.Key, Guid.NewGuid(), "runner") }));
    }

    private static async Task AssertRefused(Fixture fixture)
    {
        var answer = await fixture.Controller.PatchHolidays(new(false, new() { ["halloween"] = false }), default);

        var refusal = Assert.IsType<ObjectResult>(answer.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refusal.StatusCode);
        Assert.Equal("choosing holidays is an admin's to do", refusal.Value);
        Assert.Empty(fixture.Db.SiteSettings);
    }

    private static EfPerson APerson(PersonRole role) =>
        new() { Id = Guid.NewGuid(), Name = "Nathan", Role = role, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

    private static EfApiKey AKey() =>
        new() { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = DateTime.UtcNow };

    private static Fixture NewFixture(string? stored) => NewFixture(false, null, stored);

    private static Fixture NewFixture(bool authEnabled = false, ICallerIdentity? caller = null, string? stored = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new AppDbContext(options);
        if (stored is not null) db.SiteSettings.Add(new EfSiteSetting { Key = SiteSettingKeys.Holidays, Value = stored });
        db.SaveChanges();

        // A clock that never advances, so a read that sees a write saw it by the controller's own Invalidate.
        var settings = new SiteSettingsService(
            new Factory(options), new FakeTimeProvider(), new SecretProtector(new SecretCipher(null, null)), NullLogger<SiteSettingsService>.Instance);
        var controller = new HolidaysController(db, settings, Options.Create(new AuthOptions { Enabled = authEnabled }), caller ?? new StubCallerIdentity());
        return new Fixture(controller, db);
    }

    private sealed record Fixture(HolidaysController Controller, AppDbContext Db)
    {
        public async Task<HolidaySettings> PatchAsync(HolidaysPatchRequest request)
        {
            var answer = await Controller.PatchHolidays(request, default);
            return answer.Value ?? throw new Xunit.Sdk.XunitException($"the PATCH was refused: {answer.Result}");
        }
    }

    private sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken ct = default) => Task.FromResult(new AppDbContext(options));
    }
}
