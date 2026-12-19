namespace Hatch.Api.Services.Chat;

/// <summary>
/// What Hatch needs from a chat service to connect a workspace: the app
/// manifest an admin pastes in, and a way to ask whether a token is good. The
/// controller knows nothing of any one service; the class that does is the
/// only place that names it.
/// </summary>
public interface IChatProvider
{
    /// <summary>The value stored in <c>ChatWorkspaces.Provider</c>.</summary>
    string Name { get; }

    /// <summary>The app manifest, as the JSON text to paste into the service's own screen.</summary>
    string Manifest();

    /// <summary>
    /// The lines of <see cref="Manifest"/> the token's app lacks, so an existing app is upgraded by
    /// adding them rather than by replacing its manifest. Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatManifestChanges> ReadManifestChangesAsync(string token, CancellationToken ct) =>
        Task.FromResult(ChatManifestChanges.Refused("this chat service cannot say what its app lacks"));

    /// <summary>
    /// Asks the service who the token belongs to. Never throws for a refusal or
    /// an unreachable service, and never puts the token in what it returns.
    /// </summary>
    Task<ChatTokenCheck> CheckTokenAsync(string token, CancellationToken ct);

    /// <summary>
    /// Asks the service whether an app-level token is good. The shape check is
    /// here, so a token of the wrong kind is refused without being sent. Fail-soft
    /// like <see cref="CheckTokenAsync"/>; the token, and any address the service
    /// answers with, is never in what it returns.
    /// </summary>
    Task<ChatAppTokenCheck> CheckAppTokenAsync(string appToken, CancellationToken ct);

    /// <summary>
    /// Every channel the token can see, archived ones excluded. Fail-soft like
    /// <see cref="CheckTokenAsync"/>: never throws for a refusal, a throttle or
    /// a dead network.
    /// </summary>
    Task<ChatChannelList> ListChannelsAsync(string token, CancellationToken ct);

    /// <summary>
    /// The member whose email is this one, or a null member when there is none
    /// (or the member is deactivated). A refusal is a sentence, not a missing
    /// member. Fail-soft like <see cref="CheckTokenAsync"/>; the email is never
    /// in what it returns, a URL or a log line.
    /// </summary>
    Task<ChatMemberFound> FindMemberByEmailAsync(string token, string email, CancellationToken ct);

    /// <summary>
    /// Every member a message could go to: deactivated members, bots and the
    /// service's own assistant are left out, and no email is returned. Fail-soft
    /// like <see cref="CheckTokenAsync"/>; a throttle stops the read and says how
    /// long it asked for, with no retry.
    /// </summary>
    Task<ChatMemberList> ListMembersAsync(string token, CancellationToken ct);

    /// <summary>
    /// Opens (or finds) the direct message conversation with a member and
    /// returns its id. Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatConversationOpened> OpenDirectMessageAsync(string token, string memberId, CancellationToken ct);

    /// <summary>
    /// Posts one message to a channel. Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatPostResult> PostMessageAsync(string token, string channelId, string text, CancellationToken ct);

    /// <summary>
    /// Posts a message to a channel, formatted the service's own way. Never
    /// throws, and never puts the token in what it returns.
    /// </summary>
    Task<ChatSendResult> PostAsync(string token, string channelId, ChatMessageContent content, CancellationToken ct);

    /// <summary>
    /// Edits a message already posted, in place. Never throws, and never puts
    /// the token in what it returns.
    /// </summary>
    Task<ChatSendResult> UpdateAsync(string token, string channelId, string messageId, ChatMessageContent content, CancellationToken ct);

    /// <summary>
    /// Posts a file to a channel, on its own: in no thread and with no words.
    /// Never throws, and never puts the token, or an address the service gives
    /// for the upload, in a log line or in what it returns.
    /// <see cref="ChatSendOutcome.WorkspaceRefused"/> is never answered: a
    /// refused file says nothing about whether messages go.
    /// </summary>
    Task<ChatSendResult> UploadFileAsync(string token, string channelId, string fileName, byte[] bytes, CancellationToken ct);

    /// <summary>
    /// Answers one button press, in a reply only the presser sees, at the address
    /// the service gave for that press. The address is the credential, so there is
    /// no token. Never throws, and never puts the address in a log line or in what
    /// it returns. A reply that cannot be sent is dropped: the caller does not retry.
    /// </summary>
    /// <remarks>
    /// With <paramref name="replaceOriginal"/> the reply takes the place of the message the press was
    /// made on, instead of standing beside it.
    /// </remarks>
    Task<ChatSendResult> ReplyAsync(
        string replyUrl, ChatMessageContent content, CancellationToken ct, bool replaceOriginal = false);

