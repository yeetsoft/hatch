using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2950's acceptance, rendered: with an attention answer carrying one
/// <c>UnelectedDrivers</c> entry, the control is lit rather than <c>Clear</c>
/// - the row is counted, as the backup row is - and the opened panel's Human
/// group shows an <em>Unelected drivers</em> section holding the row, linked to
/// the act's ticket and naming both runners and the last act. With the list
/// empty the section is not drawn at all. Run at the desktop viewport in
/// Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit.
///
/// <para>A scratch database has no runner acting off its election, so the
/// attention read is fulfilled with <c>page.RouteAsync</c>, serialised from the
/// real record so a renamed field breaks this build rather than the panel.
/// Every other route, and the bundle, is real. Each look is saved as a PNG
/// beside the case's other artifacts.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AttentionUnelectedDriversTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "Unelected drivers";

    private const string PanelSelector = ".hatch-attention-panel";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly UnelectedDriverDto Row = new(
        "E2E", "Aerie", "laptop:/work/aerie", "desk:/work/aerie", TrainActKinds.Merged, "E2E-12",
        DateTimeOffset.UtcNow.AddMinutes(-3), DateTimeOffset.UtcNow.AddMinutes(-15));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnUnelectedDriver_IsListedAndLightsTheControl_AtTheDesktopProfile() =>
        RunAsync("AttentionUnelectedDesktop", "desktop", null, unelected: true);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task NoUnelectedDriver_DrawsNoSection_AtTheDesktopProfile() =>
        RunAsync("AttentionNotUnelectedDesktop", "desktop", null, unelected: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnUnelectedDriver_IsListedAndLightsTheControl_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("AttentionUnelectedPhone", "phone", DeviceProfile.IPhone14Pro, unelected: true);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile, bool unelected)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/", context => StubAttention(context, unelected));
            await harness.WaitForTopBarAsync(deadline);

            if (unelected)
            {
                // Counted: the control is lit, and never reads Clear.
                await harness.WaitForVisibleAsync(deadline, $"{E2eHarness.AttentionSelector}.hatch-attention-asking");
                Assert.False(await harness.IsVisibleAsync(deadline, $"{E2eHarness.AttentionSelector} .hatch-attention-word:text-is(\"Clear\")"));
                await harness.ClickAsync(deadline, E2eHarness.AttentionSelector);
                await harness.WaitForVisibleAsync(deadline, $"{PanelSelector} h3:text-is(\"{Heading}\")");
                await harness.WaitForVisibleAsync(
                    deadline, $"{PanelSelector} a.hatch-attention-row[href$=\"/issues/{Row.IssueKey}\"]:has(.hatch-attention-key:text-is(\"{Row.IssueKey}\")):has(.hatch-attention-title:text-is(\"{Row.ProjectName}\")):has-text(\"{Row.Runner} has been acting on\"):has-text(\"{Row.ElectedRunner} is the elected driver\"):has-text(\"merged {Row.IssueKey}, \"):has-text(\" minutes ago\")");
            }
            else
            {
                await harness.WaitForVisibleAsync(deadline, $"{E2eHarness.AttentionSelector}.hatch-attention-rest .hatch-attention-word:text-is(\"Clear\")");
                await harness.ClickAsync(deadline, E2eHarness.AttentionSelector);
                // With nothing listed every Human section is empty, so HA-2193
                // folds the whole group behind its own heading button - open it first.
                await harness.ClickAsync(deadline, $"{PanelSelector} h2 button.hatch-attention-fold:text-is(\"Human\")");
                await harness.WaitForVisibleAsync(deadline, $"{PanelSelector} h3:has-text(\"Waiting on a runner\")");
                Assert.False(await harness.IsVisibleAsync(deadline, $"{PanelSelector} h3:text-is(\"{Heading}\")"));
            }

            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{(unelected ? "unelected" : "none")}-{profileName}")}");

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

    /// <summary>The attention read with the one unelected driver, or with every list empty.</summary>
    private static Task StubAttention(IBrowserContext context, bool unelected)
    {
        var attention = new AttentionDto(
            Reviews: [],
            InReviewWithoutPullRequest: 0,
            Questions: [],
            Conflicts: [],
            UnelectedDrivers: unelected ? [Row] : []);

        return context.RouteAsync("**/api/attention", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(attention, Web),
        }));
    }
}
