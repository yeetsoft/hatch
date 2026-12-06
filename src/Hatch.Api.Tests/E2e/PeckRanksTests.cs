using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3025's acceptance, in a real browser: a person drags a row to rank it, by
/// finger, mouse and keyboard, and Hatch has the same order the screen showed.
/// Seeded through the API, as <see cref="PeckListTests"/> does, with twelve
/// invented chores - enough that the foot of the list is below the screen at
/// 390px - and today's line under the fourth.
///
/// <para>After each drop the case reads the rows, reloads and reads them again,
/// then asks <c>GET /api/lists/PECK/full</c> for the order and the line: the
/// screen, the phone's own copy and Hatch have to agree. A counter on the
/// document says a drag is never a tap and a tap still is one.</para>
///
/// <para>Playwright's mouse cannot press and hold a touch, so the touches are the
/// Chrome DevTools Protocol's <c>Input.dispatchTouchEvent</c>
/// (<see cref="E2eHarness.TouchAsync"/>), as <see cref="BoardTouchDragTests"/>
/// sends them. That proves Peck's sensor path; Safari's own gestures only an
/// iPhone shows, and the operator's look is the last word. Chromium only, since
/// the offline case needs Chromium's own switch, as <see cref="PeckOfflineTests"/>.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckRanksTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Row = ".peck-row";

    /// <summary>Longer than the 300ms lift delay, and then some.</summary>
    private const int HoldMs = 600;

    private static readonly string[] Chores =
    [
        "Wash up", "Water plants", "Take out bins", "Sweep the porch",
        "Fold laundry", "Feed the cat", "Change bulbs", "Wipe counters",
        "Mop the hall", "Dust shelves", "Sort recycling", "Rake leaves",
    ];

    /// <summary>Todos placed in this order, the line under the fourth.</summary>
    private const int LineAfter = 4;

    /// <summary>Runs in the page: the list, each chore placed after the one before, and the line under the fourth.</summary>
    private const string SeedScript = """
        async ([key, titles, lineAfter]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const title of titles) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
          }
          for (let i = 0; i < keys.length; i++) {
            statuses.push((await call('PUT', `/api/todos/${keys[i]}/place`, i === 0 ? {} : { afterKey: keys[i - 1] })).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[lineAfter - 1] })).status);
          return { statuses };
        }
        """;

    /// <summary>Runs in the page: the titles of the rows in each section as drawn, how many clicks reached the page, and where it is scrolled.</summary>
    private const string ReadScreenScript = """
        () => {
          const titles = (section) => [...section.querySelectorAll('.peck-row-title')].map((el) => el.textContent);
          const sections = [...document.querySelectorAll('.peck-list-section')];
          return {
            before: titles(sections[0]),
            next: titles(sections[1]),
            clicks: window.__clicks ?? 0,
            scrollY: window.scrollY,
            lifted: document.querySelectorAll('.peck-row--lifted').length,
            lifting: document.documentElement.classList.contains('hatch-lifting'),
            focused: document.activeElement?.dataset?.todo ?? null,
            said: [...document.querySelectorAll('[id^="DndLiveRegion"]')].map((el) => el.textContent).join(' '),
          };
        }
        """;

    /// <summary>Runs in the page: Hatch's own order for the list, and the title the line sits under, '' where it has none.</summary>
    private const string ReadHatchScript = """
        async () => {
          // Never the browser's own copy: this is Hatch's answer now.
          const response = await fetch('/api/lists/PECK/full', { cache: 'no-store' });
          const full = await response.json();
          const placed = full.open.filter((todo) => !todo.inInbox);
          return {
            open: placed.map((todo) => todo.title),
            anchor: placed.find((todo) => todo.key === full.todayAfterKey)?.title ?? '',
          };
        }
        """;

    private const string CountClicksScript = """
        () => {
          window.__clicks = 0;
          // On the body, in the bubbling phase: a click the drag's own sensor swallowed never gets this far, as it never reaches a handler of the page's.
          document.body.addEventListener('click', () => { window.__clicks += 1; });
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AHeldFinger_LiftsARow_AndDropsItAcrossTheLine_AndATapIsStillATap()
    {
        await RunAsync("PeckRanksTouch", async (c) =>
        {
            Assert.Equal(Chores.Take(LineAfter), (await c.ScreenAsync()).Before);
            await c.Page.EvaluateAsync(CountClicksScript);

            // Feed the cat, from the middle of Next, up above every row: across the line, where it lands before it.
            var cat = await c.RowCentreAsync("Feed the cat");
            var top = await c.RowCentreAsync("Wash up");
            await c.HoldAsync(cat);
            var lifted = await c.ScreenAsync();
            output.WriteLine($"lifted: {JsonSerializer.Serialize(lifted)}");
            Assert.Equal(1, lifted.Lifted);
            Assert.True(lifted.Lifting, "the page was not held still under the lifted row");
            Assert.Equal("none", await c.Page.Locator(".peck-row--lifted").EvaluateAsync<string>("el => getComputedStyle(el).userSelect"));
            Assert.Equal(c.ScrollAtStart, lifted.ScrollY);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-1-lifted")}");

            await c.MoveAsync(cat, (top.X, top.Y - 4));
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-2-over-the-top")}");
            await c.ReleaseAsync((top.X, top.Y - 4));

            var order = new[] { "Feed the cat", "Wash up", "Water plants", "Take out bins", "Sweep the porch", "Fold laundry", "Change bulbs", "Wipe counters", "Mop the hall", "Dust shelves", "Sort recycling", "Rake leaves" };
            await c.ExpectAsync("a row dropped across the line", order, LineAfter + 1, anchor: "Sweep the porch");
            var dropped = await c.ScreenAsync();
            Assert.Equal(0, dropped.Lifted);
            Assert.False(dropped.Lifting, "the page was still held after the drop");
            Assert.Equal(0, dropped.Clicks);

            // The row the line sits under, taken down across it: the line steps up to the row above.
            var sweep = await c.RowCentreAsync("Sweep the porch");
            var fold = await c.RowCentreAsync("Fold laundry");
            await c.HoldAsync(sweep);
            await c.MoveAsync(sweep, (fold.X, fold.Y + 4));
            await c.ReleaseAsync((fold.X, fold.Y + 4));
            await c.ExpectAsync(
                "the row under the line taken across it",
                ["Feed the cat", "Wash up", "Water plants", "Take out bins", "Fold laundry", "Sweep the porch", "Change bulbs", "Wipe counters", "Mop the hall", "Dust shelves", "Sort recycling", "Rake leaves"],
                4,
                anchor: "Take out bins");
            Assert.Equal(0, (await c.ScreenAsync()).Clicks);

            // A drop where it started writes nothing: lifted, moved a little, and put down in its own place.
            var before = await c.HatchAsync();
            var bins = await c.RowCentreAsync("Take out bins");
            await c.HoldAsync(bins);
            await c.MoveAsync(bins, (bins.X, bins.Y + 6));
            await c.ReleaseAsync((bins.X, bins.Y + 6));
            await Task.Delay(1500);
            Assert.Equal(before.Open, (await c.HatchAsync()).Open);
            Assert.Equal(0, (await c.ScreenAsync()).Clicks);

            // A tap on a row is still a tap.
            var tap = await c.RowCentreAsync("Wipe counters");
            await E2eHarness.TouchAsync(c.Deadline, c.Cdp, "touchStart", tap);
            await Task.Delay(60);
            await E2eHarness.TouchAsync(c.Deadline, c.Cdp, "touchEnd", tap);
            await Task.Delay(400);
            var tapped = await c.ScreenAsync();
            Assert.Equal(1, tapped.Clicks);
            Assert.Equal(0, tapped.Lifted);
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AHeldFinger_NearTheFoot_ScrollsTheList()
    {
        await RunAsync("PeckRanksScroll", async (c) =>
        {
            var height = await c.Page.EvaluateAsync<double>("() => window.innerHeight");
            var from = await c.RowCentreAsync("Fold laundry");
            await c.HoldAsync(from);

            var edge = (X: from.X, Y: height - 12);
            for (var i = 1; i <= 8; i++)
            {
                await E2eHarness.TouchAsync(c.Deadline, c.Cdp, "touchMove", (from.X, from.Y + (edge.Y - from.Y) * i / 8));
                await Task.Delay(40);
            }

            await Task.Delay(1500);
            var scrolled = (await c.ScreenAsync()).ScrollY;
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-3-at-the-foot")}");
            await E2eHarness.TouchAsync(c.Deadline, c.Cdp, "touchEnd", edge);

            Assert.True(scrolled > c.ScrollAtStart, $"the list did not scroll under a row held at the foot of the screen ({c.ScrollAtStart} -> {scrolled}).");
        }, tall: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AMouse_RanksARow_AtPhoneWidth_InLightAndInDark()
    {
        await RunAsync("PeckRanksMouse", async (c) =>
        {
            await c.Page.EvaluateAsync(CountClicksScript);

            // Light: a row from Next onto the line, which puts it last above it, today.
            var mop = await c.RowCentreAsync("Mop the hall");
            var line = await c.LineCentreAsync();
            await c.Page.Mouse.MoveAsync((float)mop.X, (float)mop.Y);
            await c.Page.Mouse.DownAsync();
            await c.Page.Mouse.MoveAsync((float)mop.X, (float)(mop.Y - 10), new() { Steps = 4 });
            await c.Page.Mouse.MoveAsync((float)line.X, (float)line.Y, new() { Steps = 20 });
            await Task.Delay(400);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-4-mouse-light")}");
            await c.Page.Mouse.UpAsync();
            await c.ExpectAsync(
                "a row dropped on the line, by mouse",
                ["Wash up", "Water plants", "Take out bins", "Sweep the porch", "Mop the hall", "Fold laundry", "Feed the cat", "Change bulbs", "Wipe counters", "Dust shelves", "Sort recycling", "Rake leaves"],
                LineAfter + 1,
                anchor: "Mop the hall");
            Assert.Equal(0, (await c.ScreenAsync()).Clicks);

            // Dark: the last row to the top.
            await EmulateAsync(c, ColorScheme.Dark);
            var rake = await c.RowCentreAsync("Rake leaves");
            var wash = await c.RowCentreAsync("Wash up");
            await c.Page.Mouse.MoveAsync((float)rake.X, (float)rake.Y);
            await c.Page.Mouse.DownAsync();
            await c.Page.Mouse.MoveAsync((float)rake.X, (float)(rake.Y - 10), new() { Steps = 4 });
            await c.Page.Mouse.MoveAsync((float)wash.X, (float)(wash.Y - 4), new() { Steps = 30 });
            await Task.Delay(400);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-5-mouse-dark")}");
            await c.Page.Mouse.UpAsync();
            await c.ExpectAsync(
                "a row dropped at the top, by mouse, in dark",
                ["Rake leaves", "Wash up", "Water plants", "Take out bins", "Sweep the porch", "Mop the hall", "Fold laundry", "Feed the cat", "Change bulbs", "Wipe counters", "Dust shelves", "Sort recycling"],
                LineAfter + 2,
                anchor: "Mop the hall");
            Assert.Equal(0, (await c.ScreenAsync()).Clicks);
            await EmulateAsync(c, ColorScheme.Light);

            // The page fits the phone with a row lifted or not.
            var fit = await c.Page.EvaluateAsync<JsonElement>("() => ({ scroll: document.scrollingElement.scrollWidth, client: document.scrollingElement.clientWidth })");
            Assert.True(fit.GetProperty("scroll").GetInt32() <= fit.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {fit}");
        });

    }

    private static Task EmulateAsync(Case c, ColorScheme scheme) => c.Deadline.BoundAsync($"emulating {scheme}", () => c.Page.EmulateMediaAsync(new() { ColorScheme = scheme }));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheKeyboard_LiftsMovesAndDropsARow_AndEscapePutsItBack()
    {
        await RunAsync("PeckRanksKeyboard", async (c) =>
        {
            // Space lifts, Down moves it five places - through the line - and Space drops it.
            await c.Page.Locator(Row, new() { HasText = "Wash up" }).First.FocusAsync();
            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(200);
            var said = (await c.ScreenAsync()).Said;
            output.WriteLine($"said on lifting: {said}");
            Assert.Contains("Picked up Wash up, 1 of 12, before the line", said);

            for (var i = 0; i < 5; i++)
            {
                await c.Harness.PressKeyAsync(c.Deadline, "ArrowDown");
                await Task.Delay(250);
            }

            said = (await c.ScreenAsync()).Said;
            output.WriteLine($"said on moving: {said}");
            Assert.Contains("Wash up, 5 of 12, after the line", said);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-6-keyboard")}");

            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(500);
            var dropped = await c.ScreenAsync();
            await c.ExpectAsync(
                "a row dropped across the line, by keyboard",
                ["Water plants", "Take out bins", "Sweep the porch", "Fold laundry", "Wash up", "Feed the cat", "Change bulbs", "Wipe counters", "Mop the hall", "Dust shelves", "Sort recycling", "Rake leaves"],
                3,
                anchor: "Sweep the porch");
            Assert.Contains("Dropped Wash up, 5 of 12, after the line", dropped.Said);
            Assert.Equal(await c.KeyOf("Wash up"), dropped.Focused);

            // Escape puts a lifted row back, and writes nothing.
            var kept = await c.HatchAsync();
            await c.Page.Locator(Row, new() { HasText = "Wash up" }).First.FocusAsync();
            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(200);
            await c.Harness.PressKeyAsync(c.Deadline, "ArrowDown");
            await Task.Delay(250);
            await c.Harness.PressKeyAsync(c.Deadline, "ArrowDown");
            await Task.Delay(250);
            await c.Harness.PressKeyAsync(c.Deadline, "Escape");
            await Task.Delay(1500);
            var put = await c.ScreenAsync();
            Assert.Contains("Put back Wash up", put.Said);
            Assert.Equal(["Water plants", "Take out bins", "Sweep the porch"], put.Before);
            Assert.Equal(kept.Open, (await c.HatchAsync()).Open);
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_ADragWorks_AndWaitsInTheQueue()
    {
        await RunAsync("PeckRanksOffline", async (c) =>
        {
            await c.Page.Context.SetOfflineAsync(true);

            var rake = await c.RowCentreAsync("Rake leaves");
            var top = await c.RowCentreAsync("Water plants");
            await c.HoldAsync(rake);
            await c.MoveAsync(rake, (top.X, top.Y - 4));
            await c.ReleaseAsync((top.X, top.Y - 4));

            // At once, with nothing to send it to.
            await Task.Delay(800);
            var order = new[] { "Wash up", "Rake leaves", "Water plants", "Take out bins", "Sweep the porch", "Fold laundry", "Feed the cat", "Change bulbs", "Wipe counters", "Mop the hall", "Dust shelves", "Sort recycling" };
            var shown = await c.ScreenAsync();
            Assert.Equal(order.Take(LineAfter + 1), shown.Before);
            Assert.Equal(order.Skip(LineAfter + 1), shown.Next);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-7-no-signal")}");

            await c.Page.Context.SetOfflineAsync(false);
            await c.ExpectHatchAsync("the queue sent once the signal is back", order, "Sweep the porch");
        });
    }

    /// <summary>What a case holds while it runs: the host, the page on the list, and the touch session.</summary>
    private sealed class Case(E2eHarness harness, Deadline deadline, ICDPSession cdp, ITestOutputHelper output)
    {
        public E2eHarness Harness { get; } = harness;
        public Deadline Deadline { get; } = deadline;
        public ICDPSession Cdp { get; } = cdp;
        public IPage Page => Harness.Page!;
        public double ScrollAtStart { get; set; }

        public async Task<Screen> ScreenAsync() =>
            Read(await Deadline.BoundAsync("reading the screen", () => Page.EvaluateAsync<JsonElement>(ReadScreenScript)));

        private static Screen Read(JsonElement json) => new(
            json.GetProperty("before").EnumerateArray().Select(e => e.GetString()!).ToList(),
            json.GetProperty("next").EnumerateArray().Select(e => e.GetString()!).ToList(),
            json.GetProperty("clicks").GetInt32(),
            json.GetProperty("scrollY").GetDouble(),
            json.GetProperty("lifted").GetInt32(),
            json.GetProperty("lifting").GetBoolean(),
            json.GetProperty("focused").ValueKind == JsonValueKind.Null ? null : json.GetProperty("focused").GetString(),
            json.GetProperty("said").GetString() ?? "");

        public async Task<Hatch> HatchAsync()
        {
            var read = await Deadline.BoundAsync("reading Hatch's list", () => Page.EvaluateAsync<JsonElement>(ReadHatchScript));
            return new(read.GetProperty("open").EnumerateArray().Select(e => e.GetString()!).ToList(), read.GetProperty("anchor").GetString()!);
        }

        public async Task<string?> KeyOf(string title) =>
            await Deadline.BoundAsync("reading a key", () => Page.Locator(Row, new() { HasText = title }).First.GetAttributeAsync("data-todo"));

        public async Task<(double X, double Y)> RowCentreAsync(string title)
        {
            var box = (await Deadline.BoundAsync($"measuring {title}", () => Page.Locator(Row, new() { HasText = title }).First.BoundingBoxAsync()))!;
            return (box.X + box.Width / 2, box.Y + box.Height / 2);
        }

        public async Task<(double X, double Y)> LineCentreAsync()
        {
            var box = (await Deadline.BoundAsync("measuring the line", () => Page.Locator(".peck-today-line").BoundingBoxAsync()))!;
            return (box.X + box.Width / 2, box.Y + box.Height / 2);
        }

        /// <summary>A finger down on <paramref name="at"/> and held still past the lift.</summary>
        public async Task HoldAsync((double X, double Y) at)
        {
            await E2eHarness.TouchAsync(Deadline, Cdp, "touchStart", at);
            await Task.Delay(HoldMs);
            await Deadline.BoundAsync("waiting for the row to lift", () => Page.Locator(".peck-row--lifted").WaitForAsync(new() { State = WaitForSelectorState.Visible }));
        }

        /// <summary>The finger from <paramref name="from"/> to <paramref name="to"/> in small steps, and rested there a moment.</summary>
        public async Task MoveAsync((double X, double Y) from, (double X, double Y) to)
        {
            const int steps = 12;
            for (var i = 1; i <= steps; i++)
            {
                await E2eHarness.TouchAsync(Deadline, Cdp, "touchMove", (from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps));
                await Task.Delay(40);
            }

            // dnd-kit names what is under the finger a frame after it arrives; a person's finger rests longer than a driver's.
            await Task.Delay(400);
        }

        public async Task ReleaseAsync((double X, double Y) at)
        {
            await E2eHarness.TouchAsync(Deadline, Cdp, "touchEnd", at);
            await Task.Delay(300);
        }

        /// <summary>
        /// The rows as drawn, as drawn again after a reload, and as Hatch has them once the queue is sent: all the
        /// <paramref name="order"/> that was dropped, with the first <paramref name="inBefore"/> of them above the line,
        /// and the line under <paramref name="anchor"/>.
        /// </summary>
        public async Task ExpectAsync(string what, string[] order, int inBefore, string anchor)
        {
            var shown = await ScreenAsync();
            Assert.True(order.Take(inBefore).SequenceEqual(shown.Before) && order.Skip(inBefore).SequenceEqual(shown.Next), $"{what}: the screen shows {string.Join(", ", shown.Before)} | {string.Join(", ", shown.Next)}");

            await ExpectHatchAsync(what, order, anchor);

            await Deadline.BoundAsync("reloading", () => Page.ReloadAsync());
            await Harness.WaitForVisibleAsync(Deadline, Row);
            var again = await ScreenAsync();
            Assert.True(order.Take(inBefore).SequenceEqual(again.Before) && order.Skip(inBefore).SequenceEqual(again.Next), $"{what}, after a reload: {string.Join(", ", again.Before)} | {string.Join(", ", again.Next)}");
            await Page.EvaluateAsync(CountClicksScript);
        }

        /// <summary>Waits for the queue to be sent, then reads Hatch's order and its line.</summary>
        public async Task ExpectHatchAsync(string what, string[] order, string anchor)
        {
            Hatch hatch = new([], "");
            for (var attempt = 0; attempt < 40; attempt++)
            {
                hatch = await HatchAsync();
                if (hatch.Open.SequenceEqual(order) && hatch.Anchor == anchor) break;
                await Task.Delay(250);
            }

            output.WriteLine($"{what}: Hatch has {string.Join(", ", hatch.Open)}, the line under '{hatch.Anchor}'");
            Assert.Equal(order, hatch.Open);
            Assert.Equal(anchor, hatch.Anchor);
        }
    }

    private sealed record Screen(List<string> Before, List<string> Next, int Clicks, double ScrollY, int Lifted, bool Lifting, string? Focused, string Said);

    private sealed record Hatch(List<string> Open, string Anchor);

    /// <param name="tall">The whole list in view at 390px, so nothing is held near an edge that scrolls; the foot case leaves the phone's own height.</param>
    private async Task RunAsync(string name, Func<Case, Task> body, bool tall = true)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Chores, LineAfter });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Row);

            if (tall) await harness.SetViewportAsync(deadline, 390, 1250);

            var cdp = await harness.NewCdpSessionAsync(deadline);
            var run = new Case(harness, deadline, cdp, output);
            run.ScrollAtStart = (await run.ScreenAsync()).ScrollY;
            await body(run);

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
}
