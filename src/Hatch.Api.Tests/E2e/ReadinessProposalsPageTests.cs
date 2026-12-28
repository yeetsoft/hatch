using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3941's acceptance, rendered: a laddered project's waiting pitches at the foot of its Readiness rows. Run at the
/// desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, against the real API serving the
/// built bundle.
///
/// <para><c>LAD</c> has a ladder naming levels 1 and 2 and three waiting pitches: one a person filed, one from outside
/// asked for many times with a key's call on it, and one from outside whose title is long, unbroken and full of
/// markup. <c>PLN</c> has no ladder and one pitch, which its page never shows. The rows are read and saved in both
/// themes, then one is pressed and its pitch opens under Proposals. The printed file shows none.</para>
/// </summary>
public class ReadinessProposalsPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Own = "Quiet hours for the on-call";
    private const string Asked = "A weekly digest by email";
    private static readonly string Long = "<b>**not markup**</b>-" + new string('x', 90);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string ReadScript = """
        () => {
          const t = (el) => el.textContent.replace(/\s+/g, ' ').trim();
          return {
            heads: [...document.querySelectorAll('.hatch-readiness-proposals__head')].map(t),
            rows: [...document.querySelectorAll('.hatch-readiness-proposal')].map((r) => ({
              title: t(r.querySelector('.hatch-readiness-proposal__title')),
              about: [...r.querySelectorAll('.hatch-readiness-proposal__about > span')].map(t),
              href: r.getAttribute('href'),
              height: r.getBoundingClientRect().height,
            })),
            markup: document.querySelectorAll('.hatch-readiness-proposal b, .hatch-readiness-proposal strong').length,
            buttons: document.querySelectorAll('.hatch-readiness-proposals button').length,
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheProposals_ReadAtTheFootOfTheProject_AtTheDesktopProfile() => RunAsync("ReadinessProposalsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheProposals_ReadAtTheFootOfTheProject_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessProposalsPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync("filing the pitches", () => FileAsync(baseUrl));
            await deadline.BoundAsync("seeding the ladder and the call", () => SeedAsync(harness.Services, seeded));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report&scope=LAD");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-proposal");
            var read = await harness.EvaluateAsync<PageRead>(deadline, "reading the proposals", ReadScript);

            // The project's own first, then those from outside: the one the key liked before the older.
            Assert.Equal(["Proposals"], read.Heads);
            Assert.Equal([Own, Asked, Long], read.Rows.Select(r => r.Title));
            Assert.Equal("Sketched", read.Rows[0].About[0]);
            Assert.StartsWith("from ", read.Rows[0].About[1]);
            Assert.Equal(2, read.Rows[0].About.Length);
            Assert.Equal(["Heard", "from forum", "Agents: 1 yes", "asked for 12 times"], read.Rows[1].About);
            Assert.Equal(["Heard", "from forum"], read.Rows[2].About);
            Assert.Equal($"/portfolio?filter=has-proposal&pitch={seeded.Own}", read.Rows[0].Href);
            Assert.All(read.Rows, r => Assert.True(r.Height >= 43.5, $"the row {r.Title} is {r.Height}px tall"));
            Assert.Equal(0, read.Markup);
            Assert.Equal(0, read.Buttons);
            Assert.True(read.Scroll <= read.Inner + 0.5, $"the page scrolls sideways: {read.Scroll} in {read.Inner}");

            foreach (var theme in new[] { "dark", "light" })
            {
                await harness.EvaluateAsync<bool>(
                    deadline, $"setting the {theme} theme",
                    "(theme) => { document.documentElement.setAttribute('data-theme', theme); document.querySelector('.hatch-readiness-proposals').scrollIntoView({ block: 'center' }); return true; }",
                    theme);
                await harness.WaitForFunctionAsync(
                    deadline, "waiting for the page to settle",
                    "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
                output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-proposals-{theme}-{profileName}")}");
            }

            // A project with no ladder has none, whatever waits in it.
            await harness.GoToAsync(deadline, "/portfolio?view=report&scope=PLN");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-project__empty");
            Assert.Equal(0, await harness.EvaluateAsync<int>(deadline, "counting the plain project's", "() => document.querySelectorAll('.hatch-readiness-proposals').length"));

            // The printed file shows none.
            await harness.GoToAsync(deadline, $"/readiness/print?projectId={seeded.Ladder}&written=team");
            await harness.WaitForVisibleAsync(deadline, ".hatch-paper[data-ready=\"true\"]");
            var paper = await harness.EvaluateAsync<string>(deadline, "reading the sheet", "() => document.querySelector('.hatch-paper').innerText");
            Assert.DoesNotContain(Own, paper);

            // Pressing a row opens that pitch under Proposals.
            await harness.GoToAsync(deadline, "/portfolio?view=report&scope=LAD");
            await harness.ClickAsync(deadline, $".hatch-readiness-proposal:has-text(\"{Asked}\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-pitch-card");
            await deadline.BoundAsync("reading the pitch", () => Assertions.Expect(harness.Page!.Locator(".hatch-pitch-card .hatch-pitch-title")).ToHaveTextAsync(Asked));
            Assert.Contains($"/portfolio?filter=has-proposal&pitch={seeded.Outside}", harness.Page!.Url);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-proposals-pitch-{profileName}")}");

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

    private sealed record Seeded(int Ladder, long Own, long Outside);

    private static async Task<Seeded> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var ladder = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LAD", "Ladder project"));
        var plain = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("PLN", "Plain project"));
        await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{ladder.Id}/areas", new("Alerts"));

        var outside = await PostAsync<PitchBatchRequest, PitchBatchResultDto>(
            http, "/api/pitches/batch",
            new(ladder.Id, "forum", [new(Asked, "Sent from outside.", Asked: 12), new(Long, "Sent from outside.")]));
        var own = await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(ladder.Id, Own, "Filed by a person."));
        await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(plain.Id, "An idea with no ladder", "Filed by a person."));

        return new(ladder.Id, own.Id, outside.Results[0].Id);
    }

    /// <summary>Writes the ladder and a key's call straight into <see cref="HatchContext"/>, as <see cref="ReadinessLadderPageTests"/> seeds its ladders.</summary>
    private static async Task SeedAsync(IServiceProvider services, Seeded seeded)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = seeded.Ladder,
            Stages = "{}",
            Levels = JsonSerializer.Serialize(
                new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard"), ["2"] = new(Name: "Sketched") }, LadderWrites.Json),
            Version = 1,
            UpdatedAt = now,
            UpdatedBy = "Ada",
        });
        db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = seeded.Outside, Actor = "builder", ByKey = true, Call = PitchCalls.Yes, At = now });

        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private sealed class Row
    {
        public string Title { get; set; } = "";

        public string[] About { get; set; } = [];

        public string Href { get; set; } = "";

        public double Height { get; set; }
    }

    private sealed class PageRead
    {
        public string[] Heads { get; set; } = [];

        public Row[] Rows { get; set; } = [];

        public int Markup { get; set; }

        public int Buttons { get; set; }

        public double Inner { get; set; }

        public double Scroll { get; set; }
    }
}
