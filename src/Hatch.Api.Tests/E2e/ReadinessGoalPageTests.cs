using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3687's acceptance, rendered: a person sets, changes and clears an area's
/// goal from the Readiness page itself, and sees the gap on the row and in the
/// open area. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit, each in the light and the dark theme
/// (<c>data-theme</c>, as AmbitionByStagePageTests sets it).
///
/// <para>One project, one area with four capabilities: the two at the bottom
/// hold, so it stands at TRL 2. A goal two levels up is set from the page, with a
/// date, and the row's hatch and mark appear with no reload (a marker set on
/// <c>window</c> must survive). A <c>holds</c> verdict on each of the two above
/// meets the goal; a later <c>does_not_hold</c> undoes it; a past date warns, and
/// the lead counts it. Every look is saved as a PNG beside the case's other
/// artifacts, because a green assert is not a look.</para>
/// </summary>
public class ReadinessGoalPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The floor a control may not fall under on a phone, less the sub-pixel a layout rounds by.</summary>
    private const double PhoneFloor = 44 - 0.5;

    private const string Area = "Partner API";
    private const string Form = ".hatch-readiness-cap-form";
    private const string GoalCell = ".hatch-trl-bar__cell--goal";
    private const string GapCells = ".hatch-trl-bar__cell--gap";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent,
          height: e.getBoundingClientRect().height,
        }))
        """;

    /// <summary>How many elements match, found by the page's own selector engine.</summary>
    private const string CountScript = "(selector) => document.querySelectorAll(selector).length";

    /// <summary>Sets a date box as a person's pick would: the native setter, then the event React listens for.</summary>
    private const string SetDateScript = """
        (el, value) => {
          Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(el, value);
          el.dispatchEvent(new Event('input', { bubbles: true }));
          return true;
        }
        """;

    /// <summary>The goal cell's mark, as the page draws it.</summary>
    private const string MarkScript = """
        () => {
          const cell = document.querySelector('.hatch-trl-bar__cell--goal');
          const mark = getComputedStyle(cell, '::after');
          return { width: mark.width, height: mark.height, colour: mark.backgroundColor, right: mark.right };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheGoal_IsSetMetUndoneLateAndCleared_AtTheDesktopProfile() => RunAsync("ReadinessGoalDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheGoal_IsSetMetUndoneLateAndCleared_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessGoalPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync("filing a project with an area", () => FileAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.WaitForVisibleAsync(deadline, RowTitle(Area));

            // Set once: a reload of the page, as against a re-read of the chart, would lose it.
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = true; return true; }");

            // No goal: no hatch, no mark, no line, and the lead counts none.
            Assert.Equal(0, await CountAsync(harness, deadline, GapCells));
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-readiness-goalline"));
            Assert.DoesNotContain("goal", await TextAsync(harness, deadline, ".hatch-readiness-lead"));
            var barBefore = await BarHeightAsync(harness, deadline, Area);

            await harness.ClickAsync(deadline, RowTitle(Area));
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal");
            Assert.Equal("No goal is set. Partner API stands at TRL 2.", await TextAsync(harness, deadline, ".hatch-readiness-goal__none"));

            // Set a goal two levels up, with a day. The level opens on the one above the area's.
            var by = DateTime.UtcNow.Date.AddDays(30);
            await harness.ClickAsync(deadline, $"button[aria-label=\"Set a goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Form} select[aria-label=\"Level: goal of {Area}\"]");
            Assert.Equal("3", await ValueOfAsync(harness, deadline, $"select[aria-label=\"Level: goal of {Area}\"]"));
            Assert.Equal(
                "3|4|5|6|7|8|9",
                await harness.EvaluateOnAsync<string>(
                    deadline, "reading the levels offered", $"select[aria-label=\"Level: goal of {Area}\"]",
                    "(el) => [...el.options].map((o) => o.value).join('|')"));
            await harness.SelectOptionAsync(deadline, $"select[aria-label=\"Level: goal of {Area}\"]", "4");
            await SetDateAsync(harness, deadline, by);
            if (phone)
            {
                await AssertTallAsync(harness, deadline, $"{Form} .hatch-btn, {Form} input, {Form} select", 4);
                var dateHeight = await harness.EvaluateOnAsync<double>(
                    deadline, "measuring the date field", $"input[aria-label=\"Goal date, optional: {Area}\"]", "(el) => el.getBoundingClientRect().height");
                output.WriteLine($"the date field is {dateHeight:0.#}px tall");
            }
            await ScrollIntoViewAsync(harness, deadline, Form);
            await Shot(harness, deadline, $"readiness-goal-form-{profileName}");
            await harness.ClickAsync(deadline, $"button[aria-label=\"Save the goal: {Area}\"]");

            // The row hatches the gap and marks the goal with no reload.
            await harness.WaitForVisibleAsync(deadline, GoalCell);
            await WaitForCountAsync(harness, deadline, GapCells, 2);
            Assert.Equal($"Goal · {by.ToString("d MMM", CultureInfo.InvariantCulture)}", await TextAsync(harness, deadline, ".hatch-readiness-goalline__label"));
            Assert.Equal("true", await harness.EvaluateOnAsync<string>(deadline, "reading aria-hidden", ".hatch-readiness-goalline", "(el) => el.getAttribute('aria-hidden')"));
            Assert.Contains("goal 4 by", await harness.EvaluateOnAsync<string>(deadline, "reading the bar's label", ".hatch-readiness-row .hatch-trl-bar", "(el) => el.getAttribute('aria-label')"));
            Assert.Contains("1 goal", await TextAsync(harness, deadline, ".hatch-readiness-lead"));
            Assert.DoesNotContain("past its date", await TextAsync(harness, deadline, ".hatch-readiness-lead"));
            await WaitForTextAsync(harness, deadline, ".hatch-readiness-goal__gap", "The gap: 2 capabilities between TRL 2 and 4 that do not hold yet.");
            Assert.Equal(2, await CountAsync(harness, deadline, ".hatch-readiness-goal__gap-item"));
            await WaitForHistoryAsync(harness, deadline, "Goal set to TRL 4 by");

            // Only a row with a goal grows, by the line over its dots; on a phone that line is gone and the bar is as tall as it was.
            var barAfter = await BarHeightAsync(harness, deadline, Area);
            if (phone) Assert.Equal(barBefore, barAfter, 0.5);
            else Assert.True(barAfter >= barBefore + 15, $"the bar did not grow for its goal line: {barBefore} then {barAfter}");

            // The label stands clear of the dots.
            if (!phone)
            {
                var clear = await harness.EvaluateAsync<bool>(
                    deadline, "checking the label against the dots", """
                    () => {
                      const label = document.querySelector('.hatch-readiness-goalline__label').getBoundingClientRect();
                      return [...document.querySelectorAll('.hatch-readiness-dot')].every((d) => d.getBoundingClientRect().top >= label.bottom - 0.5);
                    }
                    """);
                Assert.True(clear, "the goal label overlaps a dot");
            }

            // The mark, and the hatch, as the page draws them.
            var hatch = await harness.EvaluateOnAsync<string>(deadline, "reading the hatch", GapCells, "(el) => getComputedStyle(el).backgroundImage");
            Assert.Contains("repeating-linear-gradient", hatch);
            var mark = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the mark", MarkScript);
            Assert.Equal("2px", mark.GetProperty("width").GetString());
            Assert.Equal(phone ? "6px" : "22px", mark.GetProperty("height").GetString());
            // The line over the dots is for a desk: a phone hides it and keeps the mark.
            Assert.Equal(
                phone ? "none" : "grid",
                await harness.EvaluateOnAsync<string>(deadline, "reading the label's display", ".hatch-readiness-goalline", "(el) => getComputedStyle(el).display"));

            await ShootBothThemesAsync(harness, deadline, $"readiness-goal-unmet-{profileName}");
            await AssertFitsAsync(harness, deadline, phone);

            // Change opens filled, and Escape closes it, writing nothing.
            await harness.ClickAsync(deadline, $"button[aria-label=\"Change the goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, Form);
            Assert.Equal("4", await ValueOfAsync(harness, deadline, $"select[aria-label=\"Level: goal of {Area}\"]"));
            Assert.Equal(by.ToString("yyyy-MM-dd"), await ValueOfAsync(harness, deadline, $"input[aria-label=\"Goal date, optional: {Area}\"]"));
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Form);

            // A refusal shows under the form and keeps what was typed: the area reaches TRL 3 behind the page's back, so
            // the page still offers 3, which the server now refuses.
            await harness.ClickAsync(deadline, $"button[aria-label=\"Change the goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, Form);
            await VerdictAsync(baseUrl, seeded.RateLimits, "holds");
            await harness.SelectOptionAsync(deadline, $"select[aria-label=\"Level: goal of {Area}\"]", "3");
            await harness.ClickAsync(deadline, $"button[aria-label=\"Save the goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Form} [role=\"alert\"]");
            Assert.Equal("3", await ValueOfAsync(harness, deadline, $"select[aria-label=\"Level: goal of {Area}\"]"));
            await ScrollIntoViewAsync(harness, deadline, $"{Form} [role=\"alert\"]");
            await Shot(harness, deadline, $"readiness-goal-refusal-{profileName}");
            await harness.ClickAsync(deadline, $"button[aria-label=\"Cancel the goal: {Area}\"]");

            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the marker", "() => window.__noReload === true"),
                "the page reloaded: a write must re-read the chart in place");

            // A holds verdict on the last capability meets the goal.
            await VerdictAsync(baseUrl, seeded.TwoPartners, "holds");
            await OpenAreaAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__met");
            Assert.Equal(0, await CountAsync(harness, deadline, GapCells));
            Assert.Equal(1, await CountAsync(harness, deadline, ".hatch-trl-bar__cell--goal-met"));
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-readiness-goal__gap"));
            Assert.True(await harness.IsVisibleAsync(deadline, $"button[aria-label=\"Set the next goal: {Area}\"]"));
            Assert.True(await harness.IsVisibleAsync(deadline, $"button[aria-label=\"Clear the goal: {Area}\"]"));
            Assert.Contains("met", await harness.EvaluateOnAsync<string>(deadline, "reading the bar's label", ".hatch-readiness-row .hatch-trl-bar", "(el) => el.getAttribute('aria-label')"));
            await ShootBothThemesAsync(harness, deadline, $"readiness-goal-met-{profileName}");

            // A later does_not_hold undoes it.
            await VerdictAsync(baseUrl, seeded.TwoPartners, "does_not_hold");
            await OpenAreaAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__gap");
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-readiness-goal__met"));
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-trl-bar__cell--goal-met"));
            await WaitForCountAsync(harness, deadline, GapCells, 1);

            // A date that has gone by warns on the row and in the part, and the lead counts it.
            await harness.ClickAsync(deadline, $"button[aria-label=\"Change the goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, Form);
            await SetDateAsync(harness, deadline, DateTime.UtcNow.Date.AddDays(-3));
            await harness.ClickAsync(deadline, $"button[aria-label=\"Save the goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__past");
            await harness.WaitForVisibleAsync(deadline, ".hatch-trl-bar__cell--goal-past");
            if (!phone) await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goalline__label--past");
            else Assert.Equal(1, await CountAsync(harness, deadline, ".hatch-readiness-goalline__label--past"));
            Assert.Equal("1 past its date", await TextAsync(harness, deadline, ".hatch-readiness-lead__warn"));
            Assert.Contains("past its date", await harness.EvaluateOnAsync<string>(deadline, "reading the bar's label", ".hatch-readiness-row .hatch-trl-bar", "(el) => el.getAttribute('aria-label')"));
            var warn = await harness.EvaluateOnAsync<string>(deadline, "reading the warning ink", ".hatch-readiness-lead__warn", "(el) => getComputedStyle(el).color");
            var ink = await harness.EvaluateOnAsync<string>(deadline, "reading the lead's ink", ".hatch-readiness-lead strong", "(el) => getComputedStyle(el).color");
            Assert.NotEqual(ink, warn);
            await WaitForHistoryAsync(harness, deadline, "Goal TRL 4 moved to");
            await ShootBothThemesAsync(harness, deadline, $"readiness-goal-past-{profileName}");

            // Clear does not ask, and History keeps it.
            await harness.ClickAsync(deadline, $"button[aria-label=\"Clear the goal: {Area}\"]");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__none");
            Assert.Equal(0, await CountAsync(harness, deadline, GoalCell));
            Assert.Equal(0, await CountAsync(harness, deadline, GapCells));
            Assert.DoesNotContain("goal", await TextAsync(harness, deadline, ".hatch-readiness-lead"));
            await WaitForHistoryAsync(harness, deadline, "Goal TRL 4 cleared.");
            await AssertFitsAsync(harness, deadline, phone);
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    private static string RowTitle(string name) => $".hatch-readiness-row__title:text-is(\"{name}\")";

    /// <summary>Reads the page again, as a visit would, and opens the area.</summary>
    private static async Task OpenAreaAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.GoToAsync(deadline, "/readiness?view=report");
        await harness.WaitForVisibleAsync(deadline, RowTitle(Area));
        await harness.ClickAsync(deadline, RowTitle(Area));
        await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal");
    }

    private static async Task SetDateAsync(E2eHarness harness, Deadline deadline, DateTime day) =>
        await harness.EvaluateOnAsync<bool>(
            deadline, "setting the date", $"input[aria-label=\"Goal date, optional: {Area}\"]", SetDateScript, day.ToString("yyyy-MM-dd"));

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<int>(deadline, $"counting {selector}", CountScript, selector);

    private static Task WaitForCountAsync(E2eHarness harness, Deadline deadline, string selector, int want) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {want} of {selector}", "([selector, want]) => document.querySelectorAll(selector).length === want", new object[] { selector, want });

    private static Task WaitForTextAsync(E2eHarness harness, Deadline deadline, string selector, string text) =>
        harness.WaitForVisibleAsync(deadline, $"{selector}:text-is(\"{text}\")");

    private static Task WaitForHistoryAsync(E2eHarness harness, Deadline deadline, string line) =>
        harness.WaitForVisibleAsync(deadline, $".hatch-readiness-detail__events li:has-text(\"{line}\")");

    private static Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.textContent.trim()");

    private static Task<string> ValueOfAsync(E2eHarness harness, Deadline deadline, string box) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {box}", box, "(el) => el.value");

    private static async Task<double> BarHeightAsync(E2eHarness harness, Deadline deadline, string area) =>
        await harness.EvaluateOnAsync<double>(
            deadline, $"measuring {area}'s bar", RowTitle(area),
            "(el) => el.closest('.hatch-readiness-row__line').querySelector('.hatch-readiness-row__bar').getBoundingClientRect().height");

    private static Task ScrollIntoViewAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"scrolling {selector} into view", selector, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    /// <summary>The page as it stands, saved in the dark theme and then the light one, as AmbitionByStagePageTests does.</summary>
    private async Task ShootBothThemesAsync(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", """
                (theme) => {
                  document.documentElement.setAttribute('data-theme', theme);
                  document.activeElement?.blur();
                  return true;
                }
                """, theme);
            // The row's bar, with its hatch and mark, and then the part under it: a phone cannot hold both.
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-row--open .hatch-readiness-row__bar");
            await Shot(harness, deadline, $"{label}-{theme}-row");
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-goal");
            await Shot(harness, deadline, $"{label}-{theme}-part");
        }
    }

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

    private static async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, bool phone)
    {
        var fits = await harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
        Assert.True(
            fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
            $"the page scrolls sideways{(phone ? " on the phone" : "")}: {fits}");
    }

    private static async Task VerdictAsync(string baseUrl, long capabilityId, string verdict)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/capabilities/{capabilityId}/verdicts", new(verdict, "the code", "abc1234"));
    }

    /// <summary>
    /// A project with one area and four capabilities: levels 1 and 2 hold, 3 and 4 are unchecked, so the area stands at
    /// TRL 2. Returns the ids of the two that do not hold yet.
    /// </summary>
    private static async Task<(long RateLimits, long TwoPartners)> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("GOL", "Goals"));
        var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(Area));

        async Task<long> AddAsync(string statement, int level, string? verdict)
        {
            var cap = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement, howToTell = "Look at it", areaId = area.Id, level });
            if (verdict is not null)
            {
                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/capabilities/{cap.Id}/verdicts", new(verdict, "the code", "abc1234"));
            }

            return cap.Id;
        }

        await AddAsync("A key is issued", 1, "holds");
        await AddAsync("A reading is served", 2, "holds");
        var rateLimits = await AddAsync("Rate limits per partner", 3, null);
        var twoPartners = await AddAsync("Two partners live for a month", 4, null);

        return (rateLimits, twoPartners);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
