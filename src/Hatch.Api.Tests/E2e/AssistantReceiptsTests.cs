using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3706, drawn: a conversation shows what its turns did to the board as receipts after the turn's text, the
/// page's right column lists the tickets touched, and a link the assistant writes to a control a person presses
/// stays in the app. Each state is saved as a screenshot in both themes, on a computer and on a phone.
///
/// <para>A scratch database has no conversation and no runner, so the conversation's own reads are the ones this
/// case answers itself, with <c>context.RouteAsync</c>; the API's own read of the receipts is covered by
/// <c>ConversationReceiptsTests</c>. Everything else, and the bundle, is real.</para>
/// </summary>
public class AssistantReceiptsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ConversationId = "6f1a0c1e-5f55-4d0a-9c35-3f0a6a8f6b11";

    private const string TurnId = "0b2d7a2e-3f64-4c45-8d6b-2f1b0e5c9a77";

    private const string At = "2026-03-01T12:00:00Z";

    private static object Line(int id, string kind, string body) => new { id, turnId = TurnId, kind, body, at = At };

    private static object Conversation(bool withEvents) => new
    {
        id = ConversationId,
        runner = "Nimbus",
        state = "idle",
        stopRequested = false,
        tokens = 38400,
        cost = 0.41,
        createdAt = At,
        updatedAt = At,
        events = withEvents
            ? new[]
            {
                Line(1, "user", "File a story for the receipts, then ask for DEMO-2 to be expedited and move DEMO-1 on."),
                Line(2, "activity", "hatch api POST /api/issues"),
                Line(3, "text",
                    "I filed **DEMO-2** and moved DEMO-1. Priority is yours to press: [Priority](/issues/DEMO-2#priority)."),
            }
            : null,
        title = "Receipts and priority",
        runnerState = "idle",
        runnerClaimKey = (string?)null,
        machine = "galley",
        agent = "claude",
        unseen = false,
    };

    private static readonly object[] Receipts =
    [
        new { id = 11, turnId = TurnId, verb = "Filed", issueKey = "DEMO-2", type = "story", title = "Receipts and tickets touched", at = At },
        new { id = 12, turnId = TurnId, verb = "Commented on", issueKey = "DEMO-2", type = "story", title = "Receipts and tickets touched", at = At },
        new { id = 13, turnId = TurnId, verb = "Moved", issueKey = "DEMO-1", type = "task", title = "A task with a title long enough that it has to wrap on a phone and still sit inside its receipt", at = At },
    ];

    private static Task Answer(IBrowserContext context) =>
        context.RouteAsync(new Regex(@"/api/conversations(/|\?|$)"), async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            object? body = path switch
            {
                "/api/conversations" => new[] { Conversation(withEvents: false) },
                "/api/conversations/runners" => new[] { new { name = "Nimbus", state = "idle", where = "galley", agent = "claude", claimKey = (string?)null, why = (string?)null } },
                "/api/conversations/unseen" => new { count = 0 },
                _ when path.EndsWith("/receipts", StringComparison.Ordinal) => Receipts,
                _ when path.EndsWith("/events", StringComparison.Ordinal) => Array.Empty<object>(),
                _ when path.EndsWith("/seen", StringComparison.Ordinal) => null,
                _ => Conversation(withEvents: true),
            };

            if (body is null) await route.FulfillAsync(new() { Status = 204 });
            else await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(body) });
        });

    private const string ReadScript = """
        () => {
          const receipts = [...document.querySelectorAll('.hatch-assistant-receipt')].map((li) => {
            const box = li.getBoundingClientRect();
            const parent = li.parentElement.getBoundingClientRect();
            return {
              verb: li.querySelector('.hatch-assistant-receipt__verb')?.textContent.trim(),
              badge: li.querySelector('.hatch-type-badge') !== null,
              key: li.querySelector('a.hatch-assistant-receipt__key')?.textContent.trim(),
              href: li.querySelector('a.hatch-assistant-receipt__key')?.getAttribute('href'),
              title: li.querySelector('.hatch-assistant-receipt__title')?.textContent.trim(),
              inside: box.left >= parent.left - 0.5 && box.right <= parent.right + 0.5,
            };
          });
          const answer = document.querySelector('.hatch-assistant-answer');
          const reply = document.querySelector('.hatch-assistant-reply');
          const list = document.querySelector('.hatch-assistant-receipts');
          return {
            receipts,
            afterText: answer !== null && list !== null
              && (answer.compareDocumentPosition(list) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0,
            touched: [...document.querySelectorAll('aside.hatch-assistant-rail .hatch-assistant-touched__row')].map((row) => ({
              key: row.querySelector('a')?.textContent.trim(),
              href: row.querySelector('a')?.getAttribute('href'),
              verb: row.querySelector('.hatch-assistant-touched__verb')?.textContent.trim(),
            })),
            touchedHeading: [...document.querySelectorAll('.hatch-assistant-card h3')].map((h) => h.textContent.trim()),
            scroll: document.documentElement.scrollWidth,
            client: document.documentElement.clientWidth,
            replyInside: reply !== null && reply.getBoundingClientRect().right <= document.documentElement.clientWidth + 0.5,
          };
        }
        """;

    private async Task Shot(E2eHarness harness, Deadline deadline, string state)
    {
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-receipts-{state}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    private async Task<JsonElement> OpenAndReadAsync(E2eHarness harness, Deadline deadline, string name, DeviceProfile? profile)
    {
        await harness.LaunchBrowserAsync(deadline, profile);
        Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);

        await harness.OpenAsync(deadline, baseUrl, $"/assistant/{ConversationId}", Answer);
        await harness.WaitForVisibleAsync(deadline, ".hatch-assistant-receipt");

        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);
        output.WriteLine($"{name}: {read}");
        return read;
    }

    private static void AssertReceipts(JsonElement read)
    {
        var receipts = read.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(3, receipts.Count);
        Assert.Equal(["Filed", "Commented on", "Moved"], receipts.Select(r => r.GetProperty("verb").GetString()).ToArray());
        Assert.Equal(["DEMO-2", "DEMO-2", "DEMO-1"], receipts.Select(r => r.GetProperty("key").GetString()).ToArray());
        Assert.Equal(["/issues/DEMO-2", "/issues/DEMO-2", "/issues/DEMO-1"], receipts.Select(r => r.GetProperty("href").GetString()).ToArray());
        Assert.All(receipts, r => Assert.True(r.GetProperty("badge").GetBoolean(), "a receipt has no type badge: " + r));
        Assert.All(receipts, r => Assert.True(r.GetProperty("inside").GetBoolean(), "a receipt spills out of its list: " + r));
        Assert.Equal("Receipts and tickets touched", receipts[0].GetProperty("title").GetString());
        Assert.True(read.GetProperty("afterText").GetBoolean(), "the receipts are not after the turn's text");
        Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), "the page scrolls sideways: " + read);
        Assert.True(read.GetProperty("replyInside").GetBoolean(), "the reply runs past the screen: " + read);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnAComputer_TheReceiptsFollowTheText_TheColumnListsTheTicketsTouched_AndALinkStaysInTheApp()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantReceiptsComputer");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var read = await OpenAndReadAsync(harness, deadline, "computer", profile: null);
            AssertReceipts(read);

            // One row for each ticket, newest first, each a link, with the last verb done to it.
            var touched = read.GetProperty("touched").EnumerateArray().ToList();
            Assert.Equal(["DEMO-1", "DEMO-2"], touched.Select(t => t.GetProperty("key").GetString()).ToArray());
            Assert.Equal(["/issues/DEMO-1", "/issues/DEMO-2"], touched.Select(t => t.GetProperty("href").GetString()).ToArray());
            Assert.Equal(["Moved", "Commented on"], touched.Select(t => t.GetProperty("verb").GetString()).ToArray());
            Assert.Contains("Tickets it touched", read.GetProperty("touchedHeading").EnumerateArray().Select(h => h.GetString()));

            await Shot(harness, deadline, "computer");

            // A link the answer carries to a control stays in the app: the document is not reloaded.
            await deadline.BoundAsync("marking the document", () => harness.Page!.EvaluateAsync("window.__stayed = 1"));
            await harness.ClickAsync(deadline, ".hatch-assistant-answer a[href^=\"/issues/DEMO-2#priority\"]");
            await deadline.BoundAsync("following the link", () => harness.Page!.WaitForURLAsync("**/issues/DEMO-2#priority"));
            var stayed = await harness.EvaluateAsync<int?>(deadline, "reading the marker", "() => window.__stayed ?? null");
            Assert.Equal(1, stayed);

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

    /// <summary>
    /// The links the assistant gives for a press that is a person's: each lands on its own control once the page
    /// has drawn, scrolled to where it can be seen.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ALinkToAControl_LandsOnIt_WhenTheIssueHasDrawn()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantPressLinks");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            string key;
            using (var http = new HttpClient { BaseAddress = new Uri(baseUrl) })
            {
                var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
                using var project = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("E2E", "E2E"), web);
                project.EnsureSuccessStatusCode();
                var made = (await project.Content.ReadFromJsonAsync<ProjectDto>(web))!;
                using var issue = await http.PostAsJsonAsync("/api/issues", new IssueCreateRequest(made.Id, "task", "A task", null, null, null, null), web);
                issue.EnsureSuccessStatusCode();
                key = (await issue.Content.ReadFromJsonAsync<IssueDto>(web))!.Key;
            }

            await harness.OpenAsync(deadline, baseUrl, $"/issues/{key}");
            await harness.WaitForVisibleAsync(deadline, "#priority");

            foreach (var control in new[] { "priority", "preapproval", "assignee" })
            {
                // A fresh document each time, as a click from another page would give.
                await deadline.BoundAsync("leaving the page", () => harness.Page!.GotoAsync("about:blank"));
                await deadline.BoundAsync("following the link", () => harness.Page!.GotoAsync($"{baseUrl}/issues/{key}#{control}"));
                await harness.WaitForVisibleAsync(deadline, $"#{control}");
                await deadline.BoundAsync("letting it scroll", () => harness.Page!.WaitForTimeoutAsync(300));

                var seen = await harness.EvaluateAsync<JsonElement>(deadline, "reading the control's place", """
                    (id) => {
                      const box = document.getElementById(id).getBoundingClientRect();
                      return { top: box.top, bottom: box.bottom, height: window.innerHeight, text: document.getElementById(id).textContent.trim() };
                    }
                    """, control);
                output.WriteLine($"{control}: {seen}");
                Assert.True(
                    seen.GetProperty("top").GetDouble() >= 0 && seen.GetProperty("bottom").GetDouble() <= seen.GetProperty("height").GetDouble(),
                    $"#{control} is not in view: {seen}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"press-link-{control}")}");
            }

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
    public async Task OnAPhone_TheReceiptsFitTheScreen_AndTheColumnIsNotDrawn()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness("AssistantReceiptsPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            var read = await OpenAndReadAsync(harness, deadline, "phone", DeviceProfile.IPhone14Pro);
            AssertReceipts(read);
            Assert.Empty(read.GetProperty("touched").EnumerateArray());
            Assert.DoesNotContain("Tickets it touched", read.GetProperty("touchedHeading").EnumerateArray().Select(h => h.GetString()));

            await Shot(harness, deadline, "phone");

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
}
