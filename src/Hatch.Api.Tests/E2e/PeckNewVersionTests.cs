using Hatch.Api.Tests.Hatch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3054's acceptance, in a real browser: a new version of Peck downloads
/// behind the one in use, waits while Peck is in front, takes over when Peck
/// goes to the background, and takes over before the first screen when Peck is
/// opened with one already waiting.
///
/// <para>The second build is the real one with its worker's cache name changed
/// and a marker in its page, served by a filter ahead of the host's pipeline.
/// That serves the worker's own update and install fetches as well as the
/// page's, which a route on the browser context would not be sure to do. The
/// filter keeps what the host answered, <c>Hatch-Revision</c> and all, since the
/// worker refuses a file without it.</para>
///
/// <para>No screen of Peck holds the busy call yet, so this case cannot show a
/// field with typed text holding a switch back: unit tests pin that rule, and
/// the first screen that has a field or a sheet adds its own case. Going to the
/// background is the page's own <c>visibilitychange</c> with
/// <c>visibilityState</c> overridden, since a headless tab has no background.
/// What happens to a page frozen by a real phone is not something this case
/// can see.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckNewVersionTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "h1:text-is(\"Peck\")";

    private const string DeepLink = "/peck/lists/FERN";

    /// <summary>The egg mark: on the masthead of every route (HA-3022's list route included), so a build that only cares that something drew can wait for it.</summary>
    private const string AnyMasthead = ".peck-mark";

    /// <summary>
    /// Runs in every document of Peck, before its own script: notes that the
    /// document began, and when something was first drawn into its root. A page
    /// that takes over before it draws begins twice and draws once.
    /// </summary>
    private const string TraceScript = """
        (() => {
          if (!location.pathname.startsWith('/peck')) return;
          const note = (what) => {
            const trace = JSON.parse(localStorage.getItem('peck-trace') ?? '[]');
            trace.push(what);
            localStorage.setItem('peck-trace', JSON.stringify(trace));
          };
          note('start');
          new MutationObserver((_, observer) => {
            const root = document.getElementById('root');
            if (root && root.childElementCount > 0) {
              note('drawn');
              observer.disconnect();
            }
          }).observe(document, { childList: true, subtree: true });
        })();
        """;

    /// <summary>
    /// Runs in the page: resolves once Peck's worker is active and has kept its
    /// files as one <c>peck-keep-*</c> cache, and the page is controlled by it.
    /// </summary>
    private const string WorkerHasKeptItsFilesScript = """
        async () => {
          await document.fonts.ready;
          const registration = await navigator.serviceWorker.getRegistration('/peck/');
          if (registration?.active?.state !== 'activated' || navigator.serviceWorker.controller === null) return false;
          const kept = (await caches.keys()).filter((key) => key.startsWith('peck-keep-'));
          return kept.length === 1;
        }
        """;

    /// <summary>Runs in the page: asks for a check for a new version, as Peck does on opening.</summary>
    private const string CheckScript = """
        async () => {
          const registration = await navigator.serviceWorker.getRegistration('/peck/');
          await registration.update();
        }
        """;

    /// <summary>Runs in the page: a version has downloaded and is waiting behind the one in use.</summary>
    private const string VersionIsWaitingScript = """
        async () => (await navigator.serviceWorker.getRegistration('/peck/'))?.waiting?.state === 'installed'
        """;

    /// <summary>Runs in the page: Peck goes to the background, as the page sees it.</summary>
    private const string GoToTheBackgroundScript = """
        () => {
          Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });
          document.dispatchEvent(new Event('visibilitychange'));
        }
        """;

    /// <summary>Runs in the page: which build the page is, and which versions Peck has kept.</summary>
    private const string WhatIsRunningScript = """
        async () => ({
          build: document.querySelector('meta[name="peck-build"]')?.content ?? 'first',
          caches: (await caches.keys()).filter((key) => key.startsWith('peck-keep-')).sort(),
          path: location.pathname,
          trace: JSON.parse(localStorage.getItem('peck-trace') ?? '[]'),
        })
        """;

    /// <summary>Runs in the page: where each worker of Peck has got to, for a failure to say.</summary>
    private const string StuckScript = """
        async () => {
          const registration = await navigator.serviceWorker.getRegistration('/peck/');
          return {
            installing: registration?.installing?.state ?? null,
            waiting: registration?.waiting?.state ?? null,
            active: registration?.active?.state ?? null,
            controlled: navigator.serviceWorker.controller !== null,
            build: document.querySelector('meta[name="peck-build"]')?.content ?? 'first',
            caches: await caches.keys(),
            trace: JSON.parse(localStorage.getItem('peck-trace') ?? '[]'),
          };
        }
        """;

    /// <summary>Runs in the page: the page is the build asked for, and only that build's files are kept.</summary>
    private const string IsBuildScript = """
        async (build) => {
          const mark = document.querySelector('meta[name="peck-build"]')?.content;
          const kept = (await caches.keys()).filter((key) => key.startsWith('peck-keep-'));
          return mark === build && kept.length === 1 && kept[0].endsWith(build.padStart(16, '0'));
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_TakesANewVersion_AtAQuietMoment()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var builds = new SecondBuild();
        var harness = new E2eHarness("PeckNewVersion");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, services => services.AddSingleton<IStartupFilter>(builds));

            await harness.OpenAsync(deadline, baseUrl, "/peck/", context => context.AddInitScriptAsync(TraceScript));
            await harness.WaitForVisibleAsync(deadline, Heading);

            var supported = await harness.EvaluateAsync<bool>(deadline, "asking for service workers", "() => 'serviceWorker' in navigator");
            Skip.IfNot(supported, "chromium has no navigator.serviceWorker here, so Peck has no worker to keep its files");

            await UntilAsync(harness.Page!, deadline, "waiting for the worker to keep its files", "async () => (await navigator.serviceWorker.getRegistration('/peck/'))?.active?.state === 'activated'");

            // The page the worker draws, at an address that is not the root: the address is what a switch keeps.
            await harness.GoToAsync(deadline, DeepLink);
            await harness.WaitForVisibleAsync(deadline, AnyMasthead);
            await UntilAsync(harness.Page!, deadline, "waiting for the worker to control the page and keep its files", WorkerHasKeptItsFilesScript);

            var first = await harness.EvaluateAsync<System.Text.Json.JsonElement>(deadline, "reading the first build", WhatIsRunningScript);
            output.WriteLine($"before: {first}");
            Assert.Equal("first", first.GetProperty("build").GetString());
            var firstCache = first.GetProperty("caches")[0].GetString()!;
            var startsBefore = Starts(first);

            // A second build is on the host. Checking finds it, downloads it behind the first, and waits.
            builds.Serve(2);
            await harness.EvaluateAsync<object?>(deadline, "checking for a new version", CheckScript);
            await UntilAsync(harness.Page!, deadline, "waiting for the new version to download", VersionIsWaitingScript);

            var waiting = await harness.EvaluateAsync<System.Text.Json.JsonElement>(deadline, "reading the page while a version waits", WhatIsRunningScript);
            output.WriteLine($"waiting: {waiting}");
            Assert.Equal("first", waiting.GetProperty("build").GetString());
            Assert.Equal(2, waiting.GetProperty("caches").GetArrayLength());
            Assert.Equal(startsBefore, Starts(waiting));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "peck-new-version-waiting")}");

            // Peck goes to the background with nothing busy: the waiting version takes over and the page reloads.
            await harness.EvaluateAsync<object?>(deadline, "going to the background", GoToTheBackgroundScript);
            await UntilAsync(harness.Page!, deadline, "waiting for the second build to take over", IsBuildScript, "2");
            await harness.WaitForVisibleAsync(deadline, AnyMasthead);

            var second = await harness.EvaluateAsync<System.Text.Json.JsonElement>(deadline, "reading the second build", WhatIsRunningScript);
            output.WriteLine($"after: {second}");
            Assert.Equal(DeepLink, second.GetProperty("path").GetString());
            Assert.DoesNotContain(second.GetProperty("caches").EnumerateArray(), name => name.GetString() == firstCache);
            Assert.Equal(startsBefore + 1, Starts(second));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "peck-new-version-switched")}");

            // A third build is on the host and downloaded, and Peck is opened: it takes over before drawing.
            builds.Serve(3);
            await harness.EvaluateAsync<object?>(deadline, "checking for a third version", CheckScript);
            await UntilAsync(harness.Page!, deadline, "waiting for the third version to download", VersionIsWaitingScript);

            // Opened in a second tab, so the first keeps the old worker in use: a browser activates a waiting
            // version by itself where the last page of the old one goes away, and that would settle this
            // case without Peck doing anything. Here only Peck's own opening can take over.
            await harness.EvaluateAsync<object?>(deadline, "clearing the trace", "() => localStorage.removeItem('peck-trace')");
            var tab = await deadline.BoundAsync("opening a second tab", () => harness.Page!.Context.NewPageAsync());
            tab.SetDefaultTimeout(0);
            tab.SetDefaultNavigationTimeout(0);
            tab.PageError += (_, message) => output.WriteLine($"page error: {message}");
            await deadline.BoundAsync("opening Peck with a version waiting", () => tab.GotoAsync(DeepLink));
            await deadline.BoundAsync("waiting for the first screen", () => tab.Locator(AnyMasthead).First.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            try
            {
                await UntilAsync(tab, deadline, "waiting for the third build to take over", IsBuildScript, "3");
            }
            catch (TimeoutException)
            {
                output.WriteLine($"stuck: {await tab.EvaluateAsync<System.Text.Json.JsonElement>(StuckScript)}");
                throw;
            }

            var third = await tab.EvaluateAsync<System.Text.Json.JsonElement>(WhatIsRunningScript);
            output.WriteLine($"opened: {third}");
            var trace = third.GetProperty("trace").EnumerateArray().Select(entry => entry.GetString()).ToArray();
            Assert.Equal(new[] { "start", "start", "drawn" }, trace);
            Assert.Equal(DeepLink, third.GetProperty("path").GetString());
            output.WriteLine($"saved {await ScreenshotAsync(tab, "peck-new-version-opened")}");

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
    /// Evaluates <paramref name="script"/> in the page until it answers true.
    /// The scripts here are async, and a poll left to the browser would take the
    /// promise itself for an answer. A load in the middle of a poll throws, and
    /// is tried again.
    /// </summary>
    private static async Task UntilAsync(IPage page, Deadline deadline, string phase, string script, object? arg = null)
    {
        var polling = System.Diagnostics.Stopwatch.StartNew();
        await deadline.BoundAsync(phase, async () =>
        {
            while (true)
            {
                try
                {
                    if (await page.EvaluateAsync<bool>(script, arg)) return;
                }
                catch (PlaywrightException) when (polling.Elapsed < TimeSpan.FromSeconds(30))
                {
                    // The page was loading again.
                }

                if (polling.Elapsed >= TimeSpan.FromSeconds(30)) throw new TimeoutException($"{phase}: still not true after 30s");
                await Task.Delay(100);
            }
        });
    }

    private async Task<string> ScreenshotAsync(IPage page, string label)
    {
        var path = Path.Combine(
            MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests", "TestResults", "e2e", $"PeckNewVersion-{Environment.ProcessId}", $"{label}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await page.ScreenshotAsync(new() { Path = path, FullPage = true });
        return path;
    }

    private static int Starts(System.Text.Json.JsonElement state) =>
        state.GetProperty("trace").EnumerateArray().Count(entry => entry.GetString() == "start");

    /// <summary>
    /// Serves a later build of Peck once asked to: the host's own answer for
    /// the worker and the page, with the worker's cache name changed and a
    /// marker put in the page. Ahead of everything else in the host's pipeline,
    /// and asking nothing of the file system itself, so the answer keeps the
    /// headers the rest of the pipeline gave it.
    /// </summary>
    private sealed class SecondBuild : IStartupFilter
    {
        private static readonly Regex CacheName = new("'peck-keep-[0-9a-f]{16}'", RegexOptions.Compiled);

        private int build = 1;

        public void Serve(int number) => Volatile.Write(ref build, number);

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, pass) =>
            {
                var number = Volatile.Read(ref build);
                var path = context.Request.Path.Value ?? "";
                var isWorker = path.Equals("/peck/sw.js", StringComparison.OrdinalIgnoreCase);
                var isPage = path.StartsWith("/peck", StringComparison.OrdinalIgnoreCase) && !isWorker
                    && (path.EndsWith("/index.html", StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(path.TrimEnd('/')).Contains('.'));
                if (number == 1 || context.Request.Method != "GET" || (!isWorker && !isPage))
                {
                    await pass(context);
                    return;
                }

                // A conditional read would be answered with nothing to change.
                foreach (var header in new[] { "If-None-Match", "If-Modified-Since", "Range", "Accept-Encoding" })
                    context.Request.Headers.Remove(header);

                var original = context.Response.Body;
                using var buffer = new MemoryStream();
                context.Response.Body = buffer;
                try
                {
                    await pass(context);
                }
                finally
                {
                    context.Response.Body = original;
                }

                var body = buffer.ToArray();
                if (context.Response.StatusCode == StatusCodes.Status200OK && body.Length > 0)
                {
                    var text = Encoding.UTF8.GetString(body);
                    text = isWorker
                        ? CacheName.Replace(text, $"'peck-keep-{number:D16}'") + $"\n// build {number}\n"
                        : text.Replace("</head>", $"<meta name=\"peck-build\" content=\"{number}\"></head>", StringComparison.Ordinal);
                    body = Encoding.UTF8.GetBytes(text);
                    context.Response.Headers.Remove("ETag");
                    context.Response.Headers.Remove("Last-Modified");
                }

                context.Response.ContentLength = body.Length;
                await original.WriteAsync(body);
            });
            next(app);
        };
    }
}
