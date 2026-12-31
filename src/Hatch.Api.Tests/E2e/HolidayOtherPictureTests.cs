using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// Pictures of HA-4046's three, July 4, Halloween and Thanksgiving, and of the quiet looks.
/// </summary>
public class HolidayOtherPictureTests : HolidayLooksCases
{
    public HolidayOtherPictureTests(ITestOutputHelper output) : base(output) { }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfJuly4Halloween_AndThanksgiving_AtTheDesktop() => RunAsync("HolidayOtherDesktop", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", holidays: false);
        var docs = File.Exists(E2eHarness.ChromeBundle());

        foreach (var (id, _) in OtherDays)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                var theme = scheme.ToString().ToLowerInvariant();
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await PictureBoardAsync(harness, deadline, id, $"board-desktop-{theme}-{id}");

                if (!docs) continue;
                await harness.GoToAsync(deadline, $"{Swagger}?holiday={id}");
                await harness.WaitForTopBarAsync(deadline);
                await harness.WaitForVisibleAsync(deadline, ".swagger-ui .opblock-tag");
                await WaitForLookAsync(harness, deadline, id);
                output.WriteLine(await harness.ScreenshotAsync(deadline, $"api-docs-{theme}-{id}"));
            }
        }
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfJuly4Halloween_AndThanksgiving_AtThePhone() => RunAsync("HolidayOtherPhone", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", holidays: false);

        foreach (var (id, _) in OtherDays)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await PictureBoardAsync(harness, deadline, id, $"board-phone-{scheme.ToString().ToLowerInvariant()}-{id}");
            }
        }
    }, DeviceProfile.IPhone14Pro);

    /// <summary>The bar's egg alone at four times its size, with a margin for what stands past its box: Thanksgiving's fan.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheEggs_OfJuly4Halloween_AndThanksgiving_AtFourTimes() => RunAsync("HolidayOtherEggs", async (harness, deadline, baseUrl) =>
    {
        await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true, deviceScaleFactor: 4, timezoneId: "UTC", holidays: false);

        foreach (var (id, _) in OtherDays)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await harness.WaitForTopBarAsync(deadline);
                await WaitForLookAsync(harness, deadline, id);
                await WaitForCostumeAsync(harness, deadline);
                var box = await deadline.BoundAsync("finding the egg", () => harness.Page!.Locator(BarEgg).BoundingBoxAsync());
                var path = Path.Combine(
                    Path.GetDirectoryName(await harness.ScreenshotAsync(deadline, $"page-{scheme}-{id}"))!,
                    $"egg-{scheme.ToString().ToLowerInvariant()}-{id}.png");
                await deadline.BoundAsync("taking the egg", () => harness.Page!.ScreenshotAsync(new()
                {
                    Path = path,
                    Clip = new() { X = box!.X - 14, Y = box.Y - 12, Width = box.Width + 28, Height = box.Height + 20 },
                }));
                output.WriteLine(path);
            }
        }
    });

    /// <summary>The three column-head icons of each day at four times their size, on the head's own ground.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheIcons_OfJuly4Halloween_AndThanksgiving_AtFourTimes() => RunAsync("HolidayOtherIcons", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true, deviceScaleFactor: 4, timezoneId: "UTC", holidays: false);

        foreach (var (id, _) in OtherDays)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await WaitForBoardAsync(harness, deadline);
                await WaitForLookAsync(harness, deadline, id);
                var icons = harness.Page!.Locator(".hatch-board .hatch-column-head .hatch-flow-icon");
                Assert.Equal(3, await deadline.BoundAsync("counting the icons", () => icons.CountAsync()));
                var folder = Path.GetDirectoryName(await harness.ScreenshotAsync(deadline, $"page-{scheme}-{id}"))!;

                for (var i = 0; i < 3; i++)
                {
                    var box = await deadline.BoundAsync("finding an icon", () => icons.Nth(i).BoundingBoxAsync());
                    var path = Path.Combine(folder, $"icon-{scheme.ToString().ToLowerInvariant()}-{id}-{i + 1}.png");
                    await deadline.BoundAsync("taking the icon", () => harness.Page!.ScreenshotAsync(new()
                    {
                        Path = path,
                        Clip = new() { X = box!.X - 4, Y = box.Y - 4, Width = box.Width + 8, Height = box.Height + 8 },
                    }));
                    output.WriteLine(path);
                }
            }
        }
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheQuietLooks_AtTheDesktop() => RunAsync("HolidayQuietDesktop", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", holidays: false);
        await PictureQuietBoardsAsync(harness, deadline, "desktop");
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheQuietLooks_AtThePhone() => RunAsync("HolidayQuietPhone", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", holidays: false);
        await PictureQuietBoardsAsync(harness, deadline, "phone");
    }, DeviceProfile.IPhone14Pro);

    /// <summary>The bar's egg and emblem alone, at four times their size. The emblem stands past the egg's box, so
    /// the picture takes a margin round it.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Pictures_OfTheQuietEggs_AtFourTimes() => RunAsync("HolidayQuietEggs", async (harness, deadline, baseUrl) =>
    {
        await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true, deviceScaleFactor: 4, timezoneId: "UTC", holidays: false);

        foreach (var (id, _) in QuietDays)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await harness.WaitForTopBarAsync(deadline);
                await WaitForLookAsync(harness, deadline, id);
                await WaitForCostumeAsync(harness, deadline);
                var box = await deadline.BoundAsync("finding the egg", () => harness.Page!.Locator(BarEgg).BoundingBoxAsync());
                var path = Path.Combine(
                    Path.GetDirectoryName(await harness.ScreenshotAsync(deadline, $"page-{scheme}-{id}"))!,
                    $"egg-{scheme.ToString().ToLowerInvariant()}-{id}.png");
                await deadline.BoundAsync("taking the egg", () => harness.Page!.ScreenshotAsync(new()
                {
                    Path = path,
                    Clip = new() { X = box!.X - 6, Y = box.Y - 4, Width = box.Width + 12, Height = box.Height + 8 },
                }));
                output.WriteLine(path);
            }
        }
    });

    private static async Task PictureQuietBoardsAsync(E2eHarness harness, Deadline deadline, string size)
    {
        foreach (var (id, _) in QuietDays)
        {
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.GoToAsync(deadline, $"/?holiday={id}");
                await PictureBoardAsync(harness, deadline, id, $"board-{size}-{scheme.ToString().ToLowerInvariant()}-{id}");
            }
        }
    }
}
