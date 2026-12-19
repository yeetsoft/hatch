using Hatch.Api.Services.Chat;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A chat provider that answers from a table of token to workspace, so nothing
/// that uses it calls a chat service. Any other token is refused with a fixed
/// sentence that does not echo it. The tokens are the shape of a real bot token
/// and name nobody, so a browser case can type them.
/// </summary>
internal sealed class FakeChatProvider : IChatProvider
{
    public const string AcmeToken = "xoxb-1111-acmeSecretPart";
    public const string AcmeNewToken = "xoxb-2222-acmeReplacementPart";
    public const string GlobexToken = "xoxb-3333-globexSecretPart";
    public const string InitechToken = "xoxb-4444-initechSecretPart";
    public const string RefusedToken = "xoxb-9999-refusedSecretPart";

    public const string AcmeAppToken = "xapp-1-A1111-1111-acmeAppSecretPart";
    public const string AcmeNewAppToken = "xapp-1-A1111-2222-acmeNewAppSecretPart";
    public const string GlobexAppToken = "xapp-1-A3333-3333-globexAppSecretPart";
    public const string InitechAppToken = "xapp-1-A4444-4444-initechAppSecretPart";
    public const string RefusedAppToken = "xapp-1-A9999-9999-refusedAppSecretPart";

    public const string AppRefusalSentence = "the fake refused that app-level token";
    public const string RefusalSentence = "the fake refused that token";
    public const string ManifestText =
        "{\"display_information\":{\"name\":\"Quacker\"},\"oauth_config\":{\"scopes\":{\"bot\":[\"app_mentions:read\"]}},\"settings\":{\"event_subscriptions\":{\"bot_events\":[\"app_mention\"]}}}";

    public Dictionary<string, (string Id, string Name)> Workspaces { get; } = new()
    {
        [AcmeToken] = ("TACME", "Acme"),
        [AcmeNewToken] = ("TACME", "Acme"),
        [GlobexToken] = ("TGLOBEX", "Globex"),
        [InitechToken] = ("TINITECH", "Initech"),
    };

    /// <summary>The app-level tokens the fake accepts.</summary>
    public HashSet<string> AppTokens { get; } = [AcmeAppToken, AcmeNewAppToken, GlobexAppToken, InitechAppToken];

    /// <summary>Every app-level token checked, in order, whatever the answer.</summary>
    public List<string> AppChecks { get; } = [];

    /// <summary>Every channel a token can see, keyed by the token. A token with no entry sees none.</summary>
    public Dictionary<string, List<ChatChannel>> Channels { get; } = new();

    /// <summary>A sentence to refuse a channel id with, instead of posting to it.</summary>
    public Dictionary<string, string> PostRefusals { get; } = new();

    /// <summary>Every message posted, in order.</summary>
    public List<(string Token, string ChannelId, string Text)> Posts { get; } = [];

    /// <summary>Every post and edit, in order, whatever the script answered.</summary>
    public List<SendCall> Sends { get; } = [];

    /// <summary>
    /// Answers each post or edit; may throw. Unset, a post is sent under a new
    /// id (<c>ts-1</c>, <c>ts-2</c>...) and an edit is sent under its own.
    /// </summary>
    public Func<SendCall, ChatSendResult>? Script { get; set; }

    /// <summary>Every member a token can list, keyed by the token. A token with no entry lists none.</summary>
    public Dictionary<string, List<ChatMember>> Members { get; } = new();

    /// <summary>Per token, the member each email belongs to. An email with no entry has no member.</summary>
    public Dictionary<string, Dictionary<string, ChatMember>> Emails { get; } = new();

    /// <summary>A sentence to refuse a token's member list and email lookups with.</summary>
    public Dictionary<string, string> MemberRefusals { get; } = new();

    /// <summary>A sentence to refuse opening a direct message to a member id with.</summary>
    public Dictionary<string, string> OpenRefusals { get; } = new();

