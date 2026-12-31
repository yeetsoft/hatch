using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3795 and HA-3806, rendered: the issue page draws from the issue's own read, and sends only the reads it draws.
///
/// <para>The page never reads the board. What is under the issue is its slowest read. With it held
/// at the browser, the title, the column and the Details card must still draw, for an ambition, an
/// epic and a story. With it answering 500 the page stays drawn and each section that needs it
/// says so in its own line, and a window focus is the way out.</para>
///
/// <para>The page sends no more than it draws: a story sends none of an ambition's six reads and an
/// ambition sends all six; no trail is read until History is opened; and a window focus sends the
/// issue and its comments and nothing else.</para>
/// </summary>
public class IssuePageOwnReadTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string StatusBar = ".hatch-status-bar";

    private const string DetailsHeading = ".hatch-section-head h2:text-is(\"Details\")";

    private const string BoardLine = "Could not read what is under this issue";

    private const string LoadingLine = "Loading what is under this issue";

    /// <summary>What is under the issue: the one read the page makes of its own subtree.</summary>
    private static string SubtreeRead(string key) => $"GET /api/issues?ancestorKey={key}&limit=500&offset=0";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheIssueDraws_WhileTheBoardIsHeld_AtTheDesktopProfile() => HeldBoardAsync("IssueOwnReadHeldDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheIssueDraws_WhileTheBoardIsHeld_AtThePhoneProfileInChromium() =>
        HeldBoardAsync("IssueOwnReadHeldPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AFailedBoard_LeavesThePageDrawn_AtTheDesktopProfile() => FailedBoardAsync("IssueOwnReadFailedDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AFailedBoard_LeavesThePageDrawn_AtThePhoneProfileInChromium() =>
        FailedBoardAsync("IssueOwnReadFailedPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePageSendsOnlyWhatItDraws_AtTheDesktopProfile() => OnlyWhatItDrawsAsync("IssueOwnReadSentDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePageSendsOnlyWhatItDraws_AtThePhoneProfileInChromium() =>
        OnlyWhatItDrawsAsync("IssueOwnReadSentPhone", "phone-chromium", DeviceProfile.IPhone14ProChromium);

    /// <summary>What the board's route does: lets it through, holds it until released, or answers 500.</summary>
    private enum BoardMode { Pass, Hold, Fail }

    private async Task HeldBoardAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var seen = new List<string>();
            var trio = await OpenAsync(harness, deadline, profile, seen, BoardMode.Hold, gate, null);

            foreach (var (type, key) in trio.Pages)
            {
                if (key != trio.First) await harness.GoToAsync(deadline, $"/issues/{key}");
                await harness.WaitForVisibleAsync(deadline, StatusBar);
                await harness.WaitForVisibleAsync(deadline, DetailsHeading);

                var title = await harness.EvaluateAsync<string>(
                    deadline,
                    "reading the title while the board is held",
                    "() => document.querySelector('.hatch-issue-page h1')?.textContent ?? ''");
                Assert.False(string.IsNullOrWhiteSpace(title), $"the {type} drew no title while the board was held");
                Assert.True(Snapshot(seen).Contains(SubtreeRead(key)), $"what is under the {type} was never asked for");
                Assert.DoesNotContain("GET /api/board", Snapshot(seen));
                output.WriteLine($"{profileName} {type}: drawn with the board held; saved {await harness.ScreenshotAsync(deadline, $"board-held-{type}-{profileName}")}");
            }

            gate.SetResult();
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the subtree's sections once it lands",
                $"() => !document.body.textContent.includes('{LoadingLine}')");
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

    private async Task FailedBoardAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var seen = new List<string>();
            var mode = new BoardModeBox(BoardMode.Fail);
            var trio = await OpenAsync(harness, deadline, profile, seen, BoardMode.Fail, null, mode);

            foreach (var (type, key) in trio.Pages)
            {
                if (key != trio.First) await harness.GoToAsync(deadline, $"/issues/{key}");
                await harness.WaitForVisibleAsync(deadline, StatusBar);
                await harness.WaitForVisibleAsync(deadline, DetailsHeading);
                await harness.WaitForFunctionAsync(
                    deadline,
                    $"waiting for the {type}'s sections to say the board failed",
                    "(line) => [...document.querySelectorAll('.hatch-issue-page p.text-danger')].some((p) => (p.textContent ?? '').includes(line))",
                    BoardLine);

                var lines = await harness.EvaluateAsync<int>(
                    deadline,
                    "counting the lines the failed board left in sections",
                    "(line) => [...document.querySelectorAll('.hatch-issue-page details p.text-danger')].filter((p) => (p.textContent ?? '').includes(line)).length",
                    BoardLine);
                Assert.True(lines >= 1, $"the {type} drew no line of its own in a section that needs the board");
                output.WriteLine($"{profileName} {type}: {lines} section line(s); saved {await harness.ScreenshotAsync(deadline, $"board-failed-{type}-{profileName}")}");
            }

            // The way out of a failed read: the board answers again, and a focus asks for it once.
            mode.Value = BoardMode.Pass;
            var before = Snapshot(seen).Count(s => s == SubtreeRead(trio.Pages[^1].Key));
            await harness.Page!.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))");
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for the board's sections once a focus read it again",
                "(line) => ![...document.querySelectorAll('.hatch-issue-page p')].some((p) => (p.textContent ?? '').includes(line))",
                BoardLine);
            Assert.Equal(before + 1, Snapshot(seen).Count(s => s == SubtreeRead(trio.Pages[^1].Key)));
            Assert.DoesNotContain("GET /api/board", Snapshot(seen));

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

    private async Task OnlyWhatItDrawsAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var seen = new List<string>();
            var trio = await OpenAsync(harness, deadline, profile, seen, BoardMode.Pass, null, null);

            foreach (var (type, key) in trio.Pages)
            {
                // The first page was opened by the harness before this loop, so its reads are all of them.
                var mark = key == trio.First ? 0 : Snapshot(seen).Length;
                if (key != trio.First) await harness.GoToAsync(deadline, $"/issues/{key}");
                await harness.WaitForVisibleAsync(deadline, StatusBar);
                await harness.WaitForVisibleAsync(deadline, DetailsHeading);
                await harness.WaitForFunctionAsync(
                    deadline,
                    "waiting for the page to settle",
                    $"() => !document.body.textContent.includes('{LoadingLine}')");
                await Task.Delay(1500);

                var sent = Snapshot(seen).Skip(mark).ToArray();
                output.WriteLine($"{profileName} {type} opened: {string.Join(" | ", sent)}");

                // The ambition's six: capabilities, its row, progress, budget, passes, changes.
                var six = new[]
                {
                    $"GET /api/issues/{key}/capabilities",
                    $"GET /api/ambitions?key={key}",
                    $"GET /api/ambitions/progress?key={key}",
                    $"GET /api/issues/{key}/budget",
                    $"GET /api/issues/{key}/passes",
                    $"GET /api/issues/{key}/changes",
                };
                foreach (var read in six)
                {
                    var asked = sent.Any(s => s.StartsWith(read, StringComparison.Ordinal));
                    Assert.True(
                        asked == (type == "ambition"),
                        $"{type}: {read} was {(asked ? "sent" : "not sent")}: {string.Join(" | ", sent)}");
                }

                // The trail waits for History.
                Assert.DoesNotContain(sent, s => s.EndsWith($"/api/issues/{key}/events", StringComparison.Ordinal));
                var opened = Snapshot(seen).Length;
                await harness.ClickAsync(deadline, "summary:has-text(\"History\")");
                await harness.WaitForFunctionAsync(
                    deadline,
                    "waiting for the trail to be read",
                    "() => !!document.querySelector('.hatch-events li')");
                var trail = Snapshot(seen).Skip(opened).Count(s => s == $"GET /api/issues/{key}/events");
                Assert.Equal(1, trail);

                // Closed again: an open section is remembered, and the next issue would read its trail on arrival.
                await harness.ClickAsync(deadline, "summary:has-text(\"History\")");

                // A focus sends the issue and its comments, and nothing else.
                var before = Snapshot(seen).Length;
                await harness.Page!.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))");
                await Task.Delay(1500);
                // Not the project list: the app's shared hook for it re-reads on every focus, on every page, and is not one of this page's own reads. Nor the client logger's timed flush, which goes when its timer says and not when the page reads.
                var focused = Snapshot(seen).Skip(before).Where(s => s != "GET /api/projects" && s != "POST /api/ui-logs").OrderBy(s => s, StringComparer.Ordinal).ToArray();
                Assert.Equal(
                    new[] { $"GET /api/issues/{key}", $"GET /api/issues/{key}/comments" }.OrderBy(s => s, StringComparer.Ordinal),
                    focused);

                output.WriteLine($"{profileName} {type}: saved {await harness.ScreenshotAsync(deadline, $"drawn-{type}-{profileName}")}");
            }

            // Opening and focusing the page never read the whole board.
            Assert.DoesNotContain("GET /api/board", Snapshot(seen));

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

    private sealed class BoardModeBox(BoardMode value)
    {
        public BoardMode Value { get; set; } = value;
    }

    private sealed record Trio(string First, (string Type, string Key)[] Pages);

    /// <summary>
    /// Starts the host, files an ambition, an epic under it and a story under that, and opens the
    /// first. Every request goes through one route that records it, and answers the board's as the
    /// mode says: <paramref name="gate"/> releases a held one, <paramref name="box"/> changes the
    /// mode while the case runs.
    /// </summary>
    private static async Task<Trio> OpenAsync(
        E2eHarness harness, Deadline deadline, DeviceProfile? profile, List<string> seen, BoardMode mode,
        TaskCompletionSource? gate, BoardModeBox? box)
    {
        await harness.LaunchBrowserAsync(deadline, profile);

        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var trio = await deadline.BoundAsync("filing the ambition, the epic and the story", async () =>
        {
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("OWN", "Own read"));
            var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "ambition", "An ambition that draws from its own read", null, null, null, null));
            var epic = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "epic", "An epic that draws from its own read", null, ambition.Key, null, null));
            var story = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "story", "A story that draws from its own read", null, epic.Key, null, null));
            return new Trio(ambition.Key, [("ambition", ambition.Key), ("epic", epic.Key), ("story", story.Key)]);
        });

        await harness.OpenAsync(deadline, baseUrl, $"/issues/{trio.First}", async context =>
        {
            await context.RouteAsync("**/api/**", async route =>
            {
                var request = route.Request;
                var uri = new Uri(request.Url);
                // The reader's offset follows the browser's zone, so it is left out of what is compared.
                lock (seen) seen.Add($"{request.Method} {Regex.Replace(uri.PathAndQuery, @"[?&]offsetMinutes=-?\d+", "")}");

                if (request.Method == "GET" && uri.AbsolutePath == "/api/issues" && uri.Query.Contains("ancestorKey=", StringComparison.Ordinal))
                {
                    var now = box?.Value ?? mode;
                    if (now == BoardMode.Hold && gate is not null) await gate.Task;
                    if (now == BoardMode.Fail)
                    {
                        await route.FulfillAsync(new()
                        {
                            Status = 500,
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(new { error = "The board could not be read." }),
                        });
                        return;
                    }
                }

                try { await route.ContinueAsync(); }
                catch (PlaywrightException) { /* the page went away while this was held */ }
            });
        });
        return trio;
    }

    private static string[] Snapshot(List<string> seen)
    {
        lock (seen) return [.. seen];
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
