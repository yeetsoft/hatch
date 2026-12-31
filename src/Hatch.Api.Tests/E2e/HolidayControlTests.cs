using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The bar keeps its controls under a holiday look, HA-4039's flow icons stand on three column heads each full day
/// without moving a head or its words, and the gear's holidays line reads, switches and fits its panel.
/// </summary>
public class HolidayControlTests : HolidayLooksCases
{
    public HolidayControlTests(ITestOutputHelper output) : base(output) { }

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
}
