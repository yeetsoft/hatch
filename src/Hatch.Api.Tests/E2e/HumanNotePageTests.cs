using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3965: the human note on the issue page, rendered and driven against the real host and the built bundle, the
/// same shape <see cref="HumanWorkTests"/> is. A human work ticket with no note shows the card and says nobody has
/// written what to do; its three fields are filled and each saves as it is left, keeping the others; a ticket with
/// a note that is not human work still shows it; a plain ticket shows no card. Run on both profiles, with a
/// screenshot of each state, and on the phone each field is at least 44px tall and nothing scrolls sideways.
/// </summary>
public class HumanNotePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Card = ".hatch-human-note";
    private const double Tolerance = 0.5;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNote_IsShownFilledAndSaved_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "HumanNote", phone: false);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheNote_IsShownFilledAndSaved_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "HumanNotePhone", phone: true);
    }

    private async Task RunAsync(DeviceProfile? profile, string name, bool phone)
    {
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
            var (bare, noted, agent, plain) = await deadline.BoundAsync("filing the issues", () => SeedAsync(baseUrl, harness.Services));

            // 1. A human work ticket with no note: the card is there, and says nobody has written what to do.
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{bare}");
            await harness.WaitForVisibleAsync(deadline, Card);
            Assert.Contains("Nobody has written what to do", await TextAsync(harness, deadline));
            Assert.Equal(["", "", ""], await ValuesAsync(harness, deadline));
            var empty = await MeasureAsync(harness, deadline);
            output.WriteLine($"{name} empty: {empty}");
            AssertFits(empty, phone, $"{name} empty");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{name}-1-empty")}");

            // 2. Each part saves as it is left, keeping the others.
            await harness.FillAsync(deadline, $"{Card} input[type=text] >> nth=0", "Write to the landlord\nasking for  leave.");
            await harness.PressKeyAsync(deadline, "Tab");
            await WaitForNoteAsync(baseUrl, bare, n => n.Do == "Write to the landlord asking for leave.");

            await harness.FillAsync(deadline, $"{Card} input[type=number]", "25");
            await harness.PressKeyAsync(deadline, "Tab");
            await WaitForNoteAsync(baseUrl, bare, n => n.Minutes == 25);

            await harness.FillAsync(deadline, $"{Card} input[type=text] >> nth=1", "Letters asking for written leave");
            await harness.PressKeyAsync(deadline, "Tab");
            var saved = await WaitForNoteAsync(baseUrl, bare, n => n.With == "Letters asking for written leave");
            Assert.Equal(new HumanNoteDto("Write to the landlord asking for leave.", 25, "Letters asking for written leave"), saved);

            await harness.WaitForFunctionAsync(
                deadline, "waiting for the sentence to be drawn",
                "(sel) => !document.querySelector(sel).innerText.includes('Nobody has written what to do')", Card);
            Assert.Equal(["Write to the landlord asking for leave.", "25", "Letters asking for written leave"], await ValuesAsync(harness, deadline));
            var filled = await MeasureAsync(harness, deadline);
            output.WriteLine($"{name} filled: {filled}");
            AssertFits(filled, phone, $"{name} filled");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{name}-2-filled")}");

            // 3. The history says each change, and never prints an object.
            await harness.ClickAsync(deadline, "summary.hatch-section-title:has-text(\"History\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the history to say the note changed",
                "() => [...document.querySelectorAll('.hatch-event')].filter((e) => e.textContent.includes('human note changed')).length >= 3");
            var history = await harness.EvaluateAsync<string>(
                deadline, "reading the history",
                "() => [...document.querySelectorAll('.hatch-event')].map((e) => e.textContent).join(' | ')");
            output.WriteLine(history);
            Assert.DoesNotContain("[object Object]", history);
            Assert.Contains("Letters asking for written leave", history);

            // 4. A ticket that is not human work but carries a note still shows it, and a plain ticket shows none.
            await harness.GoToAsync(deadline, $"/issues/{agent}");
            await harness.WaitForVisibleAsync(deadline, Card);
            Assert.Equal(["Ring the bank.", "10", ""], await ValuesAsync(harness, deadline));
            Assert.DoesNotContain("Nobody has written what to do", await TextAsync(harness, deadline));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{name}-3-not-human")}");

            await harness.GoToAsync(deadline, $"/issues/{plain}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-status-bar");
            Assert.Equal(0, await harness.EvaluateAsync<int>(deadline, "counting cards", "(sel) => document.querySelectorAll(sel).length", Card));

            // 5. A ticket filed with its note shows it.
            await harness.GoToAsync(deadline, $"/issues/{noted}");
            await harness.WaitForVisibleAsync(deadline, Card);
            Assert.Equal(["Write the letter.", "20", "Letters"], await ValuesAsync(harness, deadline));
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{name}-4-filed-with-note")}");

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

    private static Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector = Card) =>
        harness.EvaluateAsync<string>(deadline, "reading the card", "(sel) => document.querySelector(sel).innerText", selector);

    /// <summary>The three boxes' values, in the order the card draws them: what to do, minutes, done with.</summary>
    private static Task<string[]> ValuesAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string[]>(
            deadline, "reading the boxes",
            "(sel) => [...document.querySelectorAll(sel + ' input')].map((el) => el.value)", Card);

    private const string MeasureScript = """
        (sel) => {
          const card = document.querySelector(sel);
          const inputs = [...card.querySelectorAll('input')];
          return {
            innerWidth: window.innerWidth,
            docScrollWidth: document.documentElement.scrollWidth,
            cardRight: card.getBoundingClientRect().right,
            inputs: inputs.length,
            heights: inputs.map((el) => el.getBoundingClientRect().height),
            lefts: inputs.map((el) => el.getBoundingClientRect().left),
            tops: inputs.map((el) => el.getBoundingClientRect().top),
          };
        }
        """;

    private static Task<JsonElement> MeasureAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "measuring the card", MeasureScript, Card);

    /// <summary>Nothing scrolls sideways, there are three boxes, and on a phone each is at least 44px tall and they stand one to a row.</summary>
    private static void AssertFits(JsonElement m, bool phone, string at)
    {
        Assert.Equal(3, m.GetProperty("inputs").GetInt32());
        Assert.True(m.GetProperty("docScrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"{at}: the document scrolls sideways: {m}");
        Assert.True(m.GetProperty("cardRight").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"{at}: the card runs off the screen: {m}");
        if (!phone) return;

        foreach (var height in m.GetProperty("heights").EnumerateArray())
            Assert.True(height.GetDouble() >= 44 - Tolerance, $"{at}: a field is under 44px tall: {m}");

        var tops = m.GetProperty("tops").EnumerateArray().Select(t => t.GetDouble()).ToList();
        Assert.True(tops[0] < tops[1] && tops[1] < tops[2], $"{at}: the fields do not stand one to a row: {m}");
    }

    private static async Task<HumanNoteDto> WaitForNoteAsync(string baseUrl, string key, Func<HumanNoteDto, bool> done)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        for (var i = 0; i < 60; i++)
        {
            var issue = await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web);
            if (issue?.HumanNote is { } note && done(note)) return note;
            await Task.Delay(250);
        }

        throw new Xunit.Sdk.XunitException($"{key}'s note never reached the state the case waited for");
    }

    /// <summary>
    /// A human work ticket with no note, one filed with its note, an agent ticket that carries a note, and a plain
    /// one, with a column so the page draws. Returns their keys.
    /// </summary>
    private static async Task<(string Bare, string Noted, string Agent, string Plain)> SeedAsync(string baseUrl, IServiceProvider services)
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.Statuses.Add(new EfHatchStatus { Name = "todo", SortOrder = 10, Color = "#e8eaed" });
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("HNT", "E2E"));

        var bare = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Letter to the landlord", null, null, null, null, HumanWork: HumanWorkValues.Human));
        var noted = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues",
            new(project.Id, "task", "Letter to the council", null, null, null, null, HumanWork: HumanWorkValues.Human,
                HumanNote: new HumanNoteDto("Write the letter.", 20, "Letters")));
        var agent = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues",
            new(project.Id, "task", "Ring the bank", null, null, null, null, HumanNote: new HumanNoteDto("Ring the bank.", 10, null)));
        var plain = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "task", "Nothing to say", null, null, null, null));

        return (bare.Key, noted.Key, agent.Key, plain.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
