using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3804's acceptance, rendered: with 200 cards in Done the board draws the 30 latest and the
/// header says 200; a search for a title only an unloaded card has says the filter may match
/// cards not loaded; and "Show all 200" draws every card. Run at the desktop and the phone
/// profile; a screenshot of each state is left in the case's artifact directory.
/// </summary>
public class BoardDoneOnDemandTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const int Cards = 200;
    private const int Loaded = 30;

    /// <summary>Held by the 150th-newest card, so it is past the 30 the board loads first.</summary>
    private const string OldWord = "Quokka";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Done_LoadsOnDemand_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunAsync("BoardDoneOnDemandDesktop", phone: false, profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Done_LoadsOnDemand_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardDoneOnDemandPhone", phone: true, DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, bool phone, DeviceProfile? profile)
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
            var doneColumn = await deadline.BoundAsync($"filing {Cards} cards and closing them", () => SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            var page = harness.Page!;
            var column = page.Locator(E2eHarness.Column).Nth(doneColumn);
            var cards = column.Locator(".hatch-card");
            var count = column.Locator(".hatch-column-count");
            var showAll = column.Locator(".hatch-column-showall");

            // The phone draws a terminal column folded; open it the way a person does.
            if (phone)
                await deadline.BoundAsync("opening the Done column", () => column.Locator("summary").ClickAsync());

            // 1. The 30 latest, and the whole count in the header.
            await deadline.BoundAsync("waiting for the loaded cards", () => Expect(cards, Loaded));
            await deadline.BoundAsync("waiting for the header count", () => Expect(count, Cards.ToString()));
            await deadline.BoundAsync("waiting for the press", () => Expect(showAll, $"Show all {Cards}"));
            await AssertPressHeightAsync(deadline, showAll, phone);
            await harness.ScreenshotAsync(deadline, "1-thirty-loaded");

            // 2. A search only an unloaded card matches: no card, and the column says so.
            await harness.SearchBoardAsync(deadline, OldWord);
            await deadline.BoundAsync("waiting for the unloaded note", () =>
                Expect(column.Locator(".hatch-column-hidden", new() { HasText = "may match" }), $"The filter may match some of the {Cards - Loaded} cards not loaded."));
            await deadline.BoundAsync("waiting for the filtered cards", () => Expect(cards, 0));
            await deadline.BoundAsync("waiting for the press under the filter", () => Expect(showAll, $"Show all {Cards}"));
            await harness.ScreenshotAsync(deadline, "2-search-over-trimmed");

            // 3. The press loads the rest: the old card turns up.
            await deadline.BoundAsync("pressing Show all", () => showAll.ClickAsync());
            await deadline.BoundAsync("waiting for the old card", () => Expect(cards, 1));
            await harness.SearchBoardAsync(deadline, "");
            await deadline.BoundAsync("waiting for every card", () => Expect(cards, Cards));
            await deadline.BoundAsync("waiting for the header count", () => Expect(count, Cards.ToString()));
            Assert.Equal(0, await deadline.BoundAsync("counting the press", () => showAll.CountAsync()));
            await harness.ScreenshotAsync(deadline, "3-every-card");
            output.WriteLine($"{name}: 30 of {Cards}, then {Cards}");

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

    private static Task Expect(ILocator locator, int count) =>
        Assertions.Expect(locator).ToHaveCountAsync(count, new() { Timeout = 20_000 });

    private static Task Expect(ILocator locator, string text) =>
        Assertions.Expect(locator).ToHaveTextAsync(text, new() { Timeout = 20_000 });

    /// <summary>A finger needs 44px under the phone breakpoint.</summary>
    private static async Task AssertPressHeightAsync(Deadline deadline, ILocator press, bool phone)
    {
        var box = await deadline.BoundAsync("measuring the press", () => press.BoundingBoxAsync());
        Assert.NotNull(box);
        if (phone) Assert.True(box!.Height >= 43.5, $"The press is {box.Height}px tall at the phone profile.");
    }

    /// <summary>
    /// A project and <see cref="Cards"/> tasks, each moved to the terminal column and closed a few
    /// seconds apart, the first filed the newest; the 150th carries <see cref="OldWord"/>. Filed the
    /// way any caller files them with the wall off. Returns the zero-based index of the terminal
    /// column among the columns the board draws.
    /// </summary>
    private static async Task<int> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var keys = new List<string>(Cards);
        for (var n = 0; n < Cards; n++)
        {
            var title = n == 150 ? $"{OldWord} {n:000}" : $"Shipped {n:000}";
            var issue = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", title, null, null, null, null));
            keys.Add(issue.Key);
        }

        var board = await http.GetFromJsonAsync<BoardDto>("/api/board", Web);
        var columns = board!.Statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ToList();
        var terminal = columns.Single(s => s.IsTerminal);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;
        for (var n = 0; n < Cards; n++)
        {
            Assert.True(IssueKey.TryParse(keys[n], out var projectKey, out var number));
            var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
            issue.StatusId = terminal.Id;
            issue.ClosedAt = now.AddSeconds(-10 * (n + 1));
        }

        await db.SaveChangesAsync();
        return columns.FindIndex(c => c.Id == terminal.Id);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
