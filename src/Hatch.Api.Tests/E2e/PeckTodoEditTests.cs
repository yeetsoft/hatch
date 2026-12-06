using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3127's acceptance, in a real browser: every field of a todo changes on
/// its own page where it stands - the title, who asked, where it came from,
/// the due date and who does it - each as one change that shows at once and
/// reaches Hatch; a reload reads them back; a sheet opens at 390px, light and
/// dark, with the viewport cut down as an on-screen keyboard cuts it; and
/// with no signal a rename shows at once and lands when signal returns.
/// Seeded through the API, as <see cref="PeckTodoPageTests"/> does. Chromium
/// on the <see cref="DeviceProfile.IPhone14ProChromium"/> profile; the wall is
/// off, so the person is the one at the machine.
/// <para>
/// HA-3128's acceptance is the second case: the same page ticks, drops and
/// reopens the todo. The parent story asks for one case that does fields and
/// closing together; two cases in the one class cover the same ground and keep
/// each under its own time budget, so the summary of the second says so.
/// </para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckTodoEditTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The closing case makes a dozen round trips to Hatch and measures four layouts, so it gets a longer budget than the fields case.</summary>
    private const int CloseCaseBudgetSeconds = 270;

    private const int CloseCaseTimeoutMs = (CloseCaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Title = "Plant the seed";

    private const string NewTitle = "Plant the oats";

    private const string OfflineTitle = "Plant the oats, late";

    private const string Quote = "could you plant these by Friday?";

    private const string Link = "https://example.test/mail/2";

    /// <summary>
    /// Runs in the page: a deferred column (a fresh install has none), the list,
    /// two todos placed above nothing in particular - one asked for by Theo,
    /// one by Ana, so the Asked by sheet has two names to choose from. Answers
    /// every call's status and the first todo's key.
    /// </summary>
    private const string SeedScript = """
        async ([key, title]) => {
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

          const deferred = await post('/api/statuses', { name: 'dropped', isDeferred: true });
          const list = await post('/api/lists', { key, name: 'Chores' });
          const first = await post(`/api/lists/${key}/todos`, { title, askedBy: { name: 'Theo' } });
          const second = await post(`/api/lists/${key}/todos`, { title: 'Water plants', askedBy: { name: 'Ana' } });
          const placeFirst = await put(`/api/todos/${first.json?.key}/place`);
          const placeSecond = await put(`/api/todos/${second.json?.key}/place`);

          return {
            statuses: [deferred, list, first, second, placeFirst, placeSecond].map((r) => r.status),
            key: first.json?.key,
          };
        }
        """;

    /// <summary>Runs in the page: what the page says of each field, read from the DOM.</summary>
    private const string ReadPageScript = """
        () => {
          const label = (prefix) => document.querySelector(`button[aria-label^="${prefix}"]`)?.getAttribute('aria-label') ?? null;
          return {
            title: document.querySelector('.peck-title-button')?.textContent ?? null,
            askedBy: label('Asked by:'),
            who: label('Who does it:'),
            due: label('Due:'),
            kind: document.querySelector('[role="radio"][aria-checked="true"]')?.textContent ?? null,
            quote: document.querySelector('.peck-quote-input')?.value ?? null,
            link: document.querySelector('input[type="url"]')?.value ?? null,
          };
        }
        """;

    /// <summary>Runs in the page, so the session cookie goes with it: Hatch's own reading of one todo.</summary>
    private const string ReadIssueScript = """
        (key) => fetch(`/api/issues/${key}`).then((r) => r.json())
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          const dialog = document.querySelector('dialog[open]');
          const box = dialog?.getBoundingClientRect();
          return { scroll: root.scrollWidth, client: root.clientWidth, dialogRight: box ? box.right : null };
        }
        """;

    /// <summary>Runs in the page: where the Undo bar and the comment bar stand, and whether anything is wider than the window.</summary>
    private const string UndoFitScript = """
        () => {
          const undo = document.querySelector('.peck-undo')?.getBoundingClientRect();
          const bar = document.querySelector('.peck-comment-bar')?.getBoundingClientRect();
          const root = document.scrollingElement;
          return {
            undoTop: undo ? undo.top : null,
            undoBottom: undo ? undo.bottom : null,
            undoRight: undo ? undo.right : null,
            barTop: bar ? bar.top : null,
            barHeight: bar ? bar.height : null,
            height: window.innerHeight,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    private const string FocusedLabelScript = "() => document.activeElement?.getAttribute('aria-label') ?? document.activeElement?.tagName ?? null";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ChangesEveryFieldOfATodoWhereItStands_AndHoldsOffline()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckTodoEdit");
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new[] { ListKey, Title });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var key = seeded.GetProperty("key").GetString()!;

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            await deadline.BoundAsync("opening the todo", () => harness.Page!.GotoAsync($"/peck/lists/{ListKey}/todos/{key}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-title-button");

            var page = harness.Page!;

            // Escape puts the old title back and writes nothing; an empty one is refused with a sentence.
            await harness.ClickAsync(deadline, ".peck-title-button");
            await deadline.BoundAsync("typing a title to throw away", () => page.GetByLabel("Title", new() { Exact = true }).FillAsync("Never mind"));
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForVisibleAsync(deadline, ".peck-title-button");
            Assert.Equal(Title, await deadline.BoundAsync("reading the title after Escape", () => page.Locator(".peck-title-button").InnerTextAsync()));

            await harness.ClickAsync(deadline, ".peck-title-button");
            await deadline.BoundAsync("emptying the title", () => page.GetByLabel("Title", new() { Exact = true }).FillAsync("   "));
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, "[role=\"alert\"]:has-text(\"A todo needs a title.\")");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForVisibleAsync(deadline, ".peck-title-button");

            // Title: Enter saves it, at once.
            await harness.ClickAsync(deadline, ".peck-title-button");
            await deadline.BoundAsync("typing the new title", () => page.GetByLabel("Title", new() { Exact = true }).FillAsync(NewTitle));
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, $".peck-title-button:text-is(\"{NewTitle}\")");

            // Asked by: a name this list has heard from, from the sheet.
            await harness.ClickAsync(deadline, "button[aria-label^=\"Asked by:\"]");
            await harness.WaitForVisibleAsync(deadline, "dialog[open] .peck-choice");
            var names = await deadline.BoundAsync(
                "reading the names offered",
                () => page.Locator("dialog[open] .peck-choice-label").AllInnerTextsAsync());
            output.WriteLine($"names: {string.Join(", ", names)}");
            // The newest asker first: Ana asked for the todo made last. Nobody is last.
            Assert.Equal(new[] { "Ana", "Theo", "Nobody" }, names.ToArray());
            await harness.ClickAsync(deadline, "dialog[open] .peck-choice:has-text(\"Ana\")");
            await harness.WaitForHiddenAsync(deadline, "dialog[open]");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Asked by: Ana. Change\"]");
            Assert.Equal("Asked by: Ana. Change", await deadline.BoundAsync("reading where the focus went", () => page.EvaluateAsync<string>(FocusedLabelScript)));

            // Where it came from: the kind, the quote and the link, each in place.
            await harness.ClickAsync(deadline, "[role=\"radio\"]:has-text(\"From email\")");
            await harness.WaitForVisibleAsync(deadline, "[role=\"radio\"][aria-checked=\"true\"]:has-text(\"From email\")");
            await deadline.BoundAsync("typing the quote", () => page.GetByLabel("What was said").FillAsync(Quote));
            await harness.PressKeyAsync(deadline, "Tab");
            await deadline.BoundAsync("typing the link", () => page.GetByLabel("Link to where it was asked").FillAsync(Link));
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, $"a[href=\"{Link}\"]");

            // Due: the phone's own picker holds the day; Clear takes it off, and a day is picked again.
            await deadline.BoundAsync("picking a due date", () => page.GetByLabel("Due date").FillAsync("2026-12-24"));
            await harness.WaitForVisibleAsync(deadline, "button[aria-label^=\"Due: 24 Dec 2026\"]");
            await harness.ClickAsync(deadline, ".peck-field-clear");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label^=\"Due: No date\"]");
            await deadline.BoundAsync("picking a due date again", () => page.GetByLabel("Due date").FillAsync("2026-12-25"));
            await harness.WaitForVisibleAsync(deadline, "button[aria-label^=\"Due: 25 Dec 2026\"]");

            // Who does it: the list's people, and the owner is You.
            await harness.ClickAsync(deadline, "button[aria-label^=\"Who does it:\"]");
            await harness.WaitForVisibleAsync(deadline, "dialog[open] .peck-choice:has-text(\"You\")");
            await harness.ClickAsync(deadline, "dialog[open] .peck-choice:has-text(\"You\")");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Who does it: You. Change\"]");

            // Hatch has all five; then a reload reads them back from the page.
            await WaitForHatchAsync(harness, deadline, key, "all five fields", issue =>
                issue.GetProperty("title").GetString() == NewTitle
                && issue.GetProperty("askedBy").GetProperty("name").GetString() == "Ana"
                && issue.GetProperty("source").GetProperty("kind").GetString() == "email"
                && issue.GetProperty("source").GetProperty("quote").GetString() == Quote
                && issue.GetProperty("source").GetProperty("link").GetString() == Link
                && (issue.GetProperty("dueAt").GetString() ?? "").StartsWith("2026-12-25")
                && issue.GetProperty("assignee").ValueKind == JsonValueKind.Object);

            await deadline.BoundAsync("reloading to read them back", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-title-button");
            var read = await deadline.BoundAsync("reading the page", () => page.EvaluateAsync<JsonElement>(ReadPageScript));
            output.WriteLine($"page: {read}");
            Assert.Equal(NewTitle, read.GetProperty("title").GetString());
            Assert.Equal("Asked by: Ana. Change", read.GetProperty("askedBy").GetString());
            Assert.Equal("Who does it: You. Change", read.GetProperty("who").GetString());
            Assert.StartsWith("Due: 25 Dec 2026", read.GetProperty("due").GetString());
            Assert.Equal("From email", read.GetProperty("kind").GetString());
            Assert.Equal(Quote, read.GetProperty("quote").GetString());
            Assert.Equal(Link, read.GetProperty("link").GetString());

            // At 390px, light and dark, with the viewport cut down as a keyboard cuts it, one sheet opens and shuts with the focus back.
            var phone = page.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "with every field edited at 390px");
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-todo-edit-page-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-todo-edit-page-dark")}");
            await harness.SetViewportAsync(deadline, 390, 420);
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync($"emulating {scheme}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await harness.ClickAsync(deadline, "button[aria-label^=\"Who does it:\"]");
                await harness.WaitForVisibleAsync(deadline, "dialog[open] .peck-choice");
                await AssertFitsAsync(harness, deadline, $"with a sheet open at 390px, {scheme}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-todo-edit-{scheme.ToString().ToLowerInvariant()}")}");
                await harness.PressKeyAsync(deadline, "Escape");
                await harness.WaitForHiddenAsync(deadline, "dialog[open]");
                Assert.StartsWith("Who does it:", await deadline.BoundAsync("reading where the focus went", () => page.EvaluateAsync<string>(FocusedLabelScript)));
            }
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await AssertFitsAsync(harness, deadline, "with the keyboard up at 390px");
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // With no signal a rename shows at once, and Hatch has it once signal returns.
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-title-button");
            await harness.ClickAsync(deadline, ".peck-title-button");
            await deadline.BoundAsync("typing a title offline", () => page.GetByLabel("Title", new() { Exact = true }).FillAsync(OfflineTitle));
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, $".peck-title-button:text-is(\"{OfflineTitle}\")");

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await WaitForHatchAsync(harness, deadline, key, "the offline title", issue => issue.GetProperty("title").GetString() == OfflineTitle);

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

    private const string Egg = "button[role=\"checkbox\"].peck-tick--large";

    private const string UndoText = ".peck-undo-region .peck-undo-text";

    [SkippableFact(Timeout = CloseCaseTimeoutMs)]
    public async Task Peck_TicksDropsAndReopensATodoOnItsPage_AndTheUndoBarClearsTheCommentBar()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckTodoClose");
        var deadline = new Deadline(TimeSpan.FromSeconds(CloseCaseBudgetSeconds), harness.LogsSoFar);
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new[] { ListKey, Title });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var key = seeded.GetProperty("key").GetString()!;

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            await deadline.BoundAsync("opening the todo", () => harness.Page!.GotoAsync($"/peck/lists/{ListKey}/todos/{key}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-title-button");

            var page = harness.Page!;

            // Every control on the page has a name, and a tap area at least 44px tall.
            Assert.Equal("Done: " + Title, await page.Locator(Egg).GetAttributeAsync("aria-label"));
            Assert.Equal("false", await page.Locator(Egg).GetAttributeAsync("aria-checked"));
            foreach (var selector in new[] { Egg, ".peck-todo-more", ".peck-todo-back" })
            {
                var box = await deadline.BoundAsync($"measuring {selector}", () => page.Locator(selector).BoundingBoxAsync());
                Assert.True(box is { Height: >= 44, Width: >= 44 }, $"{selector} is {box?.Width}x{box?.Height}, under 44px");
            }

            // The egg ticks it done: the page says so, the bar offers Undo, and Hatch has it.
            await harness.ClickAsync(deadline, Egg);
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-closed:has-text(\"Done\")");
            await harness.WaitForVisibleAsync(deadline, $"{UndoText}:text-is(\"Done: {Title}\")");
            await WaitForHatchAsync(harness, deadline, key, "the tick", issue => issue.GetProperty("state").GetString() == "done");
            Assert.Equal("true", await page.Locator(Egg).GetAttributeAsync("aria-checked"));

            // Unticked, it is open again.
            await harness.ClickAsync(deadline, Egg);
            await harness.WaitForHiddenAsync(deadline, ".peck-todo-closed");
            await WaitForHatchAsync(harness, deadline, key, "the untick", issue => issue.GetProperty("state").GetString() == "open");

            // Drop, from the menu: nothing is asked, the page says Dropped at once, and Undo is offered.
            await DropFromMenuAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-closed:has-text(\"Dropped\")");
            await harness.WaitForVisibleAsync(deadline, $"{UndoText}:text-is(\"Dropped: {Title}\")");
            Assert.Equal("More", await deadline.BoundAsync("reading where the focus went", () => page.EvaluateAsync<string>(FocusedLabelScript)));
            await WaitForHatchAsync(harness, deadline, key, "the drop", issue => issue.GetProperty("state").GetString() == "dropped");

            // A dropped todo's egg is off, and says what to use.
            Assert.True(await page.Locator(Egg).IsDisabledAsync());
            Assert.Equal("Dropped: use Reopen in the menu", await page.Locator(Egg).GetAttributeAsync("aria-label"));

            // Undo puts it back.
            await harness.ClickAsync(deadline, ".peck-undo-button");
            await harness.WaitForHiddenAsync(deadline, ".peck-todo-closed");
            await WaitForHatchAsync(harness, deadline, key, "the undo", issue => issue.GetProperty("state").GetString() == "open");

            // Dropped again, then reopened from the menu, which offers Reopen and no Drop for it.
            await DropFromMenuAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-closed:has-text(\"Dropped\")");
            await WaitForHatchAsync(harness, deadline, key, "the second drop", issue => issue.GetProperty("state").GetString() == "dropped");
            await harness.ClickAsync(deadline, ".peck-todo-more");
            await harness.WaitForVisibleAsync(deadline, "dialog[open] .peck-sheet-choice:text-is(\"Reopen\")");
            Assert.Equal(0, await page.Locator("dialog[open] .peck-sheet-choice:text-is(\"Drop\")").CountAsync());
            await harness.ClickAsync(deadline, "dialog[open] .peck-sheet-choice:text-is(\"Reopen\")");
            await harness.WaitForHiddenAsync(deadline, "dialog[open]");
            await harness.WaitForHiddenAsync(deadline, ".peck-todo-closed");
            Assert.Equal("More", await deadline.BoundAsync("reading where the focus went", () => page.EvaluateAsync<string>(FocusedLabelScript)));
            await WaitForHatchAsync(harness, deadline, key, "the reopen", issue => issue.GetProperty("state").GetString() == "open");

            // At 390px, light and dark, with the viewport cut down as a keyboard cuts it and a three-line comment typed,
            // the Undo bar stands clear of the comment bar and nothing scrolls sideways.
            await harness.SetViewportAsync(deadline, 390, 844);
            await deadline.BoundAsync("typing a three-line draft", () => page.GetByLabel("Comment", new() { Exact = true }).FillAsync("one\ntwo\nthree"));
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync($"emulating {scheme}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                foreach (var height in new[] { 844, 420 })
                {
                    await harness.SetViewportAsync(deadline, 390, height);
                    await harness.ClickAsync(deadline, Egg);
                    await harness.WaitForVisibleAsync(deadline, ".peck-undo-button");
                    var read = await deadline.BoundAsync("measuring the Undo bar", () => page.EvaluateAsync<JsonElement>(UndoFitScript));
                    var when = $"{scheme}, 390x{height}";
                    output.WriteLine($"undo {when}: {read}");
                    Assert.True(read.GetProperty("undoBottom").GetDouble() <= read.GetProperty("barTop").GetDouble() + 0.5, $"the Undo bar is under the comment bar, {when}: {read}");
                    Assert.True(read.GetProperty("undoTop").GetDouble() >= 0, $"the Undo bar is off the top, {when}: {read}");
                    Assert.True(read.GetProperty("undoRight").GetDouble() <= read.GetProperty("client").GetInt32() + 0.5, $"the Undo bar is wider than the window, {when}: {read}");
                    Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"the page scrolls sideways, {when}: {read}");
                    output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-todo-close-{scheme.ToString().ToLowerInvariant()}-{height}")}");
                    await harness.ClickAsync(deadline, ".peck-undo-button");
                    await harness.WaitForHiddenAsync(deadline, ".peck-todo-closed");
                }
            }
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await WaitForHatchAsync(harness, deadline, key, "every tick and undo made at 390px", issue => issue.GetProperty("state").GetString() == "open");

            // With no signal all of it works, and waits for the signal.
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await DropFromMenuAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-closed:has-text(\"Dropped\")");
            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await WaitForHatchAsync(harness, deadline, key, "the drop made offline", issue => issue.GetProperty("state").GetString() == "dropped");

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

    /// <summary>Opens the menu, chooses Drop, and waits for the sheet to shut.</summary>
    private static async Task DropFromMenuAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.ClickAsync(deadline, ".peck-todo-more");
        await harness.WaitForVisibleAsync(deadline, "dialog[open] .peck-sheet-choice:text-is(\"Drop\")");
        await harness.ClickAsync(deadline, "dialog[open] .peck-sheet-choice:text-is(\"Drop\")");
        await harness.WaitForHiddenAsync(deadline, "dialog[open]");
    }

    /// <summary>Waits for Hatch's own reading of <paramref name="key"/> to satisfy <paramref name="ready"/>.</summary>
    private static Task WaitForHatchAsync(E2eHarness harness, Deadline deadline, string key, string what, Func<JsonElement, bool> ready) =>
        deadline.BoundAsync($"waiting for Hatch to have {what}", async () =>
        {
            while (true)
            {
                var issue = await harness.Page!.EvaluateAsync<JsonElement>(ReadIssueScript, key);
                if (ready(issue)) return;
                await Task.Delay(250);
            }
        });

    /// <summary>Nothing in the page, or an open sheet, is wider than the viewport, at whatever size the page stands at now.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>(FitScript));
        output.WriteLine($"fit {when}: {read}");
        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");
        if (read.GetProperty("dialogRight").ValueKind == JsonValueKind.Number)
            Assert.True(read.GetProperty("dialogRight").GetDouble() <= read.GetProperty("client").GetInt32() + 0.5, $"the sheet is wider than the window {when}: {read}");
    }
}
