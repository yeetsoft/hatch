using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The feed controls in the owner's project dialog, rendered in headless
/// Chromium at 1280x800 against the real API serving the built bundle. The other
/// controls are disabled until a floor is typed; there is a tick box for every
/// column that is neither terminal nor deferred; with none ticked the dialog
/// suggests the columns between the first column and the first work-in-progress
/// one, and "Tick them" ticks exactly those; and the line about waiting in review
/// follows the floor and the no-code box. No column is named here: every name is
/// read from the board the host serves. Nothing is saved.
/// </summary>
public class ProjectDialogFeedTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ProjectsPath = "/projects";

    private const string CloseLabel = "A no-code declaration closes the ticket";

    private const string Wording = "Each brainstorm will wait in review";

    /// <summary>Whether the batch size box, the daily limit box, the brief box and the columns fieldset are disabled, in that order.</summary>
    private const string DisabledScript =
        "(dialog) => { const label = (t) => Array.from(dialog.querySelectorAll('label')).find(l => l.textContent.includes(t)); const legend = Array.from(dialog.querySelectorAll('legend')).find(l => l.textContent.includes('Columns the feed counts')); return [label('Asks for').querySelector('input').disabled, label('At most').querySelector('input').disabled, dialog.querySelector('textarea[maxlength=\"4000\"]').disabled, legend.parentElement.disabled].join(','); }";

    /// <summary>The tick boxes' labels in board order, then those ticked, then the suggestion's text, separated by a bar.</summary>
    private const string ColumnsScript =
        "(dialog) => { const legend = Array.from(dialog.querySelectorAll('legend')).find(l => l.textContent.includes('Columns the feed counts')); const boxes = Array.from(legend.parentElement.querySelectorAll('input[type=checkbox]')); const name = (b) => b.closest('label').textContent.trim(); const hint = Array.from(dialog.querySelectorAll('p.hatch-section-hint')).find(p => p.textContent.includes('Suggested columns')); return [boxes.map(name).join(','), boxes.filter(b => b.checked).map(name).join(','), hint ? hint.textContent.replace('Tick them', '').trim() : ''].join('|'); }";

    private const string LineScript =
        "(dialog, wording) => Array.from(dialog.querySelectorAll('p.hatch-section-hint')).filter(p => p.textContent.includes(wording)).length";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheOwnersDialog_ShowsTheFeedControls_AndSuggestsTheColumnsBetweenTheFirstAndTheFirstWip()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("ProjectDialogFeed");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing a project", () => FileOwnedProjectAsync(baseUrl, "FDD"));
            var board = await deadline.BoundAsync("reading the board's columns", () => ReadBoardAsync(baseUrl));

            var choices = board.Where(c => !c.IsDeferred && !c.IsTerminal).OrderBy(c => c.SortOrder).ToList();
            var suggested = Suggest(board);
            output.WriteLine($"choices: {string.Join(", ", choices.Select(c => c.Name))}; suggested: {string.Join(", ", suggested)}");

            await harness.OpenAsync(deadline, baseUrl, ProjectsPath);

            var dialog = "[role=dialog]:has(h3:text-is(\"Edit FDD\"))";
            await harness.ClickAsync(deadline, "tr:has(code:text-is(\"FDD\")) button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, dialog);

            var floorBox = $"{dialog} label:has-text(\"Keeps at least\") input";
            var closeBox = $"{dialog} label:has(input[type=checkbox]):text-is(\"{CloseLabel}\") input[type=checkbox]";
            var violations = new List<string>();

            // 1. A blank floor: everything else is disabled, and nothing is suggested.
            var disabled = await harness.EvaluateOnAsync<string>(deadline, "reading what is disabled", dialog, DisabledScript);
            await ShotAsync(harness, deadline, dialog, "blank-floor");
            if (disabled != "true,true,true,true")
                violations.Add($"blank floor: expected the four other controls disabled, read {disabled}");
            var columns = (await harness.EvaluateOnAsync<string>(deadline, "reading the columns", dialog, ColumnsScript)).Split('|');
            if (columns[0] != string.Join(",", choices.Select(c => c.Name)))
                violations.Add($"tick boxes: expected [{string.Join(", ", choices.Select(c => c.Name))}], read [{columns[0]}]");
            if (columns[1] != "")
                violations.Add($"a fresh project has ticked columns: [{columns[1]}]");
            if (columns[2] != "")
                violations.Add($"blank floor: a suggestion is shown: \"{columns[2]}\"");
            await ExpectLineAsync(harness, deadline, dialog, "blank floor", shown: false, violations);

            // 2. A floor typed: the controls wake, the suggestion names the columns, the line appears.
            await ClickAndTypeAsync(harness, deadline, floorBox, "5");
            disabled = await harness.EvaluateOnAsync<string>(deadline, "reading what is disabled", dialog, DisabledScript);
            if (disabled != "false,false,false,false")
                violations.Add($"floor 5: expected the four other controls enabled, read {disabled}");
            columns = (await harness.EvaluateOnAsync<string>(deadline, "reading the columns", dialog, ColumnsScript)).Split('|');
            var expectedHint = suggested.Count == 0 ? "" : $"Suggested columns: {string.Join(", ", suggested)}.";
            if (columns[2] != expectedHint)
                violations.Add($"floor 5, none ticked: expected the suggestion \"{expectedHint}\", read \"{columns[2]}\"");
            await ExpectLineAsync(harness, deadline, dialog, "floor 5, setting off", shown: true, violations);
            await ShotAsync(harness, deadline, dialog, "floor-5-none-ticked");

            // 3. Tick them: exactly the suggested columns are ticked, and the suggestion goes.
            if (suggested.Count > 0)
            {
                await harness.ClickAsync(deadline, $"{dialog} button:text-is(\"Tick them\")");
                columns = (await harness.EvaluateOnAsync<string>(deadline, "reading the columns", dialog, ColumnsScript)).Split('|');
                var ticked = columns[1] == "" ? [] : columns[1].Split(',');
                if (!ticked.OrderBy(n => n).SequenceEqual(suggested.OrderBy(n => n)))
                    violations.Add($"Tick them: expected [{string.Join(", ", suggested)}] ticked, read [{columns[1]}]");
                if (columns[2] != "")
                    violations.Add($"Tick them: the suggestion is still shown: \"{columns[2]}\"");
                await ShotAsync(harness, deadline, dialog, "ticked");
            }

            // 4. The no-code box takes the line away, and unticking brings it back.
            await harness.ClickAsync(deadline, closeBox);
            await ExpectLineAsync(harness, deadline, dialog, "floor 5, setting ticked", shown: false, violations);
            await harness.ClickAsync(deadline, closeBox);
            await ExpectLineAsync(harness, deadline, dialog, "floor 5, setting unticked again", shown: true, violations);

            // 5. Blanking the floor takes it away again and disables the rest.
            await ClickAndTypeAsync(harness, deadline, floorBox, "");
            await ExpectLineAsync(harness, deadline, dialog, "floor blanked", shown: false, violations);
            disabled = await harness.EvaluateOnAsync<string>(deadline, "reading what is disabled", dialog, DisabledScript);
            if (disabled != "true,true,true,true")
                violations.Add($"floor blanked: expected the four other controls disabled, read {disabled}");

            Assert.True(
                violations.Count == 0,
                $"The feed controls are not as asked ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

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

    private sealed record Column(int Id, string Name, int SortOrder, bool IsTerminal, bool IsDeferred, bool IsWip);

    /// <summary>The board's columns as the API serves them.</summary>
    private static async Task<List<Column>> ReadBoardAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var json = await http.GetStringAsync("/api/statuses");
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray()
            .Select(e => new Column(
                e.GetProperty("id").GetInt32(),
                e.GetProperty("name").GetString()!,
                e.GetProperty("sortOrder").GetInt32(),
                e.GetProperty("isTerminal").GetBoolean(),
                e.GetProperty("isDeferred").GetBoolean(),
                e.GetProperty("isWip").GetBoolean()))
            .ToList();
    }

    /// <summary>The board's columns right of the first drawn column and left of the first work-in-progress one, terminal ones left out.</summary>
    private static List<string> Suggest(List<Column> board)
    {
        var drawn = board.Where(c => !c.IsDeferred).OrderBy(c => c.SortOrder).ToList();
        var firstWip = drawn.FindIndex(1, c => c.IsWip && !c.IsTerminal);
        if (firstWip < 0)
            return [];
        return drawn.Skip(1).Take(firstWip - 1).Where(c => !c.IsTerminal).Select(c => c.Name).ToList();
    }

    /// <summary>Replaces what the box holds with <paramref name="text"/>, firing the events a person's typing would.</summary>
    private static async Task ClickAndTypeAsync(E2eHarness harness, Deadline deadline, string box, string text)
    {
        await harness.ClickAsync(deadline, box);
        await harness.SelectAllAsync(deadline);
        if (text == "")
            await harness.PressKeyAsync(deadline, "Delete");
        else
            await harness.InsertTextAsync(deadline, text);
    }

    private async Task ExpectLineAsync(
        E2eHarness harness, Deadline deadline, string dialog, string state, bool shown, List<string> violations)
    {
        var count = await harness.EvaluateOnAsync<int>(deadline, $"reading the line, {state}", dialog, LineScript, Wording);
        output.WriteLine($"--- {state}: {count} line(s)");
        if (shown && count != 1)
            violations.Add($"{state}: expected the waiting line once, found {count}");
        if (!shown && count != 0)
            violations.Add($"{state}: expected no waiting line, found {count}");
    }

    private async Task ShotAsync(E2eHarness harness, Deadline deadline, string dialog, string label)
    {
        await harness.EvaluateOnAsync<bool>(
            deadline, "scrolling the feed controls into view", $"{dialog} label:has-text(\"Keeps at least\")",
            "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
        var path = await harness.ScreenshotAsync(deadline, $"feed-{label}");
        output.WriteLine($"screenshot {path}");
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
