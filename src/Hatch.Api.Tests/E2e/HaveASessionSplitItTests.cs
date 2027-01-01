using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4161's acceptance, driven: on a ticket under no other with nothing under it, <b>Split</b> asks whether
/// to park it whole or have a session split it. The second press closes the dialog, the corner says the next
/// free runner will split it, and the page says what it waits to be split at, who asked and how long ago. The
/// board's card wears a short mark with that sentence on it. <b>Take it back</b> ends the wait. Run at the
/// desktop viewport, which also reads the line in the card's peek, and at the <c>iPhone 14 Pro</c> descriptor
/// in Chromium.
///
/// <para>A third case makes the cut while the marked ticket's page is open. The page reads again by itself,
/// with the comment in the thread and the other half linked, and the Ballot's card says how many criteria were
/// set aside, quotes why the rest is worth landing and links to the comment.</para>
///
/// <para>A screenshot of each state is left in the case's artifact directory.</para>
/// </summary>
public class HaveASessionSplitItTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Waiting = "Which provider's terms do we accept?";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ATicket_IsGivenToASession_AndTakenBack_OnTheDesktop() => RunAsync("HaveASessionSplitItDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ATicket_IsGivenToASession_AndTakenBack_OnThePhone() => RunAsync("HaveASessionSplitItOnThePhone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheCut_IsReadByTheOpenPage_AndSaidOnTheBallot_OnTheDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        const string StandsAlone = "The file can be written with sample rows.";
        var harness = new E2eHarness("HaveASessionSplitItCutMade");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
            var story = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "story", "The export file", null, null, null, null));
            using (var response = await http.PatchAsJsonAsync($"/api/issues/{story.Key}", new { specification = Specification(1, 2, 3, 4, 5) }, Web))
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var question = await PostAsync<CommentCreateRequest, CommentDto>(http, $"/api/issues/{story.Key}/comments", new(Waiting, "question"));
            using (var response = await http.PutAsJsonAsync($"/api/issues/{story.Key}/split-request", new SplitRequestBody(QuestionId: question.Id), Web))
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            await harness.OpenAsync(deadline, baseUrl, "/issues/" + story.Key);
            var page = harness.Page!;
            var line = page.Locator(".hatch-split-asked");
            await deadline.BoundAsync("the page says it waits", () => Assertions.Expect(line).ToContainTextAsync(Waiting));

            var plan = (await http.GetFromJsonAsync<SplitPlanDto>($"/api/issues/{story.Key}/split?cut=true", Web))!;
            var cut = new SplitCutRequest(
                new SplitHalfRequest(null, Specification(1, 2, 3), [1, 2, 3]),
                new SplitHalfRequest("The export file, with real terms", Specification(4, 5), [4, 5]),
                StandsAlone, null, null);
            var made = await PostAsync<SplitRequest, SplitResultDto>(
                http, $"/api/issues/{story.Key}/split",
                new SplitRequest(null, null, question.Id, null, null, plan.Stamp, null, false, Cut: cut));

            // Nothing is pressed or reloaded: the marked page is watched, and reads itself again.
            await deadline.BoundAsync("the wait is gone", () =>
                Assertions.Expect(line).ToHaveCountAsync(0, new() { Timeout = 30_000 }));
            await deadline.BoundAsync("the other half is linked", () =>
                Assertions.Expect(page.Locator(".hatch-split-lineage a", new() { HasText = made.Half! }).First).ToBeVisibleAsync());
            await deadline.BoundAsync("the comment is in the thread", () =>
                Assertions.Expect(page.Locator(".hatch-comment", new() { HasText = "What stays is worth landing alone" }).First).ToBeAttachedAsync());
            output.WriteLine("split made: " + await harness.ScreenshotAsync(deadline, "1-split-made"));

            // The split was made as a person, so the mark a session's split carries is written here.
            using (var scope = harness.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
                Assert.True(IssueKey.TryParse(made.Half, out var projectKey, out var number));
                var half = await db.Issues.WithKey(projectKey, number).SingleAsync();
                half.SplitUnseenAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
            }

            await harness.GoToAsync(deadline, "/ballot");
            var note = page.Locator(".hatch-ballot-card .hatch-ballot-split");
            await deadline.BoundAsync("the card says what was cut", () =>
                Assertions.Expect(note).ToContainTextAsync($"2 of 5 criteria set aside from {story.Key}."));
            await deadline.BoundAsync("and why the rest is worth landing", () =>
                Assertions.Expect(note.Locator("blockquote")).ToHaveTextAsync(StandsAlone));
            output.WriteLine("ballot card: " + await harness.ScreenshotAsync(deadline, "2-ballot-card"));

            await note.GetByRole(AriaRole.Link, new() { Name = "See the comment", Exact = true }).ClickAsync();
            await deadline.BoundAsync("the link lands on the comment", () =>
                Assertions.Expect(page.Locator(".hatch-comment", new() { HasText = "What stays is worth landing alone" }).First).ToBeInViewportAsync());
            output.WriteLine("comment: " + await harness.ScreenshotAsync(deadline, "3-comment"));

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

    private static string Specification(params int[] numbers) =>
        "Body.\n\n## Acceptance criteria\n\n" + string.Join("\n", numbers.Select(n => $"- criterion {n}")) + "\n";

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

            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
            var story = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "story", "The export file", null, null, null, null));
            await PostAsync<CommentCreateRequest, CommentDto>(http, $"/api/issues/{story.Key}/comments", new(Waiting, "question"));

            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = $"Split {story.Key} at its blocker" });
            var ask = dialog.GetByRole(AriaRole.Button, new() { Name = "Have a session split it", Exact = true });
            var line = page.Locator(".hatch-split-asked").First;

            await harness.GoToAsync(deadline, "/issues/" + story.Key);
            var open = page.GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true });
            await deadline.BoundAsync("waiting for Split", () => Assertions.Expect(open).ToBeVisibleAsync());
            await open.ClickAsync();

            await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
            await deadline.BoundAsync("the question is filled", () => Assertions.Expect(dialog.GetByLabel("What is it waiting for?")).ToHaveValueAsync(Waiting));
            await deadline.BoundAsync("park it whole is offered", () =>
                Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Park it whole", Exact = true })).ToBeEnabledAsync());
            await deadline.BoundAsync("the session press is on", () => Assertions.Expect(ask).ToBeEnabledAsync());
            output.WriteLine("dialog: " + await harness.ScreenshotAsync(deadline, "1-dialog"));

            await ask.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());
            await deadline.BoundAsync("the corner says so", () =>
                Assertions.Expect(page.Locator(".hatch-confirmation")).ToContainTextAsync($"{story.Key} will be split by the next free runner"));
            await deadline.BoundAsync("the page says what it waits for", () =>
                Assertions.Expect(line).ToContainTextAsync($"Waiting to be split at: {Waiting}"));
            await deadline.BoundAsync("and who asked", () => Assertions.Expect(line).ToContainTextAsync("Asked "));
            output.WriteLine("waiting: " + await harness.ScreenshotAsync(deadline, "2-waiting"));

            await harness.GoToAsync(deadline, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            var mark = page.Locator(".hatch-card-split-asked").First;
            await deadline.BoundAsync("the card wears the mark", () =>
                Assertions.Expect(mark).ToHaveAttributeAsync("title", $"Waiting to be split at: {Waiting}"));
            output.WriteLine("card: " + await harness.ScreenshotAsync(deadline, "3-card"));

            // The peek carries the same line, on the desktop only: a phone opens a card as a page.
            if (profile is null)
            {
                await page.Locator(".hatch-card", new() { HasText = "The export file" }).First.ClickAsync();
                var peek = page.Locator("[aria-modal='true']", new() { HasText = story.Key });
                await deadline.BoundAsync("the peek says it too", () =>
                    Assertions.Expect(peek.Locator(".hatch-split-asked")).ToContainTextAsync(Waiting));
                output.WriteLine("peek: " + await harness.ScreenshotAsync(deadline, "4-peek"));
                await page.Keyboard.PressAsync("Escape");
                await deadline.BoundAsync("waiting for the peek to close", () => Assertions.Expect(peek).ToBeHiddenAsync());
            }

            await harness.GoToAsync(deadline, "/issues/" + story.Key);
            var takeBack = page.GetByRole(AriaRole.Button, new() { Name = "Take it back", Exact = true });
            await deadline.BoundAsync("waiting for Take it back", () => Assertions.Expect(takeBack).ToBeVisibleAsync());
            await takeBack.ClickAsync();
            await deadline.BoundAsync("the wait is gone", () => Assertions.Expect(page.Locator(".hatch-split-asked")).ToHaveCountAsync(0));
            output.WriteLine("taken back: " + await harness.ScreenshotAsync(deadline, "5-taken-back"));

            var after = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{story.Key}", Web);
            Assert.Null(after!.SplitAskedAt);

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
