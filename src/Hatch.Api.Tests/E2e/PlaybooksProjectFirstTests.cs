using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// AR-233's acceptance, rendered: on an install with two projects, the Playbooks
/// page's New playbook dialog shows Project first, then From, and an opened row's
/// Edit dialog shows Project first. Run against the real API at the desktop
/// viewport in Chromium, with each look saved as a PNG beside the case's other
/// artifacts.
/// </summary>
public class PlaybooksProjectFirstTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Open = "tbody tr .hatch-playbook-row-open";

    private const string Labels = "() => [...document.querySelectorAll('.hatch-field-grid .hatch-field__label')].map(l => l.textContent)";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheProjectField_IsFirstInNewAndEdit_WithTwoProjects_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PlaybooksProjectFirst");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await deadline.BoundAsync("creating two projects", () => CreateProjectsAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/playbooks");
            await harness.WaitForVisibleAsync(deadline, Open);

            // New playbook: Project, then From.
            await harness.ClickAsync(deadline, "button:text-is(\"New playbook\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-field-grid .hatch-field__label");
            // The Project field is drawn once the projects have been read; the labels are read after it, not before.
            await harness.WaitForVisibleAsync(deadline, ".hatch-field-grid .hatch-field__label:text-is(\"Project\")");
            var created = await harness.EvaluateAsync<string[]>(deadline, "reading the New labels", Labels);
            output.WriteLine("new: " + string.Join(", ", created));
            Assert.Equal("Project", created[0]);
            Assert.Equal("From", created[1]);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "playbooks-project-first-new")}");
            await harness.ClickAsync(deadline, "button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, ".hatch-field-grid .hatch-field__label");

            // Edit: Project first, and no From.
            await harness.ClickAsync(deadline, Open);
            await harness.WaitForVisibleAsync(deadline, ".hatch-field-grid .hatch-field__label");
            // The Project field is drawn once the projects have been read; the labels are read after it, not before.
            await harness.WaitForVisibleAsync(deadline, ".hatch-field-grid .hatch-field__label:text-is(\"Project\")");
            var edited = await harness.EvaluateAsync<string[]>(deadline, "reading the Edit labels", Labels);
            output.WriteLine("edit: " + string.Join(", ", edited));
            Assert.Equal("Project", edited[0]);
            Assert.DoesNotContain("From", edited);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "playbooks-project-first-edit")}");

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

    private static async Task CreateProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PFA", "First"));
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PFB", "Second"));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
