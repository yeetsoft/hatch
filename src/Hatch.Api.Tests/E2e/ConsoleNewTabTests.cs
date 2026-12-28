using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3205's new-tab chord in the console, driven on the real app in Chromium:
/// on a scoped board, Meta, Ctrl, Shift and Alt each held with Enter open the
/// highlighted issue in another tab with the scope in its address, and leave
/// this tab as it was (console gone, no card peeked or focused); a whole key
/// typed, then the chord, opens that issue; a moved highlight wins over it;
/// the <b>Search everything</b> row opens Search with <c>q</c> and <c>scope</c>;
/// and the command list and the question after a move ignore the modifier. The
/// footer names the chord. The installed app has no second tab and cannot be
/// driven here.
/// </summary>
public class ConsoleNewTabTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Panel = ".hatch-omni";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Desktop_OpensInANewTab()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ConsoleNewTab-desktop");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("TABS", "Tab Checks"));
            var other = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ELSE", "Elsewhere"));
            var first = await CreateAsync(http, project.Id, "task", "Alpha dashboard task");
            var second = await CreateAsync(http, project.Id, "task", "Beta dashboard task");
            await CreateAsync(http, other.Id, "task", "Gamma elsewhere task");

            await harness.OpenAsync(deadline, baseUrl, $"/?scope={project.Key}");
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;
            var card = $"[data-issue-key='{first.Key}']";
            await harness.WaitForVisibleAsync(deadline, card);

            async Task OpenConsoleAsync(string text)
            {
                await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
                await harness.WaitForVisibleAsync(deadline, Prompt);
                await deadline.BoundAsync($"typing {text}", () => page.Locator(Prompt).FillAsync(text));
            }

            async Task<IPage> ChordAsync(string chord)
            {
                var tab = await deadline.BoundAsync($"pressing {chord}", () =>
                    page.Context.RunAndWaitForPageAsync(() => page.Keyboard.PressAsync(chord)));
                await tab.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
                return tab;
            }

            async Task AssertThisTabLeftAloneAsync()
            {
                await harness.WaitForHiddenAsync(deadline, Panel);
                Assert.Equal(0, await page.Locator("[aria-modal='true']").CountAsync());
                Assert.Equal(0, await page.Locator(".hatch-peek").CountAsync());
                Assert.False(await page.EvaluateAsync<bool>($"document.activeElement?.matches(\"{card}\") ?? false"));
                Assert.DoesNotContain("/issues/", new Uri(page.Url).AbsolutePath);
            }

            // The footer names the chord after the open hint.
            await OpenConsoleAsync("dashboard");
            var footer = await page.Locator(".hatch-omni-keys").InnerTextAsync();
            output.WriteLine($"footer: {footer}");
            Assert.Matches("(⌘↵|Ctrl\\+Enter) new tab", footer);
            await page.Keyboard.PressAsync("Escape");
            await harness.WaitForHiddenAsync(deadline, Panel);

            // The rows run most recently active first, and `second` was filed after `first`.
            // Each modifier opens the highlighted issue, in the tab's scope.
            foreach (var chord in new[] { "Meta+Enter", "Control+Enter", "Shift+Enter", "Alt+Enter" })
            {
                await OpenConsoleAsync("dashboard");
                var tab = await ChordAsync(chord);
                var url = new Uri(tab.Url);
                output.WriteLine($"{chord}: {url.PathAndQuery}");
                Assert.Equal($"/issues/{second.Key}", url.AbsolutePath);
                Assert.Equal($"?scope={project.Key}", url.Query);
                await AssertThisTabLeftAloneAsync();
                await tab.CloseAsync();
            }

            // A whole key, typed: that issue, even though the list would put another first.
            await OpenConsoleAsync(first.Key);
            var typed = await ChordAsync("Control+Enter");
            Assert.Equal($"/issues/{first.Key}", new Uri(typed.Url).AbsolutePath);
            await AssertThisTabLeftAloneAsync();
            await typed.CloseAsync();

            // A moved highlight beats the typed key.
            await OpenConsoleAsync("dashboard");
            await page.Keyboard.PressAsync("ArrowDown");
            var moved = await ChordAsync("Control+Enter");
            Assert.Equal($"/issues/{first.Key}", new Uri(moved.Url).AbsolutePath);
            await AssertThisTabLeftAloneAsync();
            await moved.CloseAsync();

            // Search everything: q and scope in the address.
            await OpenConsoleAsync("dashboard");
            await page.Keyboard.PressAsync("ArrowDown");
            await page.Keyboard.PressAsync("ArrowDown");
            var search = await ChordAsync("Control+Enter");
            var searchUrl = new Uri(search.Url);
            output.WriteLine($"search: {searchUrl.PathAndQuery}");
            Assert.Equal("/search", searchUrl.AbsolutePath);
            Assert.Equal($"?q=dashboard&scope={project.Key}", searchUrl.Query);
            await AssertThisTabLeftAloneAsync();
            await search.CloseAsync();

            // The command list ignores the modifier: `>` rows run as they do on Enter, no tab.
            await OpenConsoleAsync(">");
            var pagesBefore = page.Context.Pages.Count;
            await deadline.BoundAsync("Ctrl+Enter in the command list", () => page.Keyboard.PressAsync("Control+Enter"));
            await Task.Delay(500);
            Assert.Equal(pagesBefore, page.Context.Pages.Count);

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

    private static Task<IssueDto> CreateAsync(HttpClient http, int projectId, string type, string title) =>
        PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(projectId, type, title, null, null, null, null));

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
