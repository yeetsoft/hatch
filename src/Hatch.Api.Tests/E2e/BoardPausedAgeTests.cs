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
/// A second case pauses the whole project by its level route (HA-3747): no card wears a chip and
/// the Oldest in flight tile reads none; set normal again and the chip is back.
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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APausedProject_ShowsNoAge_AtTheDesktopProfile() =>
        RunProjectAsync("BoardPausedProjectDesktop", "paused-project-desktop", null, phone: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APausedProject_ShowsNoAge_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunProjectAsync("BoardPausedProjectPhone", "paused-project-phone", DeviceProfile.IPhone14Pro, phone: true);
    }

    /// <summary>
    /// A card three hours into a column whose normal is an hour wears a chip. Pause its project by
    /// <c>PUT /api/projects/{id}/priority</c> and, at the next read, no card wears one and the tile reads
    /// none; set it normal and the chip is back.
    /// </summary>
    private async Task RunProjectAsync(string name, string label, DeviceProfile? profile, bool phone)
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
            var seeded = (Project: 0, Card: "");
            await deadline.BoundAsync("seeding the board", async () => seeded = await SeedProjectAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            var page = harness.Page!;
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            var card = $"[data-issue-key='{seeded.Card}']";
            var chip = page.Locator($"{card} .hatch-card-age");
            var tile = phone ? ".hatch-health-strip--stacked [data-tile='oldest']" : "[data-tile='oldest']";

            async Task<string> TileAsync()
            {
                if (phone && await page.Locator(".hatch-health-strip--stacked").CountAsync() == 0)
                {
                    await harness.WaitForVisibleAsync(deadline, ".hatch-health-row");
                    await harness.ClickAsync(deadline, ".hatch-health-row");
                }

                await harness.WaitForVisibleAsync(deadline, tile);
                return (await page.Locator($"{tile} [data-part='value']").First.InnerTextAsync()).Trim();
            }

            async Task SetLevelAsync(string level)
            {
                using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
                using var put = await http.PutAsJsonAsync($"/api/projects/{seeded.Project}/priority", new { priority = level }, Web);
                Assert.True(put.IsSuccessStatusCode, $"setting {level} answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");
                await deadline.BoundAsync("reloading the board", () => page.ReloadAsync());
                await harness.WaitForTopBarAsync(deadline);
                await harness.WaitForFirstColumnAsync(deadline);
            }

            async Task ShotsAsync(string moment)
            {
                foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
                {
                    await deadline.BoundAsync($"emulating {scheme}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                    output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{label}-{moment}-{scheme.ToString().ToLowerInvariant()}")}");
                }
            }

            // Normal: the card wears its age, and the tile reads it.
            await deadline.BoundAsync("waiting for the chip", () => chip.WaitForAsync(new() { State = WaitForSelectorState.Attached }));
            Assert.Equal("3h", (await chip.InnerTextAsync()).Trim());
            var before = await TileAsync();
            output.WriteLine($"tile before: {before}");
            Assert.Matches(@"^3h( [0-9]{1,2}m)?$", before);
            await ShotsAsync("normal");

            // Paused: the project's issues are set aside, so no chip and nothing in flight.
            await SetLevelAsync(ProjectPriorities.Paused);
            await FindInTheLotAsync(harness, deadline, card, phone);
            Assert.Equal(1, await page.Locator(card).CountAsync());
            Assert.Equal(0, await page.Locator(".hatch-card-age").CountAsync());
            var during = await TileAsync();
            output.WriteLine($"tile paused: {during}");
            Assert.Equal("none", during.ToLowerInvariant());
            await ShotsAsync("paused");

            // Normal again: the chip is back at the age it had.
            await SetLevelAsync(ProjectPriorities.Normal);
            await deadline.BoundAsync("waiting for the chip", () => chip.WaitForAsync(new() { State = WaitForSelectorState.Attached }));
            Assert.Equal("3h", (await chip.InnerTextAsync()).Trim());
            await ShotsAsync("resumed");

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

    /// <summary>The card is out of its column with the lot closed; opening the lot draws it.</summary>
    private static async Task FindInTheLotAsync(E2eHarness harness, Deadline deadline, string card, bool phone)
    {
        var page = harness.Page!;
        var (head, lot) = phone
            ? (".hatch-lot-section > summary", ".hatch-lot-section")
            : (".hatch-lot-head", ".hatch-lot-cell");
        await deadline.BoundAsync("waiting for the lot", () => page.Locator(head).WaitForAsync());
        Assert.Equal(0, await page.Locator(card).CountAsync());
        await deadline.BoundAsync("opening the lot", () => page.Locator(head).ClickAsync());
        await deadline.BoundAsync("waiting for the parked card", () => page.Locator($"{lot} {card}").WaitForAsync());
    }

    /// <summary>
    /// Ten stays of an hour in In Progress that ended in Done, in a second project, so the column has a
    /// normal that a pause of the first does not take away; and a card in the first that entered three hours ago.
    /// </summary>
    private static async Task<(int Project, string Card)> SeedProjectAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PPJ", "PPJ"));
        var reference = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("REF", "REF"));

        var card = (await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Standing three hours", null, null, null, null))).Key;
        var finished = new List<string>();
        for (var i = 1; i <= ColumnNormals.MinimumStays; i++)
            finished.Add((await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(reference.Id, "task", $"Finished {i}", null, null, null, null))).Key);

        using var scope = services.CreateScope();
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

        async Task<long> StandAsync(int projectId, string key, EfHatchStatus column)
        {
            var number = int.Parse(key.Split('-')[1]);
            var issue = await db.Issues.SingleAsync(i => i.ProjectId == projectId && i.Number == number);
            issue.StatusId = column.Id;
            issue.CreatedAt = now.AddDays(-20);
            return issue.Id;
        }

        Move(await StandAsync(project.Id, card, doing), now.AddHours(-3), toDo, doing);

        var left = now.AddDays(-1);
        foreach (var key in finished)
        {
            var id = await StandAsync(reference.Id, key, done);
            Move(id, left.AddHours(-1), toDo, doing);
            Move(id, left, doing, done);
        }

        await db.SaveChangesAsync();
        return (project.Id, card);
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
            // A paused card waits in the Parking Lot rather than its column.
            await FindInTheLotAsync(harness, deadline, paused, phone: profile is not null);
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
