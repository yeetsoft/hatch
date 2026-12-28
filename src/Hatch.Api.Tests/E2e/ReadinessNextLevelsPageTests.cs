using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3957's acceptance, rendered: the Portfolio list says which areas hold drafts and how many, an area's own next
/// levels page reads them (keep one, edit one, drop one, raise the goal), offers the ask where there are none, and
/// says where a shaping stands, with Withdraw for a waiting one. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit, where every press must be at least 44px tall, in both themes.
///
/// <para>Each look is saved as a PNG beside the case's other artifacts, because a green assert is not a look.</para>
/// </summary>
public class ReadinessNextLevelsPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const double PhoneFloor = 44 - 0.5;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Page = ".hatch-next-levels";

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent,
          height: e.getBoundingClientRect().height,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDrafts_AreKeptEditedDroppedAndRaised_AtTheDesktopProfile() => RunAsync("NextLevelsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheDrafts_AreKeptEditedDroppedAndRaised_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("NextLevelsPhone", "phone", DeviceProfile.IPhone14Pro);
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
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var filed = await deadline.BoundAsync("filing a project with drafts and a shaping", () => FileProjectAsync(baseUrl));

            // The list: the area with drafts says how many and at which levels, one with none says nothing.
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?scope=NXT");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            if (phone) await harness.ClickAsync(deadline, "button.hatch-steer-row__more-press:has-text(\"about Billing\")");
            var link = "a[href$=\"/next-levels\"]:text-is(\"2 drafts at TRL 4, 1 at TRL 5\")";
            await harness.WaitForVisibleAsync(deadline, link);
            // Only Billing holds drafts, so only its row leads to a next levels page.
            Assert.Equal(1, await CountAsync(harness, deadline, "a[href$=\"/next-levels\"]"));
            if (phone) await AssertTallAsync(harness, deadline, ".hatch-steer-row__more-press", 1);
            await SaveThemesAsync(harness, deadline, $"next-levels-list-{profileName}");

            // The page: three cards by level, each with its statement and how to tell.
            await harness.ClickAsync(deadline, link);
            await harness.WaitForVisibleAsync(deadline, $"h1:has-text(\"Billing - next levels\")");
            await harness.WaitForVisibleAsync(deadline, $"a:text-is(\"Back to Billing\")");
            Assert.Equal(3, await CountAsync(harness, deadline, $"{Page} .hatch-next-levels__card"));
            await harness.WaitForVisibleAsync(deadline, $"{Card("Receipts")} .hatch-next-levels__statement:text-is(\"Receipts are sent\")");
            await harness.WaitForVisibleAsync(deadline, $"{Card("Receipts")} .hatch-next-levels__how:has-text(\"Look at Receipts\")");
            await harness.WaitForVisibleAsync(deadline, $"{Page}:has-text(\"Raising the goal over a kept draft is the yes\")");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label^=\"Raise the goal\"]"));
            if (phone) await AssertTallAsync(harness, deadline, $"{Page} .hatch-btn", 9);
            await SaveThemesAsync(harness, deadline, $"next-levels-drafts-{profileName}");

            // Keep writes nothing and marks the card; edit takes one over; drop removes one at once.
            await harness.ClickAsync(deadline, "button[aria-label=\"Keep: Receipts\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Card("Receipts")} .hatch-next-levels__decision:text-is(\"Kept\")");

            await harness.ClickAsync(deadline, "button[aria-label=\"Edit: Refunds\"]");
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"Statement: Refunds\"]", "Refunds are paid back");
            await harness.ClickAsync(deadline, "button[aria-label=\"Save: Refunds\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Card("Refunds")} .hatch-next-levels__decision:text-is(\"Edited\")");
            await harness.WaitForVisibleAsync(deadline, $"{Card("Refunds")} .hatch-next-levels__statement:text-is(\"Refunds are paid back\")");

            await harness.ClickAsync(deadline, "button[aria-label=\"Drop: Exports\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Page} .hatch-next-levels__card--dropped:has-text(\"Exports\")");

            // The foot counts what was decided and names the level the goal would rise to.
            await harness.WaitForVisibleAsync(deadline, $"{Page} .hatch-next-levels__foot p:text-is(\"2 kept at TRL 4, 1 dropped at TRL 5\")");
            await harness.WaitForVisibleAsync(deadline, $"{Page} .hatch-next-levels__foot:has-text(\"Raising the goal to TRL 4 says yes to what you kept.\")");
            if (phone) await AssertTallAsync(harness, deadline, $"{Page} .hatch-btn", 4);
            await ScrollIntoViewAsync(harness, deadline, $"{Page} .hatch-next-levels__foot");
            await SaveThemesAsync(harness, deadline, $"next-levels-decided-{profileName}");

            await harness.ClickAsync(deadline, "button[aria-label^=\"Raise the goal to TRL 4\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Page} .hatch-next-levels__foot p:text-is(\"The goal is now TRL 4.\")");
            Assert.Equal(4, await GoalAsync(baseUrl, filed.Billing));
            Assert.Equal(2, await RemainingAsync(baseUrl, filed.Billing, filed.Project));

            // An area with none: the ask, and how to get a level the goal covers drafted.
            await harness.GoToAsync(deadline, $"/readiness/products/{filed.Alerts}/next-levels?scope=NXT");
            await harness.WaitForVisibleAsync(deadline, $"{Page} :text-is(\"No session has drafted levels for Alerts.\")");
            await harness.WaitForVisibleAsync(deadline, $"{Page} :text-is(\"Shaping drafts above the goal. To have TRL 4 drafted, lower the goal first.\")");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Shape the next levels: Alerts\"]");
            if (phone) await AssertTallAsync(harness, deadline, $"{Page} .hatch-btn", 1);
            await SaveThemesAsync(harness, deadline, $"next-levels-ask-{profileName}");

            // One with a shaping in flight says its ticket; one waiting says its place, and withdraws.
            await harness.GoToAsync(deadline, $"/readiness/products/{filed.Pager}/next-levels?scope=NXT");
            await harness.WaitForVisibleAsync(deadline, $"{Page} a[href=\"/issues/NXT-1\"]");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Withdraw: Pager\"]"));

            await harness.GoToAsync(deadline, $"/readiness/products/{filed.Console}/next-levels?scope=NXT");
            await harness.WaitForVisibleAsync(deadline, $"{Page} :text-is(\"Waiting to be shaped, 1st in line\")");
            Assert.False(await harness.IsVisibleAsync(deadline, $"{Page} :text-is(\"Shape the next levels\")"));
            if (phone) await AssertTallAsync(harness, deadline, $"{Page} .hatch-btn", 1);
            await SaveThemesAsync(harness, deadline, $"next-levels-waiting-{profileName}");

            await harness.ClickAsync(deadline, "button[aria-label=\"Withdraw: Console\"]");
            await harness.WaitForHiddenAsync(deadline, "button[aria-label=\"Withdraw: Console\"]");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Shape the next levels: Console\"]");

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

    private static string Card(string capability) => $"{Page} .hatch-next-levels__card:has(.hatch-next-levels__name:text-is(\"{capability}\"))";

    /// <summary>The ids of the areas the case visits, and the project.</summary>
    private sealed record Filed(int Project, long Alerts, long Billing, long Pager, long Console);

    /// <summary>
    /// A project that files one shaping a day: Alerts at level 3 with a goal of 5 and nothing written at 4 or 5; Billing
    /// at 3 with a key's drafts, two at level 4 and one at 5; Pager, whose ask was filed; and Console, whose ask waits.
    /// </summary>
    private static async Task<Filed> FileProjectAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        // A shaping is asked for by a person at a browser, and this header is how the server tells one.
        http.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");

        var minted = await PostAsync<CreateRunnerRequest, JsonElement>(http, "/api/runners", new CreateRunnerRequest("Marsh"));
        using var asKey = new HttpClient { BaseAddress = new Uri(baseUrl) };
        asKey.DefaultRequestHeaders.Authorization = new("Bearer", minted.GetProperty("secret").GetString());

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NXT", "Next"));
        await PutAsync(http, $"/api/projects/{project.Id}/shaping", new ProjectShapingWriteRequest(1));

        Task<AreaDto> AreaAsync(string area) =>
            PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(area, null, null));

        var alerts = await AreaAsync("Alerts");
        var billing = await AreaAsync("Billing");
        var pager = await AreaAsync("Pager");
        var console = await AreaAsync("Console");

        foreach (var area in new[] { alerts.Id, billing.Id, pager.Id, console.Id })
        {
            var holds = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement = "A page reaches the on-call", howToTell = "Send one", areaId = area, level = 3 });
            await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                http, $"/api/capabilities/{holds.Id}/verdicts", new("holds", "the code", "abc1234"));
        }

        await PutAsync(http, $"/api/areas/{alerts.Id}/goal", new { level = 5 });

        foreach (var (capability, level) in new[] { ("Receipts", 4), ("Refunds", 4), ("Exports", 5) })
            await PostAsync<object, CapabilityDto>(
                asKey, $"/api/projects/{project.Id}/capabilities",
                new { name = capability, statement = $"{capability} are sent", howToTell = $"Look at {capability}", areaId = billing.Id, level });

        // The limit is one a day: the first ask is filed as NXT-1, and the second waits.
        await PostAsync<AreaShapeRequest, AreaShapeOutcomeDto[]>(http, $"/api/projects/{project.Id}/areas/shape", new([pager.Id]));
        await PostAsync<AreaShapeRequest, AreaShapeOutcomeDto[]>(http, $"/api/projects/{project.Id}/areas/shape", new([console.Id]));

        return new(project.Id, alerts.Id, billing.Id, pager.Id, console.Id);
    }

    /// <summary>The area's goal level, read as a person reads it, or 0 where it has none.</summary>
    private static async Task<int> GoalAsync(string baseUrl, long area)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var page = await http.GetFromJsonAsync<JsonElement>($"/api/readiness/areas/{area}", Web);
        var goal = page.GetProperty("area").GetProperty("goal");
        return goal.ValueKind == JsonValueKind.Object ? goal.GetProperty("level").GetInt32() : 0;
    }

    /// <summary>How many capabilities the area holds at level 4 or 5: the level 3 one holds, the dropped one is gone.</summary>
    private static async Task<int> RemainingAsync(string baseUrl, long area, int project)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var page = await http.GetFromJsonAsync<JsonElement>($"/api/readiness/areas/{area}", Web);
        return page.GetProperty("area").GetProperty("capabilities").EnumerateArray().Count(c => c.GetProperty("level").GetInt32() >= 4);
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

    private static async Task ClickAndTypeAsync(E2eHarness harness, Deadline deadline, string box, string text)
    {
        await harness.ClickAsync(deadline, box);
        await harness.SelectAllAsync(deadline);
        await harness.InsertTextAsync(deadline, text);
    }

    private async Task SaveThemesAsync(E2eHarness harness, Deadline deadline, string name)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme",
                "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }",
                theme);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the page to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{name}-{theme}")}");
        }
    }

    /// <summary>How many elements in the document match a plain CSS selector.</summary>
    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<int>(deadline, $"counting {selector}", "(s) => document.querySelectorAll(s).length", selector);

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