    /// <summary>Every email looked up, in order.</summary>
    public List<(string Token, string Email)> Lookups { get; } = [];

    /// <summary>How many times the member list was read.</summary>
    public int MemberListReads { get; private set; }

    /// <summary>Every direct message opened, in order, whatever the answer.</summary>
    public List<(string Token, string MemberId)> Opens { get; } = [];

    private int posted;

    public int Checks { get; private set; }

    public string Name => "fake";

    public string Manifest() => ManifestText;

    /// <summary>What each token's app lacks; a token not listed here lacks nothing.</summary>
    public Dictionary<string, IReadOnlyList<ChatManifestAddition>> ManifestChanges { get; } = [];

    public Task<ChatManifestChanges> ReadManifestChangesAsync(string token, CancellationToken ct) =>
        Task.FromResult(Workspaces.ContainsKey(token)
            ? ChatManifestChanges.Of(ManifestChanges.GetValueOrDefault(token, []))
            : ChatManifestChanges.Refused(RefusalSentence));

    public Task<ChatTokenCheck> CheckTokenAsync(string token, CancellationToken ct)
    {
        Checks++;

        return Task.FromResult(Workspaces.TryGetValue(token, out var w)
            ? ChatTokenCheck.Workspace(w.Id, w.Name)
            : ChatTokenCheck.Refused(RefusalSentence));
    }

    public Task<ChatAppTokenCheck> CheckAppTokenAsync(string appToken, CancellationToken ct)
    {
        AppChecks.Add(appToken);

        return Task.FromResult(appToken.StartsWith("xapp-", StringComparison.Ordinal) && AppTokens.Contains(appToken)
            ? ChatAppTokenCheck.Accepted()
            : ChatAppTokenCheck.Refused(AppRefusalSentence));
    }

    public Task<ChatChannelList> ListChannelsAsync(string token, CancellationToken ct) =>
        Task.FromResult(Workspaces.ContainsKey(token)
            ? ChatChannelList.Of(Channels.GetValueOrDefault(token, []))
            : ChatChannelList.Refused(RefusalSentence));

    public Task<ChatMemberFound> FindMemberByEmailAsync(string token, string email, CancellationToken ct)
    {
        Lookups.Add((token, email));

        if (MemberRefusals.TryGetValue(token, out var refusal)) return Task.FromResult(ChatMemberFound.Refused(refusal));

        return Task.FromResult(ChatMemberFound.Of(
            Emails.TryGetValue(token, out var table) && table.TryGetValue(email, out var member) ? member : null));
    }

    public Task<ChatMemberList> ListMembersAsync(string token, CancellationToken ct)
    {
        MemberListReads++;

        if (MemberRefusals.TryGetValue(token, out var refusal)) return Task.FromResult(ChatMemberList.Refused(refusal));

        return Task.FromResult(ChatMemberList.Of(Members.GetValueOrDefault(token, [])));
    }

    public Task<ChatConversationOpened> OpenDirectMessageAsync(string token, string memberId, CancellationToken ct)
    {
        Opens.Add((token, memberId));

        return Task.FromResult(OpenRefusals.TryGetValue(memberId, out var refusal)
            ? ChatConversationOpened.Refused(refusal)
            : ChatConversationOpened.Of($"D-{memberId}"));
    }

    public Task<ChatPostResult> PostMessageAsync(string token, string channelId, string text, CancellationToken ct)
    {
        Posts.Add((token, channelId, text));

        return Task.FromResult(PostRefusals.TryGetValue(channelId, out var refusal)
            ? ChatPostResult.Refused(refusal)
            : ChatPostResult.Delivered());
    }

    public Task<ChatSendResult> PostAsync(string token, string channelId, ChatMessageContent content, CancellationToken ct) =>
        Send(new SendCall("post", token, channelId, null, content));

