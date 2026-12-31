using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3027's acceptance, in a real browser: the inbox banner above the list,
/// and Sort walking it one todo at a time - Today, Later, Give to someone and
/// Drop, a Skip and an Undo among them - each a change through the queue
/// (HA-2994), until the inbox is clear. A second person, Priya, is on a
/// walled host, as <see cref="PeckRanksTests"/> is, so Give to someone has
/// somebody to give to and the todo given away can be read back as hers.
///
/// <para>Seeded through the API, as <see cref="PeckListTests"/> does. Both cases
/// run at the phone profile on <see cref="DeviceProfile.IPhone14ProChromium"/>,
/// never WebKit's own <see cref="DeviceProfile.IPhone14Pro"/>: this is the one
/// Peck case that signs in on a walled host at that profile, and WebKit never
/// gets past the sign-in here, the same shape of freeze
/// docs/browser-testing.md already names for macOS 14's WebKit build, but on
/// this machine instead. The offline case needs Chromium of its own regardless,
/// since <c>SetOfflineAsync</c> is Chromium's own.</para>
/// </summary>
public class PeckSortTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private static readonly string[] Titles = ["Check the post", "Water the herbs", "File the invoice", "Return the ladder", "Empty the compost"];

    /// <summary>
    /// Runs in the page: a deferred column (a fresh install has none, and Drop needs
    /// one), the list, and its five todos left in the inbox, the first with who asked
    /// and where it came from.
    /// </summary>
    private const string SeedScript = """
        async ([key, titles]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = {};
          for (const title of titles) {
            const body = title === titles[0] ? { title, askedBy: { name: 'Theo' }, source: { kind: 'meeting', quote: 'let’s get these sorted' } } : { title };
            const made = await call('POST', `/api/lists/${key}/todos`, body);
            statuses.push(made.status);
            keys[title] = made.json?.key;
          }
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: whether the inbox banner is there, and what it says.</summary>
    private const string ReadBannerScript = """
        () => {
          const el = document.querySelector('.peck-inbox-banner');
          if (!el) return null;
          return { count: el.querySelector('.peck-inbox-banner-count')?.textContent, text: el.querySelector('.peck-inbox-banner-text')?.textContent };
        }
        """;

    /// <summary>Runs in the page: the Sort card as drawn - the title, the progress line, who asked, where it came from and the quote.</summary>
    private const string ReadCardScript = """
        () => ({
          title: document.querySelector('.peck-sort-title')?.textContent ?? null,
          progress: document.querySelector('.peck-sort-progress')?.textContent ?? null,
          asker: document.querySelector('.peck-sort-meta .peck-avatar-name')?.textContent ?? null,
          source: document.querySelector('.peck-sort-source')?.textContent ?? null,
          cleared: document.querySelector('.peck-list-clear')?.textContent ?? null,
          undo: document.querySelector('.peck-undo-text')?.textContent ?? null,
        })
        """;

    /// <summary>Runs in the page: whether the page scrolls sideways, and the shortest side of each of the four choices.</summary>
    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          const boxes = [...document.querySelectorAll('.peck-sort-choice')].map((el) => el.getBoundingClientRect());
          return { scroll: root.scrollWidth, client: root.clientWidth, shortestSide: Math.min(...boxes.map((b) => Math.min(b.width, b.height))) };
        }
        """;

    /// <summary>Runs in the page: the server's own answer for the list, read fresh, never the phone's copy.</summary>
    private const string ReadHatchScript = """
        async (key) => {
          const response = await fetch(`/api/lists/${key}/full`, { cache: 'no-store' });
          return await response.json();
        }
        """;

    /// <summary>Runs in the page: the owner's own member adds a second person, by id.</summary>
    private const string AddMemberScript = """
        async ([key, personId]) => {
          const response = await fetch(`/api/lists/${key}/members/${personId}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ role: 'member' }),
          });
          return response.status;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ASort_WalksTheInboxOneAtATime_WithASkipAndAnUndo_AtPhoneWidthInLightAndDark()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckSortWalk");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            // Chromium, not WebKit: this is the only Peck case that signs in on a walled
            // host at the phone profile, and WebKit never gets past that sign-in here -
            // the same shape of freeze docs/browser-testing.md already names for macOS
            // 14's WebKit build, but on this machine instead. PeckRanksTests' own walled
            // case takes the same way out, for its second person.
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var alex = await SignedOut.AddPersonAsync(harness, deadline, "Alex", PersonRole.User);
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, alex, "the phone");
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Titles });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var keys = seeded.GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

            var priya = await SignedOut.AddPersonAsync(harness, deadline, "Priya", PersonRole.User);
            Assert.Equal(200, await harness.EvaluateAsync<int>(deadline, "adding Priya", AddMemberScript, new object[] { ListKey, priya.Id.ToString() }));

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            await harness.SetViewportAsync(deadline, 390, 844);

            // The banner says five, in words that never mention the length of the list. The phone's copy may not hold all five when the heading shows, so wait for the count.
            await deadline.BoundAsync("waiting for the banner", () => Assertions.Expect(harness.Page!.Locator(".peck-inbox-banner-count")).ToHaveTextAsync("5"));
            var banner = await harness.EvaluateAsync<JsonElement>(deadline, "reading the banner", ReadBannerScript);
            output.WriteLine($"banner: {banner}");
            Assert.Equal("5", banner.GetProperty("count").GetString());
            Assert.Equal("To sort", banner.GetProperty("text").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sort-1-banner-light")}");

            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sort-2-banner-dark")}");
            await deadline.BoundAsync("restoring light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            await harness.ClickAsync(deadline, ".peck-inbox-banner-button");
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-title");
            var page = harness.Page!;

            async Task<JsonElement> ReadCard() => await harness.EvaluateAsync<JsonElement>(deadline, "reading the card", ReadCardScript);
            Task Press(string name) => deadline.BoundAsync($"pressing {name}", () => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync());

            // The oldest todo shows first, with who asked, where it came from and the quote, and 1 of 5. Skip leaves it and moves on.
            var first = await ReadCard();
            output.WriteLine($"first: {first}");
            Assert.Equal(Titles[0], first.GetProperty("title").GetString());
            Assert.Equal("1 of 5", first.GetProperty("progress").GetString());
            Assert.Equal("Theo", first.GetProperty("asker").GetString());
            Assert.Contains("From a meeting", first.GetProperty("source").GetString());
            Assert.Contains("let’s get these sorted", first.GetProperty("source").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sort-3-first-card")}");

            // The page never scrolls sideways at 390px, and each choice is a thumb tall and wide.
            var fit = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the page", FitScript);
            output.WriteLine($"fit: {fit}");
            Assert.True(fit.GetProperty("scroll").GetInt32() <= fit.GetProperty("client").GetInt32(), $"the page scrolls sideways at 390px: {fit}");
            Assert.True(fit.GetProperty("shortestSide").GetDouble() >= 44, $"a choice is under 44px: {fit}");

            await Press("Skip");

            // Today, Later, Give to someone and Drop, each moving on to the next.
            await deadline.BoundAsync("reading the second card", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[1]));
            await Press("Today");

            await deadline.BoundAsync("reading the third card", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[2]));
            await Press("Later");

            await deadline.BoundAsync("reading the fourth card", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[3]));
            await Press("Give to someone");
            await harness.WaitForVisibleAsync(deadline, ".peck-sheet");
            await deadline.BoundAsync("choosing Priya", () => page.GetByRole(AriaRole.Button, new() { Name = "Priya" }).ClickAsync());

            await deadline.BoundAsync("reading the fifth card", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[4]));
            await Press("Drop");

            // Undo takes the drop back and shows the same todo again.
            await deadline.BoundAsync("reading the undo bar", () => Assertions.Expect(page.Locator(".peck-undo-text")).ToHaveTextAsync($"Dropped: {Titles[4]}"));
            // One read, with no wait before it: the undo bar and the card change in one draw, so a card still showing the todo just dropped is a bug in Sort.
            var afterDrop = await ReadCard();
            Assert.Equal(Titles[0], afterDrop.GetProperty("title").GetString());
            Assert.Equal("5 of 5", afterDrop.GetProperty("progress").GetString());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sort-4-undo-offered")}");

            await Press("Undo");
            await deadline.BoundAsync("reading the fifth card again", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[4]));
            var afterUndo = await ReadCard();
            Assert.Equal("4 of 5", afterUndo.GetProperty("progress").GetString());
            Assert.Null(afterUndo.GetProperty("undo").GetString());

            await Press("Drop");

            // The skipped todo comes back last; Today puts it beside the line, and the walk ends.
            await deadline.BoundAsync("reading the skipped card, last", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(Titles[0]));
            var last = await ReadCard();
            Assert.Equal("5 of 5", last.GetProperty("progress").GetString());
            await Press("Today");

            await deadline.BoundAsync("reading the inbox is clear", () => Assertions.Expect(page.Locator(".peck-list-clear")).ToHaveTextAsync("The inbox is clear."));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sort-5-clear")}");

            await harness.ClickAsync(deadline, "a.peck-button");
            await harness.WaitForVisibleAsync(deadline, Today);
            var noBanner = await harness.EvaluateAsync<JsonElement?>(deadline, "reading the banner, gone", ReadBannerScript);
            Assert.True(noBanner is null || noBanner.Value.ValueKind == JsonValueKind.Null, noBanner.ToString());

            // A reload kicks the sender fresh: the one send a fast run of choices right before
            // leaving Sort can race (HA-2994's own lock, taken `ifAvailable` ahead of a run that
            // has not quite let go) is not this ticket's to fix, and a look back at the list
            // kicks it again anyway, the same as opening Peck does.
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);

            // Hatch has what the walk sent: the rank Today and Later left, the line under the last Today, the given todo in Priya's inbox, and the drop.
            Hatch? full = null;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                full = new(await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, ListKey));
                if (full.StateOf(keys[Titles[3]]) == "open" && full.InInboxOf(keys[Titles[3]]) == true && full.StateOf(keys[Titles[4]]) == "dropped"
                    && full.TodayAfterKey() == keys[Titles[0]] && full.PlacedTitles(Titles).SequenceEqual([Titles[1], Titles[0], Titles[2]])) break;
                await Task.Delay(250);
            }

            output.WriteLine($"hatch: {full!.Raw}");
            var placed = full.PlacedTitles(Titles);
            Assert.Equal([Titles[1], Titles[0], Titles[2]], placed);
            Assert.Equal(keys[Titles[0]], full.TodayAfterKey());
            Assert.Equal("Priya", full.AssigneeNameOf(keys[Titles[3]]));
            Assert.True(full.InInboxOf(keys[Titles[3]]));
            Assert.Equal("dropped", full.StateOf(keys[Titles[4]]));

            // Priya's own inbox has the todo given to her.
            using var priyaClient = await ConnectPersonAsync(harness, deadline, priya, baseUrl);
            var priyaFull = await priyaClient.GetAsync($"/api/lists/{ListKey}/full");
            var priyaJson = JsonSerializer.Deserialize<JsonElement>(await priyaFull.Content.ReadAsStringAsync());
            var priyaInbox = new Hatch(priyaJson);
            Assert.True(priyaInbox.InInboxOf(keys[Titles[3]]));
            Assert.Equal("Priya", priyaInbox.AssigneeNameOf(keys[Titles[3]]));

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
    public async Task WithNoSignal_ASort_WorksTheSameAndTheQueueCatchesUp()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var offlineTitles = new[] { "Sweep the step", "Trim the hedge", "Oil the hinge" };

        var harness = new E2eHarness("PeckSortOffline");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, offlineTitles });
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var keys = seeded.GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);

            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));

            await harness.ClickAsync(deadline, ".peck-inbox-banner-button");
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-title");
            var page = harness.Page!;
            Task Press(string name) => deadline.BoundAsync($"pressing {name}", () => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync());

            await deadline.BoundAsync("reading the first card offline", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(offlineTitles[0]));
            await Press("Today");
            await deadline.BoundAsync("reading the second card offline", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(offlineTitles[1]));
            await Press("Later");
            await deadline.BoundAsync("reading the third card offline", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(offlineTitles[2]));
            await Press("Drop");
            await deadline.BoundAsync("reading the inbox is clear offline", () => Assertions.Expect(page.Locator(".peck-list-clear")).ToHaveTextAsync("The inbox is clear."));

            await harness.ClickAsync(deadline, "a.peck-button");
            await harness.WaitForVisibleAsync(deadline, Today);

            // Each choice is in the queue once: Today's place and line, Later's place and the drop. Offline, nothing drains it, so a choice sent twice is still there to count.
            var queue = await harness.EvaluateAsync<JsonElement>(deadline, "reading the queue", PeckSendsQueueTests.ReadQueueScript);
            output.WriteLine($"queue: {queue}");
            Assert.Equal(4, queue.GetProperty("changes").GetInt32());

            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));

            Hatch? full = null;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                full = new(await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, ListKey));
                if (full.StateOf(keys[offlineTitles[2]]) == "dropped") break;
                await Task.Delay(250);
            }

            output.WriteLine($"hatch, offline then caught up: {full!.Raw}");
            Assert.Equal([offlineTitles[0], offlineTitles[1]], full.PlacedTitles(offlineTitles));
            Assert.Equal(keys[offlineTitles[0]], full.TodayAfterKey());
            Assert.False(full.InInboxOf(keys[offlineTitles[1]]));
            Assert.Equal("dropped", full.StateOf(keys[offlineTitles[2]]));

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
    public async Task AChoiceStillInsideItsUndoWindow_IsSentWhenThePageIsReloaded()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        // HA-3371: Sort holds a choice five seconds for Undo, and a hard load runs no React cleanup, so the held choice used to be dropped.
        var reloadTitles = new[] { "Mend the fence", "Paint the shed" };

        var harness = new E2eHarness("PeckSortReload");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, reloadTitles });
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201, seeded.ToString()));
            var keys = seeded.GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);

            await harness.ClickAsync(deadline, ".peck-inbox-banner-button");
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-title");
            var page = harness.Page!;
            await deadline.BoundAsync("reading the first card", () => Assertions.Expect(page.Locator(".peck-sort-title")).ToHaveTextAsync(reloadTitles[0]));

            // Press Today, see the undo bar (the choice is held), and load the page again at once, inside the five seconds.
            await deadline.BoundAsync("pressing Today", () => page.GetByRole(AriaRole.Button, new() { Name = "Today", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-undo-text");
            await deadline.BoundAsync("reloading inside the undo window", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-sort-masthead");

            Hatch? full = null;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                full = new(await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch", ReadHatchScript, ListKey));
                if (full.InInboxOf(keys[reloadTitles[0]]) == false) break;
                await Task.Delay(250);
            }

            output.WriteLine($"hatch, after a reload inside the window: {full!.Raw}");
            Assert.False(full.InInboxOf(keys[reloadTitles[0]]), "the choice held for Undo was dropped by the reload and the todo is still in the inbox");
            Assert.Equal([reloadTitles[0]], full.PlacedTitles(reloadTitles));
            Assert.True(full.InInboxOf(keys[reloadTitles[1]]));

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

    /// <summary>A second person's own HttpClient, holding the cookie of a grant of its own, as a second browser would.</summary>
    private static async Task<HttpClient> ConnectPersonAsync(E2eHarness harness, Deadline deadline, EfPerson person, string baseUrl)
    {
        var token = await deadline.BoundAsync($"redeeming {person.Name}'s grant", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var invite = await auth.CreateInviteAsync(person.Name, person.Id, isBootstrap: false, CancellationToken.None);
            var redeemed = await auth.RedeemAsync(invite.Code, person.Name.ToLowerInvariant(), "peck-sort-test", null, CancellationToken.None);
            Assert.True(redeemed.Succeeded, $"redeeming a grant for {person.Name}: {redeemed.Error}");
            return redeemed.Token!;
        });

        var cookie = harness.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
        var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
        client.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
        client.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");
        return client;
    }

    /// <summary>Hatch's own whole-list answer, read fresh - never the phone's copy - with the few readings these cases need.</summary>
    private sealed class Hatch(JsonElement json)
    {
        public JsonElement Raw { get; } = json;

        private JsonElement? TodoNamed(string key)
        {
            if (Raw.ValueKind == JsonValueKind.Undefined) return null;
            foreach (var todo in Raw.GetProperty("open").EnumerateArray().Concat(Raw.GetProperty("closed").EnumerateArray()))
                if (todo.GetProperty("key").GetString() == key)
                    return todo;
            return null;
        }

        public string? StateOf(string key) => TodoNamed(key)?.GetProperty("state").GetString();

        public bool? InInboxOf(string key) => TodoNamed(key)?.GetProperty("inInbox").GetBoolean();

        public string? AssigneeNameOf(string key)
        {
            var assignee = TodoNamed(key)?.GetProperty("assignee");
            return assignee is { ValueKind: JsonValueKind.Object } some ? some.GetProperty("name").GetString() : null;
        }

        public string? TodayAfterKey() => Raw.ValueKind == JsonValueKind.Undefined ? null : Raw.GetProperty("todayAfterKey").ValueKind == JsonValueKind.Null ? null : Raw.GetProperty("todayAfterKey").GetString();

        /// <summary>The placed, open todos among `titles`, in Hatch's own rank order.</summary>
        public List<string> PlacedTitles(IReadOnlyList<string> titles)
        {
            if (Raw.ValueKind == JsonValueKind.Undefined) return [];
            return Raw.GetProperty("open").EnumerateArray()
                .Where(t => !t.GetProperty("inInbox").GetBoolean() && titles.Contains(t.GetProperty("title").GetString()))
                .Select(t => t.GetProperty("title").GetString()!)
                .ToList();
        }
    }
}
