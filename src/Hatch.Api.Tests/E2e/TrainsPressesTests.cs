using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3410's acceptance, rendered: a standing train's driver box carries Restart the train, which opens the
/// driver's panel and asks first; the confirmation takes focus on open and gives it back to the press that
/// opened it, whether it was cancelled or done; the press reaches the board and the line then says the
/// restart was asked. For a caller who may not press, all three presses are drawn greyed with the board's one
/// sentence, and none is hidden. Run at the desktop profile and the <c>iPhone 14 Pro</c> profile in Chromium,
/// in the light and the dark theme, where nothing may scroll sideways.
///
/// <para>Only <c>/api/trains</c> and the restart press are stubbed, serialised from the real contracts so a
/// renamed field breaks this build rather than the panel. Focus and keyboard are browser-only, which is why
/// this case exists: the unit lane renders to a string.</para>
/// </summary>
public class TrainsPressesTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel rounding in a laid-out box.</summary>
    private const double Tolerance = 0.5;

    private const string Refusal = "Only an owner of E2E, or an admin, may change who drives its train.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string MeasureScript = """
        () => ({ innerWidth: window.innerWidth, scrollWidth: document.documentElement.scrollWidth })
        """;

    private const string FocusedScript = """
        () => { const a = document.activeElement; return a ? (a.className + '|' + a.textContent) : ''; }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_PressesRestart_AtTheDesktopProfile() => RunOwnerAsync("TrainsPressesOwnerDesktop", "owner-desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_PressesRestart_AtThePhoneProfile() =>
        RunOwnerAsync("TrainsPressesOwnerPhone", "owner-phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ANonOwner_SeesThePressesGreyed_AtTheDesktopProfile() => RunNonOwnerAsync("TrainsPressesOtherDesktop", "other-desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ANonOwner_SeesThePressesGreyed_AtThePhoneProfile() =>
        RunNonOwnerAsync("TrainsPressesOtherPhone", "other-phone", DeviceProfile.IPhone14ProChromium);

    private async Task RunOwnerAsync(string name, string label, DeviceProfile? profile)
    {
        var state = new Pressed();
        await RunAsync(name, profile, owner: true, state, async (harness, deadline, theme) =>
        {
            var box = ".hatch-trains-driver--standing .hatch-trains-driver-restart";
            var confirm = ".hatch-trains-do-confirm";
            var primary = $"{confirm} [data-primary]";
            var card = ".hatch-trains-do-card--rec button:text-is(\"Restart the train\")";

            await harness.WaitForVisibleAsync(deadline, box);

            // From the driver box: the panel opens, the question is asked, and focus is on its primary button.
            await harness.ClickAsync(deadline, box);
            await harness.WaitForVisibleAsync(deadline, confirm);
            await harness.WaitForFunctionAsync(deadline, "focus in the confirmation", "() => document.activeElement?.hasAttribute('data-primary')");
            Assert.Contains("Nothing is merged by this press.", await harness.EvaluateOnAsync<string>(deadline, "reading the question", confirm, "(el) => el.textContent"));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}-asking")}");

            // Cancelled, focus goes back to the box's button, and nothing reached the board.
            await harness.ClickAsync(deadline, $"{confirm} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, confirm);
            await harness.WaitForFunctionAsync(deadline, "focus back on the driver box's press", "() => document.activeElement?.classList.contains('hatch-trains-driver-restart')");
            Assert.Equal(0, state.Presses);

            // From the card: the same question, and focus goes back to the card's button once it is done.
            await harness.ClickAsync(deadline, card);
            await harness.WaitForVisibleAsync(deadline, confirm);
            await harness.WaitForFunctionAsync(deadline, "focus in the confirmation", "() => document.activeElement?.hasAttribute('data-primary')");
            await harness.ClickAsync(deadline, primary);
            await harness.WaitForHiddenAsync(deadline, confirm);
            await harness.WaitForFunctionAsync(deadline, "focus back on the card's press", "() => document.activeElement?.textContent === 'Restart the train' && !!document.activeElement.closest('.hatch-trains-do-card--rec')");
            Assert.Equal(1, state.Presses);

            // The dialog read again at once: the line says the restart was asked.
            await harness.WaitForVisibleAsync(deadline, ".hatch-trains-do-result--asked");
            Assert.Contains("Restart asked", await harness.EvaluateOnAsync<string>(deadline, "reading the line", ".hatch-trains-do-result", "(el) => el.textContent"));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}-asked")}");

            // Nothing in the panel merges, approves or moves a ticket.
            Assert.Equal(0, await harness.EvaluateAsync<int>(deadline, "counting merge controls", "() => [...document.querySelectorAll('.hatch-trains-panel button')].filter((b) => /^(merge|approve|move)/i.test(b.textContent.trim())).length"));

            // The press is a real button, and the focused element after a close is still one.
            Assert.EndsWith("|Restart the train", await harness.EvaluateAsync<string>(deadline, "reading focus", FocusedScript));
        });
    }

    private async Task RunNonOwnerAsync(string name, string label, DeviceProfile? profile)
    {
        await RunAsync(name, profile, owner: false, new Pressed(), async (harness, deadline, theme) =>
        {
            await harness.WaitForVisibleAsync(deadline, ".hatch-trains-driver--standing .hatch-trains-driver-restart");

            // The box's Restart is drawn but greyed; the Driver button opens the panel with the others.
            Assert.True(await harness.EvaluateOnAsync<bool>(deadline, "reading the box's press", ".hatch-trains-driver-restart", "(el) => el.disabled"));
            await harness.ClickAsync(deadline, ".hatch-trains-driver--standing button.hatch-trains-driver-press");
            await harness.WaitForVisibleAsync(deadline, ".hatch-trains-do-cards");

            // All three presses are greyed, none is hidden, and the board's sentence is shown once.
            var greyed = await harness.EvaluateAsync<int>(
                deadline, "counting greyed presses",
                "() => [...document.querySelectorAll('.hatch-trains-do-card .hatch-trains-do-foot button')].filter((b) => b.disabled).length");
            Assert.True(greyed >= 3, $"expected the three presses greyed, found {greyed}");
            Assert.Equal(1, await harness.EvaluateAsync<int>(deadline, "counting the sentence", $"() => document.body.textContent.split({JsonSerializer.Serialize(Refusal)}).length - 1"));
            Assert.Equal(0, await harness.EvaluateAsync<int>(deadline, "counting hidden presses", "() => [...document.querySelectorAll('.hatch-trains-do-card button')].filter((b) => b.hidden).length"));
            Assert.False(await harness.IsVisibleAsync(deadline, ".hatch-trains-do-confirm"));

            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}-greyed")}");
        });
    }

    private async Task RunAsync(
        string name, DeviceProfile? profile, bool owner, Pressed state,
        Func<E2eHarness, Deadline, string, Task> body)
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
            var projectKey = await deadline.BoundAsync("filing the project", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/", context => Stub(context, projectKey, owner, state));
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            foreach (var theme in new[] { "light", "dark" })
            {
                await harness.EvaluateAsync<bool>(deadline, "setting the theme", $"() => {{ document.documentElement.setAttribute('data-theme', '{theme}'); return true; }}");

                // The console's `>trains` reaches the dialog at either width.
                await deadline.BoundAsync("opening the console", () => harness.Page!.Keyboard.PressAsync("/"));
                await harness.WaitForVisibleAsync(deadline, ".hatch-omni-input");
                await deadline.BoundAsync("typing >trains", () => harness.Page!.Locator(".hatch-omni-input").FillAsync(">trains"));
                await deadline.BoundAsync("running >trains", () => harness.Page!.Keyboard.PressAsync("Enter"));
                await harness.WaitForVisibleAsync(deadline, "[role=\"dialog\"]:has-text(\"Merge trains\")");

                await body(harness, deadline, theme);

                var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the page", MeasureScript);
                Assert.True(
                    measured.GetProperty("scrollWidth").GetDouble() <= measured.GetProperty("innerWidth").GetDouble() + Tolerance,
                    $"the page scrolls sideways{(profile is not null ? " on the phone" : "")}: {measured}");

                // A clean dialog for the next theme.
                await deadline.BoundAsync("closing the dialog", () => harness.Page!.Keyboard.PressAsync("Escape"));
                await harness.WaitForHiddenAsync(deadline, "[role=\"dialog\"]:has-text(\"Merge trains\")");
                state.Reset();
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

    /// <summary>How many restarts reached the stubbed board, and what its read says of them.</summary>
    private sealed class Pressed
    {
        public int Presses { get; private set; }
        public DateTimeOffset? At { get; private set; }

        public void Press()
        {
            Presses++;
            At = DateTimeOffset.UtcNow;
        }

        public void Reset()
        {
            Presses = 0;
            At = null;
        }
    }

    private static async Task<string> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("E2E", "E2E"), Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<ProjectDto>(text, Web)!.Key;
    }

    /// <summary>The one standing train <c>GET /api/trains</c> is stubbed to answer, and the restart press it takes. A press is
    /// remembered, and the next read says it was asked.</summary>
    private static async Task Stub(IBrowserContext context, string projectKey, bool owner, Pressed state)
    {
        string[] checks = ["passed", "passed", "passed"];
        var tests = new[] { new TrainTestDto("heard", "Heard from"), new TrainTestDto("loop", "A loop"), new TrainTestDto("merge", "May merge") };

        await context.RouteAsync("**/api/trains", route =>
        {
            var now = DateTimeOffset.UtcNow;
            var driver = new TrainDriverDto("Jeff", now.AddSeconds(-8), null, null, null);
            var trunk = new TrainTrunkDto("e2e/e2e", "main", "passes", "3f9d2c1aa11", [], null, null);
            var runners = new[]
            {
                new TrainRunnerDto("Jeff", now.AddDays(-2), now.AddSeconds(-8), checks, true, "Drives. It has run longest of the 2 that can drive.", false),
                new TrainRunnerDto("Annie", now.AddDays(-1), now.AddSeconds(-6), checks, false, "Can drive, and has run less long than Jeff.", false),
            };
            var restart = state.At is { } at
                ? new TrainRestartDto(1, "someone", at, [], false, null)
                : null;
            var election = new TrainElectionDto(
                runners,
                new TrainWatchDto(false, "Nothing is ready to merge.", null, null, null, null, null, 0, 600),
                new TrainPressDto(owner, owner ? null : Refusal),
                restart, 30);
            var train = new TrainDto(
                projectKey, "standing", "Nothing is ready to merge.", false, 1, [trunk], driver, [], [], 0, ["person"], election);

            var body = JsonSerializer.Serialize(new TrainsDto([train], new TrainBoundsDto(90, 600, 5), tests), Web);
            return route.FulfillAsync(new() { ContentType = "application/json", Body = body });
        });

        await context.RouteAsync("**/api/trains/*/restart", route =>
        {
            state.Press();
            var body = JsonSerializer.Serialize(new TrainRestartDto(1, "someone", DateTimeOffset.UtcNow, [], false, null), Web);
            return route.FulfillAsync(new() { ContentType = "application/json", Body = body });
        });
    }
}
