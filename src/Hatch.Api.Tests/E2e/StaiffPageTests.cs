using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4004's acceptance, rendered: the Chief of Staiff's page at <c>/staiff</c>, written to as well as read,
/// in the four states it has. Off with no part row; quiet, with a runner and a run of looks that made no
/// pass; with passes, threads and a day's passes used, where a thread is corrected and another deleted,
/// Look now says why it will not, the form is saved, and Look now then asks; and stopped, the runner's key
/// revoked, where an admin finds the attention panel's row to the page. A second person, who is not an
/// admin, then reads the settings as text with no control.
/// Above all of it, in every state, is HA-3974's chart of the hours waited week by week: twelve weeks, the last
/// one striped and "so far", and once there are passes the first one's week marked.
/// Run at the desktop viewport and at the iPhone 14 Pro profile in Chromium, where nothing may scroll
/// sideways and a control is at least 44px tall: WebKit will not keep the sign-in cookie, a
/// <c>__Secure-</c> one on plain http, which the other walled cases avoid the same way. Each state is
/// saved as a PNG beside the case's other artifacts.
/// </summary>
public class StaiffPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Runner = "staiff-runner";
    private const string NoPassesWhy = "its sandbox has no disk left to hold a checkout, and clearing the old ones did not free enough";
    private const string Markup = "<img src=x onerror=alert(1)>";
    private const string Headings = "() => [...document.querySelectorAll('.hatch-staiff-heading')].map((h) => h.textContent)";
    private const string Settings = "section[aria-labelledby=\"staiff-settings\"]";
    private const string Rows = ".hatch-staiff-rows li";
    private const string Notebook = "section[aria-labelledby=\"staiff-notebook\"] .hatch-staiff-rows > li";
    private const string Weeks = ".hatch-staiff-weeks tbody tr";
    private const string Chart = "Hours waited, week by week";
    private const string Note = "section[aria-labelledby=\"staiff-weeks\"] .hatch-staiff-note";
    private const string WaitingTitle = "waits for a person";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePage_WritesToThePart_InAllFourStates_AtTheDesktopProfile() => RunAsync("StaiffPageDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePage_WritesToThePart_InAllFourStates_AtThePhoneProfile() =>
        RunAsync("StaiffPagePhone", "phone", DeviceProfile.IPhone14ProChromium);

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
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await SignedOut.AddPersonAsync(harness, deadline, "Mary Maple", PersonRole.Admin);
            var sam = await SignedOut.AddPersonAsync(harness, deadline, "Sam Spruce", PersonRole.User);
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, mary, "the page");

            // Work finished in the weeks before there was a part, seeded before the page first keeps those weeks.
            await SeedFinishedAsync(harness, deadline);

            // 1. Off: there is no part row, so the page is its header, the chart, "Off" with what the part is, and Settings.
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, "#staiff-settings");
            await harness.WaitForVisibleAsync(deadline, $"{Weeks} >> nth=11");
            await harness.WaitForVisibleAsync(deadline, $"{Note}:has-text(\"1 ticket on the waiting list is still waiting\")");
            Assert.Equal([Chart, "Off", "What it may do", "Settings"], await ReadHeadingsAsync(harness, deadline));
            await AssertChartAsync(harness, deadline, profile is not null, firstPassMarks: 0);

            // Scoped to a project with nothing finished, every week reads zero.
            await harness.GoToAsync(deadline, "/staiff?scope=OTH");
            await harness.WaitForVisibleAsync(deadline, $"{Weeks} >> nth=11");
            Assert.Equal(12, await CountAsync(harness, deadline, $"{Weeks}:has(td:text-is(\"0%\"))"));
            await harness.WaitForVisibleAsync(deadline, $"{Note}:has-text(\"1 ticket on the waiting list is still waiting, 5 h so far\")");
            await harness.GoToAsync(deadline, "/staiff?scope=E2E");
            await harness.WaitForVisibleAsync(deadline, $"{Note}:has-text(\"No ticket is on the waiting list now\")");

            // Taken off the list again before there is a part, which would otherwise wake for it.
            await SetWaitingAsync(harness, deadline, false);
            await harness.WaitForVisibleAsync(deadline, ".hatch-staiff-note:has-text(\"the board's own part\")");
            await harness.WaitForVisibleAsync(deadline, $"{Settings} select");
            Assert.Equal(0, await CountAsync(harness, deadline, "button:text-is(\"Look now\")"));
            Assert.Equal(0, await CountAsync(harness, deadline, "#staiff-notebook, #staiff-passes, #staiff-waiting"));
            await AssertFitsAsync(harness, deadline, $"off at the {profileName} profile", profile is not null);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"off-{profileName}")}");

            // 2. Quiet: a part with a runner that is here, and a run of 312 looks that made no pass.
            var runner = await SeedQuietAsync(harness, deadline);
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, "button:text-is(\"Look now\")");
            Assert.Equal([Chart, "On", "What waits on you", "Notebook", "Passes", "What it may do", "Settings"], await ReadHeadingsAsync(harness, deadline));
            await harness.WaitForVisibleAsync(deadline, $".hatch-staiff-state:has-text(\"Runner {Runner}\")");
            // The session cannot take a pass, and says why: the long reason must wrap rather than overflow.
            await harness.WaitForVisibleAsync(deadline, $".hatch-staiff-state:has-text(\"no passes: {NoPassesWhy}\")");
            // The job runs every minute and counts a look into the run, so 312 may have become a few more.
            await WaitForTextAsync(harness, deadline, Rows, new Regex(@"Looked 31\d times, nothing changed"));
            await AssertFitsAsync(harness, deadline, $"quiet at the {profileName} profile", profile is not null);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"quiet-{profileName}")}");

            // 3. With passes: threads, a done pass, a refused one and a lost one, and a day's passes all used.
            var done = await SeedPassesAsync(harness, deadline, runner);
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, "#staiff-passes");
            Assert.Equal([Chart, "On", "What waits on you", "Notebook", "Passes", "What it may do", "Settings"], await ReadHeadingsAsync(harness, deadline));
            await harness.WaitForVisibleAsync(deadline, $"{Rows}:has-text(\"Corrected by Ada Alder\")");
            await harness.WaitForVisibleAsync(deadline, $"{Rows}:has-text(\"Refused: it broke a rule\")");
            await harness.WaitForVisibleAsync(deadline, $"{Rows}:has-text(\"Lost: the runner never finished it\")");

            // The done pass opens to what it was given, said, did, its cost, its notebook and its answers; markup is text.
            var pass = $"{Rows}:has(.hatch-staiff-toggle:has-text(\"Done\"))";
            await harness.ClickAsync(deadline, $"{pass} .hatch-staiff-toggle");
            foreach (var section in new[] { "Given", "Said", "Did", "Cost", "Notebook", "Its answers" })
                await harness.WaitForVisibleAsync(deadline, $"{pass} .hatch-staiff-label:has-text(\"{section}\"), {pass} h3:has-text(\"{section}\")");
            await harness.WaitForVisibleAsync(deadline, $"{pass} :text(\"{Markup}\")");
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-page img"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"passes-{profileName}")}");
            await AssertChartAsync(harness, deadline, profile is not null, firstPassMarks: 1);
            await harness.EvaluateOnAsync<bool>(
                deadline, "scrolling the last week into view", $"{Weeks}:last-child", "el => { el.scrollIntoView({ block: 'end' }); return true; }");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"weeks-{profileName}")}");

            // Edit a thread in place: the row then says who corrected it, and its words are text.
            var kept = $"{Notebook}:has-text(\"the release\")";
            await harness.ClickAsync(deadline, $"{kept} button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, $"{kept} input[type=\"datetime-local\"]");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"editing-{profileName}")}");
            await harness.FillAsync(deadline, $"{kept} label:has-text(\"Watching\") input", $"new words {Markup}");
            await harness.ClickAsync(deadline, $"{kept} button:text-is(\"Save\")");
            await harness.WaitForVisibleAsync(deadline, $"{kept}:has-text(\"Watching: new words {Markup}\"):has-text(\"Corrected by Mary Maple\")");
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-page img"));

            // Delete the other: it asks first, and the row goes.
            var dropped = $"{Notebook}:has-text(\"drop this thread\")";
            await harness.AcceptNextDialogAsync(deadline);
            await harness.ClickAsync(deadline, $"{dropped} button:text-is(\"Delete\")");
            await harness.WaitForHiddenAsync(deadline, dropped);

            // Look now says why it will not: the three passes of the day are used. The sentence is the server's.
            await harness.ClickAsync(deadline, "button:text-is(\"Look now\")");
            await harness.WaitForVisibleAsync(deadline, "[role=\"alert\"]:has-text(\"all 3 of its passes in the last 24 hours\")");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"look-refused-{profileName}")}");

            // The form carries the live runner; saving 48 a day lets Look now ask.
            await harness.WaitForVisibleAsync(deadline, $"{Settings} select");
            Assert.Equal(Runner, await harness.EvaluateAsync<string>(deadline, "reading the runner box", $"() => document.querySelector('{Settings} select').value"));
            await harness.FillAsync(deadline, $"{Settings} label:has-text(\"Most passes in a day\") input", "48");
            // The button is disabled before the save has landed, so the wait is on the save's own answer.
            await deadline.BoundAsync("saving the settings", () => harness.Page!.RunAndWaitForResponseAsync(
                () => harness.ClickAsync(deadline, $"{Settings} button:text-is(\"Save\")"),
                r => r.Request.Method == "PUT" && r.Url.EndsWith("/api/parts/board")));
            await harness.ClickAsync(deadline, "button:text-is(\"Look now\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-staiff-note:has-text(\"Mary Maple asked for a look\")");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"asked-{profileName}")}");
            await ShotOfSettingsAsync(harness, deadline, $"saved-settings-{profileName}");
            await AssertFitsAsync(harness, deadline, $"with passes at the {profileName} profile", profile is not null);

            await using (var read = await ReadPartAsync(harness, deadline))
                Assert.Equal((48, 1), (read.PassesPerDay, read.Threads));

            // 4. Stopped: the runner's key is revoked. The page says so in words, and the attention panel has a row to it.
            await RevokeAsync(harness, deadline, runner);
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, "#staiff-state:text-is(\"Stopped\")");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"stopped-{profileName}")}");
            await ShotOfSettingsAsync(harness, deadline, $"stopped-settings-{profileName}");
            await harness.WaitForTopBarAsync(deadline);
            await harness.ClickAsync(deadline, E2eHarness.AttentionSelector);
            await harness.WaitForVisibleAsync(deadline, ".hatch-attention-panel a.hatch-attention-row[href$=\"/staiff\"]");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"stopped-attention-{profileName}")}");

            // An ordinary person reads the same settings as text, with nothing to press in them.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, sam, "the same browser");
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, $"{Settings} li:text-is(\"Most passes in a day: 48\")");
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Settings} input, {Settings} select, {Settings} button"));
            await AssertFitsAsync(harness, deadline, $"the user's at the {profileName} profile", profile is not null);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"user-{profileName}")}");
            await ShotOfSettingsAsync(harness, deadline, $"user-settings-{profileName}");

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
    /// Twelve weeks, the last striped and "so far", the table no wider than its box, and on a phone each row a
    /// wrapped block. Two finished weeks and the current one have hours, so three bars are drawn.
    /// </summary>
    private static async Task AssertChartAsync(E2eHarness harness, Deadline deadline, bool phone, int firstPassMarks)
    {
        await harness.WaitForVisibleAsync(deadline, $"{Weeks} >> nth=11");
        Assert.Equal(12, await CountAsync(harness, deadline, Weeks));
        Assert.Equal(1, await CountAsync(harness, deadline, ".hatch-staiff-week-fill-open"));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{Weeks}:last-child :text-is(\"so far\")"));
        Assert.Equal(firstPassMarks, await CountAsync(harness, deadline, $"{Weeks} :text-is(\"First pass\")"));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{Weeks}:has-text(\"3 h\")"));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{Weeks}:has-text(\"6 h\")"));
        await harness.WaitForVisibleAsync(deadline, $"{Note}:has-text(\"the waiting list\")");
        await harness.WaitForVisibleAsync(deadline, ".hatch-staiff-week-fill-open");

        var fits = await harness.EvaluateAsync<bool>(deadline, "measuring the chart", """
            () => {
              const table = document.querySelector('.hatch-staiff-weeks');
              return table.scrollWidth <= table.parentElement.clientWidth;
            }
            """);
        Assert.True(fits, "the chart is wider than its box");

        var display = await harness.EvaluateAsync<string>(
            deadline, "reading a week's layout", "() => getComputedStyle(document.querySelector('.hatch-staiff-weeks tbody tr')).display");
        Assert.Equal(phone ? "flex" : "table-row", display);
    }

    /// <summary>Three finished stories: one held three hours a fortnight ago, one six hours five weeks ago, and one an hour this week.</summary>
    private static Task SeedFinishedAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("seeding finished work", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var now = DateTimeOffset.UtcNow;

            var statuses = await db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();
            var backlog = statuses.First();
            var doing = statuses.First(s => s.IsWip && !s.IsTerminal && !s.IsDeferred);
            var done = statuses.First(s => s.IsTerminal);

            var project = new EfHatchProject { Key = "E2E", Name = "Waits", CreatedAt = now.AddDays(-90) };
            var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = now.AddDays(-90) };
            db.Projects.AddRange(project, other);
            await db.SaveChangesAsync();

            // Human work in the second column, unmoved for five hours: on the waiting list, and in no week.
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = other.Id, Number = 1, Type = "story", Title = WaitingTitle, Description = "", StatusId = statuses[1].Id,
                HumanWork = true, Rank = 1024, CreatedBy = "ann", CreatedAt = now.AddHours(-5), UpdatedAt = now.AddHours(-5),
            });
            await db.SaveChangesAsync();

            // Half way from this Monday to now is in the current week and in the past, whenever the case runs.
            var monday = now.UtcDateTime.Date.AddDays(-(((int)now.UtcDateTime.DayOfWeek + 6) % 7));
            var thisWeek = now - (now - new DateTimeOffset(monday, TimeSpan.Zero)) / 2;

            var number = 0;
            foreach (var (finished, held) in new[] { (now.AddDays(-14), 3), (now.AddDays(-35), 6), (thisWeek, 1) })
            {
                var issue = new EfHatchIssue
                {
                    ProjectId = project.Id, Number = ++number, Type = "story", Title = $"held {held} hours", Description = "",
                    StatusId = done.Id, Rank = 1024 * number, CreatedBy = "ann", CreatedAt = now.AddDays(-80), UpdatedAt = now.AddDays(-80),
                };
                db.Issues.Add(issue);
                await db.SaveChangesAsync();

                string Moved(EfHatchStatus from, EfHatchStatus to) =>
                    $$"""{"from":"{{from.Name}}","to":"{{to.Name}}","fromId":{{from.Id}},"toId":{{to.Id}}}""";
                EfHatchIssueEvent Event(string kind, DateTimeOffset at, string? payload = null) =>
                    new() { IssueId = issue.Id, Actor = "ann", Kind = kind, At = at, Payload = payload };

                db.IssueEvents.AddRange(
                    Event(EfHatchIssueEvent.StatusChanged, finished.AddHours(-10), Moved(backlog, doing)),
                    Event(EfHatchIssueEvent.Held, finished.AddHours(-9)),
                    Event(EfHatchIssueEvent.Resumed, finished.AddHours(-9 + held)),
                    Event(EfHatchIssueEvent.StatusChanged, finished, Moved(doing, done)));
                await db.SaveChangesAsync();
            }
        });

    private static Task SetWaitingAsync(E2eHarness harness, Deadline deadline, bool waiting) =>
        deadline.BoundAsync("changing what waits", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var issue = await db.Issues.SingleAsync(i => i.Title == WaitingTitle);
            issue.HumanWork = waiting;
            await db.SaveChangesAsync();
        });

    /// <summary>The page scrolls inside its own frame, so a shot of a section below the fold needs it brought up first.</summary>
    private async Task ShotOfSettingsAsync(E2eHarness harness, Deadline deadline, string label)
    {
        await harness.EvaluateOnAsync<bool>(deadline, "scrolling Settings into view", "#staiff-settings", "el => { el.scrollIntoView(); return true; }");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");
    }

    private static Task<string[]> ReadHeadingsAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string[]>(deadline, "reading the section headings", Headings);

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    /// <summary>Waits for the text of the elements matching <paramref name="selector"/>, together, to match.</summary>
    private static Task WaitForTextAsync(E2eHarness harness, Deadline deadline, string selector, Regex pattern) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {pattern}",
            "([s, p]) => new RegExp(p).test([...document.querySelectorAll(s)].map((e) => e.textContent).join('\\n'))",
            new object[] { selector, pattern.ToString() });

    /// <summary>A part with a live runner and a stretch of 312 looks that made no pass; the key is the one the part names.</summary>
    private static Task<Guid> SeedQuietAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("seeding a quiet part", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var app = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var now = DateTimeOffset.UtcNow;

            var key = new EfApiKey { Name = Runner, Prefix = "hatch_ak_abc", Hash = [1], CreatedAt = now.AddDays(-2) };
            app.ApiKeys.Add(key);
            await app.SaveChangesAsync();

            db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = key.Id, Kind = "loop", State = "running", StartedAt = now.AddHours(-1), LastSeenAt = now,
                Passes = false, PassesWhy = NoPassesWhy,
            });
            var part = new EfHatchPart
            {
                Name = EfHatchPart.Board, ApiKeyId = key.Id, GlanceModel = "haiku", LookModel = "sonnet",
                GapMinutes = 15, PassesPerDay = 3, OnSince = now.AddDays(-1),
            };
            db.Parts.Add(part);
            await db.SaveChangesAsync();

            db.PartLooks.Add(new EfHatchPartLook { PartId = part.Id, FirstAt = now.AddHours(-5), LastAt = now.AddMinutes(-1), Looks = 312 });
            await db.SaveChangesAsync();
            return key.Id;
        });

    /// <summary>
    /// Two threads, one already corrected by a person; and three passes inside a day - the lost one oldest, so the
    /// part is not judged stopped for it - one done with a notebook before and after and markup in its texts.
    /// </summary>
    private static Task<long> SeedPassesAsync(E2eHarness harness, Deadline deadline, Guid runner) =>
        deadline.BoundAsync("seeding the passes", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var now = DateTimeOffset.UtcNow;
            var part = await db.Parts.SingleAsync();

            db.PartThreads.AddRange(
                new EfHatchPartThread
                {
                    PartId = part.Id, Thing = "the release", Watching = "the old words", Expects = "it ships",
                    LookAt = now.AddHours(3), CreatedAt = now.AddHours(-5), UpdatedAt = now.AddHours(-5),
                },
                new EfHatchPartThread
                {
                    PartId = part.Id, Thing = "drop this thread", Watching = "something to forget", Expects = "nothing",
                    LookAt = now.AddHours(4), CreatedAt = now.AddHours(-5), UpdatedAt = now.AddHours(-5),
                },
                new EfHatchPartThread
                {
                    PartId = part.Id, Thing = "the build", Watching = "the train", Expects = "it moves",
                    LookAt = now.AddHours(5), CreatedAt = now.AddHours(-5), UpdatedAt = now.AddHours(-4),
                    CorrectedBy = "Ada Alder", CorrectedAt = now.AddHours(-4),
                });

            string Note(string watching) =>
                $$"""[{"id":1,"subject":"the release","watching":"{{watching}}","expects":"it ships","lookAt":"{{now.AddHours(3):o}}","corrected":false}]""";

            db.PartPasses.Add(new EfHatchPartPass
            {
                PartId = part.Id, CreatedAt = now.AddHours(-3), EndedAt = now.AddHours(-3).AddMinutes(16), Outcome = EfHatchPartPass.Lost,
                Why = "the runner never finished it", Head = "head\n", GlanceText = "head\n[]", NotebookBefore = "[]",
            });
            db.PartPasses.Add(new EfHatchPartPass
            {
                PartId = part.Id, CreatedAt = now.AddHours(-2), EndedAt = now.AddHours(-2).AddMinutes(1), Outcome = EfHatchPartPass.Refused,
                Why = "it broke a rule", Head = "head\n", GlanceText = "head\n[]", NotebookBefore = "[]",
            });
            var done = new EfHatchPartPass
            {
                PartId = part.Id, CreatedAt = now.AddHours(-1), EndedAt = now.AddHours(-1).AddMinutes(1), Outcome = EfHatchPartPass.Done,
                WokeBy = """[{"kind":"time","sentence":"a thread is due"}]""",
                Head = $"The board, as given {Markup}\n", GlanceText = $"The board, as given {Markup}\n{Note("the old words")}",
                GlanceAnswer = $"{{\"say\":[]}} {Markup}", GlanceModel = "haiku", GlanceTokens = 1200, GlanceCost = 0.0042m,
                NotebookBefore = Note("the old words"), NotebookAfter = Note($"the new words {Markup}"),
                Say = $$"""[{"text":"It said {{Markup}}","ticket":null}]""",
                Proposals = $$"""[{"kind":"nudge {{Markup}}","ticket":"E2E-1","reason":"stale {{Markup}}"}]""",
                Read = "[]", Seen = "[]",
            };
            db.PartPasses.Add(done);
            await db.SaveChangesAsync();
            return done.Id;
        });

    private static Task RevokeAsync(E2eHarness harness, Deadline deadline, Guid runner) =>
        deadline.BoundAsync("revoking the runner's key", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var app = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await app.ApiKeys.Where(k => k.Id == runner).ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, DateTimeOffset.UtcNow));
        });

    private sealed record PartRead(int PassesPerDay, int Threads) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>What the database holds of the part: its passes a day, and how many threads are not deleted.</summary>
    private static Task<PartRead> ReadPartAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reading the part back", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var part = await db.Parts.AsNoTracking().SingleAsync();
            var live = await db.PartThreads.CountAsync(t => t.DeletedAt == null && t.CorrectedBy == "Mary Maple");
            return new PartRead(part.PassesPerDay, live);
        });

    /// <summary>Nothing is wider than the viewport, and on a phone no control on the page is under 44px tall.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when, bool phone)
    {
        var read = await harness.EvaluateAsync<System.Text.Json.JsonElement>(deadline, $"measuring {when}", """
            () => ({
              scroll: document.scrollingElement.scrollWidth,
              client: document.scrollingElement.clientWidth,
              short: [...document.querySelectorAll('.hatch-page button, .hatch-page input, .hatch-page select')]
                .filter((e) => e.getClientRects().length > 0 && e.getBoundingClientRect().height < 43.5)
                .map((e) => `${e.tagName.toLowerCase()} ${e.textContent || e.getAttribute('type') || ''} ${Math.round(e.getBoundingClientRect().height)}px`),
            })
            """);
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways {when}: {read}");
        if (phone)
            Assert.True(read.GetProperty("short").GetArrayLength() == 0, $"a control is under 44px tall {when}: {read.GetProperty("short")}");
    }
}