    public Task<ChatSendResult> UpdateAsync(string token, string channelId, string messageId, ChatMessageContent content, CancellationToken ct) =>
        Send(new SendCall("update", token, channelId, messageId, content));

    /// <summary>Every file uploaded, in order, whatever the script answered.</summary>
    public List<UploadCall> Uploads { get; } = [];

    /// <summary>Answers each upload; may throw. Unset, a file is taken.</summary>
    public Func<UploadCall, ChatSendResult>? UploadScript { get; set; }

    public Task<ChatSendResult> UploadFileAsync(string token, string channelId, string fileName, byte[] bytes, CancellationToken ct)
    {
        var call = new UploadCall(token, channelId, fileName, bytes.ToArray());
        Uploads.Add(call);

        return Task.FromResult(UploadScript?.Invoke(call) ?? ChatSendResult.Sent($"F-{Uploads.Count}"));
    }

    /// <summary>Every reply to a button press, in order, whatever the script answered.</summary>
    public List<(string Url, ChatMessageContent Content)> Replies { get; } = [];

    /// <summary>Answers each reply; may throw. Unset, a reply is sent.</summary>
    public Func<string, ChatMessageContent, ChatSendResult>? ReplyScript { get; set; }

    /// <summary>Whether each of <see cref="Replies"/> asked to take the place of the message pressed, in the same order.</summary>
    public List<bool> ReplaceOriginals { get; } = [];

    public Task<ChatSendResult> ReplyAsync(
        string replyUrl, ChatMessageContent content, CancellationToken ct, bool replaceOriginal = false)
    {
        Replies.Add((replyUrl, content));
        ReplaceOriginals.Add(replaceOriginal);

        return Task.FromResult(ReplyScript?.Invoke(replyUrl, content) ?? ChatSendResult.Sent(null));
    }

    /// <summary>What <see cref="ListenAsync"/> does for an app-level token. A token with no script calls <c>opened</c> and waits to be cancelled.</summary>
    public Dictionary<string, ListenScript> Listens { get; } = new();

    /// <summary>
    /// What the next listens with a token do, one script each, ahead of <see cref="Listens"/>:
    /// a script that refuses, then one that stays open.
    /// </summary>
    public Dictionary<string, Queue<ListenScript>> ListenQueues { get; } = new();

    /// <summary>Every app-level token listened with, in order.</summary>
    public List<string> ListenCalls { get; } = [];

    private int listening;

    /// <summary>How many listens are running now: begun and not yet returned.</summary>
    public int Listening => Volatile.Read(ref listening);

