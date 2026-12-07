using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3150's acceptance, in a real browser: a person files a ticket from a todo, from its page and
/// from Focus, and the board gets one ticket in the chosen project with the title typed and the
/// todo's own notes. The todo then waits in the Waiting on Hatch fold with the ticket's key and
/// column. With no signal the todo says "Ticket files when you land", and one ticket, not two,
/// files when the signal returns. The sheet is measured at 390px wide in light and in dark. Seeded
/// as <see cref="PeckLinkedTicketTests"/> does, with a board, over the wall-off host, so the person
/// is the one at the machine. The signal cases run on <see cref="DeviceProfile.IPhone14Pro"/>; the
/// offline case runs on <see cref="DeviceProfile.IPhone14ProChromium"/>, since
/// <c>SetOfflineAsync</c> is Chromium's.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckHatchItTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string BoardKey = "BRD";

    private const string Today = "h1:text-is(\"Today\")";

    private const string OpenSheet = "dialog.peck-sheet[open]";

    private const string HatchItTitle = "dialog.peck-sheet[open] h2:text-is(\"Hatch it\")";

    private const string FoldButton = ".peck-fold-button";

    private static readonly string[] Titles = ["Buy seed", "Mend the fence", "Return the ladder"];

    private static readonly string[] Notes = ["Beans and peas, from the shed", "The post by the gate has rotted", "It belongs to the neighbour"];

    /// <summary>
    /// Runs in the page: the list, three todos with notes placed in order with the line under the last,
    /// and a board to file into. Answers every call's status and the todos' keys.
    /// </summary>
    private const string SeedScript = """
        async ([key, board, titles, notes]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const [index, title] of titles.entries()) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title, description: notes[index] });
            statuses.push(made.status);
            keys.push(made.json?.key);
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[keys.length - 1] })).status);
          statuses.push((await call('POST', '/api/projects', { key: board, name: 'Garden board' })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>
    /// Runs in the page: the tickets the todo carries, as Hatch holds them, each with what it says, and how many tickets the
    /// board has in all. Hatch never names the todo on a ticket filed from it, so the todo's own side is read.
    /// </summary>
    private const string ReadTicketsScript = """
        async ([list, todoKey, board]) => {
          const get = async (path) => {
            const response = await fetch(path);
            if (!response.ok) throw new Error(path + ' answered ' + response.status + ': ' + await response.text());
            return response.json();
          };
          const full = await get(`/api/lists/${list}/full`);
          const todo = [...full.open, ...full.closed].find((one) => one.key === todoKey);
          const tickets = [];
          for (const ticket of todo?.tickets ?? []) {
            const one = await get(`/api/issues/${ticket.key}`);
            tickets.push({ key: one.key, project: one.projectKey, type: one.type, title: one.title, description: one.description });
          }
          const project = (await get('/api/projects')).find((one) => one.key === board);
          const onBoard = await get(`/api/issues?projectId=${project.id}`);
          return { tickets, onBoard: onBoard.length };
        }
        """;

    /// <summary>Runs in the page: what the sheet holds as it opens, and how wide it and the page are, and how tall each control is.</summary>
    private const string MeasureSheetScript = """
        () => {
          const sheet = document.querySelector('dialog.peck-sheet[open]');
          const controls = sheet
            ? [...sheet.querySelectorAll('.peck-sheet-close, select, input[name=title], textarea, button[type=submit]')].map((el) => el.getBoundingClientRect().height)
            : [];
          return {
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
            sheetScroll: sheet ? sheet.scrollWidth : 0,
            sheetClient: sheet ? sheet.clientWidth : 0,
            shortest: controls.length ? Math.min(...controls) : 0,
            controls: controls.length,
            project: sheet?.querySelector('select[name=project]')?.value ?? null,
            projectShown: sheet?.querySelector('select[name=project] option:checked')?.textContent ?? null,
            type: sheet?.querySelector('select[name=type]')?.value ?? null,
            title: sheet?.querySelector('input[name=title]')?.value ?? null,
            description: sheet?.querySelector('textarea[name=description]')?.value ?? null,
            sendDisabled: sheet?.querySelector('button[type=submit]')?.disabled ?? null,
            labelled: sheet ? [...sheet.querySelectorAll('select, input[name=title], textarea')].every((el) => el.closest('label')?.querySelector('.peck-field-label')?.textContent) : false,
          };
        }
        """;

    /// <summary>Runs in the page: each visible row of the Waiting on Hatch fold, by title, with the words of its chip.</summary>
    private const string ReadWaitingScript = """
        () => [...document.querySelectorAll('.peck-row--waiting')].filter((row) => row.getClientRects().length > 0).map((row) => ({
          title: row.querySelector('.peck-row-title')?.textContent ?? null,
          chip: row.querySelector('.peck-chip')?.textContent ?? null,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_HatchesATodoIntoATicket_FromItsPageAndFromFocus() =>
        RunAsync("PeckHatchIt", DeviceProfile.IPhone14Pro, async (harness, deadline, keys) =>
        {
            var page = harness.Page!;

            // 1. From the todo's page: the sheet starts from the todo, with no project the first time, and fits a phone in light and dark.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            await OpenHatchItFromMenuAsync(harness, deadline);
            await WaitForProjectAsync(harness, deadline);

            var phone = page.ViewportSize!;
            var started = await MeasureAsync(harness, deadline);
            Assert.Equal("", started.GetProperty("project").GetString());
            Assert.Equal("Choose a project", started.GetProperty("projectShown").GetString());
            Assert.Equal("epic", started.GetProperty("type").GetString());
            Assert.Equal(Titles[0], started.GetProperty("title").GetString());
            Assert.Equal(Notes[0], started.GetProperty("description").GetString());
            Assert.True(started.GetProperty("sendDisabled").GetBoolean(), "Hatch it was on with no project chosen");

            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertSheetFitsAsync(harness, deadline, "light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-sheet-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertSheetFitsAsync(harness, deadline, "dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-sheet-dark")}");
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            const string pageTitle = "Sow the beans";
            await FillSheetAsync(harness, deadline, type: "story", title: pageTitle);
            await harness.ClickAsync(deadline, $"{OpenSheet} button[type=submit]");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            // The person stays on the page, which now says the ticket is on its way, then names it.
            Assert.Equal($"/peck/lists/{ListKey}/todos/{keys[0]}", new Uri(page.Url).AbsolutePath);
            var first = await WaitForOneTicketAsync(harness, deadline, keys[0], onBoard: 1);
            Assert.Equal(BoardKey, first.GetProperty("project").GetString());
            Assert.Equal("story", first.GetProperty("type").GetString());
            Assert.Equal(pageTitle, first.GetProperty("title").GetString());
            Assert.Equal(Notes[0], first.GetProperty("description").GetString());
            await deadline.BoundAsync("waiting for the card to name the ticket", () =>
                Assertions.Expect(page.Locator(".peck-ticket-card-key")).ToContainTextAsync(first.GetProperty("key").GetString()!));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-page-after")}");

            // It waits in the fold, with the ticket's key and column.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, FoldButton);
            await harness.ClickAsync(deadline, FoldButton);
            var waiting = await WaitForWaitingAsync(harness, deadline, rows => rows.Any(row => row.Title == pageTitle || row.Title == Titles[0]));
            Assert.Matches($@"^{BoardKey}-\d+ · \S", waiting.Single().Chip);
            Assert.Contains(first.GetProperty("key").GetString()!, waiting.Single().Chip);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-fold")}");

            // 2. From Focus: the sheet starts on the project and type used last, and Focus moves on to the next todo.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{keys[1]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-focus-title");
            await harness.ClickAsync(deadline, ".peck-focus-way:text-is(\"Hatch it\")");
            await harness.WaitForVisibleAsync(deadline, HatchItTitle);
            await WaitForProjectAsync(harness, deadline);
            var again = await MeasureAsync(harness, deadline);
            Assert.Equal(BoardKey, again.GetProperty("project").GetString());
            Assert.Equal("story", again.GetProperty("type").GetString());
            Assert.Equal(Titles[1], again.GetProperty("title").GetString());
            Assert.Equal(Notes[1], again.GetProperty("description").GetString());
            Assert.False(again.GetProperty("sendDisabled").GetBoolean());

            await harness.SetViewportAsync(deadline, 390, 844);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-focus-sheet")}");
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            const string focusTitle = "Mend the gate post";
            await FillSheetAsync(harness, deadline, type: "bug", title: focusTitle);
            await harness.ClickAsync(deadline, $"{OpenSheet} button[type=submit]");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);
            await WaitForPathAsync(harness, deadline, $"/peck/lists/{ListKey}/focus/{keys[2]}");
            await WaitForTextAsync(harness, deadline, ".peck-focus-title", Titles[2]);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-focus-next")}");

            var second = await WaitForOneTicketAsync(harness, deadline, keys[1], onBoard: 2);
            Assert.Equal(BoardKey, second.GetProperty("project").GetString());
            Assert.Equal("bug", second.GetProperty("type").GetString());
            Assert.Equal(focusTitle, second.GetProperty("title").GetString());
            Assert.Equal(Notes[1], second.GetProperty("description").GetString());
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WithNoSignal_AHatchedTodo_SaysItsTicketFilesWhenYouLand_AndFilesOneWhenSignalReturns() =>
        RunAsync("PeckHatchItOffline", DeviceProfile.IPhone14ProChromium, async (harness, deadline, keys) =>
        {
            var page = harness.Page!;

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");

            // With signal, once: the phone has read the board's projects, so they are kept for the offline sheet.
            await OpenHatchItFromMenuAsync(harness, deadline);
            await WaitForProjectAsync(harness, deadline);
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await OpenHatchItFromMenuAsync(harness, deadline);
            await WaitForProjectAsync(harness, deadline);
            const string title = "Sow the beans";
            await FillSheetAsync(harness, deadline, type: "task", title: title);
            await harness.ClickAsync(deadline, $"{OpenSheet} button[type=submit]");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            // The card says the ticket files when the person lands, and Hatch it is off so one tap is never two tickets.
            await WaitForTextAsync(harness, deadline, ".peck-ticket-card-key", "Ticket files when you land");
            await deadline.BoundAsync("reading Hatch another", () => Assertions.Expect(page.Locator(".peck-hatchit-another")).ToBeDisabledAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-offline")}");
            await harness.ClickAsync(deadline, ".peck-todo-more");
            await deadline.BoundAsync("reading the menu", () => Assertions.Expect(page.Locator($"{OpenSheet} button.peck-sheet-choice:text-is(\"Hatch it\")")).ToBeDisabledAsync());
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            var ticket = await WaitForOneTicketAsync(harness, deadline, keys[0], onBoard: 1);
            Assert.Equal(BoardKey, ticket.GetProperty("project").GetString());
            Assert.Equal("task", ticket.GetProperty("type").GetString());
            Assert.Equal(title, ticket.GetProperty("title").GetString());
            Assert.Equal(Notes[0], ticket.GetProperty("description").GetString());

            // The page shows the key where it said it would file, and Hatch another is on again.
            await deadline.BoundAsync("waiting for the card to name the ticket", () =>
                Assertions.Expect(page.Locator(".peck-ticket-card-key")).ToContainTextAsync(ticket.GetProperty("key").GetString()!));
            await deadline.BoundAsync("reading Hatch another", () => Assertions.Expect(page.Locator(".peck-hatchit-another")).ToBeEnabledAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-hatchit-landed")}");

            // And it stays one: nothing sends a second after a pause.
            await deadline.BoundAsync("waiting to see no second ticket", () => Task.Delay(TimeSpan.FromSeconds(3)));
            var tickets = await ReadTicketsAsync(harness, deadline, keys[0]);
            Assert.Equal(1, tickets.GetProperty("tickets").GetArrayLength());
            Assert.Equal(1, tickets.GetProperty("onBoard").GetInt32());
        });

    /// <summary>
    /// Opens Peck on <paramref name="profile"/> on a wall-off host, seeds a list of three todos with notes and a board, and
    /// has the page reload with the service worker ready, so the phone has kept the list and the board's project and what
    /// follows can go offline.
    /// </summary>
    private async Task RunAsync(string name, DeviceProfile profile, Func<E2eHarness, Deadline, string[], Task> body)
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

            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list and the board", SeedScript, new object[] { ListKey, BoardKey, Titles, Notes });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, made.ToString()));
            var keys = made.GetProperty("keys").EnumerateArray().Select(key => key.GetString()!).ToArray();

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-list-section .peck-row");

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

    /// <summary>On a todo's page: More, then Hatch it, until the sheet is open.</summary>
    private static async Task OpenHatchItFromMenuAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.ClickAsync(deadline, ".peck-todo-more");
        await harness.ClickAsync(deadline, $"{OpenSheet} button.peck-sheet-choice:text-is(\"Hatch it\")");
        await harness.WaitForVisibleAsync(deadline, HatchItTitle);
    }

    /// <summary>The board's project is among the sheet's choices: the phone has read it.</summary>
    private static Task WaitForProjectAsync(E2eHarness harness, Deadline deadline) =>
        harness.WaitForFunctionAsync(
            deadline,
            "waiting for the sheet to offer the board's project",
            $"() => !!document.querySelector('{OpenSheet} select[name=project] option[value={BoardKey}]')");

    /// <summary>With the sheet open: chooses the board's project, the type, and a title, leaving the description as it started.</summary>
    private static async Task FillSheetAsync(E2eHarness harness, Deadline deadline, string type, string title)
    {
        await harness.SelectOptionAsync(deadline, $"{OpenSheet} select[name=project]", BoardKey);
        await harness.SelectOptionAsync(deadline, $"{OpenSheet} select[name=type]", type);
        await deadline.BoundAsync("writing the title", () => harness.Page!.Locator($"{OpenSheet} input[name=title]").FillAsync(title));
    }

    private static Task<JsonElement> MeasureAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet", MeasureSheetScript);

    private async Task AssertSheetFitsAsync(E2eHarness harness, Deadline deadline, string scheme)
    {
        var widths = await MeasureAsync(harness, deadline);
        output.WriteLine($"{scheme}: {widths}");
        Assert.True(widths.GetProperty("page").GetInt32() <= widths.GetProperty("view").GetInt32(), $"the page scrolls sideways in {scheme}: {widths}");
        Assert.True(widths.GetProperty("sheetScroll").GetInt32() <= widths.GetProperty("sheetClient").GetInt32(), $"the sheet scrolls sideways in {scheme}: {widths}");
        Assert.Equal(6, widths.GetProperty("controls").GetInt32());
        Assert.True(widths.GetProperty("shortest").GetDouble() >= 44, $"a control is {widths.GetProperty("shortest")}px tall in {scheme}");
        Assert.True(widths.GetProperty("labelled").GetBoolean(), $"a field has no label in {scheme}: {widths}");
    }

    /// <summary>The tickets the todo carries and how many the board has in all.</summary>
    private static Task<JsonElement> ReadTicketsAsync(E2eHarness harness, Deadline deadline, string todoKey) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading the tickets filed from the todo", ReadTicketsScript, new object[] { ListKey, todoKey, BoardKey });

    /// <summary>
    /// Waits until Hatch holds a ticket for the todo, then answers it, having checked the todo carries exactly one and the
    /// board holds <paramref name="onBoard"/> tickets in all, this one among them: never two for one tap.
    /// </summary>
    private static Task<JsonElement> WaitForOneTicketAsync(E2eHarness harness, Deadline deadline, string todoKey, int onBoard) =>
        deadline.BoundAsync($"waiting for Hatch to hold the ticket filed from {todoKey}", async () =>
        {
            while (true)
            {
                var read = await ReadTicketsAsync(harness, deadline, todoKey);
                var tickets = read.GetProperty("tickets");
                Assert.True(tickets.GetArrayLength() <= 1, $"{todoKey} carries more than one ticket: {read}");
                Assert.True(read.GetProperty("onBoard").GetInt32() <= onBoard, $"the board has more than {onBoard} ticket(s): {read}");
                if (tickets.GetArrayLength() == 1)
                {
                    Assert.Equal(onBoard, read.GetProperty("onBoard").GetInt32());
                    return tickets[0].Clone();
                }

                await Task.Delay(500);
            }
        });

    private sealed record WaitingRow(string Title, string Chip);

    /// <summary>Waits until <paramref name="ready"/> holds of the fold's open rows, then answers them.</summary>
    private async Task<IReadOnlyList<WaitingRow>> WaitForWaitingAsync(E2eHarness harness, Deadline deadline, Func<IReadOnlyList<WaitingRow>, bool> ready)
    {
        IReadOnlyList<WaitingRow> rows = [];
        for (var attempt = 0; attempt < 80; attempt++)
        {
            var read = await deadline.BoundAsync("reading the fold", () => harness.Page!.EvaluateAsync<JsonElement>(ReadWaitingScript));
            rows = read.EnumerateArray().Select(row => new WaitingRow(row.GetProperty("title").GetString() ?? "", row.GetProperty("chip").GetString() ?? "")).ToList();
            // A chip with a key and a column: the answer is in, not just the words that it is on its way.
            if (ready(rows) && rows.All(row => Regex.IsMatch(row.Chip, $@"^{BoardKey}-\d+ · \S")))
            {
                output.WriteLine($"fold: {read}");
                return rows;
            }

            await Task.Delay(250);
        }

        Assert.Fail($"the fold never showed the ticket's key and column: {string.Join("; ", rows)}");
        return rows;
    }

    private static Task WaitForTextAsync(E2eHarness harness, Deadline deadline, string selector, string wanted) =>
        deadline.BoundAsync($"waiting for {selector} to say \"{wanted}\"", async () =>
        {
            var locator = harness.Page!.Locator(selector);
            while (true)
            {
                if (await locator.CountAsync() > 0 && Regex.Replace(await locator.First.InnerTextAsync(), @"\s+", " ").Trim() == wanted) return;

                await Task.Delay(100);
            }
        });

    private static Task WaitForPathAsync(E2eHarness harness, Deadline deadline, string path) =>
        deadline.BoundAsync($"waiting for {path}", async () =>
        {
            while (new Uri(harness.Page!.Url).AbsolutePath != path) await Task.Delay(100);
        });
}
