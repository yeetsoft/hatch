using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2884's acceptance, rendered: a running ambition's Progress section speaks
/// the words of the Written for choice Report mode remembers in this browser.
/// With Team remembered, By stage's columns read Not started, Carved, In flight,
/// In review and Holds, an amber card says "Waiting on a person", a card's
/// tooltip names each epic by key and title, and the chart's legend and
/// tooltips say hold and in flight. With Client remembered, or nothing, the
/// section reads as it did and no issue key appears in it. The counts and the
/// chart's geometry are the same either way, the section has no switch of its
/// own for the choice, and both are drawn in the light theme and the dark one.
/// Run at the desktop viewport in Chromium.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionReaderWordsPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Card = ".hatch-capability-card";

    private const string Switch = ".hatch-ambition-progress__views";

    private const string BuildingEpic = "A form for orders";
    private const string DecidingEpic = "Refunds from the order page";

    private static readonly Regex Key = new(@"[A-Z]+-\d+");

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Everything the section says, and the numbers it draws, in one script so they are one moment:
    /// the words are compared by reader, the figures must not differ.
    /// </summary>
    private const string ReadScript = """
        () => {
          const section = document.querySelector('.hatch-ambition-progress')?.closest('.hatch-ambition-section');
          if (!section) return { found: false, innerWidth: window.innerWidth, scrollWidth: document.documentElement.scrollWidth };
          const texts = (selector) => [...section.querySelectorAll(selector)].map((el) => el.textContent);
          return {
            found: !!section,
            text: section.textContent,
            line: section.querySelector('.hatch-ambition-progress__line')?.textContent ?? null,
            switches: section.querySelectorAll('[role="group"]').length,
            groups: [...section.querySelectorAll('[role="group"]')].map((g) => g.getAttribute('aria-label')),
            pressed: [...section.querySelectorAll('.hatch-ambition-progress__views button[aria-pressed="true"]')].map((b) => b.textContent),
            headings: texts('.hatch-capability-stages__heading'),
            counts: texts('.hatch-capability-stages__count'),
            cards: [...section.querySelectorAll('.hatch-capability-card')].map((c) => ({ text: c.textContent, amber: c.classList.contains('hatch-capability-card--waiting'), waiting: c.querySelector('.hatch-capability-card__waiting')?.textContent ?? null })),
            legend: texts('.hatch-ambition-chart__legend li'),
            sentence: section.querySelector('.hatch-ambition-chart__lines')?.getAttribute('aria-label') ?? null,
            steps: [...section.querySelectorAll('.hatch-ambition-chart__step')].map((s) => ({ tip: s.getAttribute('aria-label'), style: s.getAttribute('style') })),
            bar: (() => { const b = section.querySelector('.hatch-ambition-chart__bar'); return b ? { tip: b.getAttribute('aria-label'), style: b.getAttribute('style') } : null; })(),
            ticks: texts('.hatch-ambition-chart__tick'),
            paths: [...section.querySelectorAll('.hatch-ambition-chart__lines path')].map((p) => p.getAttribute('d')),
            today: section.querySelector('.hatch-ambition-chart__today')?.getAttribute('x1') ?? null,
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheProgressSection_SpeaksTheReadersWords_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AmbitionReaderWordsDesktop");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var ambition = await deadline.BoundAsync("seeding an ambition", () => SeedAsync(baseUrl, harness.Services));

            // Reduced motion, so a picture taken right after the theme changes is not caught halfway between the two.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{ambition}", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-chart");

            // Team: By stage, then Over time.
            var team = await ReadStageAsync(harness, deadline, ambition, "team");
            var teamChart = await ReadChartAsync(harness, deadline, ambition, "team");

            // Client, remembered: the same two views.
            var client = await ReadStageAsync(harness, deadline, ambition, "client");
            var clientChart = await ReadChartAsync(harness, deadline, ambition, "client");

            // Nothing remembered, and something unreadable, both read as Client.
            var nothing = await ReadStageAsync(harness, deadline, ambition, null);
            var nothingChart = await ReadChartAsync(harness, deadline, ambition, null);
            var garbage = await ReadStageAsync(harness, deadline, ambition, "someone else");

            // Team's words.
            Assert.Equal(["Not started 1", "Carved 1", "In flight 2", "In review 1", "Holds 1"], Strings(team, "headings", Collapse));
            Assert.Equal("Waiting on a person", Cards(team).Single(c => c.GetProperty("amber").GetBoolean()).GetProperty("waiting").GetString());
            Assert.Contains("hold", team.GetProperty("line").GetString());
            Assert.DoesNotContain("delivered", team.GetProperty("line").GetString()!, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["Hold", "Capabilities in the ambition", "In flight", "Today"], LegendOf(teamChart));
            var teamTips = teamChart.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("tip").GetString()!).ToList();
            Assert.Contains(teamTips, tip => tip.Contains("came to hold"));
            Assert.DoesNotContain(teamTips, tip => tip.Contains("delivered", StringComparison.OrdinalIgnoreCase));
            Assert.Matches(@"^Today: \d+ holds?, \d+ in flight, of \d+$", teamChart.GetProperty("bar").GetProperty("tip").GetString()!);
            Assert.Contains("hold", teamChart.GetProperty("sentence").GetString());
            Assert.DoesNotContain("delivered", teamChart.GetProperty("sentence").GetString()!, StringComparison.OrdinalIgnoreCase);

            // Client's words, as they were: Planned, Building and Delivered, and no key anywhere in the section.
            foreach (var read in new[] { client, nothing, garbage })
            {
                Assert.Equal(["Not started 1", "Planned 1", "Building 2", "In review 1", "Delivered 1"], Strings(read, "headings", Collapse));
                Assert.Equal("Waiting on a decision", Cards(read).Single(c => c.GetProperty("amber").GetBoolean()).GetProperty("waiting").GetString());
                Assert.DoesNotMatch(Key, read.GetProperty("text").GetString()!);
                Assert.Contains("delivered", read.GetProperty("line").GetString());
            }

            foreach (var chart in new[] { clientChart, nothingChart })
            {
                Assert.Equal(["Delivered", "Capabilities in the ambition", "In progress", "Today"], LegendOf(chart));
                var tips = chart.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("tip").GetString()!).ToList();
                Assert.Contains(tips, tip => tip.Contains("delivered"));
                Assert.DoesNotContain(tips, tip => tip.Contains("hold"));
                Assert.Matches(@"^Today: \d+ Delivered, \d+ In progress, of \d+$", chart.GetProperty("bar").GetProperty("tip").GetString()!);
                Assert.DoesNotMatch(Key, chart.GetProperty("text").GetString()!);
            }

            // No second switch: the one group in the section is the Progress view's.
            foreach (var read in new[] { team, client, teamChart, clientChart })
            {
                Assert.Equal(["Progress view"], Strings(read, "groups"));
                Assert.DoesNotContain("Written for", read.GetProperty("text").GetString()!);
            }

            // The figures are the same either way: counts, cards, ticks, lines, steps and the bar.
            // Counts and ticks are day-granular, so they are exact. The page reads "now" from the server at each
            // load, and the line ends, today's line, the bar and any step dated today are placed from it, so two
            // loads some seconds apart draw them a hair apart: those are compared within a tolerance.
            Assert.Equal(Strings(client, "counts"), Strings(team, "counts"));
            Assert.Equal(
                Cards(client).Select(c => c.GetProperty("amber").GetBoolean()).ToArray(),
                Cards(team).Select(c => c.GetProperty("amber").GetBoolean()).ToArray());
            Assert.Equal(clientChart.GetProperty("ticks").GetRawText(), teamChart.GetProperty("ticks").GetRawText());

            var clientPaths = Strings(clientChart, "paths");
            var teamPaths = Strings(teamChart, "paths");
            Assert.Equal(clientPaths.Length, teamPaths.Length);
            for (var i = 0; i < clientPaths.Length; i++)
                SameFigures($"line {i}", clientPaths[i]!, teamPaths[i]!);

            SameFigures("today", clientChart.GetProperty("today").GetRawText(), teamChart.GetProperty("today").GetRawText());

            var clientSteps = clientChart.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("style").GetString()).ToArray();
            var teamSteps = teamChart.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("style").GetString()).ToArray();
            Assert.Equal(clientSteps.Length, teamSteps.Length);
            for (var i = 0; i < clientSteps.Length; i++)
                SameFigures($"step {i}", clientSteps[i]!, teamSteps[i]!);

            SameFigures(
                "bar", clientChart.GetProperty("bar").GetProperty("style").GetString()!, teamChart.GetProperty("bar").GetProperty("style").GetString()!);

            // The tooltips, hovered: Team names each epic by key and title, Client by title alone.
            await harness.EvaluateAsync<bool>(deadline, "remembering Team", "() => { localStorage.setItem('hatch.report.reader', 'team'); localStorage.setItem('hatch.ambition.progress.view', 'stage'); return true; }");
            await harness.GoToAsync(deadline, $"/issues/{ambition}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-capability-stages");
            var teamTip = await HoverCardAsync(harness, deadline, "Part 4");
            output.WriteLine($"team tooltip: {teamTip}");
            Assert.Matches(@"^Capability 4[A-Z]+-\d+ " + Regex.Escape(BuildingEpic) + "$", teamTip);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "ambition-words-team-tooltip-epic")}");
            var teamDeciding = await HoverCardAsync(harness, deadline, "Part 6");
            Assert.Matches(@"^Capability 6[A-Z]+-\d+ " + Regex.Escape(DecidingEpic) + "$", teamDeciding);

            await harness.EvaluateAsync<bool>(deadline, "remembering Client", "() => { localStorage.setItem('hatch.report.reader', 'client'); return true; }");
            await harness.GoToAsync(deadline, $"/issues/{ambition}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-capability-stages");
            var clientTip = await HoverCardAsync(harness, deadline, "Part 4");
            Assert.Equal($"Capability 4{BuildingEpic}", clientTip);
            Assert.DoesNotMatch(Key, clientTip);
            var clientDelivered = await HoverCardAsync(harness, deadline, "Part 1");
            Assert.Equal("Capability 1Delivered. No open epic serves it.", clientDelivered);

            await harness.EvaluateAsync<bool>(deadline, "remembering Team", "() => { localStorage.setItem('hatch.report.reader', 'team'); return true; }");
            await harness.GoToAsync(deadline, $"/issues/{ambition}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-capability-stages");
            Assert.Equal("Capability 1Holds. No open epic serves it.", await HoverCardAsync(harness, deadline, "Part 1"));

            // The chart's tooltip, hovered, in Team's words.
            await harness.EvaluateAsync<bool>(deadline, "choosing Over time", "() => { localStorage.setItem('hatch.ambition.progress.view', 'time'); return true; }");
            await harness.GoToAsync(deadline, $"/issues/{ambition}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-chart");
            // A step is a line with no width, so it is reached from the keyboard, as the by-stage case reaches its cards.
            await deadline.BoundAsync("focusing a step", () => harness.Page!.Locator(".hatch-ambition-chart__step[aria-label*=\"came to hold\"]").First.FocusAsync());
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the step's tooltip",
                "() => [...document.querySelectorAll('.hatch-callout')].some((c) => /came to hold, \\d+ hold/.test(c.textContent))");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "ambition-words-team-chart-tooltip")}");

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

    /// <summary>Remembers the reader (or none, or a value nothing reads), shows By stage, and reads the section in each theme, so the picture is taken in both.</summary>
    private async Task<JsonElement> ReadStageAsync(E2eHarness harness, Deadline deadline, string key, string? reader)
    {
        await RememberAsync(harness, deadline, reader, "stage");
        await harness.GoToAsync(deadline, $"/issues/{key}");
        await harness.WaitForVisibleAsync(deadline, ".hatch-capability-stages");

        return await ReadInEachThemeAsync(harness, deadline, $"stage-{reader ?? "nothing"}".Replace(' ', '-'));
    }

    private async Task<JsonElement> ReadChartAsync(E2eHarness harness, Deadline deadline, string key, string? reader)
    {
        await RememberAsync(harness, deadline, reader, "time");
        await harness.GoToAsync(deadline, $"/issues/{key}");
        await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-chart");

        return await ReadInEachThemeAsync(harness, deadline, $"chart-{reader ?? "nothing"}".Replace(' ', '-'));
    }

    private async Task<JsonElement> ReadInEachThemeAsync(E2eHarness harness, Deadline deadline, string label)
    {
        JsonElement light = default;
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", """
                (theme) => {
                  document.documentElement.setAttribute('data-theme', theme);
                  document.activeElement?.blur();
                  return true;
                }
                """, theme);
            var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading {label} in {theme}", ReadScript);
            output.WriteLine($"{label} {theme}: {read}");
            Assert.True(read.GetProperty("found").GetBoolean(), "the Progress section is not on the page");
            Assert.True(read.GetProperty("scrollWidth").GetDouble() <= read.GetProperty("innerWidth").GetDouble() + 0.5, $"the page scrolls sideways: {read}");
            // The section itself, scrolled to the top of the window: a picture of the page from its head would stop short of it.
            await harness.EvaluateAsync<bool>(deadline, "scrolling to the section", "() => { document.querySelector('.hatch-ambition-progress').closest('.hatch-ambition-section').scrollIntoView({ block: 'start' }); return true; }");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-words-{label}-{theme}")}");
            light = read;
        }

        return light;
    }

    /// <summary>The store is set from the page, so the next load reads what a browser that remembered it would.</summary>
    private static Task RememberAsync(E2eHarness harness, Deadline deadline, string? reader, string view) =>
        harness.EvaluateAsync<bool>(
            deadline, $"remembering {reader ?? "no reader"} and {view}", """
            ([reader, view]) => {
              if (reader === null) localStorage.removeItem('hatch.report.reader');
              else localStorage.setItem('hatch.report.reader', reader);
              localStorage.setItem('hatch.ambition.progress.view', view);
              return true;
            }
            """, new object?[] { reader, view });

    private static async Task<string> HoverCardAsync(E2eHarness harness, Deadline deadline, string shortName)
    {
        await harness.EvaluateAsync<bool>(deadline, "dropping focus", "() => { document.activeElement?.blur(); return true; }");
        await deadline.BoundAsync("moving off the cards", () => harness.Page!.Mouse.MoveAsync(0, 0));
        await harness.WaitForHiddenAsync(deadline, ".hatch-callout");
        await deadline.BoundAsync("hovering a card", () => harness.Page!.Locator($"{Card}:has-text(\"{shortName}\")").HoverAsync());
        await harness.WaitForVisibleAsync(deadline, ".hatch-callout");

        return await harness.EvaluateAsync<string>(
            deadline, "reading the tooltip", "() => [...document.querySelectorAll('.hatch-callout')].map((c) => c.textContent).join(' | ')");
    }

    /// <summary>
    /// 0.01 of an x-unit is about eight minutes on this axis (about 59 days across), and the whole of
    /// <see cref="CaseBudgetSeconds"/> moves "now" by under 0.003, so a slow runner passes and a figure
    /// drawn from a different day or a different value does not.
    /// </summary>
    private const double Tolerance = 0.01;

    private static readonly Regex Number = new(@"-?\d+(\.\d+)?");

    /// <summary>The same words and the same figures: the text between the numbers is equal, and each pair of numbers is within <see cref="Tolerance"/>.</summary>
    private static void SameFigures(string figure, string expected, string actual)
    {
        var want = Number.Matches(expected);
        var got = Number.Matches(actual);
        Assert.True(want.Count == got.Count, $"{figure}: expected {expected} but got {actual}");
        Assert.True(Number.Replace(expected, "#") == Number.Replace(actual, "#"), $"{figure}: expected {expected} but got {actual}");
        for (var i = 0; i < want.Count; i++)
        {
            var (a, b) = (double.Parse(want[i].Value, System.Globalization.CultureInfo.InvariantCulture), double.Parse(got[i].Value, System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(Math.Abs(a - b) <= Tolerance, $"{figure}: number {i} differs by more than {Tolerance}: expected {expected} but got {actual}");
        }
    }

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string?[] Strings(JsonElement read, string name, Func<string, string>? tidy = null) =>
        read.GetProperty(name).EnumerateArray().Select(e => e.GetString() is { } s && tidy is not null ? tidy(s) : e.GetString()).ToArray();

    private static List<JsonElement> Cards(JsonElement read) => read.GetProperty("cards").EnumerateArray().ToList();

    private static string?[] LegendOf(JsonElement read) => Strings(read, "legend");

    /// <summary>
    /// The implementation column ticked, then one ambition moved into it with six
    /// capabilities: one with a holds verdict; one no epic serves; one served by an
    /// epic left where it was filed; one by an epic in In Progress; one by an epic
    /// in In Review; and one by an epic in In Progress with a hold-level question
    /// open on it. It is the by-stage case's own first ambition, so the seven
    /// stand where they stand there.
    /// </summary>
    private static async Task<string> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var statuses = await GetAsync<StatusDto[]>(http, "/api/statuses");
        var inProgress = statuses.Single(s => s.Name == "In Progress");
        var inReview = statuses.Single(s => s.Name == "In Review");

        using (var ticked = await http.PutAsJsonAsync($"/api/statuses/{inProgress.Id}/implementation", new ImplementationRequest(true), Web))
            Assert.True(ticked.IsSuccessStatusCode, $"ticking the implementation column answered {(int)ticked.StatusCode}");

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PRG", "PRG"));

        var six = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "ambition", "Orders without a phone call", null, null, null, null));
        var capabilities = new List<long>();
        for (var i = 1; i <= 6; i++)
            capabilities.Add((await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                http, $"/api/issues/{six.Key}/capabilities", new($"Orders, part {i}", "Look at it and count", null, $"Part {i}"))).Id);

        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/issues/{six.Key}/capabilities/{capabilities[0]}/verdicts", new("holds", "the staging flow", "aaa1111"));

        async Task<IssueDto> EpicAsync(string title, int capability)
        {
            var epic = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "epic", title, null, six.Key, null, null));
            using var served = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([capabilities[capability - 1]]), Web);
            Assert.True(served.IsSuccessStatusCode, $"PUT /api/issues/{epic.Key}/serves answered {(int)served.StatusCode}");

            return epic;
        }

        await EpicAsync("Order mail", 3);
        var building = await EpicAsync(BuildingEpic, 4);
        var reviewing = await EpicAsync("A receipt for each order", 5);
        var deciding = await EpicAsync(DecidingEpic, 6);

        var question = await PostAsync<CommentCreateRequest, CommentDto>(
            http, $"/api/issues/{deciding.Key}/comments",
            new("Which provider should refunds go through?", "question", null, [new("first provider", "Cheaper", true), new("second provider", "Faster")]));
        using (var level = await http.PutAsJsonAsync(
                   $"/api/issues/{deciding.Key}/questions/{question.Id}/level", new QuestionLevelRequest(QuestionLevels.HoldName), Web))
            Assert.True(level.IsSuccessStatusCode, $"setting the question's level answered {(int)level.StatusCode}");

        // Stood in their columns directly, as the report's own case does: a column's gates are not what this case reads.
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        foreach (var (dto, status) in new[]
                 {
                     (six, inProgress.Id), (building, inProgress.Id), (reviewing, inReview.Id), (deciding, inProgress.Id),
                 })
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
            issue.StatusId = status;
            if (dto.Key == six.Key) (issue.StartedAt, issue.Rank) = (DateTimeOffset.UtcNow.AddDays(-30), 1);
        }

        await db.SaveChangesAsync();

        return six.Key;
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
