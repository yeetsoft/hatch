using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3530, and HA-4083: proposals decided on Portfolio, from the old <c>/pitches</c> address. On a phone, with three
/// waiting pitches the view shows the oldest; Skip moves past it; a yes files the next and says which epic; a no with a
/// reason sends a pitch to the decided list, where the reason shows and a yes files it after all; and with nothing left
/// the view says so. At a desk the same calls are made on the rows, each opening its card under it. At the phone profile
/// the page is never wider than the screen at any of those looks.
///
/// <para>HA-3943: in a project with a ladder the line above the calls says a yes makes an area, the area's name
/// shows above the next card and in the decided list, each a link to it on Readiness, and its history names the
/// pitch.</para>
///
/// <para>HA-3944: where the project gives an agent allowance, a key's yes starts the second pitch: its decided row says
/// the key started it, and the area's history says which key set the goal, on whose allowance.</para>
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class PitchesPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Reason = "Too big for one quarter";

    /// <summary>The source an outside pitch is sent under; lowercase letters, digits and hyphens.</summary>
    private const string OutsideSource = "e2e-sender";

    /// <summary>An address nothing serves, so a request to it can only come from the page asking.</summary>
    private const string ProbeHost = "probe.invalid";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheRows_DecideEachPitch_AtTheDesktopProfile() => RunRowsAsync("PitchesRowsDesktop", "desktop");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePitchesPage_DecidesOneAtATime_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("PitchesPagePhone", "phone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ALadderedYes_MakesAnArea_AtTheDesktopProfile() => RunAreaAsync("PitchesAreaDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ALadderedYes_MakesAnArea_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAreaAsync("PitchesAreaPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAreaAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        // Longer than a name holds, so the area's is cut at a word.
        const string first = "Tell the owner of a service when its alerts have gone unread for a day";
        const string cut = "Tell the owner of a service when its alerts have gone unread";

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
            var (projectId, pitchId, secondId) = await deadline.BoundAsync("filing the pitches", () => SeedLadderedAsync(baseUrl));
            await deadline.BoundAsync("seeding the ladder", () => SeedLadderAsync(harness.Services, projectId));

            await harness.OpenAsync(deadline, baseUrl, "/pitches");
            await harness.WaitForVisibleAsync(deadline, profile is null ? ".hatch-steer-proposal" : ".hatch-pitch-card");
            var page = harness.Page!;
            var card = page.Locator(".hatch-pitch-card");
            if (profile is null)
                await deadline.BoundAsync("opening the first row", () => page.Locator(".hatch-steer-proposal__title").Filter(new() { HasText = first }).ClickAsync());

            async Task Shot(string step)
            {
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"pitches-area-{step}-{profileName}")}");
                if (profile is not null)
                {
                    var widths = await harness.EvaluateAsync<int[]>(
                        deadline, "measuring the page", "() => [document.documentElement.scrollWidth, window.innerWidth]");
                    AssertNoOverflow(widths[0], widths[1], profileName, $"area-{step}");
                }
            }

            await deadline.BoundAsync("reading what a yes will do", () => Assertions.Expect(card.Locator(".hatch-pitch-yes-words")).ToContainTextAsync("makes this an area"));
            await Shot("waiting");

            await deadline.BoundAsync("pressing Yes", () => card.GetByRole(AriaRole.Button, new() { Name = "Yes", Exact = true }).ClickAsync());
            if (profile is null)
                await deadline.BoundAsync("reading the row gone", () => Assertions.Expect(page.Locator(".hatch-steer-proposal__title")).ToHaveTextAsync(["Second pitch"]));
            else
                await deadline.BoundAsync("reading the next title", () => Assertions.Expect(card.Locator(".hatch-pitch-title")).ToHaveTextAsync("Second pitch"));
            var made = page.Locator(".hatch-pitch-filed a[href^='/portfolio?area=']");
            await deadline.BoundAsync("reading the area made", () => Assertions.Expect(made).ToHaveTextAsync(cut));
            await Shot("made");

            await deadline.BoundAsync("opening the decided list", () => page.GetByRole(AriaRole.Button, new() { Name = "Decided", Exact = true }).ClickAsync());
            var row = page.Locator(".hatch-pitch-row");
            var link = row.Locator("a[href^='/portfolio?area=']");
            await deadline.BoundAsync("reading the row's area", () => Assertions.Expect(link).ToHaveTextAsync(cut));
            await deadline.BoundAsync("reading no epic on the row", () => Assertions.Expect(row.Locator("a[href^='/issues/']")).ToHaveCountAsync(0));
            await Shot("decided");

            // The link opens the area, whose history says which pitch it came from.
            await deadline.BoundAsync("pressing the area", () => link.ClickAsync());
            await harness.WaitForVisibleAsync(deadline, $".hatch-readiness-detail__events li:has-text(\"Added from pitch {pitchId}.\")");
            await Shot("readiness");

            // A key's yes on the other one, with the project's owner allowing a start a day.
            await deadline.BoundAsync("a key starting the second pitch", () => StartByKeyAsync(baseUrl, projectId, secondId));
            await harness.GoToAsync(deadline, "/pitches");
            await deadline.BoundAsync("opening the decided list again", () => page.GetByRole(AriaRole.Button, new() { Name = "Decided", Exact = true }).ClickAsync());
            var started = row.Filter(new() { HasText = "Second pitch" });
            await deadline.BoundAsync("opening the calls", () => started.Locator(".hatch-pitch-agents").ClickAsync());
            await deadline.BoundAsync("reading that the key started it", () =>
                Assertions.Expect(started.Locator(".hatch-pitch-verdicts")).ToContainTextAsync("Marsh (key) said yes, and started it"));
            await Shot("started");

            await deadline.BoundAsync("pressing its area", () => started.Locator("a[href^='/portfolio?area=']").ClickAsync());
            var goal = page.Locator(".hatch-readiness-detail__events li").Filter(new() { HasText = "By Marsh, on " });
            await deadline.BoundAsync("reading whose allowance set the goal", () => Assertions.Expect(goal).ToContainTextAsync("'s allowance."));
            await Shot("started-readiness");

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var epics = await deadline.BoundAsync("reading the epics", () =>
                http.GetFromJsonAsync<List<IssueCardDto>>("/api/issues?type=epic", Web));
            Assert.DoesNotContain(epics!, e => e.Title == first);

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
    /// The person, who made the project and so owns it, allows one start a day; a key of its own then says yes.
    /// </summary>
    private static async Task<PitchDto> StartByKeyAsync(string baseUrl, int projectId, long pitchId)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        await SendAsync<ProjectAgentAllowanceWriteRequest, ProjectDto>(http, HttpMethod.Put, $"/api/projects/{projectId}/agent-allowance", new(1));
        var minted = await SendAsync<CreateRunnerRequest, JsonElement>(http, HttpMethod.Post, "/api/runners", new("Marsh"));

        using var asKey = new HttpClient { BaseAddress = new Uri(baseUrl) };
        asKey.DefaultRequestHeaders.Authorization = new("Bearer", minted.GetProperty("secret").GetString());

        return await SendAsync<PitchVerdictRequest, PitchDto>(
            asKey, HttpMethod.Post, $"/api/pitches/{pitchId}/verdicts", new(PitchCalls.Yes));
    }

    /// <summary>Two pitches put to one project; the first is the one a person decides.</summary>
    private static async Task<(int ProjectId, long First, long Second)> SeedLadderedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("LAD", "Ladder project"));
        var first = await SendAsync<PitchCreateRequest, PitchDto>(
            http, HttpMethod.Post, "/api/pitches",
            new(project.Id, "Tell the owner of a service when its alerts have gone unread for a day", "An alert nobody reads is no alert."));
        var second = await SendAsync<PitchCreateRequest, PitchDto>(
            http, HttpMethod.Post, "/api/pitches", new(project.Id, "Second pitch", "The second idea."));

        return (project.Id, first.Id, second.Id);
    }

    /// <summary>Writes the ladder straight into <see cref="HatchContext"/>, as <see cref="ReadinessProposalsPageTests"/> does.</summary>
    private static async Task SeedLadderAsync(IServiceProvider services, int projectId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = projectId,
            Stages = "{}",
            Levels = JsonSerializer.Serialize(
                new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: "Sketched", Files: LadderFiles.Epic) }, LadderWrites.Json),
            Version = 1,
            UpdatedAt = DateTimeOffset.UtcNow,
            UpdatedBy = "Ada",
        });

        await db.SaveChangesAsync();
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("filing the pitches", () => SeedAsync(baseUrl));

            // An outside pitch's image and link are text: nothing may ask for them.
            var probed = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/pitches", context =>
            {
                context.Request += (_, request) =>
                {
                    if (request.Url.Contains(ProbeHost, StringComparison.Ordinal)) lock (probed) probed.Add(request.Url);
                };
                return Task.CompletedTask;
            });
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-pitch-card");
            var page = harness.Page!;
            Assert.Contains("/portfolio?filter=has-proposal", page.Url);
            var card = page.Locator(".hatch-pitch-card");
            var head = page.Locator(".hatch-steer-proposals__head");
            var title = card.Locator(".hatch-pitch-title");

            async Task Shot(string step)
            {
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"pitches-{step}-{profileName}")}");
                if (profile is not null)
                {
                    var widths = await harness.EvaluateAsync<int[]>(
                        deadline, "measuring the page", "() => [document.documentElement.scrollWidth, window.innerWidth]");
                    AssertNoOverflow(widths[0], widths[1], profileName, step);
                }
            }

            ILocator Press(ILocator within, string label) =>
                within.GetByRole(AriaRole.Button, new() { Name = label, Exact = true });

            // The oldest first, and the count in the header.
            await deadline.BoundAsync("reading the oldest title", () => Assertions.Expect(title).ToHaveTextAsync("First pitch"));
            await deadline.BoundAsync("reading the count", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 4 waiting"));
            await deadline.BoundAsync("reading the position", () => Assertions.Expect(card.Locator(".hatch-pitch-position")).ToContainTextAsync("1 of 3, oldest first"));
            await deadline.BoundAsync("reading what a yes will do", () => Assertions.Expect(card.Locator(".hatch-pitch-yes-words")).ToContainTextAsync("files this as an epic"));
            await Shot("waiting");

            // Skip leaves it for the back of the queue and writes nothing.
            await deadline.BoundAsync("pressing Skip", () => Press(card, "Skip").ClickAsync());
            await deadline.BoundAsync("reading the second title", () => Assertions.Expect(title).ToHaveTextAsync("Second pitch"));
            await Shot("skipped");

            // A yes files it and the next card shows, with the epic's key above it.
            await deadline.BoundAsync("pressing Yes", () => Press(card, "Yes").ClickAsync());
            await deadline.BoundAsync("reading the third title", () => Assertions.Expect(title).ToHaveTextAsync("Third pitch"));
            var filed = page.Locator(".hatch-pitch-filed a[href^='/issues/']");
            await deadline.BoundAsync("reading the filed epic", () => Assertions.Expect(filed).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the count again", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 3 waiting"));
            await Shot("filed");

            // A no with a reason moves it out of the queue.
            await deadline.BoundAsync("writing the reason", () => card.GetByLabel("Reason").FillAsync(Reason));
            await deadline.BoundAsync("pressing No", () => Press(card, "No").ClickAsync());
            await deadline.BoundAsync("reading the last title", () => Assertions.Expect(title).ToHaveTextAsync("First pitch"));
            await deadline.BoundAsync("reading the last count", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 2 waiting"));

            // The decided list: the turned-down pitch, newest decision first, with its reason and its calls.
            await deadline.BoundAsync("opening the decided list", () => Press(page.Locator("body"), "Decided").ClickAsync());
            var rows = page.Locator(".hatch-pitch-row");
            await deadline.BoundAsync("counting the decided", () => Assertions.Expect(rows).ToHaveCountAsync(2));
            var turned = rows.Filter(new() { HasText = "Third pitch" });
            await deadline.BoundAsync("reading the reason", () => Assertions.Expect(turned.Locator(".hatch-pitch-reason-shown")).ToContainTextAsync(Reason));
            var done = rows.Filter(new() { HasText = "Second pitch" });
            await deadline.BoundAsync("reading the epic link", () => Assertions.Expect(done.Locator("a[href^='/issues/']")).ToHaveCountAsync(1));
            await Shot("decided");

            // A yes on the turned-down pitch files it after all.
            await deadline.BoundAsync("pressing Yes on the turned-down pitch", () => Press(turned, "Yes").ClickAsync());
            await deadline.BoundAsync("reading the second epic link", () => Assertions.Expect(turned.Locator("a[href^='/issues/']")).ToHaveCountAsync(1));
            await Shot("changed-mind");

            // The last one is filed, and nothing is left to decide.
            await deadline.BoundAsync("back to one at a time", () => Press(page.Locator("body"), "One at a time").ClickAsync());
            await deadline.BoundAsync("reading the first pitch again", () => Assertions.Expect(title).ToHaveTextAsync("First pitch"));
            await deadline.BoundAsync("pressing Yes on the last", () => Press(card, "Yes").ClickAsync());
            await deadline.BoundAsync("reading the empty state", () => Assertions.Expect(card).ToContainTextAsync("No pitch is waiting"));
            await deadline.BoundAsync("reading the way to the decided list", () => Assertions.Expect(Press(card, "Show the decided list")).ToBeVisibleAsync());
            await Shot("empty");

            // The outside pitch waits under its own switch: its count, its source, and its text as sent.
            var whose = page.GetByRole(AriaRole.Group, new() { Name = "Whose pitches" });
            var outside = whose.GetByRole(AriaRole.Button, new() { Name = $"From {OutsideSource}" });
            await deadline.BoundAsync("reading the outside switch", () => Assertions.Expect(outside).ToContainTextAsync("1"));
            await deadline.BoundAsync("reading the header with only the outside pitch left", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 1 waiting"));
            await deadline.BoundAsync("pressing the outside switch", () => outside.ClickAsync());
            await deadline.BoundAsync("reading the outside title", () => Assertions.Expect(title).ToHaveTextAsync("Outside pitch"));
            await deadline.BoundAsync("reading the outside switch pressed", () => Assertions.Expect(outside).ToHaveAttributeAsync("aria-pressed", "true"));
            await deadline.BoundAsync("reading the source", () => Assertions.Expect(card.Locator(".hatch-pitch-outside")).ToContainTextAsync(OutsideSource));
            await deadline.BoundAsync("reading how often it was asked", () => Assertions.Expect(card.Locator(".hatch-pitch-outside")).ToContainTextAsync("asked for 3 times"));
            var plain = card.Locator(".hatch-pitch-plain");
            await deadline.BoundAsync("reading the outside text as sent", () => Assertions.Expect(plain).ToContainTextAsync("**Strong** words"));
            await deadline.BoundAsync("reading the link as text", () => Assertions.Expect(plain).ToContainTextAsync($"[a link](http://{ProbeHost}/link)"));
            await deadline.BoundAsync("reading the image as text", () => Assertions.Expect(plain).ToContainTextAsync($"![probe](http://{ProbeHost}/probe.png)"));
            await deadline.BoundAsync("counting links in the text", () => Assertions.Expect(plain.Locator("a")).ToHaveCountAsync(0));
            await deadline.BoundAsync("counting images in the text", () => Assertions.Expect(plain.Locator("img")).ToHaveCountAsync(0));
            await Shot("outside");

            // An outside queue starts at the agents' pick, with no press on the order switch.
            var orders = page.GetByRole(AriaRole.Group, new() { Name = "Order" });
            await deadline.BoundAsync("reading the outside queue's own order", () => Assertions.Expect(card.Locator(".hatch-pitch-position")).ToContainTextAsync("1 of 1, agents' pick"));
            await deadline.BoundAsync("reading no count where no agent said no", () => Assertions.Expect(card.Locator(".hatch-pitch-position")).Not.ToContainTextAsync("said no to"));
            await Shot("outside-ordered");

            // A pick holds across both queues.
            await deadline.BoundAsync("pressing Oldest first", () => orders.GetByRole(AriaRole.Button, new() { Name = "Oldest first", Exact = true }).ClickAsync());
            await deadline.BoundAsync("reading the pick on the position line", () => Assertions.Expect(card.Locator(".hatch-pitch-position")).ToContainTextAsync("1 of 1, oldest first"));
            await deadline.BoundAsync("pressing Own pitches", () => whose.GetByRole(AriaRole.Button, new() { Name = "Own pitches" }).ClickAsync());
            await deadline.BoundAsync("reading the pick held on the own queue", () => Assertions.Expect(orders.GetByRole(AriaRole.Button, new() { Name = "Oldest first", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true"));
            await deadline.BoundAsync("pressing the outside switch again", () => outside.ClickAsync());
            await deadline.BoundAsync("reading the pick held on the outside queue", () => Assertions.Expect(card.Locator(".hatch-pitch-position")).ToContainTextAsync("1 of 1, oldest first"));

            // Nothing asked anywhere for what the outside text names.
            lock (probed) Assert.Empty(probed);

            // Every yes filed an epic the API can find.
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var epics = await deadline.BoundAsync("reading the epics", () =>
                http.GetFromJsonAsync<List<IssueCardDto>>("/api/issues?type=epic", Web));
            Assert.Equal(["First pitch", "Second pitch", "Third pitch"], epics!.Select(e => e.Title).Order().ToArray());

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

    /// <summary>A desk has no queue: every waiting pitch is a row, decided on the card it opens under itself.</summary>
    private async Task RunRowsAsync(string name, string profileName)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the pitches", () => SeedAsync(baseUrl));

            var probed = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/pitches", context =>
            {
                context.Request += (_, request) =>
                {
                    if (request.Url.Contains(ProbeHost, StringComparison.Ordinal)) lock (probed) probed.Add(request.Url);
                };
                return Task.CompletedTask;
            });
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-proposal");
            var page = harness.Page!;
            var head = page.Locator(".hatch-steer-proposals__head");
            var titles = page.Locator(".hatch-steer-proposal__title");
            var open = page.Locator(".hatch-steer-proposals__open");
            var card = open.Locator(".hatch-pitch-card");

            async Task Shot(string step) =>
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"pitches-rows-{step}-{profileName}")}");

            ILocator Press(ILocator within, string label) =>
                within.GetByRole(AriaRole.Button, new() { Name = label, Exact = true });

            Task OpenRow(string title) =>
                deadline.BoundAsync($"opening {title}", () => titles.Filter(new() { HasText = title }).ClickAsync());

            await deadline.BoundAsync("reading the head", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 4 waiting"));
            await deadline.BoundAsync("reading the rows", () => Assertions.Expect(titles).ToHaveTextAsync(["First pitch", "Second pitch", "Third pitch", "Outside pitch"]));
            await Shot("waiting");

            // A yes files it, the row leaves and the epic's key shows above the list. A card with no queue has no Skip.
            await OpenRow("Second pitch");
            await deadline.BoundAsync("reading the card", () => Assertions.Expect(card.Locator(".hatch-pitch-title")).ToHaveTextAsync("Second pitch"));
            await deadline.BoundAsync("counting Skip", () => Assertions.Expect(Press(card, "Skip")).ToHaveCountAsync(0));
            await Shot("open");
            await deadline.BoundAsync("pressing Yes", () => Press(card, "Yes").ClickAsync());
            await deadline.BoundAsync("reading the filed epic", () => Assertions.Expect(page.Locator(".hatch-pitch-filed a[href^='/issues/']")).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the head again", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 3 waiting"));
            await deadline.BoundAsync("reading no card", () => Assertions.Expect(card).ToHaveCountAsync(0));
            Assert.DoesNotContain("pitch=", page.Url);
            await Shot("filed");

            await OpenRow("Third pitch");
            await deadline.BoundAsync("writing the reason", () => card.GetByLabel("Reason").FillAsync(Reason));
            await deadline.BoundAsync("pressing No", () => Press(card, "No").ClickAsync());
            await deadline.BoundAsync("reading the count", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 2 waiting"));

            // The decided list, and a yes on the turned-down pitch.
            await deadline.BoundAsync("opening the decided list", () => Press(page.Locator("body"), "Decided").ClickAsync());
            var rows = page.Locator(".hatch-pitch-row");
            await deadline.BoundAsync("counting the decided", () => Assertions.Expect(rows).ToHaveCountAsync(2));
            var turned = rows.Filter(new() { HasText = "Third pitch" });
            await deadline.BoundAsync("reading the reason", () => Assertions.Expect(turned.Locator(".hatch-pitch-reason-shown")).ToContainTextAsync(Reason));
            await Shot("decided");
            await deadline.BoundAsync("pressing Yes on the turned-down pitch", () => Press(turned, "Yes").ClickAsync());
            await deadline.BoundAsync("reading the second epic link", () => Assertions.Expect(turned.Locator("a[href^='/issues/']")).ToHaveCountAsync(1));

            await deadline.BoundAsync("back to the waiting", () => Press(page.Locator("body"), "Waiting").ClickAsync());
            await OpenRow("First pitch");
            await deadline.BoundAsync("pressing Yes on the first", () => Press(card, "Yes").ClickAsync());
            await deadline.BoundAsync("reading one left", () => Assertions.Expect(head).ToHaveTextAsync("Proposals · 1 waiting"));

            // The outside pitch's words are shown as they were sent.
            await OpenRow("Outside pitch");
            await deadline.BoundAsync("reading the source", () => Assertions.Expect(card.Locator(".hatch-pitch-outside")).ToContainTextAsync(OutsideSource));
            await deadline.BoundAsync("reading how often it was asked", () => Assertions.Expect(card.Locator(".hatch-pitch-outside")).ToContainTextAsync("asked for 3 times"));
            var plain = card.Locator(".hatch-pitch-plain");
            await deadline.BoundAsync("reading the outside text as sent", () => Assertions.Expect(plain).ToContainTextAsync("**Strong** words"));
            await deadline.BoundAsync("counting links in the text", () => Assertions.Expect(plain.Locator("a")).ToHaveCountAsync(0));
            await deadline.BoundAsync("counting images in the text", () => Assertions.Expect(plain.Locator("img")).ToHaveCountAsync(0));
            await Shot("outside");

            // A second press closes the row.
            await OpenRow("Outside pitch");
            await deadline.BoundAsync("reading it closed", () => Assertions.Expect(open).ToHaveCountAsync(0));
            lock (probed) Assert.Empty(probed);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var epics = await deadline.BoundAsync("reading the epics", () =>
                http.GetFromJsonAsync<List<IssueCardDto>>("/api/issues?type=epic", Web));
            Assert.Equal(["First pitch", "Second pitch", "Third pitch"], epics!.Select(e => e.Title).Order().ToArray());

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

    private static void AssertNoOverflow(int scroll, int inner, string profileName, string look) =>
        Assert.True(scroll <= inner, $"the pitches page at {look} scrolls sideways at the {profileName} profile: {scroll}px in {inner}px");

    /// <summary>
    /// Three pitches put to one project, filed in order so the first is the oldest, and one
    /// outside pitch, sent three times, whose text carries Markdown, a link and an image. The
    /// host's person made the project, so is its owner and may file a yes.
    /// </summary>
    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));

        foreach (var word in new[] { "First", "Second", "Third" })
            await SendAsync<PitchCreateRequest, PitchDto>(
                http, HttpMethod.Post, "/api/pitches",
                new(project.Id, $"{word} pitch", $"The **{word.ToLowerInvariant()}** idea, said in a sentence."));

        await SendAsync<PitchBatchRequest, PitchBatchResultDto>(
            http, HttpMethod.Post, "/api/pitches/batch",
            new(project.Id, OutsideSource,
            [
                new("Outside pitch",
                    $"**Strong** words\nA [a link](http://{ProbeHost}/link) and ![probe](http://{ProbeHost}/probe.png)",
                    Asked: 3),
            ]));
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, HttpMethod method, string path, TRequest body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Web) };
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
