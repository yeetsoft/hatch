using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3612's acceptance, rendered: a person writes a note on an area from the Readiness page, sees it under the
/// row's sentence with their name and the day, finds it muted once the area's level has moved on and fresh again once
/// it is saved again, is refused a note over 300 characters with what was typed kept, and clears it. Run at the
/// desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, where every press and the field
/// must be at least 44px tall.
///
/// <para>Every write is made from the page and read back from it with no reload; only the level's move is made over
/// plain HTTP, as a verdict is, and the page is read again after it. Each look is saved as a PNG beside the case's
/// other artifacts, because a green assert is not a look.</para>
/// </summary>
public class ReadinessNotePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const double PhoneFloor = 44 - 0.5;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Title = ".hatch-readiness-row__title";
    private const string Field = "textarea[aria-label=\"Note: Alerts\"]";
    private const string NoteOn = ".hatch-readiness-row:has(.hatch-readiness-row__title:text-is(\"Alerts\")) .hatch-readiness-row__note";

    private const string HeightsScript = """
        (selector) => [...document.querySelectorAll(selector)].map((e) => ({
          label: e.getAttribute('aria-label') ?? e.textContent,
          height: e.getBoundingClientRect().height,
        }))
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ANote_IsWrittenSeenGoneStaleConfirmedAndCleared_AtTheDesktopProfile() => RunAsync("ReadinessNoteDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ANote_IsWrittenSeenGoneStaleConfirmedAndCleared_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessNotePhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var capabilityId = await deadline.BoundAsync("filing a project with a note's worth of areas", () => FileProjectAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.WaitForVisibleAsync(deadline, $"{Title}:text-is(\"Alerts\")");
            await harness.EvaluateAsync<bool>(deadline, "marking the page", "() => { window.__noReload = true; return true; }");

            // No note yet, so the row draws none.
            Assert.False(await harness.IsVisibleAsync(deadline, NoteOn));

            // Open the area: Note is offered, named for it.
            await harness.ClickAsync(deadline, $"{Title}:text-is(\"Alerts\")");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Note: Alerts\"]");
            await ScrollIntoViewAsync(harness, deadline, "button[aria-label=\"Note: Alerts\"]");
            await Shot(harness, deadline, $"readiness-note-this-area-{profileName}");

            // The field opens in place of the line: Save and Clear are off while there is nothing to save or clear.
            await harness.ClickAsync(deadline, "button[aria-label=\"Note: Alerts\"]");
            await harness.WaitForVisibleAsync(deadline, Field);
            Assert.True(await DisabledAsync(harness, deadline, "button[aria-label=\"Save the note: Alerts\"]"));
            Assert.True(await DisabledAsync(harness, deadline, "button[aria-label=\"Clear the note: Alerts\"]"));

            // Over 300 characters: a sentence says so, Save stays off, and what was typed stays.
            var tooLong = new string('n', 301);
            await ClickAndTypeAsync(harness, deadline, Field, tooLong);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-cap-form .text-danger:has-text(\"A note is at most 300 characters; this one is 301.\")");
            Assert.True(await DisabledAsync(harness, deadline, "button[aria-label=\"Save the note: Alerts\"]"));
            Assert.Equal(tooLong, await ValueOfAsync(harness, deadline, Field));
            await Shot(harness, deadline, $"readiness-note-too-long-{profileName}");

            if (phone)
            {
                await AssertTallAsync(
                    harness, deadline, ".hatch-readiness-cap-form .hatch-btn, .hatch-readiness-cap-form textarea", 4);
            }

            // Escape closes the field without writing, and the line is back.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Note: Alerts\"]");
            Assert.False(await harness.IsVisibleAsync(deadline, NoteOn));

            // Save one: it shows under the sentence with a name and a day, in the fresh ink, with no reload.
            await harness.ClickAsync(deadline, "button[aria-label=\"Note: Alerts\"]");
            await ClickAndTypeAsync(harness, deadline, Field, "  Invite-only for now.  ");
            await harness.ClickAsync(deadline, "button[aria-label=\"Save the note: Alerts\"]");
            await harness.WaitForVisibleAsync(deadline, $"{NoteOn}--fresh");
            var fresh = await harness.EvaluateOnAsync<JsonElement>(
                deadline, "reading the note", NoteOn,
                """
                (el) => ({
                  text: el.textContent,
                  display: getComputedStyle(el).display,
                  inSentence: el.parentElement.classList.contains('hatch-readiness-row__sentence'),
                  below: el.getBoundingClientRect().top >= el.parentElement.querySelector('.hatch-readiness-row__capability').getBoundingClientRect().bottom - 1,
                  byline: getComputedStyle(el.querySelector('strong')).fontWeight,
                  bylineColor: getComputedStyle(el.querySelector('strong')).color,
                  inkColor: getComputedStyle(el).color,
                  mutedColor: getComputedStyle(el.parentElement).color,
                })
                """);
            Assert.EndsWith(": Invite-only for now.", fresh.GetProperty("text").GetString());
            Assert.Matches(@"^[^,]+, \d{1,2} [A-Z][a-z]{2}: ", fresh.GetProperty("text").GetString()!);
            Assert.Equal("block", fresh.GetProperty("display").GetString());
            Assert.True(fresh.GetProperty("inSentence").GetBoolean());
            Assert.True(fresh.GetProperty("below").GetBoolean(), "the note sits under the sentence's words");
            Assert.Equal("700", fresh.GetProperty("byline").GetString());
            Assert.Equal(fresh.GetProperty("bylineColor").GetString(), fresh.GetProperty("mutedColor").GetString());
            Assert.NotEqual(fresh.GetProperty("inkColor").GetString(), fresh.GetProperty("mutedColor").GetString());
            await ScrollIntoViewAsync(harness, deadline, NoteOn);
            await Shot(harness, deadline, $"readiness-note-fresh-{profileName}");

            // The page was re-read and not reloaded, and the open set survived.
            Assert.True(await harness.EvaluateAsync<bool>(deadline, "checking the page was not reloaded", "() => window.__noReload === true"));
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Note: Alerts\"]");

            // The history names the person.
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events li:has-text(\"Note set by \"):has-text(\"Invite-only for now.\")");

            // The level moves after the note: the page, read again, draws it stale, in the sentence's muted ink.
            await deadline.BoundAsync("judging the capability so the level moves", () => JudgeAsync(baseUrl, capabilityId));
            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report");
            await harness.WaitForVisibleAsync(deadline, $"{NoteOn}--stale");
            var stale = await harness.EvaluateOnAsync<JsonElement>(
                deadline, "reading the stale note", NoteOn,
                "(el) => ({ ink: getComputedStyle(el).color, muted: getComputedStyle(el.parentElement).color })");
            Assert.Equal(stale.GetProperty("muted").GetString(), stale.GetProperty("ink").GetString());
            await ScrollIntoViewAsync(harness, deadline, NoteOn);
            await Shot(harness, deadline, $"readiness-note-stale-{profileName}");

            // Saving it again, the words unchanged, draws it fresh: the field held the note.
            await harness.ClickAsync(deadline, $"{Title}:text-is(\"Alerts\")");
            await harness.ClickAsync(deadline, "button[aria-label=\"Note: Alerts\"]");
            Assert.Equal("Invite-only for now.", await ValueOfAsync(harness, deadline, Field));
            await harness.ClickAsync(deadline, "button[aria-label=\"Save the note: Alerts\"]");
            await harness.WaitForVisibleAsync(deadline, $"{NoteOn}--fresh");
            Assert.False(await harness.IsVisibleAsync(deadline, $"{NoteOn}--stale"));

            // Clear takes it off the row, and the history says who.
            await harness.ClickAsync(deadline, "button[aria-label=\"Note: Alerts\"]");
            await harness.ClickAsync(deadline, "button[aria-label=\"Clear the note: Alerts\"]");
            await harness.WaitForHiddenAsync(deadline, NoteOn);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events li:has-text(\"Note cleared by \")");
            await Shot(harness, deadline, $"readiness-note-cleared-{profileName}");

            // A heading offers no Note, and draws none.
            await harness.ClickAsync(deadline, $"{Title}:text-is(\"Platform\")");
            await harness.WaitForVisibleAsync(deadline, "button[aria-label=\"Rename: Platform\"]");
            Assert.False(await harness.IsVisibleAsync(deadline, "button[aria-label=\"Note: Platform\"]"));

            var fits = await harness.EvaluateAsync<JsonElement>(
                deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
            Assert.True(
                fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
                $"the page scrolls sideways{(phone ? " on the phone" : "")}: {fits}");
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>
    /// A project with Alerts holding one capability at level 3, and Platform, a heading over Console. Returns the
    /// capability's id.
    /// </summary>
    private static async Task<long> FileProjectAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("NOT", "Notes"));
        var alerts = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Alerts"));
        var platform = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Platform"));
        await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Console", null, platform.Id));

        var capability = await PostAsync<object, CapabilityDto>(
            http, $"/api/projects/{project.Id}/capabilities",
            new { statement = "A page reaches the on-call", howToTell = "Send one", areaId = alerts.Id, level = 3 });
        return capability.Id;
    }

    private static async Task JudgeAsync(string baseUrl, long capabilityId)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
            http, $"/api/capabilities/{capabilityId}/verdicts", new("holds", "the code", "abc1234"));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    private static Task<string> ValueOfAsync(E2eHarness harness, Deadline deadline, string box) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {box}", box, "(el) => el.value");

    private static Task<bool> DisabledAsync(E2eHarness harness, Deadline deadline, string press) =>
        harness.EvaluateOnAsync<bool>(deadline, $"reading {press}", press, "(el) => el.disabled");

    private static Task ScrollIntoViewAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"scrolling {selector} into view", selector, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");

    /// <summary>Replaces what the box holds with <paramref name="text"/>, firing the events a person's typing would.</summary>
    private static async Task ClickAndTypeAsync(E2eHarness harness, Deadline deadline, string box, string text)
    {
        await harness.ClickAsync(deadline, box);
        await harness.SelectAllAsync(deadline);
        await harness.InsertTextAsync(deadline, text);
    }

    private static async Task AssertTallAsync(E2eHarness harness, Deadline deadline, string selector, int atLeast)
    {
        var heights = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the controls", HeightsScript, selector);
        var short44 = heights.EnumerateArray()
            .Where(h => h.GetProperty("height").GetDouble() < PhoneFloor)
            .Select(h => $"{h.GetProperty("label").GetString()} {h.GetProperty("height").GetDouble():0.#}px")
            .ToList();
        Assert.True(short44.Count == 0, $"a control is under 44px on the phone: {string.Join(", ", short44)}");
        Assert.True(heights.GetArrayLength() >= atLeast, $"the controls were not all measured: {heights}");
    }
}
