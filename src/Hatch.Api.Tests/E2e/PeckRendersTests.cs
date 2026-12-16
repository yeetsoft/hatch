using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3013's acceptance, rendered: <c>/peck/</c> draws Peck's own page, saying
/// its name and the person's, and a deep link to a list under it still draws
/// that screen (HA-3022) after a hard refresh - the worker serves the one
/// page for any path under <c>/peck/</c>, and the route inside it reads the
/// one Peck was reloaded at. The wall is off, so the person is the one at the
/// machine. Run at the desktop viewport in Chromium and at the <c>iPhone 14
/// Pro</c> profile in WebKit.
///
/// <para>HA-3017's: the first screen wears Peck's own look, and is shot in the device's light and dark settings.</para>
///
/// <para>HA-3016's too: the built page names an install manifest and icons, and
/// every one of them is served under <c>/peck/</c>. Whether a browser then
/// offers the install is not something a headless one shows.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckRendersTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "h1:text-is(\"Peck\")";

    private const string SignIn = "a:text-is(\"Sign in\")";

    /// <summary>HA-3017: the first screen's headline, and its one accent button.</summary>
    private const string Headline = "h2.peck-headline:text-is(\"This Hatch has Peck.\")";

    private const string AccentButton = "a.peck-button:text-is(\"See what's next for Peck\")";

    private static readonly string Name = $".peck-name:text-is(\"{LocalCaller.DefaultName}\")";

    /// <summary>HA-3022: the list route's own masthead, with no name on it.</summary>
    private const string TodayHeading = "h1:text-is(\"Today\")";

    /// <summary>A key that is no list on the phone.</summary>
    private const string NoSuchList = ".peck-list-notice";

    /// <summary>
    /// Runs in the page: fetches what the page's own head links, and every icon
    /// its manifest names. The type is read beside the status because a missing
    /// file under the mount can still answer 200, with Peck's page.
    /// </summary>
    private const string FetchInstallFilesScript = """
        async () => {
          const href = (rel) => document.querySelector(`link[rel="${rel}"]`)?.getAttribute('href') ?? `no ${rel} link`;
          const manifest = href('manifest');
          const icons = (await (await fetch(manifest)).json()).icons.map((icon) => icon.src);
          return Promise.all([manifest, href('icon'), href('apple-touch-icon'), ...icons].map(async (url) => {
            const response = await fetch(url);
            return { url, status: response.status, type: (response.headers.get('content-type') ?? '').split(';')[0] };
          }));
        }
        """;

    private static readonly (string Url, string Type)[] InstallFiles =
    [
        ("/peck/manifest.webmanifest", "application/manifest+json"),
        ("/peck/favicon.svg", "image/svg+xml"),
        ("/peck/icons/apple-touch-icon.png", "image/png"),
        ("/peck/icons/icon-192.png", "image/png"),
        ("/peck/icons/icon-512.png", "image/png"),
        ("/peck/icons/icon-512-maskable.png", "image/png"),
    ];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_RendersAtTheDesktopProfile() => RunAsync("PeckDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_RendersAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("PeckPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    /// <summary>With the wall off, an install that has somebody enrolled no longer calls an unsigned browser the person at the machine.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_OffersSignIn_ToABrowserHatchCannotName()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckSignIn");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            AssertPeckIsBuilt();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("enrolling a person", () => EnrolAsync(harness));

            await harness.OpenAsync(deadline, baseUrl, "/peck/lists/FERN");
            await harness.WaitForVisibleAsync(deadline, SignIn);
            Assert.False(await harness.IsVisibleAsync(deadline, ".peck-name"));
            Assert.Equal(
                "/auth/?r=%2Fpeck%2Flists%2FFERN",
                await harness.EvaluateOnAsync<string>(deadline, "reading the link", SignIn, "(link) => link.getAttribute('href')"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "peck-sign-in")}");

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
    /// What Chromium itself makes of the manifest. Its installability errors are
    /// written out and not asserted: a headless browser makes no install offer.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_HasAManifestChromiumReads()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckManifest");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            AssertPeckIsBuilt();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);
            var session = await harness.NewCdpSessionAsync(deadline);

            var read = await deadline.BoundAsync("reading the manifest", () => session.SendAsync("Page.getAppManifest"));
            var manifest = read!.Value;
            output.WriteLine($"manifest: {manifest.GetProperty("url")} errors: {manifest.GetProperty("errors")}");
            Assert.EndsWith("/peck/manifest.webmanifest", manifest.GetProperty("url").GetString());
            Assert.Empty(manifest.GetProperty("errors").EnumerateArray());

            var installability = await deadline.BoundAsync("reading the installability errors", () => session.SendAsync("Page.getInstallabilityErrors"));
            output.WriteLine($"installability: {installability}");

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

    private async Task AssertInstallFilesAreServedAsync(E2eHarness harness, Deadline deadline, string profileName)
    {
        var fetched = await harness.EvaluateAsync<JsonElement>(deadline, "fetching the install files", FetchInstallFilesScript);
        output.WriteLine($"{profileName} install files: {fetched}");

        var answers = fetched.EnumerateArray()
            .Select(f => (f.GetProperty("url").GetString()!, f.GetProperty("status").GetInt32(), f.GetProperty("type").GetString()!))
            .ToArray();
        Assert.Equal(InstallFiles.Select(f => (f.Url, 200, f.Type)).ToArray(), answers);
    }

    private static async Task EnrolAsync(E2eHarness harness)
    {
        using var scope = harness.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        db.People.Add(new EfPerson { Name = "somebody enrolled", Role = PersonRole.User, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            AssertPeckIsBuilt();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, Name);
            await harness.WaitForVisibleAsync(deadline, Headline);
            await harness.WaitForVisibleAsync(deadline, AccentButton);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-{profileName}")}");
            await deadline.BoundAsync("dark scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-{profileName}-dark")}");
            await deadline.BoundAsync("light scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await AssertInstallFilesAreServedAsync(harness, deadline, profileName);

            await harness.GoToAsync(deadline, "/peck/lists/FERN");
            await deadline.BoundAsync("reloading the deep link", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, TodayHeading);
            await harness.WaitForVisibleAsync(deadline, NoSuchList);
            Assert.EndsWith("/peck/lists/FERN", harness.Page!.Url);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-{profileName}-deep-link")}");

            // The deep link is opened and then reloaded, and each navigation aborts the refresh the page before it started: WebKit reports that as an access-control failure, which the app already catches.
            harness.AssertNoPageErrors("due to access control checks");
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
}
