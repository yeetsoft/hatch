using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4144's acceptance, driven: <b>Not now</b> beside a question opens the split dialog with the question filled
/// in and its ticket ticked. Leaving the dialog writes nothing and the card stays. <b>Split and park</b> takes
/// the card away, the next one takes its place, and the new epic holds the ticket and is parked. The next card's
/// ticket has no epic and no children, so the same press offers <b>Park it whole</b>. The press is drawn on the
/// ticket's page and in the list by issue too. Run at the desktop viewport and at the <c>iPhone 14 Pro</c>
/// descriptor in Chromium.
///
/// <para>A screenshot of each state is left in the case's artifact directory.</para>
/// </summary>
public class NotNowOnTheBallotTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Waiting = "Has the payments provider approved our account?";
    private const string Elsewhere = "Which name should the export file have?";
    private const string PressName = "Not now: set this work aside";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task NotNow_SetsTheBlockedWorkAside_OnTheDesktop() => RunAsync("NotNowOnTheBallotDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task NotNow_SetsTheBlockedWorkAside_OnThePhone() => RunAsync("NotNowOnTheBallotOnThePhone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, DeviceProfile? profile)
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
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // An epic with a story that has a question and another waiting on it, and a free one; and a question
            // on a story with no epic, which holds less.
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
            var epic = await FileAsync(http, project.Id, "epic", "Saved cards", null);
            var blocked = await FileAsync(http, project.Id, "story", "The account and a first run", epic.Key);
            var follower = await FileAsync(http, project.Id, "story", "What the first run found", epic.Key);
            await FileAsync(http, project.Id, "story", "Clearer errors", epic.Key);
            var lone = await FileAsync(http, project.Id, "story", "The export file", null);
            await PostAsync<CommentCreateRequest, CommentDto>(http, $"/api/issues/{blocked.Key}/comments", new(Waiting, "question"));
            await PostAsync<CommentCreateRequest, CommentDto>(http, $"/api/issues/{lone.Key}/comments", new(Elsewhere, "question"));
            using (var response = await http.PostAsJsonAsync($"/api/issues/{follower.Key}/dependencies", new { dependsOnKey = blocked.Key }, Web))
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            var splits = 0;
            var page = harness.Page!;
            page.Request += (_, request) =>
            {
                if (request.Url.Contains("/split", StringComparison.Ordinal) && request.Method == "POST") Interlocked.Increment(ref splits);
            };

            var press = page.GetByRole(AriaRole.Button, new() { Name = PressName, Exact = true });
            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = $"Split {epic.Key} at its blocker" });
            var blockedTick = dialog.GetByRole(AriaRole.Checkbox, new() { NameRegex = new("^" + blocked.Key) });
            var splitPress = dialog.GetByRole(AriaRole.Button, new() { Name = "Split and park", Exact = true });

            // The ticket's own page.
            await harness.GoToAsync(deadline, "/issues/" + blocked.Key);
            await deadline.BoundAsync("waiting for the press on the page", () => Assertions.Expect(press).ToBeVisibleAsync());
            // Not ScrollIntoViewIfNeededAsync, which fails at once under the harness's default timeout of none.
            await harness.EvaluateAsync<bool>(
                deadline, "scrolling to the press",
                "(sel) => { document.querySelector(sel).scrollIntoView({ block: 'center' }); return true; }", ".hatch-not-now");
            output.WriteLine("story page: " + await harness.ScreenshotAsync(deadline, "1-story-page"));
            await press.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
            await deadline.BoundAsync("the ticket is ticked", () => Assertions.Expect(blockedTick).ToBeCheckedAsync());
            await page.Keyboard.PressAsync("Escape");
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());

            // The Ballot, one at a time: the question holding the most work is first.
            await harness.GoToAsync(deadline, "/ballot");
            var card = page.Locator(".hatch-ballot-card");
            var cardKey = card.Locator(".hatch-ballot-card-issue .hatch-ballot-key");
            await deadline.BoundAsync("the blocked story's card is first", () => Assertions.Expect(cardKey).ToHaveTextAsync(blocked.Key));
            await deadline.BoundAsync("the press is drawn", () => Assertions.Expect(press).ToBeVisibleAsync());
            output.WriteLine("card: " + await harness.ScreenshotAsync(deadline, "2-card"));

            await press.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
            await deadline.BoundAsync("the question is filled", () => Assertions.Expect(dialog.GetByLabel("What is it waiting for?")).ToHaveValueAsync(Waiting));
            await deadline.BoundAsync("the ticket is ticked", () => Assertions.Expect(blockedTick).ToBeCheckedAsync());
            await deadline.BoundAsync("the press is on", () => Assertions.Expect(splitPress).ToBeEnabledAsync());
            output.WriteLine("dialog: " + await harness.ScreenshotAsync(deadline, "3-dialog"));

            // Leaving writes nothing, and the question stays.
            await page.Keyboard.PressAsync("Escape");
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());
            await deadline.BoundAsync("the card stays", () => Assertions.Expect(cardKey).ToHaveTextAsync(blocked.Key));
            Assert.Equal(0, Volatile.Read(ref splits));

            await press.ClickAsync();
            await deadline.BoundAsync("waiting for the press again", () => Assertions.Expect(splitPress).ToBeEnabledAsync());
            await splitPress.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());
            await deadline.BoundAsync("the next card takes its place", () => Assertions.Expect(cardKey).ToHaveTextAsync(lone.Key));
            Assert.Equal(1, Volatile.Read(ref splits));
            output.WriteLine("next card: " + await harness.ScreenshotAsync(deadline, "4-next-card"));

            // The new epic holds the story and is parked.
            var moved = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{blocked.Key}", Web);
            Assert.NotEqual(epic.Key, moved!.ParentKey);
            var made = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{moved.ParentKey}", Web);
            Assert.NotNull(made!.Parked);

            // A ticket with no epic and no children is parked whole.
            await press.ClickAsync();
            var whole = page.Locator("[aria-modal=\"true\"]", new() { HasText = lone.Key });
            await deadline.BoundAsync("waiting for Park it whole", () =>
                Assertions.Expect(whole.GetByRole(AriaRole.Button, new() { Name = "Park it whole", Exact = true })).ToBeVisibleAsync());
            output.WriteLine("whole: " + await harness.ScreenshotAsync(deadline, "5-park-it-whole"));
            await page.Keyboard.PressAsync("Escape");
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(whole).ToBeHiddenAsync());

            // The list by issue draws it too.
            await harness.GoToAsync(deadline, "/ballot?view=list");
            await deadline.BoundAsync("the press is drawn in the list", () => Assertions.Expect(press).ToBeVisibleAsync());
            output.WriteLine("by issue: " + await harness.ScreenshotAsync(deadline, "6-by-issue"));
            await press.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog from the list", () => Assertions.Expect(whole).ToBeVisibleAsync());
            await page.Keyboard.PressAsync("Escape");
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(whole).ToBeHiddenAsync());
            Assert.Equal(1, Volatile.Read(ref splits));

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

    private static Task<IssueDto> FileAsync(HttpClient http, int projectId, string type, string title, string? parentKey) =>
        PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(projectId, type, title, null, parentKey, null, null));

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
