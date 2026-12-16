using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3210: <c>?</c> opens the console on its help list, as if <c>/</c> had been
/// pressed and <c>?</c> typed. Driven on the board and on an issue page: the
/// prompt holds <c>?</c>, the list names the prefixes and then the keys, and
/// Backspace empties the prompt and lists issues. It opens nothing where
/// <c>/</c> opens nothing: in the board's search box (where it types <c>?</c>),
/// in the description editor, and under the New issue dialog. With Ctrl held it
/// opens nothing either.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class ConsoleHelpShortcutTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string HelpRows = ".hatch-omni-row--help";
    private const string SearchBox = "input[aria-label=\"Search the board\"]";
    private const string NewIssueTitle = ".hatch-modal__panel input:focus";
    private const string EditorHost = ".hatch-md-editor";
    private const string EditorText = ".hatch-md-editor .view-lines";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task QuestionMark_OpensTheConsoleOnHelp_WhereSlashWould()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ConsoleHelpShortcut");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("HLPK", "Help Keys"));
            var task = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", "A task to open the help beside", null, null, null, null));

            // The board: ? opens help, with the prefixes and then the keys.
            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForVisibleAsync(deadline, $"[data-issue-key='{task.Key}']");
            var page = harness.Page!;
            await Press(harness, deadline, "?");
            await harness.WaitForVisibleAsync(deadline, Prompt);
            Assert.Equal("?", await InputValue(harness, deadline));
            var prefixes = await Texts(harness, deadline, $"{HelpRows} .hatch-omni-prefix");
            Assert.Equal(["/", ">", "?", "/", "?"], prefixes.Take(5).ToArray());
            // The print chord is Ctrl+P on Linux and Windows and ?P on a Mac, so only its pairing is asserted.
            Assert.Equal(7, prefixes.Count);
            Assert.Equal(prefixes[5], prefixes[6]);
            Assert.Contains(prefixes[5], new[] { "Ctrl+P", "⌘P" });
            Assert.Equal(
                ["opens the console", "opens this list", "also opens the console", "again, or >print, prints the page"],
                (await Texts(harness, deadline, $"{HelpRows} .hatch-omni-title")).Skip(3).ToArray());
            output.WriteLine("board help: " + await harness.ScreenshotAsync(deadline, "1-board-help"));

            // Backspace empties the prompt: the console lists issues, not help.
            await Press(harness, deadline, "Backspace");
            Assert.Equal("", await InputValue(harness, deadline));
            Assert.Equal(0, await Count(harness, deadline, HelpRows));
            Assert.Equal("go", (await deadline.BoundAsync("reading the verb", () => harness.Page!.Locator(".hatch-omni-verb").InnerTextAsync())).Trim().ToLowerInvariant());
            await Press(harness, deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, ".hatch-omni");

            // Ctrl+? opens nothing.
            await Press(harness, deadline, "Control+?");
            Assert.False(await harness.IsVisibleAsync(deadline, Prompt), "Ctrl+? opened the console.");

            // In the board's search box a ? is a ?.
            await harness.ClickAsync(deadline, SearchBox);
            await Press(harness, deadline, "?");
            Assert.Equal("?", await deadline.BoundAsync("reading the search box", () => page.Locator(SearchBox).InputValueAsync()));
            Assert.False(await harness.IsVisibleAsync(deadline, Prompt), "The console opened over the search box.");
            await page.Locator(SearchBox).FillAsync("");
            await deadline.BoundAsync("leaving the box", () => page.Locator(SearchBox).BlurAsync());

            // Under the New issue dialog nothing opens, and the ? is typed.
            await Press(harness, deadline, "c");
            await harness.WaitForVisibleAsync(deadline, NewIssueTitle);
            await Press(harness, deadline, "?");
            Assert.Equal("?", await deadline.BoundAsync("reading the title", () => page.Locator(NewIssueTitle).First.InputValueAsync()));
            Assert.False(await harness.IsVisibleAsync(deadline, Prompt), "The console opened over the New issue dialog.");
            await Press(harness, deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, ".hatch-modal__panel");

            // An issue page: ? opens help there too, and in the description editor it types a ?.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{task.Key}");
            await harness.WaitForTopBarAsync(deadline);
            await Press(harness, deadline, "?");
            await harness.WaitForVisibleAsync(deadline, Prompt);
            Assert.Equal("?", await InputValue(harness, deadline));
            Assert.Equal(2, await Count(harness, deadline, $"{HelpRows}:has(.hatch-omni-prefix:text-is(\"?\"))"));
            output.WriteLine("page help: " + await harness.ScreenshotAsync(deadline, "2-page-help"));
            await Press(harness, deadline, "Backspace");
            Assert.Equal("", await InputValue(harness, deadline));
            await Press(harness, deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, ".hatch-omni");

            await harness.ClickAsync(deadline, $"{E2eHarness.DescriptionSection} .hatch-section-actions button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, $"{E2eHarness.DescriptionSection} {EditorHost}");
            await harness.ClickAsync(deadline, $"{E2eHarness.DescriptionSection} {EditorText}");
            await Press(harness, deadline, "?");
            await harness.WaitForVisibleAsync(deadline, $"{E2eHarness.DescriptionSection} .hatch-section-actions button:text-is(\"Save\")");
            // Save appears on the content-change event; Monaco paints the line a frame later.
            await harness.WaitForFunctionAsync(deadline, "waiting for the ? to be painted", """
                (sel) => (document.querySelector(sel)?.innerText ?? '').includes('?')
                """, $"{E2eHarness.DescriptionSection} {EditorText}");

            var text = await deadline.BoundAsync("reading the editor", () => harness.Page!.Locator($"{E2eHarness.DescriptionSection} {EditorText}").InnerTextAsync());
            Assert.Contains("?", text);
            Assert.False(await harness.IsVisibleAsync(deadline, Prompt), "The console opened over the editor.");
            output.WriteLine("editor: " + await harness.ScreenshotAsync(deadline, "3-editor"));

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

    private static Task Press(E2eHarness harness, Deadline deadline, string key) =>
        deadline.BoundAsync($"pressing {key}", () => harness.Page!.Keyboard.PressAsync(key));

    private static Task<string> InputValue(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reading the prompt", () => harness.Page!.Locator(Prompt).InputValueAsync());

    private static Task<int> Count(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    private static async Task<IReadOnlyList<string>> Texts(E2eHarness harness, Deadline deadline, string selector) =>
        await deadline.BoundAsync($"reading {selector}", () => harness.Page!.Locator(selector).AllInnerTextsAsync());

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
