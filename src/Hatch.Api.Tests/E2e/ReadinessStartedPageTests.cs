using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3945's acceptance, rendered: what a key started on a laddered project's agent allowance, under its proposals on
/// Readiness. Run at the desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, against the
/// real API serving the built bundle.
///
/// <para><c>LAD</c> has a ladder, one waiting pitch and two started ones: one whose area stands, with a reason written
/// in markup, and a newer one whose area was removed, with a long unbroken title. The rows are read and saved in both
/// themes, then each kind of link is pressed. Neither the page's own print nor the printed file shows them.</para>
/// </summary>
public class ReadinessStartedPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Standing = "Quiet hours for the on-call";
    private static readonly string Removed = "<b>**not markup**</b>-" + new string('x', 90);
    private const string Reason = "**Asked** for <b>twice</b> this week";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string ReadScript = """
        () => {
          const t = (el) => el.textContent.replace(/\s+/g, ' ').trim();
          const box = (el) => { const b = el.getBoundingClientRect(); return { width: b.width, height: b.height }; };
          return {
            heads: [...document.querySelectorAll('.hatch-readiness-started__head')].map(t),
            rows: [...document.querySelectorAll('.hatch-readiness-started__row')].map((r) => {
              const title = r.querySelector('.hatch-readiness-started__title');
              const area = r.querySelector('.hatch-readiness-started__area');
              const reason = r.querySelector('.hatch-readiness-started__reason');
              return {
                title: t(title),
                about: [...r.querySelectorAll('.hatch-readiness-started__about > *')].map(t),
                href: title.getAttribute('href'),
                areaHref: area ? area.getAttribute('href') : null,
                reason: reason ? t(reason) : null,
                links: [title, area].filter(Boolean).map((l) => box(l).height),
              };
            }),
            markup: document.querySelectorAll('.hatch-readiness-started b, .hatch-readiness-started strong').length,
            below: document.querySelector('.hatch-readiness-started').getBoundingClientRect().top
              >= document.querySelector('.hatch-readiness-proposals').getBoundingClientRect().bottom - 0.5,
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WhatAgentsStarted_ReadsUnderTheProposals_AtTheDesktopProfile() => RunAsync("ReadinessStartedDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WhatAgentsStarted_ReadsUnderTheProposals_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessStartedPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var filed = await deadline.BoundAsync("filing the pitches", () => FileAsync(baseUrl));
            var area = await deadline.BoundAsync("seeding the ladder and the starts", () => SeedAsync(harness.Services, filed));

            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report&scope=LAD");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-started__row");
            var read = await harness.EvaluateAsync<PageRead>(deadline, "reading the starts", ReadScript);

            // Newest first: the one whose area was removed, then the one whose area stands.
            Assert.Equal(["Started by agents"], read.Heads);
            Assert.Equal([Removed, Standing], read.Rows.Select(r => r.Title));
            Assert.Equal("ci said yes, with design", read.Rows[0].About[0]);
            Assert.Equal(2, read.Rows[0].About.Length);
            Assert.Null(read.Rows[0].AreaHref);
            Assert.Null(read.Rows[0].Reason);
            Assert.Equal("ci said yes", read.Rows[1].About[0]);
            Assert.Equal(Standing, read.Rows[1].About[2]);
            Assert.Equal($"/portfolio?filter=has-proposal&pitch={filed.Standing}", read.Rows[1].Href);
            Assert.Equal($"/portfolio?area={area}", read.Rows[1].AreaHref);
            Assert.Equal(Reason, read.Rows[1].Reason);
            Assert.Equal(0, read.Markup);
            Assert.True(read.Below, "the starts are not under the proposals");
            Assert.True(read.Scroll <= read.Inner + 0.5, $"the page scrolls sideways: {read.Scroll} in {read.Inner}");
            if (profile is not null)
                Assert.All(read.Rows, r => Assert.All(r.Links, h => Assert.True(h >= 43.5, $"a link of {r.Title} is {h}px tall")));

            foreach (var theme in new[] { "dark", "light" })
            {
                await harness.EvaluateAsync<bool>(
                    deadline, $"setting the {theme} theme",
                    "(theme) => { document.documentElement.setAttribute('data-theme', theme); document.querySelector('.hatch-readiness-started').scrollIntoView({ block: 'center' }); return true; }",
                    theme);
                await harness.WaitForFunctionAsync(
                    deadline, "waiting for the page to settle",
                    "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
                output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-started-{theme}-{profileName}")}");
            }

            // The page's own print leaves them off.
            await deadline.BoundAsync("printing the page", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Print }));
            await deadline.BoundAsync("reading the print", () => Assertions.Expect(harness.Page!.Locator(".hatch-readiness-started")).ToBeHiddenAsync());
            await deadline.BoundAsync("back to the screen", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Screen }));

            // The area link opens that area on this page.
            await harness.ClickAsync(deadline, ".hatch-readiness-started__area");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{area}");

            // The printed file shows none.
            await harness.GoToAsync(deadline, $"/readiness/print?projectId={filed.Ladder}&written=team");
            await harness.WaitForVisibleAsync(deadline, ".hatch-paper[data-ready=\"true\"]");
            var paper = await harness.EvaluateAsync<string>(deadline, "reading the sheet", "() => document.querySelector('.hatch-paper').innerText");
            Assert.DoesNotContain("Started by agents", paper);
            Assert.DoesNotContain("twice", paper);

            // The title opens that pitch under Proposals.
            await harness.GoToAsync(deadline, "/portfolio?view=report&scope=LAD");
            await harness.ClickAsync(deadline, $".hatch-readiness-started__title:has-text(\"{Standing}\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-pitch-row");
            await deadline.BoundAsync("reading the pitch", () => Assertions.Expect(harness.Page!.Locator(".hatch-pitch-row .hatch-pitch-row-title")).ToHaveTextAsync(Standing));
            Assert.Contains($"/portfolio?filter=has-proposal&pitch={filed.Standing}", harness.Page!.Url);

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

    private sealed record Filed(int Ladder, long Standing, long Removed);

    private static async Task<Filed> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var ladder = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LAD", "Ladder project"));
        var standing = await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(ladder.Id, Standing, "Filed by a person."));
        var removed = await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(ladder.Id, Removed, "Filed by a person."));
        await PostAsync<PitchCreateRequest, PitchDto>(http, "/api/pitches", new(ladder.Id, "A weekly digest by email", "Still waiting."));

        return new(ladder.Id, standing.Id, removed.Id);
    }

    /// <summary>
    /// Writes the ladder, the starts and the one area still standing straight into <see cref="HatchContext"/>: a start is
    /// a key's call on an allowance, and what the page draws is the rows it leaves. Answers the area's id.
    /// </summary>
    private static async Task<long> SeedAsync(IServiceProvider services, Filed filed)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = filed.Ladder,
            Stages = "{}",
            Levels = JsonSerializer.Serialize(
                new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard"), ["2"] = new(Name: "Sketched") }, LadderWrites.Json),
            Version = 1,
            UpdatedAt = now,
            UpdatedBy = "Ada",
        });
        foreach (var pitch in await db.Pitches.Where(p => p.Id == filed.Standing || p.Id == filed.Removed).ToListAsync())
            pitch.State = PitchStates.Filed;
        db.PitchVerdicts.Add(new EfHatchPitchVerdict
        {
            PitchId = filed.Standing, Actor = "ci", ByKey = true, Call = PitchCalls.Yes, Reason = Reason, At = now.AddHours(-2), Started = true,
        });
        db.PitchVerdicts.Add(new EfHatchPitchVerdict
        {
            PitchId = filed.Removed, Actor = "ci", ByKey = true, Call = PitchCalls.YesDesign, At = now.AddHours(-1), Started = true,
        });

        var area = new EfHatchArea
        {
            ProjectId = filed.Ladder, Position = 1, Name = Standing, PitchId = filed.Standing, CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now,
        };
        db.Areas.Add(area);
        await db.SaveChangesAsync();

        return area.Id;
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

        public string? AreaHref { get; set; }

        public string? Reason { get; set; }

        public double[] Links { get; set; } = [];
    }

    private sealed class PageRead
    {
        public string[] Heads { get; set; } = [];

        public Row[] Rows { get; set; } = [];

        public int Markup { get; set; }

        public bool Below { get; set; }

        public double Inner { get; set; }

        public double Scroll { get; set; }
    }
}
