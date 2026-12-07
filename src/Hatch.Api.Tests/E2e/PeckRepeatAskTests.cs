using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3153's acceptance, in a real browser: a line whose words match an open
/// todo of the list shows a card above the capture bar; Count it writes a
/// repeat-ask comment on that todo (and Hatch has it, of kind <c>repeat</c>),
/// and the todo's page says it was asked twice and carries the comment. In a
/// meeting the line is noted "asked again", and with no signal the count is
/// kept on the phone and the queue catches up.
///
/// <para>Seeded through the API, as <see cref="PeckCaptureTests"/> does, and at
/// 390px on <see cref="DeviceProfile.IPhone14ProChromium"/> for the same
/// reasons that case gives: WebKit does not get through Peck's sign-in on this
/// machine, and the offline case needs Chromium for <c>SetOfflineAsync</c>.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckRepeatAskTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Bar = ".peck-capture-input";

    private const string Card = ".peck-repeat";

    private const string Seeded = "Price Android work";

    private const string Line = "Price the Android work";

    private const string SeedScript = """
        async ([key, title]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return response.status;
          };
          return [await call('POST', '/api/lists', { key, name: 'Chores' }), await call('POST', `/api/lists/${key}/todos`, { title })];
        }
        """;

    /// <summary>Runs in the page: the card as drawn - its words, its buttons' height, where it stands against the bar - and whether the page scrolls sideways.</summary>
    private const string ReadCardScript = """
        () => {
          const card = document.querySelector('.peck-repeat');
          const bar = document.querySelector('.peck-capture-bar').getBoundingClientRect();
          const root = document.scrollingElement;
          const box = card?.getBoundingClientRect();
          return {
            shown: card !== null,
            text: card?.innerText ?? null,
            label: card?.getAttribute('aria-label') ?? null,
            buttons: card ? [...card.querySelectorAll('button')].map((b) => ({ name: b.textContent, height: b.getBoundingClientRect().height })) : [],
            background: card ? getComputedStyle(card).backgroundColor : null,
            cardTop: box?.top ?? null,
            cardBottom: box?.bottom ?? null,
            barTop: bar.top,
            rowTop: document.querySelector('.peck-capture-row').getBoundingClientRect().top,
            barBottom: bar.bottom,
            innerHeight: window.innerHeight,
            scroll: root.scrollWidth,
            client: root.clientWidth,
            value: document.querySelector('.peck-capture-input').value,
            focused: document.activeElement === document.querySelector('.peck-capture-input'),
            status: document.querySelector('.peck-capture-status')?.textContent ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: Hatch's own answer for the list, and the repeat-ask comments on the todo with this title.</summary>
    private const string ReadHatchScript = """
        async ([key, title]) => {
          const response = await fetch(`/api/lists/${key}/full`, { cache: 'no-store' });
          const full = await response.json();
          const todo = [...full.open, ...full.closed].find((one) => one.title === title);
          return todo ? { key: todo.key, repeats: todo.comments.filter((c) => c.kind === 'repeat').map((c) => c.body) } : null;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ARepeatAsk_ShowsACard_AndCountItWritesAComment_AtPhoneWidthInLightAndDark()
    {
        await RunAsync("PeckRepeat", offline: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_ARepeatAsk_IsCountedOnThePhone_AndTheQueueCatchesUp()
    {
        await RunAsync("PeckRepeatOffline", offline: true);
    }

    private async Task RunAsync(string name, bool offline)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);
            var statuses = await harness.EvaluateAsync<int[]>(deadline, "building the list", SeedScript, new object[] { ListKey, Seeded });
            Assert.All(statuses, status => Assert.True(status is 200 or 201, string.Join(",", statuses)));

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            await harness.SetViewportAsync(deadline, 390, 844);
            await harness.WaitForVisibleAsync(deadline, Bar);

            var page = harness.Page!;
            var field = page.Locator(Bar);
            async Task<JsonElement> Read() => await harness.EvaluateAsync<JsonElement>(deadline, "reading the card", ReadCardScript);
            async Task Shot(string label) => output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-{label}")}");
            async Task<JsonElement> Hatch() => await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, new object[] { ListKey, Seeded });

            // Typed, the card is not there yet; after the pause it is, above the bar, with two thumb-sized buttons.
            await deadline.BoundAsync("focusing the field", () => field.FocusAsync());
            await page.Keyboard.TypeAsync(Line);
            await harness.WaitForVisibleAsync(deadline, Card);
            var shown = await Read();
            output.WriteLine($"card: {shown}");
            Assert.Equal("Already on your list", shown.GetProperty("label").GetString());
            var words = shown.GetProperty("text").GetString()!;
            Assert.Contains("“Price Android work”", words);
            Assert.Contains("Asked once before", words);
            Assert.DoesNotContain("Asked by", words);
            Assert.Contains("Is this the same ask?", words);
            Assert.Equal(new[] { "Count it", "Add as new" }, shown.GetProperty("buttons").EnumerateArray().Select(one => one.GetProperty("name").GetString()).ToArray());
            Assert.All(shown.GetProperty("buttons").EnumerateArray(), one => Assert.True(one.GetProperty("height").GetDouble() >= 44, shown.ToString()));
            Assert.True(shown.GetProperty("cardBottom").GetDouble() <= shown.GetProperty("rowTop").GetDouble() + 1, $"the card is not above the field: {shown}");
            Assert.True(shown.GetProperty("scroll").GetInt32() <= shown.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {shown}");
            Assert.Equal(Line, shown.GetProperty("value").GetString());
            await Shot("1-card-light");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await Shot("2-card-dark");
            await deadline.BoundAsync("restoring light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // Typing again hides it at once; it comes back after the pause.
            await page.Keyboard.TypeAsync(" soon");
            Assert.False((await Read()).GetProperty("shown").GetBoolean());
            await page.Keyboard.PressAsync("Backspace");
            await page.Keyboard.PressAsync("Backspace");
            await page.Keyboard.PressAsync("Backspace");
            await page.Keyboard.PressAsync("Backspace");
            await page.Keyboard.PressAsync("Backspace");
            await harness.WaitForVisibleAsync(deadline, Card);

            if (offline) await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));

            // Count it: the line is cleared and keeps focus, and a status line says it was counted.
            await deadline.BoundAsync("tapping Count it", () => page.Locator($"{Card} button:text-is(\"Count it\")").ClickAsync());
            await deadline.BoundAsync("reading the status", () => Assertions.Expect(page.Locator(".peck-capture-status")).ToHaveTextAsync("Counted on “Price Android work” · asked 2 times"));
            var counted = await Read();
            output.WriteLine($"after Count it: {counted}");
            Assert.Equal("", counted.GetProperty("value").GetString());
            Assert.True(counted.GetProperty("focused").GetBoolean(), counted.ToString());
            Assert.False(counted.GetProperty("shown").GetBoolean());
            Assert.Equal("status", await page.Locator(".peck-capture-status").GetAttributeAsync("role"));
            await Shot("3-counted");

            // Counted again, by Enter: with the card showing it counts, never files a duplicate.
            await page.Keyboard.TypeAsync(Line);
            await harness.WaitForVisibleAsync(deadline, Card);
            Assert.Contains("Asked 2 times before", (await Read()).GetProperty("text").GetString());
            await page.Keyboard.PressAsync("Enter");
            await deadline.BoundAsync("reading the second count", () => Assertions.Expect(page.Locator(".peck-capture-status")).ToHaveTextAsync("Counted on “Price Android work” · asked 3 times"));

            // Escape keeps the line and closes the card; Add as new would make the todo anyway.
            await page.Keyboard.TypeAsync(Line);
            await harness.WaitForVisibleAsync(deadline, Card);
            await page.Keyboard.PressAsync("Escape");
            var declined = await Read();
            Assert.False(declined.GetProperty("shown").GetBoolean());
            Assert.Equal(Line, declined.GetProperty("value").GetString());
            await page.Keyboard.PressAsync("Control+A");
            await page.Keyboard.PressAsync("Backspace");

            if (offline) await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));

            // Hatch has both counts, as comments of kind repeat, once the queue has sent them; and no second todo.
            JsonElement made = default;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                made = await Hatch();
                if (made.ValueKind == JsonValueKind.Object && made.GetProperty("repeats").GetArrayLength() == 2) break;
                await Task.Delay(250);
            }

            output.WriteLine($"hatch: {made}");
            Assert.Equal(JsonValueKind.Object, made.ValueKind);
            Assert.Equal(2, made.GetProperty("repeats").GetArrayLength());
            Assert.All(made.GetProperty("repeats").EnumerateArray(), body => Assert.Equal("Asked again.", body.GetString()));

            // The todo's page says it was asked three times, and each repeat is among its comments.
            await deadline.BoundAsync("opening the todo", () => page.GotoAsync($"{baseUrl}/peck/lists/{ListKey}/todos/{made.GetProperty("key").GetString()}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-added");
            await deadline.BoundAsync("reading how often it was asked", () => Assertions.Expect(page.Locator(".peck-todo-added").Last).ToHaveTextAsync("Asked 3 times"));
            await deadline.BoundAsync("reading the comments", () => Assertions.Expect(page.Locator(".peck-todo-comment-again")).ToHaveCountAsync(2));
            await Shot("4-todo-page");

            if (!offline)
            {
                // In a meeting the line is noted "asked again", and Dana's @name and the meeting's name go into the comment.
                await deadline.BoundAsync("opening the list", () => page.GotoAsync($"{baseUrl}/peck/lists/{ListKey}"));
                await harness.WaitForVisibleAsync(deadline, Today);
                await deadline.BoundAsync("opening the start sheet", () => page.Locator("button:text-is(\"Start a meeting\")").ClickAsync());
                await deadline.BoundAsync("naming the meeting", () => page.Locator("input[name=meeting]").FillAsync("Fernhill weekly"));
                await deadline.BoundAsync("starting it", () => page.Locator("dialog button[type=submit]").ClickAsync());
                await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");

                await deadline.BoundAsync("focusing the field", () => page.Locator(Bar).FocusAsync());
                await page.Keyboard.TypeAsync($"{Line} @Dana");
                await harness.WaitForVisibleAsync(deadline, Card);
                await Shot("5-meeting-card");
                await deadline.BoundAsync("tapping Count it", () => page.Locator($"{Card} button:text-is(\"Count it\")").ClickAsync());
                await deadline.BoundAsync("waiting for the note", () => Assertions.Expect(page.Locator(".peck-meeting-note")).ToHaveCountAsync(1));
                await deadline.BoundAsync("reading the mark", () => Assertions.Expect(page.Locator(".peck-meeting-note-again")).ToHaveTextAsync("asked again"));
                Assert.Equal(0, await page.Locator(".peck-meeting-note .peck-capture-chip").CountAsync());
                await Shot("6-meeting-note");

                JsonElement inMeeting = default;
                for (var attempt = 0; attempt < 40; attempt++)
                {
                    inMeeting = await Hatch();
                    if (inMeeting.GetProperty("repeats").GetArrayLength() == 3) break;
                    await Task.Delay(250);
                }

                output.WriteLine($"hatch, after the meeting: {inMeeting}");
                Assert.Contains("Asked again by Dana in Fernhill weekly.", inMeeting.GetProperty("repeats").EnumerateArray().Select(body => body.GetString()));
            }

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
}
