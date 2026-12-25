using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3919's acceptance, rendered: the Goal part of an open area says in one line whether the area is climbing, waiting
/// or at rest with work left open, links each issue it names, and offers no <b>Put on the board</b> while the climb is
/// open. Run at the desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, each in the light
/// and the dark theme.
///
/// <para>One project with a ladder whose levels 2 and 3 file an epic, and one place for climbs. Every area stands at
/// level 1. One is given a goal, has its epic filed by the board's job and has the goal cleared, so its epic is left
/// open. Then two are given goals: the first takes the place and the second waits for it. A fourth has no goal and no
/// climb, and draws no line.</para>
/// </summary>
public class ReadinessClimbStatePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Climbing = "Partner API";
    private const string Waiting = "Billing";
    private const string Left = "Alerts";
    private const string Quiet = "Search";
    private const string Line = ".hatch-readiness-goal__climb";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClimbLine_SaysEachState_AtTheDesktopProfile() => RunAsync("ReadinessClimbStateDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClimbLine_SaysEachState_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessClimbStatePhone", "phone", DeviceProfile.IPhone14Pro);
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
            var keys = await deadline.BoundAsync("filing a project with a ladder and four areas", () => FileAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");

            // Climbing: the level and its epic, and no press to put the gap on the board beside the climb.
            await OpenAreaAsync(harness, deadline, Climbing);
            Assert.Equal($"Climbing to Level 2 with {keys.Climbing}.", await TextAsync(harness, deadline, Line));
            Assert.EndsWith($"/issues/{keys.Climbing}", await HrefAsync(harness, deadline, $"{Line} a"));
            Assert.Equal(0, await CountAsync(harness, deadline, $"button[aria-label=\"Put on the board: {Climbing}\"]"));
            Assert.True(await harness.IsVisibleAsync(deadline, $"button[aria-label=\"Change the goal: {Climbing}\"]"));
            await ShootBothThemesAsync(harness, deadline, $"readiness-climbing-{profileName}");
            await AssertFitsAsync(harness, deadline);

            // Waiting: its place in line, and no press either.
            await OpenAreaAsync(harness, deadline, Waiting);
            Assert.Equal("Waiting for a place, 1st in line.", await TextAsync(harness, deadline, Line));
            Assert.Equal(0, await CountAsync(harness, deadline, $"button[aria-label=\"Put on the board: {Waiting}\"]"));
            await ShootBothThemesAsync(harness, deadline, $"readiness-waiting-{profileName}");
            await AssertFitsAsync(harness, deadline);

            // At rest with its goal cleared: the epic the climb left open, under the line that says there is no goal.
            await OpenAreaAsync(harness, deadline, Left);
            Assert.Equal($"Not climbing. Still open from the last climb: {keys.Left}.", await TextAsync(harness, deadline, Line));
            Assert.EndsWith($"/issues/{keys.Left}", await HrefAsync(harness, deadline, $"{Line} a"));
            Assert.Equal(1, await CountAsync(harness, deadline, ".hatch-readiness-goal__none"));
            await ShootBothThemesAsync(harness, deadline, $"readiness-left-open-{profileName}");
            await AssertFitsAsync(harness, deadline);

            // At rest with nothing left open: no line.
            await OpenAreaAsync(harness, deadline, Quiet);
            Assert.Equal(0, await CountAsync(harness, deadline, Line));
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>Reads the page again, so that one area alone is open, and opens it.</summary>
    private static async Task OpenAreaAsync(E2eHarness harness, Deadline deadline, string area)
    {
        var row = $".hatch-readiness-row__title:text-is(\"{area}\")";
        await harness.GoToAsync(deadline, "/portfolio?view=report");
        await harness.WaitForVisibleAsync(deadline, row);
        await harness.ClickAsync(deadline, row);
        await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal");
    }

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<int>(deadline, $"counting {selector}", "(selector) => document.querySelectorAll(selector).length", selector);

    private static Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.textContent.trim()");

    private static Task<string> HrefAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.getAttribute('href')");

    /// <summary>The Goal part as it stands, saved in the dark theme and then the light one.</summary>
    private async Task ShootBothThemesAsync(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", """
                (theme) => {
                  document.documentElement.setAttribute('data-theme', theme);
                  document.activeElement?.blur();
                  return true;
                }
                """, theme);
            await harness.EvaluateOnAsync<bool>(
                deadline, "scrolling the Goal part into view", ".hatch-readiness-goal",
                "(el) => { el.scrollIntoView({ block: 'start' }); return true; }");
            // A shot taken while the row is still opening, or the theme still turning, is faint.
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the page to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}")}");
        }
    }

    private static async Task AssertFitsAsync(E2eHarness harness, Deadline deadline)
    {
        var fits = await harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
        Assert.True(
            fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
            $"the page scrolls sideways: {fits}");
    }

    /// <summary>The project and its areas in the states the case reads. Returns the key of each epic a line names.</summary>
    private static async Task<(string Climbing, string Left)> FileAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CLS", "Climbing"));

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            LadderLevelDto Files(int level) =>
                new(Files: LadderFiles.Epic, Capabilities: [new LadderCapabilityDto(null, $"Standard for level {level}", null)]);
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = project.Id,
                Stages = "{}",
                Levels = JsonSerializer.Serialize(
                    new Dictionary<string, LadderLevelDto> { ["2"] = Files(2), ["3"] = Files(3) }, LadderWrites.Json),
                Version = 1,
                UpdatedAt = DateTimeOffset.UtcNow,
                UpdatedBy = "Ada",
            });
            (await db.Projects.SingleAsync(p => p.Id == project.Id)).AreasClimbingAtOnce = 1;
            await db.SaveChangesAsync();
        }

        // Each area stands at level 1.
        async Task<long> AreaAsync(string name)
        {
            var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(name));
            var held = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement = $"{name} has a key", howToTell = "Look at it", areaId = area.Id, level = 1 });
            await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                http, $"/api/capabilities/{held.Id}/verdicts", new("holds", "the code", "abc1234"));
            return area.Id;
        }

        var climbing = await AreaAsync(Climbing);
        var waiting = await AreaAsync(Waiting);
        var left = await AreaAsync(Left);
        await AreaAsync(Quiet);

        // Given a goal, filed, then cleared: the epic stays open behind it.
        await PutGoalAsync(http, left, 3);
        await MoveClimbsAsync(services);
        using (var cleared = await http.DeleteAsync($"/api/areas/{left}/goal"))
            Assert.Equal(System.Net.HttpStatusCode.NoContent, cleared.StatusCode);

        await PutGoalAsync(http, climbing, 3);
        await PutGoalAsync(http, waiting, 3);
        await MoveClimbsAsync(services);

        // Written after the job has filed, so nothing drives them: the gap the press would take on, were it offered.
        foreach (var areaId in new[] { climbing, waiting })
        {
            await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement = $"Two partners use area {areaId}", howToTell = "Look at it", areaId, level = 3 });
        }

        using var read = services.CreateScope();
        var context = read.ServiceProvider.GetRequiredService<HatchContext>();
        async Task<string> FiledAsync(long areaId)
        {
            var issueId = (await context.AreaClimbIssues.AsNoTracking().SingleAsync(i => i.AreaId == areaId)).IssueId;
            var issue = await context.Issues.AsNoTracking().SingleAsync(i => i.Id == issueId);
            return $"{project.Key}-{issue.Number}";
        }

        return (await FiledAsync(climbing), await FiledAsync(left));
    }

    /// <summary>One firing of <see cref="ClimbJob"/>, which the host also runs each minute.</summary>
    private static async Task MoveClimbsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<ClimbJob>(scope.ServiceProvider);
        await job.RunAsync(CancellationToken.None);
    }

    private static async Task PutGoalAsync(HttpClient http, long area, int level)
    {
        using var response = await http.PutAsJsonAsync($"/api/areas/{area}/goal", new AreaGoalRequest(level), Web);
        Assert.True(response.IsSuccessStatusCode, $"PUT goal answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
