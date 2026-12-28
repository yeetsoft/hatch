using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3868's acceptance, driven: on an epic's page every row of the Progress
/// section draws a pressable pill with the child's own column; choosing a
/// column on it moves that child only, and focus is on the moved child's pill
/// afterwards. Run at the desktop viewport and at the <c>iPhone 14 Pro</c>
/// descriptor in Chromium, where the pill is at least 44px tall.
///
/// <para>A screenshot of each state is left in the case's artifact
/// directory.</para>
/// </summary>
public class ChildStatusFromRowTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AChildRow_MovesItsChild_OnTheDesktop() => RunAsync("ChildStatusFromRowDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AChildRow_MovesItsChild_OnThePhone() => RunAsync("ChildStatusFromRowPhone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, DeviceProfile? profile)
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
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
            var epic = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "epic", "The epic", null, null, null, null));
            var story = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "story", "A story with tasks", null, epic.Key, null, null));
            var task = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "Its task", null, story.Key, null, null));
            var first = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "story", "First leaf", null, epic.Key, null, null));
            var second = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "story", "Second leaf", null, epic.Key, null, null));

            // A column a press may take: not the one the leaf is in, and no rule on it.
            var before = await StatusOfAsync(http, first.Key);
            var target = (await BoardAsync(http)).Statuses
                .Where(s => s.Id != before && !s.IsTerminal && !s.IsDeferred && !s.IsProtected && !s.MergesPullRequest)
                .OrderBy(s => s.SortOrder)
                .First();

            await harness.OpenAsync(deadline, baseUrl, "/issues/" + epic.Key);
            var page = harness.Page!;
            var pill = (string key) => page.Locator(".hatch-progress-row").GetByRole(AriaRole.Button, new() { NameRegex = new("^Status: .* Move " + key + "$") });

            // Every row draws a pill, the story's meter among them.
            foreach (var key in new[] { story.Key, first.Key, second.Key })
                await deadline.BoundAsync("waiting for " + key + "'s pill", () => pill(key).WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            Assert.Equal(3, await page.Locator(".hatch-progress-row .hatch-status-pill-press").CountAsync());
            Assert.Equal(1, await page.Locator(".hatch-progress-row .hatch-meter").CountAsync());
            Assert.Equal(1, await page.Locator(".hatch-progress-row--picker").CountAsync());
            output.WriteLine("rows: " + await harness.ScreenshotAsync(deadline, "1-rows"));

            // The pill's box meets the phone's 44px.
            var box = await pill(first.Key).BoundingBoxAsync();
            Assert.NotNull(box);
            if (profile is not null) Assert.True(box!.Height >= 44, $"the pill is {box.Height}px tall");

            // Open the band: the row's own pill, the band on a line under it.
            await pill(first.Key).ClickAsync();
            var step = page.Locator(".hatch-progress-row .hatch-status-band").GetByRole(AriaRole.Button, new() { Name = target.Name, Exact = true });
            await deadline.BoundAsync("waiting for the band", () => step.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await Task.Delay(500); // the band fades in; a shot mid-fade shows nothing
            output.WriteLine("band: " + await harness.ScreenshotAsync(deadline, "2-band"));

            var patches = 0;
            page.Request += (_, request) =>
            {
                if (request.Method == "PATCH" && request.Url.Contains("/api/issues/", StringComparison.Ordinal)) Interlocked.Increment(ref patches);
            };

            await step.ClickAsync();
            await deadline.BoundAsync("waiting for the pill to read " + target.Name, () =>
                page.Locator(".hatch-progress-row .hatch-status-pill-press", new() { HasText = target.Name }).First.WaitForAsync());
            await deadline.BoundAsync("waiting for focus to land on the moved pill", async () =>
            {
                while (await FocusedLabelAsync(page) is not { } label || !label.EndsWith("Move " + first.Key, StringComparison.Ordinal))
                    await Task.Delay(50);
            });
            Assert.Equal(1, Volatile.Read(ref patches));

            // That child moved, and no other did.
            Assert.Equal(target.Id, await StatusOfAsync(http, first.Key));
            Assert.Equal(before, await StatusOfAsync(http, second.Key));
            Assert.Equal(before, await StatusOfAsync(http, story.Key));
            Assert.Equal(before, await StatusOfAsync(http, task.Key));
            Assert.Equal(before, await StatusOfAsync(http, epic.Key));
            output.WriteLine("moved: " + await harness.ScreenshotAsync(deadline, "3-moved"));

            // A story with an open task, moved into a terminal column, offers to close what is beneath it.
            var terminal = (await BoardAsync(http)).Statuses.Where(s => s.IsTerminal).OrderBy(s => s.SortOrder).First();
            await pill(story.Key).ClickAsync();
            await page.Locator(".hatch-progress-row .hatch-status-band").GetByRole(AriaRole.Button, new() { Name = terminal.Name, Exact = true }).ClickAsync();
            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = "what is under " + story.Key });
            await deadline.BoundAsync("waiting for the close offer", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            output.WriteLine("close offer: " + await harness.ScreenshotAsync(deadline, "4-close-offer"));
            Assert.Equal(terminal.Id, await StatusOfAsync(http, story.Key));
            Assert.Equal(before, await StatusOfAsync(http, task.Key));
            await dialog.GetByRole(AriaRole.Button, new() { NameRegex = new("^Leave ") }).ClickAsync();
            await deadline.BoundAsync("waiting for the offer to close", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden }));
            Assert.Equal(before, await StatusOfAsync(http, task.Key));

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

    private static Task<string?> FocusedLabelAsync(IPage page) =>
        page.EvaluateAsync<string?>("document.activeElement?.getAttribute('aria-label') ?? null");

    private static async Task<int> StatusOfAsync(HttpClient http, string key) =>
        (await http.GetFromJsonAsync<IssueDto>("/api/issues/" + key, Web))!.StatusId;

    private static async Task<BoardDto> BoardAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<BoardDto>("/api/board", Web))!;

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
