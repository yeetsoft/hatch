using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3336's acceptance, rendered: an issue's page puts <c>Hatch - KEY Title</c>
/// on the tab, following a link to another issue changes it, and leaving for
/// the board puts the scope's title back. The pure title is unit-tested in
/// <c>lib/scope.test.ts</c>; this is the one case for the context that carries
/// it up to the shell.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class IssuePageTitleTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string EpicTitle = "A page for the epic";
    private const string StoryTitle = "A page for the story";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheTab_NamesTheIssue_AtTheDesktopProfile() => RunAsync("IssuePageTitleDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheTab_NamesTheIssue_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("IssuePageTitlePhone", "phone", DeviceProfile.IPhone14Pro);
    }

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
            var (epic, story) = await deadline.BoundAsync("filing an epic and a story", () => FileAsync(baseUrl));

            // An issue's page: the key and the full title.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{epic}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await WaitForTitleAsync(harness, deadline, $"Hatch - {epic} {EpicTitle}");
            output.WriteLine($"{profileName} {epic}: title \"{await TitleAsync(harness, deadline)}\"");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"epic-{profileName}")}");

            // Following a link to another issue changes it, with no reload.
            await harness.ClickAsync(deadline, $".hatch-issue-page a[href$='/issues/{story}']");
            await WaitForTitleAsync(harness, deadline, $"Hatch - {story} {StoryTitle}");
            output.WriteLine($"{profileName} {story}: title \"{await TitleAsync(harness, deadline)}\"");

            // Leaving for another page puts the title that page shows back.
            await harness.ClickAsync(deadline, "a[href='/'], a[href^='/?']");
            await WaitForTitleAsync(harness, deadline, "Hatch");
            output.WriteLine($"{profileName} board: title \"{await TitleAsync(harness, deadline)}\"");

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

    private static Task<string> TitleAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string>(deadline, "reading the tab title", "() => document.title");

    /// <summary>Waits for the exact title, so a title that never arrives fails with what the tab did say.</summary>
    private static Task WaitForTitleAsync(E2eHarness harness, Deadline deadline, string expected) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for the tab title \"{expected}\"", "(want) => document.title === want", expected);

    private static async Task<(string Epic, string Story)> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("TTL", "TTL"));
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "epic", EpicTitle, null, null, null, null));
        var story = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "story", StoryTitle, null, epic.Key, null, null));

        return (epic.Key, story.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
