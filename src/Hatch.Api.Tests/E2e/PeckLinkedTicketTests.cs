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
/// HA-3130's acceptance, in a real browser: a todo that waits on an open ticket
/// steps out of the rank into the Waiting on Hatch fold, a todo that names a
/// ticket and does not wait stays in the rank, and each shows the ticket as a
/// chip; the todo's own page draws a card for it. Seeded as
/// <see cref="PeckTickTests"/> does, plus a board, three tickets and the links
/// written straight to the database, since nothing over HTTP lets a person link
/// a todo to a ticket yet. The wall is off, so the person is the one at the machine.
/// The phone case runs on <see cref="DeviceProfile.IPhone14Pro"/>; the offline
/// case runs on <see cref="DeviceProfile.IPhone14ProChromium"/>, since
/// <c>SetOfflineAsync</c> is Chromium's.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckLinkedTicketTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string BoardKey = "BRD";

    private const string Waits = "Buy seed";

    private const string Linked = "Water plants";

    private const string Landed = "Prune roses";

    private const string Today = "h1:text-is(\"Today\")";

    private const string RankRows = ".peck-list-section .peck-row";

    private const string FoldButton = ".peck-fold-button";

    /// <summary>
    /// Runs in the page: three placed todos in order, the first asked by Theo, the line under the
    /// second; a board; and three tickets on it. Answers every call's status and the todos' and
    /// tickets' keys by title.
    /// </summary>
    private const string SeedScript = """
        async ([key, board, todos, tickets]) => {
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
          const list = await post('/api/lists', { key, name: 'Chores' });
          statuses.push(list.status);
          const made = [];
          for (const [index, title] of todos.entries()) {
            const todo = await post(`/api/lists/${key}/todos`, index === 0 ? { title, askedBy: { name: 'Theo' } } : { title });
            made.push(todo);
            statuses.push(todo.status);
          }
          for (const todo of made) statuses.push((await put(`/api/todos/${todo.json?.key}/place`)).status);
          statuses.push((await put(`/api/lists/${key}/today`, { afterKey: made[1].json?.key })).status);

          const project = await post('/api/projects', { key: board, name: 'Board' });
          statuses.push(project.status);
          const made2 = [];
          for (const title of tickets) {
            const ticket = await post('/api/issues', { projectId: project.json?.id, type: 'task', title });
            made2.push(ticket);
            statuses.push(ticket.status);
          }

          return {
            statuses,
            todoKeys: Object.fromEntries(todos.map((title, i) => [title, made[i].json?.key])),
            ticketKeys: Object.fromEntries(tickets.map((title, i) => [title, made2[i].json?.key])),
          };
        }
        """;

    /// <summary>Runs in the page: each row in the rank by title, with the words of its chip, and the fold's own state and rows.</summary>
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
              asker: row.querySelector('.peck-avatar-name')?.textContent ?? null,
              chip: row.querySelector('.peck-chip')?.textContent ?? null,
            })),
          };
        }
        """;

    /// <summary>Runs in the page: the todo's page cards - the key's link, the title, the column and the whole words.</summary>
    private const string ReadCardsScript = """
        () => [...document.querySelectorAll('.peck-ticket-card')].map((card) => {
          const link = card.querySelector('a');
          return {
            key: card.querySelector('.peck-ticket-card-key')?.textContent ?? null,
            href: link?.getAttribute('href') ?? null,
            target: link?.getAttribute('target') ?? null,
            title: card.querySelector('.peck-ticket-card-title')?.textContent ?? null,
            column: card.querySelector('.peck-pill')?.textContent ?? null,
            text: card.textContent,
            tap: link ? link.getBoundingClientRect().height : null,
          };
        })
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          return { scroll: root.scrollWidth, client: root.clientWidth };
        }
        """;

    private sealed record Seeded(Dictionary<string, string> Todos, Dictionary<string, string> Tickets, Dictionary<string, string> Columns);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_FoldsATodoThatWaitsAndDrawsTheTicketOnTheRowAndThePage() =>
        RunAsync("PeckLinkedTicket", DeviceProfile.IPhone14Pro, async (harness, deadline, seeded) =>
        {
            var seed = seeded.Tickets["Fix the gate"];
            var linked = seeded.Tickets["Mend the fence"];
            var shipped = seeded.Tickets["Paint the shed"];

            // The todo that waits is out of the rank, in a fold shut at first with its count; the other two stay, each with a chip.
            var read = await WaitForScreenAsync(harness, deadline, "after the reload", s => s.GetProperty("fold").ValueKind != JsonValueKind.Null);
            Assert.Equal(["Water plants", "Prune roses"], read.GetProperty("rank").EnumerateArray().Select(r => r.GetProperty("title").GetString()).ToArray());
            Assert.Equal("false", read.GetProperty("fold").GetProperty("expanded").GetString());
            Assert.Equal("Waiting on Hatch1", read.GetProperty("fold").GetProperty("label").GetString());
            Assert.Empty(read.GetProperty("waiting").EnumerateArray());
            var rank = read.GetProperty("rank").EnumerateArray().ToArray();
            Assert.Equal($"{linked} · {seeded.Columns[linked]}", rank[0].GetProperty("chip").GetString());
            Assert.Equal($"{shipped} · {seeded.Columns[shipped]}", rank[1].GetProperty("chip").GetString());
            Assert.NotEqual(seeded.Columns[linked], seeded.Columns[shipped]);

            // The masthead counts the rank alone: the line sits under the second todo, so one is before it.
            Assert.Equal("1 to go · 0 done today", await harness.Page!.Locator(".peck-list-count").InnerTextAsync());

            // Open: the title, who asked and the chip.
            await harness.ClickAsync(deadline, FoldButton);
            read = await WaitForScreenAsync(harness, deadline, "with the fold open", s => s.GetProperty("waiting").GetArrayLength() == 1);
            var row = read.GetProperty("waiting")[0];
            Assert.Equal(Waits, row.GetProperty("title").GetString());
            Assert.Equal("Theo", row.GetProperty("asker").GetString());
            Assert.Equal($"{seed} · {seeded.Columns[seed]}", row.GetProperty("chip").GetString());
            Assert.DoesNotContain("as of", row.GetProperty("chip").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-waiting-fold-open")}");

            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "the list at 390px, light");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "the list at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-waiting-fold-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // The todo's own page: one card, the key a link to the board in a new tab, the title and the column.
            await deadline.BoundAsync("opening the todo", () => harness.Page!.Locator(".peck-row--waiting a").First.TapAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");
            var cards = await deadline.BoundAsync("reading the cards", () => harness.Page!.EvaluateAsync<JsonElement>(ReadCardsScript));
            output.WriteLine($"cards: {cards}");
            var card = Assert.Single(cards.EnumerateArray());
            Assert.Equal(seed, card.GetProperty("key").GetString());
            Assert.Equal($"/issues/{seed}", card.GetProperty("href").GetString());
            Assert.Equal("_blank", card.GetProperty("target").GetString());
            Assert.Equal("Fix the gate", card.GetProperty("title").GetString());
            Assert.Equal(seeded.Columns[seed], card.GetProperty("column").GetString());
            Assert.True(card.GetProperty("tap").GetDouble() >= 44, card.ToString());
            Assert.DoesNotContain("as of", card.GetProperty("text").GetString());

            await ScrollToCardAsync(harness, deadline);
            await AssertFitsAsync(harness, deadline, "the todo at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-card-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await ScrollToCardAsync(harness, deadline);
            await AssertFitsAsync(harness, deadline, "the todo at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-card-dark")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SaysWhenItLastHeardOfATicketOnlyWithNoSignal() =>
        RunAsync("PeckLinkedTicketOffline", DeviceProfile.IPhone14ProChromium, async (harness, deadline, seeded) =>
        {
            await WaitForScreenAsync(harness, deadline, "with signal", s => s.GetProperty("fold").ValueKind != JsonValueKind.Null);
            await harness.ClickAsync(deadline, FoldButton);
            var read = await WaitForScreenAsync(harness, deadline, "with the fold open", s => s.GetProperty("waiting").GetArrayLength() == 1);
            Assert.DoesNotContain("as of", read.ToString());

            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));

            // The row, in the rank and in the fold, says when Hatch last answered.
            read = await WaitForScreenAsync(harness, deadline, "with no signal", s =>
                s.GetProperty("waiting").EnumerateArray().All(w => System.Text.RegularExpressions.Regex.IsMatch(w.GetProperty("chip").GetString() ?? "", @"as of \d\d:\d\d$")));
            Assert.Matches(@"as of \d\d:\d\d$", read.GetProperty("rank")[0].GetProperty("chip").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-waiting-no-signal")}");

            // And the card, reached without a page load, since there is no signal to load one.
            await deadline.BoundAsync("opening the todo", () => harness.Page!.Locator(".peck-row--waiting a").First.ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");
            var cards = await deadline.BoundAsync("reading the cards", () => harness.Page!.EvaluateAsync<JsonElement>(ReadCardsScript));
            output.WriteLine($"cards: {cards}");
            Assert.Matches(@"as of \d\d:\d\d", Assert.Single(cards.EnumerateArray()).GetProperty("text").GetString());
            await ScrollToCardAsync(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-card-no-signal")}");
        });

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

    /// <summary>Brings the card into the middle of the window, so a screenshot shows it.</summary>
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

    /// <summary>
    /// Opens Peck on <paramref name="profile"/>, seeds the list, the board and the links, and has the page
    /// reload with the service worker ready, so what follows can go offline. The first todo waits on an
    /// open ticket, the second was filed from another, the third waits on one that has landed.
    /// </summary>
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

            string[] todos = [Waits, Linked, Landed];
            string[] tickets = ["Fix the gate", "Mend the fence", "Paint the shed"];
            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list and the board", SeedScript, new object[] { ListKey, BoardKey, todos, tickets });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, made.ToString()));
            var todoKeys = made.GetProperty("todoKeys").EnumerateObject().Where(p => p.Name != "$id").ToDictionary(p => p.Name, p => p.Value.GetString()!);
            var ticketKeys = made.GetProperty("ticketKeys").EnumerateObject().Where(p => p.Name != "$id").ToDictionary(p => p.Name, p => p.Value.GetString()!);

            var columns = await deadline.BoundAsync("linking the todos to the tickets", () => LinkAsync(harness.Services, todoKeys, ticketKeys));

            await deadline.BoundAsync("waiting for the worker", () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, RankRows);

            await body(harness, deadline, new Seeded(
                todoKeys,
                ticketKeys.ToDictionary(t => t.Key, t => t.Value),
                columns));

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
    /// Writes the links, which nothing over HTTP does yet: the first todo waits on the first ticket, the
    /// third on the third, which is moved into a terminal column, and the second was filed from the second.
    /// Todos are looked up with the query filter off, as they are a list's, not a board's.
    /// Answers each ticket's column name, by its key.
    /// </summary>
    private static async Task<Dictionary<string, string>> LinkAsync(IServiceProvider services, Dictionary<string, string> todos, Dictionary<string, string> tickets)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> FindAsync(string key)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number), key);
            return await db.Issues.IgnoreQueryFilters().WithKey(projectKey, number).SingleAsync();
        }

        var waiting = await FindAsync(todos[Waits]);
        var linked = await FindAsync(todos[Linked]);
        var landed = await FindAsync(todos[Landed]);
        var open = await FindAsync(tickets["Fix the gate"]);
        var filed = await FindAsync(tickets["Mend the fence"]);
        var shipped = await FindAsync(tickets["Paint the shed"]);

        var terminal = await db.Statuses.OrderBy(s => s.SortOrder).FirstAsync(s => s.IsTerminal);
        shipped.StatusId = terminal.Id;
        linked.FiledFromId = filed.Id;

        var now = DateTimeOffset.UtcNow;
        db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = open.Id, CreatedBy = "test", CreatedAt = now });
        db.Dependencies.Add(new EfHatchIssueDependency { IssueId = landed.Id, DependsOnId = shipped.Id, CreatedBy = "test", CreatedAt = now });
        await db.SaveChangesAsync();

        var columns = new Dictionary<string, string>();
        foreach (var key in tickets.Values)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number), key);
            columns[key] = await db.Issues.WithKey(projectKey, number).Select(i => i.Status!.Name).SingleAsync();
        }

        return columns;
    }
}
