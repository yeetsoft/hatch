using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2880's acceptance, rendered: a running ambition's page draws a Progress
/// section between the header card and the Description, whose first row is a
/// chip saying how the likely finish moved over two weeks and one line saying
/// when the ambition is likely done, or why there is no forecast. Three
/// ambitions in the implementation column are read - one with a range, one too
/// early to say, one complete - and a fourth, left of that column, draws no
/// section. The card of child issues reads Epics on each. The chip's tooltip
/// opens on focus; on the phone the chip stacks above the line and nothing
/// scrolls sideways. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit.
///
/// HA-2881's too: under that row, one chart of capabilities delivered over time,
/// drawn for each of the three in the light theme and the dark one. The marks it
/// holds, their tooltips from the keyboard, its colours, and that it fits the
/// width with no label over another.
/// </summary>
public class AmbitionProgressPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    private const string ProgressSection = ".hatch-ambition-progress";

    private const string Chart = ".hatch-ambition-chart";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The chart's words, marks, colours and boxes, and the page's width against the viewport's, read in one script so they are one moment.</summary>
    private const string ChartScript = """
        () => {
          const chart = document.querySelector('.hatch-ambition-chart');
          const all = (selector) => [...(chart?.querySelectorAll(selector) ?? [])];
          const box = (el) => { const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right, width: r.width, height: r.height }; };
          const style = (selector, property) => { const el = chart?.querySelector(selector); return el ? getComputedStyle(el)[property] : null; };
          const token = (name) => {
            const probe = document.createElement('span');
            probe.style.color = `var(${name})`;
            document.body.append(probe);
            const colour = getComputedStyle(probe).color;
            probe.remove();
            return colour;
          };
          return {
            sentence: chart?.querySelector('svg')?.getAttribute('aria-label') ?? null,
            legend: all('.hatch-ambition-chart__legend li').map((li) => li.textContent),
            marks: all('[tabindex="0"]').map((el) => ({ kind: el.className.split(' ')[0].replace('hatch-ambition-chart__', ''), words: el.getAttribute('aria-label'), box: box(el) })),
            labels: all('.hatch-ambition-chart__label').map((el) => ({ words: el.textContent, box: box(el) })),
            ticks: all('.hatch-ambition-chart__tick').map((el) => el.textContent),
            months: all('.hatch-ambition-chart__month').map((el) => el.textContent),
            chartBox: chart ? box(chart) : null,
            plotBox: chart ? box(chart.querySelector('.hatch-ambition-chart__plot')) : null,
            delivered: style('.hatch-ambition-chart__delivered', 'stroke'),
            scope: style('.hatch-ambition-chart__scope', 'stroke'),
            bar: style('.hatch-ambition-chart__bar', 'backgroundColor'),
            fan: style('.hatch-ambition-chart__fan', 'fill'),
            band: style('.hatch-ambition-chart__finish', 'backgroundColor'),
            holds: token('--capability-holds'),
            inFlight: token('--capability-in-flight'),
            notStarted: token('--capability-not-started'),
            ink: token('--ink'),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    /// <summary>The sections' titles in page order, the Progress row's words and boxes, and the page's width against the viewport's, read in one script so they are one moment.</summary>
    private const string MeasureScript = """
        () => {
          const sections = [...document.querySelectorAll('details.hatch-issue-section')];
          const titleOf = (d) => d.querySelector(':scope > summary')?.textContent ?? '';
          const header = document.querySelector('.hatch-ambition-header');
          const progress = sections.find((d) => titleOf(d).startsWith('Progress'));
          const row = progress?.querySelector('.hatch-ambition-progress');
          const chip = row?.querySelector('.hatch-ambition-chip');
          const line = row?.querySelector('.hatch-ambition-progress__line');
          const box = (el) => { const r = el?.getBoundingClientRect(); return r ? { top: r.top, bottom: r.bottom, left: r.left, right: r.right } : null; };
          const top = (title) => { const d = sections.find((s) => titleOf(s).startsWith(title)); return d ? d.getBoundingClientRect().top : null; };
          return {
            titles: sections.map(titleOf),
            progressText: progress ? progress.textContent : null,
            chipText: chip ? chip.textContent : null,
            lineText: line ? line.textContent : null,
            chipBox: box(chip),
            lineBox: box(line),
            headerTop: header ? header.getBoundingClientRect().top : null,
            progressTop: top('Progress'),
            descriptionTop: top('Description'),
            epicsTitle: sections.map(titleOf).find((t) => t.startsWith('Epics (')) ?? null,
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_RendersAtTheDesktopProfile() => RunAsync("AmbitionProgressDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_RendersAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("AmbitionProgressPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync("seeding four ambitions", () => SeedAsync(baseUrl, harness.Services));
            var phone = profile is not null;

            // A range: three of four capabilities delivered, one of them added inside the period.
            var range = await OpenAsync(harness, deadline, baseUrl, seeded.Range, profileName, "range", phone);
            Assert.Equal("First forecast", range.GetProperty("chipText").GetString());
            var rangeLine = range.GetProperty("lineText").GetString()!;
            Assert.StartsWith("Likely done ", rangeLine);
            Assert.EndsWith(", at the pace so far", rangeLine);
            Assert.Equal("Epics (1)", range.GetProperty("epicsTitle").GetString());
            AssertOrder(range);
            AssertRowLayout(range, phone);

            // The chip's tooltip opens from the keyboard: the period, then the capability added in it.
            await harness.Page!.Locator($"{ProgressSection} [tabindex='0']").FocusAsync();
            await harness.WaitForVisibleAsync(deadline, ".hatch-callout");
            var tip = await harness.EvaluateAsync<string>(
                deadline, "reading the chip's tooltip", "() => document.querySelector('.hatch-callout')?.textContent ?? ''");
            output.WriteLine($"{profileName} tooltip: {tip}");
            Assert.Contains("Compared over ", tip);
            Assert.Contains("1 capability was added on ", tip);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-progress-{profileName}-tooltip")}");

            // The chart of the ambition with a range: every mark, and the bar for the one capability in progress.
            var rangeChart = await DrawChartAsync(harness, deadline, profileName, "range", phone);
            Assert.Equal(
                ["Delivered", "Capabilities in the ambition", "In progress", "Today", "Likely finish", "Likely range"],
                Strings(rangeChart, "legend"));
            Assert.StartsWith("3 of 4 capabilities are delivered. Likely done ", rangeChart.GetProperty("sentence").GetString());
            Assert.Equal(["range", "finish", "step", "step", "step", "step", "bar"], Kinds(rangeChart));
            Assert.StartsWith("+1 capability, ", Assert.Single(rangeChart.GetProperty("labels").EnumerateArray()).GetProperty("words").GetString());
            Assert.Equal(["0", "1", "2", "3", "4"], Strings(rangeChart, "ticks"));

            // Each tooltip opens from the keyboard: the bar's counts, and the fan's range in words.
            Assert.Contains("Today: 3 Delivered, 1 In progress, of 4", await FocusAsync(harness, deadline, $"{Chart}__bar"));
            Assert.Contains("Likely to finish ", await FocusAsync(harness, deadline, $"{Chart}__range"));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-chart-{profileName}-range-tooltip")}");

            // Too early: one of three delivered, so two more are needed before there is a forecast.
            var early = await OpenAsync(harness, deadline, baseUrl, seeded.TooEarly, profileName, "too-early", phone);
            Assert.Equal("Too early to say", early.GetProperty("chipText").GetString());
            Assert.Equal("Too early to say: 2 more capabilities must be delivered before there is a forecast", early.GetProperty("lineText").GetString());
            AssertOrder(early);
            AssertRowLayout(early, phone);

            // No range, so no fan and no band.
            var earlyChart = await DrawChartAsync(harness, deadline, profileName, "too-early", phone);
            Assert.Equal(["Delivered", "Capabilities in the ambition", "Today"], Strings(earlyChart, "legend"));
            Assert.Equal(["step"], Kinds(earlyChart));
            Assert.Equal(
                "1 of 3 capabilities are delivered. Too early to say: 2 more capabilities must be delivered before there is a forecast.",
                earlyChart.GetProperty("sentence").GetString());

            // Complete: its one capability delivered.
            var complete = await OpenAsync(harness, deadline, baseUrl, seeded.Complete, profileName, "complete", phone);
            Assert.Equal("Complete", complete.GetProperty("chipText").GetString());
            Assert.Equal("Every capability is delivered", complete.GetProperty("lineText").GetString());
            AssertOrder(complete);
            AssertRowLayout(complete, phone);

            var completeChart = await DrawChartAsync(harness, deadline, profileName, "complete", phone);
            Assert.Equal(["Delivered", "Capabilities in the ambition", "Today"], Strings(completeChart, "legend"));
            Assert.Equal(["step"], Kinds(completeChart));
            Assert.Equal(
                "1 of 1 capability is delivered. Every capability is delivered.",
                completeChart.GetProperty("sentence").GetString());

            // Left of the implementation column: no section, and the epics card still reads Epics.
            await harness.GoToAsync(deadline, $"/issues/{seeded.NotStarted}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-header");
            await WaitForEpicsCardAsync(harness, deadline);
            var left = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the ambition left of implementation", MeasureScript);
            output.WriteLine($"{profileName} /issues/{seeded.NotStarted}: {left}");
            Assert.Equal(JsonValueKind.Null, left.GetProperty("progressText").ValueKind);
            Assert.DoesNotContain("Progress", left.GetProperty("titles").EnumerateArray().Select(t => t.GetString()));
            Assert.Equal("Epics (0)", left.GetProperty("epicsTitle").GetString());
            AssertFits(left, phone);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-progress-{profileName}-not-started")}");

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

    /// <summary>Opens an ambition's page, waits for the Progress row to be drawn with its read, measures and screenshots it.</summary>
    private async Task<JsonElement> OpenAsync(E2eHarness harness, Deadline deadline, string baseUrl, string key, string profileName, string label, bool phone)
    {
        if (label == "range") await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}");
        else await harness.GoToAsync(deadline, $"/issues/{key}");

        await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-header");
        await harness.WaitForVisibleAsync(deadline, ProgressSection);
        await WaitForEpicsCardAsync(harness, deadline);

        var measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the {label} ambition", MeasureScript);
        output.WriteLine($"{profileName} /issues/{key} ({label}): {measured}");
        await harness.EvaluateAsync<bool>(deadline, "scrolling to the Progress section", """
            () => {
              const row = document.querySelector('.hatch-ambition-progress');
              row?.closest('details')?.scrollIntoView({ block: 'center' });
              return !!row;
            }
            """);
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-progress-{profileName}-{label}")}");
        AssertFits(measured, phone);

        return measured;
    }

    /// <summary>The epics card is drawn from the plan's read, after the header and the Progress section; its title gains a count when that read lands.</summary>
    private static Task WaitForEpicsCardAsync(E2eHarness harness, Deadline deadline) =>
        harness.WaitForFunctionAsync(deadline, "waiting for the epics card", """
            () => [...document.querySelectorAll('details.hatch-issue-section')]
              .some((d) => (d.querySelector(':scope > summary')?.textContent ?? '').startsWith('Epics ('))
            """);

    /// <summary>The chart of the open page, drawn in the light theme and then the dark one: measured, screenshotted and checked, and the theme left light.</summary>
    private async Task<JsonElement> DrawChartAsync(E2eHarness harness, Deadline deadline, string profileName, string label, bool phone)
    {
        await harness.WaitForVisibleAsync(deadline, Chart);

        var measured = default(JsonElement);
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", """
                (theme) => {
                  document.documentElement.setAttribute('data-theme', theme);
                  document.activeElement?.blur();
                  document.querySelector('.hatch-ambition-chart')?.scrollIntoView({ block: 'center' });
                  return true;
                }
                """, theme);
            measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the {label} chart", ChartScript);
            output.WriteLine($"{profileName} {label} {theme} chart: {measured}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-chart-{profileName}-{label}-{theme}")}");
            AssertFits(measured, phone);
            AssertChartLayout(measured);
        }

        return measured;
    }

    /// <summary>The colours are the capability bar's tokens, the chart and its labels stay inside the plot's width, and no label stands over another.</summary>
    private static void AssertChartLayout(JsonElement measured)
    {
        string? Colour(string name) => measured.GetProperty(name).ValueKind == JsonValueKind.Null ? null : measured.GetProperty(name).GetString();
        foreach (var (mark, token) in new[] { ("delivered", "holds"), ("scope", "ink"), ("bar", "inFlight"), ("fan", "notStarted"), ("band", "holds") })
            if (Colour(mark) is { } colour) Assert.Equal(Colour(token), colour);

        var chart = measured.GetProperty("chartBox");
        var plot = measured.GetProperty("plotBox");
        Assert.True(chart.GetProperty("right").GetDouble() <= measured.GetProperty("innerWidth").GetDouble() + Tolerance, $"the chart is wider than the page: {measured}");
        Assert.True(plot.GetProperty("height").GetDouble() > 100, $"the plot has no height: {measured}");

        var labels = measured.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("box")).ToList();
        foreach (var label in labels)
        {
            Assert.True(label.GetProperty("left").GetDouble() >= plot.GetProperty("left").GetDouble() - Tolerance, $"a label runs off the left of the plot: {measured}");
            Assert.True(label.GetProperty("right").GetDouble() <= plot.GetProperty("right").GetDouble() + Tolerance, $"a label runs off the right of the plot: {measured}");
        }
        for (var i = 1; i < labels.Count; i++)
            Assert.True(labels[i - 1].GetProperty("right").GetDouble() <= labels[i].GetProperty("left").GetDouble() + Tolerance, $"two labels run into each other: {measured}");

        // A label may reach past today, where the likely range lies on the same line.
        foreach (var band in measured.GetProperty("marks").EnumerateArray().Where(m => m.GetProperty("kind").GetString() == "finish").Select(m => m.GetProperty("box")))
            foreach (var label in labels)
                Assert.False(Overlaps(label, band), $"a label stands over the likely range: {measured}");
    }

    private static bool Overlaps(JsonElement a, JsonElement b) =>
        a.GetProperty("left").GetDouble() < b.GetProperty("right").GetDouble() - Tolerance
        && b.GetProperty("left").GetDouble() < a.GetProperty("right").GetDouble() - Tolerance
        && a.GetProperty("top").GetDouble() < b.GetProperty("bottom").GetDouble() - Tolerance
        && b.GetProperty("top").GetDouble() < a.GetProperty("bottom").GetDouble() - Tolerance;

    /// <summary>Focuses a mark and returns what its tooltip then says.</summary>
    private async Task<string> FocusAsync(E2eHarness harness, Deadline deadline, string selector)
    {
        await deadline.BoundAsync($"focusing {selector}", () => harness.Page!.Locator(selector).FocusAsync());
        await harness.WaitForVisibleAsync(deadline, ".hatch-callout");
        var tip = await harness.EvaluateAsync<string>(
            deadline, "reading the tooltip", "() => [...document.querySelectorAll('.hatch-callout')].map((c) => c.textContent).join(' | ')");
        output.WriteLine($"{selector} tooltip: {tip}");

        return tip;
    }

    private static string?[] Strings(JsonElement measured, string name) =>
        measured.GetProperty(name).EnumerateArray().Select(e => e.GetString()).ToArray();

    private static string?[] Kinds(JsonElement measured) =>
        measured.GetProperty("marks").EnumerateArray().Select(m => m.GetProperty("kind").GetString()).ToArray();

    /// <summary>The order: header card, Progress, then the ambition's own Description.</summary>
    private static void AssertOrder(JsonElement measured)
    {
        var header = measured.GetProperty("headerTop").GetDouble();
        var progress = measured.GetProperty("progressTop").GetDouble();
        var description = measured.GetProperty("descriptionTop").GetDouble();
        Assert.True(header < progress, $"the header does not sit above Progress: {measured}");
        Assert.True(progress < description, $"Progress does not sit above Description: {measured}");
    }

    /// <summary>On the phone the chip stacks above the line; on the desktop it stands beside it.</summary>
    private static void AssertRowLayout(JsonElement measured, bool phone)
    {
        var chip = measured.GetProperty("chipBox");
        var line = measured.GetProperty("lineBox");

        if (phone)
            Assert.True(chip.GetProperty("bottom").GetDouble() <= line.GetProperty("top").GetDouble() + Tolerance, $"the chip is not above the line on the phone: {measured}");
        else
        {
            Assert.True(chip.GetProperty("right").GetDouble() <= line.GetProperty("left").GetDouble() + Tolerance, $"the chip is not beside the line: {measured}");
            Assert.True(chip.GetProperty("top").GetDouble() < line.GetProperty("bottom").GetDouble(), $"the chip and line do not share a row: {measured}");
        }
    }

    /// <summary>The page may not scroll sideways on the phone; on the desktop the same check costs nothing, so it is made there too.</summary>
    private static void AssertFits(JsonElement measured, bool phone)
    {
        var innerWidth = measured.GetProperty("innerWidth").GetDouble();
        Assert.True(
            measured.GetProperty("scrollWidth").GetDouble() <= innerWidth + Tolerance,
            $"the page scrolls sideways{(phone ? " on the phone" : "")}: {measured}");
    }

    private sealed record Seed(string Range, string TooEarly, string Complete, string NotStarted);

    /// <summary>
    /// The implementation column ticked, then four ambitions, each with a
    /// capability or more. The first has four capabilities, three delivered 20,
    /// 12 and 5 days ago, the fourth added 10 days ago and served by an open
    /// epic, and was started 30 days ago. The second has three, one delivered 5 days ago. The third has one,
    /// delivered 3 days ago. The first three are moved into the implementation
    /// column; the fourth stays where it was filed, left of it.
    /// </summary>
    private static async Task<Seed> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var inProgress = statuses.Single(s => s.Name == "In Progress");

        using var ticked = await http.PutAsJsonAsync($"/api/statuses/{inProgress.Id}/implementation", new ImplementationRequest(true), Web);
        var tickedText = await ticked.Content.ReadAsStringAsync();
        Assert.True(ticked.IsSuccessStatusCode, $"PUT /api/statuses/{inProgress.Id}/implementation answered {(int)ticked.StatusCode}: {tickedText}");

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PRG", "PRG"));
        var now = DateTimeOffset.UtcNow;

        // Capability id to the instant it was delivered, and to the instant it was added where that is not the ambition's start.
        var delivered = new Dictionary<long, DateTimeOffset>();
        var added = new Dictionary<long, DateTimeOffset>();
        var started = new Dictionary<string, DateTimeOffset>();
        // Ambition key to its last capability.
        var last = new Dictionary<string, long>();

        async Task<IssueDto> FileAsync(string title, int[] heldDaysAgo, int capabilities, int startedDaysAgo, int? lastAddedDaysAgo = null)
        {
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "ambition", title, null, null, null, null));
            started[ambition.Key] = now.AddDays(-startedDaysAgo);

            for (var i = 0; i < capabilities; i++)
            {
                var capability = (await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities", new($"{title}, part {i + 1}", "Look at it and count"))).Id;
                last[ambition.Key] = capability;
                if (lastAddedDaysAgo is { } ago && i == capabilities - 1) added[capability] = now.AddDays(-ago);
                if (i >= heldDaysAgo.Length) continue;

                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/issues/{ambition.Key}/capabilities/{capability}/verdicts", new("holds", "the staging flow", "aaa1111"));
                delivered[capability] = now.AddDays(-heldDaysAgo[i]);
            }

            return ambition;
        }

        var range = await FileAsync("Orders without a phone call", [20, 12, 5], 4, 30, lastAddedDaysAgo: 10);
        var early = await FileAsync("A partner order form", [5], 3, 20);
        var complete = await FileAsync("Order receipts", [3], 1, 10);
        var notStarted = await FileAsync("Refund policy", [], 1, 0);

        foreach (var ambition in new[] { range, early, complete })
        {
            using var move = await http.PostAsJsonAsync($"/api/issues/{ambition.Key}/move", new IssueMoveRequest(inProgress.Id, null, null), Web);
            var moveText = await move.Content.ReadAsStringAsync();
            Assert.True(move.IsSuccessStatusCode, $"POST /api/issues/{ambition.Key}/move answered {(int)move.StatusCode}: {moveText}");
        }

        // An open epic serving the one capability of the first still to be delivered, so it is in progress.
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "epic", "A form for orders", null, range.Key, null, null));
        using var served = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([last[range.Key]]), Web);
        var servedText = await served.Content.ReadAsStringAsync();
        Assert.True(served.IsSuccessStatusCode, $"PUT /api/issues/{epic.Key}/serves answered {(int)served.StatusCode}: {servedText}");

        // Put every date back, as the report's own case does: the verdicts and the events they came from.
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        foreach (var ambition in new[] { range, early, complete })
        {
            Assert.True(IssueKey.TryParse(ambition.Key, out var projectKey, out var number));
            var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
            issue.StartedAt = started[ambition.Key];

            var events = await db.IssueEvents
                .Where(e => e.IssueId == issue.Id && (e.Kind == EfHatchIssueEvent.CapabilityAdded || e.Kind == EfHatchIssueEvent.CapabilityJudged))
                .ToListAsync();
            foreach (var e in events)
            {
                using var payload = JsonDocument.Parse(e.Payload!);
                var id = payload.RootElement.GetProperty("id").GetInt64();

                e.At = e.Kind == EfHatchIssueEvent.CapabilityAdded
                    ? added.GetValueOrDefault(id, started[ambition.Key])
                    : delivered[id];
            }
        }

        foreach (var verdict in await db.CapabilityVerdicts.Where(v => delivered.Keys.Contains(v.CapabilityId)).ToListAsync())
            verdict.CreatedAt = delivered[verdict.CapabilityId];

        await db.SaveChangesAsync();

        return new Seed(range.Key, early.Key, complete.Key, notStarted.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private static async Task<TResponse> GetAsync<TResponse>(HttpClient http, string path)
    {
        using var response = await http.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
