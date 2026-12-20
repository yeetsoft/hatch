using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Playwright;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// Prints the progress report with headless Chromium: the board's own print view,
/// served from the built bundle on disk (<see cref="PrintSandbox"/>) with the
/// report put on the window before the page's script runs. No request is in hand
/// and no credential is in the browser, so a scheduled post renders with nobody
/// signed in.
///
/// Fail-soft, like <c>SlackChatProvider</c>: a browser that is not installed, a
/// page that does not finish or a bundle that is not built is a sentence, never
/// an exception. The browser starts the first time it is needed and is kept; a
/// page is opened for each render and closed after it. A browser that cannot
/// start is not tried again for a minute.
///
/// Names no host, no port and no path to a browser: Playwright finds Chromium
/// where <c>PLAYWRIGHT_BROWSERS_PATH</c> says, or in its own cache.
/// </summary>
public sealed class ReportPrinter : IReportPrinter, IAsyncDisposable
{
    /// <summary>The configuration key for the most seconds a render may take.</summary>
    public const string PrintSecondsKey = "Reports:PrintSeconds";

    public const double DefaultPrintSeconds = 30;

    /// <summary>How long a browser that would not start is left alone.</summary>
    public static readonly TimeSpan LaunchRetryAfter = TimeSpan.FromMinutes(1);

    /// <summary>The marker the print view sets on its sheet once it has drawn everything.</summary>
    public const string ReadySelector = "[data-ready=\"true\"]";

    /// <summary>
    /// The footer, in the page's margin: Chromium fills in the two classes. The
    /// type is 9pt, the smallest the print view lets itself use.
    /// </summary>
    public const string FooterTemplate =
        "<div style=\"font-size:9pt;width:100%;text-align:center\">Prepared with Hatch · <span class=\"pageNumber\"></span> of <span class=\"totalPages\"></span></div>";

    /// <summary>No header: the sheet carries its own masthead.</summary>
    public const string HeaderTemplate = "<span></span>";

    /// <summary>The sheet's margin, as the print view's own <c>@page</c> sets it.</summary>
    public const string Margin = "0.75in";

    public const string NoBrowserSentence =
        "The report could not be printed because no browser is installed for it: the Deployment overview page of the docs says where it comes from, and `make browsers` installs it.";

    public const string NoBundleSentence =
        "The report could not be printed because the web bundle it is drawn from is not built.";

    public const string NoPeckBundleSentence =
        "The page could not be printed because Peck's web bundle is not built.";

    /// <summary>The API's own options, as the controllers have them, so the names match the app's type.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    internal static string Serialize(object data) => JsonSerializer.Serialize(data, Json);

    /// <summary>The script that puts the job's data on the window before the page's own script runs.</summary>
    internal static string InitScript(PrintJob job) => $"window.{job.WindowProperty} = {Serialize(job.Data)};";

    /// <summary>How many times a browser has been asked to start.</summary>
    internal int LaunchAttempts { get; private set; }

    private readonly IReadOnlyDictionary<PrintApp, PrintSandbox> sandboxes;
    private readonly TimeSpan bound;
    private readonly ILogger logger;
    private readonly TimeProvider time;
    private readonly Func<Task<IPlaywright>> startDriver;
    private readonly SemaphoreSlim launching = new(1, 1);

    private IPlaywright? playwright;
    private IBrowser? browser;
    private DateTimeOffset? failedAt;
    private bool disposed;

    public ReportPrinter(
        IWebHostEnvironment environment, IConfiguration configuration, ILogger<ReportPrinter> logger, TimeProvider time)
        : this(BundlesFrom(environment), SecondsFrom(configuration), logger, time, startDriver: null)
    {
    }

