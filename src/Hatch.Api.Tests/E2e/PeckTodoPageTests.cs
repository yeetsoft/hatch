using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3028's acceptance, in a real browser: a tap on a row opens the todo's
/// own page, whole - the fields, Talk and the trail - with a comment bar
/// fixed to its foot, and Back returns to the list, scrolled where it was.
/// The focus button opens the top todo above the line. A comment made with
/// no signal reaches Hatch once it returns. Seeded through the API, as
/// <see cref="PeckListTests"/> does. Chromium on the
/// <see cref="DeviceProfile.IPhone14ProChromium"/> profile; the wall is off,
/// so the person is the one at the machine.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckTodoPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string RichTitle = "Plant the seed";

    private const string PlainTitle = "Water plants";

    private const string QueuedComment = "looks good from me";

    private const string OfflineComment = "planted it, all good";

    /// <summary>
    /// Runs in the page: a deferred column (a fresh install has none), the
    /// list, a richly-filled todo (asked by, where from with a quote and a
    /// link, an overdue due date) and seven plain ones, all placed above the
    /// line so the page has enough rows to scroll. Answers every call's
    /// status and both todos' keys.
    /// </summary>
    private const string SeedScript = """
        async ([key, richTitle, plainTitle]) => {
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
          const rich = await post(`/api/lists/${key}/todos`, {
            title: richTitle,
            dueAt: '2020-01-01',
            askedBy: { name: 'Theo' },
            source: { kind: 'slack', quote: 'could you plant these?', link: 'https://example.test/thread/1' },
          });
          const richKey = rich.json?.key;
          const comment = await post(`/api/issues/${richKey}/comments`, { body: 'Seeds are in the shed.' });
          const placeRich = await put(`/api/todos/${richKey}/place`);

          const plainKeys = [];
          const plainResults = [];
          for (let i = 0; i < 7; i++) {
            const made = await post(`/api/lists/${key}/todos`, { title: `${plainTitle} ${i}` });
            plainKeys.push(made.json?.key);
            plainResults.push(made);
            plainResults.push(await put(`/api/todos/${made.json?.key}/place`));
          }

          const line = await put(`/api/lists/${key}/today`, { afterKey: plainKeys[plainKeys.length - 1] });

          return {
            statuses: [deferred, list, rich, comment, placeRich, line, ...plainResults].map((r) => r.status),
            richKey,
            plainKeys,
          };
        }
        """;

    /// <summary>Runs in the page: everything a todo's page shows, read from the DOM.</summary>
    private const string ReadPageScript = """
        () => {
          const fieldText = (label) => [...document.querySelectorAll('.peck-todo-field')]
            .find((section) => section.querySelector('.peck-label')?.textContent === label)?.textContent ?? null;
          return {
            key: document.querySelector('.peck-todo-key')?.textContent ?? null,
            title: document.querySelector('.peck-headline')?.textContent ?? null,
            closed: document.querySelector('.peck-todo-closed')?.textContent ?? null,
            due: fieldText('Due'),
            who: fieldText('Who does it'),
            askedBy: fieldText('Asked by'),
            source: [...document.querySelectorAll('.peck-todo-field')]
              .find((section) => section.querySelector('.peck-label')?.textContent === 'Where it came from')
              ?.querySelector('[role="radio"][aria-checked="true"]')?.textContent ?? null,
            quote: document.querySelector('.peck-quote-input')?.value ?? null,
            link: document.querySelector('.peck-todo-field a[target="_blank"]')?.href ?? null,
            comments: [...document.querySelectorAll('.peck-todo-comment')].map((el) => el.textContent.trim()),
            trailCount: document.querySelectorAll('.peck-todo-trail-list li').length,
          };
        }
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          return { scroll: root.scrollWidth, client: root.clientWidth };
        }
        """;

    /// <summary>Runs in the page, so the session cookie goes with it: the comments Hatch now has for one issue.</summary>
    private const string ReadCommentsScript = """
        (key) => fetch(`/api/issues/${key}/comments`).then((r) => r.json())
        """;

    /// <summary>Runs in the page: whether the comment bar sits fixed, and the distance from its top to the viewport's foot.</summary>
    private const string BarScript = """
        () => {
          const bar = document.querySelector('.peck-comment-bar');
          const rect = bar.getBoundingClientRect();
          return { position: getComputedStyle(bar).position, bottomGap: window.innerHeight - rect.bottom };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_OpensATodosPageFromARow_WholeAndCommentable()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckTodoPage");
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new[] { ListKey, RichTitle, PlainTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var richKey = seeded.GetProperty("richKey").GetString()!;

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");

            // A tap on the rich todo's row opens its page. Clicked through the page's own script, not
            // Playwright's pointer, since a real tap would scroll the target into view first and so
            // never reads the scroll position this case means to put back afterwards.
            await deadline.BoundAsync("scrolling the list down first", () => harness.Page!.EvaluateAsync("() => window.scrollTo(0, 240)"));
            var scrolledTo = await deadline.BoundAsync("reading the scroll", () => harness.Page!.EvaluateAsync<int>("() => window.scrollY"));
            await deadline.BoundAsync(
                "tapping the rich todo's row",
                () => harness.Page!.EvaluateAsync(
                    "(title) => [...document.querySelectorAll('.peck-row-title')].find((el) => el.textContent === title).closest('a').click()",
                    RichTitle));

            await deadline.BoundAsync(
                "waiting for the todo's address",
                () => harness.Page!.WaitForURLAsync($"**/peck/lists/{ListKey}/todos/{richKey}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");

            var read = await deadline.BoundAsync("reading the todo's page", () => harness.Page!.EvaluateAsync<JsonElement>(ReadPageScript));
            output.WriteLine($"page: {read}");
            Assert.Equal(richKey, read.GetProperty("key").GetString());
            Assert.Contains(RichTitle, read.GetProperty("title").GetString());
            Assert.Equal(JsonValueKind.Null, read.GetProperty("closed").ValueKind);
            Assert.Contains("Overdue", read.GetProperty("due").GetString());
            Assert.Contains("Nobody yet", read.GetProperty("who").GetString());
            Assert.Contains("Theo", read.GetProperty("askedBy").GetString());
            Assert.Equal("From Slack", read.GetProperty("source").GetString());
            Assert.Equal("could you plant these?", read.GetProperty("quote").GetString());
            Assert.Equal("https://example.test/thread/1", read.GetProperty("link").GetString());
            Assert.Contains("Seeds are in the shed.", Assert.Single(read.GetProperty("comments").EnumerateArray().Select(c => c.GetString())));
            Assert.True(read.GetProperty("trailCount").GetInt32() > 0, "the trail is empty");

            // The bar is fixed, and sits above the viewport's own foot (never past it, since there is no keyboard here).
            var bar = await deadline.BoundAsync("reading the comment bar", () => harness.Page!.EvaluateAsync<JsonElement>(BarScript));
            Assert.Equal("fixed", bar.GetProperty("position").GetString());
            Assert.True(bar.GetProperty("bottomGap").GetDouble() >= 0, bar.ToString());

            // Sending a comment shows it at once, and reaches Hatch.
            await deadline.BoundAsync("typing a comment", () => harness.Page!.GetByLabel("Comment").FillAsync(QueuedComment));
            await harness.ClickAsync(deadline, ".peck-comment-send");
            await harness.WaitForVisibleAsync(deadline, $".peck-markdown:has-text(\"{QueuedComment}\")");
            Assert.Equal(string.Empty, await deadline.BoundAsync("reading the cleared textarea", () => harness.Page!.GetByLabel("Comment").InputValueAsync()));

            await deadline.BoundAsync("waiting for the comment to reach Hatch", async () =>
            {
                while (true)
                {
                    var comments = await harness.Page!.EvaluateAsync<JsonElement>(ReadCommentsScript, richKey);
                    if (comments.EnumerateArray().Any(c => c.GetProperty("body").GetString() == QueuedComment)) return;
                    await Task.Delay(250);
                }
            });

            // Back returns to the list, scrolled where it was.
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await deadline.BoundAsync("waiting for the list's address", () => harness.Page!.WaitForURLAsync($"**/peck/lists/{ListKey}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            var backScrollY = await deadline.BoundAsync("reading the scroll back on the list", async () =>
            {
                var at = 0;
                for (var i = 0; i < 20; i++)
                {
                    at = await harness.Page!.EvaluateAsync<int>("() => window.scrollY");
                    if (at > 0) break;
                    await Task.Delay(100);
                }
                return at;
            });
            Assert.True(backScrollY > 0, $"the list did not come back scrolled; was {scrolledTo}, is {backScrollY}");

            // Focus opens the top todo above the line - the rich one, placed first.
            await harness.ClickAsync(deadline, ".peck-focus-button");
            await deadline.BoundAsync(
                "waiting for Focus's address",
                () => harness.Page!.WaitForURLAsync($"**/peck/lists/{ListKey}/focus"));

            // Fits at 390px, light and dark.
            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "at 390px, light");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-light")}");
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // Focus is a screen of its own, with no trail or comment bar: the todo's page is where the comment goes.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{richKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");

            // A comment made with no signal queues, shows at once, and reaches Hatch once signal returns.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
            await deadline.BoundAsync("typing a comment offline", () => harness.Page!.GetByLabel("Comment").FillAsync(OfflineComment));
            await harness.ClickAsync(deadline, ".peck-comment-send");
            await harness.WaitForVisibleAsync(deadline, $".peck-markdown:has-text(\"{OfflineComment}\")");

            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("waiting for the offline comment to reach Hatch", async () =>
            {
                while (true)
                {
                    var comments = await harness.Page!.EvaluateAsync<JsonElement>(ReadCommentsScript, richKey);
                    if (comments.EnumerateArray().Any(c => c.GetProperty("body").GetString() == OfflineComment)) return;
                    await Task.Delay(250);
                }
            });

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

    private const string MarkedTitle = "Order a banner";

    private const string UnmarkedTitle = "Sweep the porch";

    private const string TicketButton = ".peck-todo-field button[aria-pressed]";

    /// <summary>Runs in the page: the list, one todo that needs a ticket and one that does not, both placed. Answers every call's status and the marked todo's key.</summary>
    private const string SeedTicketScript = """
        async ([key, markedTitle, unmarkedTitle]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const list = await call('POST', `/api/lists`, { key, name: 'Chores' });
          const marked = await call('POST', `/api/lists/${key}/todos`, { title: markedTitle, needsTicket: true });
          const unmarked = await call('POST', `/api/lists/${key}/todos`, { title: unmarkedTitle });
          const placeMarked = await call('PUT', `/api/todos/${marked.json?.key}/place`);
          const placeUnmarked = await call('PUT', `/api/todos/${unmarked.json?.key}/place`);
          return {
            statuses: [list, marked, unmarked, placeMarked, placeUnmarked].map((r) => r.status),
            markedKey: marked.json?.key,
          };
        }
        """;

    /// <summary>Runs in the page: each row's title and whether it carries the chip, with the chip's words and font.</summary>
    private const string ReadChipsScript = """
        () => [...document.querySelectorAll('.peck-row')].map((row) => {
          const chip = row.querySelector('.peck-row-needs-ticket');
          return {
            title: row.querySelector('.peck-row-title')?.textContent ?? null,
            chip: chip?.textContent ?? null,
            font: chip ? getComputedStyle(chip).fontFamily : null,
          };
        })
        """;

    /// <summary>Runs in the page: the Needs a ticket button's words and pressed state, and the trail's sentences.</summary>
    private const string ReadTicketFieldScript = """
        () => {
          const button = [...document.querySelectorAll('.peck-todo-field')]
            .find((section) => section.querySelector('.peck-label')?.textContent === 'Needs a ticket')
            ?.querySelector('button');
          return {
            words: button?.textContent ?? null,
            pressed: button?.getAttribute('aria-pressed') ?? null,
            label: button?.getAttribute('aria-label') ?? null,
            height: button ? button.getBoundingClientRect().height : 0,
            trail: [...document.querySelectorAll('.peck-todo-trail-list li')].map((li) => li.textContent.trim()),
          };
        }
        """;

    /// <summary>Runs in the page, so the session cookie goes with it: whether Hatch holds the todo as needing a ticket.</summary>
    private const string ReadHeldScript = """
        async ([key, todoKey]) => {
          const full = await fetch(`/api/lists/${key}/full`).then((r) => r.json());
          const all = Object.values(full).flat().filter((t) => t && typeof t === 'object');
          const todo = all.find((t) => t.key === todoKey);
          return todo?.needsTicket ?? null;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_NeedsATicket_ShowsOnARowAndEditsInPlace_WithOrWithoutSignal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckNeedsTicket");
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedTicketScript, new[] { ListKey, MarkedTitle, UnmarkedTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var markedKey = seeded.GetProperty("markedKey").GetString()!;

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");

            // The chip is on the marked row, in IBM Plex Mono, and on no other.
            await AssertChipsAsync(harness, deadline, markedChip: true);
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "on the list at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-needs-ticket-list-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "on the list at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-needs-ticket-list-dark")}");

            // The page says Yes; a tap flips it to No at once, and the row loses its chip.
            await OpenTodoAsync(harness, deadline, MarkedTitle, markedKey);
            await AssertFieldAsync(harness, deadline, "Yes", "true");
            await ShowFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-needs-ticket-page-yes-dark")}");
            await harness.ClickAsync(deadline, TicketButton);
            await AssertFieldAsync(harness, deadline, "No", "false");
            await AssertFitsAsync(harness, deadline, "on the page at 390px, dark");
            await deadline.BoundAsync("waiting for Hatch to hold it", () => WaitForHeldAsync(harness, markedKey, false));
            await WaitForTrailAsync(harness, deadline, "cleared the ticket mark");
            await ShowFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-needs-ticket-page-no-dark")}");

            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await AssertFitsAsync(harness, deadline, "on the page at 390px, light");
            await ShowFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-needs-ticket-page-no-light")}");

            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            await AssertChipsAsync(harness, deadline, markedChip: false);

            // With no signal: a tap flips it, the page and the row show it at once, and Hatch has it once signal returns.
            await OpenTodoAsync(harness, deadline, MarkedTitle, markedKey);
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await harness.ClickAsync(deadline, TicketButton);
            await AssertFieldAsync(harness, deadline, "Yes", "true");
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            await AssertChipsAsync(harness, deadline, markedChip: true);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-needs-ticket-list-offline-light")}");

            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("waiting for the offline change to reach Hatch", () => WaitForHeldAsync(harness, markedKey, true));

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

    /// <summary>Scrolls the Needs a ticket row to the middle of the window, clear of the comment bar, so a screenshot shows it.</summary>
    private static async Task ShowFieldAsync(E2eHarness harness, Deadline deadline) =>
        await deadline.BoundAsync(
            "scrolling the field into view",
            () => harness.Page!.EvaluateAsync(
                "() => [...document.querySelectorAll('.peck-todo-field')].find((s) => s.querySelector('.peck-label')?.textContent === 'Needs a ticket').scrollIntoView({ block: 'center' })"));

    private async Task OpenTodoAsync(E2eHarness harness, Deadline deadline, string title, string key)
    {
        await deadline.BoundAsync(
            $"tapping {title}'s row",
            () => harness.Page!.EvaluateAsync(
                "(title) => [...document.querySelectorAll('.peck-row-title')].find((el) => el.textContent === title).closest('a').click()",
                title));
        await deadline.BoundAsync("waiting for the todo's address", () => harness.Page!.WaitForURLAsync($"**/peck/lists/{ListKey}/todos/{key}"));
        await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
    }

    private async Task AssertChipsAsync(E2eHarness harness, Deadline deadline, bool markedChip)
    {
        var rows = await deadline.BoundAsync("reading the rows", () => harness.Page!.EvaluateAsync<JsonElement>(ReadChipsScript));
        output.WriteLine($"rows: {rows}");
        Assert.Contains(rows.EnumerateArray(), row => row.GetProperty("title").GetString() == MarkedTitle);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.GetProperty("title").GetString() == MarkedTitle && markedChip)
            {
                Assert.Equal("# ticket", row.GetProperty("chip").GetString());
                Assert.Contains("IBM Plex Mono", row.GetProperty("font").GetString());
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, row.GetProperty("chip").ValueKind);
            }
        }
    }

    private async Task AssertFieldAsync(E2eHarness harness, Deadline deadline, string words, string pressed) =>
        await deadline.BoundAsync($"waiting for the field to read {words}", async () =>
        {
            while (true)
            {
                var read = await harness.Page!.EvaluateAsync<JsonElement>(ReadTicketFieldScript);
                if (read.GetProperty("words").GetString() == words)
                {
                    output.WriteLine($"field: {read}");
                    Assert.Equal(pressed, read.GetProperty("pressed").GetString());
                    Assert.Equal($"Needs a ticket: {words.ToLowerInvariant()}. Change", read.GetProperty("label").GetString());
                    Assert.True(read.GetProperty("height").GetDouble() >= 44, read.ToString());
                    return;
                }
                await Task.Delay(100);
            }
        });

    private static async Task WaitForHeldAsync(E2eHarness harness, string todoKey, bool expected)
    {
        while (true)
        {
            var held = await harness.Page!.EvaluateAsync<JsonElement>(ReadHeldScript, new[] { ListKey, todoKey });
            if (held.ValueKind is JsonValueKind.True or JsonValueKind.False && held.GetBoolean() == expected) return;
            await Task.Delay(250);
        }
    }

    private async Task WaitForTrailAsync(E2eHarness harness, Deadline deadline, string sentence) =>
        await deadline.BoundAsync($"waiting for the trail to say {sentence}", async () =>
        {
            while (true)
            {
                var read = await harness.Page!.EvaluateAsync<JsonElement>(ReadTicketFieldScript);
                if (read.GetProperty("trail").EnumerateArray().Any(line => line.GetString()!.Contains(sentence))) return;
                await Task.Delay(250);
            }
        });

    private const string ReportTitle = "Chase the invoice";

    private const string OtherTitle = "Book the hall";

    private const string IncludedLabel = "Client's report: included. Leave it out";

    private const string LeftOutLabel = "Client's report: left out. Include it";

    /// <summary>Runs in the page: the list and two todos, both placed. Answers every call's status and the first todo's key.</summary>
    private const string SeedReportScript = """
        async ([key, title, otherTitle]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const list = await call('POST', `/api/lists`, { key, name: 'Chores' });
          const first = await call('POST', `/api/lists/${key}/todos`, { title });
          const other = await call('POST', `/api/lists/${key}/todos`, { title: otherTitle });
          const placeFirst = await call('PUT', `/api/todos/${first.json?.key}/place`);
          const placeOther = await call('PUT', `/api/todos/${other.json?.key}/place`);
          return {
            statuses: [list, first, other, placeFirst, placeOther].map((r) => r.status),
            todoKey: first.json?.key,
          };
        }
        """;

    /// <summary>Runs in the page: the Client's report row's words, pressed state, label and height, and the trail's sentences.</summary>
    private const string ReadReportFieldScript = """
        () => {
          const button = [...document.querySelectorAll('.peck-todo-field')]
            .find((section) => section.querySelector('.peck-label')?.textContent === "Client's report")
            ?.querySelector('button');
          return {
            words: button?.textContent ?? null,
            pressed: button?.getAttribute('aria-pressed') ?? null,
            label: button?.getAttribute('aria-label') ?? null,
            height: button ? button.getBoundingClientRect().height : 0,
            trail: [...document.querySelectorAll('.peck-todo-trail-list li')].map((li) => li.textContent.trim()),
          };
        }
        """;

    /// <summary>Runs in the page: how the row of the todo titled so is drawn, by the class of everything in it.</summary>
    private const string ReadRowShapeScript = """
        (title) => {
          const row = [...document.querySelectorAll('.peck-row')].find((el) => el.querySelector('.peck-row-title')?.textContent === title);
          return [row, ...row.querySelectorAll('*')].map((el) => `${el.tagName} ${el.getAttribute('class') ?? ''}`).join('|');
        }
        """;

    /// <summary>Runs in the page, so the session cookie goes with it: whether Hatch holds the todo as left out of the client's report.</summary>
    private const string ReadLeftOutScript = """
        async ([key, todoKey]) => {
          const full = await fetch(`/api/lists/${key}/full`, { cache: 'no-store' }).then((r) => r.json());
          const all = Object.values(full).flat().filter((t) => t && typeof t === 'object');
          return all.find((t) => t.key === todoKey)?.leftOutOfReport ?? null;
        }
        """;

    /// <summary>
    /// HA-3161's acceptance: a todo's page says whether the client's report names it, a tap
    /// changes that where it stands, with signal or without, and the list draws it as before.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ClientsReport_ChangesOnATodosPage_WithOrWithoutSignal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckClientReport");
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedReportScript, new[] { ListKey, ReportTitle, OtherTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var todoKey = seeded.GetProperty("todoKey").GetString()!;

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            await harness.SetViewportAsync(deadline, 390, 844);
            var shapeBefore = await harness.EvaluateAsync<string>(deadline, "reading the row", ReadRowShapeScript, ReportTitle);

            var page = harness.Page!;
            var leaveOut = page.GetByRole(AriaRole.Button, new() { Name = IncludedLabel, Exact = true });
            var include = page.GetByRole(AriaRole.Button, new() { Name = LeftOutLabel, Exact = true });

            // It reads Included; a tap leaves it out where it stands, and Hatch holds that.
            await OpenTodoAsync(harness, deadline, ReportTitle, todoKey);
            await AssertReportFieldAsync(harness, deadline, "Included");
            await AssertFitsAsync(harness, deadline, "on the page at 390px, light");
            await ShowReportFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-client-report-included-light")}");
            await deadline.BoundAsync("leaving it out", () => leaveOut.ClickAsync());
            await AssertReportFieldAsync(harness, deadline, "Left out");
            await deadline.BoundAsync("waiting for Hatch to hold it", () => WaitForLeftOutAsync(harness, todoKey, true));

            await deadline.BoundAsync("reloading the page", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
            await AssertReportFieldAsync(harness, deadline, "Left out");
            await deadline.BoundAsync("waiting for the trail to say it", async () =>
            {
                while (true)
                {
                    var read = await page.EvaluateAsync<JsonElement>(ReadReportFieldScript);
                    if (read.GetProperty("trail").EnumerateArray().Any(line => line.GetString()!.Contains("left it out of the client's report"))) return;
                    await Task.Delay(250);
                }
            });
            await ShowReportFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-client-report-left-out-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "on the page at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-client-report-left-out-dark")}");

            // The keyboard works it, both ways.
            await deadline.BoundAsync("pressing Enter on it", () => include.PressAsync("Enter"));
            await AssertReportFieldAsync(harness, deadline, "Included");
            await ShowReportFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-client-report-included-dark")}");
            await deadline.BoundAsync("pressing Space on it", () => leaveOut.PressAsync("Space"));
            await AssertReportFieldAsync(harness, deadline, "Left out");
            await deadline.BoundAsync("waiting for Hatch to hold it again", () => WaitForLeftOutAsync(harness, todoKey, true));

            // The list draws it as it did before it was left out.
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, ".peck-row-title");
            Assert.Equal(shapeBefore, await harness.EvaluateAsync<string>(deadline, "reading the row again", ReadRowShapeScript, ReportTitle));
            await deadline.BoundAsync(
                "waiting for the rows to fade in",
                () => harness.Page!.EvaluateAsync("() => Promise.all([...document.querySelectorAll('.peck-row')].flatMap((row) => row.getAnimations()).map((a) => a.finished)).then(() => true)"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-client-report-list-dark")}");

            // With no signal a tap shows at once, and Hatch has it once signal returns.
            await OpenTodoAsync(harness, deadline, ReportTitle, todoKey);
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("including it offline", () => include.ClickAsync());
            await AssertReportFieldAsync(harness, deadline, "Included");
            await ShowReportFieldAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-client-report-offline-dark")}");

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("waiting for the offline change to reach Hatch", () => WaitForLeftOutAsync(harness, todoKey, false));
            await AssertReportFieldAsync(harness, deadline, "Included");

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

    /// <summary>Waits for the row to read <paramref name="words"/>, then holds it to its label, its pressed state and a 44px target.</summary>
    private async Task AssertReportFieldAsync(E2eHarness harness, Deadline deadline, string words) =>
        await deadline.BoundAsync($"waiting for the report row to read {words}", async () =>
        {
            while (true)
            {
                var read = await harness.Page!.EvaluateAsync<JsonElement>(ReadReportFieldScript);
                if (read.GetProperty("words").GetString() == words)
                {
                    output.WriteLine($"report field: {read}");
                    var leftOut = words == "Left out";
                    Assert.Equal(leftOut ? "true" : "false", read.GetProperty("pressed").GetString());
                    Assert.Equal(leftOut ? LeftOutLabel : IncludedLabel, read.GetProperty("label").GetString());
                    Assert.True(read.GetProperty("height").GetDouble() >= 44, read.ToString());
                    return;
                }
                await Task.Delay(100);
            }
        });

    /// <summary>Scrolls the report row to the middle of the window, clear of the comment bar, so a screenshot shows it.</summary>
    private static async Task ShowReportFieldAsync(E2eHarness harness, Deadline deadline) =>
        await deadline.BoundAsync(
            "scrolling the report row into view",
            () => harness.Page!.EvaluateAsync(
                """() => [...document.querySelectorAll('.peck-todo-field')].find((s) => s.querySelector('.peck-label')?.textContent === "Client's report").scrollIntoView({ block: 'center' })"""));

    private static async Task WaitForLeftOutAsync(E2eHarness harness, string todoKey, bool expected)
    {
        while (true)
        {
            var held = await harness.Page!.EvaluateAsync<JsonElement>(ReadLeftOutScript, new[] { ListKey, todoKey });
            if (held.ValueKind is JsonValueKind.True or JsonValueKind.False && held.GetBoolean() == expected) return;
            await Task.Delay(250);
        }
    }

    /// <summary>Nothing in the page is wider than it, at whatever viewport the page stands at now.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>(FitScript));
        output.WriteLine($"fit {when}: {read}");
        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");
    }

    /// <summary>Runs in the page: the list's rows and the line between them, in the order the list draws them.</summary>
    private const string ReadOrderScript = """
        () => [...document.querySelectorAll('.peck-row-title, .peck-today-line')].map((el) => el.classList.contains('peck-today-line') ? '--line--' : el.textContent)
        """;

    /// <summary>Runs in the page: Hatch's own open todos for the list as title and key, read fresh.</summary>
    private const string ReadOpenScript = """
        async (key) => {
          const full = await (await fetch(`/api/lists/${key}/full`, { cache: 'no-store' })).json();
          return full.open.map((t) => ({ key: t.key, title: t.title }));
        }
        """;

    /// <summary>
    /// HA-3145's acceptance on a todo's page: Split from the menu keeps the page where it is, the
    /// list shows both todos together above the line, and, once Hatch has them, each trail says it.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_SplitsATodoFromItsPage_AndTheListShowsBothAboveTheLine_AndEachTrailSaysIt()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckTodoPageSplit");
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

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new[] { ListKey, RichTitle, PlainTitle });
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var richKey = seeded.GetProperty("richKey").GetString()!;

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await harness.SetViewportAsync(deadline, 390, 844);
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{richKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            var page = harness.Page!;

            // Split is in the menu, after Drop, Hatch it and Wait on it, and before Copy link.
            await deadline.BoundAsync("opening the menu", () => page.Locator(".peck-todo-more").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet[open]");
            var choices = await deadline.BoundAsync("reading the menu", () => page.Locator("dialog.peck-sheet[open] button:not(.peck-sheet-close)").AllInnerTextsAsync());
            Assert.Equal(new[] { "Drop", "Hatch it", "Wait on it", "Split" }, choices.Take(4).Select(c => c.Trim()).ToArray());
            await deadline.BoundAsync("choosing Split", () => page.Locator("dialog.peck-sheet[open]").GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true }).ClickAsync());

            // The sheet holds the todo's title, and fits a phone.
            await deadline.BoundAsync("reading the sheet's title", () => Assertions.Expect(page.Locator("dialog.peck-sheet[open] h2")).ToHaveTextAsync("Split this todo"));
            await deadline.BoundAsync("reading the first", () => Assertions.Expect(page.Locator("dialog.peck-sheet[open] input[name=first]")).ToHaveValueAsync(RichTitle));
            await AssertFitsAsync(harness, deadline, "with the split sheet open");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-split-sheet")}");

            const string second = "Plant the seed: the beans";
            await deadline.BoundAsync("writing the second", () => page.Locator("dialog.peck-sheet[open] input[name=second]").FillAsync(second));
            await deadline.BoundAsync("pressing Split", () => page.Locator("dialog.peck-sheet[open]").GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the sheet shut", () => Assertions.Expect(page.Locator("dialog.peck-sheet[open]")).ToHaveCountAsync(0));

            // The page stays, with the same title.
            Assert.Equal($"/peck/lists/{ListKey}/todos/{richKey}", new Uri(page.Url).AbsolutePath);
            Assert.Contains(RichTitle, (await page.EvaluateAsync<JsonElement>(ReadPageScript)).GetProperty("title").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-split-after")}");

            // The list shows the second right below the first, above the line.
            await deadline.BoundAsync("going back", () => page.Locator(".peck-todo-back").ClickAsync());
            await deadline.BoundAsync("reading the second in the list", () => Assertions.Expect(page.Locator(".peck-row-title", new() { HasTextString = second })).ToBeVisibleAsync());
            var order = (await deadline.BoundAsync("reading the list", () => page.EvaluateAsync<string[]>(ReadOrderScript))).ToList();
            output.WriteLine($"list: {string.Join(" | ", order)}");
            Assert.Equal(order.IndexOf(RichTitle) + 1, order.IndexOf(second));
            Assert.True(order.IndexOf(second) < order.IndexOf("--line--"), "the second is not above the line");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-split-list")}");

            // Once Hatch has both, each trail says it.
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

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{richKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
            await deadline.BoundAsync("reading the first's trail", () => Assertions.Expect(page.Locator(".peck-todo-trail-list")).ToContainTextAsync($"split it in two, making {secondKey}"));
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{secondKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-trail");
            await deadline.BoundAsync("reading the second's trail", () => Assertions.Expect(page.Locator(".peck-todo-trail-list")).ToContainTextAsync($"split it off {richKey}"));
            var read = await page.EvaluateAsync<JsonElement>(ReadPageScript);
            Assert.Contains("Theo", read.GetProperty("askedBy").GetString());
            Assert.Contains("Overdue", read.GetProperty("due").GetString());
            Assert.Empty(read.GetProperty("comments").EnumerateArray());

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
