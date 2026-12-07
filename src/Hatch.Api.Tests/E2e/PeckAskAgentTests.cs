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
/// HA-3158's acceptance, in a real browser: Mary has let an agent into the list, and asks it for a
/// todo three ways - the dashed box in Focus, the second button on a todo's page, and the existing
/// hand-off sheet picking "Your agent" - each with what she typed as the note, and Hatch holds the
/// todo as the agent's with the note as a comment, same as a hand-off (<see cref="PeckHandOffTests"/>).
/// With no signal the box, the sheet and the bar all say so, and asking still waits in the queue and
/// lands once signal returns. The box, the sheet and the bar's second button are measured at 390px
/// wide in light and in dark, on <see cref="DeviceProfile.IPhone14ProChromium"/> as
/// <see cref="PeckSortTests"/> explains. Mary and Sam are two people on a walled host, as
/// <see cref="PeckHandOffTests"/> has them, and the agent is a key of Mary's own, as
/// <see cref="PeckAgentTodosTests"/> mints it.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckAskAgentTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string OtherName = "Sam";

    private const string AgentName = "mary-agent";

    private const string ListKey = Peck.ListKey;

    /// <summary>All four placed, in this order, the line under the last.</summary>
    private static readonly string[] Titles = ["Buy seed", "Mend the fence", "Return the ladder", "Sweep the yard"];

    private const string FocusNote = "Draft the invite";

    private const string PageNote = "Draft the summary";

    private const string SheetNote = "Draft the agenda";

    private const string OfflineNote = "Draft the recap";

    private const string OpenSheet = "dialog.peck-sheet[open]";

    private const string AskSheetTitle = "dialog.peck-sheet[open] h2:text-is(\"Ask your agent\")";

    private const string HandOffTitle = "dialog.peck-sheet[open] h2:text-is(\"Hand off\")";

    private const string NoSignalWords = "No signal. Your agent is told when this phone has signal.";

    private static readonly string MaryName = $".peck-name:text-is(\"{PersonName}\")";

    /// <summary>
    /// Runs in the page: the list, four todos placed in order with the line under the last, Sam on
    /// it, and Mary's agent let in. Answers the status of each call and the four keys.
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
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[keys.length - 1] })).status);
          statuses.push((await call('PUT', `/api/lists/${key}/agent`, { apiKeyId: agentKeyId })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: how wide the page is, and how tall the box, the sheet's controls or the bar's button are.</summary>
    private const string MeasureScript = """
        (selector) => {
          const heights = [...document.querySelectorAll(selector)].map((el) => el.getBoundingClientRect().height);
          return {
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
            heights,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_AsksTheAgent_FromFocusThePageAndTheHandOffSheet_AndHatchHoldsEachWithItsNote()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckAskAgent");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var (_, _, _, keys) = await StartAsync(harness, deadline);
            var page = harness.Page!;
            var phone = page.ViewportSize!;

            // 1. From Focus: the box fits a phone, in light and dark, then Draft it opens the sheet.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-focus-agent");
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, ".peck-focus-agent, .peck-focus-agent-button", 2, "focus light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-focus-box-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, ".peck-focus-agent, .peck-focus-agent-button", 2, "focus dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-focus-box-dark")}");
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // The box holds in each of Focus's three looks, as the hand-off sheet does (PeckHandOffTests).
            foreach (var look in new[] { "night", "day", "orange" })
            {
                await deadline.BoundAsync($"choosing {look}", () => page.EvaluateAsync("(look) => localStorage.setItem('peck.focus.look', look)", look));
                await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{keys[0]}");
                await harness.WaitForVisibleAsync(deadline, ".peck-focus-agent");
                await AssertFitsAsync(harness, deadline, ".peck-focus-agent, .peck-focus-agent-button", 2, $"focus {look}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-ask-agent-focus-box-{look}")}");
            }

            await harness.ClickAsync(deadline, ".peck-focus-agent-button");
            await harness.WaitForVisibleAsync(deadline, AskSheetTitle);
            await AssertFitsAsync(harness, deadline, ".peck-sheet-close, .peck-ask-agent-note-input, .peck-ask-agent-button", 3, "focus sheet");
            await deadline.BoundAsync("writing the note", () => page.Locator($"{OpenSheet} textarea[name=note]").FillAsync(FocusNote));
            await harness.ClickAsync(deadline, $"{OpenSheet} .peck-ask-agent-button");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // Focus moves on, as after Not now, to the next todo above the line.
            await WaitForPathAsync(harness, deadline, $"/peck/lists/{ListKey}/focus/{keys[1]}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-focus-next")}");

            var fromFocus = await WaitForHatchAsync(harness, deadline, keys[0], todo => AssigneeOf(todo) == AgentName);
            AssertGiven(fromFocus, FocusNote);

            // 2. From the page's bar: the second button is 44px square and named for a screen reader.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[1]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-comment-ask");
            await deadline.BoundAsync("writing the comment", () => page.Locator(".peck-comment-input").FillAsync(PageNote));
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, ".peck-comment-ask", 1, "page bar light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-bar-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, ".peck-comment-ask", 1, "page bar dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-bar-dark")}");
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);
            Assert.Equal("Ask your agent", await page.Locator(".peck-comment-ask").GetAttributeAsync("aria-label"));

            await harness.ClickAsync(deadline, ".peck-comment-ask");
            await WaitForTextAsync(harness, deadline, ".peck-who-take-back", "Take it back");
            Assert.Equal(string.Empty, await page.Locator(".peck-comment-input").InputValueAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-page-after")}");

            var fromPage = await WaitForHatchAsync(harness, deadline, keys[1], todo => AssigneeOf(todo) == AgentName);
            AssertGiven(fromPage, PageNote);

            // 3. Via the existing hand-off sheet, picking Your agent: the same hold, the same way.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[2]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            await harness.ClickAsync(deadline, ".peck-todo-more");
            await harness.ClickAsync(deadline, $"{OpenSheet} button.peck-sheet-choice:text-is(\"Hand off\")");
            await harness.WaitForVisibleAsync(deadline, HandOffTitle);
            await harness.ClickAsync(deadline, $"{OpenSheet} .peck-handoff-agent");
            await deadline.BoundAsync("writing the note", () => page.Locator($"{OpenSheet} textarea[name=note]").FillAsync(SheetNote));
            await harness.ClickAsync(deadline, $"{OpenSheet} .peck-handoff-button");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            var fromSheet = await WaitForHatchAsync(harness, deadline, keys[2], todo => AssigneeOf(todo) == AgentName);
            AssertGiven(fromSheet, SheetNote);

            // 4. With no signal: the box, the sheet and the bar all say so, and asking still waits in the queue.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[3]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-comment-ask");
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await WaitForTextAsync(harness, deadline, ".peck-comment-ask-why", NoSignalWords);
            Assert.Equal(
                await page.Locator(".peck-comment-ask-why").GetAttributeAsync("id"),
                await page.Locator(".peck-comment-ask").GetAttributeAsync("aria-describedby"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-bar-no-signal")}");

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{keys[3]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-focus-agent");
            await WaitForTextAsync(harness, deadline, ".peck-focus-agent-why", NoSignalWords);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-focus-no-signal")}");

            await harness.ClickAsync(deadline, ".peck-focus-agent-button");
            await harness.WaitForVisibleAsync(deadline, AskSheetTitle);
            await WaitForTextAsync(harness, deadline, ".peck-ask-agent-no-signal", NoSignalWords);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-ask-agent-sheet-no-signal")}");

            await deadline.BoundAsync("writing the note", () => page.Locator($"{OpenSheet} textarea[name=note]").FillAsync(OfflineNote));
            await harness.ClickAsync(deadline, $"{OpenSheet} .peck-ask-agent-button");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            await deadline.BoundAsync("waiting for the strip to count the ask", async () =>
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

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            var fromOffline = await WaitForHatchAsync(harness, deadline, keys[3], todo => AssigneeOf(todo) == AgentName);
            AssertGiven(fromOffline, OfflineNote);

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

    /// <summary>Mary on a walled host with the list of four placed todos and Sam on it, her agent let in, kept on her phone, with Peck open.</summary>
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

    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string selector, int expectedControls, string scheme)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring", MeasureScript, selector);
        output.WriteLine($"{scheme}: {measured}");
        Assert.True(measured.GetProperty("page").GetInt32() <= measured.GetProperty("view").GetInt32(), $"the page scrolls sideways in {scheme}: {measured}");
        var heights = measured.GetProperty("heights").EnumerateArray().Select(height => height.GetDouble()).ToArray();
        Assert.Equal(expectedControls, heights.Length);
        Assert.True(heights.Min() >= 44, $"a control is {heights.Min()}px tall in {scheme}");
    }

    private static string? AssigneeOf(JsonElement todo) =>
        todo.TryGetProperty("assignee", out var assignee) && assignee.ValueKind == JsonValueKind.Object ? assignee.GetProperty("name").GetString() : null;

    /// <summary>The todo says who gave it, and its note is the comment the ask made.</summary>
    private static void AssertGiven(JsonElement todo, string note)
    {
        var given = todo.GetProperty("given");
        Assert.Equal(PersonName, given.GetProperty("by").GetProperty("name").GetString());
        var commentId = given.GetProperty("commentId").GetInt32();
        var comment = todo.GetProperty("comments").EnumerateArray().Single(one => one.GetProperty("id").GetInt32() == commentId);
        Assert.Equal(note, comment.GetProperty("body").GetString());
    }

    /// <summary>Reads Hatch's own answer for the list until the todo with this key is one <paramref name="wanted"/> accepts.</summary>
    private static Task<JsonElement> WaitForHatchAsync(E2eHarness harness, Deadline deadline, string key, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync($"waiting for Hatch to hold the ask of {key}", async () =>
        {
            while (true)
            {
                var list = await Peck.ReadListAsync(harness, deadline);
                foreach (var todo in list.GetProperty("open").EnumerateArray())
                    if (todo.GetProperty("key").GetString() == key && wanted(todo)) return todo.Clone();

                await Task.Delay(500);
            }
        });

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

    private static Task WaitForPathAsync(E2eHarness harness, Deadline deadline, string path) =>
        deadline.BoundAsync($"waiting for {path}", async () =>
        {
            while (new Uri(harness.Page!.Url).AbsolutePath != path) await Task.Delay(100);
        });

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
