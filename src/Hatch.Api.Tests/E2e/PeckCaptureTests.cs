using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3001's acceptance, in a real browser: the capture bar at the foot of a
/// list makes one todo of a line and Enter - in the list's inbox, with the
/// source kind <c>other</c> - and the inbox banner's count goes up at once from
/// the phone's own copy, with signal and without. A line of spaces makes
/// nothing, and a line over 300 characters is refused with a sentence and kept
/// as typed.
///
/// <para>Seeded through the API, as <see cref="PeckListTests"/> does. Both cases
/// run at 390px on <see cref="DeviceProfile.IPhone14ProChromium"/>, never
/// WebKit's own <see cref="DeviceProfile.IPhone14Pro"/>: as
/// <see cref="PeckSortTests"/> found, WebKit does not get through Peck's
/// sign-in on this machine, and the offline case needs Chromium for
/// <c>SetOfflineAsync</c> regardless. A browser raises no on-screen keyboard
/// here, so "the keyboard is up" is the page's own <c>--peck-keyboard</c>
/// property set by hand, which is all <c>useKeyboardInset.ts</c> does with the
/// real one.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckCaptureTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Bar = ".peck-capture-input";

    private static readonly string[] Seeded = ["Check the post", "Water the herbs"];

    /// <summary>Runs in the page: the list, and two todos left in its inbox.</summary>
    private const string SeedScript = """
        async ([key, titles]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return response.status;
          };
          const statuses = [await call('POST', '/api/lists', { key, name: 'Chores' })];
          for (const title of titles) statuses.push(await call('POST', `/api/lists/${key}/todos`, { title }));
          return statuses;
        }
        """;

    /// <summary>Runs in the page: what the inbox banner says, or null where there is none.</summary>
    private const string ReadBannerScript = """
        () => document.querySelector('.peck-inbox-banner-count')?.textContent ?? null
        """;

    /// <summary>Runs in the page: the bar as drawn - its field, where it holds focus, the sentence under it, its measure and where it stands.</summary>
    private const string ReadBarScript = """
        () => {
          const input = document.querySelector('.peck-capture-input');
          const button = document.querySelector('.peck-capture-button');
          const bar = document.querySelector('.peck-capture-bar').getBoundingClientRect();
          const root = document.scrollingElement;
          return {
            value: input.value,
            focused: document.activeElement === input,
            alert: document.querySelector('.peck-capture-error')?.textContent ?? null,
            buttonSide: Math.min(button.getBoundingClientRect().width, button.getBoundingClientRect().height),
            border: getComputedStyle(input).borderTopColor,
            barBottom: bar.bottom,
            innerHeight: window.innerHeight,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    /// <summary>Runs in the page: Hatch's own answer for the list, read fresh, and the todo with this title in it, if Hatch has it.</summary>
    private const string ReadHatchScript = """
        async ([key, title]) => {
          const response = await fetch(`/api/lists/${key}/full`, { cache: 'no-store' });
          const full = await response.json();
          const todo = [...full.open, ...full.closed].find((one) => one.title === title);
          return todo ? { key: todo.key, inInbox: todo.inInbox, source: todo.source?.kind ?? null, state: todo.state } : null;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheCaptureBar_AddsATodoToTheInbox_AtPhoneWidthInLightAndDark()
    {
        await RunAsync("PeckCapture", offline: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_TheCaptureBar_AddsATodoAtOnce_AndTheQueueCatchesUp()
    {
        await RunAsync("PeckCaptureOffline", offline: true);
    }

    private async Task RunAsync(string name, bool offline)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var line = offline ? "Book the plumber" : "Order the compost";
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

            async Task<JsonElement> ReadBar() => await harness.EvaluateAsync<JsonElement>(deadline, "reading the bar", ReadBarScript);
            async Task<string?> ReadCount() => (await harness.EvaluateAsync<JsonElement>(deadline, "reading the banner", ReadBannerScript)).GetString();

            Assert.Equal("2", await ReadCount());

            // The bar is at the foot of the page: a thumb-sized +, nothing scrolling sideways, light then dark.
            var resting = await ReadBar();
            output.WriteLine($"bar, at rest: {resting}");
            Assert.True(resting.GetProperty("buttonSide").GetDouble() >= 44, $"the + is under 44px: {resting}");
            Assert.True(resting.GetProperty("scroll").GetInt32() <= resting.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {resting}");
            Assert.Equal(resting.GetProperty("innerHeight").GetDouble(), resting.GetProperty("barBottom").GetDouble(), 1);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-1-bar-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-2-bar-dark")}");
            await deadline.BoundAsync("restoring light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // Focused, the field's own border is the accent orange, not the ink.
            var ink = (await ReadBar()).GetProperty("border").GetString();
            await deadline.BoundAsync("focusing the field", () => field.FocusAsync());
            await page.Keyboard.PressAsync("Shift"); // a key press makes :focus-visible apply to a text field either way
            var focused = await ReadBar();
            output.WriteLine($"bar, focused: {focused}");
            Assert.NotEqual(ink, focused.GetProperty("border").GetString());

            // A line of spaces alone makes nothing: nothing is sent and the field stays as typed.
            await deadline.BoundAsync("typing spaces", () => field.FillAsync("     "));
            await deadline.BoundAsync("pressing Enter on spaces", () => field.PressAsync("Enter"));
            var spaces = await ReadBar();
            Assert.Equal("     ", spaces.GetProperty("value").GetString());
            Assert.Equal("2", await ReadCount());

            // A line over 300 characters is refused with a sentence, and the text stays.
            var tooLong = new string('x', 301);
            await deadline.BoundAsync("typing a long line", () => field.FillAsync(tooLong));
            await deadline.BoundAsync("pressing Enter on a long line", () => field.PressAsync("Enter"));
            await deadline.BoundAsync("reading the refusal", () => Assertions.Expect(page.Locator(".peck-capture-error")).ToContainTextAsync("300"));
            var refused = await ReadBar();
            Assert.Equal(tooLong, refused.GetProperty("value").GetString());
            Assert.Equal("2", await ReadCount());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-3-too-long")}");

            // The keyboard is up: the bar stands that far above the foot of the screen.
            await harness.EvaluateAsync<object?>(deadline, "raising the keyboard", "() => { document.documentElement.style.setProperty('--peck-keyboard', '300px'); return null; }");
            var raised = await ReadBar();
            Assert.Equal(raised.GetProperty("innerHeight").GetDouble() - 300, raised.GetProperty("barBottom").GetDouble(), 1);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-4-keyboard-up")}");

            // The good line: with no signal if this is the offline case.
            if (offline) await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("typing a line", () => field.FillAsync($"  {line}  "));
            await deadline.BoundAsync("pressing Enter", () => field.PressAsync("Enter"));

            // At once: the banner counts it (an inbox todo has no row on the list until it is placed), the field is empty and still has the focus.
            await deadline.BoundAsync("reading the banner go up", () => Assertions.Expect(page.Locator(".peck-inbox-banner-count")).ToHaveTextAsync("3"));
            var sent = await ReadBar();
            output.WriteLine($"bar, after Enter: {sent}");
            Assert.Equal("", sent.GetProperty("value").GetString());
            Assert.True(sent.GetProperty("focused").GetBoolean(), sent.ToString());
            Assert.Equal(JsonValueKind.Null, sent.GetProperty("alert").ValueKind);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-5-added")}");

            // A second line, straight after the first, with no tap in between.
            // It shares no two words with any todo here: a line that did would be caught as a repeat ask, and file nothing.
            var second = offline ? "Fix the gutter" : "Call the electrician";
            await page.Keyboard.TypeAsync(second);
            await page.Keyboard.PressAsync("Enter");
            await deadline.BoundAsync("reading the banner go up again", () => Assertions.Expect(page.Locator(".peck-inbox-banner-count")).ToHaveTextAsync("4"));

            if (offline) await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));

            // Hatch has both once the queue has sent them: in the inbox, with the source kind other, and a key.
            foreach (var title in new[] { line, second })
            {
                JsonElement made = default;
                for (var attempt = 0; attempt < 40; attempt++)
                {
                    made = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, new object[] { ListKey, title });
                    if (made.ValueKind == JsonValueKind.Object) break;
                    await Task.Delay(250);
                }

                output.WriteLine($"hatch, {title}: {made}");
                Assert.Equal(JsonValueKind.Object, made.ValueKind);
                Assert.Equal("open", made.GetProperty("state").GetString());
                Assert.True(made.GetProperty("inInbox").GetBoolean());
                Assert.Equal("other", made.GetProperty("source").GetString());
                Assert.StartsWith(ListKey, made.GetProperty("key").GetString());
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
