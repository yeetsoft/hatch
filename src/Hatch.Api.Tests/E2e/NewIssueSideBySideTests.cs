using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// Up to three New issue dialogs open side by side, on one scrim, each filed or closed on its own: the
/// button for another, what the focus rule gives Escape and the chords, the scrim click, filing one with
/// the others left alone, and the row at the widths a desk and a phone have. Desktop Chromium only.
/// </summary>
public class NewIssueSideBySideTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Panel = ".hatch-modal__panel";
    private const string Another = ".hatch-modal__row > button:text-is(\"Another new issue\")";
    private const string TitleIn = "input";
    private const string Refusal = "That project is closed to new issues.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static ILocator Title(IPage page, int n) =>
        page.Locator(Panel).Nth(n).Locator(".hatch-field:has(> .hatch-field__control > .hatch-field__label:text-is(\"Title\")) " + TitleIn);

    private static Task<int> PanelsAsync(IPage page) => page.Locator(Panel).CountAsync();

    private async Task<IPage> OpenAsync(E2eHarness harness, Deadline deadline, Func<IBrowserContext, Task>? beforeNavigate = null)
    {
        await harness.LaunchBrowserAsync(deadline, profile: null);
        Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first.");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);
        await SeedAsync(baseUrl);

        await harness.OpenAsync(deadline, baseUrl, "/", beforeNavigate);
        await harness.WaitForFirstColumnAsync(deadline);
        return harness.Page!;
    }

    /// <summary>Opens one dialog by the top bar's button, so focus has an opener to go back to, and then another until there are <paramref name="count"/>.</summary>
    private static async Task OpenRowAsync(E2eHarness harness, Deadline deadline, IPage page, int count)
    {
        await harness.ClickAsync(deadline, ".hatch-topbar-new");
        await harness.WaitForVisibleAsync(deadline, Panel);
        for (var n = 1; n < count; n++)
        {
            await harness.ClickAsync(deadline, Another);
            await deadline.BoundAsync($"waiting for dialog {n + 1}", () => page.Locator(Panel).Nth(n).WaitForAsync());
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AnotherNewIssue_OpensUpToThree_EachWithItsOwnFields_AndEscapeClosesTheOneWithFocus()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueSideBySide");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var page = await OpenAsync(harness, deadline);

            // One dialog: the button is on the scrim, outside the dialog and beside it.
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.WaitForVisibleAsync(deadline, Another);
            var one = await MeasureAsync(harness, deadline);
            Assert.Equal(1, one.Panels.Count);
            Assert.True(one.Button!.Left >= one.Panels[0].Right, $"the button is not beside the dialog: {one}");
            Assert.True(!one.ButtonInsidePanel, "the button is inside a dialog");
            Assert.Equal(1, one.Overlays);

            // Another: to the right, the first keeps what was typed, focus is in the new Title.
            await deadline.BoundAsync("typing in the first", () => Title(page, 0).FillAsync("First"));
            await harness.ClickAsync(deadline, Another);
            await deadline.BoundAsync("waiting for the second", () => page.Locator(Panel).Nth(1).WaitForAsync());
            await ValuesAsync(deadline, "reading the first and second Titles", (page, 0, "First"), (page, 1, ""));
            Assert.True(await Title(page, 1).EvaluateAsync<bool>("(el) => document.activeElement === el"), "focus is not in the new dialog's Title");
            var two = await MeasureAsync(harness, deadline);
            Assert.True(two.Panels[1].Left >= two.Panels[0].Right, $"the second is not to the right: {two}");

            // A third; with three the button is not drawn.
            await deadline.BoundAsync("typing in the second", () => Title(page, 1).FillAsync("Second"));
            await harness.ClickAsync(deadline, Another);
            await deadline.BoundAsync("waiting for the third", () => page.Locator(Panel).Nth(2).WaitForAsync());
            await deadline.BoundAsync("typing in the third", () => Title(page, 2).FillAsync("Third"));
            await ButtonCountAsync(deadline, page, 0);
            await ValuesAsync(deadline, "reading the three Titles", (page, 0, "First"), (page, 1, "Second"), (page, 2, "Third"));

            // One scrim; the same width, none over 720, gapped, centred.
            var three = await MeasureAsync(harness, deadline);
            output.WriteLine(three.ToString());
            Assert.Equal(1, three.Overlays);
            Assert.Equal(3, three.Panels.Count);
            Assert.All(three.Panels, p => Assert.InRange(p.Width, three.Panels[0].Width - 1, three.Panels[0].Width + 1));
            Assert.All(three.Panels, p => Assert.True(p.Width <= 720.5, $"a dialog is wider than 720: {three}"));
            Assert.True(three.Panels[1].Left - three.Panels[0].Right > 4, $"no gap between dialogs: {three}");
            output.WriteLine("three: " + await harness.ScreenshotAsync(deadline, "1-three"));

            // Escape closes the one that holds focus - the third, where it was typed - and no other.
            await deadline.BoundAsync("pressing Escape in the third", () => page.Keyboard.PressAsync("Escape"));
            await PanelCountAsync(page, 2);
            await ValuesAsync(deadline, "reading the first and second Titles", (page, 0, "First"), (page, 1, "Second"));
            Assert.True(await page.EvaluateAsync<bool>("() => !!document.activeElement?.closest('.hatch-modal__panel')"), "focus is not in a dialog that is left");
            await ButtonCountAsync(deadline, page, 1);

            // With two open the scrim is a gap, and a click on it closes nothing.
            await deadline.BoundAsync("clicking the scrim", () => page.Locator(".hatch-modal__overlay").ClickAsync(new() { Position = new() { X = 4, Y = 4 } }));
            Assert.Equal(2, await PanelsAsync(page));

            // Focus in the first, Escape closes the first and leaves the second.
            await deadline.BoundAsync("focusing the first", () => Title(page, 0).FocusAsync());
            await deadline.BoundAsync("pressing Escape in the first", () => page.Keyboard.PressAsync("Escape"));
            await PanelCountAsync(page, 1);
            await ValuesAsync(deadline, "reading the Title left", (page, 0, "Second"));

            // With one open a click on the scrim closes it, and focus returns to where it was before the first opened.
            await deadline.BoundAsync("clicking the scrim", () => page.Locator(".hatch-modal__overlay").ClickAsync(new() { Position = new() { X = 4, Y = 4 } }));
            await harness.WaitForHiddenAsync(deadline, Panel);
            Assert.True(await page.EvaluateAsync<bool>("() => document.activeElement?.classList.contains('hatch-topbar-new') === true"), "focus did not return to the top bar's button");

            // Closed without filing: the next dialog opened brings the first draft back.
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, Panel);
            await ValuesAsync(deadline, "reading the draft's Title", (page, 0, "First"));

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
    public async Task TheChord_FilesTheDialogWithFocus_OnceAndLeavesTheOthersAlone()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueSideBySideChord");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var page = await OpenAsync(harness, deadline);
            await OpenRowAsync(harness, deadline, page, 3);
            await deadline.BoundAsync("typing in the first", () => Title(page, 0).FillAsync("Alpha"));
            await deadline.BoundAsync("typing in the second", () => Title(page, 1).FillAsync("Bravo"));
            await deadline.BoundAsync("typing in the third", () => Title(page, 2).FillAsync("Charlie"));

            // Focus in the second: its chord files it, once, and the others close up the row with what they had.
            await deadline.BoundAsync("focusing the second", () => Title(page, 1).FocusAsync());
            await deadline.BoundAsync("pressing the chord", () => page.Keyboard.PressAsync("Control+Enter"));
            await PanelCountAsync(page, 2);
            await deadline.BoundAsync("waiting for the chicklet", () => page.Locator(".hatch-confirmation").First.WaitForAsync());
            await ValuesAsync(deadline, "reading the two Titles left", (page, 0, "Alpha"), (page, 1, "Charlie"));
            Assert.Equal(["Bravo"], await TitlesAsync(harness.Services));
            Assert.True(await page.EvaluateAsync<bool>("() => !!document.activeElement?.closest('.hatch-modal__panel')"), "focus is not in a dialog that is left");

            // Focus in none of them: the chord goes to the last.
            await deadline.BoundAsync("blurring", () => page.EvaluateAsync("() => document.activeElement?.blur()"));
            await deadline.BoundAsync("pressing the chord", () => page.Keyboard.PressAsync("Control+Enter"));
            await PanelCountAsync(page, 1);
            await ValuesAsync(deadline, "reading the Title left", (page, 0, "Alpha"));
            await Until(async () => (await TitlesAsync(harness.Services)).Count == 2);
            Assert.Equal(["Bravo", "Charlie"], await TitlesAsync(harness.Services));

            // Open another beside the one left, and file the pair one right after the other: each once.
            await harness.ClickAsync(deadline, Another);
            await deadline.BoundAsync("waiting for the second", () => page.Locator(Panel).Nth(1).WaitForAsync());
            await deadline.BoundAsync("typing in the second", () => Title(page, 1).FillAsync("Delta"));
            await deadline.BoundAsync("filing the first", () => page.Locator(Panel).Nth(0).Locator("button:text-is(\"File it\")").ClickAsync());
            await deadline.BoundAsync("filing the second", () => page.Locator(Panel).Nth(0).Locator("button:text-is(\"File it\")").ClickAsync());
            await harness.WaitForHiddenAsync(deadline, Panel);
            await Until(async () => (await TitlesAsync(harness.Services)).Count == 4);
            Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta"], await TitlesAsync(harness.Services));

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
    public async Task AFileAndOpen_GoesToTheIssue_AndTheOthersStayOpenOverIt_AndARefusalIsOneDialogs()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueSideBySideOpen");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var page = await OpenAsync(harness, deadline, context => context.RouteAsync(
                url => new Uri(url).AbsolutePath == "/api/issues",
                route => route.Request.Method == "POST" && (route.Request.PostData ?? "").Contains("Refuse me")
                    ? route.FulfillAsync(new() { Status = 422, ContentType = "application/json", Body = JsonSerializer.Serialize(Refusal) })
                    : route.FallbackAsync()));
            await OpenRowAsync(harness, deadline, page, 3);
            await deadline.BoundAsync("typing in the first", () => Title(page, 0).FillAsync("Refuse me"));
            await deadline.BoundAsync("typing in the second", () => Title(page, 1).FillAsync("Open me"));
            await deadline.BoundAsync("typing in the third", () => Title(page, 2).FillAsync("Stay put"));

            // The refusal is the first dialog's alone.
            await deadline.BoundAsync("filing the first", () => page.Locator(Panel).Nth(0).Locator("button:text-is(\"File it\")").ClickAsync());
            await deadline.BoundAsync("waiting for the refusal", () => page.Locator($"{Panel} .text-danger", new() { HasTextString = Refusal }).WaitForAsync());
            await deadline.BoundAsync("reading the one refusal", () => Assertions.Expect(page.Locator($"{Panel} .text-danger")).ToHaveCountAsync(1));
            Assert.Equal(3, await PanelsAsync(page));
            await deadline.BoundAsync("reading the refusal in the first", () => Assertions.Expect(page.Locator(Panel).Nth(0).Locator(".text-danger")).ToHaveCountAsync(1));

            // File and open in the second: the page changes, the other two stay over it with what was typed.
            await deadline.BoundAsync("pressing File and open in the second", () => page.Locator(Panel).Nth(1).Locator("button:text-is(\"File and open\")").ClickAsync());
            await E2eHarness.WaitForAddressAsync(deadline, page, "**/issues/*");
            await PanelCountAsync(page, 2);
            await ValuesAsync(deadline, "reading the two Titles left", (page, 0, "Refuse me"), (page, 1, "Stay put"));
            output.WriteLine("over the issue: " + await harness.ScreenshotAsync(deadline, "1-over-the-issue"));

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
    public async Task TheRow_FollowsTheWindow_ButNeverLosesADialog()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueSideBySideWidths");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var page = await OpenAsync(harness, deadline);

            // The widths of a desk: three where three fit and two where only two do, none wider than 720.
            foreach (var (width, height) in new[] { (1920, 1080), (1440, 900), (1280, 800), (1024, 768) })
            {
                await harness.SetViewportAsync(deadline, width, height);
                var most = width >= 1216 ? 3 : 2;
                await OpenRowAsync(harness, deadline, page, most);
                Assert.Equal(most, await PanelsAsync(page));
                await deadline.BoundAsync("typing", () => Title(page, 0).FillAsync($"At {width}"));

                var m = await MeasureAsync(harness, deadline);
                output.WriteLine($"{width}: {m}");
                Assert.All(m.Panels, p => Assert.True(p.Width <= 720.5, $"{width}: a dialog is wider than 720: {m}"));
                Assert.True(m.Panels[^1].Right <= width + 1, $"{width}: a dialog leaves the screen: {m}");
                Assert.Equal(1, m.Overlays);
                // The button was drawn until the most the width allows, which OpenRowAsync pressed; there it is not.
                await ButtonCountAsync(deadline, page, 0);
                output.WriteLine($"{width}: " + await harness.ScreenshotAsync(deadline, $"2-{width}-{most}"));

                while (await PanelsAsync(page) > 0)
                {
                    await Title(page, 0).FocusAsync();
                    await harness.PressKeyAsync(deadline, "Escape");
                    await deadline.BoundAsync("waiting for a close", () => page.WaitForTimeoutAsync(50));
                }
            }

            // Narrower with three open: nothing closes, nothing is lost, and every dialog can be scrolled to.
            await harness.SetViewportAsync(deadline, 1280, 800);
            await OpenRowAsync(harness, deadline, page, 3);
            await deadline.BoundAsync("typing", () => Title(page, 2).FillAsync("Typed on the right"));
            await harness.SetViewportAsync(deadline, 700, 800);
            Assert.Equal(3, await PanelsAsync(page));
            await ValuesAsync(deadline, "reading the Title typed on the right", (page, 2, "Typed on the right"));
            await deadline.BoundAsync("scrolling to the last", () => page.Locator(Panel).Nth(2).EvaluateAsync("(el) => el.scrollIntoView({ inline: 'nearest' })"));
            var narrow = await MeasureAsync(harness, deadline);
            Assert.True(narrow.Panels[2].Right <= 700 + 1 && narrow.Panels[2].Left >= -1, $"the last dialog cannot be reached: {narrow}");
            await deadline.BoundAsync("scrolling to the first", () => page.Locator(Panel).Nth(0).EvaluateAsync("(el) => el.scrollIntoView({ inline: 'nearest' })"));
            narrow = await MeasureAsync(harness, deadline);
            Assert.True(narrow.Panels[0].Left >= -1, $"the first dialog cannot be reached: {narrow}");
            output.WriteLine("700: " + await harness.ScreenshotAsync(deadline, "3-700"));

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

    /// <summary>The row as a person sees it, saved as pictures for the ticket: two and three open, at each desk width and a phone's, light and dark.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs * 2)]
    public async Task ThePictures_OfTwoAndThreeDialogs_AtEachWidth_LightAndDark()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueSideBySidePictures");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds * 2), harness.LogsSoFar);
        try
        {
            var page = await OpenAsync(harness, deadline);

            foreach (var theme in new[] { "light", "dark" })
            {
                await page.EvaluateAsync($"() => document.documentElement.setAttribute('data-theme', '{theme}')");
                foreach (var (width, height) in new[] { (1920, 1080), (1440, 900), (1280, 800), (1024, 768), (390, 844) })
                {
                    await harness.SetViewportAsync(deadline, width, height);
                    var fits = width >= 1216 ? 3 : width >= 816 ? 2 : 1;
                    for (var count = 1; count <= fits; count++)
                    {
                        await OpenRowAsync(harness, deadline, page, count);
                        await deadline.BoundAsync("typing", () => Title(page, 0).FillAsync("Something I noticed while filing this"));
                        output.WriteLine($"{theme} {width} x{count}: " + await harness.ScreenshotAsync(deadline, $"{theme}-{width}-{count}"));
                        while (await PanelsAsync(page) > 0)
                        {
                            await Title(page, 0).FocusAsync();
                            await harness.PressKeyAsync(deadline, "Escape");
                            await deadline.BoundAsync("waiting for a close", () => page.WaitForTimeoutAsync(50));
                        }
                    }
                }
            }

            // Two open at a desk, then the window pulled in to a phone's: nothing closes, the row scrolls.
            await harness.SetViewportAsync(deadline, 1280, 800);
            await OpenRowAsync(harness, deadline, page, 2);
            await harness.SetViewportAsync(deadline, 390, 844);
            Assert.Equal(2, await PanelsAsync(page));
            output.WriteLine("narrowed: " + await harness.ScreenshotAsync(deadline, "dark-narrowed-to-390"));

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
    public async Task AtAThirdOfTheScreen_PriorityAndThePressesStack_AndAPhoneHasOneDialogAndNoButton()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueSideBySideStack");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var page = await OpenAsync(harness, deadline);

            // One dialog on a wide screen: the pair side by side and the presses in a row, as ever.
            await harness.SetViewportAsync(deadline, 1440, 900);
            await OpenRowAsync(harness, deadline, page, 1);
            var lone = await StackAsync(harness, deadline, 0);
            output.WriteLine($"lone: {lone}");
            Assert.False(lone.PairStacked, $"a lone dialog stacks its pair: {lone}");
            Assert.False(lone.PressesStacked, $"a lone dialog stacks its presses: {lone}");

            // Three at 1440: each dialog is narrow, so both stack - on a wide screen.
            await harness.ClickAsync(deadline, Another);
            await deadline.BoundAsync("waiting for the second", () => page.Locator(Panel).Nth(1).WaitForAsync());
            await harness.ClickAsync(deadline, Another);
            await deadline.BoundAsync("waiting for the third", () => page.Locator(Panel).Nth(2).WaitForAsync());
            for (var n = 0; n < 3; n++)
            {
                var s = await StackAsync(harness, deadline, n);
                output.WriteLine($"third {n}: {s}");
                Assert.True(s.PairStacked, $"dialog {n}: the pair does not stack at {s.FormWidth}px: {s}");
                Assert.True(s.PressesStacked, $"dialog {n}: the presses do not stack at {s.FormWidth}px: {s}");
                Assert.False(s.Overflows, $"dialog {n}: a control leaves the dialog: {s}");
            }

            // A phone: one dialog, no button, a sheet as wide as the screen.
            await harness.PressKeyAsync(deadline, "Escape");
            await Until(async () => await PanelsAsync(page) == 2);
            await Title(page, 0).FocusAsync();
            await harness.PressKeyAsync(deadline, "Escape");
            await Until(async () => await PanelsAsync(page) == 1);
            await harness.SetViewportAsync(deadline, 390, 844);
            await ButtonCountAsync(deadline, page, 0);
            var phone = await MeasureAsync(harness, deadline);
            Assert.InRange(phone.Panels[0].Width, 389, 391);
            output.WriteLine("phone: " + await harness.ScreenshotAsync(deadline, "4-phone"));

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

    /// <summary>Waits for the Another button to be drawn <paramref name="count"/> times: the page redraws after what the case just did, so a read taken at once can see the old row.</summary>
    private static Task ButtonCountAsync(Deadline deadline, IPage page, int count) =>
        deadline.BoundAsync("waiting for the button to go", () => Assertions.Expect(page.Locator(Another)).ToHaveCountAsync(count));

    /// <summary>Waits for each dialog's Title to hold the text given, in one bound.</summary>
    private static Task ValuesAsync(Deadline deadline, string phase, params (IPage Page, int Dialog, string Text)[] titles) =>
        deadline.BoundAsync(phase, async () =>
        {
            foreach (var (page, dialog, text) in titles)
                await Assertions.Expect(Title(page, dialog)).ToHaveValueAsync(text);
        });

    /// <summary>Waits ten seconds for <paramref name="count"/> dialogs, and fails saying how many there are and which has focus.</summary>
    private async Task PanelCountAsync(IPage page, int count)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await PanelsAsync(page) == count) return;
            await Task.Delay(50);
        }

        var focus = await page.EvaluateAsync<string>("() => document.activeElement?.tagName + ' in panel ' + [...document.querySelectorAll('.hatch-modal__panel')].indexOf(document.activeElement?.closest('.hatch-modal__panel'))");
        Assert.Fail($"expected {count} dialogs, found {await PanelsAsync(page)}; focus is {focus}");
    }

    private async Task Until(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }

        Assert.Fail("the condition never held");
    }

    private static async Task<List<string>> TitlesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        return await db.Issues.AsNoTracking().OrderBy(i => i.Title).Select(i => i.Title).ToListAsync();
    }

    private record Box(double Left, double Right, double Width)
    {
        public override string ToString() => $"[{Left:0}..{Right:0} w{Width:0}]";
    }

    private record Boxes(List<Box> Panels, Box? Button, bool ButtonInsidePanel, int Overlays)
    {
        public override string ToString() => $"panels {string.Join(" ", Panels)} button {Button} overlays {Overlays}";
    }

    private async Task<Boxes> MeasureAsync(E2eHarness harness, Deadline deadline)
    {
        var m = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the row", """
            () => {
              const box = (el) => { const r = el.getBoundingClientRect(); return { left: r.left, right: r.right, width: r.width }; };
              const button = [...document.querySelectorAll('.hatch-modal__row > button')].find((b) => b.textContent === 'Another new issue');
              return {
                panels: [...document.querySelectorAll('.hatch-modal__panel')].map(box),
                button: button ? box(button) : null,
                inside: button ? !!button.closest('.hatch-modal__panel') : false,
                overlays: document.querySelectorAll('.hatch-modal__overlay').length,
              };
            }
            """);
        Box ToBox(JsonElement e) => new(e.GetProperty("left").GetDouble(), e.GetProperty("right").GetDouble(), e.GetProperty("width").GetDouble());
        var button = m.GetProperty("button");
        return new(
            m.GetProperty("panels").EnumerateArray().Select(ToBox).ToList(),
            button.ValueKind == JsonValueKind.Null ? null : ToBox(button),
            m.GetProperty("inside").GetBoolean(),
            m.GetProperty("overlays").GetInt32());
    }

    private record Stack(double FormWidth, bool PairStacked, bool PressesStacked, bool Overflows);

    private async Task<Stack> StackAsync(E2eHarness harness, Deadline deadline, int n)
    {
        var m = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the stack", """
            (n) => {
              const panel = document.querySelectorAll('.hatch-modal__panel')[n];
              const form = panel.querySelector('.hatch-newissue-form');
              // Every pair stacks, Type with Category as Priority with Pre-approval does.
              const pairs = [...panel.querySelectorAll('.hatch-field-pair')];
              const pair = pairs.map((p) => [...p.children].map((el) => el.getBoundingClientRect()));
              const presses = [...panel.querySelectorAll('.hatch-newissue-actions__buttons button')].map((el) => el.getBoundingClientRect());
              const p = panel.getBoundingClientRect();
              const overflows = [...panel.querySelectorAll('button, input')].some((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && (r.right > p.right + 1 || r.left < p.left - 1); });
              return {
                width: form.getBoundingClientRect().width,
                pairStacked: pair.length === 2 && pair.every((p) => p.length === 2 && p[1].top >= p[0].bottom - 1),
                pressesStacked: presses.length > 1 && presses[2].top >= presses[1].bottom - 1,
                overflows,
              };
            }
            """, n);
        return new(m.GetProperty("width").GetDouble(), m.GetProperty("pairStacked").GetBoolean(), m.GetProperty("pressesStacked").GetBoolean(), m.GetProperty("overflows").GetBoolean());
    }

    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("SBS", "Side By Side"), Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }
}
