using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4073's acceptance, rendered: a person asks for areas' next levels from the Readiness page, is refused with the
/// ticks kept, then sees one ticket filed and one ask wait, withdraws the waiting one, asks again from the area's
/// detail, and is refused a Withdraw that came too late. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit, where every press must be at least 44px tall.
///
/// <para>Each look is saved as a PNG beside the case's other artifacts, because a green assert is not a look.</para>
/// </summary>
public class ReadinessShapeNextLevelsPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const double PhoneFloor = 44 - 0.5;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Title = ".hatch-readiness-row__title";
    private const string HeadPress = ".hatch-readiness-shape-press";
    private const string Dialog = "[role=\"dialog\"]";
    private const string Ask = "[role=\"dialog\"] .hatch-modal__foot button:has-text(\"Shape the next levels\")";
    private const string Done = "[role=\"dialog\"] .hatch-modal__foot button:text-is(\"Done\")";
    private const string Preview = ".hatch-readiness-shape-next__preview";
    private const string Part = ".hatch-readiness-next";

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent,
          height: e.getBoundingClientRect().height,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheNextLevels_AreAskedForRefusedAndWithdrawn_AtTheDesktopProfile() => RunAsync("ShapeNextLevelsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheNextLevels_AreAskedForRefusedAndWithdrawn_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ShapeNextLevelsPhone", "phone", DeviceProfile.IPhone14Pro);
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
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            // A playbook is changed by a person at a browser, and this header is how the server tells one.
            http.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");
            var project = await deadline.BoundAsync("filing a project with areas to ask for", () => FileProjectAsync(http));
            var row = await deadline.BoundAsync("taking the shaping playbook row away", () => RemoveShapingRowsAsync(http));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await harness.WaitForVisibleAsync(deadline, HeadPress);
            if (phone) await AssertTallAsync(harness, deadline, HeadPress, 1);

            // From the heading: nothing ticked, so no line and the press is off.
            await harness.ClickAsync(deadline, HeadPress);
            await harness.WaitForVisibleAsync(deadline, Dialog);
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Dialog} input:checked"));
            Assert.False(await harness.IsVisibleAsync(deadline, Preview));
            Assert.True(await DisabledAsync(harness, deadline, Ask));

            // What may not be asked for is shown, off, with why.
            await harness.WaitForVisibleAsync(deadline, $"{AreaLabel("Platform")}:has-text(\"a heading, no level of its own\")");
            await harness.WaitForVisibleAsync(deadline, $"{AreaLabel("Summit")}:has-text(\"already at TRL 9\")");
            Assert.True(await DisabledAsync(harness, deadline, $"{AreaLabel("Platform")} input"));
            Assert.True(await DisabledAsync(harness, deadline, $"{AreaLabel("Summit")} input"));
            await harness.WaitForVisibleAsync(deadline, $"{AreaLabel("Alerts")}:has-text(\"drafts start above TRL 6\")");
            await harness.WaitForVisibleAsync(
                deadline, $"{AreaLabel("Alerts")}:has-text(\"To have TRL 4 drafted, lower the goal first.\")");

            // Ticked by the keyboard, and by a press.
            await harness.EvaluateOnAsync<bool>(deadline, "focusing a box", $"{AreaLabel("Alerts")} input", "(el) => { el.focus(); return true; }");
            await harness.PressKeyAsync(deadline, "Space");
            await harness.ClickAsync(deadline, AreaLabel("Billing"));
            await harness.WaitForVisibleAsync(
                deadline, $"{Preview}:text-is(\"Files 1 shaping ticket now. 1 waits, since this project files 1 a day.\")");
            if (phone) await AssertTallAsync(harness, deadline, $"{Dialog} .hatch-readiness-shape-next__area, {Dialog} .hatch-modal__foot .hatch-btn, {Dialog} .hatch-modal__close", 8);

            // Refused whole: the server's sentence by the press, and what was ticked stays.
            await harness.ClickAsync(deadline, Ask);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} .hatch-modal__foot [role=\"alert\"]:has-text(\"no shaping playbook row\")");
            Assert.Equal(2, await CountAsync(harness, deadline, $"{Dialog} input:checked"));
            await Shot(harness, deadline, $"shape-next-refused-{profileName}");

            await deadline.BoundAsync("putting the shaping playbook row back", () => PostAsync<object, JsonElement>(http, "/api/playbooks", row));

            // One filed and one waiting, with a link to the ticket, and the dialog stays up over the re-read page.
            await harness.ClickAsync(deadline, Ask);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} a[href=\"/issues/NXT-1\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} section:has(h4:text-is(\"Waiting\")) li:text-is(\"Billing\")");
            Assert.Equal("Done", await FocusedAsync(harness, deadline));
            if (phone) await AssertTallAsync(harness, deadline, $"{Dialog} .hatch-readiness-shape-next__key, {Dialog} .hatch-modal__foot .hatch-btn", 2);
            await Shot(harness, deadline, $"shape-next-result-{profileName}");
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            // The open detail says where each stands, and offers no press.
            await harness.ClickAsync(deadline, $"{Title}:text-is(\"Alerts\")");
            await harness.WaitForVisibleAsync(deadline, $"{Part} p:has-text(\"NXT-1 is shaping it\")");
            await harness.WaitForVisibleAsync(deadline, $"{Part} a[href=\"/issues/NXT-1\"]");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Shape the next levels: Alerts\"]"));
            if (phone) await AssertTallAsync(harness, deadline, $"{Part} a", 1);
            await harness.ClickAsync(deadline, $"{Title}:text-is(\"Alerts\")");

            await harness.ClickAsync(deadline, $"{Title}:text-is(\"Billing\")");
            await harness.WaitForVisibleAsync(deadline, $"{Part} p:has-text(\"Waiting to be shaped, 1st in line\")");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Shape the next levels: Billing\"]"));
            if (phone) await AssertTallAsync(harness, deadline, $"{Part} .hatch-btn", 1);
            await ScrollIntoViewAsync(harness, deadline, Part);
            await Shot(harness, deadline, $"shape-next-waiting-{profileName}");

            // The dialog says the same of both.
            await harness.ClickAsync(deadline, HeadPress);
            await harness.WaitForVisibleAsync(deadline, $"{AreaLabel("Alerts")}:has-text(\"NXT-1 is shaping it\")");
            await harness.WaitForVisibleAsync(deadline, $"{AreaLabel("Billing")}:has-text(\"waiting, 1st in line\")");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            // Withdraw, by the keyboard: the press is offered in its place and holds the focus.
            await harness.EvaluateOnAsync<bool>(deadline, "focusing Withdraw", "button[aria-label=\"Withdraw: Billing\"]", "(el) => { el.focus(); return true; }");
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Shape the next levels: Billing\"]");
            Assert.Equal("Shape the next levels: Billing", await FocusedAsync(harness, deadline));
            if (phone) await AssertTallAsync(harness, deadline, $"{Part} .hatch-btn", 1);

            // From the detail, that area is ticked and no other.
            await harness.ClickAsync(deadline, "button[aria-label=\"Shape the next levels: Billing\"]");
            await harness.WaitForVisibleAsync(deadline, $"{AreaLabel("Billing")} input:checked");
            Assert.Equal(1, await CountAsync(harness, deadline, $"{Dialog} input:checked"));
            await harness.WaitForVisibleAsync(
                deadline, $"{Preview}:text-is(\"Files no shaping ticket now. 1 waits, since this project files 1 a day.\")");
            await harness.ClickAsync(deadline, Ask);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} section:has(h4:text-is(\"Waiting\")) li:text-is(\"Billing\")");
            await harness.ClickAsync(deadline, Done);
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Withdraw: Billing\"]");

            // The ask is filed behind the page's back, so this Withdraw comes too late: the sentence shows beside it.
            await deadline.BoundAsync("filing the waiting ask", () => FileWaitingAsync(http, project.ProjectId, project.ConsoleId));
            await harness.ClickAsync(deadline, "button[aria-label=\"Withdraw: Billing\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Part} [role=\"alert\"]:has-text(\"is already filed for Billing\")");
            await ScrollIntoViewAsync(harness, deadline, Part);
            await Shot(harness, deadline, $"shape-next-withdraw-refused-{profileName}");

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

    private static string AreaLabel(string area) =>
        $"{Dialog} label.hatch-readiness-shape-next__area:has(.hatch-readiness-shape-next__text > span:text-is(\"{area}\"))";

    /// <summary>
    /// A project that files one shaping a day: Alerts at level 3 with a goal of 6, Billing, Platform, a heading over
    /// Console, and Summit at 9.
    /// </summary>
    private static async Task<(int ProjectId, long ConsoleId)> FileProjectAsync(HttpClient http)
    {
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NXT", "Next"));
        await PutAsync(http, $"/api/projects/{project.Id}/shaping", new ProjectShapingWriteRequest(1));

        Task<AreaDto> AreaAsync(string area, long? parent = null) =>
            PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(area, null, parent));

        var alerts = await AreaAsync("Alerts");
        await AreaAsync("Billing");
        var platform = await AreaAsync("Platform");
        var console = await AreaAsync("Console", platform.Id);
        var summit = await AreaAsync("Summit");

        foreach (var (area, level) in new[] { (alerts.Id, 3), (summit.Id, 9) })
        {
            var capability = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement = "A page reaches the on-call", howToTell = "Send one", areaId = area, level });
            await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                http, $"/api/capabilities/{capability.Id}/verdicts", new("holds", "the code", "abc1234"));
        }

        await PutAsync(http, $"/api/areas/{alerts.Id}/goal", new { level = 6 });

        return (project.Id, console.Id);
    }

    /// <summary>Removes every playbook row that would run a shaping, and returns the body that puts one back.</summary>
    private static async Task<object> RemoveShapingRowsAsync(HttpClient http)
    {
        var rows = (await http.GetFromJsonAsync<List<PlaybookDto>>("/api/playbooks", Web))!
            .Where(p => p.Types.Count == 0 || p.Types.Contains("shaping"))
            .ToList();
        var shaping = rows.First(p => p.Types.Contains("shaping"));

        foreach (var row in rows)
        {
            using var response = await http.DeleteAsync($"/api/playbooks/{row.Id}");
            Assert.True(response.IsSuccessStatusCode, $"DELETE a playbook answered {(int)response.StatusCode}");
        }

        return new { shaping.FromStatusId, shaping.ToStatusId, types = new[] { "shaping" }, prompt = "Say what comes next.", model = "sonnet", effort = "medium" };
    }

    /// <summary>Raises the limit and asks for one more area, which files the oldest waiting ask first.</summary>
    private static async Task<AreaShapeOutcomeDto[]> FileWaitingAsync(HttpClient http, int projectId, long otherAreaId)
    {
        await PutAsync(http, $"/api/projects/{projectId}/shaping", new ProjectShapingWriteRequest(5));
        return await PostAsync<AreaShapeRequest, AreaShapeOutcomeDto[]>(http, $"/api/projects/{projectId}/areas/shape", new([otherAreaId]));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private static async Task PutAsync<TRequest>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PutAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PUT {path} answered {(int)response.StatusCode}: {text}");
    }

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    private static Task<bool> DisabledAsync(E2eHarness harness, Deadline deadline, string control) =>
        harness.EvaluateOnAsync<bool>(deadline, $"reading {control}", control, "(el) => el.disabled");

    /// <summary>How many elements in the document match a plain CSS selector.</summary>
    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<int>(deadline, $"counting {selector}", "(s) => document.querySelectorAll(s).length", selector);

    private static Task<string> FocusedAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string>(
            deadline, "reading the focus",
            "() => document.activeElement?.getAttribute('aria-label') ?? document.activeElement?.textContent ?? ''");

    private static Task ScrollIntoViewAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"scrolling {selector} into view", selector, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");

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
}
