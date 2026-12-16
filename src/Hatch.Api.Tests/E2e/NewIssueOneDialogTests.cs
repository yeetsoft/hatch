using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// There is one New issue dialog, mounted above the pages, so what was typed in it and closed on
/// one page is still there on another, in either direction, and a type filed on one page is the
/// type the next filing starts on. Every move between pages here is the app's own, never a
/// reload, which would throw the dialog away. Desktop Chromium only.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class NewIssueOneDialogTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Panel = ".hatch-modal__panel";
    private const string Title = ".hatch-modal__panel .hatch-field:has(> .hatch-field__control > .hatch-field__label:text-is(\"Title\")) input";
    private const string Prompt = ".hatch-omni-input";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ADraft_IsKeptFromTheBoardToAnotherPage_AndBack()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueOneDialog");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await SeedProjectAsync(harness.Services);

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            // Typed on the board, closed with Escape.
            await deadline.BoundAsync("pressing c on the board", () => page.Keyboard.PressAsync("c"));
            await harness.WaitForVisibleAsync(deadline, Panel);
            await deadline.BoundAsync("typing a draft", () => page.Locator(Title).FillAsync("A draft from the board"));
            await deadline.BoundAsync("closing the dialog", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, Panel);

            // To the plan page by the console, so the app is not reloaded, and the dialog opens on it with the draft.
            await GoAsync(harness, deadline, ">go plan", "**/plan**");
            await harness.WaitForVisibleAsync(deadline, ".hatch-page");
            await deadline.BoundAsync("pressing c on the plan page", () => page.Keyboard.PressAsync("c"));
            await harness.WaitForVisibleAsync(deadline, Panel);
            Assert.Equal("A draft from the board", await page.Locator(Title).InputValueAsync());
            output.WriteLine("plan page: " + await harness.ScreenshotAsync(deadline, "1-plan-draft"));

            // Retyped on the plan page, closed, and back on the board it is there.
            await deadline.BoundAsync("typing a second draft", () => page.Locator(Title).FillAsync("A draft from the plan page"));
            await deadline.BoundAsync("closing the dialog", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, Panel);
            await GoAsync(harness, deadline, ">go board", "**/board**");
            await harness.WaitForFirstColumnAsync(deadline);
            await deadline.BoundAsync("pressing c on the board", () => page.Keyboard.PressAsync("c"));
            await harness.WaitForVisibleAsync(deadline, Panel);
            Assert.Equal("A draft from the plan page", await page.Locator(Title).InputValueAsync());
            output.WriteLine("board: " + await harness.ScreenshotAsync(deadline, "2-board-draft"));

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

    private static async Task GoAsync(E2eHarness harness, Deadline deadline, string command, string urlGlob)
    {
        var page = harness.Page!;
        await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
        await harness.WaitForVisibleAsync(deadline, Prompt);
        await deadline.BoundAsync($"typing {command}", () => page.Locator(Prompt).FillAsync(command));
        await deadline.BoundAsync("running the command", () => page.Keyboard.PressAsync("Enter"));
        await deadline.BoundAsync("waiting for the page", () => page.WaitForURLAsync(urlGlob));
    }

    private static async Task SeedProjectAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        db.AddRange(
            new EfHatchProject { Key = "ORD", Name = "Order", CreatedAt = DateTimeOffset.UtcNow },
            new EfHatchStatus { Name = "todo", SortOrder = 10 });
        await db.SaveChangesAsync();
    }
}
