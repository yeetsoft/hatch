using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4274's acceptance, driven: the harness's board wait, <see cref="E2eHarness.WaitForFirstColumnAsync"/>,
/// does not return while the board's health strip is still to come. The strip is drawn above the columns
/// when its own read answers, after the cards are already on the page, and it moves every card down. A case
/// that read where something was in between measured a board about to move: five cases did, one at a time
/// (<c>BoardDreamCloudTests</c>, <c>BoardTouchDragTests</c>, <c>BoardOneLinePhoneTests</c>,
/// <c>BoardMoveConfirmsTests</c>, then <c>EmergencyMotionTests</c>, which turned the trunk red).
///
/// <para>The health read is held back by the case, so the board stands with its cards drawn and no strip for
/// as long as the case likes. The wait is started and must still be out half a second after the card shows,
/// with the page's root saying the strip is pending. Then the read is let go, and the moment the wait
/// returns the strip must already be on the page. Run at the desktop viewport, where the strip is the row
/// of tiles, and at the <c>iPhone 14 Pro</c> descriptor in Chromium, where it is one row of numbers. A
/// screenshot of each state is left in the case's artifact directory.</para>
/// </summary>
public class BoardWaitTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 60;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Card = ".hatch-card";

    /// <summary>The board with its strip landed, or hidden: what a picture of the board waits for (<c>docs/browser-testing.md</c>).</summary>
    private const string Landed = ".hatch-board-page:not([data-strip])";

    /// <summary>The element's top edge in the page, in CSS pixels.</summary>
    private const string Top = "(el) => el.getBoundingClientRect().top + window.scrollY";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBoardWait_HoldsUntilTheHealthStripLands_AtTheDesktopProfile() =>
        RunAsync("BoardWaitDesktop", null, ".hatch-health-strip");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBoardWait_HoldsUntilTheHealthStripLands_AtThePhoneProfile() =>
        RunAsync("BoardWaitPhone", DeviceProfile.IPhone14ProChromium, ".hatch-health-row");

    private async Task RunAsync(string name, DeviceProfile? profile, string strip)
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
            // One issue, so the strip has something to draw: a board with none has no strip.
            await deadline.BoundAsync("filing the card", () => SeedAsync(baseUrl));

            // Every health read is held at the request until the gate opens, so the strip cannot land before then.
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            await harness.OpenAsync(deadline, baseUrl, "/", context =>
                context.RouteAsync("**/api/board/health**", async route =>
                {
                    asked.TrySetResult();
                    await gate.Task;
                    await route.ContinueAsync();
                }));
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;

            // The wait under test, started and not awaited. Its fault is looked at here, so a case that fails
            // before it awaits the wait does not leave one nobody observed.
            var wait = harness.WaitForFirstColumnAsync(deadline);
            _ = wait.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

            await deadline.BoundAsync("waiting for the health read to start", () => asked.Task);
            await deadline.BoundAsync("waiting for the card", () => page.Locator(Card).First.WaitForAsync(new() { State = WaitForSelectorState.Visible }));

            // Pause: a wait that does not hold for the strip returns as soon as the column shows, and has done so by the end of this.
            await Task.Delay(500);
            Assert.False(wait.IsCompletedSuccessfully, "the board wait returned while the health strip's read was still held: a case could now measure a board that is about to move");
            await deadline.BoundAsync("reading the page's mark", () => Assertions.Expect(page.Locator(E2eHarness.StripPending)).ToHaveCountAsync(1));
            await deadline.BoundAsync("checking there is no strip yet", () => Assertions.Expect(page.Locator(strip)).ToHaveCountAsync(0));
            var before = await harness.EvaluateOnAsync<double>(deadline, "reading where the card is", Card, Top);
            await harness.ScreenshotAsync(deadline, "1-read-held");

            gate.SetResult();
            await wait;

            // Read once: the strip has to be there the moment the wait returns, and a wait for it here would pass a harness that returned early.
            Assert.Equal(1, await page.Locator(strip).CountAsync());
            // Read once: the same moment. The page is still the board, and its root carries no mark at all.
            Assert.Equal(1, await page.Locator(Landed).CountAsync());
            var after = await harness.EvaluateOnAsync<double>(deadline, "reading where the card is", Card, Top);
            await harness.ScreenshotAsync(deadline, "2-strip-landed");
            output.WriteLine($"the first card's top: {before} px while the read was held, {after} px once the strip had landed ({after - before} px lower)");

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

    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card the strip moves", null, null, null, null));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
