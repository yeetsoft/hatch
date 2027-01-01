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
/// HA-4122's acceptance, rendered: the Parking Lot closed and open at 1440 by 900, its cells under
/// their columns, a card that does not drag, Back and a fresh open, the filter, the console bringing up
/// a card past the lane's cut, a ticket paused from its peek and moved from it, and a close that lists a
/// parked child with the lot closed. On a phone at 390px wide, the stacked board's one more section: closed,
/// open in groups, "Show all", Back, the filter, the console, and the full board's lot.
/// </summary>
public class BoardParkingLotTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>One more than the page loads for a column, so the last parked in Draft is past the cut.</summary>
    private const int ParkedDrafts = 31;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Strip = ".hatch-lot-head";

    private const string Section = ".hatch-lot-section";

    private const string FiltersToggle = "button.hatch-board-filters-toggle";

    private sealed record Seeded(
        string Working, string InToDo, string InBacklog, string Parent, string Child, string LastDraft, int ToDoTrack)
    {
        /// <summary>Set only where a case asks for a split pair: the story that stayed, and the paused epic that waits.</summary>
        public string? SplitStayed { get; init; }

        public string? SplitEpic { get; init; }
    }

    private const string SplitQuestion = "Has the payments provider approved our account?";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLot_ClosedAndOpen_AtTheDesktopProfile() =>
        RunAsync("BoardParkingLotOpen", null, async (harness, deadline, baseUrl, seeded) =>
        {
            var page = harness.Page!;
            var strip = page.Locator(Strip);
            var toDo = page.Locator(E2eHarness.Column).Nth(seeded.ToDoTrack);

            // Closed: parked cards are out of their columns, and the strip says how many and where.
            await deadline.BoundAsync("waiting for the count", () => Said(strip.Locator(".hatch-lot-count"), "34 parked"));
            await deadline.BoundAsync("reading where", () => Said(strip.Locator(".hatch-lot-where"), "Draft 31 · Backlog 1 · To Do 2"));
            await deadline.BoundAsync("reading aria-expanded", () => Attribute(strip, "aria-expanded", "false"));
            await deadline.BoundAsync("waiting for To Do's count", () => Said(toDo.Locator(".hatch-column-count"), "1"));
            Assert.Equal(0, await page.Locator(Card(seeded.InToDo)).CountAsync());
            Assert.Equal(0, await page.Locator(".hatch-lot-cell").CountAsync());

            var bar = await Box(deadline, strip);
            Assert.True(bar.Y + bar.Height <= 900, $"the strip ends at {bar.Y + bar.Height}px");
            var scrolls = await deadline.BoundAsync("measuring the page", () =>
                page.EvaluateAsync<double>("() => document.documentElement.scrollHeight - window.innerHeight"));
            Assert.True(scrolls <= 0, $"the page scrolls by {scrolls}px");
            await Shots(harness, deadline, "closed");

            // Enter opens it: a cell under each column but Done, as wide as its column, two fifths of the height.
            await deadline.BoundAsync("focusing the strip", () => strip.FocusAsync());
            await harness.PressKeyAsync(deadline, "Enter");
            await deadline.BoundAsync("waiting for it to open", () => Attribute(strip, "aria-expanded", "true"));
            var cells = page.Locator(".hatch-lot-cell");
            await deadline.BoundAsync("waiting for the cells", () => Count(cells, 6));
            var draft = cells.Nth(0);
            await deadline.BoundAsync("waiting for Draft's cards", () => Count(draft.Locator(".hatch-card"), 30));
            await deadline.BoundAsync("reading Show all", () => Said(draft.Locator(".hatch-column-showall"), $"Show all {ParkedDrafts}"));
            Assert.True(await draft.EvaluateAsync<bool>("cell => cell.scrollHeight > cell.clientHeight && getComputedStyle(cell).overflowY === 'auto'"));

            for (var i = 0; i < 6; i++)
            {
                var column = await Box(deadline, page.Locator(E2eHarness.Column).Nth(i));
                var cell = await Box(deadline, cells.Nth(i));
                Assert.True(Math.Abs(column.X - cell.X) < 1 && Math.Abs(column.Width - cell.Width) < 1, $"cell {i} is not under its column");
                Assert.True(Math.Abs(cell.Height / column.Height - 2.0 / 3.0) < 0.05, $"cell {i} is {cell.Height} under {column.Height}");
            }

            var parked = page.Locator($".hatch-lot-cell {Card(seeded.InToDo)}");
            await deadline.BoundAsync("waiting for the parked card", () => parked.WaitForAsync());
            Assert.Equal("1", await parked.EvaluateAsync<string>("card => getComputedStyle(card).opacity"));
            await Shots(harness, deadline, "open");

            // A parked card is not dragged: hauled onto a column, it stays where it is.
            var from = await Box(deadline, parked);
            var onto = await Box(deadline, page.Locator(E2eHarness.Column).Nth(seeded.ToDoTrack + 1));
            await page.Mouse.MoveAsync(from.X + from.Width / 2, from.Y + from.Height / 2);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(onto.X + onto.Width / 2, onto.Y + onto.Height / 2, new() { Steps = 12 });
            // Pause: a drag that did lift would draw its preview by now, and nothing appears to wait on.
            await Task.Delay(300);
            Assert.Equal(0, await page.Locator(".hatch-card-preview").CountAsync());
            await page.Mouse.UpAsync();

            // Space closes it and a press opens it. The drop above may have opened the card's peek.
            await harness.PressKeyAsync(deadline, "Escape");
            await deadline.BoundAsync("focusing the strip", () => strip.FocusAsync());
            await harness.PressKeyAsync(deadline, "Space");
            await deadline.BoundAsync("waiting for it to close", () => Attribute(strip, "aria-expanded", "false"));
            await deadline.BoundAsync("pressing the strip", () => strip.ClickAsync());
            await deadline.BoundAsync("waiting for it to open", () => Attribute(strip, "aria-expanded", "true"));

            // Open through Back.
            await deadline.BoundAsync("peeking a parked card", () => parked.ClickAsync());
            await deadline.BoundAsync("opening the issue", () => page.GetByRole(AriaRole.Link, new() { Name = "Open the issue" }).ClickAsync());
            await harness.WaitForAddressAsync(deadline, $"**/issues/{seeded.InToDo}");
            await deadline.BoundAsync("going Back", () => page.GoBackAsync());
            await deadline.BoundAsync("waiting for the lot, open", () => Attribute(strip, "aria-expanded", "true"));

            // A fresh open starts closed: by way of another page, since going to the same address is a reload.
            await harness.GoToAsync(deadline, "/plan");
            await harness.GoToAsync(deadline, "/");
            await deadline.BoundAsync("waiting for the lot, closed", () => Attribute(strip, "aria-expanded", "false"));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLot_IsFoundMovedAndClosedUnder_AtTheDesktopProfile() =>
        RunAsync("BoardParkingLotActs", null, async (harness, deadline, baseUrl, seeded) =>
        {
            var page = harness.Page!;
            var strip = page.Locator(Strip);
            var count = strip.Locator(".hatch-lot-count");
            var toDo = page.Locator(E2eHarness.Column).Nth(seeded.ToDoTrack);
            await deadline.BoundAsync("waiting for the count", () => Said(count, "34 parked"));

            // The strip follows the filter.
            await harness.SearchBoardAsync(deadline, "waiting in backlog");
            await deadline.BoundAsync("waiting for one match", () => Said(count, "1 parked"));
            await harness.SearchBoardAsync(deadline, "nothing says this");
            await deadline.BoundAsync("waiting for no match", () => Said(count, "none match the filter"));
            await harness.SearchBoardAsync(deadline, "");
            await deadline.BoundAsync("waiting for the count", () => Said(count, "34 parked"));

            // The console opens the lot and rings a card past the cut. The search box still has the keys.
            await deadline.BoundAsync("leaving the search box", () => page.EvaluateAsync("() => document.activeElement.blur()"));
            await harness.PressKeyAsync(deadline, "/");
            await harness.FillAsync(deadline, ".hatch-omni-input", seeded.LastDraft);
            await harness.PressKeyAsync(deadline, "Enter");
            await deadline.BoundAsync("waiting for the lot to open", () => Attribute(strip, "aria-expanded", "true"));
            var found = page.Locator($".hatch-lot-cell {Card(seeded.LastDraft)}.found");
            await deadline.BoundAsync("waiting for the ring", () => found.WaitForAsync());
            await deadline.BoundAsync("waiting for the peek", () => page.Locator(".hatch-peek").WaitForAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "found")}");
            await harness.PressKeyAsync(deadline, "Escape");
            await deadline.BoundAsync("closing the lot", () => strip.ClickAsync());
            await deadline.BoundAsync("waiting for it to close", () => Attribute(strip, "aria-expanded", "false"));

            // Paused from its open peek with the lot closed, a ticket can still be moved from that peek.
            await deadline.BoundAsync("peeking the working card", () => toDo.Locator(Card(seeded.Working)).ClickAsync());
            await deadline.BoundAsync("opening the priority", () => page.Locator(".hatch-peek .hatch-priority-pill-press").ClickAsync());
            await deadline.BoundAsync("pausing it", () =>
                page.Locator(".hatch-peek .hatch-priority-step", new() { HasTextString = "Paused" }).ClickAsync());
            await deadline.BoundAsync("waiting for the count", () => Said(count, "35 parked"));
            await deadline.BoundAsync("waiting for the card to leave", () => Count(toDo.Locator(Card(seeded.Working)), 0));
            await deadline.BoundAsync("opening the status", () => page.Locator(".hatch-peek .hatch-status-pill-press").ClickAsync());
            await deadline.BoundAsync("moving it", () =>
                page.Locator(".hatch-peek .hatch-status-step", new() { HasTextString = "In Review" }).ClickAsync());
            await deadline.BoundAsync("waiting for the strip to say where", () =>
                Assertions.Expect(strip.Locator(".hatch-lot-where")).ToContainTextAsync("In Review 1", new() { Timeout = 20_000 }));
            await deadline.BoundAsync("waiting for the peek's pill", () =>
                Assertions.Expect(page.Locator(".hatch-peek .hatch-status-pill-press")).ToContainTextAsync("In Review", new() { Timeout = 20_000 }));
            await harness.PressKeyAsync(deadline, "Escape");

            // A move to done lists the parked child with the lot closed.
            await deadline.BoundAsync("peeking the parent", () => page.Locator(Card(seeded.Parent)).ClickAsync());
            await deadline.BoundAsync("opening the status", () => page.Locator(".hatch-peek .hatch-status-pill-press").ClickAsync());
            await deadline.BoundAsync("closing it", () =>
                page.Locator(".hatch-peek .hatch-status-step", new() { HasTextString = "Done" }).ClickAsync());
            await deadline.BoundAsync("waiting for the parked child in the offer", () =>
                page.GetByRole(AriaRole.Dialog).Filter(new() { HasTextString = "what is under" })
                    .GetByText(seeded.Child).First.WaitForAsync());
            await deadline.BoundAsync("reading aria-expanded", () => Attribute(strip, "aria-expanded", "false"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "close-offer")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLot_IsOneMoreSectionOfTheStackedBoard_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardParkingLotPhone", DeviceProfile.IPhone14Pro, async (harness, deadline, _, seeded) =>
        {
            var page = harness.Page!;
            await harness.SetViewportAsync(deadline, 390, 844);
            var section = page.Locator(Section);
            var shut = page.Locator($"{Section}:not([open])");
            var opened = page.Locator($"{Section}[open]");
            var head = page.Locator($"{Section} > summary");
            var count = head.Locator(".hatch-column-count");
            var toDo = page.Locator(E2eHarness.Column).Nth(seeded.ToDoTrack);

            // One more section after the last column, closed, with its count and no dot.
            await deadline.BoundAsync("waiting for the count", () => Said(count, "34 parked"));
            await deadline.BoundAsync("reading the name", () => Said(head.Locator(".hatch-column-name"), "Parking Lot"));
            Assert.Equal(0, await head.Locator(".hatch-status-dot").CountAsync());
            Assert.Equal(1, await shut.CountAsync());
            Assert.True(await page.EvaluateAsync<bool>(
                "() => document.querySelector('.hatch-board--stacked').lastElementChild.classList.contains('hatch-lot-section')"));
            await AtLeast44(deadline, head);

            // A parked card has left its column, and the column's count.
            await deadline.BoundAsync("waiting for To Do's count", () => Said(toDo.Locator(".hatch-column-count"), "1"));
            Assert.Equal(0, await page.Locator(Card(seeded.InToDo)).CountAsync());
            await Shots(harness, deadline, "phone-closed");

            // Open: a group for each column that has any, with its dot, name and count.
            await deadline.BoundAsync("opening the section", () => head.ClickAsync());
            await deadline.BoundAsync("reading the groups", () => Assertions.Expect(section.Locator(".hatch-lot-group-name"))
                .ToHaveTextAsync(new[] { "Draft", "Backlog", "To Do" }, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading their counts", () => Assertions.Expect(section.Locator(".hatch-lot-group-count"))
                .ToHaveTextAsync(new[] { "31", "1", "2" }, new() { Timeout = 20_000 }));
            Assert.Equal(3, await section.Locator(".hatch-lot-group-head .hatch-status-dot").CountAsync());
            var parked = section.Locator(Card(seeded.InToDo));
            await deadline.BoundAsync("waiting for the parked card", () => parked.WaitForAsync());
            Assert.Equal("1", await parked.EvaluateAsync<string>("card => getComputedStyle(card).opacity"));
            Assert.Equal(0, await toDo.Locator(Card(seeded.InToDo)).CountAsync());

            // A group past the page's cut has the column's own "Show all".
            var drafts = section.Locator(".hatch-lot-group").First;
            var showAll = drafts.Locator(".hatch-column-showall");
            await deadline.BoundAsync("waiting for Draft's cards", () => Count(drafts.Locator(".hatch-card"), 30));
            await deadline.BoundAsync("reading Show all", () => Said(showAll, $"Show all {ParkedDrafts}"));
            await AtLeast44(deadline, showAll);
            await NothingScrollsSideways(deadline, page);
            // The shots are of the screen, so the section is brought to its top, under the bar.
            await deadline.BoundAsync("bringing the section up", () =>
                section.EvaluateAsync("s => { s.scrollIntoView(); window.scrollBy(0, -60); }"));
            await Shots(harness, deadline, "phone-open");
            await deadline.BoundAsync("pressing Show all", () => showAll.ClickAsync());
            await deadline.BoundAsync("waiting for the rest", () => Count(drafts.Locator(".hatch-card"), ParkedDrafts));

            // A tap opens the issue, and Back finds the section open.
            await deadline.BoundAsync("tapping a parked card", () => parked.ClickAsync());
            await harness.WaitForAddressAsync(deadline, $"**/issues/{seeded.InToDo}");
            await deadline.BoundAsync("going Back", () => page.GoBackAsync());
            await deadline.BoundAsync("waiting for the section, open", () => opened.WaitForAsync());

            // A fresh open starts closed.
            await harness.GoToAsync(deadline, "/plan");
            await harness.GoToAsync(deadline, "/");
            await deadline.BoundAsync("waiting for the section, closed", () => shut.WaitForAsync());

            // The filter and Needs a person narrow the count, as on the desk.
            await harness.SearchBoardAsync(deadline, "waiting in backlog");
            await deadline.BoundAsync("waiting for one match", () => Said(count, "1 parked"));
            await harness.SearchBoardAsync(deadline, "");
            await deadline.BoundAsync("waiting for the count", () => Said(count, "34 parked"));
            await harness.ClickAsync(deadline, FiltersToggle);
            var needsPerson = page.GetByRole(AriaRole.Button, new() { Name = "Needs a person", Exact = true });
            await deadline.BoundAsync("pressing Needs a person", () => needsPerson.ClickAsync());
            await deadline.BoundAsync("waiting for no match", () => Said(count, "none match the filter"));
            await deadline.BoundAsync("releasing Needs a person", () => needsPerson.ClickAsync());
            await deadline.BoundAsync("waiting for the count", () => Said(count, "34 parked"));
            await harness.ClickAsync(deadline, FiltersToggle);

            // The console opens the section and rings a card past the cut, clear of the bar.
            await deadline.BoundAsync("leaving the search box", () => page.EvaluateAsync("() => document.activeElement.blur()"));
            await harness.PressKeyAsync(deadline, "/");
            await harness.FillAsync(deadline, ".hatch-omni-input", seeded.LastDraft);
            await harness.PressKeyAsync(deadline, "Enter");
            await deadline.BoundAsync("waiting for the section to open", () => opened.WaitForAsync());
            var found = section.Locator($"{Card(seeded.LastDraft)}.found");
            await deadline.BoundAsync("waiting for the ring", () => found.WaitForAsync());
            await deadline.BoundAsync("waiting for the peek", () => page.Locator(".hatch-peek").WaitForAsync());
            var box = await Box(deadline, found);
            Assert.True(box.Y >= 48 && box.Y + box.Height <= 844, $"the found card is at {box.Y}px, {box.Height}px tall");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-found", cssPixels: true)}");
            await harness.PressKeyAsync(deadline, "Escape");

            // The full board on a phone draws the lot as the desk does.
            await harness.ClickAsync(deadline, FiltersToggle);
            await harness.ClickAsync(deadline, "button.hatch-board-view-toggle");
            var strip = page.Locator(Strip);
            await deadline.BoundAsync("waiting for the strip", () => Attribute(strip, "aria-expanded", "true"));
            await deadline.BoundAsync("waiting for the cells", () => Count(page.Locator(".hatch-lot-cell"), 6));
            Assert.Equal(0, await section.CountAsync());
            await deadline.BoundAsync("reading where", () => Said(strip.Locator(".hatch-lot-where"), "Draft 31 · Backlog 1 · To Do 2"));
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AParkedCard_SaysWhyItIsParked_AtTheDesktopProfile() =>
        RunAsync("BoardParkingLotWhy", null, async (harness, deadline, baseUrl, seeded) =>
        {
            var page = harness.Page!;
            var strip = page.Locator(Strip);
            await deadline.BoundAsync("pressing the strip", () => strip.ClickAsync());
            await deadline.BoundAsync("waiting for it to open", () => Attribute(strip, "aria-expanded", "true"));

            // The mark is the first thing in the card's marks, and its title is the whole sentence.
            var card = page.Locator($".hatch-lot-cell {Card(seeded.InToDo)}");
            await deadline.BoundAsync("waiting for the parked card", () => card.WaitForAsync());
            var mark = card.Locator(".hatch-card-marks > :first-child");
            await deadline.BoundAsync("waiting for the mark", () => Assertions.Expect(mark).ToHaveClassAsync("hatch-card-parked", new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading its words", () => Assertions.Expect(mark).ToHaveTextAsync(MarkWords, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading its sentence", () => Assertions.Expect(mark).ToHaveAttributeAsync("title", ParkedSentence, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading its tab stop", () => Attribute(mark, "tabindex", "0"));
            Assert.Equal(0, await card.Locator(".hatch-card-age").CountAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "parked-mark")}");

            // The peek says it in a line under the title, and what brings the ticket back.
            await deadline.BoundAsync("peeking it", () => card.ClickAsync());
            var line = page.Locator(".hatch-peek .hatch-parked-line");
            await deadline.BoundAsync("waiting for the line", () => Assertions.Expect(line).ToContainTextAsync("Set its priority to bring it back.", new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading the line", () => Assertions.Expect(line).ToHaveTextAsync(ParkedLine, new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "parked-peek")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AParkedCard_SaysWhyItIsParked_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardParkingLotWhyPhone", DeviceProfile.IPhone14Pro, async (harness, deadline, _, seeded) =>
        {
            var page = harness.Page!;
            await deadline.BoundAsync("opening the section", () => page.Locator($"{Section} > summary").ClickAsync());
            var mark = page.Locator($"{Section} {Card(seeded.InToDo)} .hatch-card-parked");
            await deadline.BoundAsync("waiting for the mark", () => mark.WaitForAsync());
            await deadline.BoundAsync("reading its words", () => Assertions.Expect(mark).ToHaveTextAsync(MarkWords, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading its sentence", () => Assertions.Expect(mark).ToHaveAttributeAsync("title", ParkedSentence, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("bringing the mark into view", () =>
                mark.EvaluateAsync("m => m.scrollIntoView({ block: 'center' })"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-mark", cssPixels: true)}");

            await harness.GoToAsync(deadline, $"/issues/{seeded.InToDo}");
            var line = page.Locator(".hatch-parked-line");
            await deadline.BoundAsync("waiting for the line", () => Assertions.Expect(line).ToHaveTextAsync(ParkedLine, new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-page", cssPixels: true)}");
        });
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitPair_SaysWhatItWaitsFor_AndWhereTheRestIs_AtTheDesktopProfile() =>
        RunAsync("BoardParkingLotSplit", null, async (harness, deadline, baseUrl, seeded) =>
        {
            var page = harness.Page!;
            await SplitPagesAsync(harness, deadline, seeded);

            // The peek: the question is one line, and a link to the ticket it is asked on.
            await harness.GoToAsync(deadline, "/");
            var strip = page.Locator(Strip);
            await deadline.BoundAsync("pressing the strip", () => strip.ClickAsync());
            var card = page.Locator($".hatch-lot-cell {Card(seeded.SplitEpic!)}");
            await deadline.BoundAsync("waiting for the epic's card", () => card.WaitForAsync());
            await deadline.BoundAsync("reading its sentence", () => Assertions.Expect(card.Locator(".hatch-card-parked"))
                .ToHaveAttributeAsync("title", new System.Text.RegularExpressions.Regex($@"\. Waiting for: {System.Text.RegularExpressions.Regex.Escape(SplitQuestion)}$"), new() { Timeout = 20_000 }));
            await deadline.BoundAsync("peeking it", () => card.ClickAsync());
            var peekWaits = page.Locator(".hatch-peek .hatch-parked-waits-clamped");
            await deadline.BoundAsync("reading the peek's question", () => Assertions.Expect(peekWaits).ToHaveTextAsync(SplitQuestion, new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "split-peek")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitEpic_TakesADayToLookAgain_SetAndCleared_FromItsPeek() =>
        RunAsync("BoardParkingLotSplitLookAgain", null, async (harness, deadline, baseUrl, seeded) =>
        {
            var page = harness.Page!;
            await harness.GoToAsync(deadline, "/");
            await deadline.BoundAsync("pressing the strip", () => page.Locator(Strip).ClickAsync());
            var card = page.Locator($".hatch-lot-cell {Card(seeded.SplitEpic!)}");
            await deadline.BoundAsync("waiting for the epic's card", () => card.WaitForAsync());
            await deadline.BoundAsync("reading that the card has no day", () => Assertions.Expect(card.Locator(".hatch-card-look-again"))
                .ToHaveCountAsync(0, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("peeking it", () => card.ClickAsync());

            // Empty to begin with, and Set waits for a day.
            var control = page.Locator(".hatch-peek .hatch-look-again");
            var date = control.Locator("input[type=date]");
            await deadline.BoundAsync("reading the empty date", () => Assertions.Expect(date).ToHaveValueAsync("", new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading that Set waits", () => Assertions.Expect(control.GetByRole(AriaRole.Button, new() { Name = "Set" }))
                .ToBeDisabledAsync(new() { Timeout = 20_000 }));

            var day = DateTime.UtcNow.AddDays(7);
            var said = $"Look again on {day.Day} {day.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture)}";
            await deadline.BoundAsync("filling the day", () => date.FillAsync(day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            await deadline.BoundAsync("pressing Set", () => control.GetByRole(AriaRole.Button, new() { Name = "Set" }).ClickAsync());
            await deadline.BoundAsync("reading the peek's sentence", () => Assertions.Expect(page.Locator(".hatch-peek .hatch-parked-line"))
                .ToContainTextAsync($"{said}.", new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading the card's mark", () => Assertions.Expect(card.Locator(".hatch-card-look-again"))
                .ToHaveCountAsync(1, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading the mark's sentence", () => Assertions.Expect(card.Locator(".hatch-card-parked"))
                .ToHaveAttributeAsync("title", new System.Text.RegularExpressions.Regex($"{said}$"), new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "look-again-set")}");

            await deadline.BoundAsync("pressing Clear", () => control.GetByRole(AriaRole.Button, new() { Name = "Clear" }).ClickAsync());
            await deadline.BoundAsync("reading that the sentence is gone", () => Assertions.Expect(page.Locator(".hatch-peek .hatch-parked-line"))
                .Not.ToContainTextAsync("Look again", new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading that the mark is gone", () => Assertions.Expect(card.Locator(".hatch-card-look-again"))
                .ToHaveCountAsync(0, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading the empty date again", () => Assertions.Expect(date).ToHaveValueAsync("", new() { Timeout = 20_000 }));

            // The issue page draws the same control, and saves from it.
            await harness.GoToAsync(deadline, $"/issues/{seeded.SplitEpic}");
            await SetOnThePageAsync(harness, deadline, said, day);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "look-again-page")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitEpic_TakesADayToLookAgain_OnItsPage_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardParkingLotSplitLookAgainPhone", DeviceProfile.IPhone14Pro, async (harness, deadline, _, seeded) =>
        {
            var page = harness.Page!;
            await harness.GoToAsync(deadline, $"/issues/{seeded.SplitEpic}");
            var day = DateTime.UtcNow.AddDays(7);
            var said = $"Look again on {day.Day} {day.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture)}";
            await SetOnThePageAsync(harness, deadline, said, day);

            var control = page.Locator(".hatch-look-again");
            await AtLeast44(deadline, control.Locator("input[type=date]"));
            await AtLeast44(deadline, control.GetByRole(AriaRole.Button, new() { Name = "Set" }));
            await AtLeast44(deadline, control.GetByRole(AriaRole.Button, new() { Name = "Clear" }));
            var over = await deadline.BoundAsync("measuring across", () => page.EvaluateAsync<double>(
                "() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(over <= 0, $"the page scrolls sideways by {over}px");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-look-again", cssPixels: true)}");
        });
    }

    /// <summary>On the issue page: the date starts empty, a day is set with Set, the line says it, and the day is saved.</summary>
    private static async Task SetOnThePageAsync(E2eHarness harness, Deadline deadline, string said, DateTime day)
    {
        var page = harness.Page!;
        var control = page.Locator(".hatch-look-again");
        var date = control.Locator("input[type=date]");
        await deadline.BoundAsync("reading the page's empty date", () => Assertions.Expect(date).ToHaveValueAsync("", new() { Timeout = 20_000 }));
        await deadline.BoundAsync("filling the day", () => date.FillAsync(day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        await deadline.BoundAsync("pressing Set", () => control.GetByRole(AriaRole.Button, new() { Name = "Set" }).ClickAsync());
        await deadline.BoundAsync("reading the page's sentence", () => Assertions.Expect(page.Locator(".hatch-parked-line"))
            .ToContainTextAsync($"{said}.", new() { Timeout = 20_000 }));
        await deadline.BoundAsync("reading that Clear is there", () => Assertions.Expect(control.GetByRole(AriaRole.Button, new() { Name = "Clear" }))
            .ToBeVisibleAsync(new() { Timeout = 20_000 }));
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitPair_SaysWhatItWaitsFor_AndWhereTheRestIs_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardParkingLotSplitPhone", DeviceProfile.IPhone14Pro, async (harness, deadline, _, seeded) =>
        {
            await SplitPagesAsync(harness, deadline, seeded);
            // The epic's page is open: a question as long as a line wraps rather than widening the page.
            var over = await deadline.BoundAsync("measuring across", () => harness.Page!.EvaluateAsync<double>(
                "() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(over <= 0, $"the page scrolls sideways by {over}px");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-split", cssPixels: true)}");
        });
    }

    private const string SplitAnswer = "Yes, signed off on the 12th";

    private static readonly System.Text.RegularExpressions.Regex AnsweredMarkWords = new(@"^\s*⏸\s*answered\s*(<1m|\d+m)\s*$");

    private static readonly System.Text.RegularExpressions.Regex AnsweredSentence = new(
        $@"Answered (just now|\d+ seconds? ago|1 minute ago|\d+ minutes ago)( by .+)?: {System.Text.RegularExpressions.Regex.Escape(SplitAnswer)}$");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitPairsQuestion_IsAnsweredFromTheLot_AndTheMarkAndLineSaySo_AtTheDesktopProfile() =>
        RunAsync("BoardParkingLotSplitAnswered", null, async (harness, deadline, baseUrl, seeded) =>
        {
            var page = harness.Page!;
            var strip = page.Locator(Strip);
            await deadline.BoundAsync("pressing the strip", () => strip.ClickAsync());
            await deadline.BoundAsync("waiting for it to open", () => Attribute(strip, "aria-expanded", "true"));
            var card = page.Locator($".hatch-lot-cell {Card(seeded.SplitEpic!)}");
            await deadline.BoundAsync("waiting for the epic's card", () => card.WaitForAsync());

            // The question is answered from the card's own peek, opened from the lot, as on any ticket.
            await deadline.BoundAsync("peeking it", () => card.ClickAsync());
            var peek = page.Locator(".hatch-peek");
            await deadline.BoundAsync("typing the answer", () => peek.GetByLabel("Your answer").FillAsync(SplitAnswer));
            await deadline.BoundAsync("sending", () => peek.GetByRole(AriaRole.Button, new() { Name = "Answer", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the question to clear", () => Count(peek.Locator(".hatch-question"), 0));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "split-answered-peek")}");
            await harness.PressKeyAsync(deadline, "Escape");

            // A fresh load reads the answer back: the mark says "answered", and the line carries it whole.
            // By way of another page, since going to the same address is a reload rather than a fresh mount.
            await harness.GoToAsync(deadline, "/plan");
            await harness.GoToAsync(deadline, "/");
            await deadline.BoundAsync("pressing the strip", () => strip.ClickAsync());
            await deadline.BoundAsync("waiting for the epic's card, answered", () => card.WaitForAsync());
            var mark = card.Locator(".hatch-card-parked");
            await deadline.BoundAsync("reading the mark", () => Assertions.Expect(mark).ToHaveTextAsync(AnsweredMarkWords, new() { Timeout = 20_000 }));
            await deadline.BoundAsync("reading its title", () => Assertions.Expect(mark).ToHaveAttributeAsync("title", AnsweredSentence, new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "split-answered-mark")}");

            await deadline.BoundAsync("peeking it", () => card.ClickAsync());
            var line = page.Locator(".hatch-peek .hatch-parked-line");
            await deadline.BoundAsync("reading the line", () => Assertions.Expect(line).ToContainTextAsync("It comes back when its pause is lifted.", new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "split-answered-line")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASplitPairsQuestion_IsAnsweredFromTheLot_AndTheMarkAndLineSaySo_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("BoardParkingLotSplitAnsweredPhone", DeviceProfile.IPhone14Pro, async (harness, deadline, _, seeded) =>
        {
            var page = harness.Page!;
            var head = page.Locator($"{Section} > summary");
            await deadline.BoundAsync("opening the section", () => head.ClickAsync());
            var card = page.Locator(Section).Locator(Card(seeded.SplitEpic!));
            await deadline.BoundAsync("waiting for the epic's card", () => card.WaitForAsync());

            // A tap at the phone profile opens the issue's own page rather than a peek; the page shows the
            // same options and answer box as the peek does.
            await deadline.BoundAsync("tapping it", () => card.ClickAsync());
            await harness.WaitForAddressAsync(deadline, $"**/issues/{seeded.SplitEpic}");
            await deadline.BoundAsync("typing the answer", () => page.GetByLabel("Your answer").FillAsync(SplitAnswer));
            await deadline.BoundAsync("sending", () => page.GetByRole(AriaRole.Button, new() { Name = "Answer", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the question to clear", () => Count(page.Locator(".hatch-question"), 0));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-split-answered-page", cssPixels: true)}");

            // A fresh load of the board reads the answer back: the mark says "answered".
            await harness.GoToAsync(deadline, "/");
            await deadline.BoundAsync("opening the section", () => head.ClickAsync());
            await deadline.BoundAsync("waiting for the epic's card, answered", () => card.WaitForAsync());
            var mark = card.Locator(".hatch-card-parked");
            await deadline.BoundAsync("reading the mark", () => Assertions.Expect(mark).ToHaveTextAsync(AnsweredMarkWords, new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-split-answered-mark", cssPixels: true)}");

            // The issue page's own parked line carries the whole answer, and what brings it back.
            await harness.GoToAsync(deadline, $"/issues/{seeded.SplitEpic}");
            var line = page.Locator(".hatch-parked-line");
            await deadline.BoundAsync("reading the line", () => Assertions.Expect(line).ToContainTextAsync("It comes back when its pause is lifted.", new() { Timeout = 20_000 }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "phone-split-answered-line", cssPixels: true)}");
        });
    }

    /// <summary>The two pages of a split pair: what stayed says where the rest waits, and the epic says what it was split from and waits for.</summary>
    private static async Task SplitPagesAsync(E2eHarness harness, Deadline deadline, Seeded seeded)
    {
        var page = harness.Page!;

        await harness.GoToAsync(deadline, $"/issues/{seeded.SplitStayed}");
        var stayed = page.Locator(".hatch-split-lineage");
        await deadline.BoundAsync("reading where the rest waits", () => Assertions.Expect(stayed).ToHaveTextAsync(
            new System.Text.RegularExpressions.Regex($@"^Split on \d{{1,2}} \w+\. The rest waits in {seeded.SplitEpic}\.$"), new() { Timeout = 20_000 }));
        await deadline.BoundAsync("reading its link", () => Assertions.Expect(stayed.Locator("a"))
            .ToHaveAttributeAsync("href", $"/issues/{seeded.SplitEpic}", new() { Timeout = 20_000 }));
        await deadline.BoundAsync("counting where the rest waits", () => Assertions.Expect(stayed).ToHaveCountAsync(1, new() { Timeout = 20_000 }));

        await deadline.BoundAsync("following it", () => stayed.Locator("a").ClickAsync());
        await harness.WaitForAddressAsync(deadline, $"**/issues/{seeded.SplitEpic}");
        var from = page.Locator(".hatch-split-lineage");
        await deadline.BoundAsync("reading what it was split from", () => Assertions.Expect(from)
            .ToHaveTextAsync($"Split from {seeded.SplitStayed}.", new() { Timeout = 20_000 }));
        await deadline.BoundAsync("reading its link", () => Assertions.Expect(from.Locator("a"))
            .ToHaveAttributeAsync("href", $"/issues/{seeded.SplitStayed}", new() { Timeout = 20_000 }));

        // The parked line carries the whole question, linked to the ticket it is asked on, and is not clamped.
        var waits = page.Locator(".hatch-parked-line .hatch-parked-waits");
        await deadline.BoundAsync("reading the page's question", () => Assertions.Expect(waits).ToHaveTextAsync(SplitQuestion, new() { Timeout = 20_000 }));
        await deadline.BoundAsync("reading its link", () => Assertions.Expect(waits.Locator("a"))
            .ToHaveAttributeAsync("href", $"/issues/{seeded.SplitEpic}", new() { Timeout = 20_000 }));
        await deadline.BoundAsync("reading that it is not clamped", () => Assertions.Expect(page.Locator(".hatch-parked-waits-clamped")).ToHaveCountAsync(0, new() { Timeout = 20_000 }));
    }

    // Parked a moment ago by its own pause, so the span is minutes at most. Who set it depends on the key's person.
    private static readonly System.Text.RegularExpressions.Regex MarkWords = new(@"^\s*⏸\s*(<1m|\d+m)\s*$");
    private static readonly System.Text.RegularExpressions.Regex ParkedSentence = new(@"^Parked (just now|\d+ seconds? ago|1 minute ago|\d+ minutes ago)( by .+)?$");
    private static readonly System.Text.RegularExpressions.Regex ParkedLine =
        new(@"^\s*⏸\s*Parked (just now|\d+ seconds? ago|1 minute ago|\d+ minutes ago)( by .+)?\. Set its priority to bring it back\.\s*$");

    private async Task RunAsync(string name, DeviceProfile? profile, Func<E2eHarness, Deadline, string, Seeded, Task> act)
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
            Seeded? seeded = null;
            await deadline.BoundAsync("seeding the board", async () => seeded = await SeedAsync(baseUrl, harness.Services, name.Contains("Split")));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            if (profile is null) await harness.SetViewportAsync(deadline, 1440, 900);
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForFirstColumnAsync(deadline);

            await act(harness, deadline, baseUrl, seeded!);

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

    private static string Card(string key) => $"[data-issue-key='{key}']";

    private static async Task<LocatorBoundingBoxResult> Box(Deadline deadline, ILocator locator)
    {
        var box = await deadline.BoundAsync("measuring", () => locator.BoundingBoxAsync());
        Assert.NotNull(box);
        return box!;
    }

    private static async Task AtLeast44(Deadline deadline, ILocator locator)
    {
        var box = await Box(deadline, locator);
        Assert.True(box.Height >= 44, $"{box.Height}px tall");
    }

    private static async Task NothingScrollsSideways(Deadline deadline, IPage page)
    {
        var over = await deadline.BoundAsync("measuring across", () => page.EvaluateAsync<double>(
            "() => Math.max(...['html', '.hatch-board--stacked'].map(s => document.querySelector(s)).map(e => e.scrollWidth - e.clientWidth))"));
        Assert.True(over <= 0, $"scrolls sideways by {over}px");
    }

    private static Task Said(ILocator locator, string text) =>
        Assertions.Expect(locator).ToHaveTextAsync(text, new() { Timeout = 20_000 });

    private static Task Count(ILocator locator, int count) =>
        Assertions.Expect(locator).ToHaveCountAsync(count, new() { Timeout = 20_000 });

    private static Task Attribute(ILocator locator, string name, string value) =>
        Assertions.Expect(locator).ToHaveAttributeAsync(name, value, new() { Timeout = 20_000 });

    private async Task Shots(E2eHarness harness, Deadline deadline, string moment)
    {
        var page = harness.Page!;
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync($"emulating {scheme}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
            // Pause: buttons ease from one look to the other, and a shot taken at once catches them half way.
            await Task.Delay(500);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"{moment}-{scheme.ToString().ToLowerInvariant()}")}");
        }
    }

    /// <summary>
    /// A working task and a parked one in To Do, a parked one in Backlog, a story in progress with a parked
    /// task under it in To Do, and <see cref="ParkedDrafts"/> parked tasks in Draft.
    /// </summary>
    private static async Task<Seeded> SeedAsync(string baseUrl, IServiceProvider services, bool split = false)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LOT", "LOT"));

        async Task<string> FileAsync(string type, string title, string? parent = null) =>
            (await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, type, title, null, parent, null, null))).Key;

        async Task ParkAsync(string key)
        {
            using var put = await http.PutAsJsonAsync($"/api/issues/{key}/priority", new { priority = "paused" }, Web);
            Assert.True(put.IsSuccessStatusCode, $"pausing {key} answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");
        }

        var working = await FileAsync("task", "Being worked");
        var inToDo = await FileAsync("task", "Waiting in to do");
        var inBacklog = await FileAsync("task", "Waiting in backlog");
        var parent = await FileAsync("story", "A story in progress");
        var child = await FileAsync("task", "Set aside under the story", parent);
        var drafts = new List<string>();
        for (var n = 1; n <= ParkedDrafts; n++) drafts.Add(await FileAsync("task", $"Shelved idea {n:00}"));

        var board = await http.GetFromJsonAsync<BoardDto>("/api/board", Web);
        var columns = board!.Statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ToList();
        int Id(string column) => columns.Single(s => s.Name == column).Id;

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var stands = new List<(string Key, string Column)>
            {
                (working, "To Do"), (inToDo, "To Do"), (inBacklog, "Backlog"), (parent, "In Progress"), (child, "To Do"),
            };
            stands.AddRange(drafts.Select(key => (key, "Draft")));
            foreach (var (key, column) in stands)
            {
                Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
                var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
                issue.StatusId = Id(column);
            }

            await db.SaveChangesAsync();
        }

        foreach (var key in drafts.Append(inToDo).Append(inBacklog).Append(child)) await ParkAsync(key);

        var seeded = new Seeded(working, inToDo, inBacklog, parent, child, drafts[^1], columns.FindIndex(c => c.Name == "To Do"));
        if (!split) return seeded;

        // A split, as the split call leaves it: the story stays, a new epic is paused and waits for a question
        // asked on it, and each carries the `split_off` event naming the other.
        var stayed = await FileAsync("story", "Takes payments");
        var epic = await FileAsync("epic", "What waits on the provider");
        await ParkAsync(epic);
        using var splitScope = services.CreateScope();
        var splitDb = splitScope.ServiceProvider.GetRequiredService<HatchContext>();
        async Task<EfHatchIssue> Row(string key)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
            return await splitDb.Issues.WithKey(projectKey, number).SingleAsync();
        }

        var epicRow = await Row(epic);
        var stayedRow = await Row(stayed);
        epicRow.StatusId = Id("To Do");
        stayedRow.StatusId = Id("In Progress");
        var question = new EfHatchComment { IssueId = epicRow.Id, Author = "nimbus", Body = SplitQuestion, Kind = EfHatchComment.Question, CreatedAt = DateTimeOffset.UtcNow };
        splitDb.Comments.Add(question);
        await splitDb.SaveChangesAsync();
        epicRow.WaitsForQuestionId = question.Id;
        var now = DateTimeOffset.UtcNow;
        splitDb.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = stayedRow.Id, Actor = "nimbus", Kind = EfHatchIssueEvent.SplitOff, At = now,
            Payload = JsonSerializer.Serialize(new { role = "original", from = stayed, to = epic }),
        });
        splitDb.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = epicRow.Id, Actor = "nimbus", Kind = EfHatchIssueEvent.SplitOff, At = now,
            Payload = JsonSerializer.Serialize(new { role = "new", from = stayed, to = epic }),
        });
        await splitDb.SaveChangesAsync();

        return seeded with { SplitStayed = stayed, SplitEpic = epic };
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
