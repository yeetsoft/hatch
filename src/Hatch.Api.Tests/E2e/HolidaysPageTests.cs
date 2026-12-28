using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4043: the Holidays page, rendered by a real browser for an admin and for a person who is not one, at the
/// desktop viewport and on the <c>iPhone 14 Pro</c> profile, in both themes, from a stubbed <c>/api/me</c> and
/// <c>/api/holidays</c> on a day the clock holds still at (Christmas Eve). Then the same page against the real host:
/// a switch pressed, the page reloaded, All off and Defaults. A look tried on survives a trip to the board and back,
/// and a refused save puts the switch back and says why.
///
/// <para>Each screenshot is taken before the assertions it illustrates, so a failing case still leaves its picture.</para>
/// </summary>
public class HolidaysPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "h1:text-is(\"Holidays\")";
    private const string Rows = ".hatch-holidays__row";
    private const string Saved = "[role=status]:text-is(\"Saved\")";
    private const string LooksBox = "Holiday looks are on";
    private const string OnlyAnAdmin = "Only an admin can change this.";
    private const string Error = ".hatch-holidays .text-danger";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly MeDto Admin = new("person", "Admin", "admin", true, true, false);
    private static readonly MeDto User = new("person", "Operator", "user", true, true, false);

    /// <summary>Christmas Eve, noon in the browser's zone (set to UTC).</summary>
    private static readonly DateTime ChristmasEve = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The ids of the looks the list holds, soonest first from <see cref="ChristmasEve"/>.</summary>
    private static readonly string[] FirstFour = ["christmas-eve", "christmas-day", "new-years-eve", "new-years-day"];

    /// <summary>
    /// The page's geometry: whether it scrolls sideways, and for each row where its switch (or the word that stands in
    /// for it) sits, and how big every control is.
    /// </summary>
    private const string MeasureScript = """
        () => {
          const box = (element) => { const r = element.getBoundingClientRect(); return { x: r.x, y: r.y, right: r.right, width: r.width, height: r.height }; };
          const controls = [...document.querySelectorAll('.hatch-holidays button, .hatch-holidays .hatch-holidays-switch, .hatch-holidays .hatch-holidays__check')]
            .map((element) => ({ name: element.getAttribute('aria-label') || element.textContent.trim() || element.className, ...box(element) }));
          const rows = [...document.querySelectorAll('.hatch-holidays__row')].map((row) => {
            const target = row.querySelector('.hatch-holidays-switch, .hatch-holidays__word');
            return { id: row.dataset.id, ...box(target) };
          });
          const root = document.documentElement;
          return { innerWidth: window.innerWidth, scrollWidth: root.scrollWidth, bodyScrollWidth: document.body.scrollWidth, controls, rows };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAdminSeesTheYear_AtTheDesktopProfile() => AnAdminAsync("HolidaysAdminDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAdminSeesTheYear_AtThePhoneProfile() =>
        AnAdminAsync("HolidaysAdminPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnotherPersonIsOnlyTold_AtTheDesktopProfile() => AUserAsync("HolidaysUserDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnotherPersonIsOnlyTold_AtThePhoneProfile() =>
        AUserAsync("HolidaysUserPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ALookTriedOn_SurvivesTheBoardAndBack() =>
        RunAsync("HolidaysTrying", null, Admin, new Stubbed(), async (harness, deadline) =>
        {
            var page = harness.Page!;
            Assert.Equal("christmas-eve", await LookAsync(harness, deadline));

            await deadline.BoundAsync("trying New Year's Eve on", () => page.GetByLabel("Try New Year's Eve on").ClickAsync());
            await WaitForLookAsync(harness, deadline, "new-years-eve");
            await harness.WaitForVisibleAsync(deadline, "p:has-text(\"New Year's Eve, in this tab only. Nobody else sees it and nothing is saved. Today is really Christmas Eve.\")");
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "holidays-trying")}");
            Assert.Equal(1, await deadline.BoundAsync("counting Take it off", () => page.Locator($"{Rows} button:text-is(\"Take it off\")").CountAsync()));

            // To the board and back: the look stays on.
            await harness.GoToAsync(deadline, "/board");
            await harness.WaitForTopBarAsync(deadline);
            await WaitForLookAsync(harness, deadline, "new-years-eve");
            await harness.GoToAsync(deadline, "/holidays");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await WaitForLookAsync(harness, deadline, "new-years-eve");
            await harness.WaitForVisibleAsync(deadline, "p:has-text(\"New Year's Eve, in this tab only.\")");

            await deadline.BoundAsync("taking it off", () => page.Locator(".hatch-holidays__today button:text-is(\"Take it off\")").ClickAsync());
            await WaitForLookAsync(harness, deadline, "christmas-eve");
            Assert.Equal(0, await deadline.BoundAsync("counting the tried card", () => page.GetByText("in this tab only").CountAsync()));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheTodayCard_SaysSoWhereTheGearIsOff() =>
        RunAsync("HolidaysGearOff", null, Admin, new Stubbed(), async (harness, deadline) =>
        {
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, "p:text-is(\"Christmas Eve. Its look is on until midnight, by this browser's clock.\")");

            await harness.EvaluateAsync<bool>(deadline, "switching the gear's line off", "() => { localStorage.setItem('hatch.holidays', 'off'); return true; }");
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, "p:text-is(\"Christmas Eve. Holiday looks are switched off in this browser, in the gear.\")");
            Assert.Null(await LookAsync(harness, deadline));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThereIsNoTodayCard_OnAnOrdinaryDay() =>
        RunAsync("HolidaysOrdinaryDay", null, Admin, new Stubbed(), async (harness, deadline) =>
        {
            Assert.Equal(0, await deadline.BoundAsync("counting the Today card", () => harness.Page!.Locator(".hatch-holidays__today").CountAsync()));
            Assert.Equal("Tomorrow", await deadline.BoundAsync("reading the first row", () => harness.Page!.Locator($"{Rows} >> nth=0 >> .hatch-holidays__when > span >> nth=0").InnerTextAsync()));
        }, day: ChristmasEve.AddDays(-1));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AFailedSave_PutsTheSwitchBack_AndSaysWhy() =>
        RunAsync("HolidaysRefused", null, Admin, new Stubbed { Refuse = true }, async (harness, deadline) =>
        {
            var page = harness.Page!;
            var box = page.GetByLabel("Christmas Day", new() { Exact = true });

            Assert.True(await deadline.BoundAsync("reading the switch", () => box.IsCheckedAsync()));
            await deadline.BoundAsync("pressing the switch", () => SwitchLabel(page, "Christmas Day").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, $"{Error}:text-is(\"Holiday choices are full.\")");
            await deadline.BoundAsync("waiting for the save to settle", () => Assertions.Expect(box).ToBeEnabledAsync());
            Assert.True(await deadline.BoundAsync("reading the switch again", () => box.IsCheckedAsync()), "the switch did not go back");
            Assert.Equal(0, await deadline.BoundAsync("counting Saved", () => page.Locator(Saved).CountAsync()));
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "holidays-refused")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WithLooksOff_TheListIsDimmed_AndStillWorks() =>
        RunAsync("HolidaysLooksOff", null, Admin, new Stubbed { Enabled = false }, async (harness, deadline) =>
        {
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-holidays__list[data-dim]");
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "holidays-looks-off")}");
            Assert.False(await deadline.BoundAsync("reading the looks switch", () => page.GetByLabel(LooksBox).IsCheckedAsync()));

            var opacity = await harness.EvaluateOnAsync<string>(deadline, "reading the list's opacity", ".hatch-holidays__list", "list => getComputedStyle(list).opacity");
            Assert.True(double.Parse(opacity, System.Globalization.CultureInfo.InvariantCulture) < 1, $"the list is not dimmed: {opacity}");

            // Still enabled, and still tried on.
            var box = page.GetByLabel("Christmas Day", new() { Exact = true });
            await Assertions.Expect(box).ToBeEnabledAsync();
            await deadline.BoundAsync("trying Christmas Day on", () => page.GetByLabel("Try Christmas Day on").ClickAsync());
            await WaitForLookAsync(harness, deadline, "christmas-day");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAdminsChoices_AreKept_AgainstTheRealHost() =>
        RunAsync("HolidaysReal", null, null, null, async (harness, deadline) =>
        {
            var page = harness.Page!;
            var box = page.GetByLabel("Christmas Eve", new() { Exact = true });

            await deadline.BoundAsync("switching Christmas Eve off", () => SwitchLabel(page, "Christmas Eve").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Saved);
            await deadline.BoundAsync("waiting for off", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "holidays-real-off")}");

            // Switched off, its look goes with it.
            await WaitForLookAsync(harness, deadline, null);

            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Heading);
            await deadline.BoundAsync("finding it still off", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            await deadline.BoundAsync("finding the rest on", () => Assertions.Expect(page.GetByLabel("Christmas Day", new() { Exact = true })).ToBeCheckedAsync());

            await deadline.BoundAsync("pressing All off", () => page.GetByRole(AriaRole.Button, new() { Name = "All off", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Saved);
            Assert.Equal(0, await CountCheckedAsync(harness, deadline));

            await deadline.BoundAsync("pressing All on", () => page.GetByRole(AriaRole.Button, new() { Name = "All on", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for them all on", () => Assertions.Expect(box).ToBeCheckedAsync());
            Assert.Equal(await RowCountAsync(harness, deadline), await CountCheckedAsync(harness, deadline));

            // Defaults: celebrations on, observances off.
            await deadline.BoundAsync("pressing Defaults", () => page.GetByRole(AriaRole.Button, new() { Name = "Defaults", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the observances to go off", () => Assertions.Expect(page.GetByLabel("Memorial Day", new() { Exact = true })).Not.ToBeCheckedAsync());
            await Assertions.Expect(box).ToBeCheckedAsync();
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Heading);
            await deadline.BoundAsync("finding the defaults kept", () => Assertions.Expect(page.GetByLabel("Memorial Day", new() { Exact = true })).Not.ToBeCheckedAsync());

            // The looks switch.
            await deadline.BoundAsync("switching looks off", () => page.GetByLabel(LooksBox).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Saved);
            await harness.WaitForVisibleAsync(deadline, ".hatch-holidays__list[data-dim]");
            await WaitForLookAsync(harness, deadline, null);
        }, real: true);

    private async Task AnAdminAsync(string name, string profileName, DeviceProfile? profile)
    {
        var stub = new Stubbed();
        await RunAsync(name, profile, Admin, stub, async (harness, deadline) =>
        {
            var page = harness.Page!;

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                await deadline.BoundAsync("letting the page settle", () => page.WaitForTimeoutAsync(300));
                output.WriteLine($"screenshot: {await harness.FullPageScreenshotAsync(deadline, $"holidays-admin-{profileName}-{theme}")}");
                await AssertFitsAsync(harness, deadline, $"{profileName} {theme}");
            }

            Assert.Equal(0, await deadline.BoundAsync("looking for the read-only words", () => page.GetByText(OnlyAnAdmin).CountAsync()));
            var ids = await harness.EvaluateAsync<string[]>(deadline, "reading the rows", $"() => [...document.querySelectorAll('{Rows}')].map((row) => row.dataset.id)");
            Assert.Equal(FirstFour, ids.Take(4));
            Assert.Equal("Today", await deadline.BoundAsync("reading the first row", () => page.Locator($"{Rows} >> nth=0 >> .hatch-holidays__when > span >> nth=0").InnerTextAsync()));
            await harness.WaitForVisibleAsync(deadline, "p:text-is(\"Christmas Eve. Its look is on until midnight, by this browser's clock.\")");
            await harness.WaitForVisibleAsync(deadline, $"{Rows} :text-is(\"Observance: a quiet look\")");

            // A switch sends that holiday alone, and the page says it saved.
            var box = page.GetByLabel("Christmas Day", new() { Exact = true });
            Assert.True(await deadline.BoundAsync("reading the switch", () => box.IsCheckedAsync()), "Christmas Day is not on");
            await deadline.BoundAsync("pressing the switch", () => SwitchLabel(page, "Christmas Day").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Saved);
            await deadline.BoundAsync("waiting for off", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            Assert.Equal("""{"choices":{"christmas-day":false}}""", Assert.Single(stub.Sent));

            await deadline.BoundAsync("pressing All off", () => page.GetByRole(AriaRole.Button, new() { Name = "All off", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the second write", () => Assertions.Expect(page.GetByLabel("Christmas Eve", new() { Exact = true })).Not.ToBeCheckedAsync());
            Assert.Equal(0, await CountCheckedAsync(harness, deadline));
            Assert.Equal(2, stub.Sent.Count);
            var all = JsonDocument.Parse(stub.Sent[1]).RootElement.GetProperty("choices");
            Assert.Equal(await RowCountAsync(harness, deadline), all.EnumerateObject().Count());
            Assert.All(all.EnumerateObject(), property => Assert.Equal(JsonValueKind.False, property.Value.ValueKind));

            await deadline.BoundAsync("pressing Defaults", () => page.GetByRole(AriaRole.Button, new() { Name = "Defaults", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the defaults", () => Assertions.Expect(page.GetByLabel("Christmas Eve", new() { Exact = true })).ToBeCheckedAsync());
            var forgotten = JsonDocument.Parse(stub.Sent[2]).RootElement.GetProperty("choices");
            Assert.All(forgotten.EnumerateObject(), property => Assert.Equal(JsonValueKind.Null, property.Value.ValueKind));
            Assert.Equal(await RowCountAsync(harness, deadline), forgotten.EnumerateObject().Count());
        });
    }

    private Task AUserAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, User, new Stubbed(), async (harness, deadline) =>
        {
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, $"p:text-is(\"{OnlyAnAdmin}\")");
            await harness.WaitForVisibleAsync(deadline, "p:text-is(\"Holiday looks are on.\")");

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                await deadline.BoundAsync("letting the page settle", () => page.WaitForTimeoutAsync(300));
                output.WriteLine($"screenshot: {await harness.FullPageScreenshotAsync(deadline, $"holidays-user-{profileName}-{theme}")}");
                await AssertFitsAsync(harness, deadline, $"{profileName} {theme}");
            }

            Assert.Equal(0, await deadline.BoundAsync("counting switches", () => page.GetByRole(AriaRole.Switch).CountAsync()));
            Assert.Equal(0, await deadline.BoundAsync("counting checkboxes", () => page.Locator(".hatch-holidays input[type=checkbox]").CountAsync()));
            foreach (var word in new[] { "All on", "All off", "Defaults" })
                Assert.Equal(0, await deadline.BoundAsync($"counting {word}", () => page.GetByRole(AriaRole.Button, new() { Name = word, Exact = true }).CountAsync()));

            var words = await harness.EvaluateAsync<string[]>(deadline, "reading the words", "() => [...document.querySelectorAll('.hatch-holidays__word')].map((word) => word.textContent)");
            Assert.Equal(await RowCountAsync(harness, deadline), words.Length);
            Assert.All(words, word => Assert.Contains(word, new[] { "On", "Off" }));
            Assert.Contains("Off", words);
            Assert.Contains("On", words);

            // Try it on needs no role.
            await deadline.BoundAsync("trying a look on", () => page.GetByLabel("Try Christmas Day on").ClickAsync());
            await WaitForLookAsync(harness, deadline, "christmas-day");
        });

    /// <summary>No sideways scroll, every row's switch on screen, and every control a finger tall.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string label)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the page", MeasureScript);
        var width = measured.GetProperty("innerWidth").GetDouble();
        Assert.True(measured.GetProperty("scrollWidth").GetDouble() <= width + 1, $"{label}: the page scrolls sideways: {measured}");
        Assert.True(measured.GetProperty("bodyScrollWidth").GetDouble() <= width + 1, $"{label}: the body scrolls sideways: {measured}");

        var rows = measured.GetProperty("rows").EnumerateArray().ToList();
        Assert.True(rows.Count >= 4, $"{label}: only {rows.Count} rows");
        foreach (var row in rows)
        {
            Assert.True(row.GetProperty("x").GetDouble() >= 0 && row.GetProperty("right").GetDouble() <= width + 0.5,
                $"{label}: the switch of {row.GetProperty("id")} is off screen: {row}");
        }

        var tooSmall = measured.GetProperty("controls").EnumerateArray()
            .Where(control => control.GetProperty("height").GetDouble() < 43.5)
            .ToList();
        Assert.True(tooSmall.Count == 0, $"{label}: a control is under 44px: {string.Join(", ", tooSmall)}");

        var switches = measured.GetProperty("controls").EnumerateArray().Where(control => control.GetProperty("name").GetString()!.StartsWith("hatch-holidays-switch", StringComparison.Ordinal)).ToList();
        Assert.All(switches, control => Assert.True(control.GetProperty("width").GetDouble() >= 43.5, $"{label}: a switch is narrower than 44px: {control}"));
    }

    private static ILocator SwitchLabel(IPage page, string holiday) =>
        page.Locator($"label.hatch-holidays-switch:has(input[aria-label=\"{holiday}\"])");

    private static Task<int> RowCountAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<int>(deadline, "counting the rows", $"() => document.querySelectorAll('{Rows}').length");

    private static Task<int> CountCheckedAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<int>(deadline, "counting the switches that are on", $"() => document.querySelectorAll('{Rows} input:checked').length");

    private static Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme) =>
        harness.EvaluateAsync<bool>(deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);

    private static Task<string?> LookAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string?>(deadline, "reading the look", "() => document.documentElement.getAttribute('data-holiday')");

    private static Task WaitForLookAsync(E2eHarness harness, Deadline deadline, string? id) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for the look {id ?? "none"}", "(id) => document.documentElement.getAttribute('data-holiday') === id", id);

    /// <summary>What the stubbed <c>/api/holidays</c> answers, and what the page sent it.</summary>
    private sealed class Stubbed
    {
        public bool Enabled { get; set; } = true;
        public bool Refuse { get; init; }
        public Dictionary<string, bool> Choices { get; } = [];
        public List<string> Sent { get; } = [];
    }

    /// <summary>
    /// Opens the Holidays page on <paramref name="day"/> and waits for its rows. With <paramref name="me"/> the caller
    /// and the holidays are stubbed and what the page writes is kept in <paramref name="stub"/>; without, the real
    /// host answers, wall off.
    /// </summary>
    private async Task RunAsync(
        string name, DeviceProfile? profile, MeDto? me, Stubbed? stub, Func<E2eHarness, Deadline, Task> check,
        DateTime? day = null, bool real = false)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var today = day ?? ChristmasEve;
            await harness.OpenAsync(deadline, baseUrl, "/holidays", async context =>
            {
                await context.Clock.SetFixedTimeAsync(today);
                if (me is not null && stub is not null) await Stub(context, me, stub);
            }, reducedMotion: true, timezoneId: "UTC", holidays: true);

            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, Rows);
            // A person's page settles into read-only only once /api/me has answered.
            if (me == User) await harness.WaitForVisibleAsync(deadline, $"p:text-is(\"{OnlyAnAdmin}\")");
            // The answer is in once the looks switch is enabled (an admin) or the page has read it.
            if (me is not null && me != User) await Assertions.Expect(harness.Page!.GetByLabel(LooksBox)).ToBeEnabledAsync();
            if (real) await Assertions.Expect(harness.Page!.GetByLabel(LooksBox)).ToBeEnabledAsync();
            // On Christmas Eve, with looks on, the page wears the day's look once the answer is in.
            if (day is null && (stub?.Enabled ?? true)) await WaitForLookAsync(harness, deadline, "christmas-eve");

            await check(harness, deadline);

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

    private static async Task Stub(IBrowserContext context, MeDto me, Stubbed stub)
    {
        await context.RouteAsync("**/api/holidays", route =>
        {
            if (route.Request.Method == "PATCH")
            {
                var body = route.Request.PostData ?? "";
                lock (stub.Sent) stub.Sent.Add(body);

                if (stub.Refuse)
                    return route.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = JsonSerializer.Serialize("Holiday choices are full.", Web) });

                var patch = JsonDocument.Parse(body).RootElement;
                if (patch.TryGetProperty("enabled", out var enabled)) stub.Enabled = enabled.GetBoolean();
                if (patch.TryGetProperty("choices", out var choices))
                {
                    foreach (var choice in choices.EnumerateObject())
                    {
                        if (choice.Value.ValueKind == JsonValueKind.Null) stub.Choices.Remove(choice.Name);
                        else stub.Choices[choice.Name] = choice.Value.GetBoolean();
                    }
                }
            }

            return route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = JsonSerializer.Serialize(new { enabled = stub.Enabled, choices = stub.Choices }, Web),
            });
        });

        await context.RouteAsync("**/api/me", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(me, Web),
        }));
    }
}
