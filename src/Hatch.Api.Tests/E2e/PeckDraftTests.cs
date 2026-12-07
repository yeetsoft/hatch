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
/// HA-3082's acceptance, in a real browser: Mary gives a todo to her agent, the agent drafts on it with its own key,
/// and the todo is back at the front of her inbox. Sort says it is a draft and shows its first lines; the todo's page
/// and Focus draw the card, whose Copy puts the draft on the clipboard as written, or selects it where the browser
/// refuses. The card is measured at 390px wide in light and in dark (and in Focus's own looks), and read and copied
/// again with no signal. The clipboard is stood in for, since a headless browser has none to read back.
/// On <see cref="DeviceProfile.IPhone14ProChromium"/> as <see cref="PeckSortTests"/> explains.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckDraftTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string AgentName = "mary-agent";

    private const string ListKey = Peck.ListKey;

    /// <summary>The first is the older ask, left in the inbox; the second is the one the agent drafts on.</summary>
    private static readonly string[] Titles = ["Buy seed", "Tell Dana the fence is mended"];

    private const string Label = "Draft from your agent · not sent";

    private const string ByHandWords = "Couldn’t copy. The text is selected, so copy it by hand.";

    private static readonly string MaryName = $".peck-name:text-is(\"{PersonName}\")";

    /// <summary>
    /// Markdown, a long unbroken line, a code block and a table with long cells, so there is something to wrap; and
    /// markup that must never run. Joined with `\n`, whatever this file's line endings are.
    /// </summary>
    private static readonly string Draft = string.Join(
        "\n",
        "Hi Dana,",
        "",
        "The **fence** is mended, and the gate has a new latch.",
        "",
        "https://example.com/" + new string('a', 160),
        "",
        "```",
        "latch=" + new string('b', 160),
        "```",
        "",
        "| Part | Where |",
        "| --- | --- |",
        $"| {new string('c', 60)} | {new string('d', 60)} |",
        "",
        "<img src=\"/nowhere.png\" alt=\"\" onerror=\"window.__ran = true\">",
        "<script>window.__ran = true</script>");

    /// <summary>Stands in for the clipboard in every page: keeps the last text written, or refuses while <c>window.__refuse</c> is set.</summary>
    private const string ClipboardStub = """
        Object.defineProperty(navigator, 'clipboard', {
          configurable: true,
          value: {
            writeText: async (text) => {
              if (window.__refuse) throw new DOMException('refused', 'NotAllowedError');
              window.__copied = text;
            },
          },
        });
        """;

    /// <summary>Runs in the page: the list, the two todos left in the inbox, Mary's agent let in, and the second todo given to it.</summary>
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
          statuses.push((await call('PUT', `/api/issues/${keys[1]}/assignee`, { kind: 'key', id: agentKeyId })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>
    /// Runs in the page: how wide the page is, anything of the card that is wider than its own box, and how the card,
    /// its label and its button are drawn.
    /// </summary>
    private const string MeasureScript = """
        () => {
          const card = document.querySelector('.peck-draft');
          const label = card.querySelector('.peck-draft-label');
          const button = card.querySelector('.peck-draft-copy');
          const box = card.getBoundingClientRect();
          const wide = [card, ...card.querySelectorAll('.peck-draft-text, .peck-draft-text *')]
            .filter((el) => el.getBoundingClientRect().right > box.right + 0.5 || (el.clientWidth > 0 && el.scrollWidth > el.clientWidth + 1))
            .map((el) => el.tagName);
          const root = getComputedStyle(card);
          return {
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
            wide,
            right: box.right,
            buttonHeight: button.getBoundingClientRect().height,
            labelTransform: getComputedStyle(label).textTransform,
            labelFont: getComputedStyle(label).fontFamily,
            border: root.borderTopColor,
            borderWidth: root.borderTopWidth,
            background: root.backgroundColor,
            ink: root.color,
            mark: !!label.querySelector('svg'),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ShowsAnAgentsDraft_InSortOnThePageAndInFocus_AndCopiesItWithAndWithoutSignal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckDraft");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var keys = await StartAsync(harness, deadline);
            var page = harness.Page!;
            var drafted = keys[1];
            await harness.SetViewportAsync(deadline, 390, 844);

            // 1. The inbox counts it with the ask, and Sort puts it first, saying what it is.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await WaitForTextAsync(harness, deadline, ".peck-inbox-banner-count", "2");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-inbox-banner")}");

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/sort");
            await WaitForTextAsync(harness, deadline, ".peck-sort-title", Titles[1]);
            await deadline.BoundAsync("waiting for the draft's line", () => page.Locator(".peck-sort-given", new() { HasTextRegex = new Regex(@"^Draft from your agent, \d{1,2} \w+ \d{4}$") }).WaitForAsync());
            var note = page.Locator(".peck-sort-note--draft");
            Assert.StartsWith("Hi Dana,", await note.InnerTextAsync());
            var lines = await note.EvaluateAsync<JsonElement>("(el) => ({ shown: el.clientHeight, line: parseFloat(getComputedStyle(el).lineHeight) || 24, wide: el.scrollWidth - el.clientWidth })");
            output.WriteLine($"sort note: {lines}");
            Assert.True(lines.GetProperty("shown").GetDouble() <= lines.GetProperty("line").GetDouble() * 3.5, $"more than three lines of the draft show: {lines}");
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), "Sort scrolls sideways");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-sort-light")}");
            await EmulateAsync(harness, deadline, ColorScheme.Dark);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-sort-dark")}");
            await EmulateAsync(harness, deadline, ColorScheme.Light);

            // 2. The todo's page: the card, its label, the text drawn and nothing of it run.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{drafted}");
            await harness.WaitForVisibleAsync(deadline, ".peck-draft");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-label", Label);
            Assert.Equal("fence", await page.Locator(".peck-draft-text strong").InnerTextAsync());
            Assert.Equal(0, await page.Locator(".peck-draft script, .peck-draft [onerror]").CountAsync());
            // Copy, and "I sent it" (HA-3083): the second is the one that goes once the draft is marked.
            Assert.Equal(2, await page.Locator(".peck-draft button").CountAsync());
            Assert.Equal(0, await page.Locator(".peck-draft a[href^=\"mailto:\"]").CountAsync());
            Assert.Equal(1, await page.GetByRole(AriaRole.Button, new() { Name = "Copy draft" }).CountAsync());
            await AssertCardFitsAsync(harness, deadline, "page light");
            await ScrollToAsync(harness, deadline, ".peck-draft");
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-draft-page-light")}");
            await EmulateAsync(harness, deadline, ColorScheme.Dark);
            await AssertCardFitsAsync(harness, deadline, "page dark");
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-draft-page-dark")}");
            await EmulateAsync(harness, deadline, ColorScheme.Light);
            Assert.True(await page.EvaluateAsync<bool>("() => window.__ran === undefined"), "the draft's markup ran");

            // 3. Copy by keyboard: the words as written, said so for a moment.
            await page.Locator(".peck-draft-copy").FocusAsync();
            await deadline.BoundAsync("pressing Enter on Copy", () => page.Keyboard.PressAsync("Enter"));
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-copy", "Copied");
            Assert.Equal("Copied", await page.Locator(".peck-draft [role=status]").TextContentAsync());
            Assert.Equal(Draft, await page.EvaluateAsync<string>("() => window.__copied"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-page-copied")}");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-copy", "Copy draft");

            // 4. Refused: the text is selected, and stays selected, and the card says to copy it by hand.
            await page.EvaluateAsync("() => { window.__refuse = true; }");
            await harness.ClickAsync(deadline, ".peck-draft-copy");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-by-hand", ByHandWords);
            await Task.Delay(1000);
            var selected = await page.EvaluateAsync<string>("() => String(getSelection())");
            Assert.Contains("Hi Dana,", selected);
            Assert.Contains("a new latch", selected);
            Assert.DoesNotContain("not sent", selected, StringComparison.OrdinalIgnoreCase);
            await ScrollToAsync(harness, deadline, ".peck-draft-by-hand");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-page-by-hand")}");

            // The trail says the agent wrote it.
            await harness.ClickAsync(deadline, ".peck-todo-trail summary");
            Assert.Equal(1, await page.Locator(".peck-todo-trail-list li", new() { HasTextString = $"{AgentName} wrote a draft" }).CountAsync());

            // 5. Focus draws the same card in Progress, in the device's look and in each of its own.
            foreach (var look in new[] { "night", "day", "orange" })
            {
                await deadline.BoundAsync($"choosing {look}", () => page.EvaluateAsync("(look) => localStorage.setItem('peck.focus.look', look)", look));
                await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{drafted}");
                await harness.WaitForVisibleAsync(deadline, ".peck-focus-note--draft .peck-draft");
                await WaitForTextContentAsync(harness, deadline, ".peck-draft-label", Label);
                var measured = await AssertCardFitsAsync(harness, deadline, $"focus {look}");
                if (look == "orange") Assert.Equal(measured.GetProperty("ink").GetString(), measured.GetProperty("border").GetString());
                await ScrollToAsync(harness, deadline, ".peck-draft-copy");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-draft-focus-{look}")}");
            }

            await harness.ClickAsync(deadline, ".peck-draft-copy");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-copy", "Copied");
            Assert.Equal(Draft, await page.EvaluateAsync<string>("() => window.__copied"));

            // 6. With no signal: the page is read again from the phone, and Copy still copies.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{drafted}");
            await harness.WaitForVisibleAsync(deadline, ".peck-draft");
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-draft");
            await harness.WaitForVisibleAsync(deadline, ".peck-strip");
            Assert.True(await page.EvaluateAsync<bool>("() => window.__copied === undefined"), "the reload kept what was copied before it");
            await harness.ClickAsync(deadline, ".peck-draft-copy");
            await WaitForTextContentAsync(harness, deadline, ".peck-draft-copy", "Copied");
            Assert.Equal(Draft, await page.EvaluateAsync<string>("() => window.__copied"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-draft-page-no-signal")}");
            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));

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

    /// <summary>Mary on a walled host with two todos, one given to her agent and drafted on with the agent's own key, kept on her phone.</summary>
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

        await harness.OpenAsync(deadline, baseUrl, "/auth/", beforeNavigate: context => context.AddInitScriptAsync(ClipboardStub));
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
            using var posted = await client.PostAsJsonAsync($"/api/issues/{keys[1]}/comments", new { body = Draft, kind = "draft" });
            Assert.True(posted.IsSuccessStatusCode, $"the draft was refused: {(int)posted.StatusCode} {await posted.Content.ReadAsStringAsync()}");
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

    private async Task<JsonElement> AssertCardFitsAsync(E2eHarness harness, Deadline deadline, string scheme)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring", MeasureScript);
        output.WriteLine($"{scheme}: {measured}");
        Assert.True(measured.GetProperty("page").GetInt32() <= measured.GetProperty("view").GetInt32(), $"the page scrolls sideways in {scheme}: {measured}");
        Assert.True(measured.GetProperty("right").GetDouble() <= measured.GetProperty("view").GetInt32(), $"the card runs off the screen in {scheme}: {measured}");
        Assert.True(measured.GetProperty("wide").GetArrayLength() == 0, $"something in the card does not wrap in {scheme}: {measured}");
        Assert.True(measured.GetProperty("buttonHeight").GetDouble() >= 44, $"Copy is short in {scheme}: {measured}");
        Assert.Equal("uppercase", measured.GetProperty("labelTransform").GetString());
        Assert.Contains("IBM Plex Mono", measured.GetProperty("labelFont").GetString());
        Assert.Equal("2px", measured.GetProperty("borderWidth").GetString());
        Assert.True(measured.GetProperty("mark").GetBoolean(), $"the label has no mark in {scheme}");
        return measured;
    }

    private static Task ScrollToAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"scrolling to {selector}", () => harness.Page!.EvaluateAsync("(selector) => document.querySelector(selector).scrollIntoView({ block: 'center' })", selector));

    private static Task EmulateAsync(E2eHarness harness, Deadline deadline, ColorScheme scheme) =>
        deadline.BoundAsync($"emulating {scheme}", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));

    private static Task WaitForTextAsync(E2eHarness harness, Deadline deadline, string selector, string wanted) =>
        deadline.BoundAsync($"waiting for {selector} to say \"{wanted}\"", async () =>
        {
            var locator = harness.Page!.Locator(selector);
            while (true)
            {
                if (await locator.CountAsync() > 0 && Collapse(await locator.First.InnerTextAsync()) == wanted) return;
                await Task.Delay(100);
            }
        });

    /// <summary>As <see cref="WaitForTextAsync"/>, but reading the words as written, which a style may draw in capitals.</summary>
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