    /// <summary>
    /// Opens the service's live connection with an app-level token and listens
    /// until it ends: <paramref name="opened"/> is awaited once the service says
    /// the connection is ready, and <paramref name="pressed"/> is called, and
    /// returns at once, for each button press. Every message the service sends is
    /// acknowledged before anything else is done with it. Never throws; both
    /// callbacks may, and a throw from one does not end the listening. The
    /// token, the connection address and a press's reply address are never in a
    /// log line, an exception or what it returns.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, CancellationToken ct);

    /// <summary>
    /// <see cref="ListenAsync(string, Func{CancellationToken, Task}, Action{ChatPress}, CancellationToken)"/>,
    /// with <paramref name="mentioned"/> called, and returning at once, each time somebody mentions the
    /// app in a message. A service that cannot hear mentions listens for presses alone.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, ct);

    /// <summary>
    /// <see cref="ListenAsync(string, Func{CancellationToken, Task}, Action{ChatPress}, Action{ChatMention}, CancellationToken)"/>,
    /// with <paramref name="messaged"/> called, and returning at once, for each message a person posts that
    /// does not mention the app: a reply in a thread, a message posted to a channel, or a direct message
    /// (in a group one, only a post that does mention it). A service that cannot hear them listens for
    /// the rest alone.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, ct);

