using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3574: the link between a seed and the pitch that drew on it, rendered. A seed that was drawn on
/// names the pitch that drew on it, and the epic once filed; the pitch lists the seed it drew on; a pitch
/// with neither shows nothing extra. Each holds on the card, on the decided list's row and on an old
/// <c>/pitches?pitch=ID</c> link, and at the phone profile the page is never wider than the screen.
///
/// <para>The real API and bundle against the harness's own scratch databases, never a real board. Each look
/// is saved as a PNG beside the case's artifacts. The titles are long and unbroken on purpose: the page must
/// wrap them, not scroll.</para>
/// </summary>
public class PitchLinksPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string OutsideSource = "e2e-sender";

    private const string SeedTitle = "Seed that was drawn on";

    private const string LoneTitle = "Seed nobody drew on";

    /// <summary>A long run with no break, for the phone to wrap.</summary>
    private static readonly string LongTitle = "Drawing-pitch-" + new string('x', 60);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePitchLinks_ShowOnEveryLook_AtTheDesktopProfile() => RunAsync("PitchLinksDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePitchLinks_ShowOnEveryLook_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("PitchLinksPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var ids = await deadline.BoundAsync("filing the pitches", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, $"/pitches?pitch={ids.Seed}");
            await harness.WaitForTopBarAsync(deadline);
            var page = harness.Page!;

            async Task Shot(string step)
            {
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"pitch-links-{step}-{profileName}")}");
                if (profile is not null)
                {
                    var widths = await harness.EvaluateAsync<int[]>(
                        deadline, "measuring the page", "() => [document.documentElement.scrollWidth, window.innerWidth]");
                    Assert.True(widths[0] <= widths[1], $"the pitch links at {step} scroll sideways at the {profileName} profile: {widths[0]}px in {widths[1]}px");
                }
            }

            // The seed, waiting, on /pitches?pitch=ID: a card naming the pitch that drew on it, and its epic.
            await harness.WaitForVisibleAsync(deadline, ".hatch-pitch-card");
            var card = page.Locator(".hatch-pitch-card");
            var drawnOnBy = card.GetByRole(AriaRole.List, new() { Name = "Drawn on by" });
            await deadline.BoundAsync("reading the seed's title", () => Assertions.Expect(card.Locator(".hatch-pitch-title")).ToHaveTextAsync(SeedTitle));
            await deadline.BoundAsync("reading who drew on the seed", () => Assertions.Expect(drawnOnBy.Locator($"a[href='/portfolio?filter=has-proposal&pitch={ids.Drawing}']")).ToHaveTextAsync(LongTitle));
            await deadline.BoundAsync("reading the epic link", () => Assertions.Expect(drawnOnBy.Locator($"a[href='/issues/{ids.EpicKey}']")).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the seed's own seeds", () => Assertions.Expect(card.GetByRole(AriaRole.List, new() { Name = "Drew on" })).ToHaveCountAsync(0));
            await Shot("seed-card");

            // The pitch that drew on it, decided, on /pitches?pitch=ID: a row listing the seed.
            await harness.GoToAsync(deadline, $"/pitches?pitch={ids.Drawing}");
            var row = page.Locator(".hatch-pitch-row");
            var drewOn = row.GetByRole(AriaRole.List, new() { Name = "Drew on" });
            await deadline.BoundAsync("reading the drawing pitch's row", () => Assertions.Expect(row).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the seed it drew on", () => Assertions.Expect(drewOn.Locator($"a[href='/portfolio?filter=has-proposal&pitch={ids.Seed}']")).ToHaveTextAsync(SeedTitle));
            await deadline.BoundAsync("reading no pitch drew on it", () => Assertions.Expect(row.GetByRole(AriaRole.List, new() { Name = "Drawn on by" })).ToHaveCountAsync(0));
            await Shot("drawing-row");

            // The link goes to the seed's own page.
            await deadline.BoundAsync("following the seed link", () => drewOn.Locator("a").First.ClickAsync());
            await deadline.BoundAsync("reading the seed's card again", () => Assertions.Expect(page.Locator(".hatch-pitch-card .hatch-pitch-title")).ToHaveTextAsync(SeedTitle));

            // A seed nobody drew on shows nothing extra.
            await harness.GoToAsync(deadline, $"/pitches?pitch={ids.Lone}");
            await deadline.BoundAsync("reading the lone seed", () => Assertions.Expect(page.Locator(".hatch-pitch-card .hatch-pitch-title")).ToHaveTextAsync(LoneTitle));
            await deadline.BoundAsync("reading no links on it", () => Assertions.Expect(page.Locator(".hatch-pitch-links")).ToHaveCountAsync(0));
            await Shot("lone-seed");

            // The decided list: the row of the pitch that drew on the seed.
            await harness.GoToAsync(deadline, "/pitches");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-switch");
            await deadline.BoundAsync("opening the decided list", () => page.Locator("body").GetByRole(AriaRole.Button, new() { Name = "Decided", Exact = true }).ClickAsync());
            var listed = page.Locator(".hatch-pitch-row");
            await deadline.BoundAsync("counting the decided", () => Assertions.Expect(listed).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the seed link on the list", () => Assertions.Expect(listed.Locator($".hatch-pitch-links a[href='/portfolio?filter=has-proposal&pitch={ids.Seed}']")).ToHaveCountAsync(1));
            await Shot("decided-list");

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

    private sealed record Ids(long Seed, long Lone, long Drawing, string EpicKey);

    /// <summary>
    /// Two outside pitches, then a pitch that drew on the first, given a yes so its epic files. The
    /// host's person made the project, so is its owner and may file a yes.
    /// </summary>
    private static async Task<Ids> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));

        var batch = await SendAsync<PitchBatchRequest, PitchBatchResultDto>(
            http, HttpMethod.Post, "/api/pitches/batch",
            new(project.Id, OutsideSource,
            [
                new(SeedTitle, "A seed, sent from outside."),
                new(LoneTitle, "Another, that nothing draws on."),
            ]));
        var seed = batch.Results[0].Id;
        var lone = batch.Results[1].Id;

        var drawing = await SendAsync<PitchCreateRequest, PitchDto>(
            http, HttpMethod.Post, "/api/pitches",
            new(project.Id, LongTitle, "Drew on the first seed.", SeedIds: [seed]));
        var decided = await SendAsync<PitchVerdictRequest, PitchDto>(
            http, HttpMethod.Post, $"/api/pitches/{drawing.Id}/verdicts", new("yes"));
        Assert.False(string.IsNullOrEmpty(decided.IssueKey), "the yes did not file an epic");

        return new(seed, lone, drawing.Id, decided.IssueKey!);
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
