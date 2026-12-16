using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3069's acceptance, in a real browser: a ticket that lands sends the todo waiting on it back to the
/// inbox, and Peck says so. The banner has a line of its own, Sort shows the todo first with a mark in words,
/// the todo's page carries the mark, the card says who to tell, and the trail says why it came back. Today
/// places it above the line with its chip. A ticket moved to a deferred column does the same and reads
/// "Shelved". Seeded as <see cref="PeckWaitOnItTests"/> does: two new asks, and two todos that each wait on
/// a board ticket; the wall is off, so the person is the one at the machine. Each ticket is moved over the API
/// and the page is reloaded, since where tickets have moved arrives with a refresh. The walk runs at 390px
/// wide in light and in dark, on <see cref="DeviceProfile.IPhone14Pro"/> and on
/// <see cref="DeviceProfile.IPhone14ProChromium"/>, the engine a machine whose WebKit will not open a page can run.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckLandedTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 170;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string BoardKey = "BRD";

    private const string Today = "h1:text-is(\"Today\")";

    private static readonly string[] Asks = ["Check the post", "Water the herbs"];

    private const string LandedTodo = "Tell the gardeners";

    private const string ShelvedTodo = "Tell the vicar";

    private const string LandedTicket = "Mend the gate";

    private const string ShelvedTicket = "Paint the shed";

    private const string Parked = "Parked";

    /// <summary>Runs in the page: a deferred column, the list, two new asks, two todos, placed out of the inbox, each waiting on a ticket, and the board with both tickets still open.</summary>
    private const string SeedScript = """
        async ([key, board, asks, landedTodo, shelvedTodo, landedTicket, shelvedTicket, parked]) => {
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
          statuses.push((await call('POST', '/api/statuses', { name: parked, isDeferred: true })).status);
          statuses.push((await call('POST', '/api/lists', { key, name: 'Chores' })).status);
          const keys = {};
          for (const title of asks) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys[title] = made.json?.key;
          }
          for (const title of [landedTodo, shelvedTodo]) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title, askedBy: { name: 'Theo' } });
            statuses.push(made.status);
            keys[title] = made.json?.key;
          }
          const project = await call('POST', '/api/projects', { key: board, name: 'Board' });
          statuses.push(project.status);
          for (const title of [landedTicket, shelvedTicket]) {
            const made = await call('POST', '/api/issues', { projectId: project.json?.id, type: 'task', title });
            statuses.push(made.status);
            keys[title] = made.json?.key;
          }
          for (const title of [landedTodo, shelvedTodo]) {
            statuses.push((await call('PUT', `/api/todos/${keys[title]}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/todos/${keys[landedTodo]}/waits/${keys[landedTicket]}`)).status);
          statuses.push((await call('PUT', `/api/todos/${keys[shelvedTodo]}/waits/${keys[shelvedTicket]}`)).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: moves a ticket into the last terminal column, or the deferred one named, and answers the column's name.</summary>
    private const string MoveScript = """
        async ([ticket, deferredName]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
            });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const columns = (await call('GET', '/api/statuses')).json ?? [];
          const column = deferredName
            ? columns.find((c) => c.name === deferredName)
            : columns.filter((c) => c.isTerminal).sort((a, b) => b.sortOrder - a.sortOrder || b.id - a.id)[0];
          const moved = await call('POST', `/api/issues/${ticket}/move`, { statusId: column?.id });
          return { status: moved.status, column: column?.name ?? null };
        }
        """;

    /// <summary>Runs in the page: the banner's count and its lines.</summary>
    private const string ReadBannerScript = """
        () => {
          const el = document.querySelector('.peck-inbox-banner');
          if (!el) return null;
          const button = el.querySelector('.peck-inbox-banner-button');
          return {
            count: el.querySelector('.peck-inbox-banner-count')?.textContent ?? null,
            text: el.querySelector('.peck-inbox-banner-text')?.textContent ?? null,
            landed: el.querySelector('.peck-inbox-banner-landed')?.textContent ?? null,
            label: button?.getAttribute('aria-label') ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: the Sort card as drawn - the progress, the mark, the heading and what a screen reader hears of it, and whether the mark comes before it.</summary>
    private const string ReadCardScript = """
        () => {
          const mark = document.querySelector('.peck-sort-card .peck-landed-mark');
          const title = document.querySelector('.peck-sort-title');
          return {
            progress: document.querySelector('.peck-sort-progress')?.textContent ?? null,
            title: title?.textContent ?? null,
            heardFirst: title?.querySelector('.peck-sr-only')?.textContent ?? null,
            mark: mark?.textContent ?? null,
            markKind: mark?.getAttribute('data-landed') ?? null,
            markHiddenFromReader: mark?.getAttribute('aria-hidden') ?? null,
            markFirst: mark && title ? !!(mark.compareDocumentPosition(title) & Node.DOCUMENT_POSITION_FOLLOWING) : null,
            scroll: document.scrollingElement.scrollWidth,
            client: document.scrollingElement.clientWidth,
          };
        }
        """;

    /// <summary>Runs in the page: the todo's page as drawn - the mark, the card's line and the trail.</summary>
    private const string ReadTodoPageScript = """
        () => {
          const trail = document.querySelector('.peck-todo-trail');
          if (trail) trail.open = true;
          return {
            mark: document.querySelector('.peck-todo-title .peck-landed-mark')?.textContent ?? null,
            tell: document.querySelector('.peck-ticket-card-tell')?.textContent ?? null,
            trail: [...document.querySelectorAll('.peck-todo-trail-list li')].map((li) => li.textContent),
            scroll: document.scrollingElement.scrollWidth,
            client: document.scrollingElement.clientWidth,
          };
        }
        """;

    /// <summary>Runs in the page: whether Hatch has the todo out of the inbox, placed.</summary>
    private const string PlacedInHatchScript = """
        async (key) => {
          const full = await (await fetch('/api/lists/PECK/full', { cache: 'no-store' })).json();
          return full.open.some((todo) => todo.key === key && !todo.inInbox);
        }
        """;

    /// <summary>Runs in the page: the rank by title and chip, the fold's label, and the banner's count.</summary>
    private const string ReadScreenScript = """
        () => {
          const fold = document.querySelector('.peck-fold-button');
          return {
            rank: [...document.querySelectorAll('.peck-list-section .peck-row')].map((row) => ({
              title: row.querySelector('.peck-row-title')?.textContent ?? null,
              chip: row.querySelector('.peck-chip')?.textContent ?? null,
            })),
            fold: fold ? fold.textContent.replace(/[▸▾]/g, '') : null,
            banner: document.querySelector('.peck-inbox-banner-count')?.textContent ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SaysATicketLanded_OnAnIPhone() => RunAsync("PeckLanded", DeviceProfile.IPhone14Pro);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SaysATicketLanded_InChromium() => RunAsync("PeckLandedChromium", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, DeviceProfile profile)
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

            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list and the board", SeedScript, new object[] { ListKey, BoardKey, Asks, LandedTodo, ShelvedTodo, LandedTicket, ShelvedTicket, Parked });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, made.ToString()));
            var keys = made.GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await harness.SetViewportAsync(deadline, 390, 844);
            await ReloadAsync(harness, deadline);

            // Nothing has landed: the two new asks are the inbox, and the banner has no line for tickets.
            var banner = await ReadAsync(harness, deadline, "the banner at the start", ReadBannerScript, b => b.ValueKind == JsonValueKind.Object);
            Assert.Equal("2", banner.GetProperty("count").GetString());
            Assert.Equal(JsonValueKind.Null, banner.GetProperty("landed").ValueKind);

            // The first ticket lands. With the next refresh the todo is in the inbox: three in all, and a line of its own.
            var landedMove = await harness.EvaluateAsync<JsonElement>(deadline, "moving the first ticket to a terminal column", MoveScript, new object?[] { keys[LandedTicket], null });
            output.WriteLine($"moved: {landedMove}");
            Assert.Equal(200, landedMove.GetProperty("status").GetInt32());
            var landedColumn = landedMove.GetProperty("column").GetString()!;
            await ReloadAsync(harness, deadline);

            banner = await ReadAsync(harness, deadline, "the banner after it landed", ReadBannerScript, b => b.ValueKind == JsonValueKind.Object && b.GetProperty("landed").ValueKind == JsonValueKind.String);
            Assert.Equal("3", banner.GetProperty("count").GetString());
            Assert.Equal("To sort", banner.GetProperty("text").GetString());
            Assert.Equal("1 ticket landed", banner.GetProperty("landed").GetString());
            Assert.Equal("Sort: 3 todos to sort", banner.GetProperty("label").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-landed-1-banner-light")}");
            await DarkAsync(harness, deadline, () => harness.ScreenshotAsync(deadline, "peck-landed-2-banner-dark"));

            // The todo's page: the mark, the card says who to tell, and the trail says why it came back.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[LandedTodo]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            var todoPage = await ReadAsync(harness, deadline, "the landed todo's page", ReadTodoPageScript, p => p.GetProperty("mark").ValueKind == JsonValueKind.String);
            Assert.Equal($"Landed: {keys[LandedTicket]}, {LandedTicket}, {landedColumn}", todoPage.GetProperty("mark").GetString());
            Assert.Equal("Tell Theo it landed.", todoPage.GetProperty("tell").GetString());
            Assert.Contains(todoPage.GetProperty("trail").EnumerateArray(), li => li.GetString()!.StartsWith("Its ticket landed, so it came back to the inbox"));
            Assert.True(todoPage.GetProperty("scroll").GetInt32() <= todoPage.GetProperty("client").GetInt32(), $"the todo's page scrolls sideways at 390px: {todoPage}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-landed-3-todo-page-light")}");
            await DarkAsync(harness, deadline, () => harness.ScreenshotAsync(deadline, "peck-landed-4-todo-page-dark"));

            // Sort shows it first, with its mark, ahead of the new asks, which keep their order.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/sort");
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-title");
            var page = harness.Page!;
            Task Press(string label) => deadline.BoundAsync($"pressing {label}", () => page.GetByRole(AriaRole.Button, new() { Name = label, Exact = true }).ClickAsync());
            Task<JsonElement> ReadCard() => harness.EvaluateAsync<JsonElement>(deadline, "reading the card", ReadCardScript);

            var first = await ReadCard();
            output.WriteLine($"first: {first}");
            Assert.Equal(LandedTodo, first.GetProperty("title").GetString()!.Split(". ").Last());
            Assert.Equal("1 of 3", first.GetProperty("progress").GetString());
            Assert.Equal($"Landed: {keys[LandedTicket]}, {LandedTicket}, {landedColumn}", first.GetProperty("mark").GetString());
            Assert.Equal("landed", first.GetProperty("markKind").GetString());
            Assert.True(first.GetProperty("markFirst").GetBoolean(), "the mark does not come before the title");
            Assert.StartsWith($"Landed: {keys[LandedTicket]}", first.GetProperty("heardFirst").GetString());
            Assert.Equal("true", first.GetProperty("markHiddenFromReader").GetString());
            Assert.True(first.GetProperty("scroll").GetInt32() <= first.GetProperty("client").GetInt32(), $"Sort scrolls sideways at 390px: {first}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-landed-5-sort-light")}");
            await DarkAsync(harness, deadline, () => harness.ScreenshotAsync(deadline, "peck-landed-6-sort-dark"));

            // Today places it above the line; the new asks follow in their order, with no mark.
            await Press("Today");
            await deadline.BoundAsync("reading the first ask", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Asks[0]));
            Assert.Null((await ReadCard()).GetProperty("mark").GetString());
            await Press("Later");
            await deadline.BoundAsync("reading the second ask", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Asks[1]));
            await Press("Later");
            await deadline.BoundAsync("reading the inbox is clear", () => Assertions.Expect(page.Locator(".peck-list-clear")).ToHaveTextAsync("The inbox is clear."));
            await harness.ClickAsync(deadline, "a.peck-button");
            await harness.WaitForVisibleAsync(deadline, Today);

            var screen = await ReadAsync(harness, deadline, "the list after sorting", ReadScreenScript, s => s.GetProperty("banner").ValueKind == JsonValueKind.Null && s.GetProperty("rank").GetArrayLength() == 3);
            var placed = screen.GetProperty("rank").EnumerateArray().ToList();
            Assert.Equal(LandedTodo, placed[0].GetProperty("title").GetString());
            Assert.Contains(keys[LandedTicket], placed[0].GetProperty("chip").GetString());
            Assert.Contains(landedColumn, placed[0].GetProperty("chip").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-landed-7-list-light")}");
            await DarkAsync(harness, deadline, () => harness.ScreenshotAsync(deadline, "peck-landed-8-list-dark"));

            // The second ticket is shelved: the same, with the word Shelved.
            var shelvedMove = await harness.EvaluateAsync<JsonElement>(deadline, "moving the second ticket to the deferred column", MoveScript, new object?[] { keys[ShelvedTicket], Parked });
            output.WriteLine($"moved: {shelvedMove}");
            Assert.Equal(200, shelvedMove.GetProperty("status").GetInt32());
            await ReloadAsync(harness, deadline);

            banner = await ReadAsync(harness, deadline, "the banner after the shelving", ReadBannerScript, b => b.ValueKind == JsonValueKind.Object && b.GetProperty("landed").ValueKind == JsonValueKind.String);
            Assert.Equal("1", banner.GetProperty("count").GetString());
            Assert.Equal("1 ticket landed · 1 shelved", banner.GetProperty("landed").GetString());

            await harness.ClickAsync(deadline, ".peck-inbox-banner-button");
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-title");
            var shelved = await ReadCard();
            output.WriteLine($"shelved: {shelved}");
            Assert.Equal($"Shelved: {keys[ShelvedTicket]}, {ShelvedTicket}, {Parked}", shelved.GetProperty("mark").GetString());
            Assert.Equal("shelved", shelved.GetProperty("markKind").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-landed-9-shelved-light")}");
            await DarkAsync(harness, deadline, () => harness.ScreenshotAsync(deadline, "peck-landed-10-shelved-dark"));

            await Press("Today");
            await deadline.BoundAsync("reading the inbox is clear", () => Assertions.Expect(page.Locator(".peck-list-clear")).ToHaveTextAsync("The inbox is clear."));

            // Sort holds a choice five seconds, for Undo, before it is queued. Hatch has the placement once they are up; a page loaded
            // sooner would be Hatch's own copy of a todo still in the inbox (a hard load drops a choice still held: filed apart).
            await deadline.BoundAsync("waiting for Hatch to hold the placement", async () =>
            {
                while (!await page.EvaluateAsync<bool>(PlacedInHatchScript, keys[ShelvedTodo])) await Task.Delay(250);
            });

            // The card for a shelved ticket says so, instead of telling anyone. Placed, it carries no mark; the page may still be drawing from the copy read before the placement, so wait for the mark to clear.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[ShelvedTodo]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            todoPage = await ReadAsync(harness, deadline, "the shelved todo's page", ReadTodoPageScript, p => p.GetProperty("tell").ValueKind == JsonValueKind.String && p.GetProperty("mark").ValueKind == JsonValueKind.Null);
            Assert.Equal("This ticket was shelved.", todoPage.GetProperty("tell").GetString());
            Assert.Null(todoPage.GetProperty("mark").GetString());
            Assert.Contains(todoPage.GetProperty("trail").EnumerateArray(), li => li.GetString()!.StartsWith("Its ticket was shelved, so it came back to the inbox"));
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

    private static async Task ReloadAsync(E2eHarness harness, Deadline deadline)
    {
        await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, Today);
    }

    /// <summary>Takes <paramref name="shoot"/> in dark, then puts light back.</summary>
    private static async Task DarkAsync(E2eHarness harness, Deadline deadline, Func<Task<string>> shoot)
    {
        await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
        _ = await shoot();
        await deadline.BoundAsync("restoring light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    /// <summary>Waits until <paramref name="ready"/> holds of what <paramref name="script"/> reads, then answers that read.</summary>
    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string when, string script, Func<JsonElement, bool> ready)
    {
        JsonElement read = default;
        for (var attempt = 0; attempt < 80; attempt++)
        {
            read = await deadline.BoundAsync($"reading {when}", () => harness.Page!.EvaluateAsync<JsonElement>(script));
            if (ready(read))
            {
                output.WriteLine($"{when}: {read}");
                return read;
            }

            await Task.Delay(250);
        }

        Assert.Fail($"never read as expected - {when}: {read}");
        return read;
    }
}
