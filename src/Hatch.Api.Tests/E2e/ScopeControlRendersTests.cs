using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-1825's floor, rendered: the topbar's scope control on the desk
/// (Chromium, 1280x800), unscoped and scoped, in both themes, and absent on a
/// one-project install. The script is the one the ticket gives, in order -
/// one project, three projects unscoped, the panel open, the scope walked down
/// to All again, then the dark theme - and every violation across it is
/// collected and asserted together, so one run shows every failure rather than
/// the first.
///
/// <para>Three projects are seeded, not two, because <c>knownKeys</c> in
/// <c>lib/scope.ts</c> turns "every project named" into All: with two, ticking
/// one off and back on could never be told from never having scoped.</para>
///
/// <para>The four screenshots land in the case's artifact directory through
/// <see cref="E2eHarness.ScreenshotAsync"/>; whether the chips read in both
/// themes is the screenshot's call, not an assertion. The phone fact
/// (<see cref="TheScopeControl_RendersOnThePhone"/>, the <c>iPhone 14 Pro</c>
/// WebKit profile) is the same walk: the steps are methods taking the harness,
/// the deadline, the base address and the violation list, with the phone's own
/// steps beside them.</para>
///
/// <para>The control leads the bar on both: after the primary nav on the desk, and
/// on a narrow phone, where the nav is the menu button alone, after that button,
/// as the compact trigger (HA-3305). The bar folds by what it measures
/// (HA-3729), so the phone cases run at 360px, where it is compact. Only
/// <see cref="NavSelector"/> keeps the bar's prefix. <see cref="phone"/> says which
/// of the two a case is, for the steps the two share.</para>
/// </summary>
public class ScopeControlRendersTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    /// <summary>How far apart two vertical centres may sit and still be on one line, in CSS pixels.</summary>
    private const double CentreTolerance = 1;

    /// <summary>How far the board's height arithmetic may be off, in CSS pixels.</summary>
    private const double BoardFitsTolerance = 1;

    /// <summary>The trigger in either state, in the bar on the desk and on the phone: <c>ScopeControl.tsx</c> gives both states the Menu's label as its accessible name (scoped, that is "Projects in scope: " and the names), and no other trigger starts with it.</summary>
    private const string Trigger = "button.hatch-menu__trigger[aria-label^=\"Projects in scope\"]";

    /// <summary>The board page, which exists once the board has loaded.</summary>
    private const string Board = ".hatch-board-page";

    private const string Chip = ".hatch-scope-control__chip";

    /// <summary>HA-2359: the expedited, low and paused projects, beside the trigger.</summary>
    private const string Cluster = ".hatch-scope-cluster";

    private const string Panel = ".hatch-types-panel";

    private const string Row = ".hatch-types-item";

    private const string NavSelector = E2eHarness.TopBar + " .hatch-primary-nav";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Whether this case runs at the phone profile: set first thing by each phone fact, one instance to a fact.</summary>
    private bool phone;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheScopeControl_RendersOnTheDesk()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ScopeControlDesk");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var violations = new List<string>();

            await deadline.BoundAsync("filing the first project", () => FileProjectsAsync(baseUrl, ("AAA", null)));
            await OneProjectDrawsNoControlAsync(harness, deadline, baseUrl, violations);

            await deadline.BoundAsync("filing two more projects", () => FileProjectsAsync(baseUrl, ("BBB", "#2f9e44"), ("CCC", "#d6336c")));
            await UnscopedAsync(harness, deadline, baseUrl, violations);
            await OpenThePanelAsync(harness, deadline, baseUrl, violations);
            await OnlyNarrowsToOneProjectAsync(harness, deadline, baseUrl, violations);
            await WalkTheScopeDownAsync(harness, deadline, baseUrl, violations);
            await DarkAsync(harness, deadline, baseUrl, violations);

            Assert.True(
                violations.Count == 0,
                $"The scope control does not render as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// The same script on the phone (360x660): the compact trigger in the bar, no
    /// strip under it, and the board's height arithmetic. Every shared step
    /// runs unchanged; the phone's own steps sit between them.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheScopeControl_RendersOnThePhone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        phone = true;
        var harness = new E2eHarness("ScopeControlPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var violations = new List<string>();

            await deadline.BoundAsync("filing the first project", () => FileProjectsAsync(baseUrl, ("AAA", null)));
            await OneProjectDrawsNoControlAsync(harness, deadline, baseUrl, violations);
            await harness.SetViewportAsync(deadline, 360, 660);

            await deadline.BoundAsync("filing two more projects", () => FileProjectsAsync(baseUrl, ("BBB", "#2f9e44"), ("CCC", "#d6336c")));
            await UnscopedOnThePhoneAsync(harness, deadline, baseUrl, violations);
            await OpenThePanelAsync(harness, deadline, baseUrl, violations);
            await PanelFitsTheScreenAsync(harness, deadline, baseUrl, violations);
            await WalkTheScopeDownAsync(harness, deadline, baseUrl, violations);
            await ScopedOnThePhoneAsync(harness, deadline, baseUrl, violations);
            await DarkAsync(harness, deadline, baseUrl, violations);

            Assert.True(
                violations.Count == 0,
                $"The scope control does not render as asked on the phone ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// HA-2358: an owner's row carries an up arrow, a down arrow and a pause button,
    /// each filled at the project's own level and outlined otherwise, and a
    /// press flips the level at once, with no reload. <c>FileProjectsAsync</c>
    /// makes the local person owner of everything it files, so every row here
    /// is an owner's row.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheScopeControl_ExpeditesAndPausesOnTheDesk()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ScopeControlLevelsDesk");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var violations = new List<string>();

            await deadline.BoundAsync("filing the four projects and their levels", () => FileLeveledProjectsAsync(baseUrl));
            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForTopBarAsync(deadline);
            await ClusterAsync(harness, deadline, violations, "desk", "light", scoped: false);
            await harness.GoToAsync(deadline, "?scope=AAA");
            await harness.WaitForTopBarAsync(deadline);
            await ClusterAsync(harness, deadline, violations, "desk", "light", scoped: true);
            await OwnerLevelsAsync(harness, deadline, violations, "desk");
            await DarkLevelsAsync(harness, deadline, violations, "desk");
            await DarkClusterAsync(harness, deadline, violations, "desk");

            Assert.True(
                violations.Count == 0,
                $"the scope control's levels do not render as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>The same script on the phone (360x660): the compact trigger carries the glyphs, and no cluster is drawn.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheScopeControl_ExpeditesAndPausesOnThePhone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        phone = true;
        var harness = new E2eHarness("ScopeControlLevelsPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var violations = new List<string>();

            await deadline.BoundAsync("filing the four projects and their levels", () => FileLeveledProjectsAsync(baseUrl));
            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.SetViewportAsync(deadline, 360, 660);
            await harness.WaitForTopBarAsync(deadline);
            await ClusterAsync(harness, deadline, violations, "phone", "light", scoped: false);
            await harness.GoToAsync(deadline, "?scope=AAA");
            await harness.WaitForTopBarAsync(deadline);
            await ClusterAsync(harness, deadline, violations, "phone", "light", scoped: true);
            await OwnerLevelsAsync(harness, deadline, violations, "phone");
            await DarkLevelsAsync(harness, deadline, violations, "phone");
            await DarkClusterAsync(harness, deadline, violations, "phone");

            Assert.True(
                violations.Count == 0,
                $"the scope control's levels do not render as asked on the phone ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// HA-2359: the cluster beside the trigger. Filed as AAA normal, BBB
    /// expedited, CCC paused and DDD low, so one pill leads each run. Reads the trigger and
    /// the cluster and checks the cluster is the trigger's sibling, beside it on
    /// the desk, that each run is titled and led by its glyph, that the pills
    /// carry their project's colour, that the trigger carries the glyphs before
    /// its caret, and that pressing one opens the panel. The phone draws no
    /// cluster at all (<see cref="CompactTriggerAsync"/>), and the board must
    /// still fit under the bar alone.
    /// </summary>
    private async Task ClusterAsync(
        E2eHarness harness, Deadline deadline, List<string> violations, string profile, string theme, bool scoped)
    {
        var state = $"{profile}, {theme}, {(scoped ? "scoped" : "unscoped")}";
        await harness.WaitForVisibleAsync(deadline, Trigger);

        if (profile == "phone")
        {
            await CompactTriggerAsync(harness, deadline, violations, state);
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"cluster-{profile}-{theme}-{(scoped ? "scoped" : "unscoped")}")}");
            await BoardFitsAsync(harness, deadline, $"cluster, {state}", violations);
            await PressTheTriggerGlyphAsync(harness, deadline, state);
            return;
        }

        await harness.WaitForVisibleAsync(deadline, Cluster);

        var m = await ReadClusterAsync(harness, deadline);
        output.WriteLine($"--- cluster, {state}: {m}");
        CheckCluster(m, ["BBB"], ["DDD"], ["CCC"], violations, state);
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"cluster-{profile}-{theme}-{(scoped ? "scoped" : "unscoped")}")}");

        await PressTheTriggerGlyphAsync(harness, deadline, state);
    }

    /// <summary>
    /// The dark theme, after AAA was expedited by the arrow: two expedited
    /// pills, so the overlap can be read, then an owner's x on BBB's pill sets
    /// BBB back to normal with no reload and the pill goes.
    /// </summary>
    private async Task DarkClusterAsync(E2eHarness harness, Deadline deadline, List<string> violations, string profile)
    {
        var state = $"{profile}, dark";

        // The x on a pill is the desk's: the phone draws no pill, and its way back to normal is the
        // panel's own row, which OwnerLevelsAsync already pressed.
        if (profile == "phone")
        {
            await harness.WaitForVisibleAsync(deadline, Trigger);
            await CompactTriggerAsync(harness, deadline, violations, state);
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"cluster-{profile}-dark")}");
            return;
        }

        await harness.WaitForVisibleAsync(deadline, Cluster);

        var m = await ReadClusterAsync(harness, deadline);
        output.WriteLine($"--- cluster, {state}: {m}");
        CheckCluster(m, ["AAA", "BBB"], ["DDD"], ["CCC"], violations, state);
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"cluster-{profile}-dark")}");

        var pills = m.GetProperty("groups")[0].GetProperty("pills");
        if (pills.GetArrayLength() == 2 && pills[1].GetProperty("left").GetDouble() >= pills[0].GetProperty("right").GetDouble() - Tolerance)
            violations.Add($"{state}: the second pill does not overlap the first");

        await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = 1; return true; }");
        // The x is held at no width until its pill is hovered or focused, and a click waits for it to be seen.
        await harness.EvaluateAsync<bool>(
            deadline,
            "focusing BBB's x",
            "() => { document.querySelector('.hatch-scope-cluster button[aria-label=\"Set BBB back to normal\"]').focus(); return true; }");
        await harness.ClickAsync(deadline, "button[aria-label=\"Set BBB back to normal\"]");
        await harness.WaitForFunctionAsync(
            deadline,
            "waiting for BBB's pill to go",
            "() => !document.querySelector('button[aria-label=\"Set BBB back to normal\"]') && !!document.querySelector('button[aria-label=\"Set AAA back to normal\"]')");

        var reload = await harness.EvaluateAsync<JsonElement>(deadline, "reading the reload marker", "() => window.__noReload ?? null");
        if (reload.ValueKind != JsonValueKind.Number || reload.GetInt32() != 1)
            violations.Add($"{state}: pressing the x reloaded the page (window.__noReload is gone)");

        var after = await ReadClusterAsync(harness, deadline);
        output.WriteLine($"--- cluster, {state}, after the x: {after}");
        CheckCluster(after, ["AAA"], ["DDD"], ["CCC"], violations, $"{state}, after the x");
    }

    /// <summary>
    /// HA-3305: the phone's trigger sits in the bar, draws no cluster anywhere on
    /// the page, still carries both glyphs inside it before its caret, keeps the
    /// name that says it is the scope control, and does not wrap or leave the
    /// screen.
    /// </summary>
    private async Task CompactTriggerAsync(E2eHarness harness, Deadline deadline, List<string> violations, string state)
    {
        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "reading the compact trigger",
            $$"""
            () => {
              const trigger = document.querySelector('{{Trigger}}');
              const glyphs = [...trigger.querySelectorAll('.hatch-scope-control__trigger-glyph')];
              const caret = trigger.querySelector('.hatch-menu__caret');
              const r = trigger.getBoundingClientRect();
              return {
                clusters: document.querySelectorAll('{{Cluster}}').length,
                pills: document.querySelectorAll('.hatch-scope-cluster__pill').length,
                inBar: trigger.closest('{{E2eHarness.TopBar}}') !== null,
                triggerGlyphs: glyphs.length,
                glyphsBeforeCaret: glyphs.every(g => !!(g.compareDocumentPosition(caret) & Node.DOCUMENT_POSITION_FOLLOWING)),
                label: trigger.getAttribute('aria-label'),
                left: r.left,
                right: r.right,
                innerWidth: window.innerWidth,
              };
            }
            """);
        output.WriteLine($"--- compact trigger, {state}: {m}");

        if (m.GetProperty("clusters").GetInt32() != 0 || m.GetProperty("pills").GetInt32() != 0)
            violations.Add($"{state}: the phone draws the cluster of pills");
        if (!m.GetProperty("inBar").GetBoolean()) violations.Add($"{state}: the trigger is not in the top bar");
        if (m.GetProperty("triggerGlyphs").GetInt32() != 3) violations.Add($"{state}: the trigger holds {m.GetProperty("triggerGlyphs").GetInt32()} glyphs, not 3");
        if (!m.GetProperty("glyphsBeforeCaret").GetBoolean()) violations.Add($"{state}: a glyph in the trigger sits after the caret");
        if (!(m.GetProperty("label").GetString() ?? "").StartsWith("Projects in scope", StringComparison.Ordinal))
            violations.Add($"{state}: the trigger's label is \"{m.GetProperty("label").GetString()}\"");
        if (m.GetProperty("left").GetDouble() < -Tolerance || m.GetProperty("right").GetDouble() > m.GetProperty("innerWidth").GetDouble() + Tolerance)
            violations.Add($"{state}: the trigger lies outside the screen");
    }

    /// <summary>A press on the glyph inside the trigger opens the panel like the rest of the button; a second press closes it.</summary>
    private async Task PressTheTriggerGlyphAsync(E2eHarness harness, Deadline deadline, string state)
    {
        await harness.ClickAsync(deadline, $"{Trigger} >> .hatch-scope-control__trigger-glyph >> nth=0");
        await harness.WaitForVisibleAsync(deadline, Panel);
        output.WriteLine($"--- {state}: pressing the glyph in the trigger opened the panel");
        await harness.ClickAsync(deadline, Trigger);
        await harness.WaitForHiddenAsync(deadline, Panel);
    }

    private static Task<JsonElement> ReadClusterAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the cluster",
            $$"""
            () => {
              const box = e => { const r = e.getBoundingClientRect(); return { left: r.left, right: r.right, top: r.top, bottom: r.bottom, height: r.height }; };
              const trigger = document.querySelector('{{Trigger}}');
              const cluster = document.querySelector('{{Cluster}}');
              const glyphs = [...trigger.querySelectorAll('.hatch-scope-control__trigger-glyph')];
              const caret = trigger.querySelector('.hatch-menu__caret');
              return {
                trigger: box(trigger),
                cluster: box(cluster),
                insideTrigger: trigger.contains(cluster),
                siblings: trigger.closest('.hatch-scope-control') === cluster.closest('.hatch-scope-control'),
                triggerGlyphs: glyphs.length,
                glyphsBeforeCaret: glyphs.every(g => !!(g.compareDocumentPosition(caret) & Node.DOCUMENT_POSITION_FOLLOWING)),
                triggerLabel: trigger.getAttribute('aria-label'),
                groups: [...cluster.querySelectorAll('.hatch-scope-cluster__group')].map(g => ({
                  title: g.getAttribute('title'),
                  glyph: !!g.querySelector('.hatch-scope-cluster__glyph svg'),
                  glyphHidden: g.querySelector('.hatch-scope-cluster__glyph').getAttribute('aria-hidden') === 'true',
                  pills: [...g.querySelectorAll('.hatch-scope-cluster__pill')].map(p => ({
                    key: p.childNodes[0].textContent.trim(),
                    color: getComputedStyle(p).backgroundColor,
                    z: getComputedStyle(p).zIndex,
                    clear: p.querySelector('button')?.getAttribute('aria-label') ?? null,
                    ...box(p),
                  })),
                })),
              };
            }
            """);

    private static void CheckCluster(
        JsonElement m, string[] expedited, string[] low, string[] paused, List<string> violations, string state)
    {
        if (m.GetProperty("insideTrigger").GetBoolean()) violations.Add($"{state}: the cluster is inside the trigger button");
        if (!m.GetProperty("siblings").GetBoolean()) violations.Add($"{state}: the cluster is not beside the trigger in the same wrapper");
        if (m.GetProperty("triggerGlyphs").GetInt32() != 3) violations.Add($"{state}: the trigger holds {m.GetProperty("triggerGlyphs").GetInt32()} glyphs, not 3");
        if (!m.GetProperty("glyphsBeforeCaret").GetBoolean()) violations.Add($"{state}: a glyph in the trigger sits after the caret");
        if (!(m.GetProperty("triggerLabel").GetString() ?? "").StartsWith("Projects in scope", StringComparison.Ordinal))
            violations.Add($"{state}: the glyphs changed the trigger's label to \"{m.GetProperty("triggerLabel").GetString()}\"");

        var trigger = m.GetProperty("trigger");
        var cluster = m.GetProperty("cluster");
        if (cluster.GetProperty("left").GetDouble() < trigger.GetProperty("right").GetDouble() - Tolerance)
            violations.Add($"{state}: the cluster does not sit beside the trigger");
        var gap = Math.Abs(
            (cluster.GetProperty("top").GetDouble() + cluster.GetProperty("bottom").GetDouble()) / 2
            - (trigger.GetProperty("top").GetDouble() + trigger.GetProperty("bottom").GetDouble()) / 2);
        if (gap > CentreTolerance) violations.Add($"{state}: the cluster's centre is {gap}px off the trigger's");

        var groups = m.GetProperty("groups");
        if (groups.GetArrayLength() != 3)
        {
            violations.Add($"{state}: {groups.GetArrayLength()} runs in the cluster, not 3");
            return;
        }

        CheckRun(groups[0], "Expedited projects: ", expedited, violations, state);
        CheckRun(groups[1], "Low priority projects: ", low, violations, state);
        CheckRun(groups[2], "Paused projects: ", paused, violations, state);
    }

    private static void CheckRun(JsonElement group, string title, string[] keys, List<string> violations, string state)
    {
        var want = title + string.Join(", ", keys);
        var actual = group.GetProperty("title").GetString();
        if (actual != want) violations.Add($"{state}: a run is titled \"{actual}\", not \"{want}\"");
        if (!group.GetProperty("glyph").GetBoolean() || !group.GetProperty("glyphHidden").GetBoolean())
            violations.Add($"{state}: the run \"{title}\" is not led by a decorative glyph");

        var pills = group.GetProperty("pills");
        var found = pills.EnumerateArray().Select(p => p.GetProperty("key").GetString()).ToArray();
        if (!found.SequenceEqual(keys)) violations.Add($"{state}: the run \"{title}\" has pills {string.Join(", ", found)}, not {string.Join(", ", keys)}");

        for (var i = 0; i < pills.GetArrayLength(); i++)
        {
            var pill = pills[i];
            var key = pill.GetProperty("key").GetString();
            if (pill.GetProperty("color").GetString() is null or "" or "rgba(0, 0, 0, 0)")
                violations.Add($"{state}: {key}'s pill has no colour");
            if (pill.GetProperty("clear").GetString() != $"Set {key} back to normal")
                violations.Add($"{state}: {key}'s pill has the x labelled \"{pill.GetProperty("clear").GetString()}\"");
            if (i > 0 && int.Parse(pills[i - 1].GetProperty("z").GetString()!) <= int.Parse(pill.GetProperty("z").GetString()!))
                violations.Add($"{state}: the pill before {key} does not lie on top of it");
        }
    }

    /// <summary>
    /// Four projects: AAA normal, BBB expedited, CCC paused, DDD low - a colour
    /// apiece so a screenshot can tell them apart at a glance. DDD is filed last
    /// so the first three rows keep their places.
    /// </summary>
    private static async Task FileLeveledProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var aaa = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("AAA", "Project AAA", null));
        var bbb = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("BBB", "Project BBB", "#2f9e44"));
        var ccc = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CCC", "Project CCC", "#d6336c"));

        await PutAsync<ProjectPriorityWriteRequest, ProjectDto>(http, $"/api/projects/{bbb.Id}/priority", new("expedited"));
        await PutAsync<ProjectPriorityWriteRequest, ProjectDto>(http, $"/api/projects/{ccc.Id}/priority", new("paused"));

        var ddd = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("DDD", "Project DDD", "#1c7ed6"));
        await PutAsync<ProjectPriorityWriteRequest, ProjectDto>(http, $"/api/projects/{ddd.Id}/priority", new("low"));
    }

    /// <summary>
    /// Opens the panel and reads each row's glyph states against the
    /// project's own level (AAA normal, BBB expedited, CCC paused, DDD low, all
    /// owned by the local person), then presses AAA's up arrow and its down
    /// arrow and checks each fills at once, with no reload. The down arrow's
    /// press takes AAA straight from expedited to low; the up arrow's takes it
    /// back, so the cluster checks after it still find AAA expedited.
    /// </summary>
    private async Task OwnerLevelsAsync(E2eHarness harness, Deadline deadline, List<string> violations, string profile)
    {
        await harness.ClickAsync(deadline, Trigger);
        await harness.WaitForVisibleAsync(deadline, Panel);

        var before = await ReadLevelsAsync(harness, deadline);
        output.WriteLine($"--- {profile}: levels before a press: {before}");

        CheckLevel(before, 0, "AAA", "false", "false", "false", violations, profile, "before");
        CheckLevel(before, 1, "BBB", "true", "false", "false", violations, profile, "before");
        CheckLevel(before, 2, "CCC", "false", "false", "true", violations, profile, "before");
        CheckLevel(before, 3, "DDD", "false", "true", "false", violations, profile, "before");
        CheckButtonOrder(before, violations, profile);

        await WaitForPanelSettledAsync(harness, deadline);
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"levels-{profile}-light")}");

        var history = await harness.EvaluateAsync<int>(deadline, "reading the history length before a press", "() => history.length");
        // From here a reload would be a failure: the row redraws from the write's own answer, in place.
        await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = 1; return true; }");

        await harness.ClickAsync(deadline, $"{Panel} >> {Row} >> nth=0 >> .hatch-scope-control__level--expedite");
        await harness.WaitForFunctionAsync(
            deadline,
            "waiting for AAA's arrow to read pressed",
            $$"""() => document.querySelector('{{Panel}}')?.querySelectorAll('{{Row}}')[0]?.querySelector('.hatch-scope-control__level--expedite')?.getAttribute('aria-pressed') === 'true'""");

        var after = await ReadLevelsAsync(harness, deadline);
        output.WriteLine($"--- {profile}: levels after pressing AAA's arrow: {after}");
        CheckLevel(after, 0, "AAA", "true", "false", "false", violations, profile, "after the press");

        await harness.ClickAsync(deadline, $"{Panel} >> {Row} >> nth=0 >> .hatch-scope-control__level--deprioritize");
        await harness.WaitForFunctionAsync(
            deadline,
            "waiting for AAA's down arrow to read pressed",
            $$"""() => document.querySelector('{{Panel}}')?.querySelectorAll('{{Row}}')[0]?.querySelector('.hatch-scope-control__level--deprioritize')?.getAttribute('aria-pressed') === 'true'""");

        var down = await ReadLevelsAsync(harness, deadline);
        output.WriteLine($"--- {profile}: levels after pressing AAA's down arrow: {down}");
        CheckLevel(down, 0, "AAA", "false", "true", "false", violations, profile, "after the down arrow");
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"levels-{profile}-after-down-light")}");

        await harness.ClickAsync(deadline, $"{Panel} >> {Row} >> nth=0 >> .hatch-scope-control__level--expedite");
        await harness.WaitForFunctionAsync(
            deadline,
            "waiting for AAA's arrow to read pressed again",
            $$"""() => document.querySelector('{{Panel}}')?.querySelectorAll('{{Row}}')[0]?.querySelector('.hatch-scope-control__level--expedite')?.getAttribute('aria-pressed') === 'true'""");

        var back = await ReadLevelsAsync(harness, deadline);
        CheckLevel(back, 0, "AAA", "true", "false", "false", violations, profile, "after the up arrow from low");

        var historyAfter = await harness.EvaluateAsync<int>(deadline, "reading the history length after a press", "() => history.length");
        if (historyAfter != history)
            violations.Add($"{profile}: pressing AAA's arrow changed history.length from {history} to {historyAfter}");

        var reload = await harness.EvaluateAsync<JsonElement>(deadline, "reading the reload marker", "() => window.__noReload ?? null");
        if (reload.ValueKind != JsonValueKind.Number || reload.GetInt32() != 1)
            violations.Add($"{profile}: pressing AAA's arrow reloaded the page (window.__noReload is gone)");

        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"levels-{profile}-after-press-light")}");
    }

    /// <summary>The dark theme, the panel open again: legibility is the screenshot's own call.</summary>
    private async Task DarkLevelsAsync(E2eHarness harness, Deadline deadline, List<string> violations, string profile)
    {
        await harness.EvaluateAsync<bool>(deadline, "choosing the dark theme", "() => { localStorage.setItem('hatch.theme', 'dark'); return true; }");
        await harness.GoToAsync(deadline, "");
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForVisibleAsync(deadline, Trigger);

        await harness.ClickAsync(deadline, Trigger);
        await harness.WaitForVisibleAsync(deadline, Panel);

        var dark = await ReadLevelsAsync(harness, deadline);
        output.WriteLine($"--- {profile}, dark: levels: {dark}");
        CheckLevel(dark, 0, "AAA", "true", "false", "false", violations, profile, "dark");
        CheckLevel(dark, 1, "BBB", "true", "false", "false", violations, profile, "dark");
        CheckLevel(dark, 2, "CCC", "false", "false", "true", violations, profile, "dark");
        CheckLevel(dark, 3, "DDD", "false", "true", "false", violations, profile, "dark");

        await WaitForPanelSettledAsync(harness, deadline);
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"levels-{profile}-dark")}");
    }

    /// <summary>
    /// Waits out the Menu's own open transition (<c>--transition</c>, 200ms) on
    /// <c>.hatch-menu__panel</c>, the ancestor the opacity fade is actually on -
    /// so a screenshot taken right after a click is not caught mid-fade.
    /// </summary>
    private static Task WaitForPanelSettledAsync(E2eHarness harness, Deadline deadline) =>
        harness.WaitForFunctionAsync(
            deadline,
            "waiting for the panel's open transition to settle",
            $$"""() => getComputedStyle(document.querySelector('{{Panel}}').closest('.hatch-menu__panel')).opacity === '1'""");

    /// <summary>Reads each row's key and its up arrow, down arrow and pause buttons' <c>aria-pressed</c>, in panel order, and the order the three stand in.</summary>
    private static Task<JsonElement> ReadLevelsAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(
            deadline,
            "reading the arrow, down arrow and pause states",
            $$"""
            () => [...document.querySelector('{{Panel}}').querySelectorAll('{{Row}}')].map(row => ({
              key: row.querySelector('.hatch-scope-control__name').textContent.trim().split(' ')[0],
              arrow: row.querySelector('.hatch-scope-control__level--expedite')?.getAttribute('aria-pressed') ?? null,
              down: row.querySelector('.hatch-scope-control__level--deprioritize')?.getAttribute('aria-pressed') ?? null,
              pause: row.querySelector('.hatch-scope-control__level--pause')?.getAttribute('aria-pressed') ?? null,
              order: [...row.querySelectorAll('.hatch-scope-control__level')].map(b => b.className.split('--').pop()).join(','),
            }))
            """);

    private static void CheckLevel(
        JsonElement rows, int index, string key, string arrow, string down, string pause, List<string> violations, string profile, string step)
    {
        var row = rows[index];
        var actualKey = row.GetProperty("key").GetString();
        var actualArrow = row.GetProperty("arrow").GetString();
        var actualDown = row.GetProperty("down").GetString();
        var actualPause = row.GetProperty("pause").GetString();

        if (actualKey != key)
            violations.Add($"{profile}, {step}: row {index} is \"{actualKey}\", not \"{key}\"");
        if (actualArrow != arrow)
            violations.Add($"{profile}, {step}: {key}'s arrow reads aria-pressed=\"{actualArrow}\", not \"{arrow}\"");
        if (actualDown != down)
            violations.Add($"{profile}, {step}: {key}'s down arrow reads aria-pressed=\"{actualDown}\", not \"{down}\"");
        if (actualPause != pause)
            violations.Add($"{profile}, {step}: {key}'s pause reads aria-pressed=\"{actualPause}\", not \"{pause}\"");
    }

    /// <summary>Every row carries its three buttons in the order up arrow, down arrow, pause mark.</summary>
    private static void CheckButtonOrder(JsonElement rows, List<string> violations, string profile)
    {
        foreach (var row in rows.EnumerateArray())
        {
            var order = row.GetProperty("order").GetString();
            if (order != "expedite,deprioritize,pause")
                violations.Add($"{profile}: {row.GetProperty("key").GetString()}'s buttons stand in the order \"{order}\", not up arrow, down arrow, pause");
        }
    }

    private static async Task<TResponse> PutAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PutAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PUT {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    /// <summary>
    /// Look 4. A negative assertion must not pass by outrunning the project
    /// fetch, so the page is held until the fetch has answered and two frames
    /// have been drawn after it.
    /// </summary>
    private async Task OneProjectDrawsNoControlAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        await harness.OpenAsync(deadline, baseUrl, "/");
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForFirstColumnAsync(deadline);

        await harness.WaitForFunctionAsync(
            deadline,
            "waiting for the project fetch to have answered",
            "() => performance.getEntriesByType('resource').some(e => e.name.includes('/api/projects'))");
        await harness.EvaluateAsync<bool>(
            deadline,
            "waiting two frames after the project fetch",
            "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve(true))))");

        var visible = await harness.IsVisibleAsync(deadline, Trigger);
        var title = await TitleAsync(harness, deadline);
        output.WriteLine($"--- one project: trigger visible {visible}, title \"{title}\"");

        if (visible) violations.Add("one project: the scope control is drawn on a one-project install");
        if (title != "Hatch") violations.Add($"one project: the tab title is \"{title}\", not \"Hatch\"");
    }

    /// <summary>Looks 1 and 3 unscoped: beside the nav, quiet, no chip, the plain title.</summary>
    private async Task UnscopedAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        await harness.GoToAsync(deadline, "");
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForVisibleAsync(deadline, Trigger);

        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the unscoped trigger",
            $$"""
            () => {
              const trigger = document.querySelector('{{Trigger}}');
              const nav = document.querySelector('{{NavSelector}}');
              const link = nav.querySelector('.hatch-menu__trigger:not(.hatch-menu__trigger--active)');
              const t = trigger.getBoundingClientRect();
              const n = nav.getBoundingClientRect();
              return {
                triggerCentre: t.top + t.height / 2,
                navCentre: n.top + n.height / 2,
                triggerLeft: t.left,
                navRight: n.right,
                triggerColor: getComputedStyle(trigger).color,
                linkColor: getComputedStyle(link).color,
                text: trigger.textContent.trim(),
                scoped: trigger.classList.contains('hatch-scope-control--scoped'),
                chips: document.querySelectorAll('{{Chip}}').length,
                caret: trigger.querySelectorAll('.hatch-menu__caret').length,
              };
            }
            """);
        var title = await TitleAsync(harness, deadline);
        output.WriteLine($"--- three projects, unscoped: {m}, title \"{title}\"");

        var triggerCentre = m.GetProperty("triggerCentre").GetDouble();
        var navCentre = m.GetProperty("navCentre").GetDouble();
        var triggerLeft = m.GetProperty("triggerLeft").GetDouble();
        var navRight = m.GetProperty("navRight").GetDouble();

        if (Math.Abs(triggerCentre - navCentre) > CentreTolerance)
            violations.Add($"unscoped: the trigger's vertical centre ({triggerCentre}) is not within {CentreTolerance}px of the nav's ({navCentre})");
        if (triggerLeft < navRight - Tolerance)
            violations.Add($"unscoped: the trigger starts at {triggerLeft}, left of the nav's right edge {navRight}");
        if (m.GetProperty("text").GetString() != "All projects" || m.GetProperty("scoped").GetBoolean())
            violations.Add($"unscoped: the trigger reads \"{m.GetProperty("text").GetString()}\" and is not the unscoped one");
        if (m.GetProperty("triggerColor").GetString() != m.GetProperty("linkColor").GetString())
            violations.Add($"unscoped: the trigger's colour {m.GetProperty("triggerColor")} is not a nav link's {m.GetProperty("linkColor")}");
        if (m.GetProperty("chips").GetInt32() != 0)
            violations.Add($"unscoped: {m.GetProperty("chips").GetInt32()} chip(s) drawn with nothing scoped");
        if (m.GetProperty("caret").GetInt32() == 0)
            violations.Add("unscoped: the trigger draws no caret");
        if (title != "Hatch") violations.Add($"unscoped: the tab title is \"{title}\", not \"Hatch\"");

        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "unscoped-light")}");
    }

    /// <summary>
    /// Looks 1 and 3 unscoped, on the phone: no nav entry in the bar, the trigger in
    /// the bar after the menu button and reading All, no strip anywhere, no chip, the
    /// plain title, and the board filling what the bar leaves.
    /// </summary>
    private async Task UnscopedOnThePhoneAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        await harness.GoToAsync(deadline, "");
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForVisibleAsync(deadline, Trigger);

        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the unscoped trigger",
            $$"""
            () => {
              const trigger = document.querySelector('{{Trigger}}');
              const brand = document.querySelector('{{E2eHarness.BrandSelector}}').getBoundingClientRect();
              const t = trigger.getBoundingClientRect();
              return {
                inBar: trigger.closest('{{E2eHarness.TopBar}}') !== null,
                strips: document.querySelectorAll('.hatch-scope-strip').length,
                brandRight: brand.right,
                triggerLeft: t.left,
                triggerHeight: t.height,
                text: trigger.textContent.trim(),
                scoped: trigger.classList.contains('hatch-scope-control--scoped'),
                chips: document.querySelectorAll('{{Chip}}').length,
                caret: trigger.querySelectorAll('.hatch-menu__caret').length,
                nav: document.querySelectorAll('{{NavSelector}} > a, {{NavSelector}} > .hatch-menu:not(:has(.hatch-menu-button))').length,
              };
            }
            """);
        var title = await TitleAsync(harness, deadline);
        output.WriteLine($"--- three projects, unscoped, phone: {m}, title \"{title}\"");

        if (m.GetProperty("nav").GetInt32() != 0)
            violations.Add($"unscoped: {m.GetProperty("nav").GetInt32()} nav entr(ies) in the bar on a narrow phone");
        if (m.GetProperty("strips").GetInt32() != 0)
            violations.Add("unscoped: a strip is drawn under the bar");
        if (!m.GetProperty("inBar").GetBoolean())
            violations.Add("unscoped: the trigger is not in the top bar");
        if (m.GetProperty("triggerLeft").GetDouble() < m.GetProperty("brandRight").GetDouble() - Tolerance)
            violations.Add($"unscoped: the trigger starts at {m.GetProperty("triggerLeft")}, left of the logo's right edge {m.GetProperty("brandRight")}");
        if (m.GetProperty("triggerHeight").GetDouble() < 44 - Tolerance)
            violations.Add($"unscoped: the trigger is {m.GetProperty("triggerHeight")}px high, under 44");
        if (m.GetProperty("text").GetString() != "All" || m.GetProperty("scoped").GetBoolean())
            violations.Add($"unscoped: the trigger reads \"{m.GetProperty("text").GetString()}\" and is not the compact unscoped one");
        if (m.GetProperty("chips").GetInt32() != 0)
            violations.Add($"unscoped: {m.GetProperty("chips").GetInt32()} chip(s) drawn with nothing scoped");
        if (m.GetProperty("caret").GetInt32() == 0)
            violations.Add("unscoped: the trigger draws no caret");
        if (title != "Hatch") violations.Add($"unscoped: the tab title is \"{title}\", not \"Hatch\"");

        await BoardFitsAsync(harness, deadline, "unscoped", violations);

        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "unscoped-light")}");
    }

    /// <summary>
    /// The open panel is wholly on the screen, under the bar, and its rows and Only buttons are a
    /// finger's height. Called straight after <see cref="OpenThePanelAsync"/>, with the panel still open.
    /// </summary>
    private async Task PanelFitsTheScreenAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the panel against the screen",
            $$"""
            () => {
              const scope = document.querySelector('{{Panel}}');
              const panel = scope.getBoundingClientRect();
              return {
                left: panel.left,
                right: panel.right,
                top: panel.top,
                bottom: panel.bottom,
                barBottom: document.querySelector('{{E2eHarness.TopBar}}').getBoundingClientRect().bottom,
                innerWidth: window.innerWidth,
                innerHeight: window.innerHeight,
                rows: [...scope.querySelectorAll('{{Row}}')].map(r => r.getBoundingClientRect().height),
                only: [...scope.querySelectorAll('.hatch-types-only')].map(b => b.getBoundingClientRect().height),
              };
            }
            """);
        output.WriteLine($"--- panel against the screen: {m}");

        if (m.GetProperty("left").GetDouble() < -Tolerance || m.GetProperty("right").GetDouble() > m.GetProperty("innerWidth").GetDouble() + Tolerance)
            violations.Add($"panel: lies at [{m.GetProperty("left")}, {m.GetProperty("right")}], outside [0, {m.GetProperty("innerWidth")}]");
        if (m.GetProperty("top").GetDouble() < m.GetProperty("barBottom").GetDouble() - Tolerance)
            violations.Add($"panel: starts at {m.GetProperty("top")}, above the bar's bottom {m.GetProperty("barBottom")}");
        if (m.GetProperty("bottom").GetDouble() > m.GetProperty("innerHeight").GetDouble() + Tolerance)
            violations.Add($"panel: ends at {m.GetProperty("bottom")}, below the screen's {m.GetProperty("innerHeight")}");
        foreach (var height in m.GetProperty("rows").EnumerateArray().Concat(m.GetProperty("only").EnumerateArray()))
            if (height.GetDouble() < 44 - Tolerance)
                violations.Add($"panel: a row or Only button is {height}px high, under 44");
    }

    /// <summary>
    /// Look 1 scoped, on the phone: a load with a scope, the trigger within the
    /// screen with its chips, and the board's arithmetic again. Called after
    /// <see cref="WalkTheScopeDownAsync"/>, which ends unscoped with the panel
    /// shut, so the strip is measured undisturbed; the theme is still light and
    /// the walk and <see cref="DarkAsync"/> already write the scoped screenshots.
    /// </summary>
    private async Task ScopedOnThePhoneAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        await harness.GoToAsync(deadline, "?scope=AAA,BBB");
        await harness.WaitForVisibleAsync(deadline, Chip);

        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the scoped trigger",
            $$"""
            () => {
              const r = document.querySelector('{{Trigger}}').getBoundingClientRect();
              return { left: r.left, right: r.right, innerWidth: window.innerWidth };
            }
            """);
        output.WriteLine($"--- scoped, phone: {m}");

        var left = m.GetProperty("left").GetDouble();
        var right = m.GetProperty("right").GetDouble();
        var innerWidth = m.GetProperty("innerWidth").GetDouble();
        if (left < -Tolerance || right > innerWidth + Tolerance)
            violations.Add($"scoped: the trigger lies at [{left}, {right}], outside [0, {innerWidth}]");

        await BoardFitsAsync(harness, deadline, "scoped", violations);
    }

    /// <summary>
    /// The board's <c>min-height</c> is <c>100dvh - 48px</c> (<c>App.css</c>): the
    /// bar and the board must add up to the viewport. scrollHeight and clientHeight are logged and not
    /// asserted, since a stacked board can legitimately scroll.
    /// </summary>
    private async Task BoardFitsAsync(E2eHarness harness, Deadline deadline, string state, List<string> violations)
    {
        await harness.WaitForVisibleAsync(deadline, Board);

        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            $"measuring the board's height ({state})",
            $$"""
            () => {
              const raw = getComputedStyle(document.querySelector('{{Board}}')).minHeight;
              const px = parseFloat(raw);
              return {
                barBottom: document.querySelector('{{E2eHarness.TopBar}}').getBoundingClientRect().bottom,
                minHeightRaw: raw,
                minHeight: Number.isFinite(px) ? px : null,
                innerHeight: window.innerHeight,
                scrollHeight: document.documentElement.scrollHeight,
                clientHeight: document.documentElement.clientHeight,
              };
            }
            """);
        output.WriteLine($"--- board fits, {state}: {m}");

        var minHeightRaw = m.GetProperty("minHeightRaw").GetString();
        if (m.GetProperty("minHeight").ValueKind != JsonValueKind.Number)
        {
            violations.Add($"board {state}: the board's min-height is \"{minHeightRaw}\", not a length in pixels");
            return;
        }

        var barBottom = m.GetProperty("barBottom").GetDouble();
        var minHeight = m.GetProperty("minHeight").GetDouble();
        var innerHeight = m.GetProperty("innerHeight").GetDouble();
        if (Math.Abs(barBottom + minHeight - innerHeight) > BoardFitsTolerance)
            violations.Add(
                $"board {state}: bar bottom {barBottom} + board min-height {minHeight} (\"{minHeightRaw}\") " +
                $"is {barBottom + minHeight}, not the viewport's {innerHeight}");
    }

    /// <summary>Look 2, the opening: a row per project, all ticked, the footer All button disabled, the panel on screen.</summary>
    private async Task OpenThePanelAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        await harness.ClickAsync(deadline, Trigger);
        await harness.WaitForVisibleAsync(deadline, Panel);

        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the open panel",
            $$"""
            () => {
              const panel = document.querySelector('{{Panel}}');
              const box = panel.getBoundingClientRect();
              return {
                rows: panel.querySelectorAll('{{Row}}').length,
                checked: [...panel.querySelectorAll('{{Row}} input[type=checkbox]')].map(c => c.checked),
                allDisabled: panel.querySelector('.hatch-types-footer .hatch-filter-clear').disabled,
                left: box.left,
                right: box.right,
                innerWidth: window.innerWidth,
              };
            }
            """);
        output.WriteLine($"--- panel open: {m}");

        if (m.GetProperty("rows").GetInt32() != 3)
            violations.Add($"panel: {m.GetProperty("rows").GetInt32()} row(s), not one per project (3)");
        if (m.GetProperty("checked").EnumerateArray().Any(c => !c.GetBoolean()) || m.GetProperty("checked").GetArrayLength() != 3)
            violations.Add($"panel: not every checkbox is ticked with nothing scoped ({m.GetProperty("checked")})");
        if (!m.GetProperty("allDisabled").GetBoolean())
            violations.Add("panel: the footer All button is enabled with nothing scoped");

        var left = m.GetProperty("left").GetDouble();
        var right = m.GetProperty("right").GetDouble();
        var innerWidth = m.GetProperty("innerWidth").GetDouble();
        if (left < -Tolerance || right > innerWidth + Tolerance)
            violations.Add($"panel: lies at [{left}, {right}], outside [0, {innerWidth}]");

        // From here a reload would be a failure: the scope is written by replace, in place.
        await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = 1; return true; }");
    }

    /// <summary>
    /// HA-2201: each row carries its own Only, the footer carries no global None
    /// beside All (one here means every project, so a None would just be
    /// another All), and a click on a row's Only narrows the scope to that one
    /// project alone, by replace, with the panel left open. Called with the
    /// panel open and every project ticked, and leaves it that way for
    /// <see cref="WalkTheScopeDownAsync"/>.
    /// </summary>
    private async Task OnlyNarrowsToOneProjectAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        var footer = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "reading the footer and the rows' Only buttons",
            $$"""
            () => {
              const panel = document.querySelector('{{Panel}}');
              return {
                footerButtons: [...panel.querySelectorAll('.hatch-types-footer button')].map(b => b.textContent.trim()),
                onlyLabels: [...panel.querySelectorAll('{{Row}} .hatch-types-only')].map(b => b.getAttribute('aria-label')),
              };
            }
            """);
        output.WriteLine($"--- footer and Only buttons: {footer}");

        var footerButtons = footer.GetProperty("footerButtons").EnumerateArray().Select(b => b.GetString()).ToList();
        if (!footerButtons.SequenceEqual(["All"]))
            violations.Add($"only: the footer reads [{string.Join(", ", footerButtons)}], not just [\"All\"] (no global None)");

        var onlyLabels = footer.GetProperty("onlyLabels").EnumerateArray().Select(b => b.GetString()).ToList();
        if (!onlyLabels.SequenceEqual(["Only AAA — Project AAA", "Only BBB — Project BBB", "Only CCC — Project CCC"]))
            violations.Add($"only: the rows' Only buttons read [{string.Join(", ", onlyLabels)}]");

        var history = await harness.EvaluateAsync<int>(deadline, "reading the history length before Only", "() => history.length");

        await harness.ClickAsync(deadline, $"{Panel} >> {Row} >> nth=1 >> .hatch-types-only");
        await WaitForScopeAsync(harness, deadline, "BBB", "BBB - Hatch");
        await CheckScopedAsync(harness, deadline, "only BBB", ["BBB"], history, violations);

        var panelOpen = await harness.IsVisibleAsync(deadline, Panel);
        if (!panelOpen) violations.Add("only: the panel closed on its own click");

        // Back to every project ticked, so the walk that follows starts from the state it expects.
        await EnsurePanelOpenAsync(harness, deadline);
        await harness.ClickAsync(deadline, $"{Panel} >> .hatch-types-footer button:text-is(\"All\")");
        await WaitForScopeAsync(harness, deadline, "", "Hatch");
        await EnsurePanelOpenAsync(harness, deadline);
    }

    /// <summary>Looks 2 and 3: untick down to one project and then to none, the address and the title following each tick, with no reload and no history entry.</summary>
    private async Task WalkTheScopeDownAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        var history = await harness.EvaluateAsync<int>(deadline, "reading the history length", "() => history.length");
        output.WriteLine($"--- history.length before the walk: {history}");

        await UntickAsync(harness, deadline, 2);
        await WaitForScopeAsync(harness, deadline, "AAA,BBB", "AAA, BBB - Hatch");
        await CheckScopedAsync(harness, deadline, "AAA, BBB", ["AAA", "BBB"], history, violations);
        await HintCoversTheWholeTriggerAsync(harness, deadline, "AAA, BBB", "Projects in scope: Project AAA, Project BBB", violations);
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "scoped-light")}");

        // The panel may or may not have stayed open under the tick; the case copes with either.
        await EnsurePanelOpenAsync(harness, deadline);
        await UntickAsync(harness, deadline, 1);
        await WaitForScopeAsync(harness, deadline, "AAA", "AAA - Hatch");
        await CheckScopedAsync(harness, deadline, "AAA", ["AAA"], history, violations);

        await EnsurePanelOpenAsync(harness, deadline);
        await UntickAsync(harness, deadline, 0);
        await WaitForScopeAsync(harness, deadline, "", "Hatch");

        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "reading the unscoped state again",
            $$"""
            () => ({
              hasScope: new URLSearchParams(location.search).has('scope'),
              text: document.querySelector('{{Trigger}}').textContent.trim(),
              chips: document.querySelectorAll('{{Chip}}').length,
              reload: window.__noReload ?? null,
              history: history.length,
            })
            """);
        output.WriteLine($"--- back to All: {m}");

        if (m.GetProperty("hasScope").GetBoolean()) violations.Add("walk: unticking the last project left a scope in the address");
        var allWords = phone ? "All" : "All projects";
        if (m.GetProperty("text").GetString() != allWords)
            violations.Add($"walk: unticking the last project left the trigger reading \"{m.GetProperty("text").GetString()}\", not \"{allWords}\"");
        if (m.GetProperty("chips").GetInt32() != 0)
            violations.Add($"walk: {m.GetProperty("chips").GetInt32()} chip(s) remain after unticking the last project");
        if (m.GetProperty("reload").ValueKind != JsonValueKind.Number || m.GetProperty("reload").GetInt32() != 1)
            violations.Add("walk: the page reloaded back to All (window.__noReload is gone)");
        if (m.GetProperty("history").GetInt32() != history)
            violations.Add($"walk: history.length is {m.GetProperty("history").GetInt32()} after the walk, not {history}: the scope was pushed, not replaced");
    }

    /// <summary>
    /// The hint is the button's own <c>title</c>, so it shows over every part of the
    /// box. A headless screenshot cannot show a native tooltip, so this stands in for
    /// the hover: at each corner (2px in), each edge midpoint and the caret's centre,
    /// the innermost titled element under the point must be the trigger.
    /// </summary>
    private async Task HintCoversTheWholeTriggerAsync(
        E2eHarness harness, Deadline deadline, string step, string words, List<string> violations)
    {
        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            $"probing the trigger's hint ({step})",
            $$"""
            () => {
              window.scrollTo(0, 0);
              const trigger = document.querySelector('{{Trigger}}');
              const r = trigger.getBoundingClientRect();
              const caret = trigger.querySelector('.hatch-menu__caret').getBoundingClientRect();
              const l = r.left + 2, t = r.top + 2, rt = r.right - 2, b = r.bottom - 2;
              const cx = r.left + r.width / 2, cy = r.top + r.height / 2;
              const points = {
                topLeft: [l, t], top: [cx, t], topRight: [rt, t], right: [rt, cy],
                bottomRight: [rt, b], bottom: [cx, b], bottomLeft: [l, b], left: [l, cy],
                caret: [caret.left + caret.width / 2, caret.top + caret.height / 2],
              };
              const missed = Object.entries(points)
                .filter(([, [x, y]]) => document.elementFromPoint(x, y)?.closest('[title]') !== trigger)
                .map(([name, [x, y]]) => {
                  const hit = document.elementFromPoint(x, y);
                  return `${name} (hit <${hit?.tagName.toLowerCase()} class="${hit?.className}">)`;
                });
              return { title: trigger.title, missed };
            }
            """);
        output.WriteLine($"--- hint probe {step}: {m}");

        if (m.GetProperty("title").GetString() != words)
            violations.Add($"hint {step}: the trigger's title is \"{m.GetProperty("title").GetString()}\", not \"{words}\"");
        foreach (var point in m.GetProperty("missed").EnumerateArray())
            violations.Add($"hint {step}: the trigger's own title is not the one under its {point.GetString()} point");
    }

    /// <summary>Look 1 scoped, and the no-reload and replace-not-push claims, at one step of the walk.</summary>
    private async Task CheckScopedAsync(
        E2eHarness harness, Deadline deadline, string step, string[] keys, int history, List<string> violations)
    {
        var m = await harness.EvaluateAsync<JsonElement>(
            deadline,
            $"reading the scoped state ({step})",
            $$"""
            () => ({
              title: document.title,
              chips: [...document.querySelectorAll('{{Chip}}')].map(c => ({ text: c.textContent.trim(), hasMark: c.querySelector('.hatch-project-mark') !== null })),
              more: [...document.querySelectorAll('.hatch-scope-control__more')].map(e => e.textContent.trim()),
              triggerScoped: document.querySelector('{{Trigger}}').classList.contains('hatch-scope-control--scoped'),
              reload: window.__noReload ?? null,
              history: history.length,
            })
            """);
        output.WriteLine($"--- scoped {step}: {m}");

        // The phone's trigger draws the first project in scope as a chip and the others as +N.
        var drawn = phone ? keys.Take(1).ToArray() : keys;
        var more = m.GetProperty("more").EnumerateArray().Select(e => e.GetString()).ToList();
        var wantMore = phone && keys.Length > 1 ? new[] { $"+{keys.Length - 1}" } : [];
        if (!more.SequenceEqual(wantMore))
            violations.Add($"scoped {step}: the +N reads [{string.Join(", ", more)}], not [{string.Join(", ", wantMore)}]");

        var chips = m.GetProperty("chips").EnumerateArray().ToList();
        if (chips.Count != drawn.Length)
            violations.Add($"scoped {step}: {chips.Count} chip(s), not {drawn.Length}");
        else
            for (var i = 0; i < drawn.Length; i++)
            {
                var text = chips[i].GetProperty("text").GetString() ?? "";
                if (text != drawn[i])
                    violations.Add($"scoped {step}: chip {i} reads \"{text}\", not exactly {drawn[i]}");
                if (chips[i].GetProperty("hasMark").GetBoolean())
                    violations.Add($"scoped {step}: chip {i} ({drawn[i]}) draws a project mark inside a same-colour chip");
            }

        if (!m.GetProperty("triggerScoped").GetBoolean())
            violations.Add($"scoped {step}: the trigger does not carry hatch-scope-control--scoped");
        if (m.GetProperty("reload").ValueKind != JsonValueKind.Number || m.GetProperty("reload").GetInt32() != 1)
            violations.Add($"scoped {step}: the page reloaded (window.__noReload is gone)");
        if (m.GetProperty("history").GetInt32() != history)
            violations.Add($"scoped {step}: history.length is {m.GetProperty("history").GetInt32()}, not {history}: the scope was pushed, not replaced");
        if (m.GetProperty("title").GetString() != $"{string.Join(", ", keys)} - Hatch")
            violations.Add($"scoped {step}: the tab title is \"{m.GetProperty("title").GetString()}\"");
    }

    /// <summary>Look 1 in the dark theme: the stored choice, a load with a scope and then one without. Legibility is the screenshots' call.</summary>
    private async Task DarkAsync(E2eHarness harness, Deadline deadline, string baseUrl, List<string> violations)
    {
        // The key and values are THEME_STORAGE_KEY's, in packages/ui/src/theme/themeStore.ts.
        await harness.EvaluateAsync<bool>(deadline, "choosing the dark theme", "() => { localStorage.setItem('hatch.theme', 'dark'); return true; }");

        await harness.GoToAsync(deadline, "?scope=AAA,BBB");
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForVisibleAsync(deadline, Chip);
        var scoped = await VisibleAsync(harness, deadline, Trigger, Chip);
        output.WriteLine($"--- dark, scoped: trigger visible {scoped.trigger}, chip visible {scoped.chip}");
        if (!scoped.trigger || !scoped.chip) violations.Add("dark, scoped: the trigger or its chips are not visible");
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "scoped-dark")}");

        await harness.GoToAsync(deadline, "");
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForVisibleAsync(deadline, Trigger);
        var unscoped = await harness.IsVisibleAsync(deadline, Trigger);
        output.WriteLine($"--- dark, unscoped: trigger visible {unscoped}");
        if (!unscoped) violations.Add("dark, unscoped: the trigger is not visible");
        output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "unscoped-dark")}");
    }

    private static async Task<(bool trigger, bool chip)> VisibleAsync(E2eHarness harness, Deadline deadline, string trigger, string chip) =>
        (await harness.IsVisibleAsync(deadline, trigger), await harness.IsVisibleAsync(deadline, chip));

    private static Task<string> TitleAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string>(deadline, "reading the tab title", "() => document.title");

    /// <summary>Unticks the <paramref name="index"/>th row's checkbox, in the panel as it stands.</summary>
    private static Task UntickAsync(E2eHarness harness, Deadline deadline, int index) =>
        harness.ClickAsync(deadline, $"{Panel} >> {Row} >> nth={index} >> input[type=checkbox]");

    /// <summary>Opens the panel if the last tick closed it; leaves it alone if it stayed open.</summary>
    private static async Task EnsurePanelOpenAsync(E2eHarness harness, Deadline deadline)
    {
        if (await harness.IsVisibleAsync(deadline, Panel)) return;
        await harness.ClickAsync(deadline, Trigger);
        await harness.WaitForVisibleAsync(deadline, Panel);
    }

    /// <summary>
    /// Waits for the address to carry <paramref name="scope"/> (empty for none)
    /// and then for the title to follow it: the tick writes the address first
    /// and the title is an effect of it, so the title is waited for, not raced.
    /// </summary>
    private static async Task WaitForScopeAsync(E2eHarness harness, Deadline deadline, string scope, string title)
    {
        await harness.WaitForFunctionAsync(
            deadline,
            $"waiting for the scope to read \"{scope}\"",
            "expected => (new URLSearchParams(location.search).get('scope') ?? '') === expected",
            scope);
        await harness.WaitForFunctionAsync(
            deadline,
            $"waiting for the title to read \"{title}\"",
            "expected => document.title === expected",
            title);
    }

    /// <summary>Projects filed the way any caller files them with the wall off: the local person may file everything this test files.</summary>
    private static async Task FileProjectsAsync(string baseUrl, params (string Key, string? Color)[] projects)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        foreach (var (key, color) in projects)
            await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new(key, $"Project {key}", color));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
