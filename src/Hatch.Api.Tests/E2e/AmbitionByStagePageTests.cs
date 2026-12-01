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
/// HA-2882's acceptance, rendered: a running ambition's Progress section holds a
/// switch, Over time | By stage, under the likely-finish line. A first visit
/// shows the chart; By stage shows five columns, each headed with how many
/// capabilities stand in it, and the browser remembers the choice for every
/// ambition. Two ambitions are read: one with a capability in each column and one
/// waiting on a decision, and one with a single capability, so four columns are
/// empty. The counts are held against the header's bar, the dots against the
/// report card's, the tooltips are opened from the keyboard, and on the phone
/// the columns stack and nothing scrolls sideways, in the light theme and the
/// dark one. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionByStagePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    private const string Stages = ".hatch-capability-stages";

    private const string Card = ".hatch-capability-card";

    private const string Switch = ".hatch-ambition-progress__views";

    private const string LongWord = "Reconciliationofeveryoutstandingsupplierinvoices";

    private const string PlannedEpic = "Order mail";
    private const string BuildingEpic = "A form for orders";
    private const string ReviewEpic = "A receipt for each order";
    private const string DecidingEpic = "Refunds from the order page";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The columns, their cards, colours and boxes, the header bar's words and the page's width against the viewport's, read in one script so they are one moment.</summary>
    private const string MeasureScript = """
        () => {
          const box = (el) => { const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; };
          const token = (name) => {
            const probe = document.createElement('span');
            probe.style.color = `var(${name})`;
            document.body.append(probe);
            const colour = getComputedStyle(probe).color;
            probe.remove();
            return colour;
          };
          const dot = (el) => {
            const s = getComputedStyle(el);
            return { tone: [...el.classList].find((c) => c.startsWith('hatch-capability-dot--')) ?? null, background: s.backgroundColor, border: s.borderTopColor, line: s.borderTopStyle, ink: s.color, width: s.width, height: s.height };
          };
          const columns = [...document.querySelectorAll('.hatch-capability-stages__column')].map((column) => ({
            heading: column.querySelector('h3')?.textContent ?? null,
            count: Number(column.querySelector('.hatch-capability-stages__count')?.textContent),
            empty: column.querySelector('.hatch-capability-stages__empty')?.textContent ?? null,
            box: box(column),
            cards: [...column.querySelectorAll('.hatch-capability-card')].map((card) => ({
              number: Number(card.querySelector('.hatch-capability-dot')?.textContent),
              text: card.textContent,
              waiting: card.querySelector('.hatch-capability-card__waiting')?.textContent ?? null,
              amber: card.classList.contains('hatch-capability-card--waiting'),
              border: getComputedStyle(card).borderTopColor,
              background: getComputedStyle(card).backgroundColor,
              dot: dot(card.querySelector('.hatch-capability-dot')),
              box: box(card),
            })),
          }));
          return {
            columns,
            chart: !!document.querySelector('.hatch-ambition-chart'),
            pressed: [...document.querySelectorAll('.hatch-ambition-progress__views button[aria-pressed="true"]')].map((b) => b.textContent),
            parts: [...document.querySelectorAll('.hatch-ambition-progress__views button')].map((b) => b.textContent),
            line: document.querySelector('.hatch-ambition-progress__line')?.textContent ?? null,
            chip: document.querySelector('.hatch-ambition-progress .hatch-ambition-chip')?.textContent ?? null,
            bar: document.querySelector('.hatch-ambition-header .hatch-ambition-bar')?.getAttribute('aria-label') ?? null,
            holds: token('--capability-holds'),
            inFlight: token('--capability-in-flight'),
            waiting: token('--capability-waiting'),
            notStarted: token('--capability-not-started'),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
          };
        }
        """;

    /// <summary>The first report card's dots, measured as the stage view's are.</summary>
    private const string ReportDotsScript = """
        () => [...document.querySelector('.hatch-ambition-card').querySelectorAll('.hatch-capability-dot')].map((el) => {
          const s = getComputedStyle(el);
          return { number: Number(el.textContent), tone: [...el.classList].find((c) => c.startsWith('hatch-capability-dot--')) ?? null, background: s.backgroundColor, border: s.borderTopColor, line: s.borderTopStyle, ink: s.color, width: s.width, height: s.height };
        })
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheStageView_RendersAtTheDesktopProfile() => RunAsync("AmbitionByStageDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheStageView_RendersAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("AmbitionByStagePhone", "phone", DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync("seeding two ambitions", () => SeedAsync(baseUrl, harness.Services));
            var phone = profile is not null;

            // A first visit: the switch, pressed on Over time, and the chart under it.
            // Reduced motion, so a picture taken right after the theme changes is not caught halfway between the two.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{seeded.Six}", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-chart");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-header .hatch-ambition-bar");
            var first = await MeasureAsync(harness, deadline, $"{profileName} first visit");
            Assert.Equal(["Over time", "By stage"], Strings(first, "parts"));
            Assert.Equal(["Over time"], Strings(first, "pressed"));
            Assert.True(first.GetProperty("chart").GetBoolean());
            Assert.Empty(first.GetProperty("columns").EnumerateArray());
            output.WriteLine($"saved {await ShootAsync(harness, deadline, $"ambition-stages-{profileName}-over-time")}");

            await harness.ClickAsync(deadline, $"{Switch} button:has-text(\"By stage\")");
            await harness.WaitForVisibleAsync(deadline, Stages);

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
                var drawn = await MeasureAsync(harness, deadline, $"{profileName} {theme} by stage");
                output.WriteLine($"saved {await ShootAsync(harness, deadline, $"ambition-stages-{profileName}-{theme}")}");

                AssertSix(drawn);
                AssertColours(drawn);
                AssertCountsAgreeWithTheBar(drawn);
                AssertLayout(drawn, phone);

                // The chip and line show in both views, saying what they said.
                Assert.Equal(first.GetProperty("line").GetString(), drawn.GetProperty("line").GetString());
                Assert.Equal(first.GetProperty("chip").GetString(), drawn.GetProperty("chip").GetString());
            }

            // Tab from the switch reaches the first card, which opens its tooltip: no open epic serves it.
            await deadline.BoundAsync("focusing the switch", () => harness.Page!.Locator($"{Switch} button:has-text(\"By stage\")").FocusAsync());
            await harness.PressKeyAsync(deadline, "Tab");
            var reached = await TooltipAsync(harness, deadline);
            Assert.Equal("Capability 2No open epic serves it yet.", reached);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-stages-{profileName}-tooltip-none")}");

            // The next Tab moves on to the next card, and one tooltip is open at a time.
            await harness.PressKeyAsync(deadline, "Tab");
            await WaitForTooltipAsync(harness, deadline, $"Capability 3{PlannedEpic}");

            foreach (var (number, expected) in new[]
                     {
                         (4, $"Capability 4{BuildingEpic}"),
                         (6, $"Capability 6{DecidingEpic}"),
                         (1, "Capability 1Delivered. No open epic serves it."),
                     })
            {
                // Tabbed to rather than focused from script, so the browser calls the focus visible.
                await TabToAsync(harness, deadline, number);
                await WaitForTooltipAsync(harness, deadline, expected);
                if (number == 4) output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-stages-{profileName}-tooltip-epic")}");
            }

            // A pointer resting on a card opens it too; a finger does not.
            if (!phone)
            {
                await harness.EvaluateAsync<bool>(deadline, "dropping focus", "() => { document.activeElement?.blur(); return true; }");
                await deadline.BoundAsync("hovering a card", () => harness.Page!.Locator($"{Card}:has-text(\"{ReviewCapability}\")").HoverAsync());
                await WaitForTooltipAsync(harness, deadline, $"Capability 5{ReviewEpic}");
            }

            // The choice outlasts a reload, and holds for the other ambition, whose four empty columns are still drawn.
            await harness.GoToAsync(deadline, $"/issues/{seeded.Six}");
            await harness.WaitForVisibleAsync(deadline, Stages);
            var reloaded = await MeasureAsync(harness, deadline, $"{profileName} reloaded");
            Assert.Equal(["By stage"], Strings(reloaded, "pressed"));
            Assert.False(reloaded.GetProperty("chart").GetBoolean());
            AssertSix(reloaded);

            await harness.GoToAsync(deadline, $"/issues/{seeded.One}");
            await harness.WaitForVisibleAsync(deadline, Stages);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-header .hatch-ambition-bar");
            var one = await MeasureAsync(harness, deadline, $"{profileName} one capability");
            output.WriteLine($"saved {await ShootAsync(harness, deadline, $"ambition-stages-{profileName}-one")}");
            Assert.Equal(["Not started 1", "Planned 0", "Building 0", "In review 0", "Delivered 0"], Headings(one));
            Assert.Equal(
                [null, "No capabilities", "No capabilities", "No capabilities", "No capabilities"],
                one.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("empty").GetString()).ToArray());
            AssertCountsAgreeWithTheBar(one);
            AssertLayout(one, phone);

            // Back over time, and that is remembered in turn.
            await harness.ClickAsync(deadline, $"{Switch} button:has-text(\"Over time\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-chart");
            await harness.GoToAsync(deadline, $"/issues/{seeded.Six}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-chart");
            await harness.WaitForHiddenAsync(deadline, Stages);

            // The dots are the report card's: the same colours, line and size for each state, capability by capability.
            var stageDots = reloaded.GetProperty("columns").EnumerateArray()
                .SelectMany(c => c.GetProperty("cards").EnumerateArray())
                .ToDictionary(c => c.GetProperty("number").GetInt32(), c => c.GetProperty("dot"));
            await harness.GoToAsync(deadline, "/ambitions?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ambition-card .hatch-capability-dot");
            await harness.EvaluateAsync<bool>(deadline, "setting the light theme", "() => { document.documentElement.setAttribute('data-theme', 'light'); return true; }");
            var report = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the report card's dots", ReportDotsScript);
            output.WriteLine($"{profileName} report dots: {report}");
            Assert.Equal(6, report.GetArrayLength());
            foreach (var dot in report.EnumerateArray())
                foreach (var property in new[] { "tone", "background", "border", "line", "ink", "width", "height" })
                    Assert.Equal(dot.GetProperty(property).GetString(), stageDots[dot.GetProperty("number").GetInt32()].GetProperty(property).GetString());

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

    private async Task<JsonElement> MeasureAsync(E2eHarness harness, Deadline deadline, string label)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {label}", MeasureScript);
        output.WriteLine($"{label}: {measured}");

        var innerWidth = measured.GetProperty("innerWidth").GetDouble();
        Assert.True(measured.GetProperty("scrollWidth").GetDouble() <= innerWidth + Tolerance, $"the page scrolls sideways: {measured}");

        return measured;
    }

    /// <summary>The whole page, so a column below the fold is in the picture.</summary>
    private static Task<string> ShootAsync(E2eHarness harness, Deadline deadline, string label) =>
        harness.FullPageScreenshotAsync(deadline, label);

    private static async Task<string> TooltipAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.WaitForVisibleAsync(deadline, ".hatch-callout");
        return await harness.EvaluateAsync<string>(
            deadline, "reading the tooltip", "() => [...document.querySelectorAll('.hatch-callout')].map((c) => c.textContent).join(' | ')");
    }

    private static Task WaitForTooltipAsync(E2eHarness harness, Deadline deadline, string expected) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for the tooltip {expected}",
            "(expected) => [...document.querySelectorAll('.hatch-callout')].map((c) => c.textContent).join(' | ') === expected", expected);

    /// <summary>Focuses the card before the one numbered <paramref name="number"/> in page order, or the switch before the first, and presses Tab.</summary>
    private static async Task TabToAsync(E2eHarness harness, Deadline deadline, int number)
    {
        await harness.EvaluateAsync<bool>(
            deadline, $"focusing what comes before capability {number}", """
            (number) => {
              const cards = [...document.querySelectorAll('.hatch-capability-card')];
              const at = cards.findIndex((c) => Number(c.querySelector('.hatch-capability-dot').textContent) === number);
              const before = at > 0 ? cards[at - 1] : [...document.querySelectorAll('.hatch-ambition-progress__views button')].at(-1);
              before.focus();
              return true;
            }
            """, number);
        await harness.PressKeyAsync(deadline, "Tab");
    }

    private static string?[] Strings(JsonElement measured, string name) =>
        measured.GetProperty(name).EnumerateArray().Select(e => e.GetString()).ToArray();

    private static string?[] Headings(JsonElement measured) =>
        measured.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("heading").GetString()).ToArray();

    /// <summary>The six capabilities' headings, the cards in each column in position order, their dots and their words.</summary>
    private static void AssertSix(JsonElement measured)
    {
        Assert.Equal(["Not started 1", "Planned 1", "Building 2", "In review 1", "Delivered 1"], Headings(measured));

        var columns = measured.GetProperty("columns").EnumerateArray().ToList();
        Assert.Equal(
            ["2", "3", "4,6", "5", "1"],
            columns.Select(c => string.Join(',', c.GetProperty("cards").EnumerateArray().Select(card => card.GetProperty("number").GetInt32()))).ToArray());
        Assert.All(columns, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("empty").ValueKind));

        var cards = Cards(measured);
        var tones = new Dictionary<int, string> { [1] = "holds", [2] = "not-started", [3] = "in-flight", [4] = "in-flight", [5] = "in-flight", [6] = "waiting" };
        foreach (var card in cards)
        {
            var number = card.GetProperty("number").GetInt32();
            Assert.Equal($"hatch-capability-dot--{tones[number]}", card.GetProperty("dot").GetProperty("tone").GetString());
            Assert.Equal(number == 6, card.GetProperty("amber").GetBoolean());
            Assert.Equal(number == 6 ? "Waiting on a decision" : null, card.GetProperty("waiting").GetString());
        }

        Assert.Equal($"2{NotStartedCapability}", cards.Single(c => c.GetProperty("number").GetInt32() == 2).GetProperty("text").GetString());
        Assert.Equal($"6{WaitingCapability}Waiting on a decision", cards.Single(c => c.GetProperty("number").GetInt32() == 6).GetProperty("text").GetString());
    }

    private static List<JsonElement> Cards(JsonElement measured) =>
        measured.GetProperty("columns").EnumerateArray().SelectMany(c => c.GetProperty("cards").EnumerateArray()).ToList();

    /// <summary>The dots and the amber card take the capability bar's tokens, whichever the theme.</summary>
    private static void AssertColours(JsonElement measured)
    {
        string Token(string name) => measured.GetProperty(name).GetString()!;
        foreach (var card in Cards(measured))
        {
            var dot = card.GetProperty("dot");
            var tone = dot.GetProperty("tone").GetString()!["hatch-capability-dot--".Length..];
            var token = Token(tone switch { "holds" => "holds", "in-flight" => "inFlight", "waiting" => "waiting", _ => "notStarted" });
            Assert.Equal(token, dot.GetProperty("border").GetString());
            if (tone == "holds") Assert.Equal(token, dot.GetProperty("background").GetString());

            if (card.GetProperty("amber").GetBoolean()) Assert.Equal(Token("waiting"), card.GetProperty("border").GetString());
            else Assert.NotEqual(Token("waiting"), card.GetProperty("border").GetString());
        }
    }

    /// <summary>Delivered with holds, Not started with not started, the three between with in flight plus waiting, and the amber cards with waiting.</summary>
    private static void AssertCountsAgreeWithTheBar(JsonElement measured)
    {
        // "1 hold, 3 in flight, 1 waiting on a person, 1 not started", in that order.
        var bar = measured.GetProperty("bar").GetString()!.Split(", ").Select(part => int.Parse(part.Split(' ')[0])).ToArray();
        var counts = measured.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("count").GetInt32()).ToArray();

        Assert.Equal(bar[0], counts[4]);
        Assert.Equal(bar[3], counts[0]);
        Assert.Equal(bar[1] + bar[2], counts[1] + counts[2] + counts[3]);
        Assert.Equal(bar[2], Cards(measured).Count(c => c.GetProperty("amber").GetBoolean()));
    }

    /// <summary>Side by side on the desktop; on the phone one under another. Every card stays inside the viewport.</summary>
    private static void AssertLayout(JsonElement measured, bool phone)
    {
        var boxes = measured.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("box")).ToList();
        Assert.Equal(5, boxes.Count);
        double Edge(JsonElement box, string name) => box.GetProperty(name).GetDouble();

        for (var i = 1; i < boxes.Count; i++)
        {
            if (phone)
            {
                Assert.True(Edge(boxes[i - 1], "bottom") <= Edge(boxes[i], "top") + Tolerance, $"the columns do not stack on the phone: {measured}");
                Assert.True(Math.Abs(Edge(boxes[0], "left") - Edge(boxes[i], "left")) <= Tolerance, $"the stacked columns are not in line: {measured}");
            }
            else
            {
                Assert.True(Edge(boxes[i - 1], "right") <= Edge(boxes[i], "left") + Tolerance, $"the columns are not side by side: {measured}");
                Assert.True(Math.Abs(Edge(boxes[0], "top") - Edge(boxes[i], "top")) <= Tolerance, $"the columns do not start on one line: {measured}");
            }
        }

        foreach (var column in measured.GetProperty("columns").EnumerateArray())
            foreach (var card in column.GetProperty("cards").EnumerateArray())
                Assert.True(
                    Edge(card.GetProperty("box"), "right") <= Edge(column.GetProperty("box"), "right") + Tolerance,
                    $"a card is wider than its column: {measured}");
    }

    private const string NotStartedCapability = "Part 2";
    private const string ReviewCapability = "Part 5";
    private const string WaitingCapability = "Part 6";

    private sealed record Seed(string Six, string One);

    /// <summary>
    /// The implementation column ticked, then two ambitions moved into it. The
    /// first has six capabilities: one with a holds verdict; one no epic serves;
    /// one served by an epic left where it was filed; one by an epic in In
    /// Progress; one by an epic in In Review; and one by an epic in In Progress
    /// with a hold-level question open on it. The fourth's name holds one long
    /// word. The second ambition has one capability and no epic.
    /// </summary>
    private static async Task<Seed> SeedAsync(string baseUrl, IServiceProvider services)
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
        {
            var written = i == 4 ? $"Part 4 {LongWord}" : $"Part {i}";
            capabilities.Add((await PostAsync<CapabilityCreateRequest, CapabilityDto>(
                http, $"/api/issues/{six.Key}/capabilities", new($"Orders, part {i}", "Look at it and count", null, written))).Id);
        }

        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/issues/{six.Key}/capabilities/{capabilities[0]}/verdicts", new("holds", "the staging flow", "aaa1111"));

        var one = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "ambition", "Order receipts", null, null, null, null));
        await PostAsync<CapabilityCreateRequest, CapabilityDto>(
            http, $"/api/issues/{one.Key}/capabilities", new("A receipt is sent", "Look at it and count", null, "Receipts"));

        async Task<IssueDto> EpicAsync(string title, int capability)
        {
            var epic = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "epic", title, null, six.Key, null, null));
            using var served = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([capabilities[capability - 1]]), Web);
            Assert.True(served.IsSuccessStatusCode, $"PUT /api/issues/{epic.Key}/serves answered {(int)served.StatusCode}");

            return epic;
        }

        await EpicAsync(PlannedEpic, 3);
        var building = await EpicAsync(BuildingEpic, 4);
        var reviewing = await EpicAsync(ReviewEpic, 5);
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
                     (six, inProgress.Id), (one, inProgress.Id), (building, inProgress.Id), (reviewing, inReview.Id), (deciding, inProgress.Id),
                 })
        {
            Assert.True(IssueKey.TryParse(dto.Key, out var projectKey, out var number));
            var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
            issue.StatusId = status;
            // The first ambition reads first on the report.
            if (dto.Key == six.Key) (issue.StartedAt, issue.Rank) = (DateTimeOffset.UtcNow.AddDays(-30), 1);
            if (dto.Key == one.Key) (issue.StartedAt, issue.Rank) = (DateTimeOffset.UtcNow.AddDays(-10), 2);
        }

        await db.SaveChangesAsync();

        return new Seed(six.Key, one.Key);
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
