using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4038's ornament on the real pages: the texture under the bar and the picture in its free space. That the
/// picture shows only where the room holds it, that the bar folds and lays out as it does with no look, that
/// every menu and control stays on top, and that forced colours draw neither. A look is put on with
/// <c>?holiday=</c>, so the day the run falls on changes nothing. The pictures are for a person to look at.
/// </summary>
public class HolidayOrnamentTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Swagger = "/swagger/index.html";

    /// <summary>What the picture keeps clear of every control.</summary>
    private const double Clear = 16;

    private const double Tolerance = 0.5;

    private static readonly string[] Looks = ["christmas-eve", "christmas-day", "new-years-eve", "new-years-day", "valentines-day", "st-patricks-day", "easter"];

    /// <summary>HA-4046's three: each has a picture and a texture of its own, and Thanksgiving's egg has a fan past its box.</summary>
    private static readonly string[] OtherLooks = ["independence-day", "halloween", "thanksgiving"];

    /// <summary>1920 down to 320px by 40, and the common phones, tablets and laptops, widest first.</summary>
    private static readonly int[] SweptWidths =
        Enumerable.Range(0, 41).Select(i => 320 + 40 * i).Concat([375, 393, 768, 820, 1024, 1180]).Distinct().OrderDescending().ToArray();

    /// <summary>The two boxes and the picture, as the page stands.</summary>
    private const string OrnamentScript = """
        () => {
          const bar = document.querySelector('header.hatch-topbar');
          const layer = bar.querySelector('.hatch-topbar__ornament');
          const room = bar.querySelector('.hatch-topbar__room');
          const texture = bar.querySelector('.hatch-topbar__texture');
          const picture = bar.querySelector('.hatch-topbar__picture');
          const shown = !!picture && picture.getClientRects().length > 0;
          const p = shown ? picture.getBoundingClientRect() : null;
          const b = bar.getBoundingClientRect();
          const t = texture?.getBoundingClientRect();
          const controls = [...bar.querySelectorAll('a[href], button, input')]
            .filter((e) => !e.closest('.hatch-menu__panel, .hatch-attention-panel'))
            .filter((e) => e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden');
          return {
            layer: !!layer,
            events: layer ? getComputedStyle(layer).pointerEvents : null,
            texture: !!t && Math.abs(t.width - b.width) < 1 && Math.abs(t.bottom - b.bottom) < 1 && t.height > 0,
            room: room ? room.getBoundingClientRect().width : null,
            width: picture ? Number(picture.getAttribute('width')) : 0,
            shown,
            clearance: shown ? Math.min(...controls.map((c) => {
              const r = c.getBoundingClientRect();
              return Math.max(p.left - r.right, r.left - p.right);
            })) : null,
          };
        }
        """;

    /// <summary>
    /// The egg's drawn shapes, and every control of the bar other than the one the egg is in. The costume stands past
    /// the egg's own box, so each shape's own bounds are what is compared, not the egg's.
    /// </summary>
    private const string EggReachScript = """
        () => {
          const egg = document.querySelector('header.hatch-topbar svg.hatch-mark--bar');
          const box = (e) => { const r = e.getBoundingClientRect(); return { left: r.left, right: r.right, top: r.top, bottom: r.bottom }; };
          const shapes = [...egg.querySelectorAll('path, circle, ellipse, rect')]
            .filter((e) => !e.closest('defs, clipPath'))
            .map(box);
          const controls = [...document.querySelectorAll('header.hatch-topbar :is(a[href], button, input)')]
            .filter((e) => !e.contains(egg) && !e.closest('.hatch-menu__panel, .hatch-attention-panel'))
            .filter((e) => e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden')
            .map((e) => ({ name: e.getAttribute('aria-label') || e.textContent.trim() || e.className, ...box(e) }));
          return {
            shapes: shapes.length,
            left: Math.min(...shapes.map((r) => r.left)),
            right: Math.max(...shapes.map((r) => r.right)),
            touching: controls
              .filter((c) => shapes.some((r) => r.left < c.right && c.left < r.right && r.top < c.bottom && c.top < r.bottom))
              .map((c) => c.name),
          };
        }
        """;

    /// <summary>
    /// The fold step, and every HTML element of both sides with its box. An svg is one element: the egg's costume
    /// differs inside it. A closed menu's panel is not the bar: the gear says a look is being tried only when one is.
    /// </summary>
    private const string LayoutScript = """
        () => {
          const header = document.querySelector('header.hatch-topbar');
          const sides = [...header.querySelectorAll('.hatch-topbar__side')];
          const elements = [header, ...sides, ...sides.flatMap((side) => [...side.querySelectorAll('*')])]
            .filter((e) => !e.ownerSVGElement && !e.closest('.hatch-menu__panel, .hatch-attention-panel'));
          return {
            step: document.querySelector('.hatch-app').dataset.barStep,
            counts: sides.map((side) => side.children.length),
            elements: elements.map((e) => {
              const r = e.getBoundingClientRect();
              return { name: `${e.tagName} ${e.getAttribute('class') ?? ''}`, box: [r.x, r.y, r.width, r.height] };
            }),
          };
        }
        """;

    /// <summary>
    /// The controls of the bar whose own centre something else would take a click at. A control at no opacity is
    /// not there to be clicked until the pointer is on its neighbour, as a level pill's clear button is.
    /// </summary>
    private const string CoveredScript = """
        () => [...document.querySelectorAll('header.hatch-topbar :is(a[href], button, input)')]
          .filter((e) => !e.closest('.hatch-menu__panel, .hatch-attention-panel'))
          .filter((e) => e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden' && getComputedStyle(e).opacity !== '0')
          .filter((e) => {
            const r = e.getBoundingClientRect();
            const hit = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2);
            return !e.contains(hit);
          })
          .map((e) => e.getAttribute('aria-label') || e.textContent.trim() || e.className)
        """;

    /// <summary>Numbers the bar's menu triggers, so each can be clicked by name; answers how many there are.</summary>
    private const string NumberTriggersScript = """
        () => [...document.querySelectorAll('header.hatch-topbar button[aria-expanded]')]
          .filter((e) => !e.closest('.hatch-menu__panel, .hatch-attention-panel'))
          .filter((e) => e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden')
          .map((e, i) => e.setAttribute('data-e2e-menu', String(i)))
          .length
        """;

    /// <summary>The open panel of the numbered trigger: whether it takes a click at its centre, and hangs out of the bar.</summary>
    private const string PanelScript = """
        (i) => {
          const trigger = document.querySelector(`[data-e2e-menu="${i}"]`);
          const id = trigger.getAttribute('aria-controls');
          const panel = id ? document.getElementById(id) : document.querySelector('.hatch-attention-panel');
          const name = trigger.getAttribute('aria-label') || trigger.textContent.trim();
          if (trigger.getAttribute('aria-expanded') !== 'true' || !panel) return { name, open: false };
          const r = panel.getBoundingClientRect();
          const hit = document.elementFromPoint(r.x + r.width / 2, (r.top + Math.min(r.bottom, innerHeight)) / 2);
          return {
            name,
            open: true,
            onTop: panel.contains(hit),
            below: r.bottom > document.querySelector('header.hatch-topbar').getBoundingClientRect().bottom,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EachLook_ShowsItsTextureAndPicture_AtTheDesktop() => DesktopAsync("HolidayOrnamentDesktop", Looks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task July4Halloween_AndThanksgiving_ShowTheirTextureAndPicture_AtTheDesktop() => DesktopAsync("HolidayOrnamentDesktopOther", OtherLooks);

    private Task DesktopAsync(string name, string[] ids) => RunAsync(name, async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
        await harness.SetViewportAsync(deadline, 1440, 800);

        foreach (var (id, scheme) in LooksAndSchemes(ids))
        {
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await GoToBoardAsync(harness, deadline, $"/?holiday={id}", id);
            await AssertDressedAsync(harness, deadline, id, $"board, {id}, {scheme}");
            await PictureAsync(harness, deadline, $"board-desktop-{Theme(scheme)}-{id}");
        }
    });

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

    private Task PhoneAsync(string name, string[] ids) => RunAsync(name, async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("seeding the board", () => SeedAsync(baseUrl));
        await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);

        foreach (var (id, scheme) in LooksAndSchemes(ids))
        {
            await deadline.BoundAsync("setting the system's preference", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await GoToBoardAsync(harness, deadline, $"/?holiday={id}", id);
            var read = await ReadOrnamentAsync(harness, deadline);
            Assert.True(read.Layer, $"{id}: no layer");
            Assert.Equal(id != "new-years-day", read.Texture);
            Assert.False(read.Shown, $"{id}: the picture is drawn on a phone, in a room {read.Room} wide");
            Assert.Empty(await CoveredAsync(harness, deadline));
            await PictureAsync(harness, deadline, $"board-phone-{Theme(scheme)}-{id}");
        }
    }, DeviceProfile.IPhone14Pro);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBar_FoldsAndLaysOutAsWithNoLook_AtEveryWidth() => FoldAsync("HolidayOrnamentFold", Looks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBar_FoldsAndLaysOutAsWithNoLook_AtEveryWidth_OnJuly4Halloween_AndThanksgiving() => FoldAsync("HolidayOrnamentFoldOther", OtherLooks);

    private Task FoldAsync(string name, string[] ids) => RunAsync(name, async (harness, deadline, baseUrl) =>
    {
        const string Scope = "scope=ALP,BET,GAM";
        await deadline.BoundAsync("filing an issue", () => BarFitsPhoneTests.FileAnIssueAsync(baseUrl));
        await harness.OpenAsync(deadline, baseUrl, $"/?{Scope}", BarFitsPhoneTests.StubTheFullestBar, reducedMotion: true);

        async Task<List<(Layout Layout, Ornament Ornament)>> SweepAsync(string path, string? id)
        {
            await harness.SetViewportAsync(deadline, SweptWidths[0], 800);
            await GoToBoardAsync(harness, deadline, path, id);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);

            var read = new List<(Layout, Ornament)>();
            foreach (var width in SweptWidths)
            {
                await harness.SetViewportAsync(deadline, width, 800);
                await SettleAsync(harness, deadline);
                var layout = await ReadAsync<Layout>(harness, deadline, $"reading the bar at {width}", LayoutScript);
                read.Add((layout, await ReadOrnamentAsync(harness, deadline)));
            }

            return read;
        }

        var house = await SweepAsync($"/?{Scope}", null);
        Assert.All(house, one => Assert.False(one.Ornament.Layer || one.Ornament.Room is not null, "a plain load draws an ornament"));

        foreach (var id in ids)
        {
            var dressed = await SweepAsync($"/?holiday={id}&{Scope}", id);
            var (shown, narrow) = (0, 0);

            foreach (var (width, plain, (layout, ornament)) in SweptWidths.Zip(house, dressed))
            {
                var at = $"{id} at {width}px";
                Assert.True(plain.Layout.Step == layout.Step, $"{at}: fold step {layout.Step}, not {plain.Layout.Step}");
                Assert.Equal(plain.Layout.Counts, layout.Counts);
                Assert.Equal(plain.Layout.Elements.Select(e => e.Name), layout.Elements.Select(e => e.Name));
                foreach (var (a, b) in plain.Layout.Elements.Zip(layout.Elements))
                    Assert.True(a.Box.Zip(b.Box).All(n => Math.Abs(n.First - n.Second) <= Tolerance),
                        $"{at}: {a.Name} moved from [{string.Join(", ", a.Box)}] to [{string.Join(", ", b.Box)}]");

                var needs = ornament.Width + Clear;
                if (ornament.Shown)
                {
                    shown++;
                    Assert.True(ornament.Room >= needs - Tolerance, $"{at}: the picture is drawn in a room {ornament.Room} wide");
                    Assert.True(ornament.Clearance >= Clear - Tolerance, $"{at}: the picture is {ornament.Clearance}px from a control");
                }
                else
                {
                    if (width > 640) narrow++;
                    Assert.True(ornament.Room < needs + Tolerance, $"{at}: no picture in a room {ornament.Room} wide");
                }
            }

            output.WriteLine($"{id}: the picture at {shown} widths of {SweptWidths.Length}, held back at {narrow} past a phone's");
            Assert.True(shown > 0 && narrow > 0, $"{id}: the sweep met {shown} widths with the picture and {narrow} without");
        }
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryMenuOpensOverThePage_AndEveryControlTakesItsClick() => MenusAsync("HolidayOrnamentMenus", Looks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryMenuOpensOverThePage_AndEveryControlTakesItsClick_OnJuly4Halloween_AndThanksgiving() => MenusAsync("HolidayOrnamentMenusOther", OtherLooks);

    private Task MenusAsync(string name, string[] ids) => RunAsync(name, async (harness, deadline, baseUrl) =>
    {
        await deadline.BoundAsync("filing an issue", () => BarFitsPhoneTests.FileAnIssueAsync(baseUrl));
        await harness.OpenAsync(deadline, baseUrl, "/", BarFitsPhoneTests.StubTheFullestBar, reducedMotion: true);

        foreach (var id in ids)
        {
            // Wide enough for every menu to stand in the bar, then a phone, where they fold into one.
            foreach (var width in new[] { 1920, 393 })
            {
                await harness.SetViewportAsync(deadline, width, 800);
                await GoToBoardAsync(harness, deadline, $"/?holiday={id}", id);
                await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
                await SettleAsync(harness, deadline);
                Assert.Empty(await CoveredAsync(harness, deadline));
                await AssertMenusOpenOverThePageAsync(harness, deadline, $"{id} at {width}px");
            }
        }
    });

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

    private async Task AssertDressedAsync(E2eHarness harness, Deadline deadline, string id, string where)
    {
        await harness.WaitForFunctionAsync(deadline, "waiting for the picture",
            "() => document.querySelector('.hatch-topbar__picture')?.getClientRects().length > 0");
        await SettleAsync(harness, deadline);
        var read = await ReadOrnamentAsync(harness, deadline);
        output.WriteLine($"{where}: room {read.Room}, picture {read.Width}, {read.Clearance}px from the nearest control");
        Assert.True(read.Layer, $"{where}: no layer");
        Assert.Equal("none", read.Events);
        Assert.True(read.Texture == (id != "new-years-day"), $"{where}: texture {read.Texture}");
        Assert.True(read.Shown, $"{where}: no picture");
        Assert.True(read.Clearance >= Clear - Tolerance, $"{where}: the picture is {read.Clearance}px from a control");
    }

    private static async Task AssertMenusOpenOverThePageAsync(E2eHarness harness, Deadline deadline, string where)
    {
        var count = await harness.EvaluateAsync<int>(deadline, "numbering the menus", NumberTriggersScript);
        Assert.True(count > 0, $"{where}: the bar has no menu");

        for (var i = 0; i < count; i++)
        {
            await harness.ClickAsync(deadline, $"[data-e2e-menu=\"{i}\"]");
            await deadline.BoundAsync("letting the panel open", () => harness.Page!.WaitForTimeoutAsync(300));
            var panel = await ReadAsync<Panel>(harness, deadline, "reading the panel", PanelScript, i);
            Assert.True(panel.Open, $"{where}: {panel.Name} did not open");
            Assert.True(panel.OnTop, $"{where}: {panel.Name}'s panel is under something");
            Assert.True(panel.Below, $"{where}: {panel.Name}'s panel does not hang out of the bar");

            await harness.PressKeyAsync(deadline, "Escape");
            await deadline.BoundAsync("leaving the bar", () => harness.Page!.Mouse.MoveAsync(5, 700));
            await deadline.BoundAsync("letting the panel close", () => harness.Page!.WaitForTimeoutAsync(300));
        }
    }

    /// <summary>After a beat: the New button eases its colours, and a picture should not catch them on the way.</summary>
    private static async Task PictureAsync(E2eHarness harness, Deadline deadline, string label)
    {
        await deadline.BoundAsync("letting the page settle", () => harness.Page!.WaitForTimeoutAsync(500));
        await harness.ScreenshotAsync(deadline, label);
    }

    private async Task RunAsync(string name, Func<E2eHarness, Deadline, string, Task> body, DeviceProfile? profile = null)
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
            var baseUrl = await harness.StartHostAsync(deadline);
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

    private static IEnumerable<(string Id, ColorScheme Scheme)> LooksAndSchemes(string[] ids) =>
        ids.SelectMany(id => new[] { (id, ColorScheme.Light), (id, ColorScheme.Dark) });

    private static string Theme(ColorScheme scheme) => scheme.ToString().ToLowerInvariant();

    /// <summary>The board at <paramref name="path"/>, once it wears <paramref name="id"/>.</summary>
    private static async Task GoToBoardAsync(E2eHarness harness, Deadline deadline, string path, string? id)
    {
        await harness.GoToAsync(deadline, path);
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForFirstColumnAsync(deadline);
        await harness.WaitForFunctionAsync(deadline, $"waiting for the look to be {id ?? "none"}",
            "(id) => document.documentElement.getAttribute('data-holiday') === id", id);
    }

    /// <summary>Two frames for the fold to settle, then a beat for what it drew again.</summary>
    private static async Task SettleAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.EvaluateAsync<bool>(deadline, "letting the bar fold",
            "() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(() => done(true))))");
        await deadline.BoundAsync("letting the bar settle", () => harness.Page!.WaitForTimeoutAsync(100));
    }

    /// <summary>What a script answers, read by name: Playwright's own reader builds no positional record.</summary>
    private static async Task<T> ReadAsync<T>(E2eHarness harness, Deadline deadline, string phase, string script, object? arg = null) =>
        (await harness.EvaluateAsync<JsonElement>(deadline, phase, script, arg)).Deserialize<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static Task<Ornament> ReadOrnamentAsync(E2eHarness harness, Deadline deadline) =>
        ReadAsync<Ornament>(harness, deadline, "reading the ornament", OrnamentScript);

    private static Task<string[]> CoveredAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string[]>(deadline, "clicking every control", CoveredScript);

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

    private sealed record Ornament(bool Layer, string? Events, bool Texture, double? Room, double Width, bool Shown, double? Clearance);

    private sealed record EggReach(int Shapes, double Left, double Right, string[] Touching);

    private sealed record Element(string Name, double[] Box);

    private sealed record Layout(string Step, int[] Counts, Element[] Elements);

    private sealed record Panel(string Name, bool Open, bool OnTop, bool Below);
}
