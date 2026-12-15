using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3242's acceptance, rendered: the Search page's box takes HQL as well as
/// words, reads a line underneath saying which it was read as, carries a hint
/// where a query opened like one but was not, shows the route's own sentence
/// and no table where a query is refused, and lets a person force either
/// reading with a control beside the box whose choice lives in the address as
/// <c>mode</c>. The console's <b>Search everything</b> row carries a typed
/// query to this box unchanged. Run at the desktop viewport in Chromium and at
/// the <c>iPhone 14 Pro</c> profile in WebKit.
///
/// <para>Two projects, HQA and HQB, an epic in each and a task in HQA, so a
/// query can tell one project's issues from the other's. Each look is saved
/// as a PNG beside the case's other artifacts.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class SearchHqlTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string SearchBox = "input[aria-label=\"Search issues\"]";
    private const string ReadingLine = ".hatch-search-reading";
    private const string ErrorLine = ".text-danger";
    private const string ModeGroup = "[role=\"group\"][aria-label=\"Read the box as\"]";
    private const string ResetButton = ".hatch-search-filters button.hatch-filter-clear";
    private const string PickerSelector = "label.hatch-facet:has(.hatch-facet__label:text-is(\"Project\")) select";
    private const string Prompt = ".hatch-omni-input";
    private const string Panel = ".hatch-omni";

    /// <summary>Everything one look needs, read in one script so it is one moment: the hits' titles, the reading line, which mode button is pressed, a refusal's sentence, the address and whether the page scrolls sideways.</summary>
    private const string ReadScript = """
        () => {
          const group = document.querySelector('[role="group"][aria-label="Read the box as"]');
          const pressed = group ? [...group.querySelectorAll('button')].find((b) => b.getAttribute('aria-pressed') === 'true')?.textContent ?? null : null;
          const reading = document.querySelector('.hatch-search-reading');
          const error = document.querySelector('.hatch-page .text-danger');
          return {
            titles: [...document.querySelectorAll('tbody tr td:nth-child(3)')].map((e) => e.textContent).sort(),
            reading: reading ? reading.textContent : null,
            pressed,
            error: error ? error.textContent : null,
            box: document.querySelector('input[aria-label="Search issues"]').value,
            search: location.search,
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Search_ReadsHqlAtTheDesktopProfile() => RunAsync("SearchHqlDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Search_ReadsHqlAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("SearchHqlPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var ids = await deadline.BoundAsync("filing two projects and three issues", () => FileIssuesAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/search");
            await harness.WaitForVisibleAsync(deadline, SearchBox);
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicOf("HQA")}\")");

            // A blank box draws no reading line.
            var blank = await ReadAsync(harness, deadline, "blank", profileName);
            Assert.Null(blank.GetProperty("reading").GetString());
            AssertFits(blank, profileName);

            // 1. A query lists that project's epics, reads as HQL, Auto is pressed, mode is not in the address.
            await FillBoxAsync(harness, deadline, "type = epic and project = HQA");
            await WaitForAddressQueryAsync(harness, deadline, "type = epic and project = HQA");
            await WaitForReadingAsync(harness, deadline, "Read as HQL.");
            var hql = await ReadAsync(harness, deadline, "hql-query", profileName);
            Assert.Equal([EpicOf("HQA")], Strings(hql, "titles"));
            Assert.Equal("Read as HQL.", hql.GetProperty("reading").GetString());
            Assert.Equal("Auto", hql.GetProperty("pressed").GetString());
            Assert.DoesNotContain("mode=", hql.GetProperty("search").GetString());
            AssertFits(hql, profileName);

            // 2. Plain words search as they always have.
            await FillBoxAsync(harness, deadline, "task");
            await WaitForAddressQueryAsync(harness, deadline, "task");
            await WaitForReadingAsync(harness, deadline, "Read as words.");
            var words = await ReadAsync(harness, deadline, "words-query", profileName);
            Assert.Equal([TaskOf("HQA")], Strings(words, "titles"));
            Assert.Equal("Read as words.", words.GetProperty("reading").GetString());

            // 3. A query that opens like HQL but is not carries the hint under the line.
            await FillBoxAsync(harness, deadline, "typ = epic");
            await WaitForAddressQueryAsync(harness, deadline, "typ = epic");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the hint", $"() => document.querySelector('{ReadingLine}')?.textContent.includes('typ is not a field') ?? false");
            var hinted = await ReadAsync(harness, deadline, "hint", profileName);
            var hintedReading = hinted.GetProperty("reading").GetString()!;
            Assert.StartsWith("Read as words.", hintedReading);
            Assert.Contains("typ is not a field", hintedReading);
            AssertFits(hinted, profileName);

            // 4. The control writes mode into the address; Back undoes a press; Reset clears it; a bad mode reads as Auto.
            await ClickModeAsync(harness, deadline, "Text");
            await harness.WaitForFunctionAsync(deadline, "waiting for mode=text", "() => location.search.includes('mode=text')");
            await WaitForModePressedAsync(harness, deadline, "Text");
            var text = await ReadAsync(harness, deadline, "mode-text", profileName);
            Assert.Equal("Text", text.GetProperty("pressed").GetString());

            await ClickModeAsync(harness, deadline, "HQL");
            await harness.WaitForFunctionAsync(deadline, "waiting for mode=hql", "() => location.search.includes('mode=hql')");
            await WaitForModePressedAsync(harness, deadline, "HQL");
            var hqlMode = await ReadAsync(harness, deadline, "mode-hql", profileName);
            Assert.Equal("HQL", hqlMode.GetProperty("pressed").GetString());

            await ClickModeAsync(harness, deadline, "Auto");
            await harness.WaitForFunctionAsync(deadline, "waiting for mode to go", "() => !location.search.includes('mode=')");
            await WaitForModePressedAsync(harness, deadline, "Auto");
            var autoMode = await ReadAsync(harness, deadline, "mode-auto", profileName);
            Assert.Equal("Auto", autoMode.GetProperty("pressed").GetString());

            await deadline.BoundAsync("going back", () => harness.Page!.GoBackAsync());
            await harness.WaitForFunctionAsync(deadline, "waiting for mode=hql again", "() => location.search.includes('mode=hql')");
            await WaitForModePressedAsync(harness, deadline, "HQL");

            await harness.ClickAsync(deadline, ResetButton);
            await harness.WaitForFunctionAsync(deadline, "waiting for the address to clear", "() => location.search === ''");
            await WaitForModePressedAsync(harness, deadline, "Auto");
            var reset = await ReadAsync(harness, deadline, "reset", profileName);
            Assert.Equal("", reset.GetProperty("box").GetString());
            Assert.Equal("Auto", reset.GetProperty("pressed").GetString());

            await harness.GoToAsync(deadline, "search?mode=nonsense");
            await harness.WaitForVisibleAsync(deadline, SearchBox);
            await WaitForModePressedAsync(harness, deadline, "Auto");
            var badMode = await ReadAsync(harness, deadline, "bad-mode", profileName);
            Assert.Equal("Auto", badMode.GetProperty("pressed").GetString());

            // 5. A query the route refuses shows its sentence, and no table of hits.
            await FillBoxAsync(harness, deadline, "type = epik");
            await WaitForAddressQueryAsync(harness, deadline, "type = epik");
            await harness.WaitForVisibleAsync(deadline, ErrorLine);
            var refused = await ReadAsync(harness, deadline, "refused", profileName);
            Assert.Empty(Strings(refused, "titles"));
            Assert.NotNull(refused.GetProperty("error").GetString());
            AssertFits(refused, profileName);

            // 6. Forced HQL combines with the Project facet by "and".
            await ClickModeAsync(harness, deadline, "HQL");
            await harness.SelectOptionAsync(deadline, PickerSelector, ids["HQB"]);
            await FillBoxAsync(harness, deadline, "type = epic");
            await WaitForAddressQueryAsync(harness, deadline, "type = epic");
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicOf("HQB")}\")");
            var scoped = await ReadAsync(harness, deadline, "scoped", profileName);
            Assert.Equal([EpicOf("HQB")], Strings(scoped, "titles"));

            // 7. The console's Search everything row carries a typed query here, read the same way.
            await harness.ClickAsync(deadline, "h1:text-is(\"Search\")");
            await deadline.BoundAsync("opening the console", () => harness.Page!.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, Prompt);
            var query = "type = epic and project = HQA";
            await deadline.BoundAsync($"typing {query}", () => harness.Page!.Locator(Prompt).FillAsync(query));
            await deadline.BoundAsync("pressing Enter", () => harness.Page!.Keyboard.PressAsync("Enter"));
            await harness.WaitForHiddenAsync(deadline, Panel);
            // Both this query's own epic and the Project facet of the look before it - gone, since the
            // console's navigation carries no scope - distinguish the new look from the old, which
            // already read "Read as HQL." too and would otherwise satisfy that wait before it refetches.
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{EpicOf("HQA")}\")");
            await harness.WaitForHiddenAsync(deadline, $"tbody td:text-is(\"{EpicOf("HQB")}\")");
            var console = await ReadAsync(harness, deadline, "console", profileName);
            Assert.Equal("?q=" + Uri.EscapeDataString(query).Replace("%20", "+"), console.GetProperty("search").GetString());
            Assert.Equal("Read as HQL.", console.GetProperty("reading").GetString());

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

    private static string EpicOf(string key) => $"An epic in {key}";
    private static string TaskOf(string key) => $"A task in {key}";

    private static Task FillBoxAsync(E2eHarness harness, Deadline deadline, string text) =>
        deadline.BoundAsync($"typing \"{text}\"", () => harness.Page!.Locator(SearchBox).FillAsync(text));

    private static Task ClickModeAsync(E2eHarness harness, Deadline deadline, string label) =>
        harness.ClickAsync(deadline, $"{ModeGroup} button:text-is(\"{label}\")");

    private const string ModePressedScript = """
        (label) => {
          const group = document.querySelector('[role="group"][aria-label="Read the box as"]');
          const button = group ? [...group.querySelectorAll('button')].find((b) => b.textContent === label) : null;
          return button ? button.getAttribute('aria-pressed') === 'true' : false;
        }
        """;

    /// <summary>Waits until the control's own re-render catches up with the address - the URL updates on the
    /// same tick as the click, but `aria-pressed` follows a render behind it.</summary>
    private static Task WaitForModePressedAsync(E2eHarness harness, Deadline deadline, string label) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for \"{label}\" to be pressed", ModePressedScript, label);

    /// <summary>Waits until the address's own <c>q</c> is exactly <paramref name="q"/> - called after typing, before
    /// reading the line underneath, so a look read the moment after is never the previous query's.</summary>
    private static Task WaitForAddressQueryAsync(E2eHarness harness, Deadline deadline, string q) =>
        harness.WaitForFunctionAsync(
            deadline,
            $"waiting for q={q} in the address",
            "(q) => new URLSearchParams(location.search).get('q') === q",
            q);

    private static Task WaitForReadingAsync(E2eHarness harness, Deadline deadline, string exact) =>
        harness.WaitForFunctionAsync(
            deadline,
            $"waiting for the reading line to read \"{exact}\"",
            $"(exact) => document.querySelector('{ReadingLine}')?.textContent === exact",
            exact);

    private static string[] Strings(JsonElement read, string property) =>
        read.GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static void AssertFits(JsonElement read, string profileName) =>
        Assert.True(
            read.GetProperty("scrollWidth").GetDouble() <= read.GetProperty("innerWidth").GetDouble() + 0.5,
            $"the page scrolls sideways at {profileName}: {read}");

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string label, string profileName)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the {label} look", ReadScript);
        output.WriteLine($"{profileName} {label}: {read}");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{profileName}")}");
        return read;
    }

    /// <summary>Two projects, HQA and HQB, an epic in each and a task in HQA, filed with the wall off. Returns each project's id as the facet's option value, by key.</summary>
    private static async Task<Dictionary<string, string>> FileIssuesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var ids = new Dictionary<string, string>();
        foreach (var key in new[] { "HQA", "HQB" })
        {
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new(key, key));
            await CreateAsync(http, project.Id, "epic", EpicOf(key));
            if (key == "HQA") await CreateAsync(http, project.Id, "task", TaskOf(key));
            ids[key] = project.Id.ToString();
        }

        return ids;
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
