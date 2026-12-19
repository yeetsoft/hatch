using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The Socket Mode listener, over a fake socket and a stub for the call that
/// opens it: nothing here reaches Slack or opens a real connection. The thin
/// <c>ClientWebSocket</c> wrapper itself has no test, for that reason. The field
/// names and disconnect reasons are as remembered from Slack's documentation,
/// so these tests pin them and a real workspace is the check.
/// </summary>
public class SlackChatProviderListenTests
{
    private const string AppToken = "xapp-1-A111-222-secret-app-token";
    private const string Address = "wss://wss-primary.example.test/link/?ticket=secret-ticket&app_id=A111";
    private const string ReplyUrl = "https://hooks.example.test/actions/secret-reply";

    private static readonly string OpenReply = $$"""{"ok":true,"url":"{{Address}}"}""";

    private const string Hello = """{"type":"hello","num_connections":1}""";

    private static string Press(string? messageTs = "1700000000.000100", string value = "\"yes\"", string? replyUrl = ReplyUrl) =>
        "{\"envelope_id\":\"env-1\",\"type\":\"interactive\",\"accepts_response_payload\":false,\"payload\":{"
        + "\"type\":\"block_actions\",\"user\":{\"id\":\"U1\"},\"channel\":{\"id\":\"C1\"},"
        + (messageTs is null ? "" : $"\"message\":{{\"ts\":\"{messageTs}\"}},")
        + (replyUrl is null ? "" : $"\"response_url\":\"{replyUrl}\",")
        + $"\"actions\":[{{\"action_id\":\"answer\",\"value\":{value}}}]}}}}";

    // ---- opening ----

    [Fact]
    public async Task Hello_CallsOpened_AndTheOpenCallIsAPostWithTheAppToken()
    {
        var (provider, http, sockets, _) = Build(Frame.Text(Hello), Frame.Close());
        var opened = 0;

        var end = await provider.ListenAsync(AppToken, _ => { opened++; return Task.CompletedTask; }, _ => { }, default);

        Assert.Equal(1, opened);
        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
        var request = Assert.Single(http.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://slack.com/api/apps.connections.open", request.Url);
        Assert.Equal($"Bearer {AppToken}", Assert.Single(http.AuthorizationHeaders));
        Assert.Equal(new Uri(Address), Assert.Single(sockets.Addresses));
    }

    [Fact]
    public async Task APressIsReadIntoEveryPart()
    {
        var presses = await Presses(Press());

        Assert.Equal(new ChatPress("U1", "C1", "1700000000.000100", "answer", "yes", ReplyUrl), Assert.Single(presses));
    }

    [Fact]
    public async Task TheMessageIdFallsBackToTheContainer_AndAMissingValueIsNull()
    {
        var press = """
            {"envelope_id":"e","type":"interactive","payload":{"type":"block_actions","user":{"id":"U1"},"channel":{"id":"C1"},
            "container":{"message_ts":"9.9"},"response_url":"https://hooks.example.test/x","actions":[{"action_id":"a"}]}}
            """;

        var got = Assert.Single(await Presses(press));

        Assert.Equal("9.9", got.MessageId);
        Assert.Null(got.Value);
    }

    [Fact]
    public void APressPrintsWithoutItsReplyAddress()
    {
        var press = new ChatPress("U1", "C1", "1.2", "answer", "yes", ReplyUrl);

        var text = press.ToString();

        Assert.DoesNotContain("secret-reply", text);
        Assert.DoesNotContain("hooks.example.test", text);
        Assert.Contains("U1", text);
        Assert.Contains("answer", text);
    }

    [Fact]
    public async Task EveryEnvelopeIsAcknowledged_BeforeThePressIsHandedOver()
    {
        var order = new List<string>();
        var (provider, _, sockets, _) = Build(Frame.Text(Hello), Frame.Text(Press()), Frame.Close());
        sockets.Connection.Order = order;

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => order.Add("pressed"), default);

        Assert.Equal(["sent:{\"envelope_id\":\"env-1\"}", "pressed"], order);
    }

    // ---- a callback that throws ----

    [Fact]
    public async Task AThrowingPressedAndAThrowingOpened_DoNotEndTheRead()
    {
        var (provider, _, sockets, logs) = Build(
            Frame.Text(Hello), Frame.Text(Press()), Frame.Text(Press()), Frame.Text("""{"type":"disconnect","reason":"refresh_requested"}"""));
        var pressed = 0;

        var end = await provider.ListenAsync(
            AppToken, _ => throw new InvalidOperationException(ReplyUrl), _ => { pressed++; throw new InvalidOperationException(ReplyUrl); }, default);

        Assert.Equal(2, pressed);
        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
        Assert.Equal(2, sockets.Connection.Sent.Count);
        AssertNothingLeaked(logs, end);
    }

    // ---- what is acknowledged and dropped ----

    [Theory]
    [InlineData("""{"envelope_id":"e1","type":"events_api","payload":{"event":{"type":"message"}}}""")]
    [InlineData("""{"envelope_id":"e1","type":"something_new"}""")]
    [InlineData("""{"envelope_id":"e1","type":"interactive","payload":{"type":"view_submission"}}""")]
    [InlineData("""{"envelope_id":"e1","type":"interactive","payload":{"type":"block_actions","actions":[]}}""")]
    public async Task AnUnknownEnvelope_OrANonPress_IsAcknowledgedAndDropped(string frame)
    {
        var (provider, _, sockets, _) = Build(Frame.Text(Hello), Frame.Text(frame), Frame.Close());
        var pressed = 0;

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => pressed++, default);