    private static IReadOnlyDictionary<PrintApp, string> BundlesFrom(IWebHostEnvironment environment)
    {
        var apps = Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "apps");
        return new Dictionary<PrintApp, string>
        {
            [PrintApp.Board] = Path.Combine(apps, "hatch"),
            [PrintApp.Peck] = Path.Combine(apps, "peck"),
        };
    }

    /// <summary>
    /// For the tests: a bundle directory per app, and the way the driver is
    /// started where it should not be started as the process is.
    /// </summary>
    internal ReportPrinter(
        IReadOnlyDictionary<PrintApp, string> bundleDirectories, double seconds, ILogger logger, TimeProvider time,
        Func<Task<IPlaywright>>? startDriver)
    {
        this.logger = logger;
        this.time = time;
        this.startDriver = startDriver ?? (() => Playwright.CreateAsync());
        bound = TimeSpan.FromSeconds(seconds > 0 ? seconds : DefaultPrintSeconds);
        sandboxes = bundleDirectories.ToDictionary(
            kv => kv.Key, kv => new PrintSandbox(kv.Value, logger, kv.Key == PrintApp.Peck ? "/peck" : ""));
    }

    private static double SecondsFrom(IConfiguration configuration) =>
        double.TryParse(configuration[PrintSecondsKey], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? seconds
            : DefaultPrintSeconds;

    public Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
        RenderAsync(PrintJob.ForAmbitions(report), timeZoneId, cancellationToken);

    public async Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default)
    {
        var (pdf, sentence) = await RunAsync(job, timeZoneId, null, PrintAsync, cancellationToken);
        return pdf is not null ? PrintResult.Of(pdf) : PrintResult.Failed(sentence!);
    }

    public async Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default)
    {
        var (png, sentence) = await RunAsync(job, timeZoneId, width, CaptureAsync, cancellationToken);
        return png is not null ? PictureResult.Of(png) : PictureResult.Failed(sentence!);
    }

    /// <summary>
    /// Opens the job's page in a fresh context and hands it to <paramref name="capture"/>: the bytes it
    /// answers, or the one sentence saying why there are none. The bundle, the browser, the deadline and
    /// the failure sentences are the same whatever is captured. <paramref name="width"/> sets the window's
    /// width for a picture and is left out for a PDF, which is laid out by its paper.
    /// </summary>
    private async Task<(byte[]? Bytes, string? Sentence)> RunAsync(
        PrintJob job, string? timeZoneId, int? width, Func<IBrowserContext, PrintSandbox, PrintJob, Task<byte[]>> capture,
        CancellationToken cancellationToken)
    {
        var sandbox = sandboxes[job.App];
        if (!sandbox.BundleBuilt)
        {
            logger.LogWarning("The page was not printed: the {App} web bundle is not built", job.App);
            return (null, job.App == PrintApp.Peck ? NoPeckBundleSentence : NoBundleSentence);
        }

        using var deadline = new CancellationTokenSource(bound, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        IBrowserContext? context = null;
        try
        {
            var chromium = await BrowserAsync().WaitAsync(linked.Token);
            if (chromium is null) return (null, NoBrowserSentence);

            var options = new BrowserNewContextOptions
            {
                TimezoneId = string.IsNullOrWhiteSpace(timeZoneId) ? "UTC" : timeZoneId,
                Locale = "en-US",
                ServiceWorkers = ServiceWorkerPolicy.Block,
            };
            if (width is { } wide) options.ViewportSize = new() { Width = wide, Height = PictureHeight };

            context = await chromium.NewContextAsync(options).WaitAsync(linked.Token);

            return (await capture(context, sandbox, job).WaitAsync(linked.Token), null);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("The report was not printed: it took longer than {Seconds} seconds", bound.TotalSeconds);
            return (null, string.Create(
                CultureInfo.InvariantCulture, $"The report took longer than {bound.TotalSeconds:0.##} seconds to print, so it was given up."));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The report was not printed");
            return (null, "The report could not be printed: the browser stopped before it had drawn the page.");
        }
        finally
        {
            if (context is not null) await CloseAsync(context);
        }
    }

    /// <summary>A picture's window is this tall to start with; the sheet grows past it and is taken whole.</summary>
    private const int PictureHeight = 800;

    private async Task<byte[]> PrintAsync(IBrowserContext context, PrintSandbox sandbox, PrintJob job)
    {
        var page = await OpenAsync(context, sandbox, job);
        await page.EmulateMediaAsync(new() { Media = Media.Print });

        return await page.PdfAsync(new()
        {
            Format = "Letter",
            Margin = new() { Top = Margin, Right = Margin, Bottom = Margin, Left = Margin },
            PrintBackground = true,
            DisplayHeaderFooter = true,
            HeaderTemplate = HeaderTemplate,
            FooterTemplate = FooterTemplate,
        });
    }

    /// <summary>The sheet as it is on screen, as a PNG: no print media, and only the sheet, not the window around it.</summary>
    private async Task<byte[]> CaptureAsync(IBrowserContext context, PrintSandbox sandbox, PrintJob job)
    {
        var page = await OpenAsync(context, sandbox, job);

        return await page.Locator(ReadySelector).ScreenshotAsync(new() { Type = ScreenshotType.Png });
    }

    /// <summary>Opens the job's page and waits for it to say it has drawn everything.</summary>
    private async Task<IPage> OpenAsync(IBrowserContext context, PrintSandbox sandbox, PrintJob job)
    {
        await sandbox.InstallAsync(context, job.Images);
        await context.AddInitScriptAsync(InitScript(job));

        var page = await context.NewPageAsync();
        var millis = (float)bound.TotalMilliseconds;
        await page.GotoAsync(PrintSandbox.Origin + job.PagePath, new() { Timeout = millis });
        await page.WaitForSelectorAsync(ReadySelector, new() { State = WaitForSelectorState.Attached, Timeout = millis });

        return page;
    }

    /// <summary>Closing a context that the browser has already lost is not worth a second failure.</summary>
    private async Task CloseAsync(IBrowserContext context)
    {
        try
        {
            await context.CloseAsync();
        }
        catch (Exception e)
        {
            logger.LogDebug(e, "The print view's page did not close cleanly");
        }
    }

    /// <summary>
    /// The browser, launched the first time and kept. Null where it will not start,
    /// and then not asked for again for <see cref="LaunchRetryAfter"/>.
    /// </summary>
    private async Task<IBrowser?> BrowserAsync()
    {
        await launching.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (browser is { IsConnected: true }) return browser;

            if (failedAt is { } failed && time.GetUtcNow() - failed < LaunchRetryAfter) return null;

            await ReleaseAsync();
            try
            {
                LaunchAttempts++;
                playwright = await startDriver();
                browser = await playwright.Chromium.LaunchAsync(new()
                {
                    Headless = true,
                });
                failedAt = null;
                return browser;
            }
            catch (PlaywrightException e)
            {
                logger.LogWarning(e, "No browser could be started to print the report; it is not tried again for {Seconds} seconds", LaunchRetryAfter.TotalSeconds);
                failedAt = time.GetUtcNow();
                await ReleaseAsync();
                return null;
            }
        }
        finally
        {
            launching.Release();
        }
    }

    private async Task ReleaseAsync()
    {
        var closing = browser;
        var driver = playwright;
        browser = null;
        playwright = null;

        try
        {
            if (closing is not null) await closing.CloseAsync();
        }
        catch (Exception e)
        {
            logger.LogDebug(e, "The print view's browser did not close cleanly");
        }

        driver?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await launching.WaitAsync();
        try
        {
            disposed = true;
            await ReleaseAsync();
        }
        finally
        {
            launching.Release();
        }
    }
}
