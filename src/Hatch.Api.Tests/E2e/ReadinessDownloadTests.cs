using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Web;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3831's acceptance, rendered: <b>Download PDF</b> in the Readiness page's heading opens a dialog - Project where the
/// page holds more than one, Written for, Areas, the day line, then the presses - whose tick boxes follow the area rules,
/// whose address carries the choices, whose refusal is the server's sentence with the choices kept, and whose real file is
/// saved under the route's name. The dialog cases (desktop, and <c>iPhone 14 Pro</c> with the 44px floor and no sideways
/// scroll, each in both themes) hold the route's answer with a <c>503</c> and need no Chromium; the real download needs one.
/// </summary>
public class ReadinessDownloadTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The floor a press may not fall under on a phone, less the sub-pixel a layout rounds by.</summary>
    private const double PhoneFloor = 44 - 0.5;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Dialog = "[role=\"dialog\"]";
    private const string HeaderPress = ".hatch-page-header button:text-is(\"Download PDF\")";
    private const string Area = ".hatch-readiness-download__area";
    private const string Alert = "[role=\"dialog\"] .text-danger[role=\"alert\"]";
    private const string ProjectSelect = "select[aria-label=\"Project to download\"]";
    private const string DownloadPress = "[role=\"dialog\"] button:text-is(\"Download\")";
    private const string PreparingPress = "[role=\"dialog\"] button:text-is(\"Preparing.\")";
    private const string CancelPress = "[role=\"dialog\"] button:text-is(\"Cancel\")";
    private const string TeamPress = "[role=\"dialog\"] button:text-is(\"Team\")";

    /// <summary>The header's presses in order, by their words, so Download PDF is seen to follow Since and Add an area.</summary>
    private const string HeaderScript = """
        () => [...document.querySelectorAll('.hatch-page-header button')].map((b) => b.textContent.trim()).join('|')
        """;

    /// <summary>Every area of the dialog in order: <c>+</c> or <c>-</c> for ticked or not, a <c>&gt;</c> before one that is indented, then its name.</summary>
    private const string AreasScript = """
        () => [...document.querySelectorAll('[role="dialog"] .hatch-readiness-download__area')].map((l) =>
          (l.querySelector('input').checked ? '+' : '-')
          + (l.classList.contains('hatch-readiness-download__area--under') ? '>' : '')
          + l.textContent.trim()).join('|')
        """;

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent.trim(),
          height: e.getBoundingClientRect().height,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDialog_HoldsTheRulesAndTheRefusal_AtTheDesktopProfile() => DialogAsync("ReadinessDownloadDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDialog_HoldsTheRulesAndTheRefusal_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return DialogAsync("ReadinessDownloadPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task DialogAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var seed = await deadline.BoundAsync("filing two projects", () => FileProjectsAsync(baseUrl));

            // A route that cannot print, held until the case lets it go; the address of each request is kept.
            var held = new TaskCompletionSource();
            var asked = new TaskCompletionSource();
            var requests = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report", context => context.RouteAsync(
                url => new Uri(url).AbsolutePath == "/api/readiness.pdf",
                async route =>
                {
                    lock (requests) requests.Add(route.Request.Url);
                    asked.TrySetResult();
                    await held.Task;
                    await route.FulfillAsync(new()
                    {
                        Status = 503,
                        ContentType = "text/plain; charset=utf-8",
                        Body = ReportPrinter.NoBrowserSentence,
                    });
                }));
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.WaitForVisibleAsync(deadline, HeaderPress);

            var downloads = 0;
            harness.Page!.Download += (_, _) => Interlocked.Increment(ref downloads);

            // 1. After Since and Add an area, in the heading.
            var header = (await harness.EvaluateAsync<string>(deadline, "reading the heading's presses", HeaderScript)).Split('|');
            var since = Array.FindIndex(header, h => h.StartsWith("Since", StringComparison.Ordinal));
            var add = Array.IndexOf(header, "Add an area");
            var download = Array.IndexOf(header, "Download PDF");
            Assert.True(since >= 0 && add > since && download > add, $"Download PDF should follow Since and Add an area: {string.Join(" | ", header)}");
            await Shot(harness, deadline, $"readiness-download-header-{profileName}");

            await harness.ClickAsync(deadline, HeaderPress);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {Area}");

            // The order of the dialog: Project (two projects here), Written for, Areas, the day line, then the presses.
            var text = await harness.EvaluateOnAsync<string>(deadline, "reading the dialog", Dialog, "(el) => el.innerText");
            var parts = new[] { "Project", "Written for", "Areas", "What moved: since ", "Cancel", "Download" };
            var at = parts.Select(p => text.LastIndexOf(p, StringComparison.Ordinal)).ToArray();
            Assert.True(at.All(i => i >= 0) && at.SequenceEqual(at.OrderBy(i => i)), $"the dialog reads out of order: {string.Join(", ", parts.Zip(at))}\n{text}");
            Assert.Matches(@"What moved: since \d{1,2} \w{3}", text);
            Assert.Equal("true", await harness.EvaluateOnAsync<string>(
                deadline, "reading Written for", $"{Dialog} button:text-is(\"Client\")", "(el) => el.getAttribute('aria-pressed')"));

            // 2. Every area in the page's order, all ticked, one under another indented.
            Assert.Equal("+Alerts|+>Email alerts|+Billing|+Stations", await AreasAsync(harness, deadline));
            var indents = await harness.EvaluateAsync<double[]>(
                deadline, "measuring the indent",
                "() => [...document.querySelectorAll('[role=\"dialog\"] .hatch-readiness-download__area')].slice(0, 2).map((l) => l.querySelector('input').getBoundingClientRect().left)");
            Assert.True(indents[1] > indents[0] + 8, $"an area under another should be set in: {string.Join(", ", indents)}");
            await Look(harness, deadline, $"readiness-download-dialog-{profileName}");

            // Unticking an area unticks those under it.
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Alerts\")");
            Assert.Equal("-Alerts|->Email alerts|+Billing|+Stations", await AreasAsync(harness, deadline));
            // Ticking one under an unticked one ticks that one too.
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Email alerts\")");
            Assert.Equal("+Alerts|+>Email alerts|+Billing|+Stations", await AreasAsync(harness, deadline));
            // An area under another can be unticked alone.
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Email alerts\")");
            Assert.Equal("+Alerts|->Email alerts|+Billing|+Stations", await AreasAsync(harness, deadline));

            // 3. Download is off while no area is ticked.
            Assert.False(await DisabledAsync(harness, deadline, DownloadPress));
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Alerts\")");
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Billing\")");
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Stations\")");
            Assert.Equal("-Alerts|->Email alerts|-Billing|-Stations", await AreasAsync(harness, deadline));
            Assert.True(await DisabledAsync(harness, deadline, DownloadPress));
            await Shot(harness, deadline, $"readiness-download-none-{profileName}");

            // A project with no area says so, and offers nothing; coming back ticks every area again.
            await harness.SelectOptionAsync(deadline, $"{Dialog} {ProjectSelect}", seed.EmptyId.ToString());
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} :text-is(\"This project has no area yet.\")");
            Assert.True(await DisabledAsync(harness, deadline, DownloadPress));
            await Shot(harness, deadline, $"readiness-download-no-area-{profileName}");
            await harness.SelectOptionAsync(deadline, $"{Dialog} {ProjectSelect}", seed.ProjectId.ToString());
            await WaitForAreasAsync(harness, deadline, "+Alerts|+>Email alerts|+Billing|+Stations");

            if (phone)
            {
                await AssertFloorAsync(harness, deadline, $".hatch-page-header .hatch-readiness-download, {Dialog} button, {Dialog} select, {Dialog} {Area}");
                await AssertInsideTheWindowAsync(harness, deadline, $"{Dialog} .hatch-area-dialog");
                await AssertNoSidewaysScrollAsync(harness, deadline);
            }

            // 5 and 6. Team, Billing left out: the address, then Preparing., then the server's sentence with the choices kept.
            await harness.ClickAsync(deadline, TeamPress);
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Billing\")");
            await harness.ClickAsync(deadline, DownloadPress);
            await deadline.BoundAsync("waiting for the request", () => asked.Task);

            await harness.WaitForVisibleAsync(deadline, PreparingPress);
            Assert.True(await DisabledAsync(harness, deadline, PreparingPress));
            Assert.True(await DisabledAsync(harness, deadline, CancelPress));
            Assert.True(await DisabledAsync(harness, deadline, $"{Dialog} {ProjectSelect}"));
            Assert.True(await DisabledAsync(harness, deadline, $"{Dialog} .hatch-readiness-download__area input"));
            await Shot(harness, deadline, $"readiness-download-preparing-{profileName}");

            // Escape is ignored while the file is on its way.
            await harness.PressKeyAsync(deadline, "Escape");
            Assert.True(await harness.IsVisibleAsync(deadline, Dialog));

            held.SetResult();
            await harness.WaitForVisibleAsync(deadline, Alert);
            Assert.Equal(ReportPrinter.NoBrowserSentence, (await harness.Page!.Locator(Alert).InnerTextAsync()).Trim());
            Assert.True(await harness.IsVisibleAsync(deadline, Dialog));
            Assert.Equal("+Alerts|+>Email alerts|-Billing|+Stations", await AreasAsync(harness, deadline));
            Assert.Equal("true", await harness.EvaluateOnAsync<string>(
                deadline, "reading Written for", TeamPress, "(el) => el.getAttribute('aria-pressed')"));
            Assert.False(await DisabledAsync(harness, deadline, DownloadPress));
            await Look(harness, deadline, $"readiness-download-refused-{profileName}");

            string address;
            lock (requests) address = Assert.Single(requests);
            var query = HttpUtility.ParseQueryString(new Uri(address).Query);
            Assert.Equal(seed.ProjectId.ToString(), query["projectId"]);
            Assert.Equal("team", query["written"]);
            Assert.Equal([seed.BillingId.ToString()], query.GetValues("leaveOut"));
            Assert.False(string.IsNullOrEmpty(query["offsetMinutes"]));
            Assert.True(DateTimeOffset.TryParse(query["since"], out _), $"since is not an instant: {query["since"]}");

            // Cancel closes the dialog and fetches nothing; so does Escape. Each opening starts afresh.
            await harness.ClickAsync(deadline, CancelPress);
            await harness.WaitForHiddenAsync(deadline, Dialog);

            await harness.ClickAsync(deadline, HeaderPress);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {Area}");
            Assert.Equal("+Alerts|+>Email alerts|+Billing|+Stations", await AreasAsync(harness, deadline));
            Assert.Equal("true", await harness.EvaluateOnAsync<string>(
                deadline, "reading Written for", $"{Dialog} button:text-is(\"Client\")", "(el) => el.getAttribute('aria-pressed')"));
            Assert.False(await harness.IsVisibleAsync(deadline, Alert));
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            lock (requests) Assert.Single(requests);
            Assert.Equal(0, downloads);
            await AssertNoSidewaysScrollAsync(harness, deadline);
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
    /// The real file: Team, two areas unticked, the request seen with <c>written=team</c> and two <c>leaveOut</c>, the file
    /// saved under the route's name, its first bytes <c>%PDF-</c>, and the dialog shut. Needs a Chromium for the server to
    /// print with.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheFile_IsSaved_ForTheTeam_WithTwoAreasLeftOut()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await AmbitionReportPdfRouteTests.RequireChromiumAsync();

        var harness = new E2eHarness("ReadinessDownloadFile");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var seed = await deadline.BoundAsync("filing two projects", () => FileProjectsAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.WaitForVisibleAsync(deadline, HeaderPress);

            var addresses = new List<string>();
            harness.Page!.Request += (_, request) =>
            {
                if (new Uri(request.Url).AbsolutePath == "/api/readiness.pdf") lock (addresses) addresses.Add(request.Url);
            };

            await harness.ClickAsync(deadline, HeaderPress);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {Area}");
            await harness.ClickAsync(deadline, TeamPress);
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Billing\")");
            await harness.ClickAsync(deadline, $"{Area}:text-is(\"Stations\")");
            Assert.Equal("+Alerts|+>Email alerts|-Billing|-Stations", await AreasAsync(harness, deadline));
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "readiness-download-before"));

            var saved = await deadline.BoundAsync(
                "downloading the PDF",
                () => harness.Page!.RunAndWaitForDownloadAsync(() => harness.ClickAsync(deadline, DownloadPress)));

            Assert.Matches(@"^Delivery readiness \d{4}-\d{2}-\d{2}\.pdf$", saved.SuggestedFilename);

            var path = await saved.PathAsync();
            Assert.NotNull(path);
            var head = new byte[5];
            await using (var file = File.OpenRead(path!)) await file.ReadExactlyAsync(head);
            Assert.Equal("%PDF-", Encoding.Latin1.GetString(head));
            output.WriteLine($"downloaded: {saved.SuggestedFilename} ({new FileInfo(path!).Length} bytes)");

            await harness.WaitForHiddenAsync(deadline, Dialog);

            string address;
            lock (addresses) address = Assert.Single(addresses);
            var query = HttpUtility.ParseQueryString(new Uri(address).Query);
            Assert.Equal(seed.ProjectId.ToString(), query["projectId"]);
            Assert.Equal("team", query["written"]);
            Assert.Equal(
                new[] { seed.BillingId.ToString(), seed.StationsId.ToString() }.Order(),
                query.GetValues("leaveOut")!.Order());
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "readiness-download-after"));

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

    private sealed record Seed(long ProjectId, long EmptyId, long BillingId, long StationsId);

    /// <summary>
    /// A project, Delivery, with Alerts (and Email alerts under it), Billing and Stations; and a second, Empty, with no
    /// area, so the page holds two projects and the dialog offers the Project select.
    /// </summary>
    private static async Task<Seed> FileProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var delivery = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("DLV", "Delivery"));
        var empty = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("EMP", "Empty"));
        var alerts = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{delivery.Id}/areas", new("Alerts"));
        await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{delivery.Id}/areas", new("Email alerts", null, alerts.Id));
        var billing = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{delivery.Id}/areas", new("Billing"));
        var stations = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{delivery.Id}/areas", new("Stations"));

        return new(delivery.Id, empty.Id, billing.Id, stations.Id);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private static Task<string> AreasAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string>(deadline, "reading the areas", AreasScript);

    private static Task WaitForAreasAsync(E2eHarness harness, Deadline deadline, string expected) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for the areas to read {expected}",
            $"(want) => ({AreasScript})() === want", expected);

    private static Task<bool> DisabledAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"reading {selector}", selector, "(el) => el.matches(':disabled')");

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    /// <summary>The page as it stands, dark and then light.</summary>
    private async Task Look(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var (scheme, word) in new[] { (ColorScheme.Dark, "dark"), (ColorScheme.Light, "light") })
        {
            await deadline.BoundAsync($"{word} scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            // A press fades from one theme's colours to the other's, and a shot taken mid-way shows neither.
            await harness.WaitForFunctionAsync(
                deadline, $"waiting for the {word} colours to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running')");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{word}")}");
        }
    }

    private static async Task AssertFloorAsync(E2eHarness harness, Deadline deadline, string selector)
    {
        var heights = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the presses", HeightsScript, selector);
        var count = 0;
        foreach (var item in heights.EnumerateArray())
        {
            count++;
            Assert.True(
                item.GetProperty("height").GetDouble() >= PhoneFloor,
                $"{item.GetProperty("label").GetString()} is {item.GetProperty("height").GetDouble()}px tall, under 44px");
        }
        Assert.True(count >= 9, $"only {count} presses were measured: {selector}");
    }

    private static async Task AssertNoSidewaysScrollAsync(E2eHarness harness, Deadline deadline)
    {
        var fits = await harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
        Assert.True(
            fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
            $"the page scrolls sideways: {fits}");
    }

    private static async Task AssertInsideTheWindowAsync(E2eHarness harness, Deadline deadline, string selector)
    {
        var box = await harness.EvaluateOnAsync<JsonElement>(
            deadline, $"measuring {selector}", selector,
            "(el) => { const r = el.getBoundingClientRect(); return { left: r.left, right: r.right, inner: window.innerWidth }; }");
        Assert.True(
            box.GetProperty("left").GetDouble() >= -0.5 && box.GetProperty("right").GetDouble() <= box.GetProperty("inner").GetDouble() + 0.5,
            $"{selector} runs off the window: {box}");
    }
}
