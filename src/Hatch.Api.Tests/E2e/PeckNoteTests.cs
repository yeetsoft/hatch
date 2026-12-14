using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3267's acceptance, in a real browser: while clocked in, the bar holds <c>What did you just do?</c>, which opens
/// the note form at <c>/peck/note</c>. A note is saved with Ctrl+Enter or Command+Enter and shows under the box as
/// markdown, a draft survives leaving the form and a reload, with no signal Save says so and the text stays, and
/// with no session the form offers Clock in. The form is also left for from Focus and from a meeting, and Back
/// returns to each. Drawn at 390 and 1280 pixels, light and dark; the shots are left in the case's artifact directory.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckClockTests"/> does.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckNoteTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "NOTE";

    private const string Bar = "section.peck-clocked-in";

    private const string BarNoteButton = "section.peck-clocked-in .peck-clocked-in-note";

    private const string Box = "#peck-note-box";

    private const string Notes = ".peck-note-list .peck-note";

    private const string SeedScript = """
        async ([key]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const title of ['Draft the scope note', 'Water the herbs']) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[keys.length - 1] })).status);
          return { statuses };
        }
        """;

    private const string ClockScript = """
        async ([path]) => {
          const response = await fetch(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
          return response.status;
        }
        """;

    private const string NoteScript = """
        async ([text]) => {
          const running = await (await fetch('/api/me/work-sessions/running')).json();
          const response = await fetch(`/api/me/work-sessions/${running.session.id}/entries`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ id: crypto.randomUUID(), text }),
          });
          return response.status;
        }
        """;

    /// <summary>Runs in the page: what the bar and the form are, as a person sees them.</summary>
    private const string ReadScript = """
        () => {
          const root = document.scrollingElement;
          const small = [...document.querySelectorAll('.peck-clocked-in button, .peck-note-form button, .peck-note-box, .peck-todo-back')]
            .filter((el) => el.getBoundingClientRect().height < 43.5)
            .map((el) => `${el.className}: ${el.getBoundingClientRect().height}`);
          const bar = document.querySelector('.peck-clocked-in');
          return {
            path: location.pathname,
            scroll: root.scrollWidth,
            client: root.clientWidth,
            small,
            barHeight: bar?.getBoundingClientRect().height ?? 0,
            barButtons: [...(bar?.querySelectorAll('button') ?? [])].map((b) => b.textContent.trim()),
            focused: document.activeElement?.id ?? document.activeElement?.tagName ?? null,
            box: document.querySelector('#peck-note-box')?.value ?? null,
            saveDisabled: [...document.querySelectorAll('.peck-note-form button[type=submit]')].map((b) => b.disabled)[0] ?? null,
            notes: [...document.querySelectorAll('.peck-note-list .peck-note')].map((n) => ({
              time: n.querySelector('time')?.textContent ?? null,
              html: n.querySelector('.peck-note-text')?.innerHTML ?? null,
            })),
          };
        }
        """;

    private const string LongNote =
        "Went through the **whole** migration plan and found three problems.\n\n" +
        "- the first one is that `nothing_has_a_break_in_it_at_all_so_this_word_is_very_long_indeed_and_must_wrap` runs wide\n" +
        "- the second is a link: https://example.com/a/very/long/address/that/goes/on/and/on/and/on/and/on/and/on/and/on\n" +
        "- the third is <script>alert(1)</script> left in by hand\n\n" +
        "Then wrote it all up for the review, with every step spelled out, so that the next person to read it has no questions " +
        "and does not need to ask me what I meant by any of it, which is the point of writing it down in the first place.";

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);

    private async Task ShotsAsync(E2eHarness harness, Deadline deadline, string name, bool computer = true)
    {
        var page = harness.Page!;
        foreach (var (width, height, label) in computer ? new[] { (390, 844, "390"), (1280, 900, "1280") } : new[] { (390, 844, "390") })
        {
            await harness.SetViewportAsync(deadline, width, height);
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("emulating the scheme", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await deadline.BoundAsync("letting it draw", () => page.WaitForTimeoutAsync(150));
                var read = await ReadAsync(harness, deadline);
                Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"{name} scrolls sideways at {label} {scheme}: {read}");
                Assert.True(read.GetProperty("small").GetArrayLength() == 0, $"{name} has a control under 44px at {label} {scheme}: {read}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-note-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    private async Task<(E2eHarness Harness, Deadline Deadline, IPage Page)> StartAsync(string name, bool clockedIn = true, bool aNote = false)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(File.Exists(E2eHarness.PeckBundleIndex()), "build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");
        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);

        await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
        var page = harness.Page!;
        await harness.WaitForVisibleAsync(deadline, "h1:text-is(\"Today\")");
        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey });
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));
        await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
        await harness.SetViewportAsync(deadline, 390, 844);

        if (clockedIn)
        {
            Assert.Equal(200, (await harness.EvaluateAsync<JsonElement>(deadline, "clocking in", ClockScript, new object[] { "/api/me/work-sessions/clock-in" })).GetInt32());
            if (aNote) Assert.Equal(200, (await harness.EvaluateAsync<JsonElement>(deadline, "writing a note", NoteScript, new object[] { "A note made before the form opened" })).GetInt32());
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Bar);
        }

        return (harness, deadline, page);
    }

    private static async Task EndAsync(E2eHarness harness, Exception? failure)
    {
        if (failure is not null) harness.Fail();
        await harness.DisposeAsync();
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNoteForm_SavesAndShowsNotes_AndKeepsADraft_AtPhoneAndComputerWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckNote");
        Exception? failure = null;
        try
        {
            // Clocked in: the bar holds the new button beside the others, and fits.
            var bar = await ReadAsync(harness, deadline);
            output.WriteLine($"the bar: {bar}");
            Assert.Equal(new[] { "What did you just do?", "Started earlier?", "Clock out" }, bar.GetProperty("barButtons").EnumerateArray().Select(b => b.GetString()).ToArray());
            await ShotsAsync(harness, deadline, "1-bar-on-a-list");

            // The button opens the form, which has no such button of its own.
            await harness.ClickAsync(deadline, BarNoteButton);
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("waiting for the address", () => page.WaitForURLAsync("**/peck/note"));
            Assert.Equal(0, await page.Locator(BarNoteButton).CountAsync());
            await deadline.BoundAsync("reading the empty notes", () => Assertions.Expect(page.GetByText("No notes yet.")).ToBeVisibleAsync());
            var empty = await ReadAsync(harness, deadline);
            output.WriteLine($"empty form: {empty}");
            Assert.Equal("peck-note-box", empty.GetProperty("focused").GetString());
            Assert.True(empty.GetProperty("saveDisabled").GetBoolean());
            await ShotsAsync(harness, deadline, "2-empty");

            // Ctrl+Enter saves; the box is empty and keeps the focus, and the note is drawn as markdown.
            await deadline.BoundAsync("typing", () => page.Keyboard.TypeAsync("Fixed the **login** bug"));
            await deadline.BoundAsync("saving with Ctrl+Enter", () => page.Keyboard.PressAsync("Control+Enter"));
            await deadline.BoundAsync("waiting for the note", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(1));
            var first = await ReadAsync(harness, deadline);
            output.WriteLine($"after Ctrl+Enter: {first}");
            Assert.Equal("", first.GetProperty("box").GetString());
            Assert.Equal("peck-note-box", first.GetProperty("focused").GetString());
            Assert.Contains("<strong>login</strong>", first.GetProperty("notes")[0].GetProperty("html").GetString());

            // Command+Enter saves the long one; the script is gone and nothing runs sideways.
            await harness.InsertTextAsync(deadline, LongNote);
            await deadline.BoundAsync("saving with Command+Enter", () => page.Keyboard.PressAsync("Meta+Enter"));
            await deadline.BoundAsync("waiting for the second note", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(2));
            var second = await ReadAsync(harness, deadline);
            var longHtml = second.GetProperty("notes")[1].GetProperty("html").GetString()!;
            Assert.DoesNotContain("<script", longHtml);
            Assert.Contains("<strong>whole</strong>", longHtml);
            Assert.Matches(@"^\d\d:\d\d$", second.GetProperty("notes")[0].GetProperty("time").GetString()!);
            await ShotsAsync(harness, deadline, "3-with-notes");

            // A blank box sends nothing, by key or by button.
            await deadline.BoundAsync("typing spaces", () => page.Keyboard.TypeAsync("   "));
            await deadline.BoundAsync("pressing Ctrl+Enter on spaces", () => page.Keyboard.PressAsync("Control+Enter"));
            await deadline.BoundAsync("letting it settle", () => page.WaitForTimeoutAsync(400));
            Assert.Equal(2, await page.Locator(Notes).CountAsync());
            await deadline.BoundAsync("clearing the spaces", () => page.Locator(Box).FillAsync(""));

            // A draft stays through leaving the form and through a reload, and goes on a save.
            await deadline.BoundAsync("typing a draft", () => page.Keyboard.TypeAsync("half a thought"));
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await deadline.BoundAsync("waiting for the list", () => page.WaitForURLAsync($"**/peck/lists/{ListKey}"));
            await harness.WaitForVisibleAsync(deadline, BarNoteButton);
            await harness.ClickAsync(deadline, BarNoteButton);
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("reading the draft back", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync("half a thought"));
            await deadline.BoundAsync("reloading the form", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("reading the draft after a reload", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync("half a thought"));
            await deadline.BoundAsync("saving the draft", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the third note", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(3));
            await deadline.BoundAsync("reloading once more", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("reading the box after the save", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync(""));

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNoteForm_NeedsSignalToSaveAndToShow()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckNoteOffline", aNote: true);
        Exception? failure = null;
        try
        {
            // No signal: Save says so and the text stays; the form opened with none says the notes need signal.
            await harness.GoToAsync(deadline, "/peck/note");
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("waiting for the note read", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(1));
            await deadline.BoundAsync("typing offline", () => page.Keyboard.TypeAsync("written with no signal"));
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("saving offline", () => page.Keyboard.PressAsync("Control+Enter"));
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(page.GetByText("Saving a note needs signal.")).ToBeVisibleAsync());
            await deadline.BoundAsync("keeping the text", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync("written with no signal"));
            await ShotsAsync(harness, deadline, "4-save-needs-signal", computer: false);
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, BarNoteButton);
            await harness.ClickAsync(deadline, BarNoteButton);
            await deadline.BoundAsync("reading the notes sentence", () => Assertions.Expect(page.GetByText("Notes need signal to show.")).ToBeVisibleAsync());
            await deadline.BoundAsync("reading the kept draft", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync("written with no signal"));
            await ShotsAsync(harness, deadline, "5-notes-need-signal");
            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("reading the notes again", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(1));

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNoteForm_IsLeftForFromFocusAndAMeeting_AndBackReturns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckNoteFocus");
        Exception? failure = null;
        try
        {
            // Focus and a meeting are left for the form and come back.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, "a.peck-focus-button");
            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, ".peck-focus-title");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-note-6-focus-with-bar-390-light")}");
            await harness.ClickAsync(deadline, BarNoteButton);
            await harness.WaitForVisibleAsync(deadline, Box);
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, ".peck-focus-title");
            Assert.Contains("/focus", (await ReadAsync(harness, deadline)).GetProperty("path").GetString());
            await deadline.BoundAsync("closing Focus", () => page.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync());

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await deadline.BoundAsync("opening the meeting sheet", () => page.GetByRole(AriaRole.Button, new() { Name = "Start a meeting" }).ClickAsync());
            await deadline.BoundAsync("starting the meeting", () => page.Locator("dialog.peck-sheet[open]").GetByRole(AriaRole.Button, new() { Name = "Start", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");
            await harness.WaitForVisibleAsync(deadline, BarNoteButton);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-note-7-meeting-with-bar-390-light")}");
            await harness.ClickAsync(deadline, BarNoteButton);
            await harness.WaitForVisibleAsync(deadline, Box);
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");
            await deadline.BoundAsync("reading the bar", () => Assertions.Expect(page.Locator(BarNoteButton)).ToBeVisibleAsync());

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNoteForm_WithNoSessionOffersClockIn()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckNoteNoSession", clockedIn: false);
        Exception? failure = null;
        try
        {
            // No session: the form says so and offers Clock in, which brings the box.
            await harness.GoToAsync(deadline, "/peck/note");
            await deadline.BoundAsync("reading the no-session sentence", () => Assertions.Expect(page.GetByText("You are not clocked in")).ToBeVisibleAsync());
            await ShotsAsync(harness, deadline, "8-no-session");
            await deadline.BoundAsync("clocking in from the form", () => page.GetByRole(AriaRole.Button, new() { Name = "Clock in", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("reading the new session's notes", () => Assertions.Expect(page.GetByText("No notes yet.")).ToBeVisibleAsync());

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }
}
