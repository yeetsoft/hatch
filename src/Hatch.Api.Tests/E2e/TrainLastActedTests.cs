using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2949's acceptance, rendered: the train panel in the work queue and a
/// runner's detail on the Runners page say who is elected to drive a project
/// and which runner last acted on its train, side by side. One host, two
/// readings of it: another runner last acted (both names, one sentence), then
/// the elected driver did (named once, no difference). The project, runners,
/// sessions and the train's row are made through the real routes, and the
/// stored act is written to the project row the way <c>TrainActs</c> does.
/// Desktop Chromium only.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class TrainLastActedTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Remote = "https://example.com/o/r";

    private const string Driver = "elected-loop";

    private const string Other = "other-loop";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheQueueAndTheRunnersPage_NameTheElectedDriverAndTheRunnerThatLastActed_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("TrainLastActed");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var ticket = await deadline.BoundAsync("seeding a train, two runners and an act", () => SeedAsync(baseUrl, harness.Services));

            // Another runner last acted: both names, in one sentence, on every surface.
            await deadline.BoundAsync("recording the other runner's act", () => RecordActAsync(harness.Services, Other, ticket.Id));

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await OpenQueueAsync(harness, deadline);

            var driverLine = ".hatch-queue-train-driver";
            await harness.WaitForVisibleAsync(
                deadline,
                $"{driverLine}:has-text(\"elected driver {Driver}, but {Other} last acted on it, having merged {ticket.Key}\")");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "train-differs-queue-desktop")}");

            await harness.GoToAsync(deadline, $"/runners/{Other}");
            await OpenMachineAsync(harness, deadline);
            await harness.WaitForVisibleAsync(
                deadline, $"details:has-text(\"Last acted on E2E, having merged {ticket.Key}\"):has-text(\"though {Driver} is elected to drive it\")");
            output.WriteLine($"saved {await ShotAsync(harness, deadline, "train-differs-runner-desktop")}");

            // The elected driver has not acted: its own detail says nothing new.
            await harness.GoToAsync(deadline, $"/runners/{Driver}");
            await OpenMachineAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, "details:has-text(\"Drives driving E2E\")");
            Assert.False(await harness.IsVisibleAsync(deadline, "details:has-text(\"Last acted on\")"));

            // The elected driver acted last: named once, and nothing says they differ.
            await deadline.BoundAsync("recording the elected driver's act", () => RecordActAsync(harness.Services, Driver, ticket.Id));

            await harness.GoToAsync(deadline, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            await OpenQueueAsync(harness, deadline);
            await harness.WaitForVisibleAsync(
                deadline, $"{driverLine}:has-text(\"driven by {Driver}, which last merged {ticket.Key}\")");
            Assert.False(await harness.IsVisibleAsync(deadline, $"{driverLine}:has-text(\"last acted on it\")"));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "train-same-queue-desktop")}");

            await harness.GoToAsync(deadline, $"/runners/{Driver}");
            await OpenMachineAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, $"details:has-text(\"Last acted on E2E, having merged {ticket.Key}\")");
            Assert.False(await harness.IsVisibleAsync(deadline, "details:has-text(\"though\")"));
            output.WriteLine($"saved {await ShotAsync(harness, deadline, "train-same-runner-desktop")}");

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

    /// <summary>The Machine panel opens below the fold of the page's own scroll, so the new line is scrolled to before the shot.</summary>
    private static async Task<string> ShotAsync(E2eHarness harness, Deadline deadline, string label)
    {
        await harness.EvaluateOnAsync<bool>(
            deadline, "scrolling to the last-acted line", "text=Last acted on", "el => { el.scrollIntoView({ block: 'end' }); return true; }");
        return await harness.ScreenshotAsync(deadline, label);
    }

    private static async Task OpenQueueAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.ClickAsync(deadline, ".hatch-queue-control");
        await harness.WaitForVisibleAsync(deadline, "[role=\"dialog\"]:has-text(\"The work queue\")");
    }

    /// <summary>The runner's session's Machine panel is a closed details; its lines are read once it is open.</summary>
    private static async Task OpenMachineAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.WaitForVisibleAsync(deadline, "details > summary:text-is(\"Machine\")");
        await harness.ClickAsync(deadline, "details > summary:text-is(\"Machine\")");
    }

    /// <summary>
    /// A project with one bound repository, a row standing in a merges column
    /// with a clean merge check and a passing build, an elected driver (a
    /// standing loop that serves the repository) and another runner (a loop
    /// that serves nothing, so it cannot be elected).
    /// </summary>
    private static async Task<(long Id, string Key)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        using (var bound = await http.PutAsJsonAsync(
            $"/api/projects/{project.Id}/repositories", new[] { new ProjectRepositoryWriteRequest(Remote, null) }, Web))
            Assert.True(bound.IsSuccessStatusCode, $"binding the repository answered {(int)bound.StatusCode}: {await bound.Content.ReadAsStringAsync()}");

        var issue = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Ready to merge", null, null, null, null));

        foreach (var (name, remotes) in new[] { (Driver, new[] { Remote }), (Other, Array.Empty<string>()) })
        {
            var minted = await PostAsync<CreateRunnerRequest, RunnerMintedDto>(http, "/api/runners", new(name));
            using var asRunner = new HttpClient { BaseAddress = new Uri(baseUrl) };
            asRunner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", minted.Secret);
            await PostAsync<RunnerHeartbeatRequest, RunnerInstructionDto>(
                asRunner, "/api/runners/sessions",
                new(Kind: "loop", Where: $"here:/checkouts/{name}", Remotes: remotes, Standing: true, Forge: RunnerForge.Works));
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var merges = await db.Statuses.OrderByDescending(s => s.SortOrder).FirstAsync(s => !s.IsTerminal && !s.IsDeferred);
        merges.IsProtected = true;
        merges.MergesPullRequest = true;
        var row = await db.Issues.SingleAsync(i => i.ProjectId == project.Id);
        row.StatusId = merges.Id;

        var (canonical, _) = RemoteIdentity.Canonical(Remote);
        var now = DateTimeOffset.UtcNow;
        db.MergeChecks.Add(new EfHatchMergeCheck
        {
            IssueId = row.Id, Remote = Remote, Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
            Verdict = MergeVerdicts.Clean, Branch = "e2e-1-ready", BranchSha = new string('b', 40), HoldsTrunk = true,
            CheckedAt = now, Runner = "host:/checkout", CheckedBy = "runner",
        });
        db.BuildChecks.Add(new EfHatchBuildCheck
        {
            IssueId = row.Id, Remote = Remote, Canonical = canonical!, Branch = "e2e-1-ready", Sha = new string('b', 40), ShaSince = now,
            Verdict = BuildVerdicts.Passed, Failing = EfHatchBuildCheck.WriteFailing([]), CheckedAt = now, Runner = "host:/checkout", CheckedBy = "runner",
        });
        await db.SaveChangesAsync();

        return (row.Id, issue.Key);
    }

    /// <summary>The project's stored last act, three minutes old, as <c>TrainActs.RecordAsync</c> leaves it.</summary>
    private static async Task RecordActAsync(IServiceProvider services, string runner, long issueId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var project = await db.Projects.SingleAsync(p => p.Key == "E2E");
        project.TrainActBy = runner;
        project.TrainActKind = TrainActKinds.Merged;
        project.TrainActIssueId = issueId;
        project.TrainActAt = DateTimeOffset.UtcNow.AddMinutes(-3);
        project.TrainActElected = runner == Driver;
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
