using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3711, drawn: the docked Assistant panel puts a refused first message back in its box, typed or pressed from a
/// suggestion, and keeps it across a reload; and a reply read in the open panel clears the bar's mark, where a
/// closed panel leaves it. Carry on with another runner still fills the new box. Desktop cases, since a phone has
/// no docked panel.
///
/// <para>A scratch database has no runner and no conversation, so every <c>/api/conversations</c> route is answered
/// here with <c>context.RouteAsync</c>. Everything else, and the bundle, is real.</para>
/// </summary>
public class AssistantPanelKeepsTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Docked = "aside.hatch-assistant-panel";
    private const string Box = "aside.hatch-assistant-panel textarea";
    /* A button on a window wide enough for the panel, a link below that. */
    private const string Entry = "nav.hatch-primary-nav .hatch-assistant-entry";
    private const string Mark = "nav.hatch-primary-nav .hatch-assistant-entry .hatch-assistant-mark";

    private const string Refusal = "That runner is not taking messages";

    private const string At = "2026-03-01T12:00:00Z";

    private const string TurnId = "0b2d7a2e-3f64-4c45-8d6b-2f1b0e5c9a77";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>How often the stubbed conversation was read, and how often it was marked seen.</summary>
    private int reads;

    private int seen;

    /// <summary>Whether the stubbed conversation holds a finished reply nobody has seen.</summary>
    private bool replied;

    /// <summary>Whether Nimbus is out of usage, with Pipette there to carry on.</summary>
    private bool spent;

    private object Runner(string name, string? exhaustedUntil = null) => new
    {
        name,
        state = "idle",
        where = "galley",
        agent = "claude",
        claimKey = (string?)null,
        why = (string?)null,
        lastSeenAt = At,
        live = true,
        paused = false,
        exhaustedUntil,
        agentDownKind = (string?)null,
        revoked = false,
    };

    private object Conversation(bool withEvents) => new
    {
        id = "c1",
        runner = "Nimbus",
        state = "idle",
        stopRequested = false,
        tokens = 1200,
        cost = 0.02,
        createdAt = At,
        updatedAt = At,
        events = !withEvents
            ? null
            : replied
                ? new[]
                {
                    new { id = 1, turnId = TurnId, kind = "user", body = "What is waiting on me?", at = At },
                    new { id = 2, turnId = TurnId, kind = "text", body = "Nothing is waiting on you.", at = At },
                }
                : [],
        title = "What is waiting",
        runnerState = "idle",
        runnerClaimKey = (string?)null,
        machine = "galley",
        agent = "claude",
        unseen = replied && Volatile.Read(ref seen) == 0,
        runnerFacts = (object?)null,
        cutOff = false,
    };

    /// <summary>A conversation can be started and every message to it is refused.</summary>
    private Task Answer(IBrowserContext context) =>
        context.RouteAsync(new Regex(@"/api/conversations(/|\?|$)"), async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path == "/api/conversations/c1/messages")
            {
                await route.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = JsonSerializer.Serialize(Refusal) });
                return;
            }

            if (path == "/api/conversations/c1/seen")
            {
                Interlocked.Increment(ref seen);
                await route.FulfillAsync(new() { Status = 204 });
                return;
            }

            if (path == "/api/conversations/c1") Interlocked.Increment(ref reads);
            object body = path switch
            {
                "/api/conversations" when route.Request.Method == "POST" => new { id = "c1" },
                "/api/conversations" => Array.Empty<object>(),
                "/api/conversations/runners" => spent
                    ? new[] { Runner("Nimbus", exhaustedUntil: "2099-01-01T00:00:00Z"), Runner("Pipette") }
                    : new[] { Runner("Nimbus") },
                "/api/conversations/unseen" => new { count = replied && Volatile.Read(ref seen) == 0 ? 1 : 0 },
                _ when path.EndsWith("/receipts", StringComparison.Ordinal) => Array.Empty<object>(),
                _ when path.EndsWith("/events", StringComparison.Ordinal) => Array.Empty<object>(),
                _ => Conversation(withEvents: true),
            };

            await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(body) });
        });

    /// <summary>Stores the panel before the app first reads it, and never over what the app has since written.</summary>
    private Func<IBrowserContext, Task> Stored(bool open, string? conversationId) => async context =>
    {
        var state = JsonSerializer.Serialize(new { open, conversationId, subjectKey = (string?)null, drafts = new { } });
        await context.AddInitScriptAsync(
            $"if (localStorage.getItem('hatch.assistant.panel') === null) localStorage.setItem('hatch.assistant.panel', {JsonSerializer.Serialize(state)});");
        await Answer(context);
    };

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedFirstMessage_IsBackInTheBox_AndSurvivesAReload() => RunAsync("AssistantPanelKeepsTyped", async (harness, deadline, baseUrl, _) =>
    {
        const string words = "Why has nothing moved today?";
        await harness.OpenAsync(deadline, baseUrl, "/", Stored(open: true, conversationId: null));
        await harness.WaitForVisibleAsync(deadline, $"{Box}:enabled");
        await deadline.BoundAsync("typing", () => harness.Page!.Locator(Box).FillAsync(words));
        await deadline.BoundAsync("sending", () => harness.Page!.Locator(Box).PressAsync("Enter"));

        await AssertRefusedAndKept(harness, deadline, words, "typed");
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ARefusedSuggestion_IsInTheBox_AndSurvivesAReload() => RunAsync("AssistantPanelKeepsSuggested", async (harness, deadline, baseUrl, http) =>
    {
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("KEEP", "Keep Checks"));
        var task = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to ask about", null, null, null, null));
        var chip = $"{Docked} .hatch-assistant-suggestions button:text-is('Ask about {task.Key}')";

        await harness.OpenAsync(deadline, baseUrl, $"/issues/{task.Key}", Stored(open: true, conversationId: null));
        await harness.WaitForVisibleAsync(deadline, $"{chip}:enabled");
        await harness.ClickAsync(deadline, chip);

        await AssertRefusedAndKept(harness, deadline, $"Ask about {task.Key}", "suggested");
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AReplyShownInTheOpenPanel_ClearsTheMark() => RunAsync("AssistantPanelKeepsSeenOpen", async (harness, deadline, baseUrl, _) =>
    {
        replied = true;
        await harness.OpenAsync(deadline, baseUrl, "/", Stored(open: true, conversationId: "c1"));
        await harness.WaitForVisibleAsync(deadline, $"{Docked} .hatch-assistant-answer");
        await WaitForSeen(deadline);
        await harness.WaitForVisibleAsync(deadline, Entry);
        await harness.WaitForHiddenAsync(deadline, Mark);
        await Settle(harness, deadline);
        Assert.Equal(1, Volatile.Read(ref seen));
        output.WriteLine("seen: " + await harness.ScreenshotAsync(deadline, "assistant-panel-keeps-seen"));
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AClosedPanel_LeavesTheMark_UntilItIsOpened() => RunAsync("AssistantPanelKeepsSeenClosed", async (harness, deadline, baseUrl, _) =>
    {
        replied = true;
        await harness.OpenAsync(deadline, baseUrl, "/", Stored(open: false, conversationId: "c1"));
        await harness.WaitForVisibleAsync(deadline, Mark);
        // The closed panel does read its conversation, so it had every chance to mark it.
        await deadline.BoundAsync("waiting for the read", async () =>
        {
            while (Volatile.Read(ref reads) == 0) await Task.Delay(50);
        });
        await Settle(harness, deadline);
        Assert.Equal(0, Volatile.Read(ref seen));
        output.WriteLine("closed: " + await harness.ScreenshotAsync(deadline, "assistant-panel-keeps-closed"));

        await harness.ClickAsync(deadline, Entry);
        await harness.WaitForVisibleAsync(deadline, $"{Docked} .hatch-assistant-answer");
        await WaitForSeen(deadline);
        await harness.WaitForHiddenAsync(deadline, Mark);
        Assert.Equal(1, Volatile.Read(ref seen));
    });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task CarryOn_PutsTheLastQuestionInTheNewBox_Unsent() => RunAsync("AssistantPanelKeepsCarried", async (harness, deadline, baseUrl, _) =>
    {
        replied = true;
        spent = true;
        await harness.OpenAsync(deadline, baseUrl, "/", Stored(open: true, conversationId: "c1"));
        await harness.ClickAsync(deadline, $"{Docked} button:text-is('Carry on with Pipette')");
        await harness.WaitForVisibleAsync(deadline, $"{Box}:enabled");
        await Settle(harness, deadline);
        Assert.Equal("What is waiting on me?", await deadline.BoundAsync("reading the box", () => harness.Page!.Locator(Box).InputValueAsync()));
    });

    private async Task AssertRefusedAndKept(E2eHarness harness, Deadline deadline, string words, string state)
    {
        var page = harness.Page!;
        await harness.WaitForVisibleAsync(deadline, $"{Docked} :text('{Refusal}')");
        await Settle(harness, deadline);
        Assert.Equal(words, await deadline.BoundAsync("reading the box", () => page.Locator(Box).InputValueAsync()));
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await Settle(harness, deadline);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-panel-keeps-{state}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("reloading", () => page.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, $"{Box}:enabled");
        await Settle(harness, deadline);
        Assert.Equal(words, await deadline.BoundAsync("reading the box after a reload", () => page.Locator(Box).InputValueAsync()));
    }

    /// <summary>Long enough for an effect that would undo what is on screen to have run.</summary>
    private static Task Settle(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("letting it settle", () => harness.Page!.WaitForTimeoutAsync(500));

    private Task WaitForSeen(Deadline deadline) =>
        deadline.BoundAsync("waiting for the seen mark", async () =>
        {
            while (Volatile.Read(ref seen) == 0) await Task.Delay(50);
        });

    private static async Task RunAsync(string name, Func<E2eHarness, Deadline, string, HttpClient, Task> body)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            await body(harness, deadline, baseUrl, http);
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

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
