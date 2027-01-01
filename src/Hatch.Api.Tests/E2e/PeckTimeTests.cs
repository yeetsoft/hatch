using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3246's acceptance, in a real browser: <c>/peck/time</c> lists the person's work sessions a month at a time.
/// This month has a running session, listed first and in no total, and an ended one with two notes, one long and folded
/// behind Show more. The month before has a session that crosses midnight, listed under the day it started. A month
/// with none says so and offers Clock in, with no signal the page says so and keeps the month control, and Time is
/// reached from a list's masthead, from the bar, and from the page's address. Drawn at 390 and 1280 pixels, light and
/// dark; the shots are left in the case's artifact directory.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckNoteTests"/> does. The past sessions are made
/// by clocking in and out and then moving them with <c>PATCH</c>, which has no limit on how far back a session may be.</para>
/// </summary>
public class PeckTimeTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "TIME";

    private const string Bar = "section.peck-clocked-in";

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
    /// Runs in the page. Two sessions in the month before (the 10th, and a 23:00 to 01:00 across the 12th and 13th, local),
    /// then one that ended an hour ago with two notes, then one running now. Answers the statuses, and the month before as
    /// <c>YYYY-MM</c>.
    /// </summary>
    private const string SeedSessionsScript = """
        async ([long]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const now = new Date();
          const ago = (minutes) => new Date(now.getTime() - minutes * 60000).toISOString();
          const statuses = [];
          const before = new Date(now.getFullYear(), now.getMonth() - 1, 1);
          const at = (day, hours, minutes) => new Date(before.getFullYear(), before.getMonth(), day, hours, minutes).toISOString();

          const past = async (start, end, offsetMinutes) => {
            const made = await call('POST', '/api/me/work-sessions/clock-in', { startedAt: ago(offsetMinutes) });
            statuses.push(made.status);
            statuses.push((await call('POST', '/api/me/work-sessions/clock-out', { endedAt: ago(offsetMinutes - 30) })).status);
            statuses.push((await call('PATCH', `/api/me/work-sessions/${made.json.session.id}`, { startedAt: start, endedAt: end })).status);
          };
          await past(at(10, 9, 0), at(10, 11, 30), 1400);
          await past(at(12, 23, 0), at(13, 1, 0), 1300);

          const started = await call('POST', '/api/me/work-sessions/clock-in', { startedAt: ago(180) });
          statuses.push(started.status);
          const note = async (minutes, text) => statuses.push((await call('POST', `/api/me/work-sessions/${started.json.session.id}/entries`, { id: crypto.randomUUID(), text, at: ago(minutes) })).status);
          await note(150, 'Fixed the **login** bug');
          await note(120, long);
          statuses.push((await call('POST', '/api/me/work-sessions/clock-out', { endedAt: ago(60) })).status);
          statuses.push((await call('POST', '/api/me/work-sessions/clock-in', {})).status);
          return { statuses, month: `${before.getFullYear()}-${String(before.getMonth() + 1).padStart(2, '0')}` };
        }
        """;

    /// <summary>Runs in the page: what the Time page is, as a person sees it.</summary>
    private const string ReadScript = """
        () => {
          const root = document.scrollingElement;
          const small = [...document.querySelectorAll('.peck-time-masthead button, .peck-time-masthead a, .peck-time-page button, .peck-time-page .peck-button, .peck-todo-back, .peck-clocked-in-line')]
            .filter((el) => el.getBoundingClientRect().height < 43.5)
            .map((el) => `${el.className}: ${el.getBoundingClientRect().height}`);
          const text = (el) => el?.textContent.trim() ?? null;
          return {
            path: location.pathname + location.search,
            scroll: root.scrollWidth,
            client: root.clientWidth,
            small,
            heading: text(document.querySelector('.peck-time-masthead h1')),
            total: text(document.querySelector('.peck-time-total')),
            days: [...document.querySelectorAll('.peck-time-day')].map((d) => ({
              head: text(d.querySelector('h2')),
              sessions: [...d.querySelectorAll('.peck-time-session')].map((s) => ({
                line: text(s.querySelector('.peck-time-line')),
                running: s.classList.contains('peck-time-session--running'),
                notes: [...s.querySelectorAll('.peck-time-note')].map((n) => ({
                  time: text(n.querySelector('time')),
                  html: n.querySelector('.peck-note-text')?.innerHTML ?? null,
                  folded: n.querySelector('.peck-note-text')?.classList.contains('peck-time-note-text--folded') ?? false,
                  fold: text(n.querySelector('.peck-time-fold')),
                  expanded: n.querySelector('.peck-time-fold')?.getAttribute('aria-expanded') ?? null,
                  height: n.querySelector('.peck-note-text')?.getBoundingClientRect().height ?? 0,
                })),
              })),
            })),
            steps: [...document.querySelectorAll('.peck-time-step')].map((b) => ({ label: b.getAttribute('aria-label'), disabled: b.disabled })),
            clockIn: [...document.querySelectorAll('.peck-clock-in-button')].map((b) => b.textContent.trim()),
            waiting: text(document.querySelector('.peck-time-waiting')),
            empty: text(document.querySelector('.peck-time-empty p')),
          };
        }
        """;

    private const string LongNote =
        "Went through the **whole** migration plan and found three problems.\n\n" +
        "- the first one is that `nothing_has_a_break_in_it_at_all_so_this_word_is_very_long_indeed_and_must_wrap` runs wide\n" +
        "- the second is a link: https://example.com/a/very/long/address/that/goes/on/and/on/and/on/and/on/and/on/and/on\n" +
        "- the third is <script>alert(1)</script> left in by hand\n\n" +
        "Then wrote it all up for the review, with every step spelled out, so that the next person to read it has no questions " +
        "and does not need to ask me what I meant by any of it, which is the point of writing it down in the first place.";

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);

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
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-time-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    private async Task<(E2eHarness Harness, Deadline Deadline, IPage Page, string Before)> StartAsync(string name, bool sessions = true)
    {
        // The seed reaches back three hours from now and the page shows this month, so in the first hours of a month the
        // sessions fall in the month before and the cases cannot read what they expect.
        if (sessions) Skip.If(DateTime.Now < new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1).AddHours(6), "the seeded sessions reach back before this month began");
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

        var before = "";
        if (sessions)
        {
            var made = await harness.EvaluateAsync<JsonElement>(deadline, "making the sessions", SeedSessionsScript, new object[] { LongNote });
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, made.ToString()));
            before = made.GetProperty("month").GetString()!;
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Bar);
        }

        return (harness, deadline, page, before);
    }

    private static async Task EndAsync(E2eHarness harness, Exception? failure)
    {
        if (failure is not null) harness.Fail();
        await harness.DisposeAsync();
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheTimePage_ListsThisMonthAndTheMonthBefore_AtPhoneAndComputerWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page, before) = await StartAsync("PeckTime");
        Exception? failure = null;
        try
        {
            // The way in: Time stands in the list's masthead, and pressing the time on the bar opens it too.
            await harness.WaitForVisibleAsync(deadline, ".peck-list-links a:text-is(\"Time\")");
            await harness.ClickAsync(deadline, ".peck-list-links a:text-is(\"Time\")");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await harness.WaitForVisibleAsync(deadline, ".peck-time-session");

            var month = await ReadAsync(harness, deadline);
            output.WriteLine($"this month: {month}");
            var days = month.GetProperty("days").EnumerateArray().ToList();
            var running = days[0].GetProperty("sessions")[0];
            Assert.True(running.GetProperty("running").GetBoolean());
            Assert.Matches(@"^\d\d:\d\d · Running · \d+h \d+m so far$", running.GetProperty("line").GetString()!);
            var all = days.SelectMany(d => d.GetProperty("sessions").EnumerateArray()).ToList();
            Assert.Equal(2, all.Count);
            var ended = all[1];
            Assert.Matches(@"^\d\d:\d\d–\d\d:\d\d · 2\.00 h$", ended.GetProperty("line").GetString()!);

            // The running session is in the count and in no total.
            Assert.Equal("2.00 h · 2 sessions", month.GetProperty("total").GetString());
            Assert.Equal(2, month.GetProperty("steps").GetArrayLength());
            Assert.True(month.GetProperty("steps")[1].GetProperty("disabled").GetBoolean());
            Assert.Equal(0, month.GetProperty("clockIn").GetArrayLength());

            // Two notes in order, the markdown drawn and the script gone; the long one is folded behind Show more.
            var notes = ended.GetProperty("notes").EnumerateArray().ToList();
            Assert.Equal(2, notes.Count);
            Assert.Contains("<strong>login</strong>", notes[0].GetProperty("html").GetString());
            Assert.False(notes[0].GetProperty("folded").GetBoolean());
            Assert.DoesNotContain("<script", notes[1].GetProperty("html").GetString());
            Assert.True(notes[1].GetProperty("folded").GetBoolean());
            Assert.Equal("Show more", notes[1].GetProperty("fold").GetString());
            Assert.Equal("false", notes[1].GetProperty("expanded").GetString());
            await ShotsAsync(harness, deadline, "1-this-month");

            await deadline.BoundAsync("opening the long note", () => page.GetByRole(AriaRole.Button, new() { Name = "Show more", Exact = true }).ClickAsync());
            var open = (await ReadAsync(harness, deadline)).GetProperty("days").EnumerateArray().SelectMany(d => d.GetProperty("sessions").EnumerateArray()).ToList()[1].GetProperty("notes")[1];
            Assert.False(open.GetProperty("folded").GetBoolean());
            Assert.Equal("Show less", open.GetProperty("fold").GetString());
            Assert.Equal("true", open.GetProperty("expanded").GetString());
            Assert.True(open.GetProperty("height").GetDouble() > notes[1].GetProperty("height").GetDouble());
            await ShotsAsync(harness, deadline, "2-long-note-open", computer: false);
            await deadline.BoundAsync("folding it again", () => page.GetByRole(AriaRole.Button, new() { Name = "Show less", Exact = true }).ClickAsync());

            // The month before: the previous-month control moves there, the address keeps it, and a reload shows the same.
            await deadline.BoundAsync("moving to the month before", () => page.Locator(".peck-time-step").First.ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, $"**/peck/time?month={before}");
            await deadline.BoundAsync("reading the month before", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));
            var earlier = await ReadAsync(harness, deadline);
            output.WriteLine($"the month before: {earlier}");
            var earlierDays = earlier.GetProperty("days").EnumerateArray().ToList();
            Assert.Equal(2, earlierDays.Count);
            // Newest day first: the 12th, whose session crosses midnight, is above the 10th.
            // The month before January is last year's, and its days say so.
            var year = before.EndsWith("-12", StringComparison.Ordinal) ? $" {before[..4]}" : "";
            Assert.Matches($@"^\w{{3}} 12 \w{{3}}{year}2\.00 h$", earlierDays[0].GetProperty("head").GetString()!);
            Assert.Matches(@"^23:00–13 \w{3} 01:00 · 2\.00 h$", earlierDays[0].GetProperty("sessions")[0].GetProperty("line").GetString()!);
            Assert.Equal("09:00–11:30 · 2.50 h", earlierDays[1].GetProperty("sessions")[0].GetProperty("line").GetString());
            Assert.Matches($@"^\w{{3}} 10 \w{{3}}{year}2\.50 h$", earlierDays[1].GetProperty("head").GetString()!);
            Assert.Equal("4.50 h · 2 sessions", earlier.GetProperty("total").GetString());
            Assert.False(earlier.GetProperty("steps")[1].GetProperty("disabled").GetBoolean());
            await ShotsAsync(harness, deadline, "3-month-before");

            await deadline.BoundAsync("reloading the month before", () => page.ReloadAsync());
            await deadline.BoundAsync("reading it after a reload", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));
            Assert.EndsWith($"/peck/time?month={before}", (await ReadAsync(harness, deadline)).GetProperty("path").GetString());

            // Forward again, then Back to the list; the bar's time opens the page from the list.
            await deadline.BoundAsync("moving forward", () => page.Locator(".peck-time-step").Nth(1).ClickAsync());
            await deadline.BoundAsync("reading this month", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-clocked-in-line");
            await harness.ClickAsync(deadline, ".peck-clocked-in-line");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await harness.WaitForVisibleAsync(deadline, ".peck-time-session");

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
    public async Task TheTimePage_SaysAMonthWithNoSessionIsEmpty_AndOffersClockIn()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page, _) = await StartAsync("PeckTimeEmpty", sessions: false);
        Exception? failure = null;
        try
        {
            // No address month: the page puts this month in, and with nothing kept says so and offers Clock in, once.
            await harness.GoToAsync(deadline, "/peck/time");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*");
            await deadline.BoundAsync("reading the empty month", () => Assertions.Expect(page.Locator(".peck-time-empty")).ToBeVisibleAsync());
            var read = await ReadAsync(harness, deadline);
            output.WriteLine($"empty: {read}");
            Assert.StartsWith("You kept no sessions in", read.GetProperty("empty").GetString());
            Assert.Equal(new[] { "Clock in" }, read.GetProperty("clockIn").EnumerateArray().Select(b => b.GetString()).ToArray());
            Assert.Equal("0.00 h · 0 sessions", read.GetProperty("total").GetString());
            await ShotsAsync(harness, deadline, "4-empty-month");

            // Clock in from the page: the running session is drawn at once.
            await deadline.BoundAsync("clocking in", () => page.GetByRole(AriaRole.Button, new() { Name = "Clock in", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the running session", () => Assertions.Expect(page.Locator(".peck-time-session--running")).ToHaveCountAsync(1));
            Assert.Equal("0.00 h · 1 session", (await ReadAsync(harness, deadline)).GetProperty("total").GetString());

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
    public async Task TheTimePage_NeedsSignal_KeepsTheMonthControl_AndReadsAgainWhenSignalReturns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page, _) = await StartAsync("PeckTimeOffline");
        Exception? failure = null;
        try
        {
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await harness.GoToAsync(deadline, "/peck/time");
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(page.GetByText("Time needs signal. It reads again when signal returns.")).ToBeVisibleAsync());
            var read = await ReadAsync(harness, deadline);
            output.WriteLine($"offline: {read}");
            Assert.Equal(2, read.GetProperty("steps").GetArrayLength());
            await deadline.BoundAsync("reading Try again", () => Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Try again", Exact = true })).ToBeVisibleAsync());
            await ShotsAsync(harness, deadline, "5-no-signal");

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("reading the sessions again", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));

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
