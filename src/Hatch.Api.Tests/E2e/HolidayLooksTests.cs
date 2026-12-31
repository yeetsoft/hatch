using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4037's holiday looks on the real pages: which colours each day moves and which it leaves, the change at local
/// midnight, <c>?holiday=</c>, the pages that wear none, the API docs and the sign-in page, and what the
/// installation chose.
///
/// <para>HA-4041's share is here too: the tab icon in costume, and the status bar in the look's colour.</para>
///
/// <para>The public demo is a separate build this host does not serve; <c>holidayWiring.test.ts</c> holds its
/// hold-off.</para>
/// </summary>
public class HolidayLooksTests : HolidayLooksCases
{
    public HolidayLooksTests(ITestOutputHelper output) : base(output) { }

    private const string Seed = "hx1-M2aZzDNm";
    private const string HouseIcon = "/favicon.svg";
    private const string CostumedIcon = "data:image/svg+xml,";

    private static readonly string[] BarTokens = ["--chrome", "--chrome-end", "--chrome-glow"];
    private static readonly string[] PaperTokens = ["--bg", "--card", "--ink", "--muted", "--line", "--line-strong"];
    private static readonly string[] MeaningTokens = ["--primary", "--danger", "--success", "--warn"];

    /// <summary>The theme choice as <c>&lt;html data-theme&gt;</c> carries it (null is Auto), and the system's own preference.</summary>
    private static readonly (string? Theme, ColorScheme Scheme, bool Dark)[] Modes =
    [
        ("light", ColorScheme.Dark, false),
        ("dark", ColorScheme.Light, true),
        (null, ColorScheme.Light, false),
        (null, ColorScheme.Dark, true),
    ];

    /// <summary>
    /// Sets the theme, then reads the named tokens and a gradient button's paint, once as the page stands and once
    /// with <c>data-holiday</c> taken off, which is all the stylesheet keys on. The attribute is put back.
    /// </summary>
    private const string ReadScript = """
        ([theme, names]) => {
          const root = document.documentElement;
          if (theme) root.setAttribute('data-theme', theme);
          else root.removeAttribute('data-theme');
          const probe = document.createElement('button');
          probe.className = 'hatch-gradient-fill';
          document.body.appendChild(probe);
          const read = () => {
            const style = getComputedStyle(root);
            const values = Object.fromEntries(names.map((name) => [name, style.getPropertyValue(name).trim()]));
            const paint = getComputedStyle(probe);
            values.gradient = paint.backgroundImage + ' ' + paint.color;
            return values;
          };
          const id = root.getAttribute('data-holiday');
          const on = read();
          root.removeAttribute('data-holiday');
          const off = read();
          if (id) root.setAttribute('data-holiday', id);
          probe.remove();
          return { on, off };
        }
        """;

    /// <summary>The colour the status bar takes: the first theme-color meta whose media matches, as a browser picks it.</summary>
    private const string ThemeColorScript = """
        () => [...document.querySelectorAll('meta[name="theme-color"]')]
          .find((meta) => !meta.media || matchMedia(meta.media).matches)?.content ?? null
        """;

