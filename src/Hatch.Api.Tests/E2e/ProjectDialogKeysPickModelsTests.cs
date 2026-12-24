using System.Net.Http.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3581's keys-and-picks setting, rendered: the project dialog's checkbox as
/// an owner sees and saves it, and its one sentence as a caller who does not own
/// the project reads it, in headless Chromium at 1280x800 against the real API
/// serving the built bundle. A project filed through the API is owned by its
/// filer, so the unowned ones are seeded straight into <see cref="HatchContext"/>
/// with no member row.
/// </summary>
public class ProjectDialogKeysPickModelsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ProjectsPath = "/projects";

    private const string BoxLabel = "Keys may set or lower picks";

    private const string ReadOutSelector = "p:text-matches(\"^Keys may (set or lower|not set) picks\")";

    /// <summary>A neutral name for the seeded By: no person's name belongs in the code.</summary>
    private const string SetBy = "Seed Author";

    /// <summary>Runs against the dialog: how many checkboxes are labelled with the given text, and how many of those are ticked.</summary>
    private const string CheckboxesScript =
        "(dialog, text) => { const boxes = Array.from(dialog.querySelectorAll('label')).filter(l => l.textContent.trim() === text).map(l => l.querySelector('input[type=checkbox]')).filter(Boolean); return [boxes.length, boxes.filter(b => b.checked).length]; }";

    /// <summary>Runs against the checkbox's label: the <c>set by</c> line under its hint, or an empty string where there is none.</summary>
    private const string SetByScript =
        "(label) => { const next = label.nextElementSibling?.nextElementSibling; return next && next.textContent.trim().startsWith('set by') ? next.textContent : ''; }";

    /// <summary>Runs against an element inside the dialog's own scroll: brings it to the middle, so the screenshot shows what the assertions read.</summary>
    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ANonOwnersDialog_ReadsWhetherKeysMayPick_WithNoCheckbox()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogKeysPickNonOwner");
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

            await ReadOutAsync(harness, deadline, "KPA", $"Keys may not set picks, set by {SetBy} on ");
            await ReadOutAsync(harness, deadline, "KPB", "Keys may set or lower picks.");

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
    /// The owner's half: a project filed through the API makes the caller its
    /// owner, so the checkbox is there, ticked, with no <c>set by</c> line;
    /// unticked and saved through the dialog's own Save, a reopened dialog shows
    /// it unticked, and shows who set it.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheOwnersDialog_SavesTheSettingOff_AndShowsItUntickedOnReopening()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogKeysPickOwner");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "OWN"));

            await harness.OpenAsync(deadline, baseUrl, ProjectsPath);

            var dialog = await OpenDialogAsync(harness, deadline, "OWN");
            var (boxes, ticked, setBy) = await OwnerStateAsync(harness, deadline, dialog, "keys-pick-owner-default");
            Assert.Equal((1, 1, ""), (boxes, ticked, setBy));

            await harness.ClickAsync(deadline, $"{dialog} label:has(input[type=checkbox]):text-is(\"{BoxLabel}\") input[type=checkbox]");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            // The page re-reads its projects after the dialog closes; a reload
            // means the reopened dialog cannot be holding the old one.
            await deadline.BoundAsync("reloading the page", () => harness.Page!.ReloadAsync());

            dialog = await OpenDialogAsync(harness, deadline, "OWN");
            (boxes, ticked, setBy) = await OwnerStateAsync(harness, deadline, dialog, "keys-pick-owner-off");
            output.WriteLine($"--- after: \"{setBy}\"");
            Assert.Equal((1, 0), (boxes, ticked));
            Assert.Matches(@"^set by .+ on .+$", setBy);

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

    /// <summary>Opens Edit on <paramref name="key"/>'s row, checks the sentence a non-owner reads and that there is no checkbox, and closes it.</summary>
    private async Task ReadOutAsync(E2eHarness harness, Deadline deadline, string key, string expectStart)
    {
        var dialog = await OpenDialogAsync(harness, deadline, key);

        var readOut = await harness.EvaluateOnAsync<string>(
            deadline, $"reading {key}'s read-out", $"{dialog} {ReadOutSelector}", "(p) => p.textContent");
        await harness.EvaluateOnAsync<bool>(deadline, $"scrolling {key}'s read-out into view", $"{dialog} {ReadOutSelector}", ScrollIntoViewScript);
        var path = await harness.ScreenshotAsync(deadline, $"keys-pick-non-owner-{key}");
        output.WriteLine($"--- {key}: \"{readOut}\", screenshot {path}");

        Assert.StartsWith(expectStart, readOut, StringComparison.Ordinal);
        Assert.EndsWith(".", readOut);
        var boxes = await harness.EvaluateOnAsync<int[]>(
            deadline, $"counting {key}'s checkboxes", dialog, CheckboxesScript, BoxLabel);
        Assert.Equal(0, boxes[0]);

        await CloseDialogAsync(harness, deadline, dialog);
    }

    /// <summary>The owner's open dialog: how many checkboxes carry the label, how many are ticked, and the <c>set by</c> line under it. Takes the screenshot, and leaves the dialog open.</summary>
    private async Task<(int Checkboxes, int Ticked, string SetBy)> OwnerStateAsync(
        E2eHarness harness, Deadline deadline, string dialog, string label)
    {
        var box = $"{dialog} label:has(input[type=checkbox]):text-is(\"{BoxLabel}\")";
        var boxes = await harness.EvaluateOnAsync<int[]>(deadline, "counting the checkboxes", dialog, CheckboxesScript, BoxLabel);
        var setBy = await harness.EvaluateOnAsync<string>(deadline, "reading the set-by line", box, SetByScript);
        await harness.EvaluateOnAsync<bool>(deadline, "scrolling the checkbox into view", box, ScrollIntoViewScript);
        var path = await harness.ScreenshotAsync(deadline, label);
        output.WriteLine($"--- {label}: screenshot {path}");
        return (boxes[0], boxes[1], setBy);
    }

    /// <summary>Clicks Edit in the row holding <c>&lt;code&gt;KEY&lt;/code&gt;</c> and waits for the dialog titled <c>Edit KEY</c>; returns its selector.</summary>
    private static async Task<string> OpenDialogAsync(E2eHarness harness, Deadline deadline, string key)
    {
        await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
        var dialog = $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";
        await harness.WaitForVisibleAsync(deadline, dialog);
        return dialog;
    }

    private static async Task CloseDialogAsync(E2eHarness harness, Deadline deadline, string dialog)
    {
        await harness.ClickAsync(deadline, $"{dialog} button[aria-label=\"Close\"]");
        await harness.WaitForHiddenAsync(deadline, dialog);
    }

    /// <summary>
    /// Two projects with no <c>ProjectMembers</c> row, so the caller owns neither:
    /// <c>KPA</c> was turned off, with who and when, and <c>KPB</c> never wrote it.
    /// </summary>
    private static async Task SeedUnownedProjectsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Projects.AddRange(
            new EfHatchProject
            {
                Key = "KPA",
                Name = "Keys pick",
                CreatedAt = now,
                KeysPickModels = false,
                KeysPickModelsBy = SetBy,
                KeysPickModelsAt = now,
            },
            new EfHatchProject { Key = "KPB", Name = "Never written", CreatedAt = now });
        await db.SaveChangesAsync();
    }

    /// <summary>A project filed the way any caller files one with the wall off: the local person is who files it, which makes the local person its owner.</summary>
    private static async Task FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }
}
