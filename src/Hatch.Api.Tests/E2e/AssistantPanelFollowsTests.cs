using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3709, drawn: the panel's empty box offers a question about the card the person was just looking at - a
/// peek that closed, or a card the keyboard moved focus away from - not a value read off the DOM on some
/// unrelated render. The chips follow a peek that opens while the panel is already docked, with no further
/// click, and a clean board (nothing peeked or focused) still offers the two standing questions.
///
/// <para>A scratch database has no runner to talk to, so the runner list is answered here with
/// <c>RouteAsync</c>. Everything else, and the bundle, is real. A phone has no docked panel, so this is a
/// desktop case.</para>
/// </summary>
public class AssistantPanelFollowsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Entry = "nav.hatch-primary-nav button.hatch-assistant-entry";
    private const string Docked = "aside.hatch-assistant-panel";
    private const string Chips = "aside.hatch-assistant-panel .hatch-assistant-suggestions button";
    private const string Peek = "[aria-modal='true']";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static Task AnswerRunners(IBrowserContext context) =>
        context.RouteAsync("**/api/conversations/runners", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new[] { new { name = "Nimbus", state = "idle", where = (string?)null, agent = (string?)null, claimKey = (string?)null, why = (string?)null } }),
        }));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePanel_OffersTheCardLastLookedAt_AndFollowsAPeekThatOpensWhileItIsDocked()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantPanelFollows");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("AEPF", "Panel Checks"));
            var cardA = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to peek", null, null, null, null));
            var cardB = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to focus", null, null, null, null));
            var cardC = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to peek while docked", null, null, null, null));

            await harness.OpenAsync(deadline, baseUrl, "/", AnswerRunners);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.Column);
            var selectorA = $"[data-issue-key='{cardA.Key}']";
            var selectorB = $"[data-issue-key='{cardB.Key}']";
            var selectorC = $"[data-issue-key='{cardC.Key}']";
            await harness.WaitForVisibleAsync(deadline, selectorA);
            var page = harness.Page!;

            // Peek a card, close it, then open the panel from the bar: the chip is for the
            // card just looked at, not a value stolen by the bar button's own focus.
            await deadline.BoundAsync("peeking the card", () => page.Locator(selectorA).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Peek);
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Peek);
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Docked);
            await deadline.BoundAsync(
                "reading the chips for the peeked card",
                () => Assertions.Expect(page.Locator(Chips)).ToHaveTextAsync(
                    [$"Ask about {cardA.Key}", "What is waiting on me?", "Why is nothing moving?"]));
            output.WriteLine("peeked: " + await harness.ScreenshotAsync(deadline, "assistant-panel-follows-peeked"));

            // Close the panel, focus a different card with the keyboard, and reopen: the chip
            // follows the newly focused card.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Docked);
            await deadline.BoundAsync("focusing another card", () => page.Locator(selectorB).FocusAsync());
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Docked);
            await deadline.BoundAsync(
                "reading the chips for the focused card",
                () => Assertions.Expect(page.Locator(Chips)).ToHaveTextAsync(
                    [$"Ask about {cardB.Key}", "What is waiting on me?", "Why is nothing moving?"]));
            output.WriteLine("focused: " + await harness.ScreenshotAsync(deadline, "assistant-panel-follows-focused"));

            // With the panel still open, peek a third card: the chips update to it with no
            // further click.
            await deadline.BoundAsync("peeking a third card", () => page.Locator(selectorC).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Peek);
            await deadline.BoundAsync(
                "reading the chips for the newly peeked card",
                () => Assertions.Expect(page.Locator(Chips)).ToHaveTextAsync(
                    [$"Ask about {cardC.Key}", "What is waiting on me?", "Why is nothing moving?"]));

            // Closing that peek leaves the chip as it was: the card just looked at, not the
            // card looked at right now.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Peek);
            await deadline.BoundAsync(
                "reading the chips after the peek closes",
                () => Assertions.Expect(page.Locator(Chips)).ToHaveTextAsync(
                    [$"Ask about {cardC.Key}", "What is waiting on me?", "Why is nothing moving?"]));
            output.WriteLine("stayed: " + await harness.ScreenshotAsync(deadline, "assistant-panel-follows-stayed"));

            // A clean board - nothing peeked, nothing focused - offers only the two standing
            // questions, and no "Ask about" chip. The panel's own open/closed state survives a
            // reload (localStorage), so it is closed first: otherwise the reload would simply
            // bring it back docked, and the bar entry would have nothing to open.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Docked);
            await harness.GoToAsync(deadline, "/");
            await harness.WaitForVisibleAsync(deadline, E2eHarness.Column);
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Docked);
            await deadline.BoundAsync(
                "reading the chips on a clean board",
                () => Assertions.Expect(page.Locator(Chips)).ToHaveTextAsync(
                    ["What is waiting on me?", "Why is nothing moving?"]));
            output.WriteLine("clean: " + await harness.ScreenshotAsync(deadline, "assistant-panel-follows-clean"));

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
}