    private const string IconsScript = """
        () => [...document.querySelectorAll('link[rel~="icon"]')].map((link) => link.getAttribute('href'))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EachDay_PaintsTheBarAndThePaper_AndMovesNoColourWithAMeaning() => RunAsync("HolidayDays", async (harness, deadline, baseUrl) =>
    {
        var css = await StylesheetAsync(deadline);
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[0].Noon));

        foreach (var (id, noon) in DressedDays)
        {
            await deadline.BoundAsync($"moving the clock to {id}", () => harness.Page!.Context.Clock.SetFixedTimeAsync(noon));
            await ReloadAsync(harness, deadline);
            await WaitForLookAsync(harness, deadline, id);
            await WaitForCostumeAsync(harness, deadline);

            foreach (var (theme, scheme, dark) in Modes)
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                var (on, off) = await ReadAsync(harness, deadline, theme, [.. BarTokens, .. PaperTokens, .. MeaningTokens]);
                var mode = $"{id}, theme {theme ?? "auto"}, system {scheme}";

                var bar = Block(css, dark ? $":root[data-theme='dark'][data-holiday='{id}']" : $":root[data-holiday='{id}']");
                var paper = Block(css, dark ? $":root:where([data-holiday='{id}'])[data-theme='dark']" : $":root:where([data-holiday='{id}'])");
                foreach (var name in BarTokens) Assert.True(Colour(bar[name]) == Colour(on[name]), $"{mode}: {name} is {on[name]}, not {bar[name]}");
                foreach (var name in PaperTokens) Assert.True(Colour(paper[name]) == Colour(on[name]), $"{mode}: {name} is {on[name]}, not {paper[name]}");
                foreach (var name in MeaningTokens) Assert.True(off[name] == on[name], $"{mode}: {name} moved from {off[name]} to {on[name]}");
                Assert.True(off["gradient"] == on["gradient"], $"{mode}: the gradient button moved from {off["gradient"]} to {on["gradient"]}");
                Assert.NotEqual(Colour(off["--chrome"]), Colour(on["--chrome"]));
            }
        }

        // A person's own palette keeps its paper and accents under a look; the bar is the day's.
        await harness.EvaluateAsync<bool>(deadline, "storing a palette", "(seed) => { localStorage.setItem('hatch.palette', seed); return true; }", Seed);
        await deadline.BoundAsync("moving the clock to new-years-day", () => harness.Page!.Context.Clock.SetFixedTimeAsync(Days.Single(day => day.Id == "new-years-day").Noon));
        await ReloadAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "new-years-day");
        await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        var (withSeed, seedAlone) = await ReadAsync(harness, deadline, "light", [.. BarTokens, .. PaperTokens, .. MeaningTokens]);
        foreach (var name in PaperTokens.Concat(MeaningTokens)) Assert.True(seedAlone[name] == withSeed[name], $"{name} moved from the palette's {seedAlone[name]} to {withSeed[name]}");
        Assert.Equal(Colour(Block(css, ":root[data-holiday='new-years-day']")["--chrome"]), Colour(withSeed["--chrome"]));
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EachDay_DressesTheTabIcon_AndPaintsTheStatusBarTheChrome() => RunAsync("HolidayTab", async (harness, deadline, baseUrl) =>
    {
        var css = await StylesheetAsync(deadline);
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[0].Noon));
        var icons = new List<string>();

        foreach (var (id, noon) in DressedDays)
        {
            await deadline.BoundAsync($"moving the clock to {id}", () => harness.Page!.Context.Clock.SetFixedTimeAsync(noon));
            var light = Block(css, $":root[data-holiday='{id}']")["--chrome"];
            var dark = Block(css, $":root[data-theme='dark'][data-holiday='{id}']")["--chrome"];

            // Auto, and the system flips under the open page.
            await ChooseThemeAsync(harness, deadline, "auto", ColorScheme.Light);
            await WaitForLookAsync(harness, deadline, id);
            await WaitForThemeColorAsync(harness, deadline, light);
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await WaitForThemeColorAsync(harness, deadline, dark);
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await WaitForThemeColorAsync(harness, deadline, light);

            // A chosen theme holds against the system's.
            await ChooseThemeAsync(harness, deadline, "light", ColorScheme.Dark);
            await WaitForThemeColorAsync(harness, deadline, light);
            await ChooseThemeAsync(harness, deadline, "dark", ColorScheme.Light);
            await WaitForThemeColorAsync(harness, deadline, dark);

            var href = Assert.Single(await IconsAsync(harness, deadline));
            Assert.StartsWith(CostumedIcon, href);
            var svg = Uri.UnescapeDataString(href[CostumedIcon.Length..]);
            Assert.DoesNotContain("var(", svg);
            Assert.DoesNotContain("stop-color:;", svg);
            Assert.DoesNotContain("fill:;", svg);
            Assert.DoesNotContain("stroke:;", svg);
            Assert.True(await harness.EvaluateAsync<bool>(deadline, "decoding the icon",
                "async (src) => { const image = new Image(); image.src = src; await image.decode(); return true; }", href), $"{id}: the icon does not decode");
            icons.Add(href);
        }

        Assert.Equal(DressedDays.Length, icons.Distinct().Count());

        // The icons at a tab's two sizes and at four times the smaller, on a light tab strip and a dark one. The picture is for a person.
        var rows = string.Concat(new[] { "#ffffff", "#202124" }.Select(ground =>
            $"<div style=\"display:flex;gap:24px;align-items:center;padding:16px;background:{ground}\">"
            + string.Concat(icons.Select(src => $"<img width=\"16\" height=\"16\" src=\"{src}\"><img width=\"32\" height=\"32\" src=\"{src}\"><img width=\"64\" height=\"64\" src=\"{src}\">"))
            + "</div>"));
        await harness.SetViewportAsync(deadline, 1500, 220);
        await deadline.BoundAsync("laying the icons out", () => harness.Page!.SetContentAsync($"<body style=\"margin:0\">{rows}</body>"));
        output.WriteLine(await harness.ScreenshotAsync(deadline, "tab-icons"));
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLastMidnight_PutsBackTheIcon_AndThePalettesStatusBar() => RunAsync("HolidayTabAfter", async (harness, deadline, baseUrl) =>
    {
        var css = await StylesheetAsync(deadline);
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.InstallAsync(new() { TimeDate = Utc(2027, 1, 1, 23, 59) }));
        await harness.EvaluateAsync<bool>(deadline, "storing a palette", "(seed) => { localStorage.setItem('hatch.palette', seed); return true; }", Seed);
        await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await ReloadAsync(harness, deadline);
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "new-years-day");
        var look = Block(css, ":root[data-holiday='new-years-day']")["--chrome"];
        await WaitForThemeColorAsync(harness, deadline, look);
        Assert.StartsWith(CostumedIcon, Assert.Single(await IconsAsync(harness, deadline)));

        await deadline.BoundAsync("passing midnight", () => harness.Page!.Clock.FastForwardAsync(2 * 60 * 1000));
        await WaitForLookAsync(harness, deadline, null);

        Assert.Equal(HouseIcon, Assert.Single(await IconsAsync(harness, deadline)));
        var palette = await harness.EvaluateAsync<string>(deadline, "reading --chrome",
            "() => getComputedStyle(document.documentElement).getPropertyValue('--chrome').trim()");
        Assert.NotEqual(Colour(look), Colour(palette));
        await WaitForThemeColorAsync(harness, deadline, palette);
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Midnight_ChangesTheLookAndTheEgg_WithNoReload() => RunAsync("HolidayMidnight", async (harness, deadline, baseUrl) =>
    {
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.InstallAsync(new() { TimeDate = Utc(2026, 12, 24, 23, 59) }));
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "christmas-eve");
        var before = await EggAsync(harness, deadline);
        await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__stayed = true; return true; }");

        await deadline.BoundAsync("passing midnight", () => harness.Page!.Clock.FastForwardAsync(2 * 60 * 1000));

        await WaitForLookAsync(harness, deadline, "christmas-day");
        Assert.True(await harness.EvaluateAsync<bool>(deadline, "reading the mark", "() => window.__stayed === true"), "the page reloaded");
        Assert.NotEqual(before, await EggAsync(harness, deadline));
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ALink_TriesALookWithTheSwitchOff_AndAnUnknownIdSetsNothing() => RunAsync("HolidayLink", async (harness, deadline, baseUrl) =>
    {
        await OpenAsync(harness, deadline, baseUrl, "/?holiday=nonsense", context => context.Clock.SetFixedTimeAsync(OrdinaryDay), holidays: false);
        await WaitForBoardAsync(harness, deadline);
        Assert.Null(await LookAsync(harness, deadline));
        Assert.DoesNotContain("holiday", harness.Page!.Url);

        await harness.GoToAsync(deadline, "/docs?holiday=new-years-eve");
        await harness.WaitForTopBarAsync(deadline);
        await WaitForLookAsync(harness, deadline, "new-years-eve");
        Assert.DoesNotContain("holiday", harness.Page!.Url);
        Assert.Equal("off", await harness.EvaluateAsync<string?>(deadline, "reading the switch", "() => localStorage.getItem('hatch.holidays')"));

        // Kept on the walk to another page, and by a fresh load in the same tab.
        await harness.ClickAsync(deadline, E2eHarness.BrandSelector);
        await WaitForBoardAsync(harness, deadline);
        Assert.Equal("new-years-eve", await LookAsync(harness, deadline));
        await ReloadAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "new-years-eve");
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ForcedColours_TheTuner_AndThePrintPage_WearNone() => RunAsync("HolidayHoldOffs", async (harness, deadline, baseUrl) =>
    {
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[1].Noon));
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "christmas-day");
        var page = harness.Page!;

        // The configurator previews the palette alone, and the look comes back when it closes.
        await harness.ClickAsync(deadline, E2eHarness.GearSelector);
        await harness.ClickAsync(deadline, ".hatch-theme-picker__button--text");
        await harness.WaitForVisibleAsync(deadline, "[role=dialog]");
        await WaitForLookAsync(harness, deadline, null);
        await harness.PressKeyAsync(deadline, "Escape");
        await WaitForLookAsync(harness, deadline, "christmas-day");

        // Forced colours, turned on with the page open and then across a load.
        await deadline.BoundAsync("forcing colours", () => page.EmulateMediaAsync(new() { ForcedColors = ForcedColors.Active }));
        await WaitForLookAsync(harness, deadline, null);
        Assert.Equal(0, await deadline.BoundAsync("counting costumes", () => page.Locator(CostumedEgg).CountAsync()));
        await ReloadAsync(harness, deadline);
        await WaitForBoardAsync(harness, deadline);
        Assert.Null(await LookAsync(harness, deadline));
        await deadline.BoundAsync("releasing colours", () => page.EmulateMediaAsync(new() { ForcedColors = ForcedColors.None }));
        await WaitForLookAsync(harness, deadline, "christmas-day");

        await harness.GoToAsync(deadline, "/flow/print");
        await harness.WaitForVisibleAsync(deadline, ".hatch-flow-print__message");
        Assert.Null(await LookAsync(harness, deadline));
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheApiDocs_WearTheLook_AndFollowMidnight()
    {
        Skip.IfNot(File.Exists(E2eHarness.ChromeBundle()), $"{E2eHarness.ChromeBundle()} is missing: build it first (`make test-e2e`, or `npm run build -w apps/chrome` in src/Hatch.Web)");

        await RunAsync("HolidaySwagger", async (harness, deadline, baseUrl) =>
        {
            // The docs page cannot ask which holidays the installation keeps, so it dresses from what this browser last
            // heard: the answer is seeded, as a visit to the board would have left it.
            await OpenAsync(harness, deadline, baseUrl, Swagger, async context =>
            {
                await context.AddInitScriptAsync(HeardScript(enabled: true));
                await context.Clock.InstallAsync(new() { TimeDate = Utc(2026, 12, 31, 23, 59) });
            });
            // Auto on a dark system, which Swagger UI also answers with a ground of its own: the look's paper wins.
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await ReloadAsync(harness, deadline);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".swagger-ui .opblock-tag");
            await WaitForLookAsync(harness, deadline, "new-years-eve");
            await WaitForCostumeAsync(harness, deadline);
            Assert.All(await IconsAsync(harness, deadline), href => Assert.DoesNotContain("data:image/svg", href));
            var paper = Block(await StylesheetAsync(deadline), ":root:where([data-holiday='new-years-eve'])[data-theme='dark']")["--bg"];
            var ground = await harness.EvaluateAsync<string>(deadline, "reading the page ground",
                "() => getComputedStyle(document.querySelector('.swagger-ui')).backgroundColor");
            Assert.Equal(Rgb(paper), ground);
            var before = await EggAsync(harness, deadline);
            Assert.Equal((1, 1, 1), await OrnamentAsync(harness, deadline));

            await deadline.BoundAsync("passing midnight", () => harness.Page!.Clock.FastForwardAsync(2 * 60 * 1000));
            await WaitForLookAsync(harness, deadline, "new-years-day");
            Assert.NotEqual(before, await EggAsync(harness, deadline));
            // New Year's Day has no texture, and the old one went with its box.
            Assert.Equal((1, 1, 0), await OrnamentAsync(harness, deadline));

            // The day after: the house bar and the house egg.
            await deadline.BoundAsync("passing the next midnight", () => harness.Page!.Clock.FastForwardAsync(24 * 60 * 60 * 1000));
            await WaitForLookAsync(harness, deadline, null);
            Assert.Equal(0, await deadline.BoundAsync("counting costumes", () => harness.Page!.Locator(CostumedEgg).CountAsync()));
            Assert.Equal((0, 0, 0), await OrnamentAsync(harness, deadline));
        });
    }

    /// <summary>
    /// HA-4042: what the installation chose reaches every browser on its next load. On December 24 a browser that
    /// cannot hear is plain; one that can is dressed; Christmas Eve switched off repaints plain once and is plain from
    /// the first frame after; looks off dresses no day; and a look tried in a tab still shows.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheInstallationsChoice_ReachesTheNextLoad() => RunAsync("HolidayChoice", async (harness, deadline, baseUrl) =>
    {
        var refused = 0;

        // A new browser that cannot reach the answer is plain: it has heard nothing.
        await OpenAsync(harness, deadline, baseUrl, "/", async context =>
        {
            await context.Clock.SetFixedTimeAsync(Days[0].Noon);
            await context.RouteAsync("**/api/holidays", route =>
            {
                Interlocked.Increment(ref refused);
                return route.AbortAsync();
            });
        });
        await WaitForBoardAsync(harness, deadline);
        await WaitForRefusalsAsync(harness, deadline, () => Volatile.Read(ref refused), 1);
        Assert.Null(await LookAsync(harness, deadline));
        Assert.Null(await HeardAsync(harness, deadline));

        // Unrouted and reloaded, it hears the answer and dresses.
        await deadline.BoundAsync("letting the answer through", () => harness.Page!.Context.UnrouteAsync("**/api/holidays"));
        await ReloadAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "christmas-eve");

        // Christmas Eve switched off: this load was dressed from what it knew, and repaints plain.
        await PatchHolidaysAsync(deadline, baseUrl, """{"choices":{"christmas-eve":false}}""");
        await ReloadAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, null);
        Assert.Contains("\"christmas-eve\":false", await HeardAsync(harness, deadline));

        // The load after is plain from the first frame, even where the answer cannot be reached: nothing sets the
        // attribute, which a watcher installed before the page's own scripts would see.
        await deadline.BoundAsync("watching the attribute", () => harness.Page!.Context.AddInitScriptAsync(WatchScript));
        await deadline.BoundAsync("cutting the answer off", () => harness.Page!.Context.RouteAsync("**/api/holidays", route =>
        {
            Interlocked.Increment(ref refused);
            return route.AbortAsync();
        }));
        var before = Volatile.Read(ref refused);
        await ReloadAsync(harness, deadline);
        await WaitForBoardAsync(harness, deadline);
        await WaitForRefusalsAsync(harness, deadline, () => Volatile.Read(ref refused), before + 1);
        Assert.Null(await LookAsync(harness, deadline));
        Assert.Equal("[]", await harness.EvaluateAsync<string>(deadline, "reading what the watcher saw",
            "() => JSON.stringify(window.__holidaySeen ?? ['no watcher'])"));

        // Looks off altogether, with Christmas Eve forgotten and an id nobody has a look for: still plain.
        await deadline.BoundAsync("letting the answer through", () => harness.Page!.Context.UnrouteAsync("**/api/holidays"));
        await PatchHolidaysAsync(deadline, baseUrl, """{"enabled":false,"choices":{"christmas-eve":null,"a-holiday-from-next-year":true}}""");
        await ReloadAsync(harness, deadline);
        await harness.WaitForFunctionAsync(deadline, "waiting for the stored answer",
            "() => { try { return JSON.parse(localStorage.getItem('hatch.holidays.kept')).enabled === false; } catch { return false; } }");
        await WaitForBoardAsync(harness, deadline);
        Assert.Null(await LookAsync(harness, deadline));

        // A look tried in a tab still shows.
        await harness.GoToAsync(deadline, "/?holiday=christmas-day");
        await WaitForLookAsync(harness, deadline, "christmas-day");
    });

    /// <summary>
    /// The sign-in page needs a walled host and the auth bundle. A build without the bundle takes no picture and
    /// still passes: the pipeline that runs these cases builds none, and it counts a skip as a failure.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheSignInPage_WearsTheLook_WhereItIsBuilt()
    {
        var bundle = Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api", "wwwroot", "apps", "auth", "index.html");
        if (!File.Exists(bundle))
        {
            output.WriteLine($"{bundle} is missing, so no sign-in picture: `npm run build -w apps/auth` in src/Hatch.Web");
            return;
        }

        await RunAsync("HolidaySignIn", async (harness, deadline, baseUrl) =>
        {
            await OpenAsync(harness, deadline, baseUrl, "/auth/", holidays: false);
            var css = await StylesheetAsync(deadline);
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            foreach (var (id, _) in Days)
            {
                await harness.GoToAsync(deadline, $"/auth/?holiday={id}");
                await WaitForLookAsync(harness, deadline, id);
                await harness.WaitForVisibleAsync(deadline, ".auth-shell");
                await deadline.BoundAsync("waiting for the page to settle", () => harness.Page!.WaitForLoadStateAsync(LoadState.NetworkIdle));
                Assert.DoesNotContain("holiday", harness.Page!.Url);
                Assert.StartsWith(CostumedIcon, Assert.Single(await IconsAsync(harness, deadline)));
                await WaitForThemeColorAsync(harness, deadline, Block(css, $":root[data-holiday='{id}']")["--chrome"]);
                output.WriteLine(await harness.ScreenshotAsync(deadline, $"sign-in-{id}"));
            }
        }, walled: true);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EachQuietDay_IsPlainUntilSwitchedOn_AndPaintsTheBarAlone() => RunAsync("HolidayQuietDays", async (harness, deadline, baseUrl) =>
    {
        const string IconScript = "() => document.querySelector('link[rel~=\"icon\"]')?.getAttribute('href') ?? ''";
        var css = await StylesheetAsync(deadline);
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(QuietDays[0].Noon));

        foreach (var (id, noon) in QuietDays)
        {
            await deadline.BoundAsync($"moving the clock to {id}", () => harness.Page!.Context.Clock.SetFixedTimeAsync(noon));
            await harness.EvaluateAsync<bool>(deadline, "keeping nothing", "() => { localStorage.removeItem('hatch.holidays.kept'); return true; }");
            await ReloadAsync(harness, deadline);
            await WaitForBoardAsync(harness, deadline);
            Assert.Null(await LookAsync(harness, deadline));
            Assert.Equal(0, await deadline.BoundAsync("counting costumes", () => harness.Page!.Locator(CostumedEgg).CountAsync()));
            var icon = await harness.EvaluateAsync<string>(deadline, "reading the tab icon", IconScript);
            Assert.Equal(HouseIcon, icon);

            await PatchHolidaysAsync(deadline, baseUrl, $$$"""{"choices":{"{{{id}}}":true}}""");
            await ReloadAsync(harness, deadline);
            await WaitForLookAsync(harness, deadline, id);
            await WaitForCostumeAsync(harness, deadline);
            Assert.Equal(icon, await harness.EvaluateAsync<string>(deadline, "reading the tab icon", IconScript));

            foreach (var (theme, scheme, dark) in Modes)
            {
                await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                var (on, off) = await ReadAsync(harness, deadline, theme, [.. BarTokens, .. PaperTokens, .. MeaningTokens]);
                var mode = $"{id}, theme {theme ?? "auto"}, system {scheme}";

                var bar = Block(css, dark ? $":root[data-theme='dark'][data-holiday='{id}']" : $":root[data-holiday='{id}']");
                foreach (var name in BarTokens) Assert.True(Colour(bar[name]) == Colour(on[name]), $"{mode}: {name} is {on[name]}, not {bar[name]}");
                foreach (var name in PaperTokens.Concat(MeaningTokens)) Assert.True(off[name] == on[name], $"{mode}: {name} moved from {off[name]} to {on[name]}");
                Assert.True(off["gradient"] == on["gradient"], $"{mode}: the gradient button moved from {off["gradient"]} to {on["gradient"]}");
                Assert.NotEqual(Colour(off["--chrome"]), Colour(on["--chrome"]));
            }
        }
    });

    /// <summary>What a browser last heard, as an init script leaves it: the answer an installation gives with no choice made.</summary>
    private static string HeardScript(bool enabled) =>
        $"try {{ localStorage.setItem('hatch.holidays.kept', '{{\"enabled\":{(enabled ? "true" : "false")},\"choices\":{{}}}}'); }} catch {{ }}";

    /// <summary>Records every value <c>data-holiday</c> takes on any element, from before the page's own scripts run.</summary>
    private const string WatchScript = """
        (() => {
          window.__holidaySeen = [];
          const note = () => {
            const value = document.documentElement?.getAttribute('data-holiday');
            if (value) window.__holidaySeen.push(value);
          };
          new MutationObserver(note).observe(document, { attributes: true, subtree: true, attributeFilter: ['data-holiday'] });
          document.addEventListener('DOMContentLoaded', note);
          note();
        })();
        """;

    private static Task<string?> HeardAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string?>(deadline, "reading what was last heard", "() => localStorage.getItem('hatch.holidays.kept')");

    private static Task WaitForRefusalsAsync(E2eHarness harness, Deadline deadline, Func<int> count, int atLeast) =>
        deadline.BoundAsync("waiting for the answer to be refused", async () =>
        {
            while (count() < atLeast) await Task.Delay(50);
        });

    private static async Task PatchHolidaysAsync(Deadline deadline, string baseUrl, string body)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var response = await deadline.BoundAsync("choosing holidays", () => http.PatchAsync("/api/holidays", content));
        Assert.True(response.IsSuccessStatusCode, $"PATCH /api/holidays answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Stores the theme choice and loads the page under the system's preference, as a person who chose it would.</summary>
    private static async Task ChooseThemeAsync(E2eHarness harness, Deadline deadline, string choice, ColorScheme scheme)
    {
        await harness.EvaluateAsync<bool>(deadline, "storing the theme", "(choice) => { localStorage.setItem('hatch.theme', choice); return true; }", choice);
        await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
        await ReloadAsync(harness, deadline);
        await harness.WaitForTopBarAsync(deadline);
    }

    /// <summary>Waits for the status bar to be this colour, however long or short either side writes its hex.</summary>
    private static Task WaitForThemeColorAsync(E2eHarness harness, Deadline deadline, string expected) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for theme-color to be {expected}", $$"""
            (expected) => {
              const colour = ({{ThemeColorScript}})();
              const long = (hex) => hex?.toLowerCase().replace(/^#(.)(.)(.)$/, '#$1$1$2$2$3$3');
              return long(colour) === long(expected);
            }
            """, expected);

    private static async Task<List<string>> IconsAsync(E2eHarness harness, Deadline deadline) =>
        [.. (await harness.EvaluateAsync<JsonElement>(deadline, "reading the icon links", IconsScript)).EnumerateArray().Select(e => e.GetString()!)];

    /// <summary>How many of the ornament's layer, room and texture the bar holds.</summary>
    private static async Task<(int, int, int)> OrnamentAsync(E2eHarness harness, Deadline deadline)
    {
        var read = await harness.EvaluateAsync<int[]>(deadline, "counting the ornament",
            "() => ['ornament', 'room', 'texture'].map((part) => document.querySelectorAll(`header.hatch-topbar .hatch-topbar__${part}`).length)");
        return (read[0], read[1], read[2]);
    }

    private static Task<string> EggAsync(E2eHarness harness, Deadline deadline) =>
        // The gradient and clip ids count up per drawing, so they are left out of what is compared.
        harness.EvaluateOnAsync<string>(deadline, "reading the egg", BarEgg,
            "(svg) => [...svg.querySelectorAll('path, circle, rect')].map((n) => n.outerHTML.replace(/hatch-mark-[\\w-]+/g, '')).join('')");

    private static async Task<(Dictionary<string, string> On, Dictionary<string, string> Off)> ReadAsync(
        E2eHarness harness, Deadline deadline, string? theme, string[] names)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the tokens", ReadScript, new object?[] { theme, names });
        Dictionary<string, string> Values(string side) =>
            read.GetProperty(side).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        return (Values("on"), Values("off"));
    }

    private static Task<string> StylesheetAsync(Deadline deadline) =>
        deadline.BoundAsync("reading holiday.css", () => File.ReadAllTextAsync(Path.Combine(
            MinimalDatabases.RepositoryRoot(), "src", "Hatch.Web", "packages", "ui", "src", "theme", "holiday", "holiday.css")));

    /// <summary>The custom properties of the one rule with this selector.</summary>
    private static Dictionary<string, string> Block(string css, string selector)
    {
        var match = Regex.Match(css, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        Assert.True(match.Success, $"holiday.css has no rule {selector}");
        return Regex.Matches(match.Groups[1].Value, @"(--[\w-]+):\s*([^;]+);")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());
    }

    /// <summary>A hex colour as six lower-case digits: the build's minifier writes <c>#ffffff</c> as <c>#fff</c>.</summary>
    private static string Colour(string value)
    {
        var hex = value.Trim().ToLowerInvariant();
        return hex.Length == 4 && hex[0] == '#' ? $"#{hex[1]}{hex[1]}{hex[2]}{hex[2]}{hex[3]}{hex[3]}" : hex;
    }

    /// <summary>A six-digit hex colour as the browser reports a computed colour.</summary>
    private static string Rgb(string hex)
    {
        var value = Convert.ToInt32(Colour(hex)[1..], 16);
        return $"rgb({value >> 16}, {(value >> 8) & 255}, {value & 255})";
    }
}
