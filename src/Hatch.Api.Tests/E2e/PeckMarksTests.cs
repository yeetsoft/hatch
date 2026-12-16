using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3004's acceptance, in a real browser: the marks in a line set the todo's
/// fields, each shows as a chip under the bar while the line is typed, the legend
/// of the marks sits above the bar while the field has focus, and on Enter the
/// todo reaches Hatch carrying every field the line set - with <c>!</c>, placed
/// in the rank rather than the inbox. Run at 390px on
/// <see cref="DeviceProfile.IPhone14ProChromium"/>, light then dark, with a long
/// name so the chips are seen to wrap. The wall is up and the person signed in, so
/// they own the list; a second person is added to it for <c>→</c> to name.
/// </summary>
public class PeckMarksTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Bar = ".peck-capture-input";

    private const string LongName = "Wolfeschlegelsteinhausenbergerdorff";

    private const string Title = "send the deck";

    /// <summary>Runs in the page: the list, with one todo already in it.</summary>
    private const string SeedScript = """
        async ([key, title]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return response.status;
          };
          return [await call('POST', '/api/lists', { key, name: 'Chores' }), await call('POST', `/api/lists/${key}/todos`, { title })];
        }
        """;

    /// <summary>Runs in the page: the list's owner adds a second person, by id.</summary>
    private const string AddMemberScript = """
        async ([key, personId]) => {
          const response = await fetch(`/api/lists/${key}/members/${personId}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ role: 'member' }),
          });
          return response.status;
        }
        """;

    /// <summary>Runs in the page: the chips as drawn, and the measure of the page.</summary>
    private const string ReadChipsScript = """
        () => {
          const root = document.scrollingElement;
          const chips = [...document.querySelectorAll('.peck-capture-chip')];
          const bar = document.querySelector('.peck-capture-bar').getBoundingClientRect();
          return {
            chips: chips.map((chip) => chip.textContent.replace(/\s+/g, ' ').trim()),
            rows: new Set(chips.map((chip) => Math.round(chip.getBoundingClientRect().top))).size,
            widest: Math.max(0, ...chips.map((chip) => chip.getBoundingClientRect().right)),
            legend: document.querySelector('.peck-capture-legend')?.textContent.replace(/\s+/g, ' ').trim() ?? null,
            legendFont: document.querySelector('.peck-capture-legend') ? getComputedStyle(document.querySelector('.peck-capture-legend')).fontFamily : null,
            barBottom: bar.bottom,
            innerHeight: window.innerHeight,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    /// <summary>Runs in the page: Hatch's own answer for the list, read fresh, and the todo with this title in it.</summary>
    private const string ReadHatchScript = """
        async ([key, title]) => {
          const full = await (await fetch(`/api/lists/${key}/full`, { cache: 'no-store' })).json();
          const todo = [...full.open, ...full.closed].find((one) => one.title === title);
          return todo
            ? {
                inInbox: todo.inInbox,
                askedBy: todo.askedBy?.name ?? null,
                assignee: todo.assignee?.name ?? null,
                dueAt: todo.dueAt,
                needsTicket: todo.needsTicket ?? false,
              }
            : null;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheMarksInALine_ShowAsChips_AndSetTheTodosFields_AtPhoneWidthInLightAndDark()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckMarks");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            // Signed in as a person who owns the list, so a second person can be made its member.
            var alex = await SignedOut.AddPersonAsync(harness, deadline, "Alex", PersonRole.User);
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, alex, "the phone");
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var statuses = await harness.EvaluateAsync<int[]>(deadline, "building the list", SeedScript, new object[] { ListKey, "Check the post" });
            Assert.All(statuses, status => Assert.True(status is 200 or 201, string.Join(",", statuses)));
            var sam = await SignedOut.AddPersonAsync(harness, deadline, "Sam", PersonRole.User);
            Assert.Equal(200, await harness.EvaluateAsync<int>(deadline, "adding Sam", AddMemberScript, new object[] { ListKey, sam.Id.ToString() }));

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            await harness.SetViewportAsync(deadline, 390, 844);
            await harness.WaitForVisibleAsync(deadline, Bar);

            var page = harness.Page!;
            var field = page.Locator(Bar);
            async Task<JsonElement> ReadChips() => await harness.EvaluateAsync<JsonElement>(deadline, "reading the chips", ReadChipsScript);

            // Focused and empty: the legend is up, and no chip yet.
            await deadline.BoundAsync("focusing the field", () => field.FocusAsync());
            var legend = await ReadChips();
            output.WriteLine($"legend: {legend}");
            Assert.Equal("@ who asked → who does it ! today # ticket ^ due", legend.GetProperty("legend").GetString());
            Assert.Contains("Plex Mono", legend.GetProperty("legendFont").GetString());
            Assert.Empty(legend.GetProperty("chips").EnumerateArray());

            // All five marks, with a long name for the wrap.
            var line = $"@{LongName} {Title} ^fri # ! →sam";
            await deadline.BoundAsync("typing the line", () => page.Keyboard.TypeAsync(line));
            await deadline.BoundAsync("waiting for the chips", () => Assertions.Expect(page.Locator(".peck-capture-chip")).ToHaveCountAsync(5));
            var chips = await ReadChips();
            output.WriteLine($"chips: {chips}");
            var texts = chips.GetProperty("chips").EnumerateArray().Select(c => c.GetString()!).ToArray();
            Assert.StartsWith("@", texts[0]);
            Assert.Contains(LongName, texts[0]);
            Assert.Equal(["→Sam does it", "!today", "#ticket"], texts[1..4]);
            Assert.StartsWith("^", texts[4]);
            Assert.True(chips.GetProperty("scroll").GetInt32() <= chips.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {chips}");
            Assert.True(chips.GetProperty("widest").GetDouble() <= 390, $"a chip runs off the screen: {chips}");
            Assert.Equal(chips.GetProperty("innerHeight").GetDouble(), chips.GetProperty("barBottom").GetDouble(), 1);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "PeckMarks-1-chips-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "PeckMarks-2-chips-dark")}");
            await deadline.BoundAsync("restoring light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // Enter: one todo, in the rank (not the inbox) once Hatch has it, with every field set - but Sam has it, so it is not placed.
            await page.Keyboard.PressAsync("Enter");
            await ExpectHatchHasAsync(harness, deadline, Title, todo =>
            {
                Assert.Equal(LongName, todo.GetProperty("askedBy").GetString());
                Assert.Equal("Sam", todo.GetProperty("assignee").GetString());
                Assert.True(todo.GetProperty("needsTicket").GetBoolean());
                Assert.Matches(@"^\d{4}-\d{2}-\d{2}", todo.GetProperty("dueAt").GetString()!);
            });

            await SenderIsDoneAsync(harness, deadline);

            // With ! and nobody given it: placed, not in the inbox. Without: in the inbox.
            await page.Keyboard.TypeAsync("water the herbs !");
            await page.Keyboard.PressAsync("Enter");
            await ExpectHatchHasAsync(harness, deadline, "water the herbs", todo => Assert.False(todo.GetProperty("inInbox").GetBoolean()), retryCheck: true);
            await SenderIsDoneAsync(harness, deadline);
            await page.Keyboard.TypeAsync("book the plumber ^tomorrow");
            await page.Keyboard.PressAsync("Enter");
            await ExpectHatchHasAsync(harness, deadline, "book the plumber", todo =>
            {
                Assert.True(todo.GetProperty("inInbox").GetBoolean());
                Assert.NotEqual(JsonValueKind.Null, todo.GetProperty("dueAt").ValueKind);
            });
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "PeckMarks-3-after")}");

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
    /// Waits for the phone to send what it holds and refresh. A change made in the
    /// moment between the sender finding the queue empty and finishing its
    /// refresh waits for the next kick (found on HA-3004, filed apart), so a line
    /// is typed only once the sender is idle.
    /// </summary>
    private static async Task SenderIsDoneAsync(E2eHarness harness, Deadline deadline)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var queue = await harness.EvaluateAsync<JsonElement>(deadline, "reading the queue", PeckSendsQueueTests.ReadQueueScript);
            if (queue.GetProperty("changes").GetInt32() == 0) break;
            await Task.Delay(250);
        }

        await Task.Delay(1500);
    }

    /// <summary>
    /// Waits for Hatch to have the todo, then for the phone to be done sending, then
    /// reads again and runs <paramref name="check"/>. A line typed with ! sends a make
    /// and, a moment later, the place that follows it, so the first read that finds the
    /// todo can be between the two. With <paramref name="retryCheck"/> the check is
    /// retried (40 attempts, 250ms apart) and the last attempt's failure is thrown.
    /// </summary>
    private async Task ExpectHatchHasAsync(E2eHarness harness, Deadline deadline, string title, Action<JsonElement> check, bool retryCheck = false)
    {
        var made = await ReadTodoAsync(harness, deadline, title, waitForIt: true);
        Assert.Equal(JsonValueKind.Object, made.ValueKind);

        await SenderIsDoneAsync(harness, deadline);
        made = await ReadTodoAsync(harness, deadline, title, waitForIt: false);
        Assert.Equal(JsonValueKind.Object, made.ValueKind);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                check(made);
                return;
            }
            catch (Xunit.Sdk.XunitException) when (retryCheck && attempt < 40)
            {
                await Task.Delay(250);
                made = await ReadTodoAsync(harness, deadline, title, waitForIt: false);
                Assert.Equal(JsonValueKind.Object, made.ValueKind);
            }
            catch (Xunit.Sdk.XunitException)
            {
                // A place that never landed shows as a queue that is not empty or a row set aside.
                var queue = await harness.EvaluateAsync<JsonElement>(deadline, "reading the queue", PeckSendsQueueTests.ReadQueueScript);
                output.WriteLine($"the check failed; the phone's queue: {queue}");
                throw;
            }
        }
    }

    private async Task<JsonElement> ReadTodoAsync(E2eHarness harness, Deadline deadline, string title, bool waitForIt)
    {
        JsonElement made = default;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            made = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, new object[] { ListKey, title });
            if (made.ValueKind == JsonValueKind.Object || !waitForIt) break;
            await Task.Delay(250);
        }

        output.WriteLine($"hatch, {title}: {made}");
        return made;
    }
}
