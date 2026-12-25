using System.Net.Http.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3942's agent allowance, rendered: the project dialog's number box as an owner sets it
/// and sees the server refuse a number outside 0 to 100, the one sentence a caller who does
/// not own the project reads, and an allowance whose setter no longer owns the project.
/// Headless Chromium at 1280x800, and the owner again at the phone profile, against the real
/// API serving the built bundle. A project filed through the API is owned by its filer; an
/// unowned one is seeded straight into <see cref="HatchContext"/> with no member row, and a
/// setter who has left is an id no <c>ProjectMembers</c> row carries.
/// </summary>
public class ProjectDialogAgentAllowanceTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string BoxLabel = "Pitches an agent may start a day";

    private const string Hint = "0 means agents only advise. It acts only in a project with a ladder. A start is on the owner's authority.";

    private const string HoldsNothing = "The allowance holds nothing until an owner sets it again.";

    /// <summary>Runs against an element inside the dialog's own scroll: brings it to the middle, so the screenshot shows what the assertions read.</summary>
    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsTheNumber_AndARefusalShowsTheServersSentence_WithWhatWasTypedKept() =>
        OwnerAsync("ProjectDialogAllowanceOwner", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsTheNumber_AtThePhoneProfile() =>
        OwnerAsync("ProjectDialogAllowanceOwnerPhone", "phone", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsAnOrphanedAllowanceAgain() =>
        OrphanedAsync("ProjectDialogAllowanceOrphaned", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnOwner_SetsAnOrphanedAllowanceAgain_AtThePhoneProfile() =>
        OrphanedAsync("ProjectDialogAllowanceOrphanedPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private async Task OwnerAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var baseUrl = await StartAsync(harness, deadline, profile);
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "ALW"));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            var dialog = await OpenDialogAsync(harness, deadline, "ALW");
            var box = $"{dialog} label:has-text(\"{BoxLabel}\") input";

            var start = await ValueAsync(harness, deadline, box);
            if (start != "0") violations.Add($"opened: expected the box to start at 0, found \"{start}\"");
            await harness.WaitForVisibleAsync(deadline, $"{dialog} p:text-is(\"{Hint}\")");
            await LookAsync(harness, deadline, dialog, $"allowance-owner-{profileName}");

            // A number outside 0 to 100 is refused in the server's words, and the box keeps what was typed.
            foreach (var typed in new[] { "-1", "101" })
            {
                await deadline.BoundAsync($"typing {typed}", () => harness.Page!.Locator(box).FillAsync(typed));
                await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
                await harness.WaitForVisibleAsync(deadline, $"{dialog} p.text-danger:has-text(\"an agent allowance is 0 to 100 pitches a day\")");
                var kept = await ValueAsync(harness, deadline, box);
                if (kept != typed) violations.Add($"refused {typed}: expected the box to keep it, found \"{kept}\"");
            }

            // Said beside the box: the dialog's own error line is at the top, out of sight from here.
            var besideIt = $"{dialog} label:has-text(\"{BoxLabel}\") + p.text-danger";
            await harness.WaitForVisibleAsync(deadline, besideIt);
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the refusal into view", besideIt, ScrollIntoViewScript);

            output.WriteLine($"--- refusal, {profileName}: {await harness.ScreenshotAsync(deadline, $"allowance-refused-{profileName}")}");

            // A good number saves, and a reopened dialog holds it.
            await deadline.BoundAsync("typing 5", () => harness.Page!.Locator(box).FillAsync("5"));
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            dialog = await OpenDialogAsync(harness, deadline, "ALW");
            var saved = await ValueAsync(harness, deadline, $"{dialog} label:has-text(\"{BoxLabel}\") input");
            if (saved != "5") violations.Add($"saved: expected the reopened box to hold 5, found \"{saved}\"");

            Assert.True(
                violations.Count == 0,
                $"The owner's agent allowance does not render as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private async Task OrphanedAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var baseUrl = await StartAsync(harness, deadline, profile);
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "ALO"));
            await deadline.BoundAsync("setting an allowance by somebody who has left", () => OrphanAsync(harness.Services, "ALO", 8));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            var dialog = await OpenDialogAsync(harness, deadline, "ALO");
            var box = $"{dialog} label:has-text(\"{BoxLabel}\") input";

            await harness.WaitForVisibleAsync(deadline, $"{dialog} p:text-is(\"{HoldsNothing}\")");
            var start = await ValueAsync(harness, deadline, box);
            if (start != "") violations.Add($"orphaned: expected a blank box, found \"{start}\"");
            var placeholder = await harness.EvaluateOnAsync<string>(deadline, "reading the placeholder", box, "(el) => el.placeholder");
            if (placeholder != "8") violations.Add($"orphaned: expected the old number greyed, found \"{placeholder}\"");
            await LookAsync(harness, deadline, dialog, $"allowance-orphaned-{profileName}");

            // The same number, typed again, is how an owner takes it up.
            await deadline.BoundAsync("typing 8", () => harness.Page!.Locator(box).FillAsync("8"));
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            dialog = await OpenDialogAsync(harness, deadline, "ALO");
            await harness.WaitForVisibleAsync(deadline, $"{dialog} p:text-is(\"{Hint}\")");
            var saved = await ValueAsync(harness, deadline, $"{dialog} label:has-text(\"{BoxLabel}\") input");
            if (saved != "8") violations.Add($"set again: expected the reopened box to hold 8, found \"{saved}\"");
            var left = await harness.EvaluateOnAsync<int>(
                deadline, "looking for the holds-nothing sentence", dialog,
                "(dialog, text) => Array.from(dialog.querySelectorAll('p')).filter(p => p.textContent === text).length",
                HoldsNothing);
            if (left != 0) violations.Add("set again: the dialog still says the allowance holds nothing");

            Assert.True(
                violations.Count == 0,
                $"An orphaned allowance does not render as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    public async Task ANonOwner_ReadsOneSentence_WithNoBox()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogAllowanceNonOwner");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var baseUrl = await StartAsync(harness, deadline, null);
            await deadline.BoundAsync("seeding three projects nobody owns", () => SeedUnownedProjectsAsync(harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            await ReadOutAsync(harness, deadline, "ALA", "Agents may start up to 0 pitches a day.", violations);
            await ReadOutAsync(harness, deadline, "ALB", "Agents may start up to 1 pitch a day.", violations);
            await ReadOutAsync(harness, deadline, "ALC", HoldsNothing, violations);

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

    private static async Task<string> StartAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        await harness.LaunchBrowserAsync(deadline, profile);

        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        return await harness.StartHostAsync(deadline);
    }

    private static Task<string> ValueAsync(E2eHarness harness, Deadline deadline, string box) =>
        harness.EvaluateOnAsync<string>(deadline, "reading the box", box, "(el) => el.value");

    /// <summary>Brings the box to the middle of the dialog and saves it in light and in dark.</summary>
    private async Task LookAsync(E2eHarness harness, Deadline deadline, string dialog, string name)
    {
        await harness.EvaluateOnAsync<bool>(deadline, "scrolling the box into view", $"{dialog} label:has-text(\"{BoxLabel}\")", ScrollIntoViewScript);
        output.WriteLine($"--- {name}, light: {await harness.ScreenshotAsync(deadline, $"{name}-light")}");
        await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
        await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
        output.WriteLine($"--- {name}, dark: {await harness.ScreenshotAsync(deadline, $"{name}-dark")}");
        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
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
        output.WriteLine($"--- {key}: \"{sentence}\", boxes {boxes}, screenshot {await harness.ScreenshotAsync(deadline, $"allowance-non-owner-{key}")}");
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

    /// <summary>Gives <paramref name="key"/> an allowance set by a person who holds no <c>ProjectMembers</c> row.</summary>
    private static async Task OrphanAsync(IServiceProvider services, string key, int perDay)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        var project = await db.Projects.SingleAsync(p => p.Key == key);
        project.AgentAllowancePerDay = perDay;
        project.AgentAllowanceSetBy = Guid.NewGuid();
        await db.SaveChangesAsync();
    }

    /// <summary>Three projects with no <c>ProjectMembers</c> row, so the caller owns none: never set, one a day, and one whose setter has left.</summary>
    private static async Task SeedUnownedProjectsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Projects.AddRange(
            new EfHatchProject { Key = "ALA", Name = "Never set", CreatedAt = now },
            new EfHatchProject { Key = "ALB", Name = "One a day", CreatedAt = now, AgentAllowancePerDay = 1 },
            new EfHatchProject { Key = "ALC", Name = "Setter left", CreatedAt = now, AgentAllowancePerDay = 8, AgentAllowanceSetBy = Guid.NewGuid() });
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
