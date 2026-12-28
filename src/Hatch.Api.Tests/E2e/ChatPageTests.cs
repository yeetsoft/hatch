using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Hatch.Contracts;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The Chat screen, rendered: <c>/chat</c> on the wall-off host, where the local
/// person is the admin, with a fake chat provider standing in for Slack. Two
/// workspaces are connected by typing tokens into the form, a refused token
/// shows the provider's sentence, a token is replaced, and a workspace is removed
/// only after its dialog is confirmed. At no point is a token on the page. Run at
/// the desktop profile and at <c>iPhone 14 Pro</c>, where nothing may run off the
/// screen; the page is saved as a screenshot under the case's artifact directory.
/// </summary>
public class ChatPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Form = "form.hatch-chat-add";

    private const string WhatsNew = "button:text-is(\"What's new in the manifest\")";

    /// <summary>The sentence <c>SlackChatProvider</c> gives for <c>not_in_channel</c>; the fake refuses C2 with it.</summary>
    private const string NotInvitedSentence = "the app has not been invited to that channel; in Slack, add Hatch to it";

    /// <summary>What Slack says when it will not open Globex's connection. Holds no token.</summary>
    private const string SocketModeOffSentence = "Socket Mode is turned off for this app";

    private const string NotInvitedHint = "Not invited yet. In Slack, open the channel and add Hatch.";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Chat_BindsSetsUpRoomsAndSendsATest_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunAsync("ChatDesktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Chat_BindsSetsUpRoomsAndSendsATest_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("ChatPhone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Chat_ListsWorkspacesRoomsAndChannelsByName_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunOrderAsync("ChatOrderDesktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Chat_ListsWorkspacesRoomsAndChannelsByName_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunOrderAsync("ChatOrderPhone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RoomCard_ShowsAndEditsTheReportSchedule_AtTheDeskProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunScheduleAsync("ChatScheduleDesktop", "desktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RoomCard_ShowsAndEditsTheReportSchedule_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunScheduleAsync("ChatSchedulePhone", "iPhone 14 Pro", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RoomCard_ShowsAndEditsTheReadinessSchedule_AtTheDeskProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunReadinessAsync("ChatReadinessDesktop", "desktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RoomCard_ShowsAndEditsTheReadinessSchedule_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunReadinessAsync("ChatReadinessPhone", "iPhone 14 Pro", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RoomCard_ShowsAndEditsTheFlowSchedule_AtTheDeskProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunFlowAsync("ChatFlowDesktop", "desktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task RoomCard_ShowsAndEditsTheFlowSchedule_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunFlowAsync("ChatFlowPhone", "iPhone 14 Pro", DeviceProfile.IPhone14Pro);
    }

    /// <summary>
    /// Acme's tickets are born in a column the admin picks: the select starts on the column marked for filing, offers
    /// no done or deferred column, saves a pick at once (the server answers with it), and a pick of the first
    /// choice clears it again.
    /// </summary>
    /// <summary>The Listening field of a workspace's card: its label, hint and what Hatch hears.</summary>
    private static string ListenField(string workspace) =>
        $"section.hatch-chat-workspace[aria-label=\"{workspace}\"] .hatch-field:has(.hatch-chat-listen)";

    private async Task AssertTicketColumnAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        const string Select = "select[aria-label=\"Ticket column for Acme\"]";
        await harness.WaitForVisibleAsync(deadline, Select);

        var options = await harness.EvaluateAsync<string[]>(
            deadline, "reading the column choices",
            $"() => [...document.querySelector('{Select}').options].map(o => o.value + '|' + o.textContent)");
        Assert.Equal("|The column marked for filing", options[0]);
        Assert.True(options.Length > 1, "no column is offered");
        var chosen = options[1].Split('|')[0];
        Assert.False(string.IsNullOrEmpty(chosen));
        Assert.Equal("", await harness.EvaluateAsync<string>(deadline, "reading the select", $"() => document.querySelector('{Select}').value"));

        // On a laptop the choice does not push a row's Remove off the screen.
        if (profile is null)
        {
            var edge = await harness.EvaluateAsync<double[]>(
                deadline, "measuring the row's Remove",
                "() => [Math.max(...[...document.querySelectorAll('.hatch-chat-workspace button')].map(b => b.getBoundingClientRect().right)), window.innerWidth]");
            output.WriteLine($"the rightmost row button ends at {edge[0]}, screen {edge[1]}");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-ticket-column"));
            Assert.True(edge[0] <= edge[1], $"a row's button runs off the screen: {edge[0]} > {edge[1]}");
        }

        // On a phone the select is a finger's height and sits inside the screen.
        if (profile is not null)
        {
            var box = await harness.EvaluateAsync<double[]>(
                deadline, "measuring the select",
                $"() => {{ const r = document.querySelector('{Select}').getBoundingClientRect(); return [r.height, r.left, r.right, window.innerWidth]; }}");
            output.WriteLine($"ticket column select: height {box[0]}, left {box[1]}, right {box[2]}, screen {box[3]}");
            Assert.True(box[0] >= 44, $"the select is {box[0]}px tall, under 44px");
            Assert.True(box[1] >= 0 && box[2] <= box[3], "the select runs off the screen");
            await harness.EvaluateAsync<bool>(
                deadline, "bringing the select into view",
                $"() => {{ document.querySelector('{Select}').scrollIntoView({{ block: 'center' }}); return true; }}");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-ticket-column"));
        }

        await harness.SelectOptionAsync(deadline, Select, chosen);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the pick to be saved",
            $"async () => (await (await fetch('/api/chat/workspaces')).json()).find(w => w.name === 'Acme').filingStatusId === {chosen}");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the select to keep the pick",
            $"() => document.querySelector('{Select}').value === '{chosen}'");

        await harness.SelectOptionAsync(deadline, Select, "");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the pick to be cleared",
            $"async () => (await (await fetch('/api/chat/workspaces')).json()).find(w => w.name === 'Acme').filingStatusId == null");
    }

    /// <summary>
    /// Globex is connected before Acme, and Acme's channels come from Slack out of order. The table, the Rooms on cards,
    /// the channels under Add a room and the rooms themselves all read by name, and a room just added takes its place.
    /// </summary>
    private async Task RunOrderAsync(string name, DeviceProfile? profile)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            var provider = new FakeChatProvider();
            provider.Channels[FakeChatProvider.AcmeToken] =
            [
                new("C1", "general", false, true),
                new("C2", "announcements", false, true),
                new("C3", "leaders", true, true),
            ];
            provider.Channels[FakeChatProvider.GlobexToken] = [new("C9", "lobby", false, true)];

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, services =>
            {
                services.RemoveAll<IChatProvider>();
                services.AddSingleton<IChatProvider>(provider);
            },
            secretKey: Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

            await harness.OpenAsync(deadline, baseUrl, "/chat");
            await harness.WaitForTopBarAsync(deadline);

            // Globex first, so the server's oldest-first order is the reverse of the name order.
            await ConnectAsync(harness, deadline, FakeChatProvider.GlobexToken);
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] h2:text-is(\"Globex\")");
            await ConnectAsync(harness, deadline, FakeChatProvider.AcmeToken);
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] h2:text-is(\"Acme\")");

            var rows = await harness.EvaluateAsync<string[]>(
                deadline, "reading the cards' names", "() => [...document.querySelectorAll('section.hatch-chat-workspace h2')].map(e => e.textContent)");
            Assert.Equal(["Acme", "Globex"], rows.Where(r => r is "Acme" or "Globex"));
            var cards = await harness.EvaluateAsync<string[]>(
                deadline, "reading the Rooms on headings",
                "() => [...document.querySelectorAll('h2.hatch-chat-heading')].map(e => e.textContent).filter(t => t.startsWith('Rooms on'))");
            Assert.Equal(["Rooms on Acme", "Rooms on Globex"], cards);

            // The channels are listed by name, not the order Slack gave.
            const string acmeRooms = "[aria-label=\"Rooms on Acme\"]";
            await harness.ClickAsync(deadline, acmeRooms + " button:text-is(\"Add a room\")");
            await harness.WaitForVisibleAsync(deadline, acmeRooms + " ul.hatch-chat-picker");
            Assert.Equal(
                ["#announcements", "#general", "#leaders"],
                await harness.EvaluateAsync<string[]>(
                    deadline, "reading the channels",
                    $"() => [...document.querySelectorAll('{acmeRooms} li.hatch-chat-channel strong')].map(e => e.textContent)"));
            output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-order-channels"));

            // Add general, then leaders, then announcements: each lands in its place, not at the end.
            foreach (var channel in new[] { "general", "leaders", "announcements" })
            {
                await harness.ClickAsync(deadline, acmeRooms + $" button[aria-label=\"Add {channel}\"]");
                await harness.WaitForVisibleAsync(deadline, acmeRooms + $" section[aria-label=\"Room {channel}\"]");
            }

            Assert.Equal(
                ["Room announcements", "Room general", "Room leaders"],
                await harness.EvaluateAsync<string[]>(
                    deadline, "reading the rooms",
                    $"() => [...document.querySelectorAll('{acmeRooms} section[aria-label^=\"Room \"]')].map(e => e.getAttribute('aria-label'))"));
            await AssertFitsAsync(harness, deadline, profile);
            output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-order-rooms"));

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

    private async Task RunAsync(string name, DeviceProfile? profile)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            // Held, so the case can say what each workspace's token can see and which channel refuses a post.
            var provider = new FakeChatProvider();
            // Acme's token is replaced part way through the case, so both of its tokens see the same channels.
            provider.Channels[FakeChatProvider.AcmeToken] =
            [
                new("C1", "general", false, true),
                new("C2", "announcements", false, false),
                new("C3", "leaders", true, true),
            ];
            provider.Channels[FakeChatProvider.AcmeNewToken] = provider.Channels[FakeChatProvider.AcmeToken];
            provider.Channels[FakeChatProvider.GlobexToken] = [new("C9", "lobby", false, true)];
            provider.PostRefusals["C2"] = NotInvitedSentence;
            // Acme's app token listens with the fake's default script. Globex's is refused. Initech's never opens and never
            // refuses, so its row stays at Not listening yet.
            provider.Listens[FakeChatProvider.GlobexAppToken] = new ListenScript { End = ChatListenEnd.Refused(SocketModeOffSentence) };
            provider.Listens[FakeChatProvider.InitechAppToken] = new ListenScript { CallOpened = false };

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, services =>
            {
                services.RemoveAll<IChatProvider>();
                services.AddSingleton<IChatProvider>(provider);
            },
            // A token is sealed under a key, and a host with none refuses to connect a workspace.
            // Made here at run time: no key, real or example, goes in a tracked file.
            secretKey: Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

            await harness.OpenAsync(deadline, baseUrl, "/chat");
            await harness.WaitForTopBarAsync(deadline);

            // Nothing connected yet, and the manifest is there to copy.
            await harness.WaitForVisibleAsync(deadline, ".hatch-empty__message:text-is(\"No workspace is connected.\")");
            await harness.WaitForVisibleAsync(deadline, "pre.hatch-chat-manifest");
            Assert.Contains(
                FakeChatProvider.ManifestText,
                await harness.EvaluateAsync<string>(deadline, "reading the manifest", "() => document.querySelector('pre.hatch-chat-manifest').textContent"));
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-empty"));
            // With no workspace there is no app to compare with.
            Assert.Equal(0, await CountAsync(harness, deadline, WhatsNew));

            await ConnectAsync(harness, deadline, FakeChatProvider.AcmeToken);
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] h2:text-is(\"Acme\")");
            await ConnectAsync(harness, deadline, FakeChatProvider.GlobexToken);
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] h2:text-is(\"Globex\")");

            Assert.Equal(
                2,
                await harness.EvaluateAsync<int>(deadline, "counting the rows", "() => document.querySelectorAll('section.hatch-chat-workspace').length"));
            Assert.Equal(
                2,
                await harness.EvaluateAsync<int>(
                    deadline, "counting Token set",
                    "() => [...document.querySelectorAll('.hatch-chat-workspace .hatch-chat-value')].filter(v => v.textContent === 'Token set').length"));
            await AssertNoTokenOnPageAsync(harness, deadline);

            await AssertManifestChangesShownAsync(harness, deadline, profile, provider);

            await AssertFilingEmojiAsync(harness, deadline, profile);
            await AssertTypeEmojiAsync(harness, deadline, profile);

            // A token the provider refuses says the provider's sentence, adds nothing, and leaves the box empty.
            await ConnectAsync(harness, deadline, FakeChatProvider.RefusedToken);
            await harness.WaitForVisibleAsync(deadline, $"{Form} .text-danger:text-is(\"{FakeChatProvider.RefusalSentence}\")");
            Assert.Equal(
                2,
                await harness.EvaluateAsync<int>(deadline, "counting the rows", "() => document.querySelectorAll('section.hatch-chat-workspace').length"));
            await AssertNoTokenOnPageAsync(harness, deadline);

            // The same workspace's new token is taken.
            await deadline.BoundAsync(
                "typing the replacement token",
                () => harness.Page!.FillAsync("input[aria-label=\"New token for Acme\"]", FakeChatProvider.AcmeNewToken));
            await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] button:has-text(\"Replace token\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the replacement box to empty",
                "() => document.querySelector('input[aria-label=\"New token for Acme\"]').value === ''");
            await AssertNoTokenOnPageAsync(harness, deadline);

            // Both start with no app-level token. Acme is given one; Globex stays without, so the page
            // shows one of each.
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] .hatch-chat-apptoken__state:text-is(\"No app token\")");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] .hatch-chat-apptoken__state:text-is(\"No app token\")");
            // With no app token there is nothing to listen with, and no listening state in either row.
            Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-chat-workspace .hatch-chat-listen"));
            await deadline.BoundAsync(
                "typing the app-level token",
                () => harness.Page!.FillAsync("input[aria-label=\"App-level token for Acme\"]", FakeChatProvider.AcmeAppToken));
            await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] button:has-text(\"Set app token\")");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] .hatch-chat-apptoken__state:text-is(\"App token set\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the app token box to empty",
                "() => document.querySelector('input[aria-label=\"App-level token for Acme\"]').value === ''");
            await AssertNoTokenOnPageAsync(harness, deadline);

            // A refused app-level token says the provider's sentence, leaves the box empty, and changes nothing.
            await deadline.BoundAsync(
                "typing the refused app-level token",
                () => harness.Page!.FillAsync("input[aria-label=\"App-level token for Acme\"]", FakeChatProvider.RefusedAppToken));
            await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] button:has-text(\"Replace app token\")");
            await harness.WaitForVisibleAsync(deadline, $"section.hatch-chat-workspace[aria-label=\"Acme\"] .text-danger:text-is(\"{FakeChatProvider.AppRefusalSentence}\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the app token box to empty after the refusal",
                "() => document.querySelector('input[aria-label=\"App-level token for Acme\"]').value === ''");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] .hatch-chat-apptoken__state:text-is(\"App token set\")");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] .hatch-chat-apptoken__state:text-is(\"No app token\")");
            await AssertNoTokenOnPageAsync(harness, deadline);

            await AssertTicketColumnAsync(harness, deadline, profile);

            await AssertFitsAsync(harness, deadline, profile);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-two-workspaces"));

            await AssertListeningShownAsync(harness, deadline, profile, provider);

            await AssertJoiningShownAsync(harness, deadline, profile, provider);

            await BindAndSetUpRoomsAsync(harness, deadline, baseUrl, provider, profile);

            await AssertDeliveryShownAsync(harness, deadline, profile);

            // Remove asks first, names the workspace, and removes nothing until it is confirmed.
            await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] button:text-is(\"Remove\")");
            await harness.WaitForVisibleAsync(deadline, "[aria-modal=\"true\"]:has-text(\"Remove Globex?\")");
            await harness.ClickAsync(deadline, "[aria-modal=\"true\"] button:text-is(\"Leave it\")");
            await harness.WaitForHiddenAsync(deadline, "[aria-modal=\"true\"]");
            Assert.True(await harness.IsVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] h2:text-is(\"Globex\")"), "Globex was removed without being confirmed");

            await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] button:text-is(\"Remove\")");
            await harness.WaitForVisibleAsync(deadline, "[aria-modal=\"true\"]:has-text(\"Remove Globex?\")");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-remove-asks"));
            await harness.ClickAsync(deadline, "[aria-modal=\"true\"] button:text-is(\"Remove\")");
            await harness.WaitForHiddenAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] h2:text-is(\"Globex\")");
            Assert.True(await harness.IsVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] h2:text-is(\"Acme\")"), "Acme went with Globex");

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
    /// What's new in the manifest: under each workspace's name, the lines that app lacks, or that it lacks
    /// none. Pressed again, it is put away.
    /// </summary>
    private async Task AssertManifestChangesShownAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile, FakeChatProvider provider)
    {
        const string acme = "section[aria-label=\"What's new for Acme\"]";
        const string globex = "section[aria-label=\"What's new for Globex\"]";

        provider.ManifestChanges[FakeChatProvider.AcmeToken] =
        [
            new("oauth_config.scopes.bot", "\"reactions:read\",\n\"commands\""),
            new("settings.event_subscriptions.bot_events", "\"reaction_added\""),
        ];

        await harness.ClickAsync(deadline, WhatsNew);
        await harness.WaitForVisibleAsync(deadline, acme + " h4:text-is(\"oauth_config.scopes.bot\")");
        await harness.WaitForVisibleAsync(deadline, acme + " h4:text-is(\"settings.event_subscriptions.bot_events\")");
        Assert.Contains("\"commands\"", await TextAsync(harness, deadline, acme + " pre[aria-label=\"oauth_config.scopes.bot\"]"));
        Assert.Contains("Change nothing else", await TextAsync(harness, deadline, acme));
        await harness.WaitForVisibleAsync(deadline, globex + " p:text-is(\"This app has everything. There is nothing to add.\")");
        Assert.Equal(0, await CountAsync(harness, deadline, globex + " pre"));

        // Pasting an app's own manifest and pressing Merge adds what it lacks, entirely on the page: no request.
        await harness.Page!.FillAsync(
            acme + " textarea",
            """
            {"display_information":{"name":"Quacker","description":"A test app"},"oauth_config":{"scopes":{"bot":["app_mentions:read"]}},"settings":{"event_subscriptions":{"bot_events":[]}}}
            """);

        // Counted from the press, and only writes: a read after the press is the page reading for itself (a window
        // focus re-reads what the page shows), and Merge never reads. A write would be the pasted text leaving. Not the client
        // logger's timed flush either.
        var writes = new System.Collections.Concurrent.ConcurrentQueue<string>();
        harness.Page!.Request += (_, request) =>
        {
            if (request.Url.Contains("/api/") && !request.Url.EndsWith("/api/ui-logs") && request.Method != "GET") writes.Enqueue($"{request.Method} {request.Url}");
        };
        await harness.ClickAsync(deadline, acme + " button:text-is(\"Merge\")");
        await harness.WaitForVisibleAsync(deadline, acme + " pre[aria-label=\"Merged manifest for Acme\"]");
        var merged = await TextAsync(harness, deadline, acme + " pre[aria-label=\"Merged manifest for Acme\"]");
        Assert.Contains("A test app", merged);
        Assert.Contains("app_mention", merged);
        Assert.Contains("settings.event_subscriptions.bot_events", await TextAsync(harness, deadline, acme + " .hatch-chat-merge__changes"));
        Assert.True(writes.IsEmpty, "Merge sent: " + string.Join(" | ", writes));

        // Text that is not JSON is refused, with no merged manifest.
        await harness.Page!.FillAsync(globex + " textarea", "not json");
        await harness.ClickAsync(deadline, globex + " button:text-is(\"Merge\")");
        await harness.WaitForVisibleAsync(deadline, globex + " .text-danger");
        Assert.Equal(0, await CountAsync(harness, deadline, globex + " pre"));

        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-manifest-changes"));

        await harness.ClickAsync(deadline, WhatsNew);
        await harness.WaitForHiddenAsync(deadline, acme);
    }

    /// <summary>
    /// Save sits beside its box, not under it: the button's top is within the input's vertical span.
    /// </summary>
    private static async Task AssertSaveBesideBoxAsync(E2eHarness harness, Deadline deadline, string form)
    {
        var input = await deadline.BoundAsync("measuring the box", () => harness.Page!.Locator(form + " input").BoundingBoxAsync());
        var save = await deadline.BoundAsync("measuring Save", () => harness.Page!.Locator(form + " button:text-is(\"Save\")").BoundingBoxAsync());
        Assert.NotNull(input);
        Assert.NotNull(save);
        Assert.True(
            save!.Y >= input!.Y - 1 && save.Y <= input.Y + input.Height,
            $"Save (top {save.Y}) should sit beside the box (top {input.Y}, height {input.Height}), not under it");
    }

    /// <summary>
    /// The filing emoji: off until set, a save persists the name with its colons taken off, and the
    /// state line says what adding it to a message does. Set on Acme alone, so Globex's row still says Off.
    /// </summary>
    private async Task AssertFilingEmojiAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        const string acmeState = "section.hatch-chat-workspace[aria-label=\"Acme\"] .hatch-chat-filingemoji__state";
        const string globexState = "section.hatch-chat-workspace[aria-label=\"Globex\"] .hatch-chat-filingemoji__state";

        await harness.WaitForVisibleAsync(deadline, $"{acmeState}:text-is(\"Off\")");
        await harness.WaitForVisibleAsync(deadline, $"{globexState}:text-is(\"Off\")");

        await deadline.BoundAsync(
            "typing the filing emoji",
            () => harness.Page!.FillAsync("input[aria-label=\"Filing emoji for Acme\"]", " :ticket: "));
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Filing emoji for Acme\"]) .hatch-setting-note:text-is(\"Not saved\")");
        await AssertSaveBesideBoxAsync(harness, deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Filing emoji for Acme\"])");
        await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Filing emoji for Acme\"]) button:text-is(\"Save\")");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Filing emoji for Acme\"]) .hatch-setting-note:text-is(\"Saved\")");
        await harness.WaitForVisibleAsync(deadline, $"{acmeState}:text-is(\":ticket:\")");
        await harness.WaitForVisibleAsync(deadline, $"{globexState}:text-is(\"Off\")");
        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-filing-emoji"));
    }

    /// <summary>
    /// The type emoji: with none saved the line names no filing, and a saved pattern adds that reacting with one of
    /// them files the message as that type. Set on Acme alone.
    /// </summary>
    private async Task AssertTypeEmojiAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        const string acmeState = "section.hatch-chat-workspace[aria-label=\"Acme\"] .hatch-chat-typeemoji__state";
        const string globexState = "section.hatch-chat-workspace[aria-label=\"Globex\"] .hatch-chat-typeemoji__state";

        await harness.WaitForVisibleAsync(deadline, $"{acmeState}:text-is(\"Standard emoji, with the type\")");

        await deadline.BoundAsync(
            "typing the type emoji",
            () => harness.Page!.FillAsync("input[aria-label=\"Type emoji for Acme\"]", "issue-{type}"));
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Type emoji for Acme\"]) .hatch-setting-note:text-is(\"Not saved\")");
        await AssertSaveBesideBoxAsync(harness, deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Type emoji for Acme\"])");
        await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Type emoji for Acme\"]) button:text-is(\"Save\")");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] form:has(input[aria-label=\"Type emoji for Acme\"]) .hatch-setting-note:text-is(\"Saved\")");
        await harness.WaitForVisibleAsync(deadline, $"{acmeState}:text-is(\"Posts read shipped :issue-task:. Reacting with :issue-bug: files a bug.\")");
        await harness.WaitForVisibleAsync(deadline, $"{globexState}:text-is(\"Standard emoji, with the type\")");
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-type-emoji"));
    }

    /// <summary>
    /// Binds projects to the workspaces, sets channels up as rooms, narrows a room to chosen projects, and sends
    /// test messages: the part of the page that does something with a connected workspace. Run through the page the
    /// way an admin would, with the fake provider standing in for Slack.
    /// </summary>
    private async Task BindAndSetUpRoomsAsync(E2eHarness harness, Deadline deadline, string baseUrl, FakeChatProvider provider, DeviceProfile? profile)
    {
        var seeded = await deadline.BoundAsync("filing three projects", () => SeedProjectsAsync(baseUrl));
        Assert.Equal(3, seeded.Length);

        // The page reads the projects when it opens, so open it again.
        await harness.GoToAsync(deadline, "/chat");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] h2:text-is(\"Acme\")");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] h2:text-is(\"Globex\")");

        const string acmeBound = "[aria-label=\"Projects bound to Acme\"]";
        const string globexBound = "[aria-label=\"Projects bound to Globex\"]";
        const string acmeRooms = "[aria-label=\"Rooms on Acme\"]";
        const string globexRooms = "[aria-label=\"Rooms on Globex\"]";
        const string general = acmeRooms + " section[aria-label=\"Room general\"]";
        const string generalChosen = general + " [aria-label=\"Projects general carries\"]";

        // Every project is offered, none is bound yet, and there is no room. The projects are read apart from the
        // workspaces, so wait for them before counting.
        await harness.WaitForVisibleAsync(deadline, acmeBound + " label:has-text(\"CHC\")");
        Assert.Equal(3, await CountAsync(harness, deadline, acmeBound + " input[type=checkbox]"));
        Assert.Equal(0, await CountAsync(harness, deadline, acmeBound + " input:checked"));
        await harness.WaitForVisibleAsync(deadline, acmeRooms + " :text(\"No room is set up on Acme.\")");

        // Bind two projects to Acme and one to Globex.
        await SetCheckboxAsync(harness, deadline, acmeBound, "CHA", true);
        await SetCheckboxAsync(harness, deadline, acmeBound, "CHB", true);
        await SetCheckboxAsync(harness, deadline, globexBound, "CHC", true);
        Assert.Equal(2, await CountAsync(harness, deadline, acmeBound + " input:checked"));
        Assert.Equal(1, await CountAsync(harness, deadline, globexBound + " input:checked"));
        await AssertNoTokenOnPageAsync(harness, deadline);

        // Add a room on Acme: the channels are read now, and the one the app has not joined says so.
        await harness.ClickAsync(deadline, acmeRooms + " button:text-is(\"Add a room\")");
        await harness.WaitForVisibleAsync(deadline, acmeRooms + " ul.hatch-chat-picker");
        Assert.Equal(3, await CountAsync(harness, deadline, acmeRooms + " li.hatch-chat-channel"));
        Assert.Contains(NotInvitedHint, await TextAsync(harness, deadline, acmeRooms + " li.hatch-chat-channel:has-text(\"announcements\")"));
        Assert.DoesNotContain(NotInvitedHint, await TextAsync(harness, deadline, acmeRooms + " li.hatch-chat-channel:has-text(\"general\")"));
        Assert.Contains("Private", await TextAsync(harness, deadline, acmeRooms + " li.hatch-chat-channel:has-text(\"leaders\")"));
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-channel-picker"));

        await harness.ClickAsync(deadline, acmeRooms + " button[aria-label=\"Add general\"]");
        await harness.WaitForVisibleAsync(deadline, general);
        await harness.WaitForVisibleAsync(deadline, acmeRooms + " li.hatch-chat-channel:has-text(\"general\") :text(\"Already a room\")");
        Assert.True(
            await harness.EvaluateAsync<bool>(
                deadline, "reading the Add general button",
                "() => document.querySelector('[aria-label=\"Rooms on Acme\"] button[aria-label=\"Add general\"]').disabled"),
            "a channel that is already a room can be added again");

        // A new room starts with every switch off, carrying every bound project.
        Assert.Equal(0, await CountAsync(harness, deadline, general + " [aria-label=\"What it posts\"] input:checked"));
        Assert.Equal(1, await CountAsync(harness, deadline, general + " input[type=radio]:checked"));
        Assert.Equal(0, await CountAsync(harness, deadline, generalChosen));

        // The switch for problems that belong to no project says what else it carries.
        Assert.Equal(
            "Also the goose stopping, backups needing a person, and runner failures.",
            (await TextAsync(harness, deadline, general + " .hatch-chat-room__hint")).Trim());

        // And on Globex: a room of its own, whose chosen list could only ever be Globex's projects.
        await harness.ClickAsync(deadline, globexRooms + " button:text-is(\"Add a room\")");
        await harness.WaitForVisibleAsync(deadline, globexRooms + " li.hatch-chat-channel:has-text(\"lobby\")");
        await harness.ClickAsync(deadline, globexRooms + " button[aria-label=\"Add lobby\"]");
        await harness.WaitForVisibleAsync(deadline, globexRooms + " section[aria-label=\"Room lobby\"]");
        await SetCheckboxAsync(harness, deadline, globexRooms + " [aria-label=\"What it posts\"]", "Questions", true);
        await SetCheckboxAsync(harness, deadline, globexRooms + " [aria-label=\"What it posts\"]", "Problems", true);
        await AssertNoTokenOnPageAsync(harness, deadline);

        // A switch saves on its own.
        await SetCheckboxAsync(harness, deadline, general + " [aria-label=\"What it posts\"]", "Changelog", true);
        Assert.Equal(1, await CountAsync(harness, deadline, general + " [aria-label=\"What it posts\"] input:checked"));

        // File every message is apart from the posts, off until ticked, and saves on its own both ways.
        var files = general + " [aria-label=\"What it files\"]";
        Assert.Equal(0, await CountAsync(harness, deadline, files + " input:checked"));
        Assert.Equal(
            "Every message a person posts here becomes a ticket. Hatch must be in the channel.",
            (await TextAsync(harness, deadline, files + " .hatch-chat-room__hint")).Trim());
        await SetCheckboxAsync(harness, deadline, files, "File every message", true);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-files-messages"));
        await SetCheckboxAsync(harness, deadline, files, "File every message", false);
        Assert.Equal(1, await CountAsync(harness, deadline, general + " [aria-label=\"What it posts\"] input:checked"));

        // Chosen projects, none ticked: the room says it carries nothing.
        await ChooseScopeAsync(harness, deadline, general, "Chosen projects");
        await harness.WaitForVisibleAsync(deadline, general + " p:text-is(\"This room carries no project.\")");

        // Only Acme's own bound projects are offered, not Globex's.
        Assert.Equal(2, await CountAsync(harness, deadline, generalChosen + " input[type=checkbox]"));
        Assert.DoesNotContain("CHC", await TextAsync(harness, deadline, generalChosen));

        await SetCheckboxAsync(harness, deadline, generalChosen, "CHA", true);
        await SetCheckboxAsync(harness, deadline, generalChosen, "CHB", true);
        await harness.WaitForHiddenAsync(deadline, general + " p:text-is(\"This room carries no project.\")");
        Assert.Equal(2, await CountAsync(harness, deadline, generalChosen + " input:checked"));
        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-rooms"));

        // Unbinding the second project takes it from the room's chosen list; the page re-reads, it does not guess.
        await SetCheckboxAsync(harness, deadline, acmeBound, "CHB", false);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the chosen list to lose CHB",
            "(s) => document.querySelectorAll(s + ' input[type=checkbox]').length === 1", generalChosen);
        Assert.Equal(1, await CountAsync(harness, deadline, generalChosen + " input:checked"));
        Assert.DoesNotContain("CHB", await TextAsync(harness, deadline, generalChosen));

        // Unbinding the first leaves a room that carries nothing, and says that, never "every project".
        await SetCheckboxAsync(harness, deadline, acmeBound, "CHA", false);
        await harness.WaitForVisibleAsync(deadline, general + " p:text-is(\"This room carries no project.\")");
        Assert.Equal(0, await CountAsync(harness, deadline, generalChosen + " input[type=checkbox]"));
        var roomText = (await TextAsync(harness, deadline, general)).Replace("Every bound project", "");
        Assert.DoesNotContain("every project", roomText, StringComparison.OrdinalIgnoreCase);
        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-carries-none"));

        // Binding it again offers it back, unticked: what was chosen before is gone.
        await SetCheckboxAsync(harness, deadline, acmeBound, "CHA", true);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the chosen list to offer CHA",
            "(s) => document.querySelectorAll(s + ' input[type=checkbox]').length === 1", generalChosen);
        Assert.Equal(0, await CountAsync(harness, deadline, generalChosen + " input:checked"));
        Assert.True(await harness.IsVisibleAsync(deadline, general + " p:text-is(\"This room carries no project.\")"));

        // A test message is sent, says Sent, and reached the channel with Acme's current token.
        await harness.ClickAsync(deadline, general + " button:text-is(\"Send a test message\")");
        await harness.WaitForVisibleAsync(deadline, general + " p[role=status]:text-is(\"Sent\")");
        Assert.Contains(provider.Posts, p => p.ChannelId == "C1" && p.Token == FakeChatProvider.AcmeNewToken);
        await AssertNoTokenOnPageAsync(harness, deadline);

        // A channel the app has not joined can still be added, and its test says why it did not arrive.
        await harness.ClickAsync(deadline, acmeRooms + " button:text-is(\"Add a room\")");
        await harness.WaitForVisibleAsync(deadline, acmeRooms + " li.hatch-chat-channel:has-text(\"announcements\")");
        await harness.ClickAsync(deadline, acmeRooms + " button[aria-label=\"Add announcements\"]");
        const string announcements = acmeRooms + " section[aria-label=\"Room announcements\"]";
        await harness.WaitForVisibleAsync(deadline, announcements);
        await harness.ClickAsync(deadline, announcements + " button:text-is(\"Send a test message\")");
        await harness.WaitForVisibleAsync(deadline, announcements + $" p[role=status]:text-is(\"{NotInvitedSentence}\")");
        Assert.Equal(
            0,
            await CountAsync(harness, deadline, announcements + " p[role=status]:text-is(\"Sent\")"));
        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-test-refused"));

        // Remove room asks first, and names the channel.
        await harness.ClickAsync(deadline, announcements + " button:text-is(\"Remove room\")");
        await harness.WaitForVisibleAsync(deadline, "[aria-modal=\"true\"]:has-text(\"Remove room #announcements?\")");
        await harness.ClickAsync(deadline, "[aria-modal=\"true\"] button:text-is(\"Leave it\")");
        await harness.WaitForHiddenAsync(deadline, "[aria-modal=\"true\"]");
        Assert.True(await harness.IsVisibleAsync(deadline, announcements), "the room was removed without being confirmed");
        await harness.ClickAsync(deadline, announcements + " button:text-is(\"Remove room\")");
        await harness.WaitForVisibleAsync(deadline, "[aria-modal=\"true\"]:has-text(\"Remove room #announcements?\")");
        await harness.ClickAsync(deadline, "[aria-modal=\"true\"] button:text-is(\"Remove room\")");
        await harness.WaitForHiddenAsync(deadline, announcements);
        Assert.True(await harness.IsVisibleAsync(deadline, general), "the other room went with it");
    }

    /// <summary>
    /// Whether Hatch is listening is shown in the app token cell. Acme already holds an app token and the fake
    /// provider lets it listen, so it reads Listening. Globex is given one through the page, and the fake refuses
    /// it, so it reads Not listening with the sentence it was refused with. Initech is connected here and given one,
    /// and the fake neither opens nor refuses it, so it reads Not listening yet. Nothing is seeded: the listener runs
    /// in this host and would write over the columns within one tick.
    /// </summary>
    private async Task AssertListeningShownAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile, FakeChatProvider provider)
    {
        // Initech joins only now, so the row counts asserted earlier in the case stay as they were.
        await ConnectAsync(harness, deadline, FakeChatProvider.InitechToken);
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Initech\"] h2:text-is(\"Initech\")");
        await deadline.BoundAsync(
            "typing Initech's app-level token",
            () => harness.Page!.FillAsync("input[aria-label=\"App-level token for Initech\"]", FakeChatProvider.InitechAppToken));
        await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Initech\"] button:has-text(\"Set app token\")");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Initech\"] .hatch-chat-apptoken__state:text-is(\"App token set\")");

        await deadline.BoundAsync(
            "typing Globex's app-level token",
            () => harness.Page!.FillAsync("input[aria-label=\"App-level token for Globex\"]", FakeChatProvider.GlobexAppToken));
        await harness.ClickAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] button:has-text(\"Set app token\")");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] .hatch-chat-apptoken__state:text-is(\"App token set\")");

        // The listener looks every few seconds and the page asks every thirty; open the page again until both have moved.
        string acme = "", globex = "", initech = "";
        while (true)
        {
            await harness.GoToAsync(deadline, "/chat");
            await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] h2:text-is(\"Globex\")");
            acme = await TextAsync(harness, deadline, ListenField("Acme"));
            globex = await TextAsync(harness, deadline, ListenField("Globex"));
            initech = await TextAsync(harness, deadline, ListenField("Initech"));
            bool initechLooked;
            lock (provider.ListenCalls) initechLooked = provider.ListenCalls.Contains(FakeChatProvider.InitechAppToken);
            if (acme.Contains("opened") && globex.Contains($"Slack said: {SocketModeOffSentence}") && initechLooked) break;
            await deadline.BoundAsync("waiting for the listener", () => Task.Delay(500));
        }

        Assert.Contains("Listening", acme);
        Assert.DoesNotContain("Not listening", acme);
        Assert.Matches(@"opened (just now|\d+ (second|minute)s? ago)", acme);

        Assert.Contains("Not listening", globex);
        Assert.DoesNotContain("Not listening yet", globex);
        Assert.Matches(@"first failed (just now|\d+ (second|minute)s? ago)", globex);
        Assert.DoesNotContain("opened", globex);

        // The listener has looked at Initech and heard nothing, so it has neither opened nor failed.
        Assert.Contains("Not listening yet", initech);
        Assert.DoesNotContain("first failed", initech);
        Assert.DoesNotContain("opened", initech);
        Assert.DoesNotContain("Slack said", initech);
        Assert.Equal(0, await CountAsync(harness, deadline, ListenField("Initech") + " .text-danger"));
        Assert.Equal(3, await CountAsync(harness, deadline, ".hatch-chat-workspace .hatch-chat-listen"));

        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-listening"));

        // On a wide screen the page scrolls inside its frame, so the full-page shot ends at the fold. Bring the rows up and take the screen again.
        await harness.EvaluateAsync<bool>(
            deadline, "bringing the workspaces into view",
            "() => { document.querySelector('.hatch-chat-workspace').scrollIntoView(); return true; }");
        output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-listening-rows"));
    }

    /// <summary>
    /// Every workspace offers joining every public channel, off. Ticking Acme's saves at once, and the listener, which
    /// Acme already has, joins the one public channel the app is not in. Unticking saves too.
    /// </summary>
    private async Task AssertJoiningShownAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile, FakeChatProvider provider)
    {
        const string label = "section.hatch-chat-workspace[aria-label=\"Acme\"] label.hatch-chat-joinchannels__label";
        const string tick = label + " input";

        Assert.Equal(3, await CountAsync(harness, deadline, ".hatch-chat-workspace .hatch-chat-joinchannels__label:has-text(\"Join every public channel\")"));
        Assert.Equal(0, await CountAsync(harness, deadline, ".hatch-chat-workspace .hatch-chat-joinchannels input:checked"));
        lock (provider.Joins) Assert.Empty(provider.Joins);

        if (profile is not null)
        {
            var height = await harness.EvaluateAsync<double>(
                deadline, "measuring the tick's label",
                "() => Math.min(...[...document.querySelectorAll('.hatch-chat-joinchannels__label')].map(l => l.getBoundingClientRect().height))");
            output.WriteLine($"the tick's label is {height}px tall");
            Assert.True(height >= 44, $"the tick's label is {height}px tall, under 44px");
        }

        await harness.ClickAsync(deadline, tick);
        await WaitForTickAsync(harness, deadline, wanted: true);

        while (true)
        {
            lock (provider.Joins)
                if (provider.Joins.Count > 0) break;
            await deadline.BoundAsync("waiting for the listener to join", () => Task.Delay(500));
        }

        lock (provider.Joins) Assert.Equal((FakeChatProvider.AcmeNewToken, "C2"), Assert.Single(provider.Joins));

        await AssertFitsAsync(harness, deadline, profile);
        await harness.EvaluateAsync<bool>(
            deadline, "bringing the tick into view",
            "() => { document.querySelector('.hatch-chat-joinchannels').scrollIntoView({ block: 'center' }); return true; }");
        output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "chat-joining"));

        await harness.ClickAsync(deadline, tick);
        await WaitForTickAsync(harness, deadline, wanted: false);
    }

    /// <summary>Until Acme's tick is as wanted and enabled again: a saved change.</summary>
    private static Task WaitForTickAsync(E2eHarness harness, Deadline deadline, bool wanted) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for the public channels tick to be {(wanted ? "on" : "off")}",
            "(w) => { const r = [...document.querySelectorAll('section.hatch-chat-workspace')].find(x => x.getAttribute('aria-label') === 'Acme'); " +
            "const i = r && r.querySelector('.hatch-chat-joinchannels input'); return !!i && i.checked === w && !i.disabled; }",
            wanted);

    /// <summary>
    /// What waits to be sent is shown in the workspace's own row. Acme is given two messages waiting, one dropped and
    /// a refusal; Globex is given one waiting, two dropped and a refusal of its own. The host has no public address, so the page says messages carry no link and
    /// names the variable that sets one.
    /// </summary>
    private async Task AssertDeliveryShownAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        await deadline.BoundAsync("seeding what waits to be sent", () => SeedDeliveryAsync(harness.Services));

        // The page reads the delivery state when it opens, and on a timer; open it again.
        await harness.GoToAsync(deadline, "/chat");
        await harness.WaitForVisibleAsync(deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] h2:text-is(\"Acme\")");
        await harness.WaitForVisibleAsync(deadline, ".hatch-chat-delivery:has-text(\"2 waiting\")");

        // The rooms are read after the workspaces, so wait for both cards before counting their switches.
        await harness.WaitForVisibleAsync(deadline, "[aria-label=\"Rooms on Acme\"] section[aria-label=\"Room general\"]");
        await harness.WaitForVisibleAsync(deadline, "[aria-label=\"Rooms on Globex\"] section[aria-label=\"Room lobby\"]");

        var acme = await TextAsync(harness, deadline, "section.hatch-chat-workspace[aria-label=\"Acme\"] .hatch-chat-delivery");
        Assert.Contains("2 waiting", acme);
        Assert.Contains("1 dropped", acme);
        Assert.Contains("Slack said: ratelimited", acme);
        Assert.Matches("minutes? ago", acme);

        // Globex has its own counts, not Acme's, and the page adds no row of its own.
        var globex = await TextAsync(harness, deadline, "section.hatch-chat-workspace[aria-label=\"Globex\"] .hatch-chat-delivery");
        Assert.Contains("1 waiting", globex);
        Assert.Contains("2 dropped", globex);
        Assert.Contains("Slack said: channel_not_found", globex);
        Assert.Matches("minutes? ago", globex);
        Assert.DoesNotContain("ratelimited", globex);
        Assert.DoesNotContain("2 waiting", globex);

        // Each workspace has a room with its switches set: Acme's changelog, Globex's questions and problems.
        Assert.Equal(
            1,
            await CountAsync(harness, deadline, "[aria-label=\"Rooms on Acme\"] section[aria-label=\"Room general\"] [aria-label=\"What it posts\"] input:checked"));
        Assert.Equal(
            2,
            await CountAsync(harness, deadline, "[aria-label=\"Rooms on Globex\"] section[aria-label=\"Room lobby\"] [aria-label=\"What it posts\"] input:checked"));
        Assert.Equal(
            3,
            await harness.EvaluateAsync<int>(deadline, "counting the rows", "() => document.querySelectorAll('section.hatch-chat-workspace').length"));
        Assert.Equal(
            3,
            await harness.EvaluateAsync<int>(
                deadline, "counting Token set",
                "() => [...document.querySelectorAll('.hatch-chat-workspace .hatch-chat-value')].filter(v => v.textContent === 'Token set').length"));

        // No public address is set on this host.
        var note = await TextAsync(harness, deadline, "p.hatch-chat-links-note");
        Assert.Contains("no link", note);
        Assert.Contains("HATCH_PUBLIC_URL", note);

        await AssertNoTokenOnPageAsync(harness, deadline);
        await AssertFitsAsync(harness, deadline, profile);
        output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, "chat-delivery"));
    }

    /// <summary>Gives the Acme workspace a room with two messages waiting and one dropped, and the last thing Slack said; gives Globex's room one waiting and two dropped, with its own last refusal.</summary>
    private static async Task SeedDeliveryAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        var acme = await db.ChatWorkspaces.SingleAsync(w => w.Name == "Acme");
        var room = new EfHatchChatRoom { WorkspaceId = acme.Id, ExternalId = "C7", Name = "seeded", CreatedAt = now, UpdatedAt = now };
        db.ChatRooms.Add(room);
        await db.SaveChangesAsync();

        EfHatchChatMessage Message(string subject, bool dropped = false) => new()
        {
            RoomId = room.Id, WorkspaceId = acme.Id, Kind = "problem", Subject = subject, Content = "{}",
            QueuedAt = now, PendingSince = now, DroppedAt = dropped ? now : null,
            // Not due for a day, so the host's own sender leaves them waiting for the case to see.
            NextAttemptAt = now.AddDays(1),
        };

        db.ChatMessages.AddRange(Message("finding:1"), Message("finding:2"), Message("finding:3", dropped: true));
        acme.LastRefusal = "ratelimited";
        acme.LastRefusalAt = now.AddMinutes(-3);
        acme.SendFailingSince = now.AddMinutes(-3);

        // Globex already has the lobby room the page made: one message waiting there, two dropped.
        var globex = await db.ChatWorkspaces.SingleAsync(w => w.Name == "Globex");
        var lobby = await db.ChatRooms.SingleAsync(r => r.WorkspaceId == globex.Id && r.Name == "lobby");
        EfHatchChatMessage GlobexMessage(string subject, bool dropped = false) => new()
        {
            RoomId = lobby.Id, WorkspaceId = globex.Id, Kind = "question", Subject = subject, Content = "{}",
            QueuedAt = now, PendingSince = now, DroppedAt = dropped ? now : null,
            NextAttemptAt = now.AddDays(1),
        };

        db.ChatMessages.AddRange(GlobexMessage("question:1"), GlobexMessage("question:2", dropped: true), GlobexMessage("question:3", dropped: true));
        globex.LastRefusal = "channel_not_found";
        globex.LastRefusalAt = now.AddMinutes(-7);
        globex.SendFailingSince = now.AddMinutes(-7);
        await db.SaveChangesAsync();
    }

    /// <summary>Files three projects, as the Projects screen would.</summary>
    private static async Task<ProjectDto[]> SeedProjectsAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var projects = new List<ProjectDto>();

        foreach (var key in new[] { "CHA", "CHB", "CHC" })
        {
            using var response = await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest(key, key), web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST /api/projects answered {(int)response.StatusCode}: {text}");
            projects.Add(JsonSerializer.Deserialize<ProjectDto>(text, web)!);
        }

        return [.. projects];
    }

    /// <summary>Clicks the checkbox in <paramref name="group"/> whose label holds <paramref name="key"/>, and waits for it to be in the wanted state and enabled again: a saved change.</summary>
    private static async Task SetCheckboxAsync(E2eHarness harness, Deadline deadline, string group, string key, bool wanted)
    {
        await harness.ClickAsync(deadline, $"{group} label:has-text(\"{key}\") input");
        await harness.WaitForFunctionAsync(
            deadline, $"waiting for {key} to be {(wanted ? "ticked" : "unticked")} in {group}",
            "([g, k, w]) => { const l = [...document.querySelectorAll(g + ' label')].find(x => x.textContent.includes(k)); " +
            "if (!l) return false; const i = l.querySelector('input'); return i.checked === w && !i.disabled; }",
            new object[] { group, key, wanted });
    }

    /// <summary>Picks "Every bound project" or "Chosen projects" on a room, and waits for the save.</summary>
    private static async Task ChooseScopeAsync(E2eHarness harness, Deadline deadline, string room, string label)
    {
        await harness.ClickAsync(deadline, $"{room} [aria-label=\"Which projects\"] label:has-text(\"{label}\") input");
        await harness.WaitForFunctionAsync(
            deadline, $"waiting for {label} to be chosen",
            "([r, l]) => { const x = [...document.querySelectorAll(r + ' [aria-label=\"Which projects\"] label')].find(y => y.textContent.includes(l)); " +
            "const i = x && x.querySelector('input'); return !!i && i.checked && !i.disabled; }",
            new object[] { room, label });
    }

    private const string Scheduled = "spotlite-updates";
    private const string Unscheduled = "client-news";
    private const string NoProject = "quiet";

    private static string Card(string room) => $"section[aria-label=\"Room {room}\"]";

    private static string ScheduleGroup(string room) => $"{Card(room)} [aria-label=\"Progress report, #{room}\"]";

    private static string Words(string room) => $"{ScheduleGroup(room)} .hatch-chat-room__schedule-words";

    private static string FlowGroup(string room) => $"{Card(room)} [aria-label=\"Flow report, #{room}\"]";

    private static string FlowWords(string room) => $"{FlowGroup(room)} .hatch-chat-room__schedule-words";

    private static string ReadinessGroup(string room) => $"{Card(room)} [aria-label=\"Readiness, #{room}\"]";

    private static string ReadinessWords(string room) => $"{ReadinessGroup(room)} .hatch-chat-room__schedule-words";

    /// <summary>The Changelog switch, the first of the four, in plain CSS so the page itself can read it too.</summary>
    private static string ChangelogSwitch(string room) => $"{Card(room)} [aria-label=\"What it posts\"] .hatch-chat-room__option:first-child input";

    private const string NextPost = @"^Next post: (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{1,2} [A-Z][a-z]+( \d{4})? at \d\d:\d\d, covering .+\.$";

    /// <summary>
    /// HA-2903's acceptance, rendered: each room's report schedule on its card on the Chat screen. Three rooms are
    /// seeded: one with a schedule and a last post, one with neither, and one that chose projects and ticked none. In
    /// the light theme and then the dark, a person reads all three lines, changes a switch and a schedule on the first,
    /// and sets a schedule on the second and removes it, finding every switch where it was. On a phone nothing
    /// scrolls sideways and each control is at least 44px tall.
    /// </summary>
    private async Task RunScheduleAsync(string name, string profileName, DeviceProfile? profile)
    {
        var phone = profile is not null;
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            var provider = new FakeChatProvider();
            provider.Channels[FakeChatProvider.AcmeToken] =
            [
                new("C1", Scheduled, false, true),
                new("C2", Unscheduled, false, true),
                new("C3", NoProject, false, true),
            ];

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(
                deadline,
                services =>
                {
                    services.RemoveAll<IChatProvider>();
                    services.AddSingleton<IChatProvider>(provider);
                },
                secretKey: Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

            // The browser's own zone, so the seeded schedule reads in the reader's zone and the line adds nothing about another.
            // The page exists once it is opened, so it is opened first and again after the rooms are seeded.
            await harness.OpenAsync(deadline, baseUrl, "/chat", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);
            var zone = await harness.EvaluateAsync<string>(deadline, "reading the browser's zone", "() => Intl.DateTimeFormat().resolvedOptions().timeZone");
            await deadline.BoundAsync("filing two projects and a workspace with three rooms", () => SeedScheduleAsync(baseUrl, zone));
            await deadline.BoundAsync("giving the first room a last post", () => SeedLastPostAsync(harness.Services));

            await harness.GoToAsync(deadline, "/chat");
            await harness.WaitForVisibleAsync(deadline, Words(Scheduled));

            // ---- Light, then dark: the same path, with the switch and the frequency turned the other way.
            await SchedulePassAsync(harness, deadline, baseUrl, "light", profileName, phone, changelogTo: true, every: "4", everyWords: "every 4 weeks", pdfTo: true);
            await SchedulePassAsync(harness, deadline, baseUrl, "dark", profileName, phone, changelogTo: false, every: "1", everyWords: "every week", pdfTo: false);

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

    private async Task SchedulePassAsync(
        E2eHarness harness, Deadline deadline, string baseUrl, string theme, string profileName, bool phone, bool changelogTo, string every, string everyWords, bool pdfTo)
    {
        await SetThemeAsync(harness, deadline, theme);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the schedules to be read",
            "(rooms) => rooms.every((sel) => !/Reading|Could not read/.test(document.querySelector(sel)?.textContent ?? 'Reading'))",
            new[] { Words(Scheduled), Words(Unscheduled), Words(NoProject) });

        // The three lines. The first goes on to the last post; the second offers to schedule; the third needs a project.
        var first = await TextAsync(harness, deadline, Words(Scheduled));
        output.WriteLine($"{profileName} {theme}: {first}");
        Assert.Matches(
            @"^Progress report: every \d weeks? on Friday at 09:00, written for the client(, with the PDF)?\. Next post (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{1,2} [A-Z][a-z]+( \d{4})?\. Last post \d{1,2} [A-Z][a-z]+( \d{4})?, covering .+\.$",
            first);
        Assert.DoesNotContain("Set in", first);
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ScheduleGroup(Scheduled)} button:text-is(\"Edit\")"));

        Assert.Equal("No progress report is scheduled.", (await TextAsync(harness, deadline, Words(Unscheduled))).Trim());
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ScheduleGroup(Unscheduled)} button:text-is(\"Schedule the report\"):not([disabled])"));

        Assert.Equal("A progress report needs a project, and this room carries none.", (await TextAsync(harness, deadline, Words(NoProject))).Trim());
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ScheduleGroup(NoProject)} button:text-is(\"Schedule the report\")[disabled]"));
        Assert.Contains("This room carries no project.", await TextAsync(harness, deadline, Card(NoProject)));

        // Each group and each button is named for its room.
        var names = await harness.EvaluateAsync<string[]>(
            deadline, "reading the names",
            "(room) => [...document.querySelectorAll(`[aria-label=\"Progress report, #${room}\"] button`)].map((b) => b.getAttribute('aria-label'))", Scheduled);
        Assert.Equal([$"Edit, the progress report schedule for #{Scheduled}"], names);

        // A switch changes and the line is as it was.
        var switchBox = ChangelogSwitch(Scheduled);
        Assert.NotEqual(changelogTo, await CheckedAsync(harness, deadline, switchBox));
        await harness.ClickAsync(deadline, switchBox);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the switch to save",
            "([sel, want]) => { const i = document.querySelector(sel); return !!i && !i.disabled && i.checked === want; }", new object[] { switchBox, changelogTo });
        Assert.Equal(first, await TextAsync(harness, deadline, Words(Scheduled)));

        // Edit it: the same fields as the dialog, and the server's "Next post" line.
        await harness.ClickAsync(deadline, $"{ScheduleGroup(Scheduled)} button:text-is(\"Edit\")");
        var everyBox = $"[aria-label=\"Every, #{Scheduled}\"]";
        await harness.WaitForVisibleAsync(deadline, everyBox);
        await harness.SelectOptionAsync(deadline, everyBox, every);
        await WaitForNextPostAsync(harness, deadline, Scheduled);
        var preview = await TextAsync(harness, deadline, $"{ScheduleGroup(Scheduled)} .hatch-report-schedule-fields__next");
        Assert.Matches(NextPost, preview.Trim());

        var open = await MeasureCardAsync(harness, deadline, Scheduled);
        output.WriteLine($"{profileName} {theme}, editing: {open}");
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"chat-schedule-{profileName}-{theme}")}");
        AssertCardFits(open, phone, $"{profileName} {theme}");
        Assert.Equal(
            [$"Save, the progress report schedule for #{Scheduled}", $"Remove schedule, the progress report for #{Scheduled}", $"Cancel, the progress report schedule for #{Scheduled}"],
            open.GetProperty("labels").EnumerateArray().Select(l => l.GetString()!).ToList());


        // The PDF tick is on the card too, named for its room; the pass turns it to the other way from how it found it.
        var pdfBox = $"[aria-label=\"Attach the PDF, #{Scheduled}\"]";
        await harness.WaitForVisibleAsync(deadline, pdfBox);
        Assert.NotEqual(pdfTo, await CheckedAsync(harness, deadline, pdfBox));
        await harness.ClickAsync(deadline, pdfBox);
        Assert.Equal(pdfTo, await CheckedAsync(harness, deadline, pdfBox));

        await harness.ClickAsync(deadline, $"{ScheduleGroup(Scheduled)} button:text-is(\"Save\")");
        await harness.WaitForHiddenAsync(deadline, everyBox);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the new line",
            "([sel, words]) => (document.querySelector(sel)?.textContent ?? '').includes(words)", new object[] { Words(Scheduled), everyWords });
        Assert.Contains(everyWords, await TextAsync(harness, deadline, Words(Scheduled)));
        Assert.Contains("Last post", await TextAsync(harness, deadline, Words(Scheduled)));
        var line = await TextAsync(harness, deadline, Words(Scheduled));
        Assert.Contains(pdfTo ? "written for the client, with the PDF. Next post" : "written for the client. Next post", line);
        Assert.Equal(changelogTo, await CheckedAsync(harness, deadline, switchBox));

        var saved = (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule");
        Assert.Equal(int.Parse(every), saved.GetProperty("every").GetInt32());
        Assert.Equal(pdfTo, saved.GetProperty("attachPdf").GetBoolean());
        Assert.True((await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("changelog").GetBoolean() == changelogTo);

        // Edit again: the tick is where it was saved, and Cancel leaves it.
        await harness.ClickAsync(deadline, $"{ScheduleGroup(Scheduled)} button:text-is(\"Edit\")");
        await harness.WaitForVisibleAsync(deadline, pdfBox);
        Assert.Equal(pdfTo, await CheckedAsync(harness, deadline, pdfBox));
        await WaitForNextPostAsync(harness, deadline, Scheduled);
        await harness.ClickAsync(deadline, $"{ScheduleGroup(Scheduled)} button:text-is(\"Cancel\")");
        await harness.WaitForHiddenAsync(deadline, pdfBox);

        // The second room: set one, then remove it, with its switch where it was.
        var unscheduledSwitch = ChangelogSwitch(Unscheduled);
        Assert.True(await CheckedAsync(harness, deadline, unscheduledSwitch));
        await harness.ClickAsync(deadline, $"{ScheduleGroup(Unscheduled)} button:text-is(\"Schedule the report\")");
        await harness.WaitForVisibleAsync(deadline, $"[aria-label=\"Every, #{Unscheduled}\"]");
        await WaitForNextPostAsync(harness, deadline, Unscheduled);
        await harness.ClickAsync(deadline, $"{ScheduleGroup(Unscheduled)} button:text-is(\"Save\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the second room's line",
            "(sel) => (document.querySelector(sel)?.textContent ?? '').startsWith('Progress report: every 2 weeks on Friday at 09:00, written for the client.')", Words(Unscheduled));
        Assert.Equal(JsonValueKind.Object, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Unscheduled).GetProperty("schedule").ValueKind);
        Assert.True(await CheckedAsync(harness, deadline, unscheduledSwitch));
        Assert.DoesNotContain("Last post", await TextAsync(harness, deadline, Words(Unscheduled)));

        await harness.ClickAsync(deadline, $"{ScheduleGroup(Unscheduled)} button:text-is(\"Edit\")");
        await WaitForNextPostAsync(harness, deadline, Unscheduled);
        await harness.ClickAsync(deadline, $"{ScheduleGroup(Unscheduled)} button:text-is(\"Remove schedule\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the second room to read none again",
            "(sel) => (document.querySelector(sel)?.textContent ?? '').trim() === 'No progress report is scheduled.'", Words(Unscheduled));
        Assert.Equal(JsonValueKind.Null, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Unscheduled).GetProperty("schedule").ValueKind);
        Assert.True(await CheckedAsync(harness, deadline, unscheduledSwitch));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ScheduleGroup(Unscheduled)} button:text-is(\"Schedule the report\"):not([disabled])"));
    }

    private const string ReadinessPreview = @"^Next post: (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{1,2} [A-Z][a-z]+( \d{4})? at \d\d:\d\d, covering what moved since \d{1,2} [A-Z][a-z]+( \d{4})?\.$";

    /// <summary>
    /// HA-3837's acceptance, rendered: each room's readiness schedule on its card, between the progress report's line and
    /// the flow report's. The same three rooms are seeded, with two areas in the first project (one under the other) and a
    /// third with a level, so a post queues. In the light theme and then the dark, a person reads that a room has no
    /// readiness schedule, opens the fields, ticks and unticks areas by the rules, finds Save off while every area is
    /// unticked, is refused once, saves with one area left out and reads the line, posts one now, edits and finds it
    /// kept, and removes it, with the other two lines and the switches as they were. A failed read says so on its own
    /// line. On a phone nothing scrolls sideways and each control, a tick box by its label, is at least 44px tall.
    /// </summary>
    private async Task RunReadinessAsync(string name, string profileName, DeviceProfile? profile)
    {
        var phone = profile is not null;
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            var provider = new FakeChatProvider();
            provider.Channels[FakeChatProvider.AcmeToken] =
            [
                new("C1", Scheduled, false, true),
                new("C2", Unscheduled, false, true),
                new("C3", NoProject, false, true),
            ];

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(
                deadline,
                services =>
                {
                    services.RemoveAll<IChatProvider>();
                    services.AddSingleton<IChatProvider>(provider);
                },
                secretKey: Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

            await harness.OpenAsync(deadline, baseUrl, "/chat", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);
            var zone = await harness.EvaluateAsync<string>(deadline, "reading the browser's zone", "() => Intl.DateTimeFormat().resolvedOptions().timeZone");
            await deadline.BoundAsync("filing two projects and a workspace with three rooms", () => SeedScheduleAsync(baseUrl, zone));
            await deadline.BoundAsync("filing three areas, one with a level", () => SeedReadinessAreasAsync(baseUrl));

            await harness.GoToAsync(deadline, "/chat");
            await harness.WaitForVisibleAsync(deadline, ReadinessWords(Scheduled));

            await ReadinessPassAsync(harness, deadline, baseUrl, "light", profileName, phone, every: "4", at: "10:30", everyWords: "every 4 weeks", untickPdf: false);
            await ReadinessPassAsync(harness, deadline, baseUrl, "dark", profileName, phone, every: "1", at: "07:15", everyWords: "every week", untickPdf: true);

            // A failed read says so on the readiness line alone: the other two lines are drawn as they were.
            await deadline.BoundAsync("failing the readiness read", () => harness.Page!.RouteAsync("**/api/chat/readiness-schedules", route => route.AbortAsync()));
            await harness.GoToAsync(deadline, "/chat");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the readiness line to fail",
                "(sel) => (document.querySelector(sel)?.textContent ?? '').trim() === 'Could not read the readiness schedule.'", ReadinessWords(Scheduled));
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the other two lines to be read",
                "(rooms) => rooms.every((sel) => !/Reading|Could not read/.test(document.querySelector(sel)?.textContent ?? 'Reading'))",
                new[] { Words(Scheduled), FlowWords(Scheduled) });
            Assert.Equal(0, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Post one now\")"));
            Assert.Contains("Progress report: every 2 weeks", await TextAsync(harness, deadline, Words(Scheduled)));
            Assert.Equal("No flow report is scheduled.", (await TextAsync(harness, deadline, FlowWords(Scheduled))).Trim());
            await deadline.BoundAsync("letting the read through", () => harness.Page!.UnrouteAsync("**/api/chat/readiness-schedules"));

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

    private async Task ReadinessPassAsync(
        E2eHarness harness, Deadline deadline, string baseUrl, string theme, string profileName, bool phone, string every, string at, string everyWords, bool untickPdf)
    {
        const string Alerts = "Alerts";
        const string AlertsEmail = "Alerts email";
        const string Billing = "Billing";
        string[] areas = [Alerts, AlertsEmail, Billing];

        await SetThemeAsync(harness, deadline, theme);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the readiness schedules to be read",
            "(rooms) => rooms.every((sel) => !/Reading|Could not read/.test(document.querySelector(sel)?.textContent ?? 'Reading'))",
            new[] { ReadinessWords(Scheduled), ReadinessWords(Unscheduled), ReadinessWords(NoProject) });

        // No schedule says so, and offers to set one. A room with no project says why, and the button is off.
        Assert.Equal("No readiness post is scheduled.", (await TextAsync(harness, deadline, ReadinessWords(Scheduled))).Trim());
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Schedule readiness\"):not([disabled])"));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Post one now\"):not([disabled])"));
        Assert.Equal("A readiness post needs a project, and this room carries none.", (await TextAsync(harness, deadline, ReadinessWords(NoProject))).Trim());
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ReadinessGroup(NoProject)} button:text-is(\"Schedule readiness\")[disabled]"));
        Assert.Equal(0, await CountAsync(harness, deadline, $"{ReadinessGroup(NoProject)} button:text-is(\"Post one now\")"));

        // The line sits between the progress report's and the flow report's.
        var tops = await harness.EvaluateAsync<double[]>(
            deadline, "reading where the three lines sit",
            "(room) => ['Progress report', 'Readiness', 'Flow report'].map((n) => document.querySelector(`[aria-label=\"${n}, #${room}\"]`).getBoundingClientRect().top)", Scheduled);
        Assert.True(tops[0] < tops[1] && tops[1] < tops[2], $"the three lines are out of order: {string.Join(", ", tops)}");

        // What the other two lines and the switches say now, to be found again at the end.
        var progress = await TextAsync(harness, deadline, Words(Scheduled));
        var flow = await TextAsync(harness, deadline, FlowWords(Scheduled));
        var switchBox = ChangelogSwitch(Scheduled);
        var changelog = await CheckedAsync(harness, deadline, switchBox);

        // Open the fields: every 2 weeks, Friday at 09:00, every area ticked, and the server's Next post line.
        await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Schedule readiness\")");
        var everyBox = $"[aria-label=\"Every, #{Scheduled}\"]";
        var atBox = $"[aria-label=\"At, #{Scheduled}\"]";
        await harness.WaitForVisibleAsync(deadline, everyBox);
        Assert.Equal("2", await harness.EvaluateOnAsync<string>(deadline, "reading every", everyBox, "(e) => e.value"));
        Assert.Equal("friday", await harness.EvaluateOnAsync<string>(deadline, "reading on", $"[aria-label=\"On, #{Scheduled}\"]", "(e) => e.value"));
        Assert.Equal("09:00", await harness.EvaluateOnAsync<string>(deadline, "reading at", atBox, "(e) => e.value"));
        Assert.Equal("111", await AreaTicksAsync(harness, deadline, Scheduled, areas));
        Assert.Equal(
            ["Areas in Hive", "Areas in Spotlite"],
            await harness.EvaluateAsync<string[]>(
                deadline, "reading the legends", "(room) => [...document.querySelectorAll(`[aria-label=\"Areas, #${room}\"] legend`)].map((l) => l.textContent)", Scheduled));
        Assert.Contains("This project has no area yet.", await TextAsync(harness, deadline, $"[aria-label=\"Areas, #{Scheduled}\"]"));
        await WaitForReadinessNextAsync(harness, deadline, Scheduled);
        Assert.Matches(ReadinessPreview, (await TextAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} .hatch-report-schedule-fields__next")).Trim());

        var open = await MeasureCardAsync(harness, deadline, Scheduled, "Readiness");
        output.WriteLine($"{profileName} {theme}, readiness fields: {open}");
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"chat-readiness-{profileName}-{theme}-open")}");
        AssertCardFits(open, phone, $"{profileName} {theme}", fields: true);
        Assert.Equal(
            [$"Save, the readiness schedule for #{Scheduled}", $"Cancel, the readiness schedule for #{Scheduled}", $"Post one now, the readiness post for #{Scheduled}"],
            open.GetProperty("labels").EnumerateArray().Select(l => l.GetString()!).ToList());

        // Unticking an area unticks those under it; one under it unticks alone; ticking one under an unticked area ticks that too.
        await harness.ClickAsync(deadline, AreaBox(Scheduled, Alerts));
        Assert.Equal("001", await AreaTicksAsync(harness, deadline, Scheduled, areas));
        await harness.ClickAsync(deadline, AreaBox(Scheduled, AlertsEmail));
        Assert.Equal("111", await AreaTicksAsync(harness, deadline, Scheduled, areas));
        await harness.ClickAsync(deadline, AreaBox(Scheduled, AlertsEmail));
        Assert.Equal("101", await AreaTicksAsync(harness, deadline, Scheduled, areas));

        // With every area unticked, Save and Post one now are off, and the card says why.
        await harness.ClickAsync(deadline, AreaBox(Scheduled, Alerts));
        await harness.ClickAsync(deadline, AreaBox(Scheduled, Billing));
        Assert.Equal("000", await AreaTicksAsync(harness, deadline, Scheduled, areas));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Save\")[disabled]"));
        Assert.Equal(1, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Post one now\")[disabled]"));
        Assert.Equal("Tick at least one area.", (await TextAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} [role=alert]")).Trim());
        await harness.ClickAsync(deadline, AreaBox(Scheduled, Billing));
        await harness.ClickAsync(deadline, AreaBox(Scheduled, Alerts));
        await harness.ClickAsync(deadline, AreaBox(Scheduled, AlertsEmail));
        await harness.ClickAsync(deadline, AreaBox(Scheduled, AlertsEmail));
        Assert.Equal("101", await AreaTicksAsync(harness, deadline, Scheduled, areas));
        Assert.Equal(0, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} [role=alert]"));
        Assert.Equal(0, await CountAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Save\")[disabled]"));

        // Change the fields, and the preview follows.
        await harness.SelectOptionAsync(deadline, everyBox, every);
        await deadline.BoundAsync("typing the time", () => harness.Page!.FillAsync(atBox, at));
        var pdfBox = $"[aria-label=\"Attach the PDF, #{Scheduled}\"]";
        Assert.False(await CheckedAsync(harness, deadline, pdfBox), "the PDF is ticked on a room with no schedule");
        await harness.ClickAsync(deadline, pdfBox);
        Assert.True(await CheckedAsync(harness, deadline, pdfBox));
        await WaitForReadinessNextAsync(harness, deadline, Scheduled);
        Assert.Matches(ReadinessPreview, (await TextAsync(harness, deadline, $"{ReadinessGroup(Scheduled)} .hatch-report-schedule-fields__next")).Trim());

        // A refused save is a sentence on the card, and the fields stay open.
        const string Refusal = "every must be 1, 2 or 4 weeks";
        await deadline.BoundAsync("refusing the next readiness save", () => harness.Page!.RouteAsync(
            "**/api/chat/rooms/*/readiness-schedule",
            route => route.Request.Method == "PUT"
                ? route.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = JsonSerializer.Serialize(Refusal) })
                : route.ContinueAsync()));
        await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Save\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the refusal",
            "([room, words]) => (document.querySelector(`section[aria-label=\"Room ${room}\"] .text-danger`)?.textContent ?? '').includes(words)", new[] { Scheduled, Refusal });
        Assert.True(await harness.Page!.Locator(everyBox).IsVisibleAsync(), "the fields closed on a refused save");
        await deadline.BoundAsync("letting saves through", () => harness.Page!.UnrouteAsync("**/api/chat/rooms/*/readiness-schedule"));
        Assert.Equal(JsonValueKind.Null, (await ReadinessSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").ValueKind);

        await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Save\")");
        await harness.WaitForHiddenAsync(deadline, everyBox);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the readiness line",
            "([sel, words]) => (document.querySelector(sel)?.textContent ?? '').includes(words)", new object[] { ReadinessWords(Scheduled), everyWords });
        var line = (await TextAsync(harness, deadline, ReadinessWords(Scheduled))).Trim();
        output.WriteLine($"{profileName} {theme}: {line}");
        Assert.Matches(
            $@"^Readiness: {everyWords} on Friday at {at}, written for the client, 1 area left out, with the PDF\. Next post (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{{1,2}} [A-Z][a-z]+( \d{{4}})?\.$",
            line);
        Assert.DoesNotContain("Set in", line);

        var saved = (await ReadinessSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule");
        Assert.Equal(int.Parse(every), saved.GetProperty("every").GetInt32());
        Assert.Equal(at, saved.GetProperty("at").GetString());
        Assert.Equal(1, saved.GetProperty("leaveOut").GetArrayLength());
        Assert.True(saved.GetProperty("attachPdf").GetBoolean(), "the tick for the PDF was not saved");

        // The other two lines and the switches are as they were.
        Assert.Equal(progress, await TextAsync(harness, deadline, Words(Scheduled)));
        Assert.Equal(flow, await TextAsync(harness, deadline, FlowWords(Scheduled)));
        Assert.Equal(changelog, await CheckedAsync(harness, deadline, switchBox));

        // Post one now: queued at once, with the saved schedule's PDF, and the schedule is left alone.
        var sent = await deadline.BoundAsync("posting one now", () => harness.Page!.RunAndWaitForRequestAsync(
            () => harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Post one now\")"),
            r => r.Method == "POST" && r.Url.EndsWith("/readiness", StringComparison.Ordinal)));
        Assert.True(JsonDocument.Parse(sent.PostData!).RootElement.GetProperty("attachPdf").GetBoolean(), "Post one now did not ask for the PDF");
        var answer = $"{ReadinessGroup(Scheduled)} .hatch-chat-room__schedule-actions [role=status]";
        await harness.WaitForVisibleAsync(deadline, answer);
        Assert.Equal("Queued", (await TextAsync(harness, deadline, answer)).Trim());
        Assert.Equal(line, (await TextAsync(harness, deadline, ReadinessWords(Scheduled))).Trim());
        Assert.Equal(at, (await ReadinessSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").GetProperty("at").GetString());

        // Edit opens on what was saved, with the area still left out, and Remove schedule takes the line away.
        await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Edit\")");
        await harness.WaitForVisibleAsync(deadline, everyBox);
        await WaitForReadinessNextAsync(harness, deadline, Scheduled);
        Assert.Equal(every, await harness.EvaluateOnAsync<string>(deadline, "reading every", everyBox, "(e) => e.value"));
        Assert.Equal(at, await harness.EvaluateOnAsync<string>(deadline, "reading at", atBox, "(e) => e.value"));
        Assert.Equal("101", await AreaTicksAsync(harness, deadline, Scheduled, areas));
        Assert.True(await CheckedAsync(harness, deadline, pdfBox), "the saved tick for the PDF is off on reopen");
        var editing = await MeasureCardAsync(harness, deadline, Scheduled, "Readiness");
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"chat-readiness-{profileName}-{theme}-editing")}");
        AssertCardFits(editing, phone, $"{profileName} {theme} editing", fields: true);
        Assert.Equal(
            [$"Save, the readiness schedule for #{Scheduled}", $"Remove schedule, the readiness schedule for #{Scheduled}", $"Cancel, the readiness schedule for #{Scheduled}", $"Post one now, the readiness post for #{Scheduled}"],
            editing.GetProperty("labels").EnumerateArray().Select(l => l.GetString()!).ToList());

        if (untickPdf)
        {
            // Unticked and saved, the line drops the PDF and the schedule with it.
            await harness.ClickAsync(deadline, pdfBox);
            await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, everyBox);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the line to drop the PDF",
                "(sel) => !(document.querySelector(sel)?.textContent ?? 'PDF').includes('PDF')", ReadinessWords(Scheduled));
            Assert.Contains("written for the client, 1 area left out. Next post", await TextAsync(harness, deadline, ReadinessWords(Scheduled)));
            Assert.False((await ReadinessSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").GetProperty("attachPdf").GetBoolean());
            await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Edit\")");
            await harness.WaitForVisibleAsync(deadline, everyBox);
            await WaitForReadinessNextAsync(harness, deadline, Scheduled);
            Assert.False(await CheckedAsync(harness, deadline, pdfBox), "the unticked PDF is ticked on reopen");
        }

        await harness.ClickAsync(deadline, $"{ReadinessGroup(Scheduled)} button:text-is(\"Remove schedule\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the readiness line to go",
            "(sel) => (document.querySelector(sel)?.textContent ?? '').trim() === 'No readiness post is scheduled.'", ReadinessWords(Scheduled));
        Assert.Equal(JsonValueKind.Null, (await ReadinessSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").ValueKind);
        Assert.Equal(progress, await TextAsync(harness, deadline, Words(Scheduled)));
        Assert.Equal(flow, await TextAsync(harness, deadline, FlowWords(Scheduled)));
        Assert.Equal(changelog, await CheckedAsync(harness, deadline, switchBox));
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"chat-readiness-{profileName}-{theme}-closed")}");
    }

    /// <summary>A tick box in a room's open readiness fields, by the area it is for.</summary>
    private static string AreaBox(string room, string area) => $"[aria-label=\"Areas, #{room}\"] label:text-is(\"{area}\") input";

    /// <summary>Whether each named area is ticked in a room's open readiness fields, in the order asked: "101" is the first and third.</summary>
    private static Task<string> AreaTicksAsync(E2eHarness harness, Deadline deadline, string room, string[] areas) =>
        harness.EvaluateAsync<string>(
            deadline, "reading the ticks",
            "([room, names]) => names.map((n) => { const l = [...document.querySelectorAll(`[aria-label=\"Areas, #${room}\"] label`)].find((x) => x.textContent.trim() === n); return !!l && l.querySelector('input').checked ? '1' : '0'; }).join('')",
            new object[] { room, areas });

    /// <summary>The "Next post" line of a room's open readiness fields, once the server has answered it.</summary>
    private static Task WaitForReadinessNextAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {room}'s next readiness post",
            "(room) => /covering what moved since/.test(document.querySelector(`[aria-label=\"Readiness, #${room}\"] .hatch-report-schedule-fields__next`)?.textContent ?? '')", room);

    /// <summary>
    /// Three areas in the first project, Alerts with Alerts email under it and Billing, and a capability at level 3 under an
    /// ambition in Billing, so a readiness post for the project has something to say.
    /// </summary>
    private static async Task SeedReadinessAreasAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var projects = JsonDocument.Parse(await http.GetStringAsync("/api/projects")).RootElement;
        var spotlite = projects.EnumerateArray().Single(p => p.GetProperty("key").GetString() == "SPO").GetProperty("id").GetInt32();

        var alerts = await PostJsonAsync(http, $"/api/projects/{spotlite}/areas", new AreaCreateRequest("Alerts"));
        await PostJsonAsync(http, $"/api/projects/{spotlite}/areas", new AreaCreateRequest("Alerts email", ParentId: alerts.GetProperty("id").GetInt64()));
        var billing = await PostJsonAsync(http, $"/api/projects/{spotlite}/areas", new AreaCreateRequest("Billing"));

        var ambition = await PostJsonAsync(http, "/api/issues", new IssueCreateRequest(spotlite, "ambition", "Bill partners", null, null, null, null));
        await PostJsonAsync(
            http, $"/api/issues/{ambition.GetProperty("key").GetString()}/capabilities",
            new { statement = "A partner is billed once a month", howToTell = "Count the invoices", areaId = billing.GetProperty("id").GetInt64(), level = 3 });
    }

    private static async Task<List<JsonElement>> ReadinessSchedulesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var text = await http.GetStringAsync("/api/chat/readiness-schedules");

        return [.. JsonDocument.Parse(text).RootElement.EnumerateArray().Select(e => e.Clone())];
    }

    private const string FlowPreview = @"^Next post: \d\d:\d\d (today|tomorrow|on (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{1,2} [A-Z][a-z]+( \d{4})?)(, with the week's chart)?\.$";

    /// <summary>
    /// HA-3743's acceptance, rendered: each room's flow report schedule on its card, under the progress report's. The
    /// same three rooms are seeded, and a ticket has moved in the first project so Post one now has something to say. In
    /// the light theme and then the dark, a person reads that a room has no flow schedule, opens the fields on 4 hours
    /// from 09:00, saves a change and reads the line, is refused once and finds the fields still open, posts one now,
    /// and removes the schedule, with the progress report's line and the switches as they were. A room with no project
    /// has the button off and says why. On a phone nothing scrolls sideways and each control is at least 44px tall.
    /// </summary>
    private async Task RunFlowAsync(string name, string profileName, DeviceProfile? profile)
    {
        var phone = profile is not null;
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            var provider = new FakeChatProvider();
            provider.Channels[FakeChatProvider.AcmeToken] =
            [
                new("C1", Scheduled, false, true),
                new("C2", Unscheduled, false, true),
                new("C3", NoProject, false, true),
            ];

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(
                deadline,
                services =>
                {
                    services.RemoveAll<IChatProvider>();
                    services.AddSingleton<IChatProvider>(provider);
                },
                secretKey: Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

            await harness.OpenAsync(deadline, baseUrl, "/chat", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);
            var zone = await harness.EvaluateAsync<string>(deadline, "reading the browser's zone", "() => Intl.DateTimeFormat().resolvedOptions().timeZone");
            await deadline.BoundAsync("filing two projects and a workspace with three rooms", () => SeedScheduleAsync(baseUrl, zone));
            await deadline.BoundAsync("moving a ticket in the first project", () => SeedMovedTicketAsync(harness.Services));

            await harness.GoToAsync(deadline, "/chat");
            await harness.WaitForVisibleAsync(deadline, FlowWords(Scheduled));

            await FlowPassAsync(harness, deadline, baseUrl, "light", profileName, phone, every: "6", from: "10:30", everyWords: "every 6 hours");
            await FlowPassAsync(harness, deadline, baseUrl, "dark", profileName, phone, every: "1", from: "07:15", everyWords: "every hour");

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

    private async Task FlowPassAsync(
        E2eHarness harness, Deadline deadline, string baseUrl, string theme, string profileName, bool phone, string every, string from, string everyWords)
    {
        await SetThemeAsync(harness, deadline, theme);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the flow schedules to be read",
            "(rooms) => rooms.every((sel) => !/Reading|Could not read/.test(document.querySelector(sel)?.textContent ?? 'Reading'))",
            new[] { FlowWords(Scheduled), FlowWords(Unscheduled), FlowWords(NoProject) });

        // No schedule says so, and offers to set one. A room with no project says why, and the button is off.
        Assert.Equal("No flow report is scheduled.", (await TextAsync(harness, deadline, FlowWords(Scheduled))).Trim());
        Assert.Equal(1, await CountAsync(harness, deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Schedule the flow report\"):not([disabled])"));
        Assert.Equal("A flow report needs a project, and this room carries none.", (await TextAsync(harness, deadline, FlowWords(NoProject))).Trim());
        Assert.Equal(1, await CountAsync(harness, deadline, $"{FlowGroup(NoProject)} button:text-is(\"Schedule the flow report\")[disabled]"));
        Assert.Equal(0, await CountAsync(harness, deadline, $"{FlowGroup(NoProject)} button:text-is(\"Post one now\")"));

        // What the progress report and the switches say now, to be found again at the end.
        var progress = await TextAsync(harness, deadline, Words(Scheduled));
        var switchBox = ChangelogSwitch(Scheduled);
        var changelog = await CheckedAsync(harness, deadline, switchBox);

        // Open the fields: 4 hours from 09:00, and the server's Next post line.
        await harness.ClickAsync(deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Schedule the flow report\")");
        var everyBox = $"[aria-label=\"How often, #{Scheduled}\"]";
        var fromBox = $"[aria-label=\"From, #{Scheduled}\"]";
        await harness.WaitForVisibleAsync(deadline, everyBox);
        Assert.Equal("4", await harness.EvaluateOnAsync<string>(deadline, "reading how often", everyBox, "(e) => e.value"));
        Assert.Equal("09:00", await harness.EvaluateOnAsync<string>(deadline, "reading from", fromBox, "(e) => e.value"));
        Assert.Equal(
            ["hour", "2 hours", "3 hours", "4 hours", "6 hours", "8 hours", "12 hours", "24 hours"],
            await harness.EvaluateOnAsync<string[]>(deadline, "reading the choices", everyBox, "(e) => [...e.options].map((o) => o.textContent)"));
        await WaitForFlowNextAsync(harness, deadline, Scheduled);

        var open = await MeasureCardAsync(harness, deadline, Scheduled, "Flow report");
        output.WriteLine($"{profileName} {theme}, flow fields: {open}");
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"chat-flow-{profileName}-{theme}-open")}");
        AssertCardFits(open, phone, $"{profileName} {theme}", fields: true);
        Assert.Equal(
            [$"Save, the flow report schedule for #{Scheduled}", $"Cancel, the flow report schedule for #{Scheduled}", $"Post one now, the flow report for #{Scheduled}"],
            open.GetProperty("labels").EnumerateArray().Select(l => l.GetString()!).ToList());

        // Change both fields, and the preview follows.
        await harness.SelectOptionAsync(deadline, everyBox, every);
        await deadline.BoundAsync("typing the time", () => harness.Page!.FillAsync(fromBox, from));
        await WaitForFlowNextAsync(harness, deadline, Scheduled);
        Assert.Matches(FlowPreview, (await TextAsync(harness, deadline, $"{FlowGroup(Scheduled)} .hatch-report-schedule-fields__next")).Trim());

        // A refused save is a sentence on the card, and the fields stay open.
        const string Refusal = "everyHours must be 1, 2, 3, 4, 6, 8, 12 or 24";
        await deadline.BoundAsync("refusing the next flow save", () => harness.Page!.RouteAsync(
            "**/api/chat/rooms/*/flow-schedule",
            route => route.Request.Method == "PUT"
                ? route.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = JsonSerializer.Serialize(Refusal) })
                : route.ContinueAsync()));
        await harness.ClickAsync(deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Save\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the refusal",
            "([room, words]) => (document.querySelector(`section[aria-label=\"Room ${room}\"] .text-danger`)?.textContent ?? '').includes(words)", new[] { Scheduled, Refusal });
        Assert.True(await harness.Page!.Locator(everyBox).IsVisibleAsync(), "the fields closed on a refused save");
        await deadline.BoundAsync("letting saves through", () => harness.Page!.UnrouteAsync("**/api/chat/rooms/*/flow-schedule"));
        Assert.Equal(JsonValueKind.Null, (await FlowSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").ValueKind);

        await harness.ClickAsync(deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Save\")");
        await harness.WaitForHiddenAsync(deadline, everyBox);
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the flow line",
            "([sel, words]) => (document.querySelector(sel)?.textContent ?? '').includes(words)", new object[] { FlowWords(Scheduled), everyWords });
        var line = (await TextAsync(harness, deadline, FlowWords(Scheduled))).Trim();
        output.WriteLine($"{profileName} {theme}: {line}");
        Assert.Matches(
            $@"^Flow report: {everyWords} from {from}, with the week's chart at {from}\. Next post \d\d:\d\d (today|tomorrow|on \w+ \d{{1,2}} [A-Z][a-z]+( \d{{4}})?)\.$",
            line);
        Assert.DoesNotContain("Set in", line);

        var saved = (await FlowSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule");
        Assert.Equal(int.Parse(every), saved.GetProperty("everyHours").GetInt32());
        Assert.Equal(from, saved.GetProperty("startsAt").GetString());

        // The progress report and the switches are as they were.
        Assert.Equal(progress, await TextAsync(harness, deadline, Words(Scheduled)));
        Assert.Equal(changelog, await CheckedAsync(harness, deadline, switchBox));

        // Post one now: queued at once, and the schedule is left alone.
        await harness.ClickAsync(deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Post one now\")");
        var answer = $"{FlowGroup(Scheduled)} .hatch-chat-room__schedule-actions [role=status]";
        await harness.WaitForVisibleAsync(deadline, answer);
        Assert.Equal("Queued", (await TextAsync(harness, deadline, answer)).Trim());
        Assert.Equal(line, (await TextAsync(harness, deadline, FlowWords(Scheduled))).Trim());
        Assert.Equal(from, (await FlowSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").GetProperty("startsAt").GetString());

        // Edit opens on what was saved, and Remove schedule takes the line away.
        await harness.ClickAsync(deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Edit\")");
        await harness.WaitForVisibleAsync(deadline, everyBox);
        await WaitForFlowNextAsync(harness, deadline, Scheduled);
        Assert.Equal(every, await harness.EvaluateOnAsync<string>(deadline, "reading how often", everyBox, "(e) => e.value"));
        Assert.Equal(from, await harness.EvaluateOnAsync<string>(deadline, "reading from", fromBox, "(e) => e.value"));
        var editing = await MeasureCardAsync(harness, deadline, Scheduled, "Flow report");
        AssertCardFits(editing, phone, $"{profileName} {theme} editing", fields: true);
        Assert.Equal(
            [$"Save, the flow report schedule for #{Scheduled}", $"Remove schedule, the flow report for #{Scheduled}", $"Cancel, the flow report schedule for #{Scheduled}", $"Post one now, the flow report for #{Scheduled}"],
            editing.GetProperty("labels").EnumerateArray().Select(l => l.GetString()!).ToList());

        await harness.ClickAsync(deadline, $"{FlowGroup(Scheduled)} button:text-is(\"Remove schedule\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the flow line to go",
            "(sel) => (document.querySelector(sel)?.textContent ?? '').trim() === 'No flow report is scheduled.'", FlowWords(Scheduled));
        Assert.Equal(JsonValueKind.Null, (await FlowSchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Scheduled).GetProperty("schedule").ValueKind);
        Assert.Equal(progress, await TextAsync(harness, deadline, Words(Scheduled)));
        Assert.Equal(changelog, await CheckedAsync(harness, deadline, switchBox));
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"chat-flow-{profileName}-{theme}-closed")}");
    }

    /// <summary>The "Next post" line of a room's open flow fields, once the server has answered it.</summary>
    private static Task WaitForFlowNextAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {room}'s next flow post",
            "(room) => /^Next post: \\d\\d:\\d\\d/.test(document.querySelector(`[aria-label=\"Flow report, #${room}\"] .hatch-report-schedule-fields__next`)?.textContent ?? '')", room);

    /// <summary>A ticket in the first project that changed column a moment ago, so a flow report has something to say.</summary>
    private static async Task SeedMovedTicketAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var project = await db.Projects.SingleAsync(p => p.Key == "SPO");
        var status = await db.Statuses.OrderBy(s => s.Id).FirstAsync();
        var now = DateTimeOffset.UtcNow;

        var issue = new EfHatchIssue
        {
            ProjectId = project.Id, Number = 1, Type = "task", Title = "Something that moved", Description = "", StatusId = status.Id, Rank = 1,
            CreatedBy = "test", CreatedAt = now.AddHours(-3), UpdatedAt = now.AddHours(-1),
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = issue.Id, Actor = "test", Kind = EfHatchIssueEvent.StatusChanged, At = now.AddHours(-1) });
        await db.SaveChangesAsync();
    }

    private static async Task<List<JsonElement>> FlowSchedulesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var text = await http.GetStringAsync("/api/chat/flow-schedules");

        return [.. JsonDocument.Parse(text).RootElement.EnumerateArray().Select(e => e.Clone())];
    }

    private static Task<bool> CheckedAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<bool>(deadline, $"reading {selector}", selector, "(e) => e.checked");

    /// <summary>The "Next post" line of a room's open fields, once the server has answered it.</summary>
    private static Task WaitForNextPostAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for {room}'s next post",
            "(room) => /covering/.test(document.querySelector(`[aria-label=\"Progress report, #${room}\"] .hatch-report-schedule-fields__next`)?.textContent ?? '')", room);

    private static Task<JsonElement> MeasureCardAsync(E2eHarness harness, Deadline deadline, string room, string report = "Progress report") =>
        harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the card",
            """
            ([room, report]) => {
              const group = document.querySelector(`[aria-label="${report}, #${room}"]`);
              const buttons = [...group.querySelectorAll('button')];
              const selects = [...group.querySelectorAll('select')];
              // A tick box is as tall as the label a finger presses, not as the 20px box inside it.
              const fields = [...group.querySelectorAll('select, input')].map((f) => (f.type === 'checkbox' ? f.closest('label') ?? f : f));
              return {
                minField: fields.length ? Math.min(...fields.map((f) => f.getBoundingClientRect().height)) : null,
                labels: buttons.filter((b) => b.hasAttribute('aria-label')).map((b) => b.getAttribute('aria-label')),
                minButton: Math.min(...buttons.map((b) => b.getBoundingClientRect().height)),
                innerWidth: window.innerWidth,
                docScrollWidth: document.documentElement.scrollWidth,
                groupScrollWidth: group.scrollWidth,
                groupClientWidth: group.clientWidth,
                groupRight: group.getBoundingClientRect().right,
                selectHeight: selects.length ? selects[0].getBoundingClientRect().height : null,
                coarse: matchMedia('(pointer: coarse)').matches,
              };
            }
            """,
            new[] { room, report });

    /// <summary>Nothing scrolls sideways; on a phone each button in the schedule is at least 44px tall, and the fields too where <paramref name="fields"/> is set.</summary>
    private static void AssertCardFits(JsonElement m, bool phone, string at, bool fields = false)
    {
        const double tolerance = 0.5;
        Assert.True(m.GetProperty("docScrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + tolerance, $"{at}: the page scrolls sideways: {m}");
        Assert.True(m.GetProperty("groupScrollWidth").GetDouble() <= m.GetProperty("groupClientWidth").GetDouble() + tolerance, $"{at}: the schedule scrolls sideways: {m}");
        Assert.True(m.GetProperty("groupRight").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + tolerance, $"{at}: the schedule runs off the screen: {m}");

        if (!phone) return;

        Assert.True(m.GetProperty("coarse").GetBoolean(), $"{at}: the phone profile has no coarse pointer: {m}");
        Assert.True(m.GetProperty("minButton").GetDouble() >= 44 - tolerance, $"{at}: a button is under 44px tall: {m}");
        // The progress report's fields are HA-2902's component, and its own dialog case holds them to 44px; the card holds the controls it adds.
        if (fields) Assert.True(m.GetProperty("minField").GetDouble() >= 44 - tolerance, $"{at}: a field is under 44px tall: {m}");
    }

    private static Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme) =>
        harness.EvaluateAsync<bool>(
            deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Files two projects, connects Acme, binds both, and sets up three rooms: one scheduled, one not, one that chose projects and ticked none.</summary>
    private static async Task SeedScheduleAsync(string baseUrl, string zone)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var spotlite = await PostJsonAsync(http, "/api/projects", new ProjectCreateRequest("SPO", "Spotlite"));
        var hive = await PostJsonAsync(http, "/api/projects", new ProjectCreateRequest("BEE", "Hive"));
        var workspace = await PostJsonAsync(http, "/api/chat/workspaces", new { token = FakeChatProvider.AcmeToken });
        var workspaceId = workspace.GetProperty("id").GetInt32();

        using (var bound = await http.PutAsJsonAsync(
            $"/api/chat/workspaces/{workspaceId}/projects", new { projectIds = new[] { spotlite.GetProperty("id").GetInt32(), hive.GetProperty("id").GetInt32() } }, Web))
            Assert.True(bound.IsSuccessStatusCode, $"binding the projects answered {(int)bound.StatusCode}: {await bound.Content.ReadAsStringAsync()}");

        var first = await PostJsonAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C1", Scheduled, false, false, false, false, true, null));
        await PostJsonAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C2", Unscheduled, true, false, false, false, true, null));
        await PostJsonAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C3", NoProject, false, false, false, false, false, null));

        using var put = await http.PutAsJsonAsync(
            $"/api/chat/rooms/{first.GetProperty("id").GetInt32()}/report-schedule",
            new { every = 2, weekday = "friday", at = "09:00", timeZone = zone, written = "client" }, Web);
        Assert.True(put.IsSuccessStatusCode, $"setting the schedule answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");
    }

    /// <summary>A report the first room has been sent, covering the fortnight before it: a sent <c>report</c> message and the post that queued it.</summary>
    private static async Task SeedLastPostAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        var room = await db.ChatRooms.SingleAsync(r => r.Name == Scheduled);
        const string subject = "report:seeded-1";
        db.ChatMessages.Add(new EfHatchChatMessage
        {
            RoomId = room.Id, WorkspaceId = room.WorkspaceId, Kind = "report", Subject = subject, Content = "{}",
            Revision = 1, SentRevision = 1, QueuedAt = now.AddDays(-3), PendingSince = now.AddDays(-3),
        });
        db.ChatRoomReportPosts.Add(new EfHatchChatRoomReportPost
        {
            RoomId = room.Id, Subject = subject, CoversFrom = now.AddDays(-17), CoversTo = now.AddDays(-3),
        });
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> PostJsonAsync(HttpClient http, string path, object body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");

        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<List<JsonElement>> SchedulesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var text = await http.GetStringAsync("/api/chat/report-schedules");

        return [.. JsonDocument.Parse(text).RootElement.EnumerateArray().Select(e => e.Clone())];
    }

    /// <summary>How many elements match a Playwright selector, so <c>:text-is</c> works.</summary>
    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    /// <summary>The text of the first element matching a Playwright selector, so <c>:has-text</c> works.</summary>
    private static async Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        await deadline.BoundAsync($"reading {selector}", () => harness.Page!.Locator(selector).First.TextContentAsync()) ?? "";

    /// <summary>On a phone, nothing may run off the screen.</summary>
    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, DeviceProfile? profile)
    {
        if (profile is null) return;

        var measured = await harness.EvaluateAsync<double[]>(
            deadline, "measuring the page",
            "() => [document.documentElement.scrollWidth, window.innerWidth]");
        output.WriteLine($"scrollWidth {measured[0]}, innerWidth {measured[1]}");
        Assert.True(measured[0] <= measured[1], $"the page runs off the screen: scrollWidth {measured[0]} > innerWidth {measured[1]}");
    }

    /// <summary>Types a token into the add form's box, the way a person would, and presses Connect. The box is empty again once the page has answered.</summary>
    private static async Task ConnectAsync(E2eHarness harness, Deadline deadline, string token)
    {
        await deadline.BoundAsync("typing the token", () => harness.Page!.FillAsync($"{Form} input[type=password]", token));
        await harness.ClickAsync(deadline, $"{Form} button:has-text(\"Connect\")");
        await harness.WaitForFunctionAsync(
            deadline, "waiting for the box to empty",
            "(form) => document.querySelector(form + ' input[type=password]').value === ''", Form);
    }

    /// <summary>No token, or part of one, is in the text of the page or in any box on it.</summary>
    private static async Task AssertNoTokenOnPageAsync(E2eHarness harness, Deadline deadline)
    {
        var shown = await harness.EvaluateAsync<string>(
            deadline, "reading everything the page shows",
            "() => document.body.innerText + ' ' + [...document.querySelectorAll('input')].map(i => i.value).join(' ') + ' ' + document.body.innerHTML");

        foreach (var token in new[]
        {
            FakeChatProvider.AcmeToken, FakeChatProvider.AcmeNewToken, FakeChatProvider.GlobexToken, FakeChatProvider.InitechToken, FakeChatProvider.RefusedToken,
        })
        {
            Assert.DoesNotContain(token, shown);
            Assert.DoesNotContain(token["xoxb-".Length..], shown);
        }

        foreach (var appToken in new[]
        {
            FakeChatProvider.AcmeAppToken, FakeChatProvider.AcmeNewAppToken, FakeChatProvider.GlobexAppToken, FakeChatProvider.InitechAppToken, FakeChatProvider.RefusedAppToken,
        })
        {
            Assert.DoesNotContain(appToken, shown);
            Assert.DoesNotContain(appToken["xapp-".Length..], shown);
        }

        // Nothing on the page is shaped like an app-level token, so no placeholder or hint can have one.
        Assert.DoesNotContain("xapp-", shown);
    }
}
