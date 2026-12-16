using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3324, drawn: the card of the issue a failing trunk names goes first among
/// its own priority in its column, below an expedited one. Four bugs are filed
/// in one column, in rank order - two normal ones, the third normal one fixing
/// the trunk, and an expedited one last by rank - and the board is read in
/// headless Chromium, once while the trunk fails and once after it passes.
/// A screenshot of each is left in the case's artifact directory.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class BoardTrunkFixFirstTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string First = "First by rank";
    private const string Second = "Second by rank";
    private const string Fix = "Fixes the trunk";
    private const string Hurried = "Expedited, last by rank";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBoard_PutsTheTrunkFixFirstAmongItsPriority_AndRankAgainOnceTheTrunkPasses()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardTrunkFixFirst");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var fixId = await deadline.BoundAsync("filing the cards", () => SeedAsync(baseUrl, harness.Services));

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await deadline.BoundAsync("waiting for the cards", () =>
                page.Locator(".hatch-card", new() { HasText = Hurried }).First.WaitForAsync(new() { State = Microsoft.Playwright.WaitForSelectorState.Visible }));

            var during = await TitlesAsync(harness, deadline);
            output.WriteLine("failing trunk: " + string.Join(" | ", during));
            await harness.ScreenshotAsync(deadline, "failing-trunk");
            Assert.Equal([Hurried, Fix, First, Second], during);

            await ClearTheMarkAsync(harness.Services);
            await harness.GoToAsync(deadline, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            await deadline.BoundAsync("waiting for the cards", () =>
                page.Locator(".hatch-card", new() { HasText = Hurried }).First.WaitForAsync(new() { State = Microsoft.Playwright.WaitForSelectorState.Visible }));

            var after = await TitlesAsync(harness, deadline);
            output.WriteLine("passing trunk: " + string.Join(" | ", after));
            await harness.ScreenshotAsync(deadline, "passing-trunk");
            Assert.Equal([Hurried, First, Second, Fix], after);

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

    private static Task<string[]> TitlesAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string[]>(deadline, "reading the cards in the first column", """
            () => [...document.querySelectorAll('.hatch-column')[0].querySelectorAll('.hatch-card:not(.hatch-card-preview) .hatch-card-title')]
                .map((t) => t.textContent ?? '')
            """);

    private static async Task<long> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        async Task FileAsync(string title, string? priority) =>
            await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "bug", title, null, null, null, null, Priority: priority));

        // Filed in rank order: each lands at the bottom of the column.
        await FileAsync(First, null);
        await FileAsync(Second, null);
        await FileAsync(Fix, null);
        await FileAsync(Hurried, "expedited");

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var fix = await db.Issues.SingleAsync(i => i.Title == Fix);
        var now = DateTimeOffset.UtcNow;
        db.TrunkBuilds.Add(new EfHatchTrunkBuild
        {
            Remote = "forge.example/owner/repo",
            Canonical = "forge.example/owner/repo",
            Trunk = "main",
            Sha = new string('2', 40),
            ShaSince = now,
            Verdict = BuildVerdicts.Failed,
            Failing = EfHatchBuildCheck.WriteFailing([new FailingCheckDto("CI")]),
            CheckedAt = now,
            Runner = "box:/work/repo",
            CheckedBy = "runner",
            FixIssueId = fix.Id,
        });
        await db.SaveChangesAsync();
        return fix.Id;
    }

    /// <summary>The trunk passes: the board clears the mark, as <c>TrunkBuildController</c> does on a passing verdict.</summary>
    private static async Task ClearTheMarkAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        (await db.TrunkBuilds.SingleAsync()).FixIssueId = null;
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
