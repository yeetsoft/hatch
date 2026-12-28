using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-1047's acceptance, measured: the top bar in its widest state - the
/// battery and the attention control both drawn, with the scope control naming
/// three projects, one expedited, one low and one paused (HA-3305, HA-3354) -
/// fits an iPhone 14 Pro viewport on the board, the plan page and an issue page,
/// and so does the bar at rest. Since HA-3726 the battery and the attention
/// control are squares on a phone, so the widest bar is two squares, the scope
/// control, New and the gear, whatever the readings say - and since HA-3727 the
/// menu button, at 375px as well as 393. HA-3727 adds the tablet: at 820 and
/// 1024px, with Peck on and a session clocked in, nothing in the bar overlaps.
/// HA-3729 folds the bar by what it measures rather than by the window's width,
/// and sweeps it from 320 to 1600px on a desk in two engines.
///
/// <para>A scratch database draws the narrowest bar, so the widest state is
/// reached by fulfilling the bar's two session reads with
/// <c>page.RouteAsync</c> - serialised from the real
/// records, so a renamed field breaks this build rather than the bar - and
/// leaving every other route, and the bundle, real. The same context is then
/// unrouted and the three pages are measured again at rest.</para>
///
/// <para>Every violation across all six measurements is collected and asserted
/// together, so one run shows every failure rather than the first. The 44px
/// rule (AC4) is asserted here because <c>(pointer: coarse)</c> matches under
/// the descriptor; a run where it does not says so rather than passing.</para>
/// </summary>
public class BarFitsPhoneTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>A sweep resizes the window some 160 times, so it is given longer than a case that draws a page or two.</summary>
    private const int SweepBudgetSeconds = 150;

    private const int SweepTimeoutMs = (SweepBudgetSeconds + 10) * 1000;

    /// <summary>320 to 1600px by 40, and the common phones, tablets and laptops, widest first.</summary>
    private static readonly int[] SweptWidths =
        Enumerable.Range(0, 33).Select(i => 320 + 40 * i).Concat([375, 393, 768, 820, 1024, 1180, 1280]).Distinct().OrderDescending().ToArray();

    private static readonly int[] PicturedWidths = [1280, 1024, 820, 393, 320];

    /// <summary>The smallest target a coarse pointer should be asked to hit, in CSS pixels.</summary>
    private const double MinimumTarget = 44;

    /// <summary>The bar's control height on a fine pointer, in CSS pixels.</summary>
    private const double FineHeight = 36;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    /// <summary>Rows per section: two digits in every pill.</summary>
    private const int RowsPerSection = 11;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheWidestBar_FitsThePhoneOnBoardIssueAndPlan()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BarFitsPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var issueKey = await deadline.BoundAsync("filing an issue", () => FileAnIssueAsync(baseUrl));

            // A reload drops a scope that is only in memory, so every page below names it in its own address.
            const string scope = "?scope=ALP,BET,GAM";

            var violations = new List<string>();

            // The widest state: the two session reads are ours, everything else is real.
            await harness.OpenAsync(deadline, baseUrl, "/" + scope, StubTheSessionReads);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await MeasureAsync(harness, deadline, "board", "widest", widest: true, violations);

            await harness.GoToAsync(deadline, "plan" + scope);
            await harness.WaitForVisibleAsync(deadline, ".hatch-page");
            await MeasureAsync(harness, deadline, "plan", "widest", widest: true, violations);

            await harness.GoToAsync(deadline, $"issues/{issueKey}{scope}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await MeasureAsync(harness, deadline, "issue", "widest", widest: true, violations);

            // HA-3727: the narrowest phone the bar is held to, on the same widest state.
            await harness.SetViewportAsync(deadline, 375, 667);
            await MeasureAsync(harness, deadline, "issue at 375px", "widest", widest: true, violations);
            violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, "375px"));
            await harness.SetViewportAsync(deadline, 393, 660);
            violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, "393px"));

            // The same three pages at rest, against the real host's own answers.
            await harness.UnrouteAllAsync(deadline);

            await harness.GoToAsync(deadline, "");
            await harness.WaitForFirstColumnAsync(deadline);
            await MeasureAsync(harness, deadline, "board", "at rest", widest: false, violations);

            await harness.GoToAsync(deadline, "plan");
            await harness.WaitForVisibleAsync(deadline, ".hatch-page");
            await MeasureAsync(harness, deadline, "plan", "at rest", widest: false, violations);

            await harness.GoToAsync(deadline, $"issues/{issueKey}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await MeasureAsync(harness, deadline, "issue", "at rest", widest: false, violations);

            Assert.True(
                violations.Count == 0,
                $"The bar does not fit the phone ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// HA-3727: the fullest bar on a tablet - Peck on and clocked in, three
    /// projects at three levels, a battery and four two-digit pills - overlaps
    /// nothing at either width, with the three menus folded into one button.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheFullestBar_OverlapsNothingOnATablet()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BarFitsTablet");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, new DeviceProfile("iPad Mini", "webkit"));

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing an issue", () => FileAnIssueAsync(baseUrl));

            var violations = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", StubTheFullestBar);

            foreach (var (width, height) in new[] { (820, 1180), (1024, 768) })
            {
                await harness.SetViewportAsync(deadline, width, height);
                await harness.WaitForTopBarAsync(deadline);
                await SettleAsync(harness, deadline);
                await harness.WaitForVisibleAsync(deadline, ".hatch-battery");
                await harness.WaitForVisibleAsync(deadline, ".hatch-attention-control.hatch-attention-asking");
                await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
                await harness.WaitForVisibleAsync(deadline, E2eHarness.MenuSelector);

                output.WriteLine($"{width}px: {await harness.ScreenshotAsync(deadline, $"{width}-bar")}");
                violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, $"{width}px"));

                await harness.ClickAsync(deadline, E2eHarness.MenuSelector);
                await harness.WaitForVisibleAsync(deadline, ".hatch-main-menu a");
                // Peck and the clocked-in mark are in the bar, or at the head of this list.
                var peck = await harness.EvaluateAsync<bool>(deadline, "finding Peck and the clocked-in mark",
                    "() => document.querySelector('header.hatch-topbar a[href=\"/peck/\"]') !== null"
                    + " && document.querySelector('header.hatch-topbar a[href=\"/peck/note\"]') !== null");
                if (!peck) violations.Add($"{width}px: Peck or the clocked-in mark is nowhere in the bar or its menu");
                await deadline.BoundAsync("letting the menu draw", () => harness.Page!.WaitForTimeoutAsync(200));
                output.WriteLine($"{width}px menu: {await harness.ScreenshotAsync(deadline, $"{width}-menu")}");
                var shortest = await harness.EvaluateAsync<double>(deadline, "reading the menu's rows",
                    "() => Math.min(...[...document.querySelectorAll('.hatch-main-menu .hatch-menu__item')].map((a) => a.getBoundingClientRect().height))");
                if (shortest < MinimumTarget - Tolerance)
                    violations.Add($"{width}px: a menu row is {shortest:0.##}px tall, under {MinimumTarget}");
                // A press outside closes it. Dispatched, not clicked, so it lands on no card underneath.
                await harness.EvaluateAsync<bool>(deadline, "closing the menu",
                    "() => document.body.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))");
                await harness.WaitForHiddenAsync(deadline, ".hatch-main-menu a");
            }

            Assert.True(
                violations.Count == 0,
                $"The bar does not fit the tablet ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// HA-3768: the marks at the head of the bar - Hatch, Peck, the clocked-in
    /// mark, the Assistant and Search - sit one even step apart, ink to ink, and
    /// the step is closer than the 28px it was; what follows Search stands
    /// clearly further off. Measured on the glyphs, in light and in dark, with
    /// Peck on and a session clocked in.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheMarks_SitOneEvenStepApart_OnADeskAndATablet() =>
        MarksStepAsync("BarMarkSteps", null, [1280, 1024, 820]);

    private async Task MarksStepAsync(string name, DeviceProfile? profile, int[] widths)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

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

            var violations = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/", StubTheFullestBar);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-topbar__brand");

            const string measure = """
                () => {
                  const bar = document.querySelector('.hatch-primary-nav__bar');
                  const side = document.querySelector('header.hatch-topbar .hatch-topbar__side');
                  const ink = (el) => {
                    const svg = el.querySelector('svg');
                    if (svg) return svg.getBoundingClientRect();
                    const range = document.createRange();
                    range.selectNodeContents(el);
                    return range.getBoundingClientRect();
                  };
                  // The clocked-in mark folds into the menu on a phone; the rest are always here.
                  const marks = [
                    side.querySelector('.hatch-topbar__brand'),
                    side.querySelector('.hatch-peck-mark'),
                    side.querySelector('.hatch-clocked-in'),
                    ...(bar ? [bar.children[0], bar.children[1], bar.children[2]] : []),
                  ].filter((m) => m);
                  const rects = marks.map((m) => ink(m));
                  return {
                    names: marks.map((m) => m.className.toString().split(' ')[0] || m.tagName),
                    steps: rects.slice(1).map((r, i) => r.left - rects[i].right),
                    widths: marks.map((m) => m.getBoundingClientRect().width),
                  };
                }
                """;

            var schemes = new[] { ColorScheme.Light, ColorScheme.Dark };
            foreach (var scheme in schemes)
            {
                await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
                foreach (var width in widths)
                {
                    await SetViewportAndSettleAsync(harness, deadline, width, 800);
                    var read = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the marks", measure);
                    var where = $"{scheme} {width}px";
                    output.WriteLine($"{where}: {await harness.ScreenshotAsync(deadline, $"{scheme}-{width}-marks")}");
                    var steps = read.GetProperty("steps").EnumerateArray().Select(s => s.GetDouble()).ToArray();
                    var names = read.GetProperty("names").EnumerateArray().Select(s => s.GetString()).ToArray();
                    output.WriteLine($"{where}: steps between {string.Join(" | ", names)} = {string.Join(", ", steps.Select(s => s.ToString("0.#")))}");

                    if (steps.Length < 4)
                    {
                        violations.Add($"{where}: only {names.Length} marks measured: {string.Join(", ", names)}");
                        continue;
                    }

                    // The last step is Search to what follows it; the rest are mark to mark.
                    var run = steps[..^1];
                    if (run.Max() - run.Min() > Tolerance)
                        violations.Add($"{where}: the marks' steps are uneven: {string.Join(", ", run.Select(s => s.ToString("0.#")))}");
                    if (run.Max() >= 28 - Tolerance)
                        violations.Add($"{where}: the step is {run.Max():0.#}px, no closer than the 28px it was");
                    if (steps[^1] < run.Max() + 8)
                        violations.Add($"{where}: Search to what follows is {steps[^1]:0.#}px, not clearly more than the {run.Max():0.#}px step");

                    var widthsRead = read.GetProperty("widths").EnumerateArray().Select(n => n.GetDouble()).ToArray();
                    // The Assistant and Search, the two before whatever follows, are 44px wide on any pointer.
                    for (var i = names.Length - 3; i < names.Length - 1; i++)
                    {
                        if (widthsRead[i] < MinimumTarget - Tolerance)
                            violations.Add($"{where}: mark {i + 1} is {widthsRead[i]:0.#}px wide, under {MinimumTarget}");
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                $"The marks are not evenly spaced ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// HA-3728: where the bar has no room for the battery its row is the gear's
    /// first; where it has none for the robot that is a row too, and the gear
    /// carries its dot and its sentence. In the widest state on this board the
    /// bar keeps both at 393px, the battery alone folds at 359 and 320px, and
    /// both do at 310px. It overlaps nothing at any of the four.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNarrowestPhones_FoldTheBatteryAndTheRobotIntoTheGear()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BarFoldsIntoTheGear");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing an issue", () => FileAnIssueAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", StubTheSessionReads);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            var violations = new List<string>();

            // 393px: both controls are in the bar, neither row exists, the gear is plain.
            await SetViewportAndSettleAsync(harness, deadline, 393, 660);
            var wide = await ReadFoldAsync(harness, deadline);
            if (!wide.Battery) violations.Add("393px: the battery is not in the bar");
            if (!wide.Robot) violations.Add("393px: the attention control is not in the bar");
            if (wide.UsageRow || wide.AttentionRow) violations.Add("393px: a gear row exists while nothing is folded");
            if (wide.GearName != "Settings and theme") violations.Add($"393px: the gear is named '{wide.GearName}'");
            if (wide.Badge) violations.Add("393px: the gear carries a dot while nothing is folded");
            violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, "393px"));

            // 359px: the battery is folded, so its row is the gear's; the robot is in the bar xor its row is in the gear.
            await SetViewportAndSettleAsync(harness, deadline, 359, 660);
            var mid = await ReadFoldAsync(harness, deadline);
            if (mid.Battery) violations.Add("359px: the battery is still in the bar");
            if (!mid.UsageRow) violations.Add("359px: the usage row is not in the gear");
            if (mid.Robot == mid.AttentionRow) violations.Add($"359px: the robot is in the bar ({mid.Robot}) and its row is in the gear ({mid.AttentionRow}); exactly one must be");
            violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, "359px"));

            // 320px: there is room for the robot, so the robot is in the bar and the gear is plain; the battery is still a row.
            await SetViewportAndSettleAsync(harness, deadline, 320, 640);
            var narrow320 = await ReadFoldAsync(harness, deadline);
            if (narrow320.Battery) violations.Add("320px: the battery is still in the bar");
            if (!narrow320.UsageRow) violations.Add("320px: the usage row is not in the gear");
            if (!narrow320.Robot || narrow320.AttentionRow) violations.Add("320px: the robot is folded while there is room for it");
            if (narrow320.GearName != "Settings and theme" || narrow320.Badge) violations.Add("320px: the gear is marked while the robot is in the bar");
            violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, "320px"));
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-gear-usage");
            await Task.Delay(500); // the panel fades in; a picture of the fade shows the page through it
            await harness.ScreenshotAsync(deadline, "gear-open-320");
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);

            // 310px, too narrow for the robot: both folded. Both rows; the gear carries the dot and the sentence.
            await SetViewportAndSettleAsync(harness, deadline, 310, 640);
            var narrow = await ReadFoldAsync(harness, deadline);
            if (narrow.Battery) violations.Add("310px: the battery is still in the bar");
            if (narrow.Robot) violations.Add("310px: the attention control is still in the bar");
            if (!narrow.UsageRow) violations.Add("310px: the usage row is not in the gear");
            if (!narrow.AttentionRow) violations.Add("310px: the attention row is not in the gear");
            if (!narrow.Badge) violations.Add("310px: the gear carries no dot while things wait");
            if (!narrow.GearName.StartsWith("Settings and theme, ", StringComparison.Ordinal) || !narrow.GearName.Contains("questions to answer"))
                violations.Add($"310px: the gear is named '{narrow.GearName}', not with the sentence");
            if (narrow.GearName.Length > "Settings and theme, ".Length && narrow.AttentionWords != narrow.GearName["Settings and theme, ".Length..])
                violations.Add($"310px: the attention row says '{narrow.AttentionWords}', the gear '{narrow.GearName}'");
            violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, "310px"));

            // The gear open at 310px, in the widest state: the picture for the ticket.
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-gear-attention");
            await Task.Delay(500); // the panel fades in; a picture of the fade shows the page through it
            await harness.ScreenshotAsync(deadline, "gear-open-310");

            // The attention row closes the gear's panel and opens the attention panel, with the focus in it.
            await harness.ClickAsync(deadline, ".hatch-gear-attention");
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-panel");
            var afterAttention = await harness.EvaluateAsync<JsonElement>(deadline, "reading the gear after the attention row", """
                () => ({
                  gearOpen: document.querySelector('header.hatch-topbar button[aria-label^="Settings and theme"]').getAttribute('aria-expanded'),
                  focusIn: document.activeElement?.closest('.hatch-attention') !== null && document.activeElement?.closest('.hatch-attention') !== undefined,
                })
                """);
            if (afterAttention.GetProperty("gearOpen").GetString() != "false") violations.Add("310px: the gear's panel is still open behind the attention panel");
            if (!afterAttention.GetProperty("focusIn").GetBoolean()) violations.Add("310px: the focus did not move into the attention panel's container");
            await Task.Delay(500); // the panel fades in; a picture of the fade shows the page through it
            await harness.ScreenshotAsync(deadline, "attention-panel-310");

            // Escape closes it and hands the focus back to the gear.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, ".hatch-attention-panel");
            var afterEscape = await harness.EvaluateAsync<string>(deadline, "reading the focus after Escape", """
                () => document.activeElement?.getAttribute('aria-label') ?? ''
                """);
            if (!afterEscape.StartsWith("Settings and theme", StringComparison.Ordinal)) violations.Add($"310px: Escape left the focus on '{afterEscape}', not the gear");

            // The usage row opens the usage dialog.
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-gear-usage");
            await harness.ClickAsync(deadline, ".hatch-gear-usage");
            await harness.WaitForVisibleAsync(deadline, "[role=\"dialog\"]");
            await Task.Delay(500); // the panel fades in; a picture of the fade shows the page through it
            await harness.ScreenshotAsync(deadline, "usage-dialog-310");

            Assert.True(
                violations.Count == 0,
                $"The bar does not fold into the gear ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>Resizes, then lets the bar measure itself and draw.</summary>
    private static async Task SetViewportAndSettleAsync(E2eHarness harness, Deadline deadline, int width, int height)
    {
        await harness.SetViewportAsync(deadline, width, height);
        await SettleAsync(harness, deadline);
    }

    /// <summary>Two frames: the resize observer answers in the first, and what it set is drawn by the second.</summary>
    private static Task SettleAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<bool>(deadline, "letting the bar fold",
            "() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(() => done(true))))");

    private sealed record FoldRead(bool Battery, bool Robot, bool UsageRow, bool AttentionRow, bool Badge, string GearName, string AttentionWords);

    /// <summary>What is in the bar and what is in the gear's panel, by the markup: a folded control is absent, not hidden.</summary>
    private static async Task<FoldRead> ReadFoldAsync(E2eHarness harness, Deadline deadline)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading what the bar folded", """
            () => {
              const bar = document.querySelector('header.hatch-topbar');
              const gear = bar.querySelector('button[aria-label^="Settings and theme"]');
              return {
                battery: bar.querySelector('.hatch-battery') !== null,
                robot: bar.querySelector('.hatch-attention-control') !== null,
                usageRow: bar.querySelector('.hatch-gear-usage') !== null,
                attentionRow: bar.querySelector('.hatch-gear-attention') !== null,
                badge: gear.querySelector('.hatch-menu-badge') !== null,
                gearName: gear.getAttribute('aria-label'),
                attentionWords: bar.querySelector('.hatch-gear-attention > span:last-child')?.textContent ?? '',
              };
            }
            """);

        return new FoldRead(
            read.GetProperty("battery").GetBoolean(), read.GetProperty("robot").GetBoolean(),
            read.GetProperty("usageRow").GetBoolean(), read.GetProperty("attentionRow").GetBoolean(),
            read.GetProperty("badge").GetBoolean(), read.GetProperty("gearName").GetString() ?? "",
            read.GetProperty("attentionWords").GetString() ?? "");
    }

    /// <summary>
    /// Every link and button the bar itself draws, outside the menus' panels:
    /// no two overlap and none ends outside the window.
    /// </summary>
    private static async Task<List<string>> CheckNothingOverlapsAsync(E2eHarness harness, Deadline deadline, string where)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the bar's controls", """
            () => ({
              window: window.innerWidth,
              controls: [...document.querySelectorAll('header.hatch-topbar a, header.hatch-topbar button, header.hatch-topbar .hatch-scope-cluster__group')]
                .filter((e) => !e.closest('.hatch-menu__panel'))
                // A run of level pills is one thing: its pills overlap one another by design, and the x in a pill is inside it.
                .filter((e) => (e.closest('.hatch-scope-cluster__group') ?? e) === e)
                .map((e) => ({ name: e.getAttribute('aria-label') ?? e.textContent.trim(), box: e.getBoundingClientRect() }))
                .filter(({ box }) => box.width > 0 && box.height > 0)
                .map(({ name, box }) => ({ name, x: box.x, y: box.y, right: box.right, bottom: box.bottom })),
            })
            """);

        var window = read.GetProperty("window").GetDouble();
        var controls = read.GetProperty("controls").EnumerateArray()
            .Select(c => (
                Name: c.GetProperty("name").GetString(),
                X: c.GetProperty("x").GetDouble(), Y: c.GetProperty("y").GetDouble(),
                Right: c.GetProperty("right").GetDouble(), Bottom: c.GetProperty("bottom").GetDouble()))
            .ToList();

        var found = new List<string>();
        if (controls.Count < 5) found.Add($"{where}: only {controls.Count} control(s) in the bar, so nothing was measured");

        for (var i = 0; i < controls.Count; i++)
        {
            var a = controls[i];
            if (a.X < -Tolerance || a.Right > window + Tolerance)
                found.Add($"{where}: {a.Name} [{a.X:0.##}, {a.Right:0.##}] lies outside [0, {window}]");

            foreach (var b in controls.Skip(i + 1))
                if (Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > Tolerance && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > Tolerance)
                    found.Add($"{where}: {a.Name} [{a.X:0.##}, {a.Right:0.##}] overlaps {b.Name} [{b.X:0.##}, {b.Right:0.##}]");
        }

        return found;
    }

    /// <summary>
    /// HA-3729: from 1600px down to 320px on a desk, no control sits over
    /// another or leaves the bar, what has folded is absent, and the bar folds
    /// no further at a wider window than at a narrower one - in the widest
    /// state and at rest.
    /// </summary>
    [SkippableFact(Timeout = SweepTimeoutMs)]
    public Task TheBar_FoldsWithoutOverlapping_InChromium() => SweepAsync("BarSweepChromium", profile: null);

    [SkippableFact(Timeout = SweepTimeoutMs)]
    public Task TheBar_FoldsWithoutOverlapping_InWebKit()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return SweepAsync("BarSweepWebKit", DeviceProfile.DesktopSafari);
    }

    private async Task SweepAsync(string name, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(SweepBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing an issue", () => FileAnIssueAsync(baseUrl));

            var violations = new List<string>();

            await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", StubTheFullestBar);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
            await SweepWidthsAsync(harness, deadline, "widest", violations);

            // The project list opens inside the window, from wherever its trigger stands.
            foreach (var width in new[] { 320, 430, 700 })
            {
                await SetViewportAndSettleAsync(harness, deadline, width, 800);
                await harness.ClickAsync(deadline, E2eHarness.ScopeSelector);
                await harness.WaitForVisibleAsync(deadline, ".hatch-scope-control__panel");
                await Task.Delay(300); // the panel slides in
                var panel = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the project list",
                    "() => { const r = document.querySelector('.hatch-scope-control__panel').getBoundingClientRect(); return { x: r.x, right: r.right, window: window.innerWidth }; }");
                var (x, right, window) = (panel.GetProperty("x").GetDouble(), panel.GetProperty("right").GetDouble(), panel.GetProperty("window").GetDouble());
                if (x < -Tolerance || right > window + Tolerance)
                    violations.Add($"widest {width}px: the project list [{x:0.##}, {right:0.##}] leaves the window [0, {window}]");
                await harness.ScreenshotAsync(deadline, $"{width}-projects");
                await harness.ClickAsync(deadline, E2eHarness.ScopeSelector);
                await harness.WaitForHiddenAsync(deadline, ".hatch-scope-control__panel");
            }

            await harness.UnrouteAllAsync(deadline);
            await harness.GoToAsync(deadline, "");
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
            await SweepWidthsAsync(harness, deadline, "at rest", violations);

            Assert.True(
                violations.Count == 0,
                $"The bar does not fold cleanly ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// HA-3729: the bar is already folded in the first frame that draws it, and
    /// refolds with no reload when what it holds changes - here the attention
    /// counts and a clock-in going and coming back.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBar_DrawsFoldedFirst_AndRefoldsWhenWhatItHoldsChanges()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BarRefolds");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing an issue", () => FileAnIssueAsync(baseUrl));

            var quiet = false;
            await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", async context =>
            {
                await context.AddInitScriptAsync(WatchForAnUnfoldedFrame);
                await StubTheFullestBar(context);
                // Over the two stubs above while `quiet` holds: nothing waits and nobody is clocked in.
                await context.RouteAsync("**/api/attention", route => Volatile.Read(ref quiet)
                    ? route.FulfillAsync(new() { ContentType = "application/json", Body = QuietAttention })
                    : route.FallbackAsync());
                await context.RouteAsync("**/api/me/work-sessions/running", route => Volatile.Read(ref quiet)
                    ? route.FulfillAsync(new() { ContentType = "application/json", Body = "{\"session\":null}" })
                    : route.FallbackAsync());
            });

            var violations = new List<string>();
            foreach (var width in new[] { 1180, 820, 393 })
            {
                await harness.SetViewportAsync(deadline, width, 800);
                await harness.GoToAsync(deadline, "?scope=ALP,BET,GAM");
                await harness.WaitForVisibleAsync(deadline, ".hatch-attention-asking");
                await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
                await SettleAsync(harness, deadline);
                var unfolded = await harness.EvaluateAsync<string>(deadline, "reading the frames seen", "() => window.__unfolded.slice(0, 3).join('; ')");
                if (unfolded.Length > 0) violations.Add($"{width}px: a frame drew the bar unfolded ({unfolded})");
            }

            await SetViewportAndSettleAsync(harness, deadline, 1180, 800);
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => window.__notReloaded = true");
            var busyStep = await CheckFoldAsync(harness, deadline, "1180px, busy", violations);

            Volatile.Write(ref quiet, true);
            await AnnounceVisibleAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-rest");
            await harness.WaitForHiddenAsync(deadline, ".hatch-clocked-in");
            await SettleAsync(harness, deadline);
            var quietStep = await CheckFoldAsync(harness, deadline, "1180px, quiet", violations);
            if (quietStep >= busyStep) violations.Add($"1180px: the quiet bar is at step {quietStep}, no further out than the busy one's {busyStep}");

            Volatile.Write(ref quiet, false);
            await AnnounceVisibleAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-asking");
            await harness.WaitForVisibleAsync(deadline, ".hatch-clocked-in");
            await SettleAsync(harness, deadline);
            var again = await CheckFoldAsync(harness, deadline, "1180px, busy again", violations);
            if (again != busyStep) violations.Add($"1180px: busy again is at step {again}, not {busyStep}");

            if (!await harness.EvaluateAsync<bool>(deadline, "reading the mark", "() => window.__notReloaded === true"))
                violations.Add("the page reloaded");

            Assert.True(
                violations.Count == 0,
                $"The bar does not refold ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>Makes what polls while the window is seen ask again now.</summary>
    private static Task AnnounceVisibleAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<bool>(deadline, "announcing the window seen",
            "() => document.dispatchEvent(new Event('visibilitychange'))");

    private static readonly string QuietAttention =
        JsonSerializer.Serialize(new AttentionDto([], 0, [], []), Web);

    /// <summary>Notes each frame in which the bar's left side runs under its right, or the right leaves the window.</summary>
    private const string WatchForAnUnfoldedFrame = """
        window.__unfolded = [];
        const look = () => {
          const sides = document.querySelectorAll('header.hatch-topbar .hatch-topbar__side');
          if (sides.length === 2) {
            const end = sides[1].getBoundingClientRect();
            const lead = Math.max(...[...sides[0].children].map((c) => c.getBoundingClientRect().right));
            if (lead > end.left + 0.5 || end.right > window.innerWidth + 0.5)
              window.__unfolded.push(`${Math.round(lead)} past ${Math.round(end.left)}, ends ${Math.round(end.right)} of ${window.innerWidth}`);
          }
          requestAnimationFrame(look);
        };
        requestAnimationFrame(look);
        """;

    /// <summary>Narrows through every swept width and widens back, checking each.</summary>
    private async Task SweepWidthsAsync(E2eHarness harness, Deadline deadline, string state, List<string> violations)
    {
        var narrowing = new Dictionary<int, int>();
        foreach (var width in SweptWidths)
        {
            await SetViewportAndSettleAsync(harness, deadline, width, 800);
            narrowing[width] = await CheckFoldAsync(harness, deadline, $"{state} {width}px", violations);
            if (PicturedWidths.Contains(width))
                output.WriteLine($"{state} {width}px, step {narrowing[width]}: {await harness.ScreenshotAsync(deadline, $"{state.Replace(' ', '-')}-{width}")}");
        }

        output.WriteLine($"{state}: {string.Join(", ", narrowing.Select(n => $"{n.Key}={n.Value}"))}");

        // Within each of the bar's two spacings: at 640px the phone's tighter one takes over, and may unfold a step.
        foreach (var spacing in narrowing.GroupBy(n => n.Key <= 640))
        {
            var previous = 0;
            foreach (var (width, step) in spacing.OrderByDescending(n => n.Key))
            {
                if (step < previous) violations.Add($"{state}: {width}px folds to step {step}, less than a wider window's {previous}");
                previous = step;
            }
        }

        // Widening brings the controls back to what narrowing drew.
        foreach (var width in SweptWidths.Reverse())
        {
            await SetViewportAndSettleAsync(harness, deadline, width, 800);
            var step = await CheckFoldAsync(harness, deadline, $"{state}, widening, {width}px", violations);
            if (step != narrowing[width])
                violations.Add($"{state}: widening to {width}px leaves step {step}, not the {narrowing[width]} narrowing drew");
        }
    }

    /// <summary>
    /// The step the bar says it is at, after checking it: nothing overlaps,
    /// every control that can be reached with Tab is inside the bar, and what
    /// the step folds is not there to be reached.
    /// </summary>
    private static async Task<int> CheckFoldAsync(E2eHarness harness, Deadline deadline, string where, List<string> violations)
    {
        violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, where));

        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the fold", """
            () => {
              const step = Number(document.querySelector('.hatch-app').dataset.barStep);
              const bar = document.querySelector('header.hatch-topbar');
              const box = bar.getBoundingClientRect();
              const outside = [...bar.querySelectorAll('a[href], button, input, [tabindex]:not([tabindex="-1"])')]
                .filter((e) => !e.closest('.hatch-menu__panel') && getComputedStyle(e).visibility === 'visible')
                .map((e) => ({ name: e.getAttribute('aria-label') ?? e.textContent.trim(), r: e.getBoundingClientRect() }))
                .filter(({ r }) => r.width > 0 && r.height > 0)
                .filter(({ r }) => r.left < box.left - 0.5 || r.right > box.right + 0.5 || r.top < box.top - 0.5 || r.bottom > box.bottom + 0.5)
                .map(({ name }) => name);
              const folded = [
                [1, '.hatch-scope-cluster'],
                [2, '.hatch-primary-nav > .hatch-menu:not(:has(.hatch-menu-button))'],
                [3, '.hatch-topbar-new-word'],
                [4, '.hatch-battery:not(.hatch-battery-compact)'],
                [5, '.hatch-attention-control:not(.hatch-attention-compact)'],
                [6, '.hatch-topbar__side > .hatch-peck-mark, .hatch-topbar__side > .hatch-clocked-in, .hatch-primary-nav > a, .hatch-primary-nav > button'],
                [7, '.hatch-scope-control:not(.hatch-scope-control--compact)'],
                [8, '.hatch-battery'],
                [9, '.hatch-attention-control'],
              ].filter(([at, selector]) => step >= at && bar.querySelector(selector) !== null).map(([, selector]) => selector);
              return { step, outside, folded };
            }
            """);

        var step = read.GetProperty("step").GetInt32();
        foreach (var name in read.GetProperty("outside").EnumerateArray())
            violations.Add($"{where}: {name.GetString()} is outside the bar");
        foreach (var selector in read.GetProperty("folded").EnumerateArray())
            violations.Add($"{where}: {selector.GetString()} is in the bar at step {step}");
        return step;
    }

    /// <summary>
    /// HA-3304 AC8: at 1150px, on a desktop window, the bar is one line with
    /// nothing off its right edge - with three of four projects in scope, so the scope
    /// control is at its fullest, a battery drawing three figures and every
    /// attention pill.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBar_IsOneLineAt1150Pixels()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BarFits1150");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the projects", () => FileProjectsAsync(baseUrl, "ALP", "BET", "GAM", "DEL"));

            await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", StubTheSessionReads);
            await harness.SetViewportAsync(deadline, 1150, 800);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-battery");
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-control.hatch-attention-asking");
            await harness.WaitForVisibleAsync(deadline, E2eHarness.NewIssueSelector);

            output.WriteLine("1150px: " + await harness.ScreenshotAsync(deadline, "1150-bar"));
            var bar = await harness.MeasureBarAsync(deadline);
            output.WriteLine($"--- 1150px{Environment.NewLine}{bar}");
            var found = new List<string>();
            if (bar.InnerWidth != 1150) found.Add($"the window is {bar.InnerWidth}px, not 1150");
            if (bar.ScrollWidth != bar.ClientWidth)
                found.Add($"the document scrolls sideways (scrollWidth {bar.ScrollWidth} != clientWidth {bar.ClientWidth})");
            if (!bar.PrimaryNavDrawn) found.Add("the primary nav is not drawn, so this is not the desktop bar");

            foreach (var name in new[] { "brand", "new", "battery", "attention", "gear" })
                if (bar.Controls[name] is null) found.Add($"{name} is absent");

            if (found.Count == 0)
            {
                var brand = bar.Controls["brand"]!;
                var gear = bar.Controls["gear"]!;
                if (Math.Abs(brand.Y - gear.Y) > 1)
                    found.Add($"the bar wraps: the brand ({brand}) and the gear ({gear}) do not share a top");
                if (gear.Right > bar.InnerWidth + Tolerance)
                    found.Add($"the gear ({gear}) ends outside the window ({bar.InnerWidth})");
                foreach (var (name, box) in bar.Controls.Where(c => c.Value is not null).Select(c => (c.Key, c.Value!)))
                    if (box.X < -Tolerance || box.Right > bar.InnerWidth + Tolerance)
                        found.Add($"{name} ({box}) lies outside [0, {bar.InnerWidth}]");
                var @new = bar.Controls["new"]!;
                var battery = bar.Controls["battery"]!;
                if (@new.X > battery.X) found.Add($"New issue ({@new}) is not before the battery ({battery})");
            }

            Assert.True(found.Count == 0, $"The bar does not fit 1150px:{Environment.NewLine}{string.Join(Environment.NewLine, found)}");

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
    /// HA-3725: New, the project control, the battery and the attention control
    /// are one height - 36px on a fine pointer at a desk, a tablet and a
    /// phone's width - with the scope control drawn and every attention pill.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheFourControls_ShareOneHeight()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BarHeights");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            await OpenTheFourControlsAsync(harness, deadline);

            var violations = new List<string>();
            foreach (var width in new[] { 1280, 820, 390 })
            {
                await harness.SetViewportAsync(deadline, width, 800);
                var heights = await MeasureHeightsAsync(harness, deadline, $"{width}px", violations);
                if (heights.Count == 0) continue;

                if (heights.Values.Max() - heights.Values.Min() > Tolerance)
                    violations.Add($"{width}px: the heights differ: {Describe(heights)}");
                foreach (var (name, height) in heights.Where(h => Math.Abs(h.Value - FineHeight) > Tolerance))
                    violations.Add($"{width}px: {name} is {height:0.##}px tall, not {FineHeight}");
            }

            Assert.True(violations.Count == 0, $"The bar's controls are not one height:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>HA-3725: the same four on a coarse pointer, none under 44px.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheFourControls_AreThumbSizedOnAPhone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BarHeightsPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);
            await OpenTheFourControlsAsync(harness, deadline);

            var violations = new List<string>();
            var heights = await MeasureHeightsAsync(harness, deadline, "phone", violations);
            foreach (var (name, height) in heights.Where(h => h.Value < MinimumTarget - Tolerance))
                violations.Add($"phone: {name} is {height:0.##}px tall, under {MinimumTarget}");
            if (!(await harness.MeasureBarAsync(deadline)).CoarsePointerMatches)
                violations.Add("phone: (pointer: coarse) does not match, so the 44px rule is not being measured");

            Assert.True(violations.Count == 0, $"The bar's controls are too small for a thumb:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>The board with three of four projects in scope, so the project control is drawn, and both session reads stubbed.</summary>
    private static async Task OpenTheFourControlsAsync(E2eHarness harness, Deadline deadline)
    {
        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);
        await deadline.BoundAsync("filing the projects", () => FileProjectsAsync(baseUrl, "ALP", "BET", "GAM", "DEL"));

        await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", StubTheSessionReads);
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForVisibleAsync(deadline, ".hatch-battery");
        await harness.WaitForVisibleAsync(deadline, ".hatch-attention-control.hatch-attention-asking");
        await harness.WaitForVisibleAsync(deadline, E2eHarness.NewIssueSelector);
        await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
    }

    /// <summary>The four controls' heights by name. An absent one is a violation, and then nothing is returned.</summary>
    private async Task<Dictionary<string, double>> MeasureHeightsAsync(
        E2eHarness harness, Deadline deadline, string label, List<string> violations)
    {
        output.WriteLine($"{label}: " + await harness.ScreenshotAsync(deadline, $"{label}-heights"));
        var bar = await harness.MeasureBarAsync(deadline);
        output.WriteLine($"--- {label}{Environment.NewLine}{bar}");

        var heights = new Dictionary<string, double>();
        foreach (var name in new[] { "new", "scope", "battery", "attention" })
        {
            if (bar.Controls[name] is { } box) heights[name] = box.Height;
            else violations.Add($"{label}: {name} is absent");
        }

        return heights.Count == 4 ? heights : [];
    }

    private static string Describe(Dictionary<string, double> heights) =>
        string.Join(", ", heights.Select(h => $"{h.Key} {h.Value:0.##}px"));

    private static async Task FileProjectsAsync(string baseUrl, params string[] keys)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        foreach (var key in keys)
            await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new(key, key));
    }

    /// <summary>
    /// Waits for the controls the state is about, measures, prints the
    /// measurement, and adds what is wrong with it. The widest state waits on
    /// the controls' <em>tone</em> classes, not on their pills' markup, so the
    /// wait survives the pills being drawn some other way at phone width.
    /// </summary>
    private async Task MeasureAsync(E2eHarness harness, Deadline deadline, string route, string state, bool widest, List<string> violations)
    {
        await harness.WaitForTopBarAsync(deadline);

        if (widest)
        {
            await harness.WaitForVisibleAsync(deadline, ".hatch-battery");
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-control.hatch-attention-asking");
            await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
        }
        else
        {
            await harness.WaitForVisibleAsync(deadline, E2eHarness.AttentionSelector);
        }

        var bar = await harness.MeasureBarAsync(deadline);
        output.WriteLine($"--- {route}, {state}{Environment.NewLine}{bar}");
        violations.AddRange(Check(route, state, widest, bar));
        violations.AddRange(await CheckSmallFormsAsync(harness, deadline, $"{route}, {state}", widest, bar));
    }

    /// <summary>
    /// HA-3726: on a phone the battery and the attention control are 44px
    /// squares with no figure, no word and no pill, and the attention control
    /// carries one danger dot while the stubbed trunk builds wait - and no dot
    /// at rest.
    /// </summary>
    private static async Task<List<string>> CheckSmallFormsAsync(
        E2eHarness harness, Deadline deadline, string where, bool widest, BarMeasurement bar)
    {
        var found = new List<string>();

        foreach (var name in widest ? new[] { "battery", "attention" } : new[] { "attention" })
        {
            if (bar.Controls[name] is not { } box) continue;
            if (Math.Abs(box.Width - MinimumTarget) > Tolerance || Math.Abs(box.Height - MinimumTarget) > Tolerance)
                found.Add($"{where}: {name} ({box}) is not a {MinimumTarget}px square");
        }

        foreach (var hidden in new[] { ".hatch-battery-percent", ".hatch-attention-pill", ".hatch-attention-word" })
            if (await harness.IsVisibleAsync(deadline, hidden))
                found.Add($"{where}: {hidden} is drawn, and the small form draws none");

        var dot = await harness.IsVisibleAsync(deadline, ".hatch-attention-dot-danger");
        if (widest && !dot) found.Add($"{where}: no danger dot on the attention control, with trunk builds failing");
        if (!widest && await harness.IsVisibleAsync(deadline, ".hatch-attention-dot"))
            found.Add($"{where}: a dot is drawn on the attention control at rest");

        return found;
    }

    /// <summary>AC1, AC2 and AC4 against one measurement. Names the route, the state and the controls, with their boxes.</summary>
    private static List<string> Check(string route, string state, bool widest, BarMeasurement bar)
    {
        var where = $"{route}, {state}";
        var found = new List<string>();

        if (bar.ScrollWidth != bar.ClientWidth)
            found.Add($"{where}: the document scrolls sideways (scrollWidth {bar.ScrollWidth} != clientWidth {bar.ClientWidth})");

        if (widest && bar.Controls["battery"] is null)
            found.Add($"{where}: the battery is absent, so the bar never reached its widest state");

        // There are four projects on this board, so the control is always drawn: a state that
        // passes by drawing nothing has measured nothing.
        if (bar.Controls["scope"] is null)
            found.Add($"{where}: the scope control is absent, so the bar never held it");

        if (!bar.CoarsePointerMatches)
            found.Add($"{where}: (pointer: coarse) does not match under the device descriptor, so the 44px rule cannot be asserted in the browser");

        var present = bar.Controls.Where(c => c.Value is not null).Select(c => (c.Key, Box: c.Value!)).ToList();

        foreach (var (name, box) in present)
        {
            if (box.X < -Tolerance || box.Right > bar.InnerWidth + Tolerance)
                found.Add($"{where}: {name} ({box}) lies outside [0, {bar.InnerWidth}]");

            // Width as well as height: a flex row that cannot hold its controls shrinks the brand
            // link below its own box rather than overflowing, and that is how the bar fails here.
            if (box.Height < MinimumTarget - Tolerance || box.Width < MinimumTarget - Tolerance)
                found.Add($"{where}: {name} ({box}) is under {MinimumTarget}px in a direction");
        }

        for (var i = 0; i < present.Count; i++)
            for (var j = i + 1; j < present.Count; j++)
            {
                var (a, b) = (present[i], present[j]);
                var across = Math.Min(a.Box.Right, b.Box.Right) - Math.Max(a.Box.X, b.Box.X);
                var down = Math.Min(a.Box.Bottom, b.Box.Bottom) - Math.Max(a.Box.Y, b.Box.Y);
                if (across > Tolerance && down > Tolerance)
                    found.Add($"{where}: {a.Key} ({a.Box}) overlaps {b.Key} ({b.Box})");
            }

        if (bar.Controls["gear"] is { } gear)
            foreach (var (name, box) in present.Where(p => p.Key != "gear"))
                if (box.Right > gear.Right + Tolerance)
                    found.Add($"{where}: {name} ({box}) ends right of the gear ({gear})");

        return found;
    }

    /// <summary>
    /// A project and an issue under it, filed the way any caller files them with the wall off: the local person may file everything this test files.
    /// Three more projects ride beside it, so the scope control is drawn, one at each level - ALP expedited, BET
    /// paused, GAM low - so all three glyphs ride inside the trigger: the widest bar.
    /// </summary>
    internal static async Task<string> FileAnIssueAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var expedited = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "ALP"));
        var paused = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("BET", "BET"));
        var low = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("GAM", "GAM"));
        foreach (var (target, level) in new[] { (expedited, "expedited"), (paused, "paused"), (low, "low") })
        {
            using var put = await http.PutAsJsonAsync($"/api/projects/{target.Id}/priority", new ProjectPriorityWriteRequest(level), Web);
            Assert.True(put.IsSuccessStatusCode, $"PUT priority answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");
        }
        var issue = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "A task", null, null, null, null));
        return issue.Key;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    /// <summary>The widest state, with Peck on and a session clocked in twelve hours.</summary>
    internal static async Task StubTheFullestBar(IBrowserContext context)
    {
        await StubTheSessionReads(context);
        await FulfilAsync(context, "**/api/peck", new { enabled = true });
        await FulfilAsync(context, "**/api/me/work-sessions/running",
            new { session = new { startedAt = DateTimeOffset.UtcNow.AddHours(-12), endedAt = (DateTimeOffset?)null } });
    }

    /// <summary>
    /// The widest each read can draw. On a phone the battery and the attention
    /// control are squares whatever they are told, so this is the busiest read
    /// they can be given - <c>100%</c> in the battery, two digits in each of the
    /// four attention pills - which the 1150px case draws in full.
    /// The trunk builds make the attention dot danger.
    /// <c>ExhaustedRunners</c> stays null: it too lights the same one dot.
    /// </summary>
    private static async Task StubTheSessionReads(IBrowserContext context)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = Enumerable.Range(0, RowsPerSection).ToList();

        var utilization = new UtilizationReading(
            UtilizationStates.Ok, now, now, [new UtilizationLimit("session", "Session", 100, now.AddHours(1))], []);

        var attention = new AttentionDto(
            Reviews: rows.Select(i => new ReviewDto($"E2E-{i}", "A review", "task", "https://example.invalid/pull/" + i)).ToList(),
            InReviewWithoutPullRequest: 0,
            Questions: rows.Select(i => new QuestionDto(i, $"E2E-{i}", "A question", "Which?", "e2e", now, null, [])).ToList(),
            Conflicts: [],
            TrunkBuilds: rows.Select(i => new TrunkBuildDto(
                i, "origin", "example/repo", "main", "0000000", now, "failing", [], now, "e2e", "e2e", null)).ToList(),
            Deadlocked: rows.Select(i => new DeadlockedDto($"E2E-{i}", "A deadlock", "task", "Waits on itself.")).ToList());

        await FulfilAsync(context, "**/api/utilization", utilization);
        await FulfilAsync(context, "**/api/attention", attention);
    }

    private static Task FulfilAsync<T>(IBrowserContext context, string pattern, T body) =>
        context.RouteAsync(pattern, route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(body, Web),
        }));
}
