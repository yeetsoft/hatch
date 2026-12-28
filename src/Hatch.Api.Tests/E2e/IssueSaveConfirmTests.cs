using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3793, rendered: a save on the issue page draws the server's answer as soon as the write
/// answers, and does not wait for the rest of the page to be read again.
///
/// <para>Every request but a write is held at the browser, so a read the page waited on would
/// stall the draw and the case would time out. The writes, a priority press and a change of the
/// ready date, each have to draw their saved value while the board and the other reads are still
/// held, and a save must send nothing but its write before it answers.</para>
///
/// <para>The second case has the server refuse the priority write: the control stays at the value
/// the issue still holds and the error line carries the server's own sentence.</para>
/// </summary>
public class IssueSaveConfirmTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Pill = ".hatch-status-bar button.hatch-priority-pill-press";

    private const string Band = ".hatch-priority-band";

    private const string Refusal = "A priority change is not allowed on this ticket right now.";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASave_DrawsAtOnce_AtTheDesktopProfile() => HeldReadsAsync("IssueSaveConfirmDesktop", "desktop", null);

    /// <summary>The phone, emulated in Chromium: the case that still runs where WebKit does not open a page.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ASave_DrawsAtOnce_AtThePhoneProfileInChromium() =>
        HeldReadsAsync("IssueSaveConfirmPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedSave_KeepsTheValueAndSaysWhy_AtTheDesktopProfile() => RefusedAsync("IssueSaveRefusedDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedSave_KeepsTheValueAndSaysWhy_AtThePhoneProfileInChromium() =>
        RefusedAsync("IssueSaveRefusedPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

    private async Task HeldReadsAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var (baseUrl, key) = await OpenAsync(harness, deadline, profile);
            await harness.WaitForVisibleAsync(deadline, Pill);
            // The pill draws from the issue's own read, before the rest of the page has been read (HA-3795): wait for
            // those reads to settle, or one still on its way would be counted among the save's.
            await deadline.BoundAsync("waiting for the page's own reads to settle", () => harness.Page!.WaitForLoadStateAsync(LoadState.NetworkIdle));

            // Everything the page asks for from here on, in the order it was asked, with the writes'
            // own answers marked in the same list: what stands before a mark was sent before that write answered.
            var seen = new List<string>();
            var page = harness.Page!;
            await page.Context.RouteAsync("**/api/**", async route =>
            {
                var request = route.Request;
                var path = new Uri(request.Url).AbsolutePath;
                // The page posts its own log lines on a timer, which is neither a read nor part of a save.
                if (path == "/api/ui-logs")
                {
                    await route.ContinueAsync();
                    return;
                }

                lock (seen) seen.Add($"{request.Method} {path}");
                if (request.Method is "PUT" or "PATCH")
                {
                    await route.ContinueAsync();
                    return;
                }

                await gate.Task;
                try { await route.ContinueAsync(); }
                catch (PlaywrightException) { /* the page went away while this was held */ }
            });
            page.Response += (_, response) =>
            {
                if (response.Request.Method is "PUT" or "PATCH")
                    lock (seen) seen.Add($"answered {response.Request.Method} {new Uri(response.Url).AbsolutePath}");
            };

            // ---- A priority press ----------------------------------------------------
            // Counted from the press, once the page has stopped asking: on a busy machine one of the page's own reads
            // can start after the network went quiet above, and that read is not the save's.
            await harness.ClickAsync(deadline, Pill);
            await harness.WaitForVisibleAsync(deadline, Band);
            var pressed = await QuietAsync(deadline, seen);
            await harness.ClickAsync(deadline, $"{Band} .hatch-priority-step:text-is(\"Low\")");
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the pill to say Low while the reads are held",
                "() => (document.querySelector('.hatch-status-bar button.hatch-priority-pill-press')?.getAttribute('aria-label') ?? '').startsWith('Priority: Low')");
            output.WriteLine($"{profileName} after the priority draw: {string.Join(" | ", Snapshot(seen))}");
            AssertNothingReadBeforeTheAnswer(seen, $"PUT /api/issues/{key}/priority", after: pressed);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"priority-drawn-{profileName}")}");

            // ---- The ready date -------------------------------------------------------
            await harness.ClickAsync(deadline, ".hatch-section-head:has(h2:text-is(\"Details\")) button");
            var ready = page.Locator("[role=group][aria-label=Ready] input[type=date]");
            await deadline.BoundAsync("waiting for the Ready date", () => ready.WaitForAsync(new() { State = WaitForSelectorState.Visible }));
            var before = await QuietAsync(deadline, seen);
            await deadline.BoundAsync("filling the Ready date", () => ready.FillAsync("2027-01-05"));
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the Ready date to read back while the reads are held",
                "() => { const t = document.querySelector('.hatch-moment-readback')?.textContent ?? ''; return t.includes('Tuesday') && t.includes('2027'); }");
            output.WriteLine($"{profileName} after the date draw: {string.Join(" | ", Snapshot(seen).Skip(before))}");
            AssertNothingReadBeforeTheAnswer(seen, $"PATCH /api/issues/{key}", after: before);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ready-drawn-{profileName}")}");

            // What is under the issue is read for the page, and once: the second save found the first
            // refresh still out and left it to run again, instead of sending a second. The whole
            // board is never read (HA-3806).
            Assert.DoesNotContain("GET /api/board", Snapshot(seen));
            var subtrees = Snapshot(seen).Count(s => s == "GET /api/issues");
            Assert.Equal(1, subtrees);

            // ---- Let the held reads go: the page still shows both values ----------------
            gate.SetResult();
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the held reads to land",
                "() => !!document.querySelector('.hatch-status-bar button.hatch-priority-pill-press')");
            await Task.Delay(1500);
            var read = await harness.EvaluateAsync<JsonElement>(
                deadline,
                "reading the page after the reads landed",
                "() => ({ pill: document.querySelector('.hatch-status-bar button.hatch-priority-pill-press')?.getAttribute('aria-label') ?? '', readback: document.querySelector('.hatch-moment-readback')?.textContent ?? '' })");
            output.WriteLine($"{profileName} after the release: {read}");
            Assert.StartsWith("Priority: Low", read.GetProperty("pill").GetString());
            Assert.Contains("2027", read.GetProperty("readback").GetString());

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var held = (await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web))!;
            Assert.Equal("low", held.PriorityOwn);
            Assert.StartsWith("2027-01-05", held.ReadyAt);

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            harness.Fail();
            throw;
        }
        finally
        {
            gate.TrySetResult();
            await harness.DisposeAsync();
        }
    }

    private async Task RefusedAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var (baseUrl, key) = await OpenAsync(harness, deadline, profile);
            await harness.WaitForVisibleAsync(deadline, Pill);
            var was = await harness.EvaluateAsync<string>(
                deadline,
                "reading the pill",
                "() => document.querySelector('.hatch-status-bar button.hatch-priority-pill-press')?.getAttribute('aria-label') ?? ''");
            Assert.StartsWith("Priority: Normal", was);

            await harness.Page!.Context.RouteAsync($"**/api/issues/{key}/priority", route =>
                route.Request.Method == "PUT"
                    ? route.FulfillAsync(new()
                    {
                        Status = 400,
                        ContentType = "application/json",
                        Body = JsonSerializer.Serialize(new { error = Refusal }),
                    })
                    : route.ContinueAsync());

            await harness.ClickAsync(deadline, Pill);
            await harness.WaitForVisibleAsync(deadline, Band);
            await harness.ClickAsync(deadline, $"{Band} .hatch-priority-step:text-is(\"Low\")");
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the refusal in the error line",
                "(sentence) => [...document.querySelectorAll('p.text-danger')].some((p) => (p.textContent ?? '').includes(sentence))",
                Refusal);

            var read = await harness.EvaluateAsync<string>(
                deadline,
                "reading the pill after the refusal",
                "() => document.querySelector('.hatch-status-bar button.hatch-priority-pill-press')?.getAttribute('aria-label') ?? ''");
            output.WriteLine($"{profileName} after the refusal: {read}");
            Assert.Equal(was, read);
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"refused-{profileName}")}");

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var held = (await http.GetFromJsonAsync<IssueDto>($"/api/issues/{key}", Web))!;
            Assert.Equal("inherit", held.PriorityOwn);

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

    /// <summary>Everything stands in <paramref name="seen"/> in the order it was asked: before the write's answer there is the write, and no read.</summary>
    private static void AssertNothingReadBeforeTheAnswer(List<string> seen, string write, int after = 0)
    {
        var all = Snapshot(seen);
        var answered = Array.IndexOf(all, $"answered {write}", after);
        Assert.True(answered >= 0, $"the answer to {write} was never seen: {string.Join(" | ", all)}");
        var sent = all.Skip(after).Take(answered - after).ToArray();
        Assert.Equal([write], sent);
    }

    /// <summary>Waits until the page has asked for nothing new for a second and a half, and returns how much it has asked for.</summary>
    private static Task<int> QuietAsync(Deadline deadline, List<string> seen) =>
        deadline.BoundAsync("waiting for the page to stop asking", async () =>
        {
            var count = Snapshot(seen).Length;
            for (var since = Stopwatch.StartNew(); since.Elapsed < TimeSpan.FromSeconds(1.5);)
            {
                await Task.Delay(100);
                var now = Snapshot(seen).Length;
                if (now == count) continue;
                count = now;
                since.Restart();
            }

            return count;
        });

    private static string[] Snapshot(List<string> seen)
    {
        lock (seen) return [.. seen];
    }

    /// <summary>Starts the host, files one task and opens its page. Returns the base address and the task's key.</summary>
    private static async Task<(string BaseUrl, string Key)> OpenAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        await harness.LaunchBrowserAsync(deadline, profile);

        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var key = await deadline.BoundAsync("filing the task", async () =>
        {
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SVC", "Save confirm"));
            var task = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", "A task whose saves draw at once", null, null, null, null));
            return task.Key;
        });

        await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}");
        return (baseUrl, key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
