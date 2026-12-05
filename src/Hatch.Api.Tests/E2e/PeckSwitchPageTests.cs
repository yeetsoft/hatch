using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3018: the Settings page's Peck card, rendered by a real browser for an
/// admin and for a person who is not one, from stubbed settings and a stubbed
/// <c>/api/me</c>, at the desktop viewport and on the <c>iPhone 14 Pro</c>
/// profile. Then the switch pressed for real, with the wall off: Peck's address
/// is not found while it is off, and its page draws once it is back on.
///
/// <para>Each screenshot is taken before the assertions it illustrates, so a
/// failing case still leaves its picture.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckSwitchPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string CardHeading = "h2.hatch-section-title:text-is(\"Peck\")";
    private const string Switch = "Peck is on";
    private const string OnlyAnAdmin = "Only an admin can change this.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly HatchSettingsDto On =
        new("", false, "", "", "", null, null, true, new("unset", "unset", "unset"), PeckEnabled: true);

    private static readonly MeDto Admin = new("person", "Admin", "admin", true, true, false);
    private static readonly MeDto User = new("person", "Operator", "user", true, true, false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAdminHasTheSwitch_AtTheDesktopProfile() => AnAdminAsync("PeckSwitchAdminDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAdminHasTheSwitch_AtThePhoneProfile() =>
        AnAdminAsync("PeckSwitchAdminPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnotherPersonIsToldWhichWayItIsSet_AtTheDesktopProfile() => AUserAsync("PeckSwitchUserDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnotherPersonIsToldWhichWayItIsSet_AtThePhoneProfile() =>
        AUserAsync("PeckSwitchUserPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task PressingTheSwitch_TakesPeckAwayAndBringsItBack() =>
        RunAsync("PeckSwitchReal", null, null, null, async (harness, deadline) =>
        {
            var page = harness.Page!;
            var box = page.GetByLabel(Switch);

            await deadline.BoundAsync("turning Peck off", () => box.ClickAsync());
            await deadline.BoundAsync("waiting for off to be saved", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            await deadline.BoundAsync("waiting for the save to settle", () => Assertions.Expect(box).ToBeEnabledAsync());
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, "peck-switch-off")}");

            // Asked beside the page rather than by navigating to it: Chromium fails a
            // navigation to an empty 404 instead of drawing it.
            await AssertPeckAnswersAsync(deadline, page, 404);

            await deadline.BoundAsync("reloading Settings", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, CardHeading);
            await deadline.BoundAsync("finding it still off", () => Assertions.Expect(box).Not.ToBeCheckedAsync());

            await deadline.BoundAsync("turning Peck on", () => box.ClickAsync());
            await deadline.BoundAsync("waiting for on to be saved", () => Assertions.Expect(box).ToBeCheckedAsync());
            await deadline.BoundAsync("waiting for the save to settle", () => Assertions.Expect(box).ToBeEnabledAsync());

            await AssertPeckAnswersAsync(deadline, page, 200);
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, "h1:text-is(\"Peck\")");
            await harness.WaitForVisibleAsync(deadline, $".peck-name:text-is(\"{LocalCaller.DefaultName}\")");
            output.WriteLine($"screenshot: {await harness.FullPageScreenshotAsync(deadline, "peck-switch-back-on")}");
        });

    /// <summary>The page, the manifest and an icon of the built bundle, each answering <paramref name="status"/>.</summary>
    private static async Task AssertPeckAnswersAsync(Deadline deadline, IPage page, int status)
    {
        foreach (var address in new[] { "/peck/", "/peck/manifest.webmanifest", "/peck/icons/icon-192.png" })
        {
            var response = await deadline.BoundAsync($"reading {address}", () => page.APIRequest.GetAsync(address));
            Assert.True(response.Status == status, $"{address} answered {response.Status}, not {status}");
        }
    }

    private Task AnAdminAsync(string name, string profileName, DeviceProfile? profile)
    {
        var sent = new List<string>();
        return RunAsync(name, profile, Admin, sent, async (harness, deadline) =>
        {
            var page = harness.Page!;
            var box = page.GetByLabel(Switch);

            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"peck-card-admin-{profileName}")}");
            Assert.True(await deadline.BoundAsync("reading the switch", () => box.IsCheckedAsync()), "the switch is not checked");
            Assert.Equal(0, await deadline.BoundAsync("looking for the read-only words", () => page.GetByText(OnlyAnAdmin).CountAsync()));

            await deadline.BoundAsync("pressing the switch", () => box.ClickAsync());
            await deadline.BoundAsync("waiting for the answer", () => Assertions.Expect(box).Not.ToBeCheckedAsync());
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"peck-card-admin-{profileName}-off")}");

            string body;
            lock (sent) body = Assert.Single(sent);
            output.WriteLine($"the page sent {body}");
            Assert.Equal("""{"peckEnabled":false}""", body);
        });
    }

    private Task AUserAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, User, [], async (harness, deadline) =>
        {
            var page = harness.Page!;

            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"peck-card-user-{profileName}")}");
            await harness.WaitForVisibleAsync(deadline, "p:text-is(\"Peck is on.\")");
            await harness.WaitForVisibleAsync(deadline, $"p:text-is(\"{OnlyAnAdmin}\")");
            Assert.Equal(0, await deadline.BoundAsync("counting switches", () => page.GetByLabel(Switch).CountAsync()));
        });

    /// <summary>
    /// Opens Settings and waits for the Peck card. With <paramref name="me"/>
    /// the settings and the caller are stubbed, and what the page writes is kept
    /// in <paramref name="sent"/>; without, the real host answers, wall off.
    /// </summary>
    private async Task RunAsync(
        string name, DeviceProfile? profile, MeDto? me, List<string>? sent, Func<E2eHarness, Deadline, Task> check)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            foreach (var index in new[] { E2eHarness.BundleIndex(), E2eHarness.PeckBundleIndex() })
            {
                Assert.True(File.Exists(index), $"{index} is missing: build the SPAs first (`make test-e2e`).");
            }

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/settings", me is null ? null : context => Stub(context, me, sent!));
            await harness.WaitForVisibleAsync(deadline, CardHeading);

            // A user's page settles into read-only only once /api/me has answered.
            if (me == User) await harness.WaitForVisibleAsync(deadline, $"p:text-is(\"{OnlyAnAdmin}\")");

            // The card sits below the first screenful, and a screenshot is the viewport only; evaluated for
            // SettingsTokenBudgetTests' reason.
            await deadline.BoundAsync("scrolling the card into view", () =>
                harness.Page!.Locator(CardHeading).EvaluateAsync("heading => heading.scrollIntoView({ block: 'center' })"));

            await check(harness, deadline);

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

    /// <summary>The settings read answers <see cref="On"/>, and a write answers whatever way it was asked to switch.</summary>
    private static async Task Stub(IBrowserContext context, MeDto me, List<string> sent)
    {
        await context.RouteAsync("**/api/settings", route =>
        {
            var answer = On;
            if (route.Request.Method == "PUT")
            {
                var body = route.Request.PostData ?? "";
                lock (sent) sent.Add(body);
                answer = On with { PeckEnabled = JsonDocument.Parse(body).RootElement.GetProperty("peckEnabled").GetBoolean() };
            }

            return route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(answer, Web) });
        });

        await context.RouteAsync("**/api/me", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(me, Web),
        }));
    }
}