    /// <summary>
    /// <see cref="ListenAsync(string, Func{CancellationToken, Task}, Action{ChatPress}, Action{ChatMention}, Action{ChatMessagePosted}, CancellationToken)"/>,
    /// with <paramref name="reacted"/> called, and returning at once, each time somebody adds a
    /// reaction to a message, and with <paramref name="channelChanged"/> called when a public channel is
    /// opened or the app is removed from or added to a channel. A service that cannot hear either listens
    /// for the rest alone.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatReactionAdded> reacted, Action<ChatChannelEvent> channelChanged,
        CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, channelChanged, ct);

    /// <summary>
    /// <see cref="ListenAsync(string, Func{CancellationToken, Task}, Action{ChatPress}, Action{ChatMention}, Action{ChatMessagePosted}, Action{ChatReactionAdded}, Action{ChatChannelEvent}, CancellationToken)"/>,
    /// with <paramref name="commanded"/> called, and returning at once, each time somebody types the
    /// app's slash command. A service with no such command listens for the rest alone.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatReactionAdded> reacted, Action<ChatChannelEvent> channelChanged,
        Action<ChatCommand> commanded, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, reacted, channelChanged, ct);

    /// <summary>
    /// <see cref="ListenAsync(string, Func{CancellationToken, Task}, Action{ChatPress}, Action{ChatMention}, Action{ChatMessagePosted}, Action{ChatReactionAdded}, Action{ChatChannelEvent}, Action{ChatCommand}, CancellationToken)"/>,
    /// with <paramref name="linked"/> called, and returning at once, each time somebody pastes a link to
    /// a ticket on this install into a message. A service that draws no cards listens for the rest alone.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatReactionAdded> reacted, Action<ChatChannelEvent> channelChanged,
        Action<ChatCommand> commanded, Action<ChatLinkShared> linked, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, reacted, channelChanged, commanded, ct);

    /// <summary>
    /// <see cref="ListenAsync(string, Func{CancellationToken, Task}, Action{ChatPress}, Action{ChatMention}, Action{ChatMessagePosted}, CancellationToken)"/>,
    /// with <paramref name="channelChanged"/> called, and returning at once, when a public channel is
    /// opened or the app is removed from or added to a channel. A service that cannot hear channels
    /// listens for the rest alone.
    /// </summary>
    Task<ChatListenEnd> ListenAsync(
        string appToken, Func<CancellationToken, Task> opened, Action<ChatPress> pressed, Action<ChatMention> mentioned,
        Action<ChatMessagePosted> messaged, Action<ChatChannelEvent> channelChanged, CancellationToken ct) =>
        ListenAsync(appToken, opened, pressed, mentioned, messaged, ct);

    /// <summary>
    /// Puts the app in a public channel. Already being in it is done. Never throws, and never puts the
    /// token in what it returns. A throttle, a dead network and a workspace that refuses every join
    /// are told apart from a channel that refuses this one.
    /// </summary>
    Task<ChatSendResult> JoinChannelAsync(string token, string channelId, CancellationToken ct) =>
        Task.FromResult(ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "this chat service cannot join a channel"));

    /// <summary>
    /// Posts a message as a reply in a message's thread. Fail-soft like <see cref="PostAsync"/>.
    /// </summary>
    Task<ChatSendResult> PostInThreadAsync(
        string token, string channelId, string threadId, ChatMessageContent content, CancellationToken ct) =>
        Task.FromResult(ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "this chat service cannot reply in a thread"));

    /// <summary>
    /// Puts a reaction, by its emoji name, on a message somebody else posted. Already there is done.
    /// Returns <see cref="ChatReactOutcome.UnknownName"/> where the service has no emoji by that name,
    /// <see cref="ChatReactOutcome.Refused"/> for any other refusal, and <see cref="ChatReactOutcome.Done"/>
    /// otherwise. Never throws; a refusal is logged, as nothing waits on it.
    /// </summary>
    Task<ChatReactOutcome> ReactAsync(string token, string channelId, string messageId, string name, CancellationToken ct) =>
        Task.FromResult(ChatReactOutcome.Done);

    /// <summary>
    /// Takes a reaction, by its emoji name, off a message, where the token's own app put it: a service
    /// only takes off the caller's own, so somebody else's by the same name stays. Not there is done.
    /// Answers as <see cref="ReactAsync"/> does and never throws.
    /// </summary>
    Task<ChatReactOutcome> UnreactAsync(string token, string channelId, string messageId, string name, CancellationToken ct) =>
        Task.FromResult(ChatReactOutcome.Done);

    /// <summary>
    /// Draws a card under each address in a message somebody else posted, keyed by the address as the
    /// service sent it. Never throws; a refusal is logged. Returns <see cref="ChatUnfurlOutcome.Drawn"/>
    /// when they are drawn (an empty map sends nothing and is drawn), <see cref="ChatUnfurlOutcome.NotShared"/>
    /// when the service never told the app of these links, and <see cref="ChatUnfurlOutcome.Refused"/> for
    /// any other refusal. The card is a snapshot: it is not updated afterwards. A service that cannot draw
    /// cards refuses.
    /// </summary>
    Task<ChatUnfurlOutcome> UnfurlAsync(
        string token, string channelId, string messageId, IReadOnlyDictionary<string, ChatMessageContent> cards, CancellationToken ct) =>
        Task.FromResult(ChatUnfurlOutcome.Refused);

    /// <summary>
    /// The member with this id, or a null member when there is none. Fail-soft like
    /// <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatMemberFound> FindMemberAsync(string token, string memberId, CancellationToken ct) =>
        Task.FromResult(ChatMemberFound.Of(null));

    /// <summary>
    /// The channel with this id, or a null channel when there is none or it has no name, as a
    /// direct message has none. Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatChannelFound> FindChannelAsync(string token, string channelId, CancellationToken ct) =>
        Task.FromResult(ChatChannelFound.Of(null));

    /// <summary>
    /// The thread a message was posted in: its first message, whoever wrote it, and what people replied
    /// before <paramref name="beforeMessageId"/>, oldest first. A program's replies are left out. Text is
    /// plain, as <see cref="ChatMention.Text"/> is, with <paramref name="appMemberId"/>'s mentions taken
    /// out. Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatThreadRead> ReadThreadAsync(
        string token, string channelId, string threadId, string beforeMessageId, string? appMemberId, CancellationToken ct) =>
        Task.FromResult(ChatThreadRead.Of(null, []));

    /// <summary>
    /// One message, by its own id: who wrote it, what it says, the thread it belongs to (its own id
    /// where it starts none), and the names of its own reactions, whoever added them. Text is plain,
    /// as <see cref="ChatMention.Text"/> is, with <paramref name="appMemberId"/>'s mentions taken out.
    /// Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatMessageRead> ReadMessageAsync(
        string token, string channelId, string messageId, string? appMemberId, CancellationToken ct) =>
        Task.FromResult(ChatMessageRead.Refused("this chat service cannot read one message"));

    /// <summary>
    /// The address a person follows to a message, or null when there is none. Fail-soft like
    /// <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatPermalinkFound> GetPermalinkAsync(string token, string channelId, string messageId, CancellationToken ct) =>
        Task.FromResult(new ChatPermalinkFound(null, null));

    /// <summary>
    /// The bytes of a file posted in a thread, from <see cref="ChatThreadFile.Url"/>, never more than
    /// <see cref="AttachmentLimit.MaxBytes"/> of them. The token is sent to the service's own addresses
    /// only. Fail-soft like <see cref="CheckTokenAsync"/>.
    /// </summary>
    Task<ChatFileDownload> DownloadFileAsync(string token, string url, CancellationToken ct) =>
        Task.FromResult(ChatFileDownload.Refused("this chat service cannot read a file"));
}

