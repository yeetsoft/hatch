using Hatch.Api.Tests.Hatch;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4014's docs section, rendered: "Proposals from the Chief of Staiff" on the Hatch in Slack page is drawn as a section
/// with its sub-sections, its two samples are code blocks that do not push the page sideways, and the links the section
/// makes to others find their targets. Run at the desk profile in Chromium and at <c>iPhone 14 Pro</c> in WebKit.
/// </summary>
public class PartProposalsDocsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Heading = "Proposals from the Chief of Staiff";

    private static readonly string[] Sections = ["Where it goes", "What a press does", "What it did alone"];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_Renders_AtTheDeskProfile() => RunAsync("PartProposalsDocsDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_Renders_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("PartProposalsDocsPhone", DeviceProfile.IPhone14Pro);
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

            await harness.OpenAsync(deadline, baseUrl, "/docs/hatch-in-slack#proposals-from-the-chief-of-staiff", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, $"h2:text-is(\"{Heading}\")");

            // The section is a heading with its sub-sections after it, in order, before the next section.
            var headings = await harness.EvaluateAsync<string[]>(
                deadline, "reading the headings after the section's own",
                """
                () => {
                  const name = h => h.textContent.trim().replace(/#$/, '');
                  const all = [...document.querySelectorAll('h2, h3')];
                  const at = all.findIndex(h => h.tagName === 'H2' && name(h) === 'Proposals from the Chief of Staiff');
                  const rest = all.slice(at + 1);
                  const end = rest.findIndex(h => h.tagName === 'H2');
                  return rest.slice(0, end < 0 ? rest.length : end).map(name);
                }
                """);
            output.WriteLine("sub-sections: " + string.Join(" | ", headings));
            Assert.Equal(Sections, headings);

            // Each sample is a block of code holding the words a person reads.
            var samples = await harness.EvaluateAsync<string[]>(
                deadline, "reading the section's samples",
                """
                () => {
                  const h = [...document.querySelectorAll('h2')].find(h => h.textContent.trim().replace(/#$/, '') === 'Proposals from the Chief of Staiff');
                  const found = [];
                  for (let n = h.nextElementSibling; n && n.tagName !== 'H2'; n = n.nextElementSibling)
                    (n.tagName === 'PRE' ? [n] : [...n.querySelectorAll('pre')]).forEach(p => found.push(p.textContent));
                  return found;
                }
                """);
            Assert.Equal(2, samples.Length);
            Assert.Contains("[Set as human work]  [No]", samples[0]);
            Assert.Contains("[Undo]", samples[1]);

            // The links the section makes to its own page find their targets; a link to another page is the links test's.
            var missing = await harness.EvaluateAsync<string[]>(
                deadline, "checking the section's own links",
                """
                () => {
                  const h = [...document.querySelectorAll('h2')].find(h => h.textContent.trim().replace(/#$/, '') === 'Proposals from the Chief of Staiff');
                  const links = [];
                  for (let n = h.nextElementSibling; n && n.tagName !== 'H2'; n = n.nextElementSibling)
                    n.querySelectorAll('a[href^="#"]').forEach(a => links.push(a.getAttribute('href')));
                  return links.map(l => l.slice(l.indexOf('#') + 1)).filter(id => id && !document.getElementById(id));
                }
                """);
            Assert.Empty(missing);

            // Nothing scrolls the page sideways: a code block carries its own overflow.
            var overflow = await harness.EvaluateAsync<double>(
                deadline, "measuring sideways overflow",
                "() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            output.WriteLine($"sideways overflow: {overflow}");
            Assert.True(overflow <= 0.5, $"the page scrolls sideways by {overflow}px");

            await harness.EvaluateAsync<bool>(
                deadline, "scrolling to the section heading",
                "() => { [...document.querySelectorAll('h2')].find(h => h.textContent.trim().replace(/#$/, '') === 'Proposals from the Chief of Staiff').scrollIntoView(); return true; }");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "docs-proposals-from-the-chief-of-staiff"));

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
