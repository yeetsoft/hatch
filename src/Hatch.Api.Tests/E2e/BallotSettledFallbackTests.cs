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
/// HA-3979's acceptance, rendered: a question whose recommendation needs a person, settled by the
/// sweep on the option that goes on without one. The list by issue and the card name that option as
/// decided without the person, Overturn offers the recommendation, Keep answers with the option in
/// the person's name, and the ticket's history says why.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotSettledFallbackTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly QuestionOptionDto[] Options =
    [
        new("by hand", "Run it yourself", Recommended: true, NeedsPerson: true),
        new("skip", "Leave it out", GoesOn: true),
    ];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASettleOnTheFallback_IsNamedAndKept_AtTheDesktopProfile() => RunAsync("SettledFallbackDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASettleOnTheFallback_IsNamedAndKept_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("SettledFallbackPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var (story, questionId) = await deadline.BoundAsync("filing the question", () => SeedAsync(baseUrl));
            await deadline.BoundAsync("settling it", () => SettleAsync(harness.Services, questionId));

            // The list by issue.
            await harness.OpenAsync(deadline, baseUrl, "/ballot?view=list");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot .hatch-question:has-text(\"Q-chore\")");
            var listDecided = page.Locator(".hatch-ballot .hatch-ballot-card-decided");
            await deadline.BoundAsync("reading the list's decided line", () => Assertions.Expect(listDecided).ToContainTextAsync("Decided without you: skip"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"settled-fallback-list-{profileName}")}");

            // The card.
            await harness.GoToAsync(deadline, "/ballot");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card-decided");
            var card = page.Locator(".hatch-ballot-card");
            await deadline.BoundAsync("reading the card's decided line", () =>
                Assertions.Expect(card.Locator(".hatch-ballot-card-decided")).ToContainTextAsync("Decided without you: skip"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"settled-fallback-card-{profileName}")}");

            // Overturn offers the other option, which is the recommendation.
            await deadline.BoundAsync("pressing Overturn", () => card.GetByRole(AriaRole.Button, new() { Name = "Overturn", Exact = true }).ClickAsync());
            var others = card.Locator(".hatch-lookback-presses .hatch-option");
            await deadline.BoundAsync("counting the other options", () => Assertions.Expect(others).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the other option", () => Assertions.Expect(others.First).ToContainTextAsync("by hand"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"settled-fallback-overturn-{profileName}")}");

            var overflow = await deadline.BoundAsync("measuring the page", () =>
                page.EvaluateAsync<double>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(overflow <= 0.5, $"the card scrolls sideways by {overflow}px at {profileName}");

            // Keep, from a fresh card.
            await harness.GoToAsync(deadline, "/ballot?view=list");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot .hatch-lookback-presses");
            await harness.GoToAsync(deadline, "/ballot");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card-decided");
            await deadline.BoundAsync("pressing Keep", () => card.GetByRole(AriaRole.Button, new() { Name = "Keep", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");

            var answer = Assert.Single(await deadline.BoundAsync("reading the answer", () => AnswersAsync(harness.Services, questionId)));
            Assert.Equal("skip", answer.Body);
            Assert.Equal(ActorKind.Person, answer.AuthorKind);

            // The ticket's history names the option, and says why it was not the recommendation.
            await harness.GoToAsync(deadline, $"/issues/{story}");
            await deadline.BoundAsync("opening the history", () => page.Locator("summary.hatch-section-title", new() { HasTextString = "History" }).ClickAsync());
            await deadline.BoundAsync("reading the history", () =>
                Assertions.Expect(page.Locator(".hatch-events")).ToContainTextAsync("went ahead on skip: the recommendation needed a person"));
            await deadline.BoundAsync("scrolling to the history", () =>
                page.EvaluateAsync("() => [...document.querySelectorAll('.hatch-event')].find((e) => e.textContent.includes('went ahead on skip'))?.scrollIntoView({ block: 'center' })"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"settled-fallback-history-{profileName}")}");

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

    /// <summary>One story with an easy question whose recommendation is a chore.</summary>
    private static async Task<(string Story, long QuestionId)> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var story = await SendAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "story", "The story with a chore", null, null, null, null));
        var question = await SendAsync<CommentCreateRequest, CommentDto>(
            http, $"/api/issues/{story.Key}/comments", new("Q-chore: run it by hand or skip it?", "question", null, Options, Undo: QuestionUndo.Easy));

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
        Assert.Equal("skip", settled.SettledOn);
    }

    private static async Task<List<EfHatchComment>> AnswersAsync(IServiceProvider services, long questionId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        return await db.Comments.AsNoTracking().Where(c => c.AnswersId == questionId).ToListAsync();
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsync(path, JsonContent.Create(body, options: Web));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