/// <summary>
/// One message that mentions the app, as the service reported it, in plain text: the app's own
/// mention taken out, markup undone, and each member it mentions written <c>@</c> and their id, with
/// the ids in <see cref="Members"/> so a name can be put in their place.
/// </summary>
/// <param name="MemberId">Who wrote the message.</param>
/// <param name="ChannelId">The channel it is in.</param>
/// <param name="MessageId">The service's id for the message.</param>
/// <param name="ThreadId">The thread the message belongs to: its own id when it starts none.</param>
/// <param name="Text">What it says, the app's mention taken out.</param>
/// <param name="Members">The members the text mentions, by id.</param>
/// <param name="AppMemberId">The app's own member id, or null where the service did not say.</param>
/// <param name="Type">
/// The board type the filing takes whatever the words say, or null to read it from them. A reaction with
/// the workspace's emoji for a type sets it. It is stored with an ask, so a press files the same type.
/// </param>
public record ChatMention(
    string MemberId, string ChannelId, string MessageId, string ThreadId, string Text, IReadOnlyList<string> Members,
    string? AppMemberId = null, string? Type = null)
{
    /// <summary>The ids alone, never the text: a message is somebody's words, not a log's.</summary>
    public override string ToString() =>
        $"ChatMention {{ MemberId = {MemberId}, ChannelId = {ChannelId}, MessageId = {MessageId}, ThreadId = {ThreadId} }}";
}

/// <summary>
/// One message that does not mention the app, as the service reported it, in plain text as a
/// <see cref="ChatMention"/>'s is: a reply in a thread, a message posted to a channel, or a direct message.
/// A group direct message's post is here only where it does mention the app.
/// </summary>
/// <param name="MemberId">Who wrote it.</param>
/// <param name="ChannelId">The channel it is in.</param>
/// <param name="MessageId">The service's id for the message.</param>
/// <param name="ThreadId">
/// The thread it replies in: the id of the message that started it. A message posted to the channel
/// itself has its own <paramref name="MessageId"/> here.
/// </param>
/// <param name="Text">What it says.</param>
/// <param name="Members">The members the text mentions, by id.</param>
/// <param name="ChannelType">The service's word for the kind of conversation, where it sent one.</param>
public record ChatMessagePosted(
    string MemberId, string ChannelId, string MessageId, string ThreadId, string Text, IReadOnlyList<string> Members,
    string? ChannelType = null)
{
    /// <summary>The ids alone, never the text: a message is somebody's words, not a log's.</summary>
    public override string ToString() =>
        $"ChatMessagePosted {{ MemberId = {MemberId}, ChannelId = {ChannelId}, MessageId = {MessageId}, ThreadId = {ThreadId} }}";
}

/// <summary>
/// A thread as the service reported it. <see cref="Parent"/> is null where there is none to show.
/// <see cref="Refusal"/> is a plain sentence where the thread could not be read.
/// </summary>
public record ChatThreadRead(ChatThreadPost? Parent, IReadOnlyList<ChatThreadPost> Replies, string? Refusal)
{
    public static ChatThreadRead Of(ChatThreadPost? parent, IReadOnlyList<ChatThreadPost> replies) => new(parent, replies, null);

    public static ChatThreadRead Refused(string sentence) => new(null, [], sentence);
}

/// <summary>
/// A reaction added to a message, as the service reported it: the app's own reactions, and one added
/// to the app's own message, are left out before this is raised. A skin tone is cut, so <c>+1</c> is
/// the name whether or not one was picked.
/// </summary>
/// <param name="MemberId">Who added the reaction.</param>
/// <param name="ChannelId">The channel the message is in.</param>
/// <param name="MessageId">The service's id for the message it was added to.</param>
/// <param name="Name">The emoji's name, with no colons and no skin tone.</param>
public record ChatReactionAdded(string MemberId, string ChannelId, string MessageId, string Name);

