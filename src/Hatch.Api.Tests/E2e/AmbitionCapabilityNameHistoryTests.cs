using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2875's History line, rendered: naming a capability, clearing its name
/// and editing its words together with its name each show on the ambition's
/// History as one line. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit, where nothing may scroll sideways.
///
/// <para>Everything is filed over plain HTTP, the way any caller files it with
/// the wall off.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionCapabilityNameHistoryTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;


    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheHistory_RendersTheNameLines_AtTheDesktopProfile() => RunAsync("AmbitionCapabilityNameDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheHistory_RendersTheNameLines_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("AmbitionCapabilityNamePhone", "phone", DeviceProfile.IPhone14Pro);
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
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var ambition = await deadline.BoundAsync("filing the ambition and naming its capabilities", () => FileAmbitionAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{ambition}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await harness.EvaluateAsync<bool>(deadline, "opening the History section", """
                () => {
                  const section = [...document.querySelectorAll('details.hatch-issue-section')]
                    .find((d) => d.querySelector(':scope > summary')?.textContent.startsWith('History'));
                  if (section) section.open = true;
                  return !!section;
                }
                """);
            await harness.WaitForVisibleAsync(deadline, "ul.hatch-events .hatch-event");

            var measured = await harness.EvaluateAsync<JsonElement>(deadline, "reading the History lines", """
                () => {
                  const section = [...document.querySelectorAll('details.hatch-issue-section')]
                    .find((d) => d.querySelector(':scope > summary')?.textContent.startsWith('History'));
                  section?.scrollIntoView({ block: 'start' });
                  return {
                    lines: section ? [...section.querySelectorAll('.hatch-event')].map((e) => e.textContent) : [],
                    innerWidth: window.innerWidth,
                    scrollWidth: document.documentElement.scrollWidth,
                  };
                }
                """);
            output.WriteLine($"{profileName} /issues/{ambition} history: {measured}");

            var lines = measured.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!).ToList();
            Assert.Contains(lines, l => l.Contains("capability named") && l.Contains("#1: named \"Orders by phone\""));
            Assert.Contains(lines, l => l.Contains("capability named") && l.Contains("#2: name cleared"));
            Assert.Contains(lines, l => l.Contains("capability edited") && l.Contains("#1: statement and name changed, now Partners can order by phone"));

            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"capability-name-history-{profileName}")}");

            Assert.True(
                measured.GetProperty("scrollWidth").GetDouble() <= measured.GetProperty("innerWidth").GetDouble() + Tolerance,
                $"the page scrolls sideways{(profile is not null ? " on the phone" : "")}: {measured}");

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
    /// An ambition with two capabilities: the first is named, then edited with a
    /// new name in the same write; the second is named, then has its name cleared.
    /// </summary>
    private static async Task<string> FileAmbitionAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NMH", "NMH"));
        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "ambition", "Ordering without a phone call", null, null, null, null));

        var first = await PostAsync<CapabilityCreateRequest, CapabilityDto>(
            http, $"/api/issues/{ambition.Key}/capabilities", new("Partners can order", "Place one as a partner"));
        var second = await PostAsync<CapabilityCreateRequest, CapabilityDto>(
            http, $"/api/issues/{ambition.Key}/capabilities", new("An order is confirmed within a minute", "Time one"));

        await PatchAsync(http, $"/api/issues/{ambition.Key}/capabilities/{first.Id}", new CapabilityPatchRequest(Name: "Orders by phone"));
        await PatchAsync(http, $"/api/issues/{ambition.Key}/capabilities/{second.Id}", new CapabilityPatchRequest(Name: "Quick confirmation"));
        await PatchAsync(http, $"/api/issues/{ambition.Key}/capabilities/{second.Id}", new CapabilityPatchRequest(Name: ""));
        await PatchAsync(
            http, $"/api/issues/{ambition.Key}/capabilities/{first.Id}",
            new CapabilityPatchRequest("Partners can order by phone", null, "Phone orders"));

        return ambition.Key;
    }

    private static async Task PatchAsync<TRequest>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PatchAsync(path, JsonContent.Create(body, options: Web));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PATCH {path} answered {(int)response.StatusCode}: {text}");
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
