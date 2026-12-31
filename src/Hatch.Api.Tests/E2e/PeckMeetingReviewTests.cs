using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3008's acceptance, in a real browser: End meeting opens a review that names
/// the meeting, says how long it ran, how many todos it made and how many asks it
/// counted again. Each todo is a row with Keep, Drop and Give, Keep pressed until
/// another is; the asks counted again are listed below with no controls. Back returns
/// to the meeting, still running; Done writes the choices, ends the meeting and opens
/// the list, and Hatch then has the drop, the give and the todos left where the
/// capture put them.
///
/// <para>At 390px on <see cref="DeviceProfile.IPhone14ProChromium"/>, in light and
/// dark, as <see cref="PeckMeetingTests"/> is. The local person is the only member,
/// so Give offers them.</para>
/// </summary>
public class PeckMeetingReviewTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Bar = ".peck-capture-input";

    private const string Seeded = "Price Android work";

    private const string SeedScript = """
        async ([key, title]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return response.status;
          };
          return [await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true }), await call('POST', '/api/lists', { key, name: 'Chores' }), await call('POST', `/api/lists/${key}/todos`, { title })];
        }
        """;

    private const string ReadMemberScript = """
        async ([key]) => {
          const full = await (await fetch(`/api/lists/${key}/full`, { cache: 'no-store' })).json();
          return full.members[0]?.name ?? null;
        }
        """;

    /// <summary>Runs in the page: the review as drawn - its head, each row's buttons, the asks counted again - and what overflows.</summary>
    private const string ReadReviewScript = """
        () => {
          const root = document.scrollingElement;
          const done = document.querySelector('.peck-review-done')?.getBoundingClientRect();
          const again = document.querySelector('.peck-review-again');
          return {
            path: location.pathname,
            name: document.querySelector('.peck-meeting-name')?.textContent ?? null,
            counts: document.querySelector('.peck-meeting-minutes')?.textContent ?? null,
            rows: [...document.querySelectorAll('.peck-review-row')].map((row) => ({
              title: row.querySelector('.peck-meeting-note-title').textContent,
              chips: [...row.querySelectorAll('.peck-capture-chip')].map((c) => c.textContent.trim()),
              buttons: [...row.querySelectorAll('.peck-review-choice')].map((b) => ({ text: b.textContent, pressed: b.getAttribute('aria-pressed') === 'true', height: b.getBoundingClientRect().height })),
            })),
            again: again ? [...again.querySelectorAll('li')].map((li) => ({ title: li.querySelector('.peck-meeting-note-title').textContent, against: li.querySelector('.peck-review-against').textContent, buttons: li.querySelectorAll('button').length })) : [],
            doneHeight: done?.height ?? null,
            doneInView: done ? done.bottom <= window.innerHeight && done.top >= 0 : null,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    private const string ReadHatchScript = """
        async ([key, title]) => {
          const full = await (await fetch(`/api/lists/${key}/full`, { cache: 'no-store' })).json();
          const todo = [...full.open, ...full.closed].find((one) => one.title === title);
          return todo ? { state: todo.state, inInbox: todo.inInbox, assignee: todo.assignee?.name ?? null } : null;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task EndingAMeeting_OpensAReview_AtPhoneWidthInLightAndDark()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        const string name = "PeckMeetingReview";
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
            var member = (await harness.EvaluateAsync<string>(deadline, "reading the member", ReadMemberScript, new object[] { ListKey }))!;
            output.WriteLine($"member: {member}");

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            await harness.SetViewportAsync(deadline, 390, 844);

            var page = harness.Page!;
            async Task<JsonElement> Read() => await harness.EvaluateAsync<JsonElement>(deadline, "reading the review", ReadReviewScript);
            async Task Shot(string label) => output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{name}-{label}")}");
            async Task Click(string phase, string selector) => await deadline.BoundAsync(phase, () => page.Locator(selector).ClickAsync());
            async Task Say(string phase, string line)
            {
                await deadline.BoundAsync(phase, () => page.Locator(Bar).FillAsync(line));
                await deadline.BoundAsync($"{phase}: Enter", () => page.Locator(Bar).PressAsync("Enter"));
            }
            async Task Notes(int count) =>
                await deadline.BoundAsync($"waiting for {count} notes", () => Assertions.Expect(page.Locator(".peck-meeting-note")).ToHaveCountAsync(count));
            // A chip is drawn once its place or person is queued after the todo is made, so it is waited for before it is read.
            async Task Chip(string phase, ILocator row, string text) =>
                await deadline.BoundAsync(phase, () => Assertions.Expect(row.Locator(".peck-capture-chip").Filter(new() { HasText = text })).ToHaveCountAsync(1));
            async Task Dark(Func<Task> look)
            {
                await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
                await look();
                await deadline.BoundAsync("restoring light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            }

            // A meeting with five todos made and one ask counted again.
            await Click("opening the start sheet", "button:text-is(\"Start a meeting\")");
            await deadline.BoundAsync("naming the meeting", () => page.Locator("input[name=meeting]").FillAsync("Fernhill weekly"));
            await Click("starting", "dialog button[type=submit]");
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-name");

            await Say("first line", "Order the compost");
            await Notes(1);
            await Say("second line", "Fix the gate !");
            await Notes(2);
            await Chip("waiting for the today chip on the note", page.Locator(".peck-meeting-note").Nth(1), "today");
            await Say("third line", $"Book the hall >{member.Split(' ')[0]}");
            await Notes(3);
            await Say("fourth line", "Call the plumber");
            await Notes(4);
            await Say("fifth line", "Mend the fence");
            await Notes(5);
            await deadline.BoundAsync("typing the repeat", () => page.Locator(Bar).FillAsync("Price the Android work"));
            await harness.WaitForVisibleAsync(deadline, ".peck-repeat");
            await Click("counting it", ".peck-repeat button:text-is(\"Count it\")");
            await Notes(6);

            // End meeting opens the review, and nothing has changed yet.
            await Click("ending", "button:text-is(\"End meeting\")");
            await harness.WaitForVisibleAsync(deadline, ".peck-review-row");
            await Chip("waiting for the today chip on the review row", page.Locator(".peck-review-row").Nth(1), "today");
            await Chip("waiting for the member chip on the review row", page.Locator(".peck-review-row").Nth(2), member.Split(' ')[0]);
            var review = await Read();
            output.WriteLine($"review: {review}");
            Assert.Equal($"/peck/lists/{ListKey}/meeting/review", review.GetProperty("path").GetString());
            Assert.Equal("Fernhill weekly", review.GetProperty("name").GetString());
            Assert.Matches(@"^\d+ min · 5 todos · 1 asked again$", review.GetProperty("counts").GetString()!);
            var rows = review.GetProperty("rows").EnumerateArray().ToArray();
            Assert.Equal(new[] { "Order the compost", "Fix the gate", "Book the hall", "Call the plumber", "Mend the fence" }, rows.Select(row => row.GetProperty("title").GetString()).ToArray());
            Assert.All(rows, row =>
            {
                var buttons = row.GetProperty("buttons").EnumerateArray().ToArray();
                Assert.Equal(new[] { "Keep", "Drop", "Give" }, buttons.Select(button => button.GetProperty("text").GetString()).ToArray());
                Assert.Equal(new[] { true, false, false }, buttons.Select(button => button.GetProperty("pressed").GetBoolean()).ToArray());
                Assert.All(buttons, button => Assert.True(button.GetProperty("height").GetDouble() >= 44, review.ToString()));
            });
            Assert.Contains(rows[1].GetProperty("chips").EnumerateArray(), chip => chip.GetString()!.Contains("today"));
            Assert.Contains(rows[2].GetProperty("chips").EnumerateArray(), chip => chip.GetString()!.Contains(member.Split(' ')[0]));
            var asked = review.GetProperty("again").EnumerateArray().ToArray();
            Assert.Single(asked);
            Assert.Equal("Price the Android work", asked[0].GetProperty("title").GetString());
            Assert.Equal($"Counted against {Seeded}", asked[0].GetProperty("against").GetString());
            Assert.Equal(0, asked[0].GetProperty("buttons").GetInt32());
            Assert.True(review.GetProperty("doneInView").GetBoolean(), review.ToString());
            Assert.True(review.GetProperty("doneHeight").GetDouble() >= 44, review.ToString());
            Assert.True(review.GetProperty("scroll").GetInt32() <= review.GetProperty("client").GetInt32(), $"the review scrolls sideways at 390px: {review}");
            await Shot("1-review-light");
            await Dark(() => Shot("2-review-dark"));

            // Back returns to the meeting, still running with all six notes.
            await Click("going back", "button[aria-label=\"Back to the meeting\"]");
            await harness.WaitForVisibleAsync(deadline, ".peck-meeting-people");
            Assert.Equal($"/peck/lists/{ListKey}/meeting", await page.EvaluateAsync<string>("() => location.pathname"));
            await Notes(6);

            // The choices: drop one, give another; the rest are left alone.
            await Click("ending again", "button:text-is(\"End meeting\")");
            await harness.WaitForVisibleAsync(deadline, ".peck-review-row");
            await Click("dropping the plumber", ".peck-review-row:has-text(\"Call the plumber\") button:text-is(\"Drop\")");
            await Click("opening Give", ".peck-review-row:has-text(\"Mend the fence\") button:text-is(\"Give\")");
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet[open]");
            await Shot("3-give-sheet-light");
            await Dark(() => Shot("4-give-sheet-dark"));
            await Click("picking the member", $"dialog.peck-sheet[open] button:has-text(\"{member}\")");
            await deadline.BoundAsync("waiting for the sheet to close", () => Assertions.Expect(page.Locator("dialog[open]")).ToHaveCountAsync(0));
            var chosen = await Read();
            output.WriteLine($"review, chosen: {chosen}");
            string Pressed(int at) =>
                string.Join("|", chosen.GetProperty("rows")[at].GetProperty("buttons").EnumerateArray().Where(button => button.GetProperty("pressed").GetBoolean()).Select(button => button.GetProperty("text").GetString()));
            Assert.Equal("Keep", Pressed(0));
            Assert.Equal("Drop", Pressed(3));
            Assert.Equal($"Give · {member}", Pressed(4));
            Assert.True(chosen.GetProperty("scroll").GetInt32() <= chosen.GetProperty("client").GetInt32(), $"the review scrolls sideways at 390px: {chosen}");
            await Shot("5-chosen-light");
            await Dark(() => Shot("6-chosen-dark"));

            // Done ends the meeting and opens the list.
            await Click("pressing Done", "button.peck-review-done");
            await harness.WaitForVisibleAsync(deadline, Today);
            Assert.Equal($"/peck/lists/{ListKey}", await page.EvaluateAsync<string>("() => location.pathname"));
            await deadline.BoundAsync("waiting for the banner to go", () => Assertions.Expect(page.Locator(".peck-meeting-banner")).ToHaveCountAsync(0));
            await deadline.BoundAsync("opening the meeting's address", () => page.GotoAsync($"{baseUrl}/peck/lists/{ListKey}/meeting"));
            await deadline.BoundAsync("reading that none runs", () => Assertions.Expect(page.Locator(".peck-list-notice")).ToContainTextAsync("No meeting is running here."));
            await Shot("7-ended");

            // Hatch has what the review wrote, once the queue is sent, and the rest where the capture put it.
            async Task<JsonElement> Hatch(string title, Func<JsonElement, bool> ready)
            {
                JsonElement todo = default;
                for (var attempt = 0; attempt < 60; attempt++)
                {
                    todo = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, new object[] { ListKey, title });
                    if (todo.ValueKind == JsonValueKind.Object && ready(todo)) break;
                    await Task.Delay(250);
                }

                output.WriteLine($"hatch, {title}: {todo}");
                Assert.Equal(JsonValueKind.Object, todo.ValueKind);
                return todo;
            }

            Assert.Equal("dropped", (await Hatch("Call the plumber", todo => todo.GetProperty("state").GetString() == "dropped")).GetProperty("state").GetString());
            Assert.Equal(member, (await Hatch("Mend the fence", todo => todo.GetProperty("assignee").ValueKind == JsonValueKind.String)).GetProperty("assignee").GetString());
            var kept = await Hatch("Order the compost", todo => todo.GetProperty("state").GetString() == "open");
            Assert.True(kept.GetProperty("inInbox").GetBoolean());
            var today = await Hatch("Fix the gate", todo => todo.GetProperty("state").GetString() == "open");
            Assert.False(today.GetProperty("inInbox").GetBoolean());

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