/// <summary>
/// One message, read by its own id, in plain text as <see cref="ChatMention.Text"/> is.
/// <see cref="Refusal"/> is a plain sentence where it could not be read.
/// </summary>
/// <param name="AuthorId">Who wrote it, or empty where no member did.</param>
/// <param name="Text">What it says.</param>
/// <param name="Members">The members the text mentions, by id.</param>
/// <param name="Files">The files posted with it.</param>
/// <param name="ThreadId">The thread it belongs to: its own id where it starts none.</param>
/// <param name="Reactions">The names of its own reactions, with no colons, whoever added them.</param>
public record ChatMessageRead(
    string? AuthorId, string? Text, IReadOnlyList<string> Members, IReadOnlyList<ChatThreadFile> Files,
    string? ThreadId, IReadOnlyList<string> Reactions, string? Refusal)
{
    public static ChatMessageRead Of(
        string authorId, string text, IReadOnlyList<string> members, IReadOnlyList<ChatThreadFile> files,
        string threadId, IReadOnlyList<string> reactions) =>
        new(authorId, text, members, files, threadId, reactions, null);

    public static ChatMessageRead Refused(string sentence) => new(null, null, [], [], null, [], sentence);
}

/// <summary>One message of a thread, in plain text as <see cref="ChatMention.Text"/> is.</summary>
/// <param name="AuthorId">Who wrote it, or empty where no member did.</param>
/// <param name="Text">What it says.</param>
/// <param name="Members">The members the text mentions, by id.</param>
/// <param name="Files">The files posted with it.</param>
public record ChatThreadPost(string AuthorId, string Text, IReadOnlyList<string> Members, IReadOnlyList<ChatThreadFile> Files)
{
    /// <summary>The author alone, never the text or a file: a message is somebody's words, not a log's.</summary>
    public override string ToString() => $"ChatThreadPost {{ AuthorId = {AuthorId} }}";
}

/// <summary>A file posted in a thread. <see cref="Url"/> is where its bytes are read, with the workspace's token.</summary>
public record ChatThreadFile(string Id, string Name, string? MimeType, string Url);

/// <summary>A file's bytes, or a plain sentence where they could not be had. What the bytes are is the reader's to tell.</summary>
public record ChatFileDownload(byte[]? Bytes, string? Refusal)
{
    public static ChatFileDownload Of(byte[] bytes) => new(bytes, null);

    public static ChatFileDownload Refused(string sentence) => new(null, sentence);
}

/// <summary>The address of a message, or why it could not be asked for.</summary>
public record ChatPermalinkFound(string? Url, string? Refusal);

/// <summary>
/// One button press, as the service reported it. <see cref="ReplyUrl"/> is an
/// address the service gave for answering this press only: it is left out of
/// <see cref="ToString"/> so that logging a press never writes it down.
/// </summary>
/// <param name="MemberId">The service's id for the person who pressed.</param>
/// <param name="ChannelId">The channel the message is in.</param>
/// <param name="MessageId">The service's id for the message the button is on.</param>
/// <param name="ActionId">The id the button was given when the message was sent.</param>
/// <param name="Value">The value the button was given, or null when it had none.</param>
/// <param name="ReplyUrl">Where to answer this press. Never log it.</param>
public record ChatPress(string MemberId, string ChannelId, string MessageId, string ActionId, string? Value, string ReplyUrl)
{
    public override string ToString() =>
        $"ChatPress {{ MemberId = {MemberId}, ChannelId = {ChannelId}, MessageId = {MessageId}, ActionId = {ActionId}, Value = {Value} }}";
}

/// <summary>
/// One slash command, as the service reported it: what a person typed after the command's name. It
/// belongs to no message and no thread, and its answer is seen by the person alone, at
/// <see cref="ReplyUrl"/>. <see cref="Text"/> is somebody's words and <see cref="ReplyUrl"/> is a
/// credential, so <see cref="ToString"/> leaves both out.
/// </summary>
/// <param name="MemberId">The service's id for the person who typed it.</param>
/// <param name="ChannelId">The channel they typed it in.</param>
/// <param name="Text">What they typed after the command's name; empty where nothing.</param>
/// <param name="ReplyUrl">Where to answer, for them alone. Never log it.</param>
public record ChatCommand(string MemberId, string ChannelId, string Text, string ReplyUrl)
{
    public override string ToString() => $"ChatCommand {{ MemberId = {MemberId}, ChannelId = {ChannelId} }}";
}

