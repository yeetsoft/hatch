using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The New issue dialog's third press, <b>File and open in new tab</b>, driven on the real app in
/// Chromium. On a scoped board it files the issue, closes the dialog, raises the chicklet and opens
/// the new issue's page in a second tab at the same address <b>File and open</b> goes to, scope
/// kept, with no <c>window.opener</c>; the tab it was pressed in stays on the board, reloaded, with
/// the card drawn. A refused filing leaves no tab behind: the one the press opened closes itself,
/// and the dialog stays open on the server's sentence.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class NewIssueFileAndOpenInNewTabTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Panel = ".hatch-modal__panel";
    private const string Title = ".hatch-modal__panel .hatch-field:has(> .hatch-field__control > .hatch-field__label:text-is(\"Title\")) input";
    private const string FileInNewTab = ".hatch-modal__panel .hatch-newissue-actions button:text-is(\"File and open in new tab\")";
    private const string Refusal = "That project is closed to new issues.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Press_FilesAndOpensASecondTab_LeavingThisOneAlone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueFileAndOpenInNewTab");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var project = await SeedAsync(baseUrl);

            await harness.OpenAsync(deadline, baseUrl, $"/?scope={project.Key}");
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            var before = new Uri(page.Url);

            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, Panel);
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Filed into a second tab"));
            output.WriteLine("dialog: " + await harness.ScreenshotAsync(deadline, "dialog"));

            var tab = await deadline.BoundAsync("pressing File and open in new tab", () =>
                page.Context.RunAndWaitForPageAsync(() => page.Locator(FileInNewTab).ClickAsync()));
            await deadline.BoundAsync("waiting for the issue's page in the new tab", () => tab.WaitForURLAsync("**/issues/*"));

            var opened = new Uri(tab.Url);
            output.WriteLine($"tab: {opened.PathAndQuery}");
            Assert.Equal($"/issues/{project.Key}-1", opened.AbsolutePath);
            Assert.Equal($"?scope={project.Key}", opened.Query);
            Assert.True(await tab.EvaluateAsync<bool>("() => window.opener === null"), "the new tab can reach back to the tab that opened it");

            // This tab is as File it leaves it: dialog gone, chicklet up, the board reloaded with the card drawn, no navigation.
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the chicklet",
                () => page.Locator(".hatch-confirmation", new() { HasTextString = $"{project.Key}-1" }).First.WaitForAsync());
            await deadline.BoundAsync(
                "waiting for the new card",
                () => page.Locator(E2eHarness.Column, new() { HasTextString = "Filed into a second tab" }).First.WaitForAsync());
            Assert.Equal(before.PathAndQuery, new Uri(page.Url).PathAndQuery);
            Assert.Equal(2, page.Context.Pages.Count);
            output.WriteLine("board: " + await harness.ScreenshotAsync(deadline, "board"));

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

    /// <summary>The other mount: off the board the console's own dialog files, and the same press opens the same tab.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OffTheBoard_PressOpensASecondTab_AndThisOneStaysOnSearch()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueFileAndOpenInNewTabSearch");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var project = await SeedAsync(baseUrl);

            await harness.OpenAsync(deadline, baseUrl, $"/search?scope={project.Key}");
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;
            var before = new Uri(page.Url);

            await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, ".hatch-omni-input");
            await deadline.BoundAsync("typing >new", () => page.Locator(".hatch-omni-input").FillAsync(">new"));
            await deadline.BoundAsync("running New issue", () => page.Keyboard.PressAsync("Enter"));
            await harness.WaitForVisibleAsync(deadline, Panel);
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Filed from Search into a second tab"));

            var tab = await deadline.BoundAsync("pressing File and open in new tab", () =>
                page.Context.RunAndWaitForPageAsync(() => page.Locator(FileInNewTab).ClickAsync()));
            await deadline.BoundAsync("waiting for the issue's page in the new tab", () => tab.WaitForURLAsync("**/issues/*"));

            var opened = new Uri(tab.Url);
            output.WriteLine($"tab: {opened.PathAndQuery}");
            Assert.Equal($"/issues/{project.Key}-1", opened.AbsolutePath);
            Assert.Equal($"?scope={project.Key}", opened.Query);
            Assert.True(await tab.EvaluateAsync<bool>("() => window.opener === null"), "the new tab can reach back to the tab that opened it");

            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the chicklet",
                () => page.Locator(".hatch-confirmation", new() { HasTextString = $"{project.Key}-1" }).First.WaitForAsync());
            Assert.Equal(before.PathAndQuery, new Uri(page.Url).PathAndQuery);
            output.WriteLine("search: " + await harness.ScreenshotAsync(deadline, "search"));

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ARefusedFiling_LeavesNoTabBehind_AndTheDialogShowsTheSentence()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueFileAndOpenInNewTabRefused");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var project = await SeedAsync(baseUrl);

            await harness.OpenAsync(deadline, baseUrl, $"/?scope={project.Key}", context => context.RouteAsync(
                url => new Uri(url).AbsolutePath == "/api/issues",
                route => route.Request.Method == "POST"
                    ? route.FulfillAsync(new()
                    {
                        Status = 422,
                        ContentType = "application/json",
                        Body = JsonSerializer.Serialize(Refusal),
                    })
                    : route.FallbackAsync()));
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;
            var pagesBefore = page.Context.Pages.Count;

            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, Panel);
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Refused into a second tab"));

            var tab = await deadline.BoundAsync("pressing File and open in new tab", () =>
                page.Context.RunAndWaitForPageAsync(() => page.Locator(FileInNewTab).ClickAsync()));

            // The tab the press opened closes itself once the filing is refused.
            var closed = new TaskCompletionSource();
            tab.Close += (_, _) => closed.TrySetResult();
            if (tab.IsClosed) closed.TrySetResult();
            await deadline.BoundAsync("waiting for the new tab to close", () => closed.Task);
            Assert.Equal(pagesBefore, page.Context.Pages.Count);

            // The dialog stays open on the server's sentence, and nothing was filed.
            await deadline.BoundAsync(
                "waiting for the refusal",
                () => page.Locator($"{Panel} .text-danger", new() { HasTextString = Refusal }).WaitForAsync());
            Assert.True(await harness.IsVisibleAsync(deadline, Panel));
            Assert.Equal(0, await page.Locator(".hatch-confirmation").CountAsync());
            output.WriteLine("refused: " + await harness.ScreenshotAsync(deadline, "refused"));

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnAPhoneWidth_TheThreePressesStackInsideTheDialog()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueFileAndOpenInNewTabPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var project = await SeedAsync(baseUrl);

            await harness.OpenAsync(deadline, baseUrl, $"/?scope={project.Key}");
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.SetViewportAsync(deadline, 390, 844);
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, FileInNewTab);

            var m = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the footer", """
                () => {
                  const box = (el) => { const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; };
                  const buttons = [...document.querySelectorAll('.hatch-modal__panel .hatch-newissue-actions__buttons button')];
                  return {
                    names: buttons.map((b) => b.textContent),
                    boxes: buttons.map(box),
                    panel: box(document.querySelector('.hatch-modal__panel')),
                    scrollWidth: document.documentElement.scrollWidth,
                    innerWidth: window.innerWidth,
                  };
                }
                """);
            output.WriteLine(m.ToString());
            output.WriteLine("phone: " + await harness.ScreenshotAsync(deadline, "phone"));

            Assert.Equal(["Cancel", "File it", "File and open", "File and open in new tab"], m.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToList());
            var boxes = m.GetProperty("boxes").EnumerateArray().ToList();
            var panel = m.GetProperty("panel");
            // The stack reads File it, File and open, File and open in new tab, then Cancel last: the footer's own order on a phone.
            for (var i = 2; i < boxes.Count; i++)
                Assert.True(boxes[i].GetProperty("top").GetDouble() >= boxes[i - 1].GetProperty("bottom").GetDouble() - 1, $"press {i} is not below press {i - 1}: {m}");
            Assert.True(boxes[0].GetProperty("top").GetDouble() >= boxes[3].GetProperty("bottom").GetDouble() - 1, $"Cancel is not below the presses: {m}");
            foreach (var box in boxes)
            {
                Assert.True(box.GetProperty("left").GetDouble() >= panel.GetProperty("left").GetDouble() - 1, $"a press leaves the dialog on the left: {m}");
                Assert.True(box.GetProperty("right").GetDouble() <= panel.GetProperty("right").GetDouble() + 1, $"a press leaves the dialog on the right: {m}");
            }
            Assert.True(m.GetProperty("scrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + 1, $"the page scrolls sideways: {m}");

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

    /// <summary>
    /// Two projects, made through the API: a scope only narrows where there is more than one project to
    /// narrow, so the tab is scoped to the first and the second is what it leaves out. The first comes back.
    /// </summary>
    private static async Task<ProjectDto> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync(http, new("FOT", "File In Tab"));
        await PostAsync(http, new("OTH", "Somewhere Else"));
        return project;
    }

    private static async Task<ProjectDto> PostAsync(HttpClient http, ProjectCreateRequest body)
    {
        using var response = await http.PostAsJsonAsync("/api/projects", body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<ProjectDto>(text, Web)!;
    }
}
