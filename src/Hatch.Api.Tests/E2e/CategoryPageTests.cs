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
/// HA-4195: the category pill on the issue page's status band, and beside Type in
/// the New issue dialog, rendered and driven against the real host and the built
/// bundle, on a desk and a phone profile. Nothing is stubbed: a press makes the
/// real <c>PATCH</c>, and the case reloads to see the pill hold what it was set to.
///
/// <para>An ordinary task is set to each category in turn and reloaded after each,
/// the history says the change in words under a <c>category</c> badge, and a ticket
/// is filed from the dialog with the category pressed. Until it is pressed the
/// dialog's pill shows what the ticket will be filed with, so a bug type reads Bug.
/// The document must not scroll sideways with the band open.</para>
/// </summary>
public class CategoryPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Panel = ".hatch-modal__panel";
    private const string DialogPill = $"{Panel} .hatch-category-pill-press";
    private const string DialogBand = $"{Panel} .hatch-category-band";
    private const string DialogTitle = $"{Panel} .hatch-newissue-title-row .hatch-field input";
    private const string FileIt = $"{Panel} .hatch-newissue-actions button:has-text(\"File it\")";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePill_SetsAndHoldsEachCategory_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "Category");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePill_SetsAndHoldsEachCategory_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "CategoryPhone");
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
            var plain = await deadline.BoundAsync("filing the issue", () => SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{plain}", reducedMotion: true);
            var p = harness.Page!;
            var pill = p.Locator("button.hatch-category-pill");

            // 1. The pill is last in the status band, after Title level, and wears None.
            await deadline.BoundAsync("waiting for the pill", () => pill.WaitForAsync());
            await deadline.BoundAsync("reading the pill", () => Assertions.Expect(pill).ToContainTextAsync("None"));
            var labels = await deadline.BoundAsync("reading the labels", () => p.Locator(".hatch-status-bar > .hatch-status-bar-label").AllInnerTextsAsync());
            Assert.Equal("CATEGORY", labels[^1].ToUpperInvariant());
            Assert.Equal("TITLE LEVEL", labels[^2].ToUpperInvariant());

            // 2. Pressed, it opens three steps: the held one marked and disabled, each with its word.
            await deadline.BoundAsync("opening the band", () => pill.ClickAsync());
            var steps = p.Locator(".hatch-category-step");
            await deadline.BoundAsync("waiting for the steps", () => steps.Nth(2).WaitForAsync());
            await deadline.BoundAsync("counting steps", () => Assertions.Expect(steps).ToHaveCountAsync(3));
            await deadline.BoundAsync("counting held steps", () => Assertions.Expect(p.Locator(".hatch-category-step:disabled[aria-pressed='true']")).ToHaveCountAsync(1));
            var bandText = await deadline.BoundAsync("reading the band", () => p.Locator(".hatch-category-band").InnerTextAsync());
            foreach (var word in new[] { "Feature", "Bug", "None" }) Assert.Contains(word, bandText);
            await AssertNoSidewaysScrollAsync(harness, deadline, where, "band open");
            await SnapAsync(harness, deadline, "1-none-light");
            await deadline.BoundAsync("dark scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await SnapAsync(harness, deadline, "1-none-dark");
            await deadline.BoundAsync("light scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // 3. Each category is set, saved, and held across a reload.
            foreach (var (category, word) in new[] { ("bug", "Bug"), ("feature", "Feature"), ("none", "None") })
            {
                await deadline.BoundAsync($"pressing {word}", () => p.Locator(".hatch-category-step", new() { HasTextString = word }).ClickAsync());
                await deadline.BoundAsync($"waiting for the pill to wear {word}", () =>
                    p.Locator("button.hatch-category-pill", new() { HasTextString = word }).WaitForAsync());
                await deadline.BoundAsync("counting bands", () => Assertions.Expect(p.Locator(".hatch-category-band")).ToHaveCountAsync(0));
                Assert.Equal(category, await ReadCategoryAsync(baseUrl, plain));

                await deadline.BoundAsync("reloading", () => p.ReloadAsync());
                await deadline.BoundAsync($"waiting for the pill to hold {word}", () =>
                    p.Locator("button.hatch-category-pill", new() { HasTextString = word }).WaitForAsync());

                await deadline.BoundAsync("opening the band", () => p.Locator("button.hatch-category-pill").ClickAsync());
                await deadline.BoundAsync("waiting for the steps", () => p.Locator(".hatch-category-step").Nth(2).WaitForAsync());
                await deadline.BoundAsync("reading the held step", () =>
                    Assertions.Expect(p.Locator(".hatch-category-step.here .hatch-category-step-word")).ToContainTextAsync(word));
                await SnapAsync(harness, deadline, $"2-{category}-light");
                await deadline.BoundAsync("dark scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
                await SnapAsync(harness, deadline, $"2-{category}-dark");
                await deadline.BoundAsync("light scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            }

            // 4. The change is in the history, in words, under a `category` badge.
            await deadline.BoundAsync("going to the history", () => p.GotoAsync($"/issues/{plain}"));
            await deadline.BoundAsync("waiting for the pill", () => p.Locator("button.hatch-category-pill").WaitForAsync());
            await deadline.BoundAsync("opening the history", () => p.Locator("summary.hatch-section-title", new() { HasTextString = "History" }).ClickAsync());
            var rows = p.Locator(".hatch-event", new() { HasTextString = "category" });
            await deadline.BoundAsync("waiting for a category row", () => rows.First.WaitForAsync());
            var history = await deadline.BoundAsync("reading the history", () => p.Locator(".hatch-events").InnerTextAsync());
            Assert.DoesNotContain("category changed", history);
            Assert.Contains("None → Bug", history);
            Assert.Contains("Bug → Feature", history);

            // 5. The dialog's pill shows what the ticket will be filed with, and files what was pressed.
            await deadline.BoundAsync("going to the board", () => p.GotoAsync("/"));
            await harness.WaitForFirstColumnAsync(deadline);
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, DialogPill);
            await deadline.BoundAsync("reading the dialog pill", () => Assertions.Expect(p.Locator(DialogPill)).ToContainTextAsync("None"));
            await AssertNoSidewaysScrollAsync(harness, deadline, where, "dialog open");
            await SnapAsync(harness, deadline, "3-dialog-none");

            await harness.ClickAsync(deadline, DialogPill);
            await harness.WaitForVisibleAsync(deadline, DialogBand);
            await deadline.BoundAsync("pressing Feature", () => p.Locator($"{DialogBand} .hatch-category-step", new() { HasTextString = "Feature" }).ClickAsync());
            await harness.WaitForHiddenAsync(deadline, DialogBand);
            await deadline.BoundAsync("reading the dialog pill", () => Assertions.Expect(p.Locator(DialogPill)).ToContainTextAsync("Feature"));
            await SnapAsync(harness, deadline, "4-dialog-feature");
            await deadline.BoundAsync("typing the title", () => p.Locator(DialogTitle).FillAsync("Filed as a feature"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync("waiting for the card", () =>
                p.Locator(E2eHarness.Column, new() { HasTextString = "Filed as a feature" }).First.WaitForAsync());

            // 6. The press is cleared on filing: the next dialog opens on None again.
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, DialogPill);
            await deadline.BoundAsync("reading the reset pill", () => Assertions.Expect(p.Locator(DialogPill)).ToContainTextAsync("None"));
            await deadline.BoundAsync("typing the title", () => p.Locator(DialogTitle).FillAsync("Filed with no press"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync("waiting for the card", () =>
                p.Locator(E2eHarness.Column, new() { HasTextString = "Filed with no press" }).First.WaitForAsync());

            Assert.Equal("feature", await ReadCategoryAsync(baseUrl, "E2E-2"));
            Assert.Equal("none", await ReadCategoryAsync(baseUrl, "E2E-3"));

            harness.AssertNoPageErrors();
            output.WriteLine($"{where}: the category pill set and held every category, and the dialog filed one.");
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

    /// <summary>The whole page, once the band and the caret have stopped moving, so the band is in the picture on a phone too.</summary>
    private static async Task SnapAsync(E2eHarness harness, Deadline deadline, string label)
    {
        // Pause: the band and the caret animate, and nothing on the page says when they have stopped
        await deadline.BoundAsync("letting the band settle", () => harness.Page!.WaitForTimeoutAsync(400));
        await harness.FullPageScreenshotAsync(deadline, label);
    }

    private static async Task AssertNoSidewaysScrollAsync(E2eHarness harness, Deadline deadline, string where, string when)
    {
        var m = await harness.EvaluateAsync<int[]>(
            deadline, "measuring the document", "() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]");
        var (scroll, client) = (m[0], m[1]);
        Assert.True(scroll == client, $"{where}, {when}: the document scrolls sideways (scrollWidth {scroll} != clientWidth {client})");
    }

    /// <summary>A project, one column and a task, filed through the API.</summary>
    private static async Task<string> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var plain = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Plain title", null, null, null, null));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        if (!db.Statuses.Any())
        {
            db.Add(new EfHatchStatus { Name = "todo", SortOrder = 10 });
            await db.SaveChangesAsync();
        }

        return plain.Key;
    }

    private static async Task<string?> ReadCategoryAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var issue = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web);
        return issue!.Category;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
