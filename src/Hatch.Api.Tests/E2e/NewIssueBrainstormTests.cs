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
/// HA-3532: a brainstorm is filed through the New issue dialog and takes no parent.
/// The dialog opened on a brainstorm has no Parent field, the issue page it files
/// draws a brainstorm type pill and no child composer, and the board's Types
/// panel offers it after reflection.
/// </summary>
public class NewIssueBrainstormTests(ITestOutputHelper output)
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
    private const string ParentButton = ".hatch-modal__panel button[role=combobox][aria-label=Parent]";
    private const string TypesPanel = ".hatch-types-panel[aria-label=\"Issue types\"]";
    private const string TypesTrigger = "button[aria-label=\"Types\"]";

    /// <summary>Runs in the page: the dialog's field labels in document order.</summary>
    private const string LabelsScript = """
        () => [...document.querySelectorAll('.hatch-modal__panel .hatch-field__label')].map((l) => l.textContent)
        """;

    /// <summary>Runs in the page: the Types panel's rows, in order.</summary>
    private const string TypeRowsScript = """
        () => [...document.querySelectorAll('.hatch-types-panel[aria-label="Issue types"] input[type=checkbox]')].map((i) => (i.closest('label') ?? i.parentElement).textContent.trim())
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ABrainstormTakesNoParent_AndItsPageDrawsNoChildComposer()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("NewIssueBrainstorm");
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

            // The dialog opens on an epic, so pick the type first: a brainstorm has no Parent field.
            await harness.ClickAsync(deadline, ".hatch-topbar-new");
            await harness.WaitForVisibleAsync(deadline, Panel);
            await harness.ClickAsync(deadline, TypePill);
            await harness.WaitForVisibleAsync(deadline, TypeBand);
            await harness.ScreenshotAsync(deadline, "NewIssueBrainstorm-band");
            await deadline.BoundAsync("pressing brainstorm", () => page.Locator(TypeBand).GetByRole(AriaRole.Button, new() { Name = "brainstorm", Exact = true }).ClickAsync());
            await harness.WaitForHiddenAsync(deadline, TypeBand);
            var labels = await harness.EvaluateAsync<string[]>(deadline, "reading the brainstorm's fields", LabelsScript);
            output.WriteLine(string.Join(", ", labels));
            await harness.ScreenshotAsync(deadline, "NewIssueBrainstorm-dialog");
            Assert.Contains("Title", labels);
            Assert.DoesNotContain("Parent", labels);
            Assert.Equal(0, await page.Locator(ParentButton).CountAsync());
            await deadline.BoundAsync("typing the title", () => page.Locator(Title).FillAsync("Ideas for partner ordering"));
            await harness.ClickAsync(deadline, FileIt);
            await harness.WaitForHiddenAsync(deadline, Panel);
            await deadline.BoundAsync("waiting for the brainstorm's card", () => page.Locator(E2eHarness.Column, new() { HasTextString = "Ideas for partner ordering" }).First.WaitForAsync());
            await harness.ScreenshotAsync(deadline, "NewIssueBrainstorm-board");

            // The Types panel offers it, after reflection.
            await harness.ClickAsync(deadline, TypesTrigger);
            await harness.WaitForVisibleAsync(deadline, TypesPanel);
            var rows = await harness.EvaluateAsync<string[]>(deadline, "reading the Types panel", TypeRowsScript);
            output.WriteLine("types: " + string.Join("|", rows));
            await harness.ScreenshotAsync(deadline, "NewIssueBrainstorm-types");
            Assert.Equal(10, rows.Length);
            Assert.Contains("brainstorm", rows[4], StringComparison.OrdinalIgnoreCase);
            Assert.Contains("reflection", rows[3], StringComparison.OrdinalIgnoreCase);

            // The server took it, with no parent; its page has the pill and no child composer.
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var issue = await http.GetFromJsonAsync<IssueDto>("/api/issues/ORD-1", Web);
            Assert.Equal("brainstorm", issue!.Type);
            Assert.Null(issue.ParentKey);

            await harness.OpenAsync(deadline, baseUrl, "/issues/ORD-1");
            await harness.WaitForVisibleAsync(deadline, ".hatch-type-badge");
            await harness.ScreenshotAsync(deadline, "NewIssueBrainstorm-page");
            var badge = await harness.EvaluateAsync<string>(deadline, "reading the badge", "() => document.querySelector('.hatch-type-badge')?.textContent ?? ''");
            Assert.Equal("brainstorm", badge.Trim());
            Assert.Equal(0, await harness.EvaluateAsync<int>(deadline, "counting child composers", "() => document.querySelectorAll('.hatch-child-composer').length"));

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
