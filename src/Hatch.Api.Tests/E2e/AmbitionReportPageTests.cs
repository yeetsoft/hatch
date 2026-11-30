using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2885's acceptance, rendered: the Ambitions page's <c>Steer | Report</c>
/// switch and the report's sheet. <c>/ambitions?view=report</c> is opened in
/// the light theme and the dark one and read - the part pressed, the
/// masthead's words, the sheet and its band - with Steer's reads and its visit
/// not made. Steer and Report are then pressed and Back used, reading the
/// address each time, and the masthead is read for one project in scope, with
/// its logo, and for several. Run at the desktop viewport in Chromium and at
/// the <c>iPhone 14 Pro</c> profile in WebKit, where nothing may scroll
/// sideways. The browser's clock is held at one instant, so the masthead's
/// dates are fixed words.
///
/// <para>HA-2886 adds the toolbar's own cases (<c>TheToolbar_*</c>); the stories
/// after it, which fill the sheet, add to this file too.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionReportPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    /// <summary>The reader's own moment, with no zone on it, so it is this day wherever the browser thinks it is.</summary>
    private const string Now = "2026-11-29T12:00:00";

    private const string Sheet = ".hatch-ambition-report-sheet";
    private const string Row = ".hatch-ambition-row";
    private const string SwitchPart = "[role=group][aria-label=\"View\"] button";

    private const string LongName = "Delta Partner Ordering and Reconciliationandfulfilmentservices";

    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The heading, the switch, the sheet, its band and its masthead, and the page's width against the viewport's, read in one script so they are one moment.</summary>
    private const string MeasureScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width };
          };
          const colour = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.color = value;
            const read = getComputedStyle(probe).color;
            probe.remove();
            return read;
          };
          const text = (selector) => document.querySelector(selector)?.textContent ?? null;
          const page = document.querySelector('.hatch-page');
          const header = document.querySelector('.hatch-page-header');
          const sheet = document.querySelector('.hatch-ambition-report-sheet');
          const band = sheet ? getComputedStyle(sheet, '::before') : null;
          const logo = document.querySelector('.hatch-ambition-report-logo img');
          return {
            search: location.search,
            headings: [...document.querySelectorAll('h1')].map((h) => h.textContent),
            parts: [...document.querySelectorAll('[role=group][aria-label="View"] button')].map((b) => ({
              word: b.textContent,
              pressed: b.getAttribute('aria-pressed'),
              background: getComputedStyle(b).backgroundColor,
            })),
            header: box(header),
            h1: box(document.querySelector('h1')),
            switch: box(document.querySelector('[role=group][aria-label="View"]')),
            newAmbition: [...document.querySelectorAll('button')].some((b) => b.textContent === 'New ambition'),
            tiles: document.querySelectorAll('.hatch-ambition-tiles').length,
            rows: document.querySelectorAll('.hatch-ambition-row').length,
            changes: document.querySelectorAll('.hatch-ambition-changes').length,
            sheetLabel: sheet?.getAttribute('aria-label') ?? null,
            sheet: box(sheet),
            sheetColour: sheet ? getComputedStyle(sheet).backgroundColor : null,
            pageColour: getComputedStyle(document.body).backgroundColor,
            card: colour('var(--card)'),
            ground: colour('var(--bg)'),
            bandHeight: band?.height ?? null,
            bandTop: band?.top ?? null,
            bandWidth: band ? parseFloat(band.width) : null,
            bandImage: band?.backgroundImage ?? null,
            gradientFrom: colour('var(--gradient-ink-from)'),
            gradientTo: colour('var(--gradient-ink-to)'),
            kicker: text('.hatch-ambition-report-kicker'),
            title: text('.hatch-ambition-report-title'),
            date: text('.hatch-ambition-report-date'),
            period: text('.hatch-ambition-report-period'),
            logoLoaded: logo ? logo.complete && logo.naturalWidth > 0 : null,
            logo: box(logo),
            name: box(document.querySelector('.hatch-ambition-report-title > span:last-child')),
            about: box(document.querySelector('.hatch-ambition-report-about')),
            when: box(document.querySelector('.hatch-ambition-report-when')),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheReport_RendersAtTheDesktopProfile() => RunAsync("AmbitionReportDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheReport_RendersAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("AmbitionReportPhone", "phone", DeviceProfile.IPhone14Pro);
    }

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
            await deadline.BoundAsync("seeding the projects and an ambition", () => SeedAsync(baseUrl));

            // What Steer asks for and Report must not: the rows, the ballot,
            // what changed, and the visit.
            var steerReads = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", async context =>
            {
                await context.Clock.SetFixedTimeAsync(Now);
                context.Request += (_, request) =>
                {
                    var path = new Uri(request.Url).AbsolutePath;
                    if (path.StartsWith("/api/ambitions", StringComparison.Ordinal)
                        || path.StartsWith("/api/ballot", StringComparison.Ordinal)
                        || path.StartsWith("/api/me/visits", StringComparison.Ordinal))
                    {
                        lock (steerReads) steerReads.Add($"{request.Method} {path}");
                    }
                };
            }, reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await Task.Delay(500);
            lock (steerReads) Assert.True(steerReads.Count == 0, $"Report mode asked for {string.Join(", ", steerReads)}");

            // Both themes, set by hand and then handed back.
            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var report = await MeasureAsync(harness, deadline, $"{profileName} {theme}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-report-{profileName}-{theme}")}");

                AssertReport(report, "?view=report", "Every project", phone);
                Assert.Equal(JsonValueKind.Null, report.GetProperty("logoLoaded").ValueKind);
                if (theme == "light") Assert.Equal("rgb(255, 255, 255)", report.GetProperty("sheetColour").GetString());
                else Assert.NotEqual("rgb(255, 255, 255)", report.GetProperty("sheetColour").GetString());
            }

            // The part in force is pressed to a screen reader, and the switch is no part of the heading's name.
            Assert.Equal(1, await harness.Page!.GetByRole(AriaRole.Button, new() { Name = "Report", Exact = true, Pressed = true }).CountAsync());
            Assert.Equal(1, await harness.Page!.GetByRole(AriaRole.Button, new() { Name = "Steer", Exact = true, Pressed = false }).CountAsync());
            Assert.Equal(1, await harness.Page!.GetByRole(AriaRole.Heading, new() { Name = "Ambitions", Exact = true, Level = 1 }).CountAsync());

            // Steer: view leaves the address, today's page is back, and it is a visit.
            await PressAsync(harness, deadline, "Steer");
            await harness.WaitForVisibleAsync(deadline, Row);
            await UntilAsync(deadline, "waiting for Steer to record its visit", () => Visits(steerReads) == 1);
            var steer = await MeasureAsync(harness, deadline, $"{profileName} Steer");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-report-{profileName}-steer")}");
            AssertSteer(steer, "", phone);

            // Back returns to Report, which records no second visit.
            await BackAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Sheet);
            AssertReport(await MeasureAsync(harness, deadline, $"{profileName} after Back"), "?view=report", "Every project", phone);

            // Report, pressed from Steer, puts view=report back, and Back then returns to Steer.
            await PressAsync(harness, deadline, "Steer");
            await harness.WaitForVisibleAsync(deadline, Row);
            await UntilAsync(deadline, "waiting for the second visit", () => Visits(steerReads) == 2);
            await PressAsync(harness, deadline, "Report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            Assert.Equal("?view=report", await SearchAsync(harness, deadline));
            await Task.Delay(500);
            Assert.Equal(2, Visits(steerReads));
            await BackAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Row);
            Assert.Equal("", await SearchAsync(harness, deadline));

            // A copied link to one project: its name after its logo, and the scope kept either way.
            await harness.GoToAsync(deadline, "ambitions?scope=ALP&view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await harness.WaitForFunctionAsync(deadline, "waiting for the logo", "() => document.querySelector('.hatch-ambition-report-logo img')?.complete === true");
            var one = await MeasureAsync(harness, deadline, $"{profileName} one project");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-report-{profileName}-one-project")}");
            AssertReport(one, "?scope=ALP&view=report", "Alpha", phone);
            Assert.True(one.GetProperty("logoLoaded").GetBoolean(), $"the logo did not load: {one}");
            Assert.True(At(one, "logo", "right") <= At(one, "name", "left") + Tolerance, $"the logo is not before the name: {one}");

            await PressAsync(harness, deadline, "Steer");
            await harness.WaitForVisibleAsync(deadline, Row);
            Assert.Equal("?scope=ALP", await SearchAsync(harness, deadline));
            await BackAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Sheet);
            Assert.Equal("?scope=ALP&view=report", await SearchAsync(harness, deadline));

            // Several projects are named, with no logo.
            await harness.GoToAsync(deadline, "ambitions?scope=ALP,BET,GAM&view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            var several = await MeasureAsync(harness, deadline, $"{profileName} several projects");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-report-{profileName}-several")}");
            AssertReport(several, "?scope=ALP,BET,GAM&view=report", "Alpha, Beta and Gamma", phone);
            Assert.Equal(JsonValueKind.Null, several.GetProperty("logoLoaded").ValueKind);

            // A long name wraps inside the sheet.
            await harness.GoToAsync(deadline, "ambitions?scope=DEL&view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            var wordy = await MeasureAsync(harness, deadline, $"{profileName} a long name");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-report-{profileName}-long-name")}");
            AssertReport(wordy, "?scope=DEL&view=report", LongName, phone);

            // Any other value of view is Steer, and pressing Steer tidies it away.
            await harness.GoToAsync(deadline, "ambitions?view=other");
            await harness.WaitForVisibleAsync(deadline, Row);
            AssertSteer(await MeasureAsync(harness, deadline, $"{profileName} view=other"), "?view=other", phone);
            await PressAsync(harness, deadline, "Steer");
            await harness.WaitForFunctionAsync(deadline, "waiting for view to leave the address", "() => location.search === ''");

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

    /// <summary>The toolbar, its three controls and their sizes, the reader the browser remembers, and the clipboard's last write, read in one script so they are one moment.</summary>
    private const string ToolbarScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const bar = document.querySelector('.hatch-ambition-report-toolbar');
          const select = bar?.querySelector('select');
          const group = bar?.querySelector('[role=group][aria-label="Written for"]');
          const share = bar?.querySelector('.hatch-menu__trigger');
          const item = [...document.querySelectorAll('.hatch-menu__item')].find((i) => i.textContent === 'Copy link');
          return {
            search: location.search,
            bar: box(bar),
            header: box(document.querySelector('.hatch-page-header')),
            sheet: box(document.querySelector('.hatch-ambition-report-sheet')),
            labels: [...(bar?.querySelectorAll('.hatch-ambition-report-control') ?? [])].map(
              (c) => c.querySelector('.hatch-ambition-report-control__label')?.textContent ?? c.querySelector('.hatch-menu__trigger')?.textContent?.trim() ?? null),
            period: document.querySelector('.hatch-ambition-report-period')?.textContent ?? null,
            select: box(select),
            selected: select?.value ?? null,
            options: [...(select?.options ?? [])].map((o) => ({ value: o.value, text: o.textContent })),
            group: box(group),
            parts: [...(group?.querySelectorAll('button') ?? [])].map((b) => ({ word: b.textContent, pressed: b.getAttribute('aria-pressed'), height: b.getBoundingClientRect().height })),
            share: box(share),
            item: box(item),
            status: bar?.querySelector('[role=status]')?.textContent ?? null,
            buttons: [...document.querySelectorAll('button, a')].map((e) => e.textContent?.trim()),
            remembered: localStorage.getItem('hatch.report.reader'),
            copied: window.__copied ?? null,
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    /// <summary>Stands in for the clipboard, in every page the context opens, and keeps the last text written: a headless browser has no clipboard to read back, and the case asks what the page wrote, not what the system holds.</summary>
    private const string ClipboardStub = """
        Object.defineProperty(navigator, 'clipboard', {
          configurable: true,
          value: { writeText: async (text) => { window.__copied = text; } },
        });
        """;

    private const string ToolbarSelect = ".hatch-ambition-report-toolbar select";
    private const string ToolbarGroup = ".hatch-ambition-report-toolbar [role=group][aria-label=\"Written for\"]";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheToolbar_WorksAtTheDesktopProfile() => RunToolbarAsync("AmbitionToolbarDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheToolbar_WorksAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunToolbarAsync("AmbitionToolbarPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2886's acceptance, rendered: the row of controls between the heading
    /// and the sheet. Each period is chosen and the masthead and the address are
    /// read; Team is pressed and survives a load with no <c>for</c> in the
    /// address; Copy link is pressed and what it wrote is read; and Back leaves
    /// Report mode in one press. On the phone every control is read for its
    /// height under a touch pointer, and nothing scrolls sideways.
    /// </summary>
    private async Task RunToolbarAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("seeding the projects and an ambition", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", async context =>
            {
                await context.Clock.SetFixedTimeAsync(Now);
                await context.AddInitScriptAsync(ClipboardStub);
            }, reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, Sheet);

            // Both themes: the defaults, then each period in turn, the masthead following it.
            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var t = await ToolbarAsync(harness, deadline, $"{profileName} {theme} defaults");
                AssertToolbar(t, phone);
                Assert.Equal("?view=report", t.GetProperty("search").GetString());
                Assert.Equal("2w", t.GetProperty("selected").GetString());
                Assert.Equal("Covering 16 – 29 November 2026", t.GetProperty("period").GetString());
                AssertReader(t, "Client");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-toolbar-{profileName}-{theme}-2w")}");

                foreach (var (value, words, search) in new[]
                {
                    ("4w", "Covering 2 – 29 November 2026", "?view=report&covering=4w"),
                    ("start", "Covering each ambition since it started", "?view=report&covering=start"),
                    ("2w", "Covering 16 – 29 November 2026", "?view=report"),
                })
                {
                    await harness.SelectOptionAsync(deadline, ToolbarSelect, value);
                    await harness.WaitForFunctionAsync(deadline, $"waiting for {words}", "(words) => document.querySelector('.hatch-ambition-report-period')?.textContent === words", words);
                    var chosen = await ToolbarAsync(harness, deadline, $"{profileName} {theme} {value}");
                    Assert.Equal(search, chosen.GetProperty("search").GetString());
                    Assert.Equal(value, chosen.GetProperty("selected").GetString());
                    AssertToolbar(chosen, phone);
                    if (value != "2w") output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-toolbar-{profileName}-{theme}-{value}")}");
                }
            }

            // Team: written to the address and remembered; a load with no `for` opens on it, and so does one with a `for` it does not know.
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for for=team", "() => location.search.includes('for=team')");
            await WaitForReaderAsync(harness, deadline, "Team");
            var team = await ToolbarAsync(harness, deadline, $"{profileName} Team");
            AssertReader(team, "Team");
            Assert.Equal("team", team.GetProperty("remembered").GetString());
            Assert.Equal("?view=report&for=team", team.GetProperty("search").GetString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-toolbar-{profileName}-team")}");

            foreach (var address in new[] { "ambitions?view=report", "ambitions?view=report&for=everyone" })
            {
                await harness.GoToAsync(deadline, address);
                await harness.WaitForVisibleAsync(deadline, Sheet);
                var reloaded = await ToolbarAsync(harness, deadline, $"{profileName} {address}");
                AssertReader(reloaded, "Team");
                Assert.Equal(address[address.IndexOf('?')..], reloaded.GetProperty("search").GetString());
            }

            // The address wins over what the browser remembers, and Client is remembered when pressed.
            await harness.GoToAsync(deadline, "ambitions?view=report&for=client");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            AssertReader(await ToolbarAsync(harness, deadline, $"{profileName} for=client"), "Client");
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Client\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for Client to be remembered", "() => localStorage.getItem('hatch.report.reader') === 'client'");
            await WaitForReaderAsync(harness, deadline, "Client");
            await harness.GoToAsync(deadline, "ambitions?view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            AssertReader(await ToolbarAsync(harness, deadline, $"{profileName} Client remembered"), "Client");

            // Copy link: every choice written out, the defaults too, and the scope with its commas.
            await harness.GoToAsync(deadline, "ambitions?scope=ALP,BET&view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await harness.SelectOptionAsync(deadline, ToolbarSelect, "4w");
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for the address", "() => location.search.includes('for=team') && location.search.includes('covering=4w')");
            await WaitForReaderAsync(harness, deadline, "Team");
            var link = await CopyLinkAsync(harness, deadline, $"{profileName} copy with choices", phone);
            AssertLink(link, baseUrl, "4w", "team", "ALP,BET");

            await harness.GoToAsync(deadline, "ambitions?view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Client\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for for=client", "() => location.search.includes('for=client')");
            await WaitForReaderAsync(harness, deadline, "Client");
            var plain = await CopyLinkAsync(harness, deadline, $"{profileName} copy with defaults", phone);
            AssertLink(plain, baseUrl, "2w", "client", null);

            // The link opens the same report whatever the browser remembers: Team is remembered, the link says Client.
            await harness.EvaluateAsync<bool>(deadline, "remembering Team", "() => { localStorage.setItem('hatch.report.reader', 'team'); return true; }");
            await harness.GoToAsync(deadline, plain[baseUrl.TrimEnd('/').Length..]);
            await harness.WaitForVisibleAsync(deadline, Sheet);
            AssertReader(await ToolbarAsync(harness, deadline, $"{profileName} the link opened"), "Client");

            // Back leaves Report mode in one press, however many periods and readers were chosen.
            await harness.GoToAsync(deadline, "ambitions");
            await harness.WaitForVisibleAsync(deadline, Row);
            await PressAsync(harness, deadline, "Report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await harness.SelectOptionAsync(deadline, ToolbarSelect, "start");
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
            await harness.SelectOptionAsync(deadline, ToolbarSelect, "4w");
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Client\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for the choices", "() => location.search.includes('for=client') && location.search.includes('covering=4w')");
            await WaitForReaderAsync(harness, deadline, "Client");
            await BackAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Row);
            Assert.Equal("", await SearchAsync(harness, deadline));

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

    /// <summary>The row in its place, in its order, with its words, without Download PDF, and at the size the profile asks of a control.</summary>
    private static void AssertToolbar(JsonElement m, bool phone)
    {
        Assert.Equal(["Covering", "Written for", "Share"], m.GetProperty("labels").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal(
            ["Last 2 weeks", "Last 4 weeks", "Since each ambition started"],
            m.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("text").GetString()));
        Assert.Equal(["2w", "4w", "start"], m.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString()));
        Assert.Equal(["Client", "Team"], m.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("word").GetString()));
        Assert.DoesNotContain(m.GetProperty("buttons").EnumerateArray(), b => b.GetString()!.Contains("Download PDF", StringComparison.Ordinal));

        // Between the heading and the sheet.
        Assert.True(At(m, "bar", "top") >= At(m, "header", "bottom") - Tolerance, $"the toolbar is not under the heading: {m}");
        Assert.True(At(m, "bar", "bottom") <= At(m, "sheet", "top") + Tolerance, $"the toolbar is not above the sheet: {m}");

        // Left to right, and top to bottom where it wraps: each starts after the one before it.
        var covering = (Top: At(m, "select", "top"), Left: At(m, "select", "left"));
        var written = (Top: At(m, "group", "top"), Left: At(m, "group", "left"));
        var share = (Top: At(m, "share", "top"), Left: At(m, "share", "left"));
        Assert.True(Follows(written, covering) && Follows(share, written), $"the controls are out of order: {m}");

        if (phone)
        {
            Assert.True(At(m, "select", "height") >= 44 - Tolerance, $"Covering is under 44px: {m}");
            Assert.True(At(m, "share", "height") >= 44 - Tolerance, $"Share is under 44px: {m}");
            foreach (var part in m.GetProperty("parts").EnumerateArray())
                Assert.True(part.GetProperty("height").GetDouble() >= 44 - Tolerance, $"{part.GetProperty("word")} is under 44px: {m}");
        }

        Assert.True(
            m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance,
            $"the document scrolls sideways: {m}");
        Assert.True(At(m, "bar", "right") <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"the toolbar runs off the screen: {m}");
    }

    /// <summary>On a later row, or on the same row and further along.</summary>
    private static bool Follows((double Top, double Left) next, (double Top, double Left) first) =>
        next.Top >= first.Top + Tolerance || next.Left >= first.Left + Tolerance;

    /// <summary>Waits for the switch itself to be drawn with this part pressed: the address changes a moment before the page is redrawn from it.</summary>
    private static Task WaitForReaderAsync(E2eHarness harness, Deadline deadline, string reader) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {reader} to be pressed",
            "(word) => [...document.querySelectorAll('.hatch-ambition-report-toolbar [role=group][aria-label=\"Written for\"] button')].some((b) => b.textContent === word && b.getAttribute('aria-pressed') === 'true')",
            reader);

    private static void AssertReader(JsonElement m, string pressed)
    {
        foreach (var part in m.GetProperty("parts").EnumerateArray())
        {
            var word = part.GetProperty("word").GetString();
            Assert.Equal(word == pressed ? "true" : "false", part.GetProperty("pressed").GetString());
        }
    }

    /// <summary>The page's address, with <c>view</c>, <c>covering</c>, <c>for</c> and the scope all written out - the order they come in does not matter, that they are all there does.</summary>
    private static void AssertLink(string link, string baseUrl, string covering, string reader, string? scope)
    {
        var uri = new Uri(link);
        Assert.Equal(new Uri(baseUrl).GetLeftPart(UriPartial.Authority) + "/ambitions", uri.GetLeftPart(UriPartial.Path));

        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        Assert.Equal("report", query["view"]);
        Assert.Equal(covering, query["covering"]);
        Assert.Equal(reader, query["for"]);
        if (scope is null) Assert.False(query.ContainsKey("scope"), $"the link holds a scope: {link}");
        else Assert.Equal(scope, query["scope"]);
        Assert.DoesNotContain("%2C", link, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(scope is null ? 3 : 4, query.Count);
    }

    /// <summary>Opens Share, presses Copy link, and reads what the page wrote and what it said; the menu closes on the press.</summary>
    private async Task<string> CopyLinkAsync(E2eHarness harness, Deadline deadline, string label, bool phone)
    {
        await harness.ClickAsync(deadline, ".hatch-ambition-report-share .hatch-menu__trigger");
        await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-report-share .hatch-menu__item");
        var open = await ToolbarAsync(harness, deadline, $"{label} menu open");
        Assert.Equal(1, await harness.Page!.Locator(".hatch-ambition-report-share .hatch-menu__item").CountAsync());
        if (phone) Assert.True(At(open, "item", "height") >= 44 - Tolerance, $"Copy link is under 44px: {open}");
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-toolbar-{(phone ? "phone" : "desktop")}-menu-open")}");

        await harness.ClickAsync(deadline, ".hatch-ambition-report-share .hatch-menu__item");
        await harness.WaitForFunctionAsync(deadline, "waiting for Link copied", "() => document.querySelector('.hatch-ambition-report-toolbar [role=status]')?.textContent === 'Link copied'");
        var copied = await ToolbarAsync(harness, deadline, $"{label} copied");
        return copied.GetProperty("copied").GetString()!;
    }

    private async Task<JsonElement> ToolbarAsync(E2eHarness harness, Deadline deadline, string label)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {label}", ToolbarScript);
        output.WriteLine($"{label}: {measured}");
        return measured;
    }

    /// <summary>Report mode as drawn: the switch, nothing of Steer, the sheet and its band, and the masthead, laid out for the profile.</summary>
    private static void AssertReport(JsonElement m, string search, string title, bool phone)
    {
        Assert.Equal(search, m.GetProperty("search").GetString());
        AssertSwitch(m, "Report", phone);

        Assert.False(m.GetProperty("newAmbition").GetBoolean(), $"Report mode draws New ambition: {m}");
        Assert.Equal(0, m.GetProperty("tiles").GetInt32());
        Assert.Equal(0, m.GetProperty("rows").GetInt32());
        Assert.Equal(0, m.GetProperty("changes").GetInt32());

        // The sheet in the card colour on the page's own ground, with the 6px band along its top edge.
        Assert.Equal("Progress report", m.GetProperty("sheetLabel").GetString());
        Assert.Equal(m.GetProperty("card").GetString(), m.GetProperty("sheetColour").GetString());
        Assert.Equal(m.GetProperty("ground").GetString(), m.GetProperty("pageColour").GetString());
        Assert.NotEqual(m.GetProperty("pageColour").GetString(), m.GetProperty("sheetColour").GetString());
        Assert.Equal("6px", m.GetProperty("bandHeight").GetString());
        Assert.Equal("0px", m.GetProperty("bandTop").GetString());
        Assert.True(Math.Abs(m.GetProperty("bandWidth").GetDouble() - At(m, "sheet", "width")) <= Tolerance, $"the band does not run the sheet's width: {m}");
        var image = m.GetProperty("bandImage").GetString()!;
        Assert.StartsWith("linear-gradient(90deg", image);
        Assert.Contains(m.GetProperty("gradientFrom").GetString()!, image);
        Assert.Contains(m.GetProperty("gradientTo").GetString()!, image);

        Assert.Equal("Progress report", m.GetProperty("kicker").GetString());
        Assert.Equal(title, m.GetProperty("title").GetString());
        Assert.Equal("29 November 2026", m.GetProperty("date").GetString());
        Assert.Equal("Covering 16 – 29 November 2026", m.GetProperty("period").GetString());

        if (phone)
        {
            Assert.True(At(m, "when", "top") >= At(m, "about", "bottom") - Tolerance, $"the date is not under the title: {m}");
            Assert.True(Math.Abs(At(m, "when", "left") - At(m, "about", "left")) <= Tolerance, $"the date does not start with the title: {m}");
        }
        else
        {
            Assert.True(At(m, "when", "left") >= At(m, "about", "right") - Tolerance, $"the date is not on the right: {m}");
        }

        AssertFits(m);
    }

    /// <summary>Steer as drawn: today's page, with its tiles, its row and New ambition, and no sheet.</summary>
    private static void AssertSteer(JsonElement m, string search, bool phone)
    {
        Assert.Equal(search, m.GetProperty("search").GetString());
        AssertSwitch(m, "Steer", phone);
        Assert.True(m.GetProperty("newAmbition").GetBoolean(), $"Steer draws no New ambition: {m}");
        Assert.Equal(1, m.GetProperty("tiles").GetInt32());
        Assert.Equal(1, m.GetProperty("rows").GetInt32());
        Assert.Equal(JsonValueKind.Null, m.GetProperty("sheetLabel").ValueKind);
        AssertFits(m);
    }

    /// <summary>The two parts, the one in force raised on the card's colour; beside the title on a desk, the page's width under it on a phone.</summary>
    private static void AssertSwitch(JsonElement m, string inForce, bool phone)
    {
        Assert.Equal(["Ambitions"], m.GetProperty("headings").EnumerateArray().Select(h => h.GetString()));

        var parts = m.GetProperty("parts").EnumerateArray().ToList();
        Assert.Equal(["Steer", "Report"], parts.Select(p => p.GetProperty("word").GetString()));
        foreach (var part in parts)
        {
            var pressed = part.GetProperty("word").GetString() == inForce;
            Assert.Equal(pressed ? "true" : "false", part.GetProperty("pressed").GetString());
            if (pressed) Assert.Equal(m.GetProperty("card").GetString(), part.GetProperty("background").GetString());
            else Assert.Equal("rgba(0, 0, 0, 0)", part.GetProperty("background").GetString());
        }

        if (phone)
        {
            Assert.True(At(m, "switch", "top") >= At(m, "h1", "bottom") - Tolerance, $"the switch is not under the title: {m}");
            Assert.True(Math.Abs(At(m, "switch", "width") - At(m, "header", "width")) <= Tolerance, $"the switch does not span the page: {m}");
        }
        else
        {
            Assert.True(At(m, "switch", "left") >= At(m, "h1", "right") - Tolerance, $"the switch is not beside the title: {m}");
            Assert.True(
                At(m, "switch", "top") < At(m, "h1", "bottom") && At(m, "h1", "top") < At(m, "switch", "bottom"),
                $"the switch is not on the title's line: {m}");
        }
    }

    /// <summary>Neither the document nor the page's own box scrolls sideways.</summary>
    private static void AssertFits(JsonElement m)
    {
        Assert.True(
            m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance,
            $"the document scrolls sideways: {m}");
        Assert.True(
            m.GetProperty("pageScrollWidth").GetDouble() <= m.GetProperty("pageClientWidth").GetDouble() + Tolerance,
            $"the page scrolls sideways: {m}");
    }

    private static double At(JsonElement measured, string box, string side) =>
        measured.GetProperty(box).GetProperty(side).GetDouble();

    private static int Visits(List<string> reads)
    {
        lock (reads) return reads.Count(r => r == "PUT /api/me/visits/ambitions");
    }

    private async Task<JsonElement> MeasureAsync(E2eHarness harness, Deadline deadline, string label)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {label}", MeasureScript);
        output.WriteLine($"{label}: {measured}");
        return measured;
    }

    private static Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme) =>
        harness.EvaluateAsync<bool>(
            deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);

    private static Task PressAsync(E2eHarness harness, Deadline deadline, string part) =>
        harness.ClickAsync(deadline, $"{SwitchPart}:text-is(\"{part}\")");

    private static Task BackAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("going back", () => harness.Page!.GoBackAsync());

    private static Task<string> SearchAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string>(deadline, "reading the address", "() => location.search");

    private static Task UntilAsync(Deadline deadline, string phase, Func<bool> met) =>
        deadline.BoundAsync(phase, async () =>
        {
            while (!met()) await Task.Delay(50);
        });

    /// <summary>
    /// Four projects, so three of them in scope is not every project; the first
    /// with a logo and one ambition with a capability, so Steer has its tiles and
    /// a row under every scope the case puts it in, and the last with a long name.
    /// </summary>
    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("BET", "Beta"));
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("GAM", "Gamma"));
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("DEL", LongName));

        using var logo = new ByteArrayContent(Convert.FromBase64String(OnePixelPng));
        logo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var put = await http.PutAsync($"/api/projects/{alpha.Id}/logo", logo);
        Assert.True(put.IsSuccessStatusCode, $"PUT the logo answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");

        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(alpha.Id, "ambition", "Partners order without a phone call", null, null, null, null));
        await PostAsync<CapabilityCreateRequest, CapabilityDto>(
            http, $"/api/issues/{ambition.Key}/capabilities",
            new("A partner can place an order without a phone call", "Place one as a partner and count the calls"));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
