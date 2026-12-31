using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// What each look draws: the texture and the picture on the board and the API docs, the texture alone on a phone,
/// the turkey's feathers clear of every control, and neither part under forced colours.
/// </summary>
public class HolidayOrnamentTests : HolidayOrnamentCases
{
    public HolidayOrnamentTests(ITestOutputHelper output) : base(output) { }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EachLook_ShowsItsTextureAndPicture_AtTheDesktop() => DesktopAsync("HolidayOrnamentDesktop", Looks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task July4Halloween_AndThanksgiving_ShowTheirTextureAndPicture_AtTheDesktop() => DesktopAsync("HolidayOrnamentDesktopOther", OtherLooks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheApiDocs_ShowTheTextureAndThePicture()
    {
        Skip.IfNot(File.Exists(E2eHarness.ChromeBundle()), $"{E2eHarness.ChromeBundle()} is missing: build it first (`make test-e2e`, or `npm run build -w apps/chrome` in src/Hatch.Web)");

        await RunAsync("HolidayOrnamentSwagger", async (harness, deadline, baseUrl) =>
        {
            await harness.OpenAsync(deadline, baseUrl, Swagger, reducedMotion: true);
            await harness.SetViewportAsync(deadline, 1440, 800);

            foreach (var (id, scheme) in LooksAndSchemes(Looks))
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"{Swagger}?holiday={id}");
                await harness.WaitForTopBarAsync(deadline);
                await harness.WaitForVisibleAsync(deadline, ".swagger-ui .opblock-tag");
                await AssertDressedAsync(harness, deadline, id, $"API docs, {id}, {scheme}");
                Assert.Empty(await CoveredAsync(harness, deadline));
                await PictureAsync(harness, deadline, $"api-docs-{Theme(scheme)}-{id}");
            }

            await AssertMenusOpenOverThePageAsync(harness, deadline, "API docs");
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APhone_DrawsTheTexture_AndNoPicture() => PhoneAsync("HolidayOrnamentPhone", Looks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APhone_DrawsTheTexture_AndNoPicture_OnJuly4Halloween_AndThanksgiving() => PhoneAsync("HolidayOrnamentPhoneOther", OtherLooks);

    /// <summary>The fan stands past the egg's box. It must stand clear of the control beside the egg, and stay on the page.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheTurkeysFeathers_TouchNoControl_AtTheDesktopAndThePhone() => RunAsync("HolidayTurkeyReach", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);

        foreach (var width in new[] { 1280, 393 })
        {
            await harness.SetViewportAsync(deadline, width, 800);
            await GoToBoardAsync(harness, deadline, "/?holiday=thanksgiving", "thanksgiving");
            await SettleAsync(harness, deadline);
            var reach = await ReadAsync<EggReach>(harness, deadline, "reading the egg's reach", EggReachScript);
            output.WriteLine($"{width}px: {reach.Shapes} shapes from {reach.Left} to {reach.Right}; touching {string.Join(", ", reach.Touching)}");
            Assert.True(reach.Shapes > 8, $"at {width}px: the turkey drew {reach.Shapes} shapes");
            Assert.True(reach.Left >= 0, $"at {width}px: the fan is cut off at the page's left edge ({reach.Left})");
            Assert.Empty(reach.Touching);
        }
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ForcedColours_DrawNeitherPart() => RunAsync("HolidayOrnamentForced", async (harness, deadline, baseUrl) =>
    {
        await harness.OpenAsync(deadline, baseUrl, "/?holiday=christmas-day", reducedMotion: true);
        await GoToBoardAsync(harness, deadline, "/?holiday=christmas-day", "christmas-day");
        Assert.True((await ReadOrnamentAsync(harness, deadline)).Layer);

        // Turned on with the page open, then across a load.
        await deadline.BoundAsync("forcing colours", () => harness.Page!.EmulateMediaAsync(new() { ForcedColors = ForcedColors.Active }));
        for (var load = 0; load < 2; load++)
        {
            await harness.WaitForFunctionAsync(deadline, "waiting for the ornament to go",
                "() => !document.querySelector('.hatch-topbar__ornament, .hatch-topbar__room')");
            await GoToBoardAsync(harness, deadline, "/?holiday=christmas-day", null);
        }
    });
}
