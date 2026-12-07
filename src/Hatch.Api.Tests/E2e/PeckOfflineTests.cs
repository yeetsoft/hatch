using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3053's acceptance, in a real browser: Peck opens with no signal, and
/// stands down when Hatch turns it off.
///
/// <para>The worker never claims the page that registered it, so the first load
/// is never controlled, and Chromium does not take a reload of that page to the
/// worker. The real test is going offline and opening Peck by a navigation, then
/// reloading the page the worker drew. "Offline"
/// is the browser context's own switch, and whether it reaches the worker's own
/// fetch as well as the page's is not something to take on trust: the host
/// counts the requests it receives under <c>/peck/</c>, and none may arrive
/// once the case is offline, bar the browser's own check of the worker script
/// for a new version, which the offline switch does not stop (see
/// <c>PeckRequestCounter</c>). That count is also what decides WebKit. If its
/// offline emulation lets the worker through, the case is skipped, and says so
/// with the number it saw. Playwright's WebKit has so far not got that far: it
/// raises an internal error on the first offline navigation, and the case is
/// skipped on that exact error, saying so.</para>
///
/// <para>The person's name is not asserted offline: the page reads
/// <c>/api/me</c>, which fails with no signal, and shows its error state.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckOfflineTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "h1:text-is(\"Peck\")";

    private const string NoSignal = "p:text-is(\"Couldn't reach Hatch.\")";

    private const string CardHeading = "h2.hatch-section-title:text-is(\"Peck\")";

    private const string Switch = "Peck is on";

    /// <summary>HA-3022: the list route's own masthead, with no name on it.</summary>
    private const string TodayHeading = "h1:text-is(\"Today\")";

    /// <summary>A key that is no list on the phone.</summary>
    private const string NoSuchList = ".peck-list-notice";

    /// <summary>What Playwright's WebKit answers a navigation made with the context offline.</summary>
    private const string WebKitCannotGoOffline = "WebKit encountered an internal error";

    private static readonly string Name =$".peck-name:text-is(\"{LocalCaller.DefaultName}\")";

    /// <summary>
    /// Runs in the page: resolves once Peck's worker is active and has kept its
    /// files, as one <c>peck-keep-*</c> cache, with the page's own fonts settled
    /// so no request of the first load is still on its way. Polled, never slept on.
    /// </summary>
    private const string WorkerHasKeptItsFilesScript = """
        async () => {
          await document.fonts.ready;
          const registration = await navigator.serviceWorker.getRegistration('/peck/');
          if (registration?.active?.state !== 'activated') return false;
          const kept = (await caches.keys()).filter((key) => key.startsWith('peck-keep-'));
          return kept.length === 1;
        }
        """;

    /// <summary>Runs in the page: every font face the page declares, and whether it loaded.</summary>
    private const string FontFacesScript = """
        async () => {
          await document.fonts.ready;
          return [...document.fonts].map((face) => ({ family: face.family, status: face.status }));
        }
        """;

    /// <summary>
    /// Runs in the page: fetches the icon and the page's own favicon. The type is
    /// read beside the status because a file the worker lacks can still answer
    /// 200 with Peck's page.
    /// </summary>
    private const string FetchIconsScript = """
        async () => Promise.all(['/peck/favicon.svg', '/peck/icons/icon-192.png'].map(async (url) => {
          const response = await fetch(url);
          return { url, status: response.status, type: (response.headers.get('content-type') ?? '').split(';')[0] };
        }))
        """;

    /// <summary>Runs in the page, back online on the board: what controls it, and where Peck's workers are registered.</summary>
    private const string RegistrationsScript = """
        async () => ({
          controlled: navigator.serviceWorker.controller !== null,
          scopes: (await navigator.serviceWorker.getRegistrations()).map((registration) => registration.scope),
        })
        """;

    /// <summary>Runs in the page: nothing of Peck is left behind.</summary>
    private const string PeckIsGoneScript = """
        async () =>
          (await navigator.serviceWorker.getRegistrations()).length === 0 &&
          (await caches.keys()).every((key) => !key.startsWith('peck-keep-'))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_OpensWithNoSignal_AtTheDesktopProfile() => OfflineAsync("PeckOfflineDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_OpensWithNoSignal_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return OfflineAsync("PeckOfflinePhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>Chromium only: Peck is registered, then turned off, and takes its worker and its files with it.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_StandsDown_WhenHatchTurnsItOff()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckStandDown");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            AssertPeckIsBuilt();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForFunctionAsync(deadline, "waiting for the worker to keep its files", WorkerHasKeptItsFilesScript);

            var page = harness.Page!;
            var box = page.GetByLabel(Switch);

            await harness.GoToAsync(deadline, "/settings");
            await harness.WaitForVisibleAsync(deadline, CardHeading);
            await deadline.BoundAsync("scrolling the card into view", () =>
                page.Locator(CardHeading).EvaluateAsync("heading => heading.scrollIntoView({ block: 'center' })"));

            await deadline.BoundAsync("turning Peck off", () => box.ClickAsync());
            await deadline.BoundAsync("waiting for off to be saved", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            await deadline.BoundAsync("waiting for the save to settle", () => Assertions.Expect(box).ToBeEnabledAsync());

            // The worker is still registered, so this load goes through it and meets Hatch's own 404. Chromium
            // fails a navigation to an empty 404 instead of drawing it, so the status is read from the response.
            int? navigated = null;
            void Record(object? _, IResponse response)
            {
                if (response.Request.IsNavigationRequest && response.Url.EndsWith("/peck/", StringComparison.Ordinal)) navigated = response.Status;
            }

            page.Response += Record;
            try
            {
                await deadline.BoundAsync("loading Peck with it off", async () =>
                {
                    try
                    {
                        await page.GotoAsync("/peck/");
                    }
                    catch (PlaywrightException e)
                    {
                        output.WriteLine($"the load of /peck/ failed, as an empty 404 does: {e.Message.Split('\n')[0]}");
                    }
                });
            }
            finally
            {
                page.Response -= Record;
            }

            output.WriteLine($"the navigation to /peck/ answered {navigated?.ToString() ?? "(no response event)"}");
            if (navigated is { } status) Assert.Equal(404, status);

            // An error page cannot run script, so ask from a page that can. The worker stands down after its
            // answer, inside waitUntil, so this is polled and never asserted at once.
            await harness.GoToAsync(deadline, "/settings");
            await harness.WaitForVisibleAsync(deadline, CardHeading);
            await harness.WaitForFunctionAsync(deadline, "waiting for Peck's worker and files to go", PeckIsGoneScript);

            var asked = await deadline.BoundAsync("reading /peck/", () => page.APIRequest.GetAsync("/peck/"));
            Assert.True(asked.Status == 404, $"/peck/ answered {asked.Status}, not 404");

            await deadline.BoundAsync("scrolling the card into view", () =>
                page.Locator(CardHeading).EvaluateAsync("heading => heading.scrollIntoView({ block: 'center' })"));
            await deadline.BoundAsync("finding it still off", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            await deadline.BoundAsync("turning Peck on", () => box.ClickAsync());
            await deadline.BoundAsync("waiting for on to be saved", () => Assertions.Expect(box).ToBeCheckedAsync());
            await deadline.BoundAsync("waiting for the save to settle", () => Assertions.Expect(box).ToBeEnabledAsync());

            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, Name);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "peck-stand-down-back-on")}");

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

    private static void AssertPeckIsBuilt() => Assert.True(
        File.Exists(E2eHarness.PeckBundleIndex()),
        $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

    private async Task OfflineAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var engine = profile?.Engine ?? "chromium";
        var counter = new PeckRequestCounter();
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            AssertPeckIsBuilt();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, services => services.AddSingleton<IStartupFilter>(counter));

            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);

            // Proves the count below can move at all: a filter that never ran would let "none arrived" pass.
            Assert.True(counter.Count > 0, "the host counted no request under /peck/ for the first load");

            // A worker is the point of this case, so a browser without one is said so, never passed over.
            var supported = await harness.EvaluateAsync<bool>(deadline, "asking for service workers", "() => 'serviceWorker' in navigator");
            Skip.IfNot(supported, $"{engine} has no navigator.serviceWorker here, so Peck has no worker to keep its files");

            await harness.WaitForFunctionAsync(deadline, "waiting for the worker to keep its files", WorkerHasKeptItsFilesScript);

            var before = counter.Count;
            var context = harness.Page!.Context;
            await deadline.BoundAsync("going offline", () => context.SetOfflineAsync(true));

            // Opened by a navigation, as from a home screen icon. A reload of the page that registered the
            // worker is not the test: Chromium does not take that reload to a worker that never claimed the
            // page, so it fails with no signal however good the worker is. The page this navigation draws
            // is the worker's, and reloading it is.
            try
            {
                await harness.GoToAsync(deadline, "/peck/");
            }
            catch (PlaywrightException e) when (engine == "webkit" && e.Message.Contains(WebKitCannotGoOffline, StringComparison.Ordinal))
            {
                // The one skip this case allows besides a missing worker API, and only for this engine and this
                // error: any other failure, and any failure in Chromium, is a failure.
                Skip.If(
                    true,
                    $"Playwright's WebKit cannot take a page offline here: navigating to /peck/ with the context offline raises \"{WebKitCannotGoOffline}\", " +
                    "after Peck's worker registered and kept its files. Chromium runs this case.");
            }

            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-offline-{profileName}")}");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, NoSignal);
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "asking who controls the page", "() => navigator.serviceWorker.controller !== null"),
                "the page Peck drew with no signal is not controlled by its worker");

            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, NoSignal);

            var faces = await harness.EvaluateAsync<JsonElement>(deadline, "reading the fonts", FontFacesScript);
            output.WriteLine($"{profileName} fonts offline: {faces}");
            Assert.Contains(faces.EnumerateArray(), face => face.GetProperty("status").GetString() == "loaded");

            var icons = await harness.EvaluateAsync<JsonElement>(deadline, "fetching the icons", FetchIconsScript);
            output.WriteLine($"{profileName} icons offline: {icons}");
            Assert.Equal(
                new[] { ("/peck/favicon.svg", 200, "image/svg+xml"), ("/peck/icons/icon-192.png", 200, "image/png") },
                icons.EnumerateArray()
                    .Select(i => (i.GetProperty("url").GetString()!, i.GetProperty("status").GetInt32(), i.GetProperty("type").GetString()!))
                    .ToArray());

            await harness.GoToAsync(deadline, "/peck/lists/FERN");
            await harness.WaitForVisibleAsync(deadline, TodayHeading);
            await harness.WaitForVisibleAsync(deadline, NoSuchList);
            Assert.EndsWith("/peck/lists/FERN", harness.Page!.Url);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-offline-{profileName}-deep-link")}");

            var whileOffline = counter.Count - before;

            await deadline.BoundAsync("coming back online", () => context.SetOfflineAsync(false));
            await harness.GoToAsync(deadline, "/");
            await harness.WaitForTopBarAsync(deadline);

            // Peck's worker takes Peck's pages and nothing else.
            var registrations = await harness.EvaluateAsync<JsonElement>(deadline, "reading the registrations", RegistrationsScript);
            output.WriteLine($"{profileName} on the board: {registrations}");
            Assert.False(registrations.GetProperty("controlled").GetBoolean(), "a worker controls the board");
            var scopes = registrations.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()!).ToArray();
            Assert.NotEmpty(scopes);
            Assert.All(scopes, scope => Assert.EndsWith("/peck/", scope));

            harness.AssertNoPageErrors();

            // Last, so that what this engine could still show is shown before a skip ends the case.
            output.WriteLine($"{profileName}: the host received {whileOffline} request(s) under /peck/ while the case was offline");
            if (engine == "webkit")
            {
                Skip.If(
                    whileOffline != 0,
                    $"WebKit's offline emulation does not reach the worker's own fetch: the host received {whileOffline} request(s) under /peck/ while offline, so the pages above could have come from the network");
            }

            Assert.True(
                whileOffline == 0,
                $"the host received {whileOffline} request(s) under /peck/ while the case was offline, so it was not offline for the worker's own fetch");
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
    /// Counts the requests whose path is under <c>/peck</c>, ahead of everything
    /// else in the host's pipeline, so nothing can answer one without it being counted.
    ///
    /// <para>One kind of request is left out: the browser's own check of the worker script for a
    /// new version, which carries <c>Service-Worker: script</c>. Peck asks for it with
    /// <c>registration.update()</c> (<c>apps/peck/src/lib/newVersion.ts</c>), and Chromium's offline
    /// switch does not stop it. It is not Peck's code reaching the network, and the files, fonts and
    /// icons are still served from the kept copy. Page code cannot set that header, so no other
    /// path can hide behind it.</para>
    /// </summary>
    private sealed class PeckRequestCounter : IStartupFilter
    {
        private int count;

        public int Count => Volatile.Read(ref count);

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pass) =>
            {
                var workerScriptCheck = string.Equals(context.Request.Headers["Service-Worker"], "script", StringComparison.OrdinalIgnoreCase);
                if (!workerScriptCheck && context.Request.Path.StartsWithSegments("/peck", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref count);
                return pass(context);
            });
            next(app);
        };
    }
}
