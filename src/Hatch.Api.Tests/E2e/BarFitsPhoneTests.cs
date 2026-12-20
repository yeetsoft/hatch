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
            await harness.OpenAsync(deadline, baseUrl, "/?scope=ALP,BET,GAM", async context =>
            {
                await StubTheSessionReads(context);
                await FulfilAsync(context, "**/api/peck", new { enabled = true });
                await FulfilAsync(context, "**/api/me/work-sessions/running",
                    new { session = new { startedAt = DateTimeOffset.UtcNow.AddHours(-12), endedAt = (DateTimeOffset?)null } });
            });

            foreach (var (width, height) in new[] { (820, 1180), (1024, 768) })
            {
                await harness.SetViewportAsync(deadline, width, height);
                await harness.WaitForTopBarAsync(deadline);
                await harness.WaitForVisibleAsync(deadline, ".hatch-peck-mark");
                await harness.WaitForVisibleAsync(deadline, ".hatch-clocked-in");
                await harness.WaitForVisibleAsync(deadline, ".hatch-battery");
                await harness.WaitForVisibleAsync(deadline, ".hatch-attention-control.hatch-attention-asking");
                await harness.WaitForVisibleAsync(deadline, E2eHarness.ScopeSelector);
                await harness.WaitForVisibleAsync(deadline, E2eHarness.MenuSelector);

                output.WriteLine($"{width}px: {await harness.ScreenshotAsync(deadline, $"{width}-bar")}");
                violations.AddRange(await CheckNothingOverlapsAsync(harness, deadline, $"{width}px"));

                await harness.ClickAsync(deadline, E2eHarness.MenuSelector);
                await harness.WaitForVisibleAsync(deadline, ".hatch-main-menu a");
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
    /// Every link and button the bar itself draws, outside the menus' panels:
    /// no two overlap and none ends outside the window.
    /// </summary>
    private static async Task<List<string>> CheckNothingOverlapsAsync(E2eHarness harness, Deadline deadline, string where)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the bar's controls", """
            () => ({
              window: window.innerWidth,
              controls: [...document.querySelectorAll('header.hatch-topbar a, header.hatch-topbar button')]
                .filter((e) => !e.closest('.hatch-menu__panel'))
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
    private static async Task<string> FileAnIssueAsync(string baseUrl)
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
