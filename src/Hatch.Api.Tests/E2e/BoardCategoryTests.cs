using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The board's Category filter on five issues - two features, one bug and two with none: on the
/// desktop it is radio rows behind <c>…</c> beside Assignee, on the phone it is inline in Filters.
/// Each choice is asserted by the count it leaves, and Reset puts the board back. A screenshot of
/// each profile is left in the case's artifact directory. The phone profile is WebKit, skipped where
/// that build is frozen, as <see cref="BoardFiledByTests"/> is.
/// </summary>
public class BoardCategoryTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 60;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Panel = ".hatch-types-panel[aria-label=\"Category\"]";

    private const string MoreFilters = "button[aria-label=\"More filters\"]";

    private const string FiltersSummary = "button.hatch-board-filters-toggle";

    private const string PhoneFacet = "label.hatch-facet:has(.hatch-facet__label:text-is(\"Category\"))";

    private const string Reset = "button[aria-label=\"Reset filters\"]";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Category_SitsBehindMoreFiltersOnTheDesktop_AndGoesThroughFeatureBugNoneAndReset()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardCategoryDesktop");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            var baseUrl = await StartAsync(harness, deadline);

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            Assert.False(
                await harness.IsVisibleAsync(deadline, ".hatch-board-filters > label.hatch-facet:has(.hatch-facet__label:text-is(\"Category\"))"),
                "Category is drawn inline on the desktop row.");

            await harness.ClickAsync(deadline, MoreFilters);
            await harness.WaitForVisibleAsync(deadline, Panel);
            Assert.Equal(4, await RowCountAsync(harness, deadline));
            await harness.ScreenshotAsync(deadline, "desktop-open");

            await harness.ClickAsync(deadline, Row("Bug"));
            await harness.WaitForFunctionAsync(deadline, "Bug: waiting for 1 of 5", CountIs("1 of 5"));
            Assert.Contains("hatch-facet--lit", await harness.EvaluateAsync<string>(deadline, "reading the More filters class", $"() => document.querySelector('{MoreFilters}').className"));
            Assert.Contains("Category: Bug", await harness.EvaluateAsync<string>(deadline, "reading the tooltip", $"() => document.querySelector('{MoreFilters}').title"));
            await harness.ScreenshotAsync(deadline, "desktop-bug");

            // The peek of the one card left says its category beside the type.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.ClickAsync(deadline, ".hatch-card:has-text(\"Bug one\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-peek-meta .hatch-peek-category.bug");
            Assert.Contains("Bug", await harness.EvaluateAsync<string>(deadline, "reading the peek's category", "() => document.querySelector('.hatch-peek-category').textContent"));
            await harness.ScreenshotAsync(deadline, "desktop-peek");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.ClickAsync(deadline, MoreFilters);
            await harness.WaitForVisibleAsync(deadline, Panel);

            await harness.ClickAsync(deadline, Row("Feature"));
            await harness.WaitForFunctionAsync(deadline, "Feature: waiting for 2 of 5", CountIs("2 of 5"));

            await harness.ClickAsync(deadline, Row("None"));
            await harness.WaitForFunctionAsync(deadline, "None: waiting for 2 of 5", CountIs("2 of 5"));

            await harness.ClickAsync(deadline, Row("Any"));
            await harness.WaitForFunctionAsync(deadline, "Any: waiting for the count to go", NoCount);

            await harness.ClickAsync(deadline, Row("Bug"));
            await harness.WaitForFunctionAsync(deadline, "Reset: waiting for 1 of 5", CountIs("1 of 5"));
            await harness.ClickAsync(deadline, Reset);
            await harness.WaitForFunctionAsync(deadline, "Reset: waiting for the count to go", NoCount);
            output.WriteLine("desktop: feature, bug, none, any and reset behaved");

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Category_IsInlineInFiltersOnThePhone_BesideAssignee()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("BoardCategoryPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);
            var baseUrl = await StartAsync(harness, deadline);

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            await harness.ClickAsync(deadline, FiltersSummary);
            await harness.WaitForVisibleAsync(deadline, PhoneFacet);
            Assert.False(await harness.IsVisibleAsync(deadline, MoreFilters), "More filters is drawn on the phone.");

            var before = await harness.EvaluateAsync<bool>(
                deadline, "reading the order",
                "() => { const l = [...document.querySelectorAll('.hatch-facet__label')].map(e => e.textContent.trim()); return l.indexOf('Category') >= 0 && l.indexOf('Category') < l.indexOf('Assignee'); }");
            Assert.True(before, "Category is not drawn before Assignee.");

            await harness.SelectOptionAsync(deadline, PhoneFacet + " select", "bug");
            await harness.WaitForFunctionAsync(deadline, "Bug: waiting for 1 of 5", CountIs("1 of 5"));
            await harness.ScreenshotAsync(deadline, "phone-bug");

            await harness.SelectOptionAsync(deadline, PhoneFacet + " select", "feature");
            await harness.WaitForFunctionAsync(deadline, "Feature: waiting for 2 of 5", CountIs("2 of 5"));

            var fit = await harness.EvaluateAsync<JsonElement>(
                deadline, "measuring the board",
                "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
            output.WriteLine(fit.ToString());
            Assert.True(fit.GetProperty("scroll").GetDouble() <= fit.GetProperty("inner").GetDouble(), $"the board scrolls sideways: {fit}");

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

    private static string Row(string word) => $"{Panel} label.hatch-types-row:has(span:text-is(\"{word}\"))";

    private const string NoCount = "() => document.querySelector('.hatch-filter-count') === null";

    private static string CountIs(string text) =>
        $"() => document.querySelector('.hatch-filter-count')?.textContent.trim() === '{text}'";

    private static Task<int> RowCountAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<int>(
            deadline, "counting the category rows",
            "(sel) => document.querySelectorAll(sel).length",
            Panel + " input[type=radio]");

    private static async Task<string> StartAsync(E2eHarness harness, Deadline deadline)
    {
        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);
        await deadline.BoundAsync("filing five issues", () => SeedAsync(baseUrl));
        return baseUrl;
    }

    /// <summary>
    /// A project and five top-level issues: two features, one bug (the bug type files as a bug,
    /// by the server's own rule) and two that name none or are left to it.
    /// </summary>
    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var filed = new (string Type, string Title, string? Category)[]
        {
            ("story", "Story one", "feature"),
            ("story", "Story two", "none"),
            ("task", "Task one", "feature"),
            ("bug", "Bug one", null),
            ("task", "Task two", null),
        };
        foreach (var (type, title, category) in filed)
            await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, type, title, null, null, null, null, Category: category));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
