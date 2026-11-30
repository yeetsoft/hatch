using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2893's acceptance, run against real Chromium: the service prints the
/// board's own print view from the bundle on disk, with the report put on the
/// window and nothing on the network. A seeded two-ambition report comes back as
/// a PDF of at least two sheets inside the bound and with no warning logged; a report with
/// no projects still prints; a request for <c>/api/anything</c> is refused with a
/// <c>404</c> and logged; and with no browser installed the answer is a sentence,
/// remembered for a minute. Each render that prints saves the PDF and a
/// screenshot of the page it was printed from.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class ReportPrinterTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Letter's width, 8.5in, in CSS pixels, for the screenshot.</summary>
    private const int PaperWidth = 816;

    private static string Bundle() =>
        Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api", "wwwroot", "apps", "hatch");

    private static string Artifacts() =>
        Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests", "TestResults", "e2e", $"ReportPrinter-{Environment.ProcessId}");

    private static void AssertBundleBuilt() =>
        Assert.True(
            File.Exists(Path.Combine(Bundle(), "index.html")),
            $"{Bundle()} is empty: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

    private static int Sheets(byte[] pdf) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count;

    /// <summary>A report with nothing in it: no ambition, no project, no status.</summary>
    private static PrintedReport EmptyReport()
    {
        var now = DateTimeOffset.UtcNow;
        var none = new AmbitionCapabilityCountsDto(0, 0, 0, 0, 0);
        return new PrintedReport(
            new AmbitionReportDto(now, now, [], new AmbitionReportTotalsDto(none, 0, 0, 0, 0, null, 0, 0, 0, 0), []),
            [], [], IsScoped: false, ScopeKeys: [], Covering: "2w", Dates: null, Reader: "client", Written: now.ToString("O"), OffsetMinutes: 0);
    }

    private ReportPrinter Printer(
        CapturedLogs logs, TimeProvider? time = null, double seconds = ReportPrinter.DefaultPrintSeconds,
        Func<Task<IPlaywright>>? startDriver = null) =>
        new(Bundle(), seconds, logs.CreateLogger("ReportPrinter"), time ?? TimeProvider.System, startDriver);

    /// <summary>
    /// A driver that looks for its browsers in <paramref name="directory"/>. The driver
    /// reads <c>PLAYWRIGHT_BROWSERS_PATH</c> from the process that starts it, once,
    /// as it starts, so the variable is set for that moment alone. Every case that
    /// starts a driver is in the one collection and so runs by itself.
    /// </summary>
    private static async Task<IPlaywright> StartDriverWithBrowsersAtAsync(string directory)
    {
        const string name = "PLAYWRIGHT_BROWSERS_PATH";
        var before = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, directory);
        try
        {
            return await Playwright.CreateAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, before);
        }
    }

    private static async Task<IBrowser> LaunchAsync(IPlaywright playwright)
    {
        try
        {
            return await playwright.Chromium.LaunchAsync(new() { Headless = true });
        }
        catch (PlaywrightException e) when (e.Message.Contains("Executable doesn't exist", StringComparison.Ordinal))
        {
            throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
        }
    }

    /// <summary>
    /// Skips the case where no Chromium is installed (CI's api job has none, and
    /// builds no SPA either), then fails it where one is but the bundle is not built:
    /// the same order the other browser cases keep, so a missing bundle is only ever
    /// news on a machine that could have used it.
    /// </summary>
    private static async Task RequireChromiumAndBundleAsync()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await LaunchAsync(playwright);
        AssertBundleBuilt();
    }

    /// <summary>The page as the printer opens it, drawn on screen for the eye, saved under the case's name.</summary>
    private async Task<string> ScreenshotAsync(string name, PrintedReport report)
    {
        Directory.CreateDirectory(Artifacts());
        var path = Path.Combine(Artifacts(), $"{name}.png");

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await LaunchAsync(playwright);
        await using var context = await browser.NewContextAsync(new() { TimezoneId = "UTC", Locale = "en-US", ViewportSize = new() { Width = PaperWidth, Height = 1056 } });
        await new PrintSandbox(Bundle(), new CapturedLogs().CreateLogger("sandbox")).InstallAsync(context);
        await context.AddInitScriptAsync(ReportPrinter.InitScript(report));

        var page = await context.NewPageAsync();
        await page.GotoAsync(PrintSandbox.Origin + PrintSandbox.PagePath);
        await page.WaitForSelectorAsync(ReportPrinter.ReadySelector, new() { State = WaitForSelectorState.Attached });
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        await page.ScreenshotAsync(new() { Path = path, FullPage = true });
        return path;
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ASeededReport_PrintsOnLetterSheetsWithinTheBound()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await RequireChromiumAndBundleAsync();

        var harness = new E2eHarness("ReportPrinter");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var report = await deadline.BoundAsync("filing two ambitions with landed work",
                () => AmbitionPrintViewTests.SeedPrintedReportAsync(baseUrl, harness.Services, "client"));

            var logs = new CapturedLogs();
            await using var printer = Printer(logs);
            var clock = Stopwatch.StartNew();
            var result = await printer.RenderAsync(report, "UTC");
            clock.Stop();

            if (result.Sentence == ReportPrinter.NoBrowserSentence) throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
            Assert.True(result.Printed, result.Sentence);

            var pdf = result.Pdf!;
            Directory.CreateDirectory(Artifacts());
            var saved = Path.Combine(Artifacts(), "report-two-ambitions.pdf");
            await File.WriteAllBytesAsync(saved, pdf);
            output.WriteLine($"saved {saved}, {Sheets(pdf)} sheets, {clock.Elapsed.TotalSeconds:0.0}s");
            output.WriteLine($"saved {await ScreenshotAsync("report-two-ambitions", report)}");

            Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(pdf, 0, 5));
            // The cards open a sheet of their own, and the landed work before them can run past one.
            Assert.True(Sheets(pdf) >= 2, $"the report printed on {Sheets(pdf)} sheet(s)");
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(ReportPrinter.DefaultPrintSeconds), $"it took {clock.Elapsed}");
            Assert.Empty(logs.AtLevel(LogLevel.Warning));
        }
        catch (Exception e) when (e is not SkipException)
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
    /// The first sheet and what lies on it, read from the DOM under print media: the
    /// PDF's own text is compressed, so the sheet count and this carry the proof.
    /// <c>sections</c> are the heights each part of the first sheet takes, for
    /// tuning the layout against.
    /// </summary>
    private const string SheetScript = """
        () => {
          const pages = [...document.querySelectorAll('.hatch-paper__page')].filter((p) => p.children.length > 0);
          const first = pages[0];
          const second = pages[1] ?? null;
          const h = (el) => el.getBoundingClientRect().height;
          const size = (el) => parseFloat(getComputedStyle(el).fontSize);
          const sheet = document.querySelector('.hatch-paper');
          const small = [...sheet.querySelectorAll('*')]
            .filter((el) => [...el.childNodes].some((n) => n.nodeType === Node.TEXT_NODE && n.textContent.trim() !== ''))
            .filter((el) => size(el) < 11.99)
            .map((el) => el.className + ' ' + size(el));
          return {
            pages: pages.length,
            firstHeight: h(first),
            definitionsInFirst: !!first.querySelector('.hatch-ambition-report-definitions'),
            terms: [...first.querySelectorAll('.hatch-ambition-report-definitions dt')].map((d) => d.textContent),
            cardsInSecond: !!second && !!second.querySelector('.hatch-ambition-cards') && !first.querySelector('.hatch-ambition-cards'),
            hasPreparedWith: sheet.textContent.includes('Prepared with Hatch'),
            small,
            sections: [...first.children].map((el) => (el.className || el.tagName) + ' ' + Math.round(h(el))),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AShortReport_PrintsOnTwoSheetsWithTheDefinitionsOnTheFirst()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await RequireChromiumAndBundleAsync();

        var harness = new E2eHarness("ReportPrinterShort");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var client = await deadline.BoundAsync("filing two ambitions and two shipped epics",
                () => AmbitionPrintViewTests.SeedShortReportAsync(baseUrl, harness.Services, "client"));

            // The footer carries the words once, and nothing else on paper does.
            Assert.Equal(1, Regex.Matches(ReportPrinter.FooterTemplate, "Prepared with Hatch").Count);

            foreach (var reader in new[] { "client", "team" })
            {
                var report = client with { Reader = reader };
                var logs = new CapturedLogs();
                await using var printer = Printer(logs);
                var result = await printer.RenderAsync(report, "UTC");
                if (result.Sentence == ReportPrinter.NoBrowserSentence) throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
                Assert.True(result.Printed, result.Sentence);

                Directory.CreateDirectory(Artifacts());
                var saved = Path.Combine(Artifacts(), $"report-short-{reader}.pdf");
                await File.WriteAllBytesAsync(saved, result.Pdf!);
                output.WriteLine($"saved {saved}, {Sheets(result.Pdf!)} sheets");

                var m = await MeasureAsync($"report-short-{reader}", report);
                output.WriteLine($"{reader}: {m}");

                Assert.Equal(2, Sheets(result.Pdf!));
                Assert.Equal(2, m.GetProperty("pages").GetInt32());
                Assert.True(m.GetProperty("firstHeight").GetDouble() <= 912, $"the first sheet is {m.GetProperty("firstHeight").GetDouble()}px tall: {m}");
                Assert.True(m.GetProperty("definitionsInFirst").GetBoolean(), $"the definitions are not on the first sheet: {m}");
                Assert.Equal(2, m.GetProperty("terms").GetArrayLength());
                Assert.True(m.GetProperty("cardsInSecond").GetBoolean(), $"the cards do not start the second sheet: {m}");
                Assert.False(m.GetProperty("hasPreparedWith").GetBoolean(), "the words are drawn in the body of the sheet");
                Assert.Equal(0, m.GetProperty("small").GetArrayLength());
                Assert.Empty(logs.AtLevel(LogLevel.Warning));
            }
        }
        catch (Exception e) when (e is not SkipException)
        {
            harness.Fail();
            throw;
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>The page as the printer opens it, measured under print media and saved as a screenshot.</summary>
    private async Task<System.Text.Json.JsonElement> MeasureAsync(string name, PrintedReport report)
    {
        Directory.CreateDirectory(Artifacts());
        var path = Path.Combine(Artifacts(), $"{name}.png");

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await LaunchAsync(playwright);
        await using var context = await browser.NewContextAsync(new() { TimezoneId = "UTC", Locale = "en-US", ViewportSize = new() { Width = PaperWidth, Height = 1056 } });
        await new PrintSandbox(Bundle(), new CapturedLogs().CreateLogger("sandbox")).InstallAsync(context);
        await context.AddInitScriptAsync(ReportPrinter.InitScript(report));

        var page = await context.NewPageAsync();
        await page.GotoAsync(PrintSandbox.Origin + PrintSandbox.PagePath);
        await page.WaitForSelectorAsync(ReportPrinter.ReadySelector, new() { State = WaitForSelectorState.Attached });
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        await page.ScreenshotAsync(new() { Path = path, FullPage = true });
        output.WriteLine($"saved {path}");
        return await page.EvaluateAsync<System.Text.Json.JsonElement>(SheetScript);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AReportWithNoProjects_StillPrints()
    {
        await RequireChromiumAndBundleAsync();

        var logs = new CapturedLogs();
        await using var printer = Printer(logs);
        var result = await printer.RenderAsync(EmptyReport(), "UTC");

        if (result.Sentence == ReportPrinter.NoBrowserSentence) throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
        Assert.True(result.Printed, result.Sentence);

        Directory.CreateDirectory(Artifacts());
        var saved = Path.Combine(Artifacts(), "report-no-projects.pdf");
        await File.WriteAllBytesAsync(saved, result.Pdf!);
        output.WriteLine($"saved {saved}, {Sheets(result.Pdf!)} sheet(s)");
        output.WriteLine($"saved {await ScreenshotAsync("report-no-projects", EmptyReport())}");

        Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(result.Pdf!, 0, 5));
        Assert.True(Sheets(result.Pdf!) >= 1);
        Assert.Empty(logs.AtLevel(LogLevel.Warning));
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APageThatRequestsTheApi_IsRefusedAndTheRefusalIsLogged()
    {
        await RequireChromiumAndBundleAsync();

        var logs = new CapturedLogs();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await LaunchAsync(playwright);
        await using var context = await browser.NewContextAsync();
        await new PrintSandbox(Bundle(), logs.CreateLogger("sandbox")).InstallAsync(context);
        await context.AddInitScriptAsync(ReportPrinter.InitScript(EmptyReport()));

        var page = await context.NewPageAsync();
        await page.GotoAsync(PrintSandbox.Origin + PrintSandbox.PagePath);
        await page.WaitForSelectorAsync(ReportPrinter.ReadySelector, new() { State = WaitForSelectorState.Attached });

        Task<string> Ask(string path, string options = "{}") =>
            page.EvaluateAsync<string>($"fetch('{path}', {options}).then(r => r.status + ' ' + r.headers.get('content-type'))");

        Assert.StartsWith("404", await Ask("/api/anything"));
        Assert.StartsWith("404", await Ask("/api/ambitions/report"));
        Assert.StartsWith("404", await Ask("/assets/not-a-file.js"));
        Assert.StartsWith("200 image/svg+xml", await Ask("/favicon.svg"));
        Assert.StartsWith("200 text/html", await Ask("/issues/HA-1"));

        var warnings = logs.AtLevel(LogLevel.Warning).ToArray();
        Assert.Contains(warnings, w => w.Contains("/api/anything", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("/assets/not-a-file.js", StringComparison.Ordinal));
        Assert.DoesNotContain(warnings, w => w.Contains("/favicon.svg", StringComparison.Ordinal));

        // What index.html itself asks for is refused too, but is no news.
        var before = logs.AtLevel(LogLevel.Warning).Count;
        Assert.StartsWith("404", await Ask("/api/ui-logs", "{ method: 'POST', body: '[]' }"));
        Assert.Equal(before, logs.AtLevel(LogLevel.Warning).Count);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoChromiumInstalled_TheAnswerIsASentenceRememberedForAMinute()
    {
        // Needs the driver and no browser, and so no built SPA either: a stub index.html is a bundle enough.
        var empty = Directory.CreateTempSubdirectory("no-browsers-").FullName;
        var stub = Directory.CreateTempSubdirectory("stub-bundle-").FullName;
        await File.WriteAllTextAsync(Path.Combine(stub, "index.html"), "<!doctype html>");
        try
        {
            var time = new FakeTimeProvider();
            var logs = new CapturedLogs();
            await using var printer = new ReportPrinter(
                stub, ReportPrinter.DefaultPrintSeconds, logs.CreateLogger("ReportPrinter"), time, () => StartDriverWithBrowsersAtAsync(empty));

            var first = await printer.RenderAsync(EmptyReport());
            Assert.False(first.Printed);
            Assert.Equal(ReportPrinter.NoBrowserSentence, first.Sentence);
            Assert.Contains("make browsers", first.Sentence);
            Assert.Contains("Deployment overview", first.Sentence);
            Assert.Equal(1, printer.LaunchAttempts);

            time.Advance(TimeSpan.FromSeconds(59));
            var second = await printer.RenderAsync(EmptyReport());
            Assert.Equal(ReportPrinter.NoBrowserSentence, second.Sentence);
            Assert.Equal(1, printer.LaunchAttempts);

            time.Advance(TimeSpan.FromSeconds(2));
            await printer.RenderAsync(EmptyReport());
            Assert.Equal(2, printer.LaunchAttempts);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
            Directory.Delete(stub, recursive: true);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ARenderNotFinishedInTheBound_AnswersASentence()
    {
        await RequireChromiumAndBundleAsync();

        var logs = new CapturedLogs();
        await using var printer = Printer(logs, seconds: 0.05);
        var result = await printer.RenderAsync(EmptyReport());

        Assert.False(result.Printed);
        Assert.Contains("longer than", result.Sentence);
    }

    [Fact]
    public async Task WithNoBundleBuilt_TheAnswerIsASentence()
    {
        var logs = new CapturedLogs();
        await using var printer = new ReportPrinter(
            Path.Combine(Path.GetTempPath(), "no-such-bundle"), 30, logs.CreateLogger("ReportPrinter"), TimeProvider.System, null);

        var result = await printer.RenderAsync(EmptyReport());

        Assert.Equal(ReportPrinter.NoBundleSentence, result.Sentence);
    }
}
