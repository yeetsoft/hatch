using Microsoft.Playwright;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// One Playwright driver and, per engine, one browser for the whole test
/// process, so a case pays for a fresh <em>context</em> and not for a driver
/// start and a browser launch. Contexts are never shared: each case makes its
/// own, and closing it is what ends its cookies, storage and pages.
///
/// <para>Nothing is cached on a failure. A launch that throws is thrown again to
/// the next case rather than remembered, and a browser that is no longer
/// connected is replaced. A browser nobody has installed is the same
/// <see cref="SkipException"/> on every case, naming the command that installs it
/// - CI's api job has none and relies on the skip.</para>
///
/// <para>On every platform the WebKit browser is replaced every <see cref="WebKitCasesPerBrowser"/> cases, and
/// one WebKit case at a time uses it (<see cref="WebKit"/>). On macOS its GPU process otherwise holds more and
/// more IOSurfaces, a machine-wide resource whose exhaustion ends the person's login session (HA-3392). On
/// Linux, up to one case per core ran side by side in the one browser, and phone pages at device scale 3
/// crashed there (HA-3490).</para>
///
/// <para><see cref="Deadline.BoundAsync{T}"/> abandons a wait without cancelling the
/// work, so a case that gives up on a slow launch leaves the cached task running
/// for the next one; that is wanted.</para>
/// </summary>
internal static class SharedBrowsers
{
    private static readonly object Gate = new();

    private static readonly TimeSpan CloseBudget = TimeSpan.FromSeconds(10);

    /// <summary>
    /// One WebKit case at a time uses the shared WebKit browser, on every platform: macOS cannot open more
    /// surfaces than the machine allows (HA-3392), and WebKit pages in Playwright's Linux image crashed
    /// with several of them open at once (HA-3490). Other engines are not held by it. See
    /// <see cref="WebKitGate"/> and docs/browser-testing.md, "WebKit runs one case at a time".
    /// </summary>
    public static readonly WebKitGate WebKit = new(oneAtATime: true);

    /// <summary>
    /// How many cases share one WebKit browser before it is closed and a new one launched. On macOS,
    /// over 65 phone cases the count of IOSurfaces its GPU process held, once a case had closed its
    /// context, climbed from 10 to over 40 and was still rising; relaunched every 10 it stayed at 6
    /// (HA-3392). The 65-case run took no longer with the relaunches. The same relaunch runs on Linux,
    /// where it bounds how long one WebKit process lives (HA-3490).
    /// </summary>
    internal const int WebKitCasesPerBrowser = 10;

    private static Task<IPlaywright>? playwright;

    private static readonly Dictionary<string, Task<IBrowser>> Browsers = [];

    private static readonly Dictionary<string, int> Served = [];

    private static bool exitHooked;

    /// <summary>The driver every case shares, for <c>Devices[...]</c> and the engine types.</summary>
    public static Task<IPlaywright> PlaywrightAsync()
    {
        lock (Gate)
        {
            HookExit();

            if (playwright is { IsFaulted: false, IsCanceled: false } current) return current;

            return playwright = StartDriverAsync();
        }
    }

    /// <summary>
    /// The shared headless browser of <paramref name="engine"/> (<c>chromium</c> or
    /// <c>webkit</c>), launched on first ask and again if it has since gone away.
    /// </summary>
    public static async Task<IBrowser> BrowserAsync(string engine = "chromium")
    {
        var driver = await PlaywrightAsync();

        Task<IBrowser> launch;
        Task<IBrowser>? worn = null;
        lock (Gate)
        {
            if (Browsers.TryGetValue(engine, out launch!) && launch.IsCompletedSuccessfully
                && RelaunchDue(engine, Served.GetValueOrDefault(engine)))
            {
                worn = launch;
                Browsers.Remove(engine);
            }

            if (worn is not null || !Browsers.TryGetValue(engine, out launch!) || Unusable(launch))
            {
                Browsers[engine] = launch = LaunchAsync(driver, engine);
                Served[engine] = 0;
            }

            Served[engine] = Served.GetValueOrDefault(engine) + 1;
        }

        // Nobody is using it: a WebKit case holds the WebKit lease from before it asks for the
        // browser until its context is closed, and the lease is one at a time.
        if (worn is not null) await CloseAsync(worn.Result);

        try
        {
            var browser = await launch;
            if (browser.IsConnected) return browser;
        }
        catch
        {
            Forget(engine, launch);
            throw;
        }

        // It launched and then went away between the check above and now.
        Forget(engine, launch);
        return await BrowserAsync(engine);
    }

    /// <summary>Whether the browser of <paramref name="engine"/>, having served <paramref name="served"/> cases, is to be replaced before the next.</summary>
    internal static bool RelaunchDue(string engine, int served) =>
        engine == "webkit" && served >= WebKitCasesPerBrowser;

    private static bool Unusable(Task<IBrowser> launch) =>
        launch.IsFaulted || launch.IsCanceled || (launch.IsCompletedSuccessfully && !launch.Result.IsConnected);

    private static void Forget(string engine, Task<IBrowser> launch)
    {
        lock (Gate)
        {
            if (Browsers.TryGetValue(engine, out var held) && ReferenceEquals(held, launch)) Browsers.Remove(engine);
        }
    }

    /// <summary>
    /// Held around every <c>Playwright.CreateAsync()</c> in the test project. The driver reads
    /// <c>PLAYWRIGHT_BROWSERS_PATH</c> from the process's environment as it starts, and
    /// <see cref="ReportPrinterTests"/> sets that variable for the moment of its own start, so a start
    /// beside it would read the other's directory. A semaphore, not a lock: the hold spans an await.
    /// </summary>
    internal static readonly SemaphoreSlim DriverStart = new(1, 1);

    private static async Task<IPlaywright> StartDriverAsync()
    {
        try
        {
            await DriverStart.WaitAsync();
            try
            {
                return await Playwright.CreateAsync();
            }
            finally
            {
                DriverStart.Release();
            }
        }
        catch
        {
            lock (Gate) playwright = null;
            throw;
        }
    }

    private static async Task<IBrowser> LaunchAsync(IPlaywright driver, string engine)
    {
        var type = driver[engine];

        try
        {
            return await type.LaunchAsync(new() { Headless = true });
        }
        catch (PlaywrightException e) when (e.Message.Contains("Executable doesn't exist", StringComparison.Ordinal))
        {
            throw new SkipException($"{type.Name} is not installed for Playwright: run `make browsers`");
        }
    }

    private static void HookExit()
    {
        if (exitHooked) return;
        exitHooked = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CloseAtExit();
    }

    /// <summary>Closes every browser and the driver, bounded so a hung one cannot hold the process open; no browser outlives the run.</summary>
    private static void CloseAtExit()
    {
        Task<IPlaywright>? driver;
        Task<IBrowser>[] launched;
        lock (Gate)
        {
            driver = playwright;
            launched = [.. Browsers.Values];
        }

        try
        {
            var closes = launched.Where(l => l.IsCompletedSuccessfully).Select(l => CloseAsync(l.Result));
            Task.WhenAll(closes).Wait(CloseBudget);
        }
        catch (Exception)
        {
            // Nothing a process that is ending can do about it.
        }

        // Disposing the driver ends its process, and with it any browser that
        // did not close in time.
        try
        {
            if (driver is { IsCompletedSuccessfully: true }) driver.Result.Dispose();
        }
        catch (Exception)
        {
        }
    }

    private static async Task CloseAsync(IBrowser browser)
    {
        try
        {
            await browser.CloseAsync();
        }
        catch (Exception)
        {
        }
    }
}
