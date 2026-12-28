using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4037's holiday looks on the real pages: which colours each day moves and which it leaves, the change at
/// local midnight, <c>?holiday=</c>, the pages that wear none, and that the bar keeps its controls. HA-4039's flow icons
/// stand on three column heads each full day, and the heads keep their height and their words. The days are
/// set on the browser's clock, in UTC. The pictures are for a person to look at.
///
/// <para>HA-4041's share is here too: the tab icon in costume, and the status bar in the look's colour.</para>
///
/// <para>The public demo is a separate build this host does not serve; <c>holidayWiring.test.ts</c> holds its
/// hold-off.</para>
/// </summary>
public class HolidayLooksTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Swagger = "/swagger/index.html";
    private const string BarEgg = "header.hatch-topbar svg.hatch-mark--bar";

    /// <summary>Only a costume clips to the egg: the house mark has no clip path.</summary>
    private const string CostumedEgg = BarEgg + " clipPath";

    private const string Seed = "hx1-M2aZzDNm";
    private const string HouseIcon = "/favicon.svg";
    private const string CostumedIcon = "data:image/svg+xml,";

    private static readonly (string Id, DateTime Noon)[] Days =
    [
        ("christmas-eve", Utc(2026, 12, 24, 12, 0)),
        ("christmas-day", Utc(2026, 12, 25, 12, 0)),
        ("new-years-eve", Utc(2026, 12, 31, 12, 0)),
        ("new-years-day", Utc(2027, 1, 1, 12, 0)),
        ("valentines-day", Utc(2027, 2, 14, 12, 0)),
        ("st-patricks-day", Utc(2027, 3, 17, 12, 0)),
        ("easter", Utc(2027, 3, 28, 12, 0)),
    ];

    /// <summary>HA-4046's three celebrations, each as dressed as Christmas: July 4, Halloween and the fourth Thursday of November.</summary>
    private static readonly (string Id, DateTime Noon)[] OtherDays =
    [
        ("independence-day", Utc(2027, 7, 4, 12, 0)),
        ("halloween", Utc(2027, 10, 31, 12, 0)),
        ("thanksgiving", Utc(2026, 11, 26, 12, 0)),
    ];

    /// <summary>Every day whose look is a costume, an ornament and three icons.</summary>
    private static readonly (string Id, DateTime Noon)[] DressedDays = [.. Days, .. OtherDays];

    /// <summary>The observances' days, whose quiet looks are off until switched on.</summary>
    private static readonly (string Id, DateTime Noon)[] QuietDays =
    [
        ("mlk-day", Utc(2027, 1, 18, 12, 0)),
        ("presidents-day", Utc(2027, 2, 15, 12, 0)),
        ("memorial-day", Utc(2027, 5, 31, 12, 0)),
        ("juneteenth", Utc(2027, 6, 19, 12, 0)),
        ("labor-day", Utc(2027, 9, 6, 12, 0)),
        ("second-monday-of-october", Utc(2027, 10, 11, 12, 0)),
        ("veterans-day", Utc(2027, 11, 11, 12, 0)),
    ];

    /// <summary>After Thanksgiving, so the next day named is Christmas Eve.</summary>
    private static readonly DateTime OrdinaryDay = Utc(2026, 12, 1, 12, 0);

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

    /// <summary>Every control of the bar that is drawn: its accessible name, and its box.</summary>
    private const string BarScript = """
        () => [...document.querySelectorAll('header.hatch-topbar :is(a, button, input)')]
          .map((element) => ({ element, r: element.getBoundingClientRect() }))
          .filter(({ element, r }) => r.width > 0 && r.height > 0 && getComputedStyle(element).visibility !== 'hidden')
          .map(({ element, r }) => ({
            name: element.getAttribute('aria-label') || element.textContent.trim(),
            x: r.x, y: r.y, width: r.width, height: r.height,
          }))
        """;

    /// <summary>Each drawn column's head: its words, its height, its icon's colour, its dots, and the colour the column itself stands for.</summary>
    private const string ColumnHeadsScript = """
        () => [...document.querySelectorAll('.hatch-board .hatch-column')].map((column) => {
          const head = column.querySelector('.hatch-column-head');
          const icon = head.querySelector('.hatch-flow-icon');
          const probe = document.createElement('i');
          probe.style.color = 'var(--status-color)';
          column.appendChild(probe);
          const own = getComputedStyle(probe).color;
          probe.remove();
          return {
            name: head.querySelector('.hatch-column-name').textContent.trim(),
            text: head.textContent.trim(),
            height: head.getBoundingClientRect().height,
            icon: icon ? getComputedStyle(icon).color : null,
            iconHidden: icon ? icon.getAttribute('aria-hidden') : null,
            iconSize: icon ? icon.getBoundingClientRect().width + 'x' + icon.getBoundingClientRect().height : null,
            dots: head.querySelectorAll('.hatch-status-dot').length,
            own,
          };
        })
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
    public Task EachDressedDay_PutsThreeIconsOnTheColumnHeads_WithoutMovingTheHeadOrItsWords() => RunAsync("HolidayFlowIcons", async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[0].Noon));
        await WaitForBoardAsync(harness, deadline);

        // The house heads first: the person's switch off, which is a stored value and survives the reload.
        await harness.EvaluateAsync<bool>(deadline, "turning the look off", "() => { localStorage.setItem('hatch.holidays', 'off'); return true; }");
        await ReloadAsync(harness, deadline);
        await WaitForBoardAsync(harness, deadline);

        async Task<JsonElement[]> HeadsAsync(string? look)
        {
            await WaitForLookAsync(harness, deadline, look);
            var heads = await harness.EvaluateAsync<JsonElement>(deadline, "reading the column heads", ColumnHeadsScript);
            return [.. heads.EnumerateArray()];
        }

        var house = await HeadsAsync(null);
        Assert.NotEmpty(house);
        Assert.All(house, head => Assert.Equal(1, head.GetProperty("dots").GetInt32()));
        Assert.All(house, head => Assert.Equal(JsonValueKind.Null, head.GetProperty("icon").ValueKind));

        await harness.EvaluateAsync<bool>(deadline, "removing the switch", "() => { localStorage.removeItem('hatch.holidays'); return true; }");

        foreach (var (id, noon) in DressedDays)
        {
            await deadline.BoundAsync($"moving the clock to {id}", () => harness.Page!.Context.Clock.SetFixedTimeAsync(noon));
            await ReloadAsync(harness, deadline);
            await WaitForBoardAsync(harness, deadline);
            var dressed = await HeadsAsync(id);
            Assert.Equal(house.Length, dressed.Length);

            var named = new List<string>();
            for (var column = 0; column < house.Length; column++)
            {
                var (before, after) = (house[column], dressed[column]);
                var name = after.GetProperty("name").GetString()!;
                Assert.Equal(before.GetProperty("name").GetString(), name);
                Assert.Equal(before.GetProperty("text").GetString(), after.GetProperty("text").GetString());
                Assert.True(
                    Math.Abs(before.GetProperty("height").GetDouble() - after.GetProperty("height").GetDouble()) <= 0.5,
                    $"{id}: the head of {name} was {before.GetProperty("height")} tall and is {after.GetProperty("height")}");

                if (after.GetProperty("icon").ValueKind == JsonValueKind.Null)
                {
                    Assert.Equal(1, after.GetProperty("dots").GetInt32());
                    continue;
                }

                named.Add(name);
                Assert.Equal(0, after.GetProperty("dots").GetInt32());
                Assert.Equal("true", after.GetProperty("iconHidden").GetString());
                Assert.Equal("16x16", after.GetProperty("iconSize").GetString());
                Assert.Equal(after.GetProperty("own").GetString(), after.GetProperty("icon").GetString());
            }

            output.WriteLine($"{id}: icons on {string.Join(", ", named)}");
            Assert.Equal(["To Do", "In Progress", "Done"], named);
        }

        await deadline.BoundAsync("forcing colours", () => harness.Page!.EmulateMediaAsync(new() { ForcedColors = ForcedColors.Active }));
        var forced = await HeadsAsync(null);
        Assert.All(forced, head => Assert.Equal(1, head.GetProperty("dots").GetInt32()));
        Assert.All(forced, head => Assert.Equal(JsonValueKind.Null, head.GetProperty("icon").ValueKind));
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
    public Task TheBar_HasTheSameControls_AtEveryWidth() => BarAsync("HolidayBar", [Days[0]]);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBar_HasTheSameControls_AtEveryWidth_OnJuly4Halloween_AndThanksgiving() => BarAsync("HolidayBarOther", OtherDays);

    /// <summary>The bar's controls at four widths with the switch off, and again on each day, which must not move one.</summary>
    private Task BarAsync(string name, (string Id, DateTime Noon)[] days) => RunAsync(name, async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding two projects", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(days[0].Noon));
        int[] widths = [1280, 393, 359, 310];

        async Task<List<JsonElement[]>> MeasureAsync(string? expected, string? stored)
        {
            await harness.SetViewportAsync(deadline, widths[0], 800);
            await harness.EvaluateAsync<bool>(deadline, "setting the switch",
                "(value) => { if (value) localStorage.setItem('hatch.holidays', value); else localStorage.removeItem('hatch.holidays'); return true; }", stored);
            await ReloadAsync(harness, deadline);
            await WaitForBoardAsync(harness, deadline);
            await WaitForLookAsync(harness, deadline, expected);

            var measured = new List<JsonElement[]>();
            foreach (var width in widths)
            {
                await harness.SetViewportAsync(deadline, width, 800);
                await deadline.BoundAsync("letting the bar settle", () => harness.Page!.WaitForTimeoutAsync(300));
                var controls = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the bar at {width}", BarScript);
                measured.Add([.. controls.EnumerateArray()]);
            }

            return measured;
        }

        var house = await MeasureAsync(null, "off");

        foreach (var (id, noon) in days)
        {
            await deadline.BoundAsync($"moving the clock to {id}", () => harness.Page!.Context.Clock.SetFixedTimeAsync(noon));
            var dressed = await MeasureAsync(id, null);

            for (var w = 0; w < widths.Length; w++)
            {
                output.WriteLine($"{id} {widths[w]}: {string.Join(", ", house[w].Select(c => c.GetProperty("name").GetString()))}");
                Assert.NotEmpty(house[w]);
                Assert.Equal(house[w].Select(c => c.GetProperty("name").GetString()), dressed[w].Select(c => c.GetProperty("name").GetString()));
                foreach (var (a, b) in house[w].Zip(dressed[w]))
                    foreach (var side in new[] { "x", "y", "width", "height" })
                        Assert.True(Math.Abs(a.GetProperty(side).GetDouble() - b.GetProperty(side).GetDouble()) <= 0.5, $"{id} at {widths[w]} px: {a} became {b}");
            }
        }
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

    /// <summary>The Holidays line as the page draws it: null while it is absent or hidden. Read from the document, so a closed gear does not hide it.</summary>
    private const string HolidaysLineScript = """
        () => {
          const line = document.querySelector('.hatch-theme-picker__holidays');
          if (!line || line.hidden) return null;
          const input = line.querySelector('input[role=switch]');
          const note = document.getElementById(input.getAttribute('aria-describedby'));
          const button = line.querySelector('button:not([hidden])');
          return {
            on: input.checked,
            name: line.querySelector('label').textContent.trim(),
            note: note ? note.textContent : null,
            bold: note ? [...note.querySelectorAll('strong')].map((s) => s.textContent) : [],
            button: button ? button.textContent.trim() : null,
          };
        }
        """;

    /// <summary>The answer stored for "looks off", and the marker that the board is not to hear a different one.</summary>
    private const string Silenced = """{"enabled":false,"choices":{}}""";

    private const string HolidaysSwitch = ".hatch-theme-picker__holidays-switch";
    private const string TakeItOff = ".hatch-theme-picker__holidays button";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheGearLine_ReadsEachState_OnTheBoardAndTheApiDocs() => RunAsync("HolidayGearLine", async (harness, deadline, baseUrl) =>
    {
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[0].Noon));
        var pages = File.Exists(E2eHarness.ChromeBundle()) ? new[] { "/", Swagger } : ["/"];
        output.WriteLine(pages.Length == 2 ? "checking the board and the API docs" : "no chrome bundle: checking the board only");

        foreach (var path in pages)
        {
            var context = harness.Page!.Context;
            async Task StateAsync(string phase, DateTime day, string? off, string? kept, string address, string? note, bool on, string? button)
            {
                await deadline.BoundAsync($"moving the clock for {phase}", () => context.Clock.SetFixedTimeAsync(day));
                await harness.EvaluateAsync<bool>(deadline, "setting the storage", """
                    ([off, kept]) => {
                      sessionStorage.removeItem('hatch.holiday.trying');
                      for (const [key, value] of [['hatch.holidays', off], ['hatch.holidays.kept', kept]]) {
                        if (value) localStorage.setItem(key, value); else localStorage.removeItem(key);
                      }
                      return true;
                    }
                    """, new object?[] { off, kept });
                // The board hears the installation's answer on load and would overwrite a stored "looks off", so it is cut off for that state.
                if (kept == Silenced) await context.RouteAsync("**/api/holidays", route => route.AbortAsync());
                await harness.GoToAsync(deadline, address);
                await harness.WaitForTopBarAsync(deadline);

                if (note is null)
                {
                    await harness.WaitForFunctionAsync(deadline, $"{phase}: waiting for no line", "() => !document.querySelector('.hatch-theme-picker__holidays:not([hidden])')");
                    await context.UnrouteAsync("**/api/holidays");
                    return;
                }

                await harness.WaitForFunctionAsync(deadline, $"{phase}: waiting for the note", "(note) => document.querySelector('.hatch-theme-picker__today')?.textContent === note", note);
                var line = await harness.EvaluateAsync<JsonElement>(deadline, $"{phase}: reading the line", HolidaysLineScript);
                output.WriteLine($"{path} {phase}: {line}");
                Assert.Equal("Holidays", line.GetProperty("name").GetString());
                Assert.Equal(on, line.GetProperty("on").GetBoolean());
                Assert.Equal(note, line.GetProperty("note").GetString());
                Assert.Equal(button, line.GetProperty("button").ValueKind == JsonValueKind.Null ? null : line.GetProperty("button").GetString());
            }

            // What a browser last heard: looks on with no choice made. The API docs only use it; the board also hears it afresh.
            const string Heard = """{"enabled":true,"choices":{}}""";
            var home = path == "/" ? "/" : path;
            await StateAsync("a holiday today", Days[0].Noon, null, Heard, home, "Christmas Eve today", true, null);
            await StateAsync("an ordinary day", OrdinaryDay, null, Heard, home, "Next: Christmas Eve, Dec 24", true, null);
            await StateAsync("switched off", OrdinaryDay, "off", Heard, home, "Off in this browser", false, null);
            await StateAsync("nothing kept", OrdinaryDay, null, Silenced, home, null, true, null);

            // A look being tried, on an ordinary day. The gear's button ends it and shows what today really is.
            await StateAsync("trying a look", OrdinaryDay, null, Heard, $"{home}?holiday=new-years-eve", "Trying on New Year's Eve", true, "Take it off");
            var bold = await harness.EvaluateAsync<string>(deadline, "reading the bold name", "() => document.querySelector('.hatch-theme-picker__today strong')?.textContent ?? ''");
            Assert.Equal("New Year's Eve", bold);
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.ClickAsync(deadline, TakeItOff);
            await harness.WaitForFunctionAsync(deadline, "waiting for the try-on to end", "() => document.querySelector('.hatch-theme-picker__today')?.textContent === 'Next: Christmas Eve, Dec 24'");
            await WaitForLookAsync(harness, deadline, null);
            Assert.Equal(0, await deadline.BoundAsync("counting buttons", () => harness.Page!.Locator(TakeItOff + ":visible").CountAsync()));
        }
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePress_TakesTheLookOffAndOn_AtOnce() => RunAsync("HolidayPress", async (harness, deadline, baseUrl) =>
    {
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[0].Noon));
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "christmas-eve");
        await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__stayed = true; return true; }");

        await harness.ClickAsync(deadline, E2eHarness.GearSelector);
        await harness.ClickAsync(deadline, HolidaysSwitch);
        await WaitForLookAsync(harness, deadline, null);
        Assert.True(await harness.EvaluateAsync<bool>(deadline, "reading the mark", "() => window.__stayed === true"), "the page reloaded");
        await harness.WaitForFunctionAsync(deadline, "waiting for the note", "() => document.querySelector('.hatch-theme-picker__today')?.textContent === 'Off in this browser'");

        await ReloadAsync(harness, deadline);
        await WaitForBoardAsync(harness, deadline);
        Assert.Null(await LookAsync(harness, deadline));
        Assert.Equal("off", await harness.EvaluateAsync<string?>(deadline, "reading the switch", "() => localStorage.getItem('hatch.holidays')"));

        if (File.Exists(E2eHarness.ChromeBundle()))
        {
            await harness.GoToAsync(deadline, Swagger);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".swagger-ui .opblock-tag");
            Assert.Null(await LookAsync(harness, deadline));

            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.ClickAsync(deadline, HolidaysSwitch);
            await WaitForLookAsync(harness, deadline, "christmas-eve");
            await harness.WaitForFunctionAsync(deadline, "waiting for the note", "() => document.querySelector('.hatch-theme-picker__today')?.textContent === 'Christmas Eve today'");
            Assert.Null(await harness.EvaluateAsync<string?>(deadline, "reading the switch", "() => localStorage.getItem('hatch.holidays')"));

            await harness.GoToAsync(deadline, "/");
            await WaitForBoardAsync(harness, deadline);
            await WaitForLookAsync(harness, deadline, "christmas-eve");
        }
        else
        {
            output.WriteLine("no chrome bundle: the API docs half is not run");
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.ClickAsync(deadline, HolidaysSwitch);
            await WaitForLookAsync(harness, deadline, "christmas-eve");
        }

        // A look being tried, ended with the gear's own button: today is what shows.
        await harness.GoToAsync(deadline, "/?holiday=new-years-eve");
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "new-years-eve");
        await harness.ClickAsync(deadline, E2eHarness.GearSelector);
        await harness.ClickAsync(deadline, TakeItOff);
        await WaitForLookAsync(harness, deadline, "christmas-eve");
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePicker_IsNoWiderForALongNote() => RunAsync("HolidayPickerPhone", PickerAsync, DeviceProfile.IPhone14Pro);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePicker_IsNoWiderForALongNote_AtTheDesktop() => RunAsync("HolidayPickerDesktop", PickerAsync);

    /// <summary>The panel's width without the line, with it, and with 60 characters in its note; and the pictures of the open gear.</summary>
    private async Task PickerAsync(E2eHarness harness, Deadline deadline, string baseUrl)
    {
        const string measure = """
            (hideLine) => {
              const line = document.querySelector('.hatch-theme-picker__holidays');
              line.style.display = hideLine ? 'none' : '';
              const panel = document.querySelector('.hatch-menu__panel--open');
              const box = panel.getBoundingClientRect();
              const page = document.documentElement;
              return { width: box.width, inner: panel.scrollWidth - panel.clientWidth, page: page.scrollWidth - page.clientWidth };
            }
            """;

        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await OpenAsync(harness, deadline, baseUrl, "/", context => context.Clock.SetFixedTimeAsync(Days[0].Noon));
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, "christmas-eve");
        await harness.ClickAsync(deadline, E2eHarness.GearSelector);
        await harness.WaitForVisibleAsync(deadline, ".hatch-theme-picker__holidays");
        await deadline.BoundAsync("letting the panel settle", () => harness.Page!.WaitForTimeoutAsync(500));

        var without = await harness.EvaluateAsync<JsonElement>(deadline, "measuring without the line", measure, true);
        var with = await harness.EvaluateAsync<JsonElement>(deadline, "measuring with the line", measure, false);
        await harness.EvaluateOnAsync<bool>(deadline, "writing a long note", ".hatch-theme-picker__today",
            "(note) => { note.textContent = 'A very long note about a holiday that goes on and on. '.slice(0, 60); return true; }");
        var longer = await harness.EvaluateAsync<JsonElement>(deadline, "measuring with a long note", measure, false);
        output.WriteLine($"panel width: without {without.GetProperty("width")}, with {with.GetProperty("width")}, long note {longer.GetProperty("width")}");

        Assert.Equal(without.GetProperty("width").GetDouble(), with.GetProperty("width").GetDouble(), 0.5);
        Assert.Equal(with.GetProperty("width").GetDouble(), longer.GetProperty("width").GetDouble(), 0.5);
        Assert.True(longer.GetProperty("inner").GetDouble() <= 0, "the panel scrolls sideways");
        Assert.True(longer.GetProperty("page").GetDouble() <= 0, "the page scrolls sideways");

        // The pictures: the real note, the gear open, in both themes.
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var theme = scheme.ToString().ToLowerInvariant();
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await ReloadAsync(harness, deadline);
            await WaitForBoardAsync(harness, deadline);
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-theme-picker__holidays");
            await deadline.BoundAsync("letting the panel settle", () => harness.Page!.WaitForTimeoutAsync(500));
            output.WriteLine(await harness.ScreenshotAsync(deadline, $"gear-holidays-{theme}"));
        }
    }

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

    private async Task RunAsync(
        string name, Func<E2eHarness, Deadline, string, Task> body, DeviceProfile? profile = null, bool walled = false)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: walled);
            await body(harness, deadline, baseUrl);
            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            harness.Fail();
            throw;
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>A UTC page. With <paramref name="holidays"/> the person's switch is as they left it, which is on.</summary>
    private static Task OpenAsync(
        E2eHarness harness, Deadline deadline, string baseUrl, string path, Func<IBrowserContext, Task>? beforeNavigate = null, bool holidays = true) =>
        harness.OpenAsync(deadline, baseUrl, path, beforeNavigate, reducedMotion: true, timezoneId: "UTC", holidays: holidays);

    private static Task ReloadAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reloading", () => harness.Page!.ReloadAsync());

    private static async Task WaitForBoardAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForFirstColumnAsync(deadline);
    }

    private static async Task PictureBoardAsync(E2eHarness harness, Deadline deadline, string id, string label)
    {
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, id);
        await WaitForCostumeAsync(harness, deadline);
        await deadline.BoundAsync("letting the page settle", () => harness.Page!.WaitForTimeoutAsync(500));
        await harness.ScreenshotAsync(deadline, label);
    }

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

    private static Task<string?> LookAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string?>(deadline, "reading data-holiday", "() => document.documentElement.getAttribute('data-holiday')");

    private static Task WaitForLookAsync(E2eHarness harness, Deadline deadline, string? id) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for the look to be {id ?? "none"}",
            "(id) => document.documentElement.getAttribute('data-holiday') === id", id);

    /// <summary>A clip path is in <c>&lt;defs&gt;</c>, so it is never "visible": it is waited for as an element.</summary>
    private static Task WaitForCostumeAsync(E2eHarness harness, Deadline deadline) =>
        harness.WaitForFunctionAsync(deadline, "waiting for the costumed egg", "(selector) => !!document.querySelector(selector)", CostumedEgg);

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

    /// <summary>Two projects, so the bar draws its scope control, and a few issues for the board to hold.</summary>
    private static async Task SeedAsync(string baseUrl)
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        async Task<T> PostAsync<TRequest, T>(string path, TRequest body)
        {
            using var response = await http.PostAsJsonAsync(path, body, web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
            return JsonSerializer.Deserialize<T>(text, web)!;
        }

        var cafe = await PostAsync<ProjectCreateRequest, ProjectDto>("/api/projects", new("CAFE", "Cafe"));
        await PostAsync<ProjectCreateRequest, ProjectDto>("/api/projects", new("SHOP", "Shop"));
        foreach (var (type, title) in new[] { ("story", "Loyalty stamps"), ("task", "Write the stuck-order runbook"), ("story", "Swap the menu by day") })
            await PostAsync<IssueCreateRequest, IssueDto>("/api/issues", new(cafe.Id, type, title, null, null, null, null));
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
