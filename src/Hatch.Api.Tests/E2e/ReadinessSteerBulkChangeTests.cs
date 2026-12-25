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
/// HA-4085's acceptance, rendered: ticking rows of the Steer list and acting on them together. Run at the desktop
/// viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, against the real API serving the built bundle.
///
/// <para><c>ONE</c> has one area; <c>FOR</c> forty, on a ladder that lets one area climb at once, one of them already
/// climbing and one standing at level 1; <c>THO</c> a thousand. One tick, a shift-click run, every loaded row and every
/// match are pressed; a goal is raised for forty areas with its preview read first, and the area that already stands at
/// the level is refused, named in the outcome and left ticked. The thousand's every match stops at the cap and Write
/// says so. Every press is measured at 44px on the phone, and Tab and Space reach the tick from the keyboard.</para>
/// </summary>
public class ReadinessSteerBulkChangeTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Tick = ".hatch-steer-row__tick input";
    private const string Count = ".hatch-steer-bulk__count";
    private const string Preview = ".hatch-steer-bulk__preview";
    private const string Outcome = ".hatch-steer-outcome";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string PressesScript = """
        () => {
          const t = (el) => el.textContent.replace(/\s+/g, ' ').trim();
          const presses = [...document.querySelectorAll(
            '.hatch-steer-bulk button, .hatch-steer-bulk select, .hatch-steer-bulk input[type=date], .hatch-steer-bulk__choice, .hatch-steer-outcome button, .hatch-steer-row__tick')];
          return {
            count: presses.length,
            short: presses.filter((p) => p.getBoundingClientRect().height < 43.5).map((p) => `${p.tagName} ${p.getBoundingClientRect().height} ${t(p).slice(0, 30)}`),
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Rows_AreTickedAndActedOnTogether_AtTheDesktopProfile() => RunAsync("ReadinessSteerBulkDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Rows_AreTickedAndActedOnTogether_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessSteerBulkPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var phone = profile is not null;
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
            var filed = await deadline.BoundAsync("filing the projects", () => FileAsync(baseUrl));
            await deadline.BoundAsync("seeding the areas", () => SeedAsync(harness.Services, filed));

            var page = () => harness.Page!;

            // One area: one tick, the bar's three presses for an area, and Clear.
            await harness.OpenAsync(deadline, baseUrl, "/readiness?scope=ONE");
            await harness.WaitForVisibleAsync(deadline, Tick);
            await ExpectTextAsync(harness, deadline, ".hatch-steer-bulk__bar", "Select the 1 loaded");
            Assert.Equal(0, await page().Locator(Count).CountAsync());
            await deadline.BoundAsync("ticking the one", () => page().Locator(Tick).CheckAsync());
            await ExpectTextAsync(harness, deadline, Count, "1 selected");
            foreach (var press in new[] { "Goal", "Wait", "Shape" })
                await deadline.BoundAsync($"the {press} press", () => Assertions.Expect(page().Locator($".hatch-steer-bulk__bar button:text-is(\"{press}\")")).ToBeVisibleAsync());
            await AssertPressesAsync(harness, deadline, phone);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-bulk-one-{profileName}");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Clear\")");
            await deadline.BoundAsync("the bar's count going", () => Assertions.Expect(page().Locator(Count)).ToHaveCountAsync(0));

            // Forty areas: a tick, a shift-click run, every loaded row.
            await harness.GoToAsync(deadline, "/readiness?scope=FOR");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await deadline.BoundAsync("every row has a tick", () => Assertions.Expect(page().Locator(Tick)).ToHaveCountAsync(40));
            await deadline.BoundAsync("ticking the first", () => page().Locator(Tick).Nth(0).ClickAsync());
            await deadline.BoundAsync("shift-clicking the fifth", () => page().Locator(Tick).Nth(4).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] }));
            await ExpectTextAsync(harness, deadline, Count, "5 selected");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Clear\")");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:has-text(\"Select the 40 loaded\")");
            await ExpectTextAsync(harness, deadline, Count, "40 selected");

            // A goal for all forty: the preview first, with the wait for the climbing limit and what a level has cost.
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Goal\")");
            await deadline.BoundAsync("choosing level 1", () => page().Locator(".hatch-steer-bulk__form select").SelectOptionAsync("1"));
            var preview = await deadline.BoundAsync("reading the preview", () => page().Locator(Preview).InnerTextAsync());
            Assert.Contains("40 areas, 0 already at that level", preview);
            Assert.Contains("would wait for", preview);
            Assert.Contains("climbing limit (0 of 1 free now)", preview);
            Assert.Contains("has not been reached there yet", preview);
            Assert.Contains("rough guides", preview);
            await AssertPressesAsync(harness, deadline, phone);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-bulk-forty-preview-{profileName}");

            await harness.ClickAsync(deadline, ".hatch-steer-bulk__form button:text-is(\"Write\")");

            // The outcome is the server's own words; the refused row stays ticked, the rest do not, and the list reads again.
            await harness.WaitForVisibleAsync(deadline, Outcome);
            var outcome = await deadline.BoundAsync("reading the outcome", () => page().Locator(Outcome).InnerTextAsync());
            Assert.Contains("39 changed", outcome);
            Assert.Contains("1 refused", outcome);
            Assert.Contains("Standing stands at TRL 1", outcome);
            await ExpectTextAsync(harness, deadline, Count, "1 selected");
            await deadline.BoundAsync("one row left ticked", () => Assertions.Expect(page().Locator(".hatch-steer-row--ticked")).ToHaveCountAsync(1));
            await deadline.BoundAsync(
                "the goals written", () => Assertions.Expect(page().Locator(".hatch-steer-row:has-text(\"Goal: Level 1\")").First).ToBeVisibleAsync());
            await AssertPressesAsync(harness, deadline, phone);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-bulk-forty-outcome-{profileName}");

            if (!phone)
            {
                // From the keyboard: Space ticks, Tab goes from the tick to the name before anything else in the row.
                await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Clear\")");
                await deadline.BoundAsync("focusing the first tick", () => page().Locator(Tick).Nth(0).FocusAsync());
                await harness.PressKeyAsync(deadline, "Space");
                await ExpectTextAsync(harness, deadline, Count, "1 selected");
                await harness.PressKeyAsync(deadline, "Tab");
                var focused = await harness.EvaluateAsync<string>(
                    deadline, "reading the focus", "() => document.activeElement.className + '|' + document.activeElement.tagName");
                Assert.Contains("hatch-steer-row__name", focused);
                await deadline.BoundAsync("focusing Goal", () => page().Locator(".hatch-steer-bulk__bar button:text-is(\"Goal\")").FocusAsync());
                await harness.PressKeyAsync(deadline, "Enter");
                await harness.WaitForVisibleAsync(deadline, ".hatch-steer-bulk__form");
                await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Clear\")");
            }

            // A thousand: the loaded page, then every match, which stops at the cap, and Write says so.
            await harness.GoToAsync(deadline, "/readiness?scope=THO");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:has-text(\"Select the 200 loaded\")");
            await ExpectTextAsync(harness, deadline, Count, "200 selected");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Clear\")");
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:has-text(\"Select every match (1,000)\")");
            await deadline.BoundAsync("the cap said", () => Assertions.Expect(page().Locator(".hatch-steer-bulk__note")).ToContainTextAsync("More than 500 areas match"));
            await harness.ClickAsync(deadline, ".hatch-steer-bulk__bar button:text-is(\"Goal\")");
            await deadline.BoundAsync("choosing a level", () => page().Locator(".hatch-steer-bulk__form select").SelectOptionAsync("3"));
            await deadline.BoundAsync("the cap on Write", () => Assertions.Expect(page().Locator(Preview)).ToContainTextAsync("takes at most 500 at once"));
            await deadline.BoundAsync("Write refused", () => Assertions.Expect(page().Locator(".hatch-steer-bulk__form button:text-is(\"Write\")")).ToBeDisabledAsync());
            var selected = await deadline.BoundAsync("reading the count", () => page().Locator(Count).InnerTextAsync());
            Assert.True(int.Parse(selected.Split(' ')[0].Replace(",", "")) > 500, selected);
            await AssertPressesAsync(harness, deadline, phone);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-bulk-thousand-{profileName}");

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

    private static async Task AssertPressesAsync(E2eHarness harness, Deadline deadline, bool phone)
    {
        var read = await harness.EvaluateAsync<PressRead>(deadline, "reading the presses", PressesScript);
        Assert.True(read.Scroll <= read.Inner + 0.5, $"the page scrolls sideways: {read.Scroll} in {read.Inner}");
        if (phone) Assert.Empty(read.Short);
    }

    private static Task ExpectTextAsync(E2eHarness harness, Deadline deadline, string selector, string text) =>
        deadline.BoundAsync($"reading {selector}", () => Assertions.Expect(harness.Page!.Locator(selector)).ToContainTextAsync(text));

    private async Task SaveThemesAsync(E2eHarness harness, Deadline deadline, string name)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme",
                "(theme) => { document.documentElement.setAttribute('data-theme', theme); window.scrollTo(0, 0); return true; }",
                theme);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the page to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{name}-{theme}")}");
        }
    }

    private sealed record Filed(int One, int Forty, int Thousand, string Epic);

    private static async Task<Filed> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var one = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ONE", "One area"));
        var forty = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("FOR", "Forty areas"));
        var thousand = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("THO", "A thousand areas"));
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(forty.Id, "epic", "The work of level 1", null, null, null, null));

        return new(one.Id, forty.Id, thousand.Id, epic.Key);
    }

    /// <summary>
    /// ONE's area; FOR's forty on a ladder that lets one area climb at once, <c>Search</c> climbing and <c>Held</c> standing
    /// at level 1, and the rest at 0; THO's thousand.
    /// </summary>
    private static async Task SeedAsync(IServiceProvider services, Filed filed)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Areas.AddRange(ReadCostSeed.AreaRows(filed.One, 1, "Ada", now.AddDays(-30)));
        db.Areas.AddRange(ReadCostSeed.AreaRows(filed.Thousand, 1000, "Ada", now.AddDays(-30)));
        db.Areas.AddRange(ReadCostSeed.AreaRows(filed.Forty, 38, "Ada", now.AddDays(-30)));
        var search = new EfHatchArea { ProjectId = filed.Forty, Position = 39, Name = "Search", CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now };
        var held = new EfHatchArea { ProjectId = filed.Forty, Position = 40, Name = "Standing", CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now };
        db.Areas.AddRange(search, held);

        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = filed.Forty, Stages = "{}", Version = 1, UpdatedAt = now, UpdatedBy = "Ada",
            Levels = JsonSerializer.Serialize(
                Enumerable.Range(1, 3).ToDictionary(
                    level => level.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    level => new LadderLevelDto(Files: LadderFiles.Epic, Capabilities: [new LadderCapabilityDto(null, $"standard {level}", null)])),
                LadderWrites.Json),
        });
        (await db.Projects.SingleAsync(p => p.Id == filed.Forty)).AreasClimbingAtOnce = 1;
        await db.SaveChangesAsync();

        search.GoalLevel = 3;
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = filed.Forty, AreaId = search.Id, RaisedByName = "Ada", StartedAt = now.AddDays(-1),
        };
        db.AreaClimbs.Add(climb);
        await db.SaveChangesAsync();

        var work = db.Issues.Single(i => i.ProjectId == filed.Forty);
        db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = work.Id, ProjectId = filed.Forty, AreaId = search.Id, Level = 1, FiledAt = now.AddDays(-1),
        });
        db.Capabilities.Add(new EfHatchCapability
        {
            IssueId = work.Id, Position = 1, Statement = "Search answers", HowToTell = "look", AreaId = search.Id, Level = 1,
            CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now,
        });
        var holding = new EfHatchCapability
        {
            IssueId = work.Id, Position = 2, Statement = "Standing holds", HowToTell = "look", AreaId = held.Id, Level = 1,
            CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now,
        };
        db.Capabilities.Add(holding);
        await db.SaveChangesAsync();

        db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
        {
            CapabilityId = holding.Id, Verdict = EfHatchCapabilityVerdict.Holds, LookedAt = "looked", Sha = "abc123", Author = "Ada", CreatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private sealed class PressRead
    {
        public int Count { get; set; }

        public string[] Short { get; set; } = [];

        public double Inner { get; set; }

        public double Scroll { get; set; }
    }
}
