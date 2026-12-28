using System.Net.Http.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3821's member forge account and pre-approval switch, rendered: the
/// project dialog's Members section as an owner uses it, at the desktop and the
/// phone profile, in the light and the dark theme. A project filed through the
/// API makes the caller its owner, so the one member row is the owner's own.
/// </summary>
public class ProjectDialogMemberAccountTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Account = "forge-account-one";

    private const string Dialog = "[role=dialog]:has(h3:text-is(\"Edit MAC\"))";

    private const string Block = Dialog + " .hatch-member-account";

    private const string AccountInput = Block + " input[type=text]";

    private const string SwitchInput = Block + " label:has(input[type=checkbox]) input[type=checkbox]";

    private const string FilesBox = Dialog + " label:has(input[type=checkbox]):text-is(\"Files contributions\") input[type=checkbox]";

    private const string FilingOffLine = "This does nothing until the project files outside pull requests.";

    /// <summary>Runs against the member block: the account, the switch, whether it is disabled, the set-by line and whether the filing-off line is shown, and every control's height.</summary>
    private const string ReadScript = """
        (block) => {
          const text = block.querySelector('input[type=text]');
          const box = block.querySelector('input[type=checkbox]');
          const hints = [...block.querySelectorAll('p.hatch-section-hint')].map((p) => p.textContent.trim());
          const heights = [text, box.closest('label')].map((e) => e.getBoundingClientRect().height);
          return {
            account: text.value,
            ticked: box.checked,
            disabled: box.disabled,
            setBy: hints.find((h) => h.startsWith('set by')) ?? null,
            filingOff: hints.includes('This does nothing until the project files outside pull requests.'),
            heights,
          };
        }
        """;

    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    private sealed record Read(string Account, bool Ticked, bool Disabled, string? SetBy, bool FilingOff, double[] Heights);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheOwnersDialog_SavesAMembersAccountAndSwitch_AtTheDesktop() => RunAsync("ProjectMemberAccountDesktop", null, phone: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheOwnersDialog_SavesAMembersAccountAndSwitch_AtThePhone() =>
        RunAsync("ProjectMemberAccountPhone", DeviceProfile.IPhone14ProChromium, phone: true);

    private async Task RunAsync(string name, DeviceProfile? profile, bool phone)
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
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "MAC"));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();

            // 1. No account yet: the field is there and empty, the switch is off and cannot be pressed.
            await OpenDialogAsync(harness, deadline);
            var empty = await ReadAsync(harness, deadline, "no-account", phone, violations);
            if (empty.Account != "") violations.Add($"no account: expected an empty field, it reads \"{empty.Account}\"");
            if (empty.Ticked || !empty.Disabled) violations.Add($"no account: expected the switch off and disabled, ticked {empty.Ticked} disabled {empty.Disabled}");
            if (empty.SetBy is not null) violations.Add($"no account: nothing was ever set, but a line reads \"{empty.SetBy}\"");

            // 2. The filing-off line follows the draft's Files contributions box, not the saved project.
            var filing = await harness.EvaluateOnAsync<bool>(deadline, "reading Files contributions", FilesBox, "(b) => b.checked");
            if (empty.FilingOff == filing) violations.Add($"the filing-off line is {(empty.FilingOff ? "shown" : "absent")} with Files contributions {(filing ? "ticked" : "unticked")}");
            await harness.ClickAsync(deadline, FilesBox);
            var flipped = await ReadAsync(harness, deadline, "files-flipped", phone, violations);
            if (flipped.FilingOff != filing) violations.Add($"after flipping Files contributions the filing-off line is {(flipped.FilingOff ? "shown" : "absent")}, expected {(filing ? "shown" : "absent")}");
            await harness.ClickAsync(deadline, FilesBox);

            // 3. An account enables the switch; clearing the account switches it off again.
            await harness.FillAsync(deadline, AccountInput, Account);
            var typed = await ReadAsync(harness, deadline, "account-typed", phone, violations);
            if (typed.Disabled) violations.Add("an account is typed but the switch is still disabled");
            await harness.ClickAsync(deadline, SwitchInput);
            var ticked = await ReadAsync(harness, deadline, "switch-ticked", phone, violations);
            if (!ticked.Ticked) violations.Add("the switch was pressed but is not ticked");
            await harness.FillAsync(deadline, AccountInput, "  ");
            var cleared = await ReadAsync(harness, deadline, "account-cleared", phone, violations);
            if (cleared.Ticked || !cleared.Disabled) violations.Add($"a blank account should switch it off and disable it, ticked {cleared.Ticked} disabled {cleared.Disabled}");

            // 4. Save an account and the switch; a reopened dialog reads them back, with who and when.
            await harness.FillAsync(deadline, AccountInput, Account);
            await harness.ClickAsync(deadline, SwitchInput);
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);

            await OpenDialogAsync(harness, deadline);
            var saved = await ReadAsync(harness, deadline, "saved", phone, violations);
            output.WriteLine($"--- saved: account \"{saved.Account}\", ticked {saved.Ticked}, set-by \"{saved.SetBy}\"");
            if (saved.Account != Account) violations.Add($"saved: expected the account \"{Account}\", it reads \"{saved.Account}\"");
            if (!saved.Ticked) violations.Add("saved: expected the switch on after Save");
            if (saved.SetBy is null || !System.Text.RegularExpressions.Regex.IsMatch(saved.SetBy, @"^set by .+ on .+$"))
                violations.Add($"saved: expected a \"set by ... on ...\" line, it reads \"{saved.SetBy}\"");

            Assert.True(
                violations.Count == 0,
                $"The owner's member rows do not read out as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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
    /// Reads the member block in both themes, screenshotting each, and holds
    /// every control to 44px tall on the phone. Returns the light read.
    /// </summary>
    private async Task<Read> ReadAsync(E2eHarness harness, Deadline deadline, string label, bool phone, List<string> violations)
    {
        Read? first = null;
        foreach (var theme in new[] { "light", "dark" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the member block into view", Block, ScrollIntoViewScript);
            var el = await harness.EvaluateOnAsync<System.Text.Json.JsonElement>(deadline, $"reading the member block in {theme}", Block, ReadScript);
            var read = new Read(
                el.GetProperty("account").GetString()!,
                el.GetProperty("ticked").GetBoolean(),
                el.GetProperty("disabled").GetBoolean(),
                el.GetProperty("setBy").GetString(),
                el.GetProperty("filingOff").GetBoolean(),
                el.GetProperty("heights").EnumerateArray().Select(h => h.GetDouble()).ToArray());
            var path = await harness.ScreenshotAsync(deadline, $"member-account-{label}-{theme}");
            output.WriteLine($"--- {label} {theme}: {read.Account}/{read.Ticked}/{read.Disabled}/{read.SetBy}/{read.FilingOff} heights [{string.Join(", ", read.Heights)}] screenshot {path}");
            if (phone && read.Heights.Any(h => h < 44 - 0.5))
                violations.Add($"{label} {theme}: a control is under 44px tall: [{string.Join(", ", read.Heights)}]");
            first ??= read;
        }

        await harness.EvaluateAsync<bool>(deadline, "back to light", "() => { document.documentElement.setAttribute('data-theme', 'light'); return true; }");
        return first!;
    }

    private static async Task OpenDialogAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.ClickAsync(deadline, "tr:has(code:text-is(\"MAC\")) button:text-is(\"Edit\")");
        await harness.WaitForVisibleAsync(deadline, Dialog);
    }

    private static async Task FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }
}
