using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3136's acceptance, in a real browser: a todo's page offers Stop waiting on a ticket the todo waits
/// on and Wait on it on a linked ticket it does not, and pressing either moves the todo out of or into the
/// Waiting on Hatch fold at once. Stopping keeps the chip and card of a ticket the todo is linked to
/// otherwise and drops those of one it was tied to only by the wait; a todo in the inbox that waits leaves
/// the inbox's count. Seeded as <see cref="PeckLinkedTicketTests"/> does: the waits are written over
/// <c>PUT /api/todos/{key}/waits/{ticket}</c>, and the two todos filed from a ticket are linked straight
/// in the database, since nothing over HTTP does that yet. The wall is off, so the person is the one at the machine.
/// The phone case runs on <see cref="DeviceProfile.IPhone14Pro"/>; the same walk runs on
/// <see cref="DeviceProfile.IPhone14ProChromium"/>, the engine a machine whose WebKit will not open a page can run.
/// </summary>
public class PeckStopWaitingTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string BoardKey = "BRD";

    /// <summary>Placed; filed from the first ticket and waits on it, so Stop waiting keeps its chip and card.</summary>
    private const string Both = "Buy seed";

    /// <summary>Placed; waits on the second ticket and is tied to it by nothing else.</summary>
    private const string WaitOnly = "Water plants";

    /// <summary>In the inbox; filed from the third ticket and does not wait on it.</summary>
    private const string Inbox = "Sort the shed";

    /// <summary>Placed, with no ticket at all.</summary>
    private const string Plain = "Prune roses";

    private const string Today = "h1:text-is(\"Today\")";

    private const string FoldButton = ".peck-fold-button";

    private const string StaysOffTheList = "The todo stays off the list until the ticket lands, then comes back to the inbox.";

    /// <summary>
    /// Runs in the page: a list, three placed todos and one in the inbox, a board and three tickets, and
    /// the waits. Answers every call's status and the todos' and tickets' keys by title.
    /// </summary>
    private const string SeedScript = """
        async ([key, board, placed, inbox, tickets, waits]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
            });
            const json = await response.json().catch(() => null);
            return { status: response.status, json };
          };
          const post = (path, body) => call('POST', path, body);
          const put = (path, body) => call('PUT', path, body);

          const statuses = [];
          statuses.push((await post('/api/lists', { key, name: 'Chores' })).status);
          const keys = {};
          for (const title of placed) {
            const todo = await post(`/api/lists/${key}/todos`, { title, askedBy: { name: 'Theo' } });
            statuses.push(todo.status);
            keys[title] = todo.json?.key;
            statuses.push((await put(`/api/todos/${todo.json?.key}/place`)).status);
          }
          const waiting = await post(`/api/lists/${key}/todos`, { title: inbox });
          statuses.push(waiting.status);
          keys[inbox] = waiting.json?.key;

          const project = await post('/api/projects', { key: board, name: 'Board' });
          statuses.push(project.status);
          const ticketKeys = {};
          for (const title of tickets) {
            const ticket = await post('/api/issues', { projectId: project.json?.id, type: 'task', title });
            statuses.push(ticket.status);
            ticketKeys[title] = ticket.json?.key;
          }
          for (const [todoTitle, ticketTitle] of waits)
            statuses.push((await put(`/api/todos/${keys[todoTitle]}/waits/${ticketKeys[ticketTitle]}`)).status);

          return { statuses, todoKeys: keys, ticketKeys };
        }
        """;

    /// <summary>Runs in the page: the rank by title and chip, the fold, and the inbox banner's count.</summary>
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
            waiting: [...document.querySelectorAll('.peck-row--waiting')].filter(visible).map((row) => row.querySelector('.peck-row-title')?.textContent ?? null),
            banner: document.querySelector('.peck-inbox-banner-count')?.textContent ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: each card's key, its button and the button's height, and what it says of the wait.</summary>
    private const string ReadCardsScript = """
        () => [...document.querySelectorAll('.peck-ticket-card')].map((card) => {
          const button = card.querySelector('.peck-ticket-card-action');
          return {
            key: card.querySelector('.peck-ticket-card-key')?.textContent ?? null,
            button: button?.textContent ?? null,
            height: button ? button.getBoundingClientRect().height : null,
            says: card.querySelector('.peck-ticket-card-waits')?.textContent ?? null,
          };
        })
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          return { scroll: root.scrollWidth, client: root.clientWidth };
        }
        """;

    private sealed record Seeded(Dictionary<string, string> Todos, Dictionary<string, string> Tickets);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_StopsAndStartsWaitingFromTheTicketCard_OnAnIPhone() =>
        RunAsync("PeckStopWaiting", DeviceProfile.IPhone14Pro, WalkAsync);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_StopsAndStartsWaitingFromTheTicketCard_InChromium() =>
        RunAsync("PeckStopWaitingChromium", DeviceProfile.IPhone14ProChromium, WalkAsync);

    private async Task WalkAsync(E2eHarness harness, Deadline deadline, Seeded seeded)
    {
        var fence = seeded.Tickets["Mend the fence"];
        var gate = seeded.Tickets["Fix the gate"];
        var shed = seeded.Tickets["Paint the shed"];

        // Two placed todos wait, so the rank holds only the plain one; the inbox todo is still to sort.
        var read = await WaitForScreenAsync(harness, deadline, "at the start", s => s.GetProperty("fold").ValueKind != JsonValueKind.Null);
        Assert.Equal([Plain], Titles(read.GetProperty("rank")));
        Assert.Equal("Waiting on Hatch2", read.GetProperty("fold").GetProperty("label").GetString());
        Assert.Equal("1", read.GetProperty("banner").GetString());

        // Stop waiting on a ticket the todo was tied to only by the wait: no chip, no card, back in the rank.
        await OpenTodoAsync(harness, deadline, seeded.Todos[WaitOnly]);
        var card = Assert.Single(await ReadCardsAsync(harness, deadline));
        Assert.Equal(fence, card.GetProperty("key").GetString());
        Assert.Equal(StaysOffTheList, card.GetProperty("says").GetString());
        Assert.True(card.GetProperty("height").GetDouble() >= 44, card.ToString());
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-stop-waiting-card")}");

        // Found by role and by the name the ticket gives it: "Stop waiting on HA-12".
        await PressAsync(harness, deadline, $"Stop waiting on {fence}");
        await deadline.BoundAsync("waiting for the card to go", () => harness.Page!.Locator(".peck-ticket-card").First.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 5000 }));
        await BackAsync(harness, deadline);
        read = await WaitForScreenAsync(harness, deadline, "after Stop waiting on the wait-only todo", s => Titles(s.GetProperty("rank")).Contains(WaitOnly));
        Assert.Equal([WaitOnly, Plain], Titles(read.GetProperty("rank")));
        Assert.All(read.GetProperty("rank").EnumerateArray(), row => Assert.Equal(JsonValueKind.Null, row.GetProperty("chip").ValueKind));
        Assert.Equal("Waiting on Hatch1", read.GetProperty("fold").GetProperty("label").GetString());

        // Stop waiting on a ticket the todo is also linked to: the chip and the card stay, with Wait on it in the button's place.
        await OpenTodoAsync(harness, deadline, seeded.Todos[Both]);
        Assert.Equal(gate, Assert.Single(await ReadCardsAsync(harness, deadline)).GetProperty("key").GetString());
        await PressAsync(harness, deadline, $"Stop waiting on {gate}");
        await deadline.BoundAsync("waiting for Wait on it", () => harness.Page!.GetByRole(AriaRole.Button, new() { Name = "Wait on it" }).WaitForAsync(new() { Timeout = 5000 }));
        card = Assert.Single(await ReadCardsAsync(harness, deadline));
        Assert.Equal(gate, card.GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, card.GetProperty("says").ValueKind);
        Assert.True(card.GetProperty("height").GetDouble() >= 44, card.ToString());
        await BackAsync(harness, deadline);
        read = await WaitForScreenAsync(harness, deadline, "after Stop waiting on the linked todo", s => s.GetProperty("fold").ValueKind == JsonValueKind.Null && s.GetProperty("rank").GetArrayLength() == 3);
        Assert.Equal([Both, WaitOnly, Plain], Titles(read.GetProperty("rank")));
        Assert.StartsWith(gate, read.GetProperty("rank")[0].GetProperty("chip").GetString());

        // Wait on it, by keyboard: the todo folds again at once.
        await OpenTodoAsync(harness, deadline, seeded.Todos[Both]);
        var wait = harness.Page!.GetByRole(AriaRole.Button, new() { Name = "Wait on it" });
        await deadline.BoundAsync("focusing Wait on it", () => wait.FocusAsync());
        await harness.PressKeyAsync(deadline, "Enter");
        await deadline.BoundAsync("waiting for Stop waiting", () => harness.Page!.GetByRole(AriaRole.Button, new() { Name = $"Stop waiting on {gate}" }).WaitForAsync(new() { Timeout = 5000 }));
        Assert.Equal(StaysOffTheList, Assert.Single(await ReadCardsAsync(harness, deadline)).GetProperty("says").GetString());
        await BackAsync(harness, deadline);
        read = await WaitForScreenAsync(harness, deadline, "after Wait on it", s => Titles(s.GetProperty("rank")).Length == 2);
        Assert.Equal([WaitOnly, Plain], Titles(read.GetProperty("rank")));
        Assert.Equal("Waiting on Hatch1", read.GetProperty("fold").GetProperty("label").GetString());

        // A todo in the inbox that waits is out of the inbox's count and in the fold.
        // It has no row in the rank or the fold to tap, so its page is opened by its address.
        await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{seeded.Todos[Inbox]}");
        await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");
        await PressAsync(harness, deadline, "Wait on it");
        await deadline.BoundAsync("waiting for Stop waiting", () => harness.Page!.GetByRole(AriaRole.Button, new() { Name = $"Stop waiting on {shed}" }).WaitForAsync(new() { Timeout = 5000 }));
        await BackAsync(harness, deadline);
        read = await WaitForScreenAsync(harness, deadline, "after the inbox todo waits", s => s.GetProperty("banner").ValueKind == JsonValueKind.Null && s.GetProperty("fold").ValueKind != JsonValueKind.Null);
        Assert.Equal("Waiting on Hatch2", read.GetProperty("fold").GetProperty("label").GetString());
        await EnsureFoldOpenAsync(harness, deadline);
        read = await WaitForScreenAsync(harness, deadline, "with the fold open", s => s.GetProperty("waiting").GetArrayLength() == 2);
        // Placed ones first, then the inbox's.
        Assert.Equal([Both, Inbox], Titles(read.GetProperty("waiting")));
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-stop-waiting-fold")}");

        // And it holds at 390px, light and dark, on the page with the buttons.
        await OpenTodoAsync(harness, deadline, seeded.Todos[Both]);
        await harness.SetViewportAsync(deadline, 390, 844);
        await ScrollToCardAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, "the todo at 390px, light");
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-stop-waiting-light")}");
        await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
        await ScrollToCardAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, "the todo at 390px, dark");
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-stop-waiting-dark")}");
    }

    private static string[] Titles(JsonElement rows) =>
        rows.EnumerateArray().Select(r => r.ValueKind == JsonValueKind.String ? r.GetString()! : r.GetProperty("title").GetString()!).ToArray();

    /// <summary>Opens the fold if the todo is in it, then taps the todo's row.</summary>
    private async Task OpenTodoAsync(E2eHarness harness, Deadline deadline, string key)
    {
        var row = $"[data-todo='{key}'] a, [data-waiting='{key}'] a";
        // A shut fold keeps its rows in the page, hidden: the row is there but not to be tapped.
        if (!await harness.Page!.Locator(row).First.IsVisibleAsync()) await EnsureFoldOpenAsync(harness, deadline);

        await deadline.BoundAsync("opening the todo", () => harness.Page!.Locator(row).First.ClickAsync());
        await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");
    }

    private static async Task EnsureFoldOpenAsync(E2eHarness harness, Deadline deadline)
    {
        var fold = harness.Page!.Locator(FoldButton).First;
        if (await fold.CountAsync() == 0) return;
        if (await fold.GetAttributeAsync("aria-expanded") == "false") await harness.ClickAsync(deadline, FoldButton);
    }

    private static Task BackAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("going back to the list", () => harness.Page!.Locator(".peck-todo-back").ClickAsync());

    private static Task PressAsync(E2eHarness harness, Deadline deadline, string name) =>
        deadline.BoundAsync($"pressing {name}", () => harness.Page!.GetByRole(AriaRole.Button, new() { Name = name }).ClickAsync());

    private async Task<JsonElement[]> ReadCardsAsync(E2eHarness harness, Deadline deadline)
    {
        var cards = await deadline.BoundAsync("reading the cards", () => harness.Page!.EvaluateAsync<JsonElement>(ReadCardsScript));
        output.WriteLine($"cards: {cards}");
        return cards.EnumerateArray().ToArray();
    }

    /// <summary>Waits until <paramref name="ready"/> holds of the screen as the page reads it, then answers that read.</summary>
    private async Task<JsonElement> WaitForScreenAsync(E2eHarness harness, Deadline deadline, string when, Func<JsonElement, bool> ready)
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

    private static Task ScrollToCardAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("scrolling to the card", () => harness.Page!.Locator(".peck-ticket-card").First.EvaluateAsync("(el) => el.scrollIntoView({ block: 'center' })"));

    /// <summary>Nothing in the page is wider than it.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>(FitScript));
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");
    }

    /// <summary>Opens Peck on <paramref name="profile"/>, seeds the list and the board, links the two filed todos, and reloads so the screen reads them.</summary>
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

            string[] placed = [Both, WaitOnly, Plain];
            string[] tickets = ["Fix the gate", "Mend the fence", "Paint the shed"];
            string[][] waits = [[Both, "Fix the gate"], [WaitOnly, "Mend the fence"]];
            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list and the board", SeedScript, new object[] { ListKey, BoardKey, placed, Inbox, tickets, waits });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, made.ToString()));
            var todoKeys = made.GetProperty("todoKeys").EnumerateObject().Where(p => p.Name != "$id").ToDictionary(p => p.Name, p => p.Value.GetString()!);
            var ticketKeys = made.GetProperty("ticketKeys").EnumerateObject().Where(p => p.Name != "$id").ToDictionary(p => p.Name, p => p.Value.GetString()!);

            await deadline.BoundAsync("filing two todos from tickets", () => LinkAsync(harness.Services, todoKeys, ticketKeys));

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-list-section .peck-row");

            await body(harness, deadline, new Seeded(todoKeys, ticketKeys));

            // The page is reloaded and then opened by address, and each navigation aborts the refresh the page before it started: WebKit reports that as an access-control failure, which the app already catches.
            harness.AssertNoPageErrors("due to access control checks");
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
    /// Writes the links nothing over HTTP does yet: the first todo and the inbox todo were each filed from a
    /// ticket, so each is tied to it by more than a wait. Todos are looked up with the query filter off,
    /// as they are a list's, not a board's.
    /// </summary>
    private static async Task LinkAsync(IServiceProvider services, Dictionary<string, string> todos, Dictionary<string, string> tickets)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> FindAsync(string key)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number), key);
            return await db.Issues.IgnoreQueryFilters().WithKey(projectKey, number).SingleAsync();
        }

        var both = await FindAsync(todos[Both]);
        var inbox = await FindAsync(todos[Inbox]);
        both.FiledFromId = (await FindAsync(tickets["Fix the gate"])).Id;
        inbox.FiledFromId = (await FindAsync(tickets["Paint the shed"])).Id;
        await db.SaveChangesAsync();
    }
}
