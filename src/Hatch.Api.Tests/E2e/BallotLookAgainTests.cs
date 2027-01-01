using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4152's card, rendered: on the day a person chose, a parked ticket's question is back on the Ballot, saying when
/// and how long, with Later and Give up, on the card and in the list by issue. A ticket a session also split is one
/// card with both. Later takes the card off, and Give up shelves the ticket.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotLookAgainTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly QuestionOptionDto[] Recommended = [new("keep", "Costs nothing", true), new("drop", "Costs a rewrite", false)];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADayThatHasCome_BringsTheQuestionBack_AtTheDesktopProfile() => RunAsync("BallotLookAgainDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADayThatHasCome_BringsTheQuestionBack_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BallotLookAgainPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync("filing the parked work", () => SeedAsync(baseUrl));
            await deadline.BoundAsync("parking it, with a day that has come", () => ParkAsync(harness.Services, seeded, split: false));

            // The list by issue: the note sits under the question's options.
            await harness.OpenAsync(deadline, baseUrl, "/ballot?view=list");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot .hatch-ballot-look-again");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"look-again-list-{profileName}")}");

            await harness.GoToAsync(deadline, "/ballot");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card .hatch-ballot-look-again");
            var card = page.Locator(".hatch-ballot-card");
            var note = card.Locator(".hatch-ballot-look-again");
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(note).ToContainTextAsync("You asked to see this again on "));
            await deadline.BoundAsync("reading how long", () => Assertions.Expect(note).ToContainTextAsync("Parked 40 days."));
            await deadline.BoundAsync("reading what is under it", () => Assertions.Expect(note).ToContainTextAsync($"{seeded.Parked} is parked, with 1 ticket under it."));
            await deadline.BoundAsync("reading the pause line", () => Assertions.Expect(note).ToContainTextAsync("None of these lifts the pause."));
            await deadline.BoundAsync("counting the links", () => Assertions.Expect(note.Locator("a[href^='/issues/']")).ToHaveCountAsync(2));
            await deadline.BoundAsync("counting the options", () => Assertions.Expect(card.Locator(".hatch-option")).ToHaveCountAsync(2));
            await deadline.BoundAsync("finding no pills", () => Assertions.Expect(card.Locator(".hatch-ballot-card-pill")).ToHaveCountAsync(0));
            await deadline.BoundAsync("finding Later waiting for a day", () =>
                Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Later", Exact = true })).ToBeDisabledAsync());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"look-again-card-{profileName}")}");

            var overflow = await deadline.BoundAsync("measuring the page", () =>
                page.EvaluateAsync<double>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"));
            Assert.True(overflow <= 0.5, $"the card scrolls sideways by {overflow}px at {profileName}");

            await deadline.BoundAsync("picking a day", () => note.Locator("input[type=date]").FillAsync("2099-01-01"));
            await deadline.BoundAsync("pressing Later", () => card.GetByRole(AriaRole.Button, new() { Name = "Later", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");

            // The day comes again, on a ticket a session also split: one card, and Give up shelves it.
            await deadline.BoundAsync("marking it split, with a day that has come", () => ParkAsync(harness.Services, seeded, split: true));
            await harness.GoToAsync(deadline, "/ballot");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card .hatch-ballot-look-again");
            await deadline.BoundAsync("finding the split's note", () => Assertions.Expect(card.Locator(".hatch-ballot-split")).ToHaveCountAsync(1));
            await deadline.BoundAsync("finding Leave it parked", () =>
                Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Leave it parked", Exact = true })).ToBeVisibleAsync());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"look-again-both-{profileName}")}");

            await deadline.BoundAsync("pressing Give up", () => card.GetByRole(AriaRole.Button, new() { Name = "Give up", Exact = true }).ClickAsync());
            var dialog = page.GetByRole(AriaRole.Dialog);
            await deadline.BoundAsync("reading the dialog", () => Assertions.Expect(dialog).ToContainTextAsync($"Remand {seeded.Parked} to a dream?"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"look-again-give-up-{profileName}")}");
            await deadline.BoundAsync("pressing Remand", () => dialog.GetByRole(AriaRole.Button, new() { Name = "Remand", Exact = true }).ClickAsync());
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

    private sealed record Seeded(string Parked, long QuestionId);

    /// <summary>An epic with one open story, and a question on the epic.</summary>
    private static async Task<Seeded> SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        // Give up is offered only where there is a deferred column to shelve into.
        await SendAsync<StatusCreateRequest, StatusDto>(
            http, HttpMethod.Post, "/api/statuses", new("Shelved", null, null, IsDeferred: true));
        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));
        var epic = await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "epic", "Payments", null, null, null, null));
        await SendAsync<IssueCreateRequest, IssueDto>(
            http, HttpMethod.Post, "/api/issues", new(project.Id, "story", "The receipt", null, epic.Key, null, null));
        var question = await SendAsync<CommentCreateRequest, CommentDto>(
            http, HttpMethod.Post, $"/api/issues/{epic.Key}/comments", new("Which processor takes the charge?", "question", null, Recommended));

        return new Seeded(epic.Key, question.Id);
    }

    /// <summary>No route backdates a pause or sets a past day, so both are written here.</summary>
    private static async Task ParkAsync(IServiceProvider services, Seeded seeded, bool split)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        Assert.True(IssueKey.TryParse(seeded.Parked, out var projectKey, out var number));
        var issue = await db.Issues.WithKey(projectKey, number).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        issue.CreatedAt = now.AddDays(-40).AddMinutes(-5);
        issue.Priority = PriorityLevels.Paused;
        issue.WaitsForQuestionId = seeded.QuestionId;
        issue.LookAgainOn = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-1);
        issue.SplitUnseenAt = split ? now : null;
        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, HttpMethod method, string path, TRequest body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Web) };
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
