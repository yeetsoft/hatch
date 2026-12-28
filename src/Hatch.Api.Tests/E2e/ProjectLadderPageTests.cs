using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3958's project ladder screen (<c>/projects/:id/ladder</c>), rendered at the desk profile (headless Chromium) and at
/// <c>iPhone 14 Pro</c>, against the real API serving the built bundle: an owner reads a full ladder, edits one level
/// and keeps another's unsaved draft, is refused where it was caused with nothing written, writes a first ladder where
/// there is none, approves one proposal so the other goes out of date and rejects it, and a person who owns nothing
/// reads it with no button; and the project dialog's Ladder part is a link here with no box. A project filed through the
/// API is owned by its filer, so the unowned one is seeded straight into <see cref="HatchContext"/> with no member row,
/// as <see cref="ProjectDialogLevelTests"/> does. Each state is looked at in both themes, and at the phone nothing
/// scrolls sideways and every button, link and disclosure is 44px tall.
/// </summary>
public class ProjectLadderPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The example on the readiness page's ladder section: levels 3, 4 and 5 and one stage name.</summary>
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
            name: Steady
            files: ambition
        """;

    /// <summary>Everything the screen's controls measure: how tall each is, and whether the page is wider than its window.</summary>
    private const string MeasureScript =
        """
        () => {
          const page = document.querySelector('.hatch-ladder-page');
          const controls = Array.from(page.querySelectorAll('button, summary, a'))
            .filter(e => e.getBoundingClientRect().width > 0);
          const short = controls
            .filter(e => e.getBoundingClientRect().height < 43.5)
            .map(e => (e.textContent || e.getAttribute('aria-label') || e.tagName).trim().slice(0, 40) + ' ' + Math.round(e.getBoundingClientRect().height) + 'px');
          return {
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
            controls: controls.length,
            short: short.join(' | '),
            buttons: Array.from(page.querySelectorAll('button.hatch-btn')).map(b => b.textContent.trim()).join('|'),
            inputs: page.querySelectorAll('input, textarea, select').length,
            numberInputs: page.querySelectorAll('input[type=number]').length
          };
        }
        """;

    private sealed class Measure
    {
        public double Inner { get; set; }

        public double Scroll { get; set; }

        public int Controls { get; set; }

        public string Short { get; set; } = "";

        public string Buttons { get; set; } = "";

        public int Inputs { get; set; }

        public int NumberInputs { get; set; }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLadderScreen_IsReadEditedAndDecided_AtTheDeskProfile() => RunAsync("ProjectLadderPageDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLadderScreen_IsReadEditedAndDecided_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ProjectLadderPagePhone", "phone", DeviceProfile.IPhone14Pro);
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
            var unowned = await deadline.BoundAsync("seeding a project nobody owns", () => SeedUnownedProjectAsync(harness.Services));

            var violations = new List<string>();

            // 1. A full ladder, an owner: nine cards, the four stage names by range, no number to edit.
            await harness.OpenAsync(deadline, baseUrl, $"/projects/{ids["LAB"]}/ladder");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-ladder-level[data-level=\"9\"]");
            var full = await MeasureAsync(harness, deadline);
            Expect(await CountAsync(harness, deadline, "section.hatch-ladder-level") == 9, "full ladder: not nine cards", violations);
            Expect(full.NumberInputs == 0, "full ladder: a number input is offered", violations);
            Expect(await CountAsync(harness, deadline, "input[placeholder=\"Concept\"], input[placeholder=\"Prototype\"], input[placeholder=\"Beta\"], input[placeholder=\"Live\"]") == 4, "full ladder: not four stage inputs", violations);
            foreach (var label in new[] { "Levels 1 to 3, concept", "Levels 4 and 5, prototype", "Level 6, beta", "Levels 7 to 9, live" })
                Expect(await CountAsync(harness, deadline, $"span.hatch-field__label:text-is(\"{label}\")") == 1, $"full ladder: the stage label \"{label}\" is missing", violations);
            Expect((await TextAsync(harness, deadline, "section[data-level=\"3\"] .hatch-ladder-level__facts")).Contains("Files an epic, pre-approved"), "full ladder: level 3 does not say what it files", violations);
            Expect((await TextAsync(harness, deadline, "section[data-level=\"4\"] .hatch-ladder-level__facts")).Contains("Files an epic, with design, pre-approved"), "full ladder: level 4 does not say what it files", violations);
            await AssertFitsAsync(harness, deadline, phone, "full ladder", violations);
            await LookAsync(harness, deadline, profileName, "full", ".hatch-ladder-page h1");

            // 2. Edit level 3 and keep level 5's unsaved draft.
            await harness.ClickAsync(deadline, "section[data-level=\"5\"] button.hatch-ladder-level__head");
            await harness.FillAsync(deadline, Input(5, "Name"), "Scratch");
            await harness.ClickAsync(deadline, "section[data-level=\"3\"] button.hatch-ladder-level__head");
            await harness.FillAsync(deadline, Input(3, "Name"), "Featured three");
            await harness.ClickAsync(deadline, "section[data-level=\"3\"] button:text-is(\"Save level\")");
            await harness.WaitForVisibleAsync(deadline, "p:has-text(\"Version 2, last changed by\")");
            var after = await GetLadderAsync(baseUrl, ids["LAB"]);
            Expect(after.Levels["3"].Name == "Featured three", $"edit: level 3 is \"{after.Levels["3"].Name}\"", violations);
            Expect(after.Levels["4"].Name == "Featured" && after.Levels["5"].Name == "Steady", "edit: another level changed", violations);
            Expect(after.Stages.GetValueOrDefault("concept") == "Ideas", "edit: a stage name changed", violations);
            Expect(await ValueAsync(harness, deadline, Input(5, "Name")) == "Scratch", "edit: level 5's draft was not kept", violations);
            Expect((await TextAsync(harness, deadline, "section[data-level=\"5\"] .hatch-ladder-level__name")).Contains("unsaved changes"), "edit: level 5 does not say it holds unsaved changes", violations);
            await AssertFitsAsync(harness, deadline, phone, "edited", violations);
            await LookAsync(harness, deadline, profileName, "edited", "section[data-level=\"3\"]");

            // 3. Refused: two faults under level 3, a third under a stage; nothing is written, and the draft stays.
            await harness.FillAsync(deadline, Input(3, "Name"), new string('a', 41));
            await harness.FillAsync(deadline, Input(3, "Meaning"), new string('b', 301));
            await harness.ClickAsync(deadline, "section[data-level=\"3\"] button:text-is(\"Save level\")");
            await harness.WaitForVisibleAsync(deadline, "section[data-level=\"3\"] ul[role=alert]");
            Expect(await CountAsync(harness, deadline, "section[data-level=\"3\"] ul[role=alert] > li") == 2, "refused: level 3 does not hold two faults", violations);
            Expect(await CountAsync(harness, deadline, "section.hatch-ladder-level ul[role=alert] > li") == 2, "refused: a fault is under another card", violations);
            Expect(await ValueAsync(harness, deadline, Input(3, "Name")) == new string('a', 41), "refused: level 3 lost what was typed", violations);
            Expect(await ValueAsync(harness, deadline, Input(5, "Name")) == "Scratch", "refused: level 5's draft was lost", violations);
            Expect((await GetLadderAsync(baseUrl, ids["LAB"])).Version == 2, "refused: a ladder was written", violations);
            await AssertFitsAsync(harness, deadline, phone, "refused", violations);
            await LookAsync(harness, deadline, profileName, "refused", "section[data-level=\"3\"] ul[role=alert]");

            await harness.FillAsync(deadline, "label.hatch-field__control:has(span:text-is(\"Levels 1 to 3, concept\")) input", new string('c', 41));
            await harness.ClickAsync(deadline, "button[aria-label=\"Save the concept stage name\"]");
            await harness.WaitForVisibleAsync(deadline, ".hatch-ladder-stage ul[role=alert]");
            Expect(await CountAsync(harness, deadline, ".hatch-ladder-stage ul[role=alert] > li") == 1, "refused: the stage fault is missing", violations);
            Expect(await CountAsync(harness, deadline, "section.hatch-ladder-level ul[role=alert] > li") == 0, "refused: the stage fault went under a level", violations);
            Expect((await GetLadderAsync(baseUrl, ids["LAB"])).Version == 2, "refused: a stage name was written", violations);
            await LookAsync(harness, deadline, profileName, "stage-refused", ".hatch-ladder-stage ul[role=alert]");

            // 4. No ladder: says so, offers no clear, and a first save of one level writes the first ladder.
            await harness.GoToAsync(deadline, $"/projects/{ids["LAA"]}/ladder");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-ladder-level[data-level=\"2\"]");
            var none = await TextAsync(harness, deadline, ".hatch-ladder-page");
            Expect(none.Contains("This project has no ladder. It reads the house scale."), "none: the stamp is missing", violations);
            Expect(none.Contains("Nothing is waiting."), "none: the list does not say nothing is waiting", violations);
            Expect(!none.Contains("Clear the ladder"), "none: a clear is offered", violations);
            await AssertFitsAsync(harness, deadline, phone, "none", violations);
            await LookAsync(harness, deadline, profileName, "none", ".hatch-ladder-page h1");
            await harness.ClickAsync(deadline, "section[data-level=\"2\"] button.hatch-ladder-level__head");
            await harness.FillAsync(deadline, Input(2, "Name"), "Sketch");
            await harness.ClickAsync(deadline, "section[data-level=\"2\"] button:text-is(\"Save level\")");
            await harness.WaitForVisibleAsync(deadline, "p:has-text(\"Version 1, last changed by\")");
            var first = await GetLadderAsync(baseUrl, ids["LAA"]);
            Expect(first.Version == 1 && first.Levels["2"].Name == "Sketch", "none: the first save did not write the first ladder", violations);

            // 5. Two proposals: oldest first, each with its changes; approve one, the other goes out of date, then reject it.
            await harness.GoToAsync(deadline, $"/projects/{ids["LAC"]}/ladder");
            await harness.WaitForVisibleAsync(deadline, "li.hatch-ladder-proposal");
            var proposals = await harness.EvaluateAsync<string[]>(deadline, "reading the proposals", "() => Array.from(document.querySelectorAll('li.hatch-ladder-proposal')).map(li => li.innerText + '||' + Array.from(li.querySelectorAll('button')).map(b => b.textContent.trim()).join('|'))");
            Expect(proposals.Length == 2, $"proposals: expected two, found {proposals.Length}", violations);
            if (proposals.Length == 2)
            {
                Expect(proposals[0].Contains("First reason") && proposals[1].Contains("Second reason"), "proposals: not oldest first", violations);
                Expect(proposals.All(p => p.EndsWith("||Approve|Reject")), "proposals: each should have Approve and Reject", violations);
                Expect(proposals[0].Contains("Level 1: name set to First name"), $"proposals: the change is not listed: {proposals[0]}", violations);
            }

            await AssertFitsAsync(harness, deadline, phone, "proposals", violations);
            await LookAsync(harness, deadline, profileName, "proposals", "li.hatch-ladder-proposal");
            await harness.ClickAsync(deadline, "li.hatch-ladder-proposal:has-text(\"First reason\") button:text-is(\"Approve\")");
            await harness.WaitForVisibleAsync(deadline, "li.hatch-ladder-proposal:has-text(\"The ladder has changed since this was proposed\")");
            var outOfDate = await TextAsync(harness, deadline, "li.hatch-ladder-proposal");
            Expect((await GetLadderAsync(baseUrl, ids["LAC"])).Version == 1, "approved: the ladder was not written", violations);
            Expect(await CountAsync(harness, deadline, "li.hatch-ladder-proposal button:text-is(\"Approve\")") == 0, "approved: the out-of-date proposal can still be approved", violations);
            Expect(outOfDate.Contains("Second reason") && await CountAsync(harness, deadline, "li.hatch-ladder-proposal button:text-is(\"Reject\")") == 1, "approved: the other should have Reject alone", violations);
            Expect((await TextAsync(harness, deadline, "section[data-level=\"1\"] .hatch-ladder-level__name")).Contains("First name"), "approved: the screen did not take the new ladder", violations);
            await LookAsync(harness, deadline, profileName, "out-of-date", "li.hatch-ladder-proposal");
            await harness.ClickAsync(deadline, "li.hatch-ladder-proposal button:text-is(\"Reject\")");
            await harness.WaitForVisibleAsync(deadline, "p:text-is(\"Nothing is waiting.\")");

            // 6. A person who owns nothing: reads the ladder and the proposal, with no button and no box.
            await harness.GoToAsync(deadline, $"/projects/{unowned}/ladder");
            await harness.WaitForVisibleAsync(deadline, "li.hatch-ladder-proposal");
            await harness.ClickAsync(deadline, "section[data-level=\"2\"] button.hatch-ladder-level__head");
            var reader = await MeasureAsync(harness, deadline);
            Expect(reader.Buttons == "", $"non-owner: found buttons [{reader.Buttons}]", violations);
            Expect(reader.Inputs == 0, $"non-owner: found {reader.Inputs} input(s)", violations);
            Expect((await TextAsync(harness, deadline, ".hatch-ladder-page")).Contains("Only an owner may change the ladder."), "non-owner: the line is missing", violations);
            Expect((await TextAsync(harness, deadline, "section[data-level=\"2\"]")).Contains("Seen"), "non-owner: the level is not read as text", violations);
            await AssertFitsAsync(harness, deadline, phone, "non-owner", violations);
            await LookAsync(harness, deadline, profileName, "non-owner", "li.hatch-ladder-proposal");

            // 7. The dialog's Ladder part is a link here, and no box.
            await harness.GoToAsync(deadline, "/projects");
            await harness.ClickAsync(deadline, "tr:has(code:text-is(\"LAA\")) button:text-is(\"Edit\")");
            var dialog = "[role=dialog]:has(h3:text-is(\"Edit LAA\"))";
            await harness.WaitForVisibleAsync(deadline, dialog);
            var link = $"{dialog} a:text-is(\"Open the ladder\")";
            await harness.WaitForVisibleAsync(deadline, link);
            Expect(await EvalOnAsync<string>(harness, deadline, link, "(a) => a.getAttribute('href')") == $"/projects/{ids["LAA"]}/ladder", "dialog: the link does not go to the ladder", violations);
            Expect(await CountAsync(harness, deadline, $"{dialog} textarea[aria-label=\"Ladder, as YAML\"], {dialog} textarea.hatch-ladder-box") == 0, "dialog: the ladder box is still in the dialog", violations);
            await harness.ClickAsync(deadline, link);
            await harness.WaitForVisibleAsync(deadline, "section.hatch-ladder-level[data-level=\"1\"]");

            Assert.True(
                violations.Count == 0,
                $"The ladder screen does not read out as asked at {profileName} ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    /// <summary>The box of a level's form that carries <paramref name="label"/>.</summary>
    private static string Input(int level, string label) =>
        $"section[data-level=\"{level}\"] label.hatch-field__control:has(> span.hatch-field__label:text-is(\"{label}\")) :is(input, textarea)";

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    private static Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.innerText");

    private static Task<string> ValueAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.value");

    private static Task<T> EvalOnAsync<T>(E2eHarness harness, Deadline deadline, string selector, string script) =>
        harness.EvaluateOnAsync<T>(deadline, $"reading {selector}", selector, script);

    private static Task<Measure> MeasureAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<Measure>(deadline, "measuring the ladder screen", MeasureScript);

    /// <summary>The page is no wider than its window, and at the phone no control on it is under 44px.</summary>
    private static async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, bool phone, string state, List<string> violations)
    {
        var measure = await MeasureAsync(harness, deadline);
        Expect(measure.Scroll <= measure.Inner + 0.5, $"{state}: the page scrolls sideways ({measure.Scroll} in {measure.Inner})", violations);
        if (phone) Expect(measure.Short == "", $"{state}: controls under 44px: {measure.Short}", violations);
    }

    /// <summary>Looks at <paramref name="anchor"/> in both themes: scrolled to the middle, then saved as a screenshot.</summary>
    private async Task LookAsync(E2eHarness harness, Deadline deadline, string profileName, string label, string anchor)
    {
        foreach (var theme in new[] { "dark", "light" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme",
                "(theme) => { document.documentElement.setAttribute('data-theme', theme); document.activeElement?.blur(); return true; }", theme);
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling into view", anchor, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            // The theme eases in; a screenshot taken at once would catch the buttons half-way.
            await Task.Delay(500);
            var path = await harness.ScreenshotAsync(deadline, $"ladder-page-{profileName}-{label}-{theme}");
            output.WriteLine($"--- {profileName} {label} {theme}: {path}");
        }
    }

    private static async Task<ProjectLadderDto> GetLadderAsync(string baseUrl, int projectId)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        return (await http.GetFromJsonAsync<ProjectLadderDto>($"/api/projects/{projectId}/ladder", Web))!;
    }

    /// <summary>
    /// Three owned projects (the local person files them): LAA with no ladder, LAB with the example written, and LAC
    /// with two proposals, both based on no ladder.
    /// </summary>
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

        using (var put = await http.PutAsJsonAsync($"/api/projects/{ids["LAB"]}/ladder", new ProjectLadderWriteRequest(0, null, null, Example), Web))
        {
            var text = await put.Content.ReadAsStringAsync();
            Assert.True(put.IsSuccessStatusCode, $"PUT ladder answered {(int)put.StatusCode}: {text}");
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

    /// <summary>A project with no <c>ProjectMembers</c> row, so the caller owns it, with a ladder and one pending proposal. Returns its id.</summary>
    private static async Task<int> SeedUnownedProjectAsync(IServiceProvider services)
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
        return project.Id;
    }
}
