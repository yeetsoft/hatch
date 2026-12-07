using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3081's acceptance, in a real browser: Mary has let an agent into the list and has given it a placed
/// todo and an unplaced one. Her list shows both in a fold, "With your agent", with how long the agent has
/// had them and the note that it drafts when she runs it, and in none of the rows, the inbox, the masthead's
/// count or the switcher's. Sam, on the same list, reads "Mary Peck’s agent has it" on the placed one and
/// has neither in his inbox. Mary takes the placed one back from the keyboard and it stands in the rank
/// where it stood; she takes the unplaced one back with no signal, it waits in the queue and lands, and is
/// in her inbox. The fold and its buttons are measured at 390px wide in light and in dark, on
/// <see cref="DeviceProfile.IPhone14ProChromium"/> as <see cref="PeckSortTests"/> explains. Mary and Sam
/// are two people on a walled host, as <see cref="PeckHandOffTests"/> has them.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckAgentTodosTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string OtherName = "Sam";

    private const string AgentName = "mary-agent";

    private const string ListKey = Peck.ListKey;

    /// <summary>The first three are placed, in this order, the line under the last; the fourth is in the inbox.</summary>
    private static readonly string[] Titles = ["Buy seed", "Mend the fence", "Return the ladder", "Sweep the yard"];

    private static readonly string MaryName = $".peck-name:text-is(\"{PersonName}\")";

    private static readonly string SamName = $".peck-name:text-is(\"{OtherName}\")";

    private const string AgentFold = ".peck-fold-button:has(.peck-fold-label:text-is(\"With your agent\"))";

    /// <summary>
    /// Runs in the page: the list, four todos - three placed in order with the line under the last, one
    /// left in the inbox - and Sam on it; then Mary's agent let in, and the first and last todo given to it.
    /// Answers the status of each call and the four keys.
    /// </summary>
    private const string SeedScript = """
        async ([key, titles, samId, agentKeyId]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          statuses.push((await call('PUT', `/api/lists/${key}/members/${samId}`, { role: 'member' })).status);
          const keys = [];
          for (const title of titles) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
          }
          for (const placed of keys.slice(0, 3)) statuses.push((await call('PUT', `/api/todos/${placed}/place`)).status);
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[2] })).status);
          statuses.push((await call('PUT', `/api/lists/${key}/agent`, { apiKeyId: agentKeyId })).status);
          for (const given of [keys[0], keys[3]]) statuses.push((await call('PUT', `/api/issues/${given}/assignee`, { kind: 'key', id: agentKeyId })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: what the list draws - its rows, its folds, the agent's rows, the counts - for the reader.</summary>
    private const string ReadListScript = """
        () => {
          const text = (el) => (el ? el.textContent.replace(/\s+/g, ' ').trim() : null);
          const note = document.querySelector('.peck-fold-note');
          return {
            rows: [...document.querySelectorAll('li.peck-row[data-todo]')].map((li) => ({
              title: text(li.querySelector('.peck-row-title')),
              hasIt: text(li.querySelector('.peck-row-has-it')),
              section: text(li.closest('.peck-list-section')?.querySelector('.peck-list-section-head span')),
            })),
            folds: [...document.querySelectorAll('.peck-fold')].map((fold) => ({
              label: text(fold.querySelector('.peck-fold-label')),
              count: text(fold.querySelector('.peck-fold-button .peck-count')),
              open: fold.querySelector('.peck-fold-button')?.getAttribute('aria-expanded') === 'true',
            })),
            agent: [...document.querySelectorAll('li[data-agent]')].map((li) => ({
              key: li.dataset.agent,
              title: text(li.querySelector('.peck-row-title')),
              asker: text(li.querySelector('.peck-row-asker')),
              age: text(li.querySelector('.peck-row-age')),
              takeBack: li.querySelector('.peck-row-take-back')?.getAttribute('aria-label') ?? null,
            })),
            note: note ? { text: text(note), visible: note.offsetParent !== null, beforeRows: !!(note.compareDocumentPosition(document.querySelector('li[data-agent]')) & Node.DOCUMENT_POSITION_FOLLOWING) } : null,
            count: text(document.querySelector('.peck-list-count')),
            inbox: text(document.querySelector('.peck-inbox-banner-count')),
          };
        }
        """;

    /// <summary>Runs in the page: how wide the page is, and how tall the fold's button and each row's button are.</summary>
    private const string MeasureScript = """
        () => {
          const heights = (selector) => [...document.querySelectorAll(selector)].map((el) => el.getBoundingClientRect().height);
          return {
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
            fold: heights('.peck-fold-button'),
            takeBack: heights('.peck-row-take-back'),
            takeBackWidth: [...document.querySelectorAll('.peck-row-take-back')].map((el) => el.getBoundingClientRect().right),
          };
        }
        """;

    /// <summary>Runs in the page: what each list's row in the switcher says it has to go.</summary>
    private const string ReadSwitcherScript = """
        () => [...document.querySelectorAll('.peck-switcher-row-count')].map((el) => el.textContent.trim())
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ShowsWhatYourAgentHas_OutOfTheRowsInboxAndCounts_AndAnotherMemberReadsItAsYours()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckAgentTodos");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var (_, sam, baseUrl, keys) = await StartAsync(harness, deadline);
            var page = harness.Page!;

            // 1. The fold: shut, it shows its count and nothing of its rows; the rows hold the two that are Mary's.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            var shut = await WaitForListAsync(harness, deadline, "waiting for the agent's fold", read => read.GetProperty("folds").GetArrayLength() > 0);
            output.WriteLine($"shut: {shut}");
            var fold = shut.GetProperty("folds").EnumerateArray().Single();
            Assert.Equal("With your agent", fold.GetProperty("label").GetString());
            Assert.Equal("2", fold.GetProperty("count").GetString());
            Assert.False(fold.GetProperty("open").GetBoolean(), "the fold began open");

            // Out of the rows, the inbox and the masthead's count: three were placed, one is the agent's.
            Assert.Equal([Titles[1], Titles[2]], shut.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("title").GetString()));
            Assert.Equal("2 to go · 0 done today", shut.GetProperty("count").GetString());
            Assert.Equal(JsonValueKind.Null, shut.GetProperty("inbox").ValueKind);
            Assert.Equal(0, await page.Locator(".peck-inbox-banner").CountAsync());

            // And out of the switcher's count.
            await harness.ClickAsync(deadline, ".peck-list-switcher");
            await harness.WaitForVisibleAsync(deadline, ".peck-switcher-row-count");
            var switcher = await harness.EvaluateAsync<JsonElement>(deadline, "reading the switcher", ReadSwitcherScript);
            Assert.Equal(["2 to go"], switcher.EnumerateArray().Select(row => row.GetString()));
            await harness.PressKeyAsync(deadline, "Escape");

            // 2. Open: the note, said once above the rows; each row with its title, who asked (nobody), its age, and its button.
            await harness.ClickAsync(deadline, AgentFold);
            var open = await WaitForListAsync(harness, deadline, "waiting for the fold to open", read => read.GetProperty("folds").EnumerateArray().Single().GetProperty("open").GetBoolean());
            output.WriteLine($"open: {open}");
            var note = open.GetProperty("note");
            Assert.Equal("Your agent drafts when you run it.", note.GetProperty("text").GetString());
            Assert.True(note.GetProperty("visible").GetBoolean());
            Assert.True(note.GetProperty("beforeRows").GetBoolean(), "the note is not above the rows");
            Assert.Equal(1, await page.Locator(".peck-fold-note").CountAsync());

            var agent = open.GetProperty("agent").EnumerateArray().ToArray();
            Assert.Equal([keys[0], keys[3]], agent.Select(row => row.GetProperty("key").GetString()));
            Assert.Equal([Titles[0], Titles[3]], agent.Select(row => row.GetProperty("title").GetString()));
            Assert.All(agent, row => Assert.Matches(@"^(now|\d+m)$", row.GetProperty("age").GetString()!));
            Assert.Equal([$"Take back {Titles[0]} from your agent", $"Take back {Titles[3]} from your agent"], agent.Select(row => row.GetProperty("takeBack").GetString()));

            // A screen reader finds each button by that name.
            foreach (var title in new[] { Titles[0], Titles[3] })
                Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = $"Take back {title} from your agent" }).CountAsync());
            Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = "With your agent 2" }).CountAsync());

            // 3. At 390px wide, in light and in dark: nothing scrolls sideways, and every button is a thumb tall.
            var phone = page.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-fold-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-fold-dark")}");
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // 4. The todo's page says whose it is, and offers Take it back beside it.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-who-take-back");
            var who = Collapse(await deadline.BoundAsync("reading who does it", () => page.Locator(".peck-todo-field", new() { HasTextString = "Who does it" }).First.InnerTextAsync()));
            Assert.Contains("Your agent", who);
            Assert.Contains("Take it back", who);
            var whoHeight = await harness.EvaluateAsync<double>(
                deadline,
                "measuring Take it back on the todo's page",
                "() => { const el = document.querySelector('.peck-who-take-back'); el.scrollIntoView({ block: 'center' }); return el.getBoundingClientRect().height; }");
            Assert.True(whoHeight >= 44, $"Take it back on the todo's page is {whoHeight}px tall");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-todo-page")}");

            // 5. Sam, in a browser of his own: the placed one is in his rows as Mary's agent's, and neither is in his inbox.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, sam, "the other phone");
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, SamName);
            await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for Sam's phone to keep the list", list =>
                Peck.Titles(list, "open").Count() == Titles.Length);
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            var his = await WaitForListAsync(harness, deadline, "waiting for Sam's rows", read => read.GetProperty("rows").GetArrayLength() > 0);
            output.WriteLine($"sam: {his}");

            var held = his.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("title").GetString() == Titles[0]);
            Assert.Equal($"{PersonName}’s agent has it", held.GetProperty("hasIt").GetString());
            Assert.Equal(0, his.GetProperty("folds").GetArrayLength());
            Assert.Equal(JsonValueKind.Null, his.GetProperty("inbox").ValueKind);
            Assert.Equal(0, await harness.Page!.Locator(".peck-inbox-banner").CountAsync());
            Assert.DoesNotContain(Titles[3], his.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("title").GetString()));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-other-member")}");

            // The API says the same: no inbox for Sam, and the todo is still Mary's agent's.
            var samsList = await Peck.ReadListAsync(harness, deadline);
            var inbox = samsList.GetProperty("open").EnumerateArray().Where(todo => todo.GetProperty("inInbox").GetBoolean()).ToArray();
            Assert.Equal([Titles[3]], inbox.Select(todo => todo.GetProperty("title").GetString()));
            Assert.Equal(AgentName, AssigneeOf(inbox[0]));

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_TakesATodoBackFromTheAgent_ToItsPlaceInTheRank_AndWithNoSignalToTheInbox()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckAgentTakeBack");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var (_, _, _, keys) = await StartAsync(harness, deadline);
            var page = harness.Page!;

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await WaitForListAsync(harness, deadline, "waiting for the agent's fold", read => read.GetProperty("folds").GetArrayLength() > 0);
            await harness.ClickAsync(deadline, AgentFold);
            await WaitForListAsync(harness, deadline, "waiting for the fold to open", read => read.GetProperty("folds").EnumerateArray().Single().GetProperty("open").GetBoolean());

            // 1. The placed one, online, from the keyboard: Enter on the button, as a screen reader's user would.
            var placedButton = page.GetByRole(AriaRole.Button, new() { Name = $"Take back {Titles[0]} from your agent" });
            await deadline.BoundAsync("focusing Take it back", () => placedButton.FocusAsync());
            await harness.PressKeyAsync(deadline, "Enter");

            var back = await WaitForListAsync(harness, deadline, "waiting for the todo to come back to the rank", read =>
                read.GetProperty("rows").EnumerateArray().Any(row => row.GetProperty("title").GetString() == Titles[0]));
            output.WriteLine($"back: {back}");

            // It stands where it stood: first, before the line, and counted again.
            var rows = back.GetProperty("rows").EnumerateArray().ToArray();
            Assert.Equal([Titles[0], Titles[1], Titles[2]], rows.Select(row => row.GetProperty("title").GetString()));
            Assert.All(rows, row => Assert.Equal("Before the line", row.GetProperty("section").GetString()));
            Assert.All(rows, row => Assert.Equal(JsonValueKind.Null, row.GetProperty("hasIt").ValueKind));
            Assert.Equal("3 to go · 0 done today", back.GetProperty("count").GetString());
            Assert.Equal([Titles[3]], back.GetProperty("agent").EnumerateArray().Select(row => row.GetProperty("title").GetString()));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-taken-back-placed")}");

            // Hatch holds it as Mary's own, in the same place in the rank and out of the inbox.
            var seed = await WaitForHatchAsync(harness, deadline, keys[0], todo => AssigneeOf(todo) == PersonName);
            Assert.False(seed.GetProperty("inInbox").GetBoolean());
            var order = (await Peck.ReadListAsync(harness, deadline)).GetProperty("open").EnumerateArray().Where(todo => !todo.GetProperty("inInbox").GetBoolean());
            Assert.Equal([Titles[0], Titles[1], Titles[2]], order.Select(todo => todo.GetProperty("title").GetString()));

            // 2. The unplaced one, with no signal: it leaves the fold at once and waits in the queue.
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await harness.ClickAsync(deadline, $"li[data-agent=\"{keys[3]}\"] .peck-row-take-back");

            var offline = await WaitForListAsync(harness, deadline, "waiting for the fold to empty", read => read.GetProperty("folds").GetArrayLength() == 0);
            output.WriteLine($"offline: {offline}");
            Assert.Equal("1", offline.GetProperty("inbox").GetString());
            await deadline.BoundAsync("waiting for the strip to count the change", async () =>
            {
                while (true)
                {
                    if (await page.Locator(".peck-strip").CountAsync() > 0)
                    {
                        var text = Collapse(await page.Locator(".peck-strip").First.InnerTextAsync());
                        if (text.Contains("No signal") && Regex.IsMatch(text, @"\b1 saved\b")) return;
                    }

                    await Task.Delay(250);
                }
            });
            var queue = await page.EvaluateAsync<JsonElement>(Peck.ReadQueueScript);
            Assert.Equal(1, queue.GetProperty("changes").GetInt32());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-taken-back-offline")}");

            // The signal returns, the queue is sent, and Hatch holds it as Mary's own, still in the inbox.
            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            var sweep = await WaitForHatchAsync(harness, deadline, keys[3], todo => AssigneeOf(todo) == PersonName);
            Assert.True(sweep.GetProperty("inInbox").GetBoolean(), "the todo left the inbox when it was taken back");

            // And it is in her inbox, with the fold gone.
            var landed = await WaitForListAsync(harness, deadline, "waiting for the queue to land", read =>
                read.GetProperty("folds").GetArrayLength() == 0 && read.GetProperty("inbox").ValueKind == JsonValueKind.String);
            Assert.Equal("1", landed.GetProperty("inbox").GetString());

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
    /// Mary on a walled host with the list of four todos and Sam on it, her agent let in and holding the first and last,
    /// kept on her phone, with Peck open.
    /// </summary>
    private async Task<(EfPerson Mary, EfPerson Sam, string BaseUrl, string[] Keys)> StartAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(
            File.Exists(E2eHarness.PeckBundleIndex()),
            $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline, walled: true);

        var mary = await SignedOut.AddPersonAsync(harness, deadline, PersonName, PersonRole.User);
        var sam = await SignedOut.AddPersonAsync(harness, deadline, OtherName, PersonRole.User);

        // A key of Mary's own, as she would make on the board: the list lets it in as her agent.
        var agentKeyId = await deadline.BoundAsync("minting Mary's key", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var created = await auth.CreateApiKeyAsync(AgentName, mary.Id, CancellationToken.None);
            Assert.True(created is not null, $"key {AgentName} was not minted: the name is taken");
            return created!.Key.Id;
        });

        await harness.OpenAsync(deadline, baseUrl, "/auth/");
        await SignedOut.SignInAsync(harness, deadline, mary, "the phone");
        await harness.GoToAsync(deadline, "/peck/");
        await harness.WaitForVisibleAsync(deadline, Peck.Heading);
        await harness.WaitForVisibleAsync(deadline, MaryName);

        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", SeedScript, new object[] { ListKey, Titles, sam.Id.ToString(), agentKeyId.ToString() });
        output.WriteLine($"seeded: {seeded}");
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.InRange(status.GetInt32(), 200, 204));
        var keys = seeded.GetProperty("keys").EnumerateArray().Select(key => key.GetString()!).ToArray();

        await deadline.BoundAsync(
            "waiting for the worker",
            () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
        await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, MaryName);
        await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
            Peck.Titles(list, "open").Count() == Titles.Length);
        return (mary, sam, baseUrl, keys);
    }

    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string scheme)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the fold", MeasureScript);
        output.WriteLine($"{scheme}: {measured}");
        Assert.True(measured.GetProperty("page").GetInt32() <= measured.GetProperty("view").GetInt32(), $"the page scrolls sideways in {scheme}: {measured}");

        var fold = measured.GetProperty("fold").EnumerateArray().Select(height => height.GetDouble()).ToArray();
        Assert.Single(fold);
        Assert.True(fold.Min() >= 44, $"the fold's button is {fold.Min()}px tall in {scheme}");

        var takeBack = measured.GetProperty("takeBack").EnumerateArray().Select(height => height.GetDouble()).ToArray();
        Assert.Equal(2, takeBack.Length);
        Assert.True(takeBack.Min() >= 44, $"a Take it back button is {takeBack.Min()}px tall in {scheme}");
        Assert.All(measured.GetProperty("takeBackWidth").EnumerateArray(), right =>
            Assert.True(right.GetDouble() <= measured.GetProperty("view").GetInt32(), $"a Take it back button runs off the screen in {scheme}"));
    }

    private static string? AssigneeOf(JsonElement todo) =>
        todo.TryGetProperty("assignee", out var assignee) && assignee.ValueKind == JsonValueKind.Object ? assignee.GetProperty("name").GetString() : null;

    /// <summary>Reads what the list draws until <paramref name="wanted"/> accepts it. Polled from here, since a page function that returns a promise is not awaited by a wait for a function.</summary>
    private static Task<JsonElement> WaitForListAsync(E2eHarness harness, Deadline deadline, string phase, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync(phase, async () =>
        {
            while (true)
            {
                var read = await harness.Page!.EvaluateAsync<JsonElement>(ReadListScript);
                if (wanted(read)) return read.Clone();

                await Task.Delay(150);
            }
        });

    /// <summary>Reads Hatch's own answer for the list until the todo with this key is one <paramref name="wanted"/> accepts.</summary>
    private static Task<JsonElement> WaitForHatchAsync(E2eHarness harness, Deadline deadline, string key, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync($"waiting for Hatch to hold {key} as taken back", async () =>
        {
            while (true)
            {
                var list = await Peck.ReadListAsync(harness, deadline);
                foreach (var todo in list.GetProperty("open").EnumerateArray())
                    if (todo.GetProperty("key").GetString() == key && wanted(todo)) return todo.Clone();

                await Task.Delay(500);
            }
        });

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
