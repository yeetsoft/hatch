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
/// HA-2837, HA-3262: <c>/bulk</c> opens Search with bulk edit on; there
/// <c>under = KEY</c> lists what hangs under an issue closed long ago, the
/// Change form's Parent edit finds that issue by title words, and Apply makes it
/// the parent of every ticked issue. In a scoped tab the parent field offers no
/// issue of a project outside the scope, and the page does not scroll sideways.
///
/// <para>Seeded: project CLO with an open task, a closed epic (closed 30 days
/// ago, so off the board under its default horizon) and an open task filed
/// under that epic; and project OTH with a closed epic sharing the two title
/// words.</para>
/// </summary>
public class BulkClosedParentTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string TitleWords = "zenith horizon";

    private const string PickerSearch = ".hatch-issue-picker-popup .hatch-issue-picker-search";
    private const string SearchBox = "input[aria-label=\"Search issues\"]";
    private const string ParentChangeSelect = "select[aria-label=\"Parent change\"]";

    private static string Button(string label) => $"button[role=combobox][aria-label=\"{label}\"]";
    private static string Options(string label) => $"[role=listbox][aria-label=\"{label}\"] [role=option]";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Desktop_FindsAClosedParent() => RunAsync("desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Phone_FindsAClosedParent()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string where, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness($"BulkClosedParent-{where}");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("seeding the issues", () => SeedAsync(harness.Services));

            // The old address opens Search with bulk edit on, replacing its own history entry.
            await harness.OpenAsync(deadline, baseUrl, "/bulk");
            var page = harness.Page!;
            // Polled, not the page's address wait: with the address already /search?bulk=1 it never returned
            // (HA-3485), the app having replaced the address in place rather than navigated.
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for Search with bulk on",
                "() => location.pathname === '/search' && location.search === '?bulk=1'");
            await harness.WaitForVisibleAsync(deadline, ParentChangeSelect);
            await ResultRowsAsync(harness, deadline, "OTH-1");
            // Nothing starts ticked: the head's tick takes every hit.
            await deadline.BoundAsync(
                "waiting for nothing ticked",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "4 of 4 · 0 ticked" }).WaitForAsync());
            await deadline.BoundAsync("ticking every hit", () => page.GetByLabel("Tick every hit").CheckAsync());
            await deadline.BoundAsync(
                "waiting for every hit ticked",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "4 of 4 · 4 ticked" }).WaitForAsync());
            output.WriteLine("bulk-search-open: " + await harness.ScreenshotAsync(deadline, "bulk-search-open"));

            // `under` finds what hangs below the closed epic, as the old Ancestor filter did.
            await deadline.BoundAsync("typing under", () => page.Locator(SearchBox).FillAsync("under = CLO-2"));
            var rows = "";
            await ResultRowsAsync(harness, deadline, "CLO-3");
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the new hits only",
                "() => ![...document.querySelectorAll('tbody tr')].some((r) => r.textContent.includes('CLO-1'))");
            rows = await RowsAsync(harness, deadline);
            Assert.DoesNotContain("CLO-1", rows);
            Assert.Contains("bulk=1", page.Url);
            // A changed search clears every tick.
            await deadline.BoundAsync(
                "waiting for the ticks cleared",
                () => page.Locator(".hatch-search-results-line", new() { HasTextString = "1 of 1 · 0 ticked" }).WaitForAsync());

            // A search that matches nothing leaves the button off, with its sentence.
            await deadline.BoundAsync("typing nonsense", () => page.Locator(SearchBox).FillAsync("under = CLO-999"));
            await deadline.BoundAsync(
                "waiting for the sentence",
                () => page.GetByText("Bulk edit needs results.").WaitForAsync());
            Assert.True(await deadline.BoundAsync(
                "reading whether Bulk edit is off",
                () => page.GetByRole(AriaRole.Button, new() { Name = "Bulk edit", Exact = true }).IsDisabledAsync()));

            // Parent edit: find the open task by title words, make the closed epic its parent.
            await deadline.BoundAsync("typing title words", () => page.Locator(SearchBox).FillAsync("title ~ \"Open task\""));
            rows = await ResultRowsAsync(harness, deadline, "CLO-1");
            Assert.DoesNotContain("CLO-3", rows);
            await deadline.BoundAsync("ticking the hit", () => page.GetByLabel("Include CLO-1").CheckAsync());
            await harness.WaitForVisibleAsync(deadline, ParentChangeSelect);
            await harness.SelectOptionAsync(deadline, ParentChangeSelect, "issue");
            var change = await FindAsync(harness, deadline, "Parent change issue", "CLO-2");
            Assert.Contains("OTH-1", change);
            output.WriteLine("unscoped parent change options: " + change);
            output.WriteLine("bulk-parent-change: " + await harness.ScreenshotAsync(deadline, "bulk-parent-change"));
            await TakeAsync(harness, deadline, "Parent change issue", "CLO-2");
            await AssertFitsAsync(harness, deadline, profile is not null);
            await harness.ClickAsync(deadline, "button:has-text(\"Apply to 1\")");
            await deadline.BoundAsync(
                "waiting for the outcome line",
                () => page.Locator(".hatch-bulk-outcome", new() { HasTextString = "1 changed" }).WaitForAsync());
            output.WriteLine("bulk-outcome: " + await harness.ScreenshotAsync(deadline, "bulk-outcome"));

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(20) };
            var task = await deadline.BoundAsync("reading CLO-1 back", () => http.GetFromJsonAsync<IssueDto>("/api/issues/CLO-1", Web));
            Assert.Equal("CLO-2", task!.ParentKey);

            // Scoped to CLO: the other project's closed epic is not offered.
            await harness.GoToAsync(deadline, "/search?bulk=1&scope=CLO");
            await harness.WaitForVisibleAsync(deadline, ParentChangeSelect);
            await ResultRowsAsync(harness, deadline, "CLO-3");
            Assert.DoesNotContain("OTH-1", await RowsAsync(harness, deadline));

            await harness.SelectOptionAsync(deadline, ParentChangeSelect, "issue");
            var scopedChange = await FindAsync(harness, deadline, "Parent change issue", "CLO-2");
            output.WriteLine("scoped parent change options: " + scopedChange);
            Assert.DoesNotContain("OTH-1", scopedChange);
            output.WriteLine("bulk-scoped: " + await harness.ScreenshotAsync(deadline, "bulk-scoped"));
            await AssertFitsAsync(harness, deadline, profile is not null);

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

    /// <summary>Opens the picker, types the shared words, waits for <paramref name="expect"/> among its options and returns them all.</summary>
    private static async Task<string> FindAsync(E2eHarness harness, Deadline deadline, string label, string expect)
    {
        var page = harness.Page!;
        await harness.ClickAsync(deadline, Button(label));
        await deadline.BoundAsync("typing title words", () => page.Locator(PickerSearch).FillAsync(TitleWords));
        await deadline.BoundAsync(
            $"waiting for {expect} among {label}'s options",
            () => page.Locator(Options(label), new() { HasTextString = expect }).First.WaitForAsync());
        // A beat for the rest of the lookup's rows to land where they are going to.
        await Task.Delay(500);
        return await deadline.BoundAsync(
            $"reading {label}'s options",
            async () => string.Join("|", await page.Locator(Options(label)).AllInnerTextsAsync()));
    }

    private static async Task TakeAsync(E2eHarness harness, Deadline deadline, string label, string key)
    {
        var page = harness.Page!;
        await deadline.BoundAsync($"taking {key}", () => page.Locator(Options(label), new() { HasTextString = key }).First.ClickAsync());
        await deadline.BoundAsync(
            $"waiting for the {label} face to read {key}",
            () => page.Locator(Button(label), new() { HasTextString = key }).WaitForAsync());
    }

    /// <summary>The page may not scroll sideways on the phone; on the desktop the same check costs nothing, so it is made there too.</summary>
    private static async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, bool phone)
    {
        var overflow = await harness.EvaluateAsync<double>(
            deadline,
            "measuring sideways scroll",
            "() => document.documentElement.scrollWidth - window.innerWidth");
        Assert.True(overflow <= 1, $"the page scrolls sideways{(phone ? " on the phone" : "")} by {overflow}px");
    }

    private static async Task<string> ResultRowsAsync(E2eHarness harness, Deadline deadline, string expect)
    {
        var page = harness.Page!;
        await deadline.BoundAsync(
            $"waiting for {expect} in the results",
            () => page.Locator("tbody tr", new() { HasTextString = expect }).First.WaitForAsync());
        return await RowsAsync(harness, deadline);
    }

    /// <summary>Every result row's text, joined; bound, since the browser's own timeout is off.</summary>
    private static Task<string> RowsAsync(E2eHarness harness, Deadline deadline)
    {
        var page = harness.Page!;
        return deadline.BoundAsync(
            "reading the result rows",
            async () => string.Join("|", await page.Locator("tbody tr").AllInnerTextsAsync()));
    }

    private static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;
        var closedAt = now.AddDays(-30);

        var clo = new EfHatchProject { Key = "CLO", Name = "Closed lookup", CreatedAt = now, NextIssueNumber = 4 };
        var oth = new EfHatchProject { Key = "OTH", Name = "Elsewhere", CreatedAt = now, NextIssueNumber = 2 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        db.AddRange(clo, oth, todo, done);
        await db.SaveChangesAsync();

        EfHatchIssue Issue(EfHatchProject project, int number, string type, string title, EfHatchStatus status, DateTimeOffset? closed = null) => new()
        {
            ProjectId = project.Id, Number = number, Type = type, Title = title, Description = "", StatusId = status.Id,
            Rank = 1024 * number, CreatedBy = "operator", CreatedAt = now, UpdatedAt = now, ClosedAt = closed,
        };

        var open = Issue(clo, 1, "task", "Open task on the board", todo);
        var epic = Issue(clo, 2, "epic", "Epic past the zenith horizon", done, closedAt);
        var elsewhere = Issue(oth, 1, "epic", "Elsewhere past the zenith horizon", done, closedAt);
        db.Issues.AddRange(open, epic, elsewhere);
        await db.SaveChangesAsync();

        var child = Issue(clo, 3, "task", "Child of the closed epic", todo);
        child.ParentId = epic.Id;
        db.Issues.Add(child);
        await db.SaveChangesAsync();
    }
}
