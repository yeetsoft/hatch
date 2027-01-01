using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3306: at the phone profile (<c>iPhone 14 Pro</c>, headless WebKit) the
/// board's controls are one line, the search box and <b>Filters</b>, and
/// everything else is one press away. On a board in its full state - three
/// projects, one of them paused and in scope, the tab scoped to it and one
/// other, a filter set, and one runner of the caller's own that is running (so
/// the button reads Pause): closed, every control above the first column sits on one of two lines - the
/// bar's, and the search box's - and Pause is not drawn; pressed, Pause, the
/// work queue and the view switch are, each with its name in words; pressed
/// again, it closes. With the filter set, the closed line tints <b>Filters</b>
/// and draws <c>N of M</c> beside it. <c>&gt;queue</c> opens the queue's dialog with the section
/// still closed. Skipped where WebKit is not installed or is frozen, the same
/// as <see cref="BoardRendersPhoneTests"/>.
/// </summary>
public class BoardOneLinePhoneTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Toggle = "button.hatch-board-filters-toggle";
    private const string Section = ".hatch-board-filters-more";
    private const string Pause = "button[aria-label=\"Pause\"]";
    private const string Queue = "button.hatch-queue-control";
    private const string ViewSwitch = "button.hatch-board-view-toggle";
    private const string StackedBoard = ".hatch-board--stacked";
    private const string QueueDialog = "[role=\"dialog\"]:has-text(\"The work queue\")";

    /// <summary>The driver is not an installed app: answer the media query that says it is.</summary>
    private const string InstalledScript = """
        const real = window.matchMedia.bind(window);
        window.matchMedia = (q) => q.includes('display-mode: standalone')
          ? { matches: true, media: q, addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {} }
          : real(q);
        """;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Every control drawn above the first column, grouped into lines by where
    /// their middles sit. Run in the page: a control inside a <c>hidden</c>
    /// section has no box, and one under <c>visibility: hidden</c> or a closed
    /// menu is not visible, so neither is counted - which is the point.
    /// </summary>
    private const string MeasureLinesScript = """
        () => {
          const limit = document.querySelector('.hatch-column').getBoundingClientRect().top;
          const name = (e) => (e.getAttribute('aria-label') || e.textContent || e.placeholder || e.tagName).trim().slice(0, 30);
          const controls = [...document.querySelectorAll('button, a[href], input, select, summary, [role="button"]')]
            .map((e) => ({ e, r: e.getBoundingClientRect() }))
            .filter(({ e, r }) => e.checkVisibility({ checkVisibilityCSS: true, checkOpacity: true })
              && r.width > 0 && r.height > 0 && r.bottom <= limit + 1)
            .map(({ e, r }) => ({ name: name(e), mid: r.top + r.height / 2, left: r.left, right: r.right, top: r.top, bottom: r.bottom }))
            .sort((a, b) => a.mid - b.mid);
          const lines = [];
          for (const c of controls) {
            const line = lines.find((l) => Math.abs(l.mid - c.mid) <= 8);
            if (line) line.controls.push(c);
            else lines.push({ mid: c.mid, controls: [c] });
          }
          return { innerWidth: window.innerWidth, scrollWidth: document.scrollingElement.scrollWidth, lines };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBoardsControls_AreOneLineOnAPhone_AndTheRestIsBehindFilters()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BoardOneLinePhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using (var http = new HttpClient { BaseAddress = new Uri(baseUrl) })
            {
                await deadline.BoundAsync("filing the first project", () => FileProjectAsync(http, "ONE", "Alpha"));
                await deadline.BoundAsync("filing the second project", () => FileProjectAsync(http, "TWO", "Beta"));
                await deadline.BoundAsync("filing the third project", () => FileProjectAsync(http, "THREE", "Gamma"));

                var projects = (await http.GetFromJsonAsync<List<ProjectDto>>("/api/projects", Web))!;
                var one = projects.Single(p => p.Key == "ONE");
                var two = projects.Single(p => p.Key == "TWO");
                var three = projects.Single(p => p.Key == "THREE");

                // One project paused. Scoping to every project is the same as no scope (knownKeys in lib/scope.ts), hence the third.
                using (var paused = await http.PutAsJsonAsync($"/api/projects/{one.Id}/priority", new ProjectPriorityWriteRequest("paused"), Web))
                {
                    var text = await paused.Content.ReadAsStringAsync();
                    Assert.True(paused.IsSuccessStatusCode, $"PUT priority answered {(int)paused.StatusCode}: {text}");
                }

                foreach (var (project, title) in new[]
                {
                    (one, "Alpha card 1"), (one, "Alpha card 2"), (one, "Alpha card 3"),
                    (two, "Beta card 1"), (two, "Beta card 2"),
                    (three, "Gamma card"),
                })
                {
                    using var response = await http.PostAsJsonAsync(
                        "/api/issues", new IssueCreateRequest(project.Id, "task", title, null, null, null, null), Web);
                    Assert.True(response.IsSuccessStatusCode, $"POST /api/issues answered {(int)response.StatusCode}");
                }
            }

            // The scope is the URL's: the paused project and one other, leaving the third out.
            // The closed health strip row has its own case (BoardHealthStripPhoneTests) and arrives on a read a moment
            // after the first paint, so measuring the lines with it drawn is a race. Store it hidden (lib/boardStrip.ts).
            await harness.OpenAsync(deadline, baseUrl, "/?scope=ONE,TWO", async context =>
            {
                await StubARunningRunner(context);
                await context.AddInitScriptAsync("localStorage.setItem('hatch.board.strip.shown', 'false');");
            });
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-card");
            Assert.True(
                await page.Locator("button.hatch-menu__trigger[aria-label^=\"Projects in scope\"]").CountAsync() > 0,
                "the project trigger is not in the bar");
            Assert.Equal(0, await page.Locator(".hatch-card:has-text(\"Gamma card\")").CountAsync());

            // The filter: Filters is tinted and the count is drawn beside it.
            var untinted = await ToggleBackgroundAsync(harness, deadline);
            await harness.SearchBoardAsync(deadline, "Alpha");
            await harness.WaitForVisibleAsync(deadline, ".hatch-filter-count");
            // The Alpha cards of a paused project match only once the parked cards are read.
            await deadline.BoundAsync("waiting for the parked matches", () => Assertions.Expect(page.Locator(".hatch-filter-count"))
                .ToHaveTextAsync(new Regex("^3 of "), new() { Timeout = 20_000 }));
            // The tint is a transition, so the first frame after the count appears is still the old colour.
            await harness.WaitForFunctionAsync(deadline, "waiting for Filters' tint to settle",
                "(was) => getComputedStyle(document.querySelector('button.hatch-board-filters-toggle')).backgroundColor !== was",
                untinted);
            var filtered = await harness.EvaluateAsync<JsonElement>(deadline, "reading the filter's count beside Filters",
                """
                () => {
                  const t = document.querySelector('button.hatch-board-filters-toggle');
                  const c = document.querySelector('.hatch-filter-count');
                  const tr = t.getBoundingClientRect();
                  const cr = c.getBoundingClientRect();
                  return {
                    lit: t.classList.contains('hatch-facet--lit'),
                    background: getComputedStyle(t).backgroundColor,
                    count: c.textContent.trim(),
                    toggleMid: tr.top + tr.height / 2,
                    countMid: cr.top + cr.height / 2,
                    toggleLeft: tr.left,
                    countRight: cr.right,
                  };
                }
                """);
            output.WriteLine($"filter: before {untinted}, after {filtered}");
            Assert.True(filtered.GetProperty("lit").GetBoolean(), $"Filters is not lit with a filter set: {filtered}");
            Assert.NotEqual(untinted, filtered.GetProperty("background").GetString());
            // Three Alpha cards match; the total is the board as drawn (5 in scope, 6 if the scope does not narrow the count), so only the match count is pinned.
            Assert.Matches(@"^3 of \d+$", filtered.GetProperty("count").GetString()!);
            Assert.True(
                Math.Abs(filtered.GetProperty("countMid").GetDouble() - filtered.GetProperty("toggleMid").GetDouble()) <= 8,
                $"the count is not on Filters' line: {filtered}");
            Assert.True(
                filtered.GetProperty("countRight").GetDouble() <= filtered.GetProperty("toggleLeft").GetDouble() + 0.5,
                $"the count is not beside Filters, before it: {filtered}");

            // Closed: the toggle says so, and only the bar's line and the search box's are drawn.
            await harness.WaitForVisibleAsync(deadline, Toggle);
            Assert.Equal("false", await page.Locator(Toggle).GetAttributeAsync("aria-expanded"));
            Assert.True(await page.Locator(Section).GetAttributeAsync("hidden") is not null, "the section is not hidden while closed");

            var closed = await MeasureLinesAsync(harness, deadline);
            output.WriteLine($"closed: {closed}");
            output.WriteLine("closed: " + await harness.ScreenshotAsync(deadline, "one-line-closed"));
            Assert.True(closed.GetProperty("scrollWidth").GetInt32() <= closed.GetProperty("innerWidth").GetInt32(), $"the board scrolls sideways: {closed}");

            var lines = closed.GetProperty("lines").EnumerateArray().ToList();
            Assert.True(lines.Count <= 2, $"the controls above the board sit on {lines.Count} lines, not two: {closed}");

            var searchLine = lines[^1];
            var onSearchLine = searchLine.GetProperty("controls").EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
            Assert.Equal(["Search the board", "Filters"], onSearchLine);
            var controls = searchLine.GetProperty("controls").EnumerateArray().ToList();
            Assert.True(
                controls[1].GetProperty("right").GetDouble() > controls[0].GetProperty("right").GetDouble(),
                $"Filters is not at the right end of the line: {closed}");

            Assert.False(await harness.IsVisibleAsync(deadline, Pause), "Pause is drawn while the section is closed");
            Assert.False(await harness.IsVisibleAsync(deadline, Queue), "the work queue's button is drawn while the section is closed");
            Assert.False(await harness.IsVisibleAsync(deadline, ViewSwitch), "the view switch is drawn while the section is closed");
            Assert.Equal(0, await page.Locator(".hatch-go-to-work-note:visible").CountAsync());

            // The search box still has focus from the filter step, and a slash typed in a field is a slash (lib/shortcuts.ts isTypingTarget).
            await harness.EvaluateAsync<bool>(deadline, "dropping focus from the search box", "() => { document.activeElement?.blur(); return true; }");

            // The queue opens with the section closed.
            await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, ".hatch-omni-input");
            await deadline.BoundAsync("typing >queue", () => page.Locator(".hatch-omni-input").FillAsync(">queue"));
            await deadline.BoundAsync("running >queue", () => page.Keyboard.PressAsync("Enter"));
            await harness.WaitForVisibleAsync(deadline, QueueDialog);
            Assert.Equal("false", await page.Locator(Toggle).GetAttributeAsync("aria-expanded"));
            output.WriteLine("queue with the section closed: " + await harness.ScreenshotAsync(deadline, "one-line-queue"));
            await deadline.BoundAsync("closing the queue", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, QueueDialog);

            // Pressed: the section opens with Pause, the queue and the view switch, the queue named in words.
            await harness.ClickAsync(deadline, Toggle);
            await harness.WaitForVisibleAsync(deadline, Pause);
            Assert.Equal("true", await page.Locator(Toggle).GetAttributeAsync("aria-expanded"));
            Assert.True(await harness.IsVisibleAsync(deadline, Queue), "the work queue's button is not drawn once Filters is pressed");
            Assert.True(await harness.IsVisibleAsync(deadline, ViewSwitch), "the view switch is not drawn once Filters is pressed");
            Assert.Equal("Work queue", (await page.Locator($"{Queue} .hatch-control-name").InnerTextAsync()).Trim());
            Assert.Equal("Health strip", (await page.Locator("button.hatch-health-toggle .hatch-control-name").InnerTextAsync()).Trim());

            var open = await MeasureLinesAsync(harness, deadline);
            output.WriteLine($"open: {open}");
            output.WriteLine("open: " + await harness.ScreenshotAsync(deadline, "one-line-open"));
            Assert.True(open.GetProperty("scrollWidth").GetInt32() <= open.GetProperty("innerWidth").GetInt32(), $"the board scrolls sideways with Filters open: {open}");

            // Pressed again: closed.
            await harness.ClickAsync(deadline, Toggle);
            await harness.WaitForHiddenAsync(deadline, Pause);
            Assert.Equal("false", await page.Locator(Toggle).GetAttributeAsync("aria-expanded"));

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
    /// The installed app: its shell is pinned to the screen, the top bar stays put and the
    /// columns scroll under it in a box of their own. With Filters open that box shares the
    /// screen with the section, so the last card must still scroll into view.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnThePinnedBoard_EveryCardScrollsIntoView_WithFiltersOpenOrClosed()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BoardOneLinePhonePinned");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using (var http = new HttpClient { BaseAddress = new Uri(baseUrl) })
            {
                await deadline.BoundAsync("filing a project", () => FileProjectAsync(http, "ONE", "Alpha"));
                var project = await http.GetFromJsonAsync<List<ProjectDto>>("/api/projects", Web);
                for (var i = 1; i <= 14; i++)
                {
                    using var response = await http.PostAsJsonAsync(
                        "/api/issues", new IssueCreateRequest(project!.Single().Id, "task", $"Card number {i}", null, null, null, null), Web);
                    Assert.True(response.IsSuccessStatusCode, $"POST /api/issues answered {(int)response.StatusCode}");
                }

                // Both WIP limits on the two first columns: the note then runs long enough to wrap their heads.
                var statuses = (await http.GetFromJsonAsync<List<StatusDto>>("/api/statuses", Web))!;
                using var wip = await http.PutAsJsonAsync("/api/wip", new WipSectionRequest("25", [.. statuses.Take(2).Select(s => s.Id)], "25"), Web);
                Assert.True(wip.IsSuccessStatusCode, $"PUT /api/wip answered {(int)wip.StatusCode}: {await wip.Content.ReadAsStringAsync()}");
            }

            // Standalone is what pins the board (lib/viewport.ts, `pinnedBoard`): the driver is not installed, so say it is.
            await harness.OpenAsync(deadline, baseUrl, "/", async context =>
            {
                await context.AddInitScriptAsync(InstalledScript);
                await StubARunningRunner(context);
            });
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-card");
            Assert.Equal(1, await page.Locator(".hatch-board-page--pinned").CountAsync());
            await harness.WaitForVisibleAsync(deadline, ".hatch-column-wip-note");

            var closed = await MeasurePinnedAsync(harness, deadline);
            output.WriteLine($"pinned, closed: {closed}");
            output.WriteLine("pinned, closed: " + await harness.ScreenshotAsync(deadline, "pinned-closed"));
            AssertReachable(closed, "closed");

            await harness.ClickAsync(deadline, Toggle);
            await harness.WaitForVisibleAsync(deadline, Pause);
            var open = await MeasurePinnedAsync(harness, deadline);
            output.WriteLine($"pinned, open: {open}");
            output.WriteLine("pinned, open: " + await harness.ScreenshotAsync(deadline, "pinned-open"));
            AssertReachable(open, "open");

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
    /// HA-4162: the installed app with a full board saved under the old name opens stacked, and
    /// forgets that entry. A <b>Full board</b> chosen afterwards is kept, with <b>Stacked view</b>
    /// in sight above the columns.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheInstalledApp_ForgetsAnOldSavedView_AndTheFullBoardShowsTheWayBack()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BoardOneLinePhoneSavedView");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using (var http = new HttpClient { BaseAddress = new Uri(baseUrl) })
            {
                await deadline.BoundAsync("filing a project", () => FileProjectAsync(http, "ONE", "Alpha"));
                var project = await http.GetFromJsonAsync<List<ProjectDto>>("/api/projects", Web);
                using var response = await http.PostAsJsonAsync(
                    "/api/issues", new IssueCreateRequest(project!.Single().Id, "task", "A card", null, null, null, null), Web);
                Assert.True(response.IsSuccessStatusCode, $"POST /api/issues answered {(int)response.StatusCode}");
            }

            await harness.OpenAsync(deadline, baseUrl, "/", async context =>
            {
                await context.AddInitScriptAsync(InstalledScript);
                // An init script runs again on every reload, so the old entry is seeded once.
                await context.AddInitScriptAsync(
                    """
                    if (!sessionStorage.getItem('seeded')) {
                      sessionStorage.setItem('seeded', 'true');
                      localStorage.setItem('hatch.board.view', 'full');
                    }
                    """);
                await StubARunningRunner(context);
            });
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-card");
            Assert.Equal(1, await page.Locator(".hatch-board-page--pinned").CountAsync());
            Assert.Equal(1, await page.Locator(StackedBoard).CountAsync());
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the old entry", "() => localStorage.getItem('hatch.board.view') === null"),
                "the old entry is still stored");

            // The pinned page never scrolls, so the board itself is measured.
            var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the stacked board",
                """
                () => {
                  const board = document.querySelector('.hatch-board');
                  return {
                    scrollWidth: board.scrollWidth,
                    clientWidth: board.clientWidth,
                    columns: [...board.querySelectorAll('details.hatch-column')].map((c) => c.getBoundingClientRect().width),
                  };
                }
                """);
            output.WriteLine($"stacked: {measured}");
            output.WriteLine("stacked: " + await harness.ScreenshotAsync(deadline, "saved-view-stacked"));
            var width = measured.GetProperty("clientWidth").GetDouble();
            Assert.True(measured.GetProperty("scrollWidth").GetDouble() <= width, $"the board scrolls sideways: {measured}");
            var columns = measured.GetProperty("columns").EnumerateArray().Select(c => c.GetDouble()).ToList();
            Assert.NotEmpty(columns);
            Assert.All(columns, c => Assert.True(Math.Abs(c - width) <= 1, $"a column is not as wide as the board: {measured}"));

            // A press on the head of the column holding the card closes it, and another opens it.
            var column = page.Locator("details.hatch-column:has(.hatch-card)").First;
            var head = column.Locator("summary.hatch-column-head");
            var card = column.Locator(".hatch-card");
            await deadline.BoundAsync("closing the column", () => head.ClickAsync());
            await deadline.BoundAsync("waiting for the card to hide", () => Assertions.Expect(card).ToBeHiddenAsync());
            await deadline.BoundAsync("opening the column", () => head.ClickAsync());
            await deadline.BoundAsync("waiting for the card", () => Assertions.Expect(card).ToBeVisibleAsync());

            // Chosen after this: the full board is kept over a reload, with the way back above the columns.
            await harness.ClickAsync(deadline, Toggle);
            await harness.ClickAsync(deadline, ViewSwitch);
            await harness.WaitForHiddenAsync(deadline, StackedBoard);
            await harness.ClickAsync(deadline, Toggle);
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ViewSwitch);
            Assert.Equal(0, await page.Locator(StackedBoard).CountAsync());
            Assert.Equal("false", await page.Locator(Toggle).GetAttributeAsync("aria-expanded"));
            Assert.Equal("Stacked view", (await page.Locator(ViewSwitch).InnerTextAsync()).Trim());
            output.WriteLine("full: " + await harness.ScreenshotAsync(deadline, "saved-view-full"));

            await harness.ClickAsync(deadline, ViewSwitch);
            await harness.WaitForVisibleAsync(deadline, StackedBoard);
            await harness.WaitForHiddenAsync(deadline, ViewSwitch);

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
    /// The header stayed put (the page itself does not scroll), the column box has room, no
    /// column is shorter than what it holds or runs into the next, and once the box is scrolled
    /// down to the last card that card is wholly inside the screen.
    /// </summary>
    private static void AssertReachable(JsonElement read, string state)
    {
        Assert.True(read.GetProperty("pageScroll").GetInt32() == 0, $"the page scrolled with Filters {state}: {read}");
        Assert.True(read.GetProperty("barTop").GetDouble() == 0, $"the top bar moved with Filters {state}: {read}");
        Assert.True(read.GetProperty("boxHeight").GetDouble() >= 150, $"the column box is squeezed to {read.GetProperty("boxHeight")}px with Filters {state}: {read}");
        Assert.True(read.GetProperty("canScroll").GetBoolean(), $"the column box does not scroll with Filters {state}: {read}");
        var columns = read.GetProperty("columns").EnumerateArray().ToList();
        Assert.Contains(columns, c => c.GetProperty("open").GetBoolean());
        Assert.Contains(columns, c => !c.GetProperty("open").GetBoolean());
        Assert.All(columns, c => Assert.True(
            c.GetProperty("scrollHeight").GetDouble() <= c.GetProperty("clientHeight").GetDouble() + 1,
            $"a column is shorter than what it holds with Filters {state}: {c}"));
        Assert.All(columns.Zip(columns.Skip(1)), pair => Assert.True(
            pair.First.GetProperty("bottom").GetDouble() <= pair.Second.GetProperty("top").GetDouble() + 0.5,
            $"a column runs into the next with Filters {state}: {pair.First} then {pair.Second}"));
        Assert.True(read.GetProperty("lastBottom").GetDouble() <= read.GetProperty("innerHeight").GetDouble() + 0.5, $"the last card ends below the screen with Filters {state}: {read}");
        Assert.True(read.GetProperty("lastTop").GetDouble() >= read.GetProperty("boxTop").GetDouble() - 0.5, $"the last card is above its box with Filters {state}: {read}");
    }

    private static async Task<JsonElement> MeasurePinnedAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "scrolling the pinned board to its last card",
            """
            () => {
              const box = document.querySelector('.hatch-board--stacked');
              const cards = [...box.querySelectorAll('.hatch-card')].filter((c) => c.checkVisibility());
              // The columns after the card's own sit below it, so the stack's end is not where the last card is.
              box.scrollTop = 0;
              box.scrollTop = Math.ceil(cards[cards.length - 1].getBoundingClientRect().bottom - box.getBoundingClientRect().bottom);
              const last = cards[cards.length - 1].getBoundingClientRect();
              const bar = document.querySelector('header.hatch-topbar').getBoundingClientRect();
              const b = box.getBoundingClientRect();
              return {
                innerHeight: window.innerHeight,
                pageScroll: Math.round(document.scrollingElement.scrollTop),
                barTop: bar.top,
                boxTop: b.top,
                boxHeight: b.height,
                canScroll: box.scrollHeight > box.clientHeight,
                scrolled: box.scrollTop,
                cards: cards.length,
                lastTop: last.top,
                lastBottom: last.bottom,
                columns: [...box.querySelectorAll(':scope > .hatch-column')].map((c) => {
                  const r = c.getBoundingClientRect();
                  return {
                    name: c.querySelector('.hatch-column-name')?.textContent.trim(),
                    open: c.open,
                    top: r.top,
                    bottom: r.bottom,
                    clientHeight: c.clientHeight,
                    scrollHeight: c.scrollHeight,
                  };
                }),
              };
            }
            """);

    private static async Task<string> ToggleBackgroundAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<string>(deadline, "reading Filters' background",
            "() => getComputedStyle(document.querySelector('button.hatch-board-filters-toggle')).backgroundColor");

    private static async Task<JsonElement> MeasureLinesAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "measuring the lines above the board", MeasureLinesScript);

    private static async Task FileProjectAsync(HttpClient http, string key, string name)
    {
        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, name), Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }

    /// <summary>One loop of the caller's own, running, so the button reads Pause and the status line has something to say.</summary>
    private static Task StubARunningRunner(IBrowserContext context)
    {
        var now = DateTimeOffset.UtcNow;
        var runner = new RunnerDto(
            Name: "e2e-loop",
            Kind: "loop",
            FirstSeenAt: now.AddHours(-2),
            LastSeenAt: now,
            ClaimKey: null,
            Line: null,
            LineAt: null,
            State: RunnerStates.Running,
            Under: null,
            MaxRuns: null,
            MaxSpend: null,
            UntilAt: null,
            GoneAfterSeconds: 300,
            Repositories: [],
            Clones: null,
            Mine: null,
            Standing: null,
            Where: null,
            Agent: null,
            Drives: [],
            Tags: [],
            Projects: [],
            For: null,
            CanControl: true,
            ApiKeyId: Guid.NewGuid(),
            Sessions: [],
            Yours: true);

        return context.RouteAsync(new System.Text.RegularExpressions.Regex(@"/api/runners(\?.*)?$"), route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new[] { runner }, Web),
        }));
    }
}
