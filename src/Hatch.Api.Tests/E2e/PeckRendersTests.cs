using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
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

    private const string SignIn = "a:text-is(\"Sign in\")";

    private static readonly string Name = $".peck-name:text-is(\"{LocalCaller.DefaultName}\")";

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

    private static void AssertPeckIsBuilt() => Assert.True(
        File.Exists(E2eHarness.PeckBundleIndex()),
        $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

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
