using System.Net.Http.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3212's print chord, driven on the real app: Ctrl+P and ⌘P open the console
/// where <c>/</c> would, from a text box too, and the browser's print dialog does
/// not open; pressed again they close the console and print once, with the console
/// already off the page; under the New issue dialog the console stays
/// shut and the keystroke is left to the browser, which prints. A headless browser
/// draws no print dialog and runs no browser chord, so <c>window.print</c> is
/// stubbed to record each call and whether the console was in the page at that
/// moment, and "left to the browser" is read as the keystroke not being
/// default-prevented.
///
/// <para>On a Mac, Ctrl+P in a text field is the caret key and is left alone,
/// the console's own prompt included. The platform cannot be set here, so the
/// steps that press Ctrl+P in a field are skipped where the browser reports a Mac;
/// the unit tests cover the rule itself.</para>
///
/// <para>Desktop in Chromium, and the phone profile in WebKit.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class ConsolePrintShortcutTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Footer = ".hatch-omni-keys";
    private const string SearchBox = "input[aria-label=\"Search the board\"]";
    private const string NewIssueTitle = ".hatch-modal__panel input:focus";

    /// <summary>
    /// Records each call: the console's own element count. And, from a listener
    /// on the window, which runs after every one the app has, whether the last
    /// keystroke was left to the browser (not default-prevented).
    /// </summary>
    private const string PrintStub = """
        window.__prints = [];
        window.__lastKeyPrevented = null;
        window.addEventListener('keydown', (e) => { window.__lastKeyPrevented = e.defaultPrevented; });
        window.print = () => {
          window.__prints.push({ omni: document.querySelectorAll('.hatch-omni').length });
        };
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Desktop_PrintChordOpensTheConsoleAndPrints() => await RunAsync("desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Phone_PrintChordOpensTheConsoleAndPrints()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        await RunAsync("phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string where, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness($"ConsolePrintShortcut-{where}");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // A project, so the board can file an issue and `c` opens its dialog.
            using (var http = new HttpClient { BaseAddress = new Uri(baseUrl) })
            {
                using var created = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("PRNT", "Print Keys"));
                Assert.True(created.IsSuccessStatusCode, $"POST /api/projects answered {(int)created.StatusCode}");
            }

            await harness.OpenAsync(deadline, baseUrl, "/", context => context.AddInitScriptAsync(PrintStub));
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;

            var platform = await deadline.BoundAsync("reading the platform", () => page.EvaluateAsync<string>("navigator.userAgentData?.platform ?? navigator.platform"));
            var mac = System.Text.RegularExpressions.Regex.IsMatch(platform, "mac|iphone|ipad", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var label = mac ? "⌘P" : "Ctrl+P";
            output.WriteLine($"platform {platform}, label {label}");

            var printed = 0;
            foreach (var chord in new[] { "Control+P", "Meta+P" })
            {
                // Where the browser says Mac, Ctrl+P in a field is the caret key, and so is the console's own prompt.
                var leftToTheField = mac && chord == "Control+P";

                // 1. Where / would open it, the chord does, and nothing prints.
                await deadline.BoundAsync($"opening the console with {chord}", () => page.Keyboard.PressAsync(chord));
                await harness.WaitForVisibleAsync(deadline, Prompt);
                Assert.Equal(printed, await Prints(page, deadline));
                var footer = await deadline.BoundAsync("reading the footer", () => page.Locator(Footer).InnerTextAsync());
                Assert.Contains($"{label} print", footer);
                output.WriteLine($"{chord}: " + await harness.ScreenshotAsync(deadline, $"{where}-{chord.Replace("+", "-")}-footer"));

                // 2. Again: closed, and printed once, with the console off the page.
                if (leftToTheField)
                {
                    await deadline.BoundAsync("leaving the console", () => page.Keyboard.PressAsync("Escape"));
                }
                else
                {
                    await deadline.BoundAsync($"printing with {chord}", () => page.Keyboard.PressAsync(chord));
                    await harness.WaitForHiddenAsync(deadline, ".hatch-omni");
                    printed++;
                    await deadline.BoundAsync("waiting for the print dialog", () => page.WaitForFunctionAsync($"window.__prints.length === {printed}"));
                    Assert.Equal(0, await deadline.BoundAsync("reading the print call", () => page.EvaluateAsync<int>("window.__prints[window.__prints.length - 1].omni")));
                }

                await harness.WaitForHiddenAsync(deadline, ".hatch-omni");

                // 3. From a text box too (the phone's board has no search box to type in).
                if (where == "desktop" && !leftToTheField)
                {
                    await harness.ClickAsync(deadline, SearchBox);
                    await deadline.BoundAsync($"opening the console from a text box with {chord}", () => page.Keyboard.PressAsync(chord));
                    await harness.WaitForVisibleAsync(deadline, Prompt);
                    Assert.Equal(printed, await Prints(page, deadline));
                    await deadline.BoundAsync("leaving the console", () => page.Keyboard.PressAsync("Escape"));
                    await harness.WaitForHiddenAsync(deadline, ".hatch-omni");
                    await deadline.BoundAsync("leaving the box", () => page.Locator(SearchBox).BlurAsync());
                }

                // 4. Under the New issue dialog the console stays shut and the keystroke is the
                // browser's. Desktop only: the phone board opens that dialog by its button.
                if (where != "desktop") continue;
                await deadline.BoundAsync("pressing c", () => page.Keyboard.PressAsync("c"));
                await harness.WaitForVisibleAsync(deadline, NewIssueTitle);
                await deadline.BoundAsync($"pressing {chord} under the dialog", () => page.Keyboard.PressAsync(chord));
                Assert.False(await harness.IsVisibleAsync(deadline, ".hatch-omni"), $"{chord} opened the console over the New issue dialog.");
                // Left to the browser, whose own chord prints: the page neither stops it nor prints itself.
                Assert.False(
                    await deadline.BoundAsync("reading whether the key was stopped", () => page.EvaluateAsync<bool>("window.__lastKeyPrevented")),
                    $"{chord} under the New issue dialog was stopped, so the browser would not print.");
                Assert.Equal(printed, await Prints(page, deadline));

                await deadline.BoundAsync("closing the dialog", () => page.Keyboard.PressAsync("Escape"));
                await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel");
            }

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

    private static Task<int> Prints(IPage page, Deadline deadline) =>
        deadline.BoundAsync("counting the print calls", () => page.EvaluateAsync<int>("window.__prints.length"));
}
