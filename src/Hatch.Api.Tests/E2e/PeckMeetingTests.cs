using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3006's acceptance, in a real browser: a list offers "Start a meeting",
/// which asks for a name and opens the meeting screen; people are added as
/// chips, the one tapped asks for every line until another is tapped or the
/// same one is tapped again, and an <c>@name</c> overrides the chip for its
/// line alone; each line is kept in "Your notes" with its time, and the todo it
/// made says it came from the meeting. The back arrow leaves the meeting
/// running, the list shows a banner back to it, and opening Peck again returns
/// to it. End meeting opens the review (<see cref="PeckMeetingReviewTests"/>), and
/// Done there ends the meeting: it and its banner are gone and its todos stay in the inbox.
///
/// <para>Run at 390px on <see cref="DeviceProfile.IPhone14ProChromium"/>, as
/// <see cref="PeckCaptureTests"/> is, with signal and without: offline the
/// lines are made with no signal and the queue catches up when it returns.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckMeetingTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Bar = ".peck-capture-input";

    private const string SeedScript = """
        async ([key]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return response.status;
          };
          return [await call('POST', '/api/lists', { key, name: 'Chores' }), await call('POST', `/api/lists/${key}/todos`, { title: 'Check the post' })];
        }
        """;

    /// <summary>Runs in the page: the screen as drawn - its name, minutes, who is pressed, the notes with their times, and what overflows.</summary>
    private const string ReadScreenScript = """
        () => {
          const root = document.scrollingElement;
          const time = document.querySelector('.peck-meeting-time');
          const bar = document.querySelector('.peck-capture-bar')?.getBoundingClientRect();
          const last = [...document.querySelectorAll('.peck-meeting-note')].at(-1)?.getBoundingClientRect();
          return {
            path: location.pathname,
            name: document.querySelector('.peck-meeting-name')?.textContent ?? null,
            minutes: document.querySelector('.peck-meeting-minutes')?.textContent ?? null,
            people: [...document.querySelectorAll('.peck-meeting-people button[aria-pressed]')].map((b) => (b.querySelector('.peck-avatar-name') ?? b).textContent.trim()),
            pressed: [...document.querySelectorAll('.peck-meeting-people button[aria-pressed=true]')].map((b) => (b.querySelector('.peck-avatar-name') ?? b).textContent.trim()),
            heading: [...document.querySelectorAll('.peck-meeting-label')].map((h) => h.textContent.trim()),
            notes: [...document.querySelectorAll('.peck-meeting-note')].map((n) => ({
              time: n.querySelector('.peck-meeting-time').textContent,
              title: n.querySelector('.peck-meeting-note-title').textContent,
              chips: [...n.querySelectorAll('.peck-capture-chip')].map((c) => c.textContent.trim()),
            })),
            timeFont: time ? getComputedStyle(time).fontFamily : null,
            transcriptTab: !!document.querySelector('[role=tab]') || /transcript/i.test(document.body.textContent),
            lastNoteClearOfBar: last && bar ? last.bottom <= bar.top : null,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    private const string ReadHatchScript = """
        async ([key, title]) => {
          const response = await fetch(`/api/lists/${key}/full`, { cache: 'no-store' });
          const full = await response.json();
          const todo = [...full.open, ...full.closed].find((one) => one.title === title);
          return todo ? { key: todo.key, inInbox: todo.inInbox, source: todo.source?.kind ?? null, sourceName: todo.source?.name ?? null, askedBy: todo.askedBy?.name ?? null, dueAt: todo.dueAt } : null;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AMeeting_CapturesLines_AtPhoneWidthInLightAndDark()
    {
        await RunAsync("PeckMeeting", offline: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoSignal_AMeeting_CapturesLines_AndTheQueueCatchesUp()
    {
        await RunAsync("PeckMeetingOffline", offline: true);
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
            var statuses = await harness.EvaluateAsync<int[]>(deadline, "building the list", SeedScript, new object[] { ListKey });
            Assert.All(statuses, status => Assert.True(status is 200 or 201, string.Join(",", statuses)));

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            await harness.SetViewportAsync(deadline, 390, 844);

            var page = harness.Page!;
            async Task<JsonElement> Read() => await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScreenScript);
            async Task Shot(string label) => output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-{label}")}");
            async Task Click(string phase, string selector) => await deadline.BoundAsync(phase, () => page.Locator(selector).ClickAsync());
            async Task Say(string phase, string line)
            {
                await deadline.BoundAsync(phase, () => page.Locator(Bar).FillAsync(line));
                await deadline.BoundAsync($"{phase}: Enter", () => page.Locator(Bar).PressAsync("Enter"));
            }
            async Task Notes(int count) =>
                await deadline.BoundAsync($"waiting for {count} notes", () => Assertions.Expect(page.Locator(".peck-meeting-note")).ToHaveCountAsync(count));

            // The list offers a meeting, and offers its name as the list's and today's date.
            await Click("opening the start sheet", "button:text-is(\"Start a meeting\")");
            var offered = await page.Locator("input[name=meeting]").InputValueAsync();
            output.WriteLine($"offered name: {offered}");
            Assert.StartsWith("Chores ", offered);
            Assert.Matches(@"^Chores \d{1,2} [A-Z][a-z]{2}$", offered);
            await Shot("1-start-sheet");

            // A blank name is not started.
            await deadline.BoundAsync("blanking the name", () => page.Locator("input[name=meeting]").FillAsync("  "));
            Assert.True(await page.Locator("dialog button[type=submit]").IsDisabledAsync());
            await deadline.BoundAsync("naming the meeting", () => page.Locator("input[name=meeting]").FillAsync("Fernhill weekly"));
            await Click("starting", "dialog button[type=submit]");
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");

            var empty = await Read();
            output.WriteLine($"meeting, empty: {empty}");
            Assert.Equal($"/peck/lists/{ListKey}/meeting", empty.GetProperty("path").GetString());
            Assert.Equal("Fernhill weekly", empty.GetProperty("name").GetString());
            Assert.Equal("Meeting mode · 0 min in", empty.GetProperty("minutes").GetString());
            Assert.False(empty.GetProperty("transcriptTab").GetBoolean(), "there is a Transcript tab");
            Assert.True(empty.GetProperty("scroll").GetInt32() <= empty.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {empty}");
            await Shot("2-empty-light");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await Shot("3-empty-dark");
            await deadline.BoundAsync("restoring light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // Adding a person chooses them; the next one added is the one asking.
            await Click("opening Add person", ".peck-meeting-person--add");
            await Shot("4-add-person");
            await deadline.BoundAsync("typing Dana", () => page.Locator("input[name=person]").FillAsync("Dana"));
            await Click("adding Dana", "dialog button[type=submit]");
            await Click("opening Add person again", ".peck-meeting-person--add");
            await deadline.BoundAsync("typing Theo", () => page.Locator("input[name=person]").FillAsync("Theo"));
            await Click("adding Theo", "dialog button[type=submit]");
            await deadline.BoundAsync("waiting for Theo to be chosen", () => Assertions.Expect(page.Locator(".peck-meeting-people button[aria-pressed=true]")).ToContainTextAsync("Theo"));

            // Tapping a chip chooses that person; tapping it again chooses nobody.
            await Click("tapping Dana", ".peck-meeting-people button[aria-pressed]:has-text(\"Dana\")");
            await deadline.BoundAsync("waiting for Dana", () => Assertions.Expect(page.Locator(".peck-meeting-people button[aria-pressed=true]")).ToContainTextAsync("Dana"));

            if (offline) await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));

            // Two lines from Dana, the chip being sticky; then one the line gives to Theo, leaving the chip on Dana.
            await Say("first line", "Order the compost");
            await Notes(1);
            await Say("second line", "Fix the gate ^fri");
            await Notes(2);
            await Say("third line", "@Theo Call the plumber !");
            await Notes(3);
            // Both people have been seen asking by now; the chip is still Dana's for the next line.
            await Say("fourth line", "Buy seed #");
            await Notes(4);

            var lines = await Read();
            output.WriteLine($"meeting, four lines: {lines}");
            Assert.Equal(new[] { "Dana" }, lines.GetProperty("pressed").EnumerateArray().Select(one => one.GetString()).ToArray());
            Assert.Equal(new[] { "Who's asking?", "Your notes4" }, lines.GetProperty("heading").EnumerateArray().Select(one => one.GetString()).ToArray());
            var notes = lines.GetProperty("notes").EnumerateArray().ToArray();
            Assert.Equal(new[] { "Order the compost", "Fix the gate", "Call the plumber", "Buy seed" }, notes.Select(note => note.GetProperty("title").GetString()).ToArray());
            Assert.All(notes, note => Assert.Matches(@"^\d{2}:\d{2}$", note.GetProperty("time").GetString()!));
            Assert.Contains("IBM Plex Mono", lines.GetProperty("timeFont").GetString());
            string[] Chips(int at) => notes[at].GetProperty("chips").EnumerateArray().Select(one => one.GetString()!).ToArray();
            Assert.Contains(Chips(0), chip => chip.Contains("Dana"));
            Assert.Contains(Chips(1), chip => chip.Contains("Dana"));
            Assert.Contains(Chips(1), chip => chip.Contains('^'));
            Assert.Contains(Chips(2), chip => chip.Contains("Theo"));
            Assert.DoesNotContain(Chips(2), chip => chip.Contains("Dana"));
            Assert.Contains(Chips(3), chip => chip.Contains('#'));
            Assert.True(lines.GetProperty("scroll").GetInt32() <= lines.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {lines}");
            await Shot("5-four-lines-light");
            await deadline.BoundAsync("focusing the bar", () => page.Locator(Bar).FocusAsync());
            await Shot("6-legend-focused");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await Shot("7-four-lines-dark");
            await deadline.BoundAsync("restoring light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // Tapping the chosen chip again chooses nobody, and the next line has no asker.
            await Click("tapping Dana again", ".peck-meeting-people button[aria-pressed=true]");
            await deadline.BoundAsync("waiting for nobody", () => Assertions.Expect(page.Locator(".peck-meeting-people button[aria-pressed=true]")).ToHaveCountAsync(0));
            await Say("fifth line", "Water the herbs");
            await Notes(5);

            // The back arrow leaves the meeting running: the list shows a banner naming it, and it leads back.
            await Click("going back", "button[aria-label=\"Back to the list\"]");
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-banner");
            Assert.Contains("Fernhill weekly", await page.Locator(".peck-meeting-banner").InnerTextAsync());
            Assert.Equal($"/peck/lists/{ListKey}", await page.EvaluateAsync<string>("() => location.pathname"));
            await Shot("8-list-banner");

            // Starting another while one runs asks to end the first; keeping it going changes nothing.
            await Click("starting another", "button:text-is(\"Start a meeting\")");
            await deadline.BoundAsync("reading the question", () => Assertions.Expect(page.Locator("dialog")).ToContainTextAsync("Fernhill weekly is still running"));
            await Shot("9-start-another");
            await Click("keeping it going", "dialog button:text-is(\"Keep it going\")");
            await deadline.BoundAsync("waiting for the sheet to close", () => Assertions.Expect(page.Locator("dialog[open]")).ToHaveCountAsync(0));

            // Closing Peck and opening it again, and a direct visit: both land on the meeting.
            await deadline.BoundAsync("opening /peck/", () => page.GotoAsync($"{baseUrl}/peck/"));
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");
            Assert.Equal(5, (await Read()).GetProperty("notes").GetArrayLength());
            await deadline.BoundAsync("opening the meeting's address", () => page.GotoAsync($"{baseUrl}/peck/lists/{ListKey}/meeting"));
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");
            var again = await Read();
            output.WriteLine($"meeting, opened again: {again}");
            Assert.Equal("Fernhill weekly", again.GetProperty("name").GetString());
            Assert.Equal(5, again.GetProperty("notes").GetArrayLength());

            // Each todo made here says where it came from, and the queue sends them once there is signal.
            if (offline) await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            foreach (var (title, asker) in new[] { ("Order the compost", "Dana"), ("Call the plumber", "Theo"), ("Water the herbs", null) })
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
                Assert.Equal("meeting", made.GetProperty("source").GetString());
                Assert.Equal("Fernhill weekly", made.GetProperty("sourceName").GetString());
                if (asker is null) Assert.Equal(JsonValueKind.Null, made.GetProperty("askedBy").ValueKind);
                else Assert.Equal(asker, made.GetProperty("askedBy").GetString());
            }

            // A todo's page reads "From {name}".
            var key = (await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, new object[] { ListKey, "Order the compost" })).GetProperty("key").GetString();
            await deadline.BoundAsync("opening the todo's page", () => page.GotoAsync($"{baseUrl}/peck/lists/{ListKey}/todos/{key}"));
            await deadline.BoundAsync("reading where it came from", () => Assertions.Expect(page.Locator("main")).ToContainTextAsync("From Fernhill weekly"));
            await Shot("10-todo-page");

            // End meeting opens the review; Back returns to the meeting, still running; Done, with every row kept, ends it: the meeting and its banner are gone, and its todos stay: four in the inbox with the seeded one, and the one given "!" in today.
            await deadline.BoundAsync("opening the meeting", () => page.GotoAsync($"{baseUrl}/peck/lists/{ListKey}/meeting"));
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");
            await Click("opening the review", "button:text-is(\"End meeting\")");
            await harness.WaitForVisibleAsync(deadline, ".peck-review-row");
            await Shot("11-review");
            await Click("going back to the meeting", "button[aria-label=\"Back to the meeting\"]");
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-people");
            Assert.Equal(5, (await Read()).GetProperty("notes").GetArrayLength());
            await Click("opening the review again", "button:text-is(\"End meeting\")");
            await Click("pressing Done", "button.peck-review-done");
            await harness.WaitForVisibleAsync(deadline, Today);
            await deadline.BoundAsync("waiting for the banner to go", () => Assertions.Expect(page.Locator(".peck-meeting-banner")).ToHaveCountAsync(0));
            await deadline.BoundAsync("reading the inbox", () => Assertions.Expect(page.Locator(".peck-inbox-banner-count")).ToHaveTextAsync("5"));
            await deadline.BoundAsync("opening /peck/", () => page.GotoAsync($"{baseUrl}/peck/"));
            await harness.WaitForVisibleAsync(deadline, Today);
            await Shot("12-ended");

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
