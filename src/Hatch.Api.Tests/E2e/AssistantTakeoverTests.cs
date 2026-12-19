using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3702, drawn: the Assistant page offers to take a runner over, waits, holds it under a band and gives it back.
/// Each state is saved as a screenshot in both themes, on a computer and on a phone.
///
/// <para>A scratch database has no conversation and no runner, so the conversation's routes are the ones this case
/// answers itself, with <c>context.RouteAsync</c>, and a press changes what the next read says. The routes
/// themselves are covered by the takeover's own API cases. Everything else, and the bundle, is real.</para>
/// </summary>
public class AssistantTakeoverTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ConversationId = "6f1a0c1e-5f55-4d0a-9c35-3f0a6a8f6b11";

    private const string TurnId = "0b2d7a2e-3f64-4c45-8d6b-2f1b0e5c9a77";

    private const string NoTurn = "00000000-0000-0000-0000-000000000000";

    private const string At = "2026-03-01T12:00:00Z";

    private const string Band = ".hatch-assistant-band";

    private const string Offer = ".hatch-assistant-offer:not(.hatch-assistant-offer--waiting)";

    private const string Waiting = ".hatch-assistant-offer--waiting";

    /// <summary>What the stub says the board holds, and what was pressed on it.</summary>
    private sealed class Board
    {
        /// <summary><c>held</c>, <c>offer</c> or <c>idle</c>: the conversation the case opens on.</summary>
        public required string Scene { get; init; }

        /// <summary>The open takeover's state, or null with none.</summary>
        public string? State { get; set; }

        public string When { get; set; } = "after";

        public List<string> Presses { get; } = [];
    }

    private static object Line(int id, string turnId, string kind, string body) => new { id, turnId, kind, body, at = At };

    /// <summary>Half a minute past <paramref name="minutes"/>: an idle page reads its clock every 30 seconds.</summary>
    private static string Ago(int minutes) => DateTimeOffset.UtcNow.AddMinutes(-minutes - 0.5).ToString("O");

    private static object Conversation(Board board, bool withEvents)
    {
        var lines = new List<object>
        {
            Line(2, TurnId, "user", "The export page test times out. Can you fix it?"),
            Line(3, TurnId, "text", "The fix needs code. I can make it here if you hand me Nimbus."),
        };
        if (board.Scene == "offer" || board.Scene == "idle") lines.Add(Line(4, TurnId, "offer", "Take over?"));
        if (board.Scene == "held")
        {
            lines.Insert(0, Line(1, NoTurn, "takeover", "Took over after DEMO-18 finished · asked by you"));
            lines.Add(Line(5, NoTurn, "returned",
                "Given back.\n- cafe: work on demo-34-export-timeout-with-a-long-branch-name was stashed\n- site: on the trunk, clean"));
        }

        var onTicket = board.Scene == "offer";
        return new
        {
            id = ConversationId,
            runner = "Nimbus",
            state = "idle",
            stopRequested = false,
            tokens = 38400,
            cost = 0.41,
            createdAt = At,
            updatedAt = At,
            events = withEvents ? lines : null,
            title = "Why has DEMO-12 not moved",
            runnerState = onTicket ? "working" : "idle",
            runnerClaimKey = onTicket ? "DEMO-18" : null,
            machine = "galley",
            agent = "claude",
            unseen = false,
            takeover = board.State is null
                ? null
                : new
                {
                    state = board.State,
                    when = board.When,
                    askedAt = At,
                    heldAt = board.State == "asked" ? null : Ago(12),
                },
            hostClaimKey = onTicket ? "DEMO-18" : null,
            hostClaimedAt = onTicket ? Ago(14) : null,
        };
    }

    private static readonly object Runner = new
    {
        name = "Nimbus",
        state = "idle",
        where = "galley",
        agent = "claude",
        claimKey = (string?)null,
        why = (string?)null,
        lastSeenAt = At,
        live = true,
        paused = false,
        exhaustedUntil = (string?)null,
        agentDownKind = (string?)null,
        revoked = false,
    };

    private static Func<IBrowserContext, Task> Answer(Board board) => context =>
        context.RouteAsync(new Regex(@"/api/conversations(/|\?|$)"), async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;

            if (path.EndsWith("/takeover", StringComparison.Ordinal))
            {
                var sent = route.Request.PostData;
                board.Presses.Add(sent is null ? method : $"{method} {sent}");
                if (method == "DELETE") board.State = null;
                else
                {
                    board.State = "asked";
                    board.When = JsonDocument.Parse(sent!).RootElement.GetProperty("when").GetString()!;
                }
                await route.FulfillAsync(new() { Status = 204 });
                return;
            }

            // The real read is held until a line arrives; a short one keeps the page from asking in a tight loop.
            if (path.EndsWith("/events", StringComparison.Ordinal)) await Task.Delay(500);

            object? body = path switch
            {
                "/api/conversations" => new[] { Conversation(board, withEvents: false) },
                "/api/conversations/runners" => new[] { Runner },
                "/api/conversations/unseen" => new { count = 0 },
                _ when path.EndsWith("/receipts", StringComparison.Ordinal) => Array.Empty<object>(),
                _ when path.EndsWith("/events", StringComparison.Ordinal) => Array.Empty<object>(),
                _ when path.EndsWith("/seen", StringComparison.Ordinal) => null,
                _ => Conversation(board, withEvents: true),
            };

            if (body is null) await route.FulfillAsync(new() { Status = 204 });
            else await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(body) });
        });

    private const string ReadScript = """
        () => {
          const text = (selector) => document.querySelector(selector)?.innerText.replace(/\s+/g, ' ').trim() ?? null;
          const all = (selector) => [...document.querySelectorAll(selector)].map((e) => e.innerText.replace(/\s+/g, ' ').trim());
          const buttons = [...document.querySelectorAll(
            '.hatch-assistant-band button, .hatch-assistant-offer button, button.hatch-assistant-hint__link')];
          return {
            band: text('.hatch-assistant-band'),
            offer: text('.hatch-assistant-offer:not(.hatch-assistant-offer--waiting)'),
            waiting: text('.hatch-assistant-offer--waiting'),
            pills: all('.hatch-assistant-pill'),
            details: all('.hatch-assistant-pill__details li'),
            chip: text('.hatch-assistant-holds'),
            notice: text('.hatch-assistant-notice'),
            rail: text('aside.hatch-assistant-rail'),
            hint: text('.hatch-assistant-hint'),
            heights: buttons.map((b) => b.getBoundingClientRect().height),
            bandInView: (() => {
              const band = document.querySelector('.hatch-assistant-band')?.getBoundingClientRect();
              return band ? band.top >= 0 && band.bottom <= window.innerHeight : null;
            })(),
            scroll: document.documentElement.scrollWidth,
            client: document.documentElement.clientWidth,
          };
        }
        """;

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string name, bool phone)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);
        output.WriteLine($"{name}: {read}");
        Assert.Equal(JsonValueKind.Null, read.GetProperty("notice").ValueKind);
        Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), "the page scrolls sideways: " + read);
        if (phone)
            Assert.All(read.GetProperty("heights").EnumerateArray(), h => Assert.True(h.GetDouble() >= 44, "a button is under 44px tall: " + read));
        return read;
    }

    private static string Words(JsonElement read, string name) => read.GetProperty(name).GetString() ?? "";

    private async Task Shot(E2eHarness harness, Deadline deadline, string state)
    {
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-takeover-{state}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    private static Task Press(E2eHarness harness, Deadline deadline, string within, string name) =>
        deadline.BoundAsync($"pressing {name}", () =>
            harness.Page!.Locator(within).GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync());

    /// <summary>Held, then given back with the band's button.</summary>
    private async Task Held(E2eHarness harness, Deadline deadline, Board board, string baseUrl, bool phone)
    {
        var size = phone ? "phone" : "computer";
        await harness.OpenAsync(deadline, baseUrl, $"/assistant/{ConversationId}", Answer(board));
        await harness.WaitForVisibleAsync(deadline, Band);

        var read = await ReadAsync(harness, deadline, $"{size} held", phone);
        Assert.Contains("Nimbus is yours. Its loop is stopped. This conversation can change code in every repository Nimbus serves.", Words(read, "band"));
        Assert.Equal(2, read.GetProperty("pills").GetArrayLength());
        Assert.StartsWith("Took over after DEMO-18 finished", read.GetProperty("pills")[0].GetString());
        Assert.StartsWith("Given back.", read.GetProperty("pills")[1].GetString());
        Assert.Equal(2, read.GetProperty("details").GetArrayLength());
        Assert.Contains("Nimbus is yours: this conversation can change code.", Words(read, "hint"));
        Assert.True(read.GetProperty("bandInView").GetBoolean(), "the band is off the screen: " + read);
        if (!phone)
        {
            Assert.Equal("holds Nimbus", Words(read, "chip"));
            Assert.Contains("Taken over by you · 12 minutes", Words(read, "rail"));
        }
        await Shot(harness, deadline, $"held-{size}");

        await Press(harness, deadline, Band, "Give back");
        await harness.WaitForHiddenAsync(deadline, Band);
        Assert.Equal(["DELETE"], board.Presses);
    }

    /// <summary>Offered while the runner is on a ticket: after it, then now, then cancelled.</summary>
    private async Task Offered(E2eHarness harness, Deadline deadline, Board board, string baseUrl, bool phone)
    {
        var size = phone ? "phone" : "computer";
        await harness.OpenAsync(deadline, baseUrl, $"/assistant/{ConversationId}", Answer(board));
        await harness.WaitForVisibleAsync(deadline, Offer);

        var read = await ReadAsync(harness, deadline, $"{size} offer", phone);
        var offer = Words(read, "offer");
        Assert.Contains("Take over Nimbus? It stops taking tickets while this conversation holds it.", offer);
        Assert.Contains("Nimbus is working DEMO-18, 14 minutes so far.", offer);
        Assert.Contains("After DEMO-18", offer);
        Assert.Contains("Not now", offer);
        Assert.Contains("Reads only, beside the loop. Take over to change code.", Words(read, "hint"));
        if (!phone) Assert.Contains("Take over Nimbus", Words(read, "rail"));
        await Shot(harness, deadline, $"offer-{size}");

        await Press(harness, deadline, Offer, "After DEMO-18");
        await harness.WaitForVisibleAsync(deadline, Waiting);
        read = await ReadAsync(harness, deadline, $"{size} waiting", phone);
        Assert.Contains("Waiting for DEMO-18 to finish on Nimbus, 14 minutes so far", Words(read, "waiting"));
        await Shot(harness, deadline, $"waiting-{size}");

        await Press(harness, deadline, Waiting, "Take over now");
        await harness.WaitForVisibleAsync(deadline, $"{Waiting}:has-text(\"Setting DEMO-18 aside on Nimbus\")");

        await Press(harness, deadline, Waiting, "Cancel");
        await harness.WaitForHiddenAsync(deadline, Waiting);
        Assert.Equal(["""POST {"when":"after"}""", """POST {"when":"now"}""", "DELETE"], board.Presses);
        // The offer was taken up, so withdrawing the ask does not bring it back.
        Assert.False(await harness.IsVisibleAsync(deadline, Offer), "the offer came back after Cancel");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task OnAComputer_AHeldRunnerIsBanded_AndGivenBack() =>
        Case("AssistantTakeoverHeld", profile: null, new Board { Scene = "held", State = "held" },
            (h, d, b, url) => Held(h, d, b, url, phone: false));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task OnAPhone_AHeldRunnerIsBanded_AndGivenBack() =>
        Case("AssistantTakeoverHeldPhone", DeviceProfile.IPhone14Pro, new Board { Scene = "held", State = "held" },
            (h, d, b, url) => Held(h, d, b, url, phone: true));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task OnAComputer_ARunnerOnATicketIsOffered_WaitedFor_AndCancelled() =>
        Case("AssistantTakeoverOffer", profile: null, new Board { Scene = "offer" },
            (h, d, b, url) => Offered(h, d, b, url, phone: false));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task OnAPhone_ARunnerOnATicketIsOffered_WaitedFor_AndCancelled() =>
        Case("AssistantTakeoverOfferPhone", DeviceProfile.IPhone14Pro, new Board { Scene = "offer" },
            (h, d, b, url) => Offered(h, d, b, url, phone: true));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task OnAComputer_AnIdleRunnerIsOfferedOnce_AndTheHintOpensItAgain() =>
        Case("AssistantTakeoverIdle", profile: null, new Board { Scene = "idle" }, async (harness, deadline, board, url) =>
        {
            await harness.OpenAsync(deadline, url, $"/assistant/{ConversationId}", Answer(board));
            await harness.WaitForVisibleAsync(deadline, Offer);
            var read = await ReadAsync(harness, deadline, "computer idle offer", phone: false);
            Assert.DoesNotContain("is working", Words(read, "offer"));
            Assert.DoesNotContain("After", Words(read, "offer"));
            await Shot(harness, deadline, "idle-computer");

            await Press(harness, deadline, Offer, "Not now");
            await harness.WaitForHiddenAsync(deadline, Offer);
            await harness.ClickAsync(deadline, "button.hatch-assistant-hint__link");
            await harness.WaitForVisibleAsync(deadline, Offer);

            await Press(harness, deadline, Offer, "Take over");
            await harness.WaitForVisibleAsync(deadline, $"{Waiting}:has-text(\"Waiting for Nimbus to stand down\")");
            Assert.Equal(["""POST {"when":"after"}"""], board.Presses);
        });

    private static async Task Case(
        string name, DeviceProfile? profile, Board board, Func<E2eHarness, Deadline, Board, string, Task> body)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        if (profile == DeviceProfile.IPhone14Pro) Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            await body(harness, deadline, board, baseUrl);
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
