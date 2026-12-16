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
/// HA-3186: the New issue dialog's own title-level pill, drawn smaller beside
/// the title box, rendered and driven against the real host and the built
/// bundle, on a desk and a phone profile. One issue is filed untouched - the
/// pill left at Tidy - and a second after pressing Locked first; each issue
/// page is then opened and its own pill checked against what the dialog sent.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class NewIssueTitleLevelPageTests(ITestOutputHelper output)
{
    /// <summary>The whole case's budget. CI's hang limit is 2 minutes from the case's start, so a budget of 120 s or more can never report itself.</summary>
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Panel = ".hatch-modal__panel";
    private const string TitleRow = ".hatch-modal__panel .hatch-newissue-title-row";
    private const string Title = $"{TitleRow} .hatch-field input";
    private const string Pill = $"{TitleRow} .hatch-titlelevel-pill-press";
    private const string Band = $"{TitleRow} .hatch-titlelevel-band";
    private const string FileIt = ".hatch-modal__panel .hatch-newissue-actions button:has-text(\"File it\")";

    /// <summary>Runs in the page: the title row's Field box and pill box, and the document's scroll width - whether the pill sits on the title line rather than wrapping under it.</summary>
    private const string MeasureRowScript = """
        () => {
          const row = document.querySelector('.hatch-newissue-title-row');
          const box = (el) => { const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; };
          return {
            title: box(row.querySelector('.hatch-field')),
            pill: box(row.querySelector('.hatch-titlelevel-pill-press')),
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePill_FilesTheLevelChosen_AtDesktop() => RunAsync(null, "NewIssueTitleLevel");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePill_FilesTheLevelChosen_AtThePhoneProfile()
    {
        return RunAsync(DeviceProfile.IPhone14Pro, "NewIssueTitleLevelPhone");
    }

    private async Task RunAsync(DeviceProfile? profile, string name)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        if (profile is not null) Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var opener = ".hatch-topbar-new";
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("seeding the project", () => SeedProjectAsync(harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            // 1. A fresh dialog's pill reads Tidy, on the title line's right end, small.
            await harness.ClickAsync(deadline, opener);
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.WaitForVisibleAsync(deadline, Pill);
            Assert.Contains("Tidy", await deadline.BoundAsync("reading the pill", () => page.Locator(Pill).InnerTextAsync()));

            var row = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the title row", MeasureRowScript);
            output.WriteLine(row.ToString());
            Assert.True(
                row.GetProperty("pill").GetProperty("left").GetDouble() >= row.GetProperty("title").GetProperty("right").GetDouble(),
                $"the pill does not sit at the title box's right end: {row}");
            Assert.True(
                Math.Abs(row.GetProperty("pill").GetProperty("bottom").GetDouble() - row.GetProperty("title").GetProperty("bottom").GetDouble()) < 4,
                $"the pill is not bottom-aligned with the title box: {row}");
            Assert.True(
                row.GetProperty("scrollWidth").GetDouble() <= row.GetProperty("innerWidth").GetDouble() + 1,
                $"the page scrolls sideways with the title row drawn: {row}");

            var webkit = profile?.Engine == "webkit";

            await SnapAsync(harness, deadline, $"{name}-1-title-row-light", webkit);
            await deadline.BoundAsync("dark scheme", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await SnapAsync(harness, deadline, $"{name}-1-title-row-dark", webkit);
            await deadline.BoundAsync("light scheme", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // 2. Pressed, it opens a band of three steps under the row; no sideways scroll results.
            await harness.ClickAsync(deadline, Pill);
            await harness.WaitForVisibleAsync(deadline, Band);
            Assert.Equal(3, await deadline.BoundAsync("counting steps", () => page.Locator($"{Band} .hatch-titlelevel-step").CountAsync()));
            await AssertNoSidewaysScrollAsync(harness, deadline, "band open");
            await SnapAsync(harness, deadline, $"{name}-2-band-open-light", webkit);
            await deadline.BoundAsync("dark scheme", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await SnapAsync(harness, deadline, $"{name}-2-band-open-dark", webkit);
            await deadline.BoundAsync("light scheme", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // 3. Escape closes only the band: TitleLevelControl.onEscape stops the keydown before
            // Modal's document listener sees it, so the dialog stays open. Chromium and the
            // WebKit on the CI image leave it open; some WebKit builds close it as well, so the
            // phone branch takes both and re-opens the dialog for the filings below. The wait is
            // on the band, which hides either way, never on the dialog.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Band);
            await harness.EvaluateAsync<object?>(deadline, "letting the Escape settle",
                "() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(() => r(null))))");
            var stillOpen = await harness.IsVisibleAsync(deadline, Panel);
            if (profile is null)
                Assert.True(stillOpen, "Escape closed the whole dialog on desktop, not only the band");
            else if (!stillOpen)
            {
                await harness.ClickAsync(deadline, opener);
                await harness.WaitForVisibleAsync(deadline, Panel);
            }

            // 4. Filed untouched: the request carries no titleLevel, and the issue is born tidy.
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Filed at the default level"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the card",
                () => page.Locator(E2eHarness.Column, new() { HasTextString = "Filed at the default level" }).First.WaitForAsync());

            // 5. Pressing Locked before filing: the dialog's own pill shows it, and the second issue is born locked.
            await harness.ClickAsync(deadline, opener);
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.WaitForVisibleAsync(deadline, Pill);
            Assert.Contains("Tidy", await deadline.BoundAsync("reading the reset pill", () => page.Locator(Pill).InnerTextAsync()));
            await harness.ClickAsync(deadline, Pill);
            await harness.WaitForVisibleAsync(deadline, Band);
            await deadline.BoundAsync("pressing Locked", () => page.Locator($"{Band} .hatch-titlelevel-step", new() { HasTextString = "Locked" }).ClickAsync());
            await harness.WaitForHiddenAsync(deadline, Band);
            Assert.Contains("Locked", await deadline.BoundAsync("reading the pill", () => page.Locator(Pill).InnerTextAsync()));
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Filed locked"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync(
                "waiting for the card",
                () => page.Locator(E2eHarness.Column, new() { HasTextString = "Filed locked" }).First.WaitForAsync());

            // 6. The server holds what each filing sent.
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var tidy = await http.GetFromJsonAsync<IssueDto>("/api/issues/ORD-1", Web);
            var locked = await http.GetFromJsonAsync<IssueDto>("/api/issues/ORD-2", Web);
            Assert.Equal("tidy", tidy!.TitleLevel);
            Assert.Equal("locked", locked!.TitleLevel);

            // 7. Each issue page's own pill shows the level it was born at, and the locked one's history holds no title_level_changed.
            await deadline.BoundAsync("opening the tidy issue", () => page.GotoAsync($"{baseUrl}/issues/ORD-1"));
            await harness.WaitForVisibleAsync(deadline, "button.hatch-titlelevel-pill");
            Assert.Contains("Tidy", await deadline.BoundAsync("reading the issue page pill", () => page.Locator("button.hatch-titlelevel-pill").InnerTextAsync()));

            await deadline.BoundAsync("opening the locked issue", () => page.GotoAsync($"{baseUrl}/issues/ORD-2"));
            await harness.WaitForVisibleAsync(deadline, "button.hatch-titlelevel-pill");
            Assert.Contains("Locked", await deadline.BoundAsync("reading the issue page pill", () => page.Locator("button.hatch-titlelevel-pill").InnerTextAsync()));
            await deadline.BoundAsync("opening the history", () => page.Locator("summary.hatch-section-title", new() { HasTextString = "History" }).ClickAsync());
            var history = await deadline.BoundAsync("reading the history", () => page.Locator(".hatch-events").InnerTextAsync());
            Assert.DoesNotContain("title level changed", history);

            harness.AssertNoPageErrors();
            output.WriteLine($"{name}: the dialog filed one issue at tidy and one at locked.");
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

    /// <summary>The whole page, once the band and the caret have stopped moving, so the band is in the picture on a phone too - except on WebKit, where a full-page capture at the phone's device scale can crash the page (HA-3394); there the dialog already fills the phone viewport, so the plain screenshot still has the band in it.</summary>
    private static async Task SnapAsync(E2eHarness harness, Deadline deadline, string label, bool webkit)
    {
        await deadline.BoundAsync("letting the band settle", () => harness.Page!.WaitForTimeoutAsync(400));
        if (webkit)
            await harness.ScreenshotAsync(deadline, label);
        else
            await harness.FullPageScreenshotAsync(deadline, label);
    }

    private static async Task AssertNoSidewaysScrollAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var m = await harness.EvaluateAsync<int[]>(
            deadline, "measuring the document", "() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]");
        var (scroll, client) = (m[0], m[1]);
        Assert.True(scroll == client, $"{when}: the document scrolls sideways (scrollWidth {scroll} != clientWidth {client})");
    }

    /// <summary>One project and one column, written to the host's own database: the dialog files nowhere without a project, and the board draws no column without a status.</summary>
    private static async Task SeedProjectAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        db.AddRange(
            new EfHatchProject { Key = "ORD", Name = "Order", CreatedAt = DateTimeOffset.UtcNow },
            new EfHatchStatus { Name = "todo", SortOrder = 10 });
        await db.SaveChangesAsync();
    }
}
