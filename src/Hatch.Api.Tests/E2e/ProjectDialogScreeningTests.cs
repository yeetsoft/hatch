using System.Net.Http.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3735's switch for runners' reads, rendered: the owner's project dialog in
/// headless Chromium against the real API serving the built bundle, at the
/// desktop and the phone profile. The box is ticked by default, with its hint
/// under it. The line about screenings waiting in review is read from the draft,
/// so it comes and goes as the no-code checkbox changes, before anything is
/// saved, and stays with the box unticked, since the project's own pitches are
/// screened either way. Unticking and pressing Save leaves the box unticked on
/// reopening.
/// </summary>
public class ProjectDialogScreeningTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ProjectsPath = "/projects";

    private const string BoxLabel = "Runners read pitches from outside";

    private const string CloseLabel = "A no-code declaration closes the ticket";

    private const string Hint = "A runner gives each pitch a yes or a no with a reason. A person still decides.";

    private const string Wording = "Each screening will wait in review for a person to close it.";

    /// <summary>Runs against the dialog: how many hint paragraphs carry the wording, and the text of the first.</summary>
    private const string LineScript =
        "(dialog, wording) => { const lines = Array.from(dialog.querySelectorAll('p.hatch-section-hint')).filter(p => p.textContent.includes(wording)); return [lines.length, lines.length ? lines[0].textContent.trim() : '']; }";

    /// <summary>Runs against the dialog: how many boxes carry the label, how many of them are ticked, and how many hint paragraphs carry the hint.</summary>
    private const string BoxScript =
        "(dialog, args) => { const boxes = Array.from(dialog.querySelectorAll('label')).filter(l => l.textContent.trim() === args[0] && l.querySelector('input[type=checkbox]')).map(l => l.querySelector('input[type=checkbox]')); const hints = Array.from(dialog.querySelectorAll('p.hatch-section-hint')).filter(p => p.textContent.trim() === args[1]); return [boxes.length, boxes.filter(b => b.checked).length, hints.length]; }";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheOwnersDialog_SwitchesRunnersReads_AtTheDesktopProfile() => RunAsync("ProjectDialogScreeningDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheOwnersDialog_SwitchesRunnersReads_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ProjectDialogScreeningPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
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
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "SCR"));

            await harness.OpenAsync(deadline, baseUrl, ProjectsPath);

            var violations = new List<string>();

            var dialog = await OpenDialogAsync(harness, deadline);
            var boxSelector = $"{dialog} label:has(input[type=checkbox]):text-is(\"{BoxLabel}\") input[type=checkbox]";
            var closeBox = $"{dialog} label:has(input[type=checkbox]):text-is(\"{CloseLabel}\") input[type=checkbox]";

            await ExpectBoxAsync(harness, deadline, dialog, profileName, "opened", ticked: true, violations);
            await ExpectLineAsync(harness, deadline, dialog, profileName, "ticked, no-code off", shown: true, violations);

            await harness.ClickAsync(deadline, closeBox);
            await ExpectLineAsync(harness, deadline, dialog, profileName, "ticked, no-code ticked", shown: false, violations);

            await harness.ClickAsync(deadline, closeBox);
            await ExpectLineAsync(harness, deadline, dialog, profileName, "ticked, no-code unticked again", shown: true, violations);

            await harness.ClickAsync(deadline, boxSelector);
            await ExpectLineAsync(harness, deadline, dialog, profileName, "unticked, no-code off", shown: true, violations);

            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            dialog = await OpenDialogAsync(harness, deadline);
            await ExpectBoxAsync(harness, deadline, dialog, profileName, "reopened after Save", ticked: false, violations);

            Assert.True(
                violations.Count == 0,
                $"The screening switch does not read out as asked at {profileName} ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>Opens Edit on the project's row and waits for its dialog.</summary>
    private static async Task<string> OpenDialogAsync(E2eHarness harness, Deadline deadline)
    {
        var dialog = "[role=dialog]:has(h3:text-is(\"Edit SCR\"))";
        await harness.ClickAsync(deadline, "tr:has(code:text-is(\"SCR\")) button:text-is(\"Edit\")");
        await harness.WaitForVisibleAsync(deadline, dialog);
        return dialog;
    }

    /// <summary>Reads the box and its hint in the open dialog, takes the screenshot, and records a violation if they are not as asked.</summary>
    private async Task ExpectBoxAsync(
        E2eHarness harness, Deadline deadline, string dialog, string profileName, string state, bool ticked, List<string> violations)
    {
        var read = await harness.EvaluateOnAsync<object[]>(deadline, $"reading the box, {state}", dialog, BoxScript, new[] { BoxLabel, Hint });
        var boxes = Convert.ToInt32(read[0]);
        var tickedCount = Convert.ToInt32(read[1]);
        var hints = Convert.ToInt32(read[2]);
        await ScrollToBoxAsync(harness, deadline, dialog);
        var path = await harness.ScreenshotAsync(deadline, $"screening-{profileName}-{state.Replace(' ', '-')}");
        output.WriteLine($"--- {profileName}, {state}: boxes {boxes}, ticked {tickedCount}, hints {hints}, screenshot {path}");

        if (boxes != 1) violations.Add($"{profileName}, {state}: expected the box once, found {boxes}");
        if (boxes == 1 && (tickedCount == 1) != ticked)
            violations.Add($"{profileName}, {state}: expected the box {(ticked ? "ticked" : "unticked")}, found {tickedCount} ticked");
        if (hints != 1) violations.Add($"{profileName}, {state}: expected the hint \"{Hint}\" once, found {hints}");
    }

    /// <summary>Reads the waiting line in the open dialog, takes the screenshot, and records a violation if it is not as asked.</summary>
    private async Task ExpectLineAsync(
        E2eHarness harness, Deadline deadline, string dialog, string profileName, string state, bool shown, List<string> violations)
    {
        var line = await harness.EvaluateOnAsync<object[]>(deadline, $"reading the line, {state}", dialog, LineScript, Wording);
        var count = Convert.ToInt32(line[0]);
        var text = line[1]?.ToString() ?? "";
        await ScrollToBoxAsync(harness, deadline, dialog);
        var path = await harness.ScreenshotAsync(deadline, $"screening-{profileName}-{state.Replace(", ", "-").Replace(' ', '-')}");
        output.WriteLine($"--- {profileName}, {state}: {count} line(s) \"{text}\", screenshot {path}");

        if (shown && count != 1)
            violations.Add($"{profileName}, {state}: expected the line once, found {count}");
        if (shown && count == 1 && !text.Contains(CloseLabel, StringComparison.Ordinal))
            violations.Add($"{profileName}, {state}: the line does not name the setting \"{CloseLabel}\": \"{text}\"");
        if (!shown && count != 0)
            violations.Add($"{profileName}, {state}: expected no line, found {count}");
    }

    private static Task<bool> ScrollToBoxAsync(E2eHarness harness, Deadline deadline, string dialog) =>
        harness.EvaluateOnAsync<bool>(
            deadline, "scrolling the box into view", $"{dialog} label:has-text(\"{BoxLabel}\")",
            "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");

    /// <summary>A project filed the way any caller files one with the wall off: the local person is who files it, which makes the local person its owner.</summary>
    private static async Task FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }
}
