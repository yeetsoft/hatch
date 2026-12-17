using System.Net.Http.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3460's decisions limit, rendered: the Projects page reads how many a project
/// owes of its limit and who set it, the owner's dialog carries the box, and a move the
/// limit holds raises the move-anyway dialog with the server's sentence. Headless Chromium
/// at 1280x800 against the real API serving the built bundle. The project is filed through the
/// API, so the local person owns it; the story and the question waiting on it are seeded straight
/// into <see cref="HatchContext"/>.
/// </summary>
public class ProjectDecisionsLimitTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheProjectsPage_ReadsTheLimitAndTheCountOwed_AndAMoveItHoldsRaisesTheMoveAnywayDialog()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDecisionsLimit");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var held = await deadline.BoundAsync("filing the project, its question and the story to move", async () =>
            {
                await FileOwnedProjectAsync(baseUrl, "LIM");
                return await SeedAsync(harness.Services);
            });

            var violations = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, "/projects");

            const string row = "tr:has(code:text-is(\"LIM\"))";
            await harness.WaitForVisibleAsync(deadline, row);

            // No limit yet.
            var none = await harness.EvaluateOnAsync<string>(deadline, "reading the row before a limit", row, "(el) => el.textContent");
            if (!none.Contains("No limit", StringComparison.Ordinal))
                violations.Add($"before: expected the row to read No limit, found \"{none}\"");

            // Set it through the dialog, as an owner would.
            var dialog = "[role=dialog]:has(h3:text-is(\"Edit LIM\"))";
            await harness.ClickAsync(deadline, $"{row} button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, dialog);
            await deadline.BoundAsync("typing the limit", () => harness.Page!.Locator($"{dialog} label:has-text(\"Decisions limit\") input").FillAsync("1"));
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the box into view", $"{dialog} label:has-text(\"Decisions limit\")", "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            output.WriteLine($"--- dialog screenshot {await harness.ScreenshotAsync(deadline, "decisions-limit-dialog")}");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            await harness.WaitForVisibleAsync(deadline, $"{row}:has-text(\"Decisions: 1 of 1 owed\")");
            var limited = await harness.EvaluateOnAsync<string>(deadline, "reading the row with a limit", row, "(el) => el.textContent");
            output.WriteLine($"--- row with a limit: {limited}; screenshot {await harness.ScreenshotAsync(deadline, "decisions-limit-projects-page")}");
            if (!limited.Contains("Decisions: 1 of 1 owed", StringComparison.Ordinal))
                violations.Add($"limited: expected \"Decisions: 1 of 1 owed\", found \"{limited}\"");
            if (!limited.Contains("set by", StringComparison.Ordinal))
                violations.Add($"limited: expected a set-by line, found \"{limited}\"");

            // A blank box clears it again; then set it back for the held move.
            await harness.ClickAsync(deadline, $"{row} button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, dialog);
            await deadline.BoundAsync("clearing the limit", () => harness.Page!.Locator($"{dialog} label:has-text(\"Decisions limit\") input").FillAsync(""));
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);
            await harness.WaitForVisibleAsync(deadline, $"{row}:has-text(\"No limit\")");
            var cleared = await harness.EvaluateOnAsync<string>(deadline, "reading the row after a clear", row, "(el) => el.textContent");
            if (!cleared.Contains("No limit", StringComparison.Ordinal))
                violations.Add($"cleared: expected No limit, found \"{cleared}\"");

            await harness.ClickAsync(deadline, $"{row} button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, dialog);
            await deadline.BoundAsync("setting the limit again", () => harness.Page!.Locator($"{dialog} label:has-text(\"Decisions limit\") input").FillAsync("1"));
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            await harness.WaitForVisibleAsync(deadline, $"{row}:has-text(\"Decisions: 1 of 1 owed\")");

            // The held move: the story's status pill, then the column the section holds.
            await harness.GoToAsync(deadline, $"/issues/{held.StoryKey}");
            await harness.ClickAsync(deadline, $".hatch-status-bar button[aria-label^=\"Status:\"]");
            await harness.ClickAsync(deadline, $".hatch-status-band button.hatch-status-step:text-is(\"{held.WipColumn}\")");

            var move = "[role=dialog]:has(h3:text-is(\"Move " + held.StoryKey + " in anyway?\"))";
            await harness.WaitForVisibleAsync(deadline, move);
            var text = await harness.EvaluateOnAsync<string>(deadline, "reading the move-anyway dialog", move, "(el) => el.textContent");
            output.WriteLine($"--- move-anyway dialog: {text}; screenshot {await harness.ScreenshotAsync(deadline, "decisions-limit-move-anyway")}");
            if (!text.Contains($"LIM owes 1 of 1 decisions - answer the questions on {held.QuestionKey}, first.", StringComparison.Ordinal))
                violations.Add($"held: expected the server's decisions sentence naming {held.QuestionKey}, found \"{text}\"");
            if (!text.Contains("until these are answered", StringComparison.Ordinal))
                violations.Add($"held: expected the waits-on-answers line, found \"{text}\"");

            Assert.True(
                violations.Count == 0,
                $"The decisions limit does not render as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private sealed record Held(string StoryKey, string QuestionKey, string WipColumn);

    /// <summary>A project filed the way any caller files one with the wall off: the local person files it, which makes them its owner.</summary>
    private static async Task FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }

    /// <summary>A task in the section with a question waiting on it - one decision owed - and a story in the first column to move in.</summary>
    private static async Task<Held> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        var wip = await db.Statuses.Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal).OrderBy(s => s.SortOrder).FirstAsync();
        var first = await db.Statuses.Where(s => !s.IsWip && !s.IsDeferred && !s.IsTerminal).OrderBy(s => s.SortOrder).FirstAsync();
        var project = await db.Projects.SingleAsync(p => p.Key == "LIM");

        EfHatchIssue Issue(string type, int statusId) => new()
        {
            ProjectId = project.Id, Number = project.NextIssueNumber++, Type = type, Title = type, StatusId = statusId,
            Rank = 100, CreatedBy = "hatch", CreatedAt = now, UpdatedAt = now,
        };

        var task = Issue("task", wip.Id);
        var story = Issue("story", first.Id);
        db.Issues.AddRange(task, story);
        await db.SaveChangesAsync();

        db.Comments.Add(new EfHatchComment
        {
            IssueId = task.Id, Author = "hatch", AuthorKind = ActorKind.Key, Body = "which way?",
            Kind = EfHatchComment.Question, CreatedAt = now,
        });
        await db.SaveChangesAsync();

        return new Held($"LIM-{story.Number}", $"LIM-{task.Number}", wip.Name);
    }
}
