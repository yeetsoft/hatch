using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3517's acceptance, rendered: a board opened before a deploy asks for the editor's chunk and the new copy no
/// longer has it. With nothing unsaved on the page it reloads once and the diff shows; with text typed into the
/// description editor it does not reload, and says a newer Hatch is running. The chunk is the one the page was
/// built with, answered 404 the first time it is asked for.
/// </summary>
public class BoardRidesOutDeployTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string MonacoChunk = "**/assets/monaco-*.js";
    private const string ReloadedAt = "() => sessionStorage.getItem('hatch.deploy-reload-at')";
    private const string OverriddenRow = "tbody tr:has-text(\"own wording\") .hatch-playbook-row-open";
    private const string DiffEditor = ".hatch-playbook-prompt-diff .monaco-diff-editor";
    private const string Notice = ".hatch-newer-hatch-notice";
    private const string DescriptionBox = "textarea[aria-label=\"Description\"]";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AChunkThatIsGone_ReloadsThePageOnce_AndTheDiffShows()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardRidesOutDeployReload");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("overriding a playbook's wording", () => OverrideAPromptAsync(baseUrl));

            var chunkRequests = 0;
            var loads = 0;
            await harness.OpenAsync(deadline, baseUrl, "/playbooks", context => CountingLoads(context, () => Interlocked.Increment(ref loads)).RouteAsync(MonacoChunk, async route =>
            {
                // The first ask is the old tab's, for a file the new copy does not have. Later ones meet the real host.
                if (Interlocked.Increment(ref chunkRequests) == 1)
                    await route.FulfillAsync(new() { Status = 404, ContentType = "text/plain", Body = "gone" });
                else
                    await route.ContinueAsync();
            }));

            await harness.WaitForVisibleAsync(deadline, OverriddenRow);
            Assert.Null(await harness.EvaluateAsync<string?>(deadline, "reading the reload mark", ReloadedAt));

            // Opening the row mounts the editor, which asks for the chunk and is told it is gone.
            await harness.ClickAsync(deadline, OverriddenRow);

            // The page reloads once: the mark is set, and the page comes back with its rows.
            await harness.WaitForFunctionAsync(deadline, "waiting for the one reload", $"() => ({ReloadedAt})() !== null");
            await harness.WaitForVisibleAsync(deadline, OverriddenRow);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "deploy-reloaded"));

            // The dialog went with the old page; opening it again asks for the chunk, and the host has it.
            await harness.ClickAsync(deadline, OverriddenRow);
            await harness.WaitForVisibleAsync(deadline, DiffEditor);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "deploy-diff-shows"));

            Assert.Equal(2, loads);
            Assert.Equal(2, chunkRequests);
            Assert.False(await harness.IsVisibleAsync(deadline, Notice));
            output.WriteLine($"page loads: {loads}; chunk asked for {chunkRequests} times; desktop profile");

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

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AChunkThatIsGone_WithTextTyped_DoesNotReload_AndOffersTheReload()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("BoardRidesOutDeployHeld");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var key = await deadline.BoundAsync("filing an issue", () => FileAnIssueAsync(baseUrl));

            // Held until the case has typed, so the answer lands on a page that holds text.
            var asked = new TaskCompletionSource();
            var typed = new TaskCompletionSource();
            var chunkRequests = 0;
            var loads = 0;
            await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}", context => CountingLoads(context, () => Interlocked.Increment(ref loads)).RouteAsync(MonacoChunk, async route =>
            {
                Interlocked.Increment(ref chunkRequests);
                asked.TrySetResult();
                await typed.Task;
                await route.FulfillAsync(new() { Status = 404, ContentType = "text/plain", Body = "gone" });
            }));

            var edit = "details:has-text(\"Saved words.\") .hatch-section-actions button:text-is(\"Edit\")";
            await harness.WaitForVisibleAsync(deadline, edit);
            await harness.ClickAsync(deadline, edit);
            await deadline.BoundAsync("waiting for the chunk request", () => asked.Task);
            await harness.WaitForVisibleAsync(deadline, DescriptionBox);

            await harness.ClickAsync(deadline, DescriptionBox);
            await harness.InsertTextAsync(deadline, "Words that are not saved yet.");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "deploy-typed"));
            typed.SetResult();

            await harness.WaitForVisibleAsync(deadline, Notice);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "deploy-offer"));

            var notice = (await harness.Page!.Locator(Notice).InnerTextAsync()).Trim();
            Assert.Contains("A newer Hatch is running", notice);
            Assert.Equal(1, loads);
            Assert.Null(await harness.EvaluateAsync<string?>(deadline, "reading the reload mark", ReloadedAt));
            Assert.Equal("Saved words.Words that are not saved yet.",
                await harness.EvaluateOnAsync<string>(deadline, "reading the box", DescriptionBox, "(el) => el.value"));
            Assert.Equal(1, chunkRequests);
            output.WriteLine($"page loads: {loads}; notice: {notice}; desktop profile");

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

    /// <summary>Gives one prescribed playbook wording of the operator's own, so its edit dialog shows the diff.</summary>
    private static async Task OverrideAPromptAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        // The board refuses a playbook write from anything but a browser, which is told by this header.
        http.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");
        var playbooks = await http.GetFromJsonAsync<JsonElement>("/api/playbooks", Web);
        var row = playbooks.EnumerateArray().First(p => p.GetProperty("defaultPrompt").ValueKind == JsonValueKind.String);
        var id = row.GetProperty("id").GetInt32();
        using var response = await http.PatchAsJsonAsync($"/api/playbooks/{id}", new { prompt = "The operator's own wording, not the prescribed text." }, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"PATCH /api/playbooks/{id} answered {(int)response.StatusCode}: {text}");
    }

    private static async Task<string> FileAnIssueAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        using var made = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("RDA", "Rides out"), Web);
        var project = JsonSerializer.Deserialize<JsonElement>(await made.Content.ReadAsStringAsync(), Web);
        Assert.True(made.IsSuccessStatusCode, $"POST /api/projects answered {(int)made.StatusCode}");

        using var filed = await http.PostAsJsonAsync(
            "/api/issues",
            new { projectId = project.GetProperty("id").GetInt32(), type = "epic", title = "A ticket to edit", description = "Saved words." },
            Web);
        var text = await filed.Content.ReadAsStringAsync();
        Assert.True(filed.IsSuccessStatusCode, $"POST /api/issues answered {(int)filed.StatusCode}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text, Web).GetProperty("key").GetString()!;
    }

    /// <summary>
    /// Calls <paramref name="count"/> for each load of the page itself, the first included. A request is
    /// counted as it is made; the event for a finished navigation can arrive after the case has gone on, and then
    /// the first load was counted as a reload.
    /// </summary>
    private static IBrowserContext CountingLoads(IBrowserContext context, Action count)
    {
        context.Request += (_, request) =>
        {
            if (request.IsNavigationRequest) count();
        };
        return context;
    }
}
