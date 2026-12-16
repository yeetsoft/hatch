using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3366: every Search hit has a tick, none starts ticked, and a bulk edit
/// changes the ticked issues and no others. Ticking does not move the table,
/// a changed search clears the ticks, and <c>/bulk</c> opens with nothing ticked.
///
/// <para>Seeded through the API: project TCK with four open tasks.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class BulkTicksTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static string Select(string label) =>
        $".hatch-bulk-change label:has(.hatch-field__label:text-is(\"{label}\")) select";

    private const string ResultsLine = ".hatch-search-results-line";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Desktop_TicksChooseWhatChanges() => RunAsync("desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Phone_TicksChooseWhatChanges()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string where, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness($"BulkTicks-{where}");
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
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("TCK", "Ticks"));
            var keys = new List<string>();
            for (var n = 1; n <= 4; n++)
            {
                keys.Add((await PostAsync<IssueCreateRequest, IssueDto>(
                    http, "/api/issues", new(project.Id, "task", $"Tick task {n}", null, null, null, null))).Key);
            }

            // Ticks are drawn with bulk edit off, and nothing is ticked.
            await harness.OpenAsync(deadline, baseUrl, "/search");
            var page = harness.Page!;
            await deadline.BoundAsync(
                "waiting for the hits, none ticked",
                () => page.Locator(ResultsLine, new() { HasTextString = "4 of 4 · 0 ticked" }).WaitForAsync());
            Assert.Equal(4, await page.Locator("tbody input[type=checkbox]").CountAsync());
            Assert.Equal(0, await page.Locator("tbody input[type=checkbox]:checked").CountAsync());
            await AssertFitsAsync(harness, deadline, profile is not null);
            output.WriteLine("ticks-off: " + await harness.ScreenshotAsync(deadline, "ticks-off"));

            // Ticking two rows does not move the table.
            var row = page.Locator("tbody tr").Last;
            var before = await PlaceAsync(row);
            await deadline.BoundAsync("ticking the first", () => page.GetByLabel($"Include {keys[0]}").CheckAsync());
            await deadline.BoundAsync("ticking the second", () => page.GetByLabel($"Include {keys[1]}").CheckAsync());
            await deadline.BoundAsync(
                "waiting for 2 ticked",
                () => page.Locator(ResultsLine, new() { HasTextString = "4 of 4 · 2 ticked" }).WaitForAsync());
            var after = await PlaceAsync(row);
            Assert.Equal(before, after);
            Assert.True(await page.GetByLabel("Tick every hit").EvaluateAsync<bool>("(e) => e.indeterminate"), "the head's tick is drawn mixed");
            Assert.DoesNotContain("bulk", page.Url);

            // Bulk edit leaves the ticks as they are, and the address does not hold them.
            await harness.ClickAsync(deadline, "button:has-text(\"Bulk edit\")");
            await harness.WaitForVisibleAsync(deadline, Select("Priority"));
            Assert.Contains("bulk=1", page.Url);
            await page.Locator(ResultsLine, new() { HasTextString = "2 ticked" }).WaitForAsync();
            await AssertFitsAsync(harness, deadline, profile is not null);
            await harness.SelectOptionAsync(deadline, Select("Priority"), "expedited");
            output.WriteLine("ticks-on: " + await harness.ScreenshotAsync(deadline, "ticks-on"));
            await harness.ClickAsync(deadline, "button:has-text(\"Apply to 2\")");
            await deadline.BoundAsync(
                "waiting for the outcome line",
                () => page.Locator(".hatch-bulk-outcome", new() { HasTextString = "2 changed" }).WaitForAsync());

            for (var n = 0; n < 4; n++)
            {
                var issue = await GetAsync<IssueDto>(http, $"/api/issues/{keys[n]}");
                Assert.Equal(n < 2 ? "expedited" : "inherit", issue.PriorityOwn);
            }

            // The hits that are still listed keep their ticks.
            await page.Locator(ResultsLine, new() { HasTextString = "4 of 4 · 2 ticked" }).WaitForAsync();

            // A changed search clears every tick.
            await deadline.BoundAsync("typing words", () => page.GetByLabel("Search issues").FillAsync("Tick task"));
            await deadline.BoundAsync(
                "waiting for the ticks cleared",
                () => page.Locator(ResultsLine, new() { HasTextString = "· 0 ticked" }).WaitForAsync());

            // /bulk opens Search with the form drawn and nothing ticked.
            await harness.GoToAsync(deadline, "/bulk");
            await harness.WaitForVisibleAsync(deadline, Select("Priority"));
            await deadline.BoundAsync(
                "waiting for nothing ticked",
                () => page.Locator(ResultsLine, new() { HasTextString = "4 of 4 · 0 ticked" }).WaitForAsync());
            Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "Nothing to apply" }).IsDisabledAsync());
            await AssertFitsAsync(harness, deadline, profile is not null);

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

    /// <summary>Where a row sits on the page, not on the screen: ticking may scroll the screen, and that is not the table moving.</summary>
    private static async Task<double[]> PlaceAsync(ILocator row) =>
        await row.EvaluateAsync<double[]>(
            "(e) => { const r = e.getBoundingClientRect(); return [r.left + scrollX, r.top + scrollY, r.width, r.height]; }");

    /// <summary>The page may not scroll sideways on the phone; on the desktop the same check costs nothing, so it is made there too.</summary>
    private static async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, bool phone)
    {
        var overflow = await harness.EvaluateAsync<double>(
            deadline,
            "measuring sideways scroll",
            "() => document.documentElement.scrollWidth - window.innerWidth");
        Assert.True(overflow <= 1, $"the page scrolls sideways{(phone ? " on the phone" : "")} by {overflow}px");
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private static async Task<T> GetAsync<T>(HttpClient http, string path)
    {
        using var response = await http.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<T>(text, Web)!;
    }
}
