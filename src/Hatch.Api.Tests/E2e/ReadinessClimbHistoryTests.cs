using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4057, rendered: in a project with a ladder, setting, lowering and clearing an area's goal, and a climb that
/// waits, leave the climb's words in the area's History on the Readiness page, in the page's own wording. The goal is written over HTTP, as a
/// person's browser would send it, and the page is read each time; the look is saved as a PNG beside the case's other
/// artifacts.
/// </summary>
public class ReadinessClimbHistoryTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;
    private const string Area = "Partner API";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheHistory_ReadsAClimbStartedAndEnded_InAProjectWithALadder()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ReadinessClimbHistory");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var area = await deadline.BoundAsync("filing a project with a ladder and an area", () => FileAsync(baseUrl, harness.Services));

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            await PutGoalAsync(http, area, 5);
            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report");
            await OpenAreaAsync(harness, deadline);
            await WaitForHistoryAsync(harness, deadline, "Climb started to Level 5.");
            await WaitForHistoryAsync(harness, deadline, "Goal set to Level 5.");

            // Raised: the climb goes on, so History gains the goal's line and no second climb.
            await PutGoalAsync(http, area, 6);
            await OpenAreaAsync(harness, deadline);
            await WaitForHistoryAsync(harness, deadline, "Goal changed from Level 5 to Level 6.");
            // The job may have added a waiting line by now, so every line is shown before counting.
            await harness.ClickAsync(deadline, ".hatch-readiness-detail__show-all");
            Assert.Equal(1, await CountAsync(harness, deadline, "Climb started"));

            // Lowered, then set again and cleared.
            await PutGoalAsync(http, area, 4);
            await OpenAreaAsync(harness, deadline);
            await WaitForHistoryAsync(harness, deadline, "Climb ended: the goal was lowered.");

            await PutGoalAsync(http, area, 5);
            using (var cleared = await http.DeleteAsync($"/api/areas/{area}/goal")) Assert.Equal(System.Net.HttpStatusCode.NoContent, cleared.StatusCode);
            await OpenAreaAsync(harness, deadline);
            await WaitForHistoryAsync(harness, deadline, "Climb ended: the goal was cleared.");
            // History shows the newest few; the rest are one press away.
            await harness.ClickAsync(deadline, ".hatch-readiness-detail__show-all");
            Assert.Equal(2, await CountAsync(harness, deadline, "Climb started"));
            Assert.Equal(2, await CountAsync(harness, deadline, "Climb ended"));

            // Set once more, then moved on by the board's job: Level 2 has nothing written, so the climb waits.
            await PutGoalAsync(http, area, 5);
            await deadline.BoundAsync("moving the climb on", () => MoveClimbsAsync(harness.Services));
            await OpenAreaAsync(harness, deadline);
            await WaitForHistoryAsync(harness, deadline, "Climb waiting. Level 2 needs shaping first: write a capability there.");

            await harness.EvaluateOnAsync<bool>(
                deadline, "scrolling History into view", ".hatch-readiness-detail__events", "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "readiness-climb-history")}");
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>One firing of <see cref="ClimbJob"/>, which the host also runs each minute.</summary>
    private static async Task<bool> MoveClimbsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<ClimbJob>(scope.ServiceProvider);
        await job.RunAsync(CancellationToken.None);
        return true;
    }

    private static async Task OpenAreaAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.GoToAsync(deadline, "/readiness?view=report");
        await harness.WaitForVisibleAsync(deadline, $".hatch-readiness-row__title:text-is(\"{Area}\")");
        await harness.ClickAsync(deadline, $".hatch-readiness-row__title:text-is(\"{Area}\")");
        await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events");
    }

    private static Task WaitForHistoryAsync(E2eHarness harness, Deadline deadline, string line) =>
        harness.WaitForVisibleAsync(deadline, $".hatch-readiness-detail__events li:has-text(\"{line}\")");

    /// <summary>How many lines of History hold the words.</summary>
    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string words) =>
        harness.EvaluateAsync<int>(
            deadline, $"counting History lines with {words}",
            "(words) => [...document.querySelectorAll('.hatch-readiness-detail__events li')].filter((li) => li.textContent.includes(words)).length",
            words);

    private static async Task PutGoalAsync(HttpClient http, long area, int level)
    {
        using var response = await http.PutAsJsonAsync($"/api/areas/{area}/goal", new AreaGoalRequest(level), Web);
        Assert.True(response.IsSuccessStatusCode, $"PUT goal answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>
    /// One project with a ladder whose level 2 files an epic and has no standard capability, and one area holding a capability at level 1
    /// that holds: it stands at level 1, so a goal of 4 to 6 is above it. Returns the area's id.
    /// </summary>
    private static async Task<long> FileAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CLM", "Climbs"));
        var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(Area));
        var cap = await PostAsync<object, CapabilityDto>(
            http, $"/api/projects/{project.Id}/capabilities",
            new { statement = "A key is issued", howToTell = "Look at it", areaId = area.Id, level = 1 });
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/capabilities/{cap.Id}/verdicts", new("holds", "the code", "abc1234"));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = project.Id,
            Stages = "{}",
            Levels = JsonSerializer.Serialize(
                new Dictionary<string, LadderLevelDto> { ["2"] = new(Files: LadderFiles.Epic) }, LadderWrites.Json),
            Version = 1,
            UpdatedAt = DateTimeOffset.UtcNow,
            UpdatedBy = "Ada",
        });
        await db.SaveChangesAsync();

        return area.Id;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
