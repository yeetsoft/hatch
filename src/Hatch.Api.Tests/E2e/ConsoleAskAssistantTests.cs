using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3708, drawn: on the board with a card peeked, <c>/</c> and <c>&gt;ask</c> list Ask the Assistant; taking it
/// closes the peek, docks the Assistant panel and goes nowhere, and the panel's empty box offers Ask about the
/// card, What is waiting on me? and Why is nothing moving?. Pressing the first sends it as the first message.
/// Each state is saved as a screenshot in both colour schemes.
///
/// <para>A scratch database has no runner to talk to, so the runner list and the two writes that start a
/// conversation are answered here with <c>RouteAsync</c>. Everything else, and the bundle, is real. A phone has
/// no docked panel and no peek, so this is a desktop case.</para>
/// </summary>
public class ConsoleAskAssistantTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Options = ".hatch-omni [role=option]";
    private const string Panel = ".hatch-omni";
    private const string Docked = "aside.hatch-assistant-panel";
    private const string Chips = "aside.hatch-assistant-panel .hatch-assistant-suggestions button";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>What the panel was told to send, by the stubbed write.</summary>
    private string? sent;

    private Task AnswerRunners(IBrowserContext context) => Task.WhenAll(
        context.RouteAsync("**/api/conversations/runners", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new[] { new { name = "Nimbus", state = "idle", where = (string?)null, agent = (string?)null, claimKey = (string?)null, why = (string?)null } }),
        })),
        context.RouteAsync("**/api/conversations", route => route.Request.Method == "POST"
            ? route.FulfillAsync(new() { ContentType = "application/json", Body = "{\"id\":\"c1\"}" })
            : route.ContinueAsync()),
        context.RouteAsync("**/api/conversations/c1/messages", route =>
        {
            Volatile.Write(ref sent, JsonDocument.Parse(route.Request.PostData!).RootElement.GetProperty("text").GetString());
            return route.FulfillAsync(new() { Status = 204 });
        }));

    private async Task Shot(E2eHarness harness, Deadline deadline, string state)
    {
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"console-ask-assistant-{state}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnTheBoard_AskTheAssistant_ClosesThePeek_DocksThePanel_AndOffersTheCard()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ConsoleAskAssistant");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ASKA", "Ask Checks"));
            var task = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to ask about", null, null, null, null));

            await harness.OpenAsync(deadline, baseUrl, "/", AnswerRunners);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.Column);
            var card = $"[data-issue-key='{task.Key}']";
            await harness.WaitForVisibleAsync(deadline, card);
            var page = harness.Page!;
            var before = new Uri(page.Url).AbsolutePath;

            // The panel is closed, and nothing is peeked.
            Assert.Equal(0, await Count(harness, deadline, Docked));

            // A card peeked, then `/` and `>ask`.
            await deadline.BoundAsync("peeking the card", () => page.Locator(card).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "[aria-modal='true']");
            await deadline.BoundAsync("opening the console over the peek", () => page.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, Prompt);
            await deadline.BoundAsync("typing", () => page.Locator(Prompt).FillAsync(">ask"));
            var names = await Texts(harness, deadline, $"{Options} .hatch-omni-title");
            output.WriteLine($">ask lists: {string.Join(", ", names)}");
            Assert.Contains("Ask the Assistant", names);
            output.WriteLine("console: " + await harness.ScreenshotAsync(deadline, "console-ask-assistant-console"));

            // Taking it closes the peek, docks the panel, and goes nowhere.
            await deadline.BoundAsync("taking Ask the Assistant", () =>
                page.Locator($"{Options}:has(.hatch-omni-title:text-is('Ask the Assistant'))").First.ClickAsync());
            await harness.WaitForHiddenAsync(deadline, Panel);
            await harness.WaitForHiddenAsync(deadline, "[aria-modal='true']");
            await harness.WaitForVisibleAsync(deadline, Docked);
            Assert.Equal(before, new Uri(page.Url).AbsolutePath);

            await harness.WaitForVisibleAsync(deadline, Chips);
            var chips = await Texts(harness, deadline, Chips);
            output.WriteLine($"chips: {string.Join(" | ", chips)}");
            Assert.Equal([$"Ask about {task.Key}", "What is waiting on me?", "Why is nothing moving?"], chips);
            await Shot(harness, deadline, "panel");

            // Pressing the first sends it as the first message, and leaves the box as it was.
            await deadline.BoundAsync("pressing the first chip", () => page.Locator(Chips).First.ClickAsync());
            await deadline.BoundAsync("waiting for the send", async () =>
            {
                while (Volatile.Read(ref sent) is null) await Task.Delay(50);
            });
            Assert.Equal($"Ask about {task.Key}", Volatile.Read(ref sent));
            Assert.Equal(before, new Uri(page.Url).AbsolutePath);
            output.WriteLine("sent: " + await harness.ScreenshotAsync(deadline, "console-ask-assistant-sent"));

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

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private static Task<int> Count(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    private static async Task<IReadOnlyList<string>> Texts(E2eHarness harness, Deadline deadline, string selector) =>
        await deadline.BoundAsync($"reading {selector}", () => harness.Page!.Locator(selector).AllInnerTextsAsync());
}
