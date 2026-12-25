using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4079: one product area's own page, rendered. A person reaches it from the open detail on Readiness, reads each of
/// its five tabs, and changes a goal from it with no reload; an area with nothing on it says so tab by tab; and a person
/// whose scope does not reach the project reads <c>Nothing here</c>. Run at the desktop viewport in Chromium and at the
/// <c>iPhone 14 Pro</c> profile in WebKit, where every press must be at least 44px tall and nothing may scroll sideways.
/// Each look is saved as a PNG in both themes beside the case's other artifacts.
/// </summary>
public class ReadinessProductPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Page = ".hatch-product-page";
    private const string Tabs = ".hatch-product-page__tabs .hatch-segmented__part";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Every press on the page shorter than a finger.</summary>
    private const string ShortScript = """
        () => [...document.querySelectorAll('.hatch-product-page button, .hatch-product-page a.hatch-readiness-link, .hatch-product-page__card a')]
          .filter((e) => e.getBoundingClientRect().height > 0 && e.getBoundingClientRect().height < 43.5)
          .map((e) => `${e.getAttribute('aria-label') ?? e.textContent} ${e.getBoundingClientRect().height}`)
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAreaWithEverything_ReadsItsFiveTabs_AndTakesAGoal_AtTheDesktopProfile() =>
        RunFullAsync("ReadinessProductDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAreaWithEverything_ReadsItsFiveTabs_AndTakesAGoal_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunFullAsync("ReadinessProductPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAreaWithNothing_SaysSoTabByTab_AtTheDesktopProfile() => RunEmptyAsync("ReadinessProductEmptyDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAreaWithNothing_SaysSoTabByTab_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunEmptyAsync("ReadinessProductEmptyPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunFullAsync(string name, string profileName, DeviceProfile? profile) =>
        await RunAsync(name, profile, walled: false, async (harness, deadline, baseUrl) =>
        {
            var phone = profile is not null;
            var area = await deadline.BoundAsync("filing a full area", () => FileFullAsync(baseUrl));

            // From the open detail on Readiness.
            await harness.OpenAsync(deadline, baseUrl, $"/readiness?view=report&area={area}");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{area} a:text-is(\"Open its page\")");
            await harness.EvaluateOnAsync<bool>(
                deadline, "scrolling the link into view", $"#readiness-detail-{area} a:text-is(\"Open its page\")",
                "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-product-link-{profileName}")}");
            await harness.ClickAsync(deadline, $"#readiness-detail-{area} a:text-is(\"Open its page\")");
            await harness.WaitForVisibleAsync(deadline, $"{Page} h1:text-is(\"Invoicing\")");
            Assert.EndsWith($"/readiness/products/{area}", harness.Page!.Url);
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = true; return true; }");

            // Overview: the level, the goal, the note.
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-page__level:has-text(\"TRL 3\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__level:text-is(\"TRL 6\")");
            await harness.WaitForVisibleAsync(deadline, $"{Page} p:has-text(\"Waiting on the bank.\")");
            await harness.WaitForVisibleAsync(deadline, $"{Page} a:text-is(\"View the product\")[href=\"/board?scope=SHP\"]");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Rename: Invoicing\"]");
            await LookAsync(harness, deadline, $"readiness-product-overview-{profileName}", phone);

            // A goal changed from the page shows with no reload.
            await harness.ClickAsync(deadline, "button[aria-label=\"Change the goal: Invoicing\"]");
            await harness.SelectOptionAsync(deadline, "select[aria-label=\"Level: goal of Invoicing\"]", "7");
            await harness.ClickAsync(deadline, "button[aria-label=\"Save the goal: Invoicing\"]");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__level:text-is(\"TRL 7\")");
            Assert.True(await harness.EvaluateAsync<bool>(deadline, "reading the marker", "() => window.__noReload === true"));

            // Each tab writes itself in the address.
            await harness.ClickAsync(deadline, $"{Tabs}:text-is(\"Capabilities\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__cap-draft");
            Assert.EndsWith("?tab=capabilities", harness.Page!.Url);
            var levels = await harness.EvaluateAsync<string>(
                deadline, "reading the levels",
                "() => [...document.querySelectorAll('.hatch-readiness-detail__level-heading')].map((h) => h.textContent.split(' ')[0]).join()");
            Assert.Equal("9,8,7,6,5,4,3,2,1", levels);
            await LookAsync(harness, deadline, $"readiness-product-capabilities-{profileName}", phone);

            await harness.ClickAsync(deadline, $"{Tabs}:text-is(\"History\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-line svg[aria-label^=\"TRL over 26 weeks\"]");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events li:has-text(\"Goal changed from TRL 6 to TRL 7.\")");
            Assert.False(await harness.IsVisibleAsync(deadline, ".hatch-readiness-detail__show-all"));
            await LookAsync(harness, deadline, $"readiness-product-history-{profileName}", phone);

            await harness.ClickAsync(deadline, $"{Tabs}:text-is(\"Numbers\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-page__number:text-is(\"visits 1,204\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-page__change:text-is(\"+12% 7d\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-page__change:text-is(\"+34% 28d\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-line svg[aria-label^=\"visits over 26 weeks\"]");
            await LookAsync(harness, deadline, $"readiness-product-numbers-{profileName}", phone);

            await harness.ClickAsync(deadline, $"{Tabs}:text-is(\"Cost\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-product-cost tfoot:has-text(\"$4.50\")");
            await harness.WaitForVisibleAsync(deadline, "text=The total leaves out 1 unpriced session.");
            await LookAsync(harness, deadline, $"readiness-product-cost-{profileName}", phone);

            // A linked tab opens on itself, and a stranger on Overview.
            await harness.GoToAsync(deadline, $"/readiness/products/{area}?tab=numbers");
            await harness.WaitForVisibleAsync(deadline, $"{Tabs}[aria-pressed=\"true\"]:text-is(\"Numbers\")");
            await harness.GoToAsync(deadline, $"/readiness/products/{area}?tab=money");
            await harness.WaitForVisibleAsync(deadline, $"{Tabs}[aria-pressed=\"true\"]:text-is(\"Overview\")");

            // Back to the list is the chart with the area open.
            await harness.ClickAsync(deadline, $"{Page} a:text-is(\"Back to the list\")");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{area}");

            // An area that is not there is the page's not-found.
            await harness.GoToAsync(deadline, "/readiness/products/987654");
            await harness.WaitForVisibleAsync(deadline, "text=Nothing here");
            Assert.False(await harness.IsVisibleAsync(deadline, Page));
        });

    private async Task RunEmptyAsync(string name, string profileName, DeviceProfile? profile) =>
        await RunAsync(name, profile, walled: false, async (harness, deadline, baseUrl) =>
        {
            var phone = profile is not null;
            var area = await deadline.BoundAsync("filing an empty area", async () =>
            {
                using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
                var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SHP", "Shaping"));
                return (await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Alerts"))).Id;
            });

            await harness.OpenAsync(deadline, baseUrl, $"/readiness/products/{area}");
            await harness.WaitForVisibleAsync(deadline, $"{Page} h1:text-is(\"Alerts\")");
            await LookAsync(harness, deadline, $"readiness-product-empty-overview-{profileName}", phone);

            foreach (var (tab, says) in new[]
            {
                ("Capabilities", "text=Nothing is written yet."),
                ("History", ".hatch-readiness-detail__events li"),
                ("Numbers", "text=No number is posted on it."),
                ("Cost", "text=No session has worked on it yet."),
            })
            {
                await harness.ClickAsync(deadline, $"{Tabs}:text-is(\"{tab}\")");
                await harness.WaitForVisibleAsync(deadline, says);
                await LookAsync(harness, deadline, $"readiness-product-empty-{tab.ToLowerInvariant()}-{profileName}", phone);
            }
        });

    /// <summary>A person whose scope is another project reads an area of this one as one that is not there.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnAreaTheCallerCannotSee_ReadsNothingHere() =>
        RunAsync("ReadinessProductUnseen", null, walled: true, async (harness, deadline, baseUrl) =>
        {
            var mary = await SignedOut.AddPersonAsync(harness, deadline, "Mary Maple", PersonRole.Admin);
            var sam = await SignedOut.AddPersonAsync(harness, deadline, "Sam Spruce", PersonRole.User);

            var (area, other) = await deadline.BoundAsync("filing two projects as an admin", async () =>
            {
                using var scope = harness.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                var invite = await auth.CreateInviteAsync(mary.Name, mary.Id, isBootstrap: false, CancellationToken.None);
                var redeemed = await auth.RedeemAsync(invite.Code, "administrator", "readiness-product-test", null, CancellationToken.None);
                Assert.True(redeemed.Succeeded, redeemed.Error);

                using var http = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(baseUrl) };
                var cookie = harness.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
                http.DefaultRequestHeaders.Add("Cookie", $"{cookie}={redeemed.Token}");
                http.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");

                var hidden = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("HID", "Hidden"));
                var seen = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SEE", "Seen"));
                var secret = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{hidden.Id}/areas", new("Secret sauce"));

                var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
                db.PersonScopes.Add(new EfHatchPersonScope
                {
                    PersonId = sam.Id, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = DateTimeOffset.UtcNow,
                });
                db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = sam.Id, ProjectId = seen.Id });
                await db.SaveChangesAsync();
                return (secret.Id, seen.Id);
            });
            Assert.True(other > 0);

            await harness.OpenAsync(deadline, baseUrl, "/");
            await SignedOut.SignInAsync(harness, deadline, sam, "a browser");
            await harness.GoToAsync(deadline, $"/readiness/products/{area}");
            await harness.WaitForVisibleAsync(deadline, "text=Nothing here");
            Assert.False(await harness.IsVisibleAsync(deadline, Page));
            Assert.False(await harness.IsVisibleAsync(deadline, "text=Secret sauce"));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "readiness-product-unseen")}");
        });

    private static async Task RunAsync(
        string name, DeviceProfile? profile, bool walled, Func<E2eHarness, Deadline, string, Task> body)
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
            var baseUrl = await harness.StartHostAsync(deadline, walled: walled);
            await body(harness, deadline, baseUrl);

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

    /// <summary>Both themes saved, nothing scrolling sideways, and on a phone no press under a finger's height.</summary>
    private async Task LookAsync(E2eHarness harness, Deadline deadline, string label, bool phone)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme",
                "(theme) => { document.documentElement.setAttribute('data-theme', theme); document.activeElement?.blur(); window.scrollTo(0, 0); return true; }",
                theme);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the page to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}")}");
        }

        var fits = await harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
        Assert.True(fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5, $"the page scrolls sideways: {fits}");
        if (!phone) return;
        Assert.Empty(await harness.EvaluateAsync<string[]>(deadline, "measuring the presses", ShortScript));
        var rows = await harness.EvaluateAsync<int>(
            deadline, "counting the tab rows",
            "() => new Set([...document.querySelectorAll('.hatch-product-page__tabs button')].map((b) => Math.round(b.getBoundingClientRect().top))).size");
        Assert.Equal(1, rows);
    }

    /// <summary>
    /// One area holding at 3 with a capability written at every level and a draft among them, a goal, a note, three
    /// readings of one number, and an epic serving a capability with one priced session and one unpriced.
    /// </summary>
    private static async Task<long> FileFullAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var minted = await PostAsync<CreateRunnerRequest, JsonElement>(http, "/api/runners", new CreateRunnerRequest("Marsh"));
        using var asKey = new HttpClient { BaseAddress = new Uri(baseUrl) };
        asKey.DefaultRequestHeaders.Authorization = new("Bearer", minted.GetProperty("secret").GetString());

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SHP", "Shaping"));
        var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Invoicing"));

        var written = new List<long>();
        for (var level = 1; level <= 9; level++)
        {
            var capability = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement = $"Invoices reach level {level}", howToTell = "Look at it", areaId = area.Id, level });
            written.Add(capability.Id);
            if (level <= 3)
                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                    http, $"/api/capabilities/{capability.Id}/verdicts", new("holds", "the code", "abc1234"));
        }

        await PutAsync(http, $"/api/areas/{area.Id}/goal", new AreaGoalRequest(6));
        await PutAsync(http, $"/api/areas/{area.Id}/note", new AreaNoteRequest("Waiting on the bank."));
        // Placed by a key above the goal, so it is a draft.
        await PostAsync<object, CapabilityDto>(
            asKey, $"/api/projects/{project.Id}/capabilities",
            new { name = "Receipts", statement = "Receipts are sent", howToTell = "Look at it", areaId = area.Id, level = 8 });

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var (days, value) in new[] { (28, 900), (7, 1075), (0, 1204) })
            await PutAsync(http, $"/api/areas/{area.Id}/numbers/visits/{today.AddDays(-days):yyyy-MM-dd}", new { value });

        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "epic", "Send the invoices", null, null, null, null));
        await PutAsync(http, $"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([written[3]]));
        var now = DateTimeOffset.UtcNow;
        foreach (var (session, cost) in new (string, decimal?)[] { ("s-1", 4.50m), ("s-2", null) })
            await PostAsync<WorkLogEntryRequest, JsonElement>(
                asKey, $"/api/issues/{epic.Key}/work-log",
                new(session, now.AddMinutes(-5), now, 300_000, "Worked", "Did the work", false, 3, cost, null));

        return area.Id;
    }

    private static async Task PutAsync<TRequest>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PutAsJsonAsync(path, body, Web);
        Assert.True(response.IsSuccessStatusCode, $"PUT {path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
