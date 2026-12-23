using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3869's acceptance, driven: on an epic's page, Select shows a tick on every
/// row and a line holding the head tick, the count and a status pill; ticking
/// two children and choosing a column asks first, <c>Leave them</c> moves
/// nothing and keeps the ticks, and <c>Move them</c> sends one bulk request that
/// moves both, clears the ticks and leaves Select on. Run at the desktop viewport
/// and at the <c>iPhone 14 Pro</c> descriptor in Chromium, where every tick and
/// the pill are at least 44px tall.
///
/// <para>A screenshot of each state is left in the case's artifact
/// directory.</para>
/// </summary>
public class ChildBulkStatusTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TickedChildren_MoveTogether_OnTheDesktop() => RunAsync("ChildBulkStatusDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TickedChildren_MoveTogether_OnThePhone() => RunAsync("ChildBulkStatusPhone", DeviceProfile.IPhone14ProChromium);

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
            var first = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "story", "First leaf", null, epic.Key, null, null));
            var second = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "story", "Second leaf", null, epic.Key, null, null));
            var third = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "story", "Third leaf", null, epic.Key, null, null));

            // A column a press may take: not the one the leaves are in, and no rule on it.
            var before = await StatusOfAsync(http, first.Key);
            var target = (await BoardAsync(http)).Statuses
                .Where(s => s.Id != before && !s.IsTerminal && !s.IsDeferred && !s.IsProtected && !s.MergesPullRequest)
                .OrderBy(s => s.SortOrder)
                .First();

            await harness.OpenAsync(deadline, baseUrl, "/issues/" + epic.Key);
            var page = harness.Page!;

            var select = page.GetByRole(AriaRole.Button, new() { Name = "Select", Exact = true });
            await deadline.BoundAsync("waiting for Select", () => select.WaitForAsync(new() { State = WaitForSelectorState.Visible }));

            // Off: no ticks, no line.
            Assert.Equal("false", await select.GetAttributeAsync("aria-pressed"));
            Assert.Equal(0, await page.GetByLabel("Tick every child").CountAsync());
            Assert.Equal(0, await page.Locator(".hatch-progress-tick").CountAsync());
            output.WriteLine("select off: " + await harness.ScreenshotAsync(deadline, "1-select-off"));

            // On: a tick on every row, and the line.
            await select.ClickAsync();
            var headTick = page.GetByLabel("Tick every child");
            await deadline.BoundAsync("waiting for the head tick", () => headTick.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            Assert.Equal("true", await select.GetAttributeAsync("aria-pressed"));
            Assert.Equal(3, await page.Locator(".hatch-progress-row .hatch-progress-tick input").CountAsync());
            Assert.Equal(0, await page.Locator(".hatch-progress-row .hatch-progress-tick input:checked").CountAsync());
            var bulkPill = page.GetByRole(AriaRole.Button, new() { Name = "Move the ticked children" });
            Assert.True(await bulkPill.IsDisabledAsync(), "the pill is enabled with nothing ticked");
            await page.GetByText("0 ticked").WaitForAsync();

            if (profile is not null)
            {
                foreach (var tick in await page.Locator(".hatch-progress-tick").AllAsync())
                {
                    var box = await tick.BoundingBoxAsync();
                    Assert.NotNull(box);
                    Assert.True(box!.Height >= 44, $"a tick is {box.Height}px tall");
                }
                var pillBox = await bulkPill.BoundingBoxAsync();
                Assert.NotNull(pillBox);
                Assert.True(pillBox!.Height >= 44, $"the pill is {pillBox.Height}px tall");
            }

            // Tick two: the count follows and the pill is enabled.
            await page.GetByLabel("Include " + first.Key).CheckAsync();
            await page.GetByLabel("Include " + second.Key).CheckAsync();
            await page.GetByText("2 ticked").WaitForAsync();
            Assert.False(await bulkPill.IsDisabledAsync(), "the pill is disabled with two ticked");
            output.WriteLine("two ticked: " + await harness.ScreenshotAsync(deadline, "2-two-ticked"));

            var posts = 0;
            page.Request += (_, request) =>
            {
                if (request.Method == "POST" && request.Url.EndsWith("/api/issues/bulk", StringComparison.Ordinal)) Interlocked.Increment(ref posts);
            };

            // Choose a column: asked first, naming both.
            await bulkPill.ClickAsync();
            var step = page.Locator(".hatch-progress-select .hatch-status-band").GetByRole(AriaRole.Button, new() { Name = target.Name, Exact = true });
            await deadline.BoundAsync("waiting for the band", () => step.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await Task.Delay(500); // the band fades in; a shot mid-fade shows nothing
            output.WriteLine("band: " + await harness.ScreenshotAsync(deadline, "3-band"));
            await step.ClickAsync();

            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = "Move 2 to " + target.Name });
            await deadline.BoundAsync("waiting for the confirmation", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            Assert.Equal(1, await dialog.GetByText(first.Key).CountAsync());
            Assert.Equal(1, await dialog.GetByText(second.Key).CountAsync());
            Assert.Equal(0, await dialog.GetByText(third.Key).CountAsync());
            output.WriteLine("confirmation: " + await harness.ScreenshotAsync(deadline, "4-confirmation"));

            // Leave them: nothing sent, nothing moved, the ticks stay.
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Leave them" }).ClickAsync();
            await deadline.BoundAsync("waiting for the confirmation to close", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden }));
            Assert.Equal(0, Volatile.Read(ref posts));
            Assert.Equal(before, await StatusOfAsync(http, first.Key));
            Assert.Equal(before, await StatusOfAsync(http, second.Key));
            await page.GetByText("2 ticked").WaitForAsync();

            // Choose it again, and Move them: one request, both moved.
            await bulkPill.ClickAsync();
            await step.WaitForAsync(new() { State = WaitForSelectorState.Visible });
            await step.ClickAsync();
            await deadline.BoundAsync("waiting for the confirmation again", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Move them" }).ClickAsync();
            await deadline.BoundAsync("waiting for the confirmation to close", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden }));
            await page.GetByText("0 ticked").WaitForAsync();

            Assert.Equal(1, Volatile.Read(ref posts));
            Assert.Equal(target.Id, await StatusOfAsync(http, first.Key));
            Assert.Equal(target.Id, await StatusOfAsync(http, second.Key));
            Assert.Equal(before, await StatusOfAsync(http, third.Key));
            Assert.Equal(before, await StatusOfAsync(http, epic.Key));

            // The ticks are clear and Select is still on; the section shows the new columns.
            Assert.Equal(0, await page.Locator(".hatch-progress-row .hatch-progress-tick input:checked").CountAsync());
            Assert.Equal("true", await select.GetAttributeAsync("aria-pressed"));
            Assert.Equal(2, await page.Locator(".hatch-progress-row .hatch-status-pill-press", new() { HasText = target.Name }).CountAsync());
            await page.Locator(".hatch-progress-outcome", new() { HasText = "2 changed" }).WaitForAsync();
            output.WriteLine("moved: " + await harness.ScreenshotAsync(deadline, "5-moved"));

            // Select again hides the ticks and the line.
            await select.ClickAsync();
            await deadline.BoundAsync("waiting for the ticks to go", () => headTick.WaitForAsync(new() { State = WaitForSelectorState.Detached }));
            Assert.Equal(0, await page.Locator(".hatch-progress-tick").CountAsync());
            Assert.Equal("false", await select.GetAttributeAsync("aria-pressed"));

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
