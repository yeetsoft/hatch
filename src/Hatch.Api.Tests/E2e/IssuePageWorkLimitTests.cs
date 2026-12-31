using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4192's acceptance, rendered: the page of a work ticket with children has a
/// <c>Children at once</c> field, a number typed there is saved and blank clears
/// it, and the page of a work ticket with no children draws no such field.
/// </summary>
public class IssuePageWorkLimitTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ParentTitle = "A work ticket with a child";
    private const string AloneTitle = "A work ticket on its own";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AWorkTicketsLimit_IsSetOnItsPage_AtTheDesktopProfile() => RunAsync("IssuePageWorkLimitDesktop", "desktop", null);

    /// <summary>Chromium at a phone's width, so the case does not queue for the one WebKit lease the phone cases share.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AWorkTicketsLimit_IsSetOnItsPage_AtANarrowViewport() => RunAsync("IssuePageWorkLimitNarrow", "narrow", null);

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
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
            var (parent, alone) = await deadline.BoundAsync("filing two work tickets and a child", () => FileAsync(baseUrl));

            // A work ticket with a child: the field is there, a number sets it, blank clears it.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{parent}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            if (profileName == "narrow") await harness.SetViewportAsync(deadline, 390, 844);
            // Read, the Details card says "Children at once" and "no limit"; Edit opens the field.
            await deadline.BoundAsync("the fact draws on a work ticket with a child", () => Assertions.Expect(harness.Page!.GetByText("Children at once")).ToBeVisibleAsync());
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"with-child-{profileName}")}");
            await harness.Page!.Locator(".hatch-section-head:has(h2:text-is('Details'))").GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
            var field = harness.Page!.GetByLabel("Children at once");
            await deadline.BoundAsync("the field draws on a work ticket with a child", () => Assertions.Expect(field).ToBeVisibleAsync());
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"with-child-editing-{profileName}")}");

            await field.FillAsync("1");
            await field.BlurAsync();
            await WaitForLimitAsync(harness, deadline, parent, "1");
            await deadline.BoundAsync("the saved number stays in the field", () => Assertions.Expect(field).ToHaveValueAsync("1"));

            await field.FillAsync("");
            await field.BlurAsync();
            await WaitForLimitAsync(harness, deadline, parent, "null");

            // A work ticket with no children draws no such field.
            await harness.GoToAsync(deadline, $"issues/{alone}");
            await harness.WaitForFunctionAsync(deadline, "waiting for the lone ticket's page", $$"""
                () => (document.querySelector('.hatch-issue-page')?.textContent ?? '').includes('{{AloneTitle}}')
                """);
            await deadline.BoundAsync("a work ticket with none draws no field", () => Assertions.Expect(harness.Page!.GetByText("Children at once")).ToHaveCountAsync(0));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"alone-{profileName}")}");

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

    private static Task WaitForLimitAsync(E2eHarness harness, Deadline deadline, string key, string wanted) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for the limit to read {wanted}", $$"""
            async (key) => {
              const res = await fetch(`/api/issues/${key}`);
              if (!res.ok) return false;
              const issue = await res.json();
              return String(issue.wipLimit) === '{{wanted}}';
            }
            """, key);

    private static async Task<(string Parent, string Alone)> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("WLT", "WLT"));
        var parent = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "work", ParentTitle, null, null, null, null));
        await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "work", "Its child", null, parent.Key, null, null));
        var alone = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "work", AloneTitle, null, null, null, null));

        return (parent.Key, alone.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
