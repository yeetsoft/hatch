using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4067, rendered: the page of an issue a climb filed says which area and level it is for, and the area's name opens
/// that area's row on Readiness and brings it into view. The issue is filed by the climb job itself. The area stands
/// below enough others that its row is off the screen unless the page scrolls to it.
/// </summary>
public class IssueClimbLevelPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Area = "Partner integrations and their sandbox environments";
    private const int AreasAbove = 14;

    private const string Line = ".hatch-issue-filed-for";
    private const string OpenTitle = ".hatch-readiness-row__title[aria-expanded=\"true\"]";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLine_OpensItsAreaOnReadiness_AtTheDesktopProfile() => RunAsync("IssueClimbLevelDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLine_OpensItsAreaOnReadiness_AtThePhoneProfileInChromium() =>
        RunAsync("IssueClimbLevelPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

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
            var area = await deadline.BoundAsync("filing a project with a ladder and its areas", () => FileAsync(baseUrl, harness.Services));
            var key = await deadline.BoundAsync("filing the climb's epic", () => ClimbAsync(harness.Services, area));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}");
            await harness.WaitForVisibleAsync(deadline, Line);

            var words = await harness.EvaluateOnAsync<string>(deadline, "reading the line", Line, "(el) => el.textContent");
            Assert.Equal($"Filed for {Area}, TRL 2 (Concept)", words);

            if (profile is not null)
            {
                var height = await harness.EvaluateOnAsync<double>(
                    deadline, "measuring the link", $"{Line} a", "(el) => el.getBoundingClientRect().height");
                Assert.True(height >= 44, $"the link is {height}px tall on a phone");

                var spill = await harness.EvaluateAsync<double>(
                    deadline, "measuring the page's width", "() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
                Assert.True(spill <= 0, $"the issue page scrolls sideways by {spill}px");
            }

            await harness.EvaluateOnAsync<bool>(
                deadline, "scrolling the line into view", Line, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            output.WriteLine($"{profileName}: saved {await harness.ScreenshotAsync(deadline, $"issue-filed-for-{profileName}")}");

            await harness.ClickAsync(deadline, $"{Line} a");
            await harness.WaitForVisibleAsync(deadline, OpenTitle);

            // The row's top in the viewport, below the phone's bar, and no other row open. A scroll can land a fraction of a
            // pixel past the edge.
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the open row's top to be in view",
                "(selector) => { const rows = document.querySelectorAll(selector); if (rows.length !== 1) return false;"
                + " const top = rows[0].closest('li').getBoundingClientRect().top; return window.scrollY > 0 && top > -1 && top < window.innerHeight / 2; }",
                OpenTitle);
            var title = await harness.EvaluateOnAsync<string>(deadline, "reading the open row's title", OpenTitle, "(el) => el.textContent");
            Assert.StartsWith(Area, title);
            output.WriteLine($"{profileName}: saved {await harness.ScreenshotAsync(deadline, $"readiness-linked-area-{profileName}")}");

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

    /// <summary>
    /// Fires <see cref="ClimbJob"/> until the area's issue is filed, and returns its key. The host runs the job each minute
    /// too, so the filing may be its doing rather than this call's.
    /// </summary>
    private static async Task<string> ClimbAsync(IServiceProvider services, long area)
    {
        while (true)
        {
            using var scope = services.CreateScope();
            await ActivatorUtilities.CreateInstance<ClimbJob>(scope.ServiceProvider).RunAsync(CancellationToken.None);

            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var number = await (
                from filed in db.AreaClimbIssues
                join issue in db.Issues on filed.IssueId equals issue.Id
                where filed.AreaId == area
                select (int?)issue.Number).SingleOrDefaultAsync();
            if (number is not null) return $"CLM-{number}";

            await Task.Delay(500);
        }
    }

    /// <summary>
    /// One project with a ladder whose level 2 files an epic, <see cref="AreasAbove"/> areas with nothing in them, and after
    /// them one holding a capability at level 1 that holds and one at level 2 that does not, with a goal of 4. Returns that
    /// last area's id.
    /// </summary>
    private static async Task<long> FileAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CLM", "Climbs"));
        for (var i = 1; i <= AreasAbove; i++)
            await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new($"Area {i:00}"));
        var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(Area));

        var holds = await PostAsync<object, CapabilityDto>(
            http, $"/api/projects/{project.Id}/capabilities",
            new { statement = "A key is issued", howToTell = "Look at it", areaId = area.Id, level = 1 });
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/capabilities/{holds.Id}/verdicts", new("holds", "the code", "abc1234"));
        await PostAsync<object, CapabilityDto>(
            http, $"/api/projects/{project.Id}/capabilities",
            new { statement = "A partner reads readings", howToTell = "Ask for one", areaId = area.Id, level = 2 });

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = project.Id,
                Stages = "{}",
                Levels = JsonSerializer.Serialize(
                    new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Concept", Files: LadderFiles.Epic) }, LadderWrites.Json),
                Version = 1,
                UpdatedAt = DateTimeOffset.UtcNow,
                UpdatedBy = "Ada",
            });
            await db.SaveChangesAsync();
        }

        using var goal = await http.PutAsJsonAsync($"/api/areas/{area.Id}/goal", new AreaGoalRequest(4), Web);
        Assert.True(goal.IsSuccessStatusCode, $"PUT goal answered {(int)goal.StatusCode}: {await goal.Content.ReadAsStringAsync()}");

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
