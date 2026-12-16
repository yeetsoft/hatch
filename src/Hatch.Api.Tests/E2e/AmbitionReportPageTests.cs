using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Globalization;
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
/// dates are fixed words. The report's own read, <c>/api/ambitions/report</c>,
/// is let through; every other read Steer makes is still refused.
///
/// <para>HA-2886 adds the toolbar's own cases (<c>TheToolbar_*</c>), and HA-2907
/// the figures' (<c>TheFigures_*</c>), which do not hold the clock: the
/// server's is real, so what they seed is dated back from it. HA-2889 adds the
/// lanes' (<c>TheLanes_*</c>), dated the same way, and HA-2890 the likely
/// finish's on them (<c>TheForecast_*</c>). HA-2871 adds the cards'
/// (<c>TheCards_*</c>), seeded the same way, and HA-2872 the cases for what
/// landed, under the cards (<c>TheLanded_*</c>). HA-2899 adds the one for a link
/// that names its dates (<c>TheDates_*</c>).</para>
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
                    // The report asks for its own figures, and nothing of Steer's.
                    if (path == "/api/ambitions/report") return;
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

    private const string FiguresGroup = ".hatch-ambition-report-figures";

    /// <summary>The figures' cells and the bar's four colours against the tokens they are meant to read, and the sheet's width against the viewport's, read in one script so they are one moment.</summary>
    private const string FiguresScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const colour = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.color = value;
            const read = getComputedStyle(probe).color;
            probe.remove();
            return read;
          };
          const group = document.querySelector('.hatch-ambition-report-figures');
          const sheet = document.querySelector('.hatch-ambition-report-sheet');
          const page = document.querySelector('.hatch-page');
          const text = (el, selector) => el.querySelector(selector)?.textContent ?? null;
          const summaries = [...document.querySelectorAll('.hatch-ambition-report-summary')];
          const summary = summaries[0] ?? null;
          const cells = [...(group?.querySelectorAll('.hatch-ambition-report-cell') ?? [])].map((c) => ({
            label: text(c, '.hatch-ambition-report-cell__label'),
            figure: text(c, '.hatch-ambition-report-cell__figure'),
            key: text(c, '.hatch-ambition-report-cell__key'),
            unders: [...c.querySelectorAll('.hatch-ambition-report-cell__under')].map((p) => p.textContent),
            legend: [...c.querySelectorAll('.hatch-ambition-legend li')].map((li) => li.textContent),
            bar: c.querySelector('.hatch-ambition-bar')?.getAttribute('aria-label') ?? null,
            box: box(c),
            scrollWidth: c.scrollWidth,
            clientWidth: c.clientWidth,
          }));
          const tokens = {
            holds: ['--capability-holds', '--success-fill'],
            'in-flight': ['--capability-in-flight', '--primary'],
            waiting: ['--capability-waiting', '--warn'],
            'not-started': ['--capability-not-started', '--line-strong'],
          };
          const background = (el) => (el ? getComputedStyle(el).backgroundColor : null);
          const segments = Object.entries(tokens).map(([cls, [token, alias]]) => ({
            cls,
            token: colour(`var(${token})`),
            alias: colour(`var(${alias})`),
            segment: background(group?.querySelector(`.hatch-ambition-segment.hatch-ambition-${cls}`)),
            swatch: background(group?.querySelector(`.hatch-ambition-swatch.hatch-ambition-${cls}`)),
          }));
          return {
            search: location.search,
            theme: document.documentElement.getAttribute('data-theme'),
            groupClass: group?.className ?? null,
            message: document.querySelector('.hatch-ambition-report-message')?.textContent ?? null,
            summaryCount: summaries.length,
            summary: summary ? { text: summary.textContent, tag: summary.tagName, box: box(summary), scrollWidth: summary.scrollWidth, clientWidth: summary.clientWidth } : null,
            masthead: box(document.querySelector('.hatch-ambition-report-masthead')),
            figures: box(group),
            sheetText: sheet?.textContent ?? null,
            cells,
            segments,
            sheet: box(sheet),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheFigures_ReadAtTheDesktopProfile() => RunFiguresAsync("AmbitionFiguresDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheFigures_ReadAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunFiguresAsync("AmbitionFiguresPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2887's page criteria, rendered: the figures under the masthead. Three
    /// ambitions in the implementation column and one finished, every date
    /// written in the past through the host's own services, so the report has a
    /// range, a period to count in and a finished ambition that would be next
    /// if it were not finished. The browser's clock is not held: the server's
    /// is real, and the figures are read against it. Each cell is read for the
    /// client and then for the team, in both themes, laid out for the profile,
    /// with the bar's four colours read against their tokens; the only
    /// <c>/api/ambitions</c> read is the report, and pressing a reader asks for
    /// no other.
    /// </summary>
    private async Task RunFiguresAsync(string name, string profileName, DeviceProfile? profile)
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
            var seeded = await deadline.BoundAsync("filing the ambitions and back-dating them", () => SeedFiguresAsync(baseUrl, harness.Services));

            var reads = new List<string>();
            var reports = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", context =>
            {
                context.Request += (_, request) =>
                {
                    var path = new Uri(request.Url).AbsolutePath;
                    if (path.StartsWith("/api/ambitions", StringComparison.Ordinal)
                        || path.StartsWith("/api/ballot", StringComparison.Ordinal)
                        || path.StartsWith("/api/me/visits", StringComparison.Ordinal))
                    {
                        lock (reads) reads.Add($"{request.Method} {path}");
                    }
                };
                context.Response += async (_, response) =>
                {
                    if (new Uri(response.Url).AbsolutePath != "/api/ambitions/report") return;
                    try
                    {
                        var body = await response.TextAsync();
                        lock (reports) reports.Add(body);
                    }
                    catch (PlaywrightException)
                    {
                        // The page went away first; the case fails on what it did not see.
                    }
                };
                return Task.CompletedTask;
            }, reducedMotion: true);

            await harness.WaitForVisibleAsync(deadline, FiguresGroup);
            await UntilAsync(deadline, "waiting for the report's answer", () => { lock (reports) return reports.Count > 0; });

            // The date the fourth cell says is the reader's own day of what the page itself was told.
            string next;
            lock (reports) next = JsonDocument.Parse(reports[^1]).RootElement.GetProperty("totals").GetProperty("next").GetProperty("at").GetString()!;
            var day = await harness.EvaluateAsync<JsonElement>(
                deadline, "reading the likely finish in the page's own day",
                "(at) => { const d = new Date(at); return { day: d.getDate(), month: d.getMonth(), year: d.getFullYear(), thisYear: new Date().getFullYear() }; }",
                next);
            var by = $"by {day.GetProperty("day").GetInt32()} {Months[day.GetProperty("month").GetInt32()]}"
                + (day.GetProperty("year").GetInt32() == day.GetProperty("thisYear").GetInt32() ? "" : $" {day.GetProperty("year").GetInt32()}");

            foreach (var reader in new[] { "Client", "Team" })
            {
                if (reader == "Team")
                {
                    await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
                    await WaitForReaderAsync(harness, deadline, "Team");
                    await harness.WaitForFunctionAsync(
                        deadline, "waiting for the fifth cell", "() => document.querySelectorAll('.hatch-ambition-report-cell').length === 5");
                }

                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetThemeAsync(harness, deadline, theme);
                    var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the figures, {reader} {theme}", FiguresScript);
                    output.WriteLine($"{profileName} {reader} {theme}: {m}");
                    output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-figures-{profileName}-{reader.ToLowerInvariant()}-{theme}")}");

                    string written;
                    lock (reports)
                    {
                        using var last = JsonDocument.Parse(reports[^1]);
                        written = last.RootElement.GetProperty("summary").GetProperty(reader.ToLowerInvariant()).GetString()!;
                    }

                    AssertFigures(m, seeded, by, team: reader == "Team", phone);
                    AssertSummary(m, seeded, written, team: reader == "Team");
                }
            }

            // Pressing a reader asked for nothing: the figures are the same read, in other words.
            await Task.Delay(500);
            lock (reads)
            {
                Assert.True(reads.All(r => r == "GET /api/ambitions/report"), $"the page asked for more than the report: {string.Join(", ", reads)}");
                Assert.True(reads.Count > 0, "the page never asked for the report");
            }

            var asked = reads.Count;
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Client\")");
            await WaitForReaderAsync(harness, deadline, "Client");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the fifth cell to go", "() => document.querySelectorAll('.hatch-ambition-report-cell').length === 4");
            await Task.Delay(500);
            lock (reads) Assert.Equal(asked, reads.Count);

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
    public Task TheDates_ReadAtTheDeskProfile() => RunDatesAsync("AmbitionDatesDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDates_ReadAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunDatesAsync("AmbitionDatesPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private static readonly string[] FullMonths =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    /// <summary>The window a link names, in the page's own days: fourteen of them, ending yesterday at 09:00 local. Read from the page, so it holds in whatever zone the browser is in.</summary>
    private const string DatesWindowScript = """
        () => {
          const iso = (d) => d.toISOString().replace(/\.\d+Z$/, 'Z');
          const to = new Date();
          to.setDate(to.getDate() - 1);
          to.setHours(9, 0, 0, 0);
          const from = new Date(to);
          from.setDate(from.getDate() - 14);
          const first = new Date(from);
          first.setDate(first.getDate() + 1);
          const day = (d) => ({ day: d.getDate(), month: d.getMonth(), year: d.getFullYear() });
          return { from: iso(from), to: iso(to), first: day(first), last: day(to), thisYear: new Date().getFullYear() };
        }
        """;

    /// <summary>The masthead, the words in one figure, the summary, the landed heading, the past-period line, the Covering choices and the page's width, read in one script so they are one moment.</summary>
    private const string DatesScript = """
        () => {
          const text = (selector) => document.querySelector(selector)?.textContent ?? null;
          const cells = [...document.querySelectorAll('.hatch-ambition-report-cell')];
          const select = document.querySelector('.hatch-ambition-report-control select');
          const toolbar = document.querySelector('.hatch-ambition-report-toolbar');
          const right = (el) => (el ? el.getBoundingClientRect().right : null);
          return {
            search: location.search,
            date: text('.hatch-ambition-report-date'),
            period: text('.hatch-ambition-report-period'),
            summary: text('.hatch-ambition-report-summary'),
            shipped: cells[2]?.querySelector('.hatch-ambition-report-cell__label')?.textContent ?? null,
            change: cells[0]?.querySelector('.hatch-ambition-report-cell__under')?.textContent ?? null,
            landed: text('.hatch-ambition-landed__heading'),
            past: text('.hatch-ambition-report-past'),
            value: select?.value ?? null,
            options: [...(select?.options ?? [])].map((o) => ({ value: o.value, text: o.textContent, selected: o.selected })),
            selectRight: right(select),
            toolbarRight: right(toolbar),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    /// <summary>"2 – 15 January 2027", the masthead's way: the year always.</summary>
    private static string DatesRange(JsonElement first, JsonElement last)
    {
        string Part(JsonElement d, bool month, bool year) =>
            $"{d.GetProperty("day").GetInt32()}{(month ? " " + FullMonths[d.GetProperty("month").GetInt32()] : "")}{(year ? " " + d.GetProperty("year").GetInt32() : "")}";

        var sameYear = first.GetProperty("year").GetInt32() == last.GetProperty("year").GetInt32();
        var sameMonth = first.GetProperty("month").GetInt32() == last.GetProperty("month").GetInt32();

        return $"{Part(first, !sameYear || !sameMonth, !sameYear)} – {Part(last, true, true)}";
    }

    /// <summary>The same period as the Covering choice is labelled: a year only on an end that is not in this year.</summary>
    private static string DatesLabel(JsonElement first, JsonElement last, int thisYear)
    {
        string Part(JsonElement d, bool month, bool year) =>
            $"{d.GetProperty("day").GetInt32()}{(month ? " " + FullMonths[d.GetProperty("month").GetInt32()] : "")}{(year ? " " + d.GetProperty("year").GetInt32() : "")}";

        var (firstYear, lastYear) = (first.GetProperty("year").GetInt32(), last.GetProperty("year").GetInt32());
        if (firstYear != lastYear) return $"{Part(first, true, firstYear != thisYear)} – {Part(last, true, lastYear != thisYear)}";

        var sameMonth = first.GetProperty("month").GetInt32() == last.GetProperty("month").GetInt32();

        return $"{Part(first, !sameMonth, false)} – {Part(last, true, lastYear != thisYear)}";
    }

    /// <summary>
    /// HA-2899's page criteria, rendered: a report link that names two dates.
    /// The figures' seed, then a link whose <c>from</c> and <c>to</c> are
    /// fourteen days ending yesterday at 09:00 in the page's own zone, opened in
    /// both themes. The masthead, the words in one figure, the summary and the
    /// landed heading are read in one script and each says "in these two weeks";
    /// the past-period line and the fourth Covering choice are there; the read
    /// was asked with exactly the two instants. Pressing Written for keeps the
    /// dates, and pressing "Last 2 weeks" takes them out of the address. At the
    /// phone profile the choice fits its row and nothing scrolls sideways.
    /// </summary>
    private async Task RunDatesAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("filing the ambitions and back-dating them", () => SeedFiguresAsync(baseUrl, harness.Services));

            var asked = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", context =>
            {
                context.Request += (_, request) =>
                {
                    if (new Uri(request.Url).AbsolutePath == "/api/ambitions/report") lock (asked) asked.Add(request.Url);
                };
                return Task.CompletedTask;
            }, reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, FiguresGroup);

            var window = await harness.EvaluateAsync<JsonElement>(deadline, "working out the dates in the page's own days", DatesWindowScript);
            var (from, to) = (window.GetProperty("from").GetString()!, window.GetProperty("to").GetString()!);
            var (first, last, thisYear) = (window.GetProperty("first"), window.GetProperty("last"), window.GetProperty("thisYear").GetInt32());
            var masthead = $"Covering {DatesRange(first, last)}";
            var label = DatesLabel(first, last, thisYear);
            var lastDay = $"{last.GetProperty("day").GetInt32()} {FullMonths[last.GetProperty("month").GetInt32()]} {last.GetProperty("year").GetInt32()}";
            output.WriteLine($"{profileName}: from {from} to {to}, named {label}");

            lock (asked) asked.Clear();
            await harness.GoToAsync(deadline, $"ambitions?view=report&from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");
            await harness.WaitForVisibleAsync(deadline, FiguresGroup);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-landed__heading");
            await UntilAsync(deadline, "waiting for the report's answer", () => { lock (asked) return asked.Count > 0; });

            // The read was asked with exactly the two instants.
            string read;
            lock (asked) read = asked[^1];
            var query = System.Web.HttpUtility.ParseQueryString(new Uri(read).Query);
            Assert.Equal(DateTimeOffset.Parse(from, CultureInfo.InvariantCulture), DateTimeOffset.Parse(query["from"]!, CultureInfo.InvariantCulture));
            Assert.Equal(DateTimeOffset.Parse(to, CultureInfo.InvariantCulture), DateTimeOffset.Parse(query["to"]!, CultureInfo.InvariantCulture));

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var m = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the dates, {profileName} {theme}", DatesScript);
                output.WriteLine($"{profileName} {theme}: {m}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-dates-{profileName}-{theme}")}");

                // The masthead gives the day the period ended in, and names it; every place the words appear says them.
                Assert.Equal(lastDay, m.GetProperty("date").GetString());
                Assert.Equal(masthead, m.GetProperty("period").GetString());
                Assert.Equal("Shipped in these two weeks", m.GetProperty("shipped").GetString());
                Assert.EndsWith(" in these two weeks", m.GetProperty("change").GetString());
                Assert.Contains("finished in these two weeks", m.GetProperty("summary").GetString());
                Assert.Equal("Landed in these two weeks", m.GetProperty("landed").GetString());

                // One line says it covers a past period, and which parts are as they stand today.
                var past = m.GetProperty("past").GetString()!;
                Assert.StartsWith("This report covers a past period.", past);
                Assert.Contains("as they stand today", past);

                // The fourth choice is last, named for the period, and the one chosen.
                var options = m.GetProperty("options").EnumerateArray().ToList();
                Assert.Equal(
                    ["Last 2 weeks", "Last 4 weeks", "Since each ambition started", label],
                    options.Select(o => o.GetProperty("text").GetString()!).ToList());
                Assert.Equal("dates", m.GetProperty("value").GetString());
                Assert.True(options[^1].GetProperty("selected").GetBoolean(), $"the fourth choice is not the one chosen: {m}");

                // Nothing scrolls sideways, and the choice fits its row.
                Assert.True(m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"the document scrolls sideways: {m}");
                Assert.True(m.GetProperty("selectRight").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"the Covering choice runs off the screen: {m}");
                if (phone)
                    Assert.True(m.GetProperty("toolbarRight").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"the toolbar runs off the screen: {m}");
            }

            // Written for keeps the dates.
            await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
            await WaitForReaderAsync(harness, deadline, "Team");
            var kept = await SearchAsync(harness, deadline);
            Assert.Contains("from=", kept);
            Assert.Contains("to=", kept);
            Assert.Contains("for=team", kept);

            // Picking Last 2 weeks takes both out of the address, and the fourth choice goes with them.
            await harness.SelectOptionAsync(deadline, ".hatch-ambition-report-control select", "2w");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the dates to leave the address",
                "() => !new URLSearchParams(location.search).has('from') && !new URLSearchParams(location.search).has('to')");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the fourth choice to go",
                "() => ![...document.querySelectorAll('.hatch-ambition-report-control select option')].some((o) => o.value === 'dates')");
            var after = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the report after {profileName}'s pick", DatesScript);
            output.WriteLine($"{profileName} after: {after}");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-dates-{profileName}-after")}");
            var search = after.GetProperty("search").GetString()!;
            Assert.DoesNotContain("from=", search);
            Assert.DoesNotContain("to=", search);
            Assert.Contains("view=report", search);
            Assert.Equal("2w", after.GetProperty("value").GetString());
            Assert.Equal(JsonValueKind.Null, after.GetProperty("past").ValueKind);
            Assert.StartsWith("Covering ", after.GetProperty("period").GetString());
            Assert.NotEqual(masthead, after.GetProperty("period").GetString());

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

    /// <summary>What a reader sees in each cell, the bar's colours, and how the cells lie on this profile.</summary>
    private static void AssertFigures(JsonElement m, Figures s, string by, bool team, bool phone)
    {
        var cells = m.GetProperty("cells").EnumerateArray().ToList();
        Assert.True(m.GetProperty("message").ValueKind == JsonValueKind.Null, $"the sheet says a sentence instead of the figures: {m}");
        Assert.Equal(team ? 5 : 4, cells.Count);
        Assert.Equal(team, m.GetProperty("groupClass").GetString()!.Contains("hatch-ambition-report-figures--team"));

        string Of(int i, string property) => cells[i].GetProperty(property).GetString()!;
        List<string> Unders(int i) => cells[i].GetProperty("unders").EnumerateArray().Select(u => u.GetString()!).ToList();
        List<string> Legend() => cells[0].GetProperty("legend").EnumerateArray().Select(l => l.GetString()!).ToList();

        // The first cell: held over all, with the bar's four counts in words, zeros included, and what came in the period.
        Assert.Equal(team ? "Capabilities that hold" : "Capabilities delivered", Of(0, "label"));
        Assert.Equal($"{s.Holds} of {s.Capabilities}", Of(0, "figure"));
        string[] words = team
            ? ["hold", "in flight", "waiting on a person", "not started"]
            : ["delivered", "in progress", "waiting on a decision", "not started"];
        int[] counts = [s.Holds, s.InFlight, s.Waiting, s.NotStarted];
        var counted = counts.Select((n, i) => $"{n} {words[i]}").ToList();
        Assert.Equal(counted, Legend());
        Assert.Equal(string.Join(", ", counted), Of(0, "bar"));
        Assert.Equal([$"+{s.DeliveredInPeriod} in these two weeks"], Unders(0));

        // The second: the bar's own in-progress count, so the waiting one is said apart.
        Assert.Equal(team ? "In flight" : "In progress", Of(1, "label"));
        Assert.Equal(s.InFlight.ToString(), Of(1, "figure"));
        Assert.Equal([$"across {s.OpenEpics} open epics · {s.Waiting} more waiting on {(team ? "a person" : "a decision")}"], Unders(1));

        // The third: what shipped in the period.
        Assert.Equal("Shipped in these two weeks", Of(2, "label"));
        Assert.Equal("1 epic", Of(2, "figure"));
        Assert.Equal(["1 story"], Unders(2));

        // The fourth: the unfinished ambition the pace says is next - never the finished one, whose own pace would have it sooner.
        Assert.Equal("Likely next to finish", Of(3, "label"));
        Assert.Equal(team ? $"{s.TitleNext} {s.KeyNext}" : s.TitleNext, Of(3, "figure"));
        Assert.Equal([by], Unders(3));

        if (team)
        {
            Assert.Equal("Spent", Of(4, "label"));
            Assert.Equal($"${s.Spent.ToString("0.00", CultureInfo.InvariantCulture)} spent", Of(4, "figure"));
            Assert.Equal(["1 ambition has no budget", "1 session carried no price, so this reads as at least that much."], Unders(4));
        }
        else
        {
            // The client is shown no money and no key.
            var sheet = m.GetProperty("sheetText").GetString()!;
            Assert.DoesNotContain("$", sheet);
            foreach (var key in s.Keys) Assert.DoesNotContain(key, sheet);
            Assert.DoesNotContain("Spent", sheet);
        }

        // Each segment and its swatch are the colour of its own token, which is the one it aliases, and no two alike.
        var segments = m.GetProperty("segments").EnumerateArray().ToList();
        Assert.Equal(4, segments.Count);
        foreach (var segment in segments)
        {
            var token = segment.GetProperty("token").GetString();
            Assert.Equal(segment.GetProperty("alias").GetString(), token);
            Assert.Equal(token, segment.GetProperty("segment").GetString());
            Assert.Equal(token, segment.GetProperty("swatch").GetString());
        }

        Assert.Equal(4, segments.Select(x => x.GetProperty("token").GetString()).Distinct().Count());

        // Laid out for the profile: one row on a desk; two by two on a phone, with the fifth across both.
        double Top(int i) => cells[i].GetProperty("box").GetProperty("top").GetDouble();
        double Bottom(int i) => cells[i].GetProperty("box").GetProperty("bottom").GetDouble();
        double Left(int i) => cells[i].GetProperty("box").GetProperty("left").GetDouble();
        double Right(int i) => cells[i].GetProperty("box").GetProperty("right").GetDouble();
        double Width(int i) => cells[i].GetProperty("box").GetProperty("width").GetDouble();

        if (!phone)
        {
            for (var i = 1; i < cells.Count; i++)
            {
                Assert.True(Left(i) >= Right(i - 1) - Tolerance, $"cell {i} is not after cell {i - 1}: {m}");
                Assert.True(Math.Abs(Top(i) - Top(0)) <= Tolerance, $"cell {i} is not on the first one's row: {m}");
                Assert.True(Math.Abs(Width(i) - Width(0)) <= Tolerance, $"cell {i} is not as wide as the first: {m}");
            }
        }
        else
        {
            Assert.True(Math.Abs(Top(1) - Top(0)) <= Tolerance && Left(1) >= Right(0) - Tolerance, $"the second cell is not beside the first: {m}");
            Assert.True(Top(2) >= Bottom(0) - Tolerance && Top(2) >= Bottom(1) - Tolerance, $"the third cell is not under the first two: {m}");
            Assert.True(Math.Abs(Top(3) - Top(2)) <= Tolerance && Left(3) >= Right(2) - Tolerance, $"the fourth cell is not beside the third: {m}");
            Assert.True(Math.Abs(Left(2) - Left(0)) <= Tolerance && Math.Abs(Left(3) - Left(1)) <= Tolerance, $"the cells do not go two by two: {m}");
            if (team)
            {
                Assert.True(Top(4) >= Bottom(2) - Tolerance && Top(4) >= Bottom(3) - Tolerance, $"the fifth cell is not on a row of its own: {m}");
                Assert.True(Math.Abs(Left(4) - Left(0)) <= Tolerance && Math.Abs(Right(4) - Right(3)) <= Tolerance, $"the fifth cell does not run across both: {m}");
            }
        }

        // Nothing is wider than its own cell, and nothing scrolls sideways.
        foreach (var cell in cells)
            Assert.True(cell.GetProperty("scrollWidth").GetDouble() <= cell.GetProperty("clientWidth").GetDouble() + Tolerance, $"a cell's words run past it: {cell}");

        AssertFits(m);
        Assert.True(
            cells.All(c => c.GetProperty("box").GetProperty("right").GetDouble() <= m.GetProperty("sheet").GetProperty("right").GetDouble() + Tolerance),
            $"a cell runs past the sheet: {m}");
    }

    /// <summary>
    /// HA-2888's paragraph, read where the reader reads it: one paragraph, in the words of the last
    /// <c>/api/ambitions/report</c> answer for this reader, that starts with the seed's own first
    /// sentence (two ambitions running, one finished, in these two weeks), sits under the masthead
    /// and over the figures, and names a key only for the team.
    /// </summary>
    private static void AssertSummary(JsonElement m, Figures s, string written, bool team)
    {
        Assert.Equal(1, m.GetProperty("summaryCount").GetInt32());
        var summary = m.GetProperty("summary");
        var text = summary.GetProperty("text").GetString()!;

        Assert.Equal("P", summary.GetProperty("tag").GetString());
        Assert.Equal(written, text);
        Assert.StartsWith("2 ambitions are running and 1 finished in these two weeks. ", text);
        Assert.Contains($"{s.Holds} of {s.Capabilities} capabilities {(team ? "hold" : "are delivered")}, {s.DeliveredInPeriod} of them in these two weeks.", text);
        Assert.Contains(team ? $"{s.TitleNext} ({s.KeyNext}) is likely to finish next, by " : $"{s.TitleNext} is likely to finish next, by ", text);
        if (!team) foreach (var key in s.Keys) Assert.DoesNotContain(key, text);

        double Of(string element, string edge) => m.GetProperty(element).GetProperty(edge).GetDouble();
        var box = summary.GetProperty("box");
        Assert.True(box.GetProperty("top").GetDouble() >= Of("masthead", "bottom") - Tolerance, $"the paragraph starts above the masthead's end: {m}");
        Assert.True(box.GetProperty("bottom").GetDouble() <= Of("figures", "top") + Tolerance, $"the paragraph runs into the figures: {m}");
        Assert.True(
            summary.GetProperty("scrollWidth").GetDouble() <= summary.GetProperty("clientWidth").GetDouble() + Tolerance,
            $"the paragraph's words run past it: {m}");
        Assert.True(box.GetProperty("right").GetDouble() <= m.GetProperty("sheet").GetProperty("right").GetDouble() + Tolerance, $"the paragraph runs past the sheet: {m}");
    }

    /// <summary>The foot of the sheet - its words, where it sits, how it lies on this profile and the colours it is drawn in - read in one script so they are one moment.</summary>
    private const string DefinitionsScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const sheet = document.querySelector('.hatch-ambition-report-sheet');
          const section = document.querySelector('.hatch-ambition-report-definitions');
          const items = [...(section?.querySelectorAll('.hatch-ambition-report-definitions__item') ?? [])];
          const foots = [...(section?.querySelectorAll('.hatch-ambition-report-definitions__foot') ?? [])];
          const time = section?.querySelector('time');
          const months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
          const two = (n) => String(n).padStart(2, '0');
          const read = time ? new Date(time.getAttribute('datetime')) : null;
          const expected = read === null ? null
            : `Board read on ${read.getDate()} ${months[read.getMonth()]}${read.getFullYear() === new Date().getFullYear() ? '' : ' ' + read.getFullYear()} at ${two(read.getHours())}:${two(read.getMinutes())}.`;
          return {
            search: location.search,
            theme: document.documentElement.getAttribute('data-theme'),
            count: document.querySelectorAll('.hatch-ambition-report-definitions').length,
            label: section?.getAttribute('aria-label') ?? null,
            heading: section?.querySelector('h3')?.textContent ?? null,
            lastOfSheet: !!section && sheet?.lastElementChild === section,
            terms: items.map((i) => i.querySelector('dt')?.textContent ?? null),
            texts: items.map((i) => i.querySelector('dd')?.textContent ?? null),
            items: items.map((i) => ({ box: box(i), dt: box(i.querySelector('dt')), dd: box(i.querySelector('dd')), ddScroll: i.querySelector('dd')?.scrollWidth ?? 0, ddClient: i.querySelector('dd')?.clientWidth ?? 0 })),
            foots: foots.map((p) => p.textContent),
            footBoxes: foots.map(box),
            readAt: time?.getAttribute('datetime') ?? null,
            expectedLine: expected,
            ink: section ? getComputedStyle(section.querySelector('dd')).color : null,
            muted: foots[0] ? getComputedStyle(foots[0]).color : null,
            card: sheet ? getComputedStyle(sheet).backgroundColor : null,
            rule: section ? getComputedStyle(section).borderTopWidth : null,
            section: box(section),
            sheet: box(sheet),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    private static readonly string[] ClientTerms = ["Delivered.", "Likely done.", "Sooner or later."];
    private static readonly string[] TeamTerms = ["Holds.", "Likely done.", "Sooner or later."];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDefinitions_ReadAtTheDesktopProfile() => RunDefinitionsAsync("AmbitionDefinitionsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDefinitions_ReadAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunDefinitionsAsync("AmbitionDefinitionsPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2874's page criteria, rendered: the foot of the report. The figures
    /// case's four ambitions, opened on <c>/ambitions?view=report</c>, then read
    /// for the client and for the team (the <c>for</c> part of the address, which
    /// the Written for switch presses), in light and in dark. At the desk profile
    /// the three definitions sit side by side; at the <c>iPhone 14 Pro</c>
    /// profile they stack and nothing scrolls sideways. The section is the last
    /// thing on the sheet, the line says when the board was read in the page's
    /// own time zone from the read's own <c>readAt</c>, and pressing a reader asks
    /// for nothing.
    /// </summary>
    private async Task RunDefinitionsAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("filing the ambitions and back-dating them", () => SeedFiguresAsync(baseUrl, harness.Services));

            var reads = new List<string>();
            var reports = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", context =>
            {
                context.Request += (_, request) =>
                {
                    var path = new Uri(request.Url).AbsolutePath;
                    if (path.StartsWith("/api/ambitions", StringComparison.Ordinal)
                        || path.StartsWith("/api/ballot", StringComparison.Ordinal)
                        || path.StartsWith("/api/me/visits", StringComparison.Ordinal))
                    {
                        lock (reads) reads.Add($"{request.Method} {path}");
                    }
                };
                context.Response += async (_, response) =>
                {
                    if (new Uri(response.Url).AbsolutePath != "/api/ambitions/report") return;
                    try
                    {
                        var body = await response.TextAsync();
                        lock (reports) reports.Add(body);
                    }
                    catch (PlaywrightException)
                    {
                        // The page went away first; the case fails on what it did not see.
                    }
                };
                return Task.CompletedTask;
            }, reducedMotion: true);

            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-report-definitions");
            await UntilAsync(deadline, "waiting for the report's answer", () => { lock (reports) return reports.Count > 0; });
            if (!phone)
            {
                // The app scrolls its own box, so a desk screenshot holds the foot only in a tall window.
                await harness.SetViewportAsync(deadline, 1280, 1400);
            }

            foreach (var reader in new[] { "Client", "Team" })
            {
                if (reader == "Team")
                {
                    await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
                    await WaitForReaderAsync(harness, deadline, "Team");
                    await harness.WaitForFunctionAsync(
                        deadline, "waiting for the team's first term", "() => document.querySelector('.hatch-ambition-report-definitions dt')?.textContent === 'Holds.'");
                }

                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetThemeAsync(harness, deadline, theme);
                    var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the foot, {reader} {theme}", DefinitionsScript);
                    output.WriteLine($"{profileName} {reader} {theme}: {m}");
                    output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-definitions-{profileName}-{reader.ToLowerInvariant()}-{theme}")}");

                    string readAt;
                    lock (reports)
                    {
                        using var last = JsonDocument.Parse(reports[^1]);
                        readAt = last.RootElement.GetProperty("readAt").GetString()!;
                    }

                    AssertDefinitions(m, readAt, team: reader == "Team", phone);
                }
            }

            // Pressing a reader asked for nothing: the foot is the same read, in other words.
            await Task.Delay(500);
            lock (reads)
            {
                Assert.True(reads.All(r => r == "GET /api/ambitions/report"), $"the page asked for more than the report: {string.Join(", ", reads)}");
                Assert.True(reads.Count > 0, "the page never asked for the report");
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

    /// <summary>The foot as a reader sees it, and how it lies on this profile.</summary>
    private static void AssertDefinitions(JsonElement m, string readAt, bool team, bool phone)
    {
        static double Of(JsonElement el, string box, string side) => el.GetProperty(box).GetProperty(side).GetDouble();
        var words = $"{m.GetProperty("search").GetString()} {m.GetProperty("theme").GetString()} {(team ? "team" : "client")}";

        Assert.True(m.GetProperty("count").GetInt32() == 1, $"the section is not drawn once ({words}): {m}");
        Assert.Equal("How to read this report", m.GetProperty("label").GetString());
        Assert.Equal("How to read this report", m.GetProperty("heading").GetString());
        Assert.True(m.GetProperty("lastOfSheet").GetBoolean(), $"the section is not the last thing on the sheet ({words}): {m}");

        var terms = m.GetProperty("terms").EnumerateArray().Select(v => v.GetString()).ToArray();
        Assert.Equal(team ? TeamTerms : ClientTerms, terms);

        var texts = m.GetProperty("texts").EnumerateArray().Select(v => v.GetString()!).ToArray();
        Assert.Equal(3, texts.Length);
        if (team)
        {
            Assert.Contains("newest verdict is \"holds\"", texts[0]);
            Assert.Equal(
                "A range of dates worked out from the pace so far: how fast capabilities have come to hold since the start, and over the last three weeks. It is a forecast, not a promise, and it appears once three capabilities hold.",
                texts[1]);
        }
        else
        {
            Assert.Equal("A capability is delivered when the finished work has been checked and does what the capability says.", texts[0]);
            Assert.Equal(
                "A range of dates worked out from the pace so far: how fast capabilities have been delivered since the start, and over the last three weeks. It is a forecast, not a promise, and it appears once three capabilities are delivered.",
                texts[1]);

            // The client is told no column, key or verdict.
            var all = string.Join(' ', terms.Concat(texts));
            Assert.DoesNotMatch(@"(?i)\bholds?\b|verdict|column|[A-Z]{2,}-\d+", all);
        }
        Assert.Equal("How far the middle of that range moved since the start of the period. A move of three days or less reads as steady.", texts[2]);

        // The line is the read's own moment on the page's own clock, then who prepared it.
        var foots = m.GetProperty("foots").EnumerateArray().Select(v => v.GetString()).ToArray();
        Assert.Equal(2, foots.Length);
        Assert.Matches(@"^Board read on \d{1,2} [A-Z][a-z]+( \d{4})? at \d{2}:\d{2}\.$", foots[0]);
        Assert.Equal(m.GetProperty("expectedLine").GetString(), foots[0]);
        Assert.Equal("Prepared with Hatch", foots[1]);
        Assert.Equal(DateTimeOffset.Parse(readAt, CultureInfo.InvariantCulture), DateTimeOffset.Parse(m.GetProperty("readAt").GetString()!, CultureInfo.InvariantCulture));

        // The rule above it, and the definitions in order.
        Assert.True(double.Parse(m.GetProperty("rule").GetString()!.Replace("px", ""), CultureInfo.InvariantCulture) >= 1, $"no rule above the section: {m}");
        var items = m.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        if (phone)
        {
            // Stacked: one left edge, each box under the last.
            for (var i = 0; i < 3; i++)
            {
                Assert.True(Math.Abs(Of(items[i], "box", "left") - Of(items[0], "box", "left")) <= Tolerance, $"definition {i} is not on the first one's left edge ({words}): {m}");
                if (i > 0) Assert.True(Of(items[i], "box", "top") >= Of(items[i - 1], "box", "bottom") - Tolerance, $"definition {i} does not sit under the one before ({words}): {m}");
                Assert.True(Of(items[i], "dd", "top") >= Of(items[i], "dt", "bottom") - Tolerance, $"the words of definition {i} do not sit under its term ({words}): {m}");
            }
        }
        else
        {
            // Side by side: one top, each to the right of the last.
            for (var i = 1; i < 3; i++)
            {
                Assert.True(Math.Abs(Of(items[i], "box", "top") - Of(items[0], "box", "top")) <= Tolerance, $"definition {i} is not level with the first ({words}): {m}");
                Assert.True(Of(items[i], "box", "left") >= Of(items[i - 1], "box", "right") - Tolerance, $"definition {i} does not sit beside the one before ({words}): {m}");
            }
        }

        // Nothing is wider than the sheet or the page, and no line is cut.
        foreach (var item in items)
        {
            Assert.True(item.GetProperty("ddScroll").GetDouble() <= item.GetProperty("ddClient").GetDouble() + Tolerance, $"a definition's words are wider than its box ({words}): {m}");
            Assert.True(Of(item, "box", "right") <= Of(m, "sheet", "right") + Tolerance, $"a definition runs past the sheet ({words}): {m}");
        }
        Assert.True(Of(m, "section", "right") <= Of(m, "sheet", "right") + Tolerance, $"the section runs past the sheet ({words}): {m}");
        Assert.True(m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble(), $"the page scrolls sideways ({words}): {m}");

        // The words and the footer are readable on the sheet in this theme.
        var card = m.GetProperty("card").GetString()!;
        var ink = Contrast(m.GetProperty("ink").GetString()!, card);
        var muted = Contrast(m.GetProperty("muted").GetString()!, card);
        Assert.True(ink >= 4.5, $"the definitions are {ink:0.00}:1 on the sheet ({words})");
        Assert.True(muted >= 4.5, $"the footer lines are {muted:0.00}:1 on the sheet ({words})");
    }

    /// <summary>What the figures case filed, and what each figure is to read.</summary>
    private sealed record Figures(
        string TitleNext, string KeyNext, string[] Keys, int Capabilities, int Holds, int InFlight, int Waiting, int NotStarted,
        int DeliveredInPeriod, int OpenEpics, decimal Spent);

    private const string TitleRunning = "Partners order without a phone call";
    private const string TitleSoon = "Staff see every order at a glance";
    private const string TitleDone = "Invoices reach the right person";

    /// <summary>The written name of the running ambition's third capability, the first of the twelve held on one day. No other has one.</summary>
    private const string NamedCapability = "Orders without a call";

    /// <summary>
    /// Three ambitions in the implementation column and one finished, with every
    /// date put back in the past.
    ///
    /// <para>The first started 30 days ago with six capabilities: four hold, held
    /// 25, 12, 8 and 3 days ago, so three came in the last two weeks; one is
    /// served by an open epic and one by an epic a person has held. An epic under
    /// it closed 5 days ago and the story under that 4 days ago. It has a budget.
    /// Its pace puts its finish about a fortnight out.</para>
    ///
    /// <para>The second has two capabilities and none held, so no range, and no
    /// budget. The third was filed 12 days ago and finished 2 days ago with three
    /// of four held, 11, 10 and 9 days ago: its own pace would have it done in a
    /// few days, sooner than the first, so it is the one the report must not call
    /// next.</para>
    ///
    /// <para>One session on the first has no price, and four are priced.</para>
    /// </summary>
    private static async Task<Figures> SeedFiguresAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board[board.IndexOf(terminal) - 2];

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));

        async Task<(IssueDto Ambition, List<long> Capabilities)> FileAmbitionAsync(string title, int capabilities)
        {
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "ambition", title, null, null, null, null));
            var ids = new List<long>();
            for (var i = 1; i <= capabilities; i++)
                ids.Add((await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities", new($"{title}, part {i}", "Look at it and count"))).Id);
            return (ambition, ids);
        }

        async Task<IssueDto> FileUnderAsync(string type, string title, string parentKey, long? serves = null)
        {
            var issue = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, type, title, null, parentKey, null, null));
            if (serves is { } capability) await ServesAsync(http, issue.Key, capability);
            return issue;
        }

        async Task HoldsAsync(IssueDto ambition, long capability) =>
            await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                http, $"/api/issues/{ambition.Key}/capabilities/{capability}/verdicts", new("holds", "the staging flow", "aaa1111"));

        var (first, firstCaps) = await FileAmbitionAsync(TitleRunning, 6);
        foreach (var capability in firstCaps.Take(4)) await HoldsAsync(first, capability);
        var closedEpic = await FileUnderAsync("epic", "A partner order form", first.Key, firstCaps[0]);
        var closedStory = await FileUnderAsync("story", "The order form's first screen", closedEpic.Key);
        var flyingEpic = await FileUnderAsync("epic", "Order notices for staff", first.Key, firstCaps[4]);
        var heldEpic = await FileUnderAsync("epic", "Reconcile a partner's orders", first.Key, firstCaps[5]);

        var (second, secondCaps) = await FileAmbitionAsync(TitleSoon, 2);

        var (finished, finishedCaps) = await FileAmbitionAsync(TitleDone, 4);
        foreach (var capability in finishedCaps.Take(3)) await HoldsAsync(finished, capability);

        await SetBudgetAsync(http, first.Key, "900");
        await SetBudgetAsync(http, finished.Key, "100");

        var now = DateTimeOffset.UtcNow;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> IssueAsync(IssueDto dto)
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            return await db.Issues.WithKey(projectKey, number).SingleAsync();
        }

        // Where each stands, and since when.
        var firstIssue = await IssueAsync(first);
        firstIssue.StatusId = implementation.Id;
        firstIssue.StartedAt = now.AddDays(-30);
        var secondIssue = await IssueAsync(second);
        secondIssue.StatusId = implementation.Id;
        secondIssue.StartedAt = now.AddDays(-20);
        var finishedIssue = await IssueAsync(finished);
        finishedIssue.StatusId = terminal.Id;
        finishedIssue.StartedAt = now.AddDays(-12);
        finishedIssue.ClosedAt = now.AddDays(-2);

        var closed = await IssueAsync(closedEpic);
        closed.StatusId = terminal.Id;
        closed.ClosedAt = now.AddDays(-5);
        var story = await IssueAsync(closedStory);
        story.StatusId = terminal.Id;
        story.ClosedAt = now.AddDays(-4);
        (await IssueAsync(heldEpic)).Held = true;

        // When each capability came to hold: the events say when it was written, and the verdict rows with them.
        var delivered = new Dictionary<long, DateTimeOffset>();
        for (var i = 0; i < 4; i++) delivered[firstCaps[i]] = now.AddDays(new[] { -25, -12, -8, -3 }[i]);
        for (var i = 0; i < 3; i++) delivered[finishedCaps[i]] = now.AddDays(new[] { -11, -10, -9 }[i]);

        foreach (var (issue, started) in new[] { (firstIssue, firstIssue.StartedAt!.Value), (secondIssue, secondIssue.StartedAt!.Value), (finishedIssue, finishedIssue.StartedAt!.Value) })
        {
            var events = await db.IssueEvents
                .Where(e => e.IssueId == issue.Id && (e.Kind == EfHatchIssueEvent.CapabilityAdded || e.Kind == EfHatchIssueEvent.CapabilityJudged))
                .ToListAsync();
            foreach (var e in events)
            {
                if (e.Kind == EfHatchIssueEvent.CapabilityAdded)
                {
                    e.At = started;
                    continue;
                }

                using var payload = JsonDocument.Parse(e.Payload!);
                e.At = delivered[payload.RootElement.GetProperty("id").GetInt64()];
            }
        }

        foreach (var verdict in await db.CapabilityVerdicts.Where(v => delivered.Keys.Contains(v.CapabilityId)).ToListAsync())
            verdict.CreatedAt = delivered[verdict.CapabilityId];

        // What each has cost: four priced sessions and one without a price.
        decimal[] costs = [41.00m, 12.50m, 7.25m, 2.00m];
        db.WorkLog.AddRange(
            Session(firstIssue.Id, now.AddDays(-20), costs[0], implementation.Id),
            Session(firstIssue.Id, now.AddDays(-6), costs[1], implementation.Id),
            Session(firstIssue.Id, now.AddDays(-2), null, implementation.Id),
            Session(secondIssue.Id, now.AddDays(-5), costs[2], implementation.Id),
            Session(finishedIssue.Id, now.AddDays(-9), costs[3], implementation.Id));

        await db.SaveChangesAsync();

        return new Figures(
            TitleRunning, first.Key, [first.Key, second.Key, finished.Key, closedEpic.Key, closedStory.Key, flyingEpic.Key, heldEpic.Key],
            Capabilities: 12, Holds: 7, InFlight: 1, Waiting: 1, NotStarted: 3, DeliveredInPeriod: 6, OpenEpics: 2, Spent: costs.Sum());
    }

    private static async Task SetBudgetAsync(HttpClient http, string key, string amount)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/issues/{key}/budget")
        {
            Content = JsonContent.Create(new IssueBudgetRequest(amount), options: Web),
        };
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PATCH /api/issues/{key}/budget answered {(int)response.StatusCode}: {text}");
    }

    private static async Task ServesAsync(HttpClient http, string epicKey, long capabilityId)
    {
        using var response = await http.PutAsJsonAsync($"/api/issues/{epicKey}/serves", new IssueServesWriteRequest([capabilityId]), Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PUT /api/issues/{epicKey}/serves answered {(int)response.StatusCode}: {text}");
    }

    private static async Task<TResponse> GetAsync<TResponse>(HttpClient http, string path)
    {
        using var response = await http.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    /// <summary>One finished session, written to the work log directly as the Ambitions page's case writes its own. A null cost is a session the agent reported no price for.</summary>
    private static EfHatchWorkLogEntry Session(long issueId, DateTimeOffset start, decimal? costUsd, int statusId) =>
        new()
        {
            IssueId = issueId, SessionId = Guid.NewGuid().ToString("N"), StartedAt = start, EndedAt = start.AddMinutes(30),
            DurationMs = (long)TimeSpan.FromMinutes(30).TotalMilliseconds, CreatedAt = start.AddMinutes(30),
            IssueType = "ambition", PlaybookFromStatusId = statusId, PlaybookToStatusId = statusId, Outcome = ClaimOutcomes.Worked,
            Title = "a session", Summary = "what it did", CostUsd = costUsd,
        };

    private const string Lanes = ".hatch-ambition-lanes";
    private const string FirstLane = ".hatch-ambition-lane:nth-child(1)";
    private const string Callout = ".hatch-callout";
    private const string TitleEpic = "A partner order form";

    /// <summary>Every lane with its words, its marks and where they lie, the shared axis, today's line, the legend and the colours each is meant to read, in one script so they are one moment.</summary>
    private const string LanesScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const fill = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.backgroundColor = value;
            const read = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return read;
          };
          const text = (el, selector) => el?.querySelector(selector)?.textContent ?? null;
          const section = document.querySelector('.hatch-ambition-lanes');
          const page = document.querySelector('.hatch-page');
          const line = (el) => {
            const span = el?.querySelector('.hatch-ambition-lanes__today > span');
            return span ? { box: box(span), colour: getComputedStyle(span).borderLeftColor } : null;
          };
          const axis = (el) => (el ? {
            box: box(el.querySelector('.hatch-ambition-lanes__axis')),
            months: [...el.querySelectorAll('.hatch-ambition-lanes__month')].map((m) => ({ text: m.textContent, box: box(m) })),
            pill: text(el, '.hatch-ambition-lanes__pill'),
            pillBox: box(el.querySelector('.hatch-ambition-lanes__pill')),
          } : null);
          const lanes = [...(section?.querySelectorAll('.hatch-ambition-lane') ?? [])].map((li) => {
            const run = li.querySelector('.hatch-ambition-lane__run');
            return {
              box: box(li),
              sentence: text(li, '.hatch-visually-hidden'),
              title: text(li, '.hatch-ambition-lane__title'),
              titleBox: box(li.querySelector('.hatch-ambition-lane__title')),
              count: text(li, '.hatch-ambition-lane__count'),
              countBox: box(li.querySelector('.hatch-ambition-lane__count')),
              capabilityBar: box(li.querySelector('.hatch-ambition-bar')),
              finished: text(li, '.hatch-ambition-lane__finished'),
              finishedBox: box(li.querySelector('.hatch-ambition-lane__finished')),
              track: box(li.querySelector('.hatch-ambition-lane__track')),
              axis: li.querySelector('.hatch-ambition-lanes__axis') ? axis(li) : null,
              today: line(li),
              run: run ? { box: box(run), words: run.getAttribute('aria-label'), colour: getComputedStyle(run).backgroundColor } : null,
              dots: [...li.querySelectorAll('.hatch-ambition-lane__dot')].map((d) => ({
                text: d.textContent,
                words: d.getAttribute('aria-label'),
                box: box(d),
                scrollWidth: d.scrollWidth,
                clientWidth: d.clientWidth,
                ground: getComputedStyle(d).backgroundColor,
                ink: getComputedStyle(d).color,
              })),
            };
          });
          return {
            theme: document.documentElement.getAttribute('data-theme'),
            heading: text(section, 'h3'),
            section: box(section),
            figures: box(document.querySelector('.hatch-ambition-report-figures')),
            sheet: box(document.querySelector('.hatch-ambition-report-sheet')),
            axis: axis(section?.querySelector('.hatch-ambition-lanes__top')),
            today: line(section?.querySelector('.hatch-ambition-lanes__chart')),
            lanes,
            legend: [...(section?.querySelectorAll('.hatch-ambition-lanes__legend li') ?? [])].map((li) => li.textContent),
            legendBox: box(section?.querySelector('.hatch-ambition-lanes__legend')),
            nativeTooltips: section?.querySelectorAll('[title]').length ?? -1,
            ink: fill('var(--ink)'),
            green: fill('var(--success-fill)'),
            onGreen: fill('var(--on-capability-holds)'),
            pale: fill('var(--lane-run)'),
            card: fill('var(--card)'),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    /// <summary>The open tooltip: its words, line by line, what has the focus, and whether the tooltip lies inside the viewport.</summary>
    private const string CalloutScript = """
        () => {
          const all = [...document.querySelectorAll('.hatch-callout')];
          const el = all[0];
          const r = el.getBoundingClientRect();
          return {
            open: all.length,
            heading: el.querySelector('.hatch-callout__heading')?.textContent ?? null,
            dates: [...el.querySelectorAll('.hatch-ambition-lanes__tip-date')].map((p) => p.textContent),
            items: [...el.querySelectorAll('li')].map((li) => li.textContent),
            landed: [...el.querySelectorAll('.hatch-ambition-lanes__tip-landed')].map((p) => p.textContent),
            focused: document.activeElement?.getAttribute('aria-label') ?? null,
            describedBy: document.activeElement?.getAttribute('aria-describedby') ?? null,
            id: el.id,
            inside: r.left >= 0 && r.top >= 0 && r.right <= window.innerWidth && r.bottom <= window.innerHeight,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLanes_ReadAtTheDesktopProfile() => RunLanesAsync("AmbitionLanesDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLanes_ReadAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunLanesAsync("AmbitionLanesPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2889's page criteria, rendered: <c>Where each ambition stands</c> under
    /// the figures. One ambition under way and one finished, both started in the
    /// past, with verdicts put back to days that leave dots apart, two days close
    /// enough to be drawn as one dot, and one day of twelve. The lanes, the axis,
    /// today's line, the dots, their colours and the legend are read in light
    /// and in dark. On a desk a tooltip is opened by the pointer and then, on
    /// the run bar and a merged dot, by the keyboard, for the client and for the
    /// team. At the <c>iPhone 14 Pro</c> profile each lane is a block with its own
    /// months, and nothing scrolls sideways.
    /// </summary>
    private async Task RunLanesAsync(string name, string profileName, DeviceProfile? profile)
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
            var seeded = await deadline.BoundAsync("filing the ambitions and back-dating them", () => SeedLanesAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, $"{Lanes} {FirstLane} .hatch-ambition-lane__dot >> nth=0");
            // The app scrolls its own box, so a desk screenshot holds both lanes and the legend only in a tall window.
            if (!phone) await harness.SetViewportAsync(deadline, 1280, 1100);

            // Each day as the page's own browser says it, by how many days ago it was.
            var words = new Dictionary<int, string>();
            foreach (var ago in new[] { 60, 40, 39, 30, 20, 5, 4 })
            {
                var day = await harness.EvaluateAsync<JsonElement>(
                    deadline, $"reading the day {ago} days ago",
                    "(at) => { const d = new Date(at); return { day: d.getDate(), month: d.getMonth(), year: d.getFullYear(), thisYear: new Date().getFullYear() }; }",
                    seeded.Now.AddDays(-ago).ToString("O"));
                words[ago] = $"{day.GetProperty("day").GetInt32()} {Months[day.GetProperty("month").GetInt32()]}"
                    + (day.GetProperty("year").GetInt32() == day.GetProperty("thisYear").GetInt32() ? "" : $" {day.GetProperty("year").GetInt32()}");
            }

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the lanes, {theme}", LanesScript);
                output.WriteLine($"{profileName} {theme}: {m}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-lanes-{profileName}-{theme}")}");

                AssertLanes(m, words, phone);
                var contrast = Contrast(m.GetProperty("onGreen").GetString()!, m.GetProperty("green").GetString()!);
                output.WriteLine($"{profileName} {theme}: the number on the green is {contrast.ToString("0.00", CultureInfo.InvariantCulture)}:1");
                Assert.True(contrast >= 4.5, $"the number in a dot is {contrast:0.00}:1 on the green in {theme}");
            }

            if (!phone) await ReadTooltipsAsync(harness, deadline, seeded, words);
            else await ReadNamedDotByKeyboardAsync(harness, deadline, words);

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

    /// <summary>The lanes as a reader sees them on this profile.</summary>
    private static void AssertLanes(JsonElement m, Dictionary<int, string> words, bool phone)
    {
        static double Of(JsonElement el, string box, string side) => el.GetProperty(box).GetProperty(side).GetDouble();
        static List<string?> Said(JsonElement el, string property) => el.EnumerateArray().Select(v => v.GetProperty(property).GetString()).ToList();

        Assert.Equal("Where each ambition stands", m.GetProperty("heading").GetString());
        Assert.True(Of(m, "section", "top") >= Of(m, "figures", "bottom") - Tolerance, $"the lanes are not under the figures: {m}");
        // The ambition under way had a range at the start of the period, so the legend names the outline too.
        Assert.Equal(
            [
                "The run so far", "A day capabilities were delivered", "Today", "The likely finish",
                "Where it stood at the start of the period",
            ],
            m.GetProperty("legend").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(0, m.GetProperty("nativeTooltips").GetInt32());

        var lanes = m.GetProperty("lanes").EnumerateArray().ToList();
        Assert.Equal(2, lanes.Count);
        var (running, finished) = (lanes[0], lanes[1]);
        Assert.True(Of(m, "legendBox", "top") >= Of(finished, "box", "bottom") - Tolerance, $"the legend is not under the chart: {m}");

        Assert.Equal(TitleRunning, running.GetProperty("title").GetString());
        Assert.Equal(TitleDone, finished.GetProperty("title").GetString());
        // The sentence goes on to the forecast, whose dates the forecast's own case reads.
        var said = running.GetProperty("sentence").GetString()!;
        Assert.StartsWith(
            $"{TitleRunning}. 15 of 16 capabilities delivered. Started {words[60]}. Capabilities were delivered on 4 days. Likely to finish ",
            said);
        Assert.Contains(" later than at the start of the period.", said);
        Assert.Equal(
            $"{TitleDone}. 2 of 3 capabilities delivered. Started {words[30]}, finished {words[4]}. Capabilities were delivered on 2 days.",
            finished.GetProperty("sentence").GetString());

        // Two days a day apart are one dot on either width, and the day of twelve says twelve.
        var dots = running.GetProperty("dots");
        Assert.Equal(["2", "12", "1"], Said(dots, "text"));
        Assert.Equal(
            [
                $"2 capabilities delivered on 2 days, {words[40]} to {words[39]}",
                $"12 capabilities delivered on {words[20]}",
                $"1 capability delivered on {words[5]}",
            ],
            Said(dots, "words"));
        Assert.Equal(["2"], Said(finished.GetProperty("dots"), "text"));

        Assert.Equal($"Started {words[60]}, 60 days so far", running.GetProperty("run").GetProperty("words").GetString());
        Assert.Equal($"Started {words[30]}, finished {words[4]}, 26 days", finished.GetProperty("run").GetProperty("words").GetString());

        var ink = m.GetProperty("ink").GetString();
        var green = m.GetProperty("green").GetString();
        var pale = m.GetProperty("pale").GetString();
        Assert.NotEqual(green, pale);
        Assert.NotEqual(m.GetProperty("card").GetString(), pale);
        Assert.NotEqual("rgba(0, 0, 0, 0)", pale);

        foreach (var lane in lanes)
        {
            // Today's line is the shared one on a desk and the block's own on a phone.
            var today = phone ? lane.GetProperty("today") : m.GetProperty("today");
            Assert.Equal(ink, today.GetProperty("colour").GetString());
            var at = Of(today, "box", "left") + Of(today, "box", "width") / 2;
            Assert.True(at > Of(lane, "track", "left") && at < Of(lane, "track", "right"), $"today's line is not on the lane: {m}");
            Assert.True(
                Of(today, "box", "top") <= Of(lane, "track", "top") + Tolerance && Of(today, "box", "bottom") >= Of(lane, "track", "bottom") - Tolerance,
                $"today's line does not cross the lane: {m}");

            Assert.Equal(pale, lane.GetProperty("run").GetProperty("colour").GetString());
            var own = lane.GetProperty("dots").EnumerateArray().ToList();
            for (var i = 0; i < own.Count; i++)
            {
                Assert.Equal(green, own[i].GetProperty("ground").GetString());
                Assert.Equal(m.GetProperty("onGreen").GetString(), own[i].GetProperty("ink").GetString());
                Assert.True(
                    own[i].GetProperty("scrollWidth").GetDouble() <= own[i].GetProperty("clientWidth").GetDouble() + Tolerance,
                    $"a number runs past its dot: {own[i]}");
                if (i > 0) Assert.True(Of(own[i], "box", "left") >= Of(own[i - 1], "box", "right") - Tolerance, $"two dots overlap: {m}");
            }
        }

        // The run under way ends at today's line; the finished one short of it.
        var runningToday = phone ? running.GetProperty("today") : m.GetProperty("today");
        var runEnd = running.GetProperty("run").GetProperty("box").GetProperty("right").GetDouble();
        Assert.True(Math.Abs(runEnd - (Of(runningToday, "box", "left") + 1)) <= 2, $"the run does not reach today: {m}");
        var finishedToday = phone ? finished.GetProperty("today") : m.GetProperty("today");
        var finishedEnd = finished.GetProperty("run").GetProperty("box").GetProperty("right").GetDouble();
        Assert.True(finishedEnd < Of(finishedToday, "box", "left"), $"the finished run reaches today: {m}");

        // The months run along the top, apart from one another, with the pill under them.
        foreach (var axis in phone ? lanes.Select(l => l.GetProperty("axis")).ToList() : [m.GetProperty("axis")])
        {
            Assert.Equal("Today", axis.GetProperty("pill").GetString());
            var months = axis.GetProperty("months").EnumerateArray().ToList();
            Assert.NotEmpty(months);
            for (var i = 1; i < months.Count; i++)
                Assert.True(Of(months[i], "box", "left") >= Of(months[i - 1], "box", "right") - Tolerance, $"two months run together: {axis}");
            Assert.True(Of(axis, "pillBox", "top") >= Of(months[0], "box", "bottom") - 2, $"the pill is not under the months: {axis}");
            Assert.True(Of(axis, "pillBox", "right") <= Of(axis, "box", "right") + Tolerance, $"the pill runs past the axis: {axis}");
            // Centred on today's line, or held against an end where today is nearer than half a pill.
            var line = phone ? lanes[0].GetProperty("today") : m.GetProperty("today");
            var at = Of(line, "box", "left") + Of(line, "box", "width") / 2;
            var centre = Of(axis, "pillBox", "left") + Of(axis, "pillBox", "width") / 2;
            var held = Math.Abs(Of(axis, "pillBox", "right") - Of(axis, "box", "right")) <= Tolerance;
            Assert.True(Math.Abs(centre - at) <= 1 || (held && at > centre), $"the pill does not head today's line: {m}");
        }

        if (phone) Assert.StartsWith("15 of 16 delivered · likely ", running.GetProperty("count").GetString());
        else Assert.Equal("15 of 16 delivered", running.GetProperty("count").GetString());
        if (!phone)
        {
            Assert.Equal($"Finished {words[4]}", finished.GetProperty("finished").GetString());
            Assert.True(Of(finished, "finishedBox", "left") >= finishedEnd - Tolerance, $"the finishing day is not after the bar: {m}");
            Assert.True(
                Of(finished, "finishedBox", "left") >= Of(finishedToday, "box", "right") || Of(finished, "finishedBox", "right") <= Of(finishedToday, "box", "left"),
                $"the finishing day runs across today's line: {m}");
            Assert.True(Of(finished, "finishedBox", "right") <= Of(m, "sheet", "right") + Tolerance, $"the finishing day runs past the sheet: {m}");
            foreach (var lane in lanes)
            {
                Assert.True(Of(lane, "titleBox", "right") <= Of(lane, "track", "left") + Tolerance, $"the title is not left of the lane: {m}");
                Assert.True(Of(lane, "capabilityBar", "width") > 0, $"a lane has no capability bar: {m}");
                // One axis: every lane's pane stands where the months do.
                var axis = m.GetProperty("axis");
                Assert.True(Math.Abs(Of(lane, "track", "left") - Of(axis, "box", "left")) <= Tolerance, $"a lane is off the axis: {m}");
                Assert.True(Math.Abs(Of(lane, "track", "width") - Of(axis, "box", "width")) <= Tolerance, $"a lane is not as wide as the axis: {m}");
            }
        }
        else
        {
            Assert.Equal($"2 of 3 delivered · Finished {words[4]}", finished.GetProperty("count").GetString());
            foreach (var lane in lanes)
            {
                Assert.True(Of(lane.GetProperty("axis"), "box", "top") >= Of(lane, "titleBox", "bottom") - Tolerance, $"the months are not under the title: {m}");
                Assert.True(Of(lane, "track", "top") >= Of(lane.GetProperty("axis"), "box", "bottom") - Tolerance, $"the lane is not under its months: {m}");
                Assert.True(Of(lane, "countBox", "top") >= Of(lane, "track", "bottom") - Tolerance, $"the count is not under the lane: {m}");
                Assert.True(Math.Abs(Of(lane, "track", "width") - Of(lane, "box", "width")) <= Tolerance, $"the lane is not the block's width: {m}");
            }
        }

        AssertFits(m);
    }

    /// <summary>A tooltip by the pointer, then by the keyboard alone, and then in the team's words.</summary>
    private async Task ReadTooltipsAsync(E2eHarness harness, Deadline deadline, LaneSeed s, Dictionary<int, string> words)
    {
        var page = harness.Page!;
        var twelve = $"{FirstLane} .hatch-ambition-lane__dot:text-is(\"12\")";
        var statements = Enumerable.Range(3, 12).Select(i => $"{TitleRunning}, part {i}").ToList();
        statements[0] = $"{NamedCapability} {statements[0]}";
        await SetThemeAsync(harness, deadline, "light");

        async Task<JsonElement> CalloutAsync(string label, string heading)
        {
            await harness.WaitForFunctionAsync(
                deadline, $"waiting for the tooltip: {label}",
                "(heading) => document.querySelector('.hatch-callout__heading')?.textContent === heading", heading);
            var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the tooltip: {label}", CalloutScript);
            output.WriteLine($"tooltip {label}: {read}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-lanes-tooltip-{label}")}");
            Assert.Equal(1, read.GetProperty("open").GetInt32());
            Assert.True(read.GetProperty("inside").GetBoolean(), $"the tooltip leaves the viewport: {read}");
            return read;
        }

        static List<string?> List(JsonElement el, string property) => el.GetProperty(property).EnumerateArray().Select(v => v.GetString()).ToList();

        // The pointer, on the day of twelve: the day, each statement and the epic by its title, with no key.
        await deadline.BoundAsync("resting on the dot of twelve", () => page.Locator(twelve).HoverAsync());
        var hovered = await CalloutAsync("hover", words[20]);
        Assert.Equal([.. statements, TitleEpic], List(hovered, "items"));
        Assert.Equal(["Landed"], List(hovered, "landed"));
        await AssertNameLeadsAsync(harness, deadline);
        await deadline.BoundAsync("moving off", () => page.Mouse.MoveAsync(0, 0));
        await harness.WaitForHiddenAsync(deadline, Callout);

        // The keyboard: from Share, Download PDF is the next stop, then the first lane's bar, then its first dot.
        await deadline.BoundAsync("focusing Share", () => page.Locator(".hatch-ambition-report-share .hatch-menu__trigger").FocusAsync());
        await harness.PressKeyAsync(deadline, "Tab");
        Assert.True(
            await harness.EvaluateAsync<bool>(deadline, "reading what Tab reached", "() => document.activeElement?.matches('.hatch-ambition-report-pdf--toolbar') === true"),
            "Tab from Share does not reach Download PDF");
        await harness.PressKeyAsync(deadline, "Tab");
        var ran = $"Started {words[60]}, 60 days so far";
        var bar = await CalloutAsync("keyboard-bar", ran);
        Assert.Equal(ran, bar.GetProperty("focused").GetString());

        await harness.PressKeyAsync(deadline, "Tab");
        var merged = await CalloutAsync("keyboard-merged", "2 delivered on 2 days");
        Assert.Equal([words[40], words[39]], List(merged, "dates"));
        Assert.Equal([$"{TitleRunning}, part 1", $"{TitleRunning}, part 2"], List(merged, "items"));
        Assert.Equal(merged.GetProperty("id").GetString(), merged.GetProperty("describedBy").GetString());

        await harness.PressKeyAsync(deadline, "Escape");
        await harness.WaitForHiddenAsync(deadline, Callout);

        // The team reads the key beside the epic's title, and beside the ambition's.
        await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
        await WaitForReaderAsync(harness, deadline, "Team");
        await deadline.BoundAsync("resting on the dot of twelve again", () => page.Locator(twelve).HoverAsync());
        var team = await CalloutAsync("team", words[20]);
        Assert.Equal($"{TitleEpic} {s.EpicKey}", List(team, "items")[^1]);
        // The same capabilities, named the same, whoever reads.
        Assert.Equal(statements, List(team, "items").Take(statements.Count).ToList());
        await AssertNameLeadsAsync(harness, deadline);

        var m = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the lanes for the team", LanesScript);
        output.WriteLine($"team: {m}");
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "ambition-lanes-desktop-team")}");
        var first = m.GetProperty("lanes").EnumerateArray().First();
        Assert.Equal($"{TitleRunning} {s.AmbitionKey}", first.GetProperty("title").GetString());
        Assert.Equal("15 of 16 hold", first.GetProperty("count").GetString());
    }

    /// <summary>
    /// In the open tooltip, the named capability's name is its own bold span before
    /// the statement, and a capability with no name has no such span.
    /// </summary>
    private async Task AssertNameLeadsAsync(E2eHarness harness, Deadline deadline)
    {
        var read = await harness.EvaluateAsync<JsonElement>(
            deadline, "reading the names in the tooltip",
            """
            () => {
              const items = [...document.querySelectorAll('.hatch-callout li')];
              const spans = items.map((li) => li.querySelector('.hatch-ambition-lanes__tip-name'));
              return {
                named: spans.filter(Boolean).map((el) => el.textContent),
                first: items[0].firstElementChild === spans[0],
                weight: spans[0] ? Number(getComputedStyle(spans[0]).fontWeight) : 0,
                second: spans[1] === null,
              };
            }
            """);
        output.WriteLine($"names in the tooltip: {read}");

        Assert.Equal([NamedCapability], read.GetProperty("named").EnumerateArray().Select(v => v.GetString()).ToList());
        Assert.True(read.GetProperty("first").GetBoolean(), "the name is not the first thing in its line");
        Assert.True(read.GetProperty("weight").GetInt32() >= 600, "the name is not bold");
        Assert.True(read.GetProperty("second").GetBoolean(), "a capability with no name has a name's span");
    }

    /// <summary>The phone's touch opens no tooltip, so the dot of twelve is read there by focusing it.</summary>
    private async Task ReadNamedDotByKeyboardAsync(E2eHarness harness, Deadline deadline, Dictionary<int, string> words)
    {
        var page = harness.Page!;
        var twelve = $"{FirstLane} .hatch-ambition-lane__dot:text-is(\"12\")";

        await deadline.BoundAsync("focusing the dot of twelve", () => page.Locator(twelve).FocusAsync());
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the tooltip on the dot of twelve",
            "(heading) => document.querySelector('.hatch-callout__heading')?.textContent === heading", words[20]);
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "ambition-lanes-tooltip-phone-keyboard")}");

        var items = await harness.EvaluateAsync<JsonElement>(
            deadline, "reading the tooltip on the phone",
            "() => [...document.querySelectorAll('.hatch-callout li')].map((li) => li.textContent)");
        Assert.Equal($"{NamedCapability} {TitleRunning}, part 3", items[0].GetString());
        Assert.Equal($"{TitleRunning}, part 4", items[1].GetString());
        await AssertNameLeadsAsync(harness, deadline);
    }

    /// <summary>The WCAG contrast of two <c>rgb(...)</c> colours as the browser computed them.</summary>
    private static double Contrast(string a, string b)
    {
        static double Luminance(string colour)
        {
            var c = colour[(colour.IndexOf('(') + 1)..colour.IndexOf(')')]
                .Split(',')
                .Take(3)
                .Select(part => double.Parse(part, CultureInfo.InvariantCulture) / 255)
                .Select(v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))
                .ToArray();
            return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
        }

        var (one, two) = (Luminance(a), Luminance(b));
        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    /// <summary>What the lanes case filed, and the instant every date was put back from.</summary>
    private sealed record LaneSeed(DateTimeOffset Now, string AmbitionKey, string EpicKey);

    /// <summary>
    /// Two ambitions started in the past. The first, 60 days ago and under way,
    /// with sixteen capabilities: one held 40 days ago and one 39, twelve held 20
    /// days ago - the day the epic under it closed - and one 5 days ago. The
    /// second, started 30 days ago and finished 4 days ago, with three, two of
    /// them held 12 and 10 days ago.
    /// </summary>
    private static async Task<LaneSeed> SeedLanesAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board[board.IndexOf(terminal) - 2];

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        var now = DateTimeOffset.UtcNow;
        var delivered = new Dictionary<long, DateTimeOffset>();

        async Task<IssueDto> FileAmbitionAsync(string title, int capabilities, int[] heldDaysAgo)
        {
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "ambition", title, null, null, null, null));
            for (var i = 0; i < capabilities; i++)
            {
                var capability = (await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities", new($"{title}, part {i + 1}", "Look at it and count", null, title == TitleRunning && i == 2 ? NamedCapability : null))).Id;
                if (i >= heldDaysAgo.Length) continue;

                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities/{capability}/verdicts", new("holds", "the staging flow", "aaa1111"));
                delivered[capability] = now.AddDays(-heldDaysAgo[i]);
            }

            return ambition;
        }

        var running = await FileAmbitionAsync(TitleRunning, 16, [40, 39, .. Enumerable.Repeat(20, 12), 5]);
        var done = await FileAmbitionAsync(TitleDone, 3, [12, 10]);
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "epic", TitleEpic, null, running.Key, null, null));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> IssueAsync(IssueDto dto)
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            return await db.Issues.WithKey(projectKey, number).SingleAsync();
        }

        var runningIssue = await IssueAsync(running);
        runningIssue.StatusId = implementation.Id;
        runningIssue.StartedAt = now.AddDays(-60);
        var doneIssue = await IssueAsync(done);
        doneIssue.StatusId = terminal.Id;
        doneIssue.StartedAt = now.AddDays(-30);
        doneIssue.ClosedAt = now.AddDays(-4);
        var landed = await IssueAsync(epic);
        landed.StatusId = terminal.Id;
        landed.ClosedAt = now.AddDays(-20);

        foreach (var issue in new[] { runningIssue, doneIssue })
        {
            var events = await db.IssueEvents
                .Where(e => e.IssueId == issue.Id && (e.Kind == EfHatchIssueEvent.CapabilityAdded || e.Kind == EfHatchIssueEvent.CapabilityJudged))
                .ToListAsync();
            foreach (var e in events)
            {
                if (e.Kind == EfHatchIssueEvent.CapabilityAdded)
                {
                    e.At = issue.StartedAt!.Value;
                    continue;
                }

                using var payload = JsonDocument.Parse(e.Payload!);
                e.At = delivered[payload.RootElement.GetProperty("id").GetInt64()];
            }
        }

        foreach (var verdict in await db.CapabilityVerdicts.Where(v => delivered.Keys.Contains(v.CapabilityId)).ToListAsync())
            verdict.CreatedAt = delivered[verdict.CapabilityId];

        await db.SaveChangesAsync();

        return new LaneSeed(now, running.Key, epic.Key);
    }

    // ---- The open epics under each lane (HA-2891) ----

    private const string TitleStanding = "Orders by phone";
    private const string EpicBefore = "Phone order form";
    private const string EpicIn = "Order status page";
    private const string EpicAfter = "Order receipts";
    private const string EpicWaiting = "Refund policy";
    private const string EpicOld = "Old catalog import";

    /// <summary>How many days ago each epic was filed, in the order they are filed: the last is before the axis begins.</summary>
    private static readonly int[] EpicFiledAgo = [10, 5, 3, 7, 100];

    /// <summary>The lane's epic rows with their words, bars, chips and where they lie, the legend and the colours each is meant to read, in one script so they are one moment.</summary>
    private const string EpicsScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const fill = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.backgroundColor = value;
            const read = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return read;
          };
          const section = document.querySelector('.hatch-ambition-lanes');
          const page = document.querySelector('.hatch-page');
          const lane = section?.querySelector('.hatch-ambition-lane');
          const run = lane?.querySelector('.hatch-ambition-lane__run');
          const rows = [...(section?.querySelectorAll('.hatch-ambition-lane__epic') ?? [])].map((li) => {
            const bar = li.querySelector('.hatch-ambition-lane__epic-bar');
            const chip = li.querySelector('.hatch-ambition-chip');
            const serves = li.querySelector('.hatch-ambition-lane__serves');
            const barStyle = bar ? getComputedStyle(bar) : null;
            return {
              title: li.querySelector('.hatch-ambition-lane__epic-title')?.textContent ?? null,
              titleBox: box(li.querySelector('.hatch-ambition-lane__epic-title')),
              sentence: li.querySelector('p.hatch-visually-hidden')?.textContent ?? null,
              box: box(li),
              track: box(li.querySelector('.hatch-ambition-lane__epic-track')),
              stand: box(li.querySelector('.hatch-ambition-lane__epic-stand')),
              under: li.querySelector('.hatch-ambition-lane__epic-stand--under') !== null,
              bar: bar ? {
                box: box(bar),
                words: bar.getAttribute('aria-label'),
                cut: bar.classList.contains('hatch-ambition-lane__epic-bar--cut'),
                ground: barStyle.backgroundColor,
                leftRadius: barStyle.borderTopLeftRadius,
                rightRadius: barStyle.borderTopRightRadius,
                focusable: bar.tabIndex === 0,
              } : null,
              chip: chip ? {
                text: chip.textContent,
                box: box(chip),
                dot: getComputedStyle(chip.querySelector('.hatch-ambition-chip__dot')).backgroundColor,
                hidden: chip.closest('[aria-hidden="true"]') !== null,
                scrollWidth: chip.scrollWidth,
                clientWidth: chip.clientWidth,
              } : null,
              serves: serves ? { text: serves.textContent, box: box(serves) } : null,
            };
          });
          const mark = section?.querySelector('.hatch-ambition-lanes__mark--epic');
          return {
            rows,
            hidden: [...(lane?.querySelectorAll('p.hatch-visually-hidden') ?? [])].map((p) => p.textContent),
            lane: box(lane),
            track: box(lane?.querySelector('.hatch-ambition-lane__track')),
            run: run ? { box: box(run), ground: getComputedStyle(run).backgroundColor } : null,
            today: box(section?.querySelector('.hatch-ambition-lanes__chart > .hatch-ambition-lanes__today > span')),
            legend: [...(section?.querySelectorAll('.hatch-ambition-lanes__legend li') ?? [])].map((li) => li.textContent),
            legendMark: mark ? getComputedStyle(mark).backgroundColor : null,
            sheet: box(document.querySelector('.hatch-ambition-report-sheet')),
            violet: fill('var(--type-epic)'),
            waiting: fill('var(--capability-waiting)'),
            card: fill('var(--card)'),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheEpics_ReadAtTheDesktopProfile() => RunEpicsAsync("AmbitionEpicsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheEpics_ReadAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunEpicsAsync("AmbitionEpicsPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2891's page criteria, rendered: the epics open under a lane. One
    /// ambition under way with five epics - one before the implementation
    /// column, one in it, one after it, one in it that waits on a person (a
    /// question held at hold level), and one filed before the axis begins. At
    /// the desk profile the rows, their bars, chips and serves words are read in
    /// light and in dark, written for the client and for the team, and the
    /// building epic's tooltip is opened by the pointer. At the
    /// <c>iPhone 14 Pro</c> profile no row is drawn, the legend has no entry for
    /// them and nothing scrolls sideways.
    /// </summary>
    private async Task RunEpicsAsync(string name, string profileName, DeviceProfile? profile)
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
            var seeded = await deadline.BoundAsync("filing the ambition and its epics", () => SeedEpicsAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, $"{Lanes} .hatch-ambition-lane__run");
            if (!phone)
            {
                await harness.WaitForVisibleAsync(deadline, $"{Lanes} .hatch-ambition-lane__epic >> nth=0");
                // The app scrolls its own box, so a desk screenshot holds the rows and the legend only in a tall window.
                await harness.SetViewportAsync(deadline, 1280, 1100);
            }
            else
            {
                // Nothing is drawn to wait for, so wait for the columns' read to be answered.
                await deadline.BoundAsync("waiting for the page to settle", () => harness.Page!.WaitForLoadStateAsync(LoadState.NetworkIdle));
            }

            // Each day as the page's own browser says it, by how many days ago it was.
            var words = new Dictionary<int, string>();
            foreach (var ago in EpicFiledAgo)
            {
                var day = await harness.EvaluateAsync<JsonElement>(
                    deadline, $"reading the day {ago} days ago",
                    "(at) => { const d = new Date(at); return { day: d.getDate(), month: d.getMonth(), year: d.getFullYear(), thisYear: new Date().getFullYear() }; }",
                    seeded.Now.AddDays(-ago).ToString("O"));
                words[ago] = $"{day.GetProperty("day").GetInt32()} {Months[day.GetProperty("month").GetInt32()]}"
                    + (day.GetProperty("year").GetInt32() == day.GetProperty("thisYear").GetInt32() ? "" : $" {day.GetProperty("year").GetInt32()}");
            }

            var violets = new Dictionary<string, string>();
            foreach (var reader in phone ? new[] { "Client" } : new[] { "Client", "Team" })
            {
                if (reader == "Team")
                {
                    await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
                    await WaitForReaderAsync(harness, deadline, "Team");
                }

                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetThemeAsync(harness, deadline, theme);
                    var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the epics, {reader} {theme}", EpicsScript);
                    output.WriteLine($"{profileName} {reader} {theme}: {m}");
                    output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-epics-{profileName}-{reader.ToLowerInvariant()}-{theme}")}");

                    AssertEpics(m, seeded, words, reader == "Team", phone);
                    violets[theme] = m.GetProperty("violet").GetString()!;

                    if (phone) continue;
                    var contrast = Contrast(m.GetProperty("violet").GetString()!, m.GetProperty("card").GetString()!);
                    output.WriteLine($"{profileName} {reader} {theme}: the violet on the sheet is {contrast.ToString("0.00", CultureInfo.InvariantCulture)}:1");
                    Assert.True(contrast >= 3, $"the violet bar is {contrast:0.00}:1 on the sheet in {theme}");
                }
            }

            Assert.NotEqual(violets["light"], violets["dark"]);

            if (!phone) await ReadEpicTooltipAsync(harness, deadline, seeded, words);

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

    /// <summary>The epic rows as a reader sees them on this profile.</summary>
    private static void AssertEpics(JsonElement m, EpicsSeed s, Dictionary<int, string> words, bool team, bool phone)
    {
        static double Of(JsonElement el, string box, string side) => el.GetProperty(box).GetProperty(side).GetDouble();

        var rows = m.GetProperty("rows").EnumerateArray().ToList();
        var legend = m.GetProperty("legend").EnumerateArray().Select(v => v.GetString()).ToList();

        if (phone)
        {
            // A phone leaves the rows out, the legend's entry for them, and their sentences.
            Assert.Empty(rows);
            Assert.DoesNotContain("An open epic", legend);
            Assert.Equal(JsonValueKind.Null, m.GetProperty("legendMark").ValueKind);
            Assert.Single(m.GetProperty("hidden").EnumerateArray());
            AssertFits(m);
            return;
        }

        Assert.Equal([EpicBefore, EpicIn, EpicAfter, EpicWaiting, EpicOld], s.Titles);
        Assert.Equal(5, rows.Count);
        // The key sits beside the title for the team alone.
        Assert.Equal(
            s.Titles.Select((t, i) => team ? $"{t} {s.Keys[i]}" : t),
            rows.Select(r => r.GetProperty("title").GetString()));

        // A chip finds its words by where the column stands among the others, or by the question; the team reads the column's own name.
        string[] chips = team
            ? [s.Before, s.Implementation, s.After, "Waiting on a person", s.Before]
            : ["Up next", "Building", "In review", "Waiting on a decision", "Up next"];
        Assert.Equal(chips, rows.Select(r => r.GetProperty("chip").GetProperty("text").GetString()));

        string?[] serves = ["serves #1, #3", null, "serves #2", "serves #1", null];
        Assert.Equal(
            serves.Select(x => x ?? (team ? "serves no capability yet" : null)),
            rows.Select(r => r.GetProperty("serves").ValueKind == JsonValueKind.Null ? null : r.GetProperty("serves").GetProperty("text").GetString()));

        // The lane's sentence, then one for each row.
        var hidden = m.GetProperty("hidden").EnumerateArray().Select(v => v.GetString()).ToList();
        Assert.Equal(6, hidden.Count);
        Assert.StartsWith($"{TitleStanding}", hidden[0]);
        for (var i = 0; i < 5; i++)
        {
            var name = team ? $"{s.Titles[i]} ({s.Keys[i]})" : s.Titles[i];
            var said = serves[i] is { } x ? $"{char.ToUpperInvariant(x[0])}{x[1..]}." : team ? "Serves no capability yet." : null;
            Assert.Equal(
                string.Join(" ", new[] { $"Open epic: {name}.", $"{chips[i]}.", said, $"Filed {words[EpicFiledAgo[i]]}." }.Where(p => p is not null)),
                hidden[i + 1]);
        }

        var violet = m.GetProperty("violet").GetString();
        var track = m.GetProperty("track");
        var today = m.GetProperty("today");
        var todayAt = today.GetProperty("left").GetDouble() + today.GetProperty("width").GetDouble() / 2;
        var legendRun = legend.IndexOf("The run so far");
        Assert.True(legendRun >= 0 && legend.IndexOf("An open epic") == legendRun + 1, $"the legend does not name an open epic after the run: {m}");
        Assert.Equal(violet, m.GetProperty("legendMark").GetString());

        var previousBottom = Of(m, "track", "bottom");
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var (bar, chip, own) = (row.GetProperty("bar"), row.GetProperty("chip"), row.GetProperty("track"));

            // Under the lane, in order, on the lane's own columns.
            Assert.True(Of(row, "box", "top") >= previousBottom - Tolerance, $"row {i} is not under the one before it: {m}");
            previousBottom = Of(row, "box", "bottom");
            Assert.True(Math.Abs(own.GetProperty("left").GetDouble() - track.GetProperty("left").GetDouble()) <= Tolerance, $"row {i} is off the lane's columns: {m}");
            Assert.True(Math.Abs(own.GetProperty("width").GetDouble() - track.GetProperty("width").GetDouble()) <= Tolerance, $"row {i} is not as wide as the lane: {m}");
            Assert.True(Of(row, "titleBox", "right") <= own.GetProperty("left").GetDouble() + Tolerance, $"row {i}'s title is not left of its bar: {m}");

            // Violet, thinner than the run, focusable for its tooltip, ending at today's line; flat at the left only where cut.
            Assert.Equal(violet, bar.GetProperty("ground").GetString());
            Assert.True(bar.GetProperty("focusable").GetBoolean(), $"row {i}'s bar takes no focus: {m}");
            Assert.True(Of(bar, "box", "height") < Of(m.GetProperty("run"), "box", "height"), $"row {i}'s bar is not thinner than the run: {m}");
            Assert.True(Math.Abs(Of(bar, "box", "right") - todayAt) <= 2, $"row {i}'s bar does not reach today: {m}");
            Assert.Equal($"{chips[i]} · filed {words[EpicFiledAgo[i]]}", bar.GetProperty("words").GetString());
            var cut = i == 4;
            Assert.Equal(cut, bar.GetProperty("cut").GetBoolean());
            if (cut)
            {
                Assert.True(Math.Abs(Of(bar, "box", "left") - own.GetProperty("left").GetDouble()) <= Tolerance, $"the cut bar does not start at the left edge: {m}");
                Assert.Equal("0px", bar.GetProperty("leftRadius").GetString());
            }
            else
            {
                Assert.True(Of(bar, "box", "left") > own.GetProperty("left").GetDouble(), $"row {i}'s bar starts at the edge: {m}");
                Assert.NotEqual("0px", bar.GetProperty("leftRadius").GetString());
            }

            Assert.NotEqual("0px", bar.GetProperty("rightRadius").GetString());

            // The chip's dot says it in colour as well as words: the waiting colour for the one that waits, the violet for the rest.
            Assert.Equal(i == 3 ? m.GetProperty("waiting").GetString() : violet, chip.GetProperty("dot").GetString());
            Assert.True(chip.GetProperty("hidden").GetBoolean());

            // Whole, and inside the lane: after today's line, or under the bar where too little lane is left after it.
            Assert.True(
                chip.GetProperty("scrollWidth").GetDouble() <= chip.GetProperty("clientWidth").GetDouble() + 1,
                $"row {i}'s chip words are cut: {m}");
            Assert.True(Of(chip, "box", "right") <= Of(m, "track", "right") + Tolerance, $"row {i}'s chip runs past the lane: {m}");
            Assert.True(Of(chip, "box", "right") <= Of(m, "sheet", "right") + Tolerance, $"row {i}'s chip runs past the sheet: {m}");
            if (row.GetProperty("under").GetBoolean())
                Assert.True(Of(row, "stand", "top") >= Of(bar, "box", "bottom") - Tolerance, $"row {i}'s chip is not under its bar: {m}");
            else
                Assert.True(Of(chip, "box", "left") >= todayAt - Tolerance, $"row {i}'s chip is not after today's line: {m}");
            if (row.GetProperty("serves").ValueKind != JsonValueKind.Null)
                Assert.True(Of(row.GetProperty("serves"), "box", "right") <= Of(m, "track", "right") + Tolerance, $"row {i}'s serves words run past the lane: {m}");
        }

        AssertFits(m);
    }

    /// <summary>The pointer on the building epic's bar: its tooltip says where it stands and the day it was filed.</summary>
    private async Task ReadEpicTooltipAsync(E2eHarness harness, Deadline deadline, EpicsSeed s, Dictionary<int, string> words)
    {
        await SetThemeAsync(harness, deadline, "light");
        await deadline.BoundAsync("resting on the second epic's bar", () => harness.Page!.Locator(".hatch-ambition-lane__epic-bar >> nth=1").HoverAsync());
        var heading = $"{s.Implementation} · filed {words[EpicFiledAgo[1]]}";
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the epic's tooltip",
            "(heading) => document.querySelector('.hatch-callout__heading')?.textContent === heading", heading);
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "ambition-epics-tooltip")}");
        await deadline.BoundAsync("moving off", () => harness.Page!.Mouse.MoveAsync(0, 0));
        await harness.WaitForHiddenAsync(deadline, Callout);
    }

    /// <summary>What the epics case filed: the instant every date was put back from, the epics' keys and titles in order, and the names of the columns they stand in.</summary>
    private sealed record EpicsSeed(DateTimeOffset Now, string[] Keys, string[] Titles, string Before, string Implementation, string After);

    /// <summary>
    /// One ambition started 60 days ago and under way, with three capabilities
    /// and none delivered, and five epics open under it in this order: before the
    /// implementation column and serving the first and third capability; in it
    /// and serving none; after it and serving the second; in it, serving the
    /// first, with a question held at hold level; and filed 100 days ago, before
    /// the axis begins, in the first column.
    /// </summary>
    private static async Task<EpicsSeed> SeedEpicsAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board.FirstOrDefault(s => s.IsImplementation && !s.IsTerminal) ?? board[board.IndexOf(terminal) - 2];
        var before = board[0];
        var after = board[board.IndexOf(implementation) + 1];
        Assert.True(board.IndexOf(before) < board.IndexOf(implementation), "the first column is not before the implementation column");
        Assert.False(after.IsTerminal, "the column after implementation is a closing one, so an epic there is not open");

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        var now = DateTimeOffset.UtcNow;

        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "ambition", TitleStanding, null, null, null, null));
        var capabilities = new List<long>();
        for (var i = 1; i <= 3; i++)
            capabilities.Add((await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                http, $"/api/issues/{ambition.Key}/capabilities", new($"{TitleStanding}, part {i}", "Look at it and count"))).Id);

        string[] titles = [EpicBefore, EpicIn, EpicAfter, EpicWaiting, EpicOld];
        long[][] serves = [[capabilities[0], capabilities[2]], [], [capabilities[1]], [capabilities[0]], []];
        var epics = new List<IssueDto>();
        foreach (var title in titles)
            epics.Add(await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "epic", title, null, ambition.Key, null, null)));

        for (var i = 0; i < epics.Count; i++)
        {
            if (serves[i].Length == 0) continue;

            using var response = await http.PutAsJsonAsync($"/api/issues/{epics[i].Key}/serves", new IssueServesWriteRequest(serves[i]), Web);
            Assert.True(response.IsSuccessStatusCode, $"PUT /api/issues/{epics[i].Key}/serves answered {(int)response.StatusCode}");
        }

        // The one that waits on a person: a question open on it, held at hold level.
        var question = await PostAsync<CommentCreateRequest, CommentDto>(
            http, $"/api/issues/{epics[3].Key}/comments",
            new("Which provider should refunds go through?", "question", null, [new("first provider", "Cheaper", true), new("second provider", "Faster")]));
        using (var level = await http.PutAsJsonAsync(
                   $"/api/issues/{epics[3].Key}/questions/{question.Id}/level", new QuestionLevelRequest(QuestionLevels.HoldName), Web))
            Assert.True(level.IsSuccessStatusCode, $"setting the question's level answered {(int)level.StatusCode}");

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> IssueAsync(IssueDto dto)
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            return await db.Issues.WithKey(projectKey, number).SingleAsync();
        }

        var running = await IssueAsync(ambition);
        running.StatusId = implementation.Id;
        running.StartedAt = now.AddDays(-60);

        int[] columns = [before.Id, implementation.Id, after.Id, implementation.Id, before.Id];
        for (var i = 0; i < epics.Count; i++)
        {
            var epic = await IssueAsync(epics[i]);
            epic.StatusId = columns[i];
            epic.CreatedAt = now.AddDays(-EpicFiledAgo[i]);
        }

        await db.SaveChangesAsync();

        return new EpicsSeed(now, epics.Select(e => e.Key).ToArray(), titles, before.Name, implementation.Name, after.Name);
    }

    // ---- What landed (HA-2872) ----

    private const string Landed = ".hatch-ambition-landed";
    internal const string TitlePaying = "Orders paid by card";
    internal const string TitleIdle = "Same day quotes";
    private const string ShippedNoted = "Card form at checkout";
    private const string ShippedBare = "Card receipts";
    internal const string OpenRefunds = "Refunds without a phone call, from the order page or from the receipt a customer was sent";
    private const string StoryType = "A customer types a card";
    private const string StorySave = "A customer saves a card";
    private const string StoryRefund = "A clerk refunds a sale";
    private const string LongWord = "Reconciliationandfulfilmentandsettlementandchargebackservicesforeveryprovider";

    private const string ReleaseNote =
        "Customers can **pay by card** in one step.\n\n- Saved cards\n- A receipt by email\n\n"
        + "```\nPOST /payments { \"amount\": 100, \"currency\": \"EUR\", \"reference\": \"a long reference that does not wrap\" }\n```\n\n"
        + "| Provider | Settles | Refunds | Chargebacks | Currencies |\n|---|---|---|---|---|\n| First | next day | same day | manual | all |\n\n"
        + LongWord;

    /// <summary>The section's groups, epics, badges and stories, where they lie and the colours each is meant to read, in one script so they are one moment.</summary>
    private const string LandedScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const fill = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.backgroundColor = value;
            const read = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return read;
          };
          const section = document.querySelector('.hatch-ambition-landed');
          const page = document.querySelector('.hatch-page');
          const text = (el, selector) => el.querySelector(selector)?.textContent ?? null;
          const ground = (el) => (el ? getComputedStyle(el).backgroundColor : null);
          const groups = [...section.querySelectorAll('.hatch-ambition-landed__group')].map((g) => ({
            title: text(g, '.hatch-ambition-landed__ambition'),
            count: text(g, '.hatch-ambition-landed__count'),
            epics: [...g.querySelectorAll('.hatch-ambition-landed__epic')].map((li) => {
              const line = li.querySelector('.hatch-ambition-landed__line');
              const note = li.querySelector('.hatch-ambition-landed__note');
              return {
                title: text(li, '.hatch-ambition-landed__title'),
                box: box(li),
                shipped: text(line, '.hatch-visually-hidden'),
                day: text(line, '.hatch-ambition-landed__day'),
                tick: ground(line.querySelector('.hatch-ambition-landed__tick')),
                chip: text(line, '.hatch-ambition-chip'),
                note: note ? {
                  box: box(note),
                  bold: text(note, 'strong'),
                  items: [...note.querySelectorAll('li')].map((i) => i.textContent),
                  table: note.querySelector('table') !== null,
                  brokenHeads: [...note.querySelectorAll('th')].filter((th) => {
                    const range = document.createRange();
                    range.selectNodeContents(th);
                    return range.getClientRects().length > 1;
                  }).length,
                  code: note.querySelector('pre') !== null,
                  words: note.textContent,
                } : null,
                badges: [...li.querySelectorAll('.hatch-ambition-landed__badge')].map((b) => {
                  const number = b.querySelector('.hatch-ambition-landed__number');
                  return {
                    text: b.textContent,
                    name: b.getAttribute('aria-label'),
                    box: box(b),
                    ground: ground(number),
                    ink: getComputedStyle(number).color,
                  };
                }),
                stories: [...li.querySelectorAll('.hatch-ambition-landed__story')].map((s) => ({
                  day: text(s, '.hatch-ambition-landed__day'),
                  title: text(s, '.hatch-ambition-landed__story-title'),
                  box: box(s),
                })),
              };
            }),
          }));
          return {
            heading: text(section, 'h3'),
            groups,
            section: box(section),
            lanes: box(document.querySelector('.hatch-ambition-lanes')),
            sheet: box(document.querySelector('.hatch-ambition-report-sheet')),
            keys: section.querySelectorAll('.hatch-ambition-lane__key').length,
            links: [...section.querySelectorAll('.hatch-ambition-landed__link')].map((a) => a.getAttribute('href')),
            holds: fill('var(--capability-holds)'),
            flight: fill('var(--capability-in-flight)'),
            card: fill('var(--card)'),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLanded_ReadsAtTheDesktopProfile() => RunLandedAsync("AmbitionLandedDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLanded_ReadsAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunLandedAsync("AmbitionLandedPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2872's page criteria, rendered: what landed, under the cards. One
    /// ambition with two shipped epics - one with a release note and one without
    /// - and an open epic serving fourteen capabilities, each with stories that
    /// landed, and a second ambition with nothing landed. The header, the note,
    /// the badges, the stories and their colours are read for the client and for
    /// the team, in light and in dark, and nothing scrolls sideways. A badge's
    /// tooltip is opened by the keyboard, and on a desk by the pointer too. The
    /// team's link keeps the tab's scope, and the report is read once.
    /// </summary>
    private async Task RunLandedAsync(string name, string profileName, DeviceProfile? profile)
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
            var seeded = await deadline.BoundAsync("filing what landed", () => SeedLandedAsync(baseUrl, harness.Services));

            var reads = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report&scope=ALP", context =>
            {
                context.Request += (_, request) =>
                {
                    var path = new Uri(request.Url).AbsolutePath;
                    if (path.StartsWith("/api/ambitions", StringComparison.Ordinal)) lock (reads) reads.Add(path);
                };
                return Task.CompletedTask;
            }, reducedMotion: true);
            // The open epic is last to be drawn, since it waits on the columns' read.
            await harness.WaitForVisibleAsync(deadline, $"{Landed} .hatch-ambition-chip");
            // The app scrolls its own box, so a screenshot holds the section only in a tall window.
            await harness.SetViewportAsync(deadline, phone ? 393 : 1280, 2600);

            // Each day as the page's own browser says it, by how many days ago it was.
            var words = new Dictionary<int, string>();
            foreach (var ago in new[] { 2, 5, 6, 8, 9 })
            {
                var day = await harness.EvaluateAsync<JsonElement>(
                    deadline, $"reading the day {ago} days ago",
                    "(at) => { const d = new Date(at); return { day: d.getDate(), month: d.getMonth(), year: d.getFullYear(), thisYear: new Date().getFullYear() }; }",
                    seeded.Now.AddDays(-ago).ToString("O"));
                words[ago] = $"{day.GetProperty("day").GetInt32()} {Months[day.GetProperty("month").GetInt32()]}"
                    + (day.GetProperty("year").GetInt32() == day.GetProperty("thisYear").GetInt32() ? "" : $" {day.GetProperty("year").GetInt32()}");
            }

            foreach (var reader in new[] { "Client", "Team" })
            {
                if (reader == "Team")
                {
                    await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
                    await WaitForReaderAsync(harness, deadline, "Team");
                }

                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetThemeAsync(harness, deadline, theme);
                    var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring what landed, {reader} {theme}", LandedScript);
                    output.WriteLine($"{profileName} {reader} {theme}: {m}");
                    output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-landed-{profileName}-{reader.ToLowerInvariant()}-{theme}")}");

                    AssertLanded(m, seeded, words, reader == "Team", phone);

                    foreach (var badge in m.GetProperty("groups")[0].GetProperty("epics").EnumerateArray()
                                 .SelectMany(e => e.GetProperty("badges").EnumerateArray()))
                    {
                        var contrast = Contrast(badge.GetProperty("ink").GetString()!, badge.GetProperty("ground").GetString()!);
                        Assert.True(contrast >= 4.5, $"a badge's number is {contrast:0.00}:1 on its fill in {theme}");
                    }
                }

                await ReadBadgeTooltipAsync(harness, deadline, reader == "Team", phone);
            }

            // One read of the report, whoever it is written for, and no other read of the ambitions.
            lock (reads) Assert.Equal(["/api/ambitions/report"], reads);

            // The team's link opens the issue under the tab's scope.
            await harness.ClickAsync(deadline, $"{Landed} .hatch-ambition-landed__link:has-text(\"{StoryType}\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the story's page, still in scope",
                "(key) => location.pathname === `/issues/${key}` && new URLSearchParams(location.search).get('scope') === 'ALP'",
                seeded.TypeKey);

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

    /// <summary>The section as a reader sees it on this profile.</summary>
    private static void AssertLanded(JsonElement m, LandedSeed s, Dictionary<int, string> words, bool team, bool phone)
    {
        static double Of(JsonElement el, string box, string side) => el.GetProperty(box).GetProperty(side).GetDouble();
        static string? Text(JsonElement el, string name) => el.GetProperty(name).GetString();

        string Named(string title) => team ? $"{title} {s.Keys[title]}" : title;

        Assert.Equal("Landed in these two weeks", Text(m, "heading"));
        Assert.True(Of(m, "section", "top") >= Of(m, "lanes", "bottom") - Tolerance, $"the section is not under the lanes: {m}");

        // The ambition with nothing landed has no group.
        var group = Assert.Single(m.GetProperty("groups").EnumerateArray().ToList());
        Assert.Equal(Named(TitlePaying), Text(group, "title"));
        Assert.Equal("2 epics shipped, 3 stories landed", Text(group, "count"));

        var epics = group.GetProperty("epics").EnumerateArray().ToList();
        Assert.Equal([Named(ShippedNoted), Named(ShippedBare), Named(OpenRefunds)], epics.Select(e => Text(e, "title")));
        var (noted, bare, open) = (epics[0], epics[1], epics[2]);

        foreach (var (epic, ago) in new[] { (noted, 5), (bare, 8) })
        {
            Assert.Equal("Shipped", Text(epic, "shipped"));
            Assert.Equal(words[ago], Text(epic, "day"));
            Assert.Equal(m.GetProperty("holds").GetString(), Text(epic, "tick"));
            Assert.Equal(JsonValueKind.Null, epic.GetProperty("chip").ValueKind);
        }

        // The note whole, as markdown; the epic without one shows its title alone.
        var note = noted.GetProperty("note");
        Assert.Equal("pay by card", Text(note, "bold"));
        Assert.Equal(["Saved cards", "A receipt by email"], note.GetProperty("items").EnumerateArray().Select(i => i.GetString()));
        Assert.True(note.GetProperty("table").GetBoolean() && note.GetProperty("code").GetBoolean(), $"the note lost its table or its code: {m}");
        Assert.Equal(0, note.GetProperty("brokenHeads").GetInt32());
        Assert.Contains(LongWord, Text(note, "words"));
        Assert.True(Of(note, "box", "right") <= Of(m, "sheet", "right") + Tolerance, $"the note runs past the sheet: {m}");
        Assert.Equal(JsonValueKind.Null, bare.GetProperty("note").ValueKind);
        Assert.Empty(bare.GetProperty("badges").EnumerateArray());

        // A green badge for what a shipped epic serves and holds; the second it serves does not hold.
        var green = Assert.Single(noted.GetProperty("badges").EnumerateArray().ToList());
        Assert.Equal("1", Text(green, "text"));
        Assert.Equal(m.GetProperty("holds").GetString(), Text(green, "ground"));
        Assert.Equal($"Capability 1: {TitlePaying}, part 1, {(team ? "holds" : "Delivered")}", Text(green, "name"));

        // Blue ones for everything the open epic serves, and the chart's chip.
        Assert.Equal(team ? s.Implementation : "Building", Text(open, "chip"));
        Assert.Equal(JsonValueKind.Null, open.GetProperty("shipped").ValueKind);
        var blue = open.GetProperty("badges").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(3, 14).Select(n => n.ToString()), blue.Select(b => Text(b, "text")));
        Assert.All(blue, b => Assert.Equal(m.GetProperty("flight").GetString(), Text(b, "ground")));
        Assert.Equal($"Capability 3: {TitlePaying}, part 3, {(team ? "in flight" : "In progress")}", Text(blue[0], "name"));
        Assert.All(blue, b => Assert.True(Of(b, "box", "right") <= Of(m, "sheet", "right") + Tolerance, $"a badge runs past the sheet: {m}"));

        if (phone)
        {
            Assert.True(blue.Select(b => Math.Round(Of(b, "box", "top"))).Distinct().Count() > 1, $"the badge row did not wrap: {m}");
            Assert.All(blue, b => Assert.True(
                Of(b, "box", "width") >= 44 - Tolerance && Of(b, "box", "height") >= 44 - Tolerance, $"a badge's target is under 44px: {m}"));
        }

        // The stories under their epic, newest first, each with its day.
        string[] Stories(JsonElement epic) => epic.GetProperty("stories").EnumerateArray().Select(x => $"{Text(x, "day")} {Text(x, "title")}").ToArray();
        Assert.Equal([$"{words[6]} {Named(StoryType)}", $"{words[9]} {Named(StorySave)}"], Stories(noted));
        Assert.Empty(Stories(bare));
        Assert.Equal([$"{words[2]} {Named(StoryRefund)}"], Stories(open));

        // The client reads no key and has nothing to press through to; the team has one of each for every title.
        var links = m.GetProperty("links").EnumerateArray().Select(l => l.GetString()!).ToList();
        Assert.Equal(team ? 7 : 0, m.GetProperty("keys").GetInt32());
        Assert.Equal(team ? 7 : 0, links.Count);
        if (team) Assert.All(links, l => Assert.StartsWith("/issues/ALP-", l));

        AssertFits(m);
    }

    /// <summary>The second badge's tooltip: by the keyboard, and on a desk by the pointer first. A touch screen's pointer opens none.</summary>
    private async Task ReadBadgeTooltipAsync(E2eHarness harness, Deadline deadline, bool team, bool phone)
    {
        await SetThemeAsync(harness, deadline, "light");
        var badge = harness.Page!.Locator($"{Landed} .hatch-ambition-landed__badge--flight >> nth=0");
        var words = new[] { $"{TitlePaying}, part 3", team ? "in flight" : "In progress" };

        async Task ReadAsync(string by)
        {
            await harness.WaitForFunctionAsync(
                deadline, $"waiting for the badge's tooltip by {by}",
                "() => document.querySelector('.hatch-callout__heading')?.textContent === 'Capability 3'");
            var said = await harness.EvaluateAsync<string[]>(
                deadline, "reading the tooltip", "() => [...document.querySelectorAll('.hatch-callout__body p')].map((p) => p.textContent)");
            Assert.Equal(words, said);
        }

        if (!phone)
        {
            await deadline.BoundAsync("resting on a badge", () => badge.HoverAsync());
            await ReadAsync("the pointer");
            await deadline.BoundAsync("moving off", () => harness.Page!.Mouse.MoveAsync(0, 0));
            await harness.WaitForHiddenAsync(deadline, Callout);
        }

        // The keyboard arrives from the badge before it, the shipped epic's own.
        await deadline.BoundAsync("focusing the badge before", () => harness.Page!.Locator($"{Landed} .hatch-ambition-landed__badge--holds").FocusAsync());
        await harness.PressKeyAsync(deadline, "Escape");
        await deadline.BoundAsync("focusing the badge", () => badge.FocusAsync());
        await ReadAsync("the keyboard");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-landed-tooltip-{(phone ? "phone" : "desktop")}-{(team ? "team" : "client")}")}");
        await deadline.BoundAsync("leaving the badge", () => badge.BlurAsync());
        await harness.WaitForHiddenAsync(deadline, Callout);
    }

    /// <summary>What the landed case filed: the instant every date was put back from, each title's key, a story's key and the open epic's column.</summary>
    internal sealed record LandedSeed(DateTimeOffset Now, Dictionary<string, string> Keys, string TypeKey, string Implementation);

    /// <summary>
    /// An ambition under way with sixteen capabilities, the first of them holding.
    /// Under it: an epic shipped 5 days ago with a release note, serving the first
    /// two, with stories landed 6 and 9 days ago; an epic shipped 8 days ago with
    /// no note and no story; and an open epic serving the other fourteen, with a
    /// story landed 2 days ago. A second ambition under way has nothing landed.
    /// </summary>
    internal static async Task<LandedSeed> SeedLandedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board.FirstOrDefault(s => s.IsImplementation && !s.IsTerminal) ?? board[board.IndexOf(terminal) - 2];

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        var now = DateTimeOffset.UtcNow;
        var filed = new Dictionary<string, IssueDto>();

        async Task<IssueDto> FileAsync(string type, string title, string? parent) =>
            filed[title] = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, type, title, null, parent, null, null));

        var paying = await FileAsync("ambition", TitlePaying, null);
        var idle = await FileAsync("ambition", TitleIdle, null);

        var capabilities = new List<long>();
        for (var i = 1; i <= 16; i++)
            capabilities.Add((await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                http, $"/api/issues/{paying.Key}/capabilities", new($"{TitlePaying}, part {i}", "Look at it and count"))).Id);
        await PostAsync<CapabilityCreateRequest, CapabilityDto>(
            http, $"/api/issues/{idle.Key}/capabilities", new($"{TitleIdle}, part 1", "Look at it and count"));
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/issues/{paying.Key}/capabilities/{capabilities[0]}/verdicts", new("holds", "the staging flow", "aaa1111"));

        var noted = await FileAsync("epic", ShippedNoted, paying.Key);
        var bare = await FileAsync("epic", ShippedBare, paying.Key);
        var refunds = await FileAsync("epic", OpenRefunds, paying.Key);
        var type = await FileAsync("story", StoryType, noted.Key);
        await FileAsync("story", StorySave, noted.Key);
        await FileAsync("story", StoryRefund, refunds.Key);

        foreach (var (epic, serves) in new[] { (noted, capabilities.Take(2)), (refunds, capabilities.Skip(2)) })
        {
            using var response = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([.. serves]), Web);
            Assert.True(response.IsSuccessStatusCode, $"PUT /api/issues/{epic.Key}/serves answered {(int)response.StatusCode}");
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> IssueAsync(string title)
        {
            Assert.True(IssueKey.TryParse(filed[title].Key, out var projectKey, out var number));
            return await db.Issues.WithKey(projectKey, number).SingleAsync();
        }

        foreach (var title in new[] { TitlePaying, TitleIdle })
        {
            var ambition = await IssueAsync(title);
            ambition.StatusId = implementation.Id;
            ambition.StartedAt = now.AddDays(-60);
        }

        (await IssueAsync(OpenRefunds)).StatusId = implementation.Id;
        foreach (var (title, ago) in new[] { (ShippedNoted, 5), (ShippedBare, 8), (StoryType, 6), (StorySave, 9), (StoryRefund, 2) })
        {
            var closed = await IssueAsync(title);
            closed.StatusId = terminal.Id;
            closed.ClosedAt = now.AddDays(-ago);
        }

        (await IssueAsync(ShippedNoted)).ReleaseNote = ReleaseNote;

        await db.SaveChangesAsync();

        return new LandedSeed(now, filed.ToDictionary(f => f.Key, f => f.Value.Key), type.Key, implementation.Name);
    }

    // ---- The likely finish on each lane (HA-2890) ----

    private const string TitleSooner = "Faster stock counts";
    private const string TitleLater = "Easier returns";
    private const string TitleEarly = "Same day invoices";
    private const string TitleComplete = "Partner logins";

    /// <summary>The marks a lane may draw past today, by the class that follows <c>hatch-ambition-lane__</c>.</summary>
    private static readonly string[] ForecastLabels = ["dates", "move", "label", "to"];

    /// <summary>Every lane's chip, words, forecast marks and where they lie, the legend and the colours each is meant to read, in one script so they are one moment.</summary>
    private const string ForecastScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const fill = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.backgroundColor = value;
            const read = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return read;
          };
          const section = document.querySelector('.hatch-ambition-lanes');
          const page = document.querySelector('.hatch-page');
          const today = (el) => box(el?.querySelector('.hatch-ambition-lanes__today > span'));
          const lanes = [...(section?.querySelectorAll('.hatch-ambition-lane') ?? [])].map((li) => {
            const one = (name) => li.querySelector(`.hatch-ambition-lane__${name}`);
            const mark = (name) => {
              const el = one(name);
              if (!el) return null;
              const s = getComputedStyle(el);
              return {
                box: box(el),
                words: el.getAttribute('aria-label'),
                hidden: el.getAttribute('aria-hidden'),
                text: el.textContent,
                ground: s.backgroundColor,
                borderStyle: s.borderTopStyle,
                lineStyle: getComputedStyle(el, '::before').borderTopStyle,
                mask: getComputedStyle(el, '::before').maskImage || getComputedStyle(el, '::before').webkitMaskImage,
              };
            };
            const chip = li.querySelector('.hatch-ambition-chip');
            const labels = {};
            for (const name of ['dates', 'move', 'label', 'to']) labels[name] = li.querySelectorAll(`.hatch-ambition-lane__${name}`).length;
            return {
              title: li.querySelector('.hatch-ambition-lane__title')?.textContent ?? null,
              titleBox: box(li.querySelector('.hatch-ambition-lane__title')),
              sentence: li.querySelector('.hatch-visually-hidden')?.textContent ?? null,
              chip: chip ? {
                text: chip.textContent,
                box: box(chip),
                ink: getComputedStyle(chip).color,
                dot: getComputedStyle(chip.querySelector('.hatch-ambition-chip__dot')).backgroundColor,
              } : null,
              count: li.querySelector('.hatch-ambition-lane__count')?.textContent ?? null,
              line: one('likely-line')?.textContent ?? null,
              track: box(one('track')),
              today: today(li),
              ahead: mark('ahead'),
              likely: mark('likely'),
              was: mark('was'),
              dates: one('dates')?.textContent ?? null,
              datesBox: box(li.querySelector('.hatch-ambition-lane__dates > .hatch-ambition-lane__label')),
              move: one('move')?.textContent ?? null,
              moveBox: box(li.querySelector('.hatch-ambition-lane__move > .hatch-ambition-lane__label')),
              connector: box(one('connector')),
              labels,
            };
          });
          return {
            lanes,
            today: today(section?.querySelector('.hatch-ambition-lanes__chart')),
            legend: [...(section?.querySelectorAll('.hatch-ambition-lanes__legend li') ?? [])].map((li) => li.textContent),
            ink: fill('var(--ink)'),
            tint: fill('var(--lane-likely)'),
            card: fill('var(--card)'),
            tones: {
              holds: fill('var(--capability-holds)'),
              inFlight: fill('var(--capability-in-flight)'),
              waiting: fill('var(--capability-waiting)'),
              notStarted: fill('var(--capability-not-started)'),
            },
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheForecast_ReadsAtTheDesktopProfile() => RunForecastAsync("AmbitionForecastDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheForecast_ReadsAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunForecastAsync("AmbitionForecastPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2890's page criteria, rendered: when each ambition is likely to finish,
    /// on its lane. Four are under way - one whose likely finish moved sooner,
    /// one that moved later after gaining capabilities, one too early to say and
    /// one complete. Each lane's chip, words, marks and move are read against the
    /// report's own answer to the page, in light and in dark. On a desk the
    /// range's, the outline's and the faded line's tooltips are opened by the
    /// pointer and by the keyboard. Under <b>Since each ambition started</b> no
    /// outline is left. At the <c>iPhone 14 Pro</c> profile each chip stands
    /// beside its title, the lanes carry no labels and nothing scrolls sideways.
    /// </summary>
    private async Task RunForecastAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("filing the ambitions and back-dating them", () => SeedForecastAsync(baseUrl, harness.Services));

            // The page's own reads of the report, to compare its words with.
            var reads = new List<IResponse>();
            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", context =>
            {
                context.Response += (_, response) =>
                {
                    if (new Uri(response.Url).AbsolutePath == "/api/ambitions/report")
                        lock (reads) reads.Add(response);
                };
                return Task.CompletedTask;
            }, reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, $"{Lanes} .hatch-ambition-chip >> nth=0");
            if (!phone) await harness.SetViewportAsync(deadline, 1280, 1400);

            var rows = await ReportRowsAsync(deadline, reads);
            var expected = await ExpectedForecastAsync(harness, deadline, rows);

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the forecast, {theme}", ForecastScript);
                output.WriteLine($"{profileName} {theme}: {m}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-forecast-{profileName}-{theme}")}");

                AssertForecast(m, expected, phone);
            }

            if (!phone)
            {
                await SetThemeAsync(harness, deadline, "light");
                await ReadForecastTooltipsAsync(harness, deadline, expected);
            }

            // Since each ambition started: nothing to compare with.
            await harness.SelectOptionAsync(deadline, ToolbarSelect, "start");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the lanes since each ambition started",
                "() => !document.querySelector('.hatch-ambition-lane__was') && document.querySelectorAll('.hatch-ambition-lanes .hatch-ambition-chip').length === 4");
            var since = await harness.EvaluateAsync<JsonElement>(deadline, "measuring since each ambition started", ForecastScript);
            output.WriteLine($"{profileName} since start: {since}");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-forecast-{profileName}-since-start")}");
            Assert.Equal(
                ["First forecast", "First forecast", "Too early to say", "Complete"],
                since.GetProperty("lanes").EnumerateArray().Select(l => l.GetProperty("chip").GetProperty("text").GetString()));
            Assert.All(since.GetProperty("lanes").EnumerateArray(), l =>
            {
                Assert.Equal(JsonValueKind.Null, l.GetProperty("was").ValueKind);
                Assert.Equal(JsonValueKind.Null, l.GetProperty("move").ValueKind);
            });
            Assert.DoesNotContain(
                "Where it stood at the start of the period",
                since.GetProperty("legend").EnumerateArray().Select(v => v.GetString()));
            var summary = await harness.EvaluateAsync<string>(
                deadline, "reading the summary", "() => document.querySelector('.hatch-ambition-report-sheet').textContent");
            Assert.DoesNotContain("is now likely to finish", summary);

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

    private static async Task<AmbitionReportRowDto[]> ReportRowsAsync(Deadline deadline, List<IResponse> reads)
    {
        await UntilAsync(deadline, "waiting for the report's answer", () => { lock (reads) return reads.Count > 0; });
        IResponse last;
        lock (reads) last = reads[^1];

        return JsonSerializer.Deserialize<AmbitionReportDto>(await last.TextAsync(), Web)!.Ambitions.ToArray();
    }

    /// <summary>What one lane should say, worded from the report's answer on the browser's own days.</summary>
    private sealed record LaneForecastWords(
        string Chip, string? Line, string PhoneLine, string Sentence, string? Dates, string? RangeTip, string? OutlineTip,
        string? FadedTip, string? Move);

    private static readonly string[] LongMonths =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static async Task<List<LaneForecastWords>> ExpectedForecastAsync(
        E2eHarness harness, Deadline deadline, AmbitionReportRowDto[] rows)
    {
        // The day an instant falls on in the browser's own zone, and the browser's today.
        async Task<(DateOnly Day, DateOnly Today)> DayAsync(DateTimeOffset at)
        {
            var read = await harness.EvaluateAsync<JsonElement>(
                deadline, "reading a day",
                """
                (at) => {
                  const day = (d) => [d.getFullYear(), d.getMonth() + 1, d.getDate()];
                  return { day: day(new Date(at)), today: day(new Date()) };
                }
                """,
                at.ToString("O"));
            DateOnly Of(string part)
            {
                var p = read.GetProperty(part).EnumerateArray().Select(v => v.GetInt32()).ToArray();
                return new DateOnly(p[0], p[1], p[2]);
            }

            return (Of("day"), Of("today"));
        }

        static string Day(DateOnly day, DateOnly today, string[] months) =>
            $"{day.Day} {months[day.Month - 1]}" + (day.Year == today.Year ? "" : $" {day.Year}");

        async Task<(string Words, bool One)> RangeAsync(AmbitionLikelyDto range, string[] months, string between)
        {
            var (from, today) = await DayAsync(range.From);
            var (to, _) = await DayAsync(range.To);
            if (from == to) return (Day(to, today, months), true);

            var start = (from.Year, from.Month) == (to.Year, to.Month) ? $"{from.Day}" : Day(from, today, months);
            return ($"{start}{between}{Day(to, today, months)}", false);
        }

        var expected = new List<LaneForecastWords>();
        foreach (var row in rows)
        {
            var now = row.Progress.Now;
            var count = $"{row.Capabilities.Holds} of {row.Capabilities.Total} delivered";
            var days = row.Progress.Moved is { } moved ? Math.Abs(moved.Days) : 0;
            var chip = now.Reason == "complete" ? "Complete"
                : now.Likely is null ? "Too early to say"
                : row.Progress.Moved!.Kind switch
                {
                    "sooner" => $"{days} days sooner",
                    "later" => $"{days} days later",
                    "steady" => "Steady",
                    _ => "First forecast",
                };

            if (now.Reason == "complete")
            {
                expected.Add(new(chip, "Every capability delivered", "Every capability delivered", "Every capability delivered.",
                    null, null, null, null, null));
                continue;
            }

            string? outline = null;
            if (row.Progress.AtStart.Likely is { } was)
            {
                var (start, today) = await DayAsync(row.Progress.From.AddHours(2));
                outline = $"On {Day(start, today, LongMonths)} the likely finish was {(await RangeAsync(was, LongMonths, " – ")).Words}";
            }

            if (now.Likely is not { } likely)
            {
                var tip = $"{now.Needs} more capabilities must be delivered before there is a forecast";
                expected.Add(new(chip, null, count, $"Too early to say when it will finish. {tip}.",
                    "Too early to say", null, outline, tip, null));
                continue;
            }

            var dates = (await RangeAsync(likely, Months, " – ")).Words;
            var (full, one) = await RangeAsync(likely, LongMonths, " and ");
            var rangeTip = $"Likely to finish {(one ? "on" : "between")} {full}, at the pace so far";
            var why = row.Reason is null ? "" : $": {row.Reason}";
            var (since, move) = row.Progress.Moved!.Kind switch
            {
                "sooner" => ($"That is {days} days sooner than at the start of the period{why}",
                    row.Reason is null ? $"← {days} days sooner" : $"← {days} days sooner · {row.Reason}"),
                "later" => ($"That is {days} days later than at the start of the period{why}",
                    row.Reason is null ? $"{days} days later →" : $"{days} days later → {row.Reason}"),
                _ => ("This is the first forecast", (string?)null),
            };
            expected.Add(new(chip, $"Likely {dates}", $"{count} · likely {dates}", $"{rangeTip}. {since}.",
                dates, rangeTip, outline, null, move));
        }

        return expected;
    }

    /// <summary>The four lanes as a reader sees them on this profile.</summary>
    private static void AssertForecast(JsonElement m, List<LaneForecastWords> expected, bool phone)
    {
        static double Of(JsonElement el, string box, string side) => el.GetProperty(box).GetProperty(side).GetDouble();
        static double Edge(JsonElement mark, string side) => Of(mark, "box", side);
        static bool Drawn(JsonElement lane, string mark) => lane.GetProperty(mark).ValueKind != JsonValueKind.Null;
        static string? Text(JsonElement lane, string property) => lane.GetProperty(property).GetString();

        var lanes = m.GetProperty("lanes").EnumerateArray().ToList();
        Assert.Equal([TitleSooner, TitleLater, TitleEarly, TitleComplete], lanes.Select(l => Text(l, "title")));
        var (sooner, later, early, complete) = (lanes[0], lanes[1], lanes[2], lanes[3]);

        // The seed's four states, by the read's own answer.
        Assert.EndsWith(" days sooner", expected[0].Chip);
        Assert.EndsWith(" days later", expected[1].Chip);
        Assert.Contains("4 capabilities were added on ", expected[1].Move);
        Assert.Equal("Too early to say", expected[2].Chip);
        Assert.Equal("2 more capabilities must be delivered before there is a forecast", expected[2].FadedTip);
        Assert.Equal("Complete", expected[3].Chip);

        Assert.Equal(
            [
                "The run so far", "A day capabilities were delivered", "Today", "The likely finish",
                "Where it stood at the start of the period",
            ],
            m.GetProperty("legend").EnumerateArray().Select(v => v.GetString()));

        var tones = m.GetProperty("tones");
        var tone = new[] { "holds", "waiting", "notStarted", "holds" };
        for (var i = 0; i < lanes.Count; i++)
        {
            var (lane, words) = (lanes[i], expected[i]);
            var chip = lane.GetProperty("chip");
            Assert.Equal(words.Chip, chip.GetProperty("text").GetString());
            Assert.Equal(m.GetProperty("ink").GetString(), chip.GetProperty("ink").GetString());
            Assert.Equal(tones.GetProperty(tone[i]).GetString(), chip.GetProperty("dot").GetString());
            Assert.EndsWith($" {words.Sentence}", Text(lane, "sentence"));

            if (phone) Assert.Equal(words.PhoneLine, Text(lane, "count"));
            else Assert.Equal(words.Line, Text(lane, "line"));

            Assert.Equal(words.RangeTip, Drawn(lane, "likely") ? lane.GetProperty("likely").GetProperty("words").GetString() : null);
            Assert.Equal(words.OutlineTip is not null, Drawn(lane, "was"));
            if (words.OutlineTip is not null) Assert.Equal(words.OutlineTip, lane.GetProperty("was").GetProperty("words").GetString());

            var today = phone ? lane.GetProperty("today") : m.GetProperty("today");
            var at = today.GetProperty("left").GetDouble() + today.GetProperty("width").GetDouble() / 2;
            foreach (var name in new[] { "ahead", "likely", "was" })
            {
                if (!Drawn(lane, name)) continue;

                var mark = lane.GetProperty(name);
                Assert.True(Edge(mark, "left") >= at - 1.5, $"{name} stands left of today: {lane}");
                Assert.True(Edge(mark, "right") <= Of(lane, "track", "right") + Tolerance, $"{name} runs past the axis: {lane}");
            }

            if (Drawn(lane, "likely"))
            {
                var capsule = lane.GetProperty("likely");
                Assert.Equal(m.GetProperty("tint").GetString(), capsule.GetProperty("ground").GetString());
                Assert.NotEqual(m.GetProperty("card").GetString(), capsule.GetProperty("ground").GetString());
                Assert.True(Edge(capsule, "right") - Edge(capsule, "left") >= 14 - Tolerance, $"the capsule is too small: {lane}");
                var ahead = lane.GetProperty("ahead");
                Assert.Equal("true", ahead.GetProperty("hidden").GetString());
                Assert.Equal("dotted", ahead.GetProperty("lineStyle").GetString());
                Assert.True(Math.Abs(Edge(ahead, "right") - Edge(capsule, "left")) <= 1.5, $"the dotted line does not reach the range: {lane}");
            }

            if (Drawn(lane, "was")) Assert.Equal("dashed", lane.GetProperty("was").GetProperty("borderStyle").GetString());

            if (phone)
            {
                foreach (var label in ForecastLabels) Assert.Equal(0, lane.GetProperty("labels").GetProperty(label).GetInt32());
                Assert.True(
                    Of(chip, "box", "left") >= Of(lane, "titleBox", "right") - Tolerance
                        && Of(chip, "box", "top") < Of(lane, "titleBox", "bottom") && Of(chip, "box", "bottom") > Of(lane, "titleBox", "top"),
                    $"the chip is not beside the title: {lane}");
            }
            else
            {
                Assert.Equal(words.Dates, Text(lane, "dates"));
                Assert.Equal(words.Move, Text(lane, "move"));
                Assert.Equal(0, lane.GetProperty("labels").GetProperty("to").GetInt32());
                Assert.True(Of(chip, "box", "right") <= Of(lane, "track", "left") + Tolerance, $"the chip is not left of the lane: {lane}");
                foreach (var label in new[] { "datesBox", "moveBox" })
                {
                    if (lane.GetProperty(label).ValueKind == JsonValueKind.Null) continue;

                    Assert.True(
                        Of(lane, label, "left") >= Of(lane, "track", "left") - 1 && Of(lane, label, "right") <= Of(lane, "track", "right") + 1,
                        $"a label leaves its lane: {lane}");
                }

                if (Drawn(lane, "likely"))
                    Assert.True(Of(lane, "datesBox", "bottom") <= Edge(lane.GetProperty("likely"), "top") + Tolerance, $"the dates are not above the range: {lane}");

                if (words.Move is not null)
                {
                    double Middle(string name) => (Edge(lane.GetProperty(name), "left") + Edge(lane.GetProperty(name), "right")) / 2;
                    var (one, two) = (Middle("was"), Middle("likely"));
                    Assert.True(Math.Abs(Of(lane, "connector", "left") - Math.Min(one, two)) <= 1.5, $"the move does not start at a middle: {lane}");
                    Assert.True(Math.Abs(Of(lane, "connector", "right") - Math.Max(one, two)) <= 1.5, $"the move does not end at a middle: {lane}");
                    Assert.True(Of(lane, "connector", "top") >= Edge(lane.GetProperty("was"), "bottom") - Tolerance, $"the move is not under the two: {lane}");
                }
            }
        }

        // Sooner has the outline to the right of its range, later to the left of it.
        Assert.True(Edge(sooner.GetProperty("was"), "left") >= Edge(sooner.GetProperty("likely"), "right"), $"the sooner outline is not right of its range: {m}");
        Assert.True(Edge(later.GetProperty("was"), "right") <= Edge(later.GetProperty("likely"), "left"), $"the later outline is not left of its range: {m}");
        // The latest mark is the sooner outline, and the axis runs past it.
        Assert.True(Edge(sooner.GetProperty("was"), "right") < Of(sooner, "track", "right") - 2, $"the axis does not run past the outline: {m}");

        // Too early: a faded line to the edge, and no line in the left column. Complete: nothing past today.
        var faded = early.GetProperty("ahead");
        Assert.Equal(expected[2].FadedTip, faded.GetProperty("words").GetString());
        Assert.Contains("linear-gradient", faded.GetProperty("mask").GetString());
        Assert.True(Math.Abs(Edge(faded, "right") - Of(early, "track", "right")) <= 1, $"the faded line stops short of the edge: {m}");
        Assert.False(Drawn(early, "likely") || Drawn(early, "was"), $"the early lane draws a range: {m}");
        Assert.False(Drawn(complete, "ahead") || Drawn(complete, "likely") || Drawn(complete, "was"), $"the complete lane draws a forecast: {m}");

        AssertFits(m);
    }

    /// <summary>The range's, the outline's and the faded line's tooltips, by the pointer and then by the keyboard.</summary>
    private async Task ReadForecastTooltipsAsync(E2eHarness harness, Deadline deadline, List<LaneForecastWords> expected)
    {
        var page = harness.Page!;
        static string Lane(int n) => $"{Lanes} .hatch-ambition-lane:nth-child({n})";

        async Task ReadAsync(string label, string heading)
        {
            await harness.WaitForFunctionAsync(
                deadline, $"waiting for the tooltip: {label}",
                "(heading) => document.querySelector('.hatch-callout__heading')?.textContent === heading", heading);
            var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the tooltip: {label}", CalloutScript);
            output.WriteLine($"tooltip {label}: {read}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-forecast-tooltip-{label}")}");
            Assert.Equal(1, read.GetProperty("open").GetInt32());
            Assert.True(read.GetProperty("inside").GetBoolean(), $"the tooltip leaves the viewport: {read}");
        }

        foreach (var (label, selector, heading) in new[]
        {
            ("hover-range", $"{Lane(1)} .hatch-ambition-lane__likely", expected[0].RangeTip!),
            ("hover-outline", $"{Lane(2)} .hatch-ambition-lane__was", expected[1].OutlineTip!),
            ("hover-faded", $"{Lane(3)} .hatch-ambition-lane__ahead", expected[2].FadedTip!),
        })
        {
            await deadline.BoundAsync($"resting on the mark: {label}", () => page.Locator(selector).HoverAsync());
            await ReadAsync(label, heading);
            await deadline.BoundAsync("moving off", () => page.Mouse.MoveAsync(0, 0));
            await harness.WaitForHiddenAsync(deadline, Callout);
        }

        // The keyboard: from a lane's last dot, on to what lies past today.
        await deadline.BoundAsync("focusing the first lane's last dot", () => page.Locator($"{Lane(1)} .hatch-ambition-lane__dot").Last.FocusAsync());
        await harness.PressKeyAsync(deadline, "Tab");
        await ReadAsync("keyboard-outline", expected[0].OutlineTip!);
        await harness.PressKeyAsync(deadline, "Tab");
        await ReadAsync("keyboard-range", expected[0].RangeTip!);
        await deadline.BoundAsync("focusing the third lane's last dot", () => page.Locator($"{Lane(3)} .hatch-ambition-lane__dot").Last.FocusAsync());
        await harness.PressKeyAsync(deadline, "Tab");
        await ReadAsync("keyboard-faded", expected[2].FadedTip!);
        await harness.PressKeyAsync(deadline, "Escape");
        await harness.WaitForHiddenAsync(deadline, Callout);
    }

    /// <summary>
    /// Four ambitions under way, their capabilities and verdicts put back by days.
    /// Sooner: started 60 days ago, ten, three held long ago and four in the last
    /// ten days. Later: started 60 days ago, eight with five held by 15 days ago,
    /// then four more added 5 days ago. Too early: started 20 days ago, five, one
    /// held. Complete: started 30 days ago, three, all held.
    /// </summary>
    private static async Task SeedForecastAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var implementation = board[board.IndexOf(board.First(s => s.IsTerminal)) - 2];

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        var now = DateTimeOffset.UtcNow;
        var added = new Dictionary<long, DateTimeOffset>();
        var held = new Dictionary<long, DateTimeOffset>();
        var filed = new List<(IssueDto Issue, int StartedDaysAgo)>();

        async Task FileAsync(string title, int startedDaysAgo, int capabilities, int[] heldDaysAgo, int addedLate = 0, int lateDaysAgo = 0)
        {
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "ambition", title, null, null, null, null));
            filed.Add((ambition, startedDaysAgo));
            for (var i = 0; i < capabilities + addedLate; i++)
            {
                var capability = (await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities", new($"{title}, part {i + 1}", "Look at it and count"))).Id;
                added[capability] = now.AddDays(i < capabilities ? -startedDaysAgo : -lateDaysAgo);
                if (i >= heldDaysAgo.Length) continue;

                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities/{capability}/verdicts", new("holds", "the staging flow", "aaa1111"));
                held[capability] = now.AddDays(-heldDaysAgo[i]);
            }
        }

        await FileAsync(TitleSooner, 60, 10, [50, 45, 40, 10, 8, 6, 4]);
        await FileAsync(TitleLater, 60, 8, [50, 40, 30, 18, 15], addedLate: 4, lateDaysAgo: 5);
        await FileAsync(TitleEarly, 20, 5, [10]);
        await FileAsync(TitleComplete, 30, 3, [25, 20, 16]);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var rank = 0;
        foreach (var (dto, startedDaysAgo) in filed)
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
            issue.StatusId = implementation.Id;
            issue.StartedAt = now.AddDays(-startedDaysAgo);
            issue.Rank = ++rank;

            var events = await db.IssueEvents
                .Where(e => e.IssueId == issue.Id && (e.Kind == EfHatchIssueEvent.CapabilityAdded || e.Kind == EfHatchIssueEvent.CapabilityJudged))
                .ToListAsync();
            foreach (var e in events)
            {
                using var payload = JsonDocument.Parse(e.Payload!);
                var id = payload.RootElement.GetProperty("id").GetInt64();
                e.At = e.Kind == EfHatchIssueEvent.CapabilityAdded ? added[id] : held[id];
            }
        }

        foreach (var verdict in await db.CapabilityVerdicts.Where(v => held.Keys.Contains(v.CapabilityId)).ToListAsync())
            verdict.CreatedAt = held[verdict.CapabilityId];

        await db.SaveChangesAsync();
    }

    /// <summary>The toolbar, its four controls and their sizes, the reader the browser remembers, and the clipboard's last write, read in one script so they are one moment.</summary>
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
          const items = [...document.querySelectorAll('.hatch-ambition-report-share .hatch-menu__item')];
          return {
            search: location.search,
            bar: box(bar),
            header: box(document.querySelector('.hatch-page-header')),
            sheet: box(document.querySelector('.hatch-ambition-report-sheet')),
            labels: [...(bar?.querySelectorAll('.hatch-ambition-report-control') ?? [])].map(
              (c) => c.querySelector('.hatch-ambition-report-control__label')?.textContent ?? c.querySelector('.hatch-menu__trigger')?.textContent?.trim() ?? c.querySelector('a')?.textContent?.trim() ?? null),
            period: document.querySelector('.hatch-ambition-report-period')?.textContent ?? null,
            select: box(select),
            selected: select?.value ?? null,
            options: [...(select?.options ?? [])].map((o) => ({ value: o.value, text: o.textContent })),
            group: box(group),
            parts: [...(group?.querySelectorAll('button') ?? [])].map((b) => ({ word: b.textContent, pressed: b.getAttribute('aria-pressed'), height: b.getBoundingClientRect().height })),
            share: box(share),
            items: items.map((i) => ({ word: i.textContent, height: i.getBoundingClientRect().height })),
            pdf: box(bar?.querySelector('.hatch-ambition-report-pdf--toolbar')),
            status: bar?.querySelector('[role=status]')?.textContent ?? null,
            shown: [...document.querySelectorAll('button, a')].filter((e) => getComputedStyle(e).visibility !== 'hidden').map((e) => e.textContent?.trim()),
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

    /// <summary>The row in its place, in its order, with its words, Download PDF last, and at the size the profile asks of a control. Read with the Share menu closed.</summary>
    private static void AssertToolbar(JsonElement m, bool phone)
    {
        Assert.Equal(["Covering", "Written for", "Share", "Download PDF"], m.GetProperty("labels").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal(
            ["Last 2 weeks", "Last 4 weeks", "Since each ambition started"],
            m.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("text").GetString()));
        Assert.Equal(["2w", "4w", "start"], m.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString()));
        Assert.Equal(["Client", "Team"], m.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("word").GetString()));
        // The Share menu's own Download PDF is in the page, and hidden while the menu is closed.
        Assert.Single(m.GetProperty("shown").EnumerateArray(), b => b.GetString() == "Download PDF");

        // Between the heading and the sheet.
        Assert.True(At(m, "bar", "top") >= At(m, "header", "bottom") - Tolerance, $"the toolbar is not under the heading: {m}");
        Assert.True(At(m, "bar", "bottom") <= At(m, "sheet", "top") + Tolerance, $"the toolbar is not above the sheet: {m}");

        // Left to right, and top to bottom where it wraps: each starts after the one before it.
        var covering = (Top: At(m, "select", "top"), Left: At(m, "select", "left"));
        var written = (Top: At(m, "group", "top"), Left: At(m, "group", "left"));
        var share = (Top: At(m, "share", "top"), Left: At(m, "share", "left"));
        var pdf = (Top: At(m, "pdf", "top"), Left: At(m, "pdf", "left"));
        Assert.True(Follows(written, covering) && Follows(share, written) && Follows(pdf, share), $"the controls are out of order: {m}");

        if (phone)
        {
            Assert.True(At(m, "select", "height") >= 44 - Tolerance, $"Covering is under 44px: {m}");
            Assert.True(At(m, "share", "height") >= 44 - Tolerance, $"Share is under 44px: {m}");
            Assert.True(At(m, "pdf", "height") >= 44 - Tolerance, $"Download PDF is under 44px: {m}");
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
        var items = open.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["Copy link", "Download PDF", "Post to Slack on a schedule."], items.Select(i => i.GetProperty("word").GetString()));
        if (phone) Assert.All(items, i => Assert.True(i.GetProperty("height").GetDouble() >= 44 - Tolerance, $"{i.GetProperty("word")} is under 44px: {open}"));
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

    private const string NoteBlock = ".hatch-ambition-report-note";
    private const string NoteDialog = "[role=dialog]";

    /// <summary>The team's note, the buttons that write it and the dialog, read in one script so they are one moment.</summary>
    private const string NoteScript = """
        () => {
          const sheet = document.querySelector('.hatch-ambition-report-sheet');
          const sheetBox = sheet.getBoundingClientRect();
          const block = document.querySelector('.hatch-ambition-report-note');
          const box = block?.getBoundingClientRect() ?? null;
          const text = block?.querySelector('.hatch-ambition-report-note__text') ?? null;
          const top = (selector) => document.querySelector(selector)?.getBoundingClientRect().top ?? null;
          const dialog = document.querySelector('[role=dialog]');
          const panel = dialog?.getBoundingClientRect() ?? null;
          const area = dialog?.querySelector('textarea') ?? null;
          return {
            blocks: document.querySelectorAll('.hatch-ambition-report-note').length,
            heading: block?.querySelector('h3')?.textContent ?? null,
            text: text?.textContent ?? null,
            whiteSpace: text ? getComputedStyle(text).whiteSpace : null,
            markup: text ? text.children.length : null,
            foot: block?.querySelector('.hatch-ambition-report-note__foot')?.textContent ?? null,
            edits: [...document.querySelectorAll('button')].filter((b) => b.textContent === 'Edit note').length,
            aloneEdits: document.querySelectorAll('.hatch-ambition-report-note__alone button').length,
            background: block ? getComputedStyle(block).backgroundColor : null,
            sheetBackground: getComputedStyle(sheet).backgroundColor,
            left: box?.left ?? null,
            right: box?.right ?? null,
            width: box?.width ?? null,
            sheetLeft: sheetBox.left,
            sheetRight: sheetBox.right,
            sheetWidth: sheetBox.width,
            summaryTop: top('.hatch-ambition-report-summary'),
            blockTop: box?.top ?? null,
            figuresTop: top('.hatch-ambition-report-figures'),
            dialogOpen: dialog !== null,
            panelLeft: panel?.left ?? null,
            panelRight: panel?.right ?? null,
            backdropLeft: dialog?.parentElement.getBoundingClientRect().left ?? null,
            backdropRight: dialog?.parentElement.getBoundingClientRect().right ?? null,
            areaValue: area?.value ?? null,
            areaRight: area?.getBoundingClientRect().right ?? null,
            stale: dialog?.querySelector('.hatch-report-note-dialog__stale')?.textContent ?? null,
            count: dialog?.querySelector('.hatch-field__hint')?.textContent ?? null,
            buttons: dialog ? [...dialog.querySelectorAll('button')].map((b) => b.textContent).filter((t) => t) : [],
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    private const string NoteWords = "First line of the note\nSecond line with <b>tags</b> & **stars**";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheNote_WrittenReadAndClearedAtTheDesktopProfile() => RunNoteAsync("AmbitionNoteDesktop", "desktop", null, stale: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheNote_WrittenReadAndClearedAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunNoteAsync("AmbitionNotePhone", "phone", DeviceProfile.IPhone14Pro, stale: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheNote_OlderThanThePeriodIsNotDrawnAtTheDesktopProfile() => RunNoteAsync("AmbitionOldNoteDesktop", "desktop", null, stale: true);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheNote_OlderThanThePeriodIsNotDrawnAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunNoteAsync("AmbitionOldNotePhone", "phone", DeviceProfile.IPhone14Pro, stale: true);
    }

    /// <summary>
    /// HA-2870's page criteria, rendered, for the one project Alpha in scope. With
    /// <paramref name="stale"/> false: while Alpha's ambition is still a draft the
    /// report counts none, so neither a block nor <b>Edit note</b> is drawn. The
    /// ambition is then started: in Team view <b>Edit note</b> stands alone, a
    /// first note is written in the dialog, and the block shows under the summary
    /// as plain text with its line break kept and its foot; Client view shows the
    /// block with no foot and no button; the note is then cleared from the dialog
    /// and the block goes. With it true, the ambition is started and a note written
    /// forty days ago is seeded:
    /// no block is drawn in either view, and the dialog opens holding the note with
    /// the line saying when it was written and that the report does not show it.
    /// Each view is read in both themes, and on the phone nothing scrolls sideways.
    /// </summary>
    private async Task RunNoteAsync(string name, string profileName, DeviceProfile? profile, bool stale)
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
            // A note rides on the report's rows, so only a counted ambition has Edit note.
            Task StartAsync() => deadline.BoundAsync("starting the ambition", () => RunEveryComingAmbitionAsync(harness.Services));

            if (stale)
            {
                await StartAsync();
                await deadline.BoundAsync("writing a note forty days old", () => SeedOldNoteAsync(harness.Services));
            }

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?scope=ALP&view=report&for=team", _ => Task.CompletedTask, reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, Sheet);

            async Task<JsonElement> ReadAsync(string label)
            {
                var m = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the note, {label}", NoteScript);
                output.WriteLine($"{profileName} {label}: {m}");
                Assert.True(
                    m.GetProperty("scrollWidth").GetInt32() <= m.GetProperty("innerWidth").GetInt32(),
                    $"{label}: the page scrolls sideways ({m.GetProperty("scrollWidth")} over {m.GetProperty("innerWidth")})");
                return m;
            }

            async Task ThemesAsync(string label, Action<JsonElement> check)
            {
                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetThemeAsync(harness, deadline, theme);
                    // The buttons fade between themes: read and pictured once they have arrived.
                    await harness.WaitForFunctionAsync(
                        deadline, $"waiting for the {theme} theme to settle", "() => document.getAnimations().every((a) => !(a instanceof CSSTransition))");
                    check(await ReadAsync($"{label} {theme}"));
                    output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-note-{profileName}-{label.Replace(' ', '-')}-{theme}")}");
                }
            }

            async Task OpenDialogAsync(string press)
            {
                await harness.ClickAsync(deadline, press);
                await harness.WaitForVisibleAsync(deadline, $"{NoteDialog} textarea");
            }

            async Task ReaderAsync(string reader)
            {
                await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"{reader}\")");
                await WaitForReaderAsync(harness, deadline, reader);
            }

            void AssertDialogFits(JsonElement m)
            {
                var width = m.GetProperty("innerWidth").GetInt32();
                Assert.True(m.GetProperty("backdropLeft").GetDouble() <= Tolerance && m.GetProperty("backdropRight").GetDouble() >= width - Tolerance, "the backdrop does not cover the screen");
                Assert.True(m.GetProperty("panelLeft").GetDouble() >= -Tolerance && m.GetProperty("panelRight").GetDouble() <= width + Tolerance, "the dialog does not fit the screen");
            }

            void AssertNoBlock(JsonElement m, bool alone)
            {
                Assert.Equal(0, m.GetProperty("blocks").GetInt32());
                Assert.Equal(alone ? 1 : 0, m.GetProperty("edits").GetInt32());
                Assert.Equal(alone ? 1 : 0, m.GetProperty("aloneEdits").GetInt32());
            }

            Task WaitForAloneAsync() => harness.WaitForVisibleAsync(deadline, ".hatch-ambition-report-note__alone button");

            if (stale)
            {
                // Older than the period: on no row, so no block, in either view.
                await WaitForAloneAsync();
                await ThemesAsync("old team", m => AssertNoBlock(m, alone: true));

                await OpenDialogAsync(".hatch-ambition-report-note__alone button");
                await harness.WaitForFunctionAsync(
                    deadline, "waiting for the stored note to load", $"() => document.querySelector('{NoteDialog} textarea').value === {JsonSerializer.Serialize(OldNote)}");
                await ThemesAsync("old dialog", m =>
                {
                    Assert.Equal(OldNote, m.GetProperty("areaValue").GetString());
                    var line = m.GetProperty("stale").GetString()!;
                    Assert.StartsWith("Written on ", line);
                    Assert.EndsWith("; this report does not show it.", line);
                    Assert.Contains("Clear note", m.GetProperty("buttons").EnumerateArray().Select(b => b.GetString()));
                    AssertDialogFits(m);
                    Assert.True(m.GetProperty("areaRight").GetDouble() <= m.GetProperty("panelRight").GetDouble() + Tolerance, "the box runs out of the dialog");
                });

                await harness.ClickAsync(deadline, $"{NoteDialog} button:text-is(\"Cancel\")");
                await harness.WaitForHiddenAsync(deadline, NoteDialog);

                await ReaderAsync("Client");
                await ThemesAsync("old client", m => AssertNoBlock(m, alone: false));
                harness.AssertNoPageErrors();
                return;
            }

            // A draft is not counted: no row would carry a note, so there is no button.
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the report to count nothing", "() => document.body.textContent.includes('No ambition is under way')");
            await ThemesAsync("not counted", m => AssertNoBlock(m, alone: false));

            await StartAsync();
            await harness.GoToAsync(deadline, "ambitions?scope=ALP&view=report&for=team");
            await WaitForAloneAsync();

            // No note yet: Team's button stands alone, and the client has nothing.
            await ThemesAsync("none team", m => AssertNoBlock(m, alone: true));
            await ReaderAsync("Client");
            await ThemesAsync("none client", m => AssertNoBlock(m, alone: false));
            await ReaderAsync("Team");

            // Write the first note.
            await OpenDialogAsync(".hatch-ambition-report-note__alone button");
            await ThemesAsync("dialog empty", m =>
            {
                Assert.Equal("", m.GetProperty("areaValue").GetString());
                Assert.Equal("0 of 1000", m.GetProperty("count").GetString());
                Assert.Null(m.GetProperty("stale").GetString());
                var buttons = m.GetProperty("buttons").EnumerateArray().Select(b => b.GetString()).ToList();
                Assert.Contains("Save", buttons);
                Assert.Contains("Cancel", buttons);
                Assert.DoesNotContain("Clear note", buttons);
                AssertDialogFits(m);
            });

            await harness.EvaluateAsync<bool>(
                deadline, "typing the note",
                """
                (v) => {
                  const t = document.querySelector('[role=dialog] textarea');
                  Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(t, v);
                  t.dispatchEvent(new Event('input', { bubbles: true }));
                  return true;
                }
                """,
                NoteWords);
            await harness.ClickAsync(deadline, $"{NoteDialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, NoteDialog);
            await harness.WaitForVisibleAsync(deadline, NoteBlock);

            void AssertBlock(JsonElement m, bool team)
            {
                Assert.Equal(1, m.GetProperty("blocks").GetInt32());
                Assert.Equal("A note from the team", m.GetProperty("heading").GetString());
                // Plain text: the line break is kept, and nothing in it became an element.
                Assert.Equal(NoteWords, m.GetProperty("text").GetString());
                Assert.Equal("pre-wrap", m.GetProperty("whiteSpace").GetString());
                Assert.Equal(0, m.GetProperty("markup").GetInt32());
                Assert.NotEqual(m.GetProperty("sheetBackground").GetString(), m.GetProperty("background").GetString());
                // Under the summary and above the figures, and spanning the sheet's content.
                Assert.True(m.GetProperty("summaryTop").GetDouble() < m.GetProperty("blockTop").GetDouble(), "the note is not under the summary");
                Assert.True(m.GetProperty("blockTop").GetDouble() < m.GetProperty("figuresTop").GetDouble(), "the note is not above the figures");
                Assert.True(m.GetProperty("left").GetDouble() >= m.GetProperty("sheetLeft").GetDouble() - Tolerance);
                Assert.True(m.GetProperty("right").GetDouble() <= m.GetProperty("sheetRight").GetDouble() + Tolerance);
                if (phone) Assert.True(m.GetProperty("width").GetDouble() >= m.GetProperty("sheetWidth").GetDouble() - 40, "the note does not span the sheet");
                if (team)
                {
                    Assert.StartsWith("Written by ", m.GetProperty("foot").GetString());
                    Assert.Equal(1, m.GetProperty("edits").GetInt32());
                    Assert.Equal(0, m.GetProperty("aloneEdits").GetInt32());
                }
                else
                {
                    Assert.Null(m.GetProperty("foot").GetString());
                    Assert.Equal(0, m.GetProperty("edits").GetInt32());
                }
            }

            await ThemesAsync("written team", m => AssertBlock(m, team: true));

            // The client reads it, without who typed it.
            await ReaderAsync("Client");
            await ThemesAsync("written client", m => AssertBlock(m, team: false));
            await ReaderAsync("Team");

            // Edit note opens on the stored words; Clear note removes them and the block goes.
            await OpenDialogAsync($"{NoteBlock} button:text-is(\"Edit note\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the stored note to load", "(v) => document.querySelector('[role=dialog] textarea').value === v", NoteWords);
            var editing = await ReadAsync("dialog stored");
            Assert.Null(editing.GetProperty("stale").GetString());
            Assert.Contains("Clear note", editing.GetProperty("buttons").EnumerateArray().Select(b => b.GetString()));

            await harness.ClickAsync(deadline, $"{NoteDialog} button:text-is(\"Clear note\")");
            await harness.WaitForHiddenAsync(deadline, NoteDialog);
            await harness.WaitForFunctionAsync(deadline, "waiting for the block to go", "() => document.querySelectorAll('.hatch-ambition-report-note').length === 0");
            await ThemesAsync("cleared team", m => AssertNoBlock(m, alone: true));
            await ReaderAsync("Client");
            await ThemesAsync("cleared client", m => AssertNoBlock(m, alone: false));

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

    private const string OldNote = "Last quarter's note, still on the project.";

    /// <summary>A note forty days old on Alpha: older than any period the report covers by default, so no row carries it.</summary>
    private static async Task SeedOldNoteAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var alpha = await db.Projects.SingleAsync(p => p.Key == "ALP");
        db.ProjectReportNotes.Add(new EfHatchProjectReportNote
        {
            ProjectId = alpha.Id,
            Note = OldNote,
            WrittenBy = "Earlier author",
            WrittenAt = DateTimeOffset.UtcNow.AddDays(-40),
        });
        await db.SaveChangesAsync();
    }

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

    private const string TitleReadyMany = "Members pay at the till";
    private const string TitleReadyOne = "Partners reorder in one tap";
    private const string TitleShapingNone = "Volunteers see their rota";
    private const string TitleShapingSome = "Leaders read one page";
    private const string TitleDraft = "A draft nobody has shaped";
    private const string TitleRunningNow = "Stock counts stay true";
    private const string ReadyManySentence = "Members pay at the till without cash.";
    private const string ShapingNoneSentence = "Volunteers see who serves and when.";

    private const string ComingScript =
        """
        () => {
          const sec = document.querySelector('.hatch-ambition-coming');
          const page = document.querySelector('.hatch-page');
          const base = {
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
          if (!sec) return { present: false, ...base };

          const sheet = document.querySelector('.hatch-ambition-report-sheet');
          const lanes = document.querySelector('.hatch-ambition-lanes');
          const rect = sec.getBoundingClientRect();
          const title = sec.querySelector('.hatch-ambition-coming__title');
          const runs = [...sec.querySelectorAll('.hatch-ambition-coming__run')].map((run) => ({
            heading: run.querySelector('h4')?.textContent ?? null,
            items: [...run.querySelectorAll('li')].map((li) => {
              const a = li.querySelector('a');
              return {
                title: a.textContent,
                href: a.getAttribute('href'),
                line: li.querySelector('.hatch-ambition-coming__title').textContent,
                key: li.querySelector('.hatch-ambition-lane__key')?.textContent.trim() ?? null,
                summary: li.querySelector('.hatch-ambition-coming__summary')?.textContent ?? null,
                right: li.getBoundingClientRect().right,
              };
            }),
          }));

          return {
            present: true,
            ...base,
            heading: sec.querySelector('h3')?.textContent ?? null,
            labelled: document.getElementById(sec.getAttribute('aria-labelledby')) === sec.querySelector('h3'),
            runs,
            beforeFoot: !!sec.nextElementSibling?.classList.contains('hatch-ambition-report-definitions') && sheet?.lastElementChild === sec.nextElementSibling,
            afterLanes: lanes ? (lanes.compareDocumentPosition(sec) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0 : null,
            left: rect.left,
            right: rect.right,
            sectionScroll: sec.scrollWidth,
            sectionClient: sec.clientWidth,
            ink: title ? getComputedStyle(title).color : null,
            ground: sheet ? getComputedStyle(sheet).backgroundColor : null,
            sheetText: sheet?.textContent ?? '',
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheComingUp_ReadsAtTheDesktopProfile() => RunComingUpAsync("AmbitionComingUpDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheComingUp_ReadsAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunComingUpAsync("AmbitionComingUpPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2873's page criteria, rendered: <c>Coming up</c> under the cards. Two ready ambitions (nine
    /// capabilities and one, one with no description), two being shaped (one with no capability and one
    /// with three), a draft that is not listed, and one running ambition so the chart is drawn. It is read
    /// in Client and in Team view, in light and in dark, and for one project in scope, where a title's link
    /// keeps <c>?scope=</c>. At the <c>iPhone 14 Pro</c> profile
    /// nothing scrolls sideways.
    /// </summary>
    private async Task RunComingUpAsync(string name, string profileName, DeviceProfile? profile)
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
            var seeded = await deadline.BoundAsync("filing the ambitions", () => SeedComingUpAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-coming");
            if (!phone) await harness.SetViewportAsync(deadline, 1280, 1100);

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var client = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring Coming up for the client, {theme}", ComingScript);
                output.WriteLine($"{profileName} {theme} client: {client}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-coming-{profileName}-{theme}-client")}");
                AssertComingUp(client, seeded, team: false, scope: null);
                AssertFits(client);
                AssertComingUpReadable(client, theme);
            }

            await harness.ClickAsync(deadline, ToolbarGroup + " button:text-is(\"Team\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for Team", "() => document.querySelector('.hatch-ambition-coming__run-heading')?.textContent === 'Ready'");

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var team = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring Coming up for the team, {theme}", ComingScript);
                output.WriteLine($"{profileName} {theme} team: {team}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-coming-{profileName}-{theme}-team")}");
                AssertComingUp(team, seeded, team: true, scope: null);
                AssertFits(team);
                AssertComingUpReadable(team, theme);
            }

            // One project in scope: a title's link keeps the tab's scope.
            await harness.GoToAsync(deadline, "ambitions?view=report&scope=ALP");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-coming");
            var scoped = await harness.EvaluateAsync<JsonElement>(deadline, "measuring Coming up in scope", ComingScript);
            output.WriteLine($"{profileName} scoped: {scoped}");
            AssertComingUp(scoped, seeded, team: true, scope: "ALP"); // Team is remembered from the press above
            AssertFits(scoped);

            // Following a link opens the ambition's own page, still in scope.
            await harness.ClickAsync(deadline, $".hatch-ambition-coming a:text-is(\"{TitleReadyMany}\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the ambition's page", "(key) => location.pathname === '/issues/' + key", seeded.ReadyMany);
            Assert.Equal("?scope=ALP", await SearchAsync(harness, deadline));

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

    /// <summary>
    /// No ambition running or finished in the period, with two coming: the section is drawn, and the chart's
    /// own words say nothing is counted. Then every one of them started: the section is gone.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheComingUp_IsDrawnWithNothingRunning_AndGoneWithNothingComing()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var name = "AmbitionComingUpEdges";
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var seeded = await deadline.BoundAsync("filing the ambitions", () => SeedComingUpAsync(baseUrl, harness.Services, running: false));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-coming");
            var m = await harness.EvaluateAsync<JsonElement>(deadline, "measuring Coming up with nothing running", ComingScript);
            output.WriteLine($"no ambition running: {m}");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-coming-{name}-none-running")}");

            Assert.True(m.GetProperty("present").GetBoolean());
            Assert.Contains("No ambition is under way", m.GetProperty("sheetText").GetString());
            Assert.Equal(["Ready to start", "Being shaped"], m.GetProperty("runs").EnumerateArray().Select(r => r.GetProperty("heading").GetString()));
            Assert.Equal(seeded.Coming, m.GetProperty("runs").EnumerateArray().Sum(r => r.GetProperty("items").GetArrayLength()));
            AssertFits(m);

            await deadline.BoundAsync("starting every ambition that was coming", () => RunEveryComingAmbitionAsync(harness.Services));
            await harness.GoToAsync(deadline, "ambitions?view=report");
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the section to go", "() => document.querySelectorAll('.hatch-ambition-coming').length === 0 && !document.body.textContent.includes('Loading')");
            Assert.False((await harness.EvaluateAsync<JsonElement>(deadline, "looking for Coming up", ComingScript)).GetProperty("present").GetBoolean());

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

    /// <summary>Moves every ambition that is ready, being shaped or a draft into the implementation column.</summary>
    private static async Task RunEveryComingAmbitionAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var board = (await db.Statuses.AsNoTracking().Where(s => !s.IsDeferred).ToListAsync()).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var implementation = board[board.FindIndex(s => s.IsTerminal) - 2].Id;

        foreach (var issue in await db.Issues.Where(i => i.Type == "ambition" && i.StatusId != implementation).ToListAsync())
        {
            issue.StatusId = implementation;
            issue.StartedAt = DateTimeOffset.UtcNow.AddDays(-1);
        }

        await db.SaveChangesAsync();
    }

    private sealed record ComingSeed(string ReadyMany, string ReadyOne, string ShapingNone, string ShapingSome, string Draft, int Coming);

    /// <summary>
    /// Two ready ambitions, two being shaped and a draft. They are put in their columns directly, and what
    /// <c>/api/ambitions</c> says each one's stage is is asserted, so a board whose columns differ fails
    /// here and not in the page.
    /// </summary>
    private static async Task<ComingSeed> SeedComingUpAsync(string baseUrl, IServiceProvider services, bool running = true)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board[board.IndexOf(terminal) - 2];

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        // A second project, so a scope of one is not every project.
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("BET", "Beta"));

        async Task<IssueDto> FileAsync(string title, string? description, int capabilities)
        {
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "ambition", title, description, null, null, null));
            for (var i = 0; i < capabilities; i++)
            {
                await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities", new($"{title}, part {i + 1}", "Look at it and count"));
            }

            return ambition;
        }

        var readyMany = await FileAsync(TitleReadyMany, ReadyManySentence + " It needs a card reader.", 9);
        var readyOne = await FileAsync(TitleReadyOne, null, 1);
        var shapingNone = await FileAsync(TitleShapingNone, ShapingNoneSentence + " A second sentence.", 0);
        var shapingSome = await FileAsync(TitleShapingSome, "Leaders read one page of what changed.", 3);
        var draft = await FileAsync(TitleDraft, "Nothing here yet.", 0);
        var runningAmbition = running ? await FileAsync(TitleRunningNow, "Counts match the shelf.", 2) : null;

        var rows = await GetAsync<AmbitionRowDto[]>(http, "/api/ambitions");
        var shaping = rows.Select(r => r.ShapingStatusId).FirstOrDefault(id => id is not null)
            ?? throw new InvalidOperationException("the board has no column that shapes ambitions");
        var ready = board.Last(s => s.SortOrder < implementation.SortOrder && s.Id != shaping);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> IssueAsync(IssueDto dto)
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            return await db.Issues.WithKey(projectKey, number).SingleAsync();
        }

        (await IssueAsync(readyMany)).StatusId = ready.Id;
        (await IssueAsync(readyOne)).StatusId = ready.Id;
        (await IssueAsync(shapingNone)).StatusId = shaping;
        (await IssueAsync(shapingSome)).StatusId = shaping;
        (await IssueAsync(draft)).StatusId = ready.Id;
        if (runningAmbition is not null)
        {
            var issue = await IssueAsync(runningAmbition);
            issue.StatusId = implementation.Id;
            issue.StartedAt = DateTimeOffset.UtcNow.AddDays(-10);
        }

        await db.SaveChangesAsync();

        var stages = (await GetAsync<AmbitionRowDto[]>(http, "/api/ambitions")).ToDictionary(r => r.Key, r => r.Stage);
        Assert.Equal("ready", stages[readyMany.Key]);
        Assert.Equal("ready", stages[readyOne.Key]);
        Assert.Equal("shaping", stages[shapingNone.Key]);
        Assert.Equal("shaping", stages[shapingSome.Key]);
        Assert.Equal("draft", stages[draft.Key]);

        return new ComingSeed(readyMany.Key, readyOne.Key, shapingNone.Key, shapingSome.Key, draft.Key, 4);
    }

    /// <summary>What Coming up says to a reader: its heading, its two runs and what is in each, and no draft.</summary>
    private static void AssertComingUp(JsonElement m, ComingSeed s, bool team, string? scope)
    {
        Assert.True(m.GetProperty("present").GetBoolean(), $"no Coming up section: {m}");
        Assert.Equal("Coming up", m.GetProperty("heading").GetString());
        Assert.True(m.GetProperty("labelled").GetBoolean(), "the section is not labelled by its heading");
        Assert.True(m.GetProperty("beforeFoot").GetBoolean(), "the section is not the last before How to read this report");
        Assert.True(m.GetProperty("afterLanes").GetBoolean(), "the section is not after the lanes");

        var runs = m.GetProperty("runs").EnumerateArray().ToList();
        Assert.Equal(team ? new[] { "Ready", "Shaping" } : new[] { "Ready to start", "Being shaped" }, runs.Select(r => r.GetProperty("heading").GetString()));

        var (ready, shaping) = (runs[0].GetProperty("items").EnumerateArray().ToList(), runs[1].GetProperty("items").EnumerateArray().ToList());
        Assert.Equal([TitleReadyMany, TitleReadyOne], ready.Select(i => i.GetProperty("title").GetString()));
        Assert.Equal([TitleShapingNone, TitleShapingSome], shaping.Select(i => i.GetProperty("title").GetString()));
        Assert.DoesNotContain(TitleDraft, m.GetProperty("sheetText").GetString());
        Assert.DoesNotContain(TitleRunningNow, runs.SelectMany(r => r.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("title").GetString()));

        // The count and the first sentence, in the words of "9 capabilities" and "1 capability".
        Assert.Equal($"{TitleReadyMany}{(team ? " " + s.ReadyMany : "")} · 9 capabilities", ready[0].GetProperty("line").GetString());
        Assert.Equal(ReadyManySentence, ready[0].GetProperty("summary").GetString());
        Assert.Equal($"{TitleReadyOne}{(team ? " " + s.ReadyOne : "")} · 1 capability", ready[1].GetProperty("line").GetString());
        Assert.Equal(JsonValueKind.Null, ready[1].GetProperty("summary").ValueKind);
        // Being shaped: a count only where there are capabilities.
        Assert.Equal($"{TitleShapingNone}{(team ? " " + s.ShapingNone : "")}", shaping[0].GetProperty("line").GetString());
        Assert.Equal(ShapingNoneSentence, shaping[0].GetProperty("summary").GetString());
        Assert.Equal($"{TitleShapingSome}{(team ? " " + s.ShapingSome : "")} · 3 capabilities", shaping[1].GetProperty("line").GetString());

        // Client view shows no key; Team view shows each beside its title.
        var keys = ready.Concat(shaping).Select(i => i.GetProperty("key")).ToList();
        if (team) Assert.Equal([s.ReadyMany, s.ReadyOne, s.ShapingNone, s.ShapingSome], keys.Select(k => k.GetString()));
        else Assert.All(keys, k => Assert.Equal(JsonValueKind.Null, k.ValueKind));
        if (!team) Assert.DoesNotContain(s.ReadyMany, m.GetProperty("runs").ToString().Replace($"/issues/{s.ReadyMany}", ""));

        // A title links to the ambition's own page, keeping the tab's scope.
        var suffix = scope is null ? "" : $"?scope={scope}";
        Assert.Equal(
            [$"/issues/{s.ReadyMany}{suffix}", $"/issues/{s.ReadyOne}{suffix}", $"/issues/{s.ShapingNone}{suffix}", $"/issues/{s.ShapingSome}{suffix}"],
            ready.Concat(shaping).Select(i => i.GetProperty("href").GetString()));
    }

    /// <summary>The text is dark on a light sheet and light on a dark one, and every row stays inside the section.</summary>
    private static void AssertComingUpReadable(JsonElement m, string theme)
    {
        var contrast = Contrast(m.GetProperty("ink").GetString()!, m.GetProperty("ground").GetString()!);
        Assert.True(contrast >= 4.5, $"a title is {contrast:0.00}:1 on the sheet in {theme}: {m}");
        Assert.True(m.GetProperty("sectionScroll").GetDouble() <= m.GetProperty("sectionClient").GetDouble() + Tolerance, $"the section scrolls sideways: {m}");
        Assert.All(
            m.GetProperty("runs").EnumerateArray().SelectMany(r => r.GetProperty("items").EnumerateArray()),
            i => Assert.True(i.GetProperty("right").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"a row runs past the window: {i}"));
    }

    // ---- A card for each ambition (HA-2871) ----

    private const string Cards = ".hatch-ambition-cards";
    private const string TitleCardRunning = "Partners pay by card";
    private const string TitleCardComplete = "Partners log in";
    private const string CardNamedCapability = "Card form";
    private const string EpicCardBuilding = "Card entry screen";
    private const string EpicCardDecision = "Refund provider";

    /// <summary>The report's lanes and the cards under them, their words, their dots and the colours each is meant to read, in one script so they are one moment.</summary>
    private const string CardsScript = """
        () => {
          const box = (el) => {
            if (!el) return null;
            const r = el.getBoundingClientRect();
            return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width, height: r.height };
          };
          const rgb = (value) => {
            const canvas = document.createElement('canvas');
            canvas.width = canvas.height = 1;
            const context = canvas.getContext('2d');
            context.fillStyle = '#000000';
            context.fillStyle = value;
            context.fillRect(0, 0, 1, 1);
            return [...context.getImageData(0, 0, 1, 1).data].slice(0, 3);
          };
          const luminance = (value) => {
            const [r, g, b] = rgb(value).map((v) => v / 255).map((v) => (v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4)));
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
          };
          const contrast = (a, b) => {
            const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
            return (hi + 0.05) / (lo + 0.05);
          };
          const fill = (value) => {
            const probe = document.body.appendChild(document.createElement('span'));
            probe.style.backgroundColor = value;
            const read = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return read;
          };
          const text = (el, selector) => el?.querySelector(selector)?.textContent ?? null;
          const sheet = document.querySelector('.hatch-ambition-report-sheet');
          const sheetGround = getComputedStyle(sheet).backgroundColor;
          const grid = document.querySelector('.hatch-ambition-cards');
          const page = document.querySelector('.hatch-page');
          const cards = [...document.querySelectorAll('.hatch-ambition-card')].map((card) => {
            const link = card.querySelector('.hatch-ambition-card__title a');

            return {
              box: box(card),
              title: link?.textContent ?? null,
              href: link?.getAttribute('href') ?? null,
              key: text(card, '.hatch-ambition-card__title .hatch-ambition-lane__key')?.trim() ?? null,
              chip: text(card, '.hatch-ambition-card__head .hatch-ambition-chip'),
              summary: text(card, '.hatch-ambition-card__summary'),
              count: text(card, '.hatch-ambition-card__count'),
              nothing: text(card, '.hatch-ambition-card__nothing'),
              reason: text(card, '.hatch-ambition-card__reason'),
              facts: [...card.querySelectorAll('.hatch-ambition-card__fact')].map((f) => [f.querySelector('dt')?.textContent, f.querySelector('dd')?.textContent]),
              now: [...card.querySelectorAll('.hatch-ambition-card__epic')].map((li) => ({
                title: text(li, '.hatch-ambition-card__epic-title'),
                chip: text(li, '.hatch-ambition-chip'),
                chipHidden: li.querySelector('.hatch-ambition-chip')?.getAttribute('aria-hidden') ?? null,
                dot: li.querySelector('.hatch-ambition-chip__dot')?.className ?? null,
              })),
              dots: [...card.querySelectorAll('.hatch-capability-dot')].map((d) => {
                const style = getComputedStyle(d);
                const ground = style.backgroundColor === 'rgba(0, 0, 0, 0)' ? sheetGround : style.backgroundColor;

                return {
                  text: d.textContent,
                  label: d.getAttribute('aria-label'),
                  role: d.getAttribute('role'),
                  tabindex: d.getAttribute('tabindex'),
                  state: [...d.classList].find((c) => c.startsWith('hatch-capability-dot--')) ?? null,
                  box: box(d),
                  background: style.backgroundColor,
                  ink: style.color,
                  ring: style.borderTopColor,
                  ringStyle: style.borderTopStyle,
                  ringWidth: style.borderTopWidth,
                  contrast: contrast(style.color, ground),
                };
              }),
            };
          });
          return {
            theme: document.documentElement.getAttribute('data-theme'),
            lanes: [...document.querySelectorAll('.hatch-ambition-lanes__list > li')].map((li) => li.querySelector('.hatch-ambition-lane__title')?.firstChild?.textContent ?? null),
            sheet: box(sheet),
            grid: box(grid),
            tracks: grid ? getComputedStyle(grid).gridTemplateColumns.split(' ').length : 0,
            cards,
            holds: fill('var(--capability-holds)'),
            inFlight: fill('var(--capability-in-flight)'),
            waiting: fill('var(--capability-waiting)'),
            notStarted: fill('var(--capability-not-started)'),
            onHolds: fill('var(--on-capability-holds)'),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            pageScrollWidth: page?.scrollWidth ?? null,
            pageClientWidth: page?.clientWidth ?? null,
          };
        }
        """;

    /// <summary>The open tooltip's heading and the lines under it, and what has the focus.</summary>
    private const string CardTipScript = """
        () => {
          const el = document.querySelector('.hatch-callout');
          return {
            open: document.querySelectorAll('.hatch-callout').length,
            heading: el?.querySelector('.hatch-callout__heading')?.textContent ?? null,
            lines: [...(el?.querySelectorAll('.hatch-ambition-card__tip-line') ?? [])].map((p) => p.textContent),
            focused: document.activeElement?.getAttribute('aria-label') ?? null,
            describedBy: document.activeElement?.getAttribute('aria-describedby') ?? null,
            id: el?.id ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheCards_ReadAtTheDesktopProfile() => RunCardsAsync("AmbitionCardsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheCards_ReadAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunCardsAsync("AmbitionCardsPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-2871's page criteria, rendered: a card for each ambition under the
    /// lanes. One ambition under way with capabilities in all four states, two
    /// of them delivered, two added in the period, an epic being built and one
    /// that waits on a person; and one whose every capability is delivered, with
    /// nothing open. Read in light and in dark, written for the client and for
    /// the team: the cards and their order, the link that keeps the scope, the
    /// chip, the dots and their words and colours, the count line, the Now list
    /// and the three facts. Two cards stand in a row on a desk and one on a
    /// phone, where nothing may scroll sideways. A dot's tooltip is read by the
    /// keyboard, and on a desk by the pointer.
    /// </summary>
    private async Task RunCardsAsync(string name, string profileName, DeviceProfile? profile)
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
            var seeded = await deadline.BoundAsync("filing the ambitions and back-dating them", () => SeedCardsAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report&scope=ALP", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, $"{Cards} .hatch-ambition-card >> nth=1");
            // The app scrolls its own box, so a desk screenshot holds both cards only in a tall window.
            if (!phone) await harness.SetViewportAsync(deadline, 1280, 1400);
            // The columns' read says which epic is being built; the chip waits for it.
            await harness.WaitForVisibleAsync(deadline, $"{Cards} .hatch-ambition-card__epic .hatch-ambition-chip >> nth=0");

            // The day the first ambition started, as the page's own browser says it.
            var day = await harness.EvaluateAsync<JsonElement>(
                deadline, "reading the day the ambitions started",
                "(ats) => ats.map((at) => { const d = new Date(at); return { day: d.getDate(), month: d.getMonth(), year: d.getFullYear(), thisYear: new Date().getFullYear() }; })",
                new[] { seeded.Now.AddDays(-60).ToString("O"), seeded.Now.AddDays(-30).ToString("O") });
            var started = day.EnumerateArray()
                .Select(d => $"{d.GetProperty("day").GetInt32()} {Months[d.GetProperty("month").GetInt32()]}"
                    + (d.GetProperty("year").GetInt32() == d.GetProperty("thisYear").GetInt32() ? "" : $" {d.GetProperty("year").GetInt32()}"))
                .ToArray();

            foreach (var reader in new[] { "Client", "Team" })
            {
                if (reader == "Team")
                {
                    await harness.ClickAsync(deadline, $"{ToolbarGroup} button:text-is(\"Team\")");
                    await WaitForReaderAsync(harness, deadline, "Team");
                }

                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetThemeAsync(harness, deadline, theme);
                    var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the cards, {reader} {theme}", CardsScript);
                    output.WriteLine($"{profileName} {reader} {theme}: {m}");
                    output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"ambition-cards-{profileName}-{reader.ToLowerInvariant()}-{theme}")}");

                    AssertCards(m, seeded, started, reader == "Team", phone);
                }
            }

            await ReadCardTooltipsAsync(harness, deadline, seeded, phone);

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

    /// <summary>The cards as a reader sees them on this profile.</summary>
    private static void AssertCards(JsonElement m, CardsSeed s, string[] started, bool team, bool phone)
    {
        var theme = m.GetProperty("theme").GetString();
        var cards = m.GetProperty("cards").EnumerateArray().ToList();
        string Str(JsonElement el, string property) => el.GetProperty(property).GetString()!;
        double Of(JsonElement el, string box, string side) => el.GetProperty(box).GetProperty(side).GetDouble();

        // One for each lane, in the lanes' order, under the lanes.
        Assert.Equal(2, cards.Count);
        Assert.Equal(
            m.GetProperty("lanes").EnumerateArray().Select(v => v.GetString()).ToList(),
            cards.Select(c => Str(c, "title")).ToList());
        Assert.Equal([TitleCardRunning, TitleCardComplete], cards.Select(c => Str(c, "title")).ToList());

        // Two to a row on a desk, one on a phone, and nothing wider than the page.
        Assert.Equal(phone ? 1 : 2, m.GetProperty("tracks").GetInt32());
        if (phone)
            Assert.True(Of(cards[1], "box", "top") >= Of(cards[0], "box", "bottom") - Tolerance, $"the cards do not stand one to a row: {m}");
        else
            Assert.True(Math.Abs(Of(cards[1], "box", "top") - Of(cards[0], "box", "top")) <= Tolerance, $"the cards do not stand two to a row: {m}");
        AssertFits(m);

        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var key = i == 0 ? s.RunningKey : s.CompleteKey;

            // The title links to the ambition's own page, keeping the tab's scope; the key is the team's alone.
            Assert.Equal($"/issues/{key}?scope=ALP", Str(card, "href"));
            if (team) Assert.Equal(key, Str(card, "key"));
            else Assert.Equal(JsonValueKind.Null, card.GetProperty("key").ValueKind);

            // The dots stay inside the card, and each can be reached with the keyboard.
            foreach (var dot in card.GetProperty("dots").EnumerateArray())
            {
                Assert.Equal("img", Str(dot, "role"));
                Assert.Equal("0", Str(dot, "tabindex"));
                Assert.True(Of(dot, "box", "right") <= Of(card, "box", "right") + Tolerance, $"a dot runs past its card in {theme}: {m}");
                Assert.True(dot.GetProperty("contrast").GetDouble() >= 4.5, $"a dot's number is {dot.GetProperty("contrast").GetDouble():0.00}:1 on its ground in {theme}: {dot}");
            }
        }

        // The ambition under way.
        var running = cards[0];
        Assert.Equal("Too early to say", Str(running, "chip"));
        Assert.Contains(TitleCardRunning, Str(running, "summary"));
        Assert.Equal(
            s.Statements.Length,
            running.GetProperty("dots").GetArrayLength());

        string[] states = ["holds", "holds", "in-flight", "waiting", "not-started", "not-started"];
        string[] clientWords = ["Delivered", "Delivered", "In progress", "Waiting on a decision", "Not started", "Not started"];
        string[] teamWords = ["Holds", "Holds", "In flight", "Waiting on a person", "Not started", "Not started"];
        var dots = running.GetProperty("dots").EnumerateArray().ToList();
        for (var i = 0; i < dots.Count; i++)
        {
            Assert.Equal((i + 1).ToString(CultureInfo.InvariantCulture), Str(dots[i], "text"));
            Assert.Equal($"hatch-capability-dot--{states[i]}", Str(dots[i], "state"));
            var named = i == 1 ? $"{CardNamedCapability}. " : "";
            Assert.Equal($"Capability {i + 1}. {named}{s.Statements[i]}. {(team ? teamWords : clientWords)[i]}.", Str(dots[i], "label"));
        }

        // The capability bar's own colours: filled green, a blue ring, an amber ring, a dashed grey one.
        Assert.Equal(Str(m, "holds"), Str(dots[0], "background"));
        Assert.Equal(Str(m, "onHolds"), Str(dots[0], "ink"));
        Assert.Equal(Str(m, "inFlight"), Str(dots[2], "ring"));
        Assert.Equal("solid", Str(dots[2], "ringStyle"));
        Assert.Equal(Str(m, "waiting"), Str(dots[3], "ring"));
        Assert.Equal(Str(m, "notStarted"), Str(dots[4], "ring"));
        Assert.Equal("dashed", Str(dots[4], "ringStyle"));
        Assert.NotEqual(Str(dots[2], "ringStyle"), Str(dots[4], "ringStyle"));

        Assert.Equal(
            team ? "2 of 6: 2 hold · 1 in flight · 1 waiting on a person · 2 not started"
                 : "2 of 6: 2 delivered · 1 in progress · 1 waiting on a decision · 2 not started",
            Str(running, "count"));

        // What is open, with the chart's own chips, spoken.
        var now = running.GetProperty("now").EnumerateArray().ToList();
        Assert.Equal(2, now.Count);
        foreach (var epic in now)
            Assert.Equal(JsonValueKind.Null, epic.GetProperty("chipHidden").ValueKind);
        var building = now.Single(e => Str(e, "title").StartsWith(EpicCardBuilding, StringComparison.Ordinal));
        var deciding = now.Single(e => Str(e, "title").StartsWith(EpicCardDecision, StringComparison.Ordinal));
        Assert.Equal(team ? s.Implementation : "Building", Str(building, "chip"));
        Assert.Equal(team ? "Waiting on a person" : "Waiting on a decision", Str(deciding, "chip"));
        Assert.Contains("hatch-ambition-waiting", Str(deciding, "dot"));
        if (team)
        {
            Assert.EndsWith(s.EpicKeys[0], Str(building, "title"));
            Assert.EndsWith(s.EpicKeys[1], Str(deciding, "title"));
        }
        else
        {
            Assert.Equal(EpicCardBuilding, Str(building, "title"));
            Assert.Equal(EpicCardDecision, Str(deciding, "title"));
        }

        // The three facts and the reason.
        var facts = running.GetProperty("facts").EnumerateArray().Select(f => (f[0].GetString(), f[1].GetString())).ToList();
        Assert.Equal(
            [
                ("Likely done", "Too early to say"),
                ("Since the period's start", team ? "+1 holds" : "+1 delivered"),
                team ? ("Spent", "$12.50 of $30.00") : ("Started", started[0]),
            ],
            facts);
        Assert.Matches(@"^2 capabilities were added on .+\.$", Str(running, "reason"));

        // The finished one: nothing open, nothing left to do.
        var complete = cards[1];
        Assert.Equal("Complete", Str(complete, "chip"));
        Assert.Equal("Nothing open right now.", Str(complete, "nothing"));
        Assert.Equal(0, complete.GetProperty("now").GetArrayLength());
        Assert.Equal(team ? "2 of 2: 2 hold" : "2 of 2: 2 delivered", Str(complete, "count"));
        Assert.Equal(JsonValueKind.Null, complete.GetProperty("reason").ValueKind);
        var completeFacts = complete.GetProperty("facts").EnumerateArray().Select(f => (f[0].GetString(), f[1].GetString())).ToList();
        Assert.Equal(("Likely done", "Complete"), completeFacts[0]);
        Assert.Equal(("Since the period's start", "No change"), completeFacts[1]);
        Assert.Equal(team ? ("Spent", "$0") : ("Started", started[1]), completeFacts[2]);
    }

    /// <summary>A dot's tooltip, read by the keyboard on both profiles and by the pointer on a desk: a written name leads, then the statement and the state; with no name the statement leads.</summary>
    private async Task ReadCardTooltipsAsync(E2eHarness harness, Deadline deadline, CardsSeed s, bool phone)
    {
        var page = harness.Page!;
        await SetThemeAsync(harness, deadline, "light");
        await deadline.BoundAsync("returning to the client's words", () => page.Locator($"{ToolbarGroup} button:text-is(\"Client\")").ClickAsync());
        await WaitForReaderAsync(harness, deadline, "Client");
        var dot = (int number) => page.Locator($"{Cards} .hatch-ambition-card >> nth=0").Locator($".hatch-capability-dot:text-is(\"{number}\")");

        async Task<JsonElement> ReadAsync(string label, string heading, bool focused = true)
        {
            await harness.WaitForFunctionAsync(
                deadline, $"waiting for the tooltip: {label}",
                "(heading) => document.querySelector('.hatch-callout__heading')?.textContent === heading", heading);
            var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the tooltip: {label}", CardTipScript);
            output.WriteLine($"tooltip {label}: {read}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-cards-tooltip-{label}")}");
            Assert.Equal(1, read.GetProperty("open").GetInt32());
            // What has the focus is described by the open tooltip; a pointer resting on a dot gives it no focus.
            if (focused) Assert.Equal(read.GetProperty("id").GetString(), read.GetProperty("describedBy").GetString());
            return read;
        }

        // The keyboard arrives from the dot before: a focus a script gives is not one the keyboard made, and opens nothing.
        await deadline.BoundAsync("focusing the first dot", () => dot(1).FocusAsync());
        await harness.PressKeyAsync(deadline, "Tab");

        // The named capability: its name leads, then its statement, then its state.
        var named = await ReadAsync("keyboard-named", CardNamedCapability);
        Assert.Equal([s.Statements[1], "Delivered"], named.GetProperty("lines").EnumerateArray().Select(v => v.GetString()).ToList());
        await harness.PressKeyAsync(deadline, "Escape");
        await harness.WaitForHiddenAsync(deadline, Callout);

        // One with no name: the statement leads, and the state is all that is under it.
        await deadline.BoundAsync("focusing the third dot", () => dot(3).FocusAsync());
        await harness.PressKeyAsync(deadline, "Tab");
        var waiting = await ReadAsync("keyboard-waiting", s.Statements[3]);
        Assert.Equal(["Waiting on a decision"], waiting.GetProperty("lines").EnumerateArray().Select(v => v.GetString()).ToList());
        await harness.PressKeyAsync(deadline, "Escape");
        await harness.WaitForHiddenAsync(deadline, Callout);

        if (phone) return;

        await deadline.BoundAsync("resting on the in-progress dot", () => dot(3).HoverAsync());
        var progress = await ReadAsync("pointer-in-progress", s.Statements[2], focused: false);
        Assert.Equal(["In progress"], progress.GetProperty("lines").EnumerateArray().Select(v => v.GetString()).ToList());
        await deadline.BoundAsync("moving off", () => page.Mouse.MoveAsync(0, 0));
        await harness.WaitForHiddenAsync(deadline, Callout);
    }

    /// <summary>What the cards case filed: the instant every date was put back from, the two ambitions' keys, the epics' keys, each capability's statement in position order, and the implementation column's name.</summary>
    private sealed record CardsSeed(DateTimeOffset Now, string RunningKey, string CompleteKey, string[] EpicKeys, string[] Statements, string Implementation);

    /// <summary>
    /// The first ambition started 60 days ago and under way, with six
    /// capabilities: the first held 40 days ago, the second held 3 days ago and
    /// named, the third served by an epic being built, the fourth by an epic with
    /// a question open on it at hold level, and the last two added 5 days ago and
    /// served by nothing. It has a budget of $30 and one session priced at $12.50.
    /// The second started 30 days ago with two capabilities, held 25 and 20 days
    /// ago, and nothing open.
    /// </summary>
    private static async Task<CardsSeed> SeedCardsAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board.FirstOrDefault(s => s.IsImplementation && !s.IsTerminal) ?? board[board.IndexOf(terminal) - 2];

        var alpha = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        // A second project, so the scope in the address names some of them and is kept.
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("BET", "Beta"));
        var now = DateTimeOffset.UtcNow;
        var added = new Dictionary<long, DateTimeOffset>();
        var held = new Dictionary<long, DateTimeOffset>();

        async Task<(IssueDto Issue, List<long> Capabilities, string[] Statements)> FileAsync(string title, string? description, int startedDaysAgo, int capabilities, int?[] heldDaysAgo, int lateFrom = int.MaxValue)
        {
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "ambition", title, description, null, null, null));
            var ids = new List<long>();
            var statements = new string[capabilities];
            for (var i = 0; i < capabilities; i++)
            {
                statements[i] = $"{title}, part {i + 1}";
                var capability = (await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities", new(statements[i], "Look at it and count", null, title == TitleCardRunning && i == 1 ? CardNamedCapability : null))).Id;
                ids.Add(capability);
                added[capability] = now.AddDays(i >= lateFrom ? -5 : -startedDaysAgo);
                if (heldDaysAgo[i] is not { } ago) continue;

                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities/{capability}/verdicts", new("holds", "the staging flow", "aaa1111"));
                held[capability] = now.AddDays(-ago);
            }

            return (ambition, ids, statements);
        }

        var running = await FileAsync(
            TitleCardRunning, $"{TitleCardRunning}. Everything else in this description is left out.", 60, 6,
            [40, 3, null, null, null, null], lateFrom: 4);
        var complete = await FileAsync(TitleCardComplete, null, 30, 2, [25, 20]);
        await SetBudgetAsync(http, running.Issue.Key, "30");

        var building = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "epic", EpicCardBuilding, null, running.Issue.Key, null, null));
        var deciding = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(alpha.Id, "epic", EpicCardDecision, null, running.Issue.Key, null, null));
        await ServesAsync(http, building.Key, running.Capabilities[2]);
        await ServesAsync(http, deciding.Key, running.Capabilities[3]);

        // The one that waits on a person: a question open on it, held at hold level.
        var question = await PostAsync<CommentCreateRequest, CommentDto>(
            http, $"/api/issues/{deciding.Key}/comments",
            new("Which provider should refunds go through?", "question", null, [new("first provider", "Cheaper", true), new("second provider", "Faster")]));
        using (var level = await http.PutAsJsonAsync(
                   $"/api/issues/{deciding.Key}/questions/{question.Id}/level", new QuestionLevelRequest(QuestionLevels.HoldName), Web))
            Assert.True(level.IsSuccessStatusCode, $"setting the question's level answered {(int)level.StatusCode}");

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> IssueAsync(IssueDto dto)
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            return await db.Issues.WithKey(projectKey, number).SingleAsync();
        }

        var rank = 0;
        foreach (var (dto, startedDaysAgo) in new[] { (running.Issue, 60), (complete.Issue, 30) })
        {
            var issue = await IssueAsync(dto);
            issue.StatusId = implementation.Id;
            issue.StartedAt = now.AddDays(-startedDaysAgo);
            issue.Rank = ++rank;

            var events = await db.IssueEvents
                .Where(e => e.IssueId == issue.Id && (e.Kind == EfHatchIssueEvent.CapabilityAdded || e.Kind == EfHatchIssueEvent.CapabilityJudged))
                .ToListAsync();
            foreach (var e in events)
            {
                using var payload = JsonDocument.Parse(e.Payload!);
                var id = payload.RootElement.GetProperty("id").GetInt64();
                e.At = e.Kind == EfHatchIssueEvent.CapabilityAdded ? added[id] : held[id];
            }
        }

        foreach (var epic in new[] { building, deciding })
        {
            var issue = await IssueAsync(epic);
            issue.StatusId = implementation.Id;
            issue.CreatedAt = now.AddDays(-10);
        }

        foreach (var verdict in await db.CapabilityVerdicts.Where(v => held.Keys.Contains(v.CapabilityId)).ToListAsync())
            verdict.CreatedAt = held[verdict.CapabilityId];

        db.WorkLog.Add(Session((await IssueAsync(running.Issue)).Id, now.AddDays(-6), 12.50m, implementation.Id));

        await db.SaveChangesAsync();

        return new CardsSeed(now, running.Issue.Key, complete.Issue.Key, [building.Key, deciding.Key], running.Statements, implementation.Name);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
