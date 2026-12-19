using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3654's acceptance, rendered: a person adds, renames, moves and removes a
/// project's areas from the Readiness page itself, with no API call. Run at the
/// desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in
/// WebKit, where every press must be at least 44px tall.
///
/// <para>One project with two areas, one of which holds a capability, filed
/// over plain HTTP the way any caller files it with the wall off. Every write
/// is made from the page and read back from the page with no reload: a marker
/// set on <c>window</c> must survive the whole case. Each look is saved as a
/// PNG beside the case's other artifacts, because a green assert is not a look.</para>
/// </summary>
public class ReadinessShapingPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The floor a press may not fall under on a phone, less the sub-pixel a layout rounds by.</summary>
    private const double PhoneFloor = 44 - 0.5;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Dialog = "[role=\"dialog\"]";
    private const string HeaderAdd = ".hatch-page-header button:text-is(\"Add an area\")";
    private const string NewName = "input[aria-label=\"New area's name\"]";
    private const string NewSummary = "input[aria-label=\"New area's summary, optional\"]";
    private const string UnderSelect = "select[aria-label=\"Put the new area under\"]";

    /// <summary>Every row of the chart in order, each by name, a <c>&gt;</c> before one that sits under another and a <c>*</c> after one that is open.</summary>
    private const string RowsScript = """
        () => [...document.querySelectorAll('.hatch-readiness-row')].map((r) =>
          (r.classList.contains('hatch-readiness-row--under') ? '>' : '')
          + r.querySelector('.hatch-readiness-row__title').childNodes[0].textContent
          + (r.classList.contains('hatch-readiness-row--open') ? '*' : '')).join('|')
        """;

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent,
          height: e.getBoundingClientRect().height,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheAreas_AreAddedRenamedMovedAndRemoved_AtTheDesktopProfile() => RunAsync("ReadinessShapingDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheAreas_AreAddedRenamedMovedAndRemoved_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessShapingPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var alertsId = await deadline.BoundAsync("filing a project with two areas", () => FileProjectAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/readiness");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await WaitForRowsAsync(harness, deadline, "Alerts|Billing");
            await harness.WaitForVisibleAsync(deadline, HeaderAdd);

            // Set once: a reload of the page, as against a re-read of the chart, would lose it.
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = true; return true; }");
            await Shot(harness, deadline, $"readiness-shaping-header-{profileName}");

            // Add an area at the top level: it goes last, and the page shows it with no reload.
            await harness.ClickAsync(deadline, HeaderAdd);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {NewName}");
            var underOptions = await harness.EvaluateOnAsync<string>(
                deadline, "reading Under's choices", $"{Dialog} {UnderSelect}",
                "(el) => [...el.options].map((o) => o.textContent).join('|')");
            Assert.Equal("No area (the top level)|Alerts|Billing", underOptions);
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} {NewName}", "Stations");
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} {NewSummary}", "The hardware in the field");
            await Shot(harness, deadline, $"readiness-shaping-add-dialog-{profileName}");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Add the area\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts|Billing|Stations");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-row__summary:text-is(\"The hardware in the field\")");

            // Add one under another, which then counts it.
            await harness.ClickAsync(deadline, HeaderAdd);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {NewName}");
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} {NewName}", "Email alerts");
            await harness.SelectOptionAsync(deadline, $"{Dialog} {UnderSelect}", alertsId.ToString());
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Add the area\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts|>Email alerts|Billing|Stations");

            // A refusal shows in the dialog that caused it, and what was typed stays.
            await harness.ClickAsync(deadline, HeaderAdd);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {NewName}");
            var counted = await harness.EvaluateOnAsync<string>(
                deadline, "reading Under's choices", $"{Dialog} {UnderSelect}",
                "(el) => [...el.options].map((o) => o.textContent).join('|')");
            Assert.Equal("No area (the top level)|Alerts · 1 under it|Billing|Stations", counted);
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} {NewName}", "Billing");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Add the area\")");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} .text-danger:has-text(\"already in this project\")");
            Assert.Equal("Billing", await ValueOfAsync(harness, deadline, $"{Dialog} {NewName}"));
            await Shot(harness, deadline, $"readiness-shaping-refusal-{profileName}");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            // The limits: an area with an area under it, and one that holds a capability.
            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Alerts\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-areafoot__why:text-is(\"Alerts has 1 area under it, so it stays at the top level and cannot be removed while it is there.\")");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Move under: Alerts\"]"));
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Remove: Alerts\"]"));
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Move up: Alerts\"]"));
            Assert.True(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Move down: Alerts\"]"));

            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Billing\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-areafoot__why:text-is(\"Billing holds 1 capability, so it cannot be removed while it is written on it.\")");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Remove: Billing\"]"));
            Assert.True(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Move under: Billing\"]"));

            // Opening the area stays put across a write: Rename leaves Alerts and Billing open.
            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Stations\")");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Rename: Stations\"]");
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|Billing*|Stations*");
            await ScrollIntoViewAsync(harness, deadline, "button[aria-label=\"Rename: Stations\"]");
            await Shot(harness, deadline, $"readiness-shaping-this-area-{profileName}");

            if (phone)
            {
                var heights = await harness.EvaluateAsync<JsonElement>(
                    deadline, "measuring the presses", HeightsScript, ".hatch-readiness-areafoot__press, .hatch-readiness-add");
                var short44 = heights.EnumerateArray()
                    .Where(h => h.GetProperty("height").GetDouble() < PhoneFloor)
                    .Select(h => $"{h.GetProperty("label").GetString()} {h.GetProperty("height").GetDouble():0.#}px")
                    .ToList();
                Assert.True(short44.Count == 0, $"a press is under 44px on the phone: {string.Join(", ", short44)}");
                Assert.True(heights.GetArrayLength() >= 9, $"the presses were not all measured: {heights}");
            }

            // From the keyboard: a focused press answers Enter, and Escape closes what it opened.
            await harness.EvaluateAsync<bool>(
                deadline, "focusing Rename", "() => { document.querySelector('button[aria-label=\"Rename: Stations\"]').focus(); return true; }");
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} input[aria-label=\"Name: Stations\"]");
            Assert.Equal("Stations", await ValueOfAsync(harness, deadline, $"{Dialog} input[aria-label=\"Name: Stations\"]"));
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            // Rename: refused for a name already taken, then saved; the open set survives the re-read.
            await harness.ClickAsync(deadline, "button[aria-label=\"Rename: Stations\"]");
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} input[aria-label=\"Name: Stations\"]", "Alerts");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} .text-danger:has-text(\"already in this project\")");
            Assert.Equal("Alerts", await ValueOfAsync(harness, deadline, $"{Dialog} input[aria-label=\"Name: Stations\"]"));
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} input[aria-label=\"Name: Stations\"]", "Stations and sensors");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|Billing*|Stations and sensors*");

            // Move up: the last of three top-level areas goes before Billing.
            await harness.ClickAsync(deadline, "button[aria-label=\"Move up: Stations and sensors\"]");
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|Stations and sensors*|Billing*");

            // Move under Alerts, which says what stays the same and shows its own count.
            await harness.ClickAsync(deadline, "button[aria-label=\"Move under: Stations and sensors\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} select[aria-label=\"Move Stations and sensors under\"]");
            var places = await harness.EvaluateOnAsync<string>(
                deadline, "reading the places", $"{Dialog} select",
                "(el) => [...el.options].map((o) => o.textContent).join('|')");
            Assert.Equal("Alerts · 1 under it|Billing", places);
            var said = await harness.EvaluateOnAsync<string>(deadline, "reading the dialog", Dialog, "(el) => el.textContent");
            Assert.Contains("keeps its capabilities, its level and its goal wherever it sits", said);
            await harness.SelectOptionAsync(deadline, $"{Dialog} select", alertsId.ToString());
            await Shot(harness, deadline, $"readiness-shaping-move-under-{profileName}");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Move it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|>Stations and sensors*|Billing*");

            // Back to the top level, where it goes last. Sent as a null, not left out.
            await harness.ClickAsync(deadline, "button[aria-label=\"Move under: Stations and sensors\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} select[aria-label=\"Move Stations and sensors under\"]");
            places = await harness.EvaluateOnAsync<string>(
                deadline, "reading the places", $"{Dialog} select",
                "(el) => [...el.options].map((o) => o.textContent).join('|')");
            Assert.Equal("No area (the top level)|Billing", places);
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Move it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|Billing*|Stations and sensors*");

            // Remove asks first; leaving it keeps it, removing it takes it out.
            await harness.ClickAsync(deadline, "button[aria-label=\"Remove: Stations and sensors\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} button:text-is(\"Remove it\")");
            await Shot(harness, deadline, $"readiness-shaping-remove-{profileName}");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Leave it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|Billing*|Stations and sensors*");
            await harness.ClickAsync(deadline, "button[aria-label=\"Remove: Stations and sensors\"]");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Remove it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts*|>Email alerts|Billing*");
            await Shot(harness, deadline, $"readiness-shaping-removed-{profileName}");

            // Nothing in all of that reloaded the page, and nothing scrolled it sideways.
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the marker", "() => window.__noReload === true"),
                "the page reloaded: a write must re-read the chart in place");
            var fits = await harness.EvaluateAsync<JsonElement>(
                deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
            Assert.True(
                fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
                $"the page scrolls sideways{(phone ? " on the phone" : "")}: {fits}");
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    private static Task WaitForRowsAsync(E2eHarness harness, Deadline deadline, string expected) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for the rows to read {expected}",
            $"(want) => ({RowsScript})() === want", expected);

    private static Task<string> ValueOfAsync(E2eHarness harness, Deadline deadline, string box) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {box}", box, "(el) => el.value");

    private static Task ScrollIntoViewAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"scrolling {selector} into view", selector, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");

    /// <summary>Replaces what the box holds with <paramref name="text"/>, firing the events a person's typing would.</summary>
    private static async Task ClickAndTypeAsync(E2eHarness harness, Deadline deadline, string box, string text)
    {
        await harness.ClickAsync(deadline, box);
        await harness.SelectAllAsync(deadline);
        await harness.InsertTextAsync(deadline, text);
    }

    /// <summary>
    /// A project with Alerts and Billing, Billing holding one capability written at level 3 under an ambition.
    /// Returns Alerts' id, for the Under select.
    /// </summary>
    private static async Task<long> FileProjectAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SHP", "Shaping"));
        var alerts = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Alerts"));
        var billing = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Billing"));

        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "ambition", "Bill partners", null, null, null, null));
        await PostAsync<object, JsonElement>(
            http, $"/api/issues/{ambition.Key}/capabilities",
            new { statement = "A partner is billed once a month", howToTell = "Count the invoices", areaId = billing.Id, level = 3 });

        return alerts.Id;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