/// <summary>
/// Links to tickets on this install pasted into one message, as the service reported them. Only the
/// addresses that name a ticket are kept, each as it was sent, since a card is drawn under that exact
/// address. No one's words are held.
/// </summary>
/// <param name="ChannelId">The channel the message is in.</param>
/// <param name="MessageId">The message the links are in.</param>
/// <param name="Urls">The addresses, as sent.</param>
/// <param name="ThreadId">The thread a reply to the message would go in: its <c>thread_ts</c>, or its own id outside a thread. Null where the service did not say.</param>
/// <param name="ByApp">True where another app posted the message, and the links were read from it.</param>
public record ChatLinkShared(string ChannelId, string MessageId, IReadOnlyList<string> Urls, string? ThreadId = null, bool ByApp = false)
{
    public override string ToString() => $"ChatLinkShared {{ ChannelId = {ChannelId}, MessageId = {MessageId}, Urls = {Urls.Count}, ByApp = {ByApp} }}";
}

/// <summary>How a listen ended, in the terms the caller acts on.</summary>
public enum ChatListenEndKind
{
    /// <summary>The connection was working and ended: reopen it at once.</summary>
    Reopen,

    /// <summary>It could not be opened, or ended before it was ready: back off. <see cref="ChatListenEnd.RetryAfter"/> is how long a throttle asked for.</summary>
    Refused,

    /// <summary>The service says this app has the connection turned off: keep trying, at the longest wait.</summary>
    LinkDisabled,

    /// <summary>The caller cancelled.</summary>
    Stopped,
}

/// <summary>
/// How a listen ended. <see cref="Sentence"/> is plain, says why, and never
/// holds the token or an address. <see cref="RetryAfter"/> is how long a
/// throttle asked for, or null.
/// </summary>
public record ChatListenEnd(ChatListenEndKind Kind, string? Sentence, TimeSpan? RetryAfter)
{
    public static ChatListenEnd Reopen(string sentence) => new(ChatListenEndKind.Reopen, sentence, null);

    public static ChatListenEnd Refused(string sentence, TimeSpan? retryAfter = null) => new(ChatListenEndKind.Refused, sentence, retryAfter);

    public static ChatListenEnd LinkDisabled(string sentence) => new(ChatListenEndKind.LinkDisabled, sentence, null);

    public static ChatListenEnd Stopped() => new(ChatListenEndKind.Stopped, null, null);
}

/// <summary>
/// The answer to "is this token good": the workspace it belongs to, or one
/// plain sentence saying why not. Exactly one side is set.
/// </summary>
public record ChatTokenCheck(string? WorkspaceId, string? WorkspaceName, string? Refusal)
{
    public static ChatTokenCheck Workspace(string id, string name) => new(id, name, null);

    public static ChatTokenCheck Refused(string sentence) => new(null, null, sentence);

    public bool Accepted => Refusal is null && !string.IsNullOrEmpty(WorkspaceId);
}

/// <summary>
/// The answer to "is this app-level token good": accepted, or one plain
/// sentence saying why not. It carries no connection address.
/// </summary>
public record ChatAppTokenCheck(string? Refusal)
{
    public static ChatAppTokenCheck Accepted() => new((string?)null);

    public static ChatAppTokenCheck Refused(string sentence) => new(sentence);

    public bool IsAccepted => Refusal is null;
}

/// <summary>One channel the token can see.</summary>
public record ChatChannel(string Id, string Name, bool IsPrivate, bool IsMember, bool IsArchived = false);

/// <summary>What happened to a channel, as far as joining it is concerned.</summary>
public enum ChatChannelEventKind
{
    /// <summary>A public channel was created, or came back from the archive.</summary>
    Opened,

    /// <summary>The app was removed from a channel, or left it.</summary>
    AppRemoved,

    /// <summary>The app was added to a channel.</summary>
    AppAdded,
}

/// <summary>One change to a channel, as the service reported it.</summary>
public record ChatChannelEvent(ChatChannelEventKind Kind, string ChannelId);

