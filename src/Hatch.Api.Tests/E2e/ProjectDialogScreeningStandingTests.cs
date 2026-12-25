using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The sentence under the owner's "Runners read pitches from outside" switch, rendered
/// in headless Chromium at 1280x800 against the real API serving the built bundle: where
/// a project's screening stands, the verdict's own words from
/// <c>GET /api/projects/screenings</c>. A project with screening off still shows it
/// while one of its own pitches is unread.
/// </summary>
public class ProjectDialogScreeningStandingTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string HintsScript =
        "(dialog, wording) => Array.from(dialog.querySelectorAll('p.hatch-section-hint')).filter(p => p.textContent.includes(wording)).map(p => p.textContent.trim()).join('|')";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheOwnersDialog_ShowsWhereScreeningStands_WhetherTheSwitchIsOnOrOff()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogScreeningStanding");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (outsideSentence, ownSentence) = await deadline.BoundAsync(
                "filing two projects, pitching both and turning one's screening off", () => FileProjectsAsync(baseUrl));
            output.WriteLine($"the API's sentences: {outsideSentence} / {ownSentence}");

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            foreach (var (key, expected) in new[] { ("SCS", outsideSentence), ("SCO", ownSentence) })
            {
                var dialog = $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";
                await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
                await harness.WaitForVisibleAsync(deadline, dialog);
                await harness.EvaluateOnAsync<bool>(
                    deadline, "scrolling the screening switch into view", dialog,
                    "(dialog) => { const label = Array.from(dialog.querySelectorAll('label')).find(l => l.textContent.includes('Runners read pitches from outside')); label.scrollIntoView({ block: 'center' }); return true; }");

                var read = await harness.EvaluateOnAsync<string>(deadline, $"reading the standing, {key}", dialog, HintsScript, $"{key}: ");
                output.WriteLine($"--- {key}: \"{read}\"");
                await harness.ScreenshotAsync(deadline, $"screening-standing-{key}");
                if (read != expected)
                    violations.Add($"{key}: expected \"{expected}\", read \"{read}\"");

                await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Cancel\")");
            }

            Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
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

    /// <summary>Files SCS with an outside pitch unread and SCO with screening off and an own pitch unread, and returns the sentence the API gives each.</summary>
    private static async Task<(string Outside, string Own)> FileProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        foreach (var key in new[] { "SCS", "SCO" })
        {
            using var created = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
            Assert.True(created.IsSuccessStatusCode, $"POST /api/projects answered {(int)created.StatusCode}: {await created.Content.ReadAsStringAsync()}");
        }

        var projects = JsonDocument.Parse(await http.GetStringAsync("/api/projects")).RootElement.EnumerateArray().ToList();
        var scsId = projects.Single(p => p.GetProperty("key").GetString() == "SCS").GetProperty("id").GetInt32();
        var scoId = projects.Single(p => p.GetProperty("key").GetString() == "SCO").GetProperty("id").GetInt32();

        using var batch = await http.PostAsJsonAsync(
            "/api/pitches/batch",
            new PitchBatchRequest(scsId, "screening-standing-test", [new PitchBatchItemRequest("A pitch from outside", "Body of the pitch.")]));
        Assert.True(batch.IsSuccessStatusCode, $"POST /api/pitches/batch answered {(int)batch.StatusCode}: {await batch.Content.ReadAsStringAsync()}");

        using var own = await http.PostAsJsonAsync("/api/pitches", new PitchCreateRequest(scoId, "A pitch of its own", "Body of the pitch."));
        Assert.True(own.IsSuccessStatusCode, $"POST /api/pitches answered {(int)own.StatusCode}: {await own.Content.ReadAsStringAsync()}");

        using var off = await http.PutAsJsonAsync($"/api/projects/{scoId}/screening", new ProjectScreeningWriteRequest(false));
        Assert.True(off.IsSuccessStatusCode, $"PUT screening answered {(int)off.StatusCode}: {await off.Content.ReadAsStringAsync()}");

        var screenings = JsonDocument.Parse(await http.GetStringAsync("/api/projects/screenings")).RootElement.EnumerateArray().ToList();
        Assert.Equal(["SCO", "SCS"], screenings.Select(s => s.GetProperty("projectKey").GetString()!).Where(k => k.StartsWith("SC")).Order().ToList());
        var standing = screenings.Single(s => s.GetProperty("projectKey").GetString() == "SCS");
        var offStanding = screenings.Single(s => s.GetProperty("projectKey").GetString() == "SCO");
        Assert.False(offStanding.GetProperty("on").GetBoolean());
        Assert.StartsWith("SCO: 1 pitch of its own unread.", offStanding.GetProperty("sentence").GetString());
        return (standing.GetProperty("sentence").GetString()!, offStanding.GetProperty("sentence").GetString()!);
    }
}
