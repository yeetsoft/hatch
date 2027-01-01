using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4250's acceptance, driven: <b>Split</b> on a ticket the board calls stuck opens a dialog about its epic,
/// with that ticket ticked, both lists drawn and the waiting question filled in. Unticking a ticket that
/// follows it shows the server's refusal and turns the press off; ticking it back turns it on. The press
/// splits the epic, the corner says so with a link, and the new epic holds the ticket. Run at the desktop
/// viewport, which also opens the dialog from the epic's peek and leaves it with Escape, and at the
/// <c>iPhone 14 Pro</c> descriptor in Chromium, where the two lists stack and the presses stay in view.
///
/// <para>HA-4254's acceptance, driven as a third case: a split made from the peek's own Split button leaves
/// the peek open, and it reads the epic's card again rather than keeping the Specification it loaded with -
/// the new <c>## Split off</c> section the server adds is what proves the re-read landed.</para>
///
/// <para>A screenshot of each state is left in the case's artifact directory.</para>
/// </summary>
public class SplitFromABlockedTicketTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Waiting = "Has the payments provider approved our account?";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ABlockedTicket_SplitsItsEpic_OnTheDesktop() => RunAsync("SplitFromABlockedTicketDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ABlockedTicket_SplitsItsEpic_OnThePhone() => RunAsync("SplitFromABlockedTicketOnThePhone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitFromThePeek_ReadsTheCardAgain_OnTheDesktop() => RunPeekRereadAsync("SplitFromThePeekRereadsTheCard");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitWithADay_ParksTheNewEpicWithIt_OnTheDesktop() => RunDayAsync("SplitFromABlockedTicketWithADay");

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

            var seed = await SeedAsync(http);
            var (epic, blocked, follower, free) = (seed.Epic, seed.Blocked, seed.Follower, seed.Free);

            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            var splits = 0;
            var page = harness.Page!;
            page.Request += (_, request) =>
            {
                if (request.Url.Contains("/split", StringComparison.Ordinal) && request.Method == "POST") Interlocked.Increment(ref splits);
            };

            var heading = $"Split {epic.Key} at its blocker";
            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = heading });
            var splitPress = dialog.GetByRole(AriaRole.Button, new() { Name = "Split and park", Exact = true });

            // The epic's peek, on the desktop only: a phone opens a card as a page.
            if (profile is null)
            {
                await deadline.BoundAsync("peeking the epic", () =>
                    page.Locator(".hatch-card", new() { HasText = "Saved cards" }).First.ClickAsync());
                var peek = page.Locator("[aria-modal='true']", new() { HasText = epic.Key });
                var peekSplit = peek.GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true });
                await deadline.BoundAsync("waiting for the peek's press", () => Assertions.Expect(peekSplit).ToBeVisibleAsync());
                await peekSplit.ClickAsync();

                // Opened on the epic, the stuck ticket is ticked, with its reason, and the question is filled.
                await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
                await deadline.BoundAsync("waiting for the stuck ticket's tick", () =>
                    Assertions.Expect(dialog.GetByRole(AriaRole.Checkbox, new() { NameRegex = new("^" + blocked.Key) })).ToBeCheckedAsync());
                output.WriteLine("peek dialog: " + await harness.ScreenshotAsync(deadline, "1-peek-dialog"));

                // Escape leaves the dialog, sends nothing, and leaves the peek under it.
                await page.Keyboard.PressAsync("Escape");
                await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());
                await deadline.BoundAsync("the peek stays", () => Assertions.Expect(peek).ToBeVisibleAsync());
                Assert.Equal(0, Volatile.Read(ref splits));
            }

            // The blocked ticket's own page.
            await harness.GoToAsync(deadline, "/issues/" + blocked.Key);
            var open = page.GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true });
            await deadline.BoundAsync("waiting for Split on the blocked ticket", () => Assertions.Expect(open).ToBeVisibleAsync());
            await open.ClickAsync();

            await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
            var blockedTick = dialog.GetByRole(AriaRole.Checkbox, new() { NameRegex = new("^" + blocked.Key) });
            var followerTick = dialog.GetByRole(AriaRole.Checkbox, new() { NameRegex = new("^" + follower.Key) });
            var freeTick = dialog.GetByRole(AriaRole.Checkbox, new() { NameRegex = new("^" + free.Key) });
            await deadline.BoundAsync("waiting for the blocked ticket's tick", () => Assertions.Expect(blockedTick).ToBeCheckedAsync());
            await deadline.BoundAsync("waiting for the follower's tick", () => Assertions.Expect(followerTick).ToBeCheckedAsync());
            await deadline.BoundAsync("the free ticket stays", () => Assertions.Expect(freeTick).Not.ToBeCheckedAsync());
            await deadline.BoundAsync("the question is filled", () => Assertions.Expect(dialog.GetByLabel("What is it waiting for?")).ToHaveValueAsync(Waiting));
            await deadline.BoundAsync("the plan is drawn", () => Assertions.Expect(dialog.GetByText("Moves to a new epic, parked")).ToBeVisibleAsync());
            await deadline.BoundAsync("the other side is drawn", () => Assertions.Expect(dialog.GetByText("Stays, and finishes")).ToBeVisibleAsync());
            await deadline.BoundAsync("the press is on", () => Assertions.Expect(splitPress).ToBeEnabledAsync());
            await deadline.BoundAsync("the presses stay in view", () => Assertions.Expect(splitPress).ToBeInViewportAsync());

            // The sides sit side by side on the desktop, and stack on a phone with what moves first.
            var moves = await dialog.GetByRole(AriaRole.Region, new() { Name = "Moves to a new epic" }).BoundingBoxAsync();
            var stays = await dialog.GetByRole(AriaRole.Region, new() { Name = "Stays, and finishes" }).BoundingBoxAsync();
            Assert.NotNull(moves);
            Assert.NotNull(stays);
            if (profile is null) Assert.True(stays!.X > moves!.X, "the two sides sit side by side");
            else Assert.True(stays!.Y > moves!.Y && Math.Abs(stays.X - moves.X) < 2, "the two sides stack, what moves first");
            output.WriteLine("dialog: " + await harness.ScreenshotAsync(deadline, "2-dialog"));

            // Unticking the follower is refused in the server's words, and the press goes off.
            await followerTick.UncheckAsync();
            await deadline.BoundAsync("waiting for the refusal", () => Assertions.Expect(dialog.GetByRole(AriaRole.Alert)).ToBeVisibleAsync());
            await deadline.BoundAsync("the press is off", () => Assertions.Expect(splitPress).ToBeDisabledAsync());
            output.WriteLine("refusal: " + await harness.ScreenshotAsync(deadline, "3-refusal"));

            // Ticking it back makes the plan right again.
            await followerTick.CheckAsync();
            await deadline.BoundAsync("the refusal goes", () => Assertions.Expect(dialog.GetByRole(AriaRole.Alert)).ToBeHiddenAsync());
            await deadline.BoundAsync("the press is on again", () => Assertions.Expect(splitPress).ToBeEnabledAsync());
            Assert.Equal(0, Volatile.Read(ref splits));

            await splitPress.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());
            Assert.Equal(1, Volatile.Read(ref splits));

            // The corner says what was made, with a link to it.
            var chicklet = page.Locator(".hatch-confirmation");
            await deadline.BoundAsync("waiting for the confirmation", () =>
                Assertions.Expect(chicklet).ToContainTextAsync(new Regex(Regex.Escape($"{epic.Key} split. ") + @"E2E-\d+ is parked")));
            var said = await chicklet.InnerTextAsync();
            var newKey = Regex.Match(said, @"split\. (E2E-\d+) is parked").Groups[1].Value;
            output.WriteLine("confirmation: " + await harness.ScreenshotAsync(deadline, "4-confirmation"));

            // The new epic holds the blocked ticket and its follower; the free one stayed.
            var moved = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{blocked.Key}", Web);
            var followed = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{follower.Key}", Web);
            var stayed = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{free.Key}", Web);
            Assert.Equal(newKey, moved!.ParentKey);
            Assert.Equal(newKey, followed!.ParentKey);
            Assert.Equal(epic.Key, stayed!.ParentKey);

            await harness.GoToAsync(deadline, "/issues/" + newKey);
            await deadline.BoundAsync("the new epic's page", () => Assertions.Expect(page.GetByText(blocked.Title).First).ToBeVisibleAsync());
            output.WriteLine("new epic: " + await harness.ScreenshotAsync(deadline, "5-new-epic"));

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

    /// <summary>
    /// A split made from the epic's own peek, pressed with nothing else touched: the peek stays open under
    /// the dialog, and reads the epic's card again once the split lands, rather than keeping the
    /// Specification it opened with. HA-4254's gap was that it did not - the <c>## Split off</c> section the
    /// server adds is what the stale read would have missed.
    /// </summary>
    private async Task RunPeekRereadAsync(string name)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var seed = await SeedAsync(http);

            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            var heading = $"Split {seed.Epic.Key} at its blocker";
            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = heading });
            var splitPress = dialog.GetByRole(AriaRole.Button, new() { Name = "Split and park", Exact = true });

            await deadline.BoundAsync("peeking the epic", () =>
                page.Locator(".hatch-card", new() { HasText = "Saved cards" }).First.ClickAsync());
            var peek = page.Locator("[aria-modal='true']", new() { HasText = seed.Epic.Key });
            var peekSplit = peek.GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true });
            await deadline.BoundAsync("waiting for the peek's press", () => Assertions.Expect(peekSplit).ToBeVisibleAsync());
            await peekSplit.ClickAsync();

            await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
            await deadline.BoundAsync("the press is on", () => Assertions.Expect(splitPress).ToBeEnabledAsync());
            output.WriteLine("peek dialog: " + await harness.ScreenshotAsync(deadline, "1-peek-dialog"));

            await splitPress.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());

            // The peek stays open, under the dialog that just closed, and reads the card again.
            await deadline.BoundAsync("the peek stays", () => Assertions.Expect(peek).ToBeVisibleAsync());
            await deadline.BoundAsync("the peek reads the epic's card again", () => Assertions.Expect(peek).ToContainTextAsync("Split off"));
            output.WriteLine("peek re-read: " + await harness.ScreenshotAsync(deadline, "2-peek-split-off"));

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

    /// <summary>
    /// HA-4151's acceptance, driven: the dialog has <b>Look again on</b>, empty to begin with; a day three days
    /// ahead goes with the press, and the new epic holds it and reads it on its parked line.
    /// </summary>
    private async Task RunDayAsync(string name)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var seed = await SeedAsync(http);

            await harness.OpenAsync(deadline, baseUrl, "/");
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            var dialog = page.Locator("[aria-modal=\"true\"]", new() { HasText = $"Split {seed.Epic.Key} at its blocker" });
            var splitPress = dialog.GetByRole(AriaRole.Button, new() { Name = "Split and park", Exact = true });

            await harness.GoToAsync(deadline, "/issues/" + seed.Blocked.Key);
            var open = page.GetByRole(AriaRole.Button, new() { Name = "Split", Exact = true });
            await deadline.BoundAsync("waiting for Split on the blocked ticket", () => Assertions.Expect(open).ToBeVisibleAsync());
            await open.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog", () => Assertions.Expect(dialog).ToBeVisibleAsync());
            await deadline.BoundAsync("the press is on", () => Assertions.Expect(splitPress).ToBeEnabledAsync());

            var date = dialog.GetByLabel("Look again on");
            await deadline.BoundAsync("the day is empty to begin with", () => Assertions.Expect(date).ToHaveValueAsync(""));
            output.WriteLine("dialog: " + await harness.ScreenshotAsync(deadline, "1-dialog"));

            var day = DateTime.UtcNow.AddDays(3);
            var chosen = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var said = $"Look again on {day.Day} {day.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture)}";
            await deadline.BoundAsync("filling the day", () => date.FillAsync(chosen));
            await deadline.BoundAsync("the day is held", () => Assertions.Expect(date).ToHaveValueAsync(chosen));
            await deadline.BoundAsync("the press is still on", () => Assertions.Expect(splitPress).ToBeEnabledAsync());
            output.WriteLine("day chosen: " + await harness.ScreenshotAsync(deadline, "2-day-chosen"));

            await splitPress.ClickAsync();
            await deadline.BoundAsync("waiting for the dialog to close", () => Assertions.Expect(dialog).ToBeHiddenAsync());

            var chicklet = page.Locator(".hatch-confirmation");
            await deadline.BoundAsync("waiting for the confirmation", () =>
                Assertions.Expect(chicklet).ToContainTextAsync(new Regex(Regex.Escape($"{seed.Epic.Key} split. ") + @"E2E-\d+ is parked")));
            var newKey = Regex.Match(await chicklet.InnerTextAsync(), @"split\. (E2E-\d+) is parked").Groups[1].Value;

            var made = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{newKey}", Web);
            Assert.Equal(chosen, made!.Parked!.LookAgainOn);

            await harness.GoToAsync(deadline, "/issues/" + newKey);
            await deadline.BoundAsync("the parked line reads the day", () =>
                Assertions.Expect(page.Locator(".hatch-parked-line").First).ToContainTextAsync($"{said}."));
            output.WriteLine("new epic: " + await harness.ScreenshotAsync(deadline, "3-new-epic"));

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

    /// <summary>An epic with a story that only a person can do, and has a question open; a story that waits on it; and a free one.</summary>
    private static async Task<Seed> SeedAsync(HttpClient http)
    {
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var epic = await FileAsync(http, project.Id, "epic", "Saved cards", null);
        var blocked = await FileAsync(http, project.Id, "story", "The account and a first run", epic.Key);
        var follower = await FileAsync(http, project.Id, "story", "What the first run found", epic.Key);
        var free = await FileAsync(http, project.Id, "story", "Clearer errors", epic.Key);
        using (var response = await http.PutAsJsonAsync($"/api/issues/{blocked.Key}/human-work", new HumanWorkRequest(HumanWorkValues.Human), Web))
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await PostAsync<CommentCreateRequest, CommentDto>(http, $"/api/issues/{blocked.Key}/comments", new(Waiting, "question"));
        using (var response = await http.PostAsJsonAsync($"/api/issues/{follower.Key}/dependencies", new { dependsOnKey = blocked.Key }, Web))
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return new Seed(project, epic, blocked, follower, free);
    }

    private sealed record Seed(ProjectDto Project, IssueDto Epic, IssueDto Blocked, IssueDto Follower, IssueDto Free);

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
