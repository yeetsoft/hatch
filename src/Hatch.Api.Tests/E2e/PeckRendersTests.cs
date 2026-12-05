using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3013's acceptance, rendered: <c>/peck/</c> draws Peck's own page, saying
/// its name and the person's, and a deep link under it still does after a hard
/// refresh. The wall is off, so the person is the one at the machine. Run at
/// the desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in
/// WebKit.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckRendersTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "h1:text-is(\"Peck\")";

    private static readonly string Name = $".peck-name:text-is(\"{LocalCaller.DefaultName}\")";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_RendersAtTheDesktopProfile() => RunAsync("PeckDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_RendersAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("PeckPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, Name);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-{profileName}")}");

            await harness.GoToAsync(deadline, "/peck/lists/FERN");
            await deadline.BoundAsync("reloading the deep link", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Heading);
            await harness.WaitForVisibleAsync(deadline, Name);
            Assert.EndsWith("/peck/lists/FERN", harness.Page!.Url);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"peck-{profileName}-deep-link")}");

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
}