    public async Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, CancellationToken ct)
    {
        ListenScript script;
        lock (ListenCalls)
        {
            ListenCalls.Add(appToken);
            script = ListenQueues.TryGetValue(appToken, out var queue) && queue.Count > 0
                ? queue.Dequeue()
                : Listens.GetValueOrDefault(appToken) ?? new ListenScript();
        }

        Interlocked.Increment(ref listening);
        try
        {
            if (script.CallOpened) await opened(ct);
            foreach (var press in script.Presses) pressed(press);
            if (script.End is { } end) return end;

            // A listener that does not heed its token: the case a stop has to give up on.
            if (script.IgnoresCancellation) await new TaskCompletionSource().Task;

            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.Decrement(ref listening);
        }

        return ChatListenEnd.Stopped();
    }

    public async Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        CancellationToken ct)
    {
        var script = ListenQueues.TryGetValue(appToken, out var queue) && queue.Count > 0 ? queue.Peek() : Listens.GetValueOrDefault(appToken);
        foreach (var mention in script?.Mentions ?? []) mentioned(mention);

        return await ListenAsync(appToken, opened, pressed, ct);
    }

    public async Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, CancellationToken ct)
    {
        var script = ListenQueues.TryGetValue(appToken, out var queue) && queue.Count > 0 ? queue.Peek() : Listens.GetValueOrDefault(appToken);
        foreach (var message in script?.Messages ?? []) messaged(message);

        return await ListenAsync(appToken, opened, pressed, mentioned, ct);
    }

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
        // Kept live, not just read once: a test can call it while the connection is open, to push a
        // reaction after a setting changed and see which value the caller's own closure reads now.
        ReactedCallbacks[appToken] = reacted;
        MessagedCallbacks[appToken] = messaged;
        MentionedCallbacks[appToken] = mentioned;

        var script = ListenQueues.TryGetValue(appToken, out var queue) && queue.Count > 0 ? queue.Peek() : Listens.GetValueOrDefault(appToken);
        foreach (var reaction in script?.Reactions ?? []) reacted(reaction);
        foreach (var changed in script?.ChannelEvents ?? []) channelChanged(changed);
        foreach (var command in script?.Commands ?? []) commanded(command);
        foreach (var link in script?.Links ?? []) linked(link);

        return await ListenAsync(appToken, opened, pressed, mentioned, messaged, ct);
    }

    /// <summary>The <c>reacted</c> callback given to the listen running now for each token, so a test can push a reaction while the connection is open.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, Action<ChatReactionAdded>> ReactedCallbacks { get; } = new();

    /// <summary>The <c>messaged</c> callback given to the listen running now for each token, as <see cref="ReactedCallbacks"/>.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, Action<ChatMessagePosted>> MessagedCallbacks { get; } = new();

    /// <summary>The <c>mentioned</c> callback given to the listen running now for each token, as <see cref="ReactedCallbacks"/>.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, Action<ChatMention>> MentionedCallbacks { get; } = new();

    /// <summary>Every join asked for, in order, whatever the script answered.</summary>
    public List<(string Token, string ChannelId)> Joins { get; } = [];

    /// <summary>Answers each join, by channel id. Unset, the channel is joined.</summary>
    public Func<string, ChatSendResult>? JoinScript { get; set; }

    public Task<ChatSendResult> JoinChannelAsync(string token, string channelId, CancellationToken ct)
    {
        lock (Joins) Joins.Add((token, channelId));
        return Task.FromResult(JoinScript?.Invoke(channelId) ?? ChatSendResult.Sent(null));
    }

    /// <summary>Every reply in a thread, in order, whatever the script answered.</summary>
    public List<(string Token, string ChannelId, string ThreadId, ChatMessageContent Content)> ThreadPosts { get; } = [];

    /// <summary>Answers each reply in a thread. Unset, it is sent.</summary>
    public Func<ChatMessageContent, ChatSendResult>? ThreadScript { get; set; }

    public Task<ChatSendResult> PostInThreadAsync(
        string token, string channelId, string threadId, ChatMessageContent content, CancellationToken ct)
    {
        ThreadPosts.Add((token, channelId, threadId, content));
        return Task.FromResult(ThreadScript?.Invoke(content) ?? ChatSendResult.Sent($"ts-thread-{ThreadPosts.Count}"));
    }

    /// <summary>Every reaction put on a message, in order.</summary>
    public List<(string Token, string ChannelId, string MessageId, string Name)> Reactions { get; } = [];

    /// <summary>Every call to draw cards under links, in order: the token, the message and the cards by address.</summary>
    public List<(string Token, string ChannelId, string MessageId, IReadOnlyDictionary<string, ChatMessageContent> Cards)> Unfurls { get; } = [];

    /// <summary>What drawing cards under links comes to. Unset, they are drawn.</summary>
    public ChatUnfurlOutcome UnfurlOutcome { get; set; } = ChatUnfurlOutcome.Drawn;

    public Task<ChatUnfurlOutcome> UnfurlAsync(
        string token, string channelId, string messageId, IReadOnlyDictionary<string, ChatMessageContent> cards, CancellationToken ct)
    {
        Unfurls.Add((token, channelId, messageId, cards));
        return Task.FromResult(UnfurlOutcome);
    }

    /// <summary>What a reaction by this name comes to. Unset, every one is done.</summary>
    public Func<string, ChatReactOutcome>? ReactScript { get; set; }

    public Task<ChatReactOutcome> ReactAsync(string token, string channelId, string messageId, string name, CancellationToken ct)
    {
        Reactions.Add((token, channelId, messageId, name));
        return Task.FromResult(ReactScript?.Invoke(name) ?? ChatReactOutcome.Done);
    }

    /// <summary>Every reaction taken off a message, in order.</summary>
    public List<(string Token, string ChannelId, string MessageId, string Name)> Unreactions { get; } = [];

    /// <summary>What taking a reaction by this name off comes to. Unset, every one is done.</summary>
    public Func<string, ChatReactOutcome>? UnreactScript { get; set; }

    public Task<ChatReactOutcome> UnreactAsync(string token, string channelId, string messageId, string name, CancellationToken ct)
    {
        Unreactions.Add((token, channelId, messageId, name));
        return Task.FromResult(UnreactScript?.Invoke(name) ?? ChatReactOutcome.Done);
    }

    /// <summary>Every member looked up by id, in order.</summary>
    public List<(string Token, string MemberId)> MemberLookups { get; } = [];

    /// <summary>
    /// Runs before a thread, member, channel or permalink read is answered, with which of
    /// <c>thread</c>, <c>member</c>, <c>channel</c> or <c>permalink</c> it is and the call's token.
    /// A token it leaves cancelled cancels the read.
    /// </summary>
    public Action<string, CancellationToken>? Lookup { get; set; }

    private void Asked(string call, CancellationToken ct)
    {
        Lookup?.Invoke(call, ct);
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>A member by id is found in <see cref="Members"/>, under the token.</summary>
    public Task<ChatMemberFound> FindMemberAsync(string token, string memberId, CancellationToken ct)
    {
        MemberLookups.Add((token, memberId));
        Asked("member", ct);

        if (MemberRefusals.TryGetValue(token, out var refusal)) return Task.FromResult(ChatMemberFound.Refused(refusal));

        return Task.FromResult(ChatMemberFound.Of(Members.GetValueOrDefault(token, []).FirstOrDefault(m => m.Id == memberId)));
    }

    /// <summary>Each channel looked up by id, in order.</summary>
    public List<(string Token, string ChannelId)> ChannelLookups { get; } = [];

    /// <summary>A channel by id is found in <see cref="Channels"/>, under the token.</summary>
    public Task<ChatChannelFound> FindChannelAsync(string token, string channelId, CancellationToken ct)
    {
        ChannelLookups.Add((token, channelId));
        Asked("channel", ct);
        return Task.FromResult(ChatChannelFound.Of(Channels.GetValueOrDefault(token, []).FirstOrDefault(c => c.Id == channelId)));
    }

    /// <summary>The thread a read answers with, keyed <c>channel:thread</c>. An unscripted thread has no messages.</summary>
    public Dictionary<string, ChatThreadRead> Threads { get; } = new();

    /// <summary>The address of a message, keyed <c>channel:message</c>. An unscripted message has none.</summary>
    public Dictionary<string, string> Permalinks { get; } = new();

    /// <summary>Every thread read, in order.</summary>
    public List<(string Token, string ChannelId, string ThreadId, string BeforeMessageId, string? AppMemberId)> ThreadReads { get; } = [];

    public Task<ChatThreadRead> ReadThreadAsync(
        string token, string channelId, string threadId, string beforeMessageId, string? appMemberId, CancellationToken ct)
    {
        ThreadReads.Add((token, channelId, threadId, beforeMessageId, appMemberId));
        Asked("thread", ct);
        return Task.FromResult(Threads.GetValueOrDefault($"{channelId}:{threadId}") ?? ChatThreadRead.Of(null, []));
    }

    /// <summary>The message a read answers with, keyed <c>channel:message</c>. An unscripted message is refused.</summary>
    public Dictionary<string, ChatMessageRead> MessagesByKey { get; } = new();

    /// <summary>Every message read, in order.</summary>
    public List<(string Token, string ChannelId, string MessageId, string? AppMemberId)> MessageReads { get; } = [];

    public Task<ChatMessageRead> ReadMessageAsync(string token, string channelId, string messageId, string? appMemberId, CancellationToken ct)
    {
        MessageReads.Add((token, channelId, messageId, appMemberId));
        Asked("message", ct);
        return Task.FromResult(MessagesByKey.GetValueOrDefault($"{channelId}:{messageId}") ?? ChatMessageRead.Refused("the fake has no script for that message"));
    }

    public Task<ChatPermalinkFound> GetPermalinkAsync(string token, string channelId, string messageId, CancellationToken ct)
    {
        Asked("permalink", ct);
        return Task.FromResult(new ChatPermalinkFound(Permalinks.GetValueOrDefault($"{channelId}:{messageId}"), null));
    }

    /// <summary>The bytes of each file that can be downloaded, by its address. Any other is refused.</summary>
    public Dictionary<string, byte[]> Files { get; } = new();

    /// <summary>Every address downloaded, in order, whatever the answer.</summary>
    public List<string> Downloads { get; } = [];

    /// <summary>Runs before each download is answered; may throw.</summary>
    public Action<string>? DownloadScript { get; set; }

    public Task<ChatFileDownload> DownloadFileAsync(string token, string url, CancellationToken ct)
    {
        Downloads.Add(url);
        DownloadScript?.Invoke(url);

        return Task.FromResult(Files.TryGetValue(url, out var bytes)
            ? ChatFileDownload.Of(bytes)
            : ChatFileDownload.Refused("the fake refused that file"));
    }

    private Task<ChatSendResult> Send(SendCall call)
    {
        Sends.Add(call);

        if (Script is not null) return Task.FromResult(Script(call));

        return Task.FromResult(ChatSendResult.Sent(call.MessageId ?? $"ts-{++posted}"));
    }
}

