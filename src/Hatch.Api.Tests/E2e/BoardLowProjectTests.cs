using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3355's acceptance, seen: a board with one project at low draws a card at normal in that project
/// with the down mark and the project's own sentence, keeps a low card's own sentence, draws nothing for an
/// expedited card there, and sits the low project's cards below the normal project's. A screenshot of the
/// cards is left in the case's artifact directory.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class BoardLowProjectTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string ProjectSentence = "Low - its project is low priority; its tickets wait while another project has work";
    private const string OwnSentence = "Low - reached after everything normal, and only while the session window is on pace";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheBoard_MarksACardInALowProject_AndSitsItBelowTheNormalProjects()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardLowProject");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the cards", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true, deviceScaleFactor: 2);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await deadline.BoundAsync("waiting for the cards", () =>
                page.Locator(".hatch-card", new() { HasText = "Low project expedited" }).First.WaitForAsync(new() { State = WaitForSelectorState.Visible }));

            var measured = await harness.EvaluateAsync<JsonElement>(deadline, "reading the cards", """
                () => [...document.querySelectorAll('.hatch-card:not(.hatch-card-preview)')].map((card) => ({
                  title: card.querySelector('.hatch-card-title')?.textContent ?? '',
                  marks: [...card.querySelectorAll('.hatch-card-marks > *')].map((m) => ({
                    text: m.textContent.trim(), cls: m.className, title: m.getAttribute('title'),
                  })),
                }))
                """);
            output.WriteLine(measured.ToString());
            var cards = measured.EnumerateArray().ToList();
            var order = cards.Select(c => c.GetProperty("title").GetString()!).ToList();
            JsonElement Card(string title) => cards.Single(c => c.GetProperty("title").GetString() == title);

            var normalInLow = Card("Low project normal").GetProperty("marks").EnumerateArray().Single();
            Assert.Equal("↓", normalInLow.GetProperty("text").GetString());
            Assert.Contains("hatch-card-expedited low", normalInLow.GetProperty("cls").GetString());
            Assert.Equal(ProjectSentence, normalInLow.GetProperty("title").GetString());

            var lowInLow = Card("Low project low").GetProperty("marks").EnumerateArray().Single();
            Assert.Equal("↓", lowInLow.GetProperty("text").GetString());
            Assert.Equal(OwnSentence, lowInLow.GetProperty("title").GetString());

            Assert.Empty(Card("Low project expedited").GetProperty("marks").EnumerateArray());
            Assert.Empty(Card("Normal project normal").GetProperty("marks").EnumerateArray());

            // The low project's band comes last, its own levels in order inside it.
            Assert.Equal(
                ["Normal project normal", "Low project expedited", "Low project normal", "Low project low"],
                order);

            await BoardCardMarksTests.CardsAsync(harness, deadline, "low-project-cards");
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

    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var normal = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NRM", "Normal"));
        var low = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LOW", "Low"));
        await PutAsync<ProjectPriorityWriteRequest, ProjectDto>(http, $"/api/projects/{low.Id}/priority", new("low"));

        async Task FileAsync(ProjectDto project, string title, string? priority) =>
            await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", title, null, null, null, null, Priority: priority));

        // Filed low project first, so the order on the board is the float's doing and not the filing order's.
        await FileAsync(low, "Low project low", "low");
        await FileAsync(low, "Low project normal", null);
        await FileAsync(low, "Low project expedited", "expedited");
        await FileAsync(normal, "Normal project normal", null);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private static async Task<TResponse> PutAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PutAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PUT {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
