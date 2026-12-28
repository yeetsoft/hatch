using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3959's Pace dialog, rendered: the three settings an owner changes and saves once, a refused number beside its own
/// box with the rest saved, the chart behind reading itself again, the sentences a caller who does not own the project
/// reads, an allowance whose setter no longer owns it, and the project dialog's link in. The owner is run at the desktop
/// viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, each in the light and the dark theme, against
/// the real API serving the built bundle.
///
/// <para>One project with a ladder whose levels 2 and 3 file an epic and one place for climbs, so that of two areas with
/// a goal one climbs and one waits. A second project with no ladder, for the Project select.</para>
/// </summary>
public class ReadinessPacePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Dialog = "[role=dialog]:has(h3:text-is(\"Pace\"))";
    private const string Press = ".hatch-readiness-pace-press";
    private const string Line = ".hatch-readiness-goal__climb";
    private const string Climbs = $"{Dialog} [data-pace=climbs]";
    private const string Allowance = $"{Dialog} [data-pace=allowance]";
    private const string Shaping = $"{Dialog} [data-pace=shaping]";
    private const string Saved = $"{Dialog} p[role=status]:text-is(\"Saved.\")";
    private const string HoldsNothing = "The allowance holds nothing until an owner sets it again.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_ReadsWhereTheProjectStands_AndSavesOnce_AtTheDesktopProfile() =>
        OwnerAsync("ReadinessPaceOwnerDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_ReadsWhereTheProjectStands_AndSavesOnce_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return OwnerAsync("ReadinessPaceOwnerPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private Task OwnerAsync(string name, string profileName, DeviceProfile? profile) =>
        RunAsync(name, profile, async (harness, deadline, baseUrl) =>
        {
            await deadline.BoundAsync("filing a second project", () => FileSecondAsync(baseUrl));
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await OpenPaceAsync(harness, deadline);

            Assert.Equal("1", await ValueAsync(harness, deadline, Climbs));
            Assert.Equal("0", await ValueAsync(harness, deadline, Allowance));
            Assert.Equal("5", await ValueAsync(harness, deadline, Shaping));
            await SaysAsync(harness, deadline, Climbs, "Up to 1 area climbs at once. Past that, an area waits in line for a place.");
            await SaysAsync(harness, deadline, Climbs, "1 climbing now, 1 waiting for a place.");
            await SaysAsync(harness, deadline, Allowance, "Agents only advise: an agent's yes starts no pitch.");
            await SaysAsync(harness, deadline, Allowance, "A start is on the owner's authority.");
            await SaysAsync(harness, deadline, Allowance, "0 started in the last 24 hours, 0 pitches waiting.");
            await SaysAsync(harness, deadline, Shaping, "0 filed in the last 24 hours, 0 asks waiting.");
            await ShootAsync(harness, deadline, $"pace-owner-{profileName}");
            await AssertFitsAsync(harness, deadline);

            if (profile is not null)
            {
                // The dialog scrolls on a phone, so the last setting is brought into view and looked at too.
                await harness.EvaluateOnAsync<bool>(deadline, "scrolling to the last setting", $"{Shaping} p:last-child",
                    "(el) => { el.scrollIntoView({ block: 'end' }); return true; }");
                await ShootAsync(harness, deadline, $"pace-owner-{profileName}-end");

                foreach (var selector in new[] { Press, $"{Climbs} input", $"{Allowance} input", $"{Shaping} input" })
                {
                    var height = await harness.EvaluateOnAsync<double>(
                        deadline, $"measuring {selector}", selector, "(el) => el.getBoundingClientRect().height");
                    Assert.True(height >= 44, $"{selector} is {height}px tall on a phone");
                }
            }

            // A project with no ladder says what needs one, and counts neither climbs nor pitches.
            await deadline.BoundAsync("picking the second project", () =>
                harness.Page!.Locator($"{Dialog} select").SelectOptionAsync(new SelectOptionValue { Label = "ZED · Zed" }));
            await SaysAsync(harness, deadline, Climbs, "Climbs need a ladder.");
            await SaysAsync(harness, deadline, Allowance, "It acts only in a project with a ladder.");
            await deadline.BoundAsync("picking the first project", () =>
                harness.Page!.Locator($"{Dialog} select").SelectOptionAsync(new SelectOptionValue { Label = "CLS · Climbing" }));

            await TypeAsync(harness, deadline, Allowance, "5");
            await TypeAsync(harness, deadline, Shaping, "12");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForVisibleAsync(deadline, Saved);
            await SaysAsync(harness, deadline, Allowance,
                "Agents may start up to 5 of this project's own pitches a day. Past that, an agent's yes only advises, and the pitch waits.");
            await SaysAsync(harness, deadline, Shaping,
                "Hatch files up to 12 shaping tickets a day. Past that, an ask waits, and is filed oldest first as room opens, on a look every 15 minutes.");
            await ShootAsync(harness, deadline, $"pace-saved-{profileName}");

            await harness.GoToAsync(deadline, "/portfolio?view=report");
            await OpenPaceAsync(harness, deadline);
            Assert.Equal("5", await ValueAsync(harness, deadline, Allowance));
            Assert.Equal("12", await ValueAsync(harness, deadline, Shaping));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedNumber_ShowsTheServersSentenceBesideItsBox_AndTheOthersAreSaved() =>
        RunAsync("ReadinessPaceRefusal", null, async (harness, deadline, baseUrl) =>
        {
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await OpenPaceAsync(harness, deadline);

            await TypeAsync(harness, deadline, Climbs, "101");
            await TypeAsync(harness, deadline, Allowance, "-1");
            await TypeAsync(harness, deadline, Shaping, "12");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");

            await harness.WaitForVisibleAsync(deadline, $"{Climbs} .hatch-field__error:text-is(\"areas climbing at once is 1 to 100\")");
            await harness.WaitForVisibleAsync(deadline, $"{Allowance} .hatch-field__error:text-is(\"an agent allowance is 0 to 100 pitches a day\")");
            await harness.WaitForVisibleAsync(deadline, $"{Dialog} p[role=status]:text-is(\"The other changes are saved.\")");
            Assert.Equal("101", await ValueAsync(harness, deadline, Climbs));
            Assert.Equal("-1", await ValueAsync(harness, deadline, Allowance));
            await ShootAsync(harness, deadline, "pace-refused");

            var held = await deadline.BoundAsync("reading the project", () => ProjectAsync(harness.Services, "CLS"));
            Assert.Equal(12, held.ShapingDailyLimit);
            Assert.Equal(1, held.AreasClimbingAtOnce);
            Assert.Equal(0, held.AgentAllowancePerDay);
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RaisingTheNumberClimbingAtOnce_ChangesTheOpenAreasLine_WithNoReload() =>
        RunAsync("ReadinessPaceRaise", null, async (harness, deadline, baseUrl) =>
        {
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            var row = ".hatch-readiness-row__title:text-is(\"Billing\")";
            await harness.WaitForVisibleAsync(deadline, row);
            await harness.ClickAsync(deadline, row);
            await harness.WaitForVisibleAsync(deadline, $"{Line}:text-is(\"Waiting for a place, 1st in line.\")");
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__paceMark = 1; return true; }");

            await OpenPaceAsync(harness, deadline);
            await TypeAsync(harness, deadline, Climbs, "2");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForVisibleAsync(deadline, Saved);
            await SaysAsync(harness, deadline, Climbs, "2 climbing now, 0 waiting for a place.");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            await harness.WaitForVisibleAsync(deadline, $"{Line}:has-text(\"Climbing to Level 2\")");
            Assert.Equal(1, await harness.EvaluateAsync<int>(deadline, "reading the mark", "() => window.__paceMark ?? 0"));
            await ShootAsync(harness, deadline, "pace-raised");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ANonOwner_ReadsSentences_WithNoBoxAndNoSave() =>
        RunAsync("ReadinessPaceNonOwner", null, async (harness, deadline, baseUrl) =>
        {
            await deadline.BoundAsync("taking the project's members away", () => DisownAsync(harness.Services, "CLS"));
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await OpenPaceAsync(harness, deadline);

            await SaysAsync(harness, deadline, Climbs, "Up to 1 area climbs at once. Past that, an area waits in line for a place.");
            await SaysAsync(harness, deadline, Climbs, "1 climbing now, 1 waiting for a place.");
            await SaysAsync(harness, deadline, Allowance, "Agents only advise: an agent's yes starts no pitch.");
            await SaysAsync(harness, deadline, Shaping, "0 filed in the last 24 hours, 0 asks waiting.");
            await ShootAsync(harness, deadline, "pace-non-owner");

            Assert.Equal(0, await CountAsync(harness, deadline, $"{Dialog} input"));
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Dialog} button:text-is(\"Save\")"));
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Done\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsAnAllowanceThatHoldsNothingAgain() =>
        RunAsync("ReadinessPaceOrphaned", null, async (harness, deadline, baseUrl) =>
        {
            await deadline.BoundAsync("setting an allowance by somebody who has left", () => OrphanAsync(harness.Services, "CLS", 8));
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report");
            await OpenPaceAsync(harness, deadline);

            await SaysAsync(harness, deadline, Allowance, HoldsNothing);
            Assert.Equal("", await ValueAsync(harness, deadline, Allowance));
            Assert.Equal("8", await harness.EvaluateOnAsync<string>(
                deadline, "reading the placeholder", $"{Allowance} input", "(el) => el.placeholder"));
            await ShootAsync(harness, deadline, "pace-orphaned");

            // The same number, typed again, is how an owner takes it up.
            await TypeAsync(harness, deadline, Allowance, "8");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForVisibleAsync(deadline, Saved);
            Assert.Equal("8", await ValueAsync(harness, deadline, Allowance));
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Allowance} p:text-is(\"{HoldsNothing}\")"));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheProjectDialogsLink_OpensThePace_AndClosingTakesItOutOfTheAddress() =>
        RunAsync("ReadinessPaceLink", null, async (harness, deadline, baseUrl) =>
        {
            await harness.OpenAsync(deadline, baseUrl, "/projects");
            await harness.ClickAsync(deadline, "tr:has(code:text-is(\"CLS\")) button:text-is(\"Edit\")");
            var edit = "[role=dialog]:has(h3:text-is(\"Edit CLS\"))";
            var link = $"{edit} a:text-is(\"Portfolio\")";
            await harness.WaitForVisibleAsync(deadline, link);
            Assert.Equal(0, await CountAsync(harness, deadline, $"{edit} label:has-text(\"Areas climbing at once\")"));
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the link into view", link,
                "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "pace-project-dialog")}");

            await harness.ClickAsync(deadline, link);
            await harness.WaitForVisibleAsync(deadline, $"{Climbs} input");
            Assert.Contains("pace=CLS", harness.Page!.Url);

            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            Assert.DoesNotContain("pace=", harness.Page!.Url);
            Assert.Contains("scope=CLS", harness.Page!.Url);
        });

    /// <summary>The browser, the host and the first project, then the case.</summary>
    private static async Task RunAsync(
        string name, DeviceProfile? profile, Func<E2eHarness, Deadline, string, Task> body)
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
            await deadline.BoundAsync("filing a project with a ladder and two climbs", () => FileAsync(baseUrl, harness.Services));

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

    private static async Task OpenPaceAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.WaitForVisibleAsync(deadline, Press);
        await harness.ClickAsync(deadline, Press);
        // The settings are drawn once the project has been read.
        await harness.WaitForVisibleAsync(deadline, Climbs);
    }

    private static Task<string> ValueAsync(E2eHarness harness, Deadline deadline, string setting) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {setting}", $"{setting} input", "(el) => el.value");

    private static Task TypeAsync(E2eHarness harness, Deadline deadline, string setting, string text) =>
        deadline.BoundAsync($"typing {text}", () => harness.Page!.Locator($"{setting} input").FillAsync(text));

    private static Task SaysAsync(E2eHarness harness, Deadline deadline, string setting, string sentence) =>
        harness.WaitForVisibleAsync(deadline, $"{setting} p:text-is(\"{sentence}\")");

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    /// <summary>The page as it stands, saved in the dark theme and then the light one.</summary>
    private async Task ShootAsync(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", """
                (theme) => {
                  document.documentElement.setAttribute('data-theme', theme);
                  return true;
                }
                """, theme);
            // A shot taken while the dialog is still opening, or the theme still turning, is faint.
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the page to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{theme}")}");
        }
    }

    private static async Task AssertFitsAsync(E2eHarness harness, Deadline deadline)
    {
        var fits = await harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
        Assert.True(
            fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
            $"the page scrolls sideways: {fits}");
    }

    private static async Task<EfHatchProject> ProjectAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        return await db.Projects.AsNoTracking().SingleAsync(p => p.Key == key);
    }

    /// <summary>Removes every member of <paramref name="key"/>, so the caller no longer owns it.</summary>
    private static async Task DisownAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var project = await db.Projects.SingleAsync(p => p.Key == key);
        db.ProjectMembers.RemoveRange(await db.ProjectMembers.Where(m => m.ProjectId == project.Id).ToListAsync());
        await db.SaveChangesAsync();
    }

    /// <summary>Gives <paramref name="key"/> an allowance set by a person who holds no <c>ProjectMembers</c> row.</summary>
    private static async Task OrphanAsync(IServiceProvider services, string key, int perDay)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var project = await db.Projects.SingleAsync(p => p.Key == key);
        project.AgentAllowancePerDay = perDay;
        project.AgentAllowanceSetBy = Guid.NewGuid();
        await db.SaveChangesAsync();
    }

    /// <summary>A second project with one area and no ladder, after the first by key.</summary>
    private static async Task FileSecondAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ZED", "Zed"));
        await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Reports"));
    }

    /// <summary>The first project: a ladder, one place for climbs, and two areas at level 1 with a goal of 3.</summary>
    private static async Task FileAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CLS", "Climbing"));

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            LadderLevelDto Files(int level) =>
                new(Files: LadderFiles.Epic, Capabilities: [new LadderCapabilityDto(null, $"Standard for level {level}", null)]);
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = project.Id,
                Stages = "{}",
                Levels = JsonSerializer.Serialize(
                    new Dictionary<string, LadderLevelDto> { ["2"] = Files(2), ["3"] = Files(3) }, LadderWrites.Json),
                Version = 1,
                UpdatedAt = DateTimeOffset.UtcNow,
                UpdatedBy = "Ada",
            });
            (await db.Projects.SingleAsync(p => p.Id == project.Id)).AreasClimbingAtOnce = 1;
            await db.SaveChangesAsync();
        }

        foreach (var name in new[] { "Partner API", "Billing" })
        {
            var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(name));
            var held = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities",
                new { statement = $"{name} has a key", howToTell = "Look at it", areaId = area.Id, level = 1 });
            await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                http, $"/api/capabilities/{held.Id}/verdicts", new("holds", "the code", "abc1234"));
            using var response = await http.PutAsJsonAsync($"/api/areas/{area.Id}/goal", new AreaGoalRequest(3), Web);
            Assert.True(response.IsSuccessStatusCode, $"PUT goal answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        using var climbing = services.CreateScope();
        await ActivatorUtilities.CreateInstance<ClimbJob>(climbing.ServiceProvider).RunAsync(CancellationToken.None);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
