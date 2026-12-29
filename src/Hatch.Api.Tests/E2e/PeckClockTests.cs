using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3147's acceptance, in a real browser at 390px: Focus shows a clock that runs from its start time,
/// Pause and Resume leave the pause out of the sitting, Done queues what ran and the time shows on the
/// todo's page, a reload with the clock running finds it right, opening Peck at its address goes back to
/// Focus on that todo, and Close ends it. A second case does the first with no signal. Time is moved with
/// <c>page.Clock</c>: a real wait of ten seconds is never taken.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckFocusTests"/> does, and runs on the
/// same <see cref="DeviceProfile.IPhone14ProChromium"/> profile for the same reasons. The clock card's own
/// formats are held by <c>focusClock.test.ts</c> and <c>FocusScreen.test.tsx</c>.</para>
/// </summary>
public class PeckClockTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "CLOK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string FocusTitle = ".peck-focus-title";

    private const string ClockTime = ".peck-focus-clock-time";

    /// <summary>HA-3040's own constant: a stretch past this asks before it is kept.</summary>
    private const int LongSeconds = 2 * 60 * 60;

    private const string SheetTitle = "dialog.peck-sheet[open] h2:text-is(\"That ran a while\")";

    private const string EndedEarlierButton = "dialog.peck-sheet[open] button:text-is(\"It ended earlier\")";

    private const string RangeInput = "dialog.peck-sheet[open] input[type=range]";

    private const string ConfirmButton = "dialog.peck-sheet[open] .peck-owed-range button";

    private const string ChosenText = "dialog.peck-sheet[open] .peck-owed-chosen";

    private static readonly string[] Titles = ["Draft the scope note", "Water the herbs"];

    /// <summary>Runs in the page: the list, and two todos placed in order with the line under the second.</summary>
    private const string SeedScript = """
        async ([key, titles]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const title of titles) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[keys.length - 1] })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: the clock card as drawn - the time, the line under it, the button, the fit and the live region.</summary>
    private const string ReadClockScript = """
        () => {
          const card = document.querySelector('.peck-focus-clock');
          if (!card) return { card: false };
          const button = card.querySelector('button');
          const root = document.scrollingElement;
          return {
            card: true,
            time: card.querySelector('.peck-focus-clock-time')?.textContent ?? null,
            live: card.querySelector('.peck-focus-clock-time')?.getAttribute('aria-live') ?? null,
            total: card.querySelector('.peck-focus-clock-total')?.textContent ?? null,
            label: card.getAttribute('aria-label'),
            button: button?.getAttribute('aria-label') ?? button?.textContent ?? null,
            buttonHeight: button?.getBoundingClientRect().height ?? 0,
            background: getComputedStyle(card).backgroundColor,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    /// <summary>Runs in the page: the Time row on a todo's page, as a person sees it.</summary>
    private const string ReadTimeScript = """
        () => {
          const rows = [...document.querySelectorAll('.peck-todo-field')];
          const row = rows.find((r) => r.querySelector('.peck-label')?.textContent === 'Time');
          if (!row) return null;
          return (row.querySelector('summary') ?? row.querySelector('.peck-todo-time')).textContent.trim();
        }
        """;

    private async Task<(E2eHarness Harness, Deadline Deadline, string[] Keys)> StartAsync(string name)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);

        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(
            File.Exists(E2eHarness.PeckBundleIndex()),
            $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);

        await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
        await harness.WaitForVisibleAsync(deadline, Today);

        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Titles });
        output.WriteLine($"seeded: {seeded}");
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));
        var keys = seeded.GetProperty("keys").EnumerateArray().Select(k => k.GetString()!).ToArray();

        await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
        await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, Today);
        // Today draws before the list has reached the phone, and a case may go offline next.
        foreach (var title in Titles)
            await harness.WaitForVisibleAsync(deadline, $"text={title}");
        await harness.WaitForVisibleAsync(deadline, "a.peck-focus-button");
        await harness.SetViewportAsync(deadline, 390, 844);
        return (harness, deadline, keys);
    }

    private static async Task<JsonElement> ReadClockAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the clock", ReadClockScript);

    /// <summary>The seconds the card shows: <c>m:ss</c>, or <c>h:mm:ss</c> from the first hour.</summary>
    private static int Seconds(JsonElement read)
    {
        var parts = read.GetProperty("time").GetString()!.Split(':').Select(int.Parse).ToArray();
        return parts.Aggregate(0, (sum, part) => (sum * 60) + part);
    }

    /// <summary>Moves the page's clock on and lets the card draw: the tick is the prompt, the time is read from the start.</summary>
    private static async Task WindOnAsync(E2eHarness harness, Deadline deadline, int seconds)
    {
        await deadline.BoundAsync($"moving the clock on {seconds}s", () => harness.Page!.Clock.FastForwardAsync(seconds * 1000));
        await deadline.BoundAsync("letting the card draw", () => harness.Page!.WaitForTimeoutAsync(300));
    }

    /// <summary>The Time row of the todo with this key, read on its own page; null where it has none.</summary>
    private static async Task<string?> TimeOnPageAsync(E2eHarness harness, Deadline deadline, string todoKey)
    {
        await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{todoKey}");
        await harness.WaitForVisibleAsync(deadline, ".peck-todo-title");
        for (var poll = 0; poll < 20; poll++)
        {
            var read = await deadline.BoundAsync("reading the Time row", () => harness.Page!.EvaluateAsync<string?>(ReadTimeScript));
            if (read is not null) return read;
            await Task.Delay(250);
        }

        return null;
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClock_RunsPausesAndResumes_AndDoneKeepsTheSitting_AtPhoneWidth() => RunSittingAsync("PeckClock", offline: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClock_RunsPausesAndResumes_AndDoneKeepsTheSitting_WithNoSignal() => RunSittingAsync("PeckClockOffline", offline: true);

    /// <summary>
    /// Opens Focus, moves the clock on two minutes, pauses for a minute, resumes for half a one, and presses Done:
    /// the sitting is what ran with the pause left out, and, with no signal, the todo's page says the time. Two
    /// stretches of about two minutes and half a minute make two minutes counted.
    /// </summary>
    private async Task RunSittingAsync(string name, bool offline)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, keys) = await StartAsync(name);
        try
        {
            var page = harness.Page!;
            await deadline.BoundAsync("installing the clock", () => page.Clock.InstallAsync());
            if (offline) await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));

            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            var first = await ReadClockAsync(harness, deadline);
            output.WriteLine($"clock at the start: {first}");
            Assert.Equal(Titles[0], await page.Locator(FocusTitle).TextContentAsync());
            Assert.True(Seconds(first) < 10, first.ToString());
            Assert.Equal("off", first.GetProperty("live").GetString());
            Assert.Equal("Time on this todo", first.GetProperty("label").GetString());
            Assert.Equal("Pause", first.GetProperty("button").GetString());
            Assert.True(first.GetProperty("buttonHeight").GetDouble() >= 44, first.ToString());
            Assert.Equal("rgb(30, 27, 23)", first.GetProperty("background").GetString());
            Assert.True(first.GetProperty("scroll").GetInt32() <= first.GetProperty("client").GetInt32(), $"Focus scrolls sideways at 390px: {first}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-clock-1-running{(offline ? "-no-signal" : "")}")}");

            // Two minutes on: read from the start time, and the line under it counts the same run.
            await WindOnAsync(harness, deadline, 120);
            var running = await ReadClockAsync(harness, deadline);
            output.WriteLine($"clock after two minutes: {running}");
            Assert.InRange(Seconds(running), 120, 135);
            Assert.StartsWith("this sitting · 2 min on it in all", running.GetProperty("total").GetString());

            // Pause stops it, and the button reads Resume; a minute of the pause moves nothing.
            await deadline.BoundAsync("pausing", () => page.GetByRole(AriaRole.Button, new() { Name = "Pause", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading Resume", () => Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Resume", Exact = true })).ToBeVisibleAsync());
            var paused = await ReadClockAsync(harness, deadline);
            await WindOnAsync(harness, deadline, 60);
            var stillPaused = await ReadClockAsync(harness, deadline);
            output.WriteLine($"paused: {paused}, a minute later: {stillPaused}");
            Assert.Equal(Seconds(paused), Seconds(stillPaused));
            Assert.InRange(Seconds(paused), 120, 135);
            Assert.Equal("Resume", stillPaused.GetProperty("button").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-clock-2-paused{(offline ? "-no-signal" : "")}")}");

            // Resume starts a new stretch: half a minute on, the sitting is the two minutes and the half, never the pause.
            await deadline.BoundAsync("resuming", () => page.GetByRole(AriaRole.Button, new() { Name = "Resume", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading Pause again", () => Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Pause", Exact = true })).ToBeVisibleAsync());
            await WindOnAsync(harness, deadline, 30);
            var resumed = await ReadClockAsync(harness, deadline);
            output.WriteLine($"clock after resuming: {resumed}");
            Assert.InRange(Seconds(resumed), Seconds(paused) + 30, Seconds(paused) + 45);
            Assert.True(Seconds(resumed) < Seconds(paused) + 60, "the minute of the pause was counted");

            // Done queues the time and moves on; the next todo starts a clock of its own.
            await deadline.BoundAsync("pressing Done", () => page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the next title", () => Assertions.Expect(page.Locator(FocusTitle)).ToHaveTextAsync(Titles[1]));
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            Assert.True(Seconds(await ReadClockAsync(harness, deadline)) < 10, "the next todo did not start a clock of its own");

            // The time is on the first todo's page, from the queue. Only with no signal: Hatch cuts a stretch that ends after its own clock,
            // and a clock moved on here runs ahead of it, so with signal the page would read what Hatch kept, which is next to nothing.
            if (offline) Assert.Equal("2 min", await TimeOnPageAsync(harness, deadline, keys[0]));

            if (offline) await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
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
    /// A clock running through a reload, and through Peck being closed and opened: the card is right after a
    /// reload, `/peck/` goes back to Focus on that todo, and Close ends it, so the next opening is the list. What Hatch keeps of the time
    /// is not read here: it cuts a stretch that ends after its own clock, which a clock moved on in the page runs ahead of.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheClock_SurvivesAReloadAndAClosedApp_AndCloseEndsIt_AtPhoneWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, keys) = await StartAsync("PeckClockReload");
        try
        {
            var page = harness.Page!;
            await deadline.BoundAsync("installing the clock", () => page.Clock.InstallAsync());

            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            await WindOnAsync(harness, deadline, 90);
            Assert.InRange(Seconds(await ReadClockAsync(harness, deadline)), 90, 105);

            // A reload keeps the start, so the clock is where it was and not at nothing.
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            var reloaded = await ReadClockAsync(harness, deadline);
            output.WriteLine($"clock after a reload: {reloaded}");
            Assert.InRange(Seconds(reloaded), 90, 150);

            // Peck opened at its own address goes back to Focus on that todo, once for the launch.
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            Assert.Equal($"/peck/lists/{ListKey}/focus/{keys[0]}", new Uri(page.Url).AbsolutePath);
            var launched = await ReadClockAsync(harness, deadline);
            output.WriteLine($"clock after opening Peck: {launched}");
            Assert.InRange(Seconds(launched), 90, 180);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-3-after-opening-peck")}");

            // Close ends it by hand. Focus was opened at the todo's own address, so Close goes to the todo's page, and Peck opened again
            // is the list: there is no clock to go back to.
            await deadline.BoundAsync("closing", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-title");
            Assert.Equal($"/peck/lists/{ListKey}/todos/{keys[0]}", new Uri(page.Url).AbsolutePath);
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Today);
            Assert.Equal("/peck/", new Uri(page.Url).AbsolutePath);
            Assert.False(await page.Locator(ClockTime).IsVisibleAsync(), "a clock was still running after Close");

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
    /// HA-3040's acceptance, at 390px: a stretch past two hours does not queue its time on Done, but asks in a
    /// sheet instead; nothing is sent until it is answered; a reload with it unanswered finds the sheet again;
    /// answering It ended earlier with the range counts up to the time chosen; and once answered, the next
    /// todo's clock starts.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheLongStretchSheet_AsksBeforeTheTimeIsKept_AndWaitsThroughAReload_AtPhoneWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, keys) = await StartAsync("PeckLongStretch");
        try
        {
            var page = harness.Page!;
            await deadline.BoundAsync("installing the clock", () => page.Clock.InstallAsync());

            var sent = new List<string>();
            await deadline.BoundAsync("watching what is sent", () => page.Context.RouteAsync("**/api/todos/changes", async route =>
            {
                lock (sent) sent.Add(route.Request.PostData ?? "");
                await route.ContinueAsync();
            }));

            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            Assert.Equal(Titles[0], await page.Locator(FocusTitle).TextContentAsync());

            // Past two hours.
            await WindOnAsync(harness, deadline, LongSeconds + 10);

            await deadline.BoundAsync("pressing Done", () => page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, SheetTitle);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-long-stretch-1-sheet")}");

            lock (sent) Assert.DoesNotContain(sent, body => body.Contains("\"kind\":\"time\""));

            // Unanswered through a reload: the sheet shows again.
            await deadline.BoundAsync("reloading with the sheet unanswered", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, SheetTitle);
            lock (sent) Assert.DoesNotContain(sent, body => body.Contains("\"kind\":\"time\""));

            // It ended earlier: a range from the start to the end, moved five minutes in.
            await harness.ClickAsync(deadline, EndedEarlierButton);
            await harness.WaitForVisibleAsync(deadline, RangeInput);
            await deadline.BoundAsync(
                "moving the range to five minutes in",
                // React tracks the native value setter, so a plain `el.value =` is not seen as a change: set it through the setter it wraps.
                () => page.Locator(RangeInput).EvaluateAsync(
                    """
                    (el) => {
                      const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;
                      setter.call(el, String(Number(el.min) + 5 * 60_000));
                      el.dispatchEvent(new Event('input', { bubbles: true }));
                    }
                    """));
            await harness.WaitForVisibleAsync(deadline, ChosenText);
            var chosen = await page.Locator(ChosenText).TextContentAsync();
            output.WriteLine($"chosen: {chosen}");
            Assert.Contains("5 min", chosen);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-long-stretch-2-range")}");

            await harness.ClickAsync(deadline, ConfirmButton);
            await harness.WaitForHiddenAsync(deadline, SheetTitle);

            // The queue carries exactly what was chosen: the whole stretch, trimmed to the five minutes picked.
            // What Hatch itself keeps of it is `TimeTodoChange`'s own to prove: moving the page's clock here
            // runs it far ahead of the real server's, which cuts a stretch this long down to next to nothing.
            lock (sent) Assert.Contains(sent, body => body.Contains("\"kind\":\"time\"") && body.Contains($"\"ranSeconds\":{LongSeconds + 10}") && body.Contains("\"countedSeconds\":300"));

            // The next todo's clock starts now the sheet is answered.
            await harness.WaitForVisibleAsync(deadline, ClockTime);
            Assert.Equal(Titles[1], await page.Locator(FocusTitle).TextContentAsync());
            Assert.True(Seconds(await ReadClockAsync(harness, deadline)) < 10, "the next todo did not start a clock of its own");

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
