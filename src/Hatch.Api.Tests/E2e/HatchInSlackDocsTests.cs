using Hatch.Api.Tests.Hatch;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3990's docs page, rendered: "A few minutes in Slack" on the Hatch in Slack page is drawn as a section with its
/// sub-sections, its sample thread is a code block that does not push the page sideways, and the links the section
/// makes to others on the page find their targets. Run at the desk profile in Chromium and at <c>iPhone 14 Pro</c> in
/// WebKit.
/// </summary>
public class HatchInSlackDocsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly string[] Sections =
    [
        "Starting a run", "An item", "Replying in a run", "Ending a run", "A sample thread", "When a press is refused", "With no app-level token",
    ];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_Renders_AtTheDeskProfile() => RunAsync("HatchInSlackDocsDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_Renders_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("HatchInSlackDocsPhone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, DeviceProfile? profile)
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

            await harness.OpenAsync(deadline, baseUrl, "/docs/hatch-in-slack#a-few-minutes-in-slack", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, "h2:text-is(\"A few minutes in Slack\")");

            // The section is a heading with its sub-sections after it, in order, before the progress report.
            var headings = await harness.EvaluateAsync<string[]>(
                deadline, "reading the headings after the section's own",
                """
                () => {
                  const name = h => h.textContent.trim().replace(/#$/, '');
                  const all = [...document.querySelectorAll('h2, h3')];
                  const at = all.findIndex(h => h.tagName === 'H2' && name(h) === 'A few minutes in Slack');
                  const rest = all.slice(at + 1);
                  const end = rest.findIndex(h => h.tagName === 'H2');
                  return rest.slice(0, end < 0 ? rest.length : end).map(name);
                }
                """);
            output.WriteLine("sub-sections: " + string.Join(" | ", headings));
            Assert.Equal(Sections, headings);

            // The sample thread is a block of code that holds the words a person reads, and scrolls itself.
            var sample = await harness.EvaluateAsync<string>(
                deadline, "reading the sample thread",
                """
                () => {
                  const h = [...document.querySelectorAll('h3')].find(h => h.textContent.trim().replace(/#$/, '') === 'A sample thread');
                  let node = h.nextElementSibling;
                  while (node && node.tagName !== 'PRE') node = node.nextElementSibling;
                  return node ? node.textContent : '';
                }
                """);
            Assert.Contains("I have five minutes", sample);
            Assert.Contains("Left for later.", sample);
            Assert.Contains("still wait on you", sample);

            // The links the section makes find their targets on the page.
            var missing = await harness.EvaluateAsync<string[]>(
                deadline, "checking the section's own links",
                """
                () => {
                  const h = [...document.querySelectorAll('h2')].find(h => h.textContent.trim().replace(/#$/, '') === 'A few minutes in Slack');
                  const links = [];
                  for (let n = h.nextElementSibling; n && n.tagName !== 'H2'; n = n.nextElementSibling)
                    n.querySelectorAll('a[href*="#"]').forEach(a => links.push(a.getAttribute('href')));
                  return links.map(l => l.slice(l.indexOf('#') + 1)).filter(id => id && !document.getElementById(id));
                }
                """);
            Assert.Empty(missing);

            // Nothing scrolls the page sideways: the code block carries its own overflow.
            var overflow = await harness.EvaluateAsync<double>(
                deadline, "measuring sideways overflow",
                "() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            output.WriteLine($"sideways overflow: {overflow}");
            Assert.True(overflow <= 0.5, $"the page scrolls sideways by {overflow}px");

            await harness.EvaluateAsync<bool>(
                deadline, "scrolling to the section heading",
                "() => { [...document.querySelectorAll('h2')].find(h => h.textContent.trim().replace(/#$/, '') === 'A few minutes in Slack').scrollIntoView(); return true; }");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "docs-a-few-minutes-in-slack"));

            await harness.EvaluateAsync<bool>(
                deadline, "scrolling to the sample",
                "() => { [...document.querySelectorAll('h3')].find(h => h.textContent.trim().replace(/#$/, '') === 'A sample thread').scrollIntoView(); return true; }");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "docs-sample-thread"));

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
