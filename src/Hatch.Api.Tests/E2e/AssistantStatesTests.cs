using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3704, drawn: what the Assistant says when its runner cannot answer, and the owner's switch on the
/// Runners page. Each state is saved as a screenshot in both themes, on the full page and in the docked panel
/// on a computer and on the page alone on a phone, and each is checked for what it says, what the box does,
/// and a page that scrolls sideways.
///
/// <para>A scratch database has no runner and no conversation, so the conversation reads are answered here with
/// <c>context.RouteAsync</c>, one scenario at a time. Everything else, and the bundle, is real.</para>
/// </summary>
public class AssistantStatesTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Owned = "e2e-owned-runner";
    private const string Viewed = "e2e-viewed-runner";

    /// <summary>What one state answers: the runners, and the conversation <c>c1</c> where there is one.</summary>
    private sealed record Scenario(
        string Name,
        object[] Runners,
        bool Conversation = true,
        string State = "idle",
        string RunnerState = "idle",
        object? Facts = null,
        bool CutOff = false,
        bool Cut = false);

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static object Runner(
        string name,
        string state = "idle",
        bool live = true,
        bool paused = false,
        DateTimeOffset? exhaustedUntil = null,
        string? agentDownKind = null,
        bool revoked = false,
        DateTimeOffset? lastSeenAt = null,
        string? why = null) => new
        {
            name,
            state,
            where = "galley.invalid",
            agent = "claude",
            claimKey = (string?)null,
            why,
            lastSeenAt = lastSeenAt ?? Now.AddMinutes(-2),
            live,
            paused,
            exhaustedUntil,
            agentDownKind,
            revoked,
        };

    private static readonly Scenario[] Scenarios =
    [
        new("cut-off-live", [Runner("Nimbus"), Runner("Pipette")], State: "running", RunnerState: "working", Facts: Runner("Nimbus"), CutOff: true),
        new("cut-off-ended", [Runner("Nimbus")], Facts: Runner("Nimbus"), Cut: true),
        new("out-of-usage", [Runner("Nimbus", exhaustedUntil: Now.AddHours(2)), Runner("Pipette")], Facts: Runner("Nimbus", exhaustedUntil: Now.AddHours(2))),
        new("signed-out", [Runner("Nimbus", agentDownKind: "signed-out")], Facts: Runner("Nimbus", agentDownKind: "signed-out")),
        new("not-starting", [Runner("Nimbus", agentDownKind: "not-starting")], Facts: Runner("Nimbus", agentDownKind: "not-starting")),
        new("paused", [Runner("Nimbus", paused: true)], Facts: Runner("Nimbus", paused: true)),
        new("revoked", [Runner("Nimbus", state: "off", live: false, revoked: true), Runner("Pipette")], RunnerState: "off", Facts: Runner("Nimbus", state: "off", live: false, revoked: true)),
        new("off", [Runner("Nimbus", state: "off", why: "switched off on this machine (--no-conversations)")], RunnerState: "off", Facts: Runner("Nimbus", state: "off", why: "switched off on this machine (--no-conversations)")),
        new("none-running", [Runner("Nimbus", live: false, lastSeenAt: Now.AddSeconds(-40)), Runner("Quark", live: false, lastSeenAt: Now.AddDays(-2))], RunnerState: "off", Facts: Runner("Nimbus", live: false, lastSeenAt: Now.AddSeconds(-40))),
    ];

    private Scenario current = Scenarios[0];

    /// <summary>The messages the page sent, as <c>METHOD path body</c>.</summary>
    private readonly List<string> sent = [];

    private object ConversationJson(Scenario s, bool withEvents)
    {
        var events = EventsOf(s);
        return new
        {
            id = "c1",
            runner = ((dynamic)s.Runners[0]).name,
            state = s.State,
            stopRequested = false,
            tokens = 12400,
            cost = 0.18,
            createdAt = Now.AddMinutes(-10),
            updatedAt = Now.AddMinutes(-2),
            events = withEvents ? events : null,
            title = "What is still open under DEMO-2",
            runnerState = s.RunnerState,
            runnerClaimKey = (string?)null,
            machine = "galley.invalid",
            agent = "claude",
            unseen = false,
            runnerFacts = s.Facts,
            cutOff = s.CutOff,
        };
    }

    private static object[] EventsOf(Scenario s)
    {
        var at = Now.AddMinutes(-3);
        var lines = new List<object>
        {
            new { id = 1, turnId = "t1", kind = "user", body = "And what is still open under DEMO-2?", at },
            new { id = 2, turnId = "t1", kind = "activity", body = "Reading the board", at = at.AddSeconds(2) },
            new { id = 3, turnId = "t1", kind = "activity", body = "Reading DEMO-2", at = at.AddSeconds(5) },
        };
        if (s.CutOff || s.Cut) lines.Add(new { id = 4, turnId = "t1", kind = "text", body = "The night ended at 2:03 on three failures in a row. ", at = at.AddSeconds(9) });
        if (s.Cut) lines.Add(new { id = 5, turnId = "t1", kind = "cut", body = "the runner stopped answering", at = at.AddSeconds(30) });
        if (!s.CutOff && !s.Cut) lines.Add(new { id = 4, turnId = "t1", kind = "text", body = "Two tickets are still open under DEMO-2.", at = at.AddSeconds(9) });
        return [.. lines];
    }

    private async Task Answer(IBrowserContext context)
    {
        // A conversation is left open on the panel, and the panel is where /assistant is not.
        await context.AddInitScriptAsync("window.localStorage.setItem('hatch.assistant.panel', JSON.stringify({ open: true, conversationId: 'c1', drafts: {} }));");

        await context.RouteAsync(new Regex(@"/api/conversations(/[^?]*)?(\?.*)?$"), async route =>
        {
            try
            {
                var request = route.Request;
                var uri = new Uri(request.Url);
                var path = uri.AbsolutePath;
                var s = current;

                object? body = path switch
                {
                    "/api/conversations/unseen" => new { count = 0 },
                    "/api/conversations/runners" => s.Runners,
                    "/api/conversations" when request.Method == "GET" => s.Conversation ? new[] { ConversationJson(s, false) } : Array.Empty<object>(),
                    "/api/conversations/c1" when request.Method == "GET" && s.Conversation => ConversationJson(s, true),
                    _ => null,
                };

                if (path == "/api/conversations/c1/events" && request.Method == "GET")
                {
                    var after = int.Parse(Regex.Match(uri.Query, @"after=(\d+)").Groups[1].Value);
                    var ahead = EventsOf(s).Where(e => (int)((dynamic)e).id > after).ToArray();
                    // The real read holds until a line arrives. Answering at once would spin.
                    if (ahead.Length == 0) await Task.Delay(2000);
                    await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(ahead, Web) });
                    return;
                }

                if (body is not null)
                {
                    await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(body, Web) });
                    return;
                }

                if (request.Method != "GET") lock (sent) sent.Add($"{request.Method} {path}{(request.PostData is null ? "" : " " + request.PostData)}");
                await route.FulfillAsync(new() { Status = path == "/api/conversations/c1" && !s.Conversation ? 404 : 204 });
            }
            catch (PlaywrightException)
            {
                // The page went away under a held read.
            }
        });
    }

    private const string ReadScript = """
        (root) => {
          const scope = document.querySelector(root);
          const notice = scope?.querySelector('.hatch-assistant-notice');
          const box = scope?.querySelector('textarea');
          const buttons = [...(scope?.querySelectorAll('button') ?? [])].map((b) => b.textContent.trim());
          return {
            notice: notice?.textContent.replace(/\s+/g, ' ').trim() ?? null,
            scope: scope?.textContent.replace(/\s+/g, ' ').trim() ?? null,
            placeholder: box?.getAttribute('placeholder') ?? null,
            boxDisabled: box?.disabled ?? null,
            buttons,
            links: [...(notice?.querySelectorAll('a') ?? [])].map((a) => a.getAttribute('href')),
            scroll: document.documentElement.scrollWidth,
            client: document.documentElement.clientWidth,
          };
        }
        """;

    private async Task Shot(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(120));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-states-{label}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    /// <summary>What each state must say, and what its box must do.</summary>
    private static void Check(Scenario s, JsonElement read, string where)
    {
        var notice = read.GetProperty("notice").GetString() ?? "";
        var buttons = read.GetProperty("buttons").EnumerateArray().Select(b => b.GetString()).ToArray();
        var placeholder = read.GetProperty("placeholder").GetString() ?? "";
        var disabled = read.GetProperty("boxDisabled").GetBoolean();
        var why = $"{s.Name}, {where}: {read}";

        Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), "the page scrolls sideways: " + why);

        switch (s.Name)
        {
            case "cut-off-live":
            case "cut-off-ended":
                Assert.Contains("The answer was cut off.", notice);
                Assert.Contains("Nimbus stopped answering", notice);
                Assert.Contains("Try again", buttons);
                Assert.False(disabled, why);
                break;
            case "out-of-usage":
                Assert.Contains("Nimbus is out of usage until", notice);
                Assert.Contains("Carry on with Pipette", buttons);
                Assert.True(disabled, "the box is not off: " + why);
                Assert.StartsWith("Send is off until", placeholder);
                break;
            case "signed-out":
                Assert.Contains("Its agent is signed out", notice);
                Assert.Contains("Sign the agent in on that machine.", notice);
                Assert.Contains("/runners/Nimbus", read.GetProperty("links").EnumerateArray().Select(l => l.GetString() ?? "").First());
                Assert.False(disabled, "Send is meant to stay on: " + why);
                break;
            case "not-starting":
                Assert.Contains("Its agent will not start", notice);
                Assert.False(disabled, why);
                break;
            case "paused":
                Assert.Contains("Nimbus is paused", notice);
                Assert.False(disabled, why);
                break;
            case "revoked":
                Assert.Contains("key is revoked", notice);
                Assert.Contains("New conversation on Pipette", buttons);
                Assert.True(disabled, why);
                Assert.DoesNotContain("Stop", buttons);
                break;
            case "off":
                Assert.Contains("switched off on this machine", notice);
                Assert.True(disabled, why);
                break;
            case "none-running":
                Assert.Contains("None of your runners is running", notice);
                Assert.Matches(@"Nimbuslast seen \d+ (second|minute)s? ago", notice);
                Assert.Contains("last seen 2 days ago", notice);
                Assert.Contains("hatch go-to-work", notice);
                break;
        }
    }

    private async Task WalkAsync(E2eHarness harness, Deadline deadline, string surface, string root, string readyPath, bool panel)
    {
        foreach (var s in Scenarios)
        {
            current = s;
            await harness.GoToAsync(deadline, readyPath);
            await harness.WaitForVisibleAsync(deadline, $"{root} .hatch-assistant-notice");
            // The notice is drawn from the second read, so let the first one settle.
            await deadline.BoundAsync("settling", () => harness.Page!.WaitForTimeoutAsync(250));
            var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript, root);
            output.WriteLine($"{surface} {s.Name}: {read}");
            Check(s, read, surface);
            await Shot(harness, deadline, $"{surface}-{s.Name}");
        }

        // No runner at all: the page says so and why the tokens are the owner's.
        if (!panel)
        {
            current = new("no-runner", []) { Conversation = false };
            await harness.GoToAsync(deadline, "assistant");
            await harness.WaitForVisibleAsync(deadline, ".hatch-empty");
            var empty = await harness.EvaluateAsync<string>(deadline, "reading the empty state", "() => document.querySelector('.hatch-empty').textContent");
            Assert.Contains("You have no runner yet", empty);
            Assert.Contains("the tokens it spends are yours", empty);
            await Shot(harness, deadline, $"{surface}-no-runner");
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task OnAComputer_EachStateSaysWhyAndWhatToDo_OnThePageAndInThePanel_AndTryAgainSendsTheSameMessage()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantStatesComputer");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            current = Scenarios[0];
            await harness.OpenAsync(deadline, baseUrl, "/assistant/c1", Answer);
            await harness.WaitForVisibleAsync(deadline, ".hatch-assistant-thread .hatch-assistant-notice");

            // Try again says the same message again, on the same conversation.
            await harness.ClickAsync(deadline, ".hatch-assistant-notice button:text-is(\"Try again\")");
            await deadline.BoundAsync("waiting for the send", async () =>
            {
                while (true)
                {
                    lock (sent) if (sent.Count > 0) return;
                    await Task.Delay(50);
                }
            });
            lock (sent) Assert.Equal(["POST /api/conversations/c1/messages {\"text\":\"And what is still open under DEMO-2?\"}"], sent);

            await WalkAsync(harness, deadline, "page", ".hatch-assistant-thread", "assistant/c1", panel: false);
            await WalkAsync(harness, deadline, "panel", "aside.hatch-assistant-panel", "/", panel: true);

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
    public async Task OnAPhone_EachStateFitsTheScreen()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantStatesPhone");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            current = Scenarios[0];
            await harness.OpenAsync(deadline, baseUrl, "/assistant/c1", Answer);
            await harness.WaitForVisibleAsync(deadline, ".hatch-assistant-thread .hatch-assistant-notice");

            await WalkAsync(harness, deadline, "phone", ".hatch-assistant-thread", "assistant/c1", panel: false);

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

    /// <summary>Brings what the screenshot is of into the middle of the view.</summary>
    private static Task Reveal(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, "scrolling the card into view", selector, "e => { e.scrollIntoView({ block: 'center' }); return true; }");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheRunnersPage_GivesItsOwnerTheSwitch_AndEveryoneElseTheState()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantStatesSwitch");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var puts = new List<string>();
        var off = false;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            RunnerDto Runner(string name, bool owner) => new(
                Name: name,
                Kind: "loop",
                FirstSeenAt: Now.AddHours(-2),
                LastSeenAt: Now,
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
                For: owner ? null : "an invented owner",
                CanControl: true,
                ApiKeyId: Guid.NewGuid(),
                Sessions:
                [
                    new RunnerSessionDto(
                        Id: 1,
                        Where: "example-host.invalid:/e2e/1",
                        Kind: "loop",
                        Host: null,
                        State: RunnerStates.Running,
                        StartedAt: Now.AddMinutes(-30),
                        LastSeenAt: Now,
                        EndedAt: null),
                ],
                ConversationsOff: owner ? off : true,
                CanSwitchConversations: owner);

            await harness.OpenAsync(deadline, baseUrl, $"/runners/{Owned}", async context =>
            {
                await context.RouteAsync(new Regex(@"/api/runners(\?.*)?$"), route => route.FulfillAsync(new()
                {
                    ContentType = "application/json",
                    Body = JsonSerializer.Serialize(new[] { Runner(Owned, true), Runner(Viewed, false) }, Web),
                }));

                await context.RouteAsync("**/api/runners/**", async route =>
                {
                    var request = route.Request;
                    var path = new Uri(request.Url).AbsolutePath;

                    if (request.Method == "PUT" && path == $"/api/runners/{Owned}/conversations")
                    {
                        lock (puts) puts.Add($"{path} {request.PostData}");
                        off = request.PostData?.Contains("false") == true;
                        await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(Runner(Owned, true), Web) });
                        return;
                    }

                    foreach (var name in new[] { Owned, Viewed })
                    {
                        if (request.Method == "GET" && path == $"/api/runners/{name}")
                        {
                            await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(Runner(name, name == Owned), Web) });
                            return;
                        }
                    }

                    await route.FulfillAsync(new() { Status = 204 });
                });
            });

            const string Box = "label:has-text(\"Answer conversations\") input[type=checkbox]";
            await harness.WaitForVisibleAsync(deadline, Box);
            await Reveal(harness, deadline, Box);
            Assert.True(await harness.Page!.Locator(Box).IsCheckedAsync(), "the owner's box should read on");
            output.WriteLine($"--- owner, on: {await harness.ScreenshotAsync(deadline, "assistant-states-switch-owner-on")}");

            await harness.ClickAsync(deadline, Box);
            await deadline.BoundAsync("waiting for the PUT", async () =>
            {
                while (true)
                {
                    lock (puts) if (puts.Count > 0) return;
                    await Task.Delay(50);
                }
            });
            lock (puts) Assert.Equal([$"/api/runners/{Owned}/conversations {{\"on\":false}}"], puts);
            await deadline.BoundAsync("waiting for the box to read off", async () =>
            {
                while (await harness.Page!.Locator(Box).IsCheckedAsync()) await Task.Delay(50);
            });
            await Reveal(harness, deadline, Box);
            output.WriteLine($"--- owner, off: {await harness.ScreenshotAsync(deadline, "assistant-states-switch-owner-off")}");

            // Somebody else's runner: the state, in words, and no box.
            await harness.GoToAsync(deadline, $"runners/{Viewed}");
            await harness.WaitForVisibleAsync(deadline, "text=Its owner has turned conversations off.");
            Assert.Equal(0, await harness.Page!.Locator(Box).CountAsync());
            await Reveal(harness, deadline, "text=Its owner has turned conversations off.");
            output.WriteLine($"--- not the owner: {await harness.ScreenshotAsync(deadline, "assistant-states-switch-viewer")}");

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
