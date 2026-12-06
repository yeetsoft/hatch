using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3060 point 16, in a real browser: two different people rename one todo, and the person who was
/// offline sees both names and keeps the one they tap. Mary renames a todo on her phone with no signal;
/// Sam renames the same todo on the server meanwhile. With signal back, the strip says one needs her,
/// the sheet shows both names with their times, and tapping Yours keeps hers and says so. Five seconds
/// later Hatch holds Mary's title and the todo carries one comment naming Sam's title as not kept.
/// A key cannot be the second caller, since every list is a person's, so Sam is a second person on a
/// walled host, as <see cref="PeckSignedOutTests"/> does it. Chromium at the phone's width only, as
/// <see cref="PeckStripTests"/> explains.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckChoosesAClashTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string OtherName = "Sam";

    private const string SamsTitle = "Buy seed corn";

    private const string Strip = ".peck-strip";

    private const string Sheet = "dialog.peck-sheet";

    private const string OpenSheetTitle = "dialog.peck-sheet[open] h2:text-is(\"Needs you\")";

    private const string Card = ".peck-clash-card";

    private static readonly string Name = $".peck-name:text-is(\"{PersonName}\")";

    /// <summary>Runs in the page: Mary adds a person to the list she made, answering the status.</summary>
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

    /// <summary>Runs in the page: how wide the page and the open sheet are, against the window.</summary>
    private const string WidthsScript = """
        () => {
          const sheet = document.querySelector('dialog.peck-sheet[open]');
          return {
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
            sheetScroll: sheet ? sheet.scrollWidth : 0,
            sheetClient: sheet ? sheet.clientWidth : 0,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ShowsBothSidesOfAClashMadeByTwoPeople_AndKeepsTheOneThePersonTaps()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckChoosesAClash");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        using var sam = new HttpClient();
        try
        {
            var profile = DeviceProfile.IPhone14ProChromium;
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await SignedOut.AddPersonAsync(harness, deadline, PersonName, PersonRole.User);
            var other = await SignedOut.AddPersonAsync(harness, deadline, OtherName, PersonRole.User);

            // Mary signs in on her phone and opens Peck.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, mary, "the phone");
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Peck.Heading);
            await harness.WaitForVisibleAsync(deadline, Name);

            // She makes a list and a todo, and her phone keeps them.
            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", Peck.SeedScript, new[] { Peck.ListKey, Peck.SeededTitle });
            Assert.Equal(201, seeded.GetProperty("list").GetInt32());
            Assert.Equal(201, seeded.GetProperty("todo").GetInt32());

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Name);
            await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
                Peck.Titles(list, "open").SequenceEqual([Peck.SeededTitle]));

            var before = await Peck.ReadListAsync(harness, deadline);
            var seededTodo = before.GetProperty("open").EnumerateArray().Single();
            var seededKey = seededTodo.GetProperty("key").GetString()!;
            var madeFrom = DateTimeOffset.Parse(seededTodo.GetProperty("createdAt").GetString()!).ToUnixTimeMilliseconds();
            output.WriteLine($"seeded todo {seededKey} created {seededTodo.GetProperty("createdAt")} (unix ms {madeFrom})");

            // Mary adds Sam to her list.
            var added = await harness.EvaluateAsync<int>(deadline, "adding Sam to the list", AddMemberScript, new[] { Peck.ListKey, other.Id.ToString() });
            Assert.Equal(200, added);

            // Sam's own client: a second person, with his own grant.
            await ConnectSamAsync(harness, deadline, sam, baseUrl, other);

            // Mary loses signal, and renames the todo on her phone.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("waiting for the clock to pass her change", async () =>
            {
                while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() <= madeFrom + 3_000) await Task.Delay(100);
            });
            var rows = new object[]
            {
                new
                {
                    id = Guid.NewGuid().ToString(), madeAt = madeFrom + 2_000, list = Peck.ListKey, kind = "edit", todo = seededKey,
                    fields = new { title = new { was = Peck.SeededTitle, to = Peck.EditedTitle } },
                },
            };
            Assert.Equal(1, await harness.EvaluateAsync<int>(deadline, "leaving her rename in the queue", Peck.QueueScript, rows));

            // Sam renames the same todo on the server, later than Mary did.
            await deadline.BoundAsync("Sam renaming the todo", async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/issues/{seededKey}")
                {
                    Content = JsonContent.Create(new { title = SamsTitle }),
                };
                var response = await sam.SendAsync(request);
                Assert.True(response.IsSuccessStatusCode, $"Sam renaming the todo answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            });

            // Peck opens from its kept files with the rename still waiting.
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Peck.ListHeading);
            await WaitForStripAsync(harness, deadline, "No signal. Everything still works. 1 saved", exact: true);

            // Signal returns: the rename is sent, clashes, and is set aside.
            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));
            var said = await WaitForStripAsync(harness, deadline, "One needs you.", exact: false);
            output.WriteLine($"strip: {said}");

            // The sheet shows both names, each with its own time.
            if (await deadline.BoundAsync("checking the sheet", () => harness.Page!.Locator($"{Sheet}[open]").CountAsync()) == 0)
                await harness.ClickAsync(deadline, Strip);
            await harness.WaitForVisibleAsync(deadline, OpenSheetTitle);

            var heading = await deadline.BoundAsync("reading the heading", () => harness.Page!.Locator(".peck-clash h3").First.InnerTextAsync());
            Assert.Equal($"You and {OtherName} both renamed", Collapse(heading));

            var cards = harness.Page!.Locator(Card);
            Assert.Equal(2, await deadline.BoundAsync("counting the cards", () => cards.CountAsync()));
            var yours = await ReadCardAsync(deadline, cards.Nth(0));
            var theirs = await ReadCardAsync(deadline, cards.Nth(1));
            output.WriteLine($"cards: {yours} | {theirs}");
            Assert.Matches(@"^Yours · \d{2}:\d{2}, offline$", yours.Whose);
            Assert.Equal(Peck.EditedTitle, yours.Value);
            Assert.Matches($@"^{OtherName}’s · \d{{2}}:\d{{2}}$", theirs.Whose);
            Assert.Equal(SamsTitle, theirs.Value);

            // At the phone's width, in light and dark: nothing scrolls sideways and a card is a thumb's size.
            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, cards, "light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clash-sheet")}");

            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, cards, "dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clash-sheet-dark")}");

            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // Mary taps Yours: it says so, with a way back.
            await deadline.BoundAsync("tapping Yours", () => cards.Nth(0).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-clash-kept");
            var kept = Collapse(await deadline.BoundAsync("reading what was kept", () => harness.Page!.Locator(".peck-clash-kept").First.InnerTextAsync()));
            Assert.Contains("Kept yours.", kept);
            Assert.Contains("Undo", await deadline.BoundAsync("reading the buttons", () => harness.Page!.Locator(".peck-clash-kept button").AllTextContentsAsync()));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clash-kept")}");

            // Five seconds later, for real, Hatch holds Mary's title.
            await deadline.BoundAsync("waiting for Hatch to hold Mary's title", async () =>
            {
                while (true)
                {
                    var list = await Peck.ReadListAsync(harness, deadline);
                    var title = list.GetProperty("open").EnumerateArray().Single().GetProperty("title").GetString();
                    if (title == Peck.EditedTitle) return;

                    await Task.Delay(500);
                }
            });

            // Nothing is left to decide: the strip goes, and nothing waits or sits aside.
            await harness.WaitForHiddenAsync(deadline, Strip);
            var queue = await harness.Page!.EvaluateAsync<JsonElement>(Peck.ReadQueueScript);
            Assert.Equal(0, queue.GetProperty("changes").GetInt32());
            Assert.Equal(0, queue.GetProperty("aside").GetArrayLength());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clash-done")}");

            // The todo has one comment, naming Sam's title as not kept.
            var comments = await deadline.BoundAsync("reading the comments", async () =>
            {
                var listed = await sam.GetFromJsonAsync<JsonElement>($"/api/issues/{seededKey}/comments");
                // The API keeps references, so a list may arrive as { "$id": ..., "$values": [...] }.
                var values = listed.ValueKind == JsonValueKind.Object && listed.TryGetProperty("$values", out var inner) ? inner : listed;
                return values.EnumerateArray().ToList();
            });
            output.WriteLine($"comments: {string.Join(" | ", comments)}");
            var comment = Assert.Single(comments);
            Assert.Matches(
                $@"^{OtherName}'s title, set \d{{1,2}} \w{{3}} \d{{4}} at \d{{2}}:\d{{2}} UTC, was not kept:\n\n{SamsTitle}$",
                comment.GetProperty("body").GetString());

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

    /// <summary>Gives <paramref name="sam"/> the cookie of a grant of its own for <paramref name="person"/>, as a second browser would hold.</summary>
    private static async Task ConnectSamAsync(E2eHarness harness, Deadline deadline, HttpClient sam, string baseUrl, EfPerson person)
    {
        var token = await deadline.BoundAsync($"redeeming {person.Name}'s grant", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var invite = await auth.CreateInviteAsync(person.Name, person.Id, isBootstrap: false, CancellationToken.None);
            var redeemed = await auth.RedeemAsync(invite.Code, person.Name.ToLowerInvariant(), "peck-clash-test", null, CancellationToken.None);
            Assert.True(redeemed.Succeeded, $"redeeming a grant for {person.Name}: {redeemed.Error}");
            return redeemed.Token!;
        });

        var cookie = harness.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
        sam.BaseAddress = new Uri(baseUrl);
        sam.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
        sam.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");
    }

    private async Task<(string Whose, string Value)> ReadCardAsync(Deadline deadline, ILocator card)
    {
        var whose = await deadline.BoundAsync("reading a card's owner", () => card.Locator(".peck-clash-whose").InnerTextAsync());
        var value = await deadline.BoundAsync("reading a card's value", () => card.Locator(".peck-clash-value").InnerTextAsync());
        return (Collapse(whose), Collapse(value));
    }

    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, ILocator cards, string scheme)
    {
        var widths = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the widths", WidthsScript);
        output.WriteLine($"{scheme}: {widths}");
        Assert.True(
            widths.GetProperty("page").GetInt32() <= widths.GetProperty("view").GetInt32(),
            $"the page scrolls sideways in {scheme}: {widths}");
        Assert.True(
            widths.GetProperty("sheetScroll").GetInt32() <= widths.GetProperty("sheetClient").GetInt32(),
            $"the sheet scrolls sideways in {scheme}: {widths}");

        for (var i = 0; i < 2; i++)
        {
            var box = await deadline.BoundAsync("measuring a card", () => cards.Nth(i).BoundingBoxAsync());
            Assert.NotNull(box);
            Assert.True(box!.Height >= 44, $"card {i} is {box.Height}px tall in {scheme}");
        }
    }

    /// <summary>Polls the strip's collapsed text until it is, or with <paramref name="exact"/> false contains, <paramref name="wanted"/>; answers what it read.</summary>
    private static Task<string> WaitForStripAsync(E2eHarness harness, Deadline deadline, string wanted, bool exact) =>
        deadline.BoundAsync($"waiting for the strip to say \"{wanted}\"", async () =>
        {
            while (true)
            {
                if (await harness.Page!.Locator(Strip).CountAsync() > 0)
                {
                    var text = Collapse(await harness.Page!.Locator(Strip).First.InnerTextAsync());
                    if (exact ? text == wanted : text.Contains(wanted)) return text;
                }

                await Task.Delay(250);
            }
        });

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
