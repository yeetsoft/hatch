using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2969: the line a ticket left whole carries under its description's
/// heading, and the words the history gives the split, rendered and driven
/// against the real host and the built bundle on a desk and a phone profile.
/// Nothing is stubbed.
///
/// <para>Three tickets are filed through the API and then marked through
/// <see cref="HatchContext"/>, since only the upgrade sets these: one left
/// whole, carrying a reason, one split, carrying none and a <c>texts_split</c>
/// event, and one left whole for the name Hatch gives a caller it cannot
/// identify (HA-2972). The first shows the line; a saved edit to its
/// description takes the line away with no reload. The second shows no line,
/// and its history words the event. The third says what that name is, on its
/// page and, at a desk, on the board's peek - a phone opens a card as a page.
/// A screenshot of each is left in the case's artifact directory.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class IssueLeftWholePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Opening = "Left whole when old tickets were split";

    private const string Line =
        "Left whole when old tickets were split: a person edited the description after a session rewrote it. Editing the description takes this line away.";

    private const string UnattributedLine =
        "Left whole when old tickets were split: part of its history was written under \"operator\", the name Hatch gives a caller it cannot identify. Editing the description takes this line away.";

    private const string PeekDescription = "[aria-modal='true'] .hatch-peek-description";

    private const string SplitWords = "the session's description became the Specification, and the person's last description came back";

    private const string PutBackWords = "both texts were put back as they stood before the split, since part of the history was written under \"operator\"";

    /// <summary>The description's section, found by its heading, which may or may not carry the writer.</summary>
    private const string DescriptionSection = "details.hatch-issue-section:has(> summary:has-text(\"Description\"))";

    private const string EditorHost = ".hatch-md-editor";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheLine_ShowsOnATicketLeftWhole_AndGoesOnAnEdit_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "LeftWhole");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheLine_ShowsOnATicketLeftWhole_AndGoesOnAnEdit_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "LeftWholePhone");
    }

    private async Task RunAsync(DeviceProfile? profile, string name)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var where = profile is null ? "desktop" : profile.Device;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var (whole, split, putBack, unattributed) = await deadline.BoundAsync("filing the issues", () => SeedAsync(baseUrl, harness.Services));

            // 1. The ticket left whole shows the line, under the description's heading and ahead of its editor.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{whole}", reducedMotion: true);
            var p = harness.Page!;
            var line = p.Locator($"{DescriptionSection} p.text-muted", new() { HasTextString = Opening });
            await deadline.BoundAsync("waiting for the line", () => line.WaitForAsync());
            Assert.Equal(Line, (await deadline.BoundAsync("reading the line", () => line.InnerTextAsync())).Trim());
            await harness.FullPageScreenshotAsync(deadline, "1-left-whole");

            // 2. A saved edit to the description takes the line away with no reload.
            await harness.ClickAsync(deadline, $"{DescriptionSection} button:text-is(\"Edit\")");
            // A phone has a coarse pointer and gets the plain textarea; a desk gets the editor.
            var editor = $"{DescriptionSection} {EditorHost}, {DescriptionSection} textarea";
            await harness.WaitForVisibleAsync(deadline, editor);
            await harness.ClickAsync(deadline, editor);
            await harness.InsertTextAsync(deadline, " A person added this.");
            // Save sits in the section head on a desk, and in the bar above the keyboard on a phone.
            var save = profile is null
                ? $"{DescriptionSection} .hatch-section-actions button:text-is(\"Save\")"
                : ".hatch-description-bar button:text-is(\"Save\")";
            await harness.WaitForVisibleAsync(deadline, save);
            await harness.ClickAsync(deadline, save);
            await deadline.BoundAsync("waiting for the line to go", () =>
                p.Locator("p", new() { HasTextString = Opening }).WaitForAsync(new() { State = WaitForSelectorState.Detached }));
            await harness.FullPageScreenshotAsync(deadline, "2-after-edit");

            // 3. The same ticket, read again, carries none.
            await deadline.BoundAsync("reloading", () => p.ReloadAsync());
            await deadline.BoundAsync("waiting for the description", () => p.Locator(DescriptionSection).WaitForAsync());
            Assert.Equal(0, await deadline.BoundAsync("counting lines after the reload", () =>
                p.Locator("p", new() { HasTextString = Opening }).CountAsync()));
            Assert.Null(await ReadReasonAsync(baseUrl, whole));

            // 4. The split ticket shows no line, and its history says what the split did, in words.
            await deadline.BoundAsync("going to the split ticket", () => p.GotoAsync($"/issues/{split}"));
            await deadline.BoundAsync("waiting for the description", () => p.Locator(DescriptionSection).WaitForAsync());
            Assert.Equal(0, await deadline.BoundAsync("counting lines on the split ticket", () =>
                p.Locator("p", new() { HasTextString = Opening }).CountAsync()));
            await deadline.BoundAsync("opening the history", () => p.Locator("summary.hatch-section-title", new() { HasTextString = "History" }).ClickAsync());
            var row = p.Locator(".hatch-event", new() { HasTextString = "texts split" });
            await deadline.BoundAsync("waiting for the texts split row", () => row.First.WaitForAsync());
            var words = await deadline.BoundAsync("reading the row", () => row.First.InnerTextAsync());
            Assert.Contains(SplitWords, words);
            Assert.DoesNotContain("→", words);
            await harness.FullPageScreenshotAsync(deadline, "3-split-history");

            // 4b. A board upgraded before HA-2972 had already split a ticket under "operator"; the put-back
            // ticket's history shows both the split and the put-back, badged "texts put back".
            await deadline.BoundAsync("going to the put-back ticket", () => p.GotoAsync($"/issues/{putBack}"));
            await deadline.BoundAsync("waiting for the description", () => p.Locator(DescriptionSection).WaitForAsync());
            // The History section's open state is remembered page-wide (IssueSection), so the client-side
            // navigation above may already have it open from the split ticket - click only where it is not.
            var historyDetails = p.Locator("details.hatch-issue-section:has(> summary:has-text(\"History\"))");
            if (!await deadline.BoundAsync("reading the history section's open state", () => historyDetails.EvaluateAsync<bool>("el => el.open")))
                await deadline.BoundAsync("opening the history", () => p.Locator("summary.hatch-section-title", new() { HasTextString = "History" }).ClickAsync());
            var putBackBadge = p.Locator(".hatch-event .hatch-badge", new() { HasTextString = "texts put back" });
            await deadline.BoundAsync("waiting for the texts put back badge", () => putBackBadge.First.WaitForAsync());
            var putBackRow = p.Locator(".hatch-event", new() { HasTextString = "texts put back" });
            var putBackWords = await deadline.BoundAsync("reading the put-back row", () => putBackRow.First.InnerTextAsync());
            Assert.Contains(PutBackWords, putBackWords);
            Assert.Equal(1, await deadline.BoundAsync("counting the split row", () =>
                p.Locator(".hatch-event", new() { HasTextString = "texts split" }).CountAsync()));
            await harness.FullPageScreenshotAsync(deadline, "3b-putback-history");

            // 5. The ticket left whole for the unattributed name says what that name is.
            await deadline.BoundAsync("going to the unattributed ticket", () => p.GotoAsync($"/issues/{unattributed}"));
            await deadline.BoundAsync("waiting for its line", () => line.WaitForAsync());
            Assert.Equal(UnattributedLine, (await deadline.BoundAsync("reading its line", () => line.InnerTextAsync())).Trim());
            await deadline.BoundAsync("bringing its line into view", () => line.EvaluateAsync("el => el.scrollIntoView({ block: 'center' })"));
            output.WriteLine($"{where} page: {await harness.ScreenshotAsync(deadline, "4-unattributed-page")}");

            // 6. The board's peek says it in the same words.
            if (profile is null)
            {
                await harness.GoToAsync(deadline, "/");
                var card = $"[data-issue-key='{unattributed}']";
                await harness.WaitForVisibleAsync(deadline, card);
                await deadline.BoundAsync("peeking the card", () => p.Locator(card).ClickAsync());
                var peeked = p.Locator($"{PeekDescription} p.text-muted", new() { HasTextString = Opening });
                await deadline.BoundAsync("waiting for the peek's line", () => peeked.WaitForAsync());
                Assert.Equal(UnattributedLine, (await deadline.BoundAsync("reading the peek's line", () => peeked.InnerTextAsync())).Trim());
                output.WriteLine($"{where} peek: {await harness.ScreenshotAsync(deadline, "5-unattributed-peek")}");
            }

            harness.AssertNoPageErrors();
            output.WriteLine($"{where}: the line showed on the ticket left whole, went on an edit, and the split read in words.");
        }
        catch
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
    /// A project and four tasks: the first marked as left whole, the second carrying the event of a split, the
    /// third carrying both a split and the put-back HA-2973 writes for a board upgraded before HA-2972, the
    /// fourth left whole for the unattributed name. Only the upgrade sets any of it.
    /// </summary>
    private static async Task<(string Whole, string Split, string PutBack, string Unattributed)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var whole = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Left whole", "A person wrote this.", null, null, null));
        var split = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Split", "A person wrote this.", null, null, null));
        var putBack = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Put back", "Typed with nobody signed in.", null, null, null));
        var unattributed = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Typed unsigned", "Typed with nobody signed in.", null, null, null));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var wholeRow = db.Issues.Single(i => i.Project!.Key == "E2E" && i.Title == "Left whole");
        wholeRow.LeftWholeReason = LeftWholeReasons.PersonAfterSession;

        var unattributedRow = db.Issues.Single(i => i.Project!.Key == "E2E" && i.Title == "Typed unsigned");
        unattributedRow.LeftWholeReason = LeftWholeReasons.UnknownWriter;
        unattributedRow.LeftWholeName = LeftWholeReasons.UnattributedName;
        // As the upgrade leaves one: filed under the name, and no writer named for the description.
        unattributedRow.CreatedBy = LeftWholeReasons.UnattributedName;
        unattributedRow.DescriptionWrittenBy = null;
        unattributedRow.DescriptionWrittenByKind = null;

        var splitRow = db.Issues.Single(i => i.Project!.Key == "E2E" && i.Title == "Split");
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = splitRow.Id,
            Actor = "the upgrade",
            Kind = EfHatchIssueEvent.TextsSplit,
            Payload = JsonSerializer.Serialize(
                new
                {
                    from = new { description = "What a session wrote.", specification = "" },
                    to = new { description = "A person wrote this.", specification = "What a session wrote." },
                },
                Web),
            At = DateTimeOffset.UtcNow,
        });

        var putBackRow = db.Issues.Single(i => i.Project!.Key == "E2E" && i.Title == "Put back");
        putBackRow.LeftWholeReason = LeftWholeReasons.UnknownWriter;
        putBackRow.LeftWholeName = LeftWholeReasons.UnattributedName;
        putBackRow.CreatedBy = LeftWholeReasons.UnattributedName;
        putBackRow.DescriptionWrittenBy = null;
        putBackRow.DescriptionWrittenByKind = null;
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = putBackRow.Id,
            Actor = "the board",
            Kind = EfHatchIssueEvent.TextsSplit,
            Payload = JsonSerializer.Serialize(
                new
                {
                    from = new { description = "Typed with nobody signed in.", specification = "" },
                    to = new { description = "", specification = "Typed with nobody signed in." },
                },
                Web),
            At = DateTimeOffset.UtcNow,
        });
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = putBackRow.Id,
            Actor = "the board",
            Kind = EfHatchIssueEvent.TextsPutBack,
            Payload = JsonSerializer.Serialize(
                new
                {
                    from = new { description = "", specification = "Typed with nobody signed in." },
                    to = new { description = "Typed with nobody signed in.", specification = "" },
                },
                Web),
            At = DateTimeOffset.UtcNow,
        });

        await db.SaveChangesAsync();

        return (whole.Key, split.Key, putBack.Key, unattributed.Key);
    }

    private static async Task<string?> ReadReasonAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var issue = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web);
        return issue!.LeftWholeReason;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
