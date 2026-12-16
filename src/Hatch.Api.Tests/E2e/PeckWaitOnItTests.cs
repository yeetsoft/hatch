using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3137's acceptance, in a real browser: a todo's menu has Wait on it, which opens a sheet that finds a
/// ticket by words or by key, offers neither one that has landed nor the todo's own title, and queues the
/// wait on choosing one, so the todo folds at once. Stop waiting on the page brings it back to the rank. With
/// no signal the sheet cannot search and says so, a whole key typed in is still offered, and choosing it
/// shows the key and "Checked when signal returns"; when signal returns and Hatch refuses the key, the todo
/// leaves the fold and the refused-change sheet gives Hatch's sentence. Seeded as
/// <see cref="PeckStopWaitingTests"/> does: one placed todo, a board and two tickets, one moved to a
/// terminal column. The wall is off, so the person is the one at the machine.
/// The phone case runs on <see cref="DeviceProfile.IPhone14Pro"/>; the same walk runs on
/// <see cref="DeviceProfile.IPhone14ProChromium"/>, the engine a machine whose WebKit will not open a page can run.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckWaitOnItTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 170;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string BoardKey = "BRD";

    private const string TodoTitle = "Buy seed";

    private const string OpenTicket = "Fix the gate";

    private const string LandedTicket = "Paint the shed";

    private const string Today = "h1:text-is(\"Today\")";

    private const string OpenSheet = "dialog.peck-sheet[open]";

    private const string Box = "input[name='ticket']";

    private const string Line = ".peck-wait-line";

    private const string NoSignalLine = "No signal, so Peck cannot search. Type a whole ticket key to wait on it.";

    private const string Unchecked = "Checked when signal returns";

    /// <summary>Runs in the page: a list with one placed todo, a board, and two tickets, the second moved to a terminal column.</summary>
    private const string SeedScript = """
        async ([key, board, todoTitle, open, landed]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
            });
            const json = await response.json().catch(() => null);
            return { status: response.status, json };
          };
          const statuses = [];
          statuses.push((await call('POST', '/api/lists', { key, name: 'Chores' })).status);
          const todo = await call('POST', `/api/lists/${key}/todos`, { title: todoTitle, askedBy: { name: 'Theo' } });
          statuses.push(todo.status);
          statuses.push((await call('PUT', `/api/todos/${todo.json?.key}/place`)).status);
          const project = await call('POST', '/api/projects', { key: board, name: 'Board' });
          statuses.push(project.status);
          const first = await call('POST', '/api/issues', { projectId: project.json?.id, type: 'task', title: open });
          const second = await call('POST', '/api/issues', { projectId: project.json?.id, type: 'task', title: landed });
          statuses.push(first.status, second.status);
          const columns = (await call('GET', '/api/statuses')).json ?? [];
          const terminal = columns.filter((c) => c.isTerminal).sort((a, b) => b.sortOrder - a.sortOrder || b.id - a.id)[0];
          statuses.push((await call('POST', `/api/issues/${second.json?.key}/move`, { statusId: terminal?.id })).status);
          return { statuses, todoKey: todo.json?.key, openKey: first.json?.key, landedKey: second.json?.key };
        }
        """;

    /// <summary>Runs in the page: the rank by title and chip, the fold, and its rows.</summary>
    private const string ReadScreenScript = """
        () => {
          const visible = (el) => el.getClientRects().length > 0;
          const fold = document.querySelector('.peck-fold-button');
          return {
            rank: [...document.querySelectorAll('.peck-list-section .peck-row')].map((row) => ({
              title: row.querySelector('.peck-row-title')?.textContent ?? null,
              chip: row.querySelector('.peck-chip')?.textContent ?? null,
            })),
            fold: fold ? { expanded: fold.getAttribute('aria-expanded'), label: fold.textContent.replace(/[▸▾]/g, '') } : null,
            waiting: [...document.querySelectorAll('.peck-row--waiting')].filter(visible).map((row) => ({
              title: row.querySelector('.peck-row-title')?.textContent ?? null,
              chip: row.querySelector('.peck-chip')?.textContent ?? null,
            })),
          };
        }
        """;

    /// <summary>Runs in the page: each control the sheet draws, its height, and whether anything is wider than the window.</summary>
    private const string MeasureSheetScript = """
        () => {
          const sheet = document.querySelector('dialog.peck-sheet[open]');
          const controls = [...sheet.querySelectorAll('button, input')].map((el) => ({
            name: el.getAttribute('aria-label') ?? el.textContent.trim() ?? el.getAttribute('name'),
            height: el.getBoundingClientRect().height,
          }));
          const root = document.scrollingElement;
          return { controls, scroll: root.scrollWidth, client: root.clientWidth, sheetRight: sheet.getBoundingClientRect().right, window: window.innerWidth };
        }
        """;

    private sealed record Seeded(string Todo, string Open, string Landed);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_WaitsOnATicketFoundInTheSheet_OnAnIPhone() =>
        RunAsync("PeckWaitOnIt", DeviceProfile.IPhone14Pro, WalkAsync);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_WaitsOnATicketFoundInTheSheet_InChromium() =>
        RunAsync("PeckWaitOnItChromium", DeviceProfile.IPhone14ProChromium, WalkAsync);

    private async Task WalkAsync(E2eHarness harness, Deadline deadline, Seeded seeded)
    {
        var page = harness.Page!;

        // Nothing waits: the todo is in the rank and there is no fold.
        var read = await ReadScreenAsync(harness, deadline, "at the start", s => s.GetProperty("rank").GetArrayLength() == 1);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("fold").ValueKind);

        // Wait on it is in the menu, after Drop and Hatch it and before Copy link.
        await OpenTodoAsync(harness, deadline, seeded.Todo);
        await OpenWaitSheetAsync(harness, deadline);
        await harness.SetViewportAsync(deadline, 390, 844);

        // Nothing typed offers nothing.
        Assert.Equal(0, await page.Locator($"{OpenSheet} .peck-wait-choice").CountAsync());

        // Words find the open ticket, with its key, title and column, and not the landed one.
        await TypeAsync(harness, deadline, "gate");
        var choice = page.GetByRole(AriaRole.Button, new() { Name = $"Wait on {seeded.Open}, {OpenTicket}, " });
        await deadline.BoundAsync("waiting for the open ticket to be found by words", () => choice.WaitForAsync(new() { Timeout = 8000 }));
        output.WriteLine($"found by words: {await choice.GetAttributeAsync("aria-label")}");
        await AssertSheetFitsAsync(harness, deadline, "the sheet with a ticket found, light");
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-wait-on-it-light")}");
        await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
        await AssertSheetFitsAsync(harness, deadline, "the sheet with a ticket found, dark");
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-wait-on-it-dark")}");
        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

        await TypeAsync(harness, deadline, "shed");
        await WaitForLineAsync(harness, deadline, "No ticket matches");
        Assert.Equal(0, await page.Locator($"{OpenSheet} .peck-wait-choice").CountAsync());

        // A todo's own title finds nothing (HA-2991).
        await TypeAsync(harness, deadline, TodoTitle);
        await WaitForLineAsync(harness, deadline, "No ticket matches");

        // The landed ticket's whole key finds nothing either; the open one's, typed in lower case, finds it.
        await TypeAsync(harness, deadline, seeded.Landed.ToLowerInvariant());
        await WaitForLineAsync(harness, deadline, "No ticket matches");
        await TypeAsync(harness, deadline, seeded.Open.ToLowerInvariant());
        await deadline.BoundAsync("waiting for the open ticket to be found by key", () => choice.WaitForAsync(new() { Timeout = 8000 }));

        // By keyboard: Enter in the box chooses it. The sheet shuts and the todo folds at once.
        await harness.PressKeyAsync(deadline, "Enter");
        await deadline.BoundAsync("waiting for the sheet to shut", () => page.Locator(OpenSheet).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 5000 }));
        var card = page.Locator(".peck-ticket-card").First;
        await deadline.BoundAsync("waiting for the card", () => card.WaitForAsync(new() { Timeout = 5000 }));
        var cardText = await card.InnerTextAsync();
        output.WriteLine($"card: {cardText}");
        Assert.Contains(seeded.Open, cardText);
        Assert.Contains(OpenTicket, cardText);
        await deadline.BoundAsync("waiting for Stop waiting", () => page.GetByRole(AriaRole.Button, new() { Name = $"Stop waiting on {seeded.Open}" }).WaitForAsync(new() { Timeout = 5000 }));

        await BackAsync(harness, deadline);
        read = await ReadScreenAsync(harness, deadline, "after the wait", s => s.GetProperty("rank").GetArrayLength() == 0 && s.GetProperty("fold").ValueKind != JsonValueKind.Null);
        Assert.Equal("Waiting on Hatch1", read.GetProperty("fold").GetProperty("label").GetString());
        await EnsureFoldOpenAsync(harness, deadline);
        read = await ReadScreenAsync(harness, deadline, "with the fold open", s => s.GetProperty("waiting").GetArrayLength() == 1);
        var chip = read.GetProperty("waiting")[0].GetProperty("chip").GetString()!;
        Assert.StartsWith(seeded.Open, chip);
        Assert.DoesNotContain(Unchecked, chip);
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-wait-on-it-fold")}");

        // Stop waiting on its page brings the todo back to the rank.
        await OpenTodoAsync(harness, deadline, seeded.Todo);
        await PressAsync(harness, deadline, $"Stop waiting on {seeded.Open}");
        await deadline.BoundAsync("waiting for the card to go", () => page.Locator(".peck-ticket-card").First.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 5000 }));
        await BackAsync(harness, deadline);
        read = await ReadScreenAsync(harness, deadline, "after Stop waiting", s => s.GetProperty("rank").GetArrayLength() == 1 && s.GetProperty("fold").ValueKind == JsonValueKind.Null);
        Assert.Equal(TodoTitle, read.GetProperty("rank")[0].GetProperty("title").GetString());

        // No signal: the sheet cannot search and says so, and a whole key is still offered.
        await OpenTodoAsync(harness, deadline, seeded.Todo);
        await OpenWaitSheetAsync(harness, deadline);
        await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
        await WaitForLineAsync(harness, deadline, NoSignalLine);
        await TypeAsync(harness, deadline, "mend the fence");
        Assert.Equal(0, await page.Locator($"{OpenSheet} .peck-wait-choice").CountAsync());
        Assert.Equal(NoSignalLine, (await page.Locator($"{OpenSheet} {Line}").InnerTextAsync()).Trim());
        await TypeAsync(harness, deadline, "nope-999");
        var unchecked_ = page.GetByRole(AriaRole.Button, new() { Name = "Wait on NOPE-999" });
        await deadline.BoundAsync("waiting for the whole key to be offered", () => unchecked_.WaitForAsync(new() { Timeout = 5000 }));
        Assert.Contains("Wait on NOPE-999", await unchecked_.InnerTextAsync());
        await AssertSheetFitsAsync(harness, deadline, "the sheet with no signal");
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-wait-on-it-no-signal")}");
        await deadline.BoundAsync("choosing the key", () => unchecked_.ClickAsync());

        // The page and the row show the key and say it is checked when signal returns.
        await deadline.BoundAsync("waiting for the sheet to shut", () => page.Locator(OpenSheet).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 5000 }));
        card = page.Locator(".peck-ticket-card").First;
        await deadline.BoundAsync("waiting for the card", () => card.WaitForAsync(new() { Timeout = 5000 }));
        cardText = await card.InnerTextAsync();
        output.WriteLine($"card with no signal: {cardText}");
        Assert.Contains("NOPE-999", cardText);
        Assert.Contains(Unchecked, cardText);
        await BackAsync(harness, deadline);
        read = await ReadScreenAsync(harness, deadline, "with no signal after the wait", s => s.GetProperty("fold").ValueKind != JsonValueKind.Null);
        Assert.Equal("Waiting on Hatch1", read.GetProperty("fold").GetProperty("label").GetString());
        await EnsureFoldOpenAsync(harness, deadline);
        read = await ReadScreenAsync(harness, deadline, "with the fold open and no signal", s => s.GetProperty("waiting").GetArrayLength() == 1);
        chip = read.GetProperty("waiting")[0].GetProperty("chip").GetString()!;
        Assert.Contains("NOPE-999", chip);
        Assert.Contains(Unchecked, chip);

        // Signal returns: Hatch refuses the key, the todo leaves the fold, and the sheet gives Hatch's sentence.
        await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
        var strip = page.Locator(".peck-strip").First;
        await deadline.BoundAsync("waiting for the strip to say one needs you", async () =>
        {
            for (var attempt = 0; attempt < 120; attempt++)
            {
                var said = await strip.CountAsync() == 0 ? "" : await strip.InnerTextAsync();
                if (said.Contains("needs you", StringComparison.OrdinalIgnoreCase)) return;
                await Task.Delay(250);
            }

            Assert.Fail("the strip never said that something needs you");
        });
        read = await ReadScreenAsync(harness, deadline, "after the refusal", s => s.GetProperty("fold").ValueKind == JsonValueKind.Null && s.GetProperty("rank").GetArrayLength() == 1);
        Assert.Equal(TodoTitle, read.GetProperty("rank")[0].GetProperty("title").GetString());

        if (await page.Locator(OpenSheet).CountAsync() == 0) await strip.ClickAsync();
        await harness.WaitForVisibleAsync(deadline, ".peck-clash h3");
        Assert.Equal("Hatch would not take this", (await page.Locator(".peck-clash h3").First.InnerTextAsync()).Trim());
        var reason = (await page.Locator(".peck-clash-reason").First.InnerTextAsync()).Trim();
        output.WriteLine($"Hatch said: {reason}");
        Assert.NotEmpty(reason);
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-wait-on-it-refused")}");
    }

    /// <summary>Opens the fold if the todo is in it, then taps the todo's row and waits for its page.</summary>
    private async Task OpenTodoAsync(E2eHarness harness, Deadline deadline, string key)
    {
        var row = $"[data-todo='{key}'] a, [data-waiting='{key}'] a";
        if (!await harness.Page!.Locator(row).First.IsVisibleAsync()) await EnsureFoldOpenAsync(harness, deadline);

        await deadline.BoundAsync("opening the todo", () => harness.Page!.Locator(row).First.ClickAsync());
        await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
    }

    /// <summary>More, then Wait on it: the menu's sheet shuts and the ticket sheet opens with the focus in its box.</summary>
    private async Task OpenWaitSheetAsync(E2eHarness harness, Deadline deadline)
    {
        var page = harness.Page!;
        await harness.ClickAsync(deadline, ".peck-todo-more");
        await harness.WaitForVisibleAsync(deadline, $"{OpenSheet} h2:text-is(\"This todo\")");

        var names = await deadline.BoundAsync("reading the menu", () => page.Locator($"{OpenSheet} .peck-todo-menu button").AllInnerTextsAsync());
        output.WriteLine($"menu: {string.Join(" | ", names)}");
        Assert.Equal(["Drop", "Hatch it", "Wait on it", "Split", "Copy link"], names.Select(n => n.Trim()).ToArray());
        await deadline.BoundAsync("pressing Wait on it", () => page.GetByRole(AriaRole.Button, new() { Name = "Wait on it" }).ClickAsync());

        await harness.WaitForVisibleAsync(deadline, $"{OpenSheet} h2:text-is(\"Wait on a ticket\")");
        Assert.Equal(1, await page.Locator(OpenSheet).CountAsync());
        await deadline.BoundAsync("waiting for the focus to reach the box", () => page.Locator(Box).EvaluateAsync("(el) => new Promise((done) => { const look = (n) => document.activeElement === el || n === 0 ? done(document.activeElement === el) : setTimeout(() => look(n - 1), 50); look(40); })"));
        Assert.True(await page.Locator(Box).EvaluateAsync<bool>("(el) => document.activeElement === el"), "the box does not hold the focus");
    }

    private static Task TypeAsync(E2eHarness harness, Deadline deadline, string text) =>
        deadline.BoundAsync($"typing {text}", () => harness.Page!.Locator(Box).FillAsync(text));

    private static Task WaitForLineAsync(E2eHarness harness, Deadline deadline, string words) =>
        deadline.BoundAsync($"waiting for the sheet to say {words}", () => harness.Page!.Locator($"{OpenSheet} {Line}:text-is(\"{words}\")").WaitForAsync(new() { Timeout = 8000 }));

    private static Task BackAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("going back to the list", () => harness.Page!.Locator(".peck-todo-back").ClickAsync());

    private static Task PressAsync(E2eHarness harness, Deadline deadline, string name) =>
        deadline.BoundAsync($"pressing {name}", () => harness.Page!.GetByRole(AriaRole.Button, new() { Name = name }).ClickAsync());

    private static async Task EnsureFoldOpenAsync(E2eHarness harness, Deadline deadline)
    {
        var fold = harness.Page!.Locator(".peck-fold-button").First;
        if (await fold.CountAsync() == 0) return;
        if (await fold.GetAttributeAsync("aria-expanded") == "false") await harness.ClickAsync(deadline, ".peck-fold-button");
    }

    /// <summary>Waits until <paramref name="ready"/> holds of the screen as the page reads it, then answers that read.</summary>
    private async Task<JsonElement> ReadScreenAsync(E2eHarness harness, Deadline deadline, string when, Func<JsonElement, bool> ready)
    {
        JsonElement read = default;
        for (var attempt = 0; attempt < 80; attempt++)
        {
            read = await deadline.BoundAsync($"reading the screen {when}", () => harness.Page!.EvaluateAsync<JsonElement>(ReadScreenScript));
            if (ready(read))
            {
                output.WriteLine($"screen {when}: {read}");
                return read;
            }

            await Task.Delay(250);
        }

        Assert.Fail($"the screen never read as expected {when}: {read}");
        return read;
    }

    /// <summary>Each control in the open sheet is 44px tall at least, and nothing is wider than the window.</summary>
    private async Task AssertSheetFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the sheet {when}", () => harness.Page!.EvaluateAsync<JsonElement>(MeasureSheetScript));
        output.WriteLine($"sheet {when}: {read}");

        foreach (var control in read.GetProperty("controls").EnumerateArray())
            Assert.True(control.GetProperty("height").GetDouble() >= 43.5, $"a control is under 44px {when}: {control}");
        Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"the page scrolls sideways {when}: {read}");
        Assert.True(read.GetProperty("sheetRight").GetDouble() <= read.GetProperty("window").GetInt32() + 0.5, $"the sheet is wider than the window {when}: {read}");
    }

    /// <summary>Opens Peck on <paramref name="profile"/>, seeds the list and the board, and reloads so the screen reads them.</summary>
    private async Task RunAsync(string name, DeviceProfile profile, Func<E2eHarness, Deadline, Seeded, Task> body)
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

            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list and the board", SeedScript, new object[] { ListKey, BoardKey, TodoTitle, OpenTicket, LandedTicket });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, made.ToString()));

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-list-section .peck-row");

            await body(harness, deadline, new Seeded(made.GetProperty("todoKey").GetString()!, made.GetProperty("openKey").GetString()!, made.GetProperty("landedKey").GetString()!));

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
