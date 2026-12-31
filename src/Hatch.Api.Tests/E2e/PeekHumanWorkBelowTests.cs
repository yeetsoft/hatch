using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3780: a card's peek lists the ready human work beneath it. An epic with a human task two levels down
/// shows one row, and pressing it closes the peek and opens the task's page; an epic with six shows five and
/// "and 1 more", which opens the epic's own page; a card with none draws no list, and nor does an epic whose
/// only human task waits on an open story (HA-4187). Drawn in the light and the
/// dark theme. The desktop only: a phone has no peek, since a tap on a card opens the issue page.
/// </summary>
public class PeekHumanWorkBelowTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string List = ".hatch-peek .hatch-humanbelow";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record Seeded(string Deep, string DeepTask, string Many, string None, string Blocked);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePeek_ListsTheHumanWorkBeneath_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeekHumanWorkBelow");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var seeded = await deadline.BoundAsync("filing the issues", () => SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            foreach (var theme in new[] { "light", "dark" })
            {
                await harness.GoToAsync(deadline, "/");
                await harness.WaitForFirstColumnAsync(deadline);
                await harness.EvaluateAsync<bool>(deadline, "setting the theme", $"() => {{ document.documentElement.setAttribute('data-theme', '{theme}'); return true; }}");

                // 1. A task two levels down: one row, and pressing it opens the task.
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{seeded.Deep}\"]");
                await harness.WaitForVisibleAsync(deadline, List);
                var deep = await ReadAsync(harness, deadline);
                output.WriteLine($"{theme} deep: {deep}");
                Assert.Equal("Human work ready below", deep.GetProperty("heading").GetString());
                Assert.Equal(1, deep.GetProperty("rows").GetInt32());
                Assert.Contains(seeded.DeepTask, deep.GetProperty("text").GetString());
                Assert.True(deep.GetProperty("beforeMeta").GetBoolean(), "the list comes before the meta row");
                Assert.StartsWith("rgb(", deep.GetProperty("headingColor").GetString());
                Assert.False(deep.GetProperty("overflows").GetBoolean(), "the list fits the dialog");
                await harness.ScreenshotAsync(deadline, $"{theme}-one-row");
                await harness.ClickAsync(deadline, $"{List} a[href=\"/issues/{seeded.DeepTask}\"]");
                await harness.WaitForVisibleAsync(deadline, ".hatch-status-bar");
                Assert.EndsWith($"/issues/{seeded.DeepTask}", harness.Page!.Url);
                Assert.Equal(0, await harness.Page!.Locator(".hatch-peek").CountAsync());

                // 2. Six: five rows and "and 1 more", which opens the epic's own page.
                await harness.GoToAsync(deadline, "/");
                await harness.WaitForFirstColumnAsync(deadline);
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{seeded.Many}\"]");
                await harness.WaitForVisibleAsync(deadline, List);
                var many = await ReadAsync(harness, deadline);
                output.WriteLine($"{theme} many: {many}");
                Assert.Equal(6, many.GetProperty("rows").GetInt32());
                Assert.Contains("and 1 more", many.GetProperty("text").GetString());
                Assert.False(many.GetProperty("overflows").GetBoolean(), "the list fits the dialog");
                await harness.ScreenshotAsync(deadline, $"{theme}-six");
                await harness.ClickAsync(deadline, $"{List} a[href=\"/issues/{seeded.Many}\"]");
                await harness.WaitForVisibleAsync(deadline, ".hatch-status-bar");
                Assert.EndsWith($"/issues/{seeded.Many}", harness.Page!.Url);

                // 3. A card with none draws no list and no heading.
                await harness.GoToAsync(deadline, "/");
                await harness.WaitForFirstColumnAsync(deadline);
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{seeded.None}\"]");
                await harness.WaitForVisibleAsync(deadline, ".hatch-peek");
                Assert.Equal(0, await harness.Page!.Locator(".hatch-humanbelow").CountAsync());
                await harness.ScreenshotAsync(deadline, $"{theme}-none");

                // 4. Human work that waits on an open story is not ready, so there is no list either.
                await harness.GoToAsync(deadline, "/");
                await harness.WaitForFirstColumnAsync(deadline);
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{seeded.Blocked}\"]");
                await harness.WaitForVisibleAsync(deadline, ".hatch-peek");
                await deadline.BoundAsync("reading no list on the blocked epic", () => Assertions.Expect(harness.Page!.Locator(".hatch-humanbelow")).ToHaveCountAsync(0));
                await harness.ScreenshotAsync(deadline, $"{theme}-blocked");
            }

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

    private static Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading the list", """
            () => {
              const list = document.querySelector('.hatch-peek .hatch-humanbelow');
              const meta = document.querySelector('.hatch-peek .hatch-peek-meta');
              const heading = list.querySelector('.hatch-humanbelow-heading');
              const dialog = list.closest('.hatch-peek');
              return {
                heading: heading.textContent,
                headingColor: getComputedStyle(heading).color,
                rows: list.querySelectorAll('li').length,
                text: list.innerText,
                beforeMeta: !!(list.compareDocumentPosition(meta) & Node.DOCUMENT_POSITION_FOLLOWING),
                overflows: list.scrollWidth > list.clientWidth + 1 || list.getBoundingClientRect().right > dialog.getBoundingClientRect().right + 1,
              };
            }
            """);

    /// <summary>
    /// An epic holding a story holding a human task, an epic holding six human tasks, a plain agent story, and an
    /// epic whose human task waits on that story. A column so the board draws them.
    /// </summary>
    private static async Task<Seeded> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.Statuses.Add(new EfHatchStatus { Name = "todo", SortOrder = 10, Color = "#e8eaed" });
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PHB", "E2E"));

        async Task<IssueDto> FileAsync(string type, string title, string? parent, bool human = false)
        {
            var issue = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, type, title, null, parent, null, null));
            if (human)
            {
                using var response = await http.PutAsJsonAsync($"/api/issues/{issue.Key}/human-work", new HumanWorkRequest(HumanWorkValues.Human), Web);
                Assert.True(response.IsSuccessStatusCode, $"PUT human-work answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            }

            return issue;
        }

        var deep = await FileAsync("epic", "Epic with a deep task", null);
        var story = await FileAsync("story", "Story between", deep.Key);
        var deepTask = await FileAsync("task", "Call the supplier about the licence", story.Key, human: true);

        var many = await FileAsync("epic", "Epic with six tasks", null);
        for (var i = 1; i <= 6; i++) await FileAsync("task", $"Person task number {i}", many.Key, human: true);

        var none = await FileAsync("story", "Story for agents", null);
        var blocked = await FileAsync("epic", "Epic with a blocked task", null);
        var waiting = await FileAsync("task", "Stick a label on the door", blocked.Key, human: true);
        using (var response = await http.PostAsJsonAsync($"/api/issues/{waiting.Key}/dependencies", new { dependsOnKey = none.Key }, Web))
            Assert.True(response.IsSuccessStatusCode, $"POST dependencies answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

        return new Seeded(deep.Key, deepTask.Key, many.Key, none.Key, blocked.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
