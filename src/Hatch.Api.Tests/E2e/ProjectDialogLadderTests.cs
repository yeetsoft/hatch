using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3937's ladder part of the project dialog, rendered at the desk profile (headless Chromium) and at
/// <c>iPhone 14 Pro</c>, against the real API serving the built bundle: an owner on a project with no ladder pastes
/// the readiness page's example and saves, an owner saves a ladder with two faults and nothing is written, an owner
/// approves one of two proposals and rejects the other, and a person who owns nothing reads it with no button. A
/// project filed through the API is owned by its filer, so the unowned one is seeded straight into
/// <see cref="HatchContext"/> with no member row, as <see cref="ProjectDialogLevelTests"/> does. At the phone the
/// box takes the dialog's width and every button and disclosure in the part is 44px tall.
/// </summary>
public class ProjectDialogLadderTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ProjectsPath = "/projects";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The example on the readiness page's ladder section.</summary>
    private const string Example =
        """
        stages:
          concept: Ideas
        levels:
          3:
            name: Shipped
            meaning: A minimal working page, live at its own address.
            files: epic
            preApproved: true
            brief: |
              What a page needs before it ships.
            capabilities:
              - name: Loads at its address
                statement: The page loads at its own address and draws without errors.
                howToTell: The address answers 200 and the browser console is clean.
          4:
            name: Featured
            files: epic
            design: true
            preApproved: true
          5:
            files: ambition
        """;

    /// <summary>Two faults, both found by the checker: a level's name past 40 characters, twice.</summary>
    private static readonly string TwoFaults =
        $"levels:\n  1:\n    name: {new string('a', 41)}\n  2:\n    name: {new string('b', 41)}\n";

    /// <summary>
    /// Runs against the dialog and reads the Ladder part, from its heading to the Members heading: the box, what
    /// stands under it, each proposal, and how tall the buttons and disclosures are.
    /// </summary>
    private const string LadderScript =
        """
        (dialog) => {
          const headings = Array.from(dialog.querySelectorAll('h2'));
          const start = headings.find(h => h.textContent.trim() === 'Ladder');
          const end = headings.find(h => h.textContent.trim() === 'Members');
          if (!start) return { present: false };
          const part = [];
          for (let n = start.nextElementSibling; n && n !== end; n = n.nextElementSibling) part.push(n);
          const box = dialog.querySelector('textarea.hatch-ladder-box');
          const controls = part.flatMap(e => [e, ...e.querySelectorAll('button, summary, a')]).filter(e => e.matches('button, summary, a'));
          const boxRect = box ? box.getBoundingClientRect() : null;
          const formRect = (box ? box.parentElement : dialog).getBoundingClientRect();
          return {
            present: true,
            boxValue: box ? box.value : null,
            readOnly: box ? box.readOnly : false,
            monospace: box ? /mono|courier|menlo|consolas/i.test(getComputedStyle(box).fontFamily) : false,
            boxWidth: boxRect ? boxRect.width : 0,
            boxHeight: boxRect ? boxRect.height : 0,
            formWidth: formRect.width,
            text: part.map(e => e.innerText).join('\n'),
            buttons: controls.filter(e => e.matches('button')).map(e => e.textContent.trim()),
            shortest: controls.length ? Math.min(...controls.map(e => e.getBoundingClientRect().height)) : 999,
            faults: Array.from(dialog.querySelectorAll('ul.hatch-ladder-faults > li')).map(li => li.textContent.trim()),
            proposalsJson: JSON.stringify(Array.from(dialog.querySelectorAll('li.hatch-ladder-proposal')).map(li => ({
              text: li.innerText,
              open: li.querySelector('details').open,
              buttons: Array.from(li.querySelectorAll('button')).map(b => b.textContent.trim())
            })))
          };
        }
        """;

    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    private sealed class LadderRead
    {
        public bool Present { get; set; }

        public string? BoxValue { get; set; }

        public bool ReadOnly { get; set; }

        public bool Monospace { get; set; }

        public double BoxWidth { get; set; }

        public double BoxHeight { get; set; }

        public double FormWidth { get; set; }

        public string Text { get; set; } = "";

        public string[] Buttons { get; set; } = [];

        public double Shortest { get; set; }

        public string[] Faults { get; set; } = [];

        /// <summary>Each proposal as JSON: Playwright cannot build a nested object array, so <see cref="Proposals"/> reads it.</summary>
        public string ProposalsJson { get; set; } = "[]";

        public ProposalRead[] Proposals => JsonSerializer.Deserialize<ProposalRead[]>(ProposalsJson, Web)!;
    }

    private sealed class ProposalRead
    {
        public string Text { get; set; } = "";

        public bool Open { get; set; }

        public string[] Buttons { get; set; } = [];
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLadder_IsWrittenAndDecided_AtTheDeskProfile() => RunAsync("ProjectDialogLadderDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLadder_IsWrittenAndDecided_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ProjectDialogLadderPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var phone = profile is not null;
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
            var ids = await deadline.BoundAsync("filing the projects", () => FileProjectsAsync(baseUrl));
            await deadline.BoundAsync("seeding a project nobody owns", () => SeedUnownedProjectAsync(harness.Services));

            await harness.OpenAsync(deadline, baseUrl, ProjectsPath);

            var violations = new List<string>();

            // 1. An owner, no ladder: pastes the example, saves, sees the version and who wrote it.
            var dialog = await OpenDialogAsync(harness, deadline, "LAA");
            var empty = await ReadAsync(harness, deadline, dialog, profileName, "paste-before");
            Expect(empty.Present && empty.BoxValue == "", "no ladder: the box is not empty", violations);
            Expect(empty.Text.Contains("This project has no ladder. It reads the house scale."), $"no ladder: the stamp is missing: {empty.Text}", violations);
            Expect(empty.Text.Contains("Nothing is waiting."), "no ladder: the list does not say nothing is waiting", violations);
            Expect(empty.Monospace, "no ladder: the box is not monospace", violations);
            if (phone) AssertPhone(empty, "no ladder", violations);

            await harness.FillAsync(deadline, $"{dialog} textarea.hatch-ladder-box", Example);
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            var saved = await GetLadderAsync(baseUrl, ids["LAA"]);
            Expect(saved.Version == 1 && saved.UpdatedBy is { Length: > 0 }, $"pasted: GET says version {saved.Version} by \"{saved.UpdatedBy}\"", violations);

            dialog = await OpenDialogAsync(harness, deadline, "LAA");
            var pasted = await ReadAsync(harness, deadline, dialog, profileName, "paste-after");
            Expect(pasted.BoxValue?.Contains("name: Shipped") == true, "pasted: the box does not hold the ladder after reopening", violations);
            Expect(pasted.Text.Contains($"Version 1, last changed by {saved.UpdatedBy} on "), $"pasted: the stamp does not name the version and the writer: {pasted.Text}", violations);
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            // 2. An owner, two faults: both under the box, the box keeps the text, nothing is written.
            dialog = await OpenDialogAsync(harness, deadline, "LAB");
            await harness.FillAsync(deadline, $"{dialog} textarea.hatch-ladder-box", TwoFaults);
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForVisibleAsync(deadline, $"{dialog} ul.hatch-ladder-faults");
            var faulty = await ReadAsync(harness, deadline, dialog, profileName, "two-faults", "ul.hatch-ladder-faults");
            Expect(faulty.Faults.Length == 2, $"two faults: found {faulty.Faults.Length} line(s): {string.Join(" | ", faulty.Faults)}", violations);
            Expect(faulty.BoxValue == TwoFaults, "two faults: the box did not keep what was typed", violations);
            Expect(await PresentAsync(harness, deadline, dialog), "two faults: the dialog closed", violations);
            Expect((await GetLadderAsync(baseUrl, ids["LAB"])).Version == 0, "two faults: a ladder was written", violations);
            if (phone) AssertPhone(faulty, "two faults", violations);
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            // 3. An owner, two proposals: approves the first, then the second is out of date with Reject alone, and is rejected.
            dialog = await OpenDialogAsync(harness, deadline, "LAC");
            var two = await ReadAsync(harness, deadline, dialog, profileName, "proposals-two", "li.hatch-ladder-proposal");
            Expect(two.Proposals.Length == 2, $"proposals: expected two, found {two.Proposals.Length}", violations);
            if (two.Proposals.Length == 2)
            {
                Expect(two.Proposals.All(p => !p.Open), "proposals: a disclosure starts open", violations);
                Expect(two.Proposals.All(p => p.Buttons.SequenceEqual(["Approve", "Reject"])), "proposals: each should have Approve and Reject", violations);
                Expect(two.Proposals[0].Text.Contains("First reason") && two.Proposals[1].Text.Contains("Second reason"), "proposals: not oldest first", violations);
            }

            if (phone) AssertPhone(two, "proposals", violations);

            await harness.ClickAsync(deadline, $"{dialog} li.hatch-ladder-proposal:has-text(\"First reason\") button:text-is(\"Approve\")");
            await harness.WaitForVisibleAsync(deadline, $"{dialog} li.hatch-ladder-proposal:has-text(\"The ladder has changed since this was proposed.\")");
            var approved = await ReadAsync(harness, deadline, dialog, profileName, "proposals-approved", "li.hatch-ladder-proposal");
            Expect(approved.BoxValue?.Contains("First name") == true, $"approved: the box did not take the new ladder: {approved.BoxValue}", violations);
            Expect(approved.Proposals.Length == 1 && approved.Proposals[0].Buttons.SequenceEqual(["Reject"]), "approved: the other should be out of date with Reject alone", violations);
            Expect((await GetLadderAsync(baseUrl, ids["LAC"])).Version == 1, "approved: the ladder was not written", violations);

            await harness.ClickAsync(deadline, $"{dialog} li.hatch-ladder-proposal button:text-is(\"Reject\")");
            await harness.WaitForVisibleAsync(deadline, $"{dialog} p:text-is(\"Nothing is waiting.\")");
            var rejected = await ReadAsync(harness, deadline, dialog, profileName, "proposals-rejected", "p:text-is(\"Nothing is waiting.\")");
            Expect(rejected.Proposals.Length == 0 && rejected.BoxValue?.Contains("First name") == true, "rejected: the list or the box is wrong", violations);
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Cancel\")");
            await harness.WaitForHiddenAsync(deadline, dialog);

            // 4. A person who is not an owner: read-only, no buttons.
            dialog = await OpenDialogAsync(harness, deadline, "UNO");
            var reader = await ReadAsync(harness, deadline, dialog, profileName, "non-owner", "p:text-is(\"Only an owner may change the ladder.\")");
            Expect(reader.ReadOnly, "non-owner: the box is writable", violations);
            Expect(reader.BoxValue?.Contains("name: Seen") == true, "non-owner: the box does not hold the ladder", violations);
            Expect(reader.Buttons.Length == 0, $"non-owner: found buttons [{string.Join(", ", reader.Buttons)}]", violations);
            Expect(reader.Text.Contains("Only an owner may change the ladder."), "non-owner: the line is missing", violations);
            Expect(reader.Proposals.Length == 1 && reader.Proposals[0].Buttons.Length == 0, "non-owner: the proposal is missing or has buttons", violations);

            Assert.True(
                violations.Count == 0,
                $"The ladder part does not read out as asked at {profileName} ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private static void Expect(bool ok, string violation, List<string> violations)
    {
        if (!ok) violations.Add(violation);
    }

    /// <summary>At the phone the box is the dialog's width and nothing in the part is under 44px.</summary>
    private static void AssertPhone(LadderRead read, string state, List<string> violations)
    {
        Expect(read.BoxWidth >= read.FormWidth - 1, $"{state}: the box is {read.BoxWidth}px in a {read.FormWidth}px dialog", violations);
        Expect(read.Shortest >= 44, $"{state}: a control is {read.Shortest}px tall", violations);
    }

    private static Task<bool> PresentAsync(E2eHarness harness, Deadline deadline, string dialog) => harness.IsVisibleAsync(deadline, dialog);

    /// <summary>Reads the part, then scrolls <paramref name="anchor"/> (the heading where none) to the middle so the screenshot shows what the assertions read.</summary>
    private async Task<LadderRead> ReadAsync(E2eHarness harness, Deadline deadline, string dialog, string profileName, string label, string? anchor = null)
    {
        await harness.EvaluateOnAsync<bool>(deadline, "scrolling the ladder into view", $"{dialog} {anchor ?? "h2:text-is(\"Ladder\")"}", ScrollIntoViewScript);
        var read = await harness.EvaluateOnAsync<LadderRead>(deadline, "reading the ladder part", dialog, LadderScript);
        var path = await harness.ScreenshotAsync(deadline, $"ladder-{profileName}-{label}");
        output.WriteLine($"--- {profileName} {label}: box {read.BoxWidth}x{read.BoxHeight} of {read.FormWidth}, buttons [{string.Join(", ", read.Buttons)}], shortest {read.Shortest}, faults {read.Faults.Length}, proposals {read.Proposals.Length}, screenshot {path}");
        return read;
    }

    private static async Task<string> OpenDialogAsync(E2eHarness harness, Deadline deadline, string key)
    {
        await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
        var dialog = $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";
        await harness.WaitForVisibleAsync(deadline, dialog);
        await harness.WaitForVisibleAsync(deadline, $"{dialog} textarea.hatch-ladder-box");
        return dialog;
    }

    private static async Task<ProjectLadderDto> GetLadderAsync(string baseUrl, int projectId)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        return (await http.GetFromJsonAsync<ProjectLadderDto>($"/api/projects/{projectId}/ladder", Web))!;
    }

    /// <summary>Three owned projects (the local person files them), and two proposals on the third, both based on no ladder.</summary>
    private static async Task<Dictionary<string, int>> FileProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var ids = new Dictionary<string, int>();
        foreach (var key in new[] { "LAA", "LAB", "LAC" })
        {
            using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"), Web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
            ids[key] = JsonDocument.Parse(text).RootElement.GetProperty("id").GetInt32();
        }

        foreach (var (reason, name) in new[] { ("First reason", "First name"), ("Second reason", "Second name") })
        {
            using var response = await http.PostAsJsonAsync(
                $"/api/projects/{ids["LAC"]}/ladder/proposals",
                new LadderProposalRequest(reason, null, 0, null, null, $"levels:\n  1:\n    name: {name}\n"),
                Web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST ladder proposal answered {(int)response.StatusCode}: {text}");
            // Oldest first is by CreatedAt, so the two must not share an instant.
            await Task.Delay(50);
        }

        return ids;
    }

    /// <summary>A project with no <c>ProjectMembers</c> row, so the caller owns it, with a ladder and one pending proposal.</summary>
    private static async Task SeedUnownedProjectAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        var project = new EfHatchProject { Key = "UNO", Name = "Not mine", CreatedAt = now };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        var seen = new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Seen") };
        var proposed = new Dictionary<string, LadderLevelDto> { ["2"] = new(Name: "Proposed") };
        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = project.Id,
            Stages = "{}",
            Levels = JsonSerializer.Serialize(seen, LadderWrites.Json),
            Version = 2,
            UpdatedAt = now,
            UpdatedBy = "Ada",
        });
        db.LadderProposals.Add(new EfHatchLadderProposal
        {
            ProjectId = project.Id,
            Reason = "Level 2 needs a better word",
            Author = "Quill",
            State = EfHatchLadderProposal.Pending,
            CreatedAt = now,
            Proposed = JsonSerializer.Serialize(new LadderDto(new Dictionary<string, string>(), proposed), LadderWrites.Json),
            BasedOnVersion = 2,
        });
        await db.SaveChangesAsync();
    }
}
