using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3083's acceptance, in a real browser: Mary reads her agent's draft, presses "I sent it", and the card says sent with the
/// day and loses the button while Copy stays. Undo takes it back and nothing is sent; pressed again and left alone for the five
/// seconds, Hatch says who and when on the comment and the trail, and the todo is still open. The same with no signal, where
/// the mark waits on the phone until the signal is back. Measured at 390px wide in light and in dark.
/// On <see cref="DeviceProfile.IPhone14ProChromium"/> as <see cref="PeckSortTests"/> explains.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckDraftSentTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 170;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string AgentName = "mary-agent";

    private const string ListKey = Peck.ListKey;

    /// <summary>The first is left alone; the second and third are given to the agent, which drafts on each.</summary>
    private static readonly string[] Titles = ["Buy seed", "Tell Dana the fence is mended", "Tell Joe the gate is shut"];

    private const string NotSent = "Draft from your agent · not sent";

    private const string Draft = "Hi Dana,\n\nThe **fence** is mended, and the gate has a new latch.";

    private static readonly string MaryName = $".peck-name:text-is(\"{PersonName}\")";

    private static readonly Regex SentLabel = new(@"^Draft from your agent · sent \d{1,2} \w+ \d{4}$");

    /// <summary>Runs in the page: the list, the three todos, Mary's agent let in, and the last two given to it.</summary>
    private const string SeedScript = """
        async ([key, titles, agentKeyId]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const title of titles) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/agent`, { apiKeyId: agentKeyId })).status);
          for (const todo of keys.slice(1)) statuses.push((await call('PUT', `/api/issues/${todo}/assignee`, { kind: 'key', id: agentKeyId })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: what Hatch says of a todo's draft and of the todo itself.</summary>
    private const string HatchSaysScript = """
        async (key) => {
          const comments = await (await fetch(`/api/issues/${key}/comments`)).json();
          const todo = await (await fetch(`/api/issues/${key}`)).json();
          const draft = comments.find((c) => c.kind === 'draft');
          return { sentAt: draft?.sentAt ?? null, sentBy: draft?.sentBy ?? null, state: todo.state };
        }
        """;

    /// <summary>Runs in the page: how wide the page is, and how the card and its two buttons are drawn.</summary>
    private const string MeasureScript = """
        () => {
          const card = document.querySelector('.peck-draft');
          const box = card.getBoundingClientRect();
          const heights = [...card.querySelectorAll('button')].map((b) => ({ name: b.textContent, height: b.getBoundingClientRect().height, right: b.getBoundingClientRect().right }));
          return { page: document.documentElement.scrollWidth, view: window.innerWidth, right: box.right, heights };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_MarksADraftSent_WithUndo_AndLeavesTheTodoOpen_WithAndWithoutSignal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckDraftSent");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var keys = await StartAsync(harness, deadline);
            var page = harness.Page!;
            var online = keys[1];
            var offline = keys[2];
            await harness.SetViewportAsync(deadline, 390, 844);

            // 1. Not sent: the card says so, and has Copy and "I sent it", each a thumb tall and named for a screen reader.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{online}");
            await harness.WaitForVisibleAsync(deadline, ".peck-draft");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-label", NotSent);
            Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = "Copy draft" }).CountAsync());
            Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = "I sent it (this draft)" }).CountAsync());
            await AssertCardFitsAsync(harness, deadline, "page light", expectedButtons: 2);
            await ScrollToAsync(harness, deadline, ".peck-draft");
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-draft-sent-before-light")}");
            await EmulateAsync(harness, deadline, ColorScheme.Dark);
            await AssertCardFitsAsync(harness, deadline, "page dark", expectedButtons: 2);
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-draft-sent-before-dark")}");
            await EmulateAsync(harness, deadline, ColorScheme.Light);

            // 2. Pressed by keyboard: sent with the day at once, the button gone, Copy still there, Undo offered.
            await page.Locator(".peck-draft-sent").FocusAsync();
            await deadline.BoundAsync("pressing Enter on I sent it", () => page.Keyboard.PressAsync("Enter"));
            await WaitForLabelAsync(harness, deadline, SentLabel);
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "I sent it" }).CountAsync());
            Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = "Copy draft" }).CountAsync());
            Assert.Equal("peck-draft-copy", await page.EvaluateAsync<string>("() => document.activeElement.className"));
            await WaitForTextContentAsync(harness, deadline, ".peck-undo-text", $"Sent: {Titles[1]}");
            await AssertCardFitsAsync(harness, deadline, "sent light", expectedButtons: 1);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-sent-held-light")}");
            await EmulateAsync(harness, deadline, ColorScheme.Dark);
            await AssertCardFitsAsync(harness, deadline, "sent dark", expectedButtons: 1);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-sent-held-dark")}");
            await EmulateAsync(harness, deadline, ColorScheme.Light);

            // 3. Undo: back to not sent, the button back, and when the five seconds would have gone nothing was sent.
            await harness.ClickAsync(deadline, ".peck-undo-button");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-label", NotSent);
            Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = "I sent it" }).CountAsync());
            await deadline.BoundAsync("the five seconds going by", () => Task.Delay(TimeSpan.FromSeconds(6)));
            var undone = await HatchSaysAsync(harness, deadline, online);
            Assert.Equal(JsonValueKind.Null, undone.GetProperty("sentAt").ValueKind);
            Assert.Equal("open", undone.GetProperty("state").GetString());
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-label", NotSent);

            // 4. Pressed again and left alone: Hatch says who and when, the label says sent, the todo stays open.
            await harness.ClickAsync(deadline, ".peck-draft-sent");
            await WaitForLabelAsync(harness, deadline, SentLabel);
            await deadline.BoundAsync("the five seconds going by", () => Task.Delay(TimeSpan.FromSeconds(6)));
            var sent = await WaitForHatchAsync(harness, deadline, online, says => says.GetProperty("sentAt").ValueKind != JsonValueKind.Null);
            Assert.Equal(PersonName, sent.GetProperty("sentBy").GetString());
            Assert.Equal("open", sent.GetProperty("state").GetString());
            await WaitForLabelAsync(harness, deadline, SentLabel);
            Assert.Equal(0, await page.Locator(".peck-draft-sent").CountAsync());
            Assert.Equal(0, await page.Locator(".peck-tick[aria-checked=\"true\"]").CountAsync());

            // The trail says who said it, and Copy still copies on a card that is sent.
            await harness.ClickAsync(deadline, ".peck-todo-trail summary");
            await deadline.BoundAsync(
                "waiting for the trail line",
                () => page.Locator(".peck-todo-trail-list li", new() { HasTextString = $"{PersonName} said the draft was sent" }).WaitForAsync());
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-draft-sent-after")}");

            // 5. With no signal: the card is read from the phone, "I sent it" says sent at once, and the mark waits there.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{offline}");
            await harness.WaitForVisibleAsync(deadline, ".peck-draft");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-label", NotSent);
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-draft");
            await harness.WaitForVisibleAsync(deadline, ".peck-strip");
            await harness.ClickAsync(deadline, ".peck-draft-sent");
            await WaitForLabelAsync(harness, deadline, SentLabel);
            await deadline.BoundAsync("the five seconds going by", () => Task.Delay(TimeSpan.FromSeconds(6)));
            await WaitForLabelAsync(harness, deadline, SentLabel);
            Assert.Equal(0, await page.Locator(".peck-draft-sent").CountAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-sent-no-signal")}");

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            var arrived = await WaitForHatchAsync(harness, deadline, offline, says => says.GetProperty("sentAt").ValueKind != JsonValueKind.Null);
            Assert.Equal(PersonName, arrived.GetProperty("sentBy").GetString());
            Assert.Equal("open", arrived.GetProperty("state").GetString());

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

    /// <summary>Mary on a walled host with three todos, two given to her agent and drafted on with its own key, kept on her phone.</summary>
    private async Task<string[]> StartAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(
            File.Exists(E2eHarness.PeckBundleIndex()),
            $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline, walled: true);

        var mary = await SignedOut.AddPersonAsync(harness, deadline, PersonName, PersonRole.User);

        var agent = await deadline.BoundAsync("minting Mary's key", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var created = await auth.CreateApiKeyAsync(AgentName, mary.Id, CancellationToken.None);
            Assert.True(created is not null, $"key {AgentName} was not minted: the name is taken");
            return created!;
        });

        await harness.OpenAsync(deadline, baseUrl, "/auth/");
        await SignedOut.SignInAsync(harness, deadline, mary, "the phone");
        await harness.GoToAsync(deadline, "/peck/");
        await harness.WaitForVisibleAsync(deadline, Peck.Heading);
        await harness.WaitForVisibleAsync(deadline, MaryName);

        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", SeedScript, new object[] { ListKey, Titles, agent.Key.Id.ToString() });
        output.WriteLine($"seeded: {seeded}");
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.InRange(status.GetInt32(), 200, 204));
        var keys = seeded.GetProperty("keys").EnumerateArray().Select(key => key.GetString()!).ToArray();

        await deadline.BoundAsync("the agent drafting", async () =>
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", agent.Secret);
            foreach (var todo in keys.Skip(1))
            {
                using var posted = await client.PostAsJsonAsync($"/api/issues/{todo}/comments", new { body = Draft, kind = "draft" });
                Assert.True(posted.IsSuccessStatusCode, $"the draft was refused: {(int)posted.StatusCode} {await posted.Content.ReadAsStringAsync()}");
            }
        });

        await deadline.BoundAsync(
            "waiting for the worker",
            () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
        await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, MaryName);
        await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
            Peck.Titles(list, "open").Count() == Titles.Length);
        return keys;
    }

    private Task<JsonElement> HatchSaysAsync(E2eHarness harness, Deadline deadline, string todo) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading what Hatch says", HatchSaysScript, todo);

    private async Task<JsonElement> WaitForHatchAsync(E2eHarness harness, Deadline deadline, string todo, Func<JsonElement, bool> wanted)
    {
        return await deadline.BoundAsync("waiting for Hatch to say it", async () =>
        {
            while (true)
            {
                var says = await harness.Page!.EvaluateAsync<JsonElement>(HatchSaysScript, todo);
                if (wanted(says)) return says;
                await Task.Delay(250);
            }
        });
    }

    private async Task AssertCardFitsAsync(E2eHarness harness, Deadline deadline, string scheme, int expectedButtons)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring", MeasureScript);
        output.WriteLine($"{scheme}: {measured}");
        Assert.True(measured.GetProperty("page").GetInt32() <= measured.GetProperty("view").GetInt32(), $"the page scrolls sideways in {scheme}: {measured}");
        Assert.True(measured.GetProperty("right").GetDouble() <= measured.GetProperty("view").GetInt32(), $"the card runs off the screen in {scheme}: {measured}");
        var buttons = measured.GetProperty("heights").EnumerateArray().ToList();
        Assert.Equal(expectedButtons, buttons.Count);
        foreach (var button in buttons)
        {
            Assert.True(button.GetProperty("height").GetDouble() >= 44, $"{button.GetProperty("name").GetString()} is short in {scheme}: {measured}");
            Assert.True(button.GetProperty("right").GetDouble() <= measured.GetProperty("view").GetInt32(), $"{button.GetProperty("name").GetString()} runs off the screen in {scheme}: {measured}");
        }
    }

    private static Task ScrollToAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"scrolling to {selector}", () => harness.Page!.EvaluateAsync("(selector) => document.querySelector(selector).scrollIntoView({ block: 'center' })", selector));

    private static Task EmulateAsync(E2eHarness harness, Deadline deadline, ColorScheme scheme) =>
        deadline.BoundAsync($"emulating {scheme}", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));

    /// <summary>Waits for the card's label to read as <paramref name="wanted"/>, reading the words as written, which a style may draw in capitals.</summary>
    private static Task WaitForLabelAsync(E2eHarness harness, Deadline deadline, Regex wanted) =>
        deadline.BoundAsync($"waiting for the label to match {wanted}", async () =>
        {
            var locator = harness.Page!.Locator(".peck-draft-label");
            while (true)
            {
                if (await locator.CountAsync() > 0 && wanted.IsMatch(Collapse(await locator.First.TextContentAsync() ?? ""))) return;
                await Task.Delay(100);
            }
        });

    private static Task WaitForTextContentAsync(E2eHarness harness, Deadline deadline, string selector, string wanted) =>
        deadline.BoundAsync($"waiting for {selector} to hold \"{wanted}\"", async () =>
        {
            var locator = harness.Page!.Locator(selector);
            while (true)
            {
                if (await locator.CountAsync() > 0 && Collapse(await locator.First.TextContentAsync() ?? "") == wanted) return;
                await Task.Delay(100);
            }
        });

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
