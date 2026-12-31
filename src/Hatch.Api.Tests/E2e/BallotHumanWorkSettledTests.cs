using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4234's acceptance, rendered: the board's human-work question, settled by the sweep after the
/// easy wait. The ticket is human work by the board, the Ballot card says the board decided, and
/// a person's Overturn takes the mark off, files no task and shows no link to one.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotHumanWorkSettledTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly QuestionOptionDto[] Options =
    [
        new("Make it human work", "Marks it.", Recommended: true),
        new("Leave it to runners", "Releases it."),
    ];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASettledHumanWorkQuestion_IsOverturned_WithNoTaskFiled_AtTheDesktopProfile() => RunAsync("HumanWorkSettledDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASettledHumanWorkQuestion_IsOverturned_WithNoTaskFiled_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("HumanWorkSettledPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var (story, questionId) = await deadline.BoundAsync("filing the ticket", () => SeedAsync(baseUrl, harness.Services));
            await deadline.BoundAsync("settling the question", () => SettleAsync(harness.Services, questionId));

            await harness.OpenAsync(deadline, baseUrl, "/ballot");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card-decided");
            var card = page.Locator(".hatch-ballot-card");
            await deadline.BoundAsync("reading the decided line", () =>
                Assertions.Expect(card.Locator(".hatch-ballot-card-decided")).ToContainTextAsync("Make it human work"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"human-work-settled-card-{profileName}")}");

            await deadline.BoundAsync("pressing Overturn", () => card.GetByRole(AriaRole.Button, new() { Name = "Overturn", Exact = true }).ClickAsync());
            var others = card.Locator(".hatch-lookback-presses .hatch-option");
            await deadline.BoundAsync("reading the other option", () => Assertions.Expect(others.First).ToContainTextAsync("Leave it to runners"));
            await deadline.BoundAsync("choosing it", () => others.First.ClickAsync());
            await deadline.BoundAsync("sending", () => card.Locator(".hatch-answer-box").GetByRole(AriaRole.Button, new() { Name = "Overturn", Exact = true }).ClickAsync());

            // Done, with nothing filed: Next is there, and there is no link to a task.
            await deadline.BoundAsync("reading Next", () =>
                Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true })).ToBeVisibleAsync());
            await deadline.BoundAsync("counting task links", () =>
                Assertions.Expect(card.Locator(".hatch-lookback-presses a[href^='/issues/']")).ToHaveCountAsync(0));
            await deadline.BoundAsync("reading that nothing was filed", () =>
                Assertions.Expect(card.Locator(".hatch-lookback-presses")).Not.ToContainTextAsync("Filed"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"human-work-settled-overturned-{profileName}")}");

            var (human, filedTasks) = await deadline.BoundAsync("reading the ticket", () => StateAsync(harness.Services, story));
            Assert.Null(human);
            Assert.Equal(0, filedTasks);

            await deadline.BoundAsync("pressing Next", () => card.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");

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

    /// <summary>One story, and the board's human-work question on it as <see cref="HumanWorkAsks"/> stores it.</summary>
    private static async Task<(string Story, long QuestionId)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var story = await SendAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "story", "The story three runners recused from", null, null, null, null));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var issueId = await db.Issues.Where(i => i.Number == 1).Select(i => i.Id).SingleAsync();
        var question = new EfHatchComment
        {
            IssueId = issueId, Author = "Hatch", Kind = EfHatchComment.Question,
            Body = "3 runners have recused from this ticket. Should it become human work?\n\n- alpha: no account\n- bravo: no account\n- charlie: no account",
            Options = Questions.WriteOptions(Options), Undo = QuestionUndo.Easy,
            OnAnswer = EfHatchComment.OnAnswerHumanWork, OnAnswerOption = 0,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Comments.Add(question);
        await db.SaveChangesAsync();
        return (story.Key, question.Id);
    }

    /// <summary>Gives the project an hour's clock, ages the question past it and runs the sweep once.</summary>
    private static async Task SettleAsync(IServiceProvider services, long questionId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var question = await db.Comments.Include(c => c.Issue!.Project).SingleAsync(c => c.Id == questionId);
        question.CreatedAt = question.CreatedAt.AddHours(-2);
        question.Issue!.Project!.QuestionClockEasyMinutes = 60;
        question.Issue!.Project!.QuestionClockLevel = QuestionLevels.BuildName;
        await db.SaveChangesAsync();

        await ActivatorUtilities.CreateInstance<QuestionSettleJob>(scope.ServiceProvider).RunAsync(default);

        var settled = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == questionId);
        Assert.Equal("Make it human work", settled.SettledOn);
        Assert.True((await db.Issues.AsNoTracking().SingleAsync(i => i.Id == settled.IssueId)).HumanWork);
    }

    private static async Task<(bool? HumanWork, int Tasks)> StateAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var issue = await db.Issues.AsNoTracking().SingleAsync(i => i.Number == 1);
        return (issue.HumanWork, await db.Issues.CountAsync(i => i.FiledFromId == issue.Id));
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsync(path, JsonContent.Create(body, options: Web));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
