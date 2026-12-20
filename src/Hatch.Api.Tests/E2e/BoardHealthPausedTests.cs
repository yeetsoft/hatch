using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3745, rendered against the real read: the Oldest in flight tile and its dialog leave a paused issue out.
/// The board holds three issues in In Progress, whose normal is an hour: one that entered five days ago and is
/// paused now, one that entered three days and two hours ago and spent three of those days paused, and one that
/// entered ten minutes ago. The tile reads the second one's counted two hours, names it, and counts one past
/// normal; the dialog lists it and the fresh one and not the paused one. Each look is saved as a PNG in the
/// light and the dark theme. The phone profile is WebKit, skipped where that build is frozen.
/// </summary>
public class BoardHealthPausedTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Dialog = "[role='dialog'] .hatch-health-dialog[data-dialog='oldest']";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APausedIssue_IsLeftOutOfTheOldestTile_AtTheDesktopProfile() =>
        RunAsync("BoardHealthPausedDesktop", "health-paused-desktop", null, phone: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APausedIssue_IsLeftOutOfTheOldestTile_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BoardHealthPausedPhone", "health-paused-phone", DeviceProfile.IPhone14Pro, phone: true);
    }

    private async Task RunAsync(string name, string label, DeviceProfile? profile, bool phone)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var keys = (Resumed: "", Paused: "", Fresh: "");
            await deadline.BoundAsync("seeding the board", async () => keys = await SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            var page = harness.Page!;
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            var tile = phone ? ".hatch-health-strip--stacked [data-tile='oldest']" : "[data-tile='oldest']";
            if (phone)
            {
                await harness.WaitForVisibleAsync(deadline, ".hatch-health-row");
                await harness.ClickAsync(deadline, ".hatch-health-row");
            }

            await harness.WaitForVisibleAsync(deadline, tile);

            // The tile's number is the counted two hours of the resumed issue, not the paused five days.
            var value = Assert.Single(await Texts(harness, deadline, $"{tile} [data-part='value']"));
            Assert.Matches(@"^2h( 0?[0-9]m)?$", value);
            var words = await page.Locator(tile).InnerTextAsync();
            Assert.Contains(keys.Resumed, words);
            Assert.DoesNotContain(keys.Paused, words);
            Assert.Equal("1 past normal", Assert.Single(await Texts(harness, deadline, $"{tile} .hatch-health-second-lead")));
            output.WriteLine($"tile: {words.Replace('\n', '|')}");
            await ScreenshotsAsync(harness, deadline, $"{label}-tile");

            // The dialog lists the resumed issue and the fresh one, and not the paused one.
            await harness.ClickAsync(deadline, $"{tile} [data-part='spark']");
            await harness.WaitForVisibleAsync(deadline, Dialog);
            await harness.ClickAsync(deadline, $"{Dialog} [data-part='issue-filter'] button:has-text('All')");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for both issues",
                "() => document.querySelectorAll(\"[role='dialog'] .hatch-health-dialog-issues li\").length === 2");
            var hrefs = await harness.EvaluateAsync<string[]>(
                deadline, "reading the rows",
                "() => [...document.querySelectorAll(\"[role='dialog'] .hatch-health-dialog-issues li a\")].map((a) => a.getAttribute('href'))");
            Assert.Equal([$"/issues/{keys.Resumed}", $"/issues/{keys.Fresh}"], hrefs);
            var rows = await Texts(harness, deadline, "[role='dialog'] .hatch-health-dialog-issues li");
            output.WriteLine($"rows: {string.Join(" || ", rows.Select(r => r.Replace('\n', '|')))}");
            Assert.Contains("past normal", rows[0]);
            Assert.DoesNotContain(keys.Paused, string.Join(" ", rows));
            await ScreenshotsAsync(harness, deadline, $"{label}-dialog");

            if (phone)
            {
                await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
                await harness.WaitForHiddenAsync(deadline, "[role='dialog']");
                Assert.False(
                    await harness.EvaluateAsync<bool>(deadline, "measuring the page", "() => document.documentElement.scrollWidth > window.innerWidth"),
                    "the page scrolls sideways");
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

    private static async Task ScreenshotsAsync(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var theme in new[] { "light", "dark" })
        {
            await harness.EvaluateAsync<bool>(deadline, "setting the theme", $"() => {{ document.documentElement.setAttribute('data-theme', '{theme}'); return true; }}");
            await Task.Delay(300);
            await harness.ScreenshotAsync(deadline, $"{label}-{theme}");
        }
    }

    private static async Task<string[]> Texts(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateAsync<string[]>(
            deadline, $"reading {selector}",
            "(selector) => [...document.querySelectorAll(selector)].map((e) => e.textContent.trim())", selector);

    /// <summary>
    /// Ten stays of an hour in In Progress that ended in Done, so the column has a normal; an issue that entered five days ago and is
    /// paused now; one that entered three days and two hours ago and spent three of those days paused; and one that
    /// entered ten minutes ago.
    /// </summary>
    private static async Task<(string Resumed, string Paused, string Fresh)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("HLP", "HLP"));

        async Task<string> FileAsync(string title) =>
            (await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", title, null, null, null, null))).Key;

        var resumed = await FileAsync("Paused for a while");
        var paused = await FileAsync("Paused now");
        var fresh = await FileAsync("Just started");
        var finished = new List<string>();
        for (var i = 1; i <= ColumnNormals.MinimumStays; i++) finished.Add(await FileAsync($"Finished {i}"));

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var statuses = await db.Statuses.AsNoTracking().ToListAsync();
            var toDo = statuses.Single(s => s.Name == "To Do");
            var doing = statuses.Single(s => s.Name == "In Progress");
            var done = statuses.OrderBy(s => s.SortOrder).First(s => s.IsTerminal && !s.IsDeferred);
            var now = DateTimeOffset.UtcNow;

            void Move(long id, DateTimeOffset at, EfHatchStatus from, EfHatchStatus to) =>
                db.IssueEvents.Add(new EfHatchIssueEvent
                {
                    IssueId = id, Actor = "someone", Kind = EfHatchIssueEvent.StatusChanged, At = at,
                    Payload = $"{{\"from\":\"{from.Name}\",\"to\":\"{to.Name}\",\"fromId\":{from.Id},\"toId\":{to.Id}}}",
                });

            void Priority(long id, DateTimeOffset at, string from, string to) =>
                db.IssueEvents.Add(new EfHatchIssueEvent
                {
                    IssueId = id, Actor = "someone", Kind = EfHatchIssueEvent.PriorityChanged, At = at,
                    Payload = $"{{\"from\":\"{from}\",\"to\":\"{to}\"}}",
                });

            async Task<long> StandAsync(string key, EfHatchStatus column)
            {
                var number = int.Parse(key.Split('-')[1]);
                var issue = await db.Issues.SingleAsync(i => i.ProjectId == project.Id && i.Number == number);
                issue.StatusId = column.Id;
                issue.CreatedAt = now.AddDays(-20);
                return issue.Id;
            }

            var entered = now.AddDays(-3).AddHours(-2);
            var resumedId = await StandAsync(resumed, doing);
            Move(resumedId, entered, toDo, doing);
            Priority(resumedId, entered.AddHours(1), PriorityLevels.InheritName, PriorityLevels.PausedName);
            Priority(resumedId, entered.AddHours(1).AddDays(3), PriorityLevels.PausedName, PriorityLevels.InheritName);

            Move(await StandAsync(paused, doing), now.AddDays(-5), toDo, doing);
            Move(await StandAsync(fresh, doing), now.AddMinutes(-10), toDo, doing);

            var left = now.AddDays(-1);
            foreach (var key in finished)
            {
                var id = await StandAsync(key, done);
                Move(id, left.AddHours(-1), toDo, doing);
                Move(id, left, doing, done);
            }

            await db.SaveChangesAsync();
        }

        using var set = await http.PutAsJsonAsync($"/api/issues/{paused}/priority", new { priority = PriorityLevels.PausedName }, Web);
        Assert.True(set.IsSuccessStatusCode, $"pausing {paused} answered {(int)set.StatusCode}: {await set.Content.ReadAsStringAsync()}");

        return (resumed, paused, fresh);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
