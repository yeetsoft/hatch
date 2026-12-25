using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3654's and HA-3655's acceptance, rendered: a person adds, renames, moves
/// and removes a project's areas, and writes capabilities into them, from the
/// Readiness page itself, with no API call. Run at the desktop viewport in
/// Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, where every press
/// must be at least 44px tall.
///
/// <para>One project with two areas, filed over plain HTTP the way any caller
/// files it with the wall off. Every write is made from the page and read back
/// from the page with no reload: a marker set on <c>window</c> must survive it.
/// Each look is saved as a PNG beside the case's other artifacts, because a
/// green assert is not a look.</para>
/// </summary>
public class ReadinessShapingPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The capability cases' own budget: they make more writes than the area cases, and open a second page.</summary>
    private const int CapabilityBudgetSeconds = 180;

    private const int CapabilityTimeoutMs = (CapabilityBudgetSeconds + 10) * 1000;

    /// <summary>Every press and field a capability is written with.</summary>
    private const string CapabilityControls =
        ".hatch-readiness-cap-press, .hatch-readiness-cap-form .hatch-btn, .hatch-readiness-cap-form input, "
        + ".hatch-readiness-cap-form select, .hatch-readiness-cap-remove .hatch-btn";

    /// <summary>The level a row reads, by the area's name.</summary>
    private const string LevelScript = """
        (name) => [...document.querySelectorAll('.hatch-readiness-row')]
          .find((r) => r.querySelector('.hatch-readiness-row__title').childNodes[0].textContent === name)
          ?.querySelector('.hatch-readiness-row__number')?.textContent ?? ''
        """;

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

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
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

    [SkippableFact(Timeout = CapabilityTimeoutMs)]
    public Task TheCapabilities_AreWrittenIntoAnArea_AtTheDesktopProfile() =>
        RunCapabilitiesAsync("ReadinessShapingCapabilitiesDesktop", "desktop", null);

    [SkippableFact(Timeout = CapabilityTimeoutMs)]
    public Task TheCapabilities_AreWrittenIntoAnArea_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunCapabilitiesAsync("ReadinessShapingCapabilitiesPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunCapabilitiesAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CapabilityBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (ambitionKey, unplacedId) = await deadline.BoundAsync(
                "filing a project with a capability that holds and one in no area", () => FileCapabilitiesAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await WaitForRowsAsync(harness, deadline, "Alerts|Billing");
            await WaitForLevelAsync(harness, deadline, "Billing", "3");
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = true; return true; }");

            // A new area, moved above Billing so that an open detail sits under it when its dialog is drawn.
            await harness.ClickAsync(deadline, HeaderAdd);
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} {NewName}");
            await ClickAndTypeAsync(harness, deadline, $"{Dialog} {NewName}", "Stations");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Add the area\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts|Billing|Stations");
            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Stations\")");
            await harness.ClickAsync(deadline, "button[aria-label=\"Move up: Stations\"]");
            await WaitForRowsAsync(harness, deadline, "Alerts|Stations*|Billing");
            await WaitForTextAsync(harness, deadline, "Nothing is written yet. Add a capability at the level it proves.");

            // Add at level 4: nothing is chosen until it is, and then the level says what it means.
            await harness.ClickAsync(deadline, "button[aria-label=\"Add a capability: Stations\"]");
            Assert.Equal("", await ValueOfAsync(harness, deadline, "select[aria-label=\"Level: Stations\"]"));
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"Statement: Stations\"]", "A station reports its battery");
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"How to tell: Stations\"]", "Read a station's record");
            Assert.True(await DisabledAsync(harness, deadline, "button[aria-label=\"Add the capability: Stations\"]"));
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: Stations\"]", "4");
            var means = await harness.EvaluateOnAsync<string>(
                deadline, "reading what the level means", ".hatch-readiness-means", "(el) => el.textContent");
            Assert.StartsWith("TRL 4, Prototype.", means);
            Assert.Contains("What proves it:", means);
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"Name, optional: Stations\"]", "Battery");
            if (phone) await AssertTallAsync(harness, deadline, CapabilityControls, 6);
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-cap-form");
            await Shot(harness, deadline, $"readiness-capability-add-{profileName}");
            await harness.ClickAsync(deadline, "button[aria-label=\"Add the capability: Stations\"]");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Edit: Battery\"]");
            await WaitForLevelAsync(harness, deadline, "Stations", "3");
            await WaitForHistoryAsync(harness, deadline, "Battery added.");

            // Escape closes a form without writing, and the press that opened it has focus again.
            await harness.ClickAsync(deadline, "button[aria-label=\"Add a capability: Stations\"]");
            await harness.WaitForVisibleAsync(deadline, "select[aria-label=\"Level: Stations\"]");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, "select[aria-label=\"Level: Stations\"]");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for focus to come back",
                "() => document.activeElement?.getAttribute('aria-label') === 'Add a capability: Stations'");

            await AddHereAsync(harness, deadline, "Stations", "Signal", "A station reports its signal", "5");
            await WaitForLevelAsync(harness, deadline, "Stations", "3");

            // Edit: the form opens filled, and Save writes it.
            await harness.ClickAsync(deadline, "button[aria-label=\"Edit: Signal\"]");
            Assert.Equal("Signal", await ValueOfAsync(harness, deadline, "input[aria-label=\"Name, optional: Signal\"]"));
            Assert.Equal("5", await ValueOfAsync(harness, deadline, "select[aria-label=\"Level: Signal\"]"));
            if (phone) await AssertTallAsync(harness, deadline, CapabilityControls, 8);
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-cap-form");
            await Shot(harness, deadline, $"readiness-capability-edit-{profileName}");
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"Name, optional: Signal\"]", "Signal strength");
            await harness.ClickAsync(deadline, "button[aria-label=\"Save: Signal\"]");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Edit: Signal strength\"]");

            // Move one to 6: the level is now one under the lowest that does not hold.
            await harness.ClickAsync(deadline, "button[aria-label=\"Move to level: Battery\"]");
            Assert.True(await DisabledAsync(harness, deadline, "button[aria-label=\"Move: Battery\"]"));
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: Battery\"]", "6");
            if (phone) await AssertTallAsync(harness, deadline, CapabilityControls, 4);
            await harness.ClickAsync(deadline, "button[aria-label=\"Move: Battery\"]");
            await WaitForLevelAsync(harness, deadline, "Stations", "4");
            await WaitForHistoryAsync(harness, deadline, "Battery moved to level 6.");

            // Take one out, then remove the other, which is asked about first.
            await harness.ClickAsync(deadline, "button[aria-label=\"Edit: Battery\"]");
            await harness.ClickAsync(deadline, "button[aria-label=\"Take out of the area: Battery\"]");
            await harness.WaitForHiddenAsync(deadline, "button[aria-label=\"Edit: Battery\"]");
            await WaitForHistoryAsync(harness, deadline, "taken out of this area.");

            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Billing\")");
            await harness.ClickAsync(deadline, "button[aria-label=\"Edit: Signal strength\"]");
            await harness.ClickAsync(deadline, "button[aria-label=\"Remove: Signal strength\"]");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} p:text-is(\"No epic serves this capability.\")");
            if (phone) await AssertTallAsync(harness, deadline, ".hatch-readiness-cap-remove .hatch-btn", 2);
            await Shot(harness, deadline, $"readiness-capability-remove-{profileName}");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Remove it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForTextAsync(harness, deadline, "Nothing is written yet. Add a capability at the level it proves.");
            await WaitForLevelAsync(harness, deadline, "Stations", "0");

            // Empty again, so the area itself may go.
            await harness.ClickAsync(deadline, "button[aria-label=\"Remove: Stations\"]");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Remove it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForRowsAsync(harness, deadline, "Alerts|Billing*");

            // Billing, which holds at 3: one that does not hold at 2 takes its number down, and moving it up gives it back.
            await AddHereAsync(harness, deadline, "Billing", "Invoices", "Every invoice is sent", "2");
            await WaitForLevelAsync(harness, deadline, "Billing", "1");
            await harness.ClickAsync(deadline, "button[aria-label=\"Move to level: Invoices\"]");
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: Invoices\"]", "6");
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-cap-form");
            await Shot(harness, deadline, $"readiness-capability-move-{profileName}");
            await harness.ClickAsync(deadline, "button[aria-label=\"Move: Invoices\"]");
            await WaitForLevelAsync(harness, deadline, "Billing", "5");
            await WaitForHistoryAsync(harness, deadline, "Invoices moved to level 6.");

            // Bring in the ambition's, which sits in no area.
            await harness.ClickAsync(deadline, "button[aria-label=\"Add an existing capability: Billing\"]");
            const string Pick = "select[aria-label=\"Capability to bring into Billing\"]";
            await harness.WaitForVisibleAsync(deadline, Pick);
            await harness.SelectOptionAsync(deadline, Pick, unplacedId.ToString());
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-cap-form__statement:text-is(\"A partner is billed once a month\")");
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: Billing\"]", "6");
            if (phone) await AssertTallAsync(harness, deadline, CapabilityControls, 4);
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-cap-form");
            await Shot(harness, deadline, $"readiness-capability-bring-in-{profileName}");
            await harness.ClickAsync(deadline, "button[aria-label=\"Add it: Billing\"]");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Edit: A partner is billed once a month\"]");
            await WaitForHistoryAsync(harness, deadline, "A partner is billed once a month placed here at level 6.");

            // A statement one character too long is the server's to refuse, and what was typed stays.
            var tooLong = new string('a', 301);
            await harness.ClickAsync(deadline, "button[aria-label=\"Add a capability: Billing\"]");
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: Billing\"]", "7");
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"Statement: Billing\"]", tooLong);
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"How to tell: Billing\"]", "Count them");
            await harness.ClickAsync(deadline, "button[aria-label=\"Add the capability: Billing\"]");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-cap-form [role=\"alert\"]:has-text(\"300\")");
            Assert.Equal(tooLong, await ValueOfAsync(harness, deadline, "input[aria-label=\"Statement: Billing\"]"));
            await AssertFitsAsync(harness, deadline, phone);
            await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-cap-form [role=\"alert\"]");
            await Shot(harness, deadline, $"readiness-capability-refusal-{profileName}");
            await harness.ClickAsync(deadline, "button[aria-label=\"Cancel: Billing\"]");

            await AssertFitsAsync(harness, deadline, phone);
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the marker", "() => window.__noReload === true"),
                "the page reloaded: a write must re-read the chart in place");

            // The ambition's own page says where its capability sits.
            await harness.GoToAsync(deadline, $"/issues/{ambitionKey}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-capability-area:text-is(\"Billing, TRL 6\")");
            await ScrollIntoViewAsync(harness, deadline, ".hatch-capability-area");
            await Shot(harness, deadline, $"readiness-capability-ambition-{profileName}");
            await AssertFitsAsync(harness, deadline, phone);
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADraft_IsMarked_AndItsControlsWork_AtTheDesktopProfile() => RunDraftAsync("ReadinessShapingDraftDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADraft_IsMarked_AndItsControlsWork_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunDraftAsync("ReadinessShapingDraftPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// HA-3923: a capability a key placed above the goal, here in an area with none, carries a Draft mark beside its
    /// state in both themes, and a person's Edit, Move to level and Remove work on it as on any other. A person's
    /// placement takes the mark off.
    /// </summary>
    private async Task RunDraftAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;

        // Each mark as "name: state, mark", the state being the element the mark stands beside.
        const string MarkedScript = """
            () => [...document.querySelectorAll('.hatch-readiness-detail__cap-draft')].map((mark) =>
              `${mark.parentElement.querySelector('.hatch-readiness-detail__cap-name').textContent}: `
              + `${mark.previousElementSibling.textContent}, ${mark.textContent}`).sort().join('|')
            """;
        Task WaitForMarkedAsync(string expected) => harness.WaitForFunctionAsync(
            deadline, $"waiting for the draft marks to read {expected}", $"(want) => ({MarkedScript})() === want", expected);
        Task WaitForSentenceAsync(string sentence) =>
            harness.WaitForVisibleAsync(deadline, $".hatch-readiness-row__sentence:has-text(\"{sentence}\")");

        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing three drafts with a key", () => FileDraftsAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await WaitForRowsAsync(harness, deadline, "Billing");
            await WaitForSentenceAsync("To TRL 6: Receipts is a draft.");

            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Billing\")");
            await WaitForMarkedAsync("Exports: Not started, Draft|Receipts: Not started, Draft|Refunds: Not started, Draft");
            foreach (var theme in new[] { "dark", "light" })
            {
                await harness.EvaluateAsync<bool>(
                    deadline, $"setting the {theme} theme",
                    "(theme) => { document.documentElement.setAttribute('data-theme', theme); document.activeElement?.blur(); return true; }", theme);
                await ScrollIntoViewAsync(harness, deadline, ".hatch-readiness-detail__cap-draft >> nth=0");
                await Shot(harness, deadline, $"readiness-draft-{profileName}-{theme}");
            }
            await AssertFitsAsync(harness, deadline, phone);

            // Save under Edit sends the placement with the words, so a person saving a draft takes it over.
            await harness.ClickAsync(deadline, "button[aria-label=\"Edit: Receipts\"]");
            await ClickAndTypeAsync(harness, deadline, "input[aria-label=\"Name, optional: Receipts\"]", "Receipts by mail");
            await harness.ClickAsync(deadline, "button[aria-label=\"Save: Receipts\"]");
            await WaitForMarkedAsync("Exports: Not started, Draft|Refunds: Not started, Draft");
            await WaitForSentenceAsync("To TRL 6: Receipts by mail has not been checked.");

            // So does Move to level, and the sentence says the usual words.
            await harness.ClickAsync(deadline, "button[aria-label=\"Move to level: Refunds\"]");
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: Refunds\"]", "5");
            await harness.ClickAsync(deadline, "button[aria-label=\"Move: Refunds\"]");
            await WaitForMarkedAsync("Exports: Not started, Draft");
            await WaitForSentenceAsync("To TRL 5: Refunds has not been checked.");

            await harness.ClickAsync(deadline, "button[aria-label=\"Edit: Exports\"]");
            await harness.ClickAsync(deadline, "button[aria-label=\"Remove: Exports\"]");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Remove it\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await harness.WaitForHiddenAsync(deadline, "button[aria-label=\"Edit: Exports\"]");
            await WaitForMarkedAsync("");
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>A project whose one area holds at 3 by a person's hand, with a key's capabilities at 6, 7 and 8.</summary>
    private static async Task FileDraftsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var minted = await PostAsync<CreateRunnerRequest, JsonElement>(http, "/api/runners", new CreateRunnerRequest("Marsh"));
        using var asKey = new HttpClient { BaseAddress = new Uri(baseUrl) };
        asKey.DefaultRequestHeaders.Authorization = new("Bearer", minted.GetProperty("secret").GetString());

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SHP", "Shaping"));
        var billing = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Billing"));
        var holds = await PostAsync<object, CapabilityDto>(
            http, $"/api/projects/{project.Id}/capabilities",
            new { statement = "A plan can be bought", howToTell = "Buy one", areaId = billing.Id, level = 3 });
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/capabilities/{holds.Id}/verdicts", new("holds", "the code", "abc1234"));

        foreach (var (capability, level) in new[] { ("Receipts", 6), ("Refunds", 7), ("Exports", 8) })
            await PostAsync<object, CapabilityDto>(
                asKey, $"/api/projects/{project.Id}/capabilities",
                new { name = capability, statement = $"{capability} are sent", howToTell = "Look at it", areaId = billing.Id, level });
    }

    private static async Task AddHereAsync(
        E2eHarness harness, Deadline deadline, string area, string name, string statement, string level)
    {
        await harness.ClickAsync(deadline, $"button[aria-label=\"Add a capability: {area}\"]");
        await harness.SelectOptionAsync(deadline, $"select[aria-label=\"Level: {area}\"]", level);
        await ClickAndTypeAsync(harness, deadline, $"input[aria-label=\"Name, optional: {area}\"]", name);
        await ClickAndTypeAsync(harness, deadline, $"input[aria-label=\"Statement: {area}\"]", statement);
        await ClickAndTypeAsync(harness, deadline, $"input[aria-label=\"How to tell: {area}\"]", "Look at it");
        await harness.ClickAsync(deadline, $"button[aria-label=\"Add the capability: {area}\"]");
        await harness.WaitForVisibleAsync(deadline, $"button[aria-label=\"Edit: {name}\"]");
    }

    private static Task WaitForLevelAsync(E2eHarness harness, Deadline deadline, string area, string level) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {area} to read level {level}",
            $"([name, want]) => ({LevelScript})(name) === want", new[] { area, level });

    private static Task WaitForHistoryAsync(E2eHarness harness, Deadline deadline, string line) =>
        harness.WaitForVisibleAsync(deadline, $".hatch-readiness-detail__events li:has-text(\"{line}\")");

    private static Task WaitForTextAsync(E2eHarness harness, Deadline deadline, string sentence) =>
        harness.WaitForVisibleAsync(deadline, $".hatch-readiness-detail__capabilities p:text-is(\"{sentence}\")");

    private static Task<bool> DisabledAsync(E2eHarness harness, Deadline deadline, string press) =>
        harness.EvaluateOnAsync<bool>(deadline, $"reading {press}", press, "(el) => el.disabled");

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

    /// <summary>
    /// A project with Alerts and Billing. Billing holds one capability that holds, at level 3; an ambition holds one
    /// that is in no area. Returns the ambition's key and that capability's id.
    /// </summary>
    private static async Task<(string AmbitionKey, long UnplacedId)> FileCapabilitiesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SHP", "Shaping"));
        await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Alerts"));
        var billing = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Billing"));

        var holds = await PostAsync<object, CapabilityDto>(
            http, $"/api/projects/{project.Id}/capabilities",
            new { statement = "A plan can be bought", howToTell = "Buy one", areaId = billing.Id, level = 3 });
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/capabilities/{holds.Id}/verdicts", new("holds", "the code", "abc1234"));

        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "ambition", "Bill partners", null, null, null, null));
        var unplaced = await PostAsync<object, CapabilityDto>(
            http, $"/api/issues/{ambition.Key}/capabilities",
            new { statement = "A partner is billed once a month", howToTell = "Count the invoices" });

        return (ambition.Key, unplaced.Id);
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
