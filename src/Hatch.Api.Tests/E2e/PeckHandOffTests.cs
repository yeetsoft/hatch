using Hatch.Api.Ef;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3143's acceptance, in a real browser: Mary hands a todo to Sam from its page and again from
/// Focus, each with a note, and Sam reads who it came from, and the note, in Sort and from the API.
/// A hand-off Mary undoes changes nothing once the few seconds are up. A hand-off made with no
/// signal waits in the queue and lands, with its note, when the signal returns. Mary and Sam are two
/// people on a walled host, as <see cref="PeckChoosesAClashTests"/> has them; Sam opens his own
/// browser context for Sort. The sheet is measured at 390px wide in light and in dark, and in
/// Focus's three looks, on <see cref="DeviceProfile.IPhone14ProChromium"/> as
/// <see cref="PeckSortTests"/> explains.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckHandOffTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string OtherName = "Sam";

    private const string ListKey = Peck.ListKey;

    private static readonly string[] Titles = ["Buy seed", "Mend the fence", "Return the ladder"];

    private const string PageNote = "Seed is in the shed";

    private const string FocusNote = "Fence is by the gate";

    private const string OpenSheet = "dialog.peck-sheet[open]";

    private const string HandOffTitle = "dialog.peck-sheet[open] h2:text-is(\"Hand off\")";

    private static readonly string MaryName = $".peck-name:text-is(\"{PersonName}\")";

    private static readonly string SamName = $".peck-name:text-is(\"{OtherName}\")";

    /// <summary>
    /// Runs in the page: the list, three todos placed in order with the line under the last, and Sam
    /// on it. Answers the status of each call and the three keys.
    /// </summary>
    private const string SeedScript = """
        async ([key, titles, samId]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          statuses.push((await call('PUT', `/api/lists/${key}/members/${samId}`, { role: 'member' })).status);
          const keys = [];
          for (const title of titles) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[keys.length - 1] })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: how wide the page and the open sheet are, and how tall each control in it is.</summary>
    private const string MeasureSheetScript = """
        () => {
          const sheet = document.querySelector('dialog.peck-sheet[open]');
          const controls = sheet
            ? [...sheet.querySelectorAll('.peck-sheet-close, .peck-handoff-person, .peck-handoff-note-input, .peck-handoff-button')].map((el) => el.getBoundingClientRect().height)
            : [];
          return {
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
            sheetScroll: sheet ? sheet.scrollWidth : 0,
            sheetClient: sheet ? sheet.clientWidth : 0,
            shortest: controls.length ? Math.min(...controls) : 0,
            controls: controls.length,
            radios: sheet ? sheet.querySelectorAll('input[type=radio]').length : 0,
            people: sheet ? [...sheet.querySelectorAll('.peck-handoff-person .peck-avatar-name')].map((el) => el.textContent.trim()) : [],
            sendDisabled: sheet?.querySelector('.peck-handoff-button')?.disabled ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: what Sort's card says about who gave the todo.</summary>
    private const string ReadSortScript = """
        () => ({
          title: document.querySelector('.peck-sort-title')?.textContent ?? null,
          given: document.querySelector('.peck-sort-given')?.textContent ?? null,
          note: document.querySelector('.peck-sort-note')?.textContent ?? null,
        })
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_HandsATodoToAnotherPerson_FromItsPageAndFromFocus_WithANote_AndUndoChangesNothing()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckHandsOff");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var (mary, sam, baseUrl, keys) = await StartAsync(harness, deadline);
            var page = harness.Page!;

            // 1. From the todo's page: the sheet lists Sam and not Mary, and fits a phone in light and dark.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            await OpenHandOffFromMenuAsync(harness, deadline);

            var phone = page.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertSheetFitsAsync(harness, deadline, "light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-handoff-sheet-light")}");
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertSheetFitsAsync(harness, deadline, "dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-handoff-sheet-dark")}");
            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // Nobody picked: the button is off, and pressing it does nothing.
            var measured = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet", MeasureSheetScript);
            Assert.True(measured.GetProperty("sendDisabled").GetBoolean(), "Hand off was on with nobody picked");

            await HandOffAsync(harness, deadline, PageNote);

            // The person stays on the page, which says who has the todo and where it came from, and offers Undo.
            Assert.Equal($"/peck/lists/{ListKey}/todos/{keys[0]}", new Uri(page.Url).AbsolutePath);
            await WaitForTextAsync(harness, deadline, ".peck-undo-text", $"Handed to {OtherName}: {Titles[0]}");
            await WaitForTextAsync(harness, deadline, ".peck-todo-given", $"From {PersonName}, ", exact: false);
            var who = Collapse(await deadline.BoundAsync("reading who does it", () => page.Locator(".peck-todo-field", new() { HasTextString = "Who does it" }).First.InnerTextAsync()));
            Assert.Contains(OtherName, who);
            Assert.Equal("More", await FocusedAsync(harness, deadline, "aria-label"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-handoff-page-after")}");

            // Hatch holds it, with the note, once the five seconds are up.
            var one = await WaitForHatchAsync(harness, deadline, keys[0], todo => AssigneeOf(todo) == OtherName);
            AssertGiven(one, PageNote);

            // 2. Undo: a hand-off taken back inside the window changes nothing, now or later.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[2]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");
            await OpenHandOffFromMenuAsync(harness, deadline);
            await HandOffAsync(harness, deadline, "Never mind");
            await WaitForTextAsync(harness, deadline, ".peck-undo-text", $"Handed to {OtherName}: {Titles[2]}");
            await harness.ClickAsync(deadline, ".peck-undo-button");
            await harness.WaitForHiddenAsync(deadline, ".peck-undo");
            await deadline.BoundAsync("waiting past the window", () => Task.Delay(TimeSpan.FromSeconds(6.5)));
            var ladder = (await Peck.ReadListAsync(harness, deadline)).GetProperty("open").EnumerateArray().Single(todo => todo.GetProperty("key").GetString() == keys[2]);
            Assert.Null(AssigneeOf(ladder));
            Assert.Empty(ladder.GetProperty("comments").EnumerateArray());
            Assert.False(await HasGivenAsync(ladder), "Undo still left a hand-off on the todo");
            var queue = await page.EvaluateAsync<JsonElement>(Peck.ReadQueueScript);
            Assert.Equal(0, queue.GetProperty("changes").GetInt32());

            // 3. From Focus, in each of its looks: the sheet wears the look and fits.
            foreach (var look in new[] { "night", "day", "orange" })
            {
                await deadline.BoundAsync($"choosing {look}", () => page.EvaluateAsync("(look) => localStorage.setItem('peck.focus.look', look)", look));
                await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/focus/{keys[1]}");
                await harness.WaitForVisibleAsync(deadline, ".peck-focus-title");
                await harness.SetViewportAsync(deadline, 390, 844);
                await harness.ClickAsync(deadline, ".peck-focus-way:text-is(\"Hand off\")");
                await harness.WaitForVisibleAsync(deadline, HandOffTitle);
                await AssertSheetFitsAsync(harness, deadline, $"focus {look}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-handoff-focus-{look}")}");
                await harness.PressKeyAsync(deadline, "Escape");
                await harness.WaitForHiddenAsync(deadline, OpenSheet);
                await harness.SetViewportAsync(deadline, phone.Width, phone.Height);
            }

            // Hand off from Focus, and Undo goes back to the todo handed off.
            await HandOffFromFocusAsync(harness, deadline, FocusNote);
            await WaitForPathAsync(harness, deadline, $"/peck/lists/{ListKey}/focus/{keys[2]}");
            await WaitForTextAsync(harness, deadline, ".peck-undo-text", $"Handed to {OtherName}: {Titles[1]}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-handoff-focus-next")}");
            await harness.ClickAsync(deadline, ".peck-undo-button");
            await WaitForPathAsync(harness, deadline, $"/peck/lists/{ListKey}/focus/{keys[1]}");
            await deadline.BoundAsync("waiting past the window", () => Task.Delay(TimeSpan.FromSeconds(6.5)));
            var fence = (await Peck.ReadListAsync(harness, deadline)).GetProperty("open").EnumerateArray().Single(todo => todo.GetProperty("key").GetString() == keys[1]);
            Assert.Null(AssigneeOf(fence));

            // The real one: the next todo above the line opens, as after Not now.
            await HandOffFromFocusAsync(harness, deadline, FocusNote);
            await WaitForPathAsync(harness, deadline, $"/peck/lists/{ListKey}/focus/{keys[2]}");
            await WaitForTextAsync(harness, deadline, ".peck-focus-title", Titles[2]);
            var two = await WaitForHatchAsync(harness, deadline, keys[1], todo => AssigneeOf(todo) == OtherName);
            AssertGiven(two, FocusNote);

            // 4. Sam opens his own browser: Sort says who each came from, with the note as a quote.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, sam, "the other phone");
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, SamName);
            await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for Sam's phone to keep the list", list =>
                Peck.Titles(list, "open").Contains(Titles[1]));
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/sort");
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-title");

            var first = await harness.EvaluateAsync<JsonElement>(deadline, "reading Sort", ReadSortScript);
            output.WriteLine($"sort: {first}");
            Assert.Equal(Titles[0], first.GetProperty("title").GetString());
            Assert.Matches($@"^From {PersonName}, \d{{1,2}} \w{{3}} \d{{4}}$", first.GetProperty("given").GetString());
            Assert.Equal($"“{PageNote}”", first.GetProperty("note").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-handoff-sort-first")}");

            await harness.ClickAsync(deadline, ".peck-sort-skip");
            await deadline.BoundAsync("reading the second card", () => Assertions.Expect(harness.Page!.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[1]));
            var second = await harness.EvaluateAsync<JsonElement>(deadline, "reading Sort", ReadSortScript);
            Assert.Matches($@"^From {PersonName}, ", second.GetProperty("given").GetString());
            Assert.Equal($"“{FocusNote}”", second.GetProperty("note").GetString());

            // And from the API, as Sam sees them.
            var samsList = await Peck.ReadListAsync(harness, deadline);
            foreach (var key in new[] { keys[0], keys[1] })
            {
                var todo = samsList.GetProperty("open").EnumerateArray().Single(one => one.GetProperty("key").GetString() == key);
                Assert.Equal(OtherName, AssigneeOf(todo));
                Assert.Equal(PersonName, todo.GetProperty("given").GetProperty("by").GetProperty("name").GetString());
            }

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
    public async Task WithNoSignal_AHandOff_WaitsInTheQueue_AndLandsWithItsNoteWhenSignalReturns()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckHandsOffOffline");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var (_, _, _, keys) = await StartAsync(harness, deadline);
            var page = harness.Page!;

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/todos/{keys[0]}");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-more");

            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await OpenHandOffFromMenuAsync(harness, deadline);
            await HandOffAsync(harness, deadline, PageNote);
            await WaitForTextAsync(harness, deadline, ".peck-undo-text", $"Handed to {OtherName}: {Titles[0]}");
            await WaitForTextAsync(harness, deadline, ".peck-todo-given", $"From {PersonName}, ", exact: false);

            // Once the five seconds are up the hand-off is in the queue, and the strip counts it.
            await deadline.BoundAsync("waiting for the strip to count the hand-off", async () =>
            {
                while (true)
                {
                    if (await page.Locator(".peck-strip").CountAsync() > 0)
                    {
                        var text = Collapse(await page.Locator(".peck-strip").First.InnerTextAsync());
                        if (text.Contains("No signal") && Regex.IsMatch(text, @"\b1 saved\b")) return;
                    }

                    await Task.Delay(250);
                }
            });
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-handoff-offline")}");

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            var todo = await WaitForHatchAsync(harness, deadline, keys[0], one => AssigneeOf(one) == OtherName);
            AssertGiven(todo, PageNote);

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

    /// <summary>Mary on a walled host with a list of three placed todos and Sam on it, kept on her phone, with Peck open on the list.</summary>
    private async Task<(EfPerson Mary, EfPerson Sam, string BaseUrl, string[] Keys)> StartAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(
            File.Exists(E2eHarness.PeckBundleIndex()),
            $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline, walled: true);

        var mary = await SignedOut.AddPersonAsync(harness, deadline, PersonName, PersonRole.User);
        var sam = await SignedOut.AddPersonAsync(harness, deadline, OtherName, PersonRole.User);

        await harness.OpenAsync(deadline, baseUrl, "/auth/");
        await SignedOut.SignInAsync(harness, deadline, mary, "the phone");
        await harness.GoToAsync(deadline, "/peck/");
        await harness.WaitForVisibleAsync(deadline, Peck.Heading);
        await harness.WaitForVisibleAsync(deadline, MaryName);

        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", SeedScript, new object[] { ListKey, Titles, sam.Id.ToString() });
        output.WriteLine($"seeded: {seeded}");
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.InRange(status.GetInt32(), 200, 204));
        var keys = seeded.GetProperty("keys").EnumerateArray().Select(key => key.GetString()!).ToArray();

        await deadline.BoundAsync(
            "waiting for the worker",
            () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
        await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, MaryName);
        await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
            Peck.Titles(list, "open").Count() == Titles.Length);
        return (mary, sam, baseUrl, keys);
    }

    /// <summary>On a todo's page: More, then Hand off, until the Hand off sheet is open.</summary>
    private static async Task OpenHandOffFromMenuAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.ClickAsync(deadline, ".peck-todo-more");
        await harness.ClickAsync(deadline, $"{OpenSheet} button.peck-sheet-choice:text-is(\"Hand off\")");
        await harness.WaitForVisibleAsync(deadline, HandOffTitle);
    }

    /// <summary>With the sheet open: picks Sam, writes the note, and presses Hand off; the sheet is gone after.</summary>
    private static async Task HandOffAsync(E2eHarness harness, Deadline deadline, string note)
    {
        await harness.ClickAsync(deadline, $"{OpenSheet} .peck-handoff-person:has-text(\"{OtherName}\")");
        await deadline.BoundAsync("writing the note", () => harness.Page!.Locator($"{OpenSheet} textarea[name=note]").FillAsync(note));
        await harness.ClickAsync(deadline, $"{OpenSheet} .peck-handoff-button");
        await harness.WaitForHiddenAsync(deadline, OpenSheet);
    }

    private static async Task HandOffFromFocusAsync(E2eHarness harness, Deadline deadline, string note)
    {
        await harness.ClickAsync(deadline, ".peck-focus-way:text-is(\"Hand off\")");
        await harness.WaitForVisibleAsync(deadline, HandOffTitle);
        await HandOffAsync(harness, deadline, note);
    }

    private async Task AssertSheetFitsAsync(E2eHarness harness, Deadline deadline, string scheme)
    {
        var widths = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet", MeasureSheetScript);
        output.WriteLine($"{scheme}: {widths}");
        Assert.True(widths.GetProperty("page").GetInt32() <= widths.GetProperty("view").GetInt32(), $"the page scrolls sideways in {scheme}: {widths}");
        Assert.True(widths.GetProperty("sheetScroll").GetInt32() <= widths.GetProperty("sheetClient").GetInt32(), $"the sheet scrolls sideways in {scheme}: {widths}");
        Assert.Equal(4, widths.GetProperty("controls").GetInt32());
        Assert.True(widths.GetProperty("shortest").GetDouble() >= 44, $"a control is {widths.GetProperty("shortest")}px tall in {scheme}");
        Assert.Equal(1, widths.GetProperty("radios").GetInt32());
        Assert.Equal([OtherName], widths.GetProperty("people").EnumerateArray().Select(name => name.GetString()));
    }

    private static string? AssigneeOf(JsonElement todo) =>
        todo.TryGetProperty("assignee", out var assignee) && assignee.ValueKind == JsonValueKind.Object ? assignee.GetProperty("name").GetString() : null;

    private static Task<bool> HasGivenAsync(JsonElement todo) =>
        Task.FromResult(todo.TryGetProperty("given", out var given) && given.ValueKind == JsonValueKind.Object);

    /// <summary>The todo says who gave it, and its note is the comment the hand-off made.</summary>
    private static void AssertGiven(JsonElement todo, string note)
    {
        var given = todo.GetProperty("given");
        Assert.Equal(PersonName, given.GetProperty("by").GetProperty("name").GetString());
        var commentId = given.GetProperty("commentId").GetInt32();
        var comment = todo.GetProperty("comments").EnumerateArray().Single(one => one.GetProperty("id").GetInt32() == commentId);
        Assert.Equal(note, comment.GetProperty("body").GetString());
    }

    /// <summary>Reads Hatch's own answer for the list until the todo with this key is one <paramref name="wanted"/> accepts.</summary>
    private static Task<JsonElement> WaitForHatchAsync(E2eHarness harness, Deadline deadline, string key, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync($"waiting for Hatch to hold the hand-off of {key}", async () =>
        {
            while (true)
            {
                var list = await Peck.ReadListAsync(harness, deadline);
                foreach (var todo in list.GetProperty("open").EnumerateArray())
                    if (todo.GetProperty("key").GetString() == key && wanted(todo)) return todo.Clone();

                await Task.Delay(500);
            }
        });

    private static Task WaitForTextAsync(E2eHarness harness, Deadline deadline, string selector, string wanted, bool exact = true) =>
        deadline.BoundAsync($"waiting for {selector} to say \"{wanted}\"", async () =>
        {
            var locator = harness.Page!.Locator(selector);
            while (true)
            {
                if (await locator.CountAsync() > 0)
                {
                    var text = Collapse(await locator.First.InnerTextAsync());
                    if (exact ? text == wanted : text.StartsWith(wanted, StringComparison.Ordinal)) return;
                }

                await Task.Delay(100);
            }
        });

    private static Task WaitForPathAsync(E2eHarness harness, Deadline deadline, string path) =>
        deadline.BoundAsync($"waiting for {path}", async () =>
        {
            while (new Uri(harness.Page!.Url).AbsolutePath != path) await Task.Delay(100);
        });

    private static async Task<string?> FocusedAsync(E2eHarness harness, Deadline deadline, string attribute)
    {
        var read = () => harness.Page!.EvaluateAsync<string?>("(name) => document.activeElement?.getAttribute(name) ?? null", attribute);
        return await deadline.BoundAsync("reading the focus", async () =>
        {
            // The focus goes back in the effect after the sheet shuts, a frame later.
            for (var attempt = 0; attempt < 20; attempt++)
            {
                var value = await read();
                if (value is not null) return value;
                await Task.Delay(100);
            }

            return await read();
        });
    }

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