        Assert.Equal(0, pressed);
        Assert.Equal(["{\"envelope_id\":\"e1\"}"], sockets.Connection.Sent);
        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("channel")]
    [InlineData("message")]
    [InlineData("response_url")]
    [InlineData("action_id")]
    public async Task APressMissingAPart_IsAcknowledgedAndDropped(string missing)
    {
        var frame = missing switch
        {
            "user" => Press().Replace("\"user\":{\"id\":\"U1\"},", ""),
            "channel" => Press().Replace("\"channel\":{\"id\":\"C1\"},", ""),
            "message" => Press(messageTs: null),
            "response_url" => Press(replyUrl: null),
            _ => Press().Replace("\"action_id\":\"answer\",", ""),
        };
        Assert.NotEqual(Press(), frame);

        var (provider, _, sockets, _) = Build(Frame.Text(Hello), Frame.Text(frame), Frame.Close());
        var pressed = 0;

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => pressed++, default);

        Assert.Equal(0, pressed);
        Assert.Single(sockets.Connection.Sent);
    }

    [Fact]
    public async Task NonJsonText_IsIgnored_AndTheReadGoesOn()
    {
        var presses = await Presses("not json at all " + ReplyUrl, "[1,2]", "42");

        Assert.Empty(presses);
    }

    // ---- how it ends ----

    [Theory]
    [InlineData("warning")]
    [InlineData("refresh_requested")]
    [InlineData("something_else")]
    public async Task ADisconnect_ClosesOurSide_AndEndsReopen(string reason)
    {
        var (provider, _, sockets, _) = Build(Frame.Text(Hello), Frame.Text($"{{\"type\":\"disconnect\",\"reason\":\"{reason}\"}}"));

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
        Assert.Equal(1, sockets.Connection.Closes);
    }

    [Fact]
    public async Task LinkDisabled_EndsLinkDisabled_WithASentenceSayingSocketModeIsOff()
    {
        var (provider, _, _, _) = Build(Frame.Text(Hello), Frame.Text("""{"type":"disconnect","reason":"link_disabled"}"""));

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.LinkDisabled, end.Kind);
        Assert.Contains("Socket Mode is turned off", end.Sentence);
    }

    [Fact]
    public async Task ADroppedSocket_AfterHello_EndsReopen()
    {
        var (provider, _, _, _) = Build(Frame.Text(Hello), Frame.Close());

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
    }

    [Fact]
    public async Task AReceiveThatThrows_EndsReopenAfterHello_AndRefusedBefore()
    {
        var failure = new WebSocketException("failed for " + Address);

        var (after, _, _, afterLogs) = Build(Frame.Text(Hello), Frame.Throw(failure));
        var reopened = await after.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        var (before, _, _, beforeLogs) = Build(Frame.Throw(failure));
        var refused = await before.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Reopen, reopened.Kind);
        Assert.Equal(ChatListenEndKind.Refused, refused.Kind);
        AssertNothingLeaked(afterLogs, reopened);
        AssertNothingLeaked(beforeLogs, refused);
    }

    [Fact]
    public async Task ASendThatThrows_EndsReopen()
    {
        var (provider, _, sockets, _) = Build(Frame.Text(Hello), Frame.Text(Press()));
        sockets.Connection.SendError = new WebSocketException("failed for " + Address);

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
    }

    [Fact]
    public async Task AMessageOverTheLimit_EndsReopenAfterHello()
    {
        var (provider, _, _, _) = Build(Frame.Text(Hello), Frame.Throw(new SocketMessageTooLargeException()));

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
    }

    [Fact]
    public async Task ACloseBeforeHello_IsRefused()
    {
        var (provider, _, _, _) = Build(Frame.Close());

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Refused, end.Kind);
        Assert.False(string.IsNullOrWhiteSpace(end.Sentence));
    }

    [Fact]
    public async Task Cancellation_ClosesTheSocket_AndEndsStopped()
    {
        using var cts = new CancellationTokenSource();
        var (provider, _, sockets, _) = Build(Frame.Text(Hello));

        var end = await provider.ListenAsync(AppToken, _ => { cts.Cancel(); return Task.CompletedTask; }, _ => { }, cts.Token);

        Assert.Equal(ChatListenEndKind.Stopped, end.Kind);
        Assert.Equal(1, sockets.Connection.Closes);
        Assert.True(sockets.Connection.Disposed);
    }

    [Fact]
    public async Task Cancellation_BeforeTheOpenCall_EndsStopped()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var (provider, _, sockets, _) = Build();

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, cts.Token);

        Assert.Equal(ChatListenEndKind.Stopped, end.Kind);
        Assert.Empty(sockets.Addresses);
    }

    // ---- refusals to open ----

    [Fact]
    public async Task ARefusedOpen_IsRefused_WithTheAppTokenSentence_AndNoSocket()
    {
        var (provider, _, sockets, logs) = Build(
            openReply: StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":false,"error":"invalid_auth"}"""));

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Refused, end.Kind);
        Assert.Equal("Slack did not accept that app-level token; check it was copied whole, or make a new one", end.Sentence);
        Assert.Null(end.RetryAfter);
        Assert.Empty(sockets.Addresses);
        AssertNothingLeaked(logs, end);
    }

    [Fact]
    public async Task AThrottle_IsRefused_AndCarriesHowLongSlackAsked()
    {
        var throttled = StubHttpMessageHandler.Json((HttpStatusCode)429, "{}");
        throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
        var (provider, _, sockets, _) = Build(openReply: throttled);

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Refused, end.Kind);
        Assert.Equal(TimeSpan.FromSeconds(7), end.RetryAfter);
        Assert.Contains("7 seconds", end.Sentence);
        Assert.Empty(sockets.Addresses);
    }

    [Fact]
    public async Task AThrottleInTheBody_CarriesHowLongSlackAsked()
    {
        var throttled = StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":false,"error":"ratelimited"}""");
        throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
        var (provider, _, _, _) = Build(openReply: throttled);

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(TimeSpan.FromSeconds(3), end.RetryAfter);
    }

    [Fact]
    public async Task AWrongPrefix_IsRefused_AndNothingIsSent()
    {
        var (provider, http, sockets, _) = Build();

        var end = await provider.ListenAsync("xoxb-1-not-an-app-token", _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Refused, end.Kind);
        Assert.Empty(http.Requests);
        Assert.Empty(sockets.Addresses);
        Assert.DoesNotContain("not-an-app-token", end.Sentence);
    }

    [Theory]
    [InlineData("""{"ok":true}""")]
    [InlineData("""{"ok":true,"url":"ws://wss.example.test/link"}""")]
    [InlineData("""{"ok":true,"url":"https://wss.example.test/link"}""")]
    [InlineData("""{"ok":true,"url":"/relative/link"}""")]
    [InlineData("""{"ok":true,"url":"not an address"}""")]
    public async Task NoUsableAddress_IsRefused_AndNoSocketIsOpened(string reply)
    {
        var (provider, _, sockets, logs) = Build(openReply: StubHttpMessageHandler.Json(HttpStatusCode.OK, reply));

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Refused, end.Kind);
        Assert.Empty(sockets.Addresses);
        Assert.DoesNotContain("wss.example.test", end.Sentence + string.Join("", logs.Messages));
    }

    [Fact]
    public async Task AFailedConnect_IsRefused_WithNoAddressAnywhere()
    {
        var (provider, _, sockets, logs) = Build();
        sockets.ConnectError = new WebSocketException("could not reach " + Address);

        var end = await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, default);

        Assert.Equal(ChatListenEndKind.Refused, end.Kind);
        AssertNothingLeaked(logs, end);
    }

    // ---- keep-alive and logging ----

    [Fact]
    public void TheRealSocket_PingsAndGivesUpOnASilentPeer_EveryTwentySeconds()
    {
        using var socket = new ClientWebSocket();

        ClientWebSocketConnector.Configure(socket.Options);

        Assert.Equal(TimeSpan.FromSeconds(20), socket.Options.KeepAliveInterval);
        Assert.Equal(TimeSpan.FromSeconds(20), socket.Options.KeepAliveTimeout);
    }

    [Fact]
    public async Task AWholeSession_LeavesNoTokenAndNoAddressInALogLineOrASentence()
    {
        var (provider, _, _, logs) = Build(
            Frame.Text(Hello),
            Frame.Text("garbage " + Address),
            Frame.Text(Press()),
            Frame.Text(Press(messageTs: null)),
            Frame.Throw(new WebSocketException("dropped " + Address + " " + ReplyUrl)));
        var seen = new List<ChatPress>();

        var end = await provider.ListenAsync(
            AppToken, _ => throw new InvalidOperationException(Address), p => { seen.Add(p); throw new InvalidOperationException(ReplyUrl); }, default);

        Assert.Single(seen);
        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
        AssertNothingLeaked(logs, end);
        Assert.NotEmpty(logs.Messages);
    }

    // ---- a mention ----

    private static string Mention(string eventFields) =>
        "{\"envelope_id\":\"env-m\",\"type\":\"events_api\",\"payload\":{\"type\":\"event_callback\","
        + "\"authorizations\":[{\"user_id\":\"UBOT\",\"is_bot\":true}],"
        + "\"event\":{\"type\":\"app_mention\"," + eventFields + "}}}";

    [Fact]
    public async Task AMentionIsRead_WithTheAppsOwnMentionTakenOut()
    {
        var got = Assert.Single(await Mentions(Mention(
            "\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"<@UBOT> bug The page &amp; the <@U2> menu\"")));

        Assert.Equal("U1", got.MemberId);
        Assert.Equal("C1", got.ChannelId);
        Assert.Equal("1.5", got.MessageId);
        Assert.Equal("1.5", got.ThreadId);
        Assert.Equal("bug The page & the @U2 menu", got.Text);
        Assert.Equal(["U2"], got.Members);
        Assert.Equal("UBOT", got.AppMemberId);
    }

    [Fact]
    public async Task AMentionInAThread_RepliesInThatThread()
    {
        var got = Assert.Single(await Mentions(Mention(
            "\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.9\",\"thread_ts\":\"1.1\",\"text\":\"<@UBOT> hi\"")));

        Assert.Equal("1.9", got.MessageId);
        Assert.Equal("1.1", got.ThreadId);
    }

    [Theory]
    [InlineData("\"user\":\"U1\",\"bot_id\":\"B1\",\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"<@UBOT> x\"")]
    [InlineData("\"user\":\"U1\",\"subtype\":\"message_changed\",\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"<@UBOT> x\"")]
    [InlineData("\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"<@UBOT> x\"")]
    [InlineData("\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\"")]
    public async Task ABotsMention_AnEdit_OrOneMissingAPart_IsAcknowledgedAndDropped(string fields)
    {
        var (provider, _, sockets, _) = Build(Frame.Text(Hello), Frame.Text(Mention(fields)), Frame.Close());
        var mentioned = 0;

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, _ => mentioned++, default);

        Assert.Equal(0, mentioned);
        Assert.Equal(["{\"envelope_id\":\"env-m\"}"], sockets.Connection.Sent);
    }

    // ---- channels ----

    private static string Changed(string fields) =>
        "{\"envelope_id\":\"env-c\",\"type\":\"events_api\",\"payload\":{\"type\":\"event_callback\","
        + "\"authorizations\":[{\"user_id\":\"UBOT\",\"is_bot\":true}],"
        + "\"event\":{" + fields + "}}}";

    [Theory]
    [InlineData("\"type\":\"channel_created\",\"channel\":{\"id\":\"C1\",\"name\":\"new\"}", ChatChannelEventKind.Opened)]
    [InlineData("\"type\":\"channel_unarchive\",\"channel\":\"C1\",\"user\":\"U1\"", ChatChannelEventKind.Opened)]
    [InlineData("\"type\":\"channel_left\",\"channel\":\"C1\"", ChatChannelEventKind.AppRemoved)]
    [InlineData("\"type\":\"member_left_channel\",\"channel\":\"C1\",\"user\":\"UBOT\"", ChatChannelEventKind.AppRemoved)]
    [InlineData("\"type\":\"member_joined_channel\",\"channel\":\"C1\",\"user\":\"UBOT\"", ChatChannelEventKind.AppAdded)]
    public async Task AChangeToAChannel_IsRead(string fields, ChatChannelEventKind kind)
    {
        Assert.Equal(new ChatChannelEvent(kind, "C1"), Assert.Single(await Changes(Changed(fields))));
    }

    [Theory]
    // People come and go all day: only the app's own joins and leaves are read.
    [InlineData("\"type\":\"member_left_channel\",\"channel\":\"C1\",\"user\":\"U1\"")]
    [InlineData("\"type\":\"member_joined_channel\",\"channel\":\"C1\",\"user\":\"U1\"")]
    [InlineData("\"type\":\"channel_created\",\"channel\":\"C1\"")]
    [InlineData("\"type\":\"channel_left\"")]
    public async Task AnotherMembersComingAndGoing_OrAChangeMissingAPart_IsDropped(string fields)
    {
        Assert.Empty(await Changes(Changed(fields)));
    }

    private static async Task<IReadOnlyList<ChatChannelEvent>> Changes(params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var (provider, _, _, _) = Build(script.ToArray());
        var seen = new List<ChatChannelEvent>();

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, _ => { }, seen.Add, default);

        return seen;
    }

    private const string Unread = "secret-unread-words";

    private static string Event(string fields) =>
        "{\"envelope_id\":\"env-e\",\"type\":\"events_api\",\"payload\":{\"type\":\"event_callback\","
        + "\"event\":{" + fields + "}}}";

    private static string Message(string channelType) => Event(
        $"\"type\":\"message\",\"channel_type\":\"{channelType}\",\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"{Unread}\"");

    public static TheoryData<string> EventsNothingHandlesYet() => new()
    {
        Event($"\"type\":\"reaction_added\",\"user\":\"U1\",\"reaction\":\"{Unread}\",\"item\":{{\"channel\":\"C1\",\"ts\":\"1.5\"}}"),
        Event($"\"type\":\"member_joined_channel\",\"user\":\"U1\",\"channel\":\"{Unread}\""),
        Event($"\"type\":\"link_shared\",\"user\":\"U1\",\"channel\":\"C1\",\"links\":[{{\"url\":\"https://hatch.example/{Unread}\"}}]"),
    };

    [Theory]
    [MemberData(nameof(EventsNothingHandlesYet))]
    public async Task AnEventNothingHandlesYet_IsAcknowledgedAndDropped_AndItsWordsAreNotLogged(string frame)
    {
        var (provider, _, sockets, logs) = Build(Frame.Text(Hello), Frame.Text(frame), Frame.Close());
        var handed = 0;

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => handed++, _ => handed++, default);

        Assert.Equal(0, handed);
        Assert.Equal(["{\"envelope_id\":\"env-e\"}"], sockets.Connection.Sent);
        Assert.DoesNotContain(Unread, string.Join("\n", logs.Messages));
    }

    // ---- a slash command ----

    private const string CommandUrl = "https://hooks.example/commands/secret-address";

    private static string Command(string payload) =>
        "{\"envelope_id\":\"env-c\",\"type\":\"slash_commands\",\"payload\":{" + payload + "}}";

    private static string HatchCommand(string text, string extra = "") =>
        $"\"command\":\"/hatch\",\"user_id\":\"U1\",\"channel_id\":\"C1\",\"response_url\":\"{CommandUrl}\",\"text\":\"{text}\"{extra}";

    private static async Task<(IReadOnlyList<ChatCommand> Seen, FakeSocketConnector Sockets, CapturedLogs Logs)> Commands(params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var (provider, _, sockets, logs) = Build(script.ToArray());
        var seen = new List<ChatCommand>();

        await provider.ListenAsync(
            AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, seen.Add, default);

        return (seen, sockets, logs);
    }

    [Fact]
    public async Task ACommand_IsReadAndAcknowledged_WithItsWordsAndItsAddress()
    {
        var (seen, sockets, _) = await Commands(Command(HatchCommand("bug The export page will not load")));

        var command = Assert.Single(seen);
        Assert.Equal(("U1", "C1", "bug The export page will not load", CommandUrl), (command.MemberId, command.ChannelId, command.Text, command.ReplyUrl));
        Assert.Equal(["{\"envelope_id\":\"env-c\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task ACommandWithNoText_IsStillACommand_WithEmptyWords()
    {
        var (seen, _, _) = await Commands(Command(
            $"\"command\":\"/hatch\",\"user_id\":\"U1\",\"channel_id\":\"C1\",\"response_url\":\"{CommandUrl}\""));

        Assert.Equal("", Assert.Single(seen).Text);
    }

    [Theory]
    [InlineData("\"command\":\"/other\",\"user_id\":\"U1\",\"channel_id\":\"C1\",\"response_url\":\"https://hooks.example/a\",\"text\":\"x\"")]
    [InlineData("\"user_id\":\"U1\",\"channel_id\":\"C1\",\"response_url\":\"https://hooks.example/a\",\"text\":\"x\"")]
    [InlineData("\"command\":\"/hatch\",\"user_id\":\"U1\",\"channel_id\":\"C1\",\"text\":\"x\"")]
    [InlineData("\"command\":\"/hatch\",\"channel_id\":\"C1\",\"response_url\":\"https://hooks.example/a\",\"text\":\"x\"")]
    [InlineData("\"command\":\"/hatch\",\"user_id\":\"U1\",\"response_url\":\"https://hooks.example/a\",\"text\":\"x\"")]
    public async Task ACommandWithAnotherName_OrMissingAPart_IsAcknowledgedAndDropped(string payload)
    {
        var (seen, sockets, _) = await Commands(Command(payload));

        Assert.Empty(seen);
        Assert.Equal(["{\"envelope_id\":\"env-c\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task NoLogLine_HoldsACommandsWordsOrItsAddress()
    {
        var (_, _, logs) = await Commands(
            Command(HatchCommand(Unread)),
            Command("\"command\":\"/other\",\"user_id\":\"U1\",\"channel_id\":\"C1\",\"response_url\":\"" + CommandUrl + $"\",\"text\":\"{Unread}\""));
        var all = string.Join("\n", logs.Messages);

        Assert.DoesNotContain(Unread, all);
        Assert.DoesNotContain("secret-address", all);
    }

    [Fact]
    public async Task ACommandsCallbackThatThrows_IsLoggedByItsType_AndListeningGoesOn()
    {
        var script = new[] { Frame.Text(Hello), Frame.Text(Command(HatchCommand(Unread))), Frame.Text(Command(HatchCommand("two"))), Frame.Close() };
        var (provider, _, _, logs) = Build(script);
        var texts = new List<string>();

        await provider.ListenAsync(
            AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, _ => { }, _ => { }, _ => { },
            c =>
            {
                texts.Add(c.Text);
                if (c.Text == Unread) throw new InvalidOperationException(Unread + CommandUrl);
            },
            default);

        Assert.Equal([Unread, "two"], texts);
        var all = string.Join("\n", logs.Messages);
        Assert.Contains("InvalidOperationException", all);
        Assert.DoesNotContain(Unread, all);
        Assert.DoesNotContain("secret-address", all);
    }

    [Fact]
    public async Task APostSlackSendsAsAMessageAndAsAMention_IsOneMention()
    {
        var mention = Mention("\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"<@UBOT> hi\"");

        var got = Assert.Single(await Mentions(Message("channel"), mention));

        Assert.Equal("hi", got.Text);
    }

    // ---- a reply in a thread ----

    private static string Reply(string eventFields) =>
        "{\"envelope_id\":\"env-r\",\"type\":\"events_api\",\"payload\":{\"type\":\"event_callback\","
        + "\"authorizations\":[{\"user_id\":\"UBOT\",\"is_bot\":true}],"
        + "\"event\":{\"type\":\"message\"," + eventFields + "}}}";

    private const string ReplyFields = "\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.9\",\"thread_ts\":\"1.5\"";

    [Theory]
    [InlineData("")]
    [InlineData("\"subtype\":\"file_share\",")]
    [InlineData("\"subtype\":\"thread_broadcast\",")]
    [InlineData("\"subtype\":\"me_message\",")]
    public async Task APersonsReplyInAThread_IsRead(string subtype)
    {
        var got = Assert.Single(await Replies(Reply(
            subtype + ReplyFields + ",\"text\":\"<@U2> the menu &amp; the page\"")));

        Assert.Equal("U1", got.MemberId);
        Assert.Equal("C1", got.ChannelId);
        Assert.Equal("1.9", got.MessageId);
        Assert.Equal("1.5", got.ThreadId);
        // The first member mentioned is somebody else's, and stays.
        Assert.Equal("@U2 the menu & the page", got.Text);
        Assert.Equal(["U2"], got.Members);
    }

    [Theory]
    [InlineData(ReplyFields + ",\"bot_id\":\"B1\",\"text\":\"secret-unread-words\"")]
    [InlineData(ReplyFields + ",\"subtype\":\"message_changed\",\"text\":\"secret-unread-words\"")]
    [InlineData(ReplyFields + ",\"subtype\":\"message_deleted\",\"text\":\"secret-unread-words\"")]
    [InlineData(ReplyFields + ",\"text\":\"<@UBOT> secret-unread-words\"")]
    [InlineData(ReplyFields + ",\"text\":\"secret-unread-words <@UBOT|hatch>\"")]
    [InlineData(ReplyFields + ",\"text\":\"\"")]
    [InlineData(ReplyFields)]
    [InlineData("\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.9\",\"text\":\"secret-unread-words\"")]
    [InlineData("\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\",\"thread_ts\":\"1.5\",\"text\":\"secret-unread-words\"")]
    [InlineData(DirectFields + ",\"bot_id\":\"B1\",\"text\":\"secret-unread-words\"")]
    [InlineData("\"channel_type\":\"im\",\"user\":\"UBOT\",\"channel\":\"D1\",\"ts\":\"1.5\",\"text\":\"secret-unread-words\"")]
    [InlineData(DirectFields + ",\"subtype\":\"message_changed\",\"text\":\"secret-unread-words\"")]
    [InlineData(DirectFields + ",\"text\":\"\"")]
    [InlineData("\"channel_type\":\"mpim\",\"user\":\"U1\",\"channel\":\"G1\",\"ts\":\"1.9\",\"thread_ts\":\"1.5\",\"text\":\"<@UBOT> secret-unread-words\"")]
    [InlineData("\"channel_type\":\"mpim\",\"user\":\"U1\",\"channel\":\"G1\",\"ts\":\"1.5\",\"text\":\"secret-unread-words\"")]
    [InlineData(PostFields + ",\"bot_id\":\"B1\",\"text\":\"secret-unread-words\"")]
    [InlineData(PostFields + ",\"subtype\":\"message_changed\",\"text\":\"secret-unread-words\"")]
    [InlineData(PostFields + ",\"subtype\":\"channel_join\",\"text\":\"secret-unread-words\"")]
    [InlineData(PostFields + ",\"text\":\"<@UBOT> secret-unread-words\"")]
    [InlineData(PostFields + ",\"text\":\"\"")]
    [InlineData("\"channel\":\"C1\",\"ts\":\"1.9\",\"thread_ts\":\"1.5\",\"text\":\"secret-unread-words\"")]
    public async Task AnyOtherMessage_IsAcknowledgedAndDropped_AndItsWordsAreNotLogged(string fields)
    {
        var (provider, _, sockets, logs) = Build(Frame.Text(Hello), Frame.Text(Reply(fields)), Frame.Close());
        var handed = 0;

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => handed++, _ => handed++, _ => handed++, default);

        Assert.Equal(0, handed);
        Assert.Equal(["{\"envelope_id\":\"env-r\"}"], sockets.Connection.Sent);
        Assert.DoesNotContain(Unread, string.Join("\n", logs.Messages));
    }

    private const string PostFields = "\"channel_type\":\"channel\",\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\"";

    [Theory]
    [InlineData("channel", "")]
    [InlineData("channel", ",\"thread_ts\":\"1.5\"")]
    [InlineData("group", "")]
    [InlineData("group", ",\"subtype\":\"file_share\"")]
    public async Task APersonsPostToAChannel_IsRead_AsItsOwnThread(string channelType, string more)
    {
        var got = Assert.Single(await Replies(Reply(
            $"\"channel_type\":\"{channelType}\",\"user\":\"U1\",\"channel\":\"C1\",\"ts\":\"1.5\",\"text\":\"the menu\"{more}")));

        Assert.Equal("1.5", got.MessageId);
        Assert.Equal("1.5", got.ThreadId);
        Assert.Equal(channelType, got.ChannelType);
        Assert.Equal("the menu", got.Text);
    }

    private const string DirectFields = "\"channel_type\":\"im\",\"user\":\"U1\",\"channel\":\"D1\",\"ts\":\"1.5\"";

    [Theory]
    [InlineData("im", "the menu", "the menu")]
    [InlineData("im", "<@UBOT> the menu", "the menu")]
    [InlineData("mpim", "<@UBOT> the menu", "the menu")]
    [InlineData("mpim", "the menu <@UBOT|hatch>", "the menu")]
    public async Task APersonsDirectMessage_IsRead_AsItsOwnThread(string channelType, string text, string read)
    {
        var got = Assert.Single(await Replies(Reply(
            $"\"channel_type\":\"{channelType}\",\"user\":\"U1\",\"channel\":\"D1\",\"ts\":\"1.5\",\"text\":\"{text}\"")));

        Assert.Equal("1.5", got.MessageId);
        Assert.Equal("1.5", got.ThreadId);
        Assert.Equal(channelType, got.ChannelType);
        Assert.Equal(read, got.Text);
        Assert.Empty(got.Members);
    }

    [Fact]
    public async Task AReplyInADirectMessage_IsReadAsAReply()
    {
        var got = Assert.Single(await Replies(Reply(
            "\"channel_type\":\"im\",\"user\":\"U1\",\"channel\":\"D1\",\"ts\":\"1.9\",\"thread_ts\":\"1.5\",\"text\":\"more detail\"")));

        Assert.Equal("1.9", got.MessageId);
        Assert.Equal("1.5", got.ThreadId);
    }

    [Fact]
    public async Task AThrowingMessagedCallback_DoesNotEndTheListening()
    {
        var frame = Reply(ReplyFields + ",\"text\":\"secret-unread-words\"");
        var (provider, _, _, logs) = Build(Frame.Text(Hello), Frame.Text(frame), Frame.Text(frame), Frame.Close());
        var seen = 0;

        var end = await provider.ListenAsync(
            AppToken, _ => Task.CompletedTask, _ => { }, _ => { },
            _ => { seen++; throw new InvalidOperationException(Unread); }, default);

        Assert.Equal(2, seen);
        Assert.Equal(ChatListenEndKind.Reopen, end.Kind);
        Assert.DoesNotContain(Unread, string.Join("\n", logs.Messages));
    }

    // ---- a reaction ----

    private static string Reaction(string eventFields) =>
        "{\"envelope_id\":\"env-x\",\"type\":\"events_api\",\"payload\":{\"type\":\"event_callback\","
        + "\"authorizations\":[{\"user_id\":\"UBOT\",\"is_bot\":true}],"
        + "\"event\":{\"type\":\"reaction_added\"," + eventFields + "}}}";

    private const string ReactionFields = "\"user\":\"U1\",\"reaction\":\"ticket\",\"item\":{\"type\":\"message\",\"channel\":\"C1\",\"ts\":\"1.5\"}";

    [Fact]
    public async Task AReactionIsRead_IntoEveryPart()
    {
        var got = Assert.Single(await Reactions(Reaction(ReactionFields)));

        Assert.Equal("U1", got.MemberId);
        Assert.Equal("C1", got.ChannelId);
        Assert.Equal("1.5", got.MessageId);
        Assert.Equal("ticket", got.Name);
    }

    [Fact]
    public async Task TheAppsOwnReaction_IsDropped()
    {
        var fields = "\"user\":\"UBOT\",\"reaction\":\"ticket\",\"item\":{\"type\":\"message\",\"channel\":\"C1\",\"ts\":\"1.5\"}";

        Assert.Empty(await Reactions(Reaction(fields)));
    }

    [Fact]
    public async Task AReactionOnTheAppsOwnMessage_IsDropped()
    {
        var fields = "\"user\":\"U1\",\"item_user\":\"UBOT\",\"reaction\":\"ticket\",\"item\":{\"type\":\"message\",\"channel\":\"C1\",\"ts\":\"1.5\"}";

        Assert.Empty(await Reactions(Reaction(fields)));
    }

    [Fact]
    public async Task ASkinTone_IsCutFromTheName()
    {
        var fields = "\"user\":\"U1\",\"reaction\":\"+1::skin-tone-2\",\"item\":{\"type\":\"message\",\"channel\":\"C1\",\"ts\":\"1.5\"}";

        var got = Assert.Single(await Reactions(Reaction(fields)));

        Assert.Equal("+1", got.Name);
    }

    [Fact]
    public async Task AReactionOnAFileItem_IsDropped()
    {
        var fields = "\"user\":\"U1\",\"reaction\":\"ticket\",\"item\":{\"type\":\"file\",\"channel\":\"C1\",\"ts\":\"1.5\"}";

        Assert.Empty(await Reactions(Reaction(fields)));
    }

    [Fact]
    public void AReplyPrintsWithoutItsText()
    {
        var text = new ChatMessagePosted("U1", "C1", "1.9", "1.5", "a private thought", []).ToString();

        Assert.DoesNotContain("private", text);
        Assert.Contains("U1", text);
    }

    [Fact]
    public void AMentionPrintsWithoutItsText()
    {
        var text = new ChatMention("U1", "C1", "1.5", "1.5", "a private thought", []).ToString();

        Assert.DoesNotContain("private", text);
        Assert.Contains("U1", text);
    }

    [Theory]
    [InlineData("<@UBOT> hello", "UBOT", "hello")]
    [InlineData("<@UBOT> hello", null, "hello")]
    [InlineData("see <#C9|general> and <https://example.test/a|the doc>", "UBOT", "see #general and the doc (https://example.test/a)")]
    [InlineData("<https://example.test/a>", "UBOT", "https://example.test/a")]
    [InlineData("<!here> &lt;b&gt; 1 &amp; 2", "UBOT", "@here <b> 1 & 2")]
    public void SlackMarkup_IsPlainText(string text, string? self, string plain)
    {
        Assert.Equal(plain, SlackChatProvider.PlainText(text, self).Text);
    }

    // ---- helpers ----

    private static async Task<IReadOnlyList<ChatMention>> Mentions(params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var (provider, _, _, _) = Build(script.ToArray());
        var seen = new List<ChatMention>();

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, seen.Add, default);

        return seen;
    }

    private static async Task<IReadOnlyList<ChatMessagePosted>> Replies(params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var (provider, _, _, _) = Build(script.ToArray());
        var seen = new List<ChatMessagePosted>();

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, seen.Add, default);

        return seen;
    }

    private static async Task<IReadOnlyList<ChatPress>> Presses(params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var (provider, _, _, _) = Build(script.ToArray());
        var seen = new List<ChatPress>();

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, seen.Add, default);

        return seen;
    }

    private static async Task<IReadOnlyList<ChatReactionAdded>> Reactions(params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var (provider, _, _, _) = Build(script.ToArray());
        var seen = new List<ChatReactionAdded>();

        await provider.ListenAsync(AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, _ => { }, seen.Add, _ => { }, default);

        return seen;
    }

    // ---- a link to a ticket pasted into a message ----

    private const string Home = "https://hatch.example";

    private static string LinkShared(params string[] urls) => Event(
        "\"type\":\"link_shared\",\"user\":\"U1\",\"channel\":\"C1\",\"message_ts\":\"1700000000.000100\",\"links\":["
        + string.Join(",", urls.Select(u => $"{{\"domain\":\"hatch.example\",\"url\":\"{u}\"}}")) + "]");

    private static async Task<(IReadOnlyList<ChatLinkShared> Seen, FakeSocketConnector Sockets, CapturedLogs Logs)> Links(
        bool withLinks, Action<ChatLinkShared>? linked, params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var http = new StubHttpMessageHandler(StubHttpMessageHandler.Json(HttpStatusCode.OK, OpenReply));
        var sockets = new FakeSocketConnector(new FakeConnection(script.ToArray()));
        var logs = new CapturedLogs();
        var chatLinks = withLinks ? new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Home })) : null;
        var provider = new SlackChatProvider(
            new StubHttpClientFactory(http), new LoggerFactory([logs]).CreateLogger<SlackChatProvider>(), sockets, chatLinks);
        var seen = new List<ChatLinkShared>();

        await provider.ListenAsync(
            AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { },
            linked ?? seen.Add, default);

        return (seen, sockets, logs);
    }

    [Fact]
    public async Task APastedLink_IsReadInFull_AndAcknowledged_WithOnlyTheAddressesThatNameATicket()
    {
        var ticket = $"{Home}/issues/DEMO-12?tab=1";
        var (seen, sockets, _) = await Links(true, null, LinkShared(ticket, $"{Home}/board", "https://other.example/issues/DEMO-1", $"{Home}/issues/HA-3#c-4"));

        var shared = Assert.Single(seen);
        Assert.Equal(("C1", "1700000000.000100"), (shared.ChannelId, shared.MessageId));
        Assert.Equal([ticket, $"{Home}/issues/HA-3#c-4"], shared.Urls);
        Assert.Equal(["{\"envelope_id\":\"env-e\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task APastedLink_ToNoTicket_IsAcknowledgedAndHandsNothingOn()
    {
        var (seen, sockets, _) = await Links(true, null, LinkShared($"{Home}/board", $"{Home}/issues/DEMO-12/edit"));

        Assert.Empty(seen);
        Assert.Equal(["{\"envelope_id\":\"env-e\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task APastedLink_WithNoAddressForTheInstall_HandsNothingOn()
    {
        var (seen, sockets, _) = await Links(false, null, LinkShared($"{Home}/issues/DEMO-12"));

        Assert.Empty(seen);
        Assert.Equal(["{\"envelope_id\":\"env-e\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task APastedLink_WithAPartMissing_HandsNothingOn()
    {
        var noMessage = Event($"\"type\":\"link_shared\",\"channel\":\"C1\",\"links\":[{{\"url\":\"{Home}/issues/DEMO-12\"}}]");
        var noLinks = Event("\"type\":\"link_shared\",\"channel\":\"C1\",\"message_ts\":\"1.5\"");

        var (seen, _, _) = await Links(true, null, noMessage, noLinks);

        Assert.Empty(seen);
    }

    [Fact]
    public async Task ALinkedCallbackThatThrows_IsLoggedByItsTypeAlone_AndTheListenGoesOn()
    {
        var calls = 0;
        var (_, sockets, logs) = await Links(
            true, _ => { calls++; throw new InvalidOperationException("secret-words-in-here"); },
            LinkShared($"{Home}/issues/DEMO-12"), LinkShared($"{Home}/issues/DEMO-13"));

        Assert.Equal(2, calls);
        Assert.Equal(2, sockets.Connection.Sent.Count);
        var logged = string.Join("\n", logs.Messages);
        Assert.Contains("linked callback failed: InvalidOperationException", logged);
        Assert.DoesNotContain("secret-words-in-here", logged);
    }

    // ---- a link to a ticket in another app's message ----

    private static string AppMessage(string fields) => Event(
        "\"type\":\"message\",\"channel\":\"C1\",\"ts\":\"1700000000.000200\"," + fields);

    /// <summary>An envelope that names the app's own id and member id, for the cases that must tell it apart.</summary>
    private static string AppMessageOfApp(string fields) =>
        "{\"envelope_id\":\"env-e\",\"type\":\"events_api\",\"payload\":{\"type\":\"event_callback\",\"api_app_id\":\"A1\","
        + "\"authorizations\":[{\"is_bot\":true,\"user_id\":\"UAPP\"}],"
        + "\"event\":{\"type\":\"message\",\"channel\":\"C1\",\"ts\":\"1700000000.000200\"," + fields + "}}}";

    private static string Ticket(int n = 12) => $"{Home}/issues/DEMO-{n}";

    private static async Task<(IReadOnlyList<ChatLinkShared> Seen, IReadOnlyList<ChatMessagePosted> Messaged, FakeSocketConnector Sockets, CapturedLogs Logs)> AppLinks(
        bool withLinks, Action<ChatLinkShared>? linked, params string[] frames)
    {
        var script = new List<Frame> { Frame.Text(Hello) };
        script.AddRange(frames.Select(Frame.Text));
        script.Add(Frame.Close());
        var http = new StubHttpMessageHandler(StubHttpMessageHandler.Json(HttpStatusCode.OK, OpenReply));
        var sockets = new FakeSocketConnector(new FakeConnection(script.ToArray()));
        var logs = new CapturedLogs();
        var chatLinks = withLinks ? new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Home })) : null;
        var provider = new SlackChatProvider(
            new StubHttpClientFactory(http), new LoggerFactory([logs]).CreateLogger<SlackChatProvider>(), sockets, chatLinks);
        var seen = new List<ChatLinkShared>();
        var messaged = new List<ChatMessagePosted>();

        await provider.ListenAsync(
            AppToken, _ => Task.CompletedTask, _ => { }, _ => { }, messaged.Add, _ => { }, _ => { }, _ => { },
            linked ?? seen.Add, default);

        return (seen, messaged, sockets, logs);
    }

    public static TheoryData<string> AnotherAppsMessages() => new()
    {
        AppMessage($"\"bot_id\":\"B9\",\"text\":\"see {Ticket()}\""),
        AppMessage($"\"app_id\":\"A9\",\"text\":\"see {Ticket()}\""),
        AppMessage($"\"subtype\":\"bot_message\",\"text\":\"see {Ticket()}\""),
        AppMessage($"\"app_id\":\"A9\",\"subtype\":\"file_share\",\"text\":\"see {Ticket()}\""),
        AppMessage($"\"app_id\":\"A9\",\"subtype\":\"thread_broadcast\",\"text\":\"see {Ticket()}\""),
        AppMessage($"\"app_id\":\"A9\",\"subtype\":\"me_message\",\"text\":\"see {Ticket()}\""),
        AppMessage($"\"bot_id\":\"B9\",\"subtype\":\"bot_message\",\"text\":\"see <{Ticket()}|DEMO-12>\""),
    };

    [Theory]
    [MemberData(nameof(AnotherAppsMessages))]
    public async Task ALinkInAnotherAppsMessage_IsRead_AndAcknowledged(string frame)
    {
        var (seen, _, sockets, _) = await AppLinks(true, null, frame);

        var shared = Assert.Single(seen);
        Assert.Equal(("C1", "1700000000.000200"), (shared.ChannelId, shared.MessageId));
        Assert.Equal([Ticket()], shared.Urls);
        Assert.Equal("1700000000.000200", shared.ThreadId);
        Assert.True(shared.ByApp);
        Assert.Equal(["{\"envelope_id\":\"env-e\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task ALinkInAnotherAppsMessage_InAThread_NamesTheThread()
    {
        var (seen, _, _, _) = await AppLinks(true, null, AppMessage($"\"bot_id\":\"B9\",\"thread_ts\":\"1700000000.000100\",\"text\":\"{Ticket()}\""));

        Assert.Equal("1700000000.000100", Assert.Single(seen).ThreadId);
    }

    [Fact]
    public async Task ALinkInAnotherAppsThreadBroadcast_NamesTheThreadItBelongsTo()
    {
        var (seen, _, _, _) = await AppLinks(true, null, AppMessage($"\"bot_id\":\"B9\",\"subtype\":\"thread_broadcast\",\"thread_ts\":\"1700000000.000100\",\"text\":\"{Ticket()}\""));

        Assert.Equal("1700000000.000100", Assert.Single(seen).ThreadId);
    }

    [Fact]
    public async Task Links_InTheTextBlocksAndAttachments_AreEachRead_OnceAndInOrder_WithAmpersandsRestored()
    {
        var inText = $"{Ticket(1)}?a=1&amp;b=2";
        var frame = AppMessage(
            $"\"bot_id\":\"B9\",\"text\":\"<{inText}|one> and {Ticket(2)}) not {Home}/board\","
            + $"\"blocks\":[{{\"type\":\"section\",\"text\":{{\"type\":\"mrkdwn\",\"text\":\"<{Ticket(3)}>\"}}}},"
            + $"{{\"type\":\"actions\",\"elements\":[{{\"type\":\"button\",\"url\":\"{Ticket(2)}\"}}]}}],"
            + $"\"attachments\":[{{\"title_link\":\"{Ticket(4)}\",\"fields\":[{{\"value\":\"[{Ticket(5)}]\"}}]}}]");

        var (seen, _, _, _) = await AppLinks(true, null, frame);

        Assert.Equal([$"{Ticket(1)}?a=1&b=2", Ticket(2), Ticket(3), Ticket(4), Ticket(5)], Assert.Single(seen).Urls);
    }

    [Fact]
    public async Task AMessageAnAppPostsWithAPersonsToken_IsHandedToBoth_EachOnce()
    {
        var frame = AppMessage($"\"channel_type\":\"channel\",\"user\":\"U1\",\"app_id\":\"A9\",\"text\":\"look {Ticket()}\"");

        var (seen, messaged, _, _) = await AppLinks(true, null, frame);

        Assert.Single(seen);
        Assert.Single(messaged);
    }

    public static TheoryData<string> MessagesThatGiveNoCard() => new()
    {
        AppMessageOfApp($"\"user\":\"UAPP\",\"bot_id\":\"B1\",\"text\":\"{Ticket()}\""),
        AppMessageOfApp($"\"app_id\":\"A1\",\"bot_id\":\"B1\",\"text\":\"{Ticket()}\""),
        AppMessage($"\"bot_id\":\"B9\",\"subtype\":\"message_changed\",\"message\":{{\"text\":\"{Ticket()}\"}}"),
        AppMessage($"\"bot_id\":\"B9\",\"subtype\":\"message_deleted\",\"text\":\"{Ticket()}\""),
        AppMessage($"\"channel_type\":\"channel\",\"user\":\"U1\",\"text\":\"{Ticket()}\""),
        AppMessage($"\"channel_type\":\"channel\",\"user\":\"U1\",\"subtype\":\"file_share\",\"text\":\"{Ticket()}\""),
        AppMessage($"\"bot_id\":\"B9\",\"text\":\"{Home}/board and {Home}/issues/DEMO-1/edit\""),
    };

    [Theory]
    [MemberData(nameof(MessagesThatGiveNoCard))]
    public async Task AMessageThatIsNotAnotherAppsWithATicketLink_GivesNothing(string frame)
    {
        var (seen, _, sockets, _) = await AppLinks(true, null, frame);

        Assert.Empty(seen);
        Assert.Equal(["{\"envelope_id\":\"env-e\"}"], sockets.Connection.Sent);
    }

    [Fact]
    public async Task AnAppsMessage_WithNoAddressForTheInstall_GivesNothing()
    {
        var (seen, _, _, _) = await AppLinks(false, null, AppMessage($"\"bot_id\":\"B9\",\"text\":\"{Ticket()}\""));

        Assert.Empty(seen);
    }

    [Fact]
    public async Task AnAppsLinkedCallbackThatThrows_IsLoggedByItsTypeAlone_AndNoAddress()
    {
        var calls = 0;
        var (_, _, sockets, logs) = await AppLinks(
            true, _ => { calls++; throw new InvalidOperationException("secret-words-in-here"); },
            AppMessage($"\"bot_id\":\"B9\",\"text\":\"{Ticket()}\""), AppMessage($"\"bot_id\":\"B9\",\"text\":\"{Ticket(13)}\""));

        Assert.Equal(2, calls);
        Assert.Equal(2, sockets.Connection.Sent.Count);
        var logged = string.Join("\n", logs.Messages);
        Assert.Contains("linked callback failed: InvalidOperationException", logged);
        Assert.DoesNotContain("secret-words-in-here", logged);
        Assert.DoesNotContain("hatch.example", logged);
    }

    private static (SlackChatProvider Provider, StubHttpMessageHandler Http, FakeSocketConnector Sockets, CapturedLogs Logs) Build(
        params Frame[] frames) => Build(frames, null);

    private static (SlackChatProvider Provider, StubHttpMessageHandler Http, FakeSocketConnector Sockets, CapturedLogs Logs) Build(
        HttpResponseMessage openReply) => Build([], openReply);

    private static (SlackChatProvider Provider, StubHttpMessageHandler Http, FakeSocketConnector Sockets, CapturedLogs Logs) Build(
        Frame[] frames, HttpResponseMessage? openReply)
    {
        var http = new StubHttpMessageHandler(openReply ?? StubHttpMessageHandler.Json(HttpStatusCode.OK, OpenReply));
        var sockets = new FakeSocketConnector(new FakeConnection(frames));
        var logs = new CapturedLogs();
        var provider = new SlackChatProvider(
            new StubHttpClientFactory(http), new LoggerFactory([logs]).CreateLogger<SlackChatProvider>(), sockets);

        return (provider, http, sockets, logs);
    }

    private static void AssertNothingLeaked(CapturedLogs logs, ChatListenEnd end)
    {
        var everything = string.Join("\n", logs.Messages) + "\n" + end.Sentence + "\n" + JsonSerializer.Serialize(end);

        Assert.DoesNotContain("secret-app-token", everything);
        Assert.DoesNotContain("secret-ticket", everything);
        Assert.DoesNotContain("wss-primary", everything);
        Assert.DoesNotContain("secret-reply", everything);
        Assert.DoesNotContain("hooks.example.test", everything);
    }

    /// <summary>One thing the fake socket does when read: say a text, close, or throw.</summary>
    private sealed record Frame(string? Message, Exception? Error, bool Closes)
    {
        public static Frame Text(string text) => new(text, null, false);

        public static Frame Close() => new(null, null, true);

        public static Frame Throw(Exception error) => new(null, error, false);
    }

    private sealed class FakeSocketConnector(FakeConnection connection) : ISocketConnector
    {
        public FakeConnection Connection { get; } = connection;

        public List<Uri> Addresses { get; } = [];

        public Exception? ConnectError { get; set; }

        public Task<ISocketConnection> ConnectAsync(Uri address, CancellationToken ct)
        {
            Addresses.Add(address);
            if (ConnectError is not null) return Task.FromException<ISocketConnection>(ConnectError);

            return Task.FromResult<ISocketConnection>(Connection);
        }
    }

    /// <summary>Plays its frames in order, then waits to be cancelled, as a quiet socket does.</summary>
    private sealed class FakeConnection(Frame[] frames) : ISocketConnection
    {
        private readonly Queue<Frame> queue = new(frames);

        public List<string> Sent { get; } = [];

        /// <summary>When set, each send is also written here as <c>sent:</c> and its text, so a test can read the order against another event.</summary>
        public List<string>? Order { get; set; }

        public Exception? SendError { get; set; }

        public int Closes { get; private set; }

        public bool Disposed { get; private set; }

        public async Task<string?> ReceiveTextAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            if (!queue.TryDequeue(out var frame))
            {
                await Task.Delay(Timeout.Infinite, ct);
                return null;
            }

            if (frame.Error is not null) throw frame.Error;

            return frame.Closes ? null : frame.Message;
        }

        public Task SendTextAsync(string text, CancellationToken ct)
        {
            if (SendError is not null) return Task.FromException(SendError);

            Sent.Add(text);
            Order?.Add("sent:" + text);

            return Task.CompletedTask;
        }

        public Task CloseAsync()
        {
            Closes++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
