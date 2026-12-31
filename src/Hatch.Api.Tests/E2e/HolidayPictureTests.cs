using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// Pictures of the board and the API docs on the first seven days, at the desktop and the phone.
/// </summary>
public class HolidayPictureTests : HolidayLooksCases
{
    public HolidayPictureTests(ITestOutputHelper output) : base(output) { }

    // One case a scheme: both in one took over a minute alone, and ran past the budget beside three others.
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheBoardAndTheApiDocs_AtTheDesktop_InLight() => DesktopPicturesAsync("HolidayPicturesDesktopLight", ColorScheme.Light);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheBoardAndTheApiDocs_AtTheDesktop_InDark() => DesktopPicturesAsync("HolidayPicturesDesktopDark", ColorScheme.Dark);

    private Task DesktopPicturesAsync(string name, ColorScheme scheme) => RunAsync(name, async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", holidays: false);
        var docs = File.Exists(E2eHarness.ChromeBundle());
        var theme = scheme.ToString().ToLowerInvariant();
        await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));

        foreach (var (id, _) in Days)
        {
            await harness.GoToAsync(deadline, $"/?holiday={id}");
            await PictureBoardAsync(harness, deadline, id, $"board-desktop-{theme}-{id}");

            if (!docs) continue;
            await harness.GoToAsync(deadline, $"{Swagger}?holiday={id}");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".swagger-ui .opblock-tag");
            await WaitForLookAsync(harness, deadline, id);
            output.WriteLine(await harness.ScreenshotAsync(deadline, $"api-docs-{theme}-{id}"));
        }
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheBoard_AtThePhone() => RunAsync("HolidayPicturesPhone", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", holidays: false);

        foreach (var (id, _) in Days)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await PictureBoardAsync(harness, deadline, id, $"board-phone-{scheme.ToString().ToLowerInvariant()}-{id}");
            }
        }
    }, DeviceProfile.IPhone14Pro);
}
