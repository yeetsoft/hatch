using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3786's acceptance, in a real browser: the Hatch mark in Peck's masthead
/// opens the board outside Peck's window while Peck is installed, and in the
/// same window in a plain tab. The driver is not installed, so the standalone
/// case says it is, with the init script <see cref="BoardOneLinePhoneTests"/>
/// uses. This proves the attributes only: what a phone does with them needs a phone.
/// </summary>
public class PeckHatchEntryTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 60;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Entry = ".peck-hatch-entry";

    private const string ReadEntryScript = """
        () => {
          const a = document.querySelector('.peck-hatch-entry');
          return { target: a.getAttribute('target'), rel: a.getAttribute('rel'), label: a.getAttribute('aria-label'), href: a.getAttribute('href') };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AnInstalledPeck_OpensTheBoardOutsideItsWindow()
    {
        var read = await ReadEntryAsync("PeckHatchEntryStandalone", standalone: true);

        Assert.Equal("_blank", read.GetProperty("target").GetString());
        Assert.Equal("noopener noreferrer", read.GetProperty("rel").GetString());
        Assert.Equal("Hatch, opens in the browser", read.GetProperty("label").GetString());
        Assert.Equal("/", read.GetProperty("href").GetString());
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task APlainTab_OpensTheBoardInTheSameWindow()
    {
        var read = await ReadEntryAsync("PeckHatchEntryPlain", standalone: false);

        Assert.Equal(JsonValueKind.Null, read.GetProperty("target").ValueKind);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("rel").ValueKind);
        Assert.Equal("Hatch", read.GetProperty("label").GetString());
        Assert.Equal("/", read.GetProperty("href").GetString());
    }

    private async Task<JsonElement> ReadEntryAsync(string name, bool standalone)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, "/peck/", async context =>
            {
                if (!standalone) return;
                await context.AddInitScriptAsync(
                    """
                    const real = window.matchMedia.bind(window);
                    window.matchMedia = (q) => q.includes('display-mode: standalone')
                      ? { matches: true, media: q, addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {} }
                      : real(q);
                    """);
            });
            await harness.WaitForVisibleAsync(deadline, Entry);

            var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the Hatch entry", ReadEntryScript, null);
            output.WriteLine($"entry: {read}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, standalone ? "peck-hatch-entry-standalone" : "peck-hatch-entry-plain")}");
            harness.AssertNoPageErrors();
            return read;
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
