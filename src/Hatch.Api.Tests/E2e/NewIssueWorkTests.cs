using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3850: a work ticket is filed through the New issue dialog, and under
/// another work ticket from the issue page's child composer. The dialog's Type
/// pill and the board's Types panel offer work with a tile of its own, and the
/// composer under a work ticket starts on work and offers work, story, task and
/// bug. Two cases, each with a host of its own, so neither runs near the cap.
/// </summary>
public class NewIssueWorkTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Panel = ".hatch-modal__panel";
    private const string TypePill = ".hatch-modal__panel .hatch-type-pill-press";
    private const string TypeBand = ".hatch-modal__panel .hatch-type-pill-band";
    private const string Title = ".hatch-modal__panel .hatch-field:has(> .hatch-field__control > .hatch-field__label:text-is(\"Title\")) input";
    private const string FileIt = ".hatch-modal__panel .hatch-newissue-actions button:has-text(\"File it\")";
    private const string TypesPanel = ".hatch-types-panel[aria-label=\"Issue types\"]";
    private const string TypesTrigger = "button[aria-label=\"Types\"]";
    private const string Composer = ".hatch-child-composer";
    private const string ComposerPill = ".hatch-child-composer .hatch-type-pill-press";
    private const string ComposerBand = ".hatch-child-composer .hatch-type-pill-band";
    private const string ComposerTitle = ".hatch-child-composer-title input";

    /// <summary>Runs in the page: the Types panel's rows, in order.</summary>
    private const string TypeRowsScript = """
        () => [...document.querySelectorAll('.hatch-types-panel[aria-label="Issue types"] input[type=checkbox]')].map((i) => (i.closest('label') ?? i.parentElement).textContent.trim())
        """;

    /// <summary>Runs in the page: a band's steps, each with its word and whether it draws a tile.</summary>
    private const string StepsScript = """
        (band) => [...document.querySelectorAll(band + ' .hatch-type-pill-step')].map((el) => ({
          word: el.textContent.trim(),
          hasTile: el.querySelector('svg .hatch-type-tile-face') !== null,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheDialogAndTheTypesPanel_OfferWork_AndAWorkTicketIsFiled()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueWork");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await SeedProjectAsync(harness.Services);

            await harness.OpenBoardAsync(deadline, baseUrl);
            await harness.WaitForFirstColumnAsync(deadline);
            var page = harness.Page!;

            // 1. The dialog's Type pill offers work, with a tile of its own.
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.ClickAsync(deadline, TypePill);
            await harness.WaitForVisibleAsync(deadline, TypeBand);
            await harness.EvaluateAsync<JsonElement?>(deadline, "settling the band", "async () => { await Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))); }");
            var steps = await harness.EvaluateAsync<JsonElement>(deadline, "reading the dialog's steps", StepsScript, TypeBand);
            output.WriteLine(steps.ToString());
            await harness.ScreenshotAsync(deadline, "NewIssueWork-band");
            var words = steps.EnumerateArray().Select(s => s.GetProperty("word").GetString()).ToArray();
            Assert.Equal(["work", "ambition", "epic", "reflection", "brainstorm", "screening", "shaping", "story", "task", "bug"], words);
            Assert.All(steps.EnumerateArray(), s => Assert.True(s.GetProperty("hasTile").GetBoolean(), $"a step has no tile: {steps}"));

            // Work is already the dialog's default, marked and disabled in the band: closing the pill leaves it chosen.
            await harness.ClickAsync(deadline, TypePill);
            await harness.WaitForHiddenAsync(deadline, TypeBand);
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("The whole of ordering"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync("waiting for the work ticket's card", () => page.Locator(E2eHarness.Column, new() { HasTextString = "The whole of ordering" }).First.WaitForAsync());

            // 2. The board's Types panel offers it, after shaping.
            await harness.ClickAsync(deadline, TypesTrigger);
            await harness.WaitForVisibleAsync(deadline, TypesPanel);
            var rows = await harness.EvaluateAsync<string[]>(deadline, "reading the Types panel", TypeRowsScript);
            output.WriteLine("types: " + string.Join("|", rows));
            await harness.ScreenshotAsync(deadline, "NewIssueWork-types");
            Assert.Equal(10, rows.Length);
            Assert.Contains("work", rows[0], StringComparison.OrdinalIgnoreCase);
            Assert.Contains("shaping", rows[6], StringComparison.OrdinalIgnoreCase);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var top = await http.GetFromJsonAsync<IssueDto>("/api/issues/ORD-1", Web);
            Assert.Equal("work", top!.Type);
            Assert.Null(top.ParentKey);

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheChildComposer_UnderAWorkTicket_StartsOnWork_AndFilesWorkUnderWork()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueWorkComposer");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, null);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await SeedProjectAsync(harness.Services);
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            using (var made = await http.PostAsJsonAsync("/api/issues", new IssueCreateRequest(1, "work", "The whole of ordering", null, null, null, null), Web))
                Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());

            // 1. Its page starts the composer on work, and offers work, story, task and bug.
            await harness.OpenAsync(deadline, baseUrl, "/issues/ORD-1");
            var page = harness.Page!;
            await harness.WaitForVisibleAsync(deadline, ComposerPill);
            Assert.Equal("work", (await page.Locator(ComposerPill).InnerTextAsync()).Trim());
            await harness.ClickAsync(deadline, ComposerPill);
            await harness.WaitForVisibleAsync(deadline, ComposerBand);
            await harness.EvaluateAsync<JsonElement?>(deadline, "settling the band", "async () => { document.querySelector('.hatch-child-composer').scrollIntoView({ block: 'center' }); await Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))); }");
            var under = await harness.EvaluateAsync<JsonElement>(deadline, "reading the composer's steps", StepsScript, ComposerBand);
            output.WriteLine(under.ToString());
            await harness.ScreenshotAsync(deadline, "NewIssueWorkComposer-band");
            Assert.Equal(["work", "story", "task", "bug"], under.EnumerateArray().Select(s => s.GetProperty("word").GetString()).ToArray());

            // 2. Filing work under work.
            // The current type's step is marked and cannot be pressed, so the pill folds the band again.
            Assert.True(await page.Locator(ComposerBand).GetByRole(AriaRole.Button, new() { Name = "work", Exact = true }).IsDisabledAsync());
            await harness.ClickAsync(deadline, ComposerPill);
            await harness.WaitForHiddenAsync(deadline, ComposerBand);
            await deadline.BoundAsync("typing the title", () => page.Locator(ComposerTitle).FillAsync("The ordering screens"));
            await deadline.BoundAsync("pressing File it", () => page.Locator(Composer).GetByRole(AriaRole.Button, new() { Name = "File it", Exact = true }).ClickAsync());
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the title box to clear",
                $"() => document.querySelector('{ComposerTitle}')?.value === ''");
            await harness.ScreenshotAsync(deadline, "NewIssueWorkComposer-filed");

            var children = await http.GetFromJsonAsync<IssueDto[]>("/api/issues?parentKey=ORD-1", Web);
            var child = Assert.Single(children!);
            Assert.Equal("work", child.Type);
            Assert.Equal("The ordering screens", child.Title);
            Assert.Equal("ORD-1", child.ParentKey);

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
