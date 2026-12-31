using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The issue page's <em>Fixes the trunk</em> checkbox, rendered and driven
/// against the real host and the built bundle.
///
/// <para>A task is opened while no trunk fails, and its box is disabled with the
/// reason as its title; so is an epic's. A failing trunk is then bound to the
/// project, and the box is enabled and unticked. Ticking it calls the real PUT
/// and the page, with no reload, shows it ticked and saying
/// <c>main: CI</c>; the attention panel's row for the trunk then links to the
/// issue. Unticking brings <em>File a bug</em> back. Last, a context whose
/// caller reads as a key sees the state as words and no input.</para>
///
/// <para>Run on both profiles; the phone case also asserts the status bar does
/// not overflow the viewport.</para>
/// </summary>
public class TrunkFixCheckboxTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Canonical = "forge.example/owner/repo";

    private const string Box = ".hatch-status-bar .hatch-trunkfix-box";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Runs in the page: the box's state, its label's title and words, and whether the bar overflows.</summary>
    private const string ReadScript = """
        () => {
          const box = document.querySelector('.hatch-status-bar .hatch-trunkfix-box');
          const bar = document.querySelector('.hatch-status-bar');
          const label = box?.closest('label');
          const said = document.querySelector('.hatch-status-bar .hatch-trunkfix-said');
          const edge = (label ?? said ?? box)?.getBoundingClientRect().right ?? 0;
          return {
            present: !!box,
            checked: box?.checked ?? false,
            disabled: box?.disabled ?? false,
            title: label?.title ?? '',
            said: said?.innerText ?? '',
            overflows: bar.scrollWidth > bar.clientWidth + 1 || edge > window.innerWidth + 1,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheCheckbox_ShowsTicksAndUnticks_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "TrunkFix");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheCheckbox_ShowsTicksAndUnticks_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "TrunkFixPhone");
    }

    private async Task RunAsync(DeviceProfile? profile, string name)
    {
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
            var (projectId, epic, task, work) = await deadline.BoundAsync("filing the issues", () => SeedAsync(baseUrl, harness.Services));

            // 1. No trunk fails: the task's box is disabled and says why; so is the epic's.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, Box);
            var none = await ReadAsync(harness, deadline);
            output.WriteLine("no failing trunk: " + none);
            Assert.True(none.GetProperty("disabled").GetBoolean(), $"the box is enabled with no failing trunk: {none}");
            Assert.False(none.GetProperty("checked").GetBoolean());
            Assert.Contains("No trunk of TFX is failing", none.GetProperty("title").GetString());
            Assert.False(none.GetProperty("overflows").GetBoolean(), $"the status bar overflows: {none}");
            await harness.ScreenshotAsync(deadline, $"{name}-1-none");

            await harness.GoToAsync(deadline, $"/issues/{epic}");
            await harness.WaitForVisibleAsync(deadline, Box);
            var epicState = await ReadAsync(harness, deadline);
            Assert.True(epicState.GetProperty("disabled").GetBoolean(), $"an epic's box is enabled: {epicState}");
            Assert.Contains("is an epic", epicState.GetProperty("title").GetString());

            // 2. A trunk fails: the task's box is enabled and unticked.
            await SeedFailingTrunkAsync(harness.Services, projectId);
            await harness.GoToAsync(deadline, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, Box);
            var failing = await ReadAsync(harness, deadline);
            output.WriteLine("failing, unticked: " + failing);
            Assert.False(failing.GetProperty("disabled").GetBoolean(), $"the box is disabled while a trunk fails: {failing}");
            Assert.False(failing.GetProperty("checked").GetBoolean());
            await harness.ScreenshotAsync(deadline, $"{name}-2-failing");

            // 2b. A work ticket with a child cannot carry the fix, even while a trunk fails.
            await harness.GoToAsync(deadline, $"/issues/{work}");
            await harness.WaitForVisibleAsync(deadline, Box);
            var parentWork = await ReadAsync(harness, deadline);
            output.WriteLine("work ticket with a child: " + parentWork);
            Assert.True(parentWork.GetProperty("disabled").GetBoolean(), $"a work ticket with a child has its box enabled: {parentWork}");
            Assert.Equal($"{work} has children, and no session writes code on it", parentWork.GetProperty("title").GetString());
            Assert.False(parentWork.GetProperty("overflows").GetBoolean(), $"the status bar overflows: {parentWork}");
            await harness.ScreenshotAsync(deadline, $"{name}-2b-work-with-child");
            await harness.GoToAsync(deadline, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, Box);

            // 3. Ticked, with no reload: a marker set on the page's window survives.
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__stays = true; return true; }");
            await harness.ClickAsync(deadline, Box);
            await harness.WaitForFunctionAsync(deadline, "waiting for the box to tick", "() => document.querySelector('.hatch-status-bar .hatch-trunkfix-box')?.checked === true");
            await harness.WaitForVisibleAsync(deadline, ".hatch-status-bar .hatch-trunkfix-said");
            var ticked = await ReadAsync(harness, deadline);
            output.WriteLine("ticked: " + ticked);
            Assert.Equal("main: CI", ticked.GetProperty("said").GetString());
            Assert.False(ticked.GetProperty("overflows").GetBoolean(), $"the status bar overflows ticked: {ticked}");
            Assert.True(await harness.EvaluateAsync<bool>(deadline, "reading the marker", "() => window.__stays === true"), "the page reloaded");
            await harness.ScreenshotAsync(deadline, $"{name}-3-ticked");

            // 4. The attention row links to the issue.
            await harness.GoToAsync(deadline, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, Box);
            await harness.ClickAsync(deadline, E2eHarness.AttentionSelector);
            await harness.WaitForVisibleAsync(deadline, $".hatch-attention-row-actions a[href=\"/issues/{task}\"]");
            await harness.ScreenshotAsync(deadline, $"{name}-4-attention-linked");

            // 5. Unticked again: the box is clear and the row offers File a bug.
            await harness.GoToAsync(deadline, $"/issues/{task}");
            await harness.WaitForFunctionAsync(deadline, "waiting for the box", "() => document.querySelector('.hatch-status-bar .hatch-trunkfix-box')?.checked === true");
            await harness.ClickAsync(deadline, Box);
            await harness.WaitForFunctionAsync(deadline, "waiting for the box to clear", "() => document.querySelector('.hatch-status-bar .hatch-trunkfix-box')?.checked === false");
            var cleared = await ReadAsync(harness, deadline);
            Assert.Equal("", cleared.GetProperty("said").GetString());
            await harness.GoToAsync(deadline, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, Box);
            await harness.ClickAsync(deadline, E2eHarness.AttentionSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-row-actions button:text-is(\"File a bug\")");
            await harness.ScreenshotAsync(deadline, $"{name}-5-attention-unlinked");

            // 6. A caller who is a key sees words and no input.
            using (var http = new HttpClient { BaseAddress = new Uri(baseUrl) })
            {
                using var response = await http.PutAsJsonAsync($"/api/issues/{task}/trunk-fix", new TrunkFixRequest(true), Web);
                Assert.True(response.IsSuccessStatusCode, $"PUT trunk-fix answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            }

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{task}", AsAKeyAsync);
            await harness.WaitForVisibleAsync(deadline, ".hatch-status-bar .hatch-trunkfix-said");
            var words = await ReadAsync(harness, deadline);
            output.WriteLine("as a key: " + words);
            Assert.False(words.GetProperty("present").GetBoolean(), $"a key is offered the box: {words}");
            Assert.Equal("Fixes the trunk - main: CI", words.GetProperty("said").GetString());
            Assert.False(words.GetProperty("overflows").GetBoolean(), $"the status bar overflows for a key: {words}");
            await harness.ScreenshotAsync(deadline, $"{name}-6-key");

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

    private static Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading the checkbox", ReadScript);

    /// <summary>Answers the assignee directory with the caller read as a key, so the page draws what a key sees.</summary>
    private static Task AsAKeyAsync(Microsoft.Playwright.IBrowserContext context) =>
        context.RouteAsync("**/api/assignees", async route =>
        {
            var real = await route.FetchAsync();
            var body = JsonNode.Parse(await real.TextAsync())!;
            body["me"]!["kind"] = "key";
            await route.FulfillAsync(new() { Response = real, Body = body.ToJsonString(), ContentType = "application/json" });
        });

    /// <summary>A column so the issues land somewhere, a project, and an epic and a task in it. Returns the project's id and the keys.</summary>
    private static async Task<(int ProjectId, string Epic, string Task, string Work)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.Statuses.Add(new EfHatchStatus { Name = "todo", SortOrder = 10, Color = "#e8eaed" });
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("TFX", "E2E"));
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "epic", "Epic", null, null, null, null));
        var task = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Task", null, null, null, null));
        var work = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "work", "Work", null, null, null, null));
        await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Work child", null, work.Key, null, null));
        return (project.Id, epic.Key, task.Key, work.Key);
    }

    /// <summary>Binds a repository to the project and records its trunk as failing the one check, <c>CI</c>.</summary>
    private static async Task SeedFailingTrunkAsync(IServiceProvider services, int projectId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.ProjectRepositories.Add(new EfHatchProjectRepository
        {
            ProjectId = projectId, Remote = $"https://{Canonical}", Canonical = Canonical, SortOrder = 0, CreatedAt = now,
        });
        db.TrunkBuilds.Add(new EfHatchTrunkBuild
        {
            Remote = Canonical,
            Canonical = Canonical,
            Trunk = "main",
            Sha = new string('2', 40),
            ShaSince = now,
            Verdict = BuildVerdicts.Failed,
            Failing = EfHatchBuildCheck.WriteFailing([new FailingCheckDto("CI")]),
            OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(["CI"]),
            FailingSince = now,
            CheckedAt = now,
            Runner = "box:/work/repo",
            CheckedBy = "runner",
        });
        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
