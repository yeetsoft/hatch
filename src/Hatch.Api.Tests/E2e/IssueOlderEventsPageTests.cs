using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3910's acceptance, rendered: History draws the newest hundred of an issue's events, and
/// "Show older events" under it reads the next page and draws it below until a page comes back
/// short - run against the real host and the built bundle, with 130 events seeded straight into
/// the database, at the desktop and the phone profile. A refresh keeps the older rows already
/// drawn. A screenshot of each state is left in the case's artifact directory.
/// </summary>
public class IssueOlderEventsPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const int Seeded = 130;

    private const int FirstPage = 100;

    private const string HistoryTitle = "summary.hatch-section-title:has-text(\"History\")";

    private const string OlderButton = "button:text-is(\"Show older events\")";

    private const string PriorityPill = ".hatch-status-bar button.hatch-priority-pill-press";

    private const string PriorityBand = ".hatch-priority-band";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task History_ReadsOlderEvents_AtTheDesktopProfile() => RunAsync("IssueOlderEventsDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task History_ReadsOlderEvents_AtThePhoneProfile() =>
        RunAsync("IssueOlderEventsPhone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var where = profile is null ? "desktop" : profile.Device;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (key, total) = await deadline.BoundAsync("filing the issue and seeding its events", () => SeedAsync(baseUrl, harness.Services));
            Assert.True(total > FirstPage, $"the seed left only {total} events - not enough to prove an older page");

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}", reducedMotion: true);
            var p = harness.Page!;
            var title = p.Locator(HistoryTitle);
            var rows = p.Locator(".hatch-events li");
            var older = p.Locator(OlderButton);

            // 1. History draws the newest hundred, the press under it, and no count on the title.
            await deadline.BoundAsync("opening History", () => title.ClickAsync());
            await deadline.BoundAsync("waiting for the first page", () => Expect(rows, FirstPage));
            await deadline.BoundAsync("waiting for the press", () => older.WaitForAsync());
            Assert.DoesNotContain("(", (await deadline.BoundAsync("reading the title with no count", () => title.InnerTextAsync())).Trim());
            await harness.ScreenshotAsync(deadline, $"1-first-page-{where}");

            if (profile is not null)
            {
                var box = await deadline.BoundAsync("measuring the press", () => older.BoundingBoxAsync());
                Assert.NotNull(box);
                Assert.True(box!.Height >= 43.5, $"{where}: the press is {box.Height}px tall, under 44px");
                var viewport = p.ViewportSize;
                Assert.NotNull(viewport);
                Assert.True(box.X >= 0 && box.X + box.Width <= viewport!.Width + 0.5,
                    $"{where}: the press sits from {box.X} to {box.X + box.Width}, outside the {viewport.Width}px viewport");
            }

            // 2. A press reads the rest, until a page comes back short: every seeded row plus the
            // issue's own created event, read off the route rather than assumed.
            await deadline.BoundAsync("pressing Show older events", () => older.ClickAsync());
            await deadline.BoundAsync("waiting for every row", () => Expect(rows, total));
            Assert.Equal(0, await deadline.BoundAsync("counting the press once nothing older is left", () => older.CountAsync()));
            Assert.Contains($"({total})", await deadline.BoundAsync("reading the title with the full count", () => title.InnerTextAsync()));
            await harness.ScreenshotAsync(deadline, $"2-older-read-{where}");

            // 3. A refresh - here, what a save around the issue starts - keeps the older rows already
            // drawn, and adds the one row the save's own priority_changed event writes.
            await harness.ClickAsync(deadline, PriorityPill);
            await harness.ClickAsync(deadline, $"{PriorityBand} .hatch-priority-step:text-is(\"Low\")");
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the priority press to be drawn",
                $"() => (document.querySelector('{PriorityPill}')?.getAttribute('aria-label') ?? '').startsWith('Priority: Low')");
            await Task.Delay(1500);
            Assert.Equal(total + 1, await deadline.BoundAsync("counting the rows after the refresh", () => rows.CountAsync()));
            await harness.ScreenshotAsync(deadline, $"3-after-refresh-{where}");

            harness.AssertNoPageErrors();
            output.WriteLine($"{where}: {FirstPage} drawn with the press showing, the press read the rest up to {total}, and a refresh kept them.");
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

    private static Task Expect(ILocator locator, int count) =>
        Assertions.Expect(locator).ToHaveCountAsync(count, new() { Timeout = 20_000 });

    /// <summary>
    /// A project and one task, with <see cref="Seeded"/> retitled events written straight into the
    /// database with ascending <c>At</c>, as <c>IssueLeftWholePageTests</c> seeds its own. The total
    /// is read back off the route rather than assumed, since the issue's own <c>created</c> event
    /// adds one the seed does not.
    /// </summary>
    private static async Task<(string Key, int Total)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var issue = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Reads older events", null, null, null, null));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        IssueKey.TryParse(issue.Key, out var projectKey, out var number);
        var row = db.Issues.WithKey(projectKey, number).Single();

        var start = DateTimeOffset.UtcNow.AddDays(-1);
        for (var i = 0; i < Seeded; i++)
        {
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = row.Id,
                Actor = "Ada Quasar",
                Kind = EfHatchIssueEvent.Retitled,
                Payload = JsonSerializer.Serialize(new { from = $"Title {i}", to = $"Title {i + 1}" }, Web),
                At = start.AddSeconds(i),
            });
        }
        await db.SaveChangesAsync();

        using var response = await http.GetAsync($"/api/issues/{issue.Key}/events?limit=500");
        Assert.True(response.IsSuccessStatusCode, $"GET events answered {(int)response.StatusCode}");
        var total = JsonSerializer.Deserialize<JsonElement[]>(await response.Content.ReadAsStringAsync(), Web)!.Length;

        return (issue.Key, total);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
