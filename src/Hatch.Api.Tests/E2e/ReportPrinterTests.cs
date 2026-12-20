using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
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

    /// <summary>A report whose one ambition shipped one epic, with <paramref name="note"/> for its release note.</summary>
    private static PrintedReport ReportWithReleaseNote(string note, IReadOnlyDictionary<Guid, PrintedImage>? images)
    {
        var now = DateTimeOffset.UtcNow;
        var counts = new AmbitionCapabilityCountsDto(1, 1, 0, 0, 0);
        var figures = new AmbitionNowDto(1, 1, 0, null, 0, null, null, null);
        var epic = new AmbitionLandedEpicDto("AER-2", "Card payments", now.AddDays(-1), note, [1], [1]);
        var progress = new AmbitionProgressDto(
            "AER-1", "AER", "Taking payments", now.AddDays(-20), now.AddDays(-14), now, figures, figures, null, [],
            new AmbitionPeriodDto([], [epic], []), [], [], [], [], "A customer pays by card.", now);
        var row = new AmbitionReportRowDto(progress, null, counts, new IssueBudgetDto(null, 0, 0, false), "running");
        var totals = new AmbitionReportTotalsDto(counts, 1, 0, 1, 0, null, 0, 0, 1, 0);

        return new PrintedReport(
            new AmbitionReportDto(now, now, [row], totals, []),
            [], [new PrintedProject("AER", "Hatch", null, null)], IsScoped: true, ScopeKeys: ["AER"], Covering: "2w", Dates: null,
            Reader: "client", Written: now.ToString("O"), OffsetMinutes: 0, Images: images);
    }

    /// <summary>A PNG of one colour, <paramref name="width"/> by 40 pixels, made here so no file is carried.</summary>
    private static byte[] Png(int width)
    {
        const int height = 40;

        static void Chunk(Stream to, string type, byte[] data)
        {
            var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            var number = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            to.Write(number);
            to.Write(body);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, Crc(body));
            to.Write(number);
        }

        static uint Crc(byte[] bytes)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in bytes)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }

            return ~crc;
        }

        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // truecolour

        var raw = new byte[height * (1 + width * 3)];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var at = y * (1 + width * 3) + 1 + x * 3;
                (raw[at], raw[at + 1], raw[at + 2]) = (0x2f, 0x6f, 0xd0);
            }

        using var deflated = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(deflated, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", deflated.ToArray());
        Chunk(png, "IEND", []);

        return png.ToArray();
    }

    private ReportPrinter Printer(
        CapturedLogs logs, TimeProvider? time = null, double seconds = ReportPrinter.DefaultPrintSeconds,
        Func<Task<IPlaywright>>? startDriver = null) =>
        new(
            new Dictionary<PrintApp, string> { [PrintApp.Board] = Bundle() },
            seconds, logs.CreateLogger("ReportPrinter"), time ?? TimeProvider.System, startDriver);

    /// <summary>
    /// A driver that looks for its browsers in <paramref name="directory"/>. The driver
    /// reads <c>PLAYWRIGHT_BROWSERS_PATH</c> from the process that starts it, once,
    /// as it starts, so the variable is set for that moment alone. Classes run at
    /// the same time and the environment is the process's, so every start of a
    /// driver - this one and <see cref="SharedBrowsers"/>'s - takes
    /// <see cref="SharedBrowsers.DriverStart"/> first.
    /// </summary>
    private static async Task<IPlaywright> StartDriverWithBrowsersAtAsync(string directory)
    {
        const string name = "PLAYWRIGHT_BROWSERS_PATH";
        await SharedBrowsers.DriverStart.WaitAsync();
        try
        {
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
        finally
        {
            SharedBrowsers.DriverStart.Release();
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
        await SharedBrowsers.BrowserAsync();
        AssertBundleBuilt();
    }

    /// <summary>The page as the printer opens it, drawn on screen for the eye, saved under the case's name.</summary>
    private async Task<string> ScreenshotAsync(string name, PrintedReport report, Func<IPage, Task>? inspect = null, CapturedLogs? logs = null)
    {
        Directory.CreateDirectory(Artifacts());
        var path = Path.Combine(Artifacts(), $"{name}.png");

        var browser = await SharedBrowsers.BrowserAsync();
        await using var context = await browser.NewContextAsync(new() { TimezoneId = "UTC", Locale = "en-US", ViewportSize = new() { Width = PaperWidth, Height = 1056 } });
        await new PrintSandbox(Bundle(), (logs ?? new CapturedLogs()).CreateLogger("sandbox")).InstallAsync(context, report.Images);
        await context.AddInitScriptAsync(ReportPrinter.InitScript(PrintJob.ForAmbitions(report)));

        var page = await context.NewPageAsync();
        await page.GotoAsync(PrintSandbox.Origin + PrintSandbox.PagePath);
        await page.WaitForSelectorAsync(ReportPrinter.ReadySelector, new() { State = WaitForSelectorState.Attached });
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        await page.ScreenshotAsync(new() { Path = path, FullPage = true });
        if (inspect is not null) await inspect(page);
        return path;
    }

    /// <summary>What the page measured of its one release-note picture: how wide the file is, how wide it is drawn, and how wide the sheet is.</summary>
    private sealed record Drawn(int Natural, double Width, double Sheet);

    private static async Task<Drawn> MeasureAsync(IPage page)
    {
        var measured = await page.EvaluateAsync<System.Text.Json.JsonElement>(
            @"() => {
                const img = document.querySelector('.hatch-markdown img');
                const sheet = img.closest('[data-ready]') ?? document.querySelector('[data-ready]');
                const box = sheet.getBoundingClientRect();
                const style = getComputedStyle(sheet);
                const padding = parseFloat(style.paddingLeft) + parseFloat(style.paddingRight);
                return { natural: img.naturalWidth, width: img.getBoundingClientRect().width, sheet: box.width - padding };
            }");

        return new Drawn(
            measured.GetProperty("natural").GetInt32(), measured.GetProperty("width").GetDouble(), measured.GetProperty("sheet").GetDouble());
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AnAttachedPictureInAReleaseNote_IsPrinted_AsWideAsTheSheetAtMost_AndNothingIsRefused()
    {
        await RequireChromiumAndBundleAsync();

        var id = Guid.NewGuid();
        var report = ReportWithReleaseNote($"Pay by card.\n\n![shot](/api/images/{id})", new Dictionary<Guid, PrintedImage>
        {
            [id] = new("image/png", Png(2000)),
        });

        var logs = new CapturedLogs();
        await using var printer = Printer(logs);
        var result = await printer.RenderAsync(report, "UTC");

        if (result.Sentence == ReportPrinter.NoBrowserSentence) throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
        Assert.True(result.Printed, result.Sentence);
        Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(result.Pdf!, 0, 5));
        Directory.CreateDirectory(Artifacts());
        await File.WriteAllBytesAsync(Path.Combine(Artifacts(), "report-release-note-picture.pdf"), result.Pdf!);
        Assert.DoesNotContain(logs.AtLevel(LogLevel.Warning), w => w.Contains("/api/images", StringComparison.Ordinal));
        Assert.Empty(logs.AtLevel(LogLevel.Warning));

        Drawn? drawn = null;
        var sandboxLogs = new CapturedLogs();
        output.WriteLine($"saved {await ScreenshotAsync("report-release-note-picture", report, async page => drawn = await MeasureAsync(page), sandboxLogs)}");

        Assert.NotNull(drawn);
        Assert.Equal(2000, drawn.Natural);
        Assert.True(drawn.Width > 0 && drawn.Width <= drawn.Sheet + 0.5, $"the picture is {drawn.Width}px wide on a sheet {drawn.Sheet}px wide");
        Assert.Empty(sandboxLogs.AtLevel(LogLevel.Warning));
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APictureAtAnOutsideAddress_IsNotFetched_AndItsRefusalIsLogged()
    {
        await RequireChromiumAndBundleAsync();

        var report = ReportWithReleaseNote("Pay by card.\n\n![shot](https://example.invalid/x.png)", null);

        var logs = new CapturedLogs();
        Drawn? drawn = null;
        output.WriteLine($"saved {await ScreenshotAsync("report-release-note-outside-picture", report, async page => drawn = await MeasureAsync(page), logs)}");

        Assert.NotNull(drawn);
        Assert.Equal(0, drawn.Natural);
        Assert.Contains(logs.AtLevel(LogLevel.Warning), w => w.Contains("/x.png", StringComparison.Ordinal));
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

        var browser = await SharedBrowsers.BrowserAsync();
        await using var context = await browser.NewContextAsync(new() { TimezoneId = "UTC", Locale = "en-US", ViewportSize = new() { Width = PaperWidth, Height = 1056 } });
        await new PrintSandbox(Bundle(), new CapturedLogs().CreateLogger("sandbox")).InstallAsync(context);
        await context.AddInitScriptAsync(ReportPrinter.InitScript(PrintJob.ForAmbitions(report)));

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
        var browser = await SharedBrowsers.BrowserAsync();
        await using var context = await browser.NewContextAsync();
        await new PrintSandbox(Bundle(), logs.CreateLogger("sandbox")).InstallAsync(context);
        await context.AddInitScriptAsync(ReportPrinter.InitScript(PrintJob.ForAmbitions(EmptyReport())));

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
                new Dictionary<PrintApp, string> { [PrintApp.Board] = stub },
                ReportPrinter.DefaultPrintSeconds, logs.CreateLogger("ReportPrinter"), time, () => StartDriverWithBrowsersAtAsync(empty));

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
            new Dictionary<PrintApp, string> { [PrintApp.Board] = Path.Combine(Path.GetTempPath(), "no-such-bundle") },
            30, logs.CreateLogger("ReportPrinter"), TimeProvider.System, null);

        var result = await printer.RenderAsync(EmptyReport());

        Assert.Equal(ReportPrinter.NoBundleSentence, result.Sentence);
    }

    // ---- The picture ----

    /// <summary>Three columns and two charts over them, built by hand as the flow print view's own case builds them.</summary>
    private static PrintedFlow SampleFlow()
    {
        var written = new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
        StatusDto[] statuses =
        [
            new(1, "To Do", 10, false, false, false, "#6b7280"),
            new(2, "In Progress", 20, false, false, true, "#2563eb"),
            new(3, "Done", 30, true, false, false, "#16a34a"),
        ];

        PrintedFlowChart Chart(string title, int hours)
        {
            var from = written.AddHours(-hours);
            var points = Enumerable.Range(0, 5)
                .Select(i => new CumulativeFlowPointDto(from.AddMinutes(i * 60), [2 + i, 3, 1 + i / 2], []))
                .ToList();

            return new PrintedFlowChart(title, new CumulativeFlowDto(from, written, 60, [1, 2, 3], [], points, 0));
        }

        return new PrintedFlow([Chart("Last 4 hours", 4), Chart("Last 2 days", 48)], statuses, 0, written.ToString("o"));
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APicture_OfTheFlowCharts_IsAPngAsWideAsAsked()
    {
        await RequireChromiumAndBundleAsync();

        var logs = new CapturedLogs();
        await using var printer = Printer(logs);
        var result = await printer.RenderPictureAsync(PrintJob.ForFlow(SampleFlow()), "UTC", 1200);

        if (result.Sentence == ReportPrinter.NoBrowserSentence) throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
        Assert.True(result.Drawn, result.Sentence);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, result.Png!.Take(8).ToArray());

        // The width is the IHDR chunk's first field: after the signature, a length and the chunk's name.
        Assert.Equal(1200, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(result.Png!.AsSpan(16, 4)));
        Assert.Empty(logs.AtLevel(LogLevel.Warning));

        Directory.CreateDirectory(Artifacts());
        await File.WriteAllBytesAsync(Path.Combine(Artifacts(), "flow-charts.png"), result.Png!);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithNoChromiumInstalled_ThePictureIsTheSameSentence()
    {
        var empty = Directory.CreateTempSubdirectory("no-browsers-").FullName;
        var stub = Directory.CreateTempSubdirectory("stub-bundle-").FullName;
        await File.WriteAllTextAsync(Path.Combine(stub, "index.html"), "<!doctype html>");
        try
        {
            var logs = new CapturedLogs();
            await using var printer = new ReportPrinter(
                new Dictionary<PrintApp, string> { [PrintApp.Board] = stub },
                ReportPrinter.DefaultPrintSeconds, logs.CreateLogger("ReportPrinter"), new FakeTimeProvider(), () => StartDriverWithBrowsersAtAsync(empty));

            var result = await printer.RenderPictureAsync(PrintJob.ForFlow(SampleFlow()), "UTC", 1200);

            Assert.False(result.Drawn);
            Assert.Equal(ReportPrinter.NoBrowserSentence, result.Sentence);
            Assert.Equal(1, printer.LaunchAttempts);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
            Directory.Delete(stub, recursive: true);
        }
    }

    [Fact]
    public async Task WithNoBundleBuilt_ThePictureIsTheSameSentence()
    {
        var logs = new CapturedLogs();
        await using var printer = new ReportPrinter(
            new Dictionary<PrintApp, string> { [PrintApp.Board] = Path.Combine(Path.GetTempPath(), "no-such-bundle") },
            30, logs.CreateLogger("ReportPrinter"), TimeProvider.System, null);

        var result = await printer.RenderPictureAsync(PrintJob.ForFlow(SampleFlow()), "UTC", 1200);

        Assert.Equal(ReportPrinter.NoBundleSentence, result.Sentence);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APeckJob_PrintsFromPeckSBundle()
    {
        await SharedBrowsers.BrowserAsync();

        const string property = "__peckPrint";
        const string word = "ptarmigan-73";

        var bundle = Directory.CreateTempSubdirectory("stub-peck-bundle-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(bundle, "index.html"), $"""
                <!doctype html>
                <html>
                <head><link rel="icon" href="data:,"></head>
                <body>
                <p id="out"></p>
                <script>
                  document.getElementById('out').textContent = window.{property}.word;
                  document.body.setAttribute('data-ready', 'true');
                </script>
                </body>
                </html>
                """);

            var logs = new CapturedLogs();
            await using var printer = new ReportPrinter(
                new Dictionary<PrintApp, string> { [PrintApp.Peck] = bundle },
                ReportPrinter.DefaultPrintSeconds, logs.CreateLogger("ReportPrinter"), TimeProvider.System, null);

            var job = new PrintJob(PrintApp.Peck, "/peck/report", new { Word = word }, property);
            var result = await printer.RenderAsync(job, "UTC");

            if (result.Sentence == ReportPrinter.NoBrowserSentence) throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
            Assert.True(result.Printed, result.Sentence);
            Assert.Empty(logs.AtLevel(LogLevel.Warning));

            using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf!);
            Assert.Contains(word, pdf.GetPage(1).Text);
        }
        finally
        {
            Directory.Delete(bundle, recursive: true);
        }
    }
}
