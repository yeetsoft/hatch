using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3307's acceptance, measured: at the iPhone 14 Pro profile the top bar
/// stays at the top of the screen while the document scrolls, on a stacked
/// board and on a docs page, the gear can still be pressed, its panel fits
/// between the bar and the bottom of the screen, a stuck column head sticks
/// under the bar, and a link to a place in a docs page lands below it.
///
/// <para>The soft keyboard (AC7) and a browser's own bar folding away are not
/// something the driver has, so neither is asserted here.</para>
/// </summary>
public class TopBarStaysPhoneTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The bar's height, which a stuck column head and a landed heading must clear.</summary>
    private const double BarHeight = 48;

    /// <summary>Sub-pixel layout is fractional.</summary>
    private const double Tolerance = 0.5;

    /// <summary>Enough cards to stack the board taller than the screen.</summary>
    private const int IssueCount = 30;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Reads the bar's place after a scroll: where the page is, where the bar is, and what is drawn at the bar's centre.</summary>
    private const string ReadBarScript = """
        () => {
          const bar = document.querySelector('header.hatch-topbar');
          const box = bar.getBoundingClientRect();
          const hit = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2);
          return {
            scrollY: window.scrollY,
            documentHeight: document.documentElement.scrollHeight,
            innerHeight: window.innerHeight,
            barTop: box.top,
            barHeight: box.height,
            barOnTop: !!hit && bar.contains(hit),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBar_StaysAtTheTopOfThePhoneWhileTheDocumentScrolls()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("TopBarStaysPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing issues", () => FileIssuesAsync(baseUrl));

            // The stacked board: columns run down the page and their heads stick.
            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-board--stacked .hatch-column-head");

            var board = await ScrollAsync(harness, deadline, "the board");
            AssertBarStays("board", board);

            var headTop = await harness.EvaluateAsync<double>(
                deadline,
                "measuring a column head",
                """
                () => {
                  // The head of the open column that spans the bar's bottom edge: the one that is stuck.
                  for (const head of document.querySelectorAll('.hatch-board--stacked .hatch-column-head')) {
                    const column = head.closest('.hatch-column').getBoundingClientRect();
                    const box = head.getBoundingClientRect();
                    if (column.top < 48 && column.bottom > 48 + box.height) return box.top;
                  }
                  return -1;
                }
                """);
            output.WriteLine($"board: column head top {headTop}");
            Assert.True(
                Math.Abs(headTop - BarHeight) <= Tolerance,
                $"board: a stuck column head's top is {headTop}, not {BarHeight} under the bar.");

            await AssertGearPanelFitsAsync(harness, deadline, "board");

            // A docs page: the same bar, and then a link to a place in it.
            await harness.GoToAsync(deadline, "docs/the-runner");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-docs-body");

            var docs = await ScrollAsync(harness, deadline, "the docs page");
            AssertBarStays("docs", docs);

            await harness.GoToAsync(deadline, "docs/the-runner#starting-it-at-login");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, "#starting-it-at-login");
            await harness.WaitForFunctionAsync(deadline, "waiting for the heading to land", "() => window.scrollY > 0");

            var heading = await harness.EvaluateAsync<JsonElement>(
                deadline,
                "measuring the linked heading",
                """
                () => {
                  const box = document.getElementById('starting-it-at-login').getBoundingClientRect();
                  return { top: box.top, bottom: box.bottom, innerHeight: window.innerHeight };
                }
                """);
            var (headingTop, headingBottom, innerHeight) = (
                heading.GetProperty("top").GetDouble(),
                heading.GetProperty("bottom").GetDouble(),
                heading.GetProperty("innerHeight").GetDouble());
            output.WriteLine($"docs anchor: heading top {headingTop}, bottom {headingBottom}, window {innerHeight}");
            Assert.True(
                headingTop >= BarHeight - Tolerance && headingBottom <= innerHeight,
                $"docs: the linked heading is at {headingTop}..{headingBottom} in a window {innerHeight} tall; it should sit below the {BarHeight}px bar.");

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

    /// <summary>Scrolls the document down and reads where the bar is.</summary>
    private async Task<JsonElement> ScrollAsync(E2eHarness harness, Deadline deadline, string what)
    {
        await harness.EvaluateAsync<object?>(deadline, $"scrolling {what}", "() => { window.scrollTo(0, 600); return null; }");
        await harness.WaitForFunctionAsync(deadline, $"waiting for {what} to scroll", "() => window.scrollY > 0");
        return await harness.EvaluateAsync<JsonElement>(deadline, $"reading the bar over {what}", ReadBarScript);
    }

    private void AssertBarStays(string where, JsonElement read)
    {
        var scrollY = read.GetProperty("scrollY").GetDouble();
        var documentHeight = read.GetProperty("documentHeight").GetDouble();
        var innerHeight = read.GetProperty("innerHeight").GetDouble();
        var barTop = read.GetProperty("barTop").GetDouble();
        var barOnTop = read.GetProperty("barOnTop").GetBoolean();
        output.WriteLine($"{where}: scrollY {scrollY}, document {documentHeight}, window {innerHeight}, bar top {barTop}, bar drawn over the page {barOnTop}");

        Assert.True(documentHeight > innerHeight, $"{where}: the page is {documentHeight} tall in a window {innerHeight} tall, so there is nothing to scroll.");
        Assert.True(scrollY > 0, $"{where}: the document did not scroll.");
        Assert.True(Math.Abs(barTop) <= Tolerance, $"{where}: the bar's top edge is at {barTop} after scrolling {scrollY}, not 0.");
        Assert.True(barOnTop, $"{where}: something else is drawn over the bar's centre.");
    }

    /// <summary>The gear's own panel: the menu button's and the project control's stand on the bar's other side.</summary>
    private const string GearPanel = "header.hatch-topbar .hatch-topbar__side--end .hatch-menu__surface";

    /// <summary>The gear can be pressed under a scrolled page, and the panel it opens ends inside the window.</summary>
    private async Task AssertGearPanelFitsAsync(E2eHarness harness, Deadline deadline, string where)
    {
        await harness.ClickAsync(deadline, E2eHarness.GearSelector);
        await harness.WaitForVisibleAsync(deadline, GearPanel);

        // The panel opens with a 200ms transition; read its geometry once it rests, not mid-slide.
        await harness.EvaluateAsync<object?>(
            deadline,
            "letting the panel's open transition finish",
            "async () => { await Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))); return null; }");

        var panel = await harness.EvaluateAsync<JsonElement>(
            deadline,
            "measuring the gear's panel",
            """
            () => {
              const box = document.querySelector('header.hatch-topbar .hatch-topbar__side--end .hatch-menu__surface').getBoundingClientRect();
              return { top: box.top, bottom: box.bottom, innerHeight: window.innerHeight };
            }
            """);
        var (top, bottom, innerHeight) = (
            panel.GetProperty("top").GetDouble(), panel.GetProperty("bottom").GetDouble(), panel.GetProperty("innerHeight").GetDouble());
        output.WriteLine($"{where}: gear panel {top}..{bottom} in a window {innerHeight} tall");
        Assert.True(
            top >= BarHeight - Tolerance && bottom <= innerHeight + Tolerance,
            $"{where}: the gear's panel is at {top}..{bottom}; it should fit between the bar and the bottom of the {innerHeight}px window.");

        await harness.PressKeyAsync(deadline, "Escape");
    }

    /// <summary>A project and enough issues under it to stack the board taller than a phone screen, filed with the wall off.</summary>
    private static async Task FileIssuesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        for (var i = 1; i <= IssueCount; i++)
            await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", $"A task, number {i}", null, null, null, null));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
