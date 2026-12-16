using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3248's Peck acceptance, in a real browser: <b>Add a session</b> on the Time page opens a form at
/// <c>/peck/time/new</c> for time that was not clocked. It opens on the day it came from, works the end and the hours out
/// from each other, refuses a session that runs into another with Hatch's sentence naming it by its day and time in the
/// person's own clock, keeps everything typed through the refusal, and on Save lands on the Time page of the month the
/// session is in with the session in its place. Drawn at 390 and 1280 pixels, light and dark; the shots are left in the
/// case's artifact directory.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckSessionTests"/> does.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckAddSessionTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "ADDS";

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
    /// Runs in the page: the last day of last month, as a date box holds it, and one session on it from 09:00 to 11:00 by the
    /// phone's clock, added through the new route itself.
    /// </summary>
    private const string SeedPastScript = """
        async () => {
          const at = new Date();
          const last = new Date(at.getFullYear(), at.getMonth(), 0);
          const two = (n) => String(n).padStart(2, '0');
          const day = `${last.getFullYear()}-${two(last.getMonth() + 1)}-${two(last.getDate())}`;
          const response = await fetch('/api/me/work-sessions', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ id: crypto.randomUUID(), startedAt: new Date(last.getFullYear(), last.getMonth(), last.getDate(), 9, 0).toISOString(), endedAt: new Date(last.getFullYear(), last.getMonth(), last.getDate(), 11, 0).toISOString(), purpose: 'Seeded' }),
          });
          return { status: response.status, day, month: day.slice(0, 7) };
        }
        """;

    /// <summary>Runs in the page: what the form is, as a person sees it.</summary>
    private const string ReadScript = """
        () => {
          const root = document.scrollingElement;
          const text = (el) => el?.textContent.trim() ?? null;
          const scope = '.peck-session-page, .peck-time-masthead';
          const reached = (el) => !el.closest('[aria-hidden=true]');
          const small = [...document.querySelectorAll(`${scope} button, ${scope} a, ${scope} input:not([type=radio]), ${scope} textarea`)]
            .filter((el) => reached(el) && el.getBoundingClientRect().height > 0 && el.getBoundingClientRect().height < 43.5)
            .map((el) => `${el.className || el.tagName}: ${el.getBoundingClientRect().height}`);
          const unlabelled = [...document.querySelectorAll('.peck-session-page input, .peck-session-page textarea')]
            .filter((el) => reached(el) && (!el.labels || el.labels.length === 0))
            .map((el) => el.id || el.tagName);
          const box = (label) => [...document.querySelectorAll('.peck-session-page input')].find((el) => el.labels?.[0]?.textContent === label);
          return {
            path: location.pathname + location.search,
            scroll: root.scrollWidth,
            client: root.clientWidth,
            small,
            unlabelled,
            heading: text(document.querySelector('.peck-time-masthead h1')),
            day: box('Day')?.value ?? null,
            max: box('Day')?.max ?? null,
            start: box('Start')?.value ?? null,
            end: box('End')?.value ?? null,
            hours: box('Hours')?.value ?? null,
            purpose: box('What was it for?')?.value ?? null,
            notes: [...document.querySelectorAll('.peck-add-note textarea')].map((n) => n.value),
            saveShut: document.querySelector('.peck-session-form button[type=submit]')?.disabled ?? null,
            alerts: [...document.querySelectorAll('.peck-session-form [role=alert]')].map((a) => text(a)),
            addHref: document.querySelector('a.peck-time-add')?.getAttribute('href') ?? null,
            timeSessions: document.querySelectorAll('.peck-time-session').length,
            timePurposes: [...document.querySelectorAll('.peck-time-purpose')].map((p) => text(p)),
            timeNotes: [...document.querySelectorAll('.peck-time-note .peck-note-text')].map((n) => text(n)),
          };
        }
        """;

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);

    private async Task ShotsAsync(E2eHarness harness, Deadline deadline, string name)
    {
        var page = harness.Page!;
        foreach (var (width, height, label) in new[] { (390, 844, "390"), (1280, 900, "1280") })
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
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-add-session-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    private static ILocator Box(IPage page, string label) => page.GetByLabel(label, new() { Exact = true });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AddASession_ForADayGoneBy_WorksEndAndHoursOut_RefusesAnOverlapByDayAndTime_AndLandsInItsMonth_AtPhoneAndComputerWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckAddSession");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        Exception? failure = null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(File.Exists(E2eHarness.PeckBundleIndex()), "build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // Hatch words a time in UTC, and says so, for a phone whose clock is at UTC; this case reads the sentence a
            // phone elsewhere gets, so it fixes the zone rather than take the machine's.
            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}", timezoneId: "Asia/Kolkata");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, "h1:text-is(\"Today\")");
            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedListScript, new object[] { ListKey });
            Assert.All(seeded.EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));
            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await harness.SetViewportAsync(deadline, 390, 844);

            var past = await harness.EvaluateAsync<JsonElement>(deadline, "seeding a day gone by", SeedPastScript);
            Assert.Equal(201, past.GetProperty("status").GetInt32());
            var day = past.GetProperty("day").GetString()!;
            var month = past.GetProperty("month").GetString()!;

            // The way in, from this month: Add a session is in the masthead, and opens on today.
            await harness.GoToAsync(deadline, "/peck/time");
            await deadline.BoundAsync("waiting for the month", () => page.WaitForURLAsync("**/peck/time?month=*"));
            await deadline.BoundAsync("waiting for the link", () => Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Add a session", Exact = true })).ToBeVisibleAsync());
            Assert.Equal("/peck/time/new", (await ReadAsync(harness, deadline)).GetProperty("addHref").GetString());
            await ShotsAsync(harness, deadline, "1-time-page");
            await deadline.BoundAsync("pressing Add a session", () => page.GetByRole(AriaRole.Link, new() { Name = "Add a session", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the form", () => page.WaitForURLAsync("**/peck/time/new"));
            await harness.WaitForVisibleAsync(deadline, ".peck-session-form");
            var blank = await ReadAsync(harness, deadline);
            output.WriteLine($"blank: {blank}");
            Assert.Equal("Add a session", blank.GetProperty("heading").GetString());
            Assert.Equal(blank.GetProperty("max").GetString(), blank.GetProperty("day").GetString());
            Assert.True(blank.GetProperty("saveShut").GetBoolean());
            await ShotsAsync(harness, deadline, "2-blank");

            // From a month gone by, the form opens on that month's last day.
            await harness.GoToAsync(deadline, $"/peck/time?month={month}");
            await deadline.BoundAsync("waiting for the past month", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(1));
            Assert.Equal($"/peck/time/new?day={day}", (await ReadAsync(harness, deadline)).GetProperty("addHref").GetString());
            await deadline.BoundAsync("pressing Add a session", () => page.GetByRole(AriaRole.Link, new() { Name = "Add a session", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-session-form");
            Assert.Equal(day, (await ReadAsync(harness, deadline)).GetProperty("day").GetString());

            // Hours set the end; the end sets the hours.
            await deadline.BoundAsync("typing a start", () => Box(page, "Start").FillAsync("13:00"));
            await deadline.BoundAsync("typing hours", () => Box(page, "Hours").FillAsync("1.5"));
            var byHours = await ReadAsync(harness, deadline);
            Assert.Equal("14:30", byHours.GetProperty("end").GetString());
            Assert.Equal("1.5", byHours.GetProperty("hours").GetString());
            Assert.False(byHours.GetProperty("saveShut").GetBoolean());
            await deadline.BoundAsync("typing an end", () => Box(page, "End").FillAsync("15:20"));
            var byEnd = await ReadAsync(harness, deadline);
            Assert.Equal("2.33", byEnd.GetProperty("hours").GetString());
            await deadline.BoundAsync("typing a purpose", () => Box(page, "What was it for?").FillAsync("Late entry"));
            await deadline.BoundAsync("adding a note", () => page.GetByRole(AriaRole.Button, new() { Name = "Add a note", Exact = true }).ClickAsync());
            await deadline.BoundAsync("typing the note", () => Box(page, "Note 1").FillAsync("one"));
            await deadline.BoundAsync("timing the note", () => Box(page, "Time of note 1").FillAsync("13:30"));
            await deadline.BoundAsync("adding a second note", () => page.GetByRole(AriaRole.Button, new() { Name = "Add a note", Exact = true }).ClickAsync());
            await deadline.BoundAsync("typing the second note", () => Box(page, "Note 2").FillAsync("two"));
            await ShotsAsync(harness, deadline, "3-filled");

            // Into the seeded session: refused, the other named by its day and time, everything still typed.
            await deadline.BoundAsync("typing an overlapping start", () => Box(page, "Start").FillAsync("10:00"));
            await deadline.BoundAsync("typing an overlapping end", () => Box(page, "End").FillAsync("12:00"));
            // Hatch checks the notes before the overlap, so the first note moves inside the span being tried.
            await deadline.BoundAsync("moving the note", () => Box(page, "Time of note 1").FillAsync("10:30"));
            await deadline.BoundAsync("pressing Save", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the refusal", () => Assertions.Expect(page.Locator(".peck-session-form [role=alert]")).ToBeVisibleAsync());
            var refused = await ReadAsync(harness, deadline);
            output.WriteLine($"refused: {refused}");
            var sentence = refused.GetProperty("alerts")[0].GetString()!;
            Assert.Contains($"started {day} 09:00", sentence);
            Assert.Contains($"ended {day} 11:00", sentence);
            Assert.DoesNotContain("UTC", sentence);
            Assert.Equal("10:00", refused.GetProperty("start").GetString());
            Assert.Equal("12:00", refused.GetProperty("end").GetString());
            Assert.Equal("Late entry", refused.GetProperty("purpose").GetString());
            Assert.Equal(new[] { "one", "two" }, refused.GetProperty("notes").EnumerateArray().Select(n => n.GetString()).ToArray());
            await ShotsAsync(harness, deadline, "4-refused");

            // Clear of it: saved, and the person lands in the month the session is in, with it in its place.
            await deadline.BoundAsync("typing a clear start", () => Box(page, "Start").FillAsync("13:00"));
            await deadline.BoundAsync("typing a clear end", () => Box(page, "End").FillAsync("15:00"));
            await deadline.BoundAsync("moving the note back", () => Box(page, "Time of note 1").FillAsync("13:30"));
            await deadline.BoundAsync("saving", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("landing on Time", () => page.WaitForURLAsync($"**/peck/time?month={month}"));
            await deadline.BoundAsync("reading Time", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));
            var landed = await ReadAsync(harness, deadline);
            output.WriteLine($"landed: {landed}");
            Assert.Equal(new[] { "Late entry", "Seeded" }, landed.GetProperty("timePurposes").EnumerateArray().Select(n => n.GetString()).ToArray());
            Assert.Equal(new[] { "one", "two" }, landed.GetProperty("timeNotes").EnumerateArray().Select(n => n.GetString()).ToArray());
            await ShotsAsync(harness, deadline, "5-landed");

            // Cancel returns to Time without writing.
            await deadline.BoundAsync("pressing Add a session", () => page.GetByRole(AriaRole.Link, new() { Name = "Add a session", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-session-form");
            await deadline.BoundAsync("pressing Cancel", () => page.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).ClickAsync());
            await deadline.BoundAsync("back on Time", () => page.WaitForURLAsync($"**/peck/time?month={month}"));
            await deadline.BoundAsync("reading Time again", () => Assertions.Expect(page.Locator(".peck-time-session")).ToHaveCountAsync(2));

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
