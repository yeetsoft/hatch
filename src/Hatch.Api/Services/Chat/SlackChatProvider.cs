using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// Slack, as a chat provider. The only class that names Slack: the controller
/// asks <see cref="IChatProvider"/> and gets a workspace or a sentence back.
///
/// Fail-soft, like <c>GoogleOAuthService</c>: a refusal, a throttle or a dead
/// network is a sentence, never an exception. The token travels in one header
/// and is never in a URL, a body, a log line or a sentence returned from here.
/// </summary>
public class SlackChatProvider(
    IHttpClientFactory httpClientFactory, ILogger<SlackChatProvider> logger, ISocketConnector? sockets = null,
    ChatLinks? links = null) : IChatProvider
{
    private readonly ISocketConnector connector = sockets ?? new ClientWebSocketConnector();

    /// <summary>The named HttpClient registered in Program.cs. No BaseAddress - the call is absolute.</summary>
    public const string HttpClientName = "Slack";

    public const string ProviderName = "slack";

    public const string AuthTestEndpoint = "https://slack.com/api/auth.test";

    public const string ConversationsListEndpoint = "https://slack.com/api/conversations.list";

    public const string UsersLookupByEmailEndpoint = "https://slack.com/api/users.lookupByEmail";

    public const string UsersListEndpoint = "https://slack.com/api/users.list";

    /// <summary>One member, by id: the name of somebody who mentioned the app.</summary>
    public const string UsersInfoEndpoint = "https://slack.com/api/users.info";

    /// <summary>One channel, by id: the name a mention's project can be read from.</summary>
    public const string ConversationsInfoEndpoint = "https://slack.com/api/conversations.info";

    /// <summary>A thread's messages, oldest first: what a mention inside one is about.</summary>
    public const string ConversationsRepliesEndpoint = "https://slack.com/api/conversations.replies";

    /// <summary>The address of one message, for a link back to it.</summary>
    public const string GetPermalinkEndpoint = "https://slack.com/api/chat.getPermalink";

    /// <summary>How many pages of a thread are read before the rest is left.</summary>
    private const int MaxThreadPages = 5;

    /// <summary>The kinds of reply a person writes. Every other subtype is the service's own notice or a program's.</summary>
    private static readonly string[] PeopleSubtypes = ["file_share", "thread_broadcast", "me_message"];

    /// <summary>A message that mentions the app.</summary>
    public const string MentionEvent = "app_mention";

    /// <summary>A link to this install pasted into a message. Subscribed only where there is a domain to match.</summary>
    public const string LinkSharedEvent = "link_shared";

    /// <summary>Any message, however it was subscribed to. The listener reads only the replies in threads.</summary>
    public const string MessageEvent = "message";

    /// <summary>A public channel was created. Its event carries the channel as an object.</summary>
    public const string ChannelCreatedEvent = "channel_created";

    /// <summary>A public channel came back from the archive.</summary>
    public const string ChannelUnarchiveEvent = "channel_unarchive";

    /// <summary>The app left a channel. Slack says it is sometimes withheld, so <see cref="MemberLeftEvent"/> is read too.</summary>
    public const string ChannelLeftEvent = "channel_left";

    /// <summary>Somebody left a channel. Read only where that is the app.</summary>
    public const string MemberLeftEvent = "member_left_channel";

    /// <summary>Somebody joined a channel. Read only where that is the app.</summary>
    public const string MemberJoinedEvent = "member_joined_channel";

    /// <summary>
    /// The events the manifest always subscribes to. The listener reads <see cref="MentionEvent"/>,
    /// the <c>message.*</c> events and the ones about channels, and drops the rest.
    /// </summary>
    private static readonly string[] BotEvents =
    [
        MentionEvent, "message.channels", "message.groups", "message.im", "message.mpim",
        "reaction_added", MemberJoinedEvent, ChannelCreatedEvent, ChannelUnarchiveEvent, ChannelLeftEvent, MemberLeftEvent,
    ];

    public const string ConversationsOpenEndpoint = "https://slack.com/api/conversations.open";

    public const string ConversationsJoinEndpoint = "https://slack.com/api/conversations.join";

    /// <summary>Asks Slack for a socket address. Used only to learn whether an app-level token is good; the address is never read.</summary>
    public const string AppsConnectionsOpenEndpoint = "https://slack.com/api/apps.connections.open";

    /// <summary>Slackbot reports <c>is_bot: false</c>, so it is named.</summary>
    public const string SlackbotId = "USLACKBOT";

    public const string PostMessageEndpoint = "https://slack.com/api/chat.postMessage";

    public const string UpdateMessageEndpoint = "https://slack.com/api/chat.update";

    /// <summary>Draws cards under the links in a message.</summary>
    public const string UnfurlEndpoint = "https://slack.com/api/chat.unfurl";

    /// <summary>Puts a reaction on a message.</summary>
    public const string ReactionsAddEndpoint = "https://slack.com/api/reactions.add";

    /// <summary>Takes a reaction off a message.</summary>
    public const string ReactionsRemoveEndpoint = "https://slack.com/api/reactions.remove";

    /// <summary>Asks Slack where a file's bytes are to be sent.</summary>
    public const string GetUploadUrlEndpoint = "https://slack.com/api/files.getUploadURLExternal";

    /// <summary>Puts a file whose bytes were sent into a channel.</summary>
    public const string CompleteUploadEndpoint = "https://slack.com/api/files.completeUploadExternal";

    /// <summary>
    /// The longest text Hatch sends, in characters after escaping. Slack accepts
    /// 4,000 and truncates past that; this leaves room.
    /// </summary>
    public const int MaxTextLength = 3500;

    /// <summary>Slack allows 3,000 characters in a block's text, which is less than a message's own text.</summary>
    public const int MaxBlockTextLength = 3000;

    /// <summary>Slack allows 75 characters on a button.</summary>
    public const int MaxButtonLabelLength = 75;

    /// <summary>The longest a title is allowed to run, after escaping.</summary>
    public const int MaxTitleLength = 300;

    private const string Ellipsis = "…";

    /// <summary>A bot token's prefix. A user token (<c>xoxp-</c>) would act as a person, which is not what is wanted.</summary>
    public const string BotTokenPrefix = "xoxb-";

    /// <summary>An app-level token's prefix, the kind that opens a socket connection.</summary>
    public const string AppTokenPrefix = "xapp-";

    /// <summary>
    /// What the app and its bot are called in Slack, in every install: Hatch's own name for its chat
    /// bot. The slash command keeps the product's name, <c>/hatch</c>.
    /// </summary>
    public const string AppName = "Quacker";

    /// <summary>
    /// The bot scopes the app asks for, each with the Slack method or event that needs it. Some are
    /// for what Hatch does not do yet, so that an admin grants them all at once.
    /// <c>chat:write</c> posts to channels the bot has been added to; <c>chat:write.public</c> adds
    /// the public channels it has not.
    /// </summary>
    public static readonly IReadOnlyList<(string Scope, string Method)> BotScopes =
    [
        ("chat:write", "chat.postMessage, chat.update"),
        ("channels:read", "conversations.list (public channels)"),
        ("groups:read", "conversations.list (private channels the bot is in)"),
        ("users:read", "users.list, users.info"),
        ("users:read.email", "users.lookupByEmail"),
        ("im:write", "conversations.open (a direct message)"),
        ("files:write", "files.getUploadURLExternal, files.completeUploadExternal"),
        ("reactions:write", "reactions.add, reactions.remove (the mark on an answered question, or a filed ticket)"),
        ("app_mentions:read", "the app_mention event (a message that mentions the app files a ticket)"),
        ("channels:history", "the message.channels event, conversations.replies"),
        ("groups:history", "the message.groups event, conversations.replies"),
        ("channels:join", "conversations.join"),
        ("chat:write.public", "chat.postMessage (a public channel the app is not in)"),
        ("im:history", "the message.im event"),
        ("im:read", "conversations.info (a direct message)"),
        ("mpim:history", "the message.mpim event"),
        ("mpim:read", "conversations.info (a group direct message)"),
        ("mpim:write", "conversations.open (a group direct message)"),
        ("files:read", "files.info and a file's download"),
        ("reactions:read", "the reaction_added event"),
        ("emoji:read", "emoji.list"),
        ("chat:write.customize", "chat.postMessage under another name and icon"),
        ("links:read", "the link_shared event"),
        ("links:write", "chat.unfurl"),
        ("commands", "the /hatch slash command"),
        ("usergroups:read", "usergroups.list"),
    ];

    /// <summary>
    /// Said of a refused file where the app was made from a manifest without <c>files:write</c>. Not the
    /// sentence in <see cref="Refusals"/>: installing again gains nothing until the scope is in the app's manifest.
    /// </summary>
    private const string MissingFileScopeSentence =
        "the app lacks the files:write permission; add it to the app's manifest in Slack and install the app again";

    private const string TransportSentence = "Slack could not be reached; try again";

    private static readonly IReadOnlyDictionary<string, string> Refusals = new Dictionary<string, string>
    {
        ["invalid_auth"] = "Slack did not accept that token; check it was copied whole",
        ["not_authed"] = "Slack did not receive a token",
        ["token_revoked"] = "That token has been revoked in Slack; install the app again for a new one",
        ["token_expired"] = "That token has expired; install the app again for a new one",
        ["account_inactive"] = "The Slack account that token belongs to is no longer active",
        ["not_in_channel"] = "the app has not been invited to that channel; in Slack, add Hatch to it",
        ["channel_not_found"] = "that channel could not be found",
        ["is_archived"] = "that channel is archived",
        ["missing_scope"] = "the app is missing a permission it needs; install it again",
        ["ratelimited"] = TransportSentence,
        ["message_not_found"] = "the message is gone from Slack, so it cannot be edited",
        ["cant_update_message"] = "Slack does not allow that message to be edited",
        ["edit_window_closed"] = "the time Slack allows for editing that message has passed",
        ["users_not_found"] = "Slack could not find that member",
        ["user_disabled"] = "that Slack member has been deactivated",
        ["cannot_dm_bot"] = "Slack does not allow a direct message to a bot",
    };

    /// <summary>
    /// What <c>apps.connections.open</c> refusals mean for an app-level token.
    /// The bot token sentences in <see cref="Refusals"/> say to install the app
    /// again, which would not help here.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> AppTokenRefusals = new Dictionary<string, string>
    {
        ["invalid_auth"] = "Slack did not accept that app-level token; check it was copied whole, or make a new one",
        ["not_authed"] = "Slack did not receive an app-level token; make a new one",
        ["token_revoked"] = "That app-level token has been revoked in Slack; make a new one",
        ["token_expired"] = "That app-level token has expired; make a new one",
        ["missing_scope"] = "That app-level token lacks the connections:write scope; make a new one with it",
    };

    private const string ThrottledSentence = "Slack asked Hatch to slow down; it will try again";

    private static readonly HashSet<string> ThrottleCodes = ["ratelimited", "rate_limited"];

    private static readonly HashSet<string> UnreachableCodes =
        ["service_unavailable", "internal_error", "fatal_error", "request_timeout"];

    private static readonly HashSet<string> WorkspaceCodes =
    [
        "invalid_auth", "not_authed", "token_revoked", "token_expired", "account_inactive", "missing_scope",
        "org_login_required", "team_access_not_granted", "ekm_access_denied",
    ];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The header Slack answers a call with, naming the scopes the token holds.</summary>
    private const string ScopesHeader = "x-oauth-scopes";

    private const string NoScopesSentence = "Slack did not say which permissions the app has";

    private const string UnfurlDomains = "unfurl_domains";

    /// <summary>
    /// The scope each event arrived in the manifest with. Slack reports an app's scopes and nothing
    /// else of its manifest, so an event counts as missing when this scope is.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> EventScopes = new Dictionary<string, string>
    {
        [MentionEvent] = "app_mentions:read",
        ["message.channels"] = "channels:history",
        ["message.groups"] = "groups:history",
        ["message.im"] = "im:history",
        ["message.mpim"] = "mpim:history",
        ["reaction_added"] = "reactions:read",
        // channels:read is older than this event; channels:join came in the same release.
        [MemberJoinedEvent] = "channels:join",
        // These came with no new scope, so an app is told of one only where it lacks the scope the event
        // needs. The help page names them for an app made earlier.
        [ChannelCreatedEvent] = "channels:read",
        [ChannelUnarchiveEvent] = "channels:read",
        [ChannelLeftEvent] = "channels:read",
        [MemberLeftEvent] = "channels:read",
        [LinkSharedEvent] = "links:read",
    };

    /// <summary>The same for each of <c>features</c>; <c>bot_user</c> came with the app and is never listed.</summary>
    private static readonly (string Key, string Scope)[] FeatureScopes =
    [
        ("app_home", "im:history"),
        ("slash_commands", "commands"),
        (UnfurlDomains, "links:read"),
    ];

    /// <summary>The same for each of <c>settings</c>; the two switched off are never listed.</summary>
    private static readonly (string Key, string Scope)[] SettingScopes =
    [
        ("socket_mode_enabled", "files:write"),
        ("interactivity", "files:write"),
    ];

    public string Name => ProviderName;

    public string Manifest() => JsonSerializer.Serialize(BuildManifest(), Indented);

    /// <summary>What <see cref="Manifest"/> says, for it and for <see cref="ReadManifestChangesAsync"/>.</summary>
    private Dictionary<string, object?> BuildManifest()
    {
        var features = new Dictionary<string, object?>
        {
            ["bot_user"] = new Dictionary<string, object?> { ["display_name"] = AppName },
            ["app_home"] = new Dictionary<string, object?>
            {
                ["messages_tab_enabled"] = true,
                ["messages_tab_read_only_enabled"] = false,
            },
            // No url: in Socket Mode the command arrives over the socket.
            ["slash_commands"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["command"] = "/hatch",
                    ["description"] = "File a ticket, or show one",
                    ["usage_hint"] = "a request, a ticket key, mine, or search <words>",
                    ["should_escape"] = false,
                },
            },
        };

        // Both or neither: without a domain to match, Slack never sends link_shared.
        var events = BotEvents.ToList();
        if (links?.Domain() is { } domain)
        {
            features[UnfurlDomains] = new[] { domain };
            events.Add(LinkSharedEvent);
        }

        return new Dictionary<string, object?>
        {
            ["display_information"] = new Dictionary<string, object?> { ["name"] = AppName },
            ["features"] = features,
            ["oauth_config"] = new Dictionary<string, object?>
            {
                ["scopes"] = new Dictionary<string, object?> { ["bot"] = BotScopes.Select(s => s.Scope).ToList() },
            },
            ["settings"] = new Dictionary<string, object?>
            {
                ["socket_mode_enabled"] = true,
                ["interactivity"] = new Dictionary<string, object?> { ["is_enabled"] = true },
                ["event_subscriptions"] = new Dictionary<string, object?> { ["bot_events"] = events },
                ["org_deploy_enabled"] = false,
                ["token_rotation_enabled"] = false,
            },
        };
    }

    public async Task<ChatManifestChanges> ReadManifestChangesAsync(string token, CancellationToken ct)
    {
        var reply = await CallAsync("auth.test", token,
            () => new HttpRequestMessage(HttpMethod.Post, AuthTestEndpoint), ct);

        if (reply.Refusal is not null) return ChatManifestChanges.Refused(reply.Refusal);
        // No header is not an app with no permissions: listing everything would be a guess.
        if (reply.Scopes is not { } granted) return ChatManifestChanges.Refused(NoScopesSentence);

        return ChatManifestChanges.Of(Lacking(BuildManifest(), granted));
    }

    /// <summary>The parts of the manifest that an app holding <paramref name="granted"/> does not have.</summary>
    private static List<ChatManifestAddition> Lacking(Dictionary<string, object?> manifest, IReadOnlySet<string> granted)
    {
        static Dictionary<string, object?> Part(Dictionary<string, object?> of, string key) =>
            (Dictionary<string, object?>)of[key]!;

        var features = Part(manifest, "features");
        var settings = Part(manifest, "settings");

        var scopes = BotScopes.Select(s => s.Scope).Where(s => !granted.Contains(s));
        var events = ((List<string>)Part(settings, "event_subscriptions")["bot_events"]!)
            .Where(e => !granted.Contains(EventScopes[e]));

        var additions = new List<ChatManifestAddition>();
        void Add(string path, IEnumerable<string> lines)
        {
            var joined = string.Join(",\n", lines);
            if (joined.Length > 0) additions.Add(new ChatManifestAddition(path, joined));
        }

        IEnumerable<string> Members(Dictionary<string, object?> of, (string Key, string Scope)[] needs) =>
            needs.Where(n => !granted.Contains(n.Scope) && of.ContainsKey(n.Key))
                .Select(n => $"{JsonSerializer.Serialize(n.Key)}: {JsonSerializer.Serialize(of[n.Key], Indented)}");

        Add("oauth_config.scopes.bot", scopes.Select(s => JsonSerializer.Serialize(s)));
        Add("settings.event_subscriptions.bot_events", events.Select(e => JsonSerializer.Serialize(e)));
        Add("features", Members(features, FeatureScopes));
        Add("settings", Members(settings, SettingScopes));

        return additions;
    }

    public async Task<ChatAppTokenCheck> CheckAppTokenAsync(string appToken, CancellationToken ct)
    {
        // Before any request: a token of the wrong kind is not sent to Slack.
        if (!appToken.StartsWith(AppTokenPrefix, StringComparison.Ordinal))
            return ChatAppTokenCheck.Refused($"That is not an app-level token; a Slack app-level token starts with {AppTokenPrefix}");

        // No body. Only whether Slack said ok is read: the reply carries a
        // one-use socket address, which is never read, kept or logged.
        var reply = await CallAsync("apps.connections.open", appToken,
            () => new HttpRequestMessage(HttpMethod.Post, AppsConnectionsOpenEndpoint), ct);

        if (reply.Refusal is null) return ChatAppTokenCheck.Accepted();

        return ChatAppTokenCheck.Refused(AppTokenRefusalSentence(reply));
    }

    /// <summary>A refused <c>apps.connections.open</c>, in the words an app-level token needs.</summary>
    private static string AppTokenRefusalSentence(SlackReply reply) =>
        reply.Code is not null && AppTokenRefusals.TryGetValue(reply.Code, out var sentence) ? sentence : reply.Refusal!;

    private const string ClosedBeforeReadySentence = "Slack closed the connection before it was ready; try again";

    private const string ClosedSentence = "Slack closed the connection";

    private const string DroppedSentence = "The connection to Slack failed";

    public Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, _ => { }, ct);

    public Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, _ => { }, ct);

    public Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, _ => { }, _ => { }, ct);

    public Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatChannelEvent> channelChanged, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, _ => { }, channelChanged, ct);

    public Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatReactionAdded> reacted, Action<ChatChannelEvent> channelChanged,
        CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, reacted, channelChanged, _ => { }, ct);

    public Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatReactionAdded> reacted, Action<ChatChannelEvent> channelChanged,
        Action<ChatCommand> commanded, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, reacted, channelChanged, commanded, _ => { }, ct);

    public async Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatReactionAdded> reacted, Action<ChatChannelEvent> channelChanged,
        Action<ChatCommand> commanded, Action<ChatLinkShared> linked, CancellationToken ct)
    {
        // Before any request, as CheckAppTokenAsync does: a token of the wrong kind is not sent.
        if (!appToken.StartsWith(AppTokenPrefix, StringComparison.Ordinal))
            return ChatListenEnd.Refused($"That is not an app-level token; a Slack app-level token starts with {AppTokenPrefix}");

        SlackReply reply;
        try
        {
            reply = await CallAsync("apps.connections.open", appToken,
                () => new HttpRequestMessage(HttpMethod.Post, AppsConnectionsOpenEndpoint), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ChatListenEnd.Stopped();
        }

        if (reply.Refusal is not null) return ChatListenEnd.Refused(AppTokenRefusalSentence(reply), reply.RetryAfter);

        // The address is one-use and secret: it is read here and goes nowhere but the connector.
        if (Str(reply.Root!.Value, "url") is not { } url
            || !Uri.TryCreate(url, UriKind.Absolute, out var address)
            || address.Scheme != Uri.UriSchemeWss)
            return ChatListenEnd.Refused(Unreachable("Slack apps.connections.open named no usable address"));

        // A stop that lands while the open call is in flight must not go on to connect.
        if (ct.IsCancellationRequested) return ChatListenEnd.Stopped();

        ISocketConnection connection;
        try
        {
            connection = await connector.ConnectAsync(address, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ChatListenEnd.Stopped();
        }
        catch (Exception ex)
        {
            // The exception's type alone: a WebSocketException's message can carry the address.
            logger.LogWarning("Slack socket could not be opened: {Kind}", ex.GetType().Name);
            return ChatListenEnd.Refused(TransportSentence);
        }

        await using (connection)
        {
            var ready = false;

            try
            {
                while (true)
                {
                    var text = await connection.ReceiveTextAsync(ct);
                    if (text is null)
                        return ready ? ChatListenEnd.Reopen(ClosedSentence) : ChatListenEnd.Refused(ClosedBeforeReadySentence);

                    JsonDocument document;
                    try
                    {
                        document = JsonDocument.Parse(text);
                    }
                    catch (JsonException)
                    {
                        // Not ours to read, and nothing from it is kept.
                        continue;
                    }

                    using (document)
                    {
                        var root = document.RootElement;
                        if (root.ValueKind != JsonValueKind.Object) continue;

                        // Slack waits three seconds for this, so it comes before anything else.
                        if (Str(root, "envelope_id") is { } envelope)
                            await connection.SendTextAsync(JsonSerializer.Serialize(new Dictionary<string, string> { ["envelope_id"] = envelope }), ct);

                        switch (Str(root, "type"))
                        {
                            case "hello":
                                ready = true;
                                try
                                {
                                    await opened(ct);
                                }
                                catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
                                {
                                    logger.LogWarning("The Slack listener's opened callback failed: {Kind}", ex.GetType().Name);
                                }

                                break;

                            case "disconnect":
                                var linkDisabled = Str(root, "reason") == "link_disabled";
                                await connection.CloseAsync();

                                return linkDisabled
                                    ? ChatListenEnd.LinkDisabled("Socket Mode is turned off in the Slack app; turn it on to hear button presses")
                                    : ChatListenEnd.Reopen("Slack asked Hatch to reconnect");

                            case "interactive":
                                if (PressOf(root) is { } press)
                                {
                                    try
                                    {
                                        pressed(press);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's pressed callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }

                                break;

                            case "slash_commands":
                                if (CommandOf(root) is { } command)
                                {
                                    try
                                    {
                                        commanded(command);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's commanded callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }

                                break;

                            case "events_api":
                                if (MentionOf(root) is { } mention)
                                {
                                    try
                                    {
                                        mentioned(mention);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's mentioned callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }
                                else if (MessageOf(root) is { } message)
                                {
                                    try
                                    {
                                        messaged(message);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's messaged callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }
                                else if (ReactionOf(root) is { } r)
                                {
                                    try
                                    {
                                        reacted(r);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's reacted callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }
                                else if (ChannelEventOf(root) is { } changed)
                                {
                                    try
                                    {
                                        channelChanged(changed);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's channel callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }
                                else if (LinkSharedOf(root) is { } shared)
                                {
                                    try
                                    {
                                        linked(shared);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's linked callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }

                                // Not another branch of the chain: a message an app posts with a person's
                                // token is also a person's message to MessageOf, and reads here as well.
                                if (AppLinksOf(root) is { } posted)
                                {
                                    try
                                    {
                                        linked(posted);
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.LogWarning("The Slack listener's linked callback failed: {Kind}", ex.GetType().Name);
                                    }
                                }

                                break;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await connection.CloseAsync();
                return ChatListenEnd.Stopped();
            }
            catch (SocketMessageTooLargeException)
            {
                logger.LogWarning("Slack sent a message over the size allowed");
                return ready ? ChatListenEnd.Reopen(DroppedSentence) : ChatListenEnd.Refused(DroppedSentence);
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException)
            {
                // The type alone, never the message.
                logger.LogWarning("The Slack socket failed: {Kind}", ex.GetType().Name);
                return ready ? ChatListenEnd.Reopen(DroppedSentence) : ChatListenEnd.Refused(DroppedSentence);
            }
        }
    }

    /// <summary>
    /// The first action of a <c>block_actions</c> payload, or null for any other
    /// payload and for a press missing a part. Only <c>value</c> may be missing.
    /// </summary>
    private static ChatPress? PressOf(JsonElement envelope)
    {
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (Str(payload, "type") != "block_actions") return null;

        var member = payload.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object ? Str(user, "id") : null;
        var channel = payload.TryGetProperty("channel", out var c) && c.ValueKind == JsonValueKind.Object ? Str(c, "id") : null;
        var message =
            (payload.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.Object ? Str(m, "ts") : null)
            ?? (payload.TryGetProperty("container", out var k) && k.ValueKind == JsonValueKind.Object ? Str(k, "message_ts") : null);
        var replyUrl = Str(payload, "response_url");

        if (!payload.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() == 0)
            return null;

        var action = actions[0];
        if (action.ValueKind != JsonValueKind.Object) return null;

        var actionId = Str(action, "action_id");
        if (member is null || channel is null || message is null || actionId is null || replyUrl is null) return null;

        return new ChatPress(member, channel, message, actionId, Str(action, "value"), replyUrl);
    }

    /// <summary>The name of the one slash command the app answers.</summary>
    public const string CommandName = "/hatch";

    /// <summary>
    /// The command of a <c>slash_commands</c> envelope, or null for one with another name and one missing
    /// a part. Only the text may be missing, and is then empty. The text is read as a message's is, so a
    /// mention in it is <c>@</c> and the member's id.
    /// </summary>
    private static ChatCommand? CommandOf(JsonElement envelope)
    {
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (Str(payload, "command") != CommandName) return null;

        var member = Str(payload, "user_id");
        var channel = Str(payload, "channel_id");
        var replyUrl = Str(payload, "response_url");
        if (member is null || channel is null || replyUrl is null) return null;

        var (plain, _) = PlainText(Str(payload, "text") ?? "", "");
        return new ChatCommand(member, channel, plain, replyUrl);
    }

    /// <summary>
    /// The <c>app_mention</c> event of an <c>events_api</c> envelope, or null for any other event, one
    /// a bot wrote, an edit, and one missing a part.
    /// </summary>
    private static ChatMention? MentionOf(JsonElement envelope)
    {
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (!payload.TryGetProperty("event", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        if (Str(e, "type") != MentionEvent) return null;

        // A bot's own message, and an edit or any other kind of message, files nothing.
        if (Str(e, "bot_id") is not null || Str(e, "subtype") is not null) return null;

        var member = Str(e, "user");
        var channel = Str(e, "channel");
        var ts = Str(e, "ts");
        var text = Str(e, "text");
        if (member is null || channel is null || ts is null || text is null) return null;

        // The app's own member id, so its mention is the one taken out; others stay as people.
        var self = SelfOf(payload);
        var (plain, members) = PlainText(text, self);
        return new ChatMention(member, channel, ts, Str(e, "thread_ts") ?? ts, plain, members, self);
    }

    /// <summary>
    /// The <c>link_shared</c> event of an <c>events_api</c> envelope, with only the addresses that name a
    /// ticket on this install (<see cref="ChatLinks.KeyOf"/>), as Slack sent them: they are the keys the
    /// cards are drawn under. Null for any other event, where the app has no address to match, and where
    /// no address is kept or a part is missing.
    /// </summary>
    private ChatLinkShared? LinkSharedOf(JsonElement envelope)
    {
        if (links is null) return null;
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (!payload.TryGetProperty("event", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        if (Str(e, "type") != LinkSharedEvent) return null;

        var channel = Str(e, "channel");
        var ts = Str(e, "message_ts");
        if (channel is null || ts is null) return null;
        if (!e.TryGetProperty("links", out var list) || list.ValueKind != JsonValueKind.Array) return null;

        var urls = new List<string>();
        foreach (var l in list.EnumerateArray())
        {
            if (l.ValueKind != JsonValueKind.Object) continue;
            if (Str(l, "url") is { } url && links.KeyOf(url) is not null) urls.Add(url);
        }

        return urls.Count == 0 ? null : new ChatLinkShared(channel, ts, urls);
    }

    /// <summary>
    /// The links to tickets on this install in a message another app posted: one with a <c>bot_id</c> or
    /// an <c>app_id</c>, or the <c>bot_message</c> subtype. Slack sends no <c>link_shared</c> for these,
    /// so they are read from the message's text, blocks and attachments. A file, a thread reply also
    /// sent to the channel and a <c>/me</c> message are new messages and are read like any other. Null
    /// for any other event, for any other subtype (an edit, a deletion), for the app's own message, and
    /// where no address names a ticket or a part is missing. No word of the message is kept.
    /// </summary>
    private ChatLinkShared? AppLinksOf(JsonElement envelope)
    {
        if (links is null) return null;
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (!payload.TryGetProperty("event", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        if (Str(e, "type") != MessageEvent) return null;

        var subtype = Str(e, "subtype");
        var appId = Str(e, "app_id");
        if (Str(e, "bot_id") is null && appId is null && subtype != BotMessageSubtype) return null;
        if (subtype is not null && subtype != BotMessageSubtype && !PeopleSubtypes.Contains(subtype)) return null;

        if (SelfOf(payload) is { } self && Str(e, "user") == self) return null;
        if (appId is not null && appId == Str(payload, "api_app_id")) return null;

        var channel = Str(e, "channel");
        var ts = Str(e, "ts");
        if (channel is null || ts is null) return null;

        var strings = new List<string>();
        if (Str(e, "text") is { } text) strings.Add(text);
        foreach (var part in new[] { "blocks", "attachments" })
            if (e.TryGetProperty(part, out var found)) CollectStrings(found, strings);

        var urls = new List<string>();
        foreach (var s in strings)
            foreach (var url in AddressesIn(s))
                if (links.KeyOf(url) is not null && !urls.Contains(url)) urls.Add(url);

        return urls.Count == 0 ? null : new ChatLinkShared(channel, ts, urls, Str(e, "thread_ts") ?? ts, ByApp: true);
    }

    private const string BotMessageSubtype = "bot_message";

    private static void CollectStrings(JsonElement element, List<string> into)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                if (element.GetString() is { Length: > 0 } s) into.Add(s);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) CollectStrings(item, into);
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) CollectStrings(property.Value, into);
                break;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex Address = new(
        @"https?://[^\s<>|)\]]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Every <c>http</c> or <c>https</c> address in a string, in order, with <c>&amp;amp;</c> read as <c>&amp;</c>.</summary>
    private static IEnumerable<string> AddressesIn(string text) =>
        Address.Matches(text).Select(m => m.Value.Replace("&amp;", "&", StringComparison.Ordinal));

    /// <summary>
    /// A person's message, from a <c>message</c> event of an <c>events_api</c> envelope: a reply in a
    /// thread, a message posted to a public or private channel or sent to the app directly, or one in a
    /// group direct message that mentions the app. Null for any other event: a group direct message's
    /// post that does not mention the app, one a bot or the app itself wrote, an edit or a deletion, one
    /// with no words, and one missing a part. Null too for one that mentions the app anywhere else,
    /// which Slack also sends as an <c>app_mention</c> and which files a ticket of its own; a direct
    /// message has no <c>app_mention</c>, and a group direct message's post may or may not.
    /// </summary>
    private static ChatMessagePosted? MessageOf(JsonElement envelope)
    {
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (!payload.TryGetProperty("event", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        if (Str(e, "type") != MessageEvent) return null;
        if (Str(e, "bot_id") is not null) return null;
        if (Str(e, "subtype") is { } subtype && !PeopleSubtypes.Contains(subtype)) return null;

        var member = Str(e, "user");
        var channel = Str(e, "channel");
        var ts = Str(e, "ts");
        var thread = Str(e, "thread_ts");
        var text = Str(e, "text");

        if (member is null || channel is null || ts is null || string.IsNullOrWhiteSpace(text)) return null;

        var channelType = Str(e, "channel_type");
        var topLevel = thread is null || thread == ts;
        if (topLevel && channelType is not ("channel" or "group" or "im" or "mpim")) return null;

        var self = SelfOf(payload);
        if (self is not null && member == self) return null;

        var namesSelf = self is not null
            && (text.Contains($"<@{self}>", StringComparison.Ordinal) || text.Contains($"<@{self}|", StringComparison.Ordinal));

        // Others are in a group direct message: only a post that mentions the app is for it.
        if (topLevel && channelType == "mpim")
        {
            if (!namesSelf) return null;
        }
        else if (namesSelf && channelType != "im") return null;

        // Empty, never null: null would take the first mention out, and it is somebody else's.
        var (plain, members) = PlainText(text, self ?? "");
        if (plain.Length == 0) return null;

        return new ChatMessagePosted(member, channel, ts, thread ?? ts, plain, members, channelType);
    }

    /// <summary>
    /// The <c>reaction_added</c> event of an <c>events_api</c> envelope, or null for any other event, a
    /// reaction the app itself added, one added to the app's own message, and one missing a part. A
    /// skin tone is cut: <c>+1::skin-tone-2</c> reads as <c>+1</c>.
    /// </summary>
    private static ChatReactionAdded? ReactionOf(JsonElement envelope)
    {
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (!payload.TryGetProperty("event", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        if (Str(e, "type") != "reaction_added") return null;

        if (!e.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Object) return null;
        if (Str(item, "type") != "message") return null;

        var member = Str(e, "user");
        var channel = Str(item, "channel");
        var ts = Str(item, "ts");
        var name = Str(e, "reaction");
        if (member is null || channel is null || ts is null || name is null) return null;

        var self = SelfOf(payload);
        if (self is not null && (member == self || Str(e, "item_user") == self)) return null;

        var skinTone = name.IndexOf("::", StringComparison.Ordinal);
        if (skinTone >= 0) name = name[..skinTone];

        return new ChatReactionAdded(member, channel, ts, name);
    }

    /// <summary>
    /// A change to a channel from an <c>events_api</c> envelope, or null for any other event and one
    /// missing a part. A join or a leave counts only where the member is the app: people come and go
    /// all day, and would crowd the listener's queue.
    /// </summary>
    private static ChatChannelEvent? ChannelEventOf(JsonElement envelope)
    {
        if (!envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;
        if (!payload.TryGetProperty("event", out var e) || e.ValueKind != JsonValueKind.Object) return null;

        switch (Str(e, "type"))
        {
            case ChannelCreatedEvent:
                return e.TryGetProperty("channel", out var made) && made.ValueKind == JsonValueKind.Object && Str(made, "id") is { } id
                    ? new ChatChannelEvent(ChatChannelEventKind.Opened, id)
                    : null;

            case ChannelUnarchiveEvent:
                return Of(ChatChannelEventKind.Opened);

            case ChannelLeftEvent:
                return Of(ChatChannelEventKind.AppRemoved);

            case MemberLeftEvent:
                return IsApp() ? Of(ChatChannelEventKind.AppRemoved) : null;

            case MemberJoinedEvent:
                return IsApp() ? Of(ChatChannelEventKind.AppAdded) : null;

            default:
                return null;
        }

        bool IsApp() => SelfOf(payload) is { } self && Str(e, "user") == self;

        ChatChannelEvent? Of(ChatChannelEventKind kind) =>
            Str(e, "channel") is { } channel ? new ChatChannelEvent(kind, channel) : null;
    }

    /// <summary>The app's own member id, as an <c>events_api</c> payload names it, or null when it does not.</summary>
    private static string? SelfOf(JsonElement payload)
    {
        string? self = null;
        if (payload.TryGetProperty("authorizations", out var auths) && auths.ValueKind == JsonValueKind.Array)
            foreach (var a in auths.EnumerateArray())
                if (a.ValueKind == JsonValueKind.Object && Bool(a, "is_bot") && Str(a, "user_id") is { } id)
                    self = id;

        return self;
    }

    private static readonly System.Text.RegularExpressions.Regex Markup = new("<([^<>]*)>");

    /// <summary>
    /// Slack's message markup as plain text. The app's own mention goes; where <paramref name="self"/> is
    /// unknown, the first member mention goes, which is where Slack puts it when a message opens with it.
    /// Another member is <c>@</c> and their id; a channel is <c>#</c> and its name; a link is its label
    /// and its address, or its address; <c>@here</c> and its kind are their names. Then the three escapes.
    /// </summary>
    internal static (string Text, IReadOnlyList<string> Members) PlainText(string text, string? self)
    {
        var members = new List<string>();
        var selfTaken = false;

        var plain = Markup.Replace(text, m =>
        {
            var inner = m.Groups[1].Value;
            var bar = inner.IndexOf('|');
            var target = bar < 0 ? inner : inner[..bar];
            var label = bar < 0 ? null : inner[(bar + 1)..];

            if (target.StartsWith("@", StringComparison.Ordinal))
            {
                var id = target[1..];
                if (id == self || (self is null && !selfTaken)) { selfTaken = true; return ""; }
                if (!members.Contains(id)) members.Add(id);
                return "@" + id;
            }

            if (target.StartsWith("#", StringComparison.Ordinal)) return "#" + (label ?? target[1..]);
            if (target.StartsWith("!subteam^", StringComparison.Ordinal)) return label ?? "@group";
            if (target.StartsWith("!", StringComparison.Ordinal)) return "@" + (label ?? target[1..]);

            return label is null || label == target ? target : $"{label} ({target})";
        });

        plain = plain.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
        return (plain.Trim(), members);
    }

    public async Task<ChatTokenCheck> CheckTokenAsync(string token, CancellationToken ct)
    {
        if (!token.StartsWith(BotTokenPrefix, StringComparison.Ordinal))
            return ChatTokenCheck.Refused($"That is not a bot token; a Slack bot token starts with {BotTokenPrefix}");

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, AuthTestEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, ct);

            if ((int)response.StatusCode == 429)
            {
                logger.LogWarning("Slack auth.test was throttled");
                return ChatTokenCheck.Refused(TransportSentence);
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ChatTokenCheck.Refused(Unreachable($"Slack auth.test answered {(int)response.StatusCode} with no object"));

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                var id = Str(root, "team_id");
                if (id is null) return ChatTokenCheck.Refused(Unreachable("Slack auth.test accepted the token but named no workspace"));

                return ChatTokenCheck.Workspace(id, Str(root, "team") ?? id);
            }

            var code = Str(root, "error") ?? $"http_{(int)response.StatusCode}";
            // The code, never the body.
            logger.LogWarning("Slack auth.test refused a token: {Code}", code);

            return ChatTokenCheck.Refused(RefusalSentenceFor(code, "Slack refused the token"));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // The exception's type alone: a message from the HTTP stack can carry the request.
            logger.LogWarning("Slack auth.test could not be completed: {Kind}", ex.GetType().Name);
            return ChatTokenCheck.Refused(TransportSentence);
        }
    }

    public async Task<ChatChannelList> ListChannelsAsync(string token, CancellationToken ct)
    {
        var channels = new List<ChatChannel>();
        var seenCursors = new HashSet<string>();
        string? cursor = null;

        while (true)
        {
            var url = $"{ConversationsListEndpoint}?types=public_channel,private_channel&exclude_archived=true&limit=200"
                + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");

            try
            {
                var client = httpClientFactory.CreateClient(HttpClientName);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await client.SendAsync(request, ct);

                if ((int)response.StatusCode == 429)
                {
                    logger.LogWarning("Slack conversations.list was throttled");
                    return ChatChannelList.Refused(TransportSentence);
                }

                var body = await response.Content.ReadAsStringAsync(ct);
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return ChatChannelList.Refused(Unreachable($"Slack conversations.list answered {(int)response.StatusCode} with no object"));

                if (!(root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True))
                {
                    var code = Str(root, "error") ?? $"http_{(int)response.StatusCode}";
                    logger.LogWarning("Slack conversations.list was refused: {Code}", code);
                    return ChatChannelList.Refused(RefusalSentenceFor(code, "Slack refused"));
                }

                if (root.TryGetProperty("channels", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var item in list.EnumerateArray())
                    {
                        var id = Str(item, "id");
                        if (id is null) continue;

                        channels.Add(new ChatChannel(id, Str(item, "name") ?? id, Bool(item, "is_private"), Bool(item, "is_member")));
                    }

                var next = root.TryGetProperty("response_metadata", out var meta) ? Str(meta, "next_cursor") : null;
                if (string.IsNullOrEmpty(next) || !seenCursors.Add(next)) break;

                cursor = next;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Slack conversations.list could not be completed: {Kind}", ex.GetType().Name);
                return ChatChannelList.Refused(TransportSentence);
            }
        }

        return ChatChannelList.Of(channels);
    }

    public async Task<ChatMemberFound> FindMemberByEmailAsync(string token, string email, CancellationToken ct)
    {
        // In the body, never the URL: a URL is what a proxy and a log keep.
        var reply = await CallAsync("users.lookupByEmail", token,
            () => new HttpRequestMessage(HttpMethod.Post, UsersLookupByEmailEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["email"] = email }),
            }, ct);

        // No member, or a deactivated one: an answer, not a refusal.
        if (reply.Code == "users_not_found") return ChatMemberFound.Of(null);
        if (reply.Refusal is not null) return ChatMemberFound.Refused(reply.Refusal);

        return ChatMemberFound.Of(
            reply.Root!.Value.TryGetProperty("user", out var user) && MemberOf(user) is { } member ? member : null);
    }

    public async Task<ChatMemberList> ListMembersAsync(string token, CancellationToken ct)
    {
        var members = new List<ChatMember>();
        var seenCursors = new HashSet<string>();
        string? cursor = null;

        while (true)
        {
            var url = $"{UsersListEndpoint}?limit=200" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var reply = await CallAsync("users.list", token, () => new HttpRequestMessage(HttpMethod.Get, url), ct);

            // A refusal or a throttle ends the read. A throttle says how long
            // Slack asked for: no retry, no sleep.
            if (reply.Refusal is not null) return ChatMemberList.Refused(reply.Refusal);

            var root = reply.Root!.Value;
            if (root.TryGetProperty("members", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var item in list.EnumerateArray())
                    if (MemberOf(item) is { } member) members.Add(member);

            var next = root.TryGetProperty("response_metadata", out var meta) ? Str(meta, "next_cursor") : null;
            if (string.IsNullOrEmpty(next) || !seenCursors.Add(next)) break;

            cursor = next;
        }

        return ChatMemberList.Of(members);
    }

    public async Task<ChatMemberFound> FindMemberAsync(string token, string memberId, CancellationToken ct)
    {
        var reply = await CallAsync("users.info", token,
            () => new HttpRequestMessage(HttpMethod.Post, UsersInfoEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["user"] = memberId }),
            }, ct);

        if (reply.Code == "user_not_found") return ChatMemberFound.Of(null);
        if (reply.Refusal is not null) return ChatMemberFound.Refused(reply.Refusal);

        return ChatMemberFound.Of(
            reply.Root!.Value.TryGetProperty("user", out var user) && MemberOf(user) is { } member ? member : null);
    }

    public async Task<ChatChannelFound> FindChannelAsync(string token, string channelId, CancellationToken ct)
    {
        // In the body, like every other id this class sends.
        var reply = await CallAsync("conversations.info", token,
            () => new HttpRequestMessage(HttpMethod.Post, ConversationsInfoEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["channel"] = channelId }),
            }, ct);

        if (reply.Code == "channel_not_found") return ChatChannelFound.Of(null);
        if (reply.Refusal is not null) return ChatChannelFound.Refused(reply.Refusal);

        // A direct message has no name, and a name is the only thing asked for here. A group direct
        // message has one that only lists who is in it, so it is no channel either.
        if (!reply.Root!.Value.TryGetProperty("channel", out var channel) || channel.ValueKind != JsonValueKind.Object
            || Bool(channel, "is_im") || Bool(channel, "is_mpim"))
            return ChatChannelFound.Of(null);

        var id = Str(channel, "id");
        var name = Str(channel, "name");
        return ChatChannelFound.Of(id is null || string.IsNullOrWhiteSpace(name)
            ? null
            : new ChatChannel(id, name, Bool(channel, "is_private"), Bool(channel, "is_member"), Bool(channel, "is_archived")));
    }

    public async Task<ChatSendResult> JoinChannelAsync(string token, string channelId, CancellationToken ct)
    {
        var reply = await CallAsync("conversations.join", token,
            () => new HttpRequestMessage(HttpMethod.Post, ConversationsJoinEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["channel"] = channelId }),
            }, ct);

        // Already being in it is ok with a warning, so it lands here too.
        if (reply.Refusal is null) return ChatSendResult.Sent(null);

        if (reply.Code is not null && ThrottleCodes.Contains(reply.Code))
            return ChatSendResult.Throttled(reply.RetryAfter, ThrottledSentence);

        // No code is a dead network or an answer that could not be read.
        if (reply.Code is null || reply.Status >= 500 || reply.Code.StartsWith("http_5", StringComparison.Ordinal)
            || UnreachableCodes.Contains(reply.Code))
            return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);

        return ChatSendResult.Failed(
            WorkspaceCodes.Contains(reply.Code) ? ChatSendOutcome.WorkspaceRefused : ChatSendOutcome.RoomRefused, reply.Refusal);
    }

    public async Task<ChatThreadRead> ReadThreadAsync(
        string token, string channelId, string threadId, string beforeMessageId, string? appMemberId, CancellationToken ct)
    {
        ChatThreadPost? parent = null;
        var replies = new List<ChatThreadPost>();
        var seen = new HashSet<string>();
        var seenCursors = new HashSet<string>();
        string? cursor = null;

        // Slack answers oldest first, so the replies nearest the mention are on the last page.
        for (var page = 0; page < MaxThreadPages; page++)
        {
            var form = new Dictionary<string, string>
            {
                ["channel"] = channelId,
                ["ts"] = threadId,
                ["latest"] = beforeMessageId,
                ["inclusive"] = "false",
                ["limit"] = "200",
            };
            if (cursor is not null) form["cursor"] = cursor;

            var reply = await CallAsync("conversations.replies", token,
                () => new HttpRequestMessage(HttpMethod.Post, ConversationsRepliesEndpoint)
                {
                    Content = new FormUrlEncodedContent(form),
                }, ct);
            if (reply.Refusal is not null) return ChatThreadRead.Refused(reply.Refusal);

            var root = reply.Root!.Value;
            if (root.TryGetProperty("messages", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var item in list.EnumerateArray())
                {
                    // The first message can come again on a later page.
                    if (item.ValueKind != JsonValueKind.Object || Str(item, "ts") is not { } ts || !seen.Add(ts)) continue;

                    var subtype = Str(item, "subtype");
                    if (ts == threadId)
                        parent = ThreadPostOf(item, subtype == "tombstone" ? "" : Str(item, "text"), appMemberId);
                    else if (Str(item, "bot_id") is null && (subtype is null || PeopleSubtypes.Contains(subtype)))
                        replies.Add(ThreadPostOf(item, Str(item, "text"), appMemberId));
                }

            var next = root.TryGetProperty("response_metadata", out var meta) ? Str(meta, "next_cursor") : null;
            if (string.IsNullOrEmpty(next) || !seenCursors.Add(next)) break;

            cursor = next;
        }

        return ChatThreadRead.Of(parent, replies);
    }

    /// <summary>One message of a thread, its markup undone as a mention's is.</summary>
    private static ChatThreadPost ThreadPostOf(JsonElement message, string? text, string? appMemberId)
    {
        // Empty, not null: an unknown app must not cost a person their first mention.
        var (plain, members) = PlainText(text ?? "", appMemberId ?? "");

        var files = new List<ChatThreadFile>();
        if (message.TryGetProperty("files", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var file in list.EnumerateArray())
            {
                if (file.ValueKind != JsonValueKind.Object) continue;

                var id = Str(file, "id");
                var url = Str(file, "url_private_download") ?? Str(file, "url_private");
                if (id is null || url is null) continue;

                files.Add(new ChatThreadFile(id, Str(file, "name") ?? id, Str(file, "mimetype"), url));
            }

        return new ChatThreadPost(Str(message, "user") ?? "", plain, members, files);
    }

    public async Task<ChatMessageRead> ReadMessageAsync(
        string token, string channelId, string messageId, string? appMemberId, CancellationToken ct)
    {
        var reply = await CallAsync("conversations.replies", token,
            () => new HttpRequestMessage(HttpMethod.Post, ConversationsRepliesEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["channel"] = channelId,
                    ["ts"] = messageId,
                    ["oldest"] = messageId,
                    ["latest"] = messageId,
                    ["inclusive"] = "true",
                    ["limit"] = "1",
                }),
            }, ct);
        if (reply.Refusal is not null) return ChatMessageRead.Refused(reply.Refusal);

        var root = reply.Root!.Value;
        if (!root.TryGetProperty("messages", out var list) || list.ValueKind != JsonValueKind.Array)
            return ChatMessageRead.Refused("Slack named no message");

        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Str(item, "ts") != messageId) continue;

            var post = ThreadPostOf(item, Str(item, "text"), appMemberId);

            var reactions = new List<string>();
            if (item.TryGetProperty("reactions", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                    if (r.ValueKind == JsonValueKind.Object && Str(r, "name") is { } name)
                        reactions.Add(name);

            return ChatMessageRead.Of(post.AuthorId, post.Text, post.Members, post.Files, Str(item, "thread_ts") ?? messageId, reactions);
        }

        return ChatMessageRead.Refused("Slack did not return that message");
    }

    public async Task<ChatPermalinkFound> GetPermalinkAsync(string token, string channelId, string messageId, CancellationToken ct)
    {
        var reply = await CallAsync("chat.getPermalink", token,
            () => new HttpRequestMessage(HttpMethod.Post, GetPermalinkEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["channel"] = channelId,
                    ["message_ts"] = messageId,
                }),
            }, ct);

        return reply.Refusal is not null
            ? new ChatPermalinkFound(null, reply.Refusal)
            : new ChatPermalinkFound(Str(reply.Root!.Value, "permalink"), null);
    }

    public async Task<ChatFileDownload> DownloadFileAsync(string token, string url, CancellationToken ct)
    {
        // Checked before the token is sent: a file shared from another service has its address there.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || !IsSlackAddress(address))
            return ChatFileDownload.Refused("Slack does not hold that file");

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            // The headers alone, or the whole body is buffered before its size is looked at.
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (response.StatusCode != HttpStatusCode.OK)
            {
                logger.LogWarning("Slack file download answered {Status}", (int)response.StatusCode);
                return ChatFileDownload.Refused(TransportSentence);
            }

            if (response.Content.Headers.ContentLength > AttachmentLimit.MaxBytes)
                return ChatFileDownload.Refused(AttachmentLimit.TooLarge);

            // The length may be missing, so the bytes are counted as they arrive.
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > AttachmentLimit.MaxBytes) return ChatFileDownload.Refused(AttachmentLimit.TooLarge);
                buffer.Write(chunk, 0, read);
            }

            return ChatFileDownload.Of(buffer.ToArray());
        }
        catch (Exception ex) when ((ex is HttpRequestException or IOException or TaskCanceledException) && !ct.IsCancellationRequested)
        {
            // The exception's type alone: its message can carry the address.
            logger.LogWarning("Slack file download could not be completed: {Kind}", ex.GetType().Name);
            return ChatFileDownload.Refused(TransportSentence);
        }
    }

    public async Task<ChatConversationOpened> OpenDirectMessageAsync(string token, string memberId, CancellationToken ct)
    {
        var reply = await CallAsync("conversations.open", token,
            () => new HttpRequestMessage(HttpMethod.Post, ConversationsOpenEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["users"] = memberId }),
            }, ct);

        if (reply.Refusal is not null) return ChatConversationOpened.Refused(reply.Refusal);

        return reply.Root!.Value.TryGetProperty("channel", out var channel) && Str(channel, "id") is { } id
            ? ChatConversationOpened.Of(id)
            : ChatConversationOpened.Refused(Unreachable("Slack conversations.open accepted the call and named no conversation"));
    }

    /// <summary>
    /// What came back from one call: the answer's object, or a sentence. Slack's
    /// error <see cref="Code"/> is kept for a caller that treats one as an answer;
    /// it is never the body, and never the request.
    /// </summary>
    private sealed record SlackReply(
        JsonElement? Root, string? Refusal, string? Code, TimeSpan? RetryAfter = null, int Status = 0,
        IReadOnlySet<string>? Scopes = null);

    /// <summary>
    /// One call, fail-soft: a refusal, a throttle, a dead network or an answer
    /// that is not an object is a sentence in the reply, never an exception.
    /// Logs the method and Slack's error code, nothing from the request.
    /// </summary>
    private async Task<SlackReply> CallAsync(string method, string token, Func<HttpRequestMessage> build, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = build();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, ct);

            if ((int)response.StatusCode == 429)
            {
                logger.LogWarning("Slack {Method} was throttled", method);
                var after = RetryAfterOf(response);
                return new SlackReply(null, ThrottleSentence(after), "ratelimited", after);
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new SlackReply(null, Unreachable($"Slack {method} answered {(int)response.StatusCode} with no object"), null);

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
                return new SlackReply(root.Clone(), null, null, Scopes: ScopesOf(response));

            var code = Str(root, "error") ?? $"http_{(int)response.StatusCode}";
            // The code, never the body.
            logger.LogWarning("Slack {Method} was refused: {Code}", method, code);

            if (ThrottleCodes.Contains(code))
            {
                var after = RetryAfterOf(response);
                return new SlackReply(null, ThrottleSentence(after), code, after);
            }

            return new SlackReply(null, RefusalSentenceFor(code, "Slack refused"), code, Status: (int)response.StatusCode);
        }
        catch (Exception ex) when ((ex is HttpRequestException or JsonException or TaskCanceledException) && !ct.IsCancellationRequested)
        {
            // The exception's type alone: a message from the HTTP stack can carry the request.
            logger.LogWarning("Slack {Method} could not be completed: {Kind}", method, ex.GetType().Name);
            return new SlackReply(null, TransportSentence, null);
        }
    }

    /// <summary>The scopes Slack says the token holds, or null when it did not say.</summary>
    private static IReadOnlySet<string>? ScopesOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues(ScopesHeader, out var values)
            ? values.SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .ToHashSet(StringComparer.Ordinal)
            : null;

    private static string ThrottleSentence(TimeSpan? after) =>
        after is { } wait
            ? $"Slack asked Hatch to wait {Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))} seconds before asking again"
            : "Slack asked Hatch to slow down; try again shortly";

    /// <summary>
    /// A member a message could go to, or null for one that cannot take it:
    /// deactivated, a bot, an app's user, or Slackbot. No email is read.
    /// </summary>
    private static ChatMember? MemberOf(JsonElement user)
    {
        if (user.ValueKind != JsonValueKind.Object) return null;

        var id = Str(user, "id");
        if (id is null || id == SlackbotId) return null;
        if (Bool(user, "deleted") || Bool(user, "is_bot") || Bool(user, "is_app_user")) return null;

        JsonElement? profile = user.TryGetProperty("profile", out var p) && p.ValueKind == JsonValueKind.Object ? p : null;
        var name = Str(user, "real_name") ?? (profile is { } a ? Str(a, "real_name") : null) ?? Str(user, "name") ?? id;
        var display = profile is { } b ? Str(b, "display_name") : null;

        return new ChatMember(id, name, display);
    }

    public async Task<ChatPostResult> PostMessageAsync(string token, string channelId, string text, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, PostMessageEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["channel"] = channelId, ["text"] = text }),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, ct);

            if ((int)response.StatusCode == 429)
            {
                logger.LogWarning("Slack chat.postMessage was throttled");
                return ChatPostResult.Refused(TransportSentence);
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ChatPostResult.Refused(Unreachable($"Slack chat.postMessage answered {(int)response.StatusCode} with no object"));

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True) return ChatPostResult.Delivered();

            var code = Str(root, "error") ?? $"http_{(int)response.StatusCode}";
            logger.LogWarning("Slack chat.postMessage was refused: {Code}", code);

            return ChatPostResult.Refused(RefusalSentenceFor(code, "Slack refused"));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Slack chat.postMessage could not be completed: {Kind}", ex.GetType().Name);
            return ChatPostResult.Refused(TransportSentence);
        }
    }

    public Task<ChatSendResult> PostAsync(string token, string channelId, ChatMessageContent content, CancellationToken ct) =>
        SendAsync(PostMessageEndpoint, "chat.postMessage", token,
            new Dictionary<string, string> { ["channel"] = channelId }, content, ct);

    public Task<ChatSendResult> PostInThreadAsync(
        string token, string channelId, string threadId, ChatMessageContent content, CancellationToken ct) =>
        SendAsync(PostMessageEndpoint, "chat.postMessage", token,
            new Dictionary<string, string> { ["channel"] = channelId, ["thread_ts"] = threadId }, content, ct);

    public Task<ChatReactOutcome> ReactAsync(string token, string channelId, string messageId, string name, CancellationToken ct) =>
        ReactAsync(token, channelId, messageId, new ChatReaction(name, true), false, ct);

    public Task<ChatReactOutcome> UnreactAsync(string token, string channelId, string messageId, string name, CancellationToken ct) =>
        ReactAsync(token, channelId, messageId, new ChatReaction(name, false), true, ct);

    /// <summary>Slack's code for links it will not draw cards under: it sent the app no <c>link_shared</c> for them, as for another app's message.</summary>
    private const string CannotUnfurlCode = "cannot_unfurl_url";

    public async Task<ChatUnfurlOutcome> UnfurlAsync(
        string token, string channelId, string messageId, IReadOnlyDictionary<string, ChatMessageContent> cards, CancellationToken ct)
    {
        if (cards.Count == 0) return ChatUnfurlOutcome.Drawn;

        var unfurls = JsonSerializer.Serialize(cards.ToDictionary(
            c => c.Key, c => new Dictionary<string, object> { ["blocks"] = new object[] { Section(c.Value) } }));

        // CallAsync logs a refusal by its code - an app made before links:write gets missing_scope - and nothing waits on it.
        var reply = await CallAsync("chat.unfurl", token, () => new HttpRequestMessage(HttpMethod.Post, UnfurlEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["channel"] = channelId, ["ts"] = messageId, ["unfurls"] = unfurls,
            }),
        }, ct);

        return reply.Refusal is null ? ChatUnfurlOutcome.Drawn
            : reply.Code == CannotUnfurlCode ? ChatUnfurlOutcome.NotShared
            : ChatUnfurlOutcome.Refused;
    }

    public Task<ChatSendResult> UpdateAsync(string token, string channelId, string messageId, ChatMessageContent content, CancellationToken ct) =>
        SendAsync(UpdateMessageEndpoint, "chat.update", token,
            new Dictionary<string, string> { ["channel"] = channelId, ["ts"] = messageId }, content, ct);

    public async Task<ChatSendResult> UploadFileAsync(
        string token, string channelId, string fileName, byte[] bytes, CancellationToken ct)
    {
        var asked = await CallAsync("files.getUploadURLExternal", token,
            () => new HttpRequestMessage(HttpMethod.Post, GetUploadUrlEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["filename"] = fileName,
                    ["length"] = bytes.Length.ToString(CultureInfo.InvariantCulture),
                }),
            }, ct);
        if (asked.Refusal is not null) return UploadRefusal(asked);

        var url = Str(asked.Root!.Value, "upload_url");
        var fileId = Str(asked.Root!.Value, "file_id");
        if (url is null || fileId is null)
            return ChatSendResult.Failed(ChatSendOutcome.Unreachable,
                Unreachable("Slack files.getUploadURLExternal accepted the call and named no upload"));

        // The address takes the file with no other credential, so it is never logged, never in a
        // sentence, and the bytes go nowhere that is not Slack's own, over https.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || !IsSlackAddress(address))
        {
            logger.LogWarning("Slack files.getUploadURLExternal named an address that is not Slack's");
            return ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "Slack gave no usable address to send the file to");
        }

        if (await SendBytesAsync(address, bytes, ct) is { } failed) return failed;

        // No thread_ts and no initial_comment: the file stands under the message, saying nothing.
        var files = JsonSerializer.Serialize(new[] { new Dictionary<string, string> { ["id"] = fileId, ["title"] = fileName } });
        var completed = await CallAsync("files.completeUploadExternal", token,
            () => new HttpRequestMessage(HttpMethod.Post, CompleteUploadEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["files"] = files, ["channel_id"] = channelId }),
            }, ct);

        return completed.Refusal is null ? ChatSendResult.Sent(fileId) : UploadRefusal(completed);
    }

    /// <summary>The file's bytes to the address Slack gave, with no token. Null once Slack has taken them.</summary>
    private async Task<ChatSendResult?> SendBytesAsync(Uri address, byte[] bytes, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = content };
            using var response = await client.SendAsync(request, ct);
            var status = (int)response.StatusCode;

            if (status == 200) return null;

            logger.LogWarning("Slack file upload answered {Status}", status);

            if (status == 429) return ChatSendResult.Throttled(RetryAfterOf(response), ThrottledSentence);

            return status >= 500
                ? ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence)
                : ChatSendResult.Failed(ChatSendOutcome.RoomRefused, $"Slack refused: http_{status}");
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
        {
            // The exception's type alone: its message can carry the address.
            logger.LogWarning("Slack file upload could not be completed: {Kind}", ex.GetType().Name);
            return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);
        }
    }

    private static bool IsSlackAddress(Uri address) =>
        address.Scheme == Uri.UriSchemeHttps
        && (address.Host.Equals("slack.com", StringComparison.OrdinalIgnoreCase)
            || address.Host.EndsWith(".slack.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>A refused call of an upload, in the sender's terms. Never a refusal of the workspace.</summary>
    private static ChatSendResult UploadRefusal(SlackReply reply)
    {
        if (reply.Code is not null && ThrottleCodes.Contains(reply.Code))
            return ChatSendResult.Throttled(reply.RetryAfter, ThrottledSentence);

        // No code is a dead network or an answer that could not be read.
        if (reply.Code is null || reply.Status >= 500 || reply.Code.StartsWith("http_5", StringComparison.Ordinal)
            || UnreachableCodes.Contains(reply.Code))
            return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);

        return ChatSendResult.Failed(ChatSendOutcome.RoomRefused,
            reply.Code == "missing_scope" ? MissingFileScopeSentence : reply.Refusal!);
    }

    public async Task<ChatSendResult> ReplyAsync(
        string replyUrl, ChatMessageContent content, CancellationToken ct, bool replaceOriginal = false)
    {
        // The address came over Slack's own socket. It is the only credential this call has, so it is
        // never logged, never in a sentence, and never sent anywhere that is not https.
        if (!Uri.TryCreate(replyUrl, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
            return ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "Slack gave no usable address to reply to");

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var fields = new Dictionary<string, object>
            {
                ["text"] = Format(content),
                ["response_type"] = "ephemeral",
                ["replace_original"] = replaceOriginal,
            };
            // Buttons are blocks. A replacement that has none says so, so the old ones do not stay.
            if (content.Actions is { Count: > 0 })
                fields["blocks"] = JsonSerializer.Deserialize<JsonElement>(Blocks(content));
            else if (replaceOriginal)
                fields["blocks"] = Array.Empty<object>();
            var payload = JsonSerializer.Serialize(fields);
            using var request = new HttpRequestMessage(HttpMethod.Post, address)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            using var response = await client.SendAsync(request, ct);
            var status = (int)response.StatusCode;

            if (status is >= 200 and < 300) return ChatSendResult.Sent(null);

            if (status == 429)
            {
                logger.LogWarning("Slack press reply was throttled");
                return ChatSendResult.Throttled(RetryAfterOf(response), "Slack asked Hatch to slow down; this reply was dropped");
            }

            if (status >= 500)
            {
                logger.LogWarning("Slack press reply answered {Status}", status);
                return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);
            }

            // Slack answers a refusal with a plain-text code. Anything else is not read.
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
            var code = System.Text.RegularExpressions.Regex.IsMatch(body, "^[a-z_]{1,40}$") ? body : $"http_{status}";
            logger.LogWarning("Slack press reply was refused: {Code}", code);
            return ChatSendResult.Failed(ChatSendOutcome.RoomRefused, RefusalSentenceFor(code, "Slack refused"));
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
        {
            // The exception's type alone: its message can carry the address.
            logger.LogWarning("Slack press reply could not be completed: {Kind}", ex.GetType().Name);
            return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);
        }
    }

    /// <summary>
    /// Puts the reaction on the message, or takes it off where an edit says it is off. A new message
    /// has nothing to take off, so nothing is asked. Slack's own "already there" and "not there" are
    /// the state wanted, and any other refusal - an app installed before it asked for
    /// <c>reactions:write</c> - is logged and left: the message itself went. Says whether Slack knew
    /// the emoji, so a caller with a standard one to fall back on can.
    /// </summary>
    private async Task<ChatReactOutcome> ReactAsync(string token, string channel, string ts, ChatReaction reaction, bool edit, CancellationToken ct)
    {
        if (!reaction.On && !edit) return ChatReactOutcome.Done;

        var (method, endpoint) = reaction.On
            ? ("reactions.add", ReactionsAddEndpoint)
            : ("reactions.remove", ReactionsRemoveEndpoint);

        var reply = await CallAsync(method, token, () => new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["channel"] = channel, ["timestamp"] = ts, ["name"] = reaction.Name,
            }),
        }, ct);

        if (reply.Refusal is null || reply.Code is "already_reacted" or "no_reaction") return ChatReactOutcome.Done;

        logger.LogWarning("Slack {Method} was not applied: {Code}", method, reply.Code ?? "unknown");
        return reply.Code == "invalid_name" ? ChatReactOutcome.UnknownName : ChatReactOutcome.Refused;
    }

    private async Task<ChatSendResult> SendAsync(
        string endpoint, string method, string token, Dictionary<string, string> form, ChatMessageContent content, CancellationToken ct)
    {
        // The plain text always goes: it is what a notification shows.
        form["text"] = Format(content);
        // An edit always says what its blocks are. Slack keeps a message's earlier blocks when none
        // are sent, so an edit with no buttons sends an empty list to take old ones away.
        if (content.Actions is { Count: > 0 })
            form["blocks"] = Blocks(content);
        else if (method == "chat.update")
            form["blocks"] = "[]";
        form["unfurl_links"] = "false";
        form["unfurl_media"] = "false";

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new FormUrlEncodedContent(form) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, ct);
            var status = (int)response.StatusCode;

            if (status == 429)
            {
                logger.LogWarning("Slack {Method} was throttled", method);
                return ChatSendResult.Throttled(RetryAfterOf(response), ThrottledSentence);
            }

            if (status >= 500)
            {
                logger.LogWarning("Slack {Method} answered {Status}", method, status);
                return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                logger.LogWarning("Slack {Method} answered {Status} with no object", method, status);
                return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);
            }

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                var id = Str(root, "ts");
                if (id is null) logger.LogWarning("Slack {Method} accepted a message and named no id", method);

                // Best effort, after the message is in: a reaction refused never fails the send.
                if (content.Reaction is { } reaction && (form.GetValueOrDefault("ts") ?? id) is { } at)
                    await ReactAsync(token, form["channel"], at, reaction, method == "chat.update", ct);

                return ChatSendResult.Sent(id);
            }

            var code = Str(root, "error") ?? $"http_{status}";
            // The code, never the body.
            logger.LogWarning("Slack {Method} was refused: {Code}", method, code);

            if (ThrottleCodes.Contains(code)) return ChatSendResult.Throttled(RetryAfterOf(response), ThrottledSentence);
            if (UnreachableCodes.Contains(code)) return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);

            return ChatSendResult.Failed(
                WorkspaceCodes.Contains(code) ? ChatSendOutcome.WorkspaceRefused : ChatSendOutcome.RoomRefused,
                RefusalSentenceFor(code, "Slack refused"));
        }
        catch (Exception ex) when ((ex is HttpRequestException or JsonException or TaskCanceledException) && !ct.IsCancellationRequested)
        {
            // The exception's type alone: a message from the HTTP stack can carry the request.
            logger.LogWarning("Slack {Method} could not be completed: {Kind}", method, ex.GetType().Name);
            return ChatSendResult.Failed(ChatSendOutcome.Unreachable, TransportSentence);
        }
    }

    private static TimeSpan? RetryAfterOf(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is { } delta && delta >= TimeSpan.Zero ? delta : null;

    /// <summary>
    /// A message as Slack text: the title in bold, the body, each line on its
    /// own line, then the links on a last line. Everything that came from a
    /// ticket is escaped so it cannot mention, link or break the text; a URL is
    /// Hatch's own and goes in as it is. A message too long is cut at the body,
    /// then the lines, and the links are always kept. A message with a blank
    /// title and no prefix has no title line.
    /// </summary>
    internal static string Format(ChatMessageContent content, int max = MaxTextLength)
    {
        // The send job names the type by its workspace's pattern; anything else gets the standard emoji.
        content = ChatTypeEmoji.Apply(content, null);
        var title = string.IsNullOrWhiteSpace(content.Title)
            ? ""
            : "*" + TitleText(content.Title, content.TitleLink, MaxTitleLength - 2) + "*";
        // A prefix goes before the bold, in the plain weight, and is never cut: it is a few words.
        if (!string.IsNullOrWhiteSpace(content.TitlePrefix))
            title = Escape(OneLine(content.TitlePrefix)) + (title.Length == 0 ? "" : " " + title);
        var links = LinksLine(content.Links);

        // Rich lines are kept whole, as the links are: a cut could split a link or a mark.
        var rich = RichLines(content);
        var richCost = rich.Sum(r => r.Length + 1);

        var room = Math.Max(0, max - title.Length - richCost - (links is null ? 0 : links.Length + 1));

        var body = string.IsNullOrWhiteSpace(content.Body) ? null : content.Body.Trim();
        var lines = content.Lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();

        // Each part costs its own length and the newline before it.
        var bodyCost = body is null ? 0 : Escape(body).Length + 1;
        var linesCost = lines.Sum(l => Escape(l).Length + 1);

        var parts = new List<string>();
        if (bodyCost + linesCost <= room)
        {
            if (body is not null) parts.Add(Escape(body));
            parts.AddRange(lines.Select(Escape));
        }
        else if (body is not null && room - linesCost - 1 >= MinCut)
        {
            // The body gives way first.
            parts.Add(Cut(body, room - linesCost - 1));
            parts.AddRange(lines.Select(Escape));
        }
        else
        {
            // The body is gone, and the lines give way from the last.
            var left = room;
            foreach (var line in lines)
            {
                var escaped = Escape(line);
                if (escaped.Length + 1 <= left)
                {
                    parts.Add(escaped);
                    left -= escaped.Length + 1;
                    continue;
                }

                if (left - 1 >= MinCut) parts.Add(Cut(line, left - 1));
                break;
            }
        }

        IEnumerable<string> all = [title, .. parts, .. rich, links ?? ""];

        return string.Join('\n', all.Where(p => p.Length > 0));
    }

    /// <summary>
    /// The message as Slack blocks: its text in a section, then one row of buttons. A button's
    /// label is plain text, so nothing in it mentions, links or breaks the message.
    /// </summary>
    internal static string Blocks(ChatMessageContent content)
    {
        var buttons = content.Actions!.Select(a =>
        {
            var button = new Dictionary<string, object>
            {
                ["type"] = "button",
                ["text"] = new Dictionary<string, object>
                {
                    ["type"] = "plain_text",
                    ["text"] = CutPlain(a.Label, MaxButtonLabelLength),
                    ["emoji"] = false,
                },
                ["action_id"] = a.Id,
            };
            if (a.Primary) button["style"] = "primary";
            // A button that opens an address: Slack still sends the press over the socket, which is
            // acknowledged and ignored.
            if (a.Url is { } url && IsSafeUrl(url)) button["url"] = url;
            return button;
        }).ToList();

        return JsonSerializer.Serialize(new object[]
        {
            Section(content),
            new Dictionary<string, object> { ["type"] = "actions", ["elements"] = buttons },
        });
    }

    /// <summary>The block that shows a message's words: one section of mrkdwn, cut to what a block may hold.</summary>
    internal static Dictionary<string, object> Section(ChatMessageContent content) => new()
    {
        ["type"] = "section",
        ["text"] = new Dictionary<string, object> { ["type"] = "mrkdwn", ["text"] = Format(content, MaxBlockTextLength) },
    };

    /// <summary>
    /// A label on one line, at most <paramref name="max"/> characters, ending in an ellipsis when
    /// cut. Not escaped: it goes in as plain text. Cut between runes, so no pair is broken.
    /// </summary>
    private static string CutPlain(string text, int max)
    {
        var line = OneLine(text);
        if (line.Length <= max) return line;

        var cut = new StringBuilder();
        foreach (var rune in line.EnumerateRunes())
        {
            if (cut.Length + rune.Utf16SequenceLength > max - Ellipsis.Length) break;
            cut.Append(rune.ToString());
        }

        return cut.Append(Ellipsis).ToString();
    }

    /// <summary>
    /// The title as Slack text, at most <paramref name="max"/> characters, with the first place the
    /// link's label appears shown as the link. Escaped as any title is. A link with no URL, an unsafe
    /// URL, a label the title does not hold, or one the cut would reach shows the title as plain text.
    /// </summary>
    private static string TitleText(string title, ChatLink? link, int max)
    {
        var line = OneLine(title);
        if (link is not { Url: { } url } || !IsSafeUrl(url) || string.IsNullOrWhiteSpace(link.Label))
            return Cut(line, max);

        var label = OneLine(link.Label);
        var at = line.IndexOf(label, StringComparison.Ordinal);
        if (at < 0) return Cut(line, max);

        var before = Escape(line[..at]);
        var linked = $"<{url}|{Escape(label)}>";
        var after = line[(at + label.Length)..];

        var left = max - before.Length - linked.Length;
        if (left < 0) return Cut(line, max);

        var rest = Escape(after).Length <= left ? Escape(after) : (left - 1 >= MinCut ? Cut(after, left) : "");
        return before + linked + rest;
    }

    /// <summary>
    /// The rich lines as Slack text: the lines that stand in for buttons, where there are none, then
    /// the message's own. Each span is escaped as any ticket text is, so none can mention or link.
    /// </summary>
    private static List<string> RichLines(ChatMessageContent content)
    {
        var lines = new List<IReadOnlyList<ChatSpan>>();
        if (content.Actions is not { Count: > 0 } && content.InPlaceOfActions is { } stand) lines.AddRange(stand);
        if (content.Rich is { } own) lines.AddRange(own);

        return lines
            .Select(spans => string.Concat(spans.Select(SpanText)))
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();
    }

    private static string SpanText(ChatSpan span)
    {
        // The only place a tag is written. Escape never emits one, so text can tag nobody.
        if (span.MemberId is { } member && IsMemberId(member)) return $"<@{member}>";

        // Line breaks become spaces, but the spaces at the ends stay: they part this span from the next.
        var raw = span.Text.Length > MaxSpanLength ? span.Text[..MaxSpanLength] + Ellipsis : span.Text;
        var text = Escape(raw.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' '));
        if (text.Trim().Length == 0) return text;
        if (span.Url is { } url && IsSafeUrl(url)) text = $"<{url}|{text}>";
        if (span.Italic) text = $"_{text}_";
        if (span.Bold) text = $"*{text}*";
        return text;
    }

    private static readonly System.Text.RegularExpressions.Regex MemberId =
        new(@"^[UW][A-Z0-9]{2,31}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="id"/> has the shape of a Slack member id.</summary>
    internal static bool IsMemberId(string id) => MemberId.IsMatch(id);

    /// <summary>The longest a span's own text runs before it is cut.</summary>
    private const int MaxSpanLength = 600;

    /// <summary>A cut shorter than this is not worth showing.</summary>
    private const int MinCut = 20;

    private static string? LinksLine(IReadOnlyList<ChatLink> links)
    {
        var shown = links
            .Where(l => !string.IsNullOrWhiteSpace(l.Label))
            .Select(l => l.Url is { } url && IsSafeUrl(url)
                ? $"<{url}|{Cut(OneLine(l.Label), 80)}>"
                : Cut(OneLine(l.Label), 80))
            .ToList();

        return shown.Count == 0 ? null : string.Join(" · ", shown);
    }

    // A URL here is Hatch's own, but one with a character that ends a Slack link early would turn the rest into text.
    private static bool IsSafeUrl(string url) =>
        url.Length > 0 && !url.Any(c => c is '<' or '>' or '|' || char.IsWhiteSpace(c));

    private static string OneLine(string text) =>
        text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();

    /// <summary>Slack's three characters, the ampersand first so the entities are not escaped again.</summary>
    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>
    /// The text escaped, at most <paramref name="max"/> characters long,
    /// ending in an ellipsis when it was cut. Measured after escaping and cut
    /// between characters, so no entity is split and no pair is broken.
    /// </summary>
    private static string Cut(string text, int max)
    {
        var whole = Escape(text);
        if (whole.Length <= max) return whole;

        var cut = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var piece = Escape(rune.ToString());
            if (cut.Length + piece.Length > max - Ellipsis.Length) break;
            cut.Append(piece);
        }

        return cut.Append(Ellipsis).ToString();
    }

    private string Unreachable(string why)
    {
        logger.LogWarning("{Why}", why);
        return TransportSentence;
    }

    private static string RefusalSentenceFor(string code, string fallbackPrefix) =>
        Refusals.TryGetValue(code, out var sentence) ? sentence : $"{fallbackPrefix}: {code}";

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    private static bool Bool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
