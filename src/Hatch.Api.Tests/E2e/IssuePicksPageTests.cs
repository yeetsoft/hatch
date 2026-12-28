using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3581: an issue's picks on its page, rendered and driven against the real
/// host and the built bundle. A story nobody has picked for reads "the playbook
/// decides" twice; under Edit a model and an effort are chosen, the Details card
/// then names who set them, the history says what changed, a refused change
/// shows the server's own sentence, and clearing puts the playbook back.
///
/// <para>Run on both profiles. The wall-off caller this host serves is a person;
/// what a key may write is held by the server's own tests.</para>
/// </summary>
public class IssuePicksPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Details = ".hatch-card:has(h2.hatch-section-title:text-is(\"Details\"))";

    private const string CodingLabel = $"{Details} :text-is(\"Coding pick\")";

    private const string Model = "select[aria-label=\"Planning pick model\"]";

    private const string Effort = "select[aria-label=\"Planning pick effort\"]";

    private const string Refusal = "a pick is refused for this test";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePicks_ReadSetAndClear_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "IssuePicks");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePicks_ReadSetAndClear_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "IssuePicksPhone");
    }

    private async Task RunAsync(DeviceProfile? profile, string name)
    {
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
            var key = await deadline.BoundAsync("filing the issue", () => SeedAsync(baseUrl, harness.Services));

            // 1. Nobody has picked, so both read as the playbook's call.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}");
            await harness.WaitForVisibleAsync(deadline, Details);
            var unset = await DetailsAsync(harness, deadline);
            Assert.Matches(@"Planning pick\s+the playbook decides", unset);
            Assert.Matches(@"Coding pick\s+the playbook decides", unset);
            await ShootAsync(harness, deadline, $"{name}-1-unset", CodingLabel);

            // 2. A model and an effort, chosen under Edit. Each saves on its own.
            // The history is read when it is first opened, so it is opened and read before the first pick: a read
            // that began after the pick would be counted late.
            await harness.ClickAsync(deadline, "summary.hatch-section-title:has-text(\"History\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-event");
            await harness.ClickAsync(deadline, $"{Details} button:text-is(\"Edit\")");
            await ChooseAsync(harness, deadline, Model, "sonnet", "model none → sonnet");
            await ChooseAsync(harness, deadline, Effort, "medium", "effort none → medium");
            await ShootAsync(harness, deadline, $"{name}-2-editing", CodingLabel);

            // 3. Read mode names who set it, and the history says what changed.
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var by = (await deadline.BoundAsync(
                "reading the issue", () => http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web)))!.PlanningPickBy;
            Assert.False(string.IsNullOrWhiteSpace(by));
            await harness.ClickAsync(deadline, $"{Details} button:text-is(\"Done\")");
            var set = await DetailsAsync(harness, deadline);
            Assert.Contains($"sonnet, medium effort, set by {by}", set);
            Assert.Matches(@"Coding pick\s+the playbook decides", set);
            var history = await HistoryAsync(harness, deadline);
            output.WriteLine(history);
            Assert.Contains("planning pick changed", history);
            await ShootAsync(harness, deadline, $"{name}-3-set", CodingLabel);

            // 4. A refused change shows the server's sentence and changes nothing.
            await harness.ClickAsync(deadline, $"{Details} button:text-is(\"Edit\")");
            await deadline.BoundAsync("refusing the next pick", () => harness.Page!.RouteAsync(
                "**/api/issues/*/picks",
                route => route.FulfillAsync(new()
                {
                    Status = 400,
                    ContentType = "application/json",
                    Body = JsonSerializer.Serialize(Refusal),
                })));
            await harness.SelectOptionAsync(deadline, Model, "haiku");
            await harness.WaitForVisibleAsync(deadline, $"p.text-danger:text-is(\"{Refusal}\")");
            Assert.Equal("sonnet", await ValueAsync(harness, deadline, Model));
            await ShootAsync(harness, deadline, $"{name}-4-refused", "p.text-danger");
            await deadline.BoundAsync("removing the refusal", () => harness.Page!.UnrouteAsync("**/api/issues/*/picks"));

            // 5. Cleared, the playbook decides again.
            await ChooseAsync(harness, deadline, Model, "", "model sonnet → none");
            await ChooseAsync(harness, deadline, Effort, "", "effort medium → none");
            await harness.ClickAsync(deadline, $"{Details} button:text-is(\"Done\")");
            Assert.Matches(@"Planning pick\s+the playbook decides", await DetailsAsync(harness, deadline));
            await ShootAsync(harness, deadline, $"{name}-5-cleared", CodingLabel);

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

    /// <summary>Picks <paramref name="value"/> and waits for the history to say so, which is after the save and the re-read.</summary>
    private static async Task ChooseAsync(E2eHarness harness, Deadline deadline, string select, string value, string line)
    {
        await harness.SelectOptionAsync(deadline, select, value);
        await harness.WaitForFunctionAsync(
            deadline,
            $"waiting for the history to say {line}",
            "(line) => [...document.querySelectorAll('.hatch-event')].some((e) => e.textContent.includes(line))",
            line);
        Assert.Equal(value, await ValueAsync(harness, deadline, select));
    }

    /// <summary>Scrolls the element into the middle of the screen, then saves what a person would see.</summary>
    private async Task ShootAsync(E2eHarness harness, Deadline deadline, string label, string selector)
    {
        await harness.EvaluateOnAsync<bool>(
            deadline, $"scrolling to {selector}", selector, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
        output.WriteLine($"--- {label}: {await harness.ScreenshotAsync(deadline, label)}");
    }

    private static Task<string> ValueAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, "reading a select", selector, "(el) => el.value");

    private static Task<string> DetailsAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateOnAsync<string>(deadline, "reading the Details card", Details, "(card) => card.innerText");

    /// <summary>The history rows' text, read whether or not the section is open.</summary>
    private static Task<string> HistoryAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string>(
            deadline,
            "reading the history",
            "() => [...document.querySelectorAll('.hatch-event')].map((e) => e.textContent).join('\\n')");

    /// <summary>A story with no pick, with a column to sit in. Returns its key.</summary>
    private static async Task<string> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.Statuses.Add(new EfHatchStatus { Name = "todo", SortOrder = 10, Color = "#e8eaed" });
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PCK", "Picks"));
        var story = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "story", "Story", null, null, null, null));
        return story.Key;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
