using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4124's acceptance, driven: a ticket paused from the board leaves its
/// column at once, is confirmed in the corner, and comes back with one press.
/// The board read, and where the case says so the priority write, are held back
/// by the case, so nothing that waited for them could pass. Run at the desktop
/// viewport and, for the stacked board, at the <c>iPhone 14 Pro</c> descriptor
/// in Chromium, where the card goes to the Parking Lot section.
/// A screenshot of each state is left in the case's artifact directory.
/// </summary>
public class BoardParkUndoTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Count = ".hatch-lot-head .hatch-lot-count";
    private const string PeekPill = ".hatch-peek .hatch-priority-pill-press";
    private const string SectionCount = ".hatch-lot-section > summary .hatch-column-count";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Board
    {
        public required E2eHarness Harness { get; init; }
        public required Deadline Deadline { get; init; }
        public required HttpClient Http { get; init; }
        public required IssueDto Held { get; init; }
        public required IssueDto Anchor { get; init; }
        public required int ProjectId { get; init; }

        /// <summary>Board reads are held at the response, so what is let go is the board as it stood when the read began.</summary>
        public volatile bool HoldReads;
        public int Reads;
        public TaskCompletionSource ReadHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReadGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool HoldPut;
        public TaskCompletionSource PutGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool RefusePut;

        public IPage Page => Harness.Page!;
        public ILocator Card(string key) => Page.Locator($"{E2eHarness.Column} [data-issue-key='{key}']");
        public ILocator Toast(string key) => Page.Locator(".hatch-confirmation", new() { HasText = key });
        public ILocator Said(string key) => Toast(key).Locator(".hatch-confirmation-move > span");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ParkingFromThePeek_IsConfirmed_AndCtrlZTakesItBack_OnTheDesktop() =>
        RunAsync("BoardParkPeek", null, async b =>
        {
            b.HoldReads = true;
            await PeekAndSetAsync(b, b.Held.Key, "Paused");

            // The board read behind the change is still held: the paint alone moved the card.
            await ExpectCount(b, b.Card(b.Held.Key), 0);
            await ExpectText(b, b.Page.Locator(Count), "1 parked");
            await ExpectText(b, b.Said(b.Held.Key), $"{b.Held.Key} parked");
            Assert.False(b.ReadGate.Task.IsCompleted);
            await b.Harness.ScreenshotAsync(b.Deadline, "1-parked-read-held");

            b.ReadGate.SetResult();
            await b.Deadline.BoundAsync("closing the peek", () => b.Page.Keyboard.PressAsync("Escape"));
            await b.Harness.WaitForHiddenAsync(b.Deadline, "[aria-modal='true']");
            await b.Deadline.BoundAsync("undoing by keyboard", () => b.Page.Keyboard.PressAsync("Control+z"));

            await ExpectText(b, b.Said(b.Held.Key), "no longer parked");
            await ExpectCount(b, b.Card(b.Held.Key), 1);
            await ExpectCount(b, b.Page.Locator(".hatch-lot-head"), 0);
            Assert.True(await StandsAboveAsync(b, b.Held.Key, b.Anchor.Key), "the card is back at its rank");
            Assert.Equal("inherit", (await IssueAsync(b, b.Held.Key)).PriorityOwn);
            await b.Harness.ScreenshotAsync(b.Deadline, "2-taken-back");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefreshWhileTheChangeIsOut_DoesNotDrawTheCardBack_OnTheDesktop() =>
        RunAsync("BoardParkPoll", null, async b =>
        {
            // A read that begins before the press, and answers while the write is out.
            b.HoldReads = true;
            await b.Deadline.BoundAsync("starting a read", () => b.Page.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))"));
            await b.Deadline.BoundAsync("waiting for the held read", () => b.ReadHeld.Task);
            b.HoldPut = true;
            await PeekAndSetAsync(b, b.Held.Key, "Paused");
            await ExpectCount(b, b.Card(b.Held.Key), 0);
            await ExpectText(b, b.Page.Locator(Count), "1 parked");

            b.ReadGate.SetResult();
            // Pause: a stale read that did draw the card back would have by now, and nothing appears to wait on.
            await Task.Delay(1500);
            Assert.Equal(0, await b.Card(b.Held.Key).CountAsync());
            await b.Harness.ScreenshotAsync(b.Deadline, "1-stale-read-landed");

            b.PutGate.SetResult();
            await ExpectText(b, b.Said(b.Held.Key), $"{b.Held.Key} parked");
            await ExpectCount(b, b.Card(b.Held.Key), 0);
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedChange_PutsTheCardBack_AndSaysWhy_OnTheDesktop() =>
        RunAsync("BoardParkRefused", null, async b =>
        {
            b.RefusePut = true;
            b.HoldReads = true;
            await PeekAndSetAsync(b, b.Held.Key, "Paused");

            await ExpectText(b, b.Page.Locator(".hatch-peek").GetByText("Refused on purpose"), "Refused on purpose");
            await ExpectCount(b, b.Card(b.Held.Key), 1);
            await ExpectCount(b, b.Page.Locator(".hatch-lot-head"), 0);
            await ExpectCount(b, b.Toast(b.Held.Key), 0);
            Assert.False(b.ReadGate.Task.IsCompleted);
            await b.Harness.ScreenshotAsync(b.Deadline, "1-refused");
            b.ReadGate.SetResult();
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ParkingFromTheConsole_ThenAnotherLevel_AndAnUndoTooLate_OnTheDesktop() =>
        RunAsync("BoardParkConsole", null, async b =>
        {
            await ConsoleSetAsync(b, b.Held.Key, "Paused");
            await ExpectCount(b, b.Card(b.Held.Key), 0);
            await ExpectText(b, b.Page.Locator(Count), "1 parked");
            await ExpectText(b, b.Said(b.Held.Key), $"{b.Held.Key} parked");

            // The strip is under the corner, so it is opened by keyboard.
            await b.Deadline.BoundAsync("opening the lot", () => b.Page.Locator(".hatch-lot-head").PressAsync("Enter"));
            var parked = b.Page.Locator($".hatch-lot-cell [data-issue-key='{b.Held.Key}']");
            await b.Deadline.BoundAsync("waiting for the parked card", () => parked.WaitForAsync());

            // Another level takes it out of the lot at once, the read behind it still held.
            b.HoldReads = true;
            await b.Deadline.BoundAsync("peeking the parked card", () => parked.ClickAsync());
            await SetInPeekAsync(b, "Low");
            await ExpectCount(b, b.Card(b.Held.Key), 1);
            await ExpectCount(b, b.Page.Locator(".hatch-lot-head"), 0);
            Assert.False(b.ReadGate.Task.IsCompleted);
            await b.Harness.ScreenshotAsync(b.Deadline, "1-unparked-read-held");
            b.ReadGate.SetResult();
            await b.Deadline.BoundAsync("closing the peek", () => b.Page.Keyboard.PressAsync("Escape"));
            await b.Harness.WaitForHiddenAsync(b.Deadline, "[aria-modal='true']");

            // The parking's Undo is out of date: it says so and changes nothing.
            await b.Deadline.BoundAsync("pressing Undo", () => b.Toast(b.Held.Key).Locator(".hatch-confirmation-undo").ClickAsync());
            await ExpectText(b, b.Said(b.Held.Key), $"{b.Held.Key} has been set to low since, so nothing changed");
            Assert.Equal("low", (await IssueAsync(b, b.Held.Key)).PriorityOwn);
            await b.Harness.ScreenshotAsync(b.Deadline, "2-too-late");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnEpicParked_IsConfirmed_AndItsTasksFollow_AndADoneTicketIsNot_OnTheDesktop() =>
        RunAsync("BoardParkEpic", null, async b =>
        {
            var epic = await FileAsync(b.Http, b.ProjectId, "epic", "An epic set aside");
            var child = await FileAsync(b.Http, b.ProjectId, "task", "Filed under the epic", epic.Key);
            var finished = await FileAsync(b.Http, b.ProjectId, "task", "Already finished");
            var done = (await BoardAsync(b.Http)).Statuses.Single(s => s.Name == "Done").Id;
            await PostAsync<IssueMoveRequest, IssueDto>(b.Http, $"/api/issues/{finished.Key}/move", new(done, null, null));
            await b.Harness.GoToAsync(b.Deadline, "/");
            await b.Deadline.BoundAsync("waiting for the new cards", () => b.Card(finished.Key).WaitForAsync());

            await PeekAndSetAsync(b, finished.Key, "Paused");
            await b.Deadline.BoundAsync("waiting for the pill", () =>
                b.Page.Locator(PeekPill).Filter(new() { HasText = "Paused" }).WaitForAsync());
            Assert.Equal(0, await b.Toast(finished.Key).CountAsync());
            await ExpectCount(b, b.Card(finished.Key), 1);
            await b.Deadline.BoundAsync("closing the peek", () => b.Page.Keyboard.PressAsync("Escape"));
            await b.Harness.WaitForHiddenAsync(b.Deadline, "[aria-modal='true']");

            await ConsoleSetAsync(b, epic.Key, "Paused");
            await ExpectText(b, b.Said(epic.Key), $"{epic.Key} parked");
            await ExpectCount(b, b.Card(epic.Key), 0);
            await ExpectCount(b, b.Card(child.Key), 0);
            await ExpectText(b, b.Page.Locator(Count), "2 parked");
            await b.Harness.ScreenshotAsync(b.Deadline, "1-epic-parked");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ParkingIsConfirmed_AndTakenBack_OnThePhone() =>
        RunAsync("BoardParkPhone", DeviceProfile.IPhone14ProChromium, async b =>
        {
            await ConsoleSetAsync(b, b.Held.Key, "Paused");

            await ExpectText(b, b.Said(b.Held.Key), $"{b.Held.Key} parked");
            await ExpectCount(b, b.Card(b.Held.Key), 0);
            await ExpectText(b, b.Page.Locator(SectionCount), "1 parked");
            await b.Harness.ScreenshotAsync(b.Deadline, "1-parked");

            await b.Deadline.BoundAsync("pressing Undo", () => b.Toast(b.Held.Key).Locator(".hatch-confirmation-undo").ClickAsync());
            await ExpectText(b, b.Said(b.Held.Key), "no longer parked");
            await ExpectCount(b, b.Card(b.Held.Key), 1);
            await ExpectCount(b, b.Page.Locator(".hatch-lot-section"), 0);
            Assert.Equal("inherit", (await IssueAsync(b, b.Held.Key)).PriorityOwn);
            await b.Harness.ScreenshotAsync(b.Deadline, "2-taken-back");
        });

    private async Task RunAsync(string name, DeviceProfile? profile, Func<Board, Task> act)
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
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
            var board = new Board
            {
                Harness = harness,
                Deadline = deadline,
                Http = http,
                ProjectId = project.Id,
                Held = await FileAsync(http, project.Id, "task", "Held card"),
                Anchor = await FileAsync(http, project.Id, "task", "Anchor card"),
            };

            await harness.OpenAsync(deadline, baseUrl, "/", context => RouteAsync(context, board), reducedMotion: true);
            if (profile is null) await harness.SetViewportAsync(deadline, 1440, 900);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            await deadline.BoundAsync("waiting for the cards", () => board.Card(board.Anchor.Key).WaitForAsync());

            await act(board);

            output.WriteLine($"board reads held: {board.Reads}");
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

    private static async Task RouteAsync(IBrowserContext context, Board board)
    {
        await context.RouteAsync(url => new Uri(url).AbsolutePath == "/api/board", async route =>
        {
            if (!board.HoldReads || route.Request.Method != "GET")
            {
                await route.ContinueAsync();
                return;
            }
            Interlocked.Increment(ref board.Reads);
            var response = await route.FetchAsync();
            board.ReadHeld.TrySetResult();
            await board.ReadGate.Task;
            await route.FulfillAsync(new() { Response = response });
        });

        await context.RouteAsync(url => new Uri(url).AbsolutePath.EndsWith("/priority", StringComparison.Ordinal), async route =>
        {
            if (board.RefusePut)
            {
                await route.FulfillAsync(new() { Status = 409, ContentType = "application/json", Body = "\"Refused on purpose\"" });
                return;
            }
            if (board.HoldPut) await board.PutGate.Task;
            await route.ContinueAsync();
        });
    }

    private static async Task PeekAndSetAsync(Board b, string key, string level)
    {
        await b.Deadline.BoundAsync("peeking the card", () => b.Card(key).ClickAsync());
        await SetInPeekAsync(b, level);
    }

    private static async Task SetInPeekAsync(Board b, string level)
    {
        await b.Deadline.BoundAsync("opening the priority", () => b.Page.Locator(PeekPill).ClickAsync());
        await b.Deadline.BoundAsync($"setting {level}", () =>
            b.Page.Locator(".hatch-peek .hatch-priority-step", new() { HasTextString = level }).ClickAsync());
    }

    private static async Task ConsoleSetAsync(Board b, string key, string level)
    {
        await b.Deadline.BoundAsync("focusing the card", () => b.Card(key).FocusAsync());
        await b.Deadline.BoundAsync("opening the console", () => b.Page.Keyboard.PressAsync("/"));
        await b.Harness.WaitForVisibleAsync(b.Deadline, Prompt);
        await b.Harness.FillAsync(b.Deadline, Prompt, $">{level.ToLowerInvariant()}");
        await b.Deadline.BoundAsync("waiting for the row", () =>
            b.Page.Locator($".hatch-omni-title:text-is('Priority → {level}')").WaitForAsync());
        await b.Deadline.BoundAsync("taking the row", () => b.Page.Keyboard.PressAsync("Enter"));
        await b.Harness.WaitForHiddenAsync(b.Deadline, ".hatch-omni");
    }

    private static Task ExpectCount(Board b, ILocator locator, int count) =>
        b.Deadline.BoundAsync($"waiting for {count}", () =>
            Assertions.Expect(locator).ToHaveCountAsync(count, new() { Timeout = 20_000 }));

    private static Task ExpectText(Board b, ILocator locator, string text) =>
        b.Deadline.BoundAsync($"waiting for '{text}'", () =>
            Assertions.Expect(locator).ToHaveTextAsync(text, new() { Timeout = 20_000 }));

    private static async Task<bool> StandsAboveAsync(Board b, string above, string below)
    {
        var first = await b.Card(above).BoundingBoxAsync();
        var second = await b.Card(below).BoundingBoxAsync();
        return first!.Y < second!.Y;
    }

    private static async Task<IssueDto> IssueAsync(Board b, string key) =>
        (await b.Http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web))!;

    private static Task<IssueDto> FileAsync(HttpClient http, int projectId, string type, string title, string? parent = null) =>
        PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(projectId, type, title, null, parent, null, null));

    private static async Task<BoardDto> BoardAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<BoardDto>("/api/board", Web))!;

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
