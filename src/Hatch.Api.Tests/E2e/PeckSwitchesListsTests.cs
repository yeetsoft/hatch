using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3023's acceptance, in a real browser: <c>/peck/</c> opens the first list
/// by name, then the last one used; the list's name in the masthead opens a
/// switcher of every list with its count; choosing one opens it; the list's
/// people sit at the masthead's right; and a long name shortens with an
/// ellipsis at 390px, light and dark, before anything overflows. The same
/// change of list is made with no signal. Seeded through the API, as
/// <see cref="PeckListTests"/> does. Chromium on the
/// <see cref="DeviceProfile.IPhone14ProChromium"/> profile, since the offline
/// check needs Chromium's own switch. The wall is off, so the person is the
/// one at the machine.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckSwitchesListsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>How long a change of list may take to reach its address before the case fails, saying what it saw.</summary>
    private const int ListSwitchMs = 10_000;

    private const string FirstKey = "ALLO";

    private const string FirstName = "Allotment";

    private const string SecondKey = "SWAP";

    private const string SecondName = "The Wednesday Evening Seed Swap and Garden Tidy-Up Committee Planning Notes";

    private const string PersonName = "Mary Maple";

    private static readonly string Name = $".peck-name:text-is(\"{PersonName}\")";

    private const string Trigger = "button.peck-list-switcher";

    private const string TriggerName = ".peck-list-switcher-name";

    private const string OpenSheet = "dialog.peck-sheet[open]";

    private const string Rows = "dialog.peck-sheet[open] .peck-switcher-row";

    /// <summary>Runs in the page: two lists through the API, the second with more people than the masthead shows. Answers every status.</summary>
    private const string SeedScript = """
        async ([firstKey, firstName, secondKey, secondName, personIds]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify(body ?? {}),
            });
            return response.status;
          };
          const makeTodo = async (key, title) => {
            const response = await fetch(`/api/lists/${key}/todos`, {
              method: 'POST',
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify({ title }),
            });
            return (await response.json()).key;
          };

          const statuses = [];
          statuses.push(await call('POST', '/api/lists', { key: firstKey, name: firstName }));
          statuses.push(await call('POST', '/api/lists', { key: secondKey, name: secondName }));

          // The first list: two placed todos, the line under the first, so one is to go.
          const a = await makeTodo(firstKey, 'Buy seed');
          const b = await makeTodo(firstKey, 'Water plants');
          statuses.push(await call('PUT', `/api/todos/${a}/place`));
          statuses.push(await call('PUT', `/api/todos/${b}/place`));
          statuses.push(await call('PUT', `/api/lists/${firstKey}/today`, { afterKey: a }));

          // The second: one placed todo and no line, so none is to go.
          const c = await makeTodo(secondKey, 'Book the hall');
          statuses.push(await call('PUT', `/api/todos/${c}/place`));

          for (const id of personIds) statuses.push(await call('PUT', `/api/lists/${secondKey}/members/${id}`, { role: 'member' }));
          return statuses;
        }
        """;

    /// <summary>Runs in the page: the switcher's rows as drawn, and which one is marked as the open list.</summary>
    private const string ReadRowsScript = """
        () => [...document.querySelectorAll('dialog.peck-sheet[open] .peck-switcher-row')].map((row) => ({
          name: row.querySelector('.peck-switcher-row-name')?.textContent ?? null,
          count: row.querySelector('.peck-switcher-row-count')?.textContent ?? null,
          current: row.getAttribute('aria-current'),
          href: row.getAttribute('href'),
        }))
        """;

    /// <summary>Runs in the page: whether the name was cut with an ellipsis, whether anything spills sideways, and where the name ends against the people.</summary>
    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          const name = document.querySelector('.peck-list-switcher-name');
          const trigger = document.querySelector('.peck-list-switcher');
          const people = document.querySelector('.peck-list-people');
          const masthead = document.querySelector('.peck-list-masthead');
          return {
            scroll: root.scrollWidth,
            client: root.clientWidth,
            nameScroll: name.scrollWidth,
            nameClient: name.clientWidth,
            nameHeight: name.getBoundingClientRect().height,
            triggerRight: trigger.getBoundingClientRect().right,
            peopleLeft: people.getBoundingClientRect().left,
            peopleRight: people.getBoundingClientRect().right,
            mastheadRight: masthead.getBoundingClientRect().right,
            avatars: people.querySelectorAll('.peck-avatar').length,
            more: people.querySelector('.peck-list-people-more')?.textContent ?? null,
            label: people.getAttribute('aria-label'),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_SwitchesBetweenListsAndOpensTheLastOne()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckSwitchesLists");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            // Mary, and four neighbours to share the second list with. Enrolling anybody asks every browser who it is, so she signs in.
            var mary = await SignedOut.AddPersonAsync(harness, deadline, PersonName, PersonRole.User);
            var neighbours = new List<string>();
            foreach (var n in Enumerable.Range(1, 4))
                neighbours.Add((await SignedOut.AddPersonAsync(harness, deadline, $"Neighbour {n}", PersonRole.User)).Id.ToString());
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, mary, "the phone");

            // A phone in no list says so, and the person's own avatar is still there to sign out with.
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, ".peck-card p:text-is(\"You're not in a list yet.\")");
            await harness.WaitForVisibleAsync(deadline, Name);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making two lists", SeedScript, new object[] { FirstKey, FirstName, SecondKey, SecondName, neighbours });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));

            // None used yet: the first list by name.
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(FirstName, await NameAsync(harness, deadline));
            await harness.WaitForVisibleAsync(deadline, Peck.ListHeading);

            // The switcher: shut, then open, with every list and its count, the open one marked.
            Assert.Equal("false", await harness.Page!.Locator(Trigger).GetAttributeAsync("aria-expanded"));
            await OpenSwitcherAsync(harness, deadline, expectedRows: 2);
            Assert.Equal("true", await harness.Page!.Locator(Trigger).GetAttributeAsync("aria-expanded"));
            var rows = await ReadRowsAsync(harness, deadline);
            Assert.Equal([FirstName, SecondName], rows.Select(r => r.GetProperty("name").GetString()).ToArray());
            Assert.Equal(["1 to go", "0 to go"], rows.Select(r => r.GetProperty("count").GetString()).ToArray());
            Assert.Equal(["page", null], rows.Select(r => r.GetProperty("current").GetString()).ToArray());
            Assert.Equal([$"/peck/lists/{FirstKey}", $"/peck/lists/{SecondKey}"], rows.Select(r => r.GetProperty("href").GetString()).ToArray());

            // Escape shuts it, and the focus goes back to the name.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);
            await deadline.BoundAsync("waiting for the trigger to say shut", () => Assertions.Expect(harness.Page!.Locator(Trigger)).ToHaveAttributeAsync("aria-expanded", "false"));
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "reading the focus", "() => document.activeElement?.classList.contains('peck-list-switcher') === true"),
                "the focus did not go back to the list's name");

            // The same by keyboard: Enter opens it, Escape shuts it.
            await deadline.BoundAsync("focusing the name", () => harness.Page!.Locator(Trigger).FocusAsync());
            await harness.PressKeyAsync(deadline, "Enter");
            await harness.WaitForVisibleAsync(deadline, OpenSheet);
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            // A tap outside shuts it too.
            await OpenSwitcherAsync(harness, deadline, expectedRows: 2);
            await deadline.BoundAsync("tapping outside", () => harness.Page!.Mouse.ClickAsync(2, 2));
            await harness.WaitForHiddenAsync(deadline, OpenSheet);

            // Choosing the other list opens it, and it becomes the last one used.
            await OpenSwitcherAsync(harness, deadline, expectedRows: 2);
            await deadline.BoundAsync("choosing the second list", () => harness.Page!.Locator(Rows).Nth(1).ClickAsync());
            await WaitForListAsync(harness, deadline, SecondKey);
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(SecondName, await NameAsync(harness, deadline));

            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(SecondName, await NameAsync(harness, deadline));
            await deadline.BoundAsync("reloading /peck/", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(SecondName, await NameAsync(harness, deadline));

            // At 390px the long name shortens before anything wraps or overflows, with the people at its right.
            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "at 390px, light");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-switcher-masthead-dark")}");
            await OpenSwitcherAsync(harness, deadline, expectedRows: 2);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-switcher-open-dark")}");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-switcher-masthead-light")}");
            await OpenSwitcherAsync(harness, deadline, expectedRows: 2);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-switcher-open-light")}");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, OpenSheet);
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // No signal at all: Peck opens the last list, and the switcher still has every list and changes list.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(SecondName, await NameAsync(harness, deadline));
            await OpenSwitcherAsync(harness, deadline, expectedRows: 2);
            await deadline.BoundAsync("choosing the first list with no signal", () => harness.Page!.Locator(Rows).First.ClickAsync());
            await WaitForListAsync(harness, deadline, FirstKey);
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(FirstName, await NameAsync(harness, deadline));
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Trigger);
            Assert.Equal(FirstName, await NameAsync(harness, deadline));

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
    /// Waits for the page to be at <paramref name="key"/>'s address, polling it with no wait for "load": a row is a plain
    /// link, so this is a new page from the worker, and Playwright can miss its "load" and wait for it for ever. A page
    /// that does not get there fails in seconds, saying where it is, how far it loaded and which list it shows.
    /// </summary>
    private static async Task WaitForListAsync(E2eHarness harness, Deadline deadline, string key)
    {
        var page = harness.Page!;
        try
        {
            await deadline.BoundAsync(
                $"waiting for the list {key}",
                () => Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex($"/peck/lists/{key}$"), new() { Timeout = ListSwitchMs }));
        }
        catch (Exception e) when (e is not DeadlineExceededException)
        {
            string seen;
            try
            {
                var state = await page.EvaluateAsync<JsonElement>(
                    "() => ({ readyState: document.readyState, name: document.querySelector('.peck-list-switcher-name')?.textContent ?? null })")
                    .WaitAsync(TimeSpan.FromSeconds(5));
                seen = $"document.readyState {state.GetProperty("readyState")}, the masthead's list {state.GetProperty("name")}";
            }
            catch (Exception read)
            {
                seen = $"its state could not be read ({read.GetType().Name})";
            }

            throw new Xunit.Sdk.XunitException($"the page did not reach /peck/lists/{key} in {ListSwitchMs / 1000} s: it is at {page.Url}, {seen}.", e);
        }
    }

    private static Task<string> NameAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateOnAsync<string>(deadline, "reading the list's name", TriggerName, "el => el.textContent");

    /// <summary>Presses the name, then waits for the sheet to hold <paramref name="expectedRows"/> lists: it fills as the phone's copy does.</summary>
    private static async Task OpenSwitcherAsync(E2eHarness harness, Deadline deadline, int expectedRows)
    {
        await harness.ClickAsync(deadline, Trigger);
        await harness.WaitForVisibleAsync(deadline, OpenSheet);
        await deadline.BoundAsync(
            "waiting for every list in the switcher",
            () => Assertions.Expect(harness.Page!.Locator(Rows)).ToHaveCountAsync(expectedRows));
    }

    private static async Task<JsonElement[]> ReadRowsAsync(E2eHarness harness, Deadline deadline) =>
        (await harness.EvaluateAsync<JsonElement>(deadline, "reading the switcher", ReadRowsScript)).EnumerateArray().ToArray();

    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the masthead {when}", FitScript);
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read.GetProperty("scroll")}px in a {read.GetProperty("client")}px window");
        Assert.True(
            read.GetProperty("nameScroll").GetInt32() > read.GetProperty("nameClient").GetInt32(),
            $"the long name was not shortened {when}: {read.GetProperty("nameScroll")}px of text in {read.GetProperty("nameClient")}px");
        Assert.True(read.GetProperty("nameHeight").GetDouble() < 24, $"the name wrapped {when}: {read.GetProperty("nameHeight")}px tall");
        Assert.True(
            read.GetProperty("triggerRight").GetDouble() <= read.GetProperty("peopleLeft").GetDouble() + 0.5,
            $"the name runs into the people {when}: it ends at {read.GetProperty("triggerRight")}, they start at {read.GetProperty("peopleLeft")}");
        Assert.True(
            read.GetProperty("peopleRight").GetDouble() <= read.GetProperty("mastheadRight").GetDouble() + 0.5,
            $"the people spill past the masthead {when}");

        // Own avatar and two more, and a count for the other two of five.
        Assert.Equal(3, read.GetProperty("avatars").GetInt32());
        Assert.Equal("+2", read.GetProperty("more").GetString());
        Assert.StartsWith($"People in this list: {PersonName}, ", read.GetProperty("label").GetString());
    }
}
