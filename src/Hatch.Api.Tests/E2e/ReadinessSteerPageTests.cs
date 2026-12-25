using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3952's acceptance, rendered: the Steer side of Readiness, every area of the projects in scope as one row each. Run
/// at the desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, against the real API serving
/// the built bundle.
///
/// <para><c>ONE</c> has one area with a goal past its day, two numbers and an ask under way, on a ladder; <c>CLB</c> one
/// area climbing, its epic filed; <c>HUN</c> a hundred areas, a heading among them; <c>THO</c> a thousand; <c>NIL</c>
/// none. The switch and the address are pressed,
/// the rows read and saved in both themes, the thousand scrolled to its end, and the empty words read. Keyboard order is
/// checked in Chromium, since WebKit's Tab passes links by.</para>
///
/// <para>HA-4083's: the waiting pitches at the list's foot are read and decided there, alone and together, and an old
/// <c>/pitches</c> link lands on its pitch.</para>
///
/// <para>HA-4081's: a link opens narrowed and ordered, a narrowing that matches nothing is cleared in one press, and, on a
/// host of its own, the local person saves, renames and removes a view and picks the one the page opens at.</para>
/// </summary>
public class ReadinessSteerPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 240;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Rows = ".hatch-steer-row";
    private const string Report = ".hatch-page-header__switch button:text-is(\"Report\")";
    private const string Steer = ".hatch-page-header__switch button:text-is(\"Steer\")";
    private const string Pressed = ".hatch-page-header__switch button[aria-pressed=\"true\"]";
    private const string Empty = "No project in scope has an area yet.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string ReadScript = """
        () => {
          const t = (el) => el.textContent.replace(/\s+/g, ' ').trim();
          const presses = [...document.querySelectorAll(
            '.hatch-steer-list a, .hatch-steer-list button, .hatch-steer-more button, .hatch-page-header__switch button, '
            + '.hatch-steer-bar button, .hatch-steer-bar label.hatch-facet, .hatch-steer-bar input')];
          return {
            rows: [...document.querySelectorAll('.hatch-steer-row')].map((r) => ({
              name: t(r.querySelector('.hatch-steer-row__name')),
              text: t(r),
              under: r.classList.contains('hatch-steer-row--under'),
              heading: r.classList.contains('hatch-steer-row--heading'),
              left: r.getBoundingClientRect().left,
            })),
            drawn: document.querySelectorAll('.hatch-steer-row__meta:not([hidden])').length,
            offset: Math.abs(document.querySelector('.hatch-steer-list').getBoundingClientRect().left
              - document.querySelector('.hatch-page-header').getBoundingClientRect().left),
            projects: [...document.querySelectorAll('.hatch-steer-project__head')].map(t),
            more: [...document.querySelectorAll('.hatch-steer-more')].map(t).join(''),
            short: presses.filter((p) => p.getBoundingClientRect().height < 43.5).map((p) => t(p)),
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryArea_ReadsAsOneRow_AtTheDesktopProfile() => RunAsync("ReadinessSteerDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryArea_ReadsAsOneRow_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessSteerPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AView_IsKeptAndOpensThePage_AtTheDesktopProfile() => RunViewsAsync("ReadinessSteerViewsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AView_IsKeptAndOpensThePage_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunViewsAsync("ReadinessSteerViewsPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunViewsAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var filed = await deadline.BoundAsync("filing the projects", () => FileAsync(baseUrl));
            await deadline.BoundAsync("seeding the areas", () => SeedAsync(harness.Services, filed));

            await harness.OpenAsync(deadline, baseUrl, "/readiness?scope=ONE");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");

            // Saved under the narrowing's own words, or another name.
            await harness.ClickAsync(deadline, Chip("At rest"));
            await ExpectAddressAsync(harness, deadline, "filter=at-rest", true);
            await OpenViewsAsync(harness, deadline);
            await ExpectTextAsync(harness, deadline, $"{Item}[aria-current=\"true\"]", "At rest");
            await harness.ClickAsync(deadline, $"{Item}:text-is(\"Save current view\")");
            await deadline.BoundAsync("the name it offers", () => Assertions.Expect(harness.Page!.Locator(NameBox)).ToHaveValueAsync("At rest"));
            await harness.FillAsync(deadline, NameBox, "Quiet ones");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await ExpectTextAsync(harness, deadline, ViewName, "Quiet ones");

            await OpenViewsAsync(harness, deadline);
            await harness.ClickAsync(deadline, $"{Item}:text-is(\"Rename Quiet ones\")");
            await harness.FillAsync(deadline, NameBox, "Still ones");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await ExpectTextAsync(harness, deadline, ViewName, "Still ones");

            // The chosen view opens on a bare address.
            await OpenViewsAsync(harness, deadline);
            await harness.ClickAsync(deadline, $"{Item}:text-is(\"Open the page at this one\")");
            await OpenViewsAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, $"{Named("Still ones")} .hatch-steer-bar__opens");
            await AssertNoSidewaysScrollAsync(harness, deadline);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-views-{profileName}");
            await harness.PressKeyAsync(deadline, "Escape");

            await harness.GoToAsync(deadline, "/readiness?scope=ONE");
            await ExpectAddressAsync(harness, deadline, "filter=at-rest", true);
            await ExpectTextAsync(harness, deadline, ViewName, "Still ones");

            // A built-in one too. It matches nothing here, and Clear stays cleared, a change of side included.
            await OpenViewsAsync(harness, deadline);
            await harness.ClickAsync(deadline, Named("Climbing"));
            await ExpectAddressAsync(harness, deadline, "filter=climbing", true);
            await OpenViewsAsync(harness, deadline);
            await harness.ClickAsync(deadline, $"{Item}:text-is(\"Open the page at this one\")");
            await OpenViewsAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, $"{Named("Climbing")} .hatch-steer-bar__opens");
            await harness.GoToAsync(deadline, "/readiness?scope=ONE");
            await harness.WaitForVisibleAsync(deadline, "text=No area matches Climbing.");
            await ExpectAddressAsync(harness, deadline, "filter=climbing", true);
            await harness.ClickAsync(deadline, ".hatch-empty button:text-is(\"Clear\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await ExpectAddressAsync(harness, deadline, "filter=", false);
            await harness.ClickAsync(deadline, Report);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.ClickAsync(deadline, Steer);
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await ExpectAddressAsync(harness, deadline, "filter=", false);

            // Removed.
            await OpenViewsAsync(harness, deadline);
            await harness.ClickAsync(deadline, Named("Still ones"));
            await ExpectTextAsync(harness, deadline, ViewName, "Still ones");
            await OpenViewsAsync(harness, deadline);
            await harness.ClickAsync(deadline, $"{Item}:text-is(\"Remove Still ones\")");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Remove it\")");
            await ExpectTextAsync(harness, deadline, ViewName, "At rest");
            await deadline.BoundAsync("the view gone", () => Assertions.Expect(harness.Page!.Locator(Named("Still ones"))).ToHaveCountAsync(0));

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

    private const string Item = "button.hatch-steer-bar__item";
    private const string Dialog = "[aria-modal=\"true\"]";
    private const string NameBox = "input[aria-label=\"View's name\"]";
    private const string ViewName = ".hatch-steer-bar__view-name";

    private static string Chip(string words) => $".hatch-steer-bar__filters button:text-is(\"{words}\")";

    /// <summary>A view's own row in the open picker.</summary>
    private static string Named(string words) => $"{Item}:has(> span:text-is(\"{words}\"))";

    private static Task OpenViewsAsync(E2eHarness harness, Deadline deadline) =>
        harness.ClickAsync(deadline, "button.hatch-steer-bar__view");

    private static Task ExpectAddressAsync(E2eHarness harness, Deadline deadline, string part, bool there) =>
        harness.WaitForFunctionAsync(
            deadline, $"the address {(there ? "naming" : "without")} {part}",
            "([part, there]) => window.location.search.includes(part) === there", new object[] { part, there });

    private static async Task AssertNoSidewaysScrollAsync(E2eHarness harness, Deadline deadline) =>
        Assert.True(await harness.EvaluateAsync<bool>(
            deadline, "reading the width", "() => document.documentElement.scrollWidth <= window.innerWidth"),
            "the page scrolls sideways");

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var phone = profile is not null;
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
            var filed = await deadline.BoundAsync("filing the projects", () => FileAsync(baseUrl));
            var first = await deadline.BoundAsync("seeding the areas", () => SeedAsync(harness.Services, filed));

            var visits = 0;
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?scope=ONE", context =>
            {
                context.Request += (_, request) =>
                {
                    if (request.Method == "PUT" && request.Url.EndsWith("/api/me/visits/readiness", StringComparison.Ordinal))
                        Interlocked.Increment(ref visits);
                };
                return Task.CompletedTask;
            });

            // The page opens on Steer, and one area is one row with every fact of it.
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await ExpectTextAsync(harness, deadline, Pressed, "Steer");
            var one = await ReadAsync(harness, deadline);
            var row = Assert.Single(one.Rows);
            Assert.Contains("Alerts", row.Text);
            Assert.Contains("Level 0", row.Text);
            Assert.Contains($"Goal: Level 6 by {filed.GoalDay}, past its day", row.Text);
            Assert.Contains("At rest", row.Text);
            Assert.Contains("Waits on you", row.Text);
            Assert.Contains("visits 1,204 +12% 7d, +34% 28d", row.Text);
            Assert.Contains("$0", row.Text);
            Assert.Contains("moved 3 days ago", row.Text);
            if (phone)
            {
                Assert.DoesNotContain("Waits on you:", row.Text.Split("More")[0]);
                // The card keeps the first number by name, sales, and visits waits behind More.
                await deadline.BoundAsync("sales on the card", () => Assertions.Expect(harness.Page!.Locator("text=sales 96")).ToBeVisibleAsync());
                await deadline.BoundAsync("visits behind More", () => Assertions.Expect(harness.Page!.Locator("text=visits 1,204")).ToBeHiddenAsync());
                await harness.ClickAsync(deadline, ".hatch-steer-row__more-press");
                await deadline.BoundAsync("visits under More", () => Assertions.Expect(harness.Page!.Locator("text=visits 1,204")).ToBeVisibleAsync());
                await deadline.BoundAsync("its why", () => Assertions.Expect(harness.Page!.Locator("text=Its goal's day has passed.")).ToBeVisibleAsync());
                await deadline.BoundAsync("its ask", () => Assertions.Expect(harness.Page!.Locator($".hatch-steer-row__more a:text-is(\"{filed.Ask}\")")).ToBeVisibleAsync());
                one = await ReadAsync(harness, deadline);
                Assert.Empty(one.Short);
            }
            else
            {
                Assert.Contains("Waits on you: Its goal's day has passed.", row.Text);
                Assert.Contains("sales 96 -4% 7d", row.Text);
                Assert.Contains($"Shaping: {filed.Ask}", row.Text);
            }

            AssertFits(one);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-one-{profileName}");
            Assert.Equal(0, visits);

            // The switch writes the address, and only the report records a visit.
            await harness.ClickAsync(deadline, Report);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            Assert.Contains("view=report", harness.Page!.Url);
            await ExpectTextAsync(harness, deadline, Pressed, "Report");
            await deadline.BoundAsync("recording the visit", async () =>
            {
                while (Volatile.Read(ref visits) == 0) await Task.Delay(50);
            });

            // The report's print leaves the switch off.
            await deadline.BoundAsync("printing the page", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Print }));
            await deadline.BoundAsync("reading the print", () => Assertions.Expect(harness.Page!.Locator(".hatch-page-header__switch")).ToBeHiddenAsync());
            await deadline.BoundAsync("back to the screen", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Screen }));

            await harness.ClickAsync(deadline, Steer);
            await harness.WaitForVisibleAsync(deadline, Rows);
            Assert.DoesNotContain("view=", harness.Page!.Url);

            // An old link to an area, a pace or a since date still opens the chart.
            foreach (var old in new[] { $"area={first}", "pace=ONE", "since=2026-01-01T00:00:00Z" })
            {
                await harness.GoToAsync(deadline, $"/portfolio?scope=ONE&{old}");
                await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            }

            // Pressing a row, its line or its name, opens that area on the chart, and Back returns.
            await harness.GoToAsync(deadline, "/portfolio?scope=ONE");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await harness.ClickAsync(deadline, ".hatch-steer-row__meta");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{first}");
            Assert.Contains($"area={first}", harness.Page!.Url);
            await deadline.BoundAsync("going back", () => harness.Page!.GoBackAsync());
            await harness.WaitForVisibleAsync(deadline, Rows);
            await harness.ClickAsync(deadline, ".hatch-steer-row__name");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{first}");

            // A climb says where it is going and links the work in flight.
            await harness.GoToAsync(deadline, "/portfolio?scope=CLB");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var climbing = await ReadAsync(harness, deadline);
            Assert.Contains("Climbing to 1", Assert.Single(climbing.Rows).Text);
            await ExpectTextAsync(harness, deadline, $".hatch-steer-row__line a.hatch-steer-key[href=\"/issues/{filed.Climb}\"]", filed.Climb);
            AssertFits(climbing);
            if (phone) Assert.Empty(climbing.Short);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-climbing-{profileName}");

            // A hundred areas: every one a row, in order, a heading saying so and the area under it indented.
            await harness.GoToAsync(deadline, "/portfolio?scope=HUN");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var hundred = await ReadAsync(harness, deadline);
            Assert.Equal(100, hundred.Rows.Length);
            Assert.Equal("area 1", hundred.Rows[0].Name);
            Assert.True(hundred.Rows[1].Heading);
            Assert.Contains("Heading, no level of its own", hundred.Rows[1].Text);
            Assert.True(hundred.Rows[2].Under);
            Assert.Equal("area 3, under area 2", hundred.Rows[2].Name);
            Assert.True(hundred.Rows[2].Left > hundred.Rows[1].Left, "the area under a heading is not indented");
            Assert.Contains("TRL 0", hundred.Rows[0].Text);
            Assert.Contains("No goal set", hundred.Rows[0].Text);
            Assert.Equal("", hundred.More);
            AssertFits(hundred);
            if (phone) Assert.Empty(hundred.Short);
            else await AssertTabOrderAsync(harness, deadline);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-hundred-{profileName}");

            // Several projects head their rows.
            await harness.GoToAsync(deadline, "/portfolio?scope=ONE,HUN");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var both = await ReadAsync(harness, deadline);
            Assert.Equal(101, both.Rows.Length);
            Assert.Equal(2, both.Projects.Length);
            Assert.Contains("HUN", both.Projects[0]);
            Assert.Contains("ONE", both.Projects[1]);

            // A thousand: a page at first, fewer rows drawn than held, and scrolling reaches every one.
            await harness.GoToAsync(deadline, "/portfolio?scope=THO");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var thousand = await ReadAsync(harness, deadline);
            Assert.Equal(200, thousand.Rows.Length);
            Assert.True(thousand.Drawn < thousand.Rows.Length, $"{thousand.Drawn} of {thousand.Rows.Length} rows are drawn");
            Assert.Equal("200 of 1,000 areas · Show more", thousand.More);

            for (var held = 200; held < 1000; held += 200)
            {
                await harness.EvaluateAsync<bool>(
                    deadline, "scrolling to the press", "() => { document.querySelector('.hatch-steer-more').scrollIntoView(); return true; }");
                await harness.WaitForFunctionAsync(
                    deadline, $"reading past {held}", "(held) => document.querySelectorAll('.hatch-steer-row').length > held", held);
            }

            await harness.EvaluateAsync<bool>(
                deadline, "scrolling to the last row",
                "() => { [...document.querySelectorAll('.hatch-steer-row')].at(-1).scrollIntoView(); return true; }");
            await harness.WaitForFunctionAsync(
                deadline, "drawing the last row", "() => !!document.querySelector('.hatch-steer-row:last-of-type .hatch-steer-row__meta')");
            var all = await ReadAsync(harness, deadline);
            Assert.Equal(1000, all.Rows.Length);
            Assert.Equal("area 1000", all.Rows[^1].Name);
            Assert.Equal("", all.More);
            Assert.True(all.Drawn < all.Rows.Length, $"{all.Drawn} of {all.Rows.Length} rows are drawn");
            AssertFits(all);
            output.WriteLine($"{profileName}: {all.Drawn} of {all.Rows.Length} rows drawn after scrolling");

            // A link reopens its view: the search in the box, its rows naming what they are under.
            await harness.GoToAsync(deadline, "/readiness?scope=HUN&search=area+3");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var found = await ReadAsync(harness, deadline);
            Assert.Equal(11, found.Rows.Length);
            Assert.Contains("under area 2", found.Rows[0].Text);
            Assert.DoesNotContain(found.Rows, r => r.Under);
            await deadline.BoundAsync("the search in the box", () => Assertions.Expect(harness.Page!.Locator(".hatch-steer-bar__search")).ToHaveValueAsync("area 3"));
            AssertFits(found);
            if (phone) Assert.Empty(found.Short);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-narrowed-{profileName}");

            // A chip changes the address. Nothing matches, the page says so, and one press brings the list back.
            await harness.ClickAsync(deadline, Chip("Waiting on me"));
            await ExpectAddressAsync(harness, deadline, "filter=waiting-on-person", true);
            await harness.WaitForVisibleAsync(deadline, "text=No area matches Waiting on me, search \"area 3\".");
            await SaveThemesAsync(harness, deadline, $"readiness-steer-nothing-{profileName}");
            await harness.ClickAsync(deadline, ".hatch-empty button:text-is(\"Clear\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row--under");
            await ExpectAddressAsync(harness, deadline, "filter=", false);
            await ExpectAddressAsync(harness, deadline, "search=", false);
            await deadline.BoundAsync("the box emptied", () => Assertions.Expect(harness.Page!.Locator(".hatch-steer-bar__search")).ToHaveValueAsync(""));

            // The box writes what is typed.
            await harness.FillAsync(deadline, ".hatch-steer-bar__search", "area 99");
            await ExpectAddressAsync(harness, deadline, "search=area+99", true);
            await harness.WaitForFunctionAsync(deadline, "one row found", "() => document.querySelectorAll('.hatch-steer-row').length === 1");

            // A link reads the pages it names.
            await harness.GoToAsync(deadline, "/readiness?scope=THO&pages=3");
            await harness.WaitForFunctionAsync(deadline, "reading three pages", "() => document.querySelectorAll('.hatch-steer-row').length >= 600");
            Assert.Equal(600, (await ReadAsync(harness, deadline)).Rows.Length);
            await ExpectAddressAsync(harness, deadline, "pages=3", true);

            // Level order is no tree: no row is indented.
            await harness.GoToAsync(deadline, "/readiness?scope=HUN&order=level&desc=true");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var byLevel = await ReadAsync(harness, deadline);
            Assert.Equal(100, byLevel.Rows.Length);
            Assert.DoesNotContain(byLevel.Rows, r => r.Under);
            Assert.Single(byLevel.Rows.Select(r => r.Left).Distinct());
            AssertFits(byLevel);

            // A scope with no area says so.
            await harness.GoToAsync(deadline, "/portfolio?scope=NIL");
            await harness.WaitForVisibleAsync(deadline, $"text={Empty}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-steer-empty-{profileName}")}");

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
    public Task Proposals_AreDecidedInTheList_AtTheDesktopProfile() => RunProposalsAsync("ReadinessSteerProposalsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Proposals_AreDecidedInTheList_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunProposalsAsync("ReadinessSteerProposalsPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-4083: the waiting pitches at the list's foot, one opened and decided there, two decided together, and an old
    /// <c>/pitches?pitch=</c> link. <c>PIT</c>'s ladder has a level with the design mark and <c>LAD</c>'s has none, so a
    /// yes with design on both is refused for LAD's pitch and written for neither.
    /// </summary>
    private async Task RunProposalsAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var phone = profile is not null;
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
            var gamma = await deadline.BoundAsync("filing the pitches", () => FileProposalsAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?scope=PIT,LAD");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-proposal__about");
            var page = harness.Page!;
            var head = page.Locator(".hatch-steer-proposals__head");
            var titles = page.Locator(".hatch-steer-proposal__title");
            var held = page.Locator(phone ? "[aria-modal=\"true\"]" : ".hatch-steer-proposals__open");
            var card = held.Locator(".hatch-pitch-card");

            ILocator Press(ILocator within, string label) =>
                within.GetByRole(AriaRole.Button, new() { Name = label, Exact = true });

            ILocator Row(string title) => page.Locator(".hatch-steer-proposal").Filter(new() { HasText = title });

            // The foot of the list: every waiting pitch, after the last area.
            await deadline.BoundAsync("reading the head", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 3 waiting"));
            await deadline.BoundAsync("counting the rows", () => Assertions.Expect(titles).ToHaveCountAsync(3));
            Assert.True(await harness.EvaluateAsync<bool>(
                deadline, "placing the proposals",
                "() => document.querySelector('[aria-label=\"Areas\"]').getBoundingClientRect().bottom <= document.querySelector('.hatch-steer-proposals__head').getBoundingClientRect().top"),
                "the proposals do not follow the areas");
            await AssertProposalPressesAsync(harness, deadline, phone);
            await SaveThemesAsync(harness, deadline, fullPage: true, name: $"readiness-steer-proposals-foot-{profileName}");

            // One row opened and decided.
            await deadline.BoundAsync("opening the first", () => titles.Filter(new() { HasText = "Alpha idea" }).ClickAsync());
            await ExpectAddressAsync(harness, deadline, "pitch=", true);
            await deadline.BoundAsync("reading its card", () => Assertions.Expect(card.Locator(".hatch-pitch-title")).ToHaveTextAsync("Alpha idea"));
            await deadline.BoundAsync("reading what a yes will do", () => Assertions.Expect(card.Locator(".hatch-pitch-yes-words")).ToContainTextAsync("makes this an area"));
            await AssertNoSidewaysScrollAsync(harness, deadline);
            await SaveThemesAsync(harness, deadline, fullPage: !phone, name: $"readiness-steer-proposals-open-{profileName}");
            await deadline.BoundAsync("pressing No", () => Press(card, "No").ClickAsync());
            await deadline.BoundAsync("reading two left", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 2 waiting"));
            await ExpectAddressAsync(harness, deadline, "pitch=", false);

            // Two decided together: one ladder has no design level, so nothing is written and the refusal names its pitch.
            await deadline.BoundAsync("ticking the second", () => Row("Beta idea").Locator("input[type=checkbox]").CheckAsync());
            await deadline.BoundAsync("ticking the third", () => Row("Gamma idea").Locator("input[type=checkbox]").CheckAsync());
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Decide\")");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__choice:has-text(\"Yes, with design\")");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__form button:text-is(\"Write\")");
            var outcome = page.Locator(".hatch-steer-outcome");
            await deadline.BoundAsync("reading the refusal", () =>
                Assertions.Expect(outcome).ToContainTextAsync("Nothing was written. “Gamma idea”: LAD's ladder has no level that files work with the design mark"));
            await deadline.BoundAsync("nothing written", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 2 waiting"));
            await deadline.BoundAsync("both still ticked", () => Assertions.Expect(page.Locator(".hatch-steer-row--ticked")).ToHaveCountAsync(2));
            await AssertProposalPressesAsync(harness, deadline, phone);
            await SaveThemesAsync(harness, deadline, fullPage: true, name: $"readiness-steer-proposals-refused-{profileName}");

            await harness.ClickAsync(deadline, ".hatch-steer-outcome button:text-is(\"Decide the other 1\")");
            await deadline.BoundAsync("reading one changed", () => Assertions.Expect(outcome).ToContainTextAsync("1 changed"));
            await deadline.BoundAsync("reading one left", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 1 waiting"));
            await deadline.BoundAsync("the refused still ticked", () => Assertions.Expect(page.Locator(".hatch-steer-row--ticked")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("Gamma idea")));

            // An old link lands on the pitch: under its row at a desk, in place of the queue on a phone.
            await harness.GoToAsync(deadline, $"/pitches?pitch={gamma}");
            var landed = page.Locator(phone ? ".hatch-pitch-one .hatch-pitch-card" : ".hatch-steer-proposals__open .hatch-pitch-card");
            await deadline.BoundAsync("reading the pitch landed on", () => Assertions.Expect(landed.Locator(".hatch-pitch-title")).ToHaveTextAsync("Gamma idea"));
            Assert.Contains($"/portfolio?filter=has-proposal&pitch={gamma}", page.Url);
            await AssertNoSidewaysScrollAsync(harness, deadline);
            await SaveThemesAsync(harness, deadline, fullPage: true, name: $"readiness-steer-proposals-landed-{profileName}");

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

    /// <summary>A phone's presses on the proposal rows, the bar over them and a refusal under it are at least 44px tall.</summary>
    private static async Task AssertProposalPressesAsync(E2eHarness harness, Deadline deadline, bool phone)
    {
        await AssertNoSidewaysScrollAsync(harness, deadline);
        if (!phone) return;
        var short_ = await harness.EvaluateAsync<string[]>(
            deadline, "measuring the presses",
            "() => [...document.querySelectorAll('.hatch-steer-proposal__title, .hatch-steer-proposal .hatch-steer-row__tick, .hatch-steer-bulk button, .hatch-steer-outcome button')]"
            + ".filter((p) => p.getBoundingClientRect().height < 43.5).map((p) => p.textContent.trim())");
        Assert.Empty(short_);
    }

    /// <summary>Two laddered projects, one area in the first, and a pitch or two put to each. Answers LAD's pitch.</summary>
    private static async Task<long> FileProposalsAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var designed = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PIT", "With design"));
        var plain = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LAD", "Without design"));
        await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{designed.Id}/areas", new("Alerts"));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        foreach (var (project, design) in new[] { (designed, true), (plain, false) })
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = project.Id, Stages = "{}", Version = 1, UpdatedAt = DateTimeOffset.UtcNow, UpdatedBy = "Ada",
                Levels = JsonSerializer.Serialize(
                    new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard", Files: LadderFiles.Epic, Design: design) }, LadderWrites.Json),
            });
        await db.SaveChangesAsync();

        await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(designed.Id, "Alpha idea", "The first idea."));
        await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(designed.Id, "Beta idea", "The second idea."));
        var gamma = await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(plain.Id, "Gamma idea", "The third idea."));

        return gamma.Id;
    }

    /// <summary>Tab goes from the first row's tick down the rows' names in reading order, each with a focus that shows.
    /// The other rows' ticks come between, and <see cref="ReadinessSteerBulkChangeTests"/> reads those.</summary>
    private static async Task AssertTabOrderAsync(E2eHarness harness, Deadline deadline)
    {
        await deadline.BoundAsync("focusing the first tick", () => harness.Page!.Locator(".hatch-steer-row__tick input").First.FocusAsync());
        foreach (var expected in new[] { "area 1", "area 2", "area 3, under area 2", "area 4" })
        {
            await harness.PressKeyAsync(deadline, "Tab");
            if (await harness.EvaluateAsync<bool>(deadline, "asking for a tick", "() => document.activeElement.type === 'checkbox'"))
                await harness.PressKeyAsync(deadline, "Tab");
            var focused = await harness.EvaluateAsync<string>(
                deadline, "reading the focus",
                "() => document.activeElement.textContent.trim() + '|' + getComputedStyle(document.activeElement).outlineStyle");
            Assert.StartsWith(expected + "|", focused);
            Assert.DoesNotContain("|none", focused);
        }
    }

    private static void AssertFits(PageRead read)
    {
        Assert.True(read.Scroll <= read.Inner + 0.5, $"the page scrolls sideways: {read.Scroll} in {read.Inner}");
        Assert.True(read.Offset <= 0.5, $"the list stands {read.Offset}px off the heading");
    }

    private static Task<PageRead> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<PageRead>(deadline, "reading the rows", ReadScript);

    private static Task ExpectTextAsync(E2eHarness harness, Deadline deadline, string selector, string text) =>
        deadline.BoundAsync($"reading {selector}", () => Assertions.Expect(harness.Page!.Locator(selector)).ToHaveTextAsync(text));

    private async Task SaveThemesAsync(E2eHarness harness, Deadline deadline, string name, bool fullPage = false)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme",
                "(theme) => { document.documentElement.setAttribute('data-theme', theme); window.scrollTo(0, 0); return true; }",
                theme);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the page to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            var label = $"{name}-{theme}";
            output.WriteLine($"saved {await (fullPage ? harness.FullPageScreenshotAsync(deadline, label) : harness.ScreenshotAsync(deadline, label))}");
        }
    }

    /// <param name="GoalDay">The goal's day, as the row writes it.</param>
    /// <param name="Ask">The key of the ticket shaping ONE's area.</param>
    /// <param name="Climb">The key of the epic CLB's climb filed.</param>
    private sealed record Filed(int One, int Hundred, int Thousand, string Ask, DateOnly By, int Climbing, string Climb)
    {
        public string GoalDay => By.ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    }

    private static async Task<Filed> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var one = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ONE", "One area"));
        var hundred = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("HUN", "A hundred areas"));
        var thousand = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("THO", "A thousand areas"));
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NIL", "No areas"));
        var ask = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(one.Id, "task", "Shape the next levels", null, null, null, null));

        var climbing = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CLB", "Climbing"));
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(climbing.Id, "epic", "The work of level 1", null, null, null, null));

        // A day in March, so no month is written two ways by two runtimes.
        var by = new DateOnly(DateTime.UtcNow.Year - 1, 3, 15);

        return new(one.Id, hundred.Id, thousand.Id, ask.Key, by, climbing.Id, epic.Key);
    }

    /// <summary>Writes the areas and what their rows draw straight into <see cref="HatchContext"/>. Answers ONE's area.</summary>
    private static async Task<long> SeedAsync(IServiceProvider services, Filed filed)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var alerts = new EfHatchArea
        {
            ProjectId = filed.One, Position = 1, Name = "Alerts", CreatedBy = "Ada", CreatedAt = now.AddDays(-3), UpdatedAt = now,
            GoalLevel = 6, GoalBy = filed.By,
        };
        db.Areas.Add(alerts);
        var hundred = ReadCostSeed.AreaRows(filed.Hundred, 100, "Ada", now.AddDays(-30));
        var thousand = ReadCostSeed.AreaRows(filed.Thousand, 1000, "Ada", now.AddDays(-30));
        db.Areas.AddRange(hundred);
        db.Areas.AddRange(thousand);
        await db.SaveChangesAsync();

        // An area with one under it and nothing of its own is a heading.
        hundred[2].ParentId = hundred[1].Id;
        hundred[2].Position = 1;

        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = filed.One, Stages = "{}", Version = 1, UpdatedAt = now, UpdatedBy = "Ada",
            Levels = JsonSerializer.Serialize(new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard") }, LadderWrites.Json),
        });
        var search = new EfHatchArea
        {
            ProjectId = filed.Climbing, Position = 1, Name = "Search", CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now, GoalLevel = 3,
        };
        db.Areas.Add(search);
        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = filed.Climbing, Stages = "{}", Version = 1, UpdatedAt = now, UpdatedBy = "Ada",
            Levels = JsonSerializer.Serialize(
                Enumerable.Range(1, 3).ToDictionary(
                    level => level.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    level => new LadderLevelDto(Files: LadderFiles.Epic, Capabilities: [new LadderCapabilityDto(null, $"standard {level}", null)])),
                LadderWrites.Json),
        });
        await db.SaveChangesAsync();
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = filed.Climbing, AreaId = search.Id, RaisedByName = "Ada", StartedAt = now.AddDays(-1),
        };
        db.AreaClimbs.Add(climb);
        await db.SaveChangesAsync();
        // The level's issue is filed and open, and a capability at it does not hold yet: the climb goes on there.
        var work = db.Issues.Single(i => i.ProjectId == filed.Climbing);
        db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = work.Id, ProjectId = filed.Climbing, AreaId = search.Id, Level = 1, FiledAt = now.AddDays(-1),
        });
        db.Capabilities.Add(new EfHatchCapability
        {
            IssueId = work.Id, Position = 1, Statement = "Search answers", HowToTell = "look", AreaId = search.Id, Level = 1,
            CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now,
        });

        db.AreaLevels.Add(new EfHatchAreaLevel { ProjectId = filed.One, AreaId = alerts.Id, Level = 0, At = now.AddDays(-3), Cause = AreaLevelCause.Added });
        var ask = db.Issues.Single(i => i.ProjectId == filed.One);
        db.AreaShapings.Add(new EfHatchAreaShaping
        {
            ProjectId = filed.One, AreaId = alerts.Id, RequestedBy = "Ada", RequestedAt = now.AddDays(-1), IssueId = ask.Id, FiledAt = now.AddDays(-1),
        });

        EfHatchAreaNumber Number(string name, int daysAgo, decimal value) => new()
        {
            ProjectId = filed.One, AreaId = alerts.Id, Name = name, Day = today.AddDays(-daysAgo), Value = value, PostedBy = "Ada", PostedAt = now,
        };
        db.AreaNumbers.AddRange(
            Number("visits", 0, 1204), Number("visits", 7, 1075), Number("visits", 28, 899),
            Number("sales", 0, 96), Number("sales", 7, 100));
        await db.SaveChangesAsync();

        return alerts.Id;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";

        public string Text { get; set; } = "";

        public bool Under { get; set; }

        public bool Heading { get; set; }

        public double Left { get; set; }
    }

    private sealed class PageRead
    {
        public Row[] Rows { get; set; } = [];

        public int Drawn { get; set; }

        public double Offset { get; set; }

        public string[] Projects { get; set; } = [];

        public string More { get; set; } = "";

        public string[] Short { get; set; } = [];

        public double Inner { get; set; }

        public double Scroll { get; set; }
    }
}
