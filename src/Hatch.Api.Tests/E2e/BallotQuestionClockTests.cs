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
/// HA-4000's acceptance, rendered: the Ballot card of an open question says when it settles and on
/// what, and Stop the clock stops it - the line then says the clock is stopped and the button goes.
/// HA-4127 and HA-4128: while the ticket is parked the Ballot leaves the question out, and the question's
/// own read says the clock is stopped and names no time.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotQuestionClockTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly QuestionOptionDto[] Options = [new("per-node", "Costs nothing", true), new("per-tree", "Costs a rewrite", false)];

    private static readonly QuestionOptionDto[] FallbackOptions =
    [
        new("by hand", "Run it yourself", Recommended: true, NeedsPerson: true),
        new("skip", "Leave it out", GoesOn: true),
    ];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClock_SaysWhenAndStops_AtTheDesktopProfile() =>
        RunAsync(
            "BallotQuestionClockDesktop", "desktop", null, Options, "Q-clock: per node or per tree?",
            ["Goes ahead on \"per-node\" at", "Easy to undo."]);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClock_SaysWhenAndStops_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync(
            "BallotQuestionClockPhone", "phone", DeviceProfile.IPhone14Pro, Options, "Q-clock: per node or per tree?",
            ["Goes ahead on \"per-node\" at", "Easy to undo."]);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClock_NamesTheFallback_AtTheDesktopProfile() =>
        RunAsync(
            "BallotQuestionClockFallbackDesktop", "desktop", null, FallbackOptions, "Q-fallback: by hand or skip it?",
            ["Goes ahead on \"skip\" at", ", since the recommendation needs a person. Easy to undo."]);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClock_NamesTheFallback_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync(
            "BallotQuestionClockFallbackPhone", "phone", DeviceProfile.IPhone14Pro, FallbackOptions, "Q-fallback: by hand or skip it?",
            ["Goes ahead on \"skip\" at", ", since the recommendation needs a person. Easy to undo."]);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AParkedTicket_LeavesTheBallot_AtTheDesktopProfile() =>
        RunParkedAsync("BallotQuestionClockParkedDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AParkedTicket_LeavesTheBallot_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunParkedAsync("BallotQuestionClockParkedPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunParkedAsync(string name, string profileName, DeviceProfile? profile)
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
            var questionId = await deadline.BoundAsync("filing the question", () => SeedAsync(baseUrl, Options, "Q-parked: per node or per tree?"));
            await deadline.BoundAsync("starting its clock", () => StartClockAsync(harness.Services, questionId));
            await deadline.BoundAsync("parking the ticket", () => ParkAsync(harness.Services, questionId, PriorityLevels.Paused));

            await harness.OpenAsync(deadline, baseUrl, "/ballot");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");
            var card = page.Locator(".hatch-ballot-card");
            var line = card.Locator(".hatch-ballot-card-settle");
            await deadline.BoundAsync("finding no settle line", () => Assertions.Expect(line).ToHaveCountAsync(0));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"{name}-parked")}");

            var parked = await deadline.BoundAsync("reading the parked question", () => SettleOfAsync(baseUrl, questionId));
            Assert.Equal(("parked", "The clock is stopped because the ticket is parked."), (parked.Why, parked.WhyText));
            Assert.Null(parked.At);

            await deadline.BoundAsync("bringing the ticket back", () => ParkAsync(harness.Services, questionId, null));
            await deadline.BoundAsync("reading the page again", () => page.ReloadAsync());
            await deadline.BoundAsync("reading the new time", () => Assertions.Expect(line).ToContainTextAsync("Goes ahead on \"per-node\" at"));
            var stop = card.GetByRole(AriaRole.Button, new() { Name = "Stop the clock", Exact = true });
            await deadline.BoundAsync("finding Stop the clock", () => Assertions.Expect(stop).ToBeVisibleAsync());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"{name}-back")}");

            var overflow = await deadline.BoundAsync("measuring the page", () =>
                page.EvaluateAsync<double>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(overflow <= 0.5, $"the card scrolls sideways by {overflow}px at {profileName}");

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

    /// <summary>What the ticket's own questions read says of this question's clock.</summary>
    private static async Task<QuestionSettleDto> SettleOfAsync(string baseUrl, long questionId)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var questions = await http.GetFromJsonAsync<List<QuestionDto>>("/api/issues/E2E-1/questions", Web);
        return Assert.Single(questions!, q => q.Id == questionId).Settle!;
    }

    /// <summary>Sets the priority of the question's ticket, with its trail, as the priority route does; null is inherit.</summary>
    private static async Task ParkAsync(IServiceProvider services, long questionId, int? priority)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var issue = (await db.Comments.Include(c => c.Issue).SingleAsync(c => c.Id == questionId)).Issue!;
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id, Actor = "person", Kind = EfHatchIssueEvent.PriorityChanged, At = DateTimeOffset.UtcNow,
            Payload = JsonSerializer.Serialize(new { from = PriorityLevels.OwnName(issue.Priority), to = PriorityLevels.OwnName(priority) }),
        });
        issue.Priority = priority;
        await db.SaveChangesAsync();
    }

    private async Task RunAsync(
        string name, string profileName, DeviceProfile? profile, QuestionOptionDto[] options, string body, string[] settleTexts)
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
            var questionId = await deadline.BoundAsync("filing the question", () => SeedAsync(baseUrl, options, body));
            await deadline.BoundAsync("starting its clock", () => StartClockAsync(harness.Services, questionId));

            await harness.OpenAsync(deadline, baseUrl, "/ballot");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card-settle");
            var card = page.Locator(".hatch-ballot-card");
            var line = card.Locator(".hatch-ballot-card-settle");
            foreach (var text in settleTexts)
            {
                await deadline.BoundAsync($"reading the settle line for \"{text}\"", () => Assertions.Expect(line).ToContainTextAsync(text));
            }
            var stop = card.GetByRole(AriaRole.Button, new() { Name = "Stop the clock", Exact = true });
            await deadline.BoundAsync("finding Stop the clock", () => Assertions.Expect(stop).ToBeVisibleAsync());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"{name}-running")}");

            await deadline.BoundAsync("pressing Stop the clock", () => stop.ClickAsync());
            await deadline.BoundAsync("reading the stopped line", () => Assertions.Expect(line).ToHaveTextAsync("The clock is stopped. It waits for you."));
            await deadline.BoundAsync("waiting for the button to go", () => Assertions.Expect(stop).ToHaveCountAsync(0));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"{name}-stopped")}");

            var overflow = await deadline.BoundAsync("measuring the page", () =>
                page.EvaluateAsync<double>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(overflow <= 0.5, $"the card scrolls sideways by {overflow}px at {profileName}");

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

    /// <summary>One story with an open question graded easy, settling on <paramref name="options"/>.</summary>
    private static async Task<long> SeedAsync(string baseUrl, QuestionOptionDto[] options, string body)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var story = await SendAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "story", "The story with a clock", null, null, null, null));
        var question = await SendAsync<CommentCreateRequest, CommentDto>(
            http, $"/api/issues/{story.Key}/comments", new(body, "question", null, options, Undo: QuestionUndo.Easy));

        return question.Id;
    }

    /// <summary>Gives the project an hour's clock at build and ages the question twenty minutes into it.</summary>
    private static async Task StartClockAsync(IServiceProvider services, long questionId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var question = await db.Comments.Include(c => c.Issue!.Project).SingleAsync(c => c.Id == questionId);
        question.CreatedAt = question.CreatedAt.AddMinutes(-20);
        question.Issue!.Project!.QuestionClockEasyMinutes = 60;
        question.Issue!.Project!.QuestionClockLevel = QuestionLevels.BuildName;
        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsync(path, JsonContent.Create(body, options: Web));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
