using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2985, rendered: the priority band on the issue page and in the board's peek draws
/// Inherit as a step of its own, apart from Normal. A task under an Expedited epic is
/// opened at Inherit and then at Normal; the band marks the issue's own setting, Normal
/// reads "Normal" and never "Normal (inherits ...)", and each press sends its own name
/// (read back from the API, since the page re-reads after a press).
///
/// <para>The desktop profile runs the peek as well as the page. A phone has no peek - a
/// tap on a card opens the issue page - so the phone profile, emulated in Chromium so it
/// runs where WebKit does not open a page, draws the page alone.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PriorityInheritStepTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Pill = "button.hatch-priority-pill-press";

    private const string Band = ".hatch-priority-band";

    private static readonly string[] SevenSteps = ["Inherit", "Emergency", "Expedited", "Normal", "Low", "Economy", "Paused"];

    /// <summary>Runs in the page: the open band's steps, as words and whether each is the marked one, and the pill's own label.</summary>
    private const string ReadScript = """
        () => ({
          steps: [...document.querySelectorAll('.hatch-priority-band .hatch-priority-step')].map((b) => ({
            word: [...b.childNodes].filter((n) => n.nodeType === 3).map((n) => n.textContent).join('').trim(),
            text: b.textContent,
            here: b.getAttribute('aria-pressed') === 'true' && b.disabled,
          })),
          pill: document.querySelector('button.hatch-priority-pill-press')?.getAttribute('aria-label') ?? null,
          scrollWidth: document.documentElement.scrollWidth,
          innerWidth: window.innerWidth,
        })
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBand_DrawsInheritApartFromNormal_AtTheDesktopProfile() => RunAsync("PriorityInheritDesktop", "desktop", null);

    /// <summary>The phone, emulated in Chromium: the case that still runs where WebKit does not open a page.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBand_DrawsInheritApartFromNormal_AtThePhoneProfileInChromium() =>
        RunAsync("PriorityInheritPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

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
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var (epic, task) = await deadline.BoundAsync("filing the epic and its task", () => FileAsync(http));

            // The server's own words first, so a failure below says whether the data or the page is wrong.
            var filed = await GetAsync(http, task);
            Assert.Equal("inherit", filed.PriorityOwn);
            Assert.Equal("expedited", filed.Priority);
            Assert.Equal(epic, filed.PriorityFrom);

            // ---- The issue page, at Inherit ---------------------------------------
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, $".hatch-status-bar {Pill}");
            var page = await OpenBandAsync(harness, deadline, profileName, "issue-inherit");
            AssertBand(page, "Inherit", $"Priority: Expedited, inherited from {epic}");

            // Pressing Normal sends normal: the page re-reads, so the API is the witness.
            await harness.ClickAsync(deadline, $"{Band} .hatch-priority-step:text-is(\"Normal\")");
            await WaitForOwnAsync(http, task, "normal");

            // ---- The issue page, at Normal ----------------------------------------
            await harness.GoToAsync(deadline, $"/issues/{task}");
            await harness.WaitForVisibleAsync(deadline, $".hatch-status-bar {Pill}");
            page = await OpenBandAsync(harness, deadline, profileName, "issue-normal");
            AssertBand(page, "Normal", "Priority: Normal. ");
            Assert.DoesNotContain("inherits", page.GetProperty("steps").ToString());

            // Pressing Inherit sends inherit, and the pill wears the epic's level again.
            await harness.ClickAsync(deadline, $"{Band} .hatch-priority-step:text-is(\"Inherit\")");
            await WaitForOwnAsync(http, task, "inherit");

            // ---- The peek ---------------------------------------------------------
            if (profile is null)
            {
                await harness.OpenBoardAsync(deadline, baseUrl);
                await harness.WaitForVisibleAsync(deadline, $"[data-issue-key=\"{task}\"]");
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{task}\"]");
                await harness.WaitForVisibleAsync(deadline, $".hatch-peek-priority {Pill}");

                var peek = await OpenBandAsync(harness, deadline, profileName, "peek-inherit");
                AssertBand(peek, "Inherit", $"Priority: Expedited, inherited from {epic}");

                await harness.ClickAsync(deadline, $"{Band} .hatch-priority-step:text-is(\"Normal\")");
                await WaitForOwnAsync(http, task, "normal");

                // The peek repaints from the server's answer, then the band is opened again.
                await harness.WaitForFunctionAsync(
                    deadline,
                    "waiting for the peek's pill to say Normal",
                    "() => (document.querySelector('.hatch-peek-priority button.hatch-priority-pill-press')?.getAttribute('aria-label') ?? '').startsWith('Priority: Normal. ')");
                peek = await OpenBandAsync(harness, deadline, profileName, "peek-normal");
                AssertBand(peek, "Normal", "Priority: Normal. ");
                Assert.DoesNotContain("inherits", peek.GetProperty("steps").ToString());

                await harness.ClickAsync(deadline, $"{Band} .hatch-priority-step:text-is(\"Inherit\")");
                await WaitForOwnAsync(http, task, "inherit");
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

    /// <summary>Opens the band from the pill, reads it and saves the look.</summary>
    private async Task<JsonElement> OpenBandAsync(E2eHarness harness, Deadline deadline, string profileName, string label)
    {
        await harness.ClickAsync(deadline, Pill);
        await harness.WaitForVisibleAsync(deadline, Band);
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading {label}", ReadScript);
        output.WriteLine($"{profileName} {label}: {read}");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{profileName}")}");
        return read;
    }

    private static void AssertBand(JsonElement read, string marked, string pillStarts)
    {
        var steps = read.GetProperty("steps").EnumerateArray().ToArray();
        Assert.Equal(SevenSteps, steps.Select(s => s.GetProperty("word").GetString()).ToArray());
        Assert.Equal([marked], steps.Where(s => s.GetProperty("here").GetBoolean()).Select(s => s.GetProperty("word").GetString()).ToArray());
        Assert.StartsWith(pillStarts, read.GetProperty("pill").GetString());
        Assert.True(
            read.GetProperty("scrollWidth").GetDouble() <= read.GetProperty("innerWidth").GetDouble() + 0.5,
            $"the page scrolls sideways: {read}");
    }

    private static async Task WaitForOwnAsync(HttpClient http, string key, string expected)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if ((await GetAsync(http, key)).PriorityOwn == expected) return;
            await Task.Delay(100);
        }

        Assert.Equal(expected, (await GetAsync(http, key)).PriorityOwn);
    }

    private static async Task<IssueDto> GetAsync(HttpClient http, string key) =>
        (await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web))!;

    /// <summary>An epic set to Expedited, and a task under it that sets nothing of its own. Returns their keys.</summary>
    private static async Task<(string Epic, string Task)> FileAsync(HttpClient http)
    {
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PIN", "Priority inherit"));
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "epic", "The Expedited epic", null, null, null, null));
        using (var put = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/priority", new PriorityRequest("expedited"), Web))
            Assert.True(put.IsSuccessStatusCode, $"PUT priority answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");

        var task = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "A task that inherits", null, epic.Key, null, null));
        return (epic.Key, task.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
