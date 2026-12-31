using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3493's Decisions owed page, rendered: <c>/reports/decisions</c> over a project with a
/// limit draws a stacked bar per day with a titled slot each, the limit as a line with its
/// number, a row per project and one for the board, and who answered and approved. Run at the
/// desktop profile and at <c>iPhone 14 Pro</c>, each in the light theme and the dark, with the
/// page saved as a screenshot under the case's artifact directory, which is how a session reads
/// it. The project is filed through the API, so the local person owns it; its questions, its
/// pull request in review and its approval are seeded straight into <see cref="HatchContext"/>.
/// </summary>
public class DecisionsOwedPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const int Limit = 3;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Decisions_DrawTheChartTheLimitAndTheTables_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunAsync("DecisionsOwedDesktop", "desktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Decisions_DrawTheChartTheLimitAndTheTables_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("DecisionsOwedPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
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
            var person = await deadline.BoundAsync("filing the project and seeding what waited", async () =>
            {
                var me = await FileOwnedProjectAsync(baseUrl, "DEC");
                await SeedAsync(harness.Services, me);
                return me;
            });

            await harness.OpenAsync(deadline, baseUrl, "/reports/decisions");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-decisions-plot");

            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);

                // A titled slot per day of the default week, and a bar with height somewhere in them.
                Assert.Equal(
                    7,
                    await harness.EvaluateAsync<int>(deadline, "counting the slots", "() => document.querySelectorAll('.hatch-decisions-slot').length"));
                Assert.True(
                    await harness.EvaluateAsync<bool>(
                        deadline,
                        "measuring the question bars",
                        "() => [...document.querySelectorAll('.hatch-decisions-questions')].some(r => r.getBBox().height > 0)"),
                    $"{profileName} {theme}: every question bar is empty");
                Assert.True(
                    await harness.EvaluateAsync<bool>(
                        deadline,
                        "measuring the pull request bars",
                        "() => [...document.querySelectorAll('.hatch-decisions-pulls')].some(r => r.getBBox().height > 0)"),
                    $"{profileName} {theme}: every pull request bar is empty");

                // The last bar says both counts and how long the oldest waited.
                var title = await harness.EvaluateAsync<string>(
                    deadline,
                    "reading the last bar's title",
                    "() => [...document.querySelectorAll('.hatch-decisions-slot title')].at(-1).textContent");
                output.WriteLine($"{profileName} {theme} last bar: {title}");
                Assert.Contains("1 question waiting", title, StringComparison.Ordinal);
                Assert.Contains("1 pull request waiting", title, StringComparison.Ordinal);
                Assert.Contains("oldest waited", title, StringComparison.Ordinal);

                // One project with a limit: the line, and its number beside it.
                Assert.True(
                    await harness.EvaluateAsync<bool>(
                        deadline,
                        "measuring the limit line",
                        "() => { const l = document.querySelector('.hatch-decisions-limit-line'); return l !== null && l.getBoundingClientRect().width > 0; }"),
                    $"{profileName} {theme}: no limit line was drawn");
                Assert.Equal(
                    $"Limit {Limit}",
                    (await harness.EvaluateAsync<string>(
                        deadline, "reading the limit label", "() => document.querySelector('.hatch-decisions-limit-label').textContent")).Trim());

                // A row for the project and one for the board, the second table naming who answered.
                var text = await harness.EvaluateAsync<string>(deadline, "reading the page", "() => document.querySelector('main').textContent");
                Assert.Equal(
                    3,
                    await harness.EvaluateAsync<int>(deadline, "counting the tables", "() => document.querySelectorAll('main table').length"));
                Assert.Equal(
                    2,
                    await harness.EvaluateAsync<int>(
                        deadline, "counting the project rows", "() => document.querySelectorAll('main table')[0].querySelectorAll('tbody tr').length"));
                Assert.Contains("DEC", text, StringComparison.Ordinal);
                Assert.Contains("Board", text, StringComparison.Ordinal);
                Assert.Contains("deploy-key", text, StringComparison.Ordinal);
                Assert.Contains("Answered", text, StringComparison.Ordinal);
                Assert.Contains("Approved", text, StringComparison.Ordinal);
                Assert.Contains(person, text, StringComparison.Ordinal);

                // Settled and Overturned stand after Lapsed, two and one on both rows, with a line saying what they are.
                Assert.Equal(
                    "Lapsed,Settled,Overturned",
                    await harness.EvaluateAsync<string>(
                        deadline,
                        "reading the headings",
                        "() => [...document.querySelectorAll('main table')[0].querySelectorAll('thead th')].slice(3, 6).map(c => c.textContent).join()"));
                Assert.Equal(
                    "2/1 2/1",
                    await harness.EvaluateAsync<string>(
                        deadline,
                        "reading the settled counts",
                        "() => [...document.querySelectorAll('main table')[0].querySelectorAll('tbody tr')].map(r => `${r.cells[4].textContent}/${r.cells[5].textContent}`).join(' ')"));
                Assert.Contains("Settled: the board let the question go ahead", text, StringComparison.Ordinal);

                // Why they were asked: a column for each reason and one for none, a count on both rows, adding up to Asked.
                var reasonHeads = await harness.EvaluateAsync<string>(
                    deadline,
                    "reading the reason headings",
                    "() => [...document.querySelectorAll('main table')[1].querySelectorAll('thead th')].map(c => c.textContent).join()");
                var reasonRows = await harness.EvaluateAsync<string>(
                    deadline,
                    "reading the reason counts",
                    "() => [...document.querySelectorAll('main table')[1].querySelectorAll('tbody tr')].map(r => [...r.cells].slice(1).map(c => c.textContent).join('/')).join(' ')");
                Assert.Equal("Project,A user sees it,Costs money,Privacy or law,Hard to undo,Only a person,No reason given", reasonHeads);
                Assert.Equal("1/1/0/0/0/1 1/1/0/0/0/1", reasonRows);
                Assert.Contains("Why they were asked", text, StringComparison.Ordinal);

                // The page fits the phone: the tables scroll inside themselves, not the document.
                Assert.True(
                    await harness.EvaluateAsync<bool>(
                        deadline,
                        "checking the document does not scroll sideways",
                        "() => document.documentElement.scrollWidth <= window.innerWidth + 1"),
                    $"{profileName} {theme}: the page scrolls sideways");

                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"decisions-owed-{profileName}-{theme}")}");
            }

            // No project chosen: the page says so, and draws nothing.
            await harness.GoToAsync(deadline, "reports/decisions?project=");
            await harness.WaitForVisibleAsync(deadline, ".hatch-empty__message");
            Assert.Equal(
                0,
                await harness.EvaluateAsync<int>(deadline, "counting the plots", "() => document.querySelectorAll('.hatch-decisions-plot').length"));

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

    private static Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme) =>
        harness.EvaluateAsync<bool>(
            deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);

    /// <summary>A project filed the way any caller files one with the wall off: the local person files it, which makes them its owner. Returns that person's name.</summary>
    private static async Task<string> FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");

        using var who = await http.GetAsync("/api/me");
        var me = await who.Content.ReadAsStringAsync();
        Assert.True(who.IsSuccessStatusCode, $"GET /api/me answered {(int)who.StatusCode}: {me}");

        return JsonSerializer.Deserialize<MeDto>(me, Web)!.Name;
    }

    /// <summary>
    /// What waited on a person: a question answered by a person, one answered by a key, one still open,
    /// a pull request in review, and one pull request approved out of review into a protected column.
    /// The board settled both answered questions, and the person overturned one of them.
    /// The project's limit is set on its row, as the dialog would.
    /// </summary>
    private static async Task SeedAsync(IServiceProvider services, string person)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        // Half a day off the read's own day boundaries, so no event sits exactly on a step.
        var now = DateTimeOffset.UtcNow.AddHours(-12);

        var wip = await db.Statuses.Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal).OrderBy(s => s.SortOrder).FirstAsync();
        var review = Columns.AwaitingReview(await db.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync())
            ?? throw new InvalidOperationException("the board has no review column");

        // A protected column to the right of review, where an approval lands.
        var merge = new EfHatchStatus { Name = "Merge", SortOrder = review.SortOrder + 1, IsProtected = true };
        db.Statuses.Add(merge);
        var project = await db.Projects.SingleAsync(p => p.Key == "DEC");
        project.DecisionsLimit = Limit;
        await db.SaveChangesAsync();

        EfHatchIssue Issue(int statusId, string? pullRequest = null) => new()
        {
            ProjectId = project.Id, Number = project.NextIssueNumber++, Type = "task", Title = "task", StatusId = statusId,
            Rank = 100, CreatedBy = "hatch", CreatedAt = now.AddDays(-30), UpdatedAt = now.AddDays(-30), PullRequestUrl = pullRequest,
        };

        var working = Issue(wip.Id);
        var waiting = Issue(review.Id, "https://forge.example/owner/repo/pull/1");
        var approved = Issue(merge.Id, "https://forge.example/owner/repo/pull/2");
        db.Issues.AddRange(working, waiting, approved);
        await db.SaveChangesAsync();

        EfHatchComment Ask(DateTimeOffset at) => new()
        {
            IssueId = working.Id, Author = "hatch", AuthorKind = ActorKind.Key, Body = "which way?", Kind = EfHatchComment.Question, CreatedAt = at,
        };

        var byPerson = Ask(now.AddDays(-5));
        var byKey = Ask(now.AddDays(-3));
        var open = Ask(now.AddDays(-1));
        // Two reasons given and one not, so the table has a count in two columns and one under none given.
        byPerson.Reason = QuestionReasons.Money;
        byKey.Reason = QuestionReasons.UserSees;
        byPerson.SettledAt = byPerson.CreatedAt.AddHours(1);
        byPerson.OverturnedAt = byPerson.CreatedAt.AddHours(2);
        byKey.SettledAt = byKey.CreatedAt.AddHours(1);
        db.Comments.AddRange(byPerson, byKey, open);
        await db.SaveChangesAsync();

        db.Comments.AddRange(
            new EfHatchComment
            {
                IssueId = working.Id, Author = person, AuthorKind = ActorKind.Person, Body = "that way", Kind = EfHatchComment.Answer,
                AnswersId = byPerson.Id, CreatedAt = byPerson.CreatedAt.AddHours(2),
            },
            new EfHatchComment
            {
                IssueId = working.Id, Author = "deploy-key", AuthorKind = ActorKind.Key, Body = "this way", Kind = EfHatchComment.Answer,
                AnswersId = byKey.Id, CreatedAt = byKey.CreatedAt.AddHours(4),
            });

        EfHatchIssueEvent Move(long issueId, EfHatchStatus from, EfHatchStatus to, DateTimeOffset at, string actor) => new()
        {
            IssueId = issueId, Actor = actor, Kind = EfHatchIssueEvent.StatusChanged, At = at,
            Payload = $"{{\"from\":\"{from.Name}\",\"to\":\"{to.Name}\",\"fromId\":{from.Id},\"toId\":{to.Id}}}",
        };

        db.IssueEvents.AddRange(
            Move(waiting.Id, wip, review, now.AddDays(-2), person),
            Move(approved.Id, wip, review, now.AddDays(-4), person),
            Move(approved.Id, review, merge, now.AddDays(-2), person));
        await db.SaveChangesAsync();
    }
}
