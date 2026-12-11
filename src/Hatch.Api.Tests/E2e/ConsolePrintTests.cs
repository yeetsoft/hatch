using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3211's <c>&gt;print</c> command, driven on the real app: it is found by
/// <c>&gt;print</c> and <c>&gt;print page</c>, taking it closes the console, and
/// the print dialog opens once, after the console has gone from the page, so
/// the printed page never shows it. A headless browser draws no print dialog,
/// so <c>window.print</c> is stubbed to record each call and whether the console
/// was in the page at that moment.
///
/// <para>Desktop in Chromium, and the phone profile in WebKit.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class ConsolePrintTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Options = ".hatch-omni [role=option]";

    /// <summary>Records each call: the console's own element count, and whether focus was inside it.</summary>
    private const string PrintStub = """
        window.__prints = [];
        window.print = () => {
          window.__prints.push({
            omni: document.querySelectorAll('.hatch-omni').length,
            focusInOmni: !!(document.activeElement && document.activeElement.closest('.hatch-omni')),
          });
        };
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Desktop_PrintThisPage() => await RunAsync("desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Phone_PrintThisPage()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        await RunAsync("phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string where, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness($"ConsolePrint-{where}");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/plan", context => context.AddInitScriptAsync(PrintStub));
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;

            foreach (var query in new[] { ">print", ">print page" })
            {
                await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
                await harness.WaitForVisibleAsync(deadline, Prompt);
                await deadline.BoundAsync($"typing {query}", () => page.Locator(Prompt).FillAsync(query));
                Assert.Equal(
                    ["Print this page"],
                    await deadline.BoundAsync("reading the commands", () => page.Locator($"{Options} .hatch-omni-title").AllInnerTextsAsync()));
                output.WriteLine($"{query}: " + await harness.ScreenshotAsync(deadline, query == ">print" ? "print" : "print-page"));

                await deadline.BoundAsync("running Print this page", () => page.Keyboard.PressAsync("Enter"));
                await harness.WaitForHiddenAsync(deadline, ".hatch-omni");
            }

            // One call per run, each with the console already off the page.
            await deadline.BoundAsync("waiting for the print dialog", () => page.WaitForFunctionAsync("window.__prints.length === 2"));
            var prints = await deadline.BoundAsync("reading the print calls", () => page.EvaluateAsync<int[]>("window.__prints.map(p => p.omni)"));
            Assert.Equal([0, 0], prints);
            var focus = await deadline.BoundAsync("reading focus", () => page.EvaluateAsync<bool[]>("window.__prints.map(p => p.focusInOmni)"));
            Assert.Equal([false, false], focus);

            // Nothing prints again on its own.
            await deadline.BoundAsync("letting a frame pass", () => page.EvaluateAsync("new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))"));
            Assert.Equal(2, await deadline.BoundAsync("counting the print calls", () => page.EvaluateAsync<int>("window.__prints.length")));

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
