using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3031's acceptance, in a real browser: a person in no list makes one from the screen that says so,
/// with a key suggested from the name; it opens at once, empty, as the last list used; its owner adds a second
/// person from the people Hatch lists, who signs in and sees it, and removes them again, when it is gone for
/// them. A person who is not the owner sees the same sheet with nothing to press. With no signal "New list"
/// and the people's controls say they need signal. At 390px, light and dark. Chromium on the
/// <see cref="DeviceProfile.IPhone14ProChromium"/> profile, since the offline check needs Chromium's own
/// switch. The wall is up, so each person signs in, as <see cref="PeckChoosesAClashTests"/> does.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckMakesAListTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 240;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string MaryName = "Mary Maple";

    private const string TheoName = "Theo Linden";

    private const string ListName = "Weekend Projects";

    private const string SuggestedKey = "WP";

    private const string ListKey = "WKND";

    private const string Sheet = "dialog.peck-sheet[open]";

    private const string NoListCard = ".peck-card p:text-is(\"You're not in a list yet.\")";

    private const string NewListInCard = ".peck-card button.peck-button:text-is(\"New list\")";

    private const string Switcher = "button.peck-list-switcher";

    private const string NameField = "dialog.peck-sheet[open] input[name=name]";

    private const string KeyField = "dialog.peck-sheet[open] input[name=key]";

    private const string MakeButton = "dialog.peck-sheet[open] button[type=submit]";

    private const string AddMark = "button.peck-list-others--add";

    private const string OthersButton = "button.peck-list-others";

    private const string SearchField = "dialog.peck-sheet[open] input[name=person]";

    private const string PeopleRows = "dialog.peck-sheet[open] .peck-people-rows .peck-people-row";

    /// <summary>Runs in the page: whether the focus is inside the open sheet, after some Tab presses.</summary>
    private const string FocusInSheetScript = """
        () => document.activeElement?.closest('dialog.peck-sheet[open]') !== null
        """;

    /// <summary>Runs in the page: whether anything spills sideways, and how tall each thing to press in the open sheet is.</summary>
    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          const sheet = document.querySelector('dialog.peck-sheet[open]');
          const masthead = document.querySelector('header.peck-masthead');
          const people = document.querySelector('.peck-list-people');
          const pressable = sheet ? [...sheet.querySelectorAll('button, input')].map((el) => el.getBoundingClientRect().height) : [];
          return {
            scroll: root.scrollWidth,
            client: root.clientWidth,
            sheetScroll: sheet?.scrollWidth ?? 0,
            sheetClient: sheet?.clientWidth ?? 0,
            shortest: pressable.length ? Math.min(...pressable) : 0,
            peopleRight: people?.getBoundingClientRect().right ?? 0,
            mastheadRight: masthead?.getBoundingClientRect().right ?? 0,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_MakesAListAndItsOwnerAddsAndRemovesAPerson()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckMakesAList");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await SignedOut.AddPersonAsync(harness, deadline, MaryName, PersonRole.User);
            var theo = await SignedOut.AddPersonAsync(harness, deadline, TheoName, PersonRole.User);

            // Mary is in no list, and the screen that says so has a button to make one.
            await SignInAsync(harness, deadline, baseUrl, mary);
            await harness.WaitForVisibleAsync(deadline, NoListCard);
            await harness.WaitForVisibleAsync(deadline, NewListInCard);

            // With no signal the button still opens the form, which says it needs signal and does nothing else.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await harness.ClickAsync(deadline, NewListInCard);
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} :text-is(\"Making a list needs signal.\")");
            await deadline.BoundAsync("waiting for Make list to be disabled", () => Assertions.Expect(harness.Page!.Locator(MakeButton)).ToBeDisabledAsync());
            await AssertFocusStaysInSheetAsync(harness, deadline, "the form with no signal");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Sheet);
            await deadline.BoundAsync("going back online", () => harness.Page!.Context.SetOfflineAsync(false));

            // With signal: the key is suggested from the name, until the person types in it.
            await harness.ClickAsync(deadline, NewListInCard);
            await harness.WaitForVisibleAsync(deadline, Sheet);
            await harness.WaitForFunctionAsync(deadline, "waiting for the focus: the focus did not go to the name field", "() => document.activeElement?.getAttribute('name') === 'name'");
            await AssertFocusStaysInSheetAsync(harness, deadline, "the form");
            await FillAsync(harness, deadline, NameField, ListName);
            await deadline.BoundAsync("waiting for the suggested key", () => Assertions.Expect(harness.Page!.Locator(KeyField)).ToHaveValueAsync(SuggestedKey));
            await FillAsync(harness, deadline, KeyField, "9X");
            await FillAsync(harness, deadline, NameField, ListName + " Two");
            await deadline.BoundAsync("waiting for the key to stay as typed", () => Assertions.Expect(harness.Page!.Locator(KeyField)).ToHaveValueAsync("9X"));

            // Hatch's own sentence shows beside the key it refuses.
            await FillAsync(harness, deadline, NameField, ListName);
            await harness.ClickAsync(deadline, MakeButton);
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} .peck-field-error:has-text(\"a list key is two to six letters or digits\")");
            await deadline.BoundAsync("waiting for the key to be marked", () => Assertions.Expect(harness.Page!.Locator(KeyField)).ToHaveAttributeAsync("aria-invalid", "true"));

            // A good key makes the list, and it opens at once, empty, with Mary as its owner.
            await FillAsync(harness, deadline, KeyField, ListKey);
            await harness.ClickAsync(deadline, MakeButton);
            await deadline.BoundAsync("waiting for the new list", () => harness.Page!.WaitForURLAsync($"**/peck/lists/{ListKey}"));
            await harness.WaitForVisibleAsync(deadline, Switcher);
            Assert.Equal(ListName, await harness.EvaluateOnAsync<string>(deadline, "reading the list's name", ".peck-list-switcher-name", "el => el.textContent"));
            await harness.WaitForVisibleAsync(deadline, ".peck-list-clear");
            await harness.WaitForVisibleAsync(deadline, AddMark);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-alone-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-alone-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // It is the last list used.
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Switcher);
            Assert.Equal(ListName, await harness.EvaluateOnAsync<string>(deadline, "reading the list's name", ".peck-list-switcher-name", "el => el.textContent"));

            // The switcher has New list at its foot, and gives the focus back when it is shut.
            await harness.ClickAsync(deadline, Switcher);
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} .peck-sheet-actions button:text-is(\"New list\")");
            await harness.ClickAsync(deadline, $"{Sheet} .peck-sheet-actions button:text-is(\"New list\")");
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} input[name=name]");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Sheet);
            await harness.WaitForFunctionAsync(deadline, "waiting for the focus: the focus did not go back to the list's name", "() => document.activeElement?.classList.contains('peck-list-switcher') === true");

            // The dashed plus opens the sheet of the list's people: Mary alone, and the owner.
            await harness.ClickAsync(deadline, AddMark);
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} p:text-is(\"{MaryName} owns this list.\")");
            await deadline.BoundAsync("waiting for one person", () => Assertions.Expect(harness.Page!.Locator(PeopleRows)).ToHaveCountAsync(1));
            Assert.Equal(0, await harness.Page!.Locator($"{Sheet} .peck-people-row button").CountAsync());
            await harness.WaitForFunctionAsync(deadline, "waiting for the focus: the focus did not go to the search field", "() => document.activeElement?.getAttribute('name') === 'person'");
            await AssertFocusStaysInSheetAsync(harness, deadline, "the people sheet");

            // Only people are offered, found by part of a name, and with no signal the controls say so.
            await FillAsync(harness, deadline, SearchField, "linden");
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} button[aria-label=\"Add {TheoName}\"]");
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} :text-is(\"Changing people needs signal.\")");
            await deadline.BoundAsync("waiting for Add to be disabled", () => Assertions.Expect(harness.Page!.Locator($"{Sheet} button[aria-label=\"Add {TheoName}\"]")).ToBeDisabledAsync());
            await deadline.BoundAsync("going back online", () => harness.Page!.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("waiting for Add to be enabled", () => Assertions.Expect(harness.Page!.Locator($"{Sheet} button[aria-label=\"Add {TheoName}\"]")).ToBeEnabledAsync());

            // Adding him brings him into the list.
            await harness.ClickAsync(deadline, $"{Sheet} button[aria-label=\"Add {TheoName}\"]");
            await deadline.BoundAsync("waiting for both people", () => Assertions.Expect(harness.Page!.Locator(PeopleRows)).ToHaveCountAsync(2));
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} button[aria-label=\"Remove {TheoName}\"]");
            Assert.Equal(0, await harness.Page!.Locator($"{Sheet} button[aria-label=\"Remove {MaryName}\"]").CountAsync());

            // At 390px, light and dark, nothing spills and everything to press is a thumb tall.
            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "the people sheet at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-people-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "the people sheet at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-people-dark")}");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Sheet);
            await harness.WaitForFunctionAsync(deadline, "waiting for the focus: the focus did not go back to the people", "() => document.activeElement?.classList.contains('peck-list-others') === true");
            await AssertFitsAsync(harness, deadline, "the masthead at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-masthead-dark")}");
            await harness.ClickAsync(deadline, Switcher);
            await harness.ClickAsync(deadline, $"{Sheet} .peck-sheet-actions button:text-is(\"New list\")");
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} input[name=name]");
            await FillAsync(harness, deadline, NameField, "Books");
            await AssertFitsAsync(harness, deadline, "the form at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-new-list-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await AssertFitsAsync(harness, deadline, "the form at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-new-list-light")}");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Sheet);
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // Theo signs in on his own phone and sees the list; he can see who is in it and change nothing.
            await SignInAsync(harness, deadline, baseUrl, theo);
            await harness.WaitForVisibleAsync(deadline, Switcher);
            Assert.Equal(ListName, await harness.EvaluateOnAsync<string>(deadline, "reading the list's name", ".peck-list-switcher-name", "el => el.textContent"));
            await harness.ClickAsync(deadline, OthersButton);
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} p:text-is(\"{MaryName} owns this list.\")");
            await deadline.BoundAsync("waiting for both people", () => Assertions.Expect(harness.Page!.Locator(PeopleRows)).ToHaveCountAsync(2));
            Assert.Equal(0, await harness.Page!.Locator($"{Sheet} .peck-people-row button").CountAsync());
            Assert.Equal(0, await harness.Page!.Locator($"{Sheet} input[name=person]").CountAsync());
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Sheet);

            // Mary removes him; the list is then gone for him.
            await SignInAsync(harness, deadline, baseUrl, mary);
            await harness.WaitForVisibleAsync(deadline, Switcher);
            await harness.ClickAsync(deadline, OthersButton);
            await harness.WaitForVisibleAsync(deadline, $"{Sheet} button[aria-label=\"Remove {TheoName}\"]");
            await harness.ClickAsync(deadline, $"{Sheet} button[aria-label=\"Remove {TheoName}\"]");
            await deadline.BoundAsync("waiting for one person", () => Assertions.Expect(harness.Page!.Locator(PeopleRows)).ToHaveCountAsync(1));
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Sheet);
            await harness.WaitForVisibleAsync(deadline, AddMark);

            await SignInAsync(harness, deadline, baseUrl, theo);
            await harness.WaitForVisibleAsync(deadline, NoListCard);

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

    /// <summary>A fresh phone: a new context, the person signed in on it, and Peck open at <c>/peck/</c>.</summary>
    private static async Task SignInAsync(E2eHarness harness, Deadline deadline, string baseUrl, EfPerson person)
    {
        await harness.OpenAsync(deadline, baseUrl, "/auth/");
        await SignedOut.SignInAsync(harness, deadline, person, "the phone");
        await harness.GoToAsync(deadline, "/peck/");
    }

    private static Task FillAsync(E2eHarness harness, Deadline deadline, string selector, string text) =>
        deadline.BoundAsync($"typing {text}", () => harness.Page!.Locator(selector).FillAsync(text));

    /// <summary>Tab goes round the open sheet and never out of it.</summary>
    private static async Task AssertFocusStaysInSheetAsync(E2eHarness harness, Deadline deadline, string which)
    {
        for (var i = 0; i < 8; i++)
        {
            await harness.PressKeyAsync(deadline, "Tab");
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the focus", FocusInSheetScript),
                $"the focus left {which} after {i + 1} Tab presses");
        }
    }

    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {when}", FitScript);
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways in {when}: {read}");
        Assert.True(
            read.GetProperty("sheetScroll").GetInt32() <= read.GetProperty("sheetClient").GetInt32(),
            $"the sheet scrolls sideways in {when}: {read}");
        Assert.True(
            read.GetProperty("peopleRight").GetDouble() <= read.GetProperty("mastheadRight").GetDouble() + 0.5,
            $"the people spill past the masthead in {when}: {read}");
        // Close, the fields and the buttons are all a thumb tall, give or take the sub-pixel.
        var shortest = read.GetProperty("shortest").GetDouble();
        Assert.True(shortest == 0 || shortest >= 43.5, $"something to press is {shortest}px tall in {when}");
    }
}
