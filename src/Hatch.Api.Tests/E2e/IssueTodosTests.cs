using Hatch.Api.Ef;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3139's acceptance, in a real browser: the page of a ticket that has todos tied to it shows a "Todos"
/// section with a row for each, saying its list, its state and how it is tied, in words; a row opens the todo
/// in Peck; the section holds nothing to press. A second person, who is in none of those lists, opens the same
/// page and finds no section at all. Run at the desktop viewport and on the <c>iPhone 14 Pro</c>
/// profile in Chromium, where nothing may scroll sideways: WebKit will not keep the sign-in cookie, a <c>__Secure-</c> one on plain http,
/// which the other walled cases avoid the same way. The wall is up, so each person signs in.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class IssueTodosTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListName = "Village hall";

    private const string TodosSection = "details#todos";

    private const string Rows = "details#todos .hatch-progress-row";

    /// <summary>
    /// Runs in the page, as Mary: a project, a list, a ticket filed from one todo, another todo made from that
    /// ticket and a third that waits on it. Answers the ticket's key, the todos' keys and every status the calls gave.
    /// </summary>
    private const string SeedScript = """
        async ([listKey, listName]) => {
          const statuses = [];
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            statuses.push(response.status);
            return response.status < 300 && response.headers.get('content-type')?.includes('json') ? await response.json() : null;
          };

          await call('POST', '/api/projects', { key: 'GAT', name: 'Gate' });
          await call('POST', '/api/lists', { key: listKey, name: listName });
          const filedFrom = (await call('POST', `/api/lists/${listKey}/todos`, { title: 'Ask about the gate' })).key;

          // The queue's own change files a ticket from a todo; the ticket starts as a copy of the todo's title.
          const filed = await call('POST', '/api/todos/changes', {
            changes: [{ id: crypto.randomUUID(), kind: 'file', todo: filedFrom, project: 'GAT', type: 'task' }],
          });
          const ticket = filed.results[0].key;
          await call('PATCH', `/api/issues/${ticket}`, { title: 'Hang the new gate' });

          const madeFrom = (await call('POST', `/api/lists/${listKey}/todos`, { title: 'Buy hinges', filedFromKey: ticket })).key;
          const waiting = (await call('POST', `/api/lists/${listKey}/todos`, { title: 'Paint the gate' })).key;
          await call('PUT', `/api/todos/${waiting}/waits/${ticket}`, {});
          return { ticket, statuses, filedFrom, madeFrom, waiting };
        }
        """;

    /// <summary>Runs in the page: the section's rows as drawn, and every control inside it.</summary>
    private const string ReadSectionScript = """
        () => {
          const section = document.querySelector('details#todos');
          return {
            summary: section.querySelector('summary').textContent,
            controls: section.querySelectorAll('input, button, select, textarea, form').length,
            rows: [...section.querySelectorAll('.hatch-progress-row')].map((row) => ({
              key: row.querySelector('a')?.textContent ?? null,
              href: row.querySelector('a')?.getAttribute('href') ?? null,
              text: row.textContent,
            })),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task IssuePage_ShowsItsTodosToAMemberAndNothingToAnyoneElse_AtTheDesktopProfile() =>
        RunAsync("IssueTodosDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task IssuePage_ShowsItsTodosToAMemberAndNothingToAnyoneElse_AtThePhoneProfile() =>
        RunAsync("IssueTodosPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            foreach (var index in new[] { E2eHarness.BundleIndex(), E2eHarness.PeckBundleIndex() })
            {
                Assert.True(File.Exists(index), $"{index} is missing: build the SPAs first (`make test-e2e`).");
            }

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            // Mary may make a project; Sam is an ordinary person who is in none of her lists. Both exist before anyone signs in.
            var mary = await SignedOut.AddPersonAsync(harness, deadline, "Mary Maple", PersonRole.Admin);
            var sam = await SignedOut.AddPersonAsync(harness, deadline, "Sam Spruce", PersonRole.User);
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, mary, "the desktop");

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "seeding the todos", SeedScript, new object[] { "HALL", ListName });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var ticket = seeded.GetProperty("ticket").GetString()!;
            var filedFrom = seeded.GetProperty("filedFrom").GetString()!;
            var madeFrom = seeded.GetProperty("madeFrom").GetString()!;
            var waiting = seeded.GetProperty("waiting").GetString()!;

            // Mary reads the ticket: a counted section, three rows, each in words.
            await harness.GoToAsync(deadline, $"/issues/{ticket}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await harness.WaitForVisibleAsync(deadline, TodosSection);

            var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the section", ReadSectionScript);
            output.WriteLine($"section: {read}");
            Assert.Equal("Todos (3)", read.GetProperty("summary").GetString());
            Assert.Equal(0, read.GetProperty("controls").GetInt32());

            var rows = read.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!);
            Assert.Equal(new[] { filedFrom, madeFrom, waiting }.Order(), rows.Keys.Order());

            AssertRow(rows[madeFrom], madeFrom, "Buy hinges", "open", "Pulled in from this ticket");
            AssertRow(rows[filedFrom], filedFrom, "Ask about the gate", "open", "This ticket was filed from it");
            AssertRow(rows[waiting], waiting, "Paint the gate", "open", "Waits on this ticket");

            await AssertFitsAsync(harness, deadline, $"Mary's page at the {profileName} profile");
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the section into view", TodosSection, "el => { el.scrollIntoView(); return true; }");
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"issue-todos-member-{profileName}")}");

            // A row opens its todo in Peck.
            await deadline.BoundAsync("following the waiting todo", () => harness.Page!.Locator($"{Rows} a:text-is(\"{waiting}\")").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");
            await deadline.BoundAsync("waiting for Peck's address", () => harness.Page!.WaitForURLAsync($"**/peck/lists/HALL/todos/{waiting}"));

            // Sam signs in on the same browser and opens the same page: it is drawn, with no section.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, sam, "the same browser");
            await harness.GoToAsync(deadline, $"/issues/{ticket}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await harness.WaitForVisibleAsync(deadline, "details.hatch-issue-section");

            Assert.Equal(0, await deadline.BoundAsync("counting todo sections", () => harness.Page!.Locator(TodosSection).CountAsync()));
            var body = await deadline.BoundAsync("reading the page", () => harness.Page!.Locator(".hatch-issue-page").InnerTextAsync());
            foreach (var secret in new[] { ListName, "Buy hinges", "Paint the gate", "Ask about the gate", filedFrom, madeFrom, waiting })
                Assert.DoesNotContain(secret, body);
            await AssertFitsAsync(harness, deadline, $"Sam's page at the {profileName} profile");
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"issue-todos-outsider-{profileName}")}");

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

    private static void AssertRow(JsonElement row, string key, string title, string state, string words)
    {
        var text = row.GetProperty("text").GetString()!;
        Assert.Equal($"/peck/lists/HALL/todos/{key}", row.GetProperty("href").GetString());
        Assert.Contains(title, text);
        Assert.Contains(ListName, text);
        Assert.Contains(state, text);
        Assert.Contains(words, text);
    }

    /// <summary>Nothing on the page is wider than the viewport.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {when}", """
            () => ({ scroll: document.scrollingElement.scrollWidth, client: document.scrollingElement.clientWidth })
            """);
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways at {when}: {read}");
    }
}
