using Microsoft.Playwright;
using Hatch.Api.Tests.Hatch;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3801's acceptance, rendered: a person opening the board downloads the board's code and not every page's, and
/// a page whose chunk is gone (a deploy replaced it under an open tab) reloads once and draws, or, when it is gone
/// every time, shows one line inside the page with the top bar still drawn.
/// </summary>
public class BoardLoadsItsOwnCodeTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string SettingsChunk = "**/assets/SettingsPage-*.js";
    private const string ReloadedAt = "() => sessionStorage.getItem('hatch.deploy-reload-at')";
    private const string SettingsHeading = "h1:text-is(\"Settings\")";
    private const string NotLoaded = ".hatch-crash-note[role=\"alert\"]";

    /// <summary>
    /// Every page that is a chunk of its own (src/lazyPages.ts), named as its module is: the build names a chunk
    /// <c>Module-hash.js</c>. The board and the issue page are not here, they are in the main script.
    /// </summary>
    private static readonly string[] PageChunks =
    [
        "DesignPage", "AmbitionsPage", "AssistantPage", "AmbitionsPrintPage", "FlowPrintPage", "ReadinessPage", "BallotPage",
        "PlanPage", "DreamsPage", "ReportsPage", "SearchPage", "TimelinePage", "CumulativeFlowPage",
        "ActivityReportPage", "ChangelogReportPage", "ConsumptionReportPage", "DecisionsOwedReportPage", "ReworkReportPage",
        "WipReportPage", "TimeSplitReportPage", "LeaderboardPage", "ProjectsPage", "StatusesPage", "PlaybooksPage",
        "RunnersLayout", "RunnerDetail", "HistoryPage", "ImportPage", "DocsPage", "RunnerPage", "GoosePage", "UsersPage",
        "ChatPage", "SettingsPage",
    ];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBoard_FetchesNoOtherPagesChunk()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardLoadsItsOwnCode");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var scripts = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/", context =>
            {
                context.Request += (_, request) =>
                {
                    if (request.ResourceType == "script") lock (scripts) scripts.Add(Path.GetFileName(new Uri(request.Url).AbsolutePath));
                };
                return Task.CompletedTask;
            });

            await harness.WaitForFirstColumnAsync(deadline);
            await deadline.BoundAsync("waiting for the network to settle", () => harness.Page!.WaitForLoadStateAsync(Microsoft.Playwright.LoadState.NetworkIdle));
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "board-own-code"));

            // The case must not pass on an empty list, or on a build that has no page chunks to fetch: each page
            // named above has its chunk in the build.
            var assets = Path.Combine(Path.GetDirectoryName(E2eHarness.BundleIndex())!, "assets");
            foreach (var page in PageChunks)
                Assert.True(Directory.GetFiles(assets, $"{page}-*.js").Length == 1, $"the build has no single {page}-*.js chunk; update PageChunks");

            string[] fetched;
            lock (scripts) fetched = [.. scripts];
            output.WriteLine("scripts fetched: " + string.Join(", ", fetched));
            Assert.Contains(fetched, name => name.StartsWith("index-"));
            Assert.Empty(fetched.Where(name => PageChunks.Any(page => name.StartsWith(page + "-"))));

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APageChunkThatIsGone_ReloadsThePageOnce_AndThePageDraws()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardLoadsItsOwnCodeReload");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var chunkRequests = 0;
            var loads = 0;
            await harness.OpenAsync(deadline, baseUrl, "/settings", context => CountingLoads(context, () => Interlocked.Increment(ref loads)).RouteAsync(SettingsChunk, async route =>
            {
                // The first ask is the old tab's, for a file the new copy does not have. Later ones meet the real host.
                if (Interlocked.Increment(ref chunkRequests) == 1)
                    await route.FulfillAsync(new() { Status = 404, ContentType = "text/plain", Body = "gone" });
                else
                    await route.ContinueAsync();
            }));

            await harness.WaitForFunctionAsync(deadline, "waiting for the one reload", $"() => ({ReloadedAt})() !== null");
            await harness.WaitForVisibleAsync(deadline, SettingsHeading);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "page-chunk-reloaded"));

            Assert.Equal(2, loads);
            Assert.Equal(2, chunkRequests);
            Assert.False(await harness.IsVisibleAsync(deadline, ".hatch-newer-hatch-notice"));
            Assert.False(await harness.IsVisibleAsync(deadline, NotLoaded));
            output.WriteLine($"page loads: {loads}; chunk asked for {chunkRequests} times; desktop profile");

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APageChunkThatIsAlwaysGone_ShowsALineInThePage_AndTheTopBarStays()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardLoadsItsOwnCodeGone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var chunkRequests = 0;
            var loads = 0;
            await harness.OpenAsync(deadline, baseUrl, "/settings", context => CountingLoads(context, () => Interlocked.Increment(ref loads)).RouteAsync(SettingsChunk, route =>
            {
                Interlocked.Increment(ref chunkRequests);
                return route.FulfillAsync(new() { Status = 404, ContentType = "text/plain", Body = "gone" });
            }));

            // One reload, then the second failure: the line, inside the page.
            await harness.WaitForVisibleAsync(deadline, NotLoaded);
            await harness.WaitForTopBarAsync(deadline);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "page-chunk-gone"));

            Assert.NotNull(await harness.EvaluateAsync<string?>(deadline, "reading the reload mark", ReloadedAt));
            Assert.Equal(2, loads);
            Assert.Equal(2, chunkRequests);
            Assert.True(await harness.IsVisibleAsync(deadline, E2eHarness.TopBar));
            Assert.False(await harness.IsVisibleAsync(deadline, SettingsHeading));
            var line = (await harness.Page!.Locator(NotLoaded).InnerTextAsync()).Trim();
            Assert.Contains("did not load", line);
            output.WriteLine($"page loads: {loads}; chunk asked for {chunkRequests} times; line: {line}; desktop profile");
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
    /// Calls <paramref name="count"/> for each load of the page itself, the first included. A request is
    /// counted as it is made; the event for a finished navigation can arrive after the case has gone on, and then
    /// the first load was counted as a reload.
    /// </summary>
    private static IBrowserContext CountingLoads(IBrowserContext context, Action count)
    {
        context.Request += (_, request) =>
        {
            if (request.IsNavigationRequest) count();
        };
        return context;
    }
}
