using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2514's acceptance, driven: on the <c>iPhone 14 Pro</c> descriptor in
/// Chromium, a card that is pressed and held lifts and stays under the finger,
/// the page stands still under it, and letting go over another column moves it.
/// A quick tap still opens the issue, and a swipe scrolls and lifts nothing.
///
/// <para>Playwright's mouse cannot press and hold a touch, so the touches are
/// the Chrome DevTools Protocol's <c>Input.dispatchTouchEvent</c>. That proves
/// the board's sensor path. It does not prove Safari's own gestures, which only
/// an iPhone can; the operator's look is the last word.</para>
/// </summary>
public class BoardTouchDragTests(ITestOutputHelper output)
{
    /// <summary>
    /// The whole case, startup included. A passing case takes about 7 s. The budget plus the harness's 45 s disposal
    /// must stay under CI's 2 minute silence window (<c>--blame-hang-timeout</c>), or a stuck call ends the run as a
    /// host kill instead of failing this case (HA-3414).
    /// </summary>
    private const int CaseBudgetSeconds = 60;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Longer than the board's 300ms lift delay, and then some: the iOS menu comes a beat after the lift.</summary>
    private const int HoldMs = 700;

    /// <summary>How far the lifted card may drift from where the finger has taken it.</summary>
    private const double FollowTolerancePx = 30;

