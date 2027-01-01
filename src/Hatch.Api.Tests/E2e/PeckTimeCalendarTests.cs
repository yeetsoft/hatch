using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Globalization;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3250's acceptance, in a real browser: the Time page's second view, <c>?view=calendar</c>. The month before has a
/// day with five sessions (three shown, then <c>+2 more</c>), a session that crosses midnight, and a lone one; this month
/// has one running now. Checked at a computer's width: the grid, its order, its links, the arrow keys, the spoken labels
/// and the way <c>+2 more</c> opens the list at that day. Checked at 390 pixels: a day's count and total, and pressing a
/// day to list its sessions under the grid. Drawn at 390 and 1280 pixels, light and dark; the shots are left in the
/// case's artifact directory.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckTimeTests"/> does.</para>
/// </summary>
public class PeckTimeCalendarTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "CAL";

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
    /// Runs in the page. Seven sessions in the month before (five on the 10th, one 23:00 to 01:00 across the 12th and 13th,
    /// one on the 20th), then one running now. Answers the statuses and the month before as <c>YYYY-MM</c>.
    /// </summary>
    private const string SeedSessionsScript = """
        async () => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const now = new Date();
          const ago = (minutes) => new Date(now.getTime() - minutes * 60000).toISOString();
          const statuses = [];
          const before = new Date(now.getFullYear(), now.getMonth() - 1, 1);
          const at = (day, hours, minutes) => new Date(before.getFullYear(), before.getMonth(), day, hours, minutes).toISOString();

          let offset = 1400;
          const past = async (start, end) => {
            const made = await call('POST', '/api/me/work-sessions/clock-in', { startedAt: ago(offset) });
            statuses.push(made.status);
            statuses.push((await call('POST', '/api/me/work-sessions/clock-out', { endedAt: ago(offset - 30) })).status);
            statuses.push((await call('PATCH', `/api/me/work-sessions/${made.json.session.id}`, { startedAt: start, endedAt: end })).status);
            offset -= 60;
          };
          for (const [hours, minutes, endHours, endMinutes] of [[9, 0, 9, 30], [10, 0, 11, 30], [13, 0, 14, 0], [15, 0, 15, 45], [16, 30, 17, 0]]) {
            await past(at(10, hours, minutes), at(10, endHours, endMinutes));
          }
          await past(at(12, 23, 0), at(13, 1, 0));
          await past(at(20, 9, 0), at(20, 11, 30));

          statuses.push((await call('POST', '/api/me/work-sessions/clock-in', {})).status);
          return { statuses, month: `${before.getFullYear()}-${String(before.getMonth() + 1).padStart(2, '0')}` };
        }
        """;

    /// <summary>Runs in the page: what the calendar is, as a person sees it.</summary>
    private const string ReadScript = """
        () => {
          const root = document.scrollingElement;
          const small = [...document.querySelectorAll('.peck-time-masthead button, .peck-time-masthead a, .peck-time-page button, .peck-time-page a, .peck-time-page .peck-button, .peck-todo-back')]
            .filter((el) => el.getBoundingClientRect().height < 43.5)
            .map((el) => `${el.className}: ${el.getBoundingClientRect().height}`);
          const text = (el) => el?.textContent.trim() ?? null;
          const cells = [...document.querySelectorAll('[role=gridcell][data-day]')];
          return {
            path: location.pathname + location.search,
            scroll: root.scrollWidth,
            client: root.clientWidth,
            small,
            grid: document.querySelector('[role=grid]')?.getAttribute('aria-label') ?? null,
            columns: [...document.querySelectorAll('[role=columnheader]')].map(text),
            rows: document.querySelectorAll('[role=grid] [role=row]').length,
            inMonth: cells.length,
            outside: document.querySelectorAll('.peck-cal-day--outside').length,
            outsideHolds: [...document.querySelectorAll('.peck-cal-day--outside')].filter((c) => c.textContent.trim() !== '' || c.querySelector('a,button') !== null).length,
            tabStops: cells.filter((c) => c.tabIndex === 0).map((c) => c.dataset.day),
            active: document.activeElement?.dataset?.day ?? null,
            today: cells.filter((c) => c.classList.contains('peck-cal-day--today')).map((c) => c.dataset.day),
            switch: [...document.querySelectorAll('[aria-label=View] button')].map((b) => `${text(b)}:${b.getAttribute('aria-pressed')}`),
            labels: Object.fromEntries(cells.map((c) => [c.dataset.day, c.getAttribute('aria-label')])),
            sessions: Object.fromEntries(cells.map((c) => [c.dataset.day, [...c.querySelectorAll('.peck-cal-session')].map((a) => ({ text: text(a), href: a.getAttribute('href'), running: a.classList.contains('peck-cal-session--running'), dashed: getComputedStyle(a).borderStyle }))])),
            more: Object.fromEntries(cells.map((c) => [c.dataset.day, text(c.querySelector('.peck-cal-more'))])),
            moreHref: Object.fromEntries(cells.map((c) => [c.dataset.day, c.querySelector('.peck-cal-more')?.getAttribute('href') ?? null])),
            add: Object.fromEntries(cells.map((c) => [c.dataset.day, c.querySelector('.peck-cal-add')?.getAttribute('href') ?? null])),
            totals: Object.fromEntries(cells.map((c) => [c.dataset.day, text(c.querySelector('.peck-cal-total'))])),
            counts: Object.fromEntries(cells.map((c) => [c.dataset.day, text(c.querySelector('.peck-cal-count'))])),
            selected: cells.filter((c) => c.getAttribute('aria-selected') === 'true').map((c) => c.dataset.day),
            panel: document.querySelector('.peck-cal-panel') === null ? null : {
              label: document.querySelector('.peck-cal-panel').getAttribute('aria-label'),
              sessions: document.querySelectorAll('.peck-cal-panel .peck-time-session').length,
              add: document.querySelector('.peck-cal-panel .peck-time-add')?.getAttribute('href') ?? null,
            },
            masthead: { heading: text(document.querySelector('.peck-time-masthead h1')), total: text(document.querySelector('.peck-time-total')), rounding: document.querySelector('.peck-rounding') !== null },
            listDays: [...document.querySelectorAll('.peck-time-day')].map((d) => d.id),
            focusedHeading: document.activeElement?.closest?.('.peck-time-day')?.id ?? null,
          };
        }
        """;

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
                Assert.True(read.GetProperty("small").GetArrayLength() == 0, $"{name} has a control under 44px at {label} {scheme}: {read.GetProperty("small")}");
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-time-calendar-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    private static string Day(string month, int day) => $"{month}-{day:00}";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheCalendar_ShowsTheMonthAsAGrid_OpensSessionsAndDays_AndMovesByKey()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckTimeCalendar");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        Exception? failure = null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(File.Exists(E2eHarness.PeckBundleIndex()), "build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, "h1:text-is(\"Today\")");
            var listed = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedListScript, new object[] { ListKey });
            Assert.All(listed.EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, listed.ToString()));
            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            var made = await harness.EvaluateAsync<JsonElement>(deadline, "making the sessions", SeedSessionsScript);
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, made.ToString()));
            var before = made.GetProperty("month").GetString()!;

            // The list is the default: the switch says so, and no grid is drawn.
            await harness.GoToAsync(deadline, $"/peck/time?month={before}");
            await harness.WaitForVisibleAsync(deadline, ".peck-time-session");
            var list = await ReadAsync(harness, deadline);
            Assert.Equal(new[] { "List:true", "Calendar:false" }, list.GetProperty("switch").EnumerateArray().Select(b => b.GetString()).ToArray());
            Assert.Equal(0, list.GetProperty("inMonth").GetInt32());
            var listTotal = list.GetProperty("masthead").GetProperty("total").GetString();
            await ShotsAsync(harness, deadline, "1-list", computer: false);

            // Calendar, at a computer's width.
            await harness.SetViewportAsync(deadline, 1280, 900);
            await deadline.BoundAsync("pressing Calendar", () => page.GetByRole(AriaRole.Button, new() { Name = "Calendar", Exact = true }).ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, $"**/peck/time?month={before}&view=calendar");
            await harness.WaitForVisibleAsync(deadline, "[role=grid]");
            var calendar = await ReadAsync(harness, deadline);
            output.WriteLine($"calendar: {calendar}");
            Assert.Equal(new[] { "List:false", "Calendar:true" }, calendar.GetProperty("switch").EnumerateArray().Select(b => b.GetString()).ToArray());
            Assert.Equal(new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" }, calendar.GetProperty("columns").EnumerateArray().Select(c => c.GetString()).ToArray());
            Assert.Equal(DateTime.ParseExact(before + "-01", "yyyy-MM-dd", null).Date.AddMonths(1).AddDays(-1).Day, calendar.GetProperty("inMonth").GetInt32());
            Assert.Equal(0, calendar.GetProperty("outsideHolds").GetInt32());
            // One stop on the Tab, the 1st, since this is not the month it is in.
            Assert.Equal(new[] { Day(before, 1) }, calendar.GetProperty("tabStops").EnumerateArray().Select(c => c.GetString()).ToArray());
            // The masthead is the list's own, unchanged.
            Assert.Equal(listTotal, calendar.GetProperty("masthead").GetProperty("total").GetString());
            Assert.True(calendar.GetProperty("masthead").GetProperty("rounding").GetBoolean());

            // The 10th: five sessions in the order they started, three shown, then how many more; the day's total; Add.
            var tenth = calendar.GetProperty("sessions").GetProperty(Day(before, 10)).EnumerateArray().ToList();
            Assert.Equal(3, tenth.Count);
            Assert.Equal(new[] { "09:00 · 0.50 h", "10:00 · 1.50 h", "13:00 · 1.00 h" }, tenth.Select(s => s.GetProperty("text").GetString()).ToArray());
            Assert.All(tenth, s => Assert.StartsWith("/peck/time/", s.GetProperty("href").GetString()));
            Assert.Equal("+2 more", calendar.GetProperty("more").GetProperty(Day(before, 10)).GetString());
            Assert.Equal("4.25 h", calendar.GetProperty("totals").GetProperty(Day(before, 10)).GetString());
            Assert.Equal($"/peck/time/new?day={Day(before, 10)}", calendar.GetProperty("add").GetProperty(Day(before, 10)).GetString());
            Assert.EndsWith("5 sessions, 4.25 hours", calendar.GetProperty("labels").GetProperty(Day(before, 10)).GetString());
            Assert.EndsWith("no sessions", calendar.GetProperty("labels").GetProperty(Day(before, 11)).GetString());
            // The one across midnight is under the day it started.
            Assert.Equal("23:00 · 2.00 h", calendar.GetProperty("sessions").GetProperty(Day(before, 12))[0].GetProperty("text").GetString());
            Assert.Empty(calendar.GetProperty("sessions").GetProperty(Day(before, 13)).EnumerateArray());
            await ShotsAsync(harness, deadline, "2-calendar");

            // The arrow keys move between days; a move off the month stays.
            await harness.SetViewportAsync(deadline, 1280, 900);
            await deadline.BoundAsync("focusing the 10th", () => page.Locator($"[data-day='{Day(before, 10)}']").FocusAsync());
            await harness.PressKeyAsync(deadline, "ArrowRight");
            Assert.Equal(Day(before, 11), (await ReadAsync(harness, deadline)).GetProperty("active").GetString());
            await harness.PressKeyAsync(deadline, "ArrowDown");
            Assert.Equal(Day(before, 18), (await ReadAsync(harness, deadline)).GetProperty("active").GetString());
            await harness.PressKeyAsync(deadline, "ArrowLeft");
            Assert.Equal(Day(before, 17), (await ReadAsync(harness, deadline)).GetProperty("active").GetString());
            await harness.PressKeyAsync(deadline, "ArrowUp");
            Assert.Equal(Day(before, 10), (await ReadAsync(harness, deadline)).GetProperty("active").GetString());
            await harness.PressKeyAsync(deadline, "Home");
            var tenthDate = DateTime.ParseExact(Day(before, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var monday = 10 - ((int)tenthDate.DayOfWeek + 6) % 7;
            Assert.Equal(Day(before, monday), (await ReadAsync(harness, deadline)).GetProperty("active").GetString());
            await deadline.BoundAsync("focusing the 1st", () => page.Locator($"[data-day='{Day(before, 1)}']").FocusAsync());
            await harness.PressKeyAsync(deadline, "ArrowUp");
            Assert.Equal(Day(before, 1), (await ReadAsync(harness, deadline)).GetProperty("active").GetString());
            // The roving stop follows focus.
            Assert.Equal(new[] { Day(before, 1) }, (await ReadAsync(harness, deadline)).GetProperty("tabStops").EnumerateArray().Select(c => c.GetString()).ToArray());

            // Pressing +2 more opens the list at that day, with its heading focused.
            await deadline.BoundAsync("pressing +2 more", () => page.Locator($"[data-day='{Day(before, 10)}'] .peck-cal-more").ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, $"**/peck/time?month={before}&day={Day(before, 10)}");
            await harness.WaitForVisibleAsync(deadline, $"#time-day-{Day(before, 10)}");
            var opened = await ReadAsync(harness, deadline);
            Assert.Equal($"time-day-{Day(before, 10)}", opened.GetProperty("focusedHeading").GetString());
            Assert.Equal(new[] { "List:true", "Calendar:false" }, opened.GetProperty("switch").EnumerateArray().Select(b => b.GetString()).ToArray());
            await ShotsAsync(harness, deadline, "3-list-at-a-day", computer: false);

            // Back to the calendar, and a session opens its page; Back returns to the calendar.
            await harness.SetViewportAsync(deadline, 1280, 900);
            await deadline.BoundAsync("going back", () => page.GoBackAsync());
            await harness.WaitForVisibleAsync(deadline, "[role=grid]");
            await deadline.BoundAsync("pressing a session", () => page.Locator($"[data-day='{Day(before, 20)}'] .peck-cal-session").ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time/*");
            await deadline.BoundAsync("going back to the calendar", () => page.GoBackAsync());
            await harness.WaitForVisibleAsync(deadline, "[role=grid]");

            // Pressing a day's Add opens the form with that day filled in.
            await deadline.BoundAsync("pressing Add", () => page.Locator($"[data-day='{Day(before, 20)}'] .peck-cal-add").ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, $"**/peck/time/new?day={Day(before, 20)}");
            await deadline.BoundAsync("reading the form's day", () => Assertions.Expect(page.GetByLabel("Day")).ToHaveValueAsync(Day(before, 20)));

            // This month: today is marked, the running session is drawn on its day and in no total.
            await harness.SetViewportAsync(deadline, 1280, 900);
            await harness.GoToAsync(deadline, "/peck/time?view=calendar");
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/peck/time?month=*&view=calendar");
            await harness.WaitForVisibleAsync(deadline, ".peck-cal-session--running");
            var current = await ReadAsync(harness, deadline);
            output.WriteLine($"this month: {current}");
            Assert.Single(current.GetProperty("today").EnumerateArray());
            var today = current.GetProperty("today")[0].GetString()!;
            Assert.Equal(new[] { today }, current.GetProperty("tabStops").EnumerateArray().Select(c => c.GetString()).ToArray());
            var running = current.GetProperty("sessions").GetProperty(today)[0];
            Assert.Matches(@"^\d\d:\d\d · Running$", running.GetProperty("text").GetString()!);
            Assert.Equal("dashed", running.GetProperty("dashed").GetString());
            Assert.Equal("0.00 h", current.GetProperty("totals").GetProperty(today).GetString());
            Assert.Contains("today", current.GetProperty("labels").GetProperty(today).GetString());
            await ShotsAsync(harness, deadline, "4-this-month");

            // A phone: a day shows its count and total, and pressing it lists its sessions under the grid.
            await harness.GoToAsync(deadline, $"/peck/time?month={before}&view=calendar");
            await harness.WaitForVisibleAsync(deadline, "[role=grid]");
            await harness.SetViewportAsync(deadline, 390, 844);
            await harness.WaitForVisibleAsync(deadline, ".peck-cal--narrow");
            var narrow = await ReadAsync(harness, deadline);
            Assert.Equal("5", narrow.GetProperty("counts").GetProperty(Day(before, 10)).GetString());
            Assert.Equal("4.25", narrow.GetProperty("totals").GetProperty(Day(before, 10)).GetString());
            Assert.Empty(narrow.GetProperty("sessions").GetProperty(Day(before, 10)).EnumerateArray());
            Assert.Equal(JsonValueKind.Null, narrow.GetProperty("panel").ValueKind);
            await deadline.BoundAsync("pressing the 10th", () => page.Locator($"[data-day='{Day(before, 10)}']").ClickAsync());
            var pressed = await ReadAsync(harness, deadline);
            Assert.Equal(new[] { Day(before, 10) }, pressed.GetProperty("selected").EnumerateArray().Select(c => c.GetString()).ToArray());
            Assert.Equal(5, pressed.GetProperty("panel").GetProperty("sessions").GetInt32());
            Assert.Equal($"/peck/time/new?day={Day(before, 10)}", pressed.GetProperty("panel").GetProperty("add").GetString());
            await ShotsAsync(harness, deadline, "5-a-day-open", computer: false);
            // Enter on another day selects it instead.
            await deadline.BoundAsync("focusing the 11th", () => page.Locator($"[data-day='{Day(before, 11)}']").FocusAsync());
            await harness.PressKeyAsync(deadline, "Enter");
            var enter = await ReadAsync(harness, deadline);
            Assert.Equal(new[] { Day(before, 11) }, enter.GetProperty("selected").EnumerateArray().Select(c => c.GetString()).ToArray());
            Assert.Equal(0, enter.GetProperty("panel").GetProperty("sessions").GetInt32());

            // A month with nothing still draws the grid, each day with its Add, and the masthead's own sentence is the list's.
            await harness.GoToAsync(deadline, "/peck/time?month=2020-01&view=calendar");
            await harness.WaitForVisibleAsync(deadline, "[role=grid]");
            var empty = await ReadAsync(harness, deadline);
            Assert.Equal(31, empty.GetProperty("inMonth").GetInt32());
            Assert.Equal("0.00 h · 0 sessions", empty.GetProperty("masthead").GetProperty("total").GetString());
            await ShotsAsync(harness, deadline, "6-empty-month");

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            if (failure is not null) harness.Fail();
            await harness.DisposeAsync();
        }
    }
}
