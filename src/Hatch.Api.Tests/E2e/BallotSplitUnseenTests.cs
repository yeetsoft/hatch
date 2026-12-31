using Hatch.Api.Common;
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
/// HA-4146's card, rendered: a Ballot holding the question of a split a session made says who split what, links
/// both tickets and offers the options, the answer box and Leave it parked, on the card and in the list by issue.
/// Pressing Leave it parked takes the card away.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotSplitUnseenTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly QuestionOptionDto[] Recommended = [new("keep", "Costs nothing", true), new("drop", "Costs a rewrite", false)];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASessionsSplit_SaysWhoParkedWhat_AtTheDesktopProfile() => RunAsync("BallotSplitUnseenDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASessionsSplit_SaysWhoParkedWhat_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BallotSplitUnseenPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private sealed record Split(string From, string Made);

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
            var split = await deadline.BoundAsync("splitting the epic", () => SeedAsync(baseUrl));
            await deadline.BoundAsync("marking the split as a session's", () => MarkAsync(harness.Services, split.Made));

            // The list by issue: the note sits under the question's options.
            await harness.OpenAsync(deadline, baseUrl, "/ballot?view=list");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot .hatch-ballot-split");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"split-unseen-list-{profileName}")}");

            await harness.GoToAsync(deadline, "/ballot");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card .hatch-ballot-split");
            var card = page.Locator(".hatch-ballot-card");
            var note = card.Locator(".hatch-ballot-split");
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(note).ToContainTextAsync($"split {split.Made} off {split.From} and set 1 ticket aside."));
            await deadline.BoundAsync("reading the pause line", () => Assertions.Expect(note).ToContainTextAsync("Answering does not lift the pause"));
            await deadline.BoundAsync("counting the links", () => Assertions.Expect(note.Locator("a[href^='/issues/']")).ToHaveCountAsync(2));
            await deadline.BoundAsync("counting the options", () => Assertions.Expect(card.Locator(".hatch-option")).ToHaveCountAsync(2));
            await deadline.BoundAsync("finding no level control", () => Assertions.Expect(card.GetByRole(AriaRole.Group, new() { Name = "Set level" })).ToHaveCountAsync(0));
            await deadline.BoundAsync("finding no pills", () => Assertions.Expect(card.Locator(".hatch-ballot-card-pill")).ToHaveCountAsync(0));
            await deadline.BoundAsync("opening the answer box", () => card.GetByRole(AriaRole.Button, new() { Name = "Say something else", Exact = true }).ClickAsync());
            await deadline.BoundAsync("finding the box", () => Assertions.Expect(card.GetByLabel("Your answer")).ToBeVisibleAsync());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"split-unseen-card-{profileName}")}");

            var overflow = await deadline.BoundAsync("measuring the page", () =>
                page.EvaluateAsync<double>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(overflow <= 0.5, $"the card scrolls sideways by {overflow}px at {profileName}");

            await deadline.BoundAsync("pressing Leave it parked", () => card.GetByRole(AriaRole.Button, new() { Name = "Leave it parked", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"split-unseen-left-{profileName}")}");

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

    /// <summary>An epic with a done story and a blocked one that has a question, split at the blocked story.</summary>
    private static async Task<Split> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));
        var epic = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "epic", "Payments", null, null, null, null));
        var done = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "story", "The receipt", null, epic.Key, null, null));
        var blocked = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "story", "The charge", null, epic.Key, null, null));
        var question = await SendAsync<CommentCreateRequest, CommentDto>(
            http, HttpMethod.Post, $"/api/issues/{blocked.Key}/comments", new("Which processor takes the charge?", "question", null, Recommended));

        var board = (await http.GetFromJsonAsync<BoardDto>("/api/board", Web))!;
        var closed = board.Statuses.First(s => s.IsTerminal && !s.IsDeferred);
        await SendAsync<IssueMoveRequest, IssueDto>(http, HttpMethod.Post, $"/api/issues/{done.Key}/move", new(closed.Id, null, null));

        var plan = (await http.GetFromJsonAsync<SplitPlanDto>($"/api/issues/{epic.Key}/split?blocked={blocked.Key}", Web))!;
        var result = await SendAsync<SplitRequest, SplitResultDto>(
            http, HttpMethod.Post, $"/api/issues/{epic.Key}/split",
            new SplitRequest([blocked.Key], null, question.Id, null, null, plan.Stamp, null, false));

        return new Split(epic.Key, result.NewKey);
    }

    /// <summary>The split was made through the API as a person, so the mark a key's split carries is written here.</summary>
    private static async Task MarkAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
        var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
        issue.SplitUnseenAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, HttpMethod method, string path, TRequest body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Web) };
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
