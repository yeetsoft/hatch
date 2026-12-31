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
/// HA-2964: the title-level pill on the issue page's status band, rendered and
/// driven against the real host and the built bundle, on a desk and a phone
/// profile. Nothing is stubbed: a press makes the real <c>PUT</c>, and the case
/// reloads to see the pill hold what it was set to.
///
/// <para>An ordinary issue is set to each level in turn and reloaded after each;
/// an issue marked as carrying a title the board made up (written through the
/// context, since only the board's own filing paths set the mark) shows the
/// stand-in line at <c>tidy</c> and not at <c>locked</c>. The band is opened
/// under the light and the dark colour scheme and a screenshot of each level is
/// left in the case's artifact directory, so the three lights can be told apart
/// by eye. The document must not scroll sideways with the band open.</para>
/// </summary>
public class TitleLevelPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string StandInWords = "The board made this title up, so a session may still replace it.";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePill_SetsAndHoldsEachLevel_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "TitleLevel");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePill_SetsAndHoldsEachLevel_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "TitleLevelPhone");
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
            var (plain, standIn) = await deadline.BoundAsync("filing the issues", () => SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{plain}", reducedMotion: true);
            var p = harness.Page!;
            var pill = p.Locator("button.hatch-titlelevel-pill");

            // 1. The pill is in the status band, after Human work, Design and Fixes the trunk, then before Category, and wears the default level.
            await deadline.BoundAsync("waiting for the pill", () => pill.WaitForAsync());
            Assert.Contains("Tidy", await deadline.BoundAsync("reading the pill", () => pill.InnerTextAsync()));
            var labels = await deadline.BoundAsync("reading the labels", () => p.Locator(".hatch-status-bar > .hatch-status-bar-label").AllInnerTextsAsync());
            Assert.Equal("TITLE LEVEL", labels[^2].ToUpperInvariant());
            Assert.Equal("FIXES THE TRUNK", labels[^3].ToUpperInvariant());
            Assert.Equal("DESIGN", labels[^4].ToUpperInvariant());
            Assert.Equal("HUMAN WORK", labels[^5].ToUpperInvariant());

            // 2. Pressed, it opens three steps: the held one marked and disabled, each with its sentence.
            await deadline.BoundAsync("opening the band", () => pill.ClickAsync());
            var steps = p.Locator(".hatch-titlelevel-step");
            await deadline.BoundAsync("waiting for the steps", () => steps.Nth(2).WaitForAsync());
            Assert.Equal(3, await deadline.BoundAsync("counting steps", () => steps.CountAsync()));
            Assert.Equal(1, await deadline.BoundAsync("counting held steps", () => p.Locator(".hatch-titlelevel-step:disabled[aria-pressed='true']").CountAsync()));
            var bandText = await deadline.BoundAsync("reading the band", () => p.Locator(".hatch-titlelevel-band").InnerTextAsync());
            Assert.Contains("A session may give it a new title.", bandText);
            Assert.Contains("A session may fix its spelling, grammar and length, and it stays recognisably as written.", bandText);
            Assert.Contains("A session may not change it.", bandText);
            Assert.DoesNotContain(StandInWords, bandText);
            await AssertNoSidewaysScrollAsync(harness, deadline, where, "band open");

            await SnapAsync(harness, deadline, "1-tidy-light");
            await deadline.BoundAsync("dark scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await SnapAsync(harness, deadline, "1-tidy-dark");
            await deadline.BoundAsync("light scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // 3. Each level is set, saved, and held across a reload.
            foreach (var (level, word) in new[] { ("locked", "Locked"), ("rewrite", "Rewrite"), ("tidy", "Tidy") })
            {
                await deadline.BoundAsync($"pressing {word}", () => p.Locator(".hatch-titlelevel-step", new() { HasTextString = word }).ClickAsync());
                await deadline.BoundAsync($"waiting for the pill to wear {word}", () =>
                    p.Locator("button.hatch-titlelevel-pill", new() { HasTextString = word }).WaitForAsync());
                Assert.Equal(0, await deadline.BoundAsync("counting bands", () => p.Locator(".hatch-titlelevel-band").CountAsync()));
                Assert.Equal(level, await ReadLevelAsync(baseUrl, plain));

                await deadline.BoundAsync("reloading", () => p.ReloadAsync());
                await deadline.BoundAsync($"waiting for the pill to hold {word}", () =>
                    p.Locator("button.hatch-titlelevel-pill", new() { HasTextString = word }).WaitForAsync());

                await deadline.BoundAsync("opening the band", () => p.Locator("button.hatch-titlelevel-pill").ClickAsync());
                await deadline.BoundAsync("waiting for the steps", () => p.Locator(".hatch-titlelevel-step").Nth(2).WaitForAsync());
                Assert.Equal(word, (await deadline.BoundAsync("reading the held step", () =>
                    p.Locator(".hatch-titlelevel-step.here .hatch-titlelevel-step-word").InnerTextAsync())).Trim().TrimStart('●', '◐', '■').Trim());
                await SnapAsync(harness, deadline, $"2-{level}-light");
                await deadline.BoundAsync("dark scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
                await SnapAsync(harness, deadline, $"2-{level}-dark");
                await deadline.BoundAsync("light scheme", () => p.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            }

            // 4. The change is in the history, in words.
            await deadline.BoundAsync("going to the history", () => p.GotoAsync($"/issues/{plain}"));
            await deadline.BoundAsync("waiting for the pill", () => p.Locator("button.hatch-titlelevel-pill").WaitForAsync());
            await deadline.BoundAsync("opening the history", () => p.Locator("summary.hatch-section-title", new() { HasTextString = "History" }).ClickAsync());
            var historyBadges = p.Locator(".hatch-event", new() { HasTextString = "title level" });
            // The history is read when it is first opened, so its rows come a moment after the summary does.
            await deadline.BoundAsync("waiting for a title level row", () => historyBadges.First.WaitForAsync());
            Assert.True(await deadline.BoundAsync("counting the title level rows", () => historyBadges.CountAsync()) > 0, "the history has no `title level` row");
            var history = await deadline.BoundAsync("reading the history", () => p.Locator(".hatch-events").InnerTextAsync());
            Assert.DoesNotContain("title level changed", history);
            Assert.Contains("a session may not change it", history);

            // 5. A stand-in title says so while the level can still be replaced, and stops once it is locked.
            await deadline.BoundAsync("going to the stand-in", () => p.GotoAsync($"/issues/{standIn}"));
            await deadline.BoundAsync("waiting for the pill", () => p.Locator("button.hatch-titlelevel-pill").WaitForAsync());
            await deadline.BoundAsync("opening the band", () => p.Locator("button.hatch-titlelevel-pill").ClickAsync());
            await deadline.BoundAsync("waiting for the stand-in line", () => p.Locator(".hatch-titlelevel-standin").WaitForAsync());
            Assert.Equal(StandInWords, (await deadline.BoundAsync("reading the stand-in line", () => p.Locator(".hatch-titlelevel-standin").InnerTextAsync())).Trim());
            await AssertNoSidewaysScrollAsync(harness, deadline, where, "stand-in band open");
            await SnapAsync(harness, deadline, "3-stand-in");

            await deadline.BoundAsync("pressing Locked", () => p.Locator(".hatch-titlelevel-step", new() { HasTextString = "Locked" }).ClickAsync());
            await deadline.BoundAsync("waiting for the pill to wear Locked", () =>
                p.Locator("button.hatch-titlelevel-pill", new() { HasTextString = "Locked" }).WaitForAsync());
            await deadline.BoundAsync("opening the band", () => p.Locator("button.hatch-titlelevel-pill").ClickAsync());
            await deadline.BoundAsync("waiting for the steps", () => p.Locator(".hatch-titlelevel-step").Nth(2).WaitForAsync());
            Assert.Equal(0, await deadline.BoundAsync("counting stand-in lines", () => p.Locator(".hatch-titlelevel-standin").CountAsync()));

            harness.AssertNoPageErrors();
            output.WriteLine($"{where}: the title-level pill set and held every level.");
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

    /// <summary>A project and two tasks; the second carries the mark of a title the board made up, which only the board's own filing paths set.</summary>
    private static async Task<(string Plain, string StandIn)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("E2E", "E2E"));
        var plain = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Plain title", null, null, null, null));
        var standIn = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Weave: a stand-in title", null, null, null, null));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var row = db.Issues.Single(i => i.Project!.Key == "E2E" && i.Title == "Weave: a stand-in title");
        row.TitleStandIn = true;
        await db.SaveChangesAsync();

        return (plain.Key, standIn.Key);
    }

    private static async Task<string?> ReadLevelAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var issue = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web);
        return issue!.TitleLevel;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
