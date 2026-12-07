using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3070's acceptance, in a real browser: the issue page's own "Pull in"
/// button opens a dialog offering the caller's lists and a title defaulted
/// to the issue's own, Add makes a todo filed from the issue, and the
/// dialog's link lands on that todo's own page in Peck, with a card for the
/// ticket. Run at the desktop viewport in Chromium and on the
/// <c>iPhone 14 Pro</c> profile in WebKit, where nothing may scroll
/// sideways. A third case turns Peck off first and finds no button. The
/// wall is off, so the person is the one at the machine.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PullInFromIssuePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PullInButton = "button:text-is(\"Pull in\")";

    private const string AddButton = ".hatch-modal__panel button:text-is(\"Add\")";

    private const string IssueTitle = "Tell Sam it shipped";

    private const string ListName = "Chores";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task PullIn_MakesATodoAndOpensItInPeck_AtTheDesktopProfile() =>
        RunAsync("PullInDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task PullIn_MakesATodoAndOpensItInPeck_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("PullInPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task PullIn_IsNotDrawnWithPeckOff()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        return RunOffAsync();
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            foreach (var index in new[] { E2eHarness.BundleIndex(), E2eHarness.PeckBundleIndex() })
            {
                Assert.True(File.Exists(index), $"{index} is missing: build the SPAs first (`make test-e2e`).");
            }

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (issueKey, column) = await deadline.BoundAsync("seeding the issue and the list", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{issueKey}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");

            await harness.ClickAsync(deadline, PullInButton);
            await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel");

            // The title starts as the issue's own, and the one list reads by name; both are reachable by
            // their labels, scoped to the dialog since the page's own Title level pill answers to "Title" too.
            var page = harness.Page!;
            var dialog = page.Locator(".hatch-modal__panel");
            Assert.Equal(IssueTitle, await deadline.BoundAsync("reading the title field", () => dialog.GetByLabel("Title").InputValueAsync()));
            Assert.Equal(ListName, await deadline.BoundAsync("reading the list field", () =>
                dialog.GetByLabel("List").Locator("option:checked").InnerTextAsync()));

            await AssertFitsAsync(harness, deadline, $"the dialog at the {profileName} profile");
            output.WriteLine($"screenshot: {await harness.ScreenshotAsync(deadline, $"pull-in-dialog-{profileName}")}");

            // Escape leaves the board untouched - the modal's own handling, proven by nothing having been sent yet.
            await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel");
            await harness.ClickAsync(deadline, PullInButton);
            await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel");

            await harness.ClickAsync(deadline, AddButton);
            await harness.WaitForVisibleAsync(deadline, ".hatch-modal__panel a");

            var href = await deadline.BoundAsync("reading the link", () => page.Locator(".hatch-modal__panel a").GetAttributeAsync("href"));
            output.WriteLine($"link: {href}");
            Assert.Matches(@"^/peck/lists/[^/]+/todos/[^/]+$", href);

            await deadline.BoundAsync("following the link", () => page.Locator(".hatch-modal__panel a").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-ticket-card");

            var card = await deadline.BoundAsync("reading the ticket card", () => page.EvaluateAsync<JsonElement>("""
                () => {
                  const card = document.querySelector('.peck-ticket-card');
                  return {
                    key: card.querySelector('.peck-ticket-card-key')?.textContent ?? null,
                    title: card.querySelector('.peck-ticket-card-title')?.textContent ?? null,
                    column: card.querySelector('.peck-pill')?.textContent ?? null,
                  };
                }
                """));
            output.WriteLine($"card: {card}");
            Assert.Equal(issueKey, card.GetProperty("key").GetString());
            Assert.Equal(IssueTitle, card.GetProperty("title").GetString());
            Assert.Equal(column, card.GetProperty("column").GetString());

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

    private async Task RunOffAsync()
    {
        var harness = new E2eHarness("PullInPeckOff");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (issueKey, _) = await deadline.BoundAsync("seeding the issue and the list", () => SeedAsync(baseUrl));

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            using var off = await http.PutAsJsonAsync("/api/settings", new HatchSettingsWriteRequest(null, null, PeckEnabled: false), Web);
            Assert.True(off.IsSuccessStatusCode, $"PUT /api/settings answered {(int)off.StatusCode}");

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{issueKey}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-issue-page");
            await harness.WaitForVisibleAsync(deadline, "button:text-is(\"Delete\")");

            Assert.Equal(0, await deadline.BoundAsync("counting Pull in buttons", () => harness.Page!.Locator(PullInButton).CountAsync()));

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

    /// <summary>A project with one task, and one list the caller is the only member of. Answers the issue's key and its column's name.</summary>
    private static async Task<(string IssueKey, string Column)> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PLI", "Pull in"));
        var issue = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", IssueTitle, null, null, null, null));
        await PostAsync<ListCreateRequest, ListDto>(http, "/api/lists", new("TODO", ListName));

        var statuses = await GetAsync<JsonElement>(http, "/api/statuses");
        var column = statuses.EnumerateArray().Single(s => s.GetProperty("id").GetInt32() == issue.StatusId).GetProperty("name").GetString()!;

        return (issue.Key, column);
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

    /// <summary>Nothing in the dialog is wider than the viewport.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await deadline.BoundAsync($"measuring the page {when}", () => harness.Page!.EvaluateAsync<JsonElement>("""
            () => ({ scroll: document.scrollingElement.scrollWidth, client: document.scrollingElement.clientWidth })
            """));
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read}");
    }
}
