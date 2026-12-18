using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3450: hovering an idle cell in the runner lanes says why the runner had nothing to do - held by a WIP limit,
/// or nothing clear for it - in the tile's cell title and in its hover list for the bar. A bar from before the
/// reason was kept still reads plain "idle".
/// </summary>
public class BoardHealthIdleReasonTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;
    private const string Runners = "[data-tile='runners']";
    private const string Kept = "board-health-runner";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AnIdleCell_SaysWhyTheRunnerWasIdle_InTheTileAndTheHoverList()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardHealthIdleReason");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the issues", () => BoardHealthStripTests.SeedAsync(baseUrl));
            var minted = await deadline.BoundAsync("minting the second runner", () => BoardHealthStripTests.SeedRunnersAsync(baseUrl, 1));
            var other = Assert.Single(minted);

            // Both runners up for six hours; the kept runner was held by a WIP limit from three hours ago, the other
            // had nothing clear from then. Before that, no reason was kept.
            var now = DateTimeOffset.UtcNow;
            await deadline.BoundAsync("writing the state and idle records", async () =>
            {
                using var scope = harness.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
                foreach (var (runner, why) in new[] { (Kept, RunnerLanes.IdleWip), (other, RunnerLanes.IdleNothingClear) })
                {
                    db.RunnerStates.Add(new EfHatchRunnerState { Runner = runner, At = now.AddHours(-6), State = RunnerStateRule.Running });
                    db.RunnerIdleReasons.Add(new EfHatchRunnerIdleReason { Runner = runner, At = now.AddHours(-3), Why = why });
                }

                await db.SaveChangesAsync();
            });

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-health-strip");

            var wip = await Titles(harness, deadline, $"{Runners} .hatch-health-lane-cell[title='{Kept}: idle - held by a WIP limit']");
            Assert.NotEmpty(wip);
            var clear = await Titles(harness, deadline, $"{Runners} .hatch-health-lane-cell[title='{other}: idle - nothing clear for it']");
            Assert.NotEmpty(clear);
            var plain = await Titles(harness, deadline, $"{Runners} .hatch-health-lane-cell[title='{Kept}: idle']");
            Assert.NotEmpty(plain);
            output.WriteLine($"cells: {wip.Length} wip, {clear.Length} nothing clear, {plain.Length} plain idle for {Kept}");

            // Hovering a reasoned cell marks its bar, and the hover list says the same for each runner.
            var cell = page.Locator($"{Runners} .hatch-health-lane-cell[title='{Kept}: idle - held by a WIP limit']").Last;
            await deadline.BoundAsync("hovering the reasoned idle cell", () => cell.HoverAsync());
            await harness.WaitForVisibleAsync(deadline, $"{Runners} .hatch-health-lane-hover");
            var list = Assert.Single(await Texts(harness, deadline, $"{Runners} .hatch-health-lane-hover"));
            output.WriteLine($"hover list: {list}");
            Assert.Contains($"{Kept} idle - held by a WIP limit", list);
            Assert.Contains($"{other} idle - nothing clear for it", list);
            await harness.ScreenshotAsync(deadline, "board-health-idle-reason-tile");

            harness.AssertNoPageErrors();
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    private static async Task<string[]> Titles(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateAsync<string[]>(
            deadline, $"reading the titles of {selector}",
            "(selector) => [...document.querySelectorAll(selector)].map((e) => e.getAttribute('title'))", selector);

    private static async Task<string[]> Texts(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateAsync<string[]>(
            deadline, $"reading {selector}",
            "(selector) => [...document.querySelectorAll(selector)].map((e) => e.textContent.trim())", selector);
}
