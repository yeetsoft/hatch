using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4090's order in the console, driven on the real app at the desktop and at
/// <c>iPhone 14 Pro</c>: a number two projects share lists the issue filed last
/// first, not the lower project key; a whole key typed still leads; and the page
/// is saved as a screenshot for a person to look at.
/// </summary>
public class ConsoleRecentFirstTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string RowKeys =
        "() => [...document.querySelectorAll('.hatch-omni [role=option]')].map(o => o.id.slice(o.id.indexOf('-row-') + 5))";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Console_ListsTheNewestIssueFirst_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunAsync("ConsoleRecentFirstDesktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Console_ListsTheNewestIssueFirst_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("ConsoleRecentFirstPhone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, DeviceProfile? profile)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // Issue 2 of AAA is filed first and issue 2 of ZZZ last, so by number
            // AAA-2 came first; by activity ZZZ-2 does.
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var older = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("AAA", "Older"));
            var newer = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ZZZ", "Newer"));
            await CreateAsync(http, older.Id, "Older one");
            await CreateAsync(http, older.Id, "Older two");
            await CreateAsync(http, newer.Id, "Newer one");
            await CreateAsync(http, newer.Id, "Newer two");

            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, "[data-issue-key='ZZZ-2']");

            await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, Prompt);

            await deadline.BoundAsync("typing 2", () => page.Locator(Prompt).FillAsync("2"));
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the rows of 2",
                $"() => ({RowKeys})().slice(0, 2).join() === 'ZZZ-2,AAA-2'");
            output.WriteLine("rows for 2: " + string.Join(", ", await harness.EvaluateAsync<string[]>(deadline, "reading the rows", RowKeys)));
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "number-newest-first"));

            // A whole key typed still leads, whatever its activity.
            await deadline.BoundAsync("typing aaa2", () => page.Locator(Prompt).FillAsync("aaa2"));
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the rows of aaa2",
                $"() => ({RowKeys})()[0] === 'AAA-2'");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "whole-key-first"));

            // The highlight sits on the first row until it is moved.
            await deadline.BoundAsync("typing 2 again", () => page.Locator(Prompt).FillAsync("2"));
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the first row to be the active one",
                "() => { const rows = [...document.querySelectorAll('.hatch-omni [role=option]')]; return rows.length > 1 && rows[0].getAttribute('aria-selected') === 'true' && rows[0].id.endsWith('-row-ZZZ-2'); }");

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

    private static Task<IssueDto> CreateAsync(HttpClient http, int projectId, string title) =>
        PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(projectId, "task", title, null, null, null, null));

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
