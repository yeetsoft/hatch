using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3024's acceptance, in a real browser: a row's egg is a checkbox that ticks
/// a todo off, the row leaves and the counts follow, Undo and the Done today fold
/// are the two ways back, and a tick made with no signal reaches Hatch with the
/// time it was made. Seeded through the API, as <see cref="PeckListTests"/> does.
/// The tap cases run on <see cref="DeviceProfile.IPhone14Pro"/>; the offline case
/// and the motion case run on <see cref="DeviceProfile.IPhone14ProChromium"/>,
/// since <c>SetOfflineAsync</c> and the emulated motion setting are Chromium's.
/// The wall is off, so the person is the one at the machine.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckTickTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string First = "Buy seed";

    private const string Second = "Water plants";

    private const string Third = "Prune roses";

    private const string Today = "h1:text-is(\"Today\")";

    private const string OpenRows = ".peck-list-section .peck-row-title";

    private const string DoneRows = ".peck-fold .peck-row-title";

    private const string FoldButton = ".peck-fold-button";

    private static string Box(string title) => $"button[role=checkbox][aria-label=\"Done: {title}\"]";

    /// <summary>
    /// Runs in the page: three placed todos, in order, with the line under the
    /// second, so the first two are Before the line and the third is Next. Answers
    /// every call's status and each todo's key by its title.
    /// </summary>
    private const string SeedScript = """
        async ([key, first, second, third]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            const json = await response.json().catch(() => null);
            return { status: response.status, json };
          };
          const post = (path, body) => call('POST', path, body);
          const put = (path, body) => call('PUT', path, body);

          const list = await post('/api/lists', { key, name: 'Chores' });
          const a = await post(`/api/lists/${key}/todos`, { title: first, askedBy: { name: 'Theo' } });
          const b = await post(`/api/lists/${key}/todos`, { title: second });
          const c = await post(`/api/lists/${key}/todos`, { title: third });
          const keys = { [first]: a.json?.key, [second]: b.json?.key, [third]: c.json?.key };

          const placed = [];
          for (const todo of [a, b, c]) placed.push(await put(`/api/todos/${todo.json?.key}/place`));
          const line = await put(`/api/lists/${key}/today`, { afterKey: b.json?.key });

          return { statuses: [list, a, b, c, ...placed, line].map((r) => r.status), keys };
        }
        """;

    /// <summary>Runs in the page: the open rows, the done rows, the count line, and whether the fold is there and open.</summary>
    private const string ReadScreenScript = """
        () => {
          const fold = document.querySelector('.peck-fold-button');
          return {
            open: [...document.querySelectorAll('.peck-list-section .peck-row-title')].map((el) => el.textContent),
            // A shut fold keeps its rows on the page, hidden: only what can be seen is on the screen.
            done: [...document.querySelectorAll('.peck-fold .peck-row-title')].filter((el) => el.getClientRects().length > 0).map((el) => el.textContent),
            counts: document.querySelector('.peck-list-count')?.textContent ?? null,
            fold: fold ? { expanded: fold.getAttribute('aria-expanded'), label: fold.textContent } : null,
          };
        }
        """;

    /// <summary>
    /// Runs in the page, as the server sees the list: polls until its placed, open
    /// todos read as <c>want</c> in order, then answers them and where the line is.
    /// A list that never reads so answers what it last read. A third argument, when
    /// given, is the key the line must also stand after: one batch saves each change
    /// on its own, so the order can read right before the line has moved.
    /// </summary>
    private const string ServerOrderScript = """
        async ([key, want, lineKey]) => {
          let last = null;
          for (let i = 0; i < 80; i++) {
            const response = await fetch(`/api/lists/${key}/full`);
            const json = await response.json();
            last = { titles: json.open.filter((t) => !t.inInbox).map((t) => t.title), todayAfterKey: json.todayAfterKey, doneTitles: json.closed.filter((t) => t.state === 'done').map((t) => t.title) };
            if (JSON.stringify(last.titles) === JSON.stringify(want) && (lineKey == null || last.todayAfterKey === lineKey)) return { ...last, ok: true };
            await new Promise((resolve) => setTimeout(resolve, 500));
          }
          // A red run has to say what Hatch holds: each todo's state, and what has happened to it, newest first.
          const full = await (await fetch(`/api/lists/${key}/full`)).json();
          const todos = [...full.open, ...full.closed];
          const held = [];
          for (const todo of todos) {
            const events = await (await fetch(`/api/issues/${todo.key}/events`)).json().catch(() => null);
            held.push({ key: todo.key, title: todo.title, state: todo.state, inInbox: todo.inInbox, events: Array.isArray(events) ? events.map((e) => `${e.at} ${e.kind}`) : events });
          }
          return { ...last, ok: false, held };
        }
        """;

    /// <summary>Runs in the page: how the checkbox for one todo stands - its box, its state and its name.</summary>
    private const string BoxScript = """
        (title) => {
          const el = document.querySelector(`button[role=checkbox][aria-label="Done: ${title}"]`);
          if (!el) return null;
          const box = el.getBoundingClientRect();
          return { width: box.width, height: box.height, checked: el.getAttribute('aria-checked'), role: el.getAttribute('role') };
        }
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          const bar = document.querySelector('.peck-undo')?.getBoundingClientRect();
          return { scroll: root.scrollWidth, client: root.clientWidth, barRight: bar ? bar.right : null, barLeft: bar ? bar.left : null };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_TicksARowAndTakesTheTickBackFromTheFold() =>
        RunAsync("PeckTickFold", DeviceProfile.IPhone14Pro, async (harness, deadline, keys) =>
        {
            await AssertScreenAsync(harness, deadline, "before the tick", [First, Second, Third], [], "2 to go · 0 done today", fold: null);

            // The egg is a checkbox that says Done and the title, and is at least 44px each way.
            var box = await deadline.BoundAsync("reading the checkbox", () => harness.Page!.EvaluateAsync<JsonElement>(BoxScript, Second));
            output.WriteLine($"checkbox: {box}");
            Assert.Equal("checkbox", box.GetProperty("role").GetString());
            Assert.Equal("false", box.GetProperty("checked").GetString());
            Assert.True(box.GetProperty("width").GetDouble() >= 44 && box.GetProperty("height").GetDouble() >= 44, box.ToString());

            // Tick the second todo, which has the line under it: the row leaves, the counts follow, the fold appears shut.
            await TapAsync(harness, deadline, Box(Second));
            await harness.WaitForVisibleAsync(deadline, FoldButton);
            await AssertScreenAsync(harness, deadline, "after the tick", [First, Third], [], "1 to go · 1 done today", fold: ("false", "Done today1"));
            await harness.WaitForVisibleAsync(deadline, ".peck-undo-button");
            Assert.Equal($"Done: {Second}", (await harness.Page!.Locator(".peck-undo-text").First.InnerTextAsync()).Trim());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-tick-undo-offered")}");

            // The offer does not stay.
            await harness.WaitForHiddenAsync(deadline, ".peck-undo-button");

            // Open the fold: the filled egg, the title struck through, who asked and the time.
            await harness.ClickAsync(deadline, FoldButton);
            await harness.WaitForVisibleAsync(deadline, DoneRows);
            await AssertScreenAsync(harness, deadline, "with the fold open", [First, Third], [Second], "1 to go · 1 done today", fold: ("true", "Done today1"));
            var struck = await harness.EvaluateOnAsync<string>(deadline, "reading the done title", DoneRows, "(el) => getComputedStyle(el).textDecorationLine");
            Assert.Contains("line-through", struck);
            var filled = await deadline.BoundAsync("reading the done checkbox", () => harness.Page!.EvaluateAsync<JsonElement>(BoxScript, Second));
            Assert.Equal("true", filled.GetProperty("checked").GetString());
            var time = await harness.Page!.Locator(".peck-fold .peck-row-age").First.InnerTextAsync();
            Assert.Matches(@"^\d{2}:\d{2}$", time.Trim());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-tick-fold-open")}");

            // The fold stays as it was left, on this phone.
            await deadline.BoundAsync("reloading", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, DoneRows);
            Assert.Equal("true", await harness.Page!.Locator(FoldButton).First.GetAttributeAsync("aria-expanded"));

            // Take the tick back from the fold: the todo is first in Before the line.
            await TapAsync(harness, deadline, Box(Second));
            await harness.WaitForHiddenAsync(deadline, FoldButton);
            await AssertScreenAsync(harness, deadline, "after taking the tick back", [Second, First, Third], [], "2 to go · 0 done today", fold: null);

            var server = await harness.EvaluateAsync<JsonElement>(deadline, "reading the server's order", ServerOrderScript, new object[] { ListKey, new[] { Second, First, Third } });
            output.WriteLine($"server: {server}");
            Assert.True(server.GetProperty("ok").GetBoolean(), server.ToString());
            Assert.Empty(server.GetProperty("doneTitles").EnumerateArray());
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_TicksARowAndUndoPutsItBackWhereItStood() =>
        RunAsync("PeckTickUndo", DeviceProfile.IPhone14Pro, async (harness, deadline, keys) =>
        {
            // The second todo has the line under it, so ticking it steps the line up, and Undo has to step it back.
            await TapAsync(harness, deadline, Box(Second));
            await harness.WaitForVisibleAsync(deadline, ".peck-undo-button");
            await AssertScreenAsync(harness, deadline, "after the tick", [First, Third], [], "1 to go · 1 done today", fold: ("false", "Done today1"));

            await TapAsync(harness, deadline, ".peck-undo-button");
            await harness.WaitForHiddenAsync(deadline, FoldButton);
            await AssertScreenAsync(harness, deadline, "after Undo", [First, Second, Third], [], "2 to go · 0 done today", fold: null);

            // And the same where Hatch keeps it: the order, and the line under the second todo again.
            var server = await harness.EvaluateAsync<JsonElement>(deadline, "reading the server's order", ServerOrderScript, new object[] { ListKey, new[] { First, Second, Third }, keys[Second] });
            output.WriteLine($"server: {server}");
            Assert.True(server.GetProperty("ok").GetBoolean(), server.ToString());
            Assert.Equal(keys[Second], server.GetProperty("todayAfterKey").GetString());
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_TicksWithNoSignalAndHatchGetsTheTimeOfTheTick() =>
        RunAsync("PeckTickOffline", DeviceProfile.IPhone14ProChromium, async (harness, deadline, keys) =>
        {
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));

            var before = await harness.EvaluateAsync<double>(deadline, "reading the clock", "() => Date.now()");
            await TapAsync(harness, deadline, Box(First));
            // At once: the row is gone and the fold has it, with nothing sent.
            await harness.WaitForVisibleAsync(deadline, FoldButton);
            var after = await harness.EvaluateAsync<double>(deadline, "reading the clock", "() => Date.now()");
            await AssertScreenAsync(harness, deadline, "ticked with no signal", [Second, Third], [], "1 to go · 1 done today", fold: ("false", "Done today1"));

            // Long enough that the time Hatch is sent could not be the time it arrives.
            await Task.Delay(TimeSpan.FromSeconds(3));
            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));

            var events = await harness.EvaluateAsync<JsonElement>(deadline, "waiting for the done event", """
                async (key) => {
                  for (let i = 0; i < 100; i++) {
                    const response = await fetch(`/api/issues/${key}/events`);
                    const json = await response.json();
                    const done = json.find((e) => e.kind === 'status_changed');
                    if (done) return { at: done.at, arrivedAt: done.arrivedAt ?? null, read: Date.now() };
                    await new Promise((resolve) => setTimeout(resolve, 500));
                  }
                  return null;
                }
                """, keys[First]);
            output.WriteLine($"event: {events}; ticked between {before} and {after}");
            Assert.NotEqual(JsonValueKind.Null, events.ValueKind);

            var at = DateTimeOffset.Parse(events.GetProperty("at").GetString()!).ToUnixTimeMilliseconds();
            Assert.InRange(at, before - 1000, after + 1000);
            Assert.True(events.GetProperty("read").GetDouble() - at >= 2500, $"the event is stamped with the arrival, not the tick: {events}");

            var server = await harness.EvaluateAsync<JsonElement>(deadline, "reading the server's order", ServerOrderScript, new object[] { ListKey, new[] { Second, Third } });
            Assert.True(server.GetProperty("ok").GetBoolean(), server.ToString());
            Assert.Equal([First], server.GetProperty("doneTitles").EnumerateArray().Select(t => t.GetString()));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_FitsNarrowInLightAndDarkAndMovesNothingForLessMotion() =>
        RunAsync("PeckTickFit", DeviceProfile.IPhone14ProChromium, async (harness, deadline, keys) =>
        {
            // A row that arrives fades in, unless the person asked for less motion.
            var fades = await harness.EvaluateOnAsync<string>(deadline, "reading the row's animation", ".peck-row", "(el) => getComputedStyle(el).animationName");
            Assert.Equal("peck-row-in", fades);
            await deadline.BoundAsync("asking for less motion", () => harness.Page!.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce }));
            var still = await harness.EvaluateOnAsync<string>(deadline, "reading the row's animation", ".peck-row", "(el) => getComputedStyle(el).animationName");
            Assert.Equal("none", still);
            await deadline.BoundAsync("restoring motion", () => harness.Page!.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference }));

            // The narrowest phone, with the fold open and the Undo bar up: the widest the screen gets.
            await harness.SetViewportAsync(deadline, 390, 844);
            await TapAsync(harness, deadline, Box(First));
            await harness.WaitForVisibleAsync(deadline, ".peck-undo-button");
            await harness.ClickAsync(deadline, FoldButton);
            await harness.WaitForVisibleAsync(deadline, DoneRows);

            await AssertFitsAsync(harness, deadline, "at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-tick-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-tick-dark")}");
        });

    /// <summary>
    /// Opens Peck on <paramref name="profile"/>, seeds the list, and has the page
    /// reload with the service worker ready, so what follows can go offline. The wall
    /// is off. <paramref name="body"/> is given the todos' keys by title.
    /// </summary>
    private async Task RunAsync(string name, DeviceProfile profile, Func<E2eHarness, Deadline, Dictionary<string, string>, Task> body)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new[] { ListKey, First, Second, Third });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var keys = seeded.GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, OpenRows);

            // Nothing may still be arriving from Hatch when the body starts: a refresh landing mid-action reads as the action undone.
            await deadline.BoundAsync("waiting for the network to settle", () => harness.Page!.WaitForLoadStateAsync(LoadState.NetworkIdle));

            await body(harness, deadline, keys);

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

    /// <summary>A touch on the first element matching <paramref name="selector"/>, once it is visible, stable and enabled: what a thumb does.</summary>
    private static Task TapAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"tapping {selector}", () => harness.Page!.Locator(selector).First.TapAsync());

    /// <summary>Waits for the screen to read as expected: the open rows and done rows in order, the count line and the fold.</summary>
    private async Task AssertScreenAsync(
        E2eHarness harness, Deadline deadline, string when, string[] open, string[] done, string counts, (string Expanded, string Label)? fold)
    {
        await harness.WaitForFunctionAsync(
            deadline,
            $"waiting for the screen {when}",
            "(want) => document.querySelector('.peck-list-count')?.textContent === want",
            counts);

        var read = await deadline.BoundAsync($"reading the screen {when}", () => harness.Page!.EvaluateAsync<JsonElement>(ReadScreenScript));
        output.WriteLine($"screen {when}: {read}");

        Assert.Equal(open, read.GetProperty("open").EnumerateArray().Select(r => r.GetString()).ToArray());
        Assert.Equal(done, read.GetProperty("done").EnumerateArray().Select(r => r.GetString()).ToArray());
        Assert.Equal(counts, read.GetProperty("counts").GetString());

        var shown = read.GetProperty("fold");
        if (fold is null)
        {
            Assert.Equal(JsonValueKind.Null, shown.ValueKind);
            return;
        }

        Assert.Equal(fold.Value.Expanded, shown.GetProperty("expanded").GetString());
        // The chevron is decoration beside the label and the count.
        Assert.Equal(fold.Value.Label, shown.GetProperty("label").GetString()!.Replace("▸", "").Replace("▾", ""));
    }

    /// <summary>Nothing in the page is wider than it, and the Undo bar, where it is up, sits inside the window.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>(FitScript));
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");

        var right = read.GetProperty("barRight");
        if (right.ValueKind == JsonValueKind.Number)
        {
            Assert.True(right.GetDouble() <= read.GetProperty("client").GetInt32() && read.GetProperty("barLeft").GetDouble() >= 0, $"the Undo bar leaves the window {when}: {read}");
        }
    }
}
