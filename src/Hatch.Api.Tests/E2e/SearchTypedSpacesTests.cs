using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3364's acceptance, rendered: the Search page's box keeps every space a
/// person types, however long they pause. The address and the query carry the
/// text trimmed. <b>Auto</b>, <b>Text</b> and <b>HQL</b> leave the box as
/// typed, and <b>Reset</b> empties a box that holds only spaces.
///
/// <para>Each case types key by key and waits a second between halves, which
/// is longer than the page's 300 ms wait. <c>SearchHqlTests</c> fills the box
/// whole, which never shows the fault. Run at the desktop viewport in Chromium
/// and at the <c>iPhone 14 Pro</c> profile in WebKit.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class SearchTypedSpacesTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Longer than the page's 300 ms wait after the last keystroke.</summary>
    private const int PauseMs = 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string SearchBox = "input[aria-label=\"Search issues\"]";
    private const string ModeGroup = "[role=\"group\"][aria-label=\"Read the box as\"]";
    private const string ResetButton = ".hatch-search-filters button.hatch-filter-clear";

    /// <summary>One moment's look: the box's value, the address, the hits' titles, whether "Searching…" is drawn, and whether Reset is.</summary>
    private const string ReadScript = """
        () => ({
          box: document.querySelector('input[aria-label="Search issues"]').value,
          search: location.search,
          q: new URLSearchParams(location.search).get('q'),
          titles: [...document.querySelectorAll('tbody tr td:nth-child(4)')].map((e) => e.textContent).sort(),
          searching: [...document.querySelectorAll('.hatch-page p')].some((p) => p.textContent === 'Searching…'),
          reset: document.querySelector('.hatch-search-filters button.hatch-filter-clear') !== null,
        })
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Search_KeepsTypedSpacesAtTheDesktopProfile() => RunAsync("SearchTypedSpacesDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Search_KeepsTypedSpacesAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("SearchTypedSpacesPhone", "phone", DeviceProfile.IPhone14Pro);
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
            await deadline.BoundAsync("filing a project and three issues", () => FileIssuesAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/search");
            await harness.WaitForVisibleAsync(deadline, SearchBox);
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicTitle}\")");

            // Reset is not drawn for an empty box at rest.
            var rest = await ReadAsync(harness, deadline, "rest", profileName);
            Assert.False(rest.GetProperty("reset").GetBoolean());

            // 1. A trailing space typed with the text survives the pause: the page's own write of q trimmed
            // must not come back over the box. The address holds q trimmed, and no search runs for the space.
            await TypeAsync(harness, deadline, "type = epic ");
            await WaitForAddressQueryAsync(harness, deadline, "type = epic");
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicTitle}\")");
            await harness.WaitForHiddenAsync(deadline, $"tbody td:text-is(\"{TaskTitle}\")");
            await Task.Delay(PauseMs);
            var trailing = await ReadAsync(harness, deadline, "trailing-space", profileName);
            Assert.Equal("type = epic ", trailing.GetProperty("box").GetString());
            Assert.Equal("type = epic", trailing.GetProperty("q").GetString());
            Assert.False(trailing.GetProperty("searching").GetBoolean(), "a trailing space ran a search");
            Assert.Equal([EpicTitle], Strings(trailing, "titles"));

            // ...and the rest of the query joins on to it, with the space between.
            await TypeAsync(harness, deadline, "and project = TYP");
            await WaitForAddressQueryAsync(harness, deadline, "type = epic and project = TYP");
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicTitle}\")");
            var whole = await ReadAsync(harness, deadline, "whole-query", profileName);
            Assert.Equal("type = epic and project = TYP", whole.GetProperty("box").GetString());
            Assert.Equal([EpicTitle], Strings(whole, "titles"));

            // 5. Auto, Text and HQL leave the box as typed. The first press comes straight after the
            // keystrokes, before the page's wait is over, so the press itself is what writes q.
            await harness.ClickAsync(deadline, ResetButton);
            await harness.WaitForFunctionAsync(deadline, "waiting for the address to clear", "() => location.search === ''");
            await TypeAsync(harness, deadline, "type = epic ");
            foreach (var label in new[] { "Text", "HQL", "Auto" })
            {
                await harness.ClickAsync(deadline, $"{ModeGroup} button:text-is(\"{label}\")");
                await Task.Delay(PauseMs);
                var pressed = await ReadAsync(harness, deadline, $"mode-{label.ToLowerInvariant()}", profileName);
                Assert.Equal("type = epic ", pressed.GetProperty("box").GetString());
                Assert.Equal("type = epic", pressed.GetProperty("q").GetString());
            }

            // 9. Reset empties the box, and is drawn for one that holds only spaces.
            await harness.ClickAsync(deadline, ResetButton);
            await harness.WaitForFunctionAsync(deadline, "waiting for the address to clear", "() => location.search === ''");
            await TypeAsync(harness, deadline, "   ");
            await Task.Delay(PauseMs);
            var spaces = await ReadAsync(harness, deadline, "spaces-only", profileName);
            Assert.Equal("   ", spaces.GetProperty("box").GetString());
            Assert.Equal("", spaces.GetProperty("search").GetString());
            Assert.True(spaces.GetProperty("reset").GetBoolean(), "Reset is not drawn for a box of spaces");
            Assert.False(spaces.GetProperty("searching").GetBoolean());
            await harness.ClickAsync(deadline, ResetButton);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the box to empty", "() => document.querySelector('input[aria-label=\"Search issues\"]').value === ''");
            var reset = await ReadAsync(harness, deadline, "spaces-reset", profileName);
            Assert.Equal("", reset.GetProperty("box").GetString());
            Assert.False(reset.GetProperty("reset").GetBoolean());

            // 2. A leading space survives the pause; the hits are the words'.
            await TypeAsync(harness, deadline, " ");
            await TypeAsync(harness, deadline, "epic");
            await Task.Delay(PauseMs);
            await WaitForAddressQueryAsync(harness, deadline, "epic");
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicTitle}\")");
            var leading = await ReadAsync(harness, deadline, "leading-space", profileName);
            Assert.Equal(" epic", leading.GetProperty("box").GetString());
            Assert.Equal("epic", leading.GetProperty("q").GetString());
            Assert.Equal([EpicTitle], Strings(leading, "titles"));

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

    private const string EpicTitle = "An epic in TYP";
    private const string TaskTitle = "A task in TYP";

    /// <summary>Types <paramref name="text"/> key by key at the end of the box, the way a person does, so the page sees each keystroke.</summary>
    private static async Task TypeAsync(E2eHarness harness, Deadline deadline, string text)
    {
        var box = harness.Page!.Locator(SearchBox);
        await deadline.BoundAsync($"focusing the box to type \"{text}\"", async () =>
        {
            await box.FocusAsync();
            await harness.Page!.Keyboard.PressAsync("End");
        });
        await deadline.BoundAsync($"typing \"{text}\"", () => box.PressSequentiallyAsync(text));
    }

    private static Task WaitForAddressQueryAsync(E2eHarness harness, Deadline deadline, string q) =>
        harness.WaitForFunctionAsync(
            deadline,
            $"waiting for q={q} in the address",
            "(q) => new URLSearchParams(location.search).get('q') === q",
            q);

    private static string[] Strings(JsonElement read, string property) =>
        read.GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string label, string profileName)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the {label} look", ReadScript);
        output.WriteLine($"{profileName} {label}: {read}");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{profileName}")}");
        return read;
    }

    /// <summary>One project, TYP, with an epic and a task, filed with the wall off.</summary>
    private static async Task FileIssuesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("TYP", "TYP"));
        await CreateAsync(http, project.Id, "epic", EpicTitle);
        await CreateAsync(http, project.Id, "task", TaskTitle);
    }

    private static Task<IssueDto> CreateAsync(HttpClient http, int projectId, string type, string title) =>
        PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(projectId, type, title, null, null, null, null));

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
