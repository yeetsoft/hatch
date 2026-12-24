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
/// HA-4015's acceptance, rendered: the <b>What it may do</b> section of the Chief of Staiff's page at
/// <c>/staiff</c>. An admin walks the one kind of action through each of its four levels, each saved and read back;
/// an open proposal is pressed and ends done; one whose ticket has since moved is pressed and ends stale with the
/// server's sentence; one a person may not press answers 403 and stays open; what the part did alone is put back,
/// and one whose ticket has since changed is refused with the server's sentence and keeps its <b>Undo</b>. A second
/// person, who is not an admin, reads the level as text with no control and can still press.
/// <para>The 403 is the one thing here the server cannot be made to say through a signed-in person: the press route
/// and the check behind it read the same scope, so a person who gets as far as pressing may. The case answers that
/// one request in the browser, in the server's own words and shape, and says so; every other answer is the real host's.
/// A kind with no undo cannot be drawn either, since the only kind has one: <c>staiff.test.ts</c> and
/// <c>StaiffActions.test.tsx</c> cover it.</para>
/// Run at the desktop viewport and at the iPhone 14 Pro profile in Chromium, where nothing may scroll sideways and a
/// control is at least 44px tall. Each state is saved as a PNG beside the case's other artifacts.
/// </summary>
public class StaiffActionsPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Kind = SetHumanWork.Name;
    private const string Section = "section[aria-labelledby=\"staiff-actions\"]";
    private const string LevelSelect = Section + " select[aria-label=\"Level of Set as human work\"]";
    private const string Rows = Section + " .hatch-staiff-rows li";
    private const string KindRow = Rows + ":has(.hatch-staiff-title:has-text(\"Set as human work\"))";
    private const string Markup = "<img src=x onerror=alert(1)>";
    private const string Headings = "() => [...document.querySelectorAll('.hatch-staiff-heading')].map((h) => h.textContent)";
    private const string ForbiddenWhy = "you may not do this: \"Set as human work\" takes the User role, and the ticket's project in your scope";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_LevelsPressesAndUndo_AtTheDesktopProfile() => RunAsync("StaiffActionsDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSection_LevelsPressesAndUndo_AtThePhoneProfile() =>
        RunAsync("StaiffActionsPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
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

            var seeded = await SeedAsync(harness, deadline, mary.Id);

            // 1. The section is there with the part off, with the kind at propose, never set, and its 30 days as the server counted them.
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, LevelSelect);
            Assert.Equal(["Hours waited, week by week", "Off", "What it may do", "Settings"], await ReadHeadingsAsync(harness, deadline));
            await harness.WaitForVisibleAsync(deadline, $"{KindRow} .hatch-staiff-meta:text-is(\"Not set, so it reads propose\")");
            await harness.WaitForVisibleAsync(deadline, $"{KindRow} .hatch-staiff-meta:text-is(\"Last 30 days: Pressed 0, refused 1, ran out 1, done alone 2, undone 0\")");
            Assert.Equal("propose", await ReadValueAsync(harness, deadline, LevelSelect));
            Assert.Equal(["say", "propose", "do-and-report", "do"], await ReadOptionsAsync(harness, deadline, LevelSelect));
            await AssertFitsAsync(harness, deadline, $"the section at the {profileName} profile", phone);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"section-{profileName}")}");

            // 2. Each of the four levels is set in place, saved, and read back from the server.
            foreach (var (level, words) in new[]
            {
                ("say", "Only says what it sees. It proposes nothing."),
                ("do-and-report", "Does it alone and says so, where a person can undo it."),
                ("do", "Does it alone, where a person can undo it."),
                ("propose", "Proposes it and waits for a person to press."),
            })
            {
                await harness.SelectOptionAsync(deadline, LevelSelect, level);
                await WaitForLevelAsync(harness, deadline, level);
                await harness.WaitForVisibleAsync(deadline, $"{KindRow} .hatch-staiff-meta:text-is(\"{words}\")");
                await harness.WaitForVisibleAsync(deadline, $"{KindRow} .hatch-staiff-meta:has-text(\"Set by Mary Maple\")");
                await harness.WaitForVisibleAsync(deadline, $"{LevelSelect}:not([disabled])");
                Assert.Equal(level, await ReadValueAsync(harness, deadline, LevelSelect));
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"level-{level}-{profileName}")}");
            }

            // 3. Open proposals: every one is listed with its sentence, its reason, when it runs out, the action's words and No.
            //    What a pass read from strangers is text.
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, $"{Rows}:has-text(\"{seeded.Press}\")");
            var press = Row(seeded.Press);
            var stale = Row(seeded.Stale);
            var forbidden = Row(seeded.Forbidden);
            foreach (var row in new[] { press, stale, forbidden })
            {
                await harness.WaitForVisibleAsync(deadline, $"{row}:has-text(\"Why: \"):has-text(\"Runs out in 2 days\")");
                await harness.WaitForVisibleAsync(deadline, $"{row} button:text-is(\"Set as human work\")");
                await harness.WaitForVisibleAsync(deadline, $"{row} button:text-is(\"No\")");
            }

            await harness.WaitForVisibleAsync(deadline, $"{press} :text(\"{Markup}\")");
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-page img"));
            await AssertFitsAsync(harness, deadline, $"the proposals at the {profileName} profile", phone);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"open-{profileName}")}");

            // 4. A press that does it: the row says who, keeps its sentence on screen, and loses its buttons.
            await harness.ClickAsync(deadline, $"{press} button:text-is(\"Set as human work\")");
            await harness.WaitForVisibleAsync(deadline, $"{press}:has-text(\"Done by Mary Maple.\")");
            await harness.WaitForHiddenAsync(deadline, $"{press} button");
            Assert.True(await HumanWorkAsync(harness, deadline, seeded.PressKey), "the press did not put the ticket on human work");

            // 5. A press on a ticket that moved since: 409, the server's sentence on the row, and the row ends.
            await harness.ClickAsync(deadline, $"{stale} button:text-is(\"Set as human work\")");
            await harness.WaitForVisibleAsync(deadline, $"{stale} [role=\"alert\"]:has-text(\"nothing was done: the ticket has moved to another column since it was proposed\")");
            await harness.WaitForHiddenAsync(deadline, $"{stale} button");
            Assert.Equal(EfHatchPartProposal.Stale, await StateAsync(harness, deadline, seeded.StaleKey));

            // 6. A press the server refuses: 403 in the server's own shape, the sentence on the row, and the row stays open.
            await RefuseAsync(harness, deadline, seeded.ForbiddenId);
            await harness.ClickAsync(deadline, $"{forbidden} button:text-is(\"Set as human work\")");
            await harness.WaitForVisibleAsync(deadline, $"{forbidden} [role=\"alert\"]:has-text(\"you may not do this\"):has-text(\"takes the User role, and the ticket's project in your scope\")");
            await harness.WaitForVisibleAsync(deadline, $"{forbidden} button:text-is(\"Set as human work\"):not([disabled])");
            await harness.WaitForVisibleAsync(deadline, $"{forbidden} button:text-is(\"No\")");
            Assert.Equal(EfHatchPartProposal.Open, await StateAsync(harness, deadline, seeded.ForbiddenKey));
            await AssertFitsAsync(harness, deadline, $"the refused rows at the {profileName} profile", phone);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"answered-{profileName}")}");
            await LetPressThroughAsync(harness, deadline, seeded.ForbiddenId);

            // 7. What the part did alone: each has Undo. One whose ticket changed since is refused with the server's sentence and keeps it.
            var alone = Row(seeded.Alone);
            var changed = Row(seeded.Changed);
            await harness.WaitForVisibleAsync(deadline, $"{alone} button:text-is(\"Undo\")");
            await harness.WaitForVisibleAsync(deadline, $"{changed} button:text-is(\"Undo\")");
            await harness.ClickAsync(deadline, $"{changed} button:text-is(\"Undo\")");
            await harness.WaitForVisibleAsync(deadline, $"{changed} [role=\"alert\"]:has-text(\"nothing was done: its human work is\"):has-text(\"now, not what the part set\")");
            await harness.WaitForVisibleAsync(deadline, $"{changed} button:text-is(\"Undo\")");
            Assert.Equal(EfHatchPartProposal.DoneAlone, await StateAsync(harness, deadline, seeded.ChangedKey));

            await harness.ClickAsync(deadline, $"{alone} button:text-is(\"Undo\")");
            await harness.WaitForVisibleAsync(deadline, $"{alone}:has-text(\"Put back by Mary Maple.\")");
            await harness.WaitForHiddenAsync(deadline, $"{alone} button");
            Assert.False(await HumanWorkAsync(harness, deadline, seeded.AloneKey), "the undo did not put the ticket back");
            await AssertFitsAsync(harness, deadline, $"the undone rows at the {profileName} profile", phone);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"undone-{profileName}")}");

            // 8. Loaded again, the server's own numbers: the press, the stale end (counted as ran out), the two done alone minus one put back.
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, $"{KindRow} .hatch-staiff-meta:text-is(\"Last 30 days: Pressed 1, refused 1, ran out 2, done alone 1, undone 1\")");
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Rows}:has-text(\"{seeded.Press}\") button"));
            await harness.WaitForVisibleAsync(deadline, $"{Row(seeded.Forbidden)} button:text-is(\"No\")");
            Assert.Equal(0, await CountAsync(harness, deadline, Row(seeded.Stale)));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"reloaded-{profileName}")}");

            // 9. An ordinary person reads the level as text with no control, and may still press.
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, sam, "the same browser");
            await harness.GoToAsync(deadline, "/staiff");
            await harness.WaitForVisibleAsync(deadline, $"{KindRow} .hatch-staiff-meta:text-is(\"Level: propose\")");
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Section} select, {Section} input"));
            await harness.WaitForVisibleAsync(deadline, $"{Row(seeded.Forbidden)} button:text-is(\"No\")");
            await AssertFitsAsync(harness, deadline, $"the user's at the {profileName} profile", phone);
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"user-{profileName}")}");
            await harness.ClickAsync(deadline, $"{Row(seeded.Forbidden)} button:text-is(\"No\")");
            await harness.WaitForVisibleAsync(deadline, $"{Row(seeded.Forbidden)}:has-text(\"Said no by Sam Spruce.\")");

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

    /// <summary>A row of the section's lists, by the ticket's title, which each proposal's sentence carries.</summary>
    private static string Row(string title) => $"{Rows}:has-text(\"{title}\")";

    private sealed record Seeded(
        string Press, string PressKey, string Stale, string StaleKey, string Forbidden, string ForbiddenKey, long ForbiddenId,
        string Alone, string AloneKey, string Changed, string ChangedKey);

    /// <summary>
    /// One project and its tickets, and the proposals on them as the part's passes would have left them: three open
    /// (the second's ticket sits in another column than it was proposed in), two done alone (the second's ticket has
    /// been changed again since), and an old refusal and an old run-out for the numbers. Titles and reasons carry markup.
    /// </summary>
    private static Task<Seeded> SeedAsync(E2eHarness harness, Deadline deadline, Guid admin) =>
        deadline.BoundAsync("seeding the proposals", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var now = DateTimeOffset.UtcNow;

            var statuses = await db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();
            var project = new EfHatchProject { Key = "E2E", Name = "Proposals", CreatedAt = now.AddDays(-90) };
            db.Projects.Add(project);
            await db.SaveChangesAsync();

            var number = 0;
            async Task<EfHatchIssue> TicketAsync(string title, EfHatchStatus status, bool? humanWork = null)
            {
                var issue = new EfHatchIssue
                {
                    ProjectId = project.Id, Number = ++number, Type = "story", Title = title, Description = "", StatusId = status.Id,
                    HumanWork = humanWork, Rank = 1024 * number, CreatedBy = "ann", CreatedAt = now.AddDays(-20), UpdatedAt = now.AddDays(-20),
                };
                db.Issues.Add(issue);
                await db.SaveChangesAsync();
                return issue;
            }

            // Human work's basis is the ticket's own value, so the action asks no host.
            var action = new SetHumanWork();
            Task<string> BasisAsync(EfHatchIssue issue) => action.BasisAsync(null!, issue, default);
            var press = await TicketAsync($"Press me {Markup}", statuses[1]);
            var stale = await TicketAsync("It has moved on", statuses[2]);
            var forbidden = await TicketAsync("Nobody may press this", statuses[1]);
            var history = await TicketAsync("Already answered", statuses[1]);

            // The part did these alone, so the ticket holds what it set and the basis holds what was there before.
            var aloneBasis = await BasisAsync(await TicketAsync("Put this one back", statuses[1]));
            var alone = await db.Issues.SingleAsync(i => i.Title == "Put this one back");
            alone.HumanWork = true;
            var changedIssue = await TicketAsync("Changed since the part acted", statuses[1]);
            var changedBasis = await BasisAsync(changedIssue);
            changedIssue.HumanWork = false;
            await db.SaveChangesAsync();

            EfHatchPartProposal Proposal(EfHatchIssue issue, string state, string reason, long statusAtProposal, string basis = "{}", DateTimeOffset? created = null) =>
                new()
                {
                    PassId = 1, Kind = Kind, IssueId = issue.Id, Reason = reason, State = state, StatusIdAtProposal = statusAtProposal,
                    Basis = basis, CreatedAt = created ?? now.AddHours(-1),
                };

            var open = new[]
            {
                Proposal(press, EfHatchPartProposal.Open, $"It has waited on a person for a week {Markup}", press.StatusId, await BasisAsync(press)),
                // Proposed while it was in the first column; it has since moved to the third.
                Proposal(stale, EfHatchPartProposal.Open, "Nobody has answered.", statuses[1].Id, await BasisAsync(stale), created: now.AddHours(-2)),
                Proposal(forbidden, EfHatchPartProposal.Open, "It needs a person.", forbidden.StatusId, await BasisAsync(forbidden), created: now.AddHours(-3)),
            };
            var ended = new[]
            {
                Proposal(alone, EfHatchPartProposal.DoneAlone, "It needed a person.", alone.StatusId, aloneBasis, now.AddHours(-5)),
                Proposal(changedIssue, EfHatchPartProposal.DoneAlone, "It needed a person too.", changedIssue.StatusId, changedBasis, now.AddHours(-6)),
                Proposal(history, EfHatchPartProposal.Declined, "Said no.", history.StatusId, created: now.AddDays(-4)),
                Proposal(history, EfHatchPartProposal.Expired, "Ran out.", history.StatusId, created: now.AddDays(-8)),
            };
            foreach (var row in ended)
            {
                row.EndedAt = row.CreatedAt;
                row.EndedBy = row.State == EfHatchPartProposal.DoneAlone ? "Chief of Staiff, for Mary Maple" : "Ann";
                row.ActedForId = row.State == EfHatchPartProposal.DoneAlone ? admin : null;
            }

            db.PartProposals.AddRange(open);
            db.PartProposals.AddRange(ended);
            await db.SaveChangesAsync();

            string KeyOf(EfHatchIssue issue) => $"E2E-{issue.Number}";
            return new Seeded(
                press.Title, KeyOf(press), stale.Title, KeyOf(stale), forbidden.Title, KeyOf(forbidden), open[2].Id,
                alone.Title, KeyOf(alone), changedIssue.Title, KeyOf(changedIssue));
        });

    /// <summary>The ticket's own human work, as the database holds it.</summary>
    private static Task<bool> HumanWorkAsync(E2eHarness harness, Deadline deadline, string key) =>
        deadline.BoundAsync($"reading {key}", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var number = int.Parse(key[(key.IndexOf('-') + 1)..]);
            return (await db.Issues.AsNoTracking().SingleAsync(i => i.Number == number)).HumanWork == true;
        });

    /// <summary>The state of the proposal on a ticket, as the database holds it.</summary>
    private static Task<string> StateAsync(E2eHarness harness, Deadline deadline, string key) =>
        deadline.BoundAsync($"reading the proposal on {key}", async () =>
        {
            using var scope = harness.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var number = int.Parse(key[(key.IndexOf('-') + 1)..]);
            return (await db.PartProposals.AsNoTracking().Include(p => p.Issue)
                .Where(p => p.Issue!.Number == number && p.Kind == Kind).OrderByDescending(p => p.Id).FirstAsync()).State;
        });

    /// <summary>Waits until the level the database holds for the kind is <paramref name="level"/>.</summary>
    private static async Task WaitForLevelAsync(E2eHarness harness, Deadline deadline, string level) =>
        await deadline.BoundAsync($"waiting for {level} to be saved", async () =>
        {
            while (true)
            {
                using var scope = harness.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
                if ((await db.PartLevels.AsNoTracking().SingleOrDefaultAsync(l => l.Kind == Kind))?.Level == level) return true;
                await Task.Delay(50);
            }
        });

    /// <summary>
    /// Answers the press of one proposal as the server answers a person who may not, in its words and shape: 403 with
    /// <c>{ done, why, proposal }</c> and the proposal still open. Every other request goes to the host.
    /// </summary>
    private static Task RefuseAsync(E2eHarness harness, Deadline deadline, long id) =>
        deadline.BoundAsync("answering one press with a 403", async () =>
        {
            await harness.Page!.RouteAsync($"**/api/parts/proposals/{id}/press", route => route.FulfillAsync(new()
            {
                Status = 403,
                ContentType = "application/json",
                Body = System.Text.Json.JsonSerializer.Serialize(new { done = false, why = ForbiddenWhy, proposal = OpenProposal(id) }),
            }));
            return true;
        });

    private static Task LetPressThroughAsync(E2eHarness harness, Deadline deadline, long id) =>
        deadline.BoundAsync("letting presses through again", async () =>
        {
            await harness.Page!.UnrouteAsync($"**/api/parts/proposals/{id}/press");
            return true;
        });

    private static object OpenProposal(long id) => new
    {
        id, kind = Kind, words = "Set as human work", ticket = "E2E-3", title = "Nobody may press this",
        sentence = "Set E2E-3, \"Nobody may press this\", as human work", reason = "It needs a person.", forPerson = (Guid?)null,
        state = EfHatchPartProposal.Open, createdAt = DateTimeOffset.UtcNow.AddHours(-3), expiresAt = DateTimeOffset.UtcNow.AddDays(2),
        endedAt = (DateTimeOffset?)null, endedBy = (string?)null, endedWhy = (string?)null,
    };

    private static Task<string[]> ReadHeadingsAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string[]>(deadline, "reading the section headings", Headings);

    private static Task<string> ReadValueAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<string>(deadline, $"reading {selector}", $"() => document.querySelector('{selector.Replace("'", "\\'")}').value");

    private static Task<string[]> ReadOptionsAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateAsync<string[]>(
            deadline, $"reading the options of {selector}",
            $"() => [...document.querySelector('{selector.Replace("'", "\\'")}').options].map((o) => o.value)");

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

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
