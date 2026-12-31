using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3265's acceptance, rendered: the issue page of a ticket in a deferred
/// column with an open question titles the card <i>Asked (1)</i>, says the ticket
/// was deferred with it open and not that it shipped, and keeps the answer box.
/// The same question is gone from the Ballot.
///
/// <para>And a question set aside and asked again on a parked ticket: the issue page keeps it in the thread with its
/// options, says where it is asked now with a link, and asks nobody for an answer.</para>
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class DeferredQuestionPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADeferredTicketsQuestion_IsAskedNotWaiting_AtTheDesktopProfile() => RunAsync("DeferredQuestionDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADeferredTicketsQuestion_IsAskedNotWaiting_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("DeferredQuestionPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASetAsideQuestion_SaysWhereItIsAskedNow_AtTheDesktopProfile() => SetAsideAsync("SetAsideQuestionDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASetAsideQuestion_SaysWhereItIsAskedNow_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return SetAsideAsync("SetAsideQuestionPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task SetAsideAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (from, to) = await deadline.BoundAsync("setting a question aside", () => SeedSetAsideAsync(baseUrl, harness.HatchConnection));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{from}");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-question-asked-again");

            var said = page.Locator(".hatch-question-asked-again");
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(said).ToHaveTextAsync($"Not decided now. Asked again on {to}"));
            await deadline.BoundAsync("reading the options", () => Assertions.Expect(page.Locator(".hatch-comment-question .hatch-option")).ToHaveCountAsync(2));
            Assert.Equal(0, await page.Locator("h2.hatch-section-title", new() { HasTextString = "Waiting on you" }).CountAsync());
            // The page scrolls inside itself on a desktop, so the thread is brought into the shot.
            await deadline.BoundAsync("scrolling to the sentence", () => said.EvaluateAsync("line => line.scrollIntoView({ block: 'center' })"));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"set-aside-question-{profileName}", cssPixels: true)}");

            await deadline.BoundAsync("following the link", () => said.Locator("a").ClickAsync());
            await deadline.BoundAsync("reading the newer question", () => Assertions.Expect(
                page.Locator("h2.hatch-section-title", new() { HasTextString = "Asked (1)" })).ToHaveCountAsync(1));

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

    /// <summary>A story whose question was set aside onto a second, parked one. No route does it, so the helper is called here.</summary>
    private static async Task<(string From, string To)> SeedSetAsideAsync(string baseUrl, string connection)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));
        var from = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "story", "The story that was split", null, null, null, null));
        var to = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "story", "The parked half", null, null, null, null));
        var question = await SendAsync<CommentCreateRequest, CommentDto>(
            http, HttpMethod.Post, $"/api/issues/{from.Key}/comments",
            new("Which way round?", "question", null, [new QuestionOptionDto("Left first", Recommended: true), new QuestionOptionDto("Right first")]));

        var board = (await http.GetFromJsonAsync<BoardDto>("/api/board", Web))!;
        var shelf = board.Statuses.FirstOrDefault(s => s.IsDeferred)
            ?? await SendAsync<StatusCreateRequest, StatusDto>(http, HttpMethod.Post, "/api/statuses", new("Shelved", 90, false, null, true));
        await SendAsync<IssueMoveRequest, IssueDto>(http, HttpMethod.Post, $"/api/issues/{to.Key}/move", new(shelf.Id, null, null));

        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
        var toId = await db.Issues.Where(i => i.Title == "The parked half").Select(i => i.Id).SingleAsync();
        await QuestionSetAsideTests.SetAsideAsync(db, question.Id, toId);

        return (from.Key, to.Key);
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
            var key = await deadline.BoundAsync("filing the deferred story", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-question-list");

            var card = page.Locator(".hatch-card", new() { Has = page.Locator("h2.hatch-section-title", new() { HasTextString = "Asked (1)" }) });
            await deadline.BoundAsync("reading the title", () => Assertions.Expect(card).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(card).ToContainTextAsync($"{key} was deferred with these open"));
            await deadline.BoundAsync("reading no shipped", () => Assertions.Expect(card).Not.ToContainTextAsync("shipped"));
            await deadline.BoundAsync("finding the answer box", () => Assertions.Expect(card.Locator("input")).ToBeVisibleAsync());
            Assert.Equal(0, await page.Locator("h2.hatch-section-title", new() { HasTextString = "Waiting on you" }).CountAsync());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"deferred-question-{profileName}")}");

            await harness.GoToAsync(deadline, "/ballot");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");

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

    /// <summary>One story with a hold question, moved into a deferred column.</summary>
    private static async Task<string> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));
        var story = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "story", "The story that was shelved", null, null, null, null));
        await SendAsync<CommentCreateRequest, CommentDto>(
            http, HttpMethod.Post, $"/api/issues/{story.Key}/comments", new("Which way round?", "question", null, null));

        var board = (await http.GetFromJsonAsync<BoardDto>("/api/board", Web))!;
        var shelf = board.Statuses.FirstOrDefault(s => s.IsDeferred)
            ?? await SendAsync<StatusCreateRequest, StatusDto>(http, HttpMethod.Post, "/api/statuses", new("Shelved", 90, false, null, true));
        await SendAsync<IssueMoveRequest, IssueDto>(http, HttpMethod.Post, $"/api/issues/{story.Key}/move", new(shelf.Id, null, null));

        return story.Key;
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
