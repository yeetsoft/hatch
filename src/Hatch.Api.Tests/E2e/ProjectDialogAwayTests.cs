using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4010's screens, rendered: a person sets and clears an away date on Settings,
/// an owner sets the second pair of question waits in the project dialog and sees
/// who is away in the list of members, and anyone else reads the pair in the one
/// sentence. At the desktop and the phone profile, where every control is held to
/// 44px tall. The phone is WebKit, where a native select ignores its height.
/// </summary>
public class ProjectDialogAwayTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Card = ".hatch-away-card";

    private const string Input = Card + " input[type=datetime-local]";

    /// <summary>The card's line, its error, its buttons and the heights of everything a finger presses.</summary>
    private const string ReadCardScript = """
        (card) => {
          const input = card.querySelector('input[type=datetime-local]');
          const buttons = [...card.querySelectorAll('button')];
          return {
            line: card.querySelector('.hatch-away-line')?.textContent.trim() ?? null,
            error: card.querySelector('p.text-danger')?.textContent.trim() ?? null,
            value: input.value,
            min: input.min,
            max: input.max,
            buttons: buttons.map((b) => b.textContent.trim()),
            heights: [input, ...buttons].map((e) => e.getBoundingClientRect().height),
          };
        }
        """;

    /// <summary>The away boxes of the question waits section, and the heights of each control in it.</summary>
    private const string ReadAwayScript = """
        (section) => {
          const waits = [...section.querySelectorAll('.hatch-question-waits__wait')].slice(2);
          const amounts = waits.map((w) => w.querySelector('input'));
          const units = waits.map((w) => w.querySelector('select'));
          return {
            amounts: amounts.map((i) => i.value),
            placeholders: amounts.map((i) => i.placeholder),
            units: units.map((s) => s.value),
            heights: [...amounts, ...units].map((e) => e.getBoundingClientRect().height),
            paragraphs: [...section.querySelectorAll('p')].map((p) => p.textContent.trim()),
            controls: section.querySelectorAll('input, select, button').length,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APerson_SetsAwayAndTheOwnerSetsTheWaits_AtTheDesktop() => RunAsync("AwayDesktop", null, phone: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task APerson_SetsAwayAndTheOwnerSetsTheWaits_AtThePhone() => RunAsync("AwayPhone", DeviceProfile.IPhone14Pro, phone: true);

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
            await deadline.BoundAsync("filing a project and seeding an unowned one", async () =>
            {
                await FileOwnedProjectAsync(baseUrl, "AWY");
                await SeedUnownedProjectAsync(harness.Services);
            });

            var violations = new List<string>();

            // 1. Settings, nothing set: the card says the person is here and offers no Clear.
            await harness.OpenAsync(deadline, baseUrl, "/settings");
            await harness.WaitForVisibleAsync(deadline, Card);
            var here = await ReadCardAsync(harness, deadline, "here", phone, violations);
            if (here.Line != "You are here") violations.Add($"here: the card reads \"{here.Line}\"");
            if (here.Buttons.Contains("Clear")) violations.Add("here: Clear is offered though nothing is set");

            // 2. A past date shows the server's sentence beside the control and keeps what was typed.
            var past = DateTime.Now.AddDays(-1).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
            await harness.FillAsync(deadline, Input, past);
            await harness.ClickAsync(deadline, $"{Card} button:text-is(\"Save\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for the refusal", "() => !!document.querySelector('.hatch-away-card p.text-danger')");
            var refused = await ReadCardAsync(harness, deadline, "refused-past", phone, violations);
            if (refused.Error is null || !refused.Error.Contains("after now", StringComparison.Ordinal))
                violations.Add($"refused-past: expected the server's sentence, it reads \"{refused.Error}\"");
            if (refused.Value != past) violations.Add($"refused-past: the box reads \"{refused.Value}\", expected what was typed \"{past}\"");

            // 3. Too far a date is refused the same way.
            var far = DateTime.Now.AddDays(90).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
            await harness.FillAsync(deadline, Input, far);
            await harness.ClickAsync(deadline, $"{Card} button:text-is(\"Save\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the too-far refusal", "() => document.querySelector('.hatch-away-card p.text-danger')?.textContent.includes('60 days')");
            var refusedFar = await ReadCardAsync(harness, deadline, "refused-far", phone, violations);
            if (refusedFar.Value != far) violations.Add($"refused-far: the box reads \"{refusedFar.Value}\", expected \"{far}\"");
            if (await AwayUntilAsync(baseUrl) is not null) violations.Add("refused: the server holds an away date after two refusals");

            // 4. Save a date five days out: the card reads Away until, the server holds it, a reload reads it back.
            var back = DateTime.Now.AddDays(5);
            await harness.FillAsync(deadline, Input, back.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
            await harness.ClickAsync(deadline, $"{Card} button:text-is(\"Save\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the card to read Away until", "() => document.querySelector('.hatch-away-line')?.textContent.startsWith('Away until')");
            var saved = await ReadCardAsync(harness, deadline, "saved", phone, violations);
            var said = $"Away until {SaidDate(back)}";
            if (saved.Line != said) violations.Add($"saved: the card reads \"{saved.Line}\", expected \"{said}\"");
            if (saved.Error is not null) violations.Add($"saved: an error shows: \"{saved.Error}\"");
            if (!saved.Buttons.Contains("Clear")) violations.Add("saved: no Clear is offered");
            if (await AwayUntilAsync(baseUrl) is null) violations.Add("saved: the server holds no away date");
            await deadline.BoundAsync("reloading the page", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Card);
            var reloaded = await ReadCardAsync(harness, deadline, "reloaded", phone, violations);
            if (reloaded.Line != said) violations.Add($"reloaded: the card reads \"{reloaded.Line}\", expected \"{said}\"");

            // 5. The owner list says who is away, in the project dialog.
            await harness.OpenAsync(deadline, baseUrl, "/projects");
            var dialog = DialogFor("AWY");
            await OpenDialogAsync(harness, deadline, "AWY");
            var members = await harness.EvaluateOnAsync<string>(
                deadline, "reading the members", dialog + " .hatch-inline-form:has(select[aria-label^=\"Role of\"])", "(row) => row.textContent");
            if (!members.Contains($"away until {SaidDate(back)}", StringComparison.Ordinal))
                violations.Add($"members: the owner's row reads \"{members}\", expected away until {SaidDate(back)}");

            // 6. The away pair: an easy and a hard wait, each empty meaning the usual wait. Save, reload, read back.
            var section = dialog + " .hatch-question-waits";
            var awayEasy = section + " input[aria-label=\"Easy to undo, away: how long\"]";
            var awayHard = section + " input[aria-label=\"Hard to undo, away: how long\"]";
            var empty = await ReadAwayAsync(harness, deadline, section, "away-empty", phone, violations);
            Expect(violations, "away-empty amounts", empty.Amounts, ["", ""]);
            Expect(violations, "away-empty placeholders", empty.Placeholders, ["usual", "usual"]);
            await harness.FillAsync(deadline, awayEasy, "4");
            await harness.FillAsync(deadline, awayHard, "3");
            await harness.SelectOptionAsync(deadline, section + " select[aria-label=\"Hard to undo, away: unit\"]", "days");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);
            var clock = await ClockAsync(baseUrl, "AWY");
            if (clock != new Clock(null, null, "build", 240, 4320)) violations.Add($"away saved: the server holds {clock}, expected the away pair 240 and 4320 at build");
            await deadline.BoundAsync("reloading the page", () => harness.Page!.ReloadAsync());
            await OpenDialogAsync(harness, deadline, "AWY");
            var readBack = await ReadAwayAsync(harness, deadline, section, "away-saved", phone, violations);
            Expect(violations, "away-saved amounts", readBack.Amounts, ["4", "3"]);
            Expect(violations, "away-saved units", readBack.Units, ["hours", "days"]);

            // 7. Saving only the usual pair keeps the saved away pair.
            await harness.FillAsync(deadline, section + " input[aria-label=\"Easy to undo: how long\"]", "1");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);
            var kept = await ClockAsync(baseUrl, "AWY");
            if (kept != new Clock(60, null, "build", 240, 4320)) violations.Add($"usual only: the server holds {kept}, expected the away pair kept");

            // 8. Clearing everything clears the clock.
            await OpenDialogAsync(harness, deadline, "AWY");
            foreach (var box in new[] { "Easy to undo: how long", "Easy to undo, away: how long", "Hard to undo, away: how long" })
                await harness.FillAsync(deadline, section + $" input[aria-label=\"{box}\"]", "");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);
            var cleared = await ClockAsync(baseUrl, "AWY");
            if (cleared != new Clock(null, null, null, null, null)) violations.Add($"cleared: the server holds {cleared}, expected all five null");

            // 9. Clear on Settings: the card reads that they are here, and the member row says nothing.
            await harness.OpenAsync(deadline, baseUrl, "/settings");
            await harness.WaitForVisibleAsync(deadline, Card);
            await harness.ClickAsync(deadline, $"{Card} button:text-is(\"Clear\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the card to read here", "() => document.querySelector('.hatch-away-line')?.textContent === 'You are here'");
            var ended = await ReadCardAsync(harness, deadline, "cleared", phone, violations);
            if (ended.Buttons.Contains("Clear")) violations.Add("cleared: Clear is still offered");
            if (await AwayUntilAsync(baseUrl) is not null) violations.Add("cleared: the server still holds an away date");
            await harness.OpenAsync(deadline, baseUrl, "/projects");
            await OpenDialogAsync(harness, deadline, "AWY");
            var membersBack = await harness.EvaluateOnAsync<string>(
                deadline, "reading the members", dialog + " .hatch-inline-form:has(select[aria-label^=\"Role of\"])", "(row) => row.textContent");
            if (membersBack.Contains("away until", StringComparison.Ordinal)) violations.Add($"members: the row reads \"{membersBack}\" after the date was cleared");
            await harness.ClickAsync(deadline, $"{dialog} button[aria-label=\"Close\"]");
            await harness.WaitForHiddenAsync(deadline, dialog);

            // 10. Anyone who cannot edit the project reads the pair in the one sentence, with no control.
            var readerDialog = DialogFor("AWR");
            await OpenDialogAsync(harness, deadline, "AWR");
            var reader = await ReadAwayAsync(harness, deadline, readerDialog + " .hatch-question-waits", "reader", false, violations);
            const string sentence =
                "An easy question waits 1 hour and a hard one 1 day, then the work is built. " +
                "While every owner is away, an easy question waits 4 hours and a hard one 3 days, then the work is built.";
            if (!reader.Paragraphs.Contains(sentence))
                violations.Add($"reader: expected \"{sentence}\", the section reads \"{string.Join(" | ", reader.Paragraphs)}\"");
            if (reader.Controls != 0) violations.Add($"reader: the section has {reader.Controls} control(s), expected none");

            Assert.True(
                violations.Count == 0,
                $"The away screens do not read out as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private sealed record CardRead(string? Line, string? Error, string Value, string[] Buttons, double[] Heights);

    private sealed record AwayRead(string[] Amounts, string[] Placeholders, string[] Units, double[] Heights, string[] Paragraphs, int Controls);

    private sealed record Clock(int? Easy, int? Hard, string? Level, int? AwayEasy, int? AwayHard);

    /// <summary>2 January, and the year when it is not this year: what the card says.</summary>
    private static string SaidDate(DateTime date) =>
        $"{date.Day} {date.ToString("MMMM", CultureInfo.InvariantCulture)}{(date.Year == DateTime.Now.Year ? "" : " " + date.Year)}";

    private static void Expect(List<string> violations, string what, string[] actual, string[] expected)
    {
        if (!actual.SequenceEqual(expected))
            violations.Add($"{what}: expected [{string.Join(", ", expected)}], read [{string.Join(", ", actual)}]");
    }

    /// <summary>Reads the card in both themes, screenshotting each, and on the phone holds every control in it to 44px tall. Returns the light read.</summary>
    private async Task<CardRead> ReadCardAsync(E2eHarness harness, Deadline deadline, string label, bool phone, List<string> violations)
    {
        CardRead? first = null;
        foreach (var theme in new[] { "light", "dark" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);
            var el = await harness.EvaluateOnAsync<JsonElement>(deadline, $"reading the card in {theme}", Card, ReadCardScript);
            var read = new CardRead(
                el.GetProperty("line").ValueKind == JsonValueKind.Null ? null : el.GetProperty("line").GetString(),
                el.GetProperty("error").ValueKind == JsonValueKind.Null ? null : el.GetProperty("error").GetString(),
                el.GetProperty("value").GetString()!,
                el.GetProperty("buttons").EnumerateArray().Select(b => b.GetString()!).ToArray(),
                el.GetProperty("heights").EnumerateArray().Select(h => h.GetDouble()).ToArray());
            var path = await harness.ScreenshotAsync(deadline, $"away-card-{label}-{theme}");
            output.WriteLine($"--- {label} {theme}: line \"{read.Line}\" error \"{read.Error}\" value \"{read.Value}\" buttons [{string.Join(", ", read.Buttons)}] heights [{string.Join(", ", read.Heights)}] screenshot {path}");
            if (phone && read.Heights.Any(h => h < 44 - 0.5))
                violations.Add($"{label} {theme}: a control is under 44px tall: [{string.Join(", ", read.Heights)}]");
            first ??= read;
        }

        await harness.EvaluateAsync<bool>(deadline, "back to light", "() => { document.documentElement.setAttribute('data-theme', 'light'); return true; }");
        return first!;
    }

    private async Task<AwayRead> ReadAwayAsync(E2eHarness harness, Deadline deadline, string section, string label, bool phone, List<string> violations)
    {
        AwayRead? first = null;
        foreach (var theme in new[] { "light", "dark" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the section into view", section, "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            var el = await harness.EvaluateOnAsync<JsonElement>(deadline, $"reading the section in {theme}", section, ReadAwayScript);
            var controlsHeights = el.GetProperty("heights").EnumerateArray().Select(h => h.GetDouble()).ToArray();
            var read = new AwayRead(
                el.GetProperty("amounts").EnumerateArray().Select(a => a.GetString()!).ToArray(),
                el.GetProperty("placeholders").EnumerateArray().Select(a => a.GetString()!).ToArray(),
                el.GetProperty("units").EnumerateArray().Select(a => a.GetString()!).ToArray(),
                controlsHeights,
                el.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString()!).ToArray(),
                el.GetProperty("controls").GetInt32());
            var path = await harness.ScreenshotAsync(deadline, $"away-waits-{label}-{theme}");
            output.WriteLine($"--- {label} {theme}: amounts [{string.Join(", ", read.Amounts)}] units [{string.Join(", ", read.Units)}] heights [{string.Join(", ", read.Heights)}] screenshot {path}");
            // A reader has no boxes, so there is no height to hold.
            if (phone && read.Heights.Any(h => h < 44 - 0.5))
                violations.Add($"{label} {theme}: a control is under 44px tall: [{string.Join(", ", read.Heights)}]");
            first ??= read;
        }

        await harness.EvaluateAsync<bool>(deadline, "back to light", "() => { document.documentElement.setAttribute('data-theme', 'light'); return true; }");
        return first!;
    }

    private static string DialogFor(string key) => $"[role=dialog]:has(h3:text-is(\"Edit {key}\"))";

    private static async Task OpenDialogAsync(E2eHarness harness, Deadline deadline, string key)
    {
        await harness.ClickAsync(deadline, $"tr:has(code:text-is(\"{key}\")) button:text-is(\"Edit\")");
        await harness.WaitForVisibleAsync(deadline, DialogFor(key));
    }

    /// <summary>What <c>GET /api/me</c> says the caller is away until, or null.</summary>
    private static async Task<string?> AwayUntilAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var me = await http.GetFromJsonAsync<JsonElement>("/api/me");
        return me.TryGetProperty("awayUntil", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>What the server holds for a project's question clock, read from the project list.</summary>
    private static async Task<Clock> ClockAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var projects = await http.GetFromJsonAsync<JsonElement>("/api/projects");
        var project = projects.EnumerateArray().First(p => p.GetProperty("key").GetString() == key);
        static int? Minutes(JsonElement p, string field) =>
            p.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        var level = project.TryGetProperty("questionClockLevel", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        return new Clock(
            Minutes(project, "questionClockEasyMinutes"), Minutes(project, "questionClockHardMinutes"), level,
            Minutes(project, "questionClockAwayEasyMinutes"), Minutes(project, "questionClockAwayHardMinutes"));
    }

    /// <summary>A project with no <c>ProjectMembers</c> row, so the caller owns nothing: both pairs set, for the reader's sentence.</summary>
    private static async Task SeedUnownedProjectAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Projects.Add(new EfHatchProject
        {
            Key = "AWR",
            Name = "Away waits set",
            CreatedAt = now,
            QuestionClockEasyMinutes = 60,
            QuestionClockHardMinutes = 1440,
            QuestionClockLevel = "build",
            QuestionClockAwayEasyMinutes = 240,
            QuestionClockAwayHardMinutes = 4320,
            QuestionClockBy = "Seed Author",
            QuestionClockAt = now,
        });
        await db.SaveChangesAsync();
    }

    private static async Task FileOwnedProjectAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, $"Project {key}"));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
    }
}
