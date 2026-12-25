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
/// HA-3952's acceptance, rendered: the Steer side of Readiness, every area of the projects in scope as one row each. Run
/// at the desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, against the real API serving
/// the built bundle.
///
/// <para><c>ONE</c> has one area with a goal past its day, two numbers and an ask under way, on a ladder; <c>CLB</c> one
/// area climbing, its epic filed; <c>HUN</c> a hundred areas, a heading among them; <c>THO</c> a thousand; <c>NIL</c>
/// none. The switch and the address are pressed,
/// the rows read and saved in both themes, the thousand scrolled to its end, and the empty words read. Keyboard order is
/// checked in Chromium, since WebKit's Tab passes links by.</para>
/// </summary>
public class ReadinessSteerPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 240;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Rows = ".hatch-steer-row";
    private const string Report = ".hatch-page-header__switch button:text-is(\"Report\")";
    private const string Steer = ".hatch-page-header__switch button:text-is(\"Steer\")";
    private const string Pressed = ".hatch-page-header__switch button[aria-pressed=\"true\"]";
    private const string Empty = "No project in scope has an area yet.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string ReadScript = """
        () => {
          const t = (el) => el.textContent.replace(/\s+/g, ' ').trim();
          const presses = [...document.querySelectorAll(
            '.hatch-steer-list a, .hatch-steer-list button, .hatch-steer-more button, .hatch-page-header__switch button')];
          return {
            rows: [...document.querySelectorAll('.hatch-steer-row')].map((r) => ({
              name: t(r.querySelector('.hatch-steer-row__name')),
              text: t(r),
              under: r.classList.contains('hatch-steer-row--under'),
              heading: r.classList.contains('hatch-steer-row--heading'),
              left: r.getBoundingClientRect().left,
            })),
            drawn: document.querySelectorAll('.hatch-steer-row__meta:not([hidden])').length,
            offset: Math.abs(document.querySelector('.hatch-steer-list').getBoundingClientRect().left
              - document.querySelector('.hatch-page-header').getBoundingClientRect().left),
            projects: [...document.querySelectorAll('.hatch-steer-project__head')].map(t),
            more: [...document.querySelectorAll('.hatch-steer-more')].map(t).join(''),
            short: presses.filter((p) => p.getBoundingClientRect().height < 43.5).map((p) => t(p)),
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryArea_ReadsAsOneRow_AtTheDesktopProfile() => RunAsync("ReadinessSteerDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryArea_ReadsAsOneRow_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessSteerPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var first = await deadline.BoundAsync("seeding the areas", () => SeedAsync(harness.Services, filed));

            var visits = 0;
            await harness.OpenAsync(deadline, baseUrl, "/readiness?scope=ONE", context =>
            {
                context.Request += (_, request) =>
                {
                    if (request.Method == "PUT" && request.Url.EndsWith("/api/me/visits/readiness", StringComparison.Ordinal))
                        Interlocked.Increment(ref visits);
                };
                return Task.CompletedTask;
            });

            // The page opens on Steer, and one area is one row with every fact of it.
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await ExpectTextAsync(harness, deadline, Pressed, "Steer");
            var one = await ReadAsync(harness, deadline);
            var row = Assert.Single(one.Rows);
            Assert.Contains("Alerts", row.Text);
            Assert.Contains("Level 0", row.Text);
            Assert.Contains($"Goal: Level 6 by {filed.GoalDay}, past its day", row.Text);
            Assert.Contains("At rest", row.Text);
            Assert.Contains("Waits on you", row.Text);
            Assert.Contains("visits 1,204 +12% 7d, +34% 28d", row.Text);
            Assert.Contains("$0", row.Text);
            Assert.Contains("moved 3 days ago", row.Text);
            if (phone)
            {
                Assert.DoesNotContain("Waits on you:", row.Text.Split("More")[0]);
                // The card keeps the first number by name, sales, and visits waits behind More.
                await deadline.BoundAsync("sales on the card", () => Assertions.Expect(harness.Page!.Locator("text=sales 96")).ToBeVisibleAsync());
                await deadline.BoundAsync("visits behind More", () => Assertions.Expect(harness.Page!.Locator("text=visits 1,204")).ToBeHiddenAsync());
                await harness.ClickAsync(deadline, ".hatch-steer-row__more-press");
                await deadline.BoundAsync("visits under More", () => Assertions.Expect(harness.Page!.Locator("text=visits 1,204")).ToBeVisibleAsync());
                await deadline.BoundAsync("its why", () => Assertions.Expect(harness.Page!.Locator("text=Its goal's day has passed.")).ToBeVisibleAsync());
                await deadline.BoundAsync("its ask", () => Assertions.Expect(harness.Page!.Locator($".hatch-steer-row__more a:text-is(\"{filed.Ask}\")")).ToBeVisibleAsync());
                one = await ReadAsync(harness, deadline);
                Assert.Empty(one.Short);
            }
            else
            {
                Assert.Contains("Waits on you: Its goal's day has passed.", row.Text);
                Assert.Contains("sales 96 -4% 7d", row.Text);
                Assert.Contains($"Shaping: {filed.Ask}", row.Text);
            }

            AssertFits(one);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-one-{profileName}");
            Assert.Equal(0, visits);

            // The switch writes the address, and only the report records a visit.
            await harness.ClickAsync(deadline, Report);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            Assert.Contains("view=report", harness.Page!.Url);
            await ExpectTextAsync(harness, deadline, Pressed, "Report");
            await deadline.BoundAsync("recording the visit", async () =>
            {
                while (Volatile.Read(ref visits) == 0) await Task.Delay(50);
            });

            // The report's print leaves the switch off.
            await deadline.BoundAsync("printing the page", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Print }));
            await deadline.BoundAsync("reading the print", () => Assertions.Expect(harness.Page!.Locator(".hatch-page-header__switch")).ToBeHiddenAsync());
            await deadline.BoundAsync("back to the screen", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Screen }));

            await harness.ClickAsync(deadline, Steer);
            await harness.WaitForVisibleAsync(deadline, Rows);
            Assert.DoesNotContain("view=", harness.Page!.Url);

            // An old link to an area, a pace or a since date still opens the chart.
            foreach (var old in new[] { $"area={first}", "pace=ONE", "since=2026-01-01T00:00:00Z" })
            {
                await harness.GoToAsync(deadline, $"/readiness?scope=ONE&{old}");
                await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            }

            // Pressing a row, its line or its name, opens that area on the chart, and Back returns.
            await harness.GoToAsync(deadline, "/readiness?scope=ONE");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            await harness.ClickAsync(deadline, ".hatch-steer-row__meta");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{first}");
            Assert.Contains($"area={first}", harness.Page!.Url);
            await deadline.BoundAsync("going back", () => harness.Page!.GoBackAsync());
            await harness.WaitForVisibleAsync(deadline, Rows);
            await harness.ClickAsync(deadline, ".hatch-steer-row__name");
            await harness.WaitForVisibleAsync(deadline, $"#readiness-detail-{first}");

            // A climb says where it is going and links the work in flight.
            await harness.GoToAsync(deadline, "/readiness?scope=CLB");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var climbing = await ReadAsync(harness, deadline);
            Assert.Contains("Climbing to 1", Assert.Single(climbing.Rows).Text);
            await ExpectTextAsync(harness, deadline, $".hatch-steer-row__line a.hatch-steer-key[href=\"/issues/{filed.Climb}\"]", filed.Climb);
            AssertFits(climbing);
            if (phone) Assert.Empty(climbing.Short);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-climbing-{profileName}");

            // A hundred areas: every one a row, in order, a heading saying so and the area under it indented.
            await harness.GoToAsync(deadline, "/readiness?scope=HUN");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var hundred = await ReadAsync(harness, deadline);
            Assert.Equal(100, hundred.Rows.Length);
            Assert.Equal("area 1", hundred.Rows[0].Name);
            Assert.True(hundred.Rows[1].Heading);
            Assert.Contains("Heading, no level of its own", hundred.Rows[1].Text);
            Assert.True(hundred.Rows[2].Under);
            Assert.Equal("area 3, under area 2", hundred.Rows[2].Name);
            Assert.True(hundred.Rows[2].Left > hundred.Rows[1].Left, "the area under a heading is not indented");
            Assert.Contains("TRL 0", hundred.Rows[0].Text);
            Assert.Contains("No goal set", hundred.Rows[0].Text);
            Assert.Equal("", hundred.More);
            AssertFits(hundred);
            if (phone) Assert.Empty(hundred.Short);
            else await AssertTabOrderAsync(harness, deadline);
            await SaveThemesAsync(harness, deadline, $"readiness-steer-hundred-{profileName}");

            // Several projects head their rows.
            await harness.GoToAsync(deadline, "/readiness?scope=ONE,HUN");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var both = await ReadAsync(harness, deadline);
            Assert.Equal(101, both.Rows.Length);
            Assert.Equal(2, both.Projects.Length);
            Assert.Contains("HUN", both.Projects[0]);
            Assert.Contains("ONE", both.Projects[1]);

            // A thousand: a page at first, fewer rows drawn than held, and scrolling reaches every one.
            await harness.GoToAsync(deadline, "/readiness?scope=THO");
            await harness.WaitForVisibleAsync(deadline, ".hatch-steer-row__meta");
            var thousand = await ReadAsync(harness, deadline);
            Assert.Equal(200, thousand.Rows.Length);
            Assert.True(thousand.Drawn < thousand.Rows.Length, $"{thousand.Drawn} of {thousand.Rows.Length} rows are drawn");
            Assert.Equal("200 of 1,000 areas · Show more", thousand.More);

            for (var held = 200; held < 1000; held += 200)
            {
                await harness.EvaluateAsync<bool>(
                    deadline, "scrolling to the press", "() => { document.querySelector('.hatch-steer-more').scrollIntoView(); return true; }");
                await harness.WaitForFunctionAsync(
                    deadline, $"reading past {held}", "(held) => document.querySelectorAll('.hatch-steer-row').length > held", held);
            }

            await harness.EvaluateAsync<bool>(
                deadline, "scrolling to the last row",
                "() => { [...document.querySelectorAll('.hatch-steer-row')].at(-1).scrollIntoView(); return true; }");
            await harness.WaitForFunctionAsync(
                deadline, "drawing the last row", "() => !!document.querySelector('.hatch-steer-row:last-of-type .hatch-steer-row__meta')");
            var all = await ReadAsync(harness, deadline);
            Assert.Equal(1000, all.Rows.Length);
            Assert.Equal("area 1000", all.Rows[^1].Name);
            Assert.Equal("", all.More);
            Assert.True(all.Drawn < all.Rows.Length, $"{all.Drawn} of {all.Rows.Length} rows are drawn");
            AssertFits(all);
            output.WriteLine($"{profileName}: {all.Drawn} of {all.Rows.Length} rows drawn after scrolling");

            // A scope with no area says so.
            await harness.GoToAsync(deadline, "/readiness?scope=NIL");
            await harness.WaitForVisibleAsync(deadline, $"text={Empty}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-steer-empty-{profileName}")}");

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

    /// <summary>Tab goes from the switch down the rows in reading order, each with a focus that shows.</summary>
    private static async Task AssertTabOrderAsync(E2eHarness harness, Deadline deadline)
    {
        await deadline.BoundAsync("focusing the switch", () => harness.Page!.Locator(Report).FocusAsync());
        foreach (var expected in new[] { "area 1", "area 2", "area 3, under area 2", "area 4" })
        {
            await harness.PressKeyAsync(deadline, "Tab");
            var focused = await harness.EvaluateAsync<string>(
                deadline, "reading the focus",
                "() => document.activeElement.textContent.trim() + '|' + getComputedStyle(document.activeElement).outlineStyle");
            Assert.StartsWith(expected + "|", focused);
            Assert.DoesNotContain("|none", focused);
        }
    }

    private static void AssertFits(PageRead read)
    {
        Assert.True(read.Scroll <= read.Inner + 0.5, $"the page scrolls sideways: {read.Scroll} in {read.Inner}");
        Assert.True(read.Offset <= 0.5, $"the list stands {read.Offset}px off the heading");
    }

    private static Task<PageRead> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<PageRead>(deadline, "reading the rows", ReadScript);

    private static Task ExpectTextAsync(E2eHarness harness, Deadline deadline, string selector, string text) =>
        deadline.BoundAsync($"reading {selector}", () => Assertions.Expect(harness.Page!.Locator(selector)).ToHaveTextAsync(text));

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

    /// <param name="GoalDay">The goal's day, as the row writes it.</param>
    /// <param name="Ask">The key of the ticket shaping ONE's area.</param>
    /// <param name="Climb">The key of the epic CLB's climb filed.</param>
    private sealed record Filed(int One, int Hundred, int Thousand, string Ask, DateOnly By, int Climbing, string Climb)
    {
        public string GoalDay => By.ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
    }

    private static async Task<Filed> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var one = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ONE", "One area"));
        var hundred = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("HUN", "A hundred areas"));
        var thousand = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("THO", "A thousand areas"));
        await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NIL", "No areas"));
        var ask = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(one.Id, "task", "Shape the next levels", null, null, null, null));

        var climbing = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CLB", "Climbing"));
        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(climbing.Id, "epic", "The work of level 1", null, null, null, null));

        // A day in March, so no month is written two ways by two runtimes.
        var by = new DateOnly(DateTime.UtcNow.Year - 1, 3, 15);

        return new(one.Id, hundred.Id, thousand.Id, ask.Key, by, climbing.Id, epic.Key);
    }

    /// <summary>Writes the areas and what their rows draw straight into <see cref="HatchContext"/>. Answers ONE's area.</summary>
    private static async Task<long> SeedAsync(IServiceProvider services, Filed filed)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var alerts = new EfHatchArea
        {
            ProjectId = filed.One, Position = 1, Name = "Alerts", CreatedBy = "Ada", CreatedAt = now.AddDays(-3), UpdatedAt = now,
            GoalLevel = 6, GoalBy = filed.By,
        };
        db.Areas.Add(alerts);
        var hundred = ReadCostSeed.AreaRows(filed.Hundred, 100, "Ada", now.AddDays(-30));
        var thousand = ReadCostSeed.AreaRows(filed.Thousand, 1000, "Ada", now.AddDays(-30));
        db.Areas.AddRange(hundred);
        db.Areas.AddRange(thousand);
        await db.SaveChangesAsync();

        // An area with one under it and nothing of its own is a heading.
        hundred[2].ParentId = hundred[1].Id;
        hundred[2].Position = 1;

        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = filed.One, Stages = "{}", Version = 1, UpdatedAt = now, UpdatedBy = "Ada",
            Levels = JsonSerializer.Serialize(new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard") }, LadderWrites.Json),
        });
        var search = new EfHatchArea
        {
            ProjectId = filed.Climbing, Position = 1, Name = "Search", CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now, GoalLevel = 3,
        };
        db.Areas.Add(search);
        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = filed.Climbing, Stages = "{}", Version = 1, UpdatedAt = now, UpdatedBy = "Ada",
            Levels = JsonSerializer.Serialize(
                Enumerable.Range(1, 3).ToDictionary(
                    level => level.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    level => new LadderLevelDto(Files: LadderFiles.Epic, Capabilities: [new LadderCapabilityDto(null, $"standard {level}", null)])),
                LadderWrites.Json),
        });
        await db.SaveChangesAsync();
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = filed.Climbing, AreaId = search.Id, RaisedByName = "Ada", StartedAt = now.AddDays(-1),
        };
        db.AreaClimbs.Add(climb);
        await db.SaveChangesAsync();
        // The level's issue is filed and open, and a capability at it does not hold yet: the climb goes on there.
        var work = db.Issues.Single(i => i.ProjectId == filed.Climbing);
        db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = work.Id, ProjectId = filed.Climbing, AreaId = search.Id, Level = 1, FiledAt = now.AddDays(-1),
        });
        db.Capabilities.Add(new EfHatchCapability
        {
            IssueId = work.Id, Position = 1, Statement = "Search answers", HowToTell = "look", AreaId = search.Id, Level = 1,
            CreatedBy = "Ada", CreatedAt = now, UpdatedAt = now,
        });

        db.AreaLevels.Add(new EfHatchAreaLevel { ProjectId = filed.One, AreaId = alerts.Id, Level = 0, At = now.AddDays(-3), Cause = AreaLevelCause.Added });
        var ask = db.Issues.Single(i => i.ProjectId == filed.One);
        db.AreaShapings.Add(new EfHatchAreaShaping
        {
            ProjectId = filed.One, AreaId = alerts.Id, RequestedBy = "Ada", RequestedAt = now.AddDays(-1), IssueId = ask.Id, FiledAt = now.AddDays(-1),
        });

        EfHatchAreaNumber Number(string name, int daysAgo, decimal value) => new()
        {
            ProjectId = filed.One, AreaId = alerts.Id, Name = name, Day = today.AddDays(-daysAgo), Value = value, PostedBy = "Ada", PostedAt = now,
        };
        db.AreaNumbers.AddRange(
            Number("visits", 0, 1204), Number("visits", 7, 1075), Number("visits", 28, 899),
            Number("sales", 0, 96), Number("sales", 7, 100));
        await db.SaveChangesAsync();

        return alerts.Id;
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
        public string Name { get; set; } = "";

        public string Text { get; set; } = "";

        public bool Under { get; set; }

        public bool Heading { get; set; }

        public double Left { get; set; }
    }

    private sealed class PageRead
    {
        public Row[] Rows { get; set; } = [];

        public int Drawn { get; set; }

        public double Offset { get; set; }

        public string[] Projects { get; set; } = [];

        public string More { get; set; } = "";

        public string[] Short { get; set; } = [];

        public double Inner { get; set; }

        public double Scroll { get; set; }
    }
}
