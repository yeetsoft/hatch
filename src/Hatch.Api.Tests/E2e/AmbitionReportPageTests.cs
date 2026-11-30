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
/// <para>The stories after this one, which fill the sheet, add to this
/// file.</para>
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
