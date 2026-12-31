using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3980's Question waits section, rendered: the project dialog as an owner
/// sets the waits and as anyone else reads them, at the desktop and the phone
/// profile, in the light and the dark theme. A project filed through the API
/// makes the caller its owner; the unowned ones are seeded straight into
/// <see cref="HatchContext"/> with no member row, as
/// <c>ProjectDialogKeysPickModelsTests</c> does. The phone is WebKit, where a
/// native select ignores its height.
/// </summary>
public class ProjectDialogQuestionWaitsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>A neutral name for the seeded By: no person's name belongs in the code.</summary>
    private const string SetBy = "Seed Author";

    private const string BuildLabel = "Built, and the merge waits";

    private const string MergeLabel = "Built and merged";

    private const string ScrollIntoViewScript = "(el) => { el.scrollIntoView({ block: 'center' }); return true; }";

    /// <summary>Runs against the section: the two amounts and units, each grade's level, each control's height, the section's controls and text.</summary>
    private const string ReadScript = """
        (section) => {
          // The usual pair is the first two waits; the away pair after them is read by ProjectDialogAwayTests, but is held to the same height here.
          const allAmounts = [...section.querySelectorAll('.hatch-question-waits__wait input')];
          const allUnits = [...section.querySelectorAll('.hatch-question-waits__wait select')];
          const amounts = allAmounts.slice(0, 2);
          const units = allUnits.slice(0, 2);
          const radios = [...section.querySelectorAll('input[type=radio]')];
          const heights = [...allAmounts, ...allUnits, ...radios.map((r) => r.closest('label'))].map((e) => e.getBoundingClientRect().height);
          const paragraphs = [...section.querySelectorAll('p')].map((p) => p.textContent.trim());
          return {
            amounts: amounts.map((i) => i.value),
            placeholders: amounts.map((i) => i.placeholder),
            units: units.map((s) => s.value),
            // One entry a fieldset, easy then hard: the checked radios' labels, so none or two read as wrong.
            levels: [...section.querySelectorAll('fieldset.hatch-question-waits__level')].map((f) =>
              [...f.querySelectorAll('input[type=radio]:checked')].map((r) => r.closest('label').textContent.trim()).join(' + ')),
            heights,
            error: section.querySelector('p.text-danger')?.textContent.trim() ?? null,
            paragraphs,
            controls: section.querySelectorAll('input, select, button').length,
          };
        }
        """;

    private sealed record Read(
        string[] Amounts, string[] Placeholders, string[] Units, string[] Levels, double[] Heights, string? Error, string[] Paragraphs, int Controls);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheOwner_SetsReadsBackAndClearsTheWaits_AtTheDesktop() => RunOwnerAsync("ProjectQuestionWaitsOwnerDesktop", null, phone: false);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheOwner_SetsReadsBackAndClearsTheWaits_AtThePhone() =>
        RunOwnerAsync("ProjectQuestionWaitsOwnerPhone", DeviceProfile.IPhone14Pro, phone: true);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnyoneElse_ReadsTheWaitsWithNoControl_AtTheDesktop() => RunNonOwnerAsync("ProjectQuestionWaitsReaderDesktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AnyoneElse_ReadsTheWaitsWithNoControl_AtThePhone() =>
        RunNonOwnerAsync("ProjectQuestionWaitsReaderPhone", DeviceProfile.IPhone14Pro);

    private async Task RunOwnerAsync(string name, DeviceProfile? profile, bool phone)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            AssertBundle();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "QWO"));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            var dialog = DialogFor("QWO");
            var section = dialog + " .hatch-question-waits";
            var amountEasy = section + " .hatch-question-waits__wait input[aria-label=\"Easy to undo: how long\"]";
            var amountHard = section + " .hatch-question-waits__wait input[aria-label=\"Hard to undo: how long\"]";

            // 1. Nothing set: both waits empty, 1 hour and 1 day greyed, the level at build, the one sentence under the controls.
            await OpenDialogAsync(harness, deadline, "QWO");
            var empty = await ReadAsync(harness, deadline, section, "empty", phone, violations);
            Expect(violations, "empty amounts", empty.Amounts, ["", ""]);
            Expect(violations, "empty placeholders", empty.Placeholders, ["1", "1"]);
            Expect(violations, "empty units", empty.Units, ["hours", "days"]);
            Expect(violations, "empty levels", empty.Levels, [BuildLabel, BuildLabel]);
            if (!empty.Paragraphs.Any(p => p.StartsWith("A question nobody answers goes ahead on its recommendation after this long", StringComparison.Ordinal)))
                violations.Add("empty: no sentence says what a wait does");
            if (empty.Paragraphs.Any(p => p.StartsWith("set by", StringComparison.Ordinal))) violations.Add("empty: a set-by line shows though nothing was set");

            // 2. Typing changes nothing until Save: a wait typed and the dialog closed leaves the project alone.
            await harness.FillAsync(deadline, amountEasy, "5");
            await harness.ClickAsync(deadline, $"{dialog} button[aria-label=\"Close\"]");
            await harness.WaitForHiddenAsync(deadline, dialog);
            var untouched = await ClockAsync(baseUrl, "QWO");
            if (untouched != new Clock(null, null, null, null))
                violations.Add($"a wait typed and never saved reached the server: {untouched}");

            // 3. Set 1 hour at merge and 1 day at build, save, reload, read them back with who and when.
            await OpenDialogAsync(harness, deadline, "QWO");
            await harness.FillAsync(deadline, amountEasy, "1");
            await harness.FillAsync(deadline, amountHard, "1");
            await harness.ClickAsync(
                deadline, $"{section} fieldset:has(legend:text-is(\"Easy to undo, when the wait ends\")) label:has-text(\"{MergeLabel}\")");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);
            await deadline.BoundAsync("reloading the page", () => harness.Page!.ReloadAsync());

            await OpenDialogAsync(harness, deadline, "QWO");
            var saved = await ReadAsync(harness, deadline, section, "saved", phone, violations);
            Expect(violations, "saved amounts", saved.Amounts, ["1", "1"]);
            Expect(violations, "saved units", saved.Units, ["hours", "days"]);
            Expect(violations, "saved levels", saved.Levels, [MergeLabel, BuildLabel]);
            Expect(violations, "saved placeholders", saved.Placeholders, ["never", "never"]);
            var setBy = saved.Paragraphs.FirstOrDefault(p => p.StartsWith("set by", StringComparison.Ordinal));
            output.WriteLine($"--- saved: set-by \"{setBy}\"");
            if (setBy is null || !Regex.IsMatch(setBy, @"^set by .+ on .+$")) violations.Add($"saved: expected a \"set by ... on ...\" line, it reads \"{setBy}\"");
            var held = await ClockAsync(baseUrl, "QWO");
            if (held != new Clock(60, 1440, "merge", "build")) violations.Add($"saved: the server holds {held}, expected 60, 1440, merge, build");

            // 4. A refused save shows the server's sentence beside the waits, keeps what was typed, and stays open.
            await harness.FillAsync(deadline, amountHard, "31");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the refusal beside the waits",
                "() => !!document.querySelector('.hatch-question-waits p.text-danger')");
            var refused = await ReadAsync(harness, deadline, section, "refused", phone, violations);
            if (refused.Error is null || !refused.Error.Contains("hardMinutes is between 1 and 43200", StringComparison.Ordinal))
                violations.Add($"refused: expected the server's sentence beside the waits, it reads \"{refused.Error}\"");
            Expect(violations, "refused amounts", refused.Amounts, ["1", "31"]);
            if (!await harness.IsVisibleAsync(deadline, dialog)) violations.Add("refused: the dialog closed");
            var kept = await ClockAsync(baseUrl, "QWO");
            if (kept != new Clock(60, 1440, "merge", "build")) violations.Add($"refused: the server holds {kept}, expected it unchanged");

            // 5. Clear both waits and save: nothing is set.
            await harness.FillAsync(deadline, amountEasy, "");
            await harness.FillAsync(deadline, amountHard, "");
            await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, dialog);
            var cleared = await ClockAsync(baseUrl, "QWO");
            if (cleared != new Clock(null, null, null, null)) violations.Add($"cleared: the server holds {cleared}, expected everything null");

            Assert.True(
                violations.Count == 0,
                $"The owner's question waits do not read out as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private async Task RunNonOwnerAsync(string name, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            AssertBundle();

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("seeding three projects nobody owns", () => SeedUnownedProjectsAsync(harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/projects");

            var violations = new List<string>();
            foreach (var (key, sentence, hasSetBy) in new[]
            {
                ("QWA", "An easy question waits 1 hour and a hard one 1 day, then the work is built.", true),
                ("QWB", "Questions wait for a person.", false),
                ("QWC", "An easy question waits 1 hour, then the work is built and merged. A hard one waits 1 day, then the work is built.", true),
            })
            {
                var dialog = DialogFor(key);
                await OpenDialogAsync(harness, deadline, key);
                var read = await ReadAsync(harness, deadline, dialog + " .hatch-question-waits", $"reader-{key}", phone: false, violations);
                output.WriteLine($"--- {key}: {string.Join(" | ", read.Paragraphs)}");

                if (!read.Paragraphs.Contains(sentence)) violations.Add($"{key}: expected the sentence \"{sentence}\", the section reads \"{string.Join(" | ", read.Paragraphs)}\"");
                var setBy = read.Paragraphs.FirstOrDefault(p => p.StartsWith("set by", StringComparison.Ordinal));
                if (hasSetBy && (setBy is null || !setBy.StartsWith($"set by {SetBy} on ", StringComparison.Ordinal)))
                    violations.Add($"{key}: expected \"set by {SetBy} on ...\", it reads \"{setBy}\"");
                if (!hasSetBy && setBy is not null) violations.Add($"{key}: nothing is set but a line reads \"{setBy}\"");
                if (read.Controls != 0) violations.Add($"{key}: the section has {read.Controls} control(s), expected none");

                await harness.ClickAsync(deadline, $"{dialog} button[aria-label=\"Close\"]");
                await harness.WaitForHiddenAsync(deadline, dialog);
            }

            Assert.True(
                violations.Count == 0,
                $"The question waits do not read out as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private static void AssertBundle() =>
        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

    private static void Expect(List<string> violations, string what, string[] actual, string[] expected)
    {
        if (!actual.SequenceEqual(expected))
            violations.Add($"{what}: expected [{string.Join(", ", expected)}], read [{string.Join(", ", actual)}]");
    }

    /// <summary>
    /// Reads the section in both themes, screenshotting each, and on the phone
    /// holds every control in it to 44px tall. Returns the light read.
    /// </summary>
    private async Task<Read> ReadAsync(E2eHarness harness, Deadline deadline, string section, string label, bool phone, List<string> violations)
    {
        Read? first = null;
        foreach (var theme in new[] { "light", "dark" })
        {
            await harness.EvaluateAsync<bool>(
                deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);
            await harness.EvaluateOnAsync<bool>(deadline, "scrolling the section into view", section, ScrollIntoViewScript);
            var el = await harness.EvaluateOnAsync<JsonElement>(deadline, $"reading the section in {theme}", section, ReadScript);
            var read = new Read(
                el.GetProperty("amounts").EnumerateArray().Select(a => a.GetString()!).ToArray(),
                el.GetProperty("placeholders").EnumerateArray().Select(a => a.GetString()!).ToArray(),
                el.GetProperty("units").EnumerateArray().Select(a => a.GetString()!).ToArray(),
                el.GetProperty("levels").EnumerateArray().Select(l => l.GetString()!).ToArray(),
                el.GetProperty("heights").EnumerateArray().Select(h => h.GetDouble()).ToArray(),
                el.GetProperty("error").ValueKind == JsonValueKind.Null ? null : el.GetProperty("error").GetString(),
                el.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString()!).ToArray(),
                el.GetProperty("controls").GetInt32());
            var path = await harness.ScreenshotAsync(deadline, $"question-waits-{label}-{theme}");
            output.WriteLine($"--- {label} {theme}: amounts [{string.Join(", ", read.Amounts)}] units [{string.Join(", ", read.Units)}] levels [{string.Join(" | ", read.Levels)}] error \"{read.Error}\" heights [{string.Join(", ", read.Heights)}] screenshot {path}");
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

    private sealed record Clock(int? Easy, int? Hard, string? Level, string? HardLevel);

    /// <summary>What the server holds for a project's question clock, read from the project list.</summary>
    private static async Task<Clock> ClockAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var projects = await http.GetFromJsonAsync<JsonElement>("/api/projects");
        var project = projects.EnumerateArray().First(p => p.GetProperty("key").GetString() == key);
        static int? Minutes(JsonElement p, string field) =>
            p.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        static string? Level(JsonElement p, string field) =>
            p.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new Clock(
            Minutes(project, "questionClockEasyMinutes"), Minutes(project, "questionClockHardMinutes"),
            Level(project, "questionClockLevel"), Level(project, "questionClockHardLevel"));
    }

    /// <summary>
    /// Three projects with no <c>ProjectMembers</c> row, so the caller owns none:
    /// <c>QWA</c> holds both waits at the one level build, with who and when, <c>QWB</c> none,
    /// and <c>QWC</c> an easy level of merge and a hard one of build.
    /// </summary>
    private static async Task SeedUnownedProjectsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        db.Projects.AddRange(
            new EfHatchProject
            {
                Key = "QWA",
                Name = "Waits set",
                CreatedAt = now,
                QuestionClockEasyMinutes = 60,
                QuestionClockHardMinutes = 1440,
                QuestionClockLevel = "build",
                QuestionClockBy = SetBy,
                QuestionClockAt = now,
            },
            new EfHatchProject { Key = "QWB", Name = "Nothing set", CreatedAt = now },
            new EfHatchProject
            {
                Key = "QWC",
                Name = "A level for each grade",
                CreatedAt = now,
                QuestionClockEasyMinutes = 60,
                QuestionClockHardMinutes = 1440,
                QuestionClockLevel = "merge",
                QuestionClockHardLevel = "build",
                QuestionClockBy = SetBy,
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
