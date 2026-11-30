using System.Text;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2895's acceptance, rendered: Download PDF in Report mode's toolbar, and the same link in the
/// Share menu, fetches <c>GET /api/ambitions/report.pdf</c> and saves the file under the name the server
/// gives - <c>&lt;project&gt; progress &lt;yyyy-MM-dd&gt;.pdf</c> - and a refusal is said in the server's
/// own sentence beside the toolbar, after which the presses return. The toolbar's press is pressed at the
/// desktop profile, the menu's at the <c>iPhone 14 Pro</c> profile; the two download cases need a Chromium
/// for the server to print with, the refusal case needs none.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionReportDownloadTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>
    /// One project, a period that ended, and an explicit midday last day, so the file's name does not
    /// depend on the day the case runs.
    /// </summary>
    private const string Address = "/ambitions?scope=ALP&view=report&from=2026-11-17T00:00:00Z&to=2026-11-30T12:00:00Z";

    private const string ExpectedName = "Alpha progress 2026-11-30.pdf";

    private const string AnyPress = "a.hatch-ambition-report-pdf";
    private const string ToolbarPress = "a.hatch-ambition-report-pdf--toolbar";
    private const string MenuPress = ".hatch-menu__panel a.hatch-ambition-report-pdf";
    private const string ShareTrigger = ".hatch-ambition-report-share .hatch-menu__trigger";
    private const string Refusal = ".hatch-ambition-report-download__refusal";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheToolbarPress_DownloadsTheFile_AtTheDesktopProfile() =>
        DownloadAsync("AmbitionReportDownloadDesktop", null, menu: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSharePress_DownloadsTheFile_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return DownloadAsync("AmbitionReportDownloadPhone", DeviceProfile.IPhone14Pro, menu: true);
    }

    private async Task DownloadAsync(string name, DeviceProfile? profile, bool menu)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await AmbitionReportPdfRouteTests.RequireChromiumAsync();

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the report's seed",
                () => AmbitionPrintViewTests.SeedPrintedReportAsync(baseUrl, harness.Services, "client"));

            await harness.OpenAsync(deadline, baseUrl, Address);
            await harness.WaitForVisibleAsync(deadline, ToolbarPress);

            // Two presses, one link: the same address, carrying the scope, the period and the words.
            var (toolbar, share) = await HrefsAsync(harness, deadline);
            Assert.Equal(toolbar, share);
            Assert.StartsWith("/api/ambitions/report.pdf?", toolbar);
            Assert.Contains("projectId=", toolbar);
            Assert.Contains("written=client", toolbar);
            output.WriteLine($"address: {toolbar}");

            if (menu)
            {
                await harness.ClickAsync(deadline, ShareTrigger);
                await harness.WaitForVisibleAsync(deadline, MenuPress);
            }
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "report-before-download"));

            var press = menu ? MenuPress : ToolbarPress;
            var download = await deadline.BoundAsync(
                "downloading the PDF",
                () => harness.Page!.RunAndWaitForDownloadAsync(() => harness.ClickAsync(deadline, press)));

            Assert.Equal(ExpectedName, download.SuggestedFilename);

            var path = await download.PathAsync();
            Assert.NotNull(path);
            var head = new byte[5];
            await using (var file = File.OpenRead(path!)) await file.ReadExactlyAsync(head);
            Assert.Equal("%PDF-", Encoding.Latin1.GetString(head));

            output.WriteLine($"downloaded: {download.SuggestedFilename} ({new FileInfo(path!).Length} bytes) by the {(menu ? "Share menu" : "toolbar")} press at the {(profile is null ? "desktop" : profile.Device)} profile");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "report-after-download"));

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
    /// A route that cannot print: it answers <c>503</c> with the printer's sentence, held until the case lets it go, so
    /// what the presses read while the file is on its way is seen as well as what they return to. Needs no Chromium.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ARefusal_IsSaidBesideTheToolbar_AndThePressesReturn()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AmbitionReportDownloadRefused");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the report's seed",
                () => AmbitionPrintViewTests.SeedPrintedReportAsync(baseUrl, harness.Services, "client"));

            var held = new TaskCompletionSource();
            var asked = new TaskCompletionSource();
            var requests = 0;
            await harness.OpenAsync(deadline, baseUrl, Address, context => context.RouteAsync(
                url => new Uri(url).AbsolutePath == "/api/ambitions/report.pdf",
                async route =>
                {
                    Interlocked.Increment(ref requests);
                    asked.TrySetResult();
                    await held.Task;
                    await route.FulfillAsync(new()
                    {
                        Status = 503,
                        ContentType = "text/plain; charset=utf-8",
                        Body = ReportPrinter.NoBrowserSentence,
                    });
                }));
            await harness.WaitForVisibleAsync(deadline, ToolbarPress);

            var downloads = 0;
            harness.Page!.Download += (_, _) => Interlocked.Increment(ref downloads);

            await harness.ClickAsync(deadline, ToolbarPress);
            await deadline.BoundAsync("waiting for the request", () => asked.Task);

            // While it fetches: both presses read Preparing… and are disabled.
            await harness.WaitForFunctionAsync(deadline, "waiting for Preparing…", PreparingScript);
            Assert.Equal(2, await harness.Page!.Locator(AnyPress).CountAsync());
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "report-preparing"));

            held.SetResult();

            // The sentence beside the toolbar, whole; the presses return.
            await harness.WaitForVisibleAsync(deadline, Refusal);
            Assert.Equal(ReportPrinter.NoBrowserSentence, (await harness.Page!.Locator(Refusal).InnerTextAsync()).Trim());
            await harness.WaitForFunctionAsync(deadline, "waiting for the presses to return", ReturnedScript);
            Assert.Equal(1, requests);
            Assert.Equal(0, downloads);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "report-refused"));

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

    private const string PreparingScript = """
        () => {
          const presses = [...document.querySelectorAll('a.hatch-ambition-report-pdf')];
          return presses.length === 2
            && presses.every((a) => a.textContent === 'Preparing…' && a.getAttribute('aria-disabled') === 'true');
        }
        """;

    private const string ReturnedScript = """
        () => {
          const presses = [...document.querySelectorAll('a.hatch-ambition-report-pdf')];
          return presses.length === 2
            && presses.every((a) => a.textContent === 'Download PDF' && !a.hasAttribute('aria-disabled'));
        }
        """;

    private static async Task<(string Toolbar, string Share)> HrefsAsync(E2eHarness harness, Deadline deadline)
    {
        var toolbar = await deadline.BoundAsync("reading the toolbar's address", () => harness.Page!.Locator(ToolbarPress).GetAttributeAsync("href"));
        var share = await deadline.BoundAsync(
            "reading the menu's address",
            () => harness.Page!.Locator("a.hatch-ambition-report-pdf:not(.hatch-ambition-report-pdf--toolbar)").GetAttributeAsync("href"));

        return (toolbar!, share!);
    }
}
