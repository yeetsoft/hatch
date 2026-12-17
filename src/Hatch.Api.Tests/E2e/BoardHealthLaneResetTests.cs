using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3479: hovering an out-of-usage cell in the runner lanes names when the account was due back, in the viewer's
/// own clock - in the tile's cell title, in the tile's hover list for the bar, and in the dialog's cell title and
/// its sentence for the marked bar. A runner whose state record has an <c>exhausted</c> row with no reset still
/// reads "out of usage".
///
/// <para>The browser's clock is set to a zone with a half-hour offset, and the expected time is worked out here in
/// C#, from the reset's UTC instant, so the case does not ask the page what time it is.</para>
/// </summary>
public class BoardHealthLaneResetTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;
    private const string Zone = "Asia/Kolkata";
    private const string Dialog = "[role='dialog'] .hatch-health-dialog";
    private const string Runners = "[data-tile='runners']";
    private const string Kept = "board-health-runner";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AnOutOfUsageCell_NamesTheReset_InTheTile_TheHoverList_AndTheDialog()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardHealthLaneReset");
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

            // Out of usage from three hours ago to two hours ago, with the reset a clean quarter hour, so no
            // seconds are left to round.
            var now = DateTimeOffset.UtcNow;
            var reset = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero).AddHours(-2).AddMinutes(15);
            var expected = reset.ToOffset(TimeSpan.FromMinutes(330)).ToString("hh:mm tt", CultureInfo.GetCultureInfo("en-US"));
            await deadline.BoundAsync("writing the state records", async () =>
            {
                using var scope = harness.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
                foreach (var (runner, until) in new (string, DateTimeOffset?)[] { (Kept, reset), (other, null) })
                {
                    db.RunnerStates.Add(new EfHatchRunnerState { Runner = runner, At = now.AddHours(-6), State = RunnerStateRule.Running });
                    db.RunnerStates.Add(new EfHatchRunnerState { Runner = runner, At = now.AddHours(-3), State = RunnerStateRule.Exhausted, ExhaustedUntil = until });
                    db.RunnerStates.Add(new EfHatchRunnerState { Runner = runner, At = now.AddHours(-2), State = RunnerStateRule.Running });
                }

                await db.SaveChangesAsync();
            });

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true, timezoneId: Zone);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-health-strip");
            output.WriteLine($"expected clock: {expected} ({Zone}, reset {reset:u})");

            // The tile's own cell titles: the runner with a reset names it, the one without says only "out of usage".
            var keptTitles = await Titles(harness, deadline, $"{Runners} .hatch-health-lane-cell[title^='{Kept}: out of usage']");
            Assert.NotEmpty(keptTitles);
            Assert.All(keptTitles, t => Assert.Equal($"{Kept}: out of usage until {expected}", Normal(t)));
            var oldTitles = await Titles(harness, deadline, $"{Runners} .hatch-health-lane-cell[title='{other}: out of usage']");
            Assert.NotEmpty(oldTitles);
            Assert.Contains($"{other}: out of usage", oldTitles.Select(Normal));
            Assert.DoesNotContain(oldTitles, t => t.Contains(" until "));
            output.WriteLine($"tile titles: {Normal(keptTitles[0])} | {Normal(oldTitles[0])}");

            // Hovering that cell marks its bar, and the hover list says the same for each runner.
            var cell = page.Locator($"{Runners} .hatch-health-lane-cell[title^='{Kept}: out of usage']").First;
            await deadline.BoundAsync("hovering the out-of-usage cell", () => cell.HoverAsync());
            await harness.WaitForVisibleAsync(deadline, $"{Runners} .hatch-health-lane-hover");
            var list = Normal(Assert.Single(await Texts(harness, deadline, $"{Runners} .hatch-health-lane-hover")));
            output.WriteLine($"hover list: {list}");
            Assert.Contains($"{Kept} out of usage until {expected}", list);
            Assert.Matches($"{other} out of usage(?! until)", list);
            await harness.ScreenshotAsync(deadline, "board-health-lane-reset-tile");

            // The dialog: its cell titles, and its sentence for the marked bar.
            await deadline.BoundAsync("leaving the tile", () => page.Mouse.MoveAsync(5, 5));
            await harness.ClickAsync(deadline, $"{Runners} [data-part='spark']");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog}[data-dialog='runners']");
            var dialogTitles = await Titles(harness, deadline, $"{Dialog} .hatch-health-lane-cell[title^='{Kept}: out of usage']");
            Assert.NotEmpty(dialogTitles);
            Assert.All(dialogTitles, t => Assert.Equal($"{Kept}: out of usage until {expected}", Normal(t)));

            var dialogCell = page.Locator($"{Dialog} .hatch-health-lane-cell[title^='{Kept}: out of usage']").First;
            await deadline.BoundAsync("hovering the dialog's out-of-usage cell", () => dialogCell.HoverAsync());
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the marked sentence",
                "() => document.querySelector(\"[role='dialog'] [data-part='words']\").textContent.includes('until')");
            var sentence = Normal(Assert.Single(await Texts(harness, deadline, $"{Dialog} [data-part='words']")));
            output.WriteLine($"dialog sentence: {sentence}");
            Assert.Contains($"{Kept} out of usage until {expected}", sentence);
            await harness.ScreenshotAsync(deadline, "board-health-lane-reset-dialog");

            harness.AssertNoPageErrors();
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>A time the browser writes with a narrow no-break space before AM or PM reads as an ordinary space.</summary>
    private static string Normal(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private static async Task<string[]> Titles(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateAsync<string[]>(
            deadline, $"reading the titles of {selector}",
            "(selector) => [...document.querySelectorAll(selector)].map((e) => e.getAttribute('title'))", selector);

    private static async Task<string[]> Texts(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateAsync<string[]>(
            deadline, $"reading {selector}",
            "(selector) => [...document.querySelectorAll(selector)].map((e) => e.textContent.trim())", selector);
}
