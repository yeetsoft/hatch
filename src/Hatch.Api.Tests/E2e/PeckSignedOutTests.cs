using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3061's acceptance, in a real browser, on a host with the wall up. A person signs in and opens
/// Peck, which keeps a list; a change waits in the queue; their grant is revoked; the phone goes
/// offline and opens Peck from its kept files; signal returns. The strip says the sign-in ran out,
/// the sheet opens by itself, and the change is still waiting. Signing in again sends it.
/// Chromium at the phone's width only, as <see cref="PeckStripTests"/> explains. A launch with
/// signal and a dead sign-in gets the gate's redirect instead, by design, so the state is reached
/// the other way: opened offline, and then signal comes back.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckSignedOutTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string Strip = ".peck-strip";

    private const string SignedOutStrip = ".peck-strip--signed-out";

    private const string Sheet = "dialog.peck-sheet";

    private const string SheetTitle = "dialog.peck-sheet[open] h2:text-is(\"Sign in to send 1 change\")";

    private static readonly string Name = $".peck-name:text-is(\"{PersonName}\")";

    /// <summary>Runs in the page: turns an invite code into a session, as the sign-in page does.</summary>
    internal const string RedeemScript = """
        async ([code, label]) => {
          const response = await fetch('/api/auth/redeem', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ code, label }),
          });
          return response.status;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_KeepsItsQueueWhenTheSignInRunsOut_AndSendsItOnceThePersonSignsInAgain()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckSignedOut");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        using var admin = new HttpClient();
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await AddPersonAsync(harness, deadline, PersonName, PersonRole.User);
            var ada = await AddPersonAsync(harness, deadline, "Ada Admin", PersonRole.Admin);

            // The person signs in: the sign-in page is exempt from the wall, so the code is redeemed from it.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignInAsync(harness, deadline, mary, "the phone");

            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Peck.Heading);
            await harness.WaitForVisibleAsync(deadline, Name);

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
            Assert.False(await harness.IsVisibleAsync(deadline, Strip), "the strip showed while signed in with signal");

            // A change waits in the queue. Written straight in, so nothing sends it until Peck next looks.
            var before = await Peck.ReadListAsync(harness, deadline);
            var seededTodo = before.GetProperty("open").EnumerateArray().Single();
            var madeFrom = DateTimeOffset.Parse(seededTodo.GetProperty("createdAt").GetString()!).ToUnixTimeMilliseconds();
            await deadline.BoundAsync("waiting for the clock to pass the todo's creation", async () =>
            {
                while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() <= madeFrom + 2_000) await Task.Delay(100);
            });
            var rows = new object[]
            {
                new { id = Guid.NewGuid().ToString(), madeAt = madeFrom + 1_000, list = Peck.ListKey, kind = "make", fields = new { title = Peck.MadeTitle } },
            };
            Assert.Equal(1, await harness.EvaluateAsync<int>(deadline, "leaving one change in the queue", Peck.QueueScript, rows));

            // The person's grant is revoked, by an administrator's own: the route refuses the caller's own.
            await RevokeAsync(harness, deadline, admin, baseUrl, ada, PersonName);

            // No signal, and Peck opens from its kept files.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Peck.ListHeading);
            await WaitForStripTextAsync(harness, deadline, "No signal. Everything still works. 1 saved");

            // Signal returns: the first call is refused, and Peck says the sign-in ran out.
            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));
            await harness.WaitForVisibleAsync(deadline, SignedOutStrip);
            Assert.Equal("Signal is back. Sign in to send. 1 waiting", await StripTextAsync(harness, deadline));

            // The sheet opened by itself, with the words the ticket asks for.
            await harness.WaitForVisibleAsync(deadline, SheetTitle);
            var sheet = Collapse(await deadline.BoundAsync("reading the sheet", () => harness.Page!.Locator(Sheet).InnerTextAsync()));
            output.WriteLine($"sheet: {sheet}");
            Assert.Contains("Your Hatch sign-in ran out while you were away.", sheet);
            Assert.Contains("Nothing is lost.", sheet);
            Assert.Contains("The changes stay on this phone until you sign in.", sheet);
            Assert.Contains("Sign in", await ButtonsAsync(harness, deadline));
            Assert.Contains("Later", await ButtonsAsync(harness, deadline));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-signed-out-sheet")}");

            // Nothing was lost, and nothing was sent: the change is still in the queue and the copy still shows.
            var queue = await harness.Page!.EvaluateAsync<JsonElement>(Peck.ReadQueueScript);
            Assert.Equal(1, queue.GetProperty("changes").GetInt32());
            await Peck.WaitForTheKeptAsync(harness, deadline, "reading the copy", list => Peck.Titles(list, "open").SequenceEqual([Peck.SeededTitle]));

            // Later closes the sheet, and the strip stays.
            await harness.Page!.GetByRole(AriaRole.Button, new() { Name = "Later", Exact = true }).ClickAsync();
            await harness.WaitForHiddenAsync(deadline, Sheet);
            Assert.True(await harness.IsVisibleAsync(deadline, SignedOutStrip), "the strip went when the sheet was put off");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-signed-out-strip")}");

            // A tap on the strip opens it again, by hand.
            await harness.ClickAsync(deadline, Strip);
            await harness.WaitForVisibleAsync(deadline, SheetTitle);

            // Sign in goes to Hatch's sign-in page, carrying where the person was.
            await deadline.BoundAsync("going to sign in", async () =>
            {
                await harness.Page!.GetByRole(AriaRole.Link, new() { Name = "Sign in", Exact = true }).ClickAsync();
                await harness.Page!.WaitForURLAsync(new Regex(@"/auth/\?r=%2Fpeck%2F"));
            });
            output.WriteLine($"on: {harness.Page!.Url}");
            Assert.Matches(@"/auth/\?r=%2Fpeck%2F", harness.Page!.Url);

            // The person signs in again, and is back where they were: the queue goes up.
            await SignInAsync(harness, deadline, mary, "the phone, again");
            await harness.GoToAsync(deadline, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Peck.ListHeading);

            await deadline.BoundAsync("waiting for the queue to be sent", async () =>
            {
                while (true)
                {
                    var read = await harness.Page!.EvaluateAsync<JsonElement>(Peck.ReadQueueScript);
                    if (read.GetProperty("aside").GetArrayLength() > 0)
                        throw new Xunit.Sdk.XunitException($"Hatch set a change aside while sending the queue: {read.GetProperty("aside")}");
                    if (read.GetProperty("changes").GetInt32() == 0) return;

                    await Task.Delay(250);
                }
            });

            // The change is on the server.
            var after = await Peck.ReadListAsync(harness, deadline);
            var titles = after.GetProperty("open").EnumerateArray().Select(todo => todo.GetProperty("title").GetString()).ToList();
            output.WriteLine($"on the server: {string.Join(", ", titles)}");
            Assert.Contains(Peck.MadeTitle, titles);

            await harness.WaitForHiddenAsync(deadline, Strip);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-signed-in-again")}");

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

    /// <summary>A person made straight in the database with no scope row, which reads as everything.</summary>
    internal static Task<EfPerson> AddPersonAsync(E2eHarness harness, Deadline deadline, string name, PersonRole role) =>
        deadline.BoundAsync($"adding {name}", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTimeOffset.UtcNow;
            var person = new EfPerson { Name = name, Role = role, CreatedAt = now, UpdatedAt = now };
            db.People.Add(person);
            await db.SaveChangesAsync();
            return person;
        });

    /// <summary>An invite for the person, redeemed from the page the browser is on, which sets the cookie.</summary>
    internal static async Task SignInAsync(E2eHarness harness, Deadline deadline, EfPerson person, string label)
    {
        var code = await InviteAsync(harness, deadline, person);
        var status = await harness.EvaluateAsync<int>(deadline, $"signing {person.Name} in", RedeemScript, new[] { code, label });
        Assert.Equal(200, status);
    }

    internal static Task<string> InviteAsync(E2eHarness harness, Deadline deadline, EfPerson person) =>
        deadline.BoundAsync($"inviting {person.Name}", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var invite = await auth.CreateInviteAsync(person.Name, person.Id, isBootstrap: false, CancellationToken.None);
            return invite.Code;
        });

    /// <summary>
    /// Revokes the grant the person's browser holds, with a second grant that is an administrator's:
    /// <c>DELETE /api/auth/grants/{id}</c> refuses the caller's own.
    /// </summary>
    private async Task RevokeAsync(E2eHarness harness, Deadline deadline, HttpClient admin, string baseUrl, EfPerson ada, string personName)
    {
        var token = await deadline.BoundAsync("redeeming the administrator's grant", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var invite = await auth.CreateInviteAsync(ada.Name, ada.Id, isBootstrap: false, CancellationToken.None);
            var redeemed = await auth.RedeemAsync(invite.Code, "administrator", "peck-signed-out-test", null, CancellationToken.None);
            Assert.True(redeemed.Succeeded, $"redeeming a grant for {ada.Name}: {redeemed.Error}");
            return redeemed.Token!;
        });

        var cookie = harness.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
        admin.BaseAddress = new Uri(baseUrl);
        admin.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
        admin.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");

        await deadline.BoundAsync($"revoking {personName}'s grant", async () =>
        {
            var listed = await admin.GetFromJsonAsync<JsonElement>("/api/auth/grants");
            output.WriteLine($"grants: {listed}");
            // The API keeps references, so a list may arrive as { "$id": ..., "$values": [...] }.
            var grants = listed.ValueKind == JsonValueKind.Object && listed.TryGetProperty("$values", out var values) ? values : listed;
            var theirs = grants.EnumerateArray()
                .Where(grant => grant.TryGetProperty("personName", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() == personName)
                .Select(grant => grant.GetProperty("id").GetGuid())
                .ToList();
            Assert.Single(theirs);

            var response = await admin.DeleteAsync($"/api/auth/grants/{theirs[0]}");
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        });
    }

    private static async Task<IReadOnlyList<string>> ButtonsAsync(E2eHarness harness, Deadline deadline)
    {
        var buttons = await deadline.BoundAsync("reading the sheet's buttons", () => harness.Page!.Locator($"{Sheet} .peck-button").AllTextContentsAsync());
        return buttons.Select(Collapse).ToList();
    }

    /// <summary>Polls the strip's text until it is <paramref name="wanted"/>; a stall names the text it last read. The count sits in its own span, so no selector matches the button itself.</summary>
    private static Task WaitForStripTextAsync(E2eHarness harness, Deadline deadline, string wanted) =>
        deadline.BoundAsync($"waiting for the strip to say \"{wanted}\"", async () =>
        {
            while (true)
            {
                if (await harness.Page!.Locator(Strip).CountAsync() > 0
                    && Collapse(await harness.Page!.Locator(Strip).First.InnerTextAsync()) == wanted) return;

                await Task.Delay(250);
            }
        });

    private static Task<string> StripTextAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reading the strip", async () => Collapse(await harness.Page!.Locator(Strip).First.InnerTextAsync()));

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
