using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3699's acceptance, rendered: a person presses <b>Put on the board</b> on an area's goal gap, reads what it
/// will file, cancels (nothing is filed), presses again and files; the Goal part and the row then say
/// <i>On the board as</i> the ambition's key, and the press is gone. Run at the desktop viewport in Chromium and
/// at the <c>iPhone 14 Pro</c> profile in WebKit.
///
/// <para>One project, one area standing at TRL 2 with a goal at TRL 4. Of the three capabilities in the gap, two
/// have nothing behind them and one sits under an ambition already, so the dialog carries two and leaves one. Every
/// press is measured on the phone, and each look is saved as a PNG.</para>
/// </summary>
public class ReadinessSlotPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The floor a control may not fall under on a phone, less the sub-pixel a layout rounds by.</summary>
    private const double PhoneFloor = 44 - 0.5;

    private const string Area = "Partner API";
    private const string Press = $"button[aria-label=\"Put on the board: {Area}\"]";
    private const string Dialog = "[role=\"dialog\"]";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent,
          height: e.getBoundingClientRect().height,
        }))
        """;

    private const string CountScript = "(selector) => document.querySelectorAll(selector).length";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheGap_IsPutOnTheBoard_AtTheDesktopProfile() => RunAsync("ReadinessSlotDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheGap_IsPutOnTheBoard_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessSlotPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var seeded = await deadline.BoundAsync("filing a project with a goal", () => FileAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.WaitForVisibleAsync(deadline, RowTitle(Area));
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = true; return true; }");

            await harness.ClickAsync(deadline, RowTitle(Area));
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal");
            await harness.WaitForVisibleAsync(deadline, Press);

            // One capability already sits under an ambition, which drives most of nothing yet but is the only one: the
            // goal reads as on the board as that one, and the press is still there for the two with nothing behind them.
            Assert.StartsWith($"On the board as {seeded.Driving}", await TextAsync(harness, deadline, ".hatch-readiness-goal__board"));
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-readiness-goal__covered"));
            Assert.EndsWith($"On the board as {seeded.Driving}.", await TextAsync(harness, deadline, ".hatch-readiness-row__sentence"));
            if (phone) await AssertTallAsync(harness, deadline, $"{Press}, .hatch-readiness-goal .hatch-readiness-cap-press", 3);
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-goal");
            await Shot(harness, deadline, $"readiness-slot-press-{profileName}");

            // The dialog says what it files, what it carries and what stays, with a link on the staying row.
            await harness.ClickAsync(deadline, Press);
            await harness.WaitForVisibleAsync(deadline, Dialog);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} h3:text-is(\"Put this gap on the board?\")");
            var said = await TextAsync(harness, deadline, $"{Dialog} .hatch-readiness-slot");
            Assert.Contains("One ambition, Partner API to TRL 4, in the SLT board's first column, due 30 Jun 2027.", said);
            Assert.Contains("It carries", said);
            Assert.Contains("Staying where it is", said);
            Assert.Contains("The ambition waits for you to start it.", said);
            Assert.Equal(3, await CountAsync(harness, deadline, $"{Dialog} .hatch-readiness-goal__gap-item"));
            Assert.Equal(2, await CountAsync(harness, deadline, $"{Dialog} .hatch-readiness-slot > ul:nth-of-type(1) > li"));
            Assert.Equal(1, await CountAsync(harness, deadline, $"{Dialog} .hatch-readiness-slot > ul:nth-of-type(2) > li"));
            Assert.Equal(
                $"/issues/{seeded.Driving}",
                await harness.EvaluateOnAsync<string>(
                    deadline, "reading the staying link", $"{Dialog} .hatch-readiness-slot > ul:nth-of-type(2) a",
                    "(el) => el.getAttribute('href')"));
            if (phone) await AssertTallAsync(harness, deadline, $"{Dialog} .hatch-readiness-slot__foot .hatch-btn", 2);
            await Shot(harness, deadline, $"readiness-slot-dialog-{profileName}");

            // Cancel files nothing.
            await harness.ClickAsync(deadline, $"{Dialog} button[aria-label=\"Cancel putting on the board: {Area}\"]");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            Assert.Equal(HttpStatusCode.NotFound, await StatusOfAsync(baseUrl, seeded.NextKey));
            Assert.StartsWith($"On the board as {seeded.Driving}", await TextAsync(harness, deadline, ".hatch-readiness-goal__board"));
            await harness.WaitForVisibleAsync(deadline, Press);

            // File once: the dialog closes, the page reads again in place, and the Goal part and the row say where it went.
            await harness.ClickAsync(deadline, Press);
            await harness.WaitForVisibleAsync(deadline, Dialog);
            await harness.ClickAsync(deadline, $"{Dialog} button[aria-label=\"File the ambition: {Area}\"]");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await harness.WaitForVisibleAsync(deadline, $".hatch-readiness-goal__board a:text-is(\"{seeded.NextKey}\")");
            Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(baseUrl, seeded.NextKey));

            var board = await TextAsync(harness, deadline, ".hatch-readiness-goal__board");
            Assert.StartsWith($"On the board as {seeded.NextKey}", board);
            Assert.Contains("Partner API to TRL 4", board);
            Assert.Equal(
                $"/issues/{seeded.NextKey}",
                await harness.EvaluateOnAsync<string>(deadline, "reading the board link", ".hatch-readiness-goal__board a", "(el) => el.getAttribute('href')"));
            Assert.Equal(1, await CountAsync(harness, deadline, ".hatch-readiness-goal__board .hatch-stage-pill"));
            Assert.Equal(0, await CountAsync(harness, deadline, Press));
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__covered");
            Assert.Equal(
                "Everything in the gap has work behind it, so there is nothing more to put on the board.",
                await TextAsync(harness, deadline, ".hatch-readiness-goal__covered"));
            Assert.EndsWith($"On the board as {seeded.NextKey}.", await TextAsync(harness, deadline, ".hatch-readiness-row__sentence"));
            await harness.WaitForVisibleAsync(deadline, $".hatch-readiness-detail__events li:has-text(\"Goal put on the board as {seeded.NextKey}.\")");
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the marker", "() => window.__noReload === true"),
                "the page reloaded: a write must re-read the chart in place");
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-goal");
            await Shot(harness, deadline, $"readiness-slot-filed-{profileName}");

            var fits = await harness.EvaluateAsync<JsonElement>(
                deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
            Assert.True(
                fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
                $"the page scrolls sideways: {fits}");
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    private static string RowTitle(string name) => $".hatch-readiness-row__title:text-is(\"{name}\")";

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<int>(deadline, $"counting {selector}", CountScript, selector);

    private static Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.textContent.trim()");

    private static Task ScrollIntoViewAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"scrolling {selector} into view", selector, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    private static async Task AssertTallAsync(E2eHarness harness, Deadline deadline, string selector, int atLeast)
    {
        var heights = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the controls", HeightsScript, selector);
        var short44 = heights.EnumerateArray()
            .Where(h => h.GetProperty("height").GetDouble() < PhoneFloor)
            .Select(h => $"{h.GetProperty("label").GetString()} {h.GetProperty("height").GetDouble():0.#}px")
            .ToList();
        Assert.True(short44.Count == 0, $"a control is under 44px on the phone: {string.Join(", ", short44)}");
        Assert.True(heights.GetArrayLength() >= atLeast, $"the controls were not all measured: {heights}");
    }

    private static async Task<HttpStatusCode> StatusOfAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        using var response = await http.GetAsync($"/api/issues/{key}");
        return response.StatusCode;
    }

    /// <summary>
    /// A project with one area standing at TRL 2 and a goal at TRL 4 due on a fixed day. The gap holds three: two with
    /// nothing behind them, and one at level 3 under an ambition already. Returns that ambition's key and the key the
    /// next one filed will take.
    /// </summary>
    private static async Task<(string Driving, string NextKey)> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SLT", "Slotting"));
        var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(Area));

        async Task AddAsync(string statement, int level, string? verdict)
        {
            var cap = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement, howToTell = "Look at it", areaId = area.Id, level });
            if (verdict is not null)
            {
                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/capabilities/{cap.Id}/verdicts", new(verdict, "the code", "abc1234"));
            }
        }

        await AddAsync("A key is issued", 1, "holds");
        await AddAsync("A reading is served", 2, "holds");
        await AddAsync("Rate limits per partner", 3, null);
        await AddAsync("Two partners live for a month", 4, null);

        var driving = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "ambition", "Partner onboarding", null, null, null, null));
        await PostAsync<object, JsonElement>(
            http, $"/api/issues/{driving.Key}/capabilities",
            new { statement = "A partner signs in with a key", howToTell = "Sign in", areaId = area.Id, level = 3 });

        using var set = await http.PutAsJsonAsync($"/api/areas/{area.Id}/goal", new { level = 4, by = "2027-06-30" }, Web);
        Assert.True(set.IsSuccessStatusCode, $"PUT the goal answered {(int)set.StatusCode}: {await set.Content.ReadAsStringAsync()}");

        var (prefix, number) = (driving.Key[..driving.Key.LastIndexOf('-')], int.Parse(driving.Key[(driving.Key.LastIndexOf('-') + 1)..]));

        return (driving.Key, $"{prefix}-{number + 1}");
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
