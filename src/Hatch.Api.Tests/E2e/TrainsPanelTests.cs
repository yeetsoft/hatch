using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3467's acceptance, rendered: pressing an approved row with a <c>why</c> opens a panel under it -
/// the three why facts and their badges, the numbered steps, the thirteen questions with the one that
/// decided (here the eleventh, <c>head</c>) marked and one check noting its trunk has moved, and the
/// row's own events - pressing again closes it, pressing a second row closes the first, and "Show it on
/// the board" closes the dialog and brings the card up. A ride draws no button to press. Run at the
/// desktop profile in Chromium and the <c>iPhone 14 Pro</c> profile in Chromium (not WebKit - see
/// <c>docs/browser-testing.md</c>), in the light and the dark theme, where nothing may scroll sideways.
///
/// <para>Only <c>/api/trains</c> is stubbed, serialised from the real contracts so a renamed field breaks
/// this build rather than the panel; the pressed row's key is a real issue, filed through the ordinary
/// routes, so the board holds a real card for "Show it on the board" to bring up.</para>
/// </summary>
public class TrainsPanelTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel rounding in a laid-out box.</summary>
    private const double Tolerance = 0.5;

    private const string SecondRowKey = "E2E-900";
    private const string RideKey = "E2E-901";
    private const string ParkedKey = "E2E-902";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly string[] QuestionIds =
    [
        "pr-open", "checked", "conflict", "one-branch", "build-failed", "forge-caught-up", "holds-trunk",
        "build-finished", "build-passed", "protected-file", "head", "driver-live", "driver-merges",
    ];

    private const string MeasureScript = """
        () => ({ innerWidth: window.innerWidth, scrollWidth: document.documentElement.scrollWidth })
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APressedRow_OpensAPanel_AtTheDesktopProfile() => RunAsync("TrainsPanelDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APressedRow_OpensAPanel_AtThePhoneProfile() =>
        RunAsync("TrainsPanelPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, string label, DeviceProfile? profile)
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
            var (projectKey, mainKey) = await deadline.BoundAsync("filing the pressed row's own ticket", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/", context => StubTrains(context, projectKey, mainKey));
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, $".hatch-card .hatch-card-key:text-is(\"{mainKey}\")");

            foreach (var theme in new[] { "light", "dark" })
            {
                await harness.EvaluateAsync<bool>(deadline, "setting the theme", $"() => {{ document.documentElement.setAttribute('data-theme', '{theme}'); return true; }}");

                // The console's `>trains` reaches the dialog at either width - the phone keeps its own
                // button behind the Filters fold, which this case has no reason to open first.
                await deadline.BoundAsync("opening the console", () => harness.Page!.Keyboard.PressAsync("/"));
                await harness.WaitForVisibleAsync(deadline, ".hatch-omni-input");
                await deadline.BoundAsync("typing >trains", () => harness.Page!.Locator(".hatch-omni-input").FillAsync(">trains"));
                await deadline.BoundAsync("running >trains", () => harness.Page!.Keyboard.PressAsync("Enter"));
                await harness.WaitForVisibleAsync(deadline, "[role=\"dialog\"]:has-text(\"Merge trains\")");

                var mainRow = $".hatch-trains-row:has(.hatch-card-key:text-is(\"{mainKey}\"))";
                var secondRow = $".hatch-trains-row:has(.hatch-card-key:text-is(\"{SecondRowKey}\"))";
                var rideRow = $".hatch-trains-row:has(.hatch-card-key:text-is(\"{RideKey}\"))";
                var mainPress = $"{mainRow} button.hatch-trains-press";
                var secondPress = $"{secondRow} button.hatch-trains-press";
                var mainPanel = "#hatch-trains-why-" + mainKey;
                var secondPanel = "#hatch-trains-why-" + SecondRowKey;

                await harness.WaitForVisibleAsync(deadline, mainRow);
                await harness.WaitForVisibleAsync(deadline, secondRow);
                await harness.WaitForVisibleAsync(deadline, rideRow);

                // A ride has no why, so it has no press button at all.
                Assert.False(await harness.IsVisibleAsync(deadline, $"{rideRow} button.hatch-trains-press"));

                // A parked row stands apart from the line, under its own heading, with no place and nothing to press open.
                var parkedRow = $"section[aria-label=\"Parked\"] .hatch-trains-row:has(.hatch-card-key:text-is(\"{ParkedKey}\"))";
                await harness.WaitForVisibleAsync(deadline, parkedRow);
                await harness.WaitForVisibleAsync(deadline, $"{parkedRow} :text-is(\"Parked\")");
                Assert.False(await harness.IsVisibleAsync(deadline, $"{parkedRow} .hatch-trains-place"));
                Assert.False(await harness.IsVisibleAsync(deadline, $"{parkedRow} button.hatch-trains-press"));
                await harness.EvaluateOnAsync<bool>(deadline, "bringing the parked row into view", parkedRow, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
                output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}-parked")}");

                // A press opens the panel, with its five parts and the deciding question marked.
                Assert.Equal("false", await harness.EvaluateOnAsync<string>(deadline, "reading aria-expanded", mainPress, "(el) => el.getAttribute('aria-expanded')"));
                await harness.ClickAsync(deadline, mainPress);
                await harness.WaitForVisibleAsync(deadline, mainPanel);
                Assert.Equal("true", await harness.EvaluateOnAsync<string>(deadline, "reading aria-expanded", mainPress, "(el) => el.getAttribute('aria-expanded')"));

                await harness.WaitForVisibleAsync(deadline, $"{mainPanel} .hatch-trains-why-heading:text-is(\"Why it is 1st\")");
                await harness.WaitForVisibleAsync(deadline, $"{mainPanel} .hatch-trains-q--decided .hatch-trains-q-ask:text-is(\"Is it the head of the train?\")");
                Assert.Equal(1, await harness.EvaluateOnAsync<int>(deadline, "counting Where it stands", mainPanel, "(el) => [...el.querySelectorAll('.hatch-trains-vh')].filter((n) => n.textContent === 'Where it stands').length"));
                await harness.WaitForVisibleAsync(deadline, $"{mainPanel} .hatch-trains-q-moved:text-is(\"main has moved since\")");
                await harness.WaitForVisibleAsync(deadline, $"{mainPanel} a.hatch-trains-why-link:text-is(\"Open {mainKey}\")");
                Assert.False(await harness.IsVisibleAsync(deadline, $"{mainPanel} a:text-is(\"Its pull request\")"));

                output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}-panel-open")}");

                var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the page", MeasureScript);
                Assert.True(
                    measured.GetProperty("scrollWidth").GetDouble() <= measured.GetProperty("innerWidth").GetDouble() + Tolerance,
                    $"the page scrolls sideways{(profile is not null ? " on the phone" : "")}: {measured}");

                // Pressing the same row again closes it.
                await harness.ClickAsync(deadline, mainPress);
                await harness.WaitForHiddenAsync(deadline, mainPanel);
                Assert.Equal("false", await harness.EvaluateOnAsync<string>(deadline, "reading aria-expanded", mainPress, "(el) => el.getAttribute('aria-expanded')"));

                // Opening a second row closes whatever else was open.
                await harness.ClickAsync(deadline, mainPress);
                await harness.WaitForVisibleAsync(deadline, mainPanel);
                await harness.ClickAsync(deadline, secondPress);
                await harness.WaitForVisibleAsync(deadline, secondPanel);
                await harness.WaitForHiddenAsync(deadline, mainPanel);
                Assert.Equal("false", await harness.EvaluateOnAsync<string>(deadline, "reading aria-expanded", mainPress, "(el) => el.getAttribute('aria-expanded')"));
                Assert.Equal("true", await harness.EvaluateOnAsync<string>(deadline, "reading aria-expanded", secondPress, "(el) => el.getAttribute('aria-expanded')"));

                // Show it on the board closes the dialog and brings the pressed ticket's own card up.
                await harness.ClickAsync(deadline, secondPress);
                await harness.ClickAsync(deadline, mainPress);
                await harness.WaitForVisibleAsync(deadline, mainPanel);
                await harness.ClickAsync(deadline, $"{mainPanel} button.hatch-trains-why-link:text-is(\"Show it on the board\")");
                await harness.WaitForHiddenAsync(deadline, "[role=\"dialog\"]:has-text(\"Merge trains\")");
                await harness.WaitForVisibleAsync(deadline, $".hatch-card.found .hatch-card-key:text-is(\"{mainKey}\")");

                output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}-shown-on-board")}");

                // Back to a clean board for the next theme: the found card opened its own peek panel.
                await deadline.BoundAsync("closing the peek", () => harness.Page!.Keyboard.PressAsync("Escape"));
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

    /// <summary>Files the one real ticket the pressed row's "Show it on the board" brings up, returning the project's key and the ticket's.</summary>
    private static async Task<(string ProjectKey, string IssueKey)> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var issue = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Drain order on shutdown", null, null, null, null));

        return (project.Key, issue.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    /// <summary>The one train <c>GET /api/trains</c> is stubbed to answer: the real ticket as its head, pressable
    /// and with no pull request, a second pressable row behind it, and a ride with no why to press open.</summary>
    private static Task StubTrains(IBrowserContext context, string projectKey, string mainKey)
    {
        var now = DateTimeOffset.UtcNow;
        var driver = new TrainDriverDto("Jeff", now.AddSeconds(-8), null, null, null);
        var trunk = new TrainTrunkDto("e2e/e2e", "main", "passes", "3f9d2c1aa11", [], null, null);
        var election = new TrainElectionDto([], new TrainWatchDto(false, "Nothing is ready to merge.", null, null, null, null, null, 0, 600), new TrainPressDto(false, "not needed for this fixture"));

        var mainRow = new TrainRowDto(
            Place: 1, Key: mainKey, Title: "Drain order on shutdown", Type: "task", Priority: "normal", PriorityFrom: null,
            Tags: [], PullRequestUrl: null, State: "in-line", Sentence: "Waiting its turn - nothing is ahead of it.",
            Next: [new TrainMoverDto("turn", "its turn")],
            Why: new TrainWhyDto(1, "normal", null, false, "Nothing is ahead of it.", [
                new TrainWhyFactDto("Priority", "normal, its own", "no effect"),
                new TrainWhyFactDto("Fixes a failing trunk", "no, and main is passing", "no effect"),
                new TrainWhyFactDto("Rank in Approved", "1st of the normal tickets", "ahead of nothing"),
            ]),
            Steps: [
                new TrainStepDto(new TrainMoverDto("forge", "the forge"), "Its build finishes."),
                new TrainStepDto(new TrainMoverDto("driver", "Jeff"), "Jeff merges it."),
            ],
            Questions: Questions(decidedIndex: 10, trunkMovedIndex: 6),
            Events: [new TrainEventDto("moved", "the board", now.AddMinutes(-12), "Moved to Approved by the board.")]);

        var secondRow = new TrainRowDto(
            Place: 2, Key: SecondRowKey, Title: "A second approved ticket", Type: "task", Priority: "normal", PriorityFrom: null,
            Tags: [], PullRequestUrl: "https://forge.example/pulls/2", State: "in-line", Sentence: "Waiting its turn behind " + mainKey + ".",
            Next: [new TrainMoverDto("turn", "its turn")],
            Why: new TrainWhyDto(2, "normal", null, false, "Nothing else is ahead of it.", []),
            Steps: [new TrainStepDto(new TrainMoverDto("driver", "Jeff"), "Jeff merges it.")],
            Questions: Questions(decidedIndex: 10, trunkMovedIndex: null),
            Events: [new TrainEventDto("moved", "the board", now.AddMinutes(-6), "Moved to Approved by the board.")]);

        var ride = new TrainRowDto(
            Place: null, Key: RideKey, Title: "Rides the second ticket", Type: "task", Priority: "normal", PriorityFrom: null,
            Tags: ["rides"], PullRequestUrl: null, State: "rides", Sentence: $"Rides {SecondRowKey}'s pull request.",
            Next: [new TrainMoverDto("ticket", SecondRowKey)]);

        var parked = new TrainRowDto(
            Place: null, Key: ParkedKey, Title: "A ticket somebody set aside", Type: "task", Priority: "paused", PriorityFrom: null,
            Tags: [], PullRequestUrl: "https://forge.example/pulls/3", State: TrainStates.Parked,
            Sentence: "paused - a person set it aside, and nothing picks it up until they set it back",
            Next: [new TrainMoverDto("person", "a person")]);

        var train = new TrainDto(
            projectKey, "waiting", $"Merge {mainKey} as soon as its build passes.", false, 2,
            [trunk], driver, [mainRow, secondRow, ride], [], 0, ["person"], election, [parked]);

        var body = JsonSerializer.Serialize(new { trains = new[] { train }, bounds = new TrainBoundsDto(90, 600, 5) }, Web);
        return context.RouteAsync("**/api/trains", route => route.FulfillAsync(new() { ContentType = "application/json", Body = body }));
    }

    /// <summary>The thirteen questions in the board's own order: answered up to <paramref name="decidedIndex"/>,
    /// decided there, and not reached after. The question at <paramref name="trunkMovedIndex"/>, if given,
    /// carries a check whose trunk has moved since.</summary>
    private static IReadOnlyList<TrainQuestionDto> Questions(int decidedIndex, int? trunkMovedIndex)
    {
        var asks = new Dictionary<string, string>
        {
            ["pr-open"] = "Its pull request is open",
            ["checked"] = "A runner has checked its branch against main",
            ["conflict"] = "Nothing conflicts",
            ["one-branch"] = "One branch on origin is its branch",
            ["build-failed"] = "Its build did not fail",
            ["forge-caught-up"] = "The forge has caught up with its branch",
            ["holds-trunk"] = "Its branch holds main",
            ["build-finished"] = "Its build is finished, and is about this commit",
            ["build-passed"] = "Its build passed",
            ["protected-file"] = "It changes no playbook file and no dependency file",
            ["head"] = "Is it the head of the train?",
            ["driver-live"] = "A live runner drives the project",
            ["driver-merges"] = "The driver merges it",
        };

        return QuestionIds.Select((id, i) =>
        {
            var status = i < decidedIndex ? TrainQuestionStatuses.Answered : i == decidedIndex ? TrainQuestionStatuses.Decided : TrainQuestionStatuses.NotReached;
            var answer = status switch
            {
                TrainQuestionStatuses.Answered => "Passed.",
                TrainQuestionStatuses.Decided => "No: nothing is the head yet. This is where it stands.",
                _ => "Not asked: an earlier question decided the row.",
            };
            TrainFactsDto? facts = status == TrainQuestionStatuses.NotReached
                ? null
                : i == trunkMovedIndex
                    ? new TrainFactsDto("b7e4a90aa11", "e2e-branch", "Annie", DateTimeOffset.UtcNow.AddMinutes(-3), "main", "0ddba11aa11", true)
                    : null;
            return new TrainQuestionDto(id, asks[id], status, answer, facts);
        }).ToList();
    }
}
