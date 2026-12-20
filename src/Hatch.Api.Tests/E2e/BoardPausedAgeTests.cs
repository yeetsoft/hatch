using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// A card's age on the board with a pause in it: a card that stood two hours and was paused
/// for three days wears a <c>2h</c> chip that says so, and a card that is paused wears none.
/// Each profile leaves a screenshot in the light and the dark theme. The phone profile is
/// WebKit, skipped where that build is frozen.
/// </summary>
public class BoardPausedAgeTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Sentence =
        "In In Progress for 2h, not counting 3d paused. Normal here is under 1h (p90, last 30 days).";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APause_IsLeftOutOfTheAge_AtTheDesktopProfile() =>
        RunAsync("BoardPausedAgeDesktop", "paused-age-desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APause_IsLeftOutOfTheAge_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BoardPausedAgePhone", "paused-age-phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string label, DeviceProfile? profile)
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
            // Before the first board read: the board keeps the column normals it works out.
            var keys = (Resumed: "", Paused: "");
            await deadline.BoundAsync("seeding the board", async () => keys = await SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            var page = harness.Page!;
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            var resumed = $"[data-issue-key='{keys.Resumed}']";
            var paused = $"[data-issue-key='{keys.Paused}']";
            var chip = page.Locator($"{resumed} .hatch-card-age");

            await deadline.BoundAsync("waiting for the chip", () => chip.WaitForAsync(new() { State = WaitForSelectorState.Attached }));
            Assert.Equal("2h", (await chip.InnerTextAsync()).Trim());
            Assert.Equal(Sentence, await chip.GetAttributeAsync("title"));
            Assert.Equal(1, await page.Locator(paused).CountAsync());
            Assert.Equal(0, await page.Locator($"{paused} .hatch-card-age").CountAsync());

            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync($"emulating {scheme}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                // Not ScrollIntoViewIfNeededAsync, which fails at once under the harness's default timeout of none.
                foreach (var card in new[] { paused, resumed })
                    await harness.EvaluateAsync<bool>(
                        deadline, "scrolling to the card",
                        "(sel) => { document.querySelector(sel).scrollIntoView({ block: 'nearest', inline: 'center' }); return true; }", card);
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{label}-{scheme.ToString().ToLowerInvariant()}")}");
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

    /// <summary>
    /// Ten stays of an hour in In Progress, so the column has a normal; a card that entered
    /// three days and two hours ago and spent three of those days paused; and one that
    /// entered five days ago and is paused now.
    /// </summary>
    private static async Task<(string Resumed, string Paused)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));

        async Task<string> FileAsync(string title) =>
            (await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", title, null, null, null, null))).Key;

        var resumed = await FileAsync("Paused for a while");
        var paused = await FileAsync("Paused now");
        var finished = new List<string>();
        for (var i = 1; i <= ColumnNormals.MinimumStays; i++) finished.Add(await FileAsync($"Finished {i}"));

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var statuses = await db.Statuses.AsNoTracking().ToListAsync();
            var toDo = statuses.Single(s => s.Name == "To Do");
            var doing = statuses.Single(s => s.Name == "In Progress");
            var review = statuses.Single(s => s.Name == "In Review");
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

            var left = now.AddDays(-1);
            foreach (var key in finished)
            {
                var id = await StandAsync(key, review);
                Move(id, left.AddHours(-1), toDo, doing);
                Move(id, left, doing, review);
            }

            await db.SaveChangesAsync();
        }

        using var set = await http.PutAsJsonAsync($"/api/issues/{paused}/priority", new { priority = PriorityLevels.PausedName }, Web);
        Assert.True(set.IsSuccessStatusCode, $"pausing {paused} answered {(int)set.StatusCode}: {await set.Content.ReadAsStringAsync()}");

        return (resumed, paused);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
