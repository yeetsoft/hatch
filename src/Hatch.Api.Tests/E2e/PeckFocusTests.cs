using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3034's and HA-3035's acceptance, in a real browser: Focus on one todo, opened from the
/// list's masthead and from a todo's page at 390px, reading who asked, where it
/// came from, the quote and Progress; logging a note, which Hatch has as a
/// comment; surviving a refresh; and Close returning to where the person came
/// from. A second case does the same with no signal. A third presses Not now and
/// Done down a line of three, and a fourth does it with no signal: the count in the
/// bar, the line at the foot, the address swapped rather than added to the history,
/// and the one line the list says on the way back.
///
/// <para>Seeded through the API, as <see cref="PeckSortTests"/> does, on an
/// unwalled host, so the person at the browser is the list's owner and every todo
/// is theirs. Both cases run at <see cref="DeviceProfile.IPhone14ProChromium"/>:
/// the offline case needs Chromium's own <c>SetOfflineAsync</c>, and the other
/// takes the same profile for the same reasons <see cref="PeckSortTests"/> names.
/// No screen makes a todo on the phone yet, so a todo made with no signal and no
/// key is held by <c>FocusScreen.test.tsx</c> and <c>useTodoActions</c>'s own
/// tests, not driven here.</para>
/// </summary>
public class PeckFocusTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string FocusTitle = ".peck-focus-title";

    private static readonly string[] Titles = ["Draft the scope note", "Water the herbs", "File the invoice"];

    /// <summary>
    /// Runs in the page: a deferred column (a fresh install has none), the list, and three
    /// todos placed in order with the line under the second. The first says who asked and
    /// where it came from, with a quote, and has one comment already.
    /// </summary>
    private const string SeedScript = """
        async ([key, titles, lineAfter]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const title of titles) {
            const body = title === titles[0] ? { title, askedBy: { name: 'Theo' }, source: { kind: 'meeting', quote: 'One page I can forward' } } : { title };
            const made = await call('POST', `/api/lists/${key}/todos`, body);
            statuses.push(made.status);
            keys.push(made.json?.key);
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('POST', `/api/issues/${keys[0]}/comments`, { body: 'Pulled last quarter’s numbers.' })).status);
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[lineAfter] })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: Focus as drawn - the title, who asked, the quote, each note, the paint behind it, and the fit.</summary>
    private const string ReadFocusScript = """
        () => {
          const root = document.scrollingElement;
          const controls = [...document.querySelectorAll('.peck-focus-close, .peck-focus-log-input, .peck-focus-log-button, .peck-focus-way')].map((el) => el.getBoundingClientRect());
          return {
            path: location.pathname,
            word: document.querySelector('.peck-focus-word')?.textContent ?? null,
            title: document.querySelector('.peck-focus-title')?.textContent ?? null,
            asked: document.querySelector('.peck-focus-asked')?.textContent ?? null,
            quote: document.querySelector('.peck-focus-quote')?.textContent ?? null,
            progress: document.querySelector('.peck-focus-progress .peck-label')?.textContent ?? null,
            notes: [...document.querySelectorAll('.peck-focus-note')].map((el) => el.textContent.trim()),
            ways: [...document.querySelectorAll('.peck-focus-way')].map((el) => el.textContent),
            background: getComputedStyle(document.querySelector('.peck-focus')).backgroundColor,
            look: document.querySelector('.peck-focus')?.getAttribute('data-look') ?? null,
            pageLook: document.documentElement.getAttribute('data-look'),
            pageBackground: getComputedStyle(document.body).backgroundColor,
            stored: localStorage.getItem('peck.focus.look'),
            scroll: root.scrollWidth,
            client: root.clientWidth,
            shortestSide: Math.min(...controls.map((b) => b.height)),
            strip: document.querySelector('.peck-strip')?.className ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: the server's own answer for the list, read fresh, never the phone's copy.</summary>
    private const string ReadHatchScript = """
        async (key) => {
          const response = await fetch(`/api/lists/${key}/full`, { cache: 'no-store' });
          return await response.json();
        }
        """;

    private static async Task<JsonElement> ReadFocusAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading Focus", ReadFocusScript);

    /// <summary>Waits for Hatch itself to hold `note` as a comment on the todo with this key; false if it never does.</summary>
    private static async Task<bool> HatchHasNoteAsync(E2eHarness harness, Deadline deadline, string key, string note)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var full = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, ListKey);
            foreach (var todo in full.GetProperty("open").EnumerateArray())
            {
                if (todo.GetProperty("key").GetString() != key) continue;
                if (todo.GetProperty("comments").EnumerateArray().Any(c => c.GetProperty("body").GetString() == note)) return true;
            }

            await Task.Delay(250);
        }

        return false;
    }

    /// <summary>Runs in the page: how Focus draws the bar's count, the foot and the history, for the moving-on cases.</summary>
    private const string ReadMovingScript = """
        () => ({
          path: location.pathname,
          title: document.querySelector('.peck-focus-title')?.textContent ?? null,
          count: document.querySelector('.peck-focus-count')?.textContent ?? null,
          next: document.querySelector('.peck-focus-next')?.textContent ?? null,
          buttons: [...document.querySelectorAll('.peck-focus-foot button')].map((el) => el.textContent),
          done: (() => { const el = document.querySelector('.peck-focus-done'); if (!el) return null; const box = el.getBoundingClientRect(); return { background: getComputedStyle(el).backgroundColor, width: box.width, height: box.height }; })(),
          notNowHeight: document.querySelector('.peck-focus-notnow')?.getBoundingClientRect().height ?? null,
          history: history.length,
          scroll: document.scrollingElement.scrollWidth,
          client: document.scrollingElement.clientWidth,
        })
        """;

    /// <summary>Runs in the page: the keys Hatch holds as open, and as done, for the list, read fresh.</summary>
    private const string ReadStatesScript = """
        async (key) => {
          const full = await (await fetch(`/api/lists/${key}/full`, { cache: 'no-store' })).json();
          return { open: full.open.map((t) => t.key), done: full.closed.filter((t) => t.state === 'done').map((t) => t.key) };
        }
        """;

    private async Task<(E2eHarness Harness, Deadline Deadline, string[] Keys)> StartAsync(string name, int lineAfter = 1)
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

        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Titles, lineAfter });
        output.WriteLine($"seeded: {seeded}");
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));
        var keys = seeded.GetProperty("keys").EnumerateArray().Select(k => k.GetString()!).ToArray();

        await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
        await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, Today);
        await harness.SetViewportAsync(deadline, 390, 844);

        // Light, so the dark below is Focus's own and not the device's.
        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        return (harness, deadline, keys);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Focus_OpensFromTheListAndATodosPage_LogsANote_AndClosesBack_AtPhoneWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, keys) = await StartAsync("PeckFocus");
        try
        {
            var page = harness.Page!;

            // From the list's masthead: the bare address, the top todo.
            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            var focus = await ReadFocusAsync(harness, deadline);
            output.WriteLine($"focus from the list: {focus}");
            Assert.Equal($"/peck/lists/{ListKey}/focus", focus.GetProperty("path").GetString());
            Assert.Equal("Focus", focus.GetProperty("word").GetString());
            Assert.Equal(Titles[0], focus.GetProperty("title").GetString());
            Assert.Contains("Theo", focus.GetProperty("asked").GetString());
            Assert.Contains("asked, from a meeting", focus.GetProperty("asked").GetString());
            Assert.Equal("“One page I can forward”", focus.GetProperty("quote").GetString());
            Assert.Equal("Progress", focus.GetProperty("progress").GetString());
            var notes = focus.GetProperty("notes").EnumerateArray().Select(n => n.GetString()!).ToList();
            Assert.Single(notes);
            Assert.Contains("Pulled last quarter’s numbers.", notes[0]);
            Assert.Contains("Drop", focus.GetProperty("ways").EnumerateArray().Select(w => w.GetString()));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-focus-1-from-the-list")}");

            // Dark whatever the device says (it is set to light), and it fits a phone: nothing scrolls sideways, every control is a thumb tall.
            Assert.Equal("night", focus.GetProperty("look").GetString());
            Assert.Equal("rgb(20, 18, 15)", focus.GetProperty("background").GetString());
            Assert.True(focus.GetProperty("scroll").GetInt32() <= focus.GetProperty("client").GetInt32(), $"Focus scrolls sideways at 390px: {focus}");
            Assert.True(focus.GetProperty("shortestSide").GetDouble() >= 44, $"a control is under 44px tall: {focus}");

            // An empty note is never sent: Log is off until there is something to say.
            var input = page.Locator(".peck-focus-log-input");
            var log = page.GetByRole(AriaRole.Button, new() { Name = "Log", Exact = true });
            Assert.True(await deadline.BoundAsync("reading Log", () => log.IsDisabledAsync()));

            // A note shows at once, and Hatch has it as a comment.
            const string note = "Called the printer about the proof";
            await deadline.BoundAsync("typing a note", () => input.FillAsync(note));
            await deadline.BoundAsync("logging it", () => log.ClickAsync());
            await deadline.BoundAsync("reading two notes", () => Assertions.Expect(page.Locator(".peck-focus-note")).ToHaveCountAsync(2));
            await deadline.BoundAsync("reading the note box cleared", () => Assertions.Expect(input).ToHaveValueAsync(""));
            var afterLog = await ReadFocusAsync(harness, deadline);
            Assert.Contains(note, afterLog.GetProperty("notes").EnumerateArray().Last().GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-focus-2-note-logged")}");
            Assert.True(await HatchHasNoteAsync(harness, deadline, keys[0], note), "Hatch never received the note as a comment");

            // A hard refresh lands on the same screen, with the note.
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            await deadline.BoundAsync("reading two notes after a refresh", () => Assertions.Expect(page.Locator(".peck-focus-note")).ToHaveCountAsync(2));
            var refreshed = await ReadFocusAsync(harness, deadline);
            Assert.Equal($"/peck/lists/{ListKey}/focus", refreshed.GetProperty("path").GetString());
            Assert.Equal(Titles[0], refreshed.GetProperty("title").GetString());

            // Close goes back to the list, where the person came from.
            await deadline.BoundAsync("closing", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            Assert.EndsWith($"/peck/lists/{ListKey}", new Uri(page.Url).AbsolutePath);

            // From a todo's page: its own address, that todo, and Close goes back to the page.
            await deadline.BoundAsync("opening the second todo's row", () => page.Locator($"a[href='/peck/lists/{ListKey}/todos/{keys[1]}']").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "a.peck-focus-button");
            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            var fromPage = await ReadFocusAsync(harness, deadline);
            output.WriteLine($"focus from the page: {fromPage}");
            Assert.Equal($"/peck/lists/{ListKey}/focus/{keys[1]}", fromPage.GetProperty("path").GetString());
            Assert.Equal(Titles[1], fromPage.GetProperty("title").GetString());
            Assert.Equal("Progress", fromPage.GetProperty("progress").GetString());
            Assert.Empty(fromPage.GetProperty("notes").EnumerateArray());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-focus-3-from-a-todos-page")}");

            await deadline.BoundAsync("closing back to the page", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the todo's page", () => Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex($"/peck/lists/{ListKey}/todos/{keys[1]}$")));

            // Opened straight at its own address, there is nothing of Peck's behind it: Close goes to the todo's page.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{keys[2]}");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            Assert.Equal(Titles[2], (await ReadFocusAsync(harness, deadline)).GetProperty("title").GetString());
            await deadline.BoundAsync("closing a fresh load", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the todo's page", () => Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex($"/peck/lists/{ListKey}/todos/{keys[2]}$")));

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

    private async Task<JsonElement> ReadMovingAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading Focus's count and foot", ReadMovingScript);

    /// <summary>
    /// Not now on the first of three above the line, Done on the second, Done on the third, with the
    /// signal on or off: what the bar counts, what the foot names, that the history does not grow,
    /// what Hatch holds at the end, and the one line the list says. The first is passed over, so the
    /// third is the last: Done on it closes to the list.
    /// </summary>
    private async Task MoveDownTheLineAsync(string name, bool offline)
    {
        var (harness, deadline, keys) = await StartAsync(name, lineAfter: 2);
        try
        {
            var page = harness.Page!;
            if (offline) await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));

            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            await deadline.BoundAsync("reading the first count", () => Assertions.Expect(page.Locator(".peck-focus-count")).ToHaveTextAsync("1 of 3 today"));
            var first = await ReadMovingAsync(harness, deadline);
            output.WriteLine($"first: {first}");
            Assert.Equal(Titles[0], first.GetProperty("title").GetString());
            Assert.Equal($"Next: {Titles[1]}", first.GetProperty("next").GetString());
            Assert.Equal(new[] { "Done", "Not now" }, first.GetProperty("buttons").EnumerateArray().Select(b => b.GetString()!).ToArray());

            // Done is the wide button in the accent colour, Not now sits beside it, and both are a thumb tall; nothing scrolls sideways.
            var done = first.GetProperty("done");
            Assert.Equal("rgb(255, 106, 51)", done.GetProperty("background").GetString());
            Assert.True(done.GetProperty("width").GetDouble() > 150, $"Done is not wide: {first}");
            Assert.True(done.GetProperty("height").GetDouble() >= 44 && first.GetProperty("notNowHeight").GetDouble() >= 44, $"a button is under 44px tall: {first}");
            Assert.True(first.GetProperty("scroll").GetInt32() <= first.GetProperty("client").GetInt32(), $"Focus scrolls sideways at 390px: {first}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-5-first-of-three{(offline ? "-no-signal" : "")}")}");
            var history = first.GetProperty("history").GetInt32();

            // Not now writes nothing and opens the second.
            await deadline.BoundAsync("pressing Not now", () => page.GetByRole(AriaRole.Button, new() { Name = "Not now", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the second title", () => Assertions.Expect(page.Locator(FocusTitle)).ToHaveTextAsync(Titles[1]));
            await deadline.BoundAsync("reading the second count", () => Assertions.Expect(page.Locator(".peck-focus-count")).ToHaveTextAsync("2 of 3 today"));
            var second = await ReadMovingAsync(harness, deadline);
            output.WriteLine($"second: {second}");
            Assert.Equal($"/peck/lists/{ListKey}/focus/{keys[1]}", second.GetProperty("path").GetString());
            Assert.Equal($"Next: {Titles[2]}", second.GetProperty("next").GetString());
            Assert.Equal(history, second.GetProperty("history").GetInt32());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-6-second-of-three{(offline ? "-no-signal" : "")}")}");

            // Done on the second: the first was passed over, so the third is next, and the count has moved with the done.
            await deadline.BoundAsync("pressing Done on the second", () => page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the third title", () => Assertions.Expect(page.Locator(FocusTitle)).ToHaveTextAsync(Titles[2]));
            await deadline.BoundAsync("reading the third count", () => Assertions.Expect(page.Locator(".peck-focus-count")).ToHaveTextAsync("3 of 3 today"));
            // The count reads the same before and after the screen re-reads the copy with the done in it, so the foot is waited for too: for a frame it still names the second.
            await deadline.BoundAsync("reading the third foot", () => Assertions.Expect(page.Locator(".peck-focus-next")).ToHaveTextAsync("Last one."));
            var third = await ReadMovingAsync(harness, deadline);
            output.WriteLine($"third: {third}");
            Assert.Equal($"/peck/lists/{ListKey}/focus/{keys[2]}", third.GetProperty("path").GetString());
            Assert.Equal("Last one.", third.GetProperty("next").GetString());
            Assert.Equal(history, third.GetProperty("history").GetInt32());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-7-last-one{(offline ? "-no-signal" : "")}")}");

            // Done on the last one: no next, so focus closes to the list, which says the one line.
            await deadline.BoundAsync("pressing Done on the third", () => page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            Assert.EndsWith($"/peck/lists/{ListKey}", new Uri(page.Url).AbsolutePath);
            await deadline.BoundAsync("reading the list's line", () => Assertions.Expect(page.Locator(".peck-list-focus-line")).ToHaveTextAsync("2 done in focus · 1 left above the line"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-8-the-list-after{(offline ? "-no-signal" : "")}")}");

            if (offline) await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));

            // Hatch holds the two done and the one passed over still open: Not now wrote nothing.
            var held = false;
            for (var attempt = 0; attempt < 40 && !held; attempt++)
            {
                var states = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadStatesScript, ListKey);
                var open = states.GetProperty("open").EnumerateArray().Select(k => k.GetString()!).ToList();
                var closed = states.GetProperty("done").EnumerateArray().Select(k => k.GetString()!).ToList();
                held = open.SequenceEqual([keys[0]]) && closed.Order().SequenceEqual(new[] { keys[1], keys[2] }.Order());
                if (!held) await Task.Delay(250);
            }

            Assert.True(held, "Hatch never held the second and third as done with the first still open");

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
    /// HA-3037's acceptance: the three dots open a menu offering Night, Day and Orange;
    /// each look is painted on Focus's root and the page's, whatever the device says (it is
    /// light here, so Night proves Focus does not follow it); the choice is kept on the
    /// phone and holds after a reload; and leaving Focus gives the page back to the device.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheFocusMenu_PicksNightDayOrOrange_AndTheChoiceHoldsAfterAReload_AtPhoneWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, _) = await StartAsync("PeckFocusLooks");
        try
        {
            var page = harness.Page!;
            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);

            // Night is the look until the person picks one, though the device is light.
            var first = await ReadFocusAsync(harness, deadline);
            Assert.Equal("night", first.GetProperty("look").GetString());
            Assert.Equal("night", first.GetProperty("pageLook").GetString());
            Assert.Equal("rgb(20, 18, 15)", first.GetProperty("background").GetString());
            Assert.Equal(JsonValueKind.Null, first.GetProperty("stored").ValueKind);

            async Task<JsonElement> PickAsync(string name, string slug)
            {
                await deadline.BoundAsync("opening the menu", () => page.GetByRole(AriaRole.Button, new() { Name = "Focus menu", Exact = true }).ClickAsync());
                var sheet = page.Locator("dialog.peck-sheet");
                await deadline.BoundAsync("reading the menu", () => Assertions.Expect(sheet).ToBeVisibleAsync());
                var names = await deadline.BoundAsync("reading the looks", () => sheet.Locator("input[type=radio]").EvaluateAllAsync<string[]>("els => els.map((el) => el.parentElement.textContent.trim())"));
                Assert.Equal(new[] { "Night", "Day", "Orange" }, names);
                await deadline.BoundAsync($"picking {name}", () => sheet.GetByRole(AriaRole.Radio, new() { Name = name, Exact = true }).CheckAsync());

                // It applies at once, with the sheet still open over it.
                await deadline.BoundAsync($"reading {name} applied", () => Assertions.Expect(page.Locator(".peck-focus")).ToHaveAttributeAsync("data-look", slug));
                await deadline.BoundAsync("reading the menu still open", () => Assertions.Expect(sheet).ToBeVisibleAsync());
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-looks-{slug}-menu")}");
                await deadline.BoundAsync("closing the menu", () => sheet.Locator(".peck-sheet-close").ClickAsync());
                await deadline.BoundAsync("reading the menu shut", () => Assertions.Expect(sheet).ToHaveCountAsync(0));

                var read = await ReadFocusAsync(harness, deadline);
                output.WriteLine($"focus in {slug}: {read}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-looks-{slug}")}");
                Assert.Equal(slug, read.GetProperty("look").GetString());
                Assert.Equal(slug, read.GetProperty("pageLook").GetString());
                Assert.Equal(slug, read.GetProperty("stored").GetString());
                Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"Focus scrolls sideways at 390px: {read}");
                return read;
            }

            var day = await PickAsync("Day", "day");
            Assert.Equal("rgb(250, 247, 242)", day.GetProperty("background").GetString());
            Assert.Equal("rgb(250, 247, 242)", day.GetProperty("pageBackground").GetString());

            var orange = await PickAsync("Orange", "orange");
            Assert.Equal("rgb(255, 90, 31)", orange.GetProperty("background").GetString());
            Assert.Equal("rgb(255, 90, 31)", orange.GetProperty("pageBackground").GetString());

            // The choice holds after a reload.
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            var reloaded = await ReadFocusAsync(harness, deadline);
            Assert.Equal("orange", reloaded.GetProperty("look").GetString());
            Assert.Equal("rgb(255, 90, 31)", reloaded.GetProperty("background").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-focus-looks-orange-after-reload")}");

            // Leaving Focus gives the page back to the device (light here): the choice is Focus's alone.
            await deadline.BoundAsync("closing", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            Assert.Null(await deadline.BoundAsync("reading the page's look", () => page.EvaluateAsync<string?>("() => document.documentElement.getAttribute('data-look')")));
            Assert.Equal("rgb(250, 247, 242)", await deadline.BoundAsync("reading the list's paint", () => page.EvaluateAsync<string>("() => getComputedStyle(document.body).backgroundColor")));

            // Back in Focus it is still orange; Night is picked again, and the light device does not win.
            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            Assert.Equal("orange", (await ReadFocusAsync(harness, deadline)).GetProperty("look").GetString());
            var night = await PickAsync("Night", "night");
            Assert.Equal("rgb(20, 18, 15)", night.GetProperty("background").GetString());
            Assert.Equal("rgb(20, 18, 15)", night.GetProperty("pageBackground").GetString());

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task NotNowAndDone_MoveDownALineOfThree_CountAndNameTheNext_AndCloseToTheListsOneLine()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await MoveDownTheLineAsync("PeckFocusMoves", offline: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_NotNowAndDone_MoveDownALineOfThree_AndTheQueueCatchesUp()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await MoveDownTheLineAsync("PeckFocusMovesOffline", offline: true);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_Focus_ShowsANoteAtOnce_KeepsTheStrip_AndTheQueueCatchesUp()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, keys) = await StartAsync("PeckFocusOffline");
        try
        {
            var page = harness.Page!;
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));

            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            var offline = await ReadFocusAsync(harness, deadline);
            output.WriteLine($"focus, offline: {offline}");
            Assert.Equal(Titles[0], offline.GetProperty("title").GetString());
            Assert.Equal("night", offline.GetProperty("look").GetString());

            // The strip stays under the bar, and says there is no signal.
            await deadline.BoundAsync("reading the strip", () => Assertions.Expect(page.Locator(".peck-strip--no-signal")).ToBeVisibleAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-focus-4-no-signal")}");

            const string note = "Wrote it as a range for now";
            await deadline.BoundAsync("typing a note offline", () => page.Locator(".peck-focus-log-input").FillAsync(note));
            await deadline.BoundAsync("logging it offline", () => page.GetByRole(AriaRole.Button, new() { Name = "Log", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading two notes offline", () => Assertions.Expect(page.Locator(".peck-focus-note")).ToHaveCountAsync(2));
            Assert.Contains(note, (await ReadFocusAsync(harness, deadline)).GetProperty("notes").EnumerateArray().Last().GetString());

            // Close works offline too: the list is read from the phone.
            await deadline.BoundAsync("closing offline", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Today);

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            Assert.True(await HatchHasNoteAsync(harness, deadline, keys[0], note), "Hatch never received the note logged with no signal");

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

    private const string OpenSheet = "dialog.peck-sheet[open]";

    /// <summary>Runs in the page: Hatch's own open todos for the list as title and key, read fresh.</summary>
    private const string ReadOpenScript = """
        async (key) => {
          const full = await (await fetch(`/api/lists/${key}/full`, { cache: 'no-store' })).json();
          return full.open.map((t) => ({ key: t.key, title: t.title }));
        }
        """;

    /// <summary>
    /// Splits the todo Focus is on: opens the sheet from the row of ways out, retitles the first,
    /// writes the second, and presses Split. Answers once the sheet has shut.
    /// </summary>
    private async Task SplitInFocusAsync(E2eHarness harness, Deadline deadline, string first, string second)
    {
        var page = harness.Page!;
        await deadline.BoundAsync("pressing Split", () => page.Locator(".peck-focus-way", new() { HasTextString = "Split" }).ClickAsync());
        await harness.WaitForVisibleAsync(deadline, OpenSheet);
        await deadline.BoundAsync("reading the sheet's title", () => Assertions.Expect(page.Locator($"{OpenSheet} h2")).ToHaveTextAsync("Split this todo"));
        var save = page.Locator(OpenSheet).GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true });
        Assert.True(await deadline.BoundAsync("reading Split", () => save.IsDisabledAsync()), "Split was on with nothing in the second");
        await deadline.BoundAsync("writing the first", () => page.Locator($"{OpenSheet} input[name=first]").FillAsync(first));
        await deadline.BoundAsync("writing the second", () => page.Locator($"{OpenSheet} input[name=second]").FillAsync(second));
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-focus-split-sheet")}");
        await deadline.BoundAsync("pressing Enter in the second", () => page.Locator($"{OpenSheet} input[name=second]").PressAsync("Enter"));
        await deadline.BoundAsync("reading the sheet shut", () => Assertions.Expect(page.Locator(OpenSheet)).ToHaveCountAsync(0));
    }

    /// <summary>
    /// A split from Focus, with the signal on or off: the address does not change, the first's
    /// title changes in place, the foot names the second at once, and Done on the first opens it.
    /// Hatch ends up holding both titles, and the second's page says it was split off the first.
    /// </summary>
    private async Task SplitInFocusCaseAsync(string name, bool offline)
    {
        var (harness, deadline, keys) = await StartAsync(name);
        try
        {
            var page = harness.Page!;
            if (offline) await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));

            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            var before = await ReadFocusAsync(harness, deadline);
            Assert.Equal($"/peck/lists/{ListKey}/focus", before.GetProperty("path").GetString());
            Assert.Contains("Split", before.GetProperty("ways").EnumerateArray().Select(w => w.GetString()));

            const string firstRenamed = "Draft the scope note: outline";
            const string second = "Draft the scope note: costs";
            await SplitInFocusAsync(harness, deadline, firstRenamed, second);

            // The screen stays on the first, renamed in place, and the foot names the second.
            await deadline.BoundAsync("reading the renamed first", () => Assertions.Expect(page.Locator(FocusTitle)).ToHaveTextAsync(firstRenamed));
            await deadline.BoundAsync("reading the foot", () => Assertions.Expect(page.Locator(".peck-focus-next")).ToHaveTextAsync($"Next: {second}"));
            var after = await ReadMovingAsync(harness, deadline);
            output.WriteLine($"after the split: {after}");
            Assert.Equal($"/peck/lists/{ListKey}/focus", after.GetProperty("path").GetString());
            Assert.Equal(before.GetProperty("notes").GetArrayLength(), (await ReadFocusAsync(harness, deadline)).GetProperty("notes").GetArrayLength());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-focus-split-after{(offline ? "-no-signal" : "")}")}");

            // Done on the first opens the second.
            await deadline.BoundAsync("pressing Done", () => page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the second", () => Assertions.Expect(page.Locator(FocusTitle)).ToHaveTextAsync(second));

            if (offline) await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));

            // Hatch ends up holding the second as a todo of its own, and the first under its new title (done).
            JsonElement open = default;
            var found = false;
            for (var attempt = 0; attempt < 40 && !found; attempt++)
            {
                open = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadOpenScript, ListKey);
                found = open.EnumerateArray().Any(t => t.GetProperty("title").GetString() == second);
                if (!found) await Task.Delay(250);
            }

            Assert.True(found, $"Hatch never held the second todo: {open}");
            var secondKey = open.EnumerateArray().First(t => t.GetProperty("title").GetString() == second).GetProperty("key").GetString()!;
            var firstClosed = false;
            JsonElement full = default;
            for (var attempt = 0; attempt < 80 && !firstClosed; attempt++)
            {
                full = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, ListKey);
                firstClosed = full.GetProperty("closed").EnumerateArray().Any(t => t.GetProperty("key").GetString() == keys[0] && t.GetProperty("title").GetString() == firstRenamed);
                if (!firstClosed) await Task.Delay(250);
            }

            Assert.True(firstClosed, $"Hatch never held the first as done under its new title: {string.Join(", ", full.GetProperty("closed").EnumerateArray().Select(t => $"{t.GetProperty("key")} {t.GetProperty("title")} {t.GetProperty("state")}"))} | open: {string.Join(", ", full.GetProperty("open").EnumerateArray().Select(t => $"{t.GetProperty("key")} {t.GetProperty("title")}"))}");

            // After a refresh both have keys: the second's page says it was split off the first.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{secondKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
            await deadline.BoundAsync("reading the second's trail", () => Assertions.Expect(page.Locator(".peck-todo-trail-list")).ToContainTextAsync($"split it off {keys[0]}"));
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
            await deadline.BoundAsync("reading the first's trail", () => Assertions.Expect(page.Locator(".peck-todo-trail-list")).ToContainTextAsync($"split it in two, making {secondKey}"));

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Split_InFocus_StaysOnTheFirst_ShowsTheSecondAsNext_AndBothReachHatch()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await SplitInFocusCaseAsync("PeckFocusSplit", offline: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_Split_InFocus_ShowsTheSecondAtOnce_AndBothReachHatchWhenTheSignalReturns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await SplitInFocusCaseAsync("PeckFocusSplitOffline", offline: true);
    }
}
