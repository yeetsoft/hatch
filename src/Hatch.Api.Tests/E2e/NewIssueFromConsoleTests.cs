using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2335's <c>&gt;new</c>, driven on the real app. Off the board, with the tab
/// scoped to two of three projects: the console mounts the New issue dialog, whose
/// project chooser lists the scope's two and opens on the first, whose parent
/// picker lists the board's issues for the chosen project, which reads the
/// assignee directory when it opens. There <em>File it</em> stays on the page and
/// leaves the chicklet, and <em>File and open</em> opens the new issue's page, with
/// the scope kept (HA-3313). On the board, filtered to a project: the board's own
/// dialog opens on that project, <em>File it</em> (or Ctrl+Enter from the title box)
/// leaves the board where it was with the new card on it, and <em>File and open</em>
/// (or Ctrl+Shift+Enter from the description editor) lands on the issue's page,
/// where Back returns to a board with the card drawn. Desktop in Chromium, and the
/// phone profile in WebKit.
/// </summary>
public class NewIssueFromConsoleTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Panel = ".hatch-modal__panel";
    private const string Tiles = ".hatch-modal__panel .hatch-project-chooser__tile";
    private const string CheckedTile = ".hatch-modal__panel .hatch-project-chooser__tile:has(input:checked)";
    private const string Title = ".hatch-modal__panel .hatch-field:has(> .hatch-field__control > .hatch-field__label:text-is(\"Title\")) input";
    private const string FileIt = ".hatch-modal__panel .hatch-newissue-actions button:has-text(\"File it\")";
    private const string FileAndOpen = ".hatch-modal__panel .hatch-newissue-actions button:text-is(\"File and open\")";
    private const string DescriptionBox = ".hatch-modal__panel .hatch-md-editor textarea";
    private const string DescriptionText = ".hatch-modal__panel .hatch-md-editor .view-lines";
    private const string ParentButton = ".hatch-modal__panel button[role=combobox][aria-label=Parent]";
    private const string ParentOptions = ".hatch-modal__panel [role=listbox][aria-label=Parent] [role=option]";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Desktop_FilesFromTheConsole() => RunAsync("desktop", null, null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Phone_FilesFromTheConsole()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("phone", DeviceProfile.IPhone14Pro, null);
    }

    /// <summary>The same flow in Chromium at the iPhone 14 Pro's width: where WebKit is frozen the profile case above skips, and a layout breakpoint is a width, not an engine.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task PhoneWidth_FilesFromTheConsole() => RunAsync("phone-width", null, 393);

    private async Task RunAsync(string where, DeviceProfile? profile, int? width)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness($"NewIssueFromConsole-{where}");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await SeedAsync(harness.Services);

            var directoryReads = 0;
            await harness.OpenAsync(deadline, baseUrl, "/search?scope=AAA,BBB", context =>
            {
                context.Request += (_, request) =>
                {
                    if (new Uri(request.Url).AbsolutePath == "/api/assignees") Interlocked.Increment(ref directoryReads);
                };
                return Task.CompletedTask;
            });
            await harness.WaitForTopBarAsync(deadline);
            if (width is { } w) await harness.SetViewportAsync(deadline, w, 844);
            var page = harness.Page!;

            // Off the board: `>new`, Enter closes the prompt and opens the dialog.
            await OpenNewIssueAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Panel);
            Assert.Equal(0, await Count(harness, deadline, ".hatch-omni"));

            // The scope's two projects, on the first. The tab's projects load on their own clock, so wait for the chosen one.
            await harness.WaitForVisibleAsync(deadline, CheckedTile);
            Assert.Equal(2, await Count(harness, deadline, Tiles));
            Assert.StartsWith("AAA", await Text(harness, deadline, CheckedTile));
            await deadline.BoundAsync("waiting for the assignee directory", async () =>
            {
                while (Volatile.Read(ref directoryReads) == 0) await Task.Delay(50);
            });
            output.WriteLine("dialog: " + await harness.ScreenshotAsync(deadline, "dialog"));

            // The footer's two presses sit side by side on a desk, and stack on a phone: File it above File and open, Cancel last.
            // The form grows as late data draws, so wait for the three presses to hold still, scroll to them, wait again,
            // then read the three boxes in one task: two reads a moment apart can straddle a move.
            await harness.EvaluateAsync<bool>(deadline, "waiting for the footer to hold still", FooterStillScript);
            await harness.EvaluateAsync<bool>(deadline, "scrolling to the footer", "() => { document.querySelector('.hatch-modal__panel .hatch-newissue-actions')?.scrollIntoView({ block: 'end' }); return true; }");
            await harness.EvaluateAsync<bool>(deadline, "waiting for the footer to hold still", FooterStillScript);
            var footer = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the footer", FooterBoxesScript);
            var fileIt = FooterBox(footer, "fileIt");
            var fileAndOpen = FooterBox(footer, "fileAndOpen");
            var cancel = FooterBox(footer, "cancel");
            if (profile is null && width is null)
            {
                Assert.Equal(fileIt.Y, fileAndOpen.Y, 1);
                Assert.True(fileAndOpen.X > fileIt.X);
            }
            else
            {
                Assert.True(fileAndOpen.Y > fileIt.Y + fileIt.Height - 1, "File and open sits under File it");
                Assert.True(cancel.Y > fileAndOpen.Y + fileAndOpen.Height - 1, "Cancel sits last");
                Assert.Equal(fileIt.Width, fileAndOpen.Width, 1);
            }
            output.WriteLine("footer: " + await harness.ScreenshotAsync(deadline, "footer"));

            // The parent picker lists the epics of every project in scope, the chosen one's first, and none outside it.
            await harness.ClickAsync(deadline, ParentButton);
            await harness.WaitForVisibleAsync(deadline, ParentOptions);
            var parents = string.Join("|", await Texts(harness, deadline, ParentOptions));
            Assert.Contains("AAA-1", parents);
            Assert.Contains("BBB-1", parents);
            output.WriteLine("parents: " + await harness.ScreenshotAsync(deadline, "parents"));
            await harness.ClickAsync(deadline, ParentButton);

            // File it stays where it is, with the scope kept, and leaves the chicklet.
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Filed from the console"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the chicklet",
                () => page.Locator(".hatch-confirmation", new() { HasTextString = "AAA-2" }).First.WaitForAsync());
            var stayed = new Uri(page.Url);
            Assert.Equal("/search", stayed.AbsolutePath);
            Assert.Contains("scope=AAA", stayed.Query);
            output.WriteLine("stayed: " + await harness.ScreenshotAsync(deadline, "stayed"));

            // File and open opens the new issue's page, with the scope kept.
            await OpenNewIssueAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Panel);
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Opened from the console"));
            await harness.ClickAsync(deadline, FileAndOpen);
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/issues/AAA-*", TimeSpan.FromSeconds(30));
            var url = new Uri(page.Url);
            Assert.Equal("/issues/AAA-3", url.AbsolutePath);
            Assert.Contains("scope=AAA", url.Query);
            output.WriteLine("issue: " + await harness.ScreenshotAsync(deadline, "issue"));

            // On the board, filtered to BBB: the board's own dialog, on BBB.
            await harness.GoToAsync(deadline, "/?project=BBB");
            await harness.WaitForFirstColumnAsync(deadline);
            await OpenNewIssueAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Panel);
            Assert.StartsWith("BBB", await Text(harness, deadline, CheckedTile));
            output.WriteLine("board dialog: " + await harness.ScreenshotAsync(deadline, "board-dialog"));

            // Ctrl+Enter from the title box is File it: it stays on the board, and the card is there.
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Filed on the board"));
            await deadline.BoundAsync("pressing Ctrl+Enter", () => page.Keyboard.PressAsync("ControlOrMeta+Enter"));
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync("waiting for the new card", () => page.Locator(E2eHarness.Column, new() { HasTextString = "Filed on the board" }).First.WaitForAsync());
            Assert.Equal("/", new Uri(page.Url).AbsolutePath);
            output.WriteLine("board: " + await harness.ScreenshotAsync(deadline, "board"));

            // Ctrl+Shift+Enter from the description editor is File and open: the board reloads first,
            // then the issue's page opens, and Back returns to a board with the card drawn.
            await OpenNewIssueAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, Panel);
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Opened from the board"));
            if (profile is null)
            {
                // The box is a textarea until it is pointed at, and Monaco takes over: press the chord in Monaco itself, where it is the editor's own.
                await deadline.BoundAsync("focusing the description", () => page.Locator(DescriptionBox).FocusAsync());
                await harness.WaitForVisibleAsync(deadline, DescriptionText);
                await harness.ClickAsync(deadline, DescriptionText);
            }
            // The WebKit profile does not drive Monaco anywhere in this suite, and a call into it never returned: the chord is pressed from the title box there.
            await deadline.BoundAsync("pressing Ctrl+Shift+Enter", () => page.Keyboard.PressAsync("ControlOrMeta+Shift+Enter"));
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/issues/BBB-*", TimeSpan.FromSeconds(30));
            Assert.Equal("/issues/BBB-3", new Uri(page.Url).AbsolutePath);
            output.WriteLine("opened from the board: " + await harness.ScreenshotAsync(deadline, "opened-from-board"));
            await deadline.BoundAsync("going back", () => page.GoBackAsync());
            await harness.WaitForFirstColumnAsync(deadline);
            await deadline.BoundAsync("waiting for the card", () => page.Locator(E2eHarness.Column, new() { HasTextString = "Opened from the board" }).First.WaitForAsync());
            Assert.Equal("/", new Uri(page.Url).AbsolutePath);
            output.WriteLine("back: " + await harness.ScreenshotAsync(deadline, "back"));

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

    /// <summary>The File it, File and open and Cancel presses, found the way the selectors above find them.</summary>
    private const string FooterPresses = """
        const presses = [...document.querySelectorAll('.hatch-modal__panel .hatch-newissue-actions button')];
        const find = (match) => presses.find((b) => match(b.textContent.trim()));
        const three = () => [find((t) => t.toLowerCase().includes('file it')), find((t) => t === 'File and open'), find((t) => t.toLowerCase().includes('cancel'))];
        """;

    /// <summary>Resolves once the three presses have not moved or changed size for ten animation frames.</summary>
    private const string FooterStillScript = "async () => {" + FooterPresses + """
          const read = () => three().map((el) => { const r = el?.getBoundingClientRect(); return r ? [r.x, r.y, r.width, r.height].join() : 'none'; }).join('|');
          let last = '';
          let still = 0;
          while (still < 10) {
            await new Promise((resolve) => requestAnimationFrame(resolve));
            const now = read();
            still = now === last && !now.includes('none') ? still + 1 : 0;
            last = now;
          }
          return true;
        }
        """;

    /// <summary>The three presses' boxes, read in one task so they share one layout.</summary>
    private const string FooterBoxesScript = "() => {" + FooterPresses + """
          const box = (el) => { const r = el.getBoundingClientRect(); return { x: r.x, y: r.y, width: r.width, height: r.height }; };
          const [fileIt, fileAndOpen, cancel] = three();
          return { fileIt: box(fileIt), fileAndOpen: box(fileAndOpen), cancel: box(cancel) };
        }
        """;

    private record Box(double X, double Y, double Width, double Height);

    private static Box FooterBox(JsonElement footer, string name)
    {
        var e = footer.GetProperty(name);
        return new(e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("width").GetDouble(), e.GetProperty("height").GetDouble());
    }

    private static async Task OpenNewIssueAsync(E2eHarness harness, Deadline deadline)
    {
        var page = harness.Page!;
        await deadline.BoundAsync("opening the console", () => page.Keyboard.PressAsync("/"));
        await harness.WaitForVisibleAsync(deadline, Prompt);
        await deadline.BoundAsync("typing >new", () => page.Locator(Prompt).FillAsync(">new"));
        Assert.Equal(["New issue"], await Texts(harness, deadline, ".hatch-omni [role=option] .hatch-omni-title"));
        await deadline.BoundAsync("running New issue", () => page.Keyboard.PressAsync("Enter"));
    }

    private static Task<int> Count(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    private static Task<string> Text(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"reading {selector}", () => harness.Page!.Locator(selector).InnerTextAsync());

    private static async Task<IReadOnlyList<string>> Texts(E2eHarness harness, Deadline deadline, string selector) =>
        await deadline.BoundAsync($"reading {selector}", () => harness.Page!.Locator(selector).AllInnerTextsAsync());

    /// <summary>Three projects, one column, and an epic in the first two: the first filing under AAA is AAA-2, and the epic is what the parent picker offers.</summary>
    private static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        var projects = new[] { "AAA", "BBB", "CCC" }.Select(key => new EfHatchProject { Key = key, Name = $"Project {key}", CreatedAt = now }).ToArray();
        var status = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        db.AddRange(projects);
        db.Add(status);
        await db.SaveChangesAsync();

        for (var i = 0; i < 2; i++)
        {
            projects[i].NextIssueNumber = 2;
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = projects[i].Id,
                Number = 1,
                Type = "epic",
                Title = $"An epic in {projects[i].Key}",
                Description = "",
                StatusId = status.Id,
                Rank = 1024,
                CreatedBy = "operator",
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync();
    }
}