/// <summary>One post (no message id) or edit (the id it edits), as the provider was asked.</summary>
internal sealed record SendCall(string Kind, string Token, string ChannelId, string? MessageId, ChatMessageContent Content);

/// <summary>One file upload, as the provider was asked.</summary>
internal sealed record UploadCall(string Token, string ChannelId, string FileName, byte[] Bytes);

/// <summary>What the fake listener does: whether it says it opened, which presses it reports, and how it ends (null: it waits to be cancelled).</summary>
internal sealed class ListenScript
{
    public bool CallOpened { get; init; } = true;

    public IReadOnlyList<ChatPress> Presses { get; init; } = [];

    /// <summary>The mentions reported, before the presses.</summary>
    public IReadOnlyList<ChatMention> Mentions { get; init; } = [];

    /// <summary>The thread replies reported, before the mentions.</summary>
    public IReadOnlyList<ChatMessagePosted> Messages { get; init; } = [];

    /// <summary>The reactions reported, before the thread replies.</summary>
    public IReadOnlyList<ChatReactionAdded> Reactions { get; init; } = [];

    /// <summary>The slash commands reported, after the channel changes.</summary>
    public IReadOnlyList<ChatCommand> Commands { get; init; } = [];

    /// <summary>Links to tickets pasted into a message, each delivered as the service would.</summary>
    public IReadOnlyList<ChatLinkShared> Links { get; init; } = [];

    /// <summary>The channel changes reported, before the thread replies.</summary>
    public IReadOnlyList<ChatChannelEvent> ChannelEvents { get; init; } = [];

    public ChatListenEnd? End { get; init; }

    /// <summary>With no <see cref="End"/>, wait for ever and let cancellation go by.</summary>
    public bool IgnoresCancellation { get; init; }
}