    /// <summary>How long a single read of the page (a box, a style, a scroll position) may take before the case fails, saying where it is.</summary>
    private const int StepTimeoutMs = 10_000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ALiftedCard_StaysUnderTheFinger_AndDropsInAnotherColumn()
    {
        await RunAsync("BoardTouchDragMove", 0, async (harness, deadline, http, cdp, page, projectId) =>
        {
            var board = await BoardAsync(http);
            var source = board.Issues.Single(i => i.Title == "Held card");

            // A column a drop may land in: not one an approver guards, and not one that merges a pull request.
            // The stacked view draws no column drop zones, so the drop is aimed at a card standing in it.
            var target = board.Statuses.OrderBy(s => s.SortOrder).First(s => s.Id != source.StatusId && !s.IsDeferred && !s.IsTerminal && !s.IsProtected && !s.MergesPullRequest);
            var anchor = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(projectId, "task", "Anchor card", null, null, null, null));
            await PostAsync<IssueMoveRequest, IssueDto>(http, $"/api/issues/{anchor.Key}/move", new(target.Id, null, null));
            await harness.GoToAsync(deadline, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            await SettleAsync(page);

            var card = page.Locator(".hatch-card", new() { HasText = "Held card" }).First;
            var anchorCard = page.Locator(".hatch-card", new() { HasText = "Anchor card" }).First;
            await deadline.BoundAsync("waiting for the anchor card", () => anchorCard.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            var from = Centre((await BoundedAsync(page, "reading the held card's box", () => card.BoundingBoxAsync()))!);
            var destination = Centre((await BoundedAsync(page, "reading the anchor card's box", () => anchorCard.BoundingBoxAsync()))!);
            var viewport = await BoundedAsync(page, "reading the viewport height", () => page.EvaluateAsync<double>("() => window.innerHeight"));
            Assert.True(destination.Y < viewport, $"the anchor card's centre ({destination.Y}) is below the {viewport}px screen: the case needs it in view.");
            var scrollBefore = await ScrollAsync(page, "reading the scroll position before the lift");

            await TouchAsync(page, deadline, cdp, "touchStart", from, "lifting touchStart");
            await Task.Delay(HoldMs);

            var preview = page.Locator(".hatch-card-preview");
            await WaitForLiftAsync(page);
            var lifted = Centre((await BoundedAsync(page, "reading the lifted preview's box", () => preview.BoundingBoxAsync()))!);
            await harness.ScreenshotAsync(deadline, "1-lifted");

            // Held still a while longer: no menu, no selection, no scroll, and the card has not gone.
            await Task.Delay(HoldMs);
            Assert.Equal(await ScrollAsync(page, "reading the scroll position while held still"), scrollBefore);
            Assert.Equal("none", await BoundedAsync(page, "reading the card's user-select", () => card.EvaluateAsync<string>("el => getComputedStyle(el).userSelect")));
            Assert.Equal("false", await BoundedAsync(page, "reading the card's draggable attribute", () => card.GetAttributeAsync("draggable")));
            Assert.Equal("", await BoundedAsync(page, "reading the selection", () => page.EvaluateAsync<string>("() => String(getSelection())")));
            Assert.True(await BoundedAsync(page, "reading whether lifting is active", () => page.EvaluateAsync<bool>("() => document.documentElement.classList.contains('hatch-lifting')")));

            const int steps = 8;
            for (var i = 1; i <= steps; i++)
            {
                var finger = (X: from.X + (destination.X - from.X) * i / steps, Y: from.Y + (destination.Y - from.Y) * i / steps);
                await TouchAsync(page, deadline, cdp, "touchMove", finger, $"following touchMove {i} of {steps}");
                await Task.Delay(40);
                var now = Centre((await BoundedAsync(page, "reading the lifted preview's box while following the finger", () => preview.BoundingBoxAsync()))!);
                Assert.InRange(Math.Abs(now.X - lifted.X - (finger.X - from.X)), 0, FollowTolerancePx);
                Assert.InRange(Math.Abs(now.Y - lifted.Y - (finger.Y - from.Y)), 0, FollowTolerancePx);
            }

            // dnd-kit names what is under the finger a frame after it arrives; a person's finger rests longer than a driver's.
            // A few more moves in place, so the board names the card under the finger from more than one frame, then a rest.
            for (var i = 0; i < 3; i++)
            {
                await TouchAsync(page, deadline, cdp, "touchMove", destination, $"resting touchMove {i + 1} of 3");
                await Task.Delay(100);
            }

            await Task.Delay(800);
            await harness.ScreenshotAsync(deadline, "2-over-column");
            await TouchAsync(page, deadline, cdp, "touchEnd", destination, "dropping touchEnd");
            await Task.Delay(1500);
            await harness.ScreenshotAsync(deadline, "3-dropped");

            Assert.Equal(target.Id, (await BoardAsync(http)).Issues.Single(i => i.Key == source.Key).StatusId);
            Assert.Equal(0, await BoundedAsync(page, "counting the lifted previews after the drop", () => preview.CountAsync()));
            Assert.False(await BoundedAsync(page, "reading whether lifting ended", () => page.EvaluateAsync<bool>("() => document.documentElement.classList.contains('hatch-lifting')")));
            var toast = page.Locator(".hatch-confirmation", new() { HasText = source.Key });
            await deadline.BoundAsync("waiting for the undo toast", () => toast.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ALiftedCard_HeldNearTheBottom_ScrollsTheBoard()
    {
        await RunAsync("BoardTouchDragEdge", 8, async (harness, deadline, http, cdp, page, projectId) =>
        {
            var card = page.Locator(".hatch-card", new() { HasText = "Held card" }).First;
            var from = Centre((await BoundedAsync(page, "reading the held card's box", () => card.BoundingBoxAsync()))!);
            var scrollBefore = await ScrollAsync(page, "reading the scroll position before the hold");
            var height = await BoundedAsync(page, "reading the viewport height", () => page.EvaluateAsync<double>("() => window.innerHeight"));

            await TouchAsync(page, deadline, cdp, "touchStart", from, "edge touchStart");
            await Task.Delay(HoldMs);
            await WaitForLiftAsync(page);

            var edge = (X: from.X, Y: height - 12);
            for (var i = 1; i <= 6; i++)
            {
                await TouchAsync(page, deadline, cdp, "touchMove", (from.X, from.Y + (edge.Y - from.Y) * i / 6), $"edge touchMove {i} of 6");
                await Task.Delay(40);
            }

            await Task.Delay(1500);
            var scrolled = await ScrollAsync(page, "reading the scroll position after the hold at the edge");
            await harness.ScreenshotAsync(deadline, "4-at-the-edge");
            await TouchAsync(page, deadline, cdp, "touchEnd", edge, "edge touchEnd");

            Assert.True(scrolled > scrollBefore, $"the board did not scroll under a card held at the bottom edge ({scrollBefore} -> {scrolled}).");
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ATap_OpensTheIssue_AndASwipe_LiftsNothing()
    {
        await RunAsync("BoardTouchDragTap", 8, async (harness, deadline, http, cdp, page, projectId) =>
        {
            // A swipe across the cards: the browser takes it, and nothing lifts.
            var card = page.Locator(".hatch-card", new() { HasText = "Held card" }).First;
            var from = Centre((await BoundedAsync(page, "reading the held card's box", () => card.BoundingBoxAsync()))!);
            // The calls are started together and awaited together, not one by one: the lift timer runs from
            // touch start in the page, and an awaited call can take a good part of its 300ms on a slow runner.
            // Each call is started in the order written, so the moves reach the page right behind the start.
            // The very first move is already past the 8px tolerance: a move that only reaches it cancels nothing.
            var swipe = new List<Task> { TouchAsync(page, deadline, cdp, "touchStart", from, "swipe touchStart") };
            for (var i = 1; i <= 10; i++)
                swipe.Add(TouchAsync(page, deadline, cdp, "touchMove", (from.X, from.Y - 12 * i), $"swipe touchMove {i} of 10"));
            await Task.WhenAll(swipe);

            await Task.Delay(HoldMs);
            Assert.Equal(0, await BoundedAsync(page, "counting the lifted previews after the swipe", () => page.Locator(".hatch-card-preview").CountAsync()));
            await TouchAsync(page, deadline, cdp, "touchEnd", (from.X, from.Y - 120), "swipe touchEnd");
            await Task.Delay(300);
            Assert.DoesNotContain("/issues/", page.Url);

            // A quick tap opens the issue.
            from = Centre((await BoundedAsync(page, "reading the held card's box before the tap", () => card.BoundingBoxAsync()))!);
            // Started together, so the touch is short whatever the runner's speed (see the swipe above).
            await Task.WhenAll(
                TouchAsync(page, deadline, cdp, "touchStart", from, "tap touchStart"),
                TouchAsync(page, deadline, cdp, "touchEnd", from, "tap touchEnd"));
            await BoundedAsync(page, "waiting for the issue page", async () =>
            {
                // Polls the address: WaitForURLAsync can lose a pushState that lands as it starts listening.
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/issues/E2E-1"), new() { Timeout = StepTimeoutMs });
                await Assertions.Expect(page.Locator(".hatch-issue-page")).ToBeVisibleAsync(new() { Timeout = StepTimeoutMs });
                return true;
            });
            await harness.ScreenshotAsync(deadline, "5-tapped");
        });
    }


    private async Task RunAsync(string name, int fillers, Func<E2eHarness, Deadline, HttpClient, ICDPSession, IPage, int, Task> body)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
            await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "Held card", null, null, null, null));
            for (var i = 1; i <= fillers; i++)
                await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", $"Filler card {i}", null, null, null, null));

            // The touches are written down in the page from before its first script, so a card that does not lift
            // can say whether the touch reached it. The listeners are passive: they cannot change how the page takes a touch.
            await harness.OpenAsync(deadline, baseUrl, "/", context => context.AddInitScriptAsync(TouchLogScript));
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.Page!.Locator(".hatch-card", new() { HasText = "Held card" }).First.WaitForAsync(new() { State = WaitForSelectorState.Visible });

            await SettleAsync(harness.Page!);

            var cdp = await harness.NewCdpSessionAsync(deadline);
            await body(harness, deadline, http, cdp, harness.Page!, project.Id);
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
    /// Records every touch event the page receives in <c>window.__touchLog</c>, with when it arrived and whether it
    /// landed on a card. Capture and passive, so it takes nothing from the board's own handling of the touch.
    /// </summary>
    private const string TouchLogScript = """
        (() => {
            const log = window.__touchLog = [];
            for (const type of ['touchstart', 'touchmove', 'touchend', 'touchcancel'])
                window.addEventListener(type, e => {
                    const t = e.changedTouches && e.changedTouches[0];
                    const el = e.target;
                    log.push({
                        type,
                        at: Math.round(performance.now()),
                        onCard: !!(el && el.closest && el.closest('.hatch-card')),
                        x: t ? Math.round(t.clientX) : null,
                        y: t ? Math.round(t.clientY) : null,
                        target: el && el.tagName ? el.tagName.toLowerCase() + (typeof el.className === 'string' && el.className ? '.' + el.className.trim().split(/\s+/).slice(0, 3).join('.') : '') : String(el),
                    });
                }, { capture: true, passive: true });
        })();
        """;

    /// <summary>
    /// Readiness, not an assertion. The board's health row arrives from its own read, after the first card is already
    /// drawn, and pushes every card down by its height: a touch aimed at a card in the meantime lands on the row
    /// instead (seen on a busy machine). So the row is waited for, then fonts and two drawn frames, and only then does
    /// the first touch go.
    /// </summary>
    private static Task SettleAsync(IPage page) =>
        BoundedAsync(page, "letting the board settle", async () =>
        {
            await page.Locator(".hatch-health-row").First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = StepTimeoutMs });
            return await page.EvaluateAsync<bool>(
                "async () => { await document.fonts.ready; await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))); return true; }");
        });

    /// <summary>
    /// Waits <see cref="StepTimeoutMs"/> for the lifted card's preview to show. When it does not, the failure says
    /// what the page was sent: the touches it logged, the held card's box now, and the scroll position. A card that
    /// never lifts is a finding; the touch is not sent again, which would hide it.
    /// </summary>
    private static async Task WaitForLiftAsync(IPage page)
    {
        const string phase = "waiting for the card to lift";
        try
        {
            await page.Locator(".hatch-card-preview").WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = StepTimeoutMs });
        }
        catch (Exception e)
        {
            string seen;
            try
            {
                var state = await page.EvaluateAsync<JsonElement>(
                    """
                    () => {
                        const card = [...document.querySelectorAll('.hatch-card')].find(c => c.textContent.includes('Held card'));
                        const r = card?.getBoundingClientRect();
                        const log = window.__touchLog ?? [];
                        return {
                            now: Math.round(performance.now()),
                            touches: log.length,
                            lastTouches: log.slice(-12),
                            card: r ? { x: Math.round(r.x), y: Math.round(r.y), width: Math.round(r.width), height: Math.round(r.height) } : null,
                            atCardCentre: (() => {
                                const e = r && document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2);
                                return e ? e.tagName.toLowerCase() + (typeof e.className === 'string' && e.className ? '.' + e.className.trim().split(/\s+/).slice(0, 3).join('.') : '') : null;
                            })(),
                            scrollY: window.scrollY,
                            lifting: document.documentElement.classList.contains('hatch-lifting'),
                        };
                    }
                    """).WaitAsync(TimeSpan.FromSeconds(5));
                var started = state.GetProperty("lastTouches").EnumerateArray().Any(t => t.GetProperty("type").GetString() == "touchstart");
                seen = (state.GetProperty("touches").GetInt32() == 0
                        ? "the page received no touch event at all (the touch did not reach it)"
                        : started ? "the page received touchstart" : "the page received touch events but no touchstart in the last 12")
                    + $"; page state: {state.GetRawText()}";
            }
            catch (Exception read)
            {
                seen = $"the page could not be read ({read.GetType().Name}), so whether the touch reached it is unknown";
            }

            var outcome = e is TimeoutException ? $"did not finish inside its {StepTimeoutMs / 1000} s bound" : $"failed ({e.GetType().Name}: {e.Message})";
            throw new Xunit.Sdk.XunitException($"'{phase}' {outcome}: the page is at {page.Url}; {seen}.", e);
        }
    }

    private static (double X, double Y) Centre(LocatorBoundingBoxResult box) => (box.X + box.Width / 2, box.Y + box.Height / 2);

    private static Task<double> ScrollAsync(IPage page, string phase) =>
        BoundedAsync(page, phase, () => page.EvaluateAsync<double>(
            "() => window.scrollY + [...document.querySelectorAll('*')].reduce((n, el) => n + (el.scrollHeight > el.clientHeight && /auto|scroll/.test(getComputedStyle(el).overflowY) ? el.scrollTop : 0), 0)"));

    /// <summary>
    /// One touch event, sent through <see cref="E2eHarness.TouchAsync"/> but bounded to <see cref="StepTimeoutMs"/> of its
    /// own, so a send the browser never acknowledges fails the case naming <paramref name="label"/> and the page it was on.
    /// </summary>
    private static Task TouchAsync(IPage page, Deadline deadline, ICDPSession cdp, string type, (double X, double Y) at, string label) =>
        BoundedAsync(page, label, async () =>
        {
            await E2eHarness.TouchAsync(deadline, cdp, type, at);
            return true;
        });

    /// <summary>
    /// Bounds a single read of the page - a box, a style, a scroll position - to <see cref="StepTimeoutMs"/> of its
    /// own, independent of the case's shared <see cref="Deadline"/>: none of these can time out on their own, and the
    /// browser's own response is exactly what a hang (HA-3378) never sends back. A failure names the phase and reads
    /// back whatever page state it still can, with its own short fallback timeout, following
    /// <c>PeckSwitchesListsTests.WaitForListAsync</c>'s shape.
    /// </summary>
    private static async Task<T> BoundedAsync<T>(IPage page, string phase, Func<Task<T>> work)
    {
        try
        {
            return await work().WaitAsync(TimeSpan.FromMilliseconds(StepTimeoutMs));
        }
        catch (Exception e)
        {
            string seen;
            try
            {
                var state = await page.EvaluateAsync<JsonElement>(
                    "() => ({ readyState: document.readyState, lifting: document.documentElement.classList.contains('hatch-lifting'), cards: document.querySelectorAll('.hatch-card').length, previews: document.querySelectorAll('.hatch-card-preview').length })")
                    .WaitAsync(TimeSpan.FromSeconds(5));
                seen = $"document.readyState {state.GetProperty("readyState")}, hatch-lifting {state.GetProperty("lifting")}, {state.GetProperty("cards")} card(s), {state.GetProperty("previews")} preview(s)";
            }
            catch (Exception read)
            {
                seen = $"its state could not be read ({read.GetType().Name})";
            }

            var outcome = e is TimeoutException ? $"did not finish inside its {StepTimeoutMs / 1000} s bound" : $"failed ({e.GetType().Name}: {e.Message})";
            throw new Xunit.Sdk.XunitException($"'{phase}' {outcome}: the page is at {page.Url}, {seen}.", e);
        }
    }

    private static async Task<BoardDto> BoardAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<BoardDto>("/api/board", Web))!;

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
