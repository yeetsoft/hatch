using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3794's acceptance, driven: a card dropped in another column is confirmed
/// as soon as the server accepts the move, not after the board has been read
/// again. The board read is held back by the case, so a confirmation that
/// waited for it would never show. Run at the desktop viewport and at the
/// <c>iPhone 14 Pro</c> descriptor in Chromium, where the board is stacked.
///
/// <para>Three cases at each profile: the confirmation shows while a board read
/// is held; a read that answers while the move is out does not put the card
/// back, and no further read starts; a move the server refuses for a full
/// section puts the card back at once and asks. The drag is the mouse's, and
/// the drop is on a card standing in the target column, since the stacked view
/// has no column drop zones. A screenshot of each state is left in the case's
/// artifact directory.</para>
/// </summary>
public class BoardMoveConfirmsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private enum Scenario { ConfirmsWhileReadHeld, PollWhileMoveOut, Refused }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheConfirmation_ShowsWhileTheBoardReadIsHeld_OnTheDesktop() =>
        RunAsync("BoardMoveConfirmsDesktop", null, Scenario.ConfirmsWhileReadHeld);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheConfirmation_ShowsWhileTheBoardReadIsHeld_OnThePhone() =>
        RunAsync("BoardMoveConfirmsPhone", DeviceProfile.IPhone14ProChromium, Scenario.ConfirmsWhileReadHeld);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APollWhileAMoveIsOut_DoesNotPutTheCardBack_OnTheDesktop() =>
        RunAsync("BoardMovePollDesktop", null, Scenario.PollWhileMoveOut);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APollWhileAMoveIsOut_DoesNotPutTheCardBack_OnThePhone() =>
        RunAsync("BoardMovePollPhone", DeviceProfile.IPhone14ProChromium, Scenario.PollWhileMoveOut);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedMove_PutsTheCardBackAtOnce_AndAsks_OnTheDesktop() =>
        RunAsync("BoardMoveRefusedDesktop", null, Scenario.Refused);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedMove_PutsTheCardBackAtOnce_AndAsks_OnThePhone() =>
        RunAsync("BoardMoveRefusedPhone", DeviceProfile.IPhone14ProChromium, Scenario.Refused);

    private async Task RunAsync(string name, DeviceProfile? profile, Scenario scenario)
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
            var held = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "Held card", null, null, null, null));
            var anchor = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "Anchor card", null, null, null, null));

            // A column a drop may land in: not one an approver guards, and not one that merges a pull request.
            var seeded = await BoardAsync(http);
            var from = seeded.Issues.Single(i => i.Key == held.Key).StatusId;
            var target = seeded.Statuses.OrderBy(s => s.SortOrder)
                .First(s => s.Id != from && !s.IsDeferred && !s.IsTerminal && !s.IsProtected && !s.MergesPullRequest);
            await PostAsync<IssueMoveRequest, IssueDto>(http, $"/api/issues/{anchor.Key}/move", new(target.Id, null, null));

            // Board reads are held at the response, not the request: what is let go is the board as it stood
            // when the read began, which is what a read that began before a move would have brought back.
            var holdReads = false;
            var reads = 0;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var moveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var holdMove = scenario == Scenario.PollWhileMoveOut;
            var refuse = scenario == Scenario.Refused;

            await harness.OpenAsync(deadline, baseUrl, "/", async context =>
            {
                await context.RouteAsync(url => new Uri(url).AbsolutePath == "/api/board", async route =>
                {
                    if (!Volatile.Read(ref holdReads) || route.Request.Method != "GET")
                    {
                        await route.ContinueAsync();
                        return;
                    }
                    Interlocked.Increment(ref reads);
                    var response = await route.FetchAsync();
                    await gate.Task;
                    await route.FulfillAsync(new() { Response = response });
                });

                await context.RouteAsync(url => new Uri(url).AbsolutePath.EndsWith("/move", StringComparison.Ordinal), async route =>
                {
                    if (route.Request.Method != "POST") { await route.ContinueAsync(); return; }
                    if (refuse)
                    {
                        await route.FulfillAsync(new()
                        {
                            Status = 409,
                            ContentType = "application/json",
                            Body = "{\"error\":\"the section is full\",\"load\":3,\"limit\":3}",
                        });
                        return;
                    }
                    if (holdMove) await moveGate.Task;
                    await route.ContinueAsync();
                });
            });
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            await WaitForStripAsync(deadline, page, profile);

            var card = page.Locator(".hatch-card", new() { HasText = "Held card" }).First;
            var anchorCard = page.Locator(".hatch-card", new() { HasText = "Anchor card" }).First;
            await deadline.BoundAsync("waiting for the anchor card", () => anchorCard.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            Assert.False(await StandsWithAsync(card, anchorCard), "the cards start in one column");
            await harness.ScreenshotAsync(deadline, "1-before");

            if (scenario == Scenario.PollWhileMoveOut)
            {
                // A read that begins before the drag, and answers while the move is out.
                Volatile.Write(ref holdReads, true);
                await deadline.BoundAsync("starting a read", () => page.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))"));
                await WaitForReadsAsync(deadline, () => Volatile.Read(ref reads), 1);
            }
            else
            {
                Volatile.Write(ref holdReads, true);
            }

            var readsBefore = Volatile.Read(ref reads);
            await DragOntoAsync(harness, deadline, page, "Held card", anchorCard);
            var toast = page.Locator(".hatch-confirmation", new() { HasText = held.Key });

            switch (scenario)
            {
                case Scenario.ConfirmsWhileReadHeld:
                    // Within the move's own time: the board read behind it is still held.
                    await deadline.BoundAsync("waiting for the confirmation", () => toast.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 3000 }));
                    Assert.False(gate.Task.IsCompleted);
                    await harness.ScreenshotAsync(deadline, "2-confirmed-read-held");
                    Assert.True(await StandsWithAsync(card, anchorCard), "the card is in the new column");

                    gate.SetResult();
                    await Settle();
                    Assert.True(await StandsWithAsync(card, anchorCard), "the card is still in the new column once the read lands");
                    await harness.ScreenshotAsync(deadline, "3-read-landed");
                    break;

                case Scenario.PollWhileMoveOut:
                    // The move is out: the card is drawn in its new place, and the old read answers.
                    await Settle();
                    Assert.True(await StandsWithAsync(card, anchorCard), "the card is drawn in the new column while the move is out");
                    await harness.ScreenshotAsync(deadline, "2-move-out");
                    gate.SetResult();
                    await Settle();
                    Assert.True(await StandsWithAsync(card, anchorCard), "a read that answers while the move is out does not put the card back");
                    await harness.ScreenshotAsync(deadline, "3-stale-read-landed");

                    // And no further read starts while the move is out.
                    var settled = Volatile.Read(ref reads);
                    await deadline.BoundAsync("starting a poll", () => page.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))"));
                    await Settle();
                    Assert.Equal(settled, Volatile.Read(ref reads));
                    Assert.True(readsBefore >= 1);

                    moveGate.SetResult();
                    await deadline.BoundAsync("waiting for the confirmation", () => toast.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
                    await harness.ScreenshotAsync(deadline, "4-confirmed");
                    Assert.Equal(target.Id, (await BoardAsync(http)).Issues.Single(i => i.Key == held.Key).StatusId);
                    break;

                case Scenario.Refused:
                    // The card is back while the board read behind the refusal is still held.
                    var dialog = page.Locator("[aria-modal=\"true\"]");
                    await deadline.BoundAsync("waiting for the dialog", () => dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
                    Assert.Contains("The section is full.", await dialog.InnerTextAsync());
                    Assert.False(gate.Task.IsCompleted);
                    Assert.False(await StandsWithAsync(card, anchorCard), "the refused card is back in its first column");
                    Assert.Equal(0, await toast.CountAsync());
                    await harness.ScreenshotAsync(deadline, "2-refused-read-held");
                    gate.SetResult();
                    Assert.Equal(from, (await BoardAsync(http)).Issues.Single(i => i.Key == held.Key).StatusId);
                    break;
            }

            output.WriteLine($"board reads held: {Volatile.Read(ref reads)}");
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

    /// <summary>Whether the two cards share one list: the same column, drawn stacked or side by side.</summary>
    private static async Task<bool> StandsWithAsync(ILocator card, ILocator other) =>
        await card.EvaluateAsync<bool>("(el, otherEl) => el.parentElement !== null && el.parentElement.contains(otherEl)", await other.ElementHandleAsync());

    private static async Task WaitForReadsAsync(Deadline deadline, Func<int> reads, int count) =>
        await deadline.BoundAsync($"waiting for {count} held read(s)", async () =>
        {
            while (reads() < count) await Task.Delay(50);
        });

    /// <summary>Presses on the card, carries it over the anchor card in the target column and lets go.</summary>
    private static async Task DragOntoAsync(E2eHarness harness, Deadline deadline, IPage page, string title, ILocator anchor)
    {
        await harness.EvaluateAsync<bool>(deadline, "scrolling to the top", "() => { window.scrollTo(0, 0); return true; }");
        var card = page.Locator(".hatch-card", new() { HasText = title }).First;
        await deadline.BoundAsync("finding the card", () => card.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
        var box = await WaitToHoldStillAsync(deadline, card, "the card");
        await page.Mouse.MoveAsync(box.X + box.Width / 2, box.Y + box.Height / 2);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(box.X + box.Width / 2 + 12, box.Y + box.Height / 2 + 12, new() { Steps = 4 });
        await page.Mouse.MoveAsync(box.X + box.Width / 2 + 24, box.Y + box.Height / 2 + 24, new() { Steps = 4 });

        var over = await WaitToHoldStillAsync(deadline, anchor, "the anchor card");
        await page.Mouse.MoveAsync(over.X + over.Width / 2, over.Y + over.Height / 2, new() { Steps = 12 });
        // dnd-kit names what is under the pointer a frame after it arrives.
        await Task.Delay(400);
        await page.Mouse.MoveAsync(over.X + over.Width / 2 + 1, over.Y + over.Height / 2 + 1);
        await Task.Delay(400);
        await page.Mouse.UpAsync();
    }

    private static async Task<LocatorBoundingBoxResult> WaitToHoldStillAsync(Deadline deadline, ILocator target, string phase)
    {
        var box = (await target.BoundingBoxAsync())!;
        await deadline.BoundAsync($"waiting for {phase} to hold still", async () =>
        {
            while (true)
            {
                await Task.Delay(100);
                var again = (await target.BoundingBoxAsync())!;
                var still = again.X == box.X && again.Y == box.Y && again.Width == box.Width && again.Height == box.Height;
                box = again;
                if (still) return;
            }
        });
        return box;
    }

    /// <summary>The desktop board draws its health strip a moment after the first paint, which moves every card down.</summary>
    private static async Task WaitForStripAsync(Deadline deadline, IPage page, DeviceProfile? profile)
    {
        if (profile is not null) return;
        await deadline.BoundAsync("waiting for the health strip", () => page.Locator(".hatch-health-strip").WaitForAsync(new() { State = WaitForSelectorState.Visible }));
    }

    private static Task Settle() => Task.Delay(1500);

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
