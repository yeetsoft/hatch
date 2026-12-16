using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3062's acceptance, in a real browser: a signed-in person signs out of
/// Peck from the sheet behind their avatar, is told first what has not been
/// sent, and loses it by choosing to; and signing out of the board on the same
/// browser clears Peck's database too; and a sign-out that Hatch never hears
/// leaves the phone signed out, whoever Hatch says is signed in (HA-3120). The wall is up, since only a signed-in
/// person has anything to sign out of. Chromium at the desktop viewport and at
/// the phone profile.
/// </summary>
public class PeckSignOutTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "peck leaver";

    private const string ChangesRoute = "**/api/todos/changes";

    private const string SignOutRoute = "**/api/auth/sign-out";

    private const string SignOut = "dialog.peck-sheet button:text-is(\"Sign out\")";

    private const string SignedOutHeadline = "h2.peck-headline:text-is(\"Signed out\")";

    /// <summary>Longer than the five seconds the fault once took to show itself in.</summary>
    private const int HoldMs = 6000;

    private const string ReadMarker = "() => localStorage.getItem('peck-signed-out')";

    private const string NameSelector = $".peck-name:text-is(\"{PersonName}\")";

    private const string AvatarButton = "button.peck-avatar-button";

    private const string Sheet = "dialog.peck-sheet";

    private const string Unsent = "dialog.peck-sheet[open] p:text-is(\"1 change has not been sent.\")";

    private const string Lose = "dialog.peck-sheet button:text-is(\"Sign out and lose them\")";

    private const string StayHasFocus = "() => document.activeElement?.textContent === 'Stay signed in'";

    private const string AvatarHasFocus = "() => !!document.activeElement?.matches('button.peck-avatar-button')";

    private const string PeckDatabaseGone = "async () => !(await indexedDB.databases()).some((db) => db.name === 'peck')";

    private const string SignOutDialog = "[role=\"dialog\"] h3:text-is(\"Sign out with changes unsent?\")";

    private const string AnyDialog = "[role=\"dialog\"]";

    private const string SignOutAndLose = "[role=\"dialog\"] button:text-is(\"Sign out and lose them\")";

    private const string CloseButton = "[role=\"dialog\"] button[aria-label=\"Close\"]";

    /// <summary>Runs in the page: whether the dialog's overlay sits straight under <c>&lt;body&gt;</c>, and whether it covers the viewport.</summary>
    private const string OverlayMeasureScript = """
        () => {
          const r = document.querySelector('.hatch-modal__overlay').getBoundingClientRect();
          return {
            onBody: document.querySelector('.hatch-modal__overlay').parentElement === document.body,
            left: r.left,
            top: r.top,
            width: r.width,
            height: r.height,
            innerWidth: window.innerWidth,
            innerHeight: window.innerHeight,
          };
        }
        """;

    /// <summary>Runs in the page: the avatar's button, the sheet's facts and every control in it, and whether the page scrolls sideways.</summary>
    private const string MeasureScript = """
        () => {
          const size = (element) => {
            const r = element.getBoundingClientRect();
            return { name: element.textContent.trim(), width: r.width, height: r.height };
          };
          return {
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            avatar: size(document.querySelector('button.peck-avatar-button')),
            label: document.querySelector('button.peck-avatar-button').getAttribute('aria-label'),
            popup: document.querySelector('button.peck-avatar-button').getAttribute('aria-haspopup'),
            facts: [...document.querySelectorAll('dialog.peck-sheet dl > div')]
              .map((row) => row.querySelector('dt').textContent + ': ' + row.querySelector('dd').textContent),
            controls: [...document.querySelectorAll('dialog.peck-sheet button')].map(size),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SignsOutAndLosesAnUnsentChange_AtTheDesktopProfile() => LoseAsync("PeckSignOutDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SignsOutAndLosesAnUnsentChange_AtThePhoneProfile() =>
        LoseAsync("PeckSignOutPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SignOutThatDoesNotGetThrough_StaysSignedOut_AtTheDesktopProfile() =>
        StaySignedOutAsync("PeckSignOutCutOffDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Peck_SignOutThatDoesNotGetThrough_StaysSignedOut_AtThePhoneProfile() =>
        StaySignedOutAsync("PeckSignOutCutOffPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Board_SignOutClearsPecksDatabase_AtTheDesktopProfile() => FromTheBoardAsync("PeckBoardSignOutDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Board_SignOutClearsPecksDatabase_AtThePhoneProfile() =>
        FromTheBoardAsync("PeckBoardSignOutPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Board_EscapeKeepsYouSignedIn_AtTheDesktopProfile() =>
        EscapeKeepsSignedInAsync("BoardEscapeSignOutDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Board_EscapeKeepsYouSignedIn_AtThePhoneProfile() =>
        EscapeKeepsSignedInAsync("BoardEscapeSignOutPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private Task LoseAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, async (harness, deadline, baseUrl, personId) =>
        {
            // A second grant of the same person's, to read Hatch once this browser's is gone.
            using var other = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(baseUrl) };
            var (cookie, token) = await GrantAsync(harness, deadline, personId);
            other.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
            var before = await ReadHatchAsync(other, deadline);

            // No signal for sending, and only for sending: the sign-out itself can still reach Hatch.
            var aborted = 0;
            var answered = new List<string>();
            await deadline.BoundAsync("cutting off the changes route", () => harness.Page!.Context.RouteAsync(ChangesRoute, async route =>
            {
                Interlocked.Increment(ref aborted);
                await route.AbortAsync();
            }));
            harness.Page!.Context.Response += (_, response) =>
            {
                if (response.Url.EndsWith("/api/todos/changes", StringComparison.Ordinal))
                    lock (answered) answered.Add($"{response.Status} {response.Url}");
            };

            var change = new { id = Guid.NewGuid().ToString(), madeAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), list = Peck.ListKey, kind = "make", fields = new { title = Peck.MadeTitle } };
            Assert.Equal(1, await harness.EvaluateAsync<int>(deadline, "leaving one change in the queue", Peck.QueueScript, new object[] { change }));

            await deadline.BoundAsync("reloading with the change waiting", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, NameSelector);
            await harness.WaitForVisibleAsync(deadline, ".peck-strip--no-signal");

            // The sheet: who, what the phone holds, the count, and the safe button in hand.
            await OpenTheAskAsync(harness, deadline, "waiting for Stay signed in to take the focus");
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet dd:text-is(\"1\")");

            var read = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet", MeasureScript);
            output.WriteLine($"{profileName} sheet: {read}");
            Assert.Equal($"Signed in as {PersonName}", read.GetProperty("label").GetString());
            Assert.Equal("dialog", read.GetProperty("popup").GetString());
            var facts = read.GetProperty("facts").EnumerateArray().Select(f => f.GetString()!).ToList();
            Assert.Equal($"Signed in as: {PersonName}", facts[0]);
            Assert.Equal("Lists on this phone: 1", facts[1]);
            Assert.Matches(@"^Last refreshed: \d\d:\d\d$", facts[2]);
            var controls = read.GetProperty("controls").EnumerateArray().ToList();
            Assert.Equal(["Close", "Stay signed in", "Sign out and lose them"], controls.Select(c => c.GetProperty("name").GetString()));
            foreach (var control in controls.Append(read.GetProperty("avatar")))
            {
                Assert.True(
                    control.GetProperty("width").GetDouble() >= 44 && control.GetProperty("height").GetDouble() >= 44,
                    $"a control is under 44px: {control}");
            }

            Assert.True(read.GetProperty("scrollWidth").GetInt32() <= read.GetProperty("innerWidth").GetInt32(), $"the page scrolls sideways: {read}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sign-out-sheet")}");

            // Every way of shutting it hands the focus back to the avatar.
            await harness.PressKeyAsync(deadline, "Escape");
            await ShutAsync(harness, deadline, "Escape");

            await OpenTheAskAsync(harness, deadline, "waiting for the ask again");
            await deadline.BoundAsync("pressing outside the sheet", () => harness.Page!.Mouse.ClickAsync(5, 5));
            await ShutAsync(harness, deadline, "a press outside");

            await OpenTheAskAsync(harness, deadline, "waiting for the ask a third time");
            await harness.ClickAsync(deadline, "dialog.peck-sheet button:text-is(\"Stay signed in\")");
            await ShutAsync(harness, deadline, "Stay signed in");

            // Losing it: the phone is emptied, the browser goes to sign in, and Hatch never had the change.
            await harness.ClickAsync(deadline, AvatarButton);
            await harness.WaitForVisibleAsync(deadline, Unsent);
            await harness.ClickAsync(deadline, Lose);
            await harness.WaitForFunctionAsync(deadline, "waiting for the sign-in page", "() => location.pathname === '/auth/'");
            await harness.WaitForFunctionAsync(deadline, "waiting for Peck's database to be gone", PeckDatabaseGone);

            var after = await ReadHatchAsync(other, deadline);
            Assert.Equal(before, after);
            lock (answered) Assert.Empty(answered);
            output.WriteLine($"{profileName}: {harness.Page!.Url}, {aborted} send(s) cut off, none answered; Hatch's list is as it was: {after}");
            Assert.True(aborted > 0, "the sender never tried");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-signed-out")}");
        });

    private Task StaySignedOutAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, async (harness, deadline, _, _) =>
        {
            // Only the sign-out is cut off. The changes route stays up, and the queue is empty,
            // so the sheet offers a plain Sign out at once.
            var aborted = 0;
            await deadline.BoundAsync("cutting off the sign-out route", () => harness.Page!.Context.RouteAsync(SignOutRoute, async route =>
            {
                Interlocked.Increment(ref aborted);
                await route.AbortAsync();
            }));

            await harness.ClickAsync(deadline, AvatarButton);
            await harness.ClickAsync(deadline, SignOut);
            await harness.WaitForFunctionAsync(deadline, "waiting for Peck's database to be gone", PeckDatabaseGone);
            await harness.WaitForVisibleAsync(deadline, SignedOutHeadline);

            // Hatch still names the person, since it was never told. Peck must not take that for a new sign-in.
            await deadline.BoundAsync("holding while Peck might wrongly sign back in", () => Task.Delay(HoldMs));

            var marker = await harness.EvaluateAsync<string?>(deadline, "reading the marker", ReadMarker);
            Assert.Equal("owed", marker);
            Assert.True(await harness.IsVisibleAsync(deadline, SignedOutHeadline), "the Signed out page went away");
            Assert.False(await harness.IsVisibleAsync(deadline, ".peck-name"), "Peck signed the person back in");
            Assert.True(await harness.EvaluateAsync<bool>(deadline, "looking for Peck's database", PeckDatabaseGone), "Peck's database came back");
            Assert.True(aborted > 0, "the sign-out call was never tried");
            output.WriteLine($"{profileName}: marker {marker}, {aborted} sign-out call(s) cut off, still signed out, no peck database");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-sign-out-cut-off")}");
        });

    private Task FromTheBoardAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, async (harness, deadline, _, _) =>
        {
            await harness.GoToAsync(deadline, "");
            await harness.WaitForTopBarAsync(deadline);
            Assert.False(
                await harness.EvaluateAsync<bool>(deadline, "looking for Peck's database", PeckDatabaseGone),
                "Peck's database was gone before the board signed out");

            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.WaitForVisibleAsync(deadline, "button.hatch-sign-out");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "board-sign-out")}");
            await harness.ClickAsync(deadline, "button.hatch-sign-out");

            await harness.WaitForFunctionAsync(deadline, "waiting for the sign-in page", "() => location.pathname === '/auth/'");
            await harness.WaitForFunctionAsync(deadline, "waiting for Peck's database to be gone", PeckDatabaseGone);
            output.WriteLine($"{profileName}: after the board's Sign out, {harness.Page!.Url}, and no peck database");
        });

    /// <summary>
    /// HA-3121's acceptance: the board's own ask, with one change unsent in Peck. The dialog covers the whole page,
    /// and Escape, the backdrop and the close button all mean Stay signed in - none of them lose the change or sign
    /// anybody out. Only choosing Sign out and lose them does.
    /// </summary>
    private Task EscapeKeepsSignedInAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, async (harness, deadline, baseUrl, personId) =>
        {
            // A second grant of the same person's, to read Hatch once the change is lost.
            using var other = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(baseUrl) };
            var (cookie, token) = await GrantAsync(harness, deadline, personId);
            other.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
            var before = await ReadHatchAsync(other, deadline);

            // No signal for sending, and only for sending: the sign-out itself can still reach Hatch.
            await deadline.BoundAsync("cutting off the changes route", () => harness.Page!.Context.RouteAsync(ChangesRoute, route => route.AbortAsync()));

            var change = new { id = Guid.NewGuid().ToString(), madeAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), list = Peck.ListKey, kind = "make", fields = new { title = Peck.MadeTitle } };
            Assert.Equal(1, await harness.EvaluateAsync<int>(deadline, "leaving one change in the queue", Peck.QueueScript, new object[] { change }));
            await deadline.BoundAsync("reloading with the change waiting", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, NameSelector);

            await harness.GoToAsync(deadline, "");
            await harness.WaitForTopBarAsync(deadline);
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.ClickAsync(deadline, "button.hatch-sign-out");

            // The dialog is drawn over the whole page, not clipped to the gear's own panel.
            await harness.WaitForVisibleAsync(deadline, SignOutDialog);
            var overlay = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the dialog's overlay", OverlayMeasureScript);
            output.WriteLine($"{profileName} overlay: {overlay}");
            Assert.True(overlay.GetProperty("onBody").GetBoolean(), $"the overlay is not a child of body: {overlay}");
            Assert.Equal(0, overlay.GetProperty("left").GetDouble(), 1);
            Assert.Equal(0, overlay.GetProperty("top").GetDouble(), 1);
            Assert.Equal(overlay.GetProperty("innerWidth").GetDouble(), overlay.GetProperty("width").GetDouble(), 1);
            Assert.Equal(overlay.GetProperty("innerHeight").GetDouble(), overlay.GetProperty("height").GetDouble(), 1);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "board-escape-dialog")}");

            // Escape: the dialog goes, nobody is signed out, and the change is still in Peck.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, AnyDialog);
            Assert.Equal("/", await harness.EvaluateAsync<string>(deadline, "reading the address", "() => location.pathname"));
            Assert.False(
                await harness.EvaluateAsync<bool>(deadline, "looking for Peck's database", PeckDatabaseGone),
                "Peck's database was gone after Escape");

            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            Assert.False(await harness.Page!.Locator(AnyDialog).IsVisibleAsync(), "the gear remembers the question after Escape");
            await harness.WaitForVisibleAsync(deadline, "button.hatch-sign-out");

            // The backdrop means the same as Escape.
            await harness.ClickAsync(deadline, "button.hatch-sign-out");
            await harness.WaitForVisibleAsync(deadline, SignOutDialog);
            await deadline.BoundAsync("clicking the backdrop", () => harness.Page!.Mouse.ClickAsync(5, 5));
            await harness.WaitForHiddenAsync(deadline, AnyDialog);
            Assert.False(
                await harness.EvaluateAsync<bool>(deadline, "looking for Peck's database", PeckDatabaseGone),
                "Peck's database was gone after the backdrop");

            // So does the close button.
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.ClickAsync(deadline, "button.hatch-sign-out");
            await harness.WaitForVisibleAsync(deadline, SignOutDialog);
            await harness.ClickAsync(deadline, CloseButton);
            await harness.WaitForHiddenAsync(deadline, AnyDialog);
            Assert.False(
                await harness.EvaluateAsync<bool>(deadline, "looking for Peck's database", PeckDatabaseGone),
                "Peck's database was gone after the close button");

            // Losing it: the phone is emptied, the browser goes to sign in, and Hatch never had the change.
            await harness.ClickAsync(deadline, E2eHarness.GearSelector);
            await harness.ClickAsync(deadline, "button.hatch-sign-out");
            await harness.WaitForVisibleAsync(deadline, SignOutDialog);
            await harness.ClickAsync(deadline, SignOutAndLose);
            await harness.WaitForFunctionAsync(deadline, "waiting for the sign-in page", "() => location.pathname === '/auth/'");
            await harness.WaitForFunctionAsync(deadline, "waiting for Peck's database to be gone", PeckDatabaseGone);

            var after = await ReadHatchAsync(other, deadline);
            Assert.Equal(before, after);
            output.WriteLine($"{profileName}: {harness.Page!.Url}, Hatch's list is as it was: {after}");
        });

    /// <summary>
    /// A walled host, a person signed in to a browser at Peck, and one list of
    /// theirs kept on it; then the case.
    /// </summary>
    private async Task RunAsync(string name, DeviceProfile? profile, Func<E2eHarness, Deadline, string, Guid, Task> then)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var personId = await deadline.BoundAsync("adding a person", () => AddPersonAsync(harness));
            var (cookie, token) = await GrantAsync(harness, deadline, personId);

            // Secure, as the cookie's name demands; Chromium allows it on a loopback address.
            await harness.OpenAsync(deadline, baseUrl, "/peck/", context => context.AddCookiesAsync(
                [new Cookie { Name = cookie, Value = token, Domain = new Uri(baseUrl).Host, Path = "/", Secure = true, HttpOnly = true }]));
            await harness.WaitForVisibleAsync(deadline, NameSelector);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", Peck.SeedScript, new[] { Peck.ListKey, Peck.SeededTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.Equal(201, seeded.GetProperty("list").GetInt32());
            Assert.Equal(201, seeded.GetProperty("todo").GetInt32());

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, NameSelector);
            await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
                Peck.Titles(list, "open").SequenceEqual([Peck.SeededTitle]));

            await then(harness, deadline, baseUrl, personId);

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

    /// <summary>A person made straight in the database, a User who sees every project, as <see cref="WalledHost"/> makes them.</summary>
    private static async Task<Guid> AddPersonAsync(E2eHarness harness)
    {
        using var scope = harness.Services.CreateScope();
        var now = DateTimeOffset.UtcNow;

        var app = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var person = new EfPerson { Name = PersonName, Role = PersonRole.User, CreatedAt = now, UpdatedAt = now };
        app.People.Add(person);
        await app.SaveChangesAsync();

        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        db.PersonScopes.Add(new EfHatchPersonScope { PersonId = person.Id, Mode = PersonScopeMode.All, UpdatedBy = "test", UpdatedAt = now });
        await db.SaveChangesAsync();

        return person.Id;
    }

    /// <summary>A grant made through the services, as redeeming an invite makes one: the cookie's name and the token it carries.</summary>
    private static Task<(string Cookie, string Token)> GrantAsync(E2eHarness harness, Deadline deadline, Guid personId) =>
        deadline.BoundAsync("redeeming a grant", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

            var invite = await auth.CreateInviteAsync(PersonName, personId, isBootstrap: false, CancellationToken.None);
            var redeemed = await auth.RedeemAsync(invite.Code, PersonName, "peck-sign-out-test", null, CancellationToken.None);
            Assert.True(redeemed.Succeeded, $"redeeming a grant: {redeemed.Error}");

            var cookie = harness.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
            return (cookie, redeemed.Token!);
        });

    /// <summary>The list's todos as Hatch holds them, as text, so two reads compare.</summary>
    private static Task<string> ReadHatchAsync(HttpClient client, Deadline deadline) =>
        deadline.BoundAsync("reading Hatch's list", async () =>
        {
            using var response = await client.GetAsync($"/api/lists/{Peck.ListKey}/full");
            response.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return $"open {body.RootElement.GetProperty("open").GetRawText()} closed {body.RootElement.GetProperty("closed").GetRawText()}";
        });

    /// <summary>
    /// Opens the sheet and waits for the ask that says there is no signal, with Stay signed in holding the focus.
    /// The sender's retry briefly counts as signal while it is trying, so a sheet opened in that moment offers
    /// Send them first; that is honest, so the case shuts it and opens it again rather than waiting for a button that cannot come.
    /// </summary>
    private static async Task OpenTheAskAsync(E2eHarness harness, Deadline deadline, string phase)
    {
        const int Opens = 5;
        const string FirstAction = "() => { const b = document.querySelector('dialog.peck-sheet .peck-sheet-actions .peck-button'); return b?.textContent === 'Stay signed in' || b?.textContent === 'Send them first'; }";
        const string SendFirstOffered = "() => document.querySelector('dialog.peck-sheet .peck-sheet-actions .peck-button')?.textContent === 'Send them first'";

        for (var open = 1; open <= Opens; open++)
        {
            await harness.ClickAsync(deadline, AvatarButton);
            await harness.WaitForVisibleAsync(deadline, Unsent);
            await harness.WaitForFunctionAsync(deadline, $"{phase} (the sheet's first action, open {open})", FirstAction);

            if (!await harness.EvaluateAsync<bool>(deadline, "reading the sheet's first action", SendFirstOffered))
            {
                await harness.WaitForFunctionAsync(deadline, phase, StayHasFocus);
                return;
            }

            await harness.PressKeyAsync(deadline, "Escape");
            await ShutAsync(harness, deadline, "Escape");
        }

        Assert.Fail($"{phase}: the ask offered Send them first on all {Opens} opens, and never read as no-signal.");
    }

    private static async Task ShutAsync(E2eHarness harness, Deadline deadline, string how)
    {
        await harness.WaitForHiddenAsync(deadline, Sheet);
        await harness.WaitForFunctionAsync(deadline, $"waiting for the avatar to take the focus after {how}", AvatarHasFocus);
    }
}
