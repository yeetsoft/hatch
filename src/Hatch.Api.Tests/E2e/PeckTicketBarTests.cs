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
/// HA-3068's acceptance, in a real browser: the "In Hatch" card on a todo's page draws a bar under the
/// ticket's title, one segment for each column the board draws that is not deferred, filled up to the
/// ticket's column, and says the place in words a screen reader reads. The ticket is moved a column
/// through the API and the page reloaded: one more segment fills. A column is then flagged deferred and
/// another is added through the statuses API, and the bar follows at the next load with nothing else
/// done. A ticket in a terminal column fills every segment. Seeded as <see cref="PeckLinkedTicketTests"/>
/// does, with one todo that waits on one ticket. The wall is off, so the person is the one at the machine.
/// Runs on <see cref="DeviceProfile.IPhone14Pro"/>, at 390px wide, in light and in dark.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckTicketBarTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "BAR";

    private const string BoardKey = "GRD";

    private const string TodoTitle = "Order bulbs";

    private const string TicketTitle = "Dig the bed";

    private const string Today = "h1:text-is(\"Today\")";

    /// <summary>Runs in the page: a list with one placed todo, a board and one ticket on it.</summary>
    private const string SeedScript = """
        async ([key, board, todoTitle, ticketTitle]) => {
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
          statuses.push((await call('POST', '/api/lists', { key, name: 'Garden' })).status);
          const todo = await call('POST', `/api/lists/${key}/todos`, { title: todoTitle });
          statuses.push(todo.status);
          statuses.push((await call('PUT', `/api/todos/${todo.json?.key}/place`)).status);
          const project = await call('POST', '/api/projects', { key: board, name: 'Board' });
          statuses.push(project.status);
          const ticket = await call('POST', '/api/issues', { projectId: project.json?.id, type: 'task', title: ticketTitle });
          statuses.push(ticket.status);
          return { statuses, todoKey: todo.json?.key, ticketKey: ticket.json?.key };
        }
        """;

    /// <summary>Runs in the page: the board's columns as the statuses API gives them, in the board's own order, and where the ticket is.</summary>
    private const string ReadBoardScript = """
        async (ticketKey) => {
          const statuses = await (await fetch('/api/statuses')).json();
          const ticket = await (await fetch(`/api/issues/${ticketKey}`)).json();
          const sorted = [...statuses].sort((a, b) => a.sortOrder - b.sortOrder || a.id - b.id);
          return {
            columns: sorted.map((s) => ({ id: s.id, name: s.name, terminal: s.isTerminal, deferred: s.isDeferred, protected: s.isProtected })),
            ticketColumn: ticket.status?.id ?? ticket.statusId ?? null,
            ticketColumnName: ticket.status?.name ?? ticket.status ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: the bar on the card - its segments, how many are filled, its words, and whether it says shelved.</summary>
    private const string ReadBarScript = """
        () => {
          const card = document.querySelector('.peck-ticket-card');
          const bar = card?.querySelector('.peck-ticket-bar');
          if (!card) return null;
          if (!bar) return { bar: false, text: card.textContent };
          const segments = [...bar.querySelectorAll('span')];
          const rects = segments.map((s) => s.getBoundingClientRect());
          const cardRect = card.getBoundingClientRect();
          return {
            bar: true,
            total: segments.length,
            filled: segments.filter((s) => s.classList.contains('peck-ticket-bar-segment--filled')).length,
            label: bar.getAttribute('aria-label'),
            role: bar.getAttribute('role'),
            shelved: !!card.querySelector('.peck-ticket-bar-shelved'),
            underTitle: bar.getBoundingClientRect().top >= card.querySelector('.peck-ticket-card-title').getBoundingClientRect().bottom,
            width: Math.min(...rects.map((r) => r.width)),
            right: Math.max(...rects.map((r) => r.right)),
            cardRight: cardRect.right,
            text: card.textContent,
          };
        }
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          return { scroll: root.scrollWidth, client: root.clientWidth };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_DrawsHowFarATicketHasCome_AndFollowsTheBoardsColumns() =>
        RunAsync("PeckTicketBar", DeviceProfile.IPhone14Pro, async (harness, deadline, todoKey, ticketKey) =>
        {
            await harness.SetViewportAsync(deadline, 390, 844);
            var todoPath = $"/peck/lists/{ListKey}/todos/{todoKey}";

            // The ticket starts in the board's first column.
            var board = await ReadBoardAsync(harness, deadline, ticketKey);
            var steps = board.Columns.Where(c => !c.Deferred).ToList();
            Assert.True(steps.Count >= 3, $"the seeded board draws too few columns: {steps.Count}");
            var first = steps[0];
            Assert.Equal(first.Id, board.TicketColumn);

            var bar = await OpenTodoAsync(harness, deadline, todoPath);
            AssertBar(bar, filled: 1, total: steps.Count, label: $"{first.Name}, 1 of {steps.Count}");
            Assert.True(bar.GetProperty("underTitle").GetBoolean(), bar.ToString());
            Assert.Equal("img", bar.GetProperty("role").GetString());
            Assert.True(bar.GetProperty("right").GetDouble() <= bar.GetProperty("cardRight").GetDouble() + 0.5, bar.ToString());
            await AssertFitsAsync(harness, deadline, "the todo at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-bar-first-light")}");

            // Moved one column: one more segment fills, and the words change.
            var second = steps[1];
            await MoveAsync(harness, deadline, ticketKey, second.Id);
            bar = await ReloadUntilAsync(harness, deadline, "one column on", b => b.GetProperty("bar").GetBoolean() && b.GetProperty("filled").GetInt32() == 2);
            AssertBar(bar, filled: 2, total: steps.Count, label: $"{second.Name}, 2 of {steps.Count}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "the todo at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-bar-second-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // An operator flags the first column deferred: the board draws one fewer, and the ticket is now the first.
            await PatchStatusAsync(harness, deadline, first.Id, "{\"isDeferred\":true}");
            bar = await ReloadUntilAsync(harness, deadline, "with the first column deferred", b => b.GetProperty("bar").GetBoolean() && b.GetProperty("total").GetInt32() == steps.Count - 1);
            AssertBar(bar, filled: 1, total: steps.Count - 1, label: $"{second.Name}, 1 of {steps.Count - 1}");

            // An operator adds a column ahead of everything: one more segment, one more filled.
            var added = await harness.EvaluateAsync<JsonElement>(deadline, "adding a column", """
                async () => {
                  const response = await fetch('/api/statuses', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ name: 'Sorting', sortOrder: -100 }),
                  });
                  return { status: response.status };
                }
                """);
            Assert.True(added.GetProperty("status").GetInt32() is 200 or 201, added.ToString());
            bar = await ReloadUntilAsync(harness, deadline, "with a column added", b => b.GetProperty("bar").GetBoolean() && b.GetProperty("total").GetInt32() == steps.Count);
            AssertBar(bar, filled: 2, total: steps.Count, label: $"{second.Name}, 2 of {steps.Count}");

            // Done fills every segment.
            var terminal = steps.Last(c => c.Terminal);
            await MoveAsync(harness, deadline, ticketKey, terminal.Id);
            bar = await ReloadUntilAsync(harness, deadline, "in the terminal column", b => b.GetProperty("bar").GetBoolean() && b.GetProperty("filled").GetInt32() == steps.Count);
            AssertBar(bar, filled: steps.Count, total: steps.Count, label: $"{terminal.Name}, {steps.Count} of {steps.Count}");
            await AssertFitsAsync(harness, deadline, "the todo at 390px, all filled");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-bar-done-light")}");

            // The column the ticket is in is flagged deferred: none filled, and the card says shelved.
            await PatchStatusAsync(harness, deadline, terminal.Id, "{\"isTerminal\":false,\"isDeferred\":true}");
            bar = await ReloadUntilAsync(harness, deadline, "on the shelf", b => b.GetProperty("bar").GetBoolean() && b.GetProperty("filled").GetInt32() == 0);
            Assert.Equal(steps.Count - 1, bar.GetProperty("total").GetInt32());
            Assert.True(bar.GetProperty("shelved").GetBoolean(), bar.ToString());
            Assert.Equal($"{terminal.Name}, shelved", bar.GetProperty("label").GetString());
            Assert.Contains("Shelved", bar.GetProperty("text").GetString());
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "the shelved todo at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ticket-bar-shelved-dark")}");
        });

    private static void AssertBar(JsonElement bar, int filled, int total, string label)
    {
        Assert.True(bar.GetProperty("bar").GetBoolean(), bar.ToString());
        Assert.Equal(total, bar.GetProperty("total").GetInt32());
        Assert.Equal(filled, bar.GetProperty("filled").GetInt32());
        Assert.Equal(label, bar.GetProperty("label").GetString());
        Assert.False(bar.GetProperty("shelved").GetBoolean(), bar.ToString());
        Assert.True(bar.GetProperty("width").GetDouble() > 4, bar.ToString());
    }

    private sealed record Column(int Id, string Name, bool Terminal, bool Deferred, bool Protected);

    private sealed record Board(List<Column> Columns, int? TicketColumn);

    private async Task<Board> ReadBoardAsync(E2eHarness harness, Deadline deadline, string ticketKey)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the board", ReadBoardScript, ticketKey);
        output.WriteLine($"board: {read}");
        var columns = read.GetProperty("columns").EnumerateArray()
            .Select(c => new Column(c.GetProperty("id").GetInt32(), c.GetProperty("name").GetString()!, c.GetProperty("terminal").GetBoolean(), c.GetProperty("deferred").GetBoolean(), c.GetProperty("protected").GetBoolean()))
            .ToList();
        var at = read.GetProperty("ticketColumn");
        return new Board(columns, at.ValueKind == JsonValueKind.Number ? at.GetInt32() : null);
    }

    private async Task MoveAsync(E2eHarness harness, Deadline deadline, string ticketKey, int statusId)
    {
        var moved = await harness.EvaluateAsync<JsonElement>(deadline, "moving the ticket", """
            async ([key, statusId]) => {
              const response = await fetch(`/api/issues/${key}/move`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ statusId }),
              });
              return { status: response.status, body: await response.text() };
            }
            """, new object[] { ticketKey, statusId });
        Assert.True(moved.GetProperty("status").GetInt32() == 200, moved.ToString());
    }

    private async Task PatchStatusAsync(E2eHarness harness, Deadline deadline, int id, string json)
    {
        var patched = await harness.EvaluateAsync<JsonElement>(deadline, "changing a column", """
            async ([id, json]) => {
              const response = await fetch(`/api/statuses/${id}`, {
                method: 'PATCH',
                headers: { 'Content-Type': 'application/json' },
                body: json,
              });
              return { status: response.status, body: await response.text() };
            }
            """, new object[] { id, json });
        Assert.True(patched.GetProperty("status").GetInt32() == 200, patched.ToString());
    }

    /// <summary>Opens the todo's own page and answers the bar once the card is drawn.</summary>
    private async Task<JsonElement> OpenTodoAsync(E2eHarness harness, Deadline deadline, string path)
    {
        var origin = new Uri(harness.Page!.Url).GetLeftPart(UriPartial.Authority);
        await deadline.BoundAsync("opening the todo", () => harness.Page!.GotoAsync(origin + path));
        return await ReloadUntilAsync(harness, deadline, "on first open", b => b.GetProperty("bar").GetBoolean());
    }

    /// <summary>Reloads the page until <paramref name="ready"/> holds of the bar as the page reads it, then answers that read.</summary>
    private async Task<JsonElement> ReloadUntilAsync(E2eHarness harness, Deadline deadline, string when, Func<JsonElement, bool> ready)
    {
        JsonElement read = default;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await deadline.BoundAsync($"reloading {when}", () => harness.Page!.ReloadAsync());
            try
            {
                await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");
            }
            catch (Exception e) when (e is not Xunit.SkipException && attempt < 19)
            {
                continue;
            }

            for (var poll = 0; poll < 12; poll++)
            {
                read = await deadline.BoundAsync($"reading the bar {when}", () => harness.Page!.EvaluateAsync<JsonElement>(ReadBarScript));
                if (read.ValueKind == JsonValueKind.Object && ready(read))
                {
                    output.WriteLine($"bar {when}: {read}");
                    await deadline.BoundAsync("scrolling to the card", () => harness.Page!.Locator(".peck-ticket-card").First.EvaluateAsync("(el) => el.scrollIntoView({ block: 'center' })"));
                    return read;
                }

                await Task.Delay(250);
            }
        }

        Assert.Fail($"the bar never read as expected {when}: {read}");
        return read;
    }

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
    /// Opens Peck on <paramref name="profile"/>, seeds the list and the board, links the todo to the ticket
    /// as a wait, and has the page reload so what follows reads the whole list from the server.
    /// </summary>
    private async Task RunAsync(string name, DeviceProfile profile, Func<E2eHarness, Deadline, string, string, Task> body)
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

            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list and the board", SeedScript, new object[] { ListKey, BoardKey, TodoTitle, TicketTitle });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, made.ToString()));
            var todoKey = made.GetProperty("todoKey").GetString()!;
            var ticketKey = made.GetProperty("ticketKey").GetString()!;

            await deadline.BoundAsync("linking the todo to the ticket", () => LinkAsync(harness.Services, todoKey, ticketKey));

            await body(harness, deadline, todoKey, ticketKey);

            // The case reloads up to 20 times, and a reload aborts a fetch in flight: WebKit reports that as an access-control failure, which the app already catches.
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

    /// <summary>Writes the wait, which nothing over HTTP does yet: the todo waits on the ticket.</summary>
    private static async Task LinkAsync(IServiceProvider services, string todoKey, string ticketKey)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        async Task<EfHatchIssue> FindAsync(string key)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number), key);
            return await db.Issues.IgnoreQueryFilters().WithKey(projectKey, number).SingleAsync();
        }

        var todo = await FindAsync(todoKey);
        var ticket = await FindAsync(ticketKey);
        db.Dependencies.Add(new EfHatchIssueDependency { IssueId = todo.Id, DependsOnId = ticket.Id, CreatedBy = "test", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }
}
