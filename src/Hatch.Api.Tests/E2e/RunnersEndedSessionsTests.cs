using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3228: the Runners page asks for the list without ended sessions and reads the
/// picked runner on its own, rendered by a real browser from stubbed runners.
///
/// <para>Three runners: one with a live and an ended session, one whose only session
/// ended (so the list read carries none of it), and one never heard from. The case
/// reads the requests the page makes - the list asks <c>ended=false</c> and never
/// <c>live</c>, and only the picked runner is read by name - and the rows and the
/// detail it draws: the ended-only runner reads Gone, the never-heard-from one
/// reads Not started, and the picked runner's ended session fills in Recent
/// sessions. A Pause then refreshes both reads. The component tests prove what is
/// drawn from a stubbed hook; only a browser proves what goes over the wire.</para>
/// </summary>
public class RunnersEndedSessionsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Picked = "e2e-ended-picked";
    private const string EndedOnly = "e2e-ended-only";
    private const string NeverHeard = "e2e-ended-never";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePage_ReadsTheListWithoutEndedSessionsAndThePickedRunnerAlone_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "RunnersEndedSessions", "runners-ended-sessions", waitForPoll: true);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePage_ReadsTheListWithoutEndedSessionsAndThePickedRunnerAlone_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "RunnersEndedSessionsPhone", "runners-ended-sessions-phone", waitForPoll: false);
    }

    private async Task RunAsync(DeviceProfile? profile, string name, string screenshot, bool waitForPoll)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var sent = new List<string>();
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            // The runners reads and every press are stubbed, but the host still serves the bundle.
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // The list page. On the phone this is the list alone; on the desk it sits beside the empty detail.
            await harness.OpenAsync(deadline, baseUrl, "/runners", context => Stub(context, sent));
            await harness.WaitForVisibleAsync(deadline, ".hatch-runner-row");
            var list = JsonSerializer.Deserialize<ListReading>(await harness.EvaluateAsync<string>(deadline, "reading the list", ReadList), Web)!;
            output.WriteLine($"--- list, {profile?.Device ?? "desktop"}{Environment.NewLine}{JsonSerializer.Serialize(list, Web)}");

            Assert.Equal([Picked, EndedOnly, NeverHeard], list.Names);
            Assert.Contains("Gone - last seen", list.Rows[1]);
            Assert.DoesNotContain("Not started", list.Rows[1]);
            Assert.Contains("Not started", list.Rows[2]);
            Assert.False(list.Overflows, "the list scrolls sideways");
            lock (sent)
            {
                Assert.Contains("GET /api/runners?ended=false", sent);
                Assert.DoesNotContain(sent, line => line.Contains("live=", StringComparison.Ordinal));
                Assert.DoesNotContain(sent, line => line.StartsWith("GET /api/runners/", StringComparison.Ordinal));
            }

            // Picking a runner reads that runner, whole, and only that one.
            await harness.GoToAsync(deadline, $"runners/{Picked}");
            await harness.WaitForVisibleAsync(deadline, "text=Recent sessions");
            var detail = JsonSerializer.Deserialize<DetailReading>(await harness.EvaluateAsync<string>(deadline, "reading the detail", ReadDetail), Web)!;
            var path = await harness.ScreenshotAsync(deadline, screenshot);
            output.WriteLine($"--- detail, {profile?.Device ?? "desktop"}{Environment.NewLine}screenshot: {path}{Environment.NewLine}{JsonSerializer.Serialize(detail, Web)}");

            Assert.True(detail.Live, "the live session draws under Live sessions");
            Assert.True(detail.Ended, "the ended session draws under Recent sessions");
            Assert.False(detail.Overflows, "the detail scrolls sideways");
            lock (sent)
            {
                Assert.Contains($"GET /api/runners/{Picked}", sent);
                Assert.DoesNotContain($"GET /api/runners/{EndedOnly}", sent);
                Assert.DoesNotContain($"GET /api/runners/{NeverHeard}", sent);
                Assert.DoesNotContain(sent, line => line.Contains("live=", StringComparison.Ordinal));
            }

            var page = harness.Page!;

            // The poll: the list and the picked runner, again, twenty seconds on.
            if (waitForPoll)
            {
                var (lists, byName) = Counts(sent);
                await deadline.BoundAsync("waiting for the poll", () => WaitFor(() => Counts(sent) is var (l, b) && l > lists && b > byName));
            }

            // A press refreshes the list and the picked runner together.
            var before = Counts(sent);
            await deadline.BoundAsync("pausing the live session", () =>
                page.Locator(".hatch-runner-session").First.GetByRole(AriaRole.Button, new() { Name = "Pause", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for both reads after the press", () => WaitFor(() => Counts(sent) is var (l, b) && l > before.Lists && b > before.ByName));
            lock (sent) Assert.Contains($"PATCH /api/runners/{Picked}/sessions/1 {{\"state\":\"paused\"}}", sent);

            // The case navigates to the picked runner while the page's clocked-in read may still be in flight: WebKit reports that abort as an access-control failure, which the app already catches (lib/clockedIn.ts).
            harness.AssertNoPageErrors("/api/me/work-sessions/running due to access control checks");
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

    private static (int Lists, int ByName) Counts(List<string> sent)
    {
        lock (sent)
            return (
                sent.Count(line => line == "GET /api/runners?ended=false"),
                sent.Count(line => line == $"GET /api/runners/{Picked}"));
    }

    private static async Task WaitFor(Func<bool> done)
    {
        while (!done()) await Task.Delay(100);
    }

    /// <summary>The list's rows, in order: each row's name and its words. Rows are found by the link to their runner, as no case should depend on a class that is not its own.</summary>
    private const string ReadList = """
        () => {
          const rows = [...document.querySelectorAll('a[href^="/runners/"]')].filter(a => a.textContent.trim().length > 0);
          return JSON.stringify({
            names: rows.map(a => decodeURIComponent(a.getAttribute('href').slice('/runners/'.length))),
            rows: rows.map(a => a.textContent),
            overflows: document.documentElement.scrollWidth !== document.documentElement.clientWidth,
          });
        }
        """;

    private record ListReading(string[] Names, string[] Rows, bool Overflows);

    /// <summary>The detail's two sessions cards, found by their headings.</summary>
    private const string ReadDetail = """
        () => {
          const card = title => {
            const heading = [...document.querySelectorAll('h2')].find(h => h.textContent === title);
            return heading ? (heading.closest('[class*=card]') ?? heading.parentElement) : null;
          };
          const live = card('Live sessions');
          const recent = card('Recent sessions');
          return JSON.stringify({
            live: live !== null && live.textContent.includes('example-host.invalid:/e2e/live'),
            ended: recent !== null && recent.textContent.includes('example-host.invalid:/e2e/ended'),
            overflows: document.documentElement.scrollWidth !== document.documentElement.clientWidth,
          });
        }
        """;

    private record DetailReading(bool Live, bool Ended, bool Overflows);

    /// <summary>
    /// Three runners with invented names and a key each, so the list does not drop them.
    /// The list read answers as the board does for <c>?ended=false</c>: live sessions
    /// alone. The runner's own read answers whole. A press is recorded, not performed.
    /// </summary>
    private static async Task Stub(IBrowserContext context, List<string> sent)
    {
        var now = DateTimeOffset.UtcNow;

        RunnerSessionDto Session(int id, string kind, string where, DateTimeOffset? endedAt) => new(
            Id: id,
            Where: $"example-host.invalid:/e2e/{where}",
            Kind: kind,
            Host: null,
            State: RunnerStates.Running,
            StartedAt: now.AddHours(endedAt is null ? -1 : -4),
            LastSeenAt: endedAt ?? now,
            EndedAt: endedAt);

        RunnerDto Runner(string runnerName, DateTimeOffset? lastSeenAt, params RunnerSessionDto[] sessions) => new(
            Name: runnerName,
            Kind: "loop",
            FirstSeenAt: now.AddHours(-6),
            LastSeenAt: lastSeenAt,
            ClaimKey: null,
            Line: null,
            LineAt: null,
            State: RunnerStates.Running,
            Under: null,
            MaxRuns: null,
            MaxSpend: null,
            UntilAt: null,
            GoneAfterSeconds: 300,
            Repositories: [],
            Clones: null,
            Mine: null,
            Standing: null,
            Where: null,
            Agent: null,
            Drives: [],
            Tags: [],
            Projects: [],
            For: null,
            CanControl: true,
            ApiKeyId: Guid.NewGuid(),
            Prefix: "hatch_ak_e2e",
            CreatedAt: now.AddHours(-6),
            Sessions: sessions);

        var whole = new[]
        {
            Runner(Picked, now, Session(1, "loop", "live", null), Session(2, "loop", "ended", now.AddHours(-3))),
            Runner(EndedOnly, now.AddHours(-2), Session(3, "loop", "gone", now.AddHours(-2))),
            Runner(NeverHeard, null),
        };

        // The same runners as a list read answers them with ended=false: live sessions alone.
        RunnerDto Live(RunnerDto runner) => runner with { Sessions = runner.Sessions.Where(s => s.EndedAt is null).ToList() };

        await context.RouteAsync("**/api/runners*", route =>
        {
            var url = new Uri(route.Request.Url);
            lock (sent) sent.Add($"{route.Request.Method} {url.PathAndQuery}");

            var body = url.Query.Contains("ended=false", StringComparison.Ordinal) ? whole.Select(Live).ToArray() : whole;
            return route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(body, Web) });
        });

        await context.RouteAsync("**/api/runners/**", async route =>
        {
            var request = route.Request;
            var path = new Uri(request.Url).AbsolutePath;
            var line = $"{request.Method} {path}{(request.PostData is null ? "" : " " + request.PostData)}";

            var byName = whole.FirstOrDefault(r => request.Method == "GET" && path == $"/api/runners/{r.Name}");
            if (byName is not null)
            {
                lock (sent) sent.Add(line);
                await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(byName, Web) });
                return;
            }

            if (request.Method != "GET") lock (sent) sent.Add(line);
            await route.FulfillAsync(new() { Status = 204 });
        });
    }
}
