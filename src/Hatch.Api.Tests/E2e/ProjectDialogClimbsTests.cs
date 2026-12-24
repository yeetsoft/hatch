using System.Net.Http.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4070's areas climbing at once, rendered: the project dialog's number box as an
/// owner sets it and sees the server refuse a number outside 1 to 100, and the one
/// sentence a caller who does not own the project reads. Headless Chromium at 1280x800,
/// and the owner again at the phone profile, against the real API serving the built
/// bundle. A project filed through the API is owned by its filer and has no ladder, so
/// the unowned ones are seeded straight into <see cref="HatchContext"/> with no member row.
/// </summary>
public class ProjectDialogClimbsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string BoxLabel = "Areas climbing at once";

    private const string NoLadder = "Climbs need a ladder.";

    /// <summary>Runs against an element inside the dialog's own scroll: brings it to the middle, so the screenshot shows what the assertions read.</summary>
    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsTheNumber_AndARefusalShowsTheServersSentence_WithWhatWasTypedKept() =>
        OwnerAsync("ProjectDialogClimbsOwner", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsTheNumber_AtThePhoneProfile() =>
        OwnerAsync("ProjectDialogClimbsOwnerPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private async Task OwnerAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "CLM"));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            var dialog = await OpenDialogAsync(harness, deadline, "CLM");
            var box = $"{dialog} label:has-text(\"{BoxLabel}\") input";

            var start = await harness.EvaluateOnAsync<string>(deadline, "reading the box as opened", box, "(el) => el.value");
            if (start != "3") violations.Add($"opened: expected the box to start at 3, found \"{start}\"");
            // A project filed just now has no ladder; the hint waits until the ladder has been read.
            await harness.WaitForVisibleAsync(deadline, $"{dialog} p:text-is(\"{NoLadder}\")");
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the box into view", $"{dialog} label:has-text(\"{BoxLabel}\")", ScrollIntoViewScript);
            output.WriteLine($"--- owner's dialog, {profileName}, light: {await harness.ScreenshotAsync(deadline, $"climbs-owner-{profileName}-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            output.WriteLine($"--- owner's dialog, {profileName}, dark: {await harness.ScreenshotAsync(deadline, $"climbs-owner-{profileName}-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));

            // A number outside 1 to 100 is refused in the server's words, and the box keeps what was typed.
            foreach (var typed in new[] { "0", "101" })
            {
                await deadline.BoundAsync($"typing {typed}", () => harness.Page!.Locator(box).FillAsync(typed));
                await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
                await harness.WaitForVisibleAsync(deadline, $"{dialog} p.text-danger:has-text(\"areas climbing at once is 1 to 100\")");
                var kept = await harness.EvaluateOnAsync<string>(deadline, "reading the box after a refusal", box, "(el) => el.value");
                if (kept != typed) violations.Add($"refused {typed}: expected the box to keep it, found \"{kept}\"");
            }

            output.WriteLine($"--- refusal, {profileName}: {await harness.ScreenshotAsync(deadline, $"climbs-refused-{profileName}")}");

            // A good number saves, and a reopened dialog holds it.
            await deadline.BoundAsync("typing 5", () => harness.Page!.Locator(box).FillAsync("5"));
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            dialog = await OpenDialogAsync(harness, deadline, "CLM");
            box = $"{dialog} label:has-text(\"{BoxLabel}\") input";
            var saved = await harness.EvaluateOnAsync<string>(deadline, "reading the box after saving", box, "(el) => el.value");
            if (saved != "5") violations.Add($"saved: expected the reopened box to hold 5, found \"{saved}\"");

            Assert.True(
                violations.Count == 0,
                $"The owner's areas climbing at once does not render as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    public async Task ANonOwner_ReadsTheNumberAsOneSentence_WithNoBox()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogClimbsNonOwner");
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

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            await ReadOutAsync(harness, deadline, "CLA", "Up to 3 areas climb at once.", violations);
            await ReadOutAsync(harness, deadline, "CLB", "Up to 1 area climbs at once.", violations);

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

    /// <summary>Opens Edit on <paramref name="key"/>'s row, checks the sentence is there and the box is not, saves the look, and closes the dialog.</summary>
    private async Task ReadOutAsync(E2eHarness harness, Deadline deadline, string key, string sentence, List<string> violations)
    {
        var dialog = await OpenDialogAsync(harness, deadline, key);
        var sentenceSelector = $"{dialog} p:text-is(\"{sentence}\")";

        await harness.WaitForVisibleAsync(deadline, sentenceSelector);
        await harness.EvaluateOnAsync<bool>(deadline, $"scrolling {key}'s sentence into view", sentenceSelector, ScrollIntoViewScript);
        var boxes = await harness.EvaluateOnAsync<int>(
            deadline, $"counting {key}'s boxes", dialog,
            "(dialog, text) => Array.from(dialog.querySelectorAll('label')).filter(l => l.textContent.includes(text)).length",
            BoxLabel);
        output.WriteLine($"--- {key}: \"{sentence}\", boxes {boxes}, screenshot {await harness.ScreenshotAsync(deadline, $"climbs-non-owner-{key}")}");
        if (boxes != 0) violations.Add($"{key}: a non-owner has {boxes} box(es) labelled \"{BoxLabel}\", expected none");

        await harness.ClickAsync(deadline, $"{dialog} button[aria-label=\"Close\"]");
        await harness.WaitForHiddenAsync(deadline, dialog);
    }

    /// <summary>Clicks Edit in the row holding <c>&lt;code&gt;KEY&lt;/code&gt;</c> and waits for the dialog titled <c>Edit KEY</c>; returns its selector.</summary>
    private static async Task<string> OpenDialogAsync(E2eHarness harness, Deadline deadline, string key)
    {
        await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
        var dialog = $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";
        await harness.WaitForVisibleAsync(deadline, dialog);
        return dialog;
    }

    /// <summary>Two projects with no <c>ProjectMembers</c> row, so the caller owns neither: one at the default, one set to 1.</summary>
    private static async Task SeedUnownedProjectsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Projects.AddRange(
            new EfHatchProject { Key = "CLA", Name = "Never set", CreatedAt = now },
            new EfHatchProject { Key = "CLB", Name = "Set to one", CreatedAt = now, AreasClimbingAtOnce = 1 });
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
