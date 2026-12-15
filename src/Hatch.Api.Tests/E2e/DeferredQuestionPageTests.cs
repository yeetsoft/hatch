using Hatch.Api.Tests.Hatch;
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
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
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
