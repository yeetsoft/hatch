using System.Net.Http.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// <see cref="EfHatchProject.UpdateBeforeMerge"/>, rendered: the project dialog's
/// checkbox as an owner sees, unticks and saves it, and the same setting read out
/// in the sentence a caller who does not own the project reads, in headless
/// Chromium at 1280x800 against the real API serving the built bundle. Set up the
/// way <see cref="ProjectDialogOnePrPolicyTests"/> sets up the same two callers.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class ProjectDialogUpdateBeforeMergeTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ProjectsPath = "/projects";

    private const string Label = "Bring a branch current with the trunk before merging it";

    private const string ReadOutSelector = "p:text-matches(\"^(By pull request|On the trunk), checks\")";

    /// <summary>Runs against the dialog: how many checkboxes carry the label, and how many of those are ticked.</summary>
    private const string LabelledCheckboxScript =
        "(dialog, text) => { const boxes = Array.from(dialog.querySelectorAll('label')).filter(l => l.textContent.trim() === text).map(l => l.querySelector('input[type=checkbox]')).filter(Boolean); return [boxes.length, boxes.filter(b => b.checked).length]; }";

    private const string TextScript = "(p) => p.textContent";

    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    /// <summary>
    /// The owner's half: a project filed through the API brings branches current, so
    /// the box is there and ticked; unticked and saved through the dialog's own Save,
    /// the project reads it off, and a reopened dialog shows it unticked.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheOwnersDialog_TurnsUpdateBeforeMergeOff_AndAReopenedDialogShowsItOff()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogUpdateBeforeMergeOwner");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "UBM"));

            await harness.OpenAsync(deadline, baseUrl, ProjectsPath);

            var violations = new List<string>();

            var dialog = await OpenDialogAsync(harness, deadline, "UBM");
            var before = await CheckboxAsync(harness, deadline, dialog, "update-before-merge-owner-on");
            output.WriteLine($"--- before: {before}");
            if (before != (1, 1)) violations.Add($"before: expected \"{Label}\" once and ticked, found {before}");

            await harness.ClickAsync(deadline, $"{dialog} label:has(input[type=checkbox]):text-is(\"{Label}\") input[type=checkbox]");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            var stored = await deadline.BoundAsync("reading the project back", () => ReadUpdateBeforeMergeAsync(harness.Services, "UBM"));
            output.WriteLine($"--- stored: {stored}");
            if (stored) violations.Add("after: the dialog saved, but the project still brings branches current");

            dialog = await OpenDialogAsync(harness, deadline, "UBM");
            var after = await CheckboxAsync(harness, deadline, dialog, "update-before-merge-owner-off");
            output.WriteLine($"--- after: {after}");
            if (after != (1, 0)) violations.Add($"after: expected \"{Label}\" once and unticked after Save, found {after}");

            Assert.True(
                violations.Count == 0,
                $"The owner's dialog does not behave as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>
    /// The non-owner's half: no checkbox, and the read-out says which way the
    /// project merges - off on one seeded project, on (the default) on the other.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ANonOwnersDialog_ReadsOutWhetherBranchesAreBroughtCurrent_WithNoCheckbox()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogUpdateBeforeMergeNonOwner");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("seeding two projects nobody owns", () => SeedUnownedProjectsAsync(harness.Services));

            await harness.OpenAsync(deadline, baseUrl, ProjectsPath);

            var violations = new List<string>();
            await ReadOutAsync(harness, deadline, "UBO", violations, ", branches merged without being brought current,");
            await ReadOutAsync(harness, deadline, "UBN", violations, ", branches brought current before merging,");

            Assert.True(
                violations.Count == 0,
                $"The non-owner's dialog does not read out as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private async Task ReadOutAsync(E2eHarness harness, Deadline deadline, string key, List<string> violations, string expectContains)
    {
        var dialog = await OpenDialogAsync(harness, deadline, key);

        var readOut = await harness.EvaluateOnAsync<string>(deadline, $"reading {key}'s read-out", $"{dialog} {ReadOutSelector}", TextScript);
        var box = await harness.EvaluateOnAsync<int[]>(deadline, $"counting {key}'s checkbox", dialog, LabelledCheckboxScript, Label);
        await harness.EvaluateOnAsync<bool>(deadline, $"scrolling {key}'s read-out into view", $"{dialog} {ReadOutSelector}", ScrollIntoViewScript);
        var path = await harness.ScreenshotAsync(deadline, $"update-before-merge-non-owner-{key}");
        output.WriteLine($"--- {key}: \"{readOut}\", checkboxes {box[0]}, screenshot {path}");

        if (!readOut.Contains(expectContains, StringComparison.Ordinal))
            violations.Add($"{key}: expected the read-out to contain \"{expectContains}\", it reads \"{readOut}\"");
        if (box[0] != 0)
            violations.Add($"{key}: a non-owner has the \"{Label}\" checkbox, expected only the read-out");

        await harness.ClickAsync(deadline, $"{dialog} button[aria-label=\"Close\"]");
        await harness.WaitForHiddenAsync(deadline, dialog);
    }

    /// <summary>The checkbox's count and ticked count in the open dialog. Takes the screenshot, and leaves the dialog open.</summary>
    private async Task<(int Count, int Ticked)> CheckboxAsync(E2eHarness harness, Deadline deadline, string dialog, string label)
    {
        var box = await harness.EvaluateOnAsync<int[]>(deadline, "counting the checkbox", dialog, LabelledCheckboxScript, Label);
        if (box[0] > 0)
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the checkbox into view", $"{dialog} label:has(input[type=checkbox]):text-is(\"{Label}\")", ScrollIntoViewScript);
        var path = await harness.ScreenshotAsync(deadline, label);
        output.WriteLine($"--- {label}: screenshot {path}");
        return (box[0], box[1]);
    }

    private static async Task<string> OpenDialogAsync(E2eHarness harness, Deadline deadline, string key)
    {
        await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
        var dialog = $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";
        await harness.WaitForVisibleAsync(deadline, dialog);
        return dialog;
    }

    private static async Task<bool> ReadUpdateBeforeMergeAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        return db.Projects.Single(p => p.Key == key).UpdateBeforeMerge;
    }

    /// <summary>Two projects with no <c>ProjectMembers</c> row, so the caller owns neither: <c>UBO</c> merges without updating, <c>UBN</c> keeps the default.</summary>
    private static async Task SeedUnownedProjectsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Projects.AddRange(
            new EfHatchProject { Key = "UBO", Name = "Merges without updating", CreatedAt = now, UpdateBeforeMerge = false },
            new EfHatchProject { Key = "UBN", Name = "Brings branches current", CreatedAt = now });
        await db.SaveChangesAsync();
    }

    /// <summary>A project filed the way any caller files one with the wall off: the local person files it, and so owns it.</summary>
    private static async Task FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }
}
