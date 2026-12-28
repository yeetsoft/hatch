using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3710, drawn: a first message typed in the docked panel on an issue's page is posted with that issue's
/// key as <c>subject</c>, and the box's own words are what the person sees. A scratch database has no runner,
/// so the runner list, the start and the send are answered here with <c>RouteAsync</c> and the send's body is
/// read back; the prompt the runner is handed is the API cases' to check. The bundle is real. A phone has no
/// docked panel, so this is a desktop case.
/// </summary>
public class AssistantFirstMessageSubjectTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Entry = "nav.hatch-primary-nav button.hatch-assistant-entry";
    private const string Docked = "aside.hatch-assistant-panel";
    private const string Box = "aside.hatch-assistant-panel textarea[aria-label='Message']";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ATypedFirstMessage_IsPostedWithTheIssueInView_AndNothingElseAddsOne()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantFirstMessageSubject");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var sent = new List<string>();
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("AEFS", "Subject Checks"));
            var issue = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to ask about", null, null, null, null));

            var started = Guid.NewGuid();
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{issue.Key}", async context =>
            {
                await context.RouteAsync("**/api/conversations/runners", route => route.FulfillAsync(new()
                {
                    ContentType = "application/json",
                    Body = JsonSerializer.Serialize(new[] { new { name = "Nimbus", state = "idle", where = (string?)null, agent = (string?)null, claimKey = (string?)null, why = (string?)null } }),
                }));
                await context.RouteAsync("**/api/conversations", route => route.Request.Method == "POST"
                    ? route.FulfillAsync(new() { Status = 201, ContentType = "application/json", Body = JsonSerializer.Serialize(new { id = started }) })
                    : route.ContinueAsync());
                await context.RouteAsync($"**/api/conversations/{started}/messages", route =>
                {
                    lock (sent) sent.Add(route.Request.PostData ?? "");
                    return route.FulfillAsync(new() { Status = 204 });
                });
            });
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Docked);
            var page = harness.Page!;

            await deadline.BoundAsync("typing the question", () => page.Locator(Box).FillAsync("why is this stuck?"));
            output.WriteLine("typed: " + await harness.ScreenshotAsync(deadline, "assistant-first-message-subject-typed"));
            await deadline.BoundAsync("sending it", () => page.Locator("aside.hatch-assistant-panel button:has-text('Send')").ClickAsync());
            await deadline.BoundAsync("waiting for the post", async () =>
            {
                while (true)
                {
                    lock (sent) if (sent.Count > 0) return;
                    await Task.Delay(100);
                }
            });

            string body;
            lock (sent) body = Assert.Single(sent);
            using var posted = JsonDocument.Parse(body);
            Assert.Equal("why is this stuck?", posted.RootElement.GetProperty("text").GetString());
            Assert.Equal(issue.Key, posted.RootElement.GetProperty("subject").GetString());
            output.WriteLine("posted: " + body);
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
