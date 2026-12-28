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
/// HA-3815's acceptance, rendered: with 80 cards in Backlog the board draws the first 30 and the
/// header says 80; "Show all 80" asks for that column alone (`fullColumns=<id>`) and draws every
/// card; and a card dropped under the loaded ones goes to the true bottom. Run at the desktop and
/// the phone profile; a screenshot of each state is left in the case's artifact directory.
/// </summary>
public class BoardBacklogOnDemandTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const int Cards = 80;
    private const int Loaded = 30;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Backlog_LoadsOnDemand_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunAsync("BoardBacklogOnDemandDesktop", phone: false, profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Backlog_LoadsOnDemand_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardBacklogOnDemandPhone", phone: true, DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync($"filing {Cards} cards into Backlog", () => SeedAsync(baseUrl, harness.Services));

            var boardReads = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            var page = harness.Page!;
            page.Request += (_, request) =>
            {
                if (request.Url.Contains("/api/board?")) lock (boardReads) boardReads.Add(request.Url);
            };
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            var column = page.Locator(E2eHarness.Column).Nth(seeded.Index);
            var cards = column.Locator(".hatch-card");
            var count = column.Locator(".hatch-column-count");
            var showAll = column.Locator(".hatch-column-showall");

            // The phone's Backlog column starts open (only a terminal one folds), so no press to open it.

            // 1. The first 30, and the whole count in the header.
            await deadline.BoundAsync("waiting for the loaded cards", () => Expect(cards, Loaded));
            await deadline.BoundAsync("waiting for the header count", () => Expect(count, Cards.ToString()));
            await deadline.BoundAsync("waiting for the press", () => Expect(showAll, $"Show all {Cards}"));
            var first = boardReads.First();
            Assert.Contains("columnCards=30", first);
            Assert.DoesNotContain("fullColumns", first);
            if (phone)
            {
                var press = await deadline.BoundAsync("measuring the press", () => showAll.BoundingBoxAsync());
                Assert.NotNull(press);
                Assert.True(press!.Height >= 43.5, $"The press is {press.Height}px tall at the phone profile.");
            }

            await harness.ScreenshotAsync(deadline, "1-thirty-loaded");

            // 2. A drop on the foot of the column goes to the true bottom, below the cards not loaded.
            var moving = cards.First;
            var movingKey = (await deadline.BoundAsync("reading the first card", () => moving.Locator(".hatch-card-key").First.InnerTextAsync())).Trim();
            if (!phone)
            {
                // Tall enough that the first card and the press are both on screen: a drag
                // that has to scroll is not what is under test.
                await harness.SetViewportAsync(deadline, 1400, 5000);
                await Task.Delay(500);
                var from = await deadline.BoundAsync("measuring the card", () => moving.BoundingBoxAsync());
                var to = await deadline.BoundAsync("measuring the press", () => showAll.BoundingBoxAsync());
                Assert.NotNull(from);
                Assert.NotNull(to);
                var cx = from!.X + from.Width / 2;
                var cy = from.Y + from.Height / 2;
                await page.Mouse.MoveAsync(cx, cy);
                await page.Mouse.DownAsync();
                await page.Mouse.MoveAsync(cx + 12, cy + 12, new() { Steps = 4 });
                await page.Mouse.MoveAsync(cx + 24, cy + 24, new() { Steps = 4 });
                await page.Mouse.MoveAsync(to!.X + to.Width / 2, to.Y + to.Height / 2, new() { Steps = 12 });
                // dnd-kit names what is under the pointer a frame after it arrives.
                await Task.Delay(400);
                await page.Mouse.MoveAsync(to.X + to.Width / 2 + 1, to.Y + to.Height / 2 + 1);
                await Task.Delay(400);
                await page.Mouse.UpAsync();

                using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
                await deadline.BoundAsync("waiting for the card to reach the bottom", async () =>
                {
                    for (var tries = 0; tries < 40; tries++)
                    {
                        var full = await http.GetFromJsonAsync<BoardDto>("/api/board", Web);
                        var inColumn = full!.Issues.Where(i => i.StatusId == seeded.StatusId).ToList();
                        if (inColumn.Last().Key == movingKey) return;
                        await Task.Delay(250);
                    }

                    Assert.Fail($"{movingKey} did not reach the true bottom of Backlog");
                });
            }

            // 3. The press loads this column alone.
            await deadline.BoundAsync("pressing Show all", () => showAll.ClickAsync());
            await deadline.BoundAsync("waiting for every card", () => Expect(cards, Cards));
            await deadline.BoundAsync("waiting for the header count", () => Expect(count, Cards.ToString()));
            Assert.Equal(0, await deadline.BoundAsync("counting the press", () => showAll.CountAsync()));
            string last;
            lock (boardReads) last = boardReads.Last();
            Assert.Contains($"fullColumns={seeded.StatusId}", last);
            Assert.Contains("columnCards=30", last);
            await harness.ScreenshotAsync(deadline, "2-every-card");
            output.WriteLine($"{name}: 30 of {Cards}, then {Cards}; reads: {string.Join(" | ", boardReads)}");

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

    /// <summary>A project and <see cref="Cards"/> tasks, all moved into Backlog in the order filed.</summary>
    private static async Task<(int Index, int StatusId)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var keys = new List<string>(Cards);
        for (var n = 0; n < Cards; n++)
        {
            var issue = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", $"Queued {n:000}", null, null, null, null));
            keys.Add(issue.Key);
        }

        var board = await http.GetFromJsonAsync<BoardDto>("/api/board", Web);
        var columns = board!.Statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ToList();
        var backlog = columns.Single(s => s.Name == "Backlog");

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        for (var n = 0; n < Cards; n++)
        {
            Assert.True(IssueKey.TryParse(keys[n], out var projectKey, out var number));
            var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
            issue.StatusId = backlog.Id;
        }

        await db.SaveChangesAsync();
        return (columns.FindIndex(c => c.Id == backlog.Id), backlog.Id);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
