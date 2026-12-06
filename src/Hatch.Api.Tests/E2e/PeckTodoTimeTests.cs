using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3038's acceptance, in a real browser: a todo's page shows a Time row with the time counted on it in
/// all, opening to each person's share where two people have time, and no row on a todo with none. The
/// time is written straight into the database, since it only ever arrives through the queue, as the
/// caller. The page reads the same with no signal, and nothing at 390px is wider than the window.
/// The second person has no name in the directory, so their share reads as someone who has left.
/// Runs on <see cref="DeviceProfile.IPhone14ProChromium"/> (the iPhone 14 Pro descriptor, which the no-signal reload needs Chromium for), at 390px wide, in light and in dark.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckTodoTimeTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "CLK";

    private const string TimedTitle = "Order bulbs";

    private const string UntimedTitle = "Rake leaves";

    private const string Today = "h1:text-is(\"Today\")";

    /// <summary>Runs in the page: a list with two todos, and the list's own person.</summary>
    private const string SeedScript = """
        async ([key, timed, untimed]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
            });
            const json = await response.json().catch(() => null);
            return { status: response.status, json };
          };
          const statuses = [];
          statuses.push((await call('POST', '/api/lists', { key, name: 'Garden' })).status);
          const first = await call('POST', `/api/lists/${key}/todos`, { title: timed });
          const second = await call('POST', `/api/lists/${key}/todos`, { title: untimed });
          statuses.push(first.status, second.status);
          const list = await call('GET', `/api/lists/${key}/full`);
          statuses.push(list.status);
          return { statuses, timedKey: first.json?.key, untimedKey: second.json?.key, personId: list.json?.members?.[0]?.personId };
        }
        """;

    /// <summary>Runs in the page: the Time row, as a person sees it.</summary>
    private const string ReadTimeScript = """
        () => {
          const rows = [...document.querySelectorAll('.peck-todo-field')];
          const row = rows.find((r) => r.querySelector('.peck-label')?.textContent === 'Time');
          if (!row) return { row: false };
          const total = row.querySelector('summary') ?? row.querySelector('.peck-todo-time');
          return {
            row: true,
            total: total.textContent.trim(),
            mono: getComputedStyle(total).fontFamily,
            opens: !!row.querySelector('details'),
            height: total.getBoundingClientRect().height,
            shares: [...row.querySelectorAll('li')].map((li) => [...li.querySelectorAll('span')].map((s) => s.textContent.trim())),
          };
        }
        """;

    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          return { scroll: root.scrollWidth, client: root.clientWidth };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_ShowsTheTimeCountedOnATodo_InAllAndForEachPerson() =>
        RunAsync("PeckTodoTime", DeviceProfile.IPhone14ProChromium, async (harness, deadline, timedKey, untimedKey) =>
        {
            await harness.SetViewportAsync(deadline, 390, 844);

            // The total, and the row shut at first.
            var read = await OpenTimedAsync(harness, deadline, timedKey);
            Assert.Equal("40 min", read.GetProperty("total").GetString());
            Assert.True(read.GetProperty("opens").GetBoolean(), read.ToString());
            Assert.Contains("Plex Mono", read.GetProperty("mono").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.True(read.GetProperty("height").GetDouble() >= 44, read.ToString());
            Assert.False(await IsOpenAsync(harness, deadline));
            await AssertFitsAsync(harness, deadline, "the todo at 390px, light, shut");

            // Opened: each share, the one with most seconds first.
            await deadline.BoundAsync("opening the shares", () => harness.Page!.Locator(".peck-todo-time-shares summary").ClickAsync());
            Assert.True(await IsOpenAsync(harness, deadline));
            read = await ReadAsync(harness, deadline);
            AssertShares(read);
            await AssertFitsAsync(harness, deadline, "the todo at 390px, light, open");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-time-light")}");

            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "the todo at 390px, dark, open");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-todo-time-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // With no signal the page reads the same, from the phone's copy.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-time-shares");
            await deadline.BoundAsync("opening the shares", () => harness.Page!.Locator(".peck-todo-time-shares summary").ClickAsync());
            read = await ReadAsync(harness, deadline);
            Assert.Equal("40 min", read.GetProperty("total").GetString());
            AssertShares(read);
            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));

            // A todo with no time has no row.
            var origin = new Uri(harness.Page!.Url).GetLeftPart(UriPartial.Authority);
            await deadline.BoundAsync("opening the todo with no time", () => harness.Page!.GotoAsync($"{origin}/peck/lists/{ListKey}/todos/{untimedKey}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-title");
            Assert.False((await ReadAsync(harness, deadline)).GetProperty("row").GetBoolean());
            await AssertFitsAsync(harness, deadline, "the todo with no time at 390px");
        });

    private static void AssertShares(JsonElement read)
    {
        var shares = read.GetProperty("shares").EnumerateArray().Select(s => s.EnumerateArray().Select(x => x.GetString()).ToArray()).ToList();
        Assert.Equal(2, shares.Count);
        Assert.Equal(["You", "25 min"], shares[0]);
        Assert.Equal(["Someone who has left", "15 min"], shares[1]);
    }

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline)
    {
        var read = await deadline.BoundAsync("reading the Time row", () => harness.Page!.EvaluateAsync<JsonElement>(ReadTimeScript));
        output.WriteLine($"time: {read}");
        return read;
    }

    private static Task<bool> IsOpenAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reading whether the shares are open", () => harness.Page!.Locator(".peck-todo-time-shares").EvaluateAsync<bool>("(el) => el.open"));

    /// <summary>Opens the todo's page, reloading until the kept copy has the time.</summary>
    private async Task<JsonElement> OpenTimedAsync(E2eHarness harness, Deadline deadline, string todoKey)
    {
        var origin = new Uri(harness.Page!.Url).GetLeftPart(UriPartial.Authority);
        JsonElement read = default;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await deadline.BoundAsync("opening the todo", () => harness.Page!.GotoAsync($"{origin}/peck/lists/{ListKey}/todos/{todoKey}"));
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-title");
            for (var poll = 0; poll < 12; poll++)
            {
                read = await ReadAsync(harness, deadline);
                if (read.GetProperty("row").GetBoolean()) return read;
                await Task.Delay(250);
            }
        }

        Assert.Fail($"the Time row never showed: {read}");
        return read;
    }

    /// <summary>Nothing in the page is wider than it.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>(FitScript));
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");
    }

    /// <summary>
    /// Opens Peck on <paramref name="profile"/>, seeds the list and its two todos, writes the first todo's time as the
    /// list's own person and as a second person with no name, and has the page read the whole list from the server.
    /// </summary>
    private async Task RunAsync(string name, DeviceProfile profile, Func<E2eHarness, Deadline, string, string, Task> body)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var made = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, TimedTitle, UntimedTitle });
            output.WriteLine($"seeded: {made}");
            Assert.All(made.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, made.ToString()));
            var timedKey = made.GetProperty("timedKey").GetString()!;
            var untimedKey = made.GetProperty("untimedKey").GetString()!;
            var personId = Guid.Parse(made.GetProperty("personId").GetString()!);

            // 25 minutes for the list's person in two stretches, 15 for somebody the directory does not know.
            await deadline.BoundAsync("writing the time", () => KeepTimeAsync(harness.Services, timedKey, (personId, 600), (personId, 900), (Guid.NewGuid(), 900)));

            await body(harness, deadline, timedKey, untimedKey);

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

    /// <summary>Writes stretches of counted time, which only the queue does over HTTP: one row for each, as the person it is for.</summary>
    private static async Task KeepTimeAsync(IServiceProvider services, string todoKey, params (Guid Person, long Seconds)[] stretches)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        Assert.True(IssueKey.TryParse(todoKey, out var projectKey, out var number), todoKey);
        var todo = await db.Issues.IgnoreQueryFilters().WithKey(projectKey, number).SingleAsync();

        var at = DateTimeOffset.UtcNow.AddHours(-2);
        foreach (var (person, seconds) in stretches)
        {
            db.TodoTimes.Add(new EfHatchTodoTime
            {
                IssueId = todo.Id,
                PersonId = person,
                StartedAt = at,
                RanSeconds = seconds,
                CountedSeconds = seconds,
                ChangeId = Guid.NewGuid(),
                ReceivedAt = DateTimeOffset.UtcNow,
            });
            at = at.AddMinutes(30);
        }

        await db.SaveChangesAsync();
    }
}
