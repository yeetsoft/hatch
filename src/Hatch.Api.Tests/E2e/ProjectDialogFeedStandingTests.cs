using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The sentence under the owner's feed controls, rendered in headless Chromium at
/// 1280x800 against the real API serving the built bundle: where a project's feed
/// stands, the verdict's own words from <c>GET /api/projects/feeds</c>. A project
/// with its feed off shows none. Nothing is saved from the dialog.
/// </summary>
public class ProjectDialogFeedStandingTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string HintsScript =
        "(dialog, wording) => Array.from(dialog.querySelectorAll('p.hatch-section-hint')).filter(p => p.textContent.includes(wording)).map(p => p.textContent.trim()).join('|')";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheOwnersDialog_ShowsWhereTheFeedStands_OnlyWhereTheFeedIsOn()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogFeedStanding");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var sentence = await deadline.BoundAsync("filing two projects and turning one feed on", () => FileProjectsAsync(baseUrl));
            output.WriteLine($"the API's sentence: {sentence}");

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            foreach (var (key, expected) in new[] { ("FDS", sentence), ("FDO", "") })
            {
                var dialog = $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";
                await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
                await harness.WaitForVisibleAsync(deadline, dialog);
                // The sentence sits under the brief box, below the fold of a tall dialog: scroll to the last of the feed's controls.
                await harness.EvaluateOnAsync<bool>(
                    deadline, "scrolling the end of the feed controls into view", dialog,
                    "(dialog, key) => { const hint = Array.from(dialog.querySelectorAll('p.hatch-section-hint')).find(p => p.textContent.startsWith(key + ': ')); const target = hint ?? dialog.querySelector('textarea[maxlength=\"4000\"]'); target.scrollIntoView({ block: 'center' }); return true; }",
                    key);

                // The sentence reads "<KEY>: ..." - the one hint that opens with the key.
                var read = await harness.EvaluateOnAsync<string>(deadline, $"reading the standing, {key}", dialog, HintsScript, $"{key}: ");
                output.WriteLine($"--- {key}: \"{read}\"");
                await harness.ScreenshotAsync(deadline, $"feed-standing-{key}");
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

    /// <summary>Files FDS with its feed on and FDO with it off, and returns the sentence the API gives FDS.</summary>
    private static async Task<string> FileProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        foreach (var key in new[] { "FDS", "FDO" })
        {
            using var created = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
            Assert.True(created.IsSuccessStatusCode, $"POST /api/projects answered {(int)created.StatusCode}: {await created.Content.ReadAsStringAsync()}");
        }

        var projects = JsonDocument.Parse(await http.GetStringAsync("/api/projects")).RootElement.EnumerateArray().ToList();
        var id = projects.Single(p => p.GetProperty("key").GetString() == "FDS").GetProperty("id").GetInt32();
        var columns = JsonDocument.Parse(await http.GetStringAsync("/api/statuses")).RootElement.EnumerateArray()
            .Where(c => !c.GetProperty("isTerminal").GetBoolean() && !c.GetProperty("isDeferred").GetBoolean())
            .OrderBy(c => c.GetProperty("sortOrder").GetInt32())
            .ToList();

        using var put = await http.PutAsJsonAsync($"/api/projects/{id}/feed", new ProjectFeedWriteRequest(5, ColumnIds: [columns[1].GetProperty("id").GetInt32()]));
        Assert.True(put.IsSuccessStatusCode, $"PUT feed answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");

        var feeds = JsonDocument.Parse(await http.GetStringAsync("/api/projects/feeds")).RootElement.EnumerateArray().ToList();
        Assert.Equal(["FDO", "FDS"], feeds.Select(f => f.GetProperty("projectKey").GetString()!).Where(k => k.StartsWith("FD")).Order().ToList());
        var standing = feeds.Single(f => f.GetProperty("projectKey").GetString() == "FDS");
        Assert.Equal(JsonValueKind.Null, feeds.Single(f => f.GetProperty("projectKey").GetString() == "FDO").GetProperty("floor").ValueKind);
        return standing.GetProperty("sentence").GetString()!;
    }
}