/// <summary>One channel, by id: a null channel is none, or one with no name. At most one side is set.</summary>
public record ChatChannelFound(ChatChannel? Channel, string? Refusal)
{
    public static ChatChannelFound Of(ChatChannel? channel) => new(channel, null);

    public static ChatChannelFound Refused(string sentence) => new(null, sentence);
}

/// <summary>Every channel, or one plain sentence saying why not. Exactly one side is set.</summary>
public record ChatChannelList(IReadOnlyList<ChatChannel>? Channels, string? Refusal)
{
    public static ChatChannelList Of(IReadOnlyList<ChatChannel> channels) => new(channels, null);

    public static ChatChannelList Refused(string sentence) => new(null, sentence);
}

/// <summary>Lines to add to an app's manifest, at one place in it.</summary>
/// <param name="Path">Where in the manifest they go, as <c>oauth_config.scopes.bot</c>.</param>
/// <param name="Lines">The JSON to add there: items of a list, or members of an object.</param>
public record ChatManifestAddition(string Path, string Lines);

/// <summary>What the app lacks, empty when nothing, or one plain sentence saying why that is not known.</summary>
public record ChatManifestChanges(IReadOnlyList<ChatManifestAddition>? Additions, string? Refusal)
{
    public static ChatManifestChanges Of(IReadOnlyList<ChatManifestAddition> additions) => new(additions, null);

    public static ChatManifestChanges Refused(string sentence) => new(null, sentence);
}

/// <summary>One member of a workspace. Never carries an email.</summary>
/// <param name="Id">The service's own id for the member.</param>
/// <param name="Name">The member's full name, else their handle.</param>
/// <param name="DisplayName">The name they chose to be shown as, or null.</param>
public record ChatMember(string Id, string Name, string? DisplayName);

/// <summary>A member, or none, or one plain sentence saying why the lookup could not be made.</summary>
public record ChatMemberFound(ChatMember? Member, string? Refusal)
{
    public static ChatMemberFound Of(ChatMember? member) => new(member, null);

    public static ChatMemberFound Refused(string sentence) => new(null, sentence);
}

/// <summary>Every member, or one plain sentence saying why not. Exactly one side is set.</summary>
public record ChatMemberList(IReadOnlyList<ChatMember>? Members, string? Refusal)
{
    public static ChatMemberList Of(IReadOnlyList<ChatMember> members) => new(members, null);

    public static ChatMemberList Refused(string sentence) => new(null, sentence);
}

/// <summary>The id of a direct message conversation, or one plain sentence saying why not.</summary>
public record ChatConversationOpened(string? ConversationId, string? Refusal)
{
    public static ChatConversationOpened Of(string id) => new(id, null);

    public static ChatConversationOpened Refused(string sentence) => new(null, sentence);
}

/// <summary>Whether a message was posted, or one plain sentence saying why not.</summary>
public record ChatPostResult(bool Posted, string? Refusal)
{
    public static ChatPostResult Delivered() => new(true, null);

    public static ChatPostResult Refused(string sentence) => new(false, sentence);
}

/// <summary>How a send ended, in the terms the sender acts on.</summary>
public enum ChatSendOutcome
{
    /// <summary>The service took the message.</summary>
    Sent,

    /// <summary>The service asked for a pause. Not the message's fault.</summary>
    Throttled,

    /// <summary>The service could not be reached, or failed on its side.</summary>
    Unreachable,

    /// <summary>The token, or the app's permission, is not accepted: every room in the workspace is affected.</summary>
    WorkspaceRefused,

    /// <summary>This channel, or this message in it, is refused; the workspace is fine.</summary>
    RoomRefused,
}

/// <summary>
/// The answer to a post or an edit. <see cref="MessageId"/> is the service's id
/// for the message when it took one. <see cref="Sentence"/> is plain and never
/// holds the token. <see cref="RetryAfter"/> is how long a throttle asked for,
/// or null when it did not say.
/// </summary>
public record ChatSendResult(ChatSendOutcome Outcome, string? MessageId, string? Sentence, TimeSpan? RetryAfter)
{
    public static ChatSendResult Sent(string? messageId) => new(ChatSendOutcome.Sent, messageId, null, null);

    public static ChatSendResult Throttled(TimeSpan? retryAfter, string sentence) => new(ChatSendOutcome.Throttled, null, sentence, retryAfter);

    public static ChatSendResult Failed(ChatSendOutcome outcome, string sentence) => new(outcome, null, sentence, null);
}
