using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3264: with bulk edit on, Search's Change form sets Priority, Pre-approval
/// and Human work on every ticked issue in one request. Each starts at leave
/// alone; a person who may not approve sees Pre-approved disabled, with a title
/// naming a ticked issue; and the page does not scroll sideways with the three
/// fields drawn.
///
/// <para>Seeded through the API: project LVL with three open tasks, the first
/// already Pre-approved (the caller made the project, so the server calls them
/// its owner).</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class BulkLevelsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static string Select(string label) =>
        $".hatch-bulk-change label:has(.hatch-field__label:text-is(\"{label}\")) select";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Desktop_SetsThreeLevels() => RunAsync("desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Phone_SetsThreeLevels()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string where, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness($"BulkLevels-{where}");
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
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LVL", "Levels"));
            var keys = new List<string>();
            for (var n = 1; n <= 3; n++)
            {
                keys.Add((await PostAsync<IssueCreateRequest, IssueDto>(
                    http, "/api/issues", new(project.Id, "task", $"Task {n} to set", null, null, null, null))).Key);
            }
            using (var set = await http.PutAsJsonAsync($"/api/issues/{keys[0]}/pre-approval", new PreApprovalRequest("preapproved"), Web))
            {
                Assert.True(set.IsSuccessStatusCode, $"seeding Pre-approved answered {(int)set.StatusCode}");
            }

            await harness.OpenAsync(deadline, baseUrl, "/search?bulk=1");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, Select("Priority"));
            await deadline.BoundAsync(
                "waiting for the hits listed",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "3 of 3 · 0 ticked" }).WaitForAsync());
            await deadline.BoundAsync("ticking every hit", () => page.GetByLabel("Tick every hit").CheckAsync());
            await deadline.BoundAsync(
                "waiting for every hit ticked",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "3 of 3 · 3 ticked" }).WaitForAsync());

            // Each of the three starts at leave alone, and with nothing chosen there is nothing to apply.
            foreach (var label in new[] { "Priority", "Pre-approval", "Human work" })
            {
                Assert.Equal("__keep__", await page.Locator(Select(label)).InputValueAsync());
            }
            Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "Nothing to apply" }).IsDisabledAsync());
            Assert.Equal(
                ["— leave alone —", "Inherit", "Emergency", "Expedited", "Normal", "Low", "Economy", "Paused"],
                await page.Locator($"{Select("Priority")} option").AllInnerTextsAsync());
            Assert.Equal(
                ["— leave alone —", "Inherit", "None", "Express", "Pre-approved"],
                await page.Locator($"{Select("Pre-approval")} option").AllInnerTextsAsync());
            Assert.Equal(
                ["— leave alone —", "Inherit", "Human", "Agent"],
                await page.Locator($"{Select("Human work")} option").AllInnerTextsAsync());
            await ShowFieldsAsync(harness, deadline);
            output.WriteLine("bulk-levels-open: " + await harness.ScreenshotAsync(deadline, "bulk-levels-open"));
            await AssertFitsAsync(harness, deadline, profile is not null);

            // One press, one request, all three.
            var bulkRequests = 0;
            page.Request += (_, request) =>
            {
                if (request.Method == "POST" && request.Url.EndsWith("/api/issues/bulk", StringComparison.Ordinal)) bulkRequests++;
            };
            await harness.SelectOptionAsync(deadline, Select("Priority"), "expedited");
            await harness.SelectOptionAsync(deadline, Select("Human work"), "human");
            await harness.SelectOptionAsync(deadline, Select("Pre-approval"), "express");
            await ShowFieldsAsync(harness, deadline);
            output.WriteLine("bulk-levels-chosen: " + await harness.ScreenshotAsync(deadline, "bulk-levels-chosen"));
            await AssertFitsAsync(harness, deadline, profile is not null);
            await harness.ClickAsync(deadline, "button:has-text(\"Apply to 3\")");
            await deadline.BoundAsync(
                "waiting for the outcome line",
                () => page.Locator(".hatch-bulk-outcome", new() { HasTextString = "3 changed" }).WaitForAsync());
            Assert.Equal(1, bulkRequests);
            await deadline.BoundAsync(
                "scrolling to the outcome",
                () => page.Locator(".hatch-bulk-outcome").EvaluateAsync("(e) => e.scrollIntoView({ block: 'center' })"));
            output.WriteLine("bulk-levels-outcome: " + await harness.ScreenshotAsync(deadline, "bulk-levels-outcome"));

            foreach (var key in keys)
            {
                var issue = await GetAsync<IssueDto>(http, $"/api/issues/{key}");
                Assert.Equal("expedited", issue.PriorityOwn);
                Assert.Equal("human", issue.HumanWorkOwn);
                Assert.Equal("express", issue.PreApprovalOwn);
            }

            // The form still holds the same choices: a second press changes nothing.
            await harness.ClickAsync(deadline, "button:has-text(\"Apply to 3\")");
            await deadline.BoundAsync(
                "waiting for already like that",
                () => page.Locator(".hatch-bulk-outcome", new() { HasTextString = "3 already like that" }).WaitForAsync());

            // A person who may not approve: Pre-approved is disabled and its title names an issue.
            await page.RouteAsync(
                "**/api/projects",
                async route =>
                {
                    var response = await route.FetchAsync();
                    var body = (await response.TextAsync()).Replace("\"canApprove\":true", "\"canApprove\":false", StringComparison.Ordinal);
                    await route.FulfillAsync(new() { Response = response, Body = body });
                });
            await harness.GoToAsync(deadline, "/search?bulk=1");
            await harness.WaitForVisibleAsync(deadline, Select("Pre-approval"));
            await deadline.BoundAsync(
                "waiting for the hits listed",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "3 of 3 · 0 ticked" }).WaitForAsync());
            await deadline.BoundAsync("ticking every hit", () => page.GetByLabel("Tick every hit").CheckAsync());
            await deadline.BoundAsync(
                "waiting for every hit ticked",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "3 of 3 · 3 ticked" }).WaitForAsync());
            var preapproved = page.Locator($"{Select("Pre-approval")} option[value=preapproved]");
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for Pre-approved to be disabled",
                "() => document.querySelector('.hatch-bulk-change option[value=preapproved]')?.disabled === true");
            var title = await preapproved.GetAttributeAsync("title");
            Assert.Matches(@"^LVL-\d+: Only an owner or approver", title);
            Assert.False(await page.Locator($"{Select("Pre-approval")} option[value=express]").IsDisabledAsync());
            output.WriteLine("pre-approved title: " + title);
            await ShowFieldsAsync(harness, deadline);
            output.WriteLine("bulk-levels-blocked: " + await harness.ScreenshotAsync(deadline, "bulk-levels-blocked"));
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

    /// <summary>Brings the three new fields to the middle of the screen, so the picture saved next shows them.</summary>
    private static Task ShowFieldsAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync(
            "scrolling to the Pre-approval field",
            () => harness.Page!.Locator(Select("Pre-approval")).EvaluateAsync("(e) => e.scrollIntoView({ block: 'center' })"));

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
