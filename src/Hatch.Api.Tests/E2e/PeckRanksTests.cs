using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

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
public class PeckRanksTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Row = ".peck-row";

    /// <summary>Matches <c>LINE_ID</c> in <c>lib/rankDrop.ts</c> - the line's own id among the rows.</summary>
    private const string LineId = "today-line";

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
            lifted: document.querySelectorAll('.peck-row--lifted, .peck-today-line--lifted').length,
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

    /// <summary>Runs in the page: the height that shows every row and the fixed capture bar below them.</summary>
    private const string TallHeightScript = """
        () => Math.ceil(document.scrollingElement.scrollHeight + (document.querySelector('.peck-capture-bar')?.getBoundingClientRect().height ?? 0))
        """;

    private const string CountClicksScript = """
        () => {
          window.__clicks = 0;
          // On the body, in the bubbling phase: a click the drag's own sensor swallowed never gets this far, as it never reaches a handler of the page's.
          document.body.addEventListener('click', () => { window.__clicks += 1; });
        }
        """;

    /// <summary>Runs in the page: the list's own owner adds a second person as a member, answering the status.</summary>
    private const string AddMemberScript = """
        async ([key, personId]) => {
          const response = await fetch(`/api/lists/${key}/members/${personId}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ role: 'member' }),
          });
          return response.status;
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

            // The line itself drags the same way: the rows keep their own order, and only the line moves.
            var lineBefore = (await c.ScreenAsync()).Before.Count;
            var line = await c.LineCentreAsync();
            var foldAgain = await c.RowCentreAsync("Fold laundry");
            await c.HoldAsync(line);
            await c.MoveAsync(line, (foldAgain.X, foldAgain.Y + 4));
            await c.ReleaseAsync((foldAgain.X, foldAgain.Y + 4));
            await c.ExpectAsync(
                "the line dragged down past a row, by finger",
                ["Feed the cat", "Wash up", "Water plants", "Take out bins", "Fold laundry", "Sweep the porch", "Change bulbs", "Wipe counters", "Mop the hall", "Dust shelves", "Sort recycling", "Rake leaves"],
                lineBefore + 1,
                anchor: "Fold laundry");
            Assert.Equal(0, (await c.ScreenAsync()).Clicks);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-8-line-touch")}");

            // A tap on a row is still a tap.
            // It opens the todo's page, which has no rows to read: the click, the lift and the address are what it leaves.
            var tapKey = await c.KeyOf("Wipe counters");
            var tap = await c.RowCentreAsync("Wipe counters");
            await E2eHarness.TouchAsync(c.Deadline, c.Cdp, "touchStart", tap);
            await Task.Delay(60);
            await E2eHarness.TouchAsync(c.Deadline, c.Cdp, "touchEnd", tap);
            await Task.Delay(400);
            var tapped = await c.Deadline.BoundAsync("reading the tap", () => c.Page.EvaluateAsync<JsonElement>("() => ({ clicks: window.__clicks ?? 0, lifted: document.querySelectorAll('.peck-row--lifted').length, path: location.pathname })"));
            output.WriteLine($"after the tap: {tapped}");
            Assert.Equal(1, tapped.GetProperty("clicks").GetInt32());
            Assert.Equal(0, tapped.GetProperty("lifted").GetInt32());
            Assert.EndsWith($"/todos/{tapKey}", tapped.GetProperty("path").GetString());
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AHeldFinger_NearTheFoot_ScrollsTheList()
    {
        await RunAsync("PeckRanksScroll", async (c) =>
        {
            var height = await c.Page.EvaluateAsync<double>("() => window.innerHeight");
            // The lowest row that is on screen and clear of the fixed capture bar: a finger below it would land on the bar, or on nothing.
            var low = await c.Deadline.BoundAsync("choosing a row clear of the bar", () => c.Page.EvaluateAsync<string>(
                "() => { const bar = document.querySelector('.peck-capture-bar').getBoundingClientRect().top; const rows = [...document.querySelectorAll('.peck-row')].filter((row) => { const box = row.getBoundingClientRect(); return box.top >= 0 && box.bottom <= bar - 4; }); return rows.at(-1)?.querySelector('.peck-row-title').textContent ?? ''; }"));
            Assert.NotEqual("", low);
            output.WriteLine($"held: {low}");
            var from = await c.RowCentreAsync(low);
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

            // The line itself drags the same way, by mouse: one row further, the rows' own order unchanged.
            var fold = await c.RowCentreAsync("Fold laundry");
            line = await c.LineCentreAsync();
            await c.Page.Mouse.MoveAsync((float)line.X, (float)line.Y);
            await c.Page.Mouse.DownAsync();
            await c.Page.Mouse.MoveAsync((float)line.X, (float)(line.Y + 10), new() { Steps = 4 });
            await c.Page.Mouse.MoveAsync((float)fold.X, (float)(fold.Y + 4), new() { Steps = 20 });
            await Task.Delay(400);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-9-line-light")}");
            await c.Page.Mouse.UpAsync();
            await c.ExpectAsync(
                "the line dragged down by mouse, the rows' own order unchanged",
                ["Wash up", "Water plants", "Take out bins", "Sweep the porch", "Mop the hall", "Fold laundry", "Feed the cat", "Change bulbs", "Wipe counters", "Dust shelves", "Sort recycling", "Rake leaves"],
                LineAfter + 2,
                anchor: "Fold laundry");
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
                LineAfter + 3,
                anchor: "Fold laundry");
            Assert.Equal(0, (await c.ScreenAsync()).Clicks);

            // The line drags the same way in dark, 390px wide: one row further again.
            var feedTheCat = await c.RowCentreAsync("Feed the cat");
            line = await c.LineCentreAsync();
            await c.Page.Mouse.MoveAsync((float)line.X, (float)line.Y);
            await c.Page.Mouse.DownAsync();
            await c.Page.Mouse.MoveAsync((float)line.X, (float)(line.Y + 10), new() { Steps = 4 });
            await c.Page.Mouse.MoveAsync((float)feedTheCat.X, (float)(feedTheCat.Y + 4), new() { Steps = 20 });
            await Task.Delay(400);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-10-line-dark")}");
            await c.Page.Mouse.UpAsync();
            await c.ExpectAsync(
                "the line dragged down by mouse, in dark",
                ["Rake leaves", "Wash up", "Water plants", "Take out bins", "Sweep the porch", "Mop the hall", "Fold laundry", "Feed the cat", "Change bulbs", "Wipe counters", "Dust shelves", "Sort recycling"],
                LineAfter + 4,
                anchor: "Feed the cat");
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
            // A lift is cancelled by a window resize or a visibility change, so what the page saw goes in the message.
            Assert.True(
                said.Contains("Picked up Wash up, 1 of 12, before the line"),
                $"after Space the page said '{said}'; window events seen: {await c.Page.EvaluateAsync<string>("() => JSON.stringify(window.__lifts ?? null)")}");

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

            // The line itself lifts, moves and drops from the keyboard too, the rows' own order unchanged.
            await c.Page.Locator(".peck-today-line").FocusAsync();
            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(200);
            var lineSaid = (await c.ScreenAsync()).Said;
            output.WriteLine($"said on lifting the line: {lineSaid}");
            Assert.Contains("Picked up Today’s line, 3 todos above it", lineSaid);

            await c.Harness.PressKeyAsync(c.Deadline, "ArrowDown");
            await Task.Delay(250);
            lineSaid = (await c.ScreenAsync()).Said;
            output.WriteLine($"said on moving the line: {lineSaid}");
            Assert.Contains("Today’s line, 4 todos above it", lineSaid);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-11-line-keyboard")}");

            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(500);
            var lineDropped = await c.ScreenAsync();
            await c.ExpectAsync(
                "the line dragged down by keyboard, the rows' own order unchanged",
                ["Water plants", "Take out bins", "Sweep the porch", "Fold laundry", "Wash up", "Feed the cat", "Change bulbs", "Wipe counters", "Mop the hall", "Dust shelves", "Sort recycling", "Rake leaves"],
                4,
                anchor: "Fold laundry");
            Assert.Contains("Dropped Today’s line, 4 todos above it", lineDropped.Said);
            Assert.Equal(LineId, lineDropped.Focused);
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

            // The line itself drags the same way with no signal, and waits in the queue too.
            var fold = await c.RowCentreAsync("Fold laundry");
            var line = await c.LineCentreAsync();
            await c.HoldAsync(line);
            await c.MoveAsync(line, (fold.X, fold.Y + 4));
            await c.ReleaseAsync((fold.X, fold.Y + 4));
            await Task.Delay(800);
            var lineShown = await c.ScreenAsync();
            Assert.Equal(order.Take(LineAfter + 2), lineShown.Before);
            Assert.Equal(order.Skip(LineAfter + 2), lineShown.Next);
            output.WriteLine($"shot: {await c.Harness.ScreenshotAsync(c.Deadline, "peck-rank-12-line-offline")}");

            await c.Page.Context.SetOfflineAsync(false);
            await c.ExpectHatchAsync("the queue sent once the signal is back", order, "Fold laundry");
        });
    }

    /// <summary>
    /// HA-3026's clash-free promise: the line is the caller's own, so a key cannot be the second
    /// caller - every list is a person's. Priya is a second person on a walled host, as
    /// <see cref="PeckChoosesAClashTests"/> does it, with her own line set by a direct
    /// <c>PUT /api/lists/{key}/today</c> rather than a second browser. Alex, the owner, drags her
    /// own line by keyboard; Priya's line is read straight back from Hatch afterwards, unmoved.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ADragOfOnesOwnLine_NeverMovesASecondPersonsLine()
    {
        await RunAsync("PeckRanksSecondPerson", async (c) =>
        {
            var priyaAfterKey = await c.KeyOf("Water plants");

            var priya = await SignedOut.AddPersonAsync(c.Harness, c.Deadline, "Priya", PersonRole.User);
            Assert.Equal(200, await c.Page.EvaluateAsync<int>(AddMemberScript, new object[] { ListKey, priya.Id.ToString() }));

            using var priyaClient = await ConnectPersonAsync(c.Harness, c.Deadline, priya, c.BaseUrl);
            var put = await priyaClient.PutAsJsonAsync($"/api/lists/{ListKey}/today", new { afterKey = priyaAfterKey });
            Assert.True(put.IsSuccessStatusCode, $"setting Priya's own line answered {(int)put.StatusCode}");

            // Alex, the owner, drags her own line down one row, by keyboard.
            await c.Page.Locator(".peck-today-line").FocusAsync();
            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(200);
            await c.Harness.PressKeyAsync(c.Deadline, "ArrowDown");
            await Task.Delay(250);
            await c.Harness.PressKeyAsync(c.Deadline, "Space");
            await Task.Delay(500);

            await c.ExpectAsync("Alex's own line dragged down a row, by keyboard", Chores, LineAfter + 1, anchor: "Fold laundry");

            var priyaFull = await priyaClient.GetFromJsonAsync<JsonElement>($"/api/lists/{ListKey}/full");
            Assert.Equal(priyaAfterKey, priyaFull.GetProperty("todayAfterKey").GetString());
        }, walled: true);
    }

    /// <summary>A second person's own HttpClient, holding the cookie of a grant of its own, as a second browser would.</summary>
    private static async Task<HttpClient> ConnectPersonAsync(E2eHarness harness, Deadline deadline, EfPerson person, string baseUrl)
    {
        var token = await deadline.BoundAsync($"redeeming {person.Name}'s grant", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var invite = await auth.CreateInviteAsync(person.Name, person.Id, isBootstrap: false, CancellationToken.None);
            var redeemed = await auth.RedeemAsync(invite.Code, person.Name.ToLowerInvariant(), "peck-line-test", null, CancellationToken.None);
            Assert.True(redeemed.Succeeded, $"redeeming a grant for {person.Name}: {redeemed.Error}");
            return redeemed.Token!;
        });

        var cookie = harness.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
        var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
        client.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
        client.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");
        return client;
    }

    /// <summary>What a case holds while it runs: the host, the page on the list, and the touch session.</summary>
    private sealed class Case(E2eHarness harness, Deadline deadline, ICDPSession cdp, ITestOutputHelper output)
    {
        public E2eHarness Harness { get; } = harness;
        public Deadline Deadline { get; } = deadline;
        public ICDPSession Cdp { get; } = cdp;
        public IPage Page => Harness.Page!;
        public double ScrollAtStart { get; set; }

        /// <summary>The running host's own address, for a case that needs a second person's own HttpClient.</summary>
        public string BaseUrl { get; set; } = "";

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

        /// <summary>A finger down on <paramref name="at"/> and held still past the lift - a row's, or the line's own.</summary>
        public async Task HoldAsync((double X, double Y) at)
        {
            // A point off screen, or under the capture bar, hits nothing of the row: say so at once, not after the wait for a lift.
            var hit = await Deadline.BoundAsync("reading what is under the finger", () => Page.EvaluateAsync<string>(
                "([x, y]) => { const el = document.elementFromPoint(x, y); return el?.closest('.peck-row, .peck-today-line') ? 'row' : (el ? `${el.tagName}.${el.className}` : 'nothing') + ` at ${x},${y} in a ${innerHeight}px viewport`; }",
                new[] { at.X, at.Y }));
            Assert.True(hit == "row", $"the finger lands on {hit}, not on a row");

            await E2eHarness.TouchAsync(Deadline, Cdp, "touchStart", at);
            await Task.Delay(HoldMs);
            await Deadline.BoundAsync("waiting for the row to lift", () => Page.Locator(".peck-row--lifted, .peck-today-line--lifted").WaitForAsync(new() { State = WaitForSelectorState.Visible }));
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

    /// <summary>What cancels a keyboard lift - a window resize or a page visibility change - with the time it landed, for the failure message.</summary>
    private const string RecordLiftCancellersScript = """
        window.__lifts = [];
        const note = (kind) => window.__lifts.push({ kind, at: Math.round(performance.now()), size: innerWidth + 'x' + innerHeight, state: document.visibilityState });
        window.addEventListener('resize', () => note('resize'));
        document.addEventListener('visibilitychange', () => note('visibilitychange'));
        """;

    /// <summary>Resolves, with the size the page reports, once the window is the size asked for and two frames have drawn after it - the resize event fires in the first.</summary>
    private const string PageSawViewportScript = """
        async ([width, height]) => {
            for (let i = 0; i < 200 && (innerWidth !== width || innerHeight !== height); i++) await new Promise((r) => setTimeout(r, 25));
            await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
            return innerWidth + 'x' + innerHeight;
        }
        """;

    private static Task RecordLiftCancellersAsync(IBrowserContext context) => context.AddInitScriptAsync(RecordLiftCancellersScript);

    private sealed record Screen(List<string> Before, List<string> Next, int Clicks, double ScrollY, int Lifted, bool Lifting, string? Focused, string Said);

    private sealed record Hatch(List<string> Open, string Anchor);

    /// <param name="tall">The whole list in view at 390px, so nothing is held near an edge that scrolls; the foot case leaves the phone's own height.</param>
    /// <param name="walled">A second person needs a wall to be a person distinct from the caller: see <see cref="ADragOfOnesOwnLine_NeverMovesASecondPersonsLine"/>.</param>
    private async Task RunAsync(string name, Func<Case, Task> body, bool tall = true, bool walled = false)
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
            var baseUrl = await harness.StartHostAsync(deadline, walled: walled);

            if (walled)
            {
                var me = await SignedOut.AddPersonAsync(harness, deadline, "Alex", PersonRole.User);
                await harness.OpenAsync(deadline, baseUrl, "/auth/", RecordLiftCancellersAsync);
                await SignedOut.SignInAsync(harness, deadline, me, "the phone");
                await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            }
            else
            {
                await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}", RecordLiftCancellersAsync);
            }

            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Chores, LineAfter });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Row);

            if (tall)
            {
                // The whole list in view, whatever the masthead above it grows to: the page's own height, and the fixed capture bar under the last row.
                await harness.SetViewportAsync(deadline, 390, 1250);
                var needed = await harness.EvaluateAsync<int>(deadline, "measuring the page", TallHeightScript);
                var height = Math.Max(1250, needed);
                await harness.SetViewportAsync(deadline, 390, height);

                // SetViewportSize returns before the page has seen it: the window's resize event fires on the page's next frame, and a resize cancels a lifted row.
                // Wait until the page reports the size it was given and two frames have drawn, so the event is behind the body and not in front of its first key.
                var seen = await harness.EvaluateAsync<string>(deadline, "waiting for the page to see the viewport", PageSawViewportScript, new object[] { 390, height });
                Assert.Equal($"390x{height}", seen);
            }

            // Nothing may still be arriving from Hatch when the body starts: a refresh landing under a lifted row cancels the lift.
            await deadline.BoundAsync("waiting for the network to settle", () => harness.Page!.WaitForLoadStateAsync(LoadState.NetworkIdle));

            var cdp = await harness.NewCdpSessionAsync(deadline);
            var run = new Case(harness, deadline, cdp, output) { BaseUrl = baseUrl };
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
