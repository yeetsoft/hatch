using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3684 and HA-3724, drawn: the Assistant is a mark right before the Search glass in the bar, the same size as it,
/// lit on its own pages, with a white mark while a reply waits, and on a phone the first row of the menu with the
/// mark on the menu button (HA-3727). Each state is saved as a screenshot in both themes, and the design gallery's marks section
/// is looked at once.
///
/// <para>A scratch database has no conversation, so the count is the one read this case answers itself, with
/// <c>page.RouteAsync</c>. Everything else, and the bundle, is real.</para>
/// </summary>
public class AssistantEntryTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Waiting = "Assistant, a reply is waiting";

    private const string UnseenPattern = "**/api/conversations/unseen";

    /// <summary>The count the stubbed read answers; a case sets it to change what the bar is told.</summary>
    private int unseen;

    /// <summary>The held runners the stubbed read answers; a case sets it to change what the bar is told.</summary>
    private string[] holding = [];

    private Task AnswerUnseen(IBrowserContext context) =>
        context.RouteAsync(UnseenPattern, route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new { count = Volatile.Read(ref unseen), holding = Volatile.Read(ref holding) }),
        }));

    /// <summary>What the bar's Assistant entry looks like: where it stands against Search and Track, its size against Search's, whether it is lit, named and marked, and the mark's place and colour.</summary>
    private const string ReadBarScript = """
        () => {
          const nav = document.querySelector('nav.hatch-primary-nav');
          const last = nav.querySelector('.hatch-assistant-entry');
          const search = nav.querySelector('a[href="/search"]');
          const track = [...nav.querySelectorAll('button')].find((e) => e.textContent.trim() === 'Track');
          const mark = last.querySelector('.hatch-assistant-mark');
          const box = last.getBoundingClientRect();
          const searchBox = search.getBoundingClientRect();
          const trackBox = track.getBoundingClientRect();
          const markBox = mark?.getBoundingClientRect() ?? null;
          return {
            lastText: last.textContent.trim(),
            hasGlyph: last.querySelector('svg') !== null,
            title: last.getAttribute('title'),
            order: box.right <= searchBox.left + 0.5 && searchBox.right <= trackBox.left + 0.5,
            size: [box.width, box.height],
            searchSize: [searchBox.width, searchBox.height],
            lastHref: last.getAttribute('href'),
            tag: last.tagName,
            lit: last.getAttribute('aria-current') === 'page',
            name: last.getAttribute('aria-label'),
            marked: mark !== null,
            markInside: markBox !== null && markBox.left >= box.left && markBox.right <= box.right + 0.5
              && markBox.top >= box.top && markBox.bottom <= box.bottom,
            markFill: mark ? getComputedStyle(mark).backgroundColor : null,
            markSize: markBox ? [markBox.width, markBox.height] : null,
            scroll: document.documentElement.scrollWidth,
            client: document.documentElement.clientWidth,
            overNew: (() => {
              const add = document.querySelector('.hatch-topbar-new');
              if (!add) return false;
              const a = add.getBoundingClientRect();
              return box.right > a.left + 0.5 && box.left < a.right - 0.5;
            })(),
          };
        }
        """;

    /// <summary>What the phone's menu button and the first row of its menu look like, and the gear beside them.</summary>
    private const string ReadPhoneScript = """
        () => {
          const menu = document.querySelector('header.hatch-topbar button[aria-label^="Menu"]');
          const gear = document.querySelector('header.hatch-topbar button[aria-label^="Settings and theme"]');
          const row = document.querySelector('.hatch-main-menu a');
          const rows = [...document.querySelectorAll('.hatch-main-menu a')].map((a) => a.textContent.trim());
          const headings = [...document.querySelectorAll('.hatch-main-menu .hatch-menu__row-label')].map((h) => h.textContent.trim());
          const mark = menu.querySelector('.hatch-assistant-mark');
          const markBox = mark?.getBoundingClientRect() ?? null;
          const menuBox = menu.getBoundingClientRect();
          return {
            menuName: menu.getAttribute('aria-label'),
            menuMarked: mark !== null,
            menuMarkInside: markBox !== null && markBox.left >= menuBox.left && markBox.right <= menuBox.right + 0.5
              && markBox.top >= menuBox.top && markBox.bottom <= menuBox.bottom,
            menuMarkFill: mark ? getComputedStyle(mark).backgroundColor : null,
            gearName: gear.getAttribute('aria-label'),
            gearMarked: gear.querySelector('.hatch-assistant-mark') !== null,
            shortestRow: Math.min(...[...document.querySelectorAll('.hatch-main-menu a')].map((a) => a.getBoundingClientRect().height)),
            firstRow: row?.textContent.trim() ?? null,
            firstHref: row?.getAttribute('href') ?? null,
            firstName: row?.getAttribute('aria-label') ?? null,
            firstMarked: row?.querySelector('.hatch-assistant-mark') !== null,
            secondRow: rows[1] ?? null,
            firstHeading: headings[0] ?? null,
            firstRowTop: row?.getBoundingClientRect().top ?? null,
            scroll: document.documentElement.scrollWidth,
            client: document.documentElement.clientWidth,
          };
        }
        """;

    private static bool IsLight(string? colour)
    {
        // "rgb(r, g, b)" or "rgba(r, g, b, a)".
        if (colour is null) return false;
        var parts = colour[(colour.IndexOf('(') + 1)..colour.IndexOf(')')].Split(',').Select(p => double.Parse(p.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return parts[0] > 200 && parts[1] > 200 && parts[2] > 200;
    }

    /// <summary>The bright amber the held mark takes on the bar: about rgb(255, 183, 77).</summary>
    private static bool IsAmber(string? colour)
    {
        if (colour is null) return false;
        var parts = colour[(colour.IndexOf('(') + 1)..colour.IndexOf(')')].Split(',').Select(p => double.Parse(p.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return parts[0] > 200 && parts[1] > 150 && parts[2] < 130;
    }

    /// <summary>Reads <paramref name="script"/> under each scheme, then leaves the page light, as <see cref="Shot"/> does.</summary>
    private async Task<(JsonElement Light, JsonElement Dark)> ReadInBothSchemesAsync(E2eHarness harness, Deadline deadline, string script)
    {
        JsonElement[] reads = new JsonElement[2];
        var schemes = new[] { ColorScheme.Light, ColorScheme.Dark };
        for (var at = 0; at < schemes.Length; at++)
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = schemes[at] }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            reads[at] = await ReadAsync(harness, deadline, script);
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        return (reads[0], reads[1]);
    }

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string script) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", script);

    private async Task Shot(E2eHarness harness, Deadline deadline, string state)
    {
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-entry-{state}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnAComputer_TheAssistantLeadsSearch_LitOnItsPages_MarkedWhileAReplyWaits_AndClearsWithoutAReload()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantEntryComputer");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            Volatile.Write(ref unseen, 1);
            await harness.OpenAsync(deadline, baseUrl, "/", AnswerUnseen);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav .hatch-assistant-entry .hatch-assistant-mark");

            var waiting = await ReadAsync(harness, deadline, ReadBarScript);
            output.WriteLine($"waiting: {waiting}");
            // A mark with no word, right before Search and the same size as it.
            Assert.Equal("", waiting.GetProperty("lastText").GetString());
            Assert.True(waiting.GetProperty("hasGlyph").GetBoolean(), "the entry draws no mark: " + waiting);
            Assert.Equal("Assistant", waiting.GetProperty("title").GetString());
            Assert.True(waiting.GetProperty("order").GetBoolean(), "the entry is not ahead of Search and Track: " + waiting);
            Assert.Equal(waiting.GetProperty("searchSize")[0].GetDouble(), waiting.GetProperty("size")[0].GetDouble(), 0.5);
            Assert.Equal(waiting.GetProperty("searchSize")[1].GetDouble(), waiting.GetProperty("size")[1].GetDouble(), 0.5);
            // Off the page, at this width, the entry opens the panel: a button, with no address.
            Assert.Equal(JsonValueKind.Null, waiting.GetProperty("lastHref").ValueKind);
            Assert.Equal("BUTTON", waiting.GetProperty("tag").GetString());
            Assert.Equal(Waiting, waiting.GetProperty("name").GetString());
            Assert.True(waiting.GetProperty("markInside").GetBoolean(), "the mark is not inside the entry: " + waiting);
            Assert.True(IsLight(waiting.GetProperty("markFill").GetString()), "the mark is not white: " + waiting);
            Assert.False(waiting.GetProperty("overNew").GetBoolean(), "the entry runs over the New button: " + waiting);
            Assert.True(waiting.GetProperty("scroll").GetInt32() <= waiting.GetProperty("client").GetInt32(), "the page scrolls sideways: " + waiting);
            await Shot(harness, deadline, "computer-waiting");

            // A held runner marks the entry amber instead of white, and names it - ahead of the reply still waiting.
            Volatile.Write(ref holding, ["Nimbus"]);
            await deadline.BoundAsync("announcing a held runner", () => harness.Page!.EvaluateAsync("window.dispatchEvent(new Event('hatch:assistant-seen'))"));
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav .hatch-assistant-entry .hatch-assistant-mark--held");
            var (held, heldDark) = await ReadInBothSchemesAsync(harness, deadline, ReadBarScript);
            output.WriteLine($"held: {held}; dark: {heldDark}");
            Assert.Equal("Assistant, holding Nimbus", held.GetProperty("name").GetString());
            Assert.False(IsLight(held.GetProperty("markFill").GetString()), "the held mark is white: " + held);
            Assert.True(IsAmber(held.GetProperty("markFill").GetString()), "the held mark is not the bright amber in light: " + held);
            Assert.True(IsAmber(heldDark.GetProperty("markFill").GetString()), "the held mark is not the bright amber in dark: " + heldDark);
            await Shot(harness, deadline, "computer-held");

            // Given back, the mark switches back to white and the reply-waiting name returns.
            Volatile.Write(ref holding, []);
            await deadline.BoundAsync("announcing the runner given back", () => harness.Page!.EvaluateAsync("window.dispatchEvent(new Event('hatch:assistant-seen'))"));
            await harness.WaitForHiddenAsync(deadline, "nav.hatch-primary-nav .hatch-assistant-entry .hatch-assistant-mark--held");
            var backToWaiting = await ReadAsync(harness, deadline, ReadBarScript);
            output.WriteLine($"backToWaiting: {backToWaiting}");
            Assert.Equal(Waiting, backToWaiting.GetProperty("name").GetString());
            Assert.True(IsLight(backToWaiting.GetProperty("markFill").GetString()), "the mark did not go back to white: " + backToWaiting);

            // Pressed, it opens the panel and stays where it is; pressed again, it closes.
            var before = harness.Page!.Url;
            await harness.ClickAsync(deadline, "nav.hatch-primary-nav button.hatch-assistant-entry");
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav button.hatch-assistant-entry[aria-pressed=\"true\"]");
            Assert.Equal(before, harness.Page!.Url);
            await Shot(harness, deadline, "computer-open");
            await harness.ClickAsync(deadline, "nav.hatch-primary-nav button.hatch-assistant-entry");
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav button.hatch-assistant-entry[aria-pressed=\"false\"]");

            // On its own page the entry is a link, lit there, and under it.
            await harness.GoToAsync(deadline, "assistant");
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav a.hatch-assistant-entry[aria-current=\"page\"]");
            await harness.GoToAsync(deadline, "assistant/not-a-conversation");
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav a.hatch-assistant-entry[aria-current=\"page\"]");

            // The Assistant page says a reply has been seen; the bar reads the count again, with no reload.
            Volatile.Write(ref unseen, 0);
            await deadline.BoundAsync("announcing a seen reply", () => harness.Page!.EvaluateAsync("window.dispatchEvent(new Event('hatch:assistant-seen'))"));
            await harness.WaitForHiddenAsync(deadline, "nav.hatch-primary-nav .hatch-assistant-mark");
            var clear = await ReadAsync(harness, deadline, ReadBarScript);
            output.WriteLine($"clear: {clear}");
            Assert.False(clear.GetProperty("marked").GetBoolean());
            Assert.Equal("Assistant", clear.GetProperty("name").GetString());
            Assert.Equal("", clear.GetProperty("lastText").GetString());
            Assert.True(clear.GetProperty("lit").GetBoolean(), "not lit under /assistant: " + clear);
            await Shot(harness, deadline, "computer-clear");

            // At rest, on a page that is not the Assistant's, so the mark's own colours are what the bar shows.
            await harness.GoToAsync(deadline, "");
            await harness.WaitForVisibleAsync(deadline, "nav.hatch-primary-nav .hatch-assistant-entry");
            await Shot(harness, deadline, "computer-rest");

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheDesignGallery_ShowsTheHatchPeckAndAssistantMarks_AtTwentyFourAndNinetySix()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantMarksGallery");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/design/top-bar");
            await harness.WaitForVisibleAsync(deadline, ".design-marks--bar");

            var read = await ReadAsync(harness, deadline, """
                () => [...document.querySelectorAll('.design-marks')].map((strip) => ({
                  ground: strip.className,
                  marks: [...strip.querySelectorAll('figure')].map((f) => ({
                    caption: f.querySelector('figcaption').textContent.trim(),
                    height: f.querySelector('svg').getBoundingClientRect().height,
                    ink: getComputedStyle(f.querySelector('svg')).color,
                  })),
                }))
                """);
            output.WriteLine($"marks: {read}");
            Assert.Equal(2, read.GetArrayLength());
            foreach (var strip in read.EnumerateArray())
            {
                var captions = strip.GetProperty("marks").EnumerateArray().Select(m => m.GetProperty("caption").GetString()).ToArray();
                Assert.Equal(["Hatch, 24px", "Peck, 24px", "Assistant, 24px", "Hatch, 96px", "Peck, 96px", "Assistant, 96px"], captions);
                foreach (var mark in strip.GetProperty("marks").EnumerateArray().Where(m => m.GetProperty("caption").GetString()!.StartsWith("Assistant")))
                {
                    var size = mark.GetProperty("caption").GetString()!.Contains("96") ? 96 : 24;
                    Assert.Equal(size, mark.GetProperty("height").GetDouble(), 0.5);
                }
            }

            await deadline.BoundAsync("scrolling the marks into view", () => harness.Page!.EvaluateAsync("document.querySelector('.design-marks--bar').scrollIntoView({ block: 'start' })"));
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-marks-gallery-{scheme.ToString().ToLowerInvariant()}")}");
            }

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnAPhone_TheAssistantIsTheMenusFirstRow_AndTheMenuButtonCarriesTheMark()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("AssistantEntryPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            Volatile.Write(ref unseen, 1);
            await harness.OpenAsync(deadline, baseUrl, "/", AnswerUnseen);
            // The narrowest phone: with room, the Assistant and Search stay in the bar and not in the menu.
            await harness.SetViewportAsync(deadline, 320, 640);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, "header.hatch-topbar button[aria-label=\"Menu, a reply is waiting\"]");
            await Shot(harness, deadline, "phone-bar-waiting");

            await harness.ClickAsync(deadline, E2eHarness.MenuSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-main-menu a");
            var waiting = await ReadAsync(harness, deadline, ReadPhoneScript);
            output.WriteLine($"waiting: {waiting}");
            Assert.Equal("Menu, a reply is waiting", waiting.GetProperty("menuName").GetString());
            Assert.Equal("Settings and theme", waiting.GetProperty("gearName").GetString());
            Assert.False(waiting.GetProperty("gearMarked").GetBoolean(), "the gear is marked: " + waiting);
            Assert.True(waiting.GetProperty("shortestRow").GetDouble() >= 43.5, "a menu row is under 44px: " + waiting);
            Assert.True(waiting.GetProperty("menuMarked").GetBoolean(), "no mark on the menu button: " + waiting);
            Assert.True(waiting.GetProperty("menuMarkInside").GetBoolean(), "the menu button's mark is outside it: " + waiting);
            Assert.True(IsLight(waiting.GetProperty("menuMarkFill").GetString()), "the menu button's mark is not white: " + waiting);
            Assert.Equal("Assistant", waiting.GetProperty("firstRow").GetString());
            Assert.Equal("/assistant", waiting.GetProperty("firstHref").GetString());
            Assert.Equal(Waiting, waiting.GetProperty("firstName").GetString());
            Assert.True(waiting.GetProperty("firstMarked").GetBoolean(), "no mark on the Assistant row: " + waiting);
            Assert.Equal("Search", waiting.GetProperty("secondRow").GetString());
            Assert.True(waiting.GetProperty("scroll").GetInt32() <= waiting.GetProperty("client").GetInt32(), "the page scrolls sideways: " + waiting);
            await Shot(harness, deadline, "phone-menu-waiting");

            // A held runner marks the menu button and the row amber instead, and names it - ahead of the reply still waiting.
            Volatile.Write(ref holding, ["Nimbus"]);
            await deadline.BoundAsync("announcing a held runner", () => harness.Page!.EvaluateAsync("window.dispatchEvent(new Event('hatch:assistant-seen'))"));
            await harness.WaitForVisibleAsync(deadline, "header.hatch-topbar button[aria-label=\"Menu, a runner is held\"]");
            var (held, heldDark) = await ReadInBothSchemesAsync(harness, deadline, ReadPhoneScript);
            output.WriteLine($"held: {held}; dark: {heldDark}");
            Assert.Equal("Menu, a runner is held", held.GetProperty("menuName").GetString());
            Assert.False(IsLight(held.GetProperty("menuMarkFill").GetString()), "the menu button's held mark is white: " + held);
            Assert.True(IsAmber(held.GetProperty("menuMarkFill").GetString()), "the menu button's held mark is not the bright amber in light: " + held);
            Assert.True(IsAmber(heldDark.GetProperty("menuMarkFill").GetString()), "the menu button's held mark is not the bright amber in dark: " + heldDark);
            Assert.Equal("Assistant, holding Nimbus", held.GetProperty("firstName").GetString());
            await Shot(harness, deadline, "phone-menu-held");

            // Given back, the menu button and the row go back to the reply-waiting state.
            Volatile.Write(ref holding, []);
            await deadline.BoundAsync("announcing the runner given back", () => harness.Page!.EvaluateAsync("window.dispatchEvent(new Event('hatch:assistant-seen'))"));
            await harness.WaitForVisibleAsync(deadline, "header.hatch-topbar button[aria-label=\"Menu, a reply is waiting\"]");

            // Pressed, it goes to the page.
            await harness.ClickAsync(deadline, ".hatch-main-menu a");
            await deadline.BoundAsync("reaching the page", () => harness.Page!.WaitForURLAsync("**/assistant"));

            // Seen: the menu button and the row go plain, with no reload.
            Volatile.Write(ref unseen, 0);
            await deadline.BoundAsync("announcing a seen reply", () => harness.Page!.EvaluateAsync("window.dispatchEvent(new Event('hatch:assistant-seen'))"));
            await harness.WaitForVisibleAsync(deadline, "header.hatch-topbar button[aria-label=\"Menu\"]");
            await harness.ClickAsync(deadline, E2eHarness.MenuSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-main-menu a");
            var clear = await ReadAsync(harness, deadline, ReadPhoneScript);
            output.WriteLine($"clear: {clear}");
            Assert.False(clear.GetProperty("menuMarked").GetBoolean());
            Assert.False(clear.GetProperty("firstMarked").GetBoolean());
            Assert.Equal(JsonValueKind.Null, clear.GetProperty("firstName").ValueKind);
            Assert.Equal("Assistant", clear.GetProperty("firstRow").GetString());
            await Shot(harness, deadline, "phone-menu-clear");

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
}
