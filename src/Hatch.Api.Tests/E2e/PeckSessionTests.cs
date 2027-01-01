using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3247's Peck acceptance, in a real browser: a session of its own at <c>/peck/time/{id}</c>. Opened from the Time
/// page, it holds the day, the start, the end, the length as typed, the hours as Hatch last saved them, the purpose and
/// every note. Changing the start moves Length as it is typed and Hours when Save lands; an overlap is refused with
/// Hatch's sentence beside the start and keeps what was typed; a note is edited, deleted and added; the whole session
/// is deleted after one question that counts its notes, and the person lands on Time. A reload on the page's address
/// shows the same page. A running session's end is read-only until Clock out, and the card that follows Clock out takes
/// the purpose, which the Time page then shows. Drawn at 390 and 1280 pixels, light and dark; the shots are left in the
/// case's artifact directory.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckTimeTests"/> does.</para>
/// </summary>
public class PeckSessionTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "SESS";

    private const string SeedListScript = """
        async ([key]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          return [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
        }
        """;

    /// <summary>
    /// Runs in the page. Two ended sessions today: one from 300 to 240 minutes ago, and one from 200 to 140 minutes ago with
    /// two notes. With <c>runningOnly</c>, one session that began 30 minutes ago and is still running. Every moment is a
    /// whole number of minutes before one fixed base, the clock floored to the minute once, so a session's length is exact
    /// and the case can work out every time it expects from the same base, which the script returns.
    /// </summary>
    private const string SeedSessionsScript = """
        async ([runningOnly]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const base = Math.floor(Date.now() / 60000) * 60000;
          const ago = (minutes) => new Date(base - minutes * 60000).toISOString();
          const statuses = [];
          if (runningOnly) {
            statuses.push((await call('POST', '/api/me/work-sessions/clock-in', { startedAt: ago(30) })).status);
            return { statuses, id: null, base };
          }
          statuses.push((await call('POST', '/api/me/work-sessions/clock-in', { startedAt: ago(300) })).status);
          statuses.push((await call('POST', '/api/me/work-sessions/clock-out', { endedAt: ago(240) })).status);
          const second = await call('POST', '/api/me/work-sessions/clock-in', { startedAt: ago(200) });
          statuses.push(second.status);
          const id = second.json.session.id;
          const note = async (minutes, text) => statuses.push((await call('POST', `/api/me/work-sessions/${id}/entries`, { id: crypto.randomUUID(), text, at: ago(minutes) })).status);
          await note(190, 'First note');
          await note(160, 'Second note');
          statuses.push((await call('POST', '/api/me/work-sessions/clock-out', { endedAt: ago(140) })).status);
          return { statuses, id, base };
        }
        """;

    /// <summary>
    /// Runs in the page: a moment some minutes before the seed's base (milliseconds), as a <c>datetime-local</c> box holds it.
    /// </summary>
    private const string LocalAgoScript = """
        ([baseMs, minutes]) => {
          const at = new Date(baseMs - minutes * 60000);
          const two = (n) => String(n).padStart(2, '0');
          return `${at.getFullYear()}-${two(at.getMonth() + 1)}-${two(at.getDate())}T${two(at.getHours())}:${two(at.getMinutes())}`;
        }
        """;

    /// <summary>Runs in the page: what the session's page is, as a person sees it.</summary>
    private const string ReadScript = """
        () => {
          const root = document.scrollingElement;
          const text = (el) => el?.textContent.trim() ?? null;
          // A control marked aria-hidden is not one a person reaches: the note form's file input hides behind the labelled Attach button, which is checked instead.
          const reached = (el) => !el.closest('[aria-hidden=true]');
          const small = [...document.querySelectorAll('.peck-session-page button, .peck-session-page a, .peck-session-page input, .peck-session-page textarea, .peck-time-masthead button, .peck-todo-back, .peck-clocked-in-line, .peck-session-ended button, .peck-session-ended input')]
            .filter((el) => reached(el) && el.getBoundingClientRect().height > 0 && el.getBoundingClientRect().height < 43.5)
            .map((el) => `${el.className || el.tagName}: ${el.getBoundingClientRect().height}`);
          const unlabelled = [...document.querySelectorAll('.peck-session-page input, .peck-session-page textarea')]
            .filter((el) => reached(el) && (!el.labels || el.labels.length === 0))
            .map((el) => el.id || el.tagName);
          return {
            path: location.pathname + location.search,
            scroll: root.scrollWidth,
            client: root.clientWidth,
            small,
            unlabelled,
            heading: text(document.querySelector('.peck-time-masthead h1')),
            start: document.querySelector('#peck-session-start')?.value ?? null,
            end: document.querySelector('#peck-session-end')?.value ?? null,
            purpose: document.querySelector('#peck-session-purpose')?.value ?? null,
            length: text(document.querySelector('[data-testid=session-length]')),
            hours: text(document.querySelector('[data-testid=session-hours]')),
            fixed: text(document.querySelector('.peck-session-fixed')),
            saved: text(document.querySelector('.peck-session-form [role=status]')),
            alerts: [...document.querySelectorAll('.peck-session-form [role=alert]')].map((a) => ({ text: text(a), field: a.closest('.peck-session-field')?.querySelector('input')?.id ?? null })),
            notes: [...document.querySelectorAll('.peck-session-notes li.peck-note')].map((n) => text(n.querySelector('.peck-note-text'))),
            confirm: text(document.querySelector('.peck-session-confirm p')),
            card: text(document.querySelector('.peck-session-ended')),
            timeSessions: document.querySelectorAll('.peck-time-session').length,
            timePurposes: [...document.querySelectorAll('.peck-time-purpose')].map((p) => text(p)),
          };
        }
        """;

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);

    private async Task<string> LocalAgoAsync(E2eHarness harness, Deadline deadline, long baseMs, int minutes) =>
        await harness.EvaluateAsync<string>(deadline, "working out a time", LocalAgoScript, new object[] { baseMs, minutes });

    private async Task ShotsAsync(E2eHarness harness, Deadline deadline, string name, bool computer = true)
    {
        var page = harness.Page!;
        foreach (var (width, height, label) in computer ? new[] { (390, 844, "390"), (1280, 900, "1280") } : new[] { (390, 844, "390") })
        {
            await harness.SetViewportAsync(deadline, width, height);
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("emulating the scheme", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await deadline.BoundAsync("letting it draw", () => page.WaitForTimeoutAsync(150));
                var read = await ReadAsync(harness, deadline);
                Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"{name} scrolls sideways at {label} {scheme}: {read}");
                Assert.True(read.GetProperty("small").GetArrayLength() == 0, $"{name} has a control under 44px at {label} {scheme}: {read}");
                Assert.True(read.GetProperty("unlabelled").GetArrayLength() == 0, $"{name} has a box with no label at {label} {scheme}: {read}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-session-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    private async Task<(E2eHarness Harness, Deadline Deadline, IPage Page, long Base)> StartAsync(string name, bool runningOnly = false)
    {
        // The seed reaches back five hours from now and the page shows this month, so in the first hours of a month the
        // sessions fall in the month before and the cases cannot read what they expect.
        Skip.If(DateTime.Now < new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1).AddHours(6), "the seeded sessions reach back before this month began");
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(File.Exists(E2eHarness.PeckBundleIndex()), "build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");
        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);

        // Every session is seeded some hours ago and looked for in this month.
        await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}", timezoneId: E2eHarness.MiddayZone());
        var page = harness.Page!;
        await harness.WaitForVisibleAsync(deadline, "h1:text-is(\"Today\")");
        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedListScript, new object[] { ListKey });
        Assert.All(seeded.EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));
        await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
        await harness.SetViewportAsync(deadline, 390, 844);

        var made = await harness.EvaluateAsync<JsonElement>(deadline, "making the sessions", SeedSessionsScript, new object[] { runningOnly });
        Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, made.ToString()));
        await deadline.BoundAsync("reloading", () => page.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, "section.peck-clocked-in, .peck-list-links");
        return (harness, deadline, page, made.GetProperty("base").GetInt64());
    }

    private static async Task EndAsync(E2eHarness harness, Exception? failure)
    {
        if (failure is not null) harness.Fail();
        await harness.DisposeAsync();
    }

    private static ILocator NoteRow(IPage page, string text) => page.Locator("li.peck-note", new() { HasText = text });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ASessionsPage_ChangesTheStart_RefusesAnOverlapByTheField_EditsNotes_AndDeletes_AtPhoneAndComputerWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page, baseMs) = await StartAsync("PeckSession");
        Exception? failure = null;
        try
        {
            // The way in: the time line of a session on the Time page is a link to its page.
            await harness.GoToAsync(deadline, "/peck/time");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await deadline.BoundAsync("waiting for the sessions", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));
            // Newest first: the session with the notes is the first.
            await deadline.BoundAsync("opening the session", () => page.Locator(".peck-time-open").First.ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time/*");
            await harness.WaitForVisibleAsync(deadline, "#peck-session-start");
            var sessionPath = new Uri(page.Url).AbsolutePath;

            var opened = await ReadAsync(harness, deadline);
            output.WriteLine($"opened: {opened}");
            Assert.Matches(@"^\w{3} \d+ \w{3}$", opened.GetProperty("heading").GetString()!);
            Assert.Equal("1:00", opened.GetProperty("length").GetString());
            Assert.Equal("1.00 h", opened.GetProperty("hours").GetString());
            Assert.Equal(await LocalAgoAsync(harness, deadline, baseMs, 200), opened.GetProperty("start").GetString());
            Assert.Equal(new[] { "First note", "Second note" }, opened.GetProperty("notes").EnumerateArray().Select(n => n.GetString()).ToArray());
            Assert.Equal("", opened.GetProperty("purpose").GetString());
            await ShotsAsync(harness, deadline, "1-ended");

            // A reload on the page's own address shows the same page.
            await deadline.BoundAsync("reloading the page", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, "#peck-session-start");
            Assert.Equal(sessionPath, new Uri(page.Url).AbsolutePath);
            Assert.Equal(2, (await ReadAsync(harness, deadline)).GetProperty("notes").GetArrayLength());

            // The start moved back 30 minutes: Length moves as it is typed, Hours wait for Save.
            var earlier = await LocalAgoAsync(harness, deadline, baseMs, 230);
            await deadline.BoundAsync("typing a start", () => page.Locator("#peck-session-start").FillAsync(earlier));
            var typed = await ReadAsync(harness, deadline);
            Assert.Equal("1:30", typed.GetProperty("length").GetString());
            Assert.Equal("1.00 h", typed.GetProperty("hours").GetString());

            // Into the session before it: refused with Hatch's sentence by the start, and the typed value stays.
            var overlap = await LocalAgoAsync(harness, deadline, baseMs, 270);
            await deadline.BoundAsync("typing an overlapping start", () => page.Locator("#peck-session-start").FillAsync(overlap));
            await deadline.BoundAsync("pressing Save", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).First.ClickAsync());
            await deadline.BoundAsync("reading the refusal", () => Assertions.Expect(page.Locator(".peck-session-form [role=alert]")).ToBeVisibleAsync());
            var refused = await ReadAsync(harness, deadline);
            output.WriteLine($"refused: {refused}");
            var alert = refused.GetProperty("alerts")[0];
            Assert.Equal("peck-session-start", alert.GetProperty("field").GetString());
            Assert.False(string.IsNullOrWhiteSpace(alert.GetProperty("text").GetString()));
            Assert.Equal(overlap, refused.GetProperty("start").GetString());
            await ShotsAsync(harness, deadline, "2-refused");

            // A start that is clear of it saves; Hours move to what Hatch holds.
            await deadline.BoundAsync("typing a clear start", () => page.Locator("#peck-session-start").FillAsync(earlier));
            await deadline.BoundAsync("saving it", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).First.ClickAsync());
            await deadline.BoundAsync("reading Saved", () => Assertions.Expect(page.Locator(".peck-session-form [role=status]")).ToHaveTextAsync("Saved."));
            var saved = await ReadAsync(harness, deadline);
            Assert.Equal(0, saved.GetProperty("alerts").GetArrayLength());
            Assert.Matches(@"^1\.5\d h$", saved.GetProperty("hours").GetString()!);
            Assert.Equal("1:30", saved.GetProperty("length").GetString());
            Assert.Equal(earlier, saved.GetProperty("start").GetString());

            // Edit a note: its text, then the list shows it in place.
            await deadline.BoundAsync("editing a note", () => NoteRow(page, "First note").GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync());
            await deadline.BoundAsync("typing the note", () => page.Locator("form[aria-label=\"Change this note\"] textarea").FillAsync("First note, reworded"));
            await ShotsAsync(harness, deadline, "3-editing-a-note", computer: false);
            await deadline.BoundAsync("saving the note", () => page.Locator("form[aria-label=\"Change this note\"]").GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the note", () => Assertions.Expect(NoteRow(page, "First note, reworded")).ToBeVisibleAsync());

            // Delete a note: it asks once, and Keep leaves it.
            await deadline.BoundAsync("asking to delete a note", () => NoteRow(page, "Second note").GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the question", () => Assertions.Expect(page.GetByText("Delete this note?")).ToBeVisibleAsync());
            await deadline.BoundAsync("keeping it", () => NoteRow(page, "Second note").GetByRole(AriaRole.Button, new() { Name = "Keep", Exact = true }).ClickAsync());
            Assert.Equal(2, (await ReadAsync(harness, deadline)).GetProperty("notes").GetArrayLength());
            await deadline.BoundAsync("asking again", () => NoteRow(page, "Second note").GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync());
            await deadline.BoundAsync("deleting it", () => NoteRow(page, "Second note").GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for it to go", () => Assertions.Expect(NoteRow(page, "Second note")).ToHaveCountAsync(0));

            // Add a note: the form opens at the session's end, and the note joins the list.
            await deadline.BoundAsync("opening Add a note", () => page.GetByRole(AriaRole.Button, new() { Name = "Add a note", Exact = true }).ClickAsync());
            await deadline.BoundAsync("typing a new note", () => page.Locator("form[aria-label=\"Add a note\"] textarea").FillAsync("Added afterwards"));
            await deadline.BoundAsync("saving the new note", () => page.Locator("form[aria-label=\"Add a note\"]").GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the new note", () => Assertions.Expect(NoteRow(page, "Added afterwards")).ToBeVisibleAsync());
            Assert.Equal(new[] { "First note, reworded", "Added afterwards" }, (await ReadAsync(harness, deadline)).GetProperty("notes").EnumerateArray().Select(n => n.GetString()).ToArray());

            // The purpose, and the Time page shows it.
            await deadline.BoundAsync("typing a purpose", () => page.Locator("#peck-session-purpose").FillAsync("Writing the plan"));
            await deadline.BoundAsync("saving the purpose", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).First.ClickAsync());
            await deadline.BoundAsync("reading Saved", () => Assertions.Expect(page.Locator(".peck-session-form [role=status]")).ToHaveTextAsync("Saved."));
            await ShotsAsync(harness, deadline, "4-changed");
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await deadline.BoundAsync("reading the purpose on Time", () => Assertions.Expect(page.Locator(".peck-time-purpose")).ToHaveTextAsync("Writing the plan"));

            // Delete the session: one question that counts its notes, then Time without it.
            await deadline.BoundAsync("opening it again", () => page.Locator(".peck-time-open").First.ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "#peck-session-start");
            await deadline.BoundAsync("pressing Delete session", () => page.GetByRole(AriaRole.Button, new() { Name = "Delete session", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the question", () => Assertions.Expect(page.Locator(".peck-session-confirm p")).ToHaveTextAsync("Delete this session and its 2 notes?"));
            await ShotsAsync(harness, deadline, "5-delete-asks");
            await deadline.BoundAsync("keeping it", () => page.GetByRole(AriaRole.Button, new() { Name = "Keep", Exact = true }).ClickAsync());
            await deadline.BoundAsync("asking again", () => page.GetByRole(AriaRole.Button, new() { Name = "Delete session", Exact = true }).ClickAsync());
            await deadline.BoundAsync("deleting", () => page.Locator(".peck-session-confirm").GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await deadline.BoundAsync("reading Time", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(1));

            // The address of a session that is gone says so, and the way back.
            await harness.GoToAsync(deadline, sessionPath);
            await deadline.BoundAsync("reading the missing session", () => Assertions.Expect(page.GetByText("Hatch has no such session.")).ToBeVisibleAsync());

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ARunningSessionsPage_KeepsItsEndForClockOut_AndTheCardsPurposeShowsOnTime()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page, baseMs) = await StartAsync("PeckSessionRunning", runningOnly: true);
        Exception? failure = null;
        try
        {
            await harness.GoToAsync(deadline, "/peck/time");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await deadline.BoundAsync("waiting for the session", () => Assertions.Expect(page.Locator(".peck-time-session--running")).ToHaveCountAsync(1));
            await deadline.BoundAsync("opening the running session", () => page.Locator(".peck-time-session--running .peck-time-open").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "#peck-session-start");

            // Its start changes; its end is set by Clock out, so there is no box for it.
            var running = await ReadAsync(harness, deadline);
            output.WriteLine($"running: {running}");
            Assert.Equal("Running. Its end is set by Clock out.", running.GetProperty("fixed").GetString());
            Assert.Equal(JsonValueKind.Null, running.GetProperty("end").ValueKind);
            Assert.Equal(JsonValueKind.Null, running.GetProperty("hours").ValueKind);
            Assert.Matches(@"^0:[23]\d$", running.GetProperty("length").GetString()!);
            await ShotsAsync(harness, deadline, "6-running");

            var earlier = await LocalAgoAsync(harness, deadline, baseMs, 45);
            await deadline.BoundAsync("typing a start", () => page.Locator("#peck-session-start").FillAsync(earlier));
            await deadline.BoundAsync("saving it", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).First.ClickAsync());
            await deadline.BoundAsync("reading Saved", () => Assertions.Expect(page.Locator(".peck-session-form [role=status]")).ToHaveTextAsync("Saved."));
            Assert.Matches(@"^0:4\d$", (await ReadAsync(harness, deadline)).GetProperty("length").GetString()!);

            // Clock out in the bar: the page turns into an ended session's, with an end box and its hours.
            await deadline.BoundAsync("clocking out", () => page.Locator("section.peck-clocked-in").GetByRole(AriaRole.Button, new() { Name = "Clock out", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "#peck-session-end");
            var ended = await ReadAsync(harness, deadline);
            output.WriteLine($"ended: {ended}");
            Assert.Equal(JsonValueKind.Null, ended.GetProperty("fixed").ValueKind);
            Assert.Matches(@"^0\.\d\d h$", ended.GetProperty("hours").GetString()!);
            Assert.Contains("Clocked out", ended.GetProperty("card").GetString());

            // The card asks what it was for; what is saved shows on the card, and on the Time page.
            await deadline.BoundAsync("typing a purpose on the card", () => page.Locator(".peck-session-ended input[type=text]").FillAsync("Reviewing the plan"));
            await ShotsAsync(harness, deadline, "7-card");
            await deadline.BoundAsync("saving it", () => page.Locator(".peck-session-ended").GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the saved line", () => Assertions.Expect(page.Locator(".peck-session-ended-purpose")).ToHaveTextAsync("For: Reviewing the plan"));
            await deadline.BoundAsync("pressing Done", () => page.Locator(".peck-session-ended").GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync());

            await harness.ClickAsync(deadline, ".peck-todo-back");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await deadline.BoundAsync("reading the purpose on Time", () => Assertions.Expect(page.Locator(".peck-time-purpose")).ToHaveTextAsync("Reviewing the plan"));

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }
}
