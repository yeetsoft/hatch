using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3752's acceptance, rendered: <c>/flow/print</c> at 1200 by 900 with the dark
/// theme chosen, for two cumulative flow charts put on the window as a renderer
/// would. The headings, the charts, the bands drawn in each, the theme the page
/// settles on, the sheet's width, the ready mark and what the page asked for are
/// read. Each run saves a screenshot.
/// </summary>
public class FlowPrintViewTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const int SheetWidth = 1200;
    private const int ViewportHeight = 900;
    private const int Columns = 3;

    private const string Ready = ".hatch-flow-print[data-ready=\"true\"]";

    private static readonly string[] Titles = ["Last 4 hours", "Last 24 hours"];

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The page as it stands, read in one script so it is one moment.</summary>
    private const string MeasureScript = """
        () => {
          const sheet = document.querySelector('.hatch-flow-print');
          const charts = [...sheet.querySelectorAll('.hatch-cumulative-flow')];
          return {
            theme: document.documentElement.getAttribute('data-theme'),
            width: sheet.getBoundingClientRect().width,
            ready: sheet.getAttribute('data-ready'),
            titles: [...sheet.querySelectorAll('h2')].map((h) => h.textContent.trim()),
            charts: charts.length,
            polygons: charts.map((chart) => chart.querySelectorAll('polygon').length),
            legends: charts.map((chart) => chart.querySelectorAll('.hatch-cumulative-flow-legend-item').length),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePrintView_DrawsTheInjectedChartsInTheLightTheme_AndAsksForNothing()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("FlowPrint");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var injected = await deadline.BoundAsync("reading the board's columns", () => InjectionAsync(baseUrl));

            // The reads the page could make: the ambitions view's, and the flow chart's own. The
            // client logger posts to /api/ui-logs on its own, so that is not a read and not watched.
            var requests = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/flow/print", async context =>
            {
                await context.AddInitScriptAsync("localStorage.setItem('hatch.theme', 'dark');");
                await context.AddInitScriptAsync(injected);
                context.Request += (_, request) =>
                {
                    var path = new Uri(request.Url).AbsolutePath;
                    if (Regex.IsMatch(path, "^/api/(me|projects|ambitions|statuses|reports/cumulative-flow)(/|$)")) lock (requests) requests.Add(path);
                };
            }, reducedMotion: true);

            await harness.SetViewportAsync(deadline, SheetWidth, ViewportHeight);
            await harness.WaitForVisibleAsync(deadline, Ready);

            var m = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet", MeasureScript);
            output.WriteLine(m.ToString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "flow-print")}");

            Assert.Equal("true", m.GetProperty("ready").GetString());
            Assert.Equal(Titles.Length, m.GetProperty("charts").GetInt32());
            Assert.Equal(Titles, m.GetProperty("titles").EnumerateArray().Select(t => t.GetString()).ToArray());
            Assert.Equal("light", m.GetProperty("theme").GetString());
            Assert.Equal(SheetWidth, m.GetProperty("width").GetDouble(), 0.5);
            Assert.All(m.GetProperty("polygons").EnumerateArray(), p => Assert.Equal(Columns, p.GetInt32()));
            Assert.All(m.GetProperty("legends").EnumerateArray(), l => Assert.True(l.GetInt32() >= Columns, $"a legend names {l.GetInt32()} column(s)"));

            harness.AssertNoPageErrors();

            lock (requests) Assert.True(requests.Count == 0, $"the view asked for {string.Join(", ", requests)}");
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
    /// The script that puts the flow on the window: the host's own columns, the first three
    /// on the board, and two charts built by hand over them.
    /// </summary>
    private static async Task<string> InjectionAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var response = await http.GetAsync("/api/statuses");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET /api/statuses answered {(int)response.StatusCode}: {text}");

        var statuses = JsonSerializer.Deserialize<StatusDto[]>(text, Web)!;
        var ids = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).Take(Columns).Select(s => s.Id).ToList();
        Assert.Equal(Columns, ids.Count);

        var written = new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);

        object Chart(string title, int hours)
        {
            var from = written.AddHours(-hours);
            var points = Enumerable.Range(0, 5).Select(i => new
            {
                at = from.AddMinutes(i * 60),
                counts = new[] { 2 + i, 3, 1 + i / 2 },
                projectCounts = Array.Empty<int>(),
            }).ToArray();

            return new
            {
                title,
                answer = new { from, to = written, stepMinutes = 60, columns = ids, projects = Array.Empty<string>(), points, unresolved = 0 },
            };
        }

        var flow = new
        {
            charts = new[] { Chart(Titles[0], 4), Chart(Titles[1], 24) },
            statuses,
            offsetMinutes = 0,
            written,
        };

        return $"window.__hatchFlow = {JsonSerializer.Serialize(flow, Web)};";
    }
}
