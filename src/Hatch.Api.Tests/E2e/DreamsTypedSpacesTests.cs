using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3365's acceptance, rendered: the Dreams page's box keeps every space a
/// person types, however long they pause. The address and the request carry the
/// text trimmed, a space at either end writes nothing, and folding the list
/// empties a box that holds only spaces.
///
/// <para>Each case types key by key and waits a second between halves, which
/// is longer than the page's 300 ms wait. <c>FillAsync</c> alone sets the whole
/// value at once and never shows the fault. Run at the desktop viewport in
/// Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class DreamsTypedSpacesTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Longer than the page's 300 ms wait after the last keystroke.</summary>
    private const int PauseMs = 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string SearchBox = "input[aria-label=\"Search dreams\"]";
    private const string Toggle = ".hatch-dream-history-toggle";

    private const string MergeTrain = "Merge train notes";
    private const string Timetable = "Train timetable";
    private const string Unrelated = "Unrelated thought";

    private static readonly string[] Filed = [MergeTrain, Timetable, Unrelated];

    /// <summary>One moment's look: the box's value, the address, <c>q</c> from it, and the drawn dreams' text.</summary>
    private const string ReadScript = """
        () => ({
          box: document.querySelector('input[aria-label="Search dreams"]').value,
          search: location.search,
          q: new URLSearchParams(location.search).get('q'),
          rows: [...document.querySelectorAll('.hatch-dream')].map((e) => e.textContent).sort(),
        })
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Dreams_KeepTypedSpacesAtTheDesktopProfile() => RunAsync("DreamsTypedSpacesDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Dreams_KeepTypedSpacesAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("DreamsTypedSpacesPhone", "phone", DeviceProfile.IPhone14Pro);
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
            await deadline.BoundAsync("filing three dreams", () => FileAsync(baseUrl));

            await OpenListAsync(harness, deadline, baseUrl);

            // 1. A trailing space typed with the text survives the pause: the page's own write of q trimmed
            // must not come back over the box. The address holds q trimmed.
            await TypeAsync(harness, deadline, "merge ");
            await WaitForAddressQueryAsync(harness, deadline, "merge");
            await WaitForRowsAsync(harness, deadline, [MergeTrain]);
            await Task.Delay(PauseMs);
            var trailing = await ReadAsync(harness, deadline, "trailing-space", profileName);
            Assert.Equal("merge ", trailing.GetProperty("box").GetString());
            Assert.Equal("merge", trailing.GetProperty("q").GetString());
            Assert.Equal("?q=merge&open=true", trailing.GetProperty("search").GetString());
            Assert.Equal([MergeTrain], Rows(trailing));

            // ...and the rest of the query joins on to it, with the space between.
            await TypeAsync(harness, deadline, "train");
            await WaitForAddressQueryAsync(harness, deadline, "merge train");
            await WaitForRowsAsync(harness, deadline, [MergeTrain, Timetable]);
            await Task.Delay(PauseMs);
            var whole = await ReadAsync(harness, deadline, "whole-query", profileName);
            Assert.Equal("merge train", whole.GetProperty("box").GetString());
            Assert.Equal("merge train", whole.GetProperty("q").GetString());
            Assert.Equal([MergeTrain, Timetable], Rows(whole));

            // 4. A space at the end of the box writes nothing to the address and changes no row.
            await TypeAsync(harness, deadline, " ");
            await Task.Delay(PauseMs);
            var spaced = await ReadAsync(harness, deadline, "space-after-query", profileName);
            Assert.Equal("merge train ", spaced.GetProperty("box").GetString());
            Assert.Equal(whole.GetProperty("search").GetString(), spaced.GetProperty("search").GetString());
            Assert.Equal(Rows(whole), Rows(spaced));

            // 2. A leading space survives the pause; the rows are the word's.
            await OpenListAsync(harness, deadline, baseUrl);
            await TypeAsync(harness, deadline, " ");
            await TypeAsync(harness, deadline, "merge");
            await WaitForAddressQueryAsync(harness, deadline, "merge");
            await WaitForRowsAsync(harness, deadline, [MergeTrain]);
            await Task.Delay(PauseMs);
            var leading = await ReadAsync(harness, deadline, "leading-space", profileName);
            Assert.Equal(" merge", leading.GetProperty("box").GetString());
            Assert.Equal("merge", leading.GetProperty("q").GetString());
            Assert.Equal([MergeTrain], Rows(leading));

            // 6. Spaces alone write nothing. Folding the list empties the box, and opening it again shows it empty.
            await OpenListAsync(harness, deadline, baseUrl);
            await TypeAsync(harness, deadline, "   ");
            await Task.Delay(PauseMs);
            var spaces = await ReadAsync(harness, deadline, "spaces-only", profileName);
            Assert.Equal("   ", spaces.GetProperty("box").GetString());
            Assert.Equal("?open=true", spaces.GetProperty("search").GetString());
            Assert.Equal(Filed.OrderBy(b => b, StringComparer.Ordinal).ToArray(), Rows(spaces));

            await harness.ClickAsync(deadline, Toggle);
            await harness.WaitForHiddenAsync(deadline, SearchBox);
            await harness.ClickAsync(deadline, Toggle);
            await harness.WaitForVisibleAsync(deadline, SearchBox);
            var reopened = await ReadAsync(harness, deadline, "spaces-reopened", profileName);
            Assert.Equal("", reopened.GetProperty("box").GetString());
            Assert.Equal("?open=true", reopened.GetProperty("search").GetString());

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

    /// <summary>Opens the page afresh with its list open, an empty box, and every dream drawn.</summary>
    private static async Task OpenListAsync(E2eHarness harness, Deadline deadline, string baseUrl)
    {
        await harness.OpenAsync(deadline, baseUrl, "/dreams?open=true");
        await harness.WaitForVisibleAsync(deadline, SearchBox);
        foreach (var body in Filed) await harness.WaitForVisibleAsync(deadline, $".hatch-dream:has-text(\"{body}\")");
    }

    /// <summary>Types <paramref name="text"/> key by key at the end of the box, the way a person does, so the page sees each keystroke.</summary>
    private static async Task TypeAsync(E2eHarness harness, Deadline deadline, string text)
    {
        var box = harness.Page!.Locator(SearchBox);
        await deadline.BoundAsync($"focusing the box to type \"{text}\"", async () =>
        {
            await box.FocusAsync();
            await harness.Page!.Keyboard.PressAsync("End");
        });
        await deadline.BoundAsync($"typing \"{text}\"", () => box.PressSequentiallyAsync(text));
    }

    private static Task WaitForAddressQueryAsync(E2eHarness harness, Deadline deadline, string q) =>
        harness.WaitForFunctionAsync(
            deadline,
            $"waiting for q={q} in the address",
            "(q) => new URLSearchParams(location.search).get('q') === q",
            q);

    /// <summary>Waits until exactly these dreams are drawn.</summary>
    private static Task WaitForRowsAsync(E2eHarness harness, Deadline deadline, string[] bodies) =>
        harness.WaitForFunctionAsync(
            deadline,
            $"waiting for the rows to be {string.Join(" and ", bodies)}",
            "(want) => { const rows = [...document.querySelectorAll('.hatch-dream')]; return rows.length === want.length && want.every((b) => rows.some((r) => r.textContent.includes(b))); }",
            bodies);

    /// <summary>The drawn dreams, each reduced to the filed body it contains, in a fixed order.</summary>
    private static string[] Rows(JsonElement read) =>
        read.GetProperty("rows").EnumerateArray()
            .Select(e => Filed.Single(b => e.GetString()!.Contains(b)))
            .OrderBy(b => b, StringComparer.Ordinal)
            .ToArray();

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string label, string profileName)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the {label} look", ReadScript);
        output.WriteLine($"{profileName} {label}: {read}");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{profileName}")}");
        return read;
    }

    /// <summary>Three dreams, filed with the wall off.</summary>
    private static async Task FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        foreach (var body in Filed)
        {
            using var response = await http.PostAsJsonAsync("/api/dreams", new DreamCreateRequest(body, null, null), Web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST /api/dreams answered {(int)response.StatusCode}: {text}");
        }
    }
}
