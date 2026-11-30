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
/// server's is real, so what they seed is dated back from it.</para>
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

    /// <summary>What the figures case filed, and what each figure is to read.</summary>
    private sealed record Figures(
        string TitleNext, string KeyNext, string[] Keys, int Capabilities, int Holds, int InFlight, int Waiting, int NotStarted,
        int DeliveredInPeriod, int OpenEpics, decimal Spent);

    private const string TitleRunning = "Partners order without a phone call";
    private const string TitleSoon = "Staff see every order at a glance";
    private const string TitleDone = "Invoices reach the right person";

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
