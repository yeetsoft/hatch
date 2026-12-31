using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a ticket from a message that mentions the app in any channel it is in, in the project the
/// message, the channel's name or the channel's room names (<see cref="ChatProjectChoice"/>), then
/// answers in the message's thread - "created 🔧 task HA-12 Title" - and puts
/// <see cref="FiledReaction"/> and the type's emoji on the message, so it is plain the ticket exists
/// and what it is. Anybody in the
/// channel may file. The ticket is filed in the name of the person the member is linked to, else in
/// the member's own name, and lands where a program's ticket does: the column marked for filing,
/// else the leftmost. A mention inside a thread brings the thread and its screenshots along, with a
/// link back to it.
///
/// <para>The answer carries buttons that correct the ticket's type or project
/// (<see cref="ChatFilingFixes"/>). Where no project can be chosen the answer asks, with a button for
/// each candidate, and a press files the ticket (<see cref="FileFromAskAsync"/>); the mention's text is
/// kept until then, for <see cref="AskLifetime"/> at most.</para>
///
/// <para>A reply the same member posts in that thread within <see cref="FollowUpWindow"/>, while the
/// ticket still stands in the column it was filed in, is appended to the description as their edit.
/// Nothing is said or reacted in chat, and a reply that is not appended is not kept. The one
/// exception is a reply, or a mention, that says only <c>cancel</c>: it is answered with how to remove
/// the ticket in Hatch, and changes nothing.</para>
/// </summary>
/// <remarks>
/// Like <see cref="ReflectionCadenceJob"/>, never <see cref="IssuesController.CreateIssueAsync"/>:
/// there is no request here to name the actor. The listener resolves this in a fresh scope with no
/// HTTP context, so the query filters hide nothing. The message's text is somebody's words: it is
/// never logged, and neither is a token.
/// </remarks>
public sealed class ChatMentionFiler(
    HatchContext db, IChatProvider provider, SecretProtector protector, ChatLinkRoster roster, ChatLinks links,
    RankService ranks, TimeProvider time, ILogger<ChatMentionFiler> logger) : IChatMentionHandler, IChatMessageHandler
{
    private readonly ChatTypeReaction typeReaction = new(provider);

    /// <summary>The reaction put on a message a ticket was filed from.</summary>
    public const string FiledReaction = "white_check_mark";

    /// <summary>How long after filing the member's replies in the thread are still read.</summary>
    public static readonly TimeSpan FollowUpWindow = TimeSpan.FromMinutes(10);

    /// <summary>What the reply says before the type, the key and the title.</summary>
    public const string FiledPrefix = "created";

    /// <summary>Who a ticket is filed by when the member can be named no other way.</summary>
    public const string Somebody = "somebody in chat";

    /// <summary>Who wrote a message of a thread, where the service cannot name them.</summary>
    public const string Unnamed = "Somebody";

    /// <summary>What the reply adds where the thread a mention is in could not be read.</summary>
    public const string ThreadUnread = "the thread could not be read";

    /// <summary>How many of a thread's screenshots come along.</summary>
    private const int MaxThreadImages = 6;

    /// <summary>
    /// What every read of the service before filing is made within, screenshots included. It is well
    /// inside the time a mention is given (<c>ChatListen.HandlerTimeout</c>), so a slow service leaves
    /// time to store the ticket and reply.
    /// </summary>
    private static readonly TimeSpan GatherBudget = TimeSpan.FromSeconds(18);

    /// <summary>What a thread is read within, inside <see cref="GatherBudget"/>.</summary>
    private static readonly TimeSpan ThreadBudget = TimeSpan.FromSeconds(8);

    /// <summary>What one batch of name lookups, or the channel's, is made within, inside <see cref="GatherBudget"/>.</summary>
    private static readonly TimeSpan NameBudget = TimeSpan.FromSeconds(5);

    /// <summary>
    /// What all of a ticket's screenshots are fetched within, inside <see cref="GatherBudget"/>, so a
    /// slow download never costs the ticket.
    /// </summary>
    private static readonly TimeSpan ImageBudget = TimeSpan.FromSeconds(10);

    /// <summary>What a read that ran out of time is refused with.</summary>
    private const string OutOfTime = "the service did not answer in time";

    /// <summary>Enough for <see cref="PersonPhoto.TryDetectContentType"/>, which refuses a longer span over 2 MB.</summary>
    private const int SniffBytes = 16;

    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    /// <summary>How long a reply that asks which project waits for a press, and keeps the mention's text.</summary>
    public static readonly TimeSpan AskLifetime = TimeSpan.FromHours(24);

    /// <summary>The reply that asks which project, kept so a press can file the ticket and edit it.</summary>
    private sealed record AskedReply(long RowId, string MessageId);

    /// <summary>
    /// Where a filing is answered. In a thread it is the mention's own thread, and the message carries
    /// reactions. For a command it is the person alone, at an address the service gave: there is no
    /// thread, no message to react to and no message id to tie a ticket to, so its answer carries a stored row's id.
    /// </summary>
    /// <param name="Mention">What was said. A command's has no message and no thread: their ids are empty.</param>
    /// <param name="ReplyUrl">Where a command is answered, or null in a thread. Never logged.</param>
    /// <param name="ReplaceOriginal">Whether the answer takes the place of the private message pressed.</param>
    private sealed record Answer(ChatMention Mention, string? ReplyUrl = null, bool ReplaceOriginal = false)
    {
        public bool InThread => ReplyUrl is null;
    }

    /// <summary>The stand-in message id of an ask made by a command, unique so the ask is found by its row.</summary>
    internal const string CommandAskPrefix = "command-";

    /// <summary>A command as the filer reads it: words from a member, with no message and no thread.</summary>
    private static ChatMention MentionOf(ChatCommand command) =>
        new(command.MemberId, command.ChannelId, "", "", command.Text, []);

    public Task HandleAsync(int workspaceId, ChatMention mention, CancellationToken ct) =>
        MentionAsync(workspaceId, new Answer(mention), null, null, ct);

    /// <summary>
    /// Files the ticket a command asked for, or asks which project, and answers the typist alone. The
    /// command's words are never logged.
    /// </summary>
    public Task HandleAsync(int workspaceId, ChatCommand command, CancellationToken ct) =>
        MentionAsync(workspaceId, new Answer(MentionOf(command), command.ReplyUrl), null, null, ct);

    /// <summary>
    /// Files a ticket from a message nobody addressed to the app, as a mention would be. Where there is
    /// nothing to file it says nothing. A project that cannot be told is still asked for.
    /// </summary>
    public Task FileUnaskedAsync(int workspaceId, ChatMention mention, CancellationToken ct) =>
        MentionAsync(workspaceId, new Answer(mention), null, null, ct, unasked: true);

    /// <summary>
    /// Files the ticket a reply asked about, in the project the press chose, as the member who asked,
    /// and makes the ask the filed reply. False where the reply is not an open ask: not ours, already
    /// filed, <see cref="AskLifetime"/> old, or no longer readable. Its words are gone with it.
    /// </summary>
    /// <param name="askId">Above 0 where a command asked: the row is found by it, not by the message.</param>
    public async Task<bool> FileFromAskAsync(
        int workspaceId, ChatPress press, int projectId, CancellationToken ct, long askId = 0)
    {
        var row = askId > 0
            ? await db.ChatFilingReplies.FirstOrDefaultAsync(
                r => r.Id == askId && r.WorkspaceId == workspaceId && r.ChannelId == press.ChannelId && r.IssueId == null, ct)
            : await db.ChatFilingReplies.FirstOrDefaultAsync(
                r => r.WorkspaceId == workspaceId && r.ChannelId == press.ChannelId && r.MessageId == press.MessageId
                    && r.IssueId == null, ct);
        if (row is null) return false;

        ChatMention? mention = null;
        if (row.Mention is { } stored && time.GetUtcNow() - row.CreatedAt <= AskLifetime)
        {
            try
            {
                mention = JsonSerializer.Deserialize<ChatMention>(stored);
            }
            catch (JsonException)
            {
                // Dropped below with the row: the words cannot be read.
            }
        }

        if (mention is null)
        {
            db.ChatFilingReplies.Remove(row);
            await db.SaveChangesAsync(ct);
            return false;
        }

        // An ask by command is its typist's alone: nobody else may file it, and the row stays for them.
        if (askId > 0)
        {
            if (mention.MemberId != press.MemberId) return false;
            await MentionAsync(
                workspaceId, new Answer(mention, press.ReplyUrl, ReplaceOriginal: true), projectId,
                new AskedReply(row.Id, row.MessageId), ct);
            return true;
        }

        await MentionAsync(workspaceId, new Answer(mention), projectId, new AskedReply(row.Id, row.MessageId), ct);
        return true;
    }

    private async Task MentionAsync(
        int workspaceId, Answer answer, int? forcedProjectId, AskedReply? asked, CancellationToken ct,
        bool unasked = false)
    {
        var mention = answer.Mention;

        // For reads of the service only: the database, the reply and the reaction keep the handler's token.
        using var gathering = new CancellationTokenSource(GatherBudget, time);
        using var gather = CancellationTokenSource.CreateLinkedTokenSource(ct, gathering.Token);

        if (await OpenAsync(workspaceId, ct) is not var (workspace, secret)) return;

        // Only a mention of its own: the words stored with an ask were not a cancel when they were asked.
        if (answer.InThread && forcedProjectId is null && IsCancel(mention.Text) &&
            await FiledThreadAsync(workspaceId, mention.ChannelId, mention.ThreadId, mention.MemberId, ct) is { } recent &&
            time.GetUtcNow() - recent.FiledAt <= FollowUpWindow)
        {
            await AnswerCancelAsync(secret, recent, mention.ChannelId, mention.ThreadId, ct);
            return;
        }

        // Any channel the app is in may file. A room only says what Hatch posts there, and which
        // project to file in when nothing else does.
        var bound = await BoundProjectsAsync(workspaceId, ct);
        if (bound.Count == 0)
        {
            if (unasked) return;

            await ReplyAsync(secret, answer, Said(
                "No project is bound to this workspace, so there is nowhere to file a ticket.",
                "An admin can bind one on Manage → Chat."), ct);
            return;
        }

        var room = await db.ChatRooms.AsNoTracking()
            .FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.ExternalId == mention.ChannelId, ct);
        List<ChatProject> roomProjects = room is null ? [] : await RoomProjectsAsync(room, bound, ct);

        // Asked of the service at most once, and only where the choice of project or the ticket needs it.
        Task<string?>? channelName = null;
        Task<string?> ChannelOnceAsync() => channelName ??= ChannelNameAsync(secret, mention.ChannelId, room, gather.Token, ct);

        var text = await NamedAsync(secret, mention.Text, mention.Members, gather.Token, ct);
        var keys = bound.Select(p => p.Key).ToList();
        ChatFiling filing;
        try
        {
            filing = ChatFilingText.Read(text, keys, workspace.TypeEmoji);
            if (mention.Type is { } reactionType) filing = filing with { Type = reactionType };
        }
        catch (RegexMatchTimeoutException)
        {
            // The text is somebody's words: never logged, only that it could not be read.
            logger.LogWarning("A message in chat workspace {WorkspaceId} took too long to read.", workspaceId);
            if (unasked) return;

            await ReplyAsync(secret, answer, Said(
                "I could not read that message.",
                answer.InThread
                    ? "Try a shorter one, with the title on the first line, like: bug The page will not load"
                    : "Try a shorter one, like: /hatch bug The page will not load"), ct);
            return;
        }

        // A mention that starts its own thread has none to read, and a question is answered without one.
        ChatThreadContext? thread = null;
        // The first message and the recent replies, whose screenshots come along.
        IReadOnlyList<ChatThreadPost> posts = [];
        var unread = false;
        if (!filing.IsHelp && answer.InThread && mention.ThreadId != mention.MessageId)
        {
            using var budget = new CancellationTokenSource(ThreadBudget, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(gather.Token, budget.Token);

            var read = await InTimeAsync(
                within => provider.ReadThreadAsync(
                    secret, mention.ChannelId, mention.ThreadId, mention.MessageId, mention.AppMemberId, within),
                ChatThreadRead.Refused(OutOfTime), linked.Token, ct);
            unread = read.Refusal is not null;
            if (unread && linked.IsCancellationRequested)
                logger.LogWarning("A thread in chat workspace {WorkspaceId} took too long to fetch.", workspaceId);

            if (read.Parent is { } parent)
            {
                var context = await ThreadAsync(workspaceId, secret, parent, read.Replies, gather.Token, ct);
                try
                {
                    filing = ChatFilingText.Read(text, keys, workspace.TypeEmoji, context);
                    if (mention.Type is { } reactionType) filing = filing with { Type = reactionType };
                    thread = context;
                    posts = [parent, .. Recent(read.Replies)];
                }
                catch (RegexMatchTimeoutException)
                {
                    // The message was read on its own: the thread never stops a filing.
                    logger.LogWarning("A thread in chat workspace {WorkspaceId} took too long to read.", workspaceId);
                    unread = true;
                }
            }
        }

        // A question, or a message with nothing to file, is answered before any project is asked for.
        if (filing.IsHelp || filing.Title.Length == 0)
        {
            if (unasked) return;

            await ReplyAsync(secret, answer, Said(
                filing.IsHelp ? "I file tickets." : "What should the ticket say?",
                (unread ? "The thread could not be read. " : "") +
                (answer.InThread
                    ? "Mention me with the title on the first line and any detail beneath it, like: bug The page will not load. "
                    : "Type /hatch and the title, with any detail beneath it, like: /hatch bug The page will not load. ") +
                "Name the type and the project first if you like; without a type it is a story."), ct);
            return;
        }

        ChatProject? project;
        if (forcedProjectId is { } forced)
        {
            project = bound.FirstOrDefault(p => p.Id == forced);
            if (project is null)
            {
                await ReplyAsync(secret, answer, Said(
                    "That project is no longer bound to this workspace.",
                    answer.InThread ? "Mention me again and name another." : "Type /hatch again and name another."), ct);
                return;
            }
        }
        else
        {
            project = filing.ProjectKey is { } named
                ? bound.First(p => p.Key == named)
                : await ChooseAsync(text, bound, roomProjects, ChannelOnceAsync);
        }

        if (project is null)
        {
            var offered = roomProjects.Count > 1 ? roomProjects : bound;
            if (!answer.InThread)
            {
                await AskByCommandAsync(workspaceId, secret, answer, offered, ct);
                return;
            }

            var posted = await ReplyAsync(secret, answer, ChatFiledReply.Ask(offered), ct);
            if (posted.Outcome == ChatSendOutcome.Sent && posted.MessageId is { } askId)
                await StoreAskAsync(workspaceId, mention, askId, ct);
            return;
        }

        // Read ahead of the screenshots, which could use up the time for reading the service.
        var channel = await ChannelOnceAsync();

        var actor = await ActorAsync(workspaceId, secret, mention.MemberId, gather.Token, ct);

        if (thread is not null)
        {
            var permalink = await InTimeAsync(
                within => provider.GetPermalinkAsync(secret, mention.ChannelId, mention.ThreadId, within),
                new ChatPermalinkFound(null, OutOfTime), gather.Token, ct);
            if (permalink.Url is { } link)
            {
                filing = filing with { Description = Under(filing.Description, link) };
            }
        }

        var images = await ImagesAsync(secret, posts, project.Id, gather.Token, ct);
        foreach (var image in images)
            filing = filing with { Description = Under(filing.Description, $"![image](/api/images/{image.Id})") };

        var filed = await FileAsync(
            workspaceId, workspace.FilingStatusId, workspace.Provider, channel, answer, project.Id, filing, unread, images,
            actor, asked, ct);
        if (filed is null)
        {
            await ReplyAsync(secret, answer, Said("The ticket could not be filed.", "Try again in a moment."), ct);
            return;
        }

        logger.LogInformation("Filed {Key} from a message in chat workspace {WorkspaceId}.", filed.Key, workspaceId);

        var reply = ChatFiledReply.Build(
            links, workspace.TypeEmoji, filed.Key, filing.Title, filing.Type, project, filing.TitleIsGuess, unread, bound,
            filed.ReplyRowId, filing.CategoryFiled);

        // A private reply has no message id to tie the ticket to, so its buttons carry the row that was
        // kept with the ticket. There is no thread, no message to react to and no reply to follow.
        if (!answer.InThread)
        {
            await ReplyAsync(
                secret, answer,
                reply with { Actions = [.. reply.Actions!, new ChatAction(ChatShareAction.Write(filed.IssueId), "Post in channel")] },
                ct);
            return;
        }

        // An ask becomes the filed reply, in place. Where it cannot be edited the reply is posted new.
        var messageId = asked?.MessageId;
        if (asked is not null)
        {
            var updated = await provider.UpdateAsync(secret, mention.ChannelId, asked.MessageId, reply, ct);
            if (updated.Outcome != ChatSendOutcome.Sent)
            {
                logger.LogWarning("A reply to a mention in channel {ChannelId} was not edited: {Sentence}", mention.ChannelId, updated.Sentence);
                messageId = null;
            }
        }

        if (messageId is null)
        {
            var posted = await ReplyAsync(secret, answer, reply, ct);
            messageId = posted.Outcome == ChatSendOutcome.Sent ? posted.MessageId : null;
        }

        // The reactions go before the row is kept, so the row says which emoji went on the message: a
        // press on the reply swaps it. Any refusal changes nothing, and nothing is tried again.
        await provider.ReactAsync(secret, mention.ChannelId, mention.MessageId, FiledReaction, ct);
        var reacted = await typeReaction.PutOnAsync(
            secret, mention.ChannelId, mention.MessageId, filing.Type, workspace.TypeEmoji, ct);

        if (messageId is not null)
        {
            var shown = ChatFiledReply.Signature(filed.Key, filing.Type, filing.Title, filing.TitleIsGuess, filing.CategoryFiled);
            await RecordReplyAsync(workspaceId, mention.ChannelId, messageId, filed, filing, unread, shown, asked, reacted, mention.MessageId, ct);
        }
    }

    /// <summary>
    /// Keeps the reply that asked which project, with the mention's words, so a press can file it. Asks
    /// older than <see cref="AskLifetime"/> are dropped here, so their words do not outlast it.
    /// </summary>
    private async Task<long?> StoreAskAsync(int workspaceId, ChatMention mention, string messageId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var expired = await db.ChatFilingReplies
            .Where(r => r.IssueId == null && r.CreatedAt < now - AskLifetime)
            .ToListAsync(ct);
        db.ChatFilingReplies.RemoveRange(expired);

        var row = new EfHatchChatFilingReply
        {
            WorkspaceId = workspaceId,
            ChannelId = mention.ChannelId,
            MessageId = messageId,
            Mention = JsonSerializer.Serialize(mention),
            CreatedAt = now,
        };
        db.ChatFilingReplies.Add(row);

        try
        {
            await db.SaveChangesAsync(ct);
            return row.Id;
        }
        catch (DbUpdateException)
        {
            // The ask is posted; a press on it will say it is no longer open. The words are never kept without a row.
            db.ChangeTracker.Clear();
            logger.LogWarning("A reply asking which project, in chat workspace {WorkspaceId}, could not be kept.", workspaceId);
            return null;
        }
    }

    /// <summary>
    /// Asks the typist of a command which project, privately. The ask is kept first, since its buttons
    /// carry the row's id: a private reply has no message id to find it by. Where it cannot be kept or
    /// sent the typist is told, and no row is left.
    /// </summary>
    private async Task AskByCommandAsync(
        int workspaceId, string secret, Answer answer, List<ChatProject> offered, CancellationToken ct)
    {
        var stored = await StoreAskAsync(workspaceId, answer.Mention, $"{CommandAskPrefix}{Guid.NewGuid():N}", ct);
        if (stored is not { } rowId)
        {
            await ReplyAsync(secret, answer, Said("The ticket could not be filed.", "Try again in a moment."), ct);
            return;
        }

        var posted = await ReplyAsync(secret, answer, ChatFiledReply.Ask(offered, rowId), ct);
        if (posted.Outcome == ChatSendOutcome.Sent) return;

        // Nobody can press what was not sent, and its words are not kept without a question to answer.
        var row = await db.ChatFilingReplies.FirstOrDefaultAsync(r => r.Id == rowId, ct);
        if (row is null) return;
        db.ChatFilingReplies.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Ties the reply that was sent to the ticket, so a press on it finds the ticket by the reply's own
    /// id. The ask's row is already the ticket's (<see cref="FileAsync"/> set it with the ticket); it
    /// only takes what the reply shows, and a new id where the ask could not be edited and the reply was
    /// posted again.
    /// </summary>
    private async Task RecordReplyAsync(
        int workspaceId, string channelId, string messageId, Filed filed, ChatFiling filing, bool unread,
        string shown, AskedReply? asked, ChatTypeReacted reacted, string filedMessageId, CancellationToken ct)
    {
        // A command has no message to carry an emoji, so its row keeps none and a press changes none.
        var kept = string.IsNullOrEmpty(filedMessageId) ? null : filedMessageId;
        var reactedType = kept is null ? null : reacted.Type;
        var reactedName = kept is null ? null : reacted.Name;

        try
        {
            if (asked is not null)
            {
                var row = await db.ChatFilingReplies.FirstOrDefaultAsync(r => r.Id == asked.RowId, ct);
                if (row is null) return;
                row.MessageId = messageId;
                row.Shown = shown;
                row.FiledMessageId = kept;
                row.ReactedType = reactedType;
                row.ReactedName = reactedName;
            }
            else
            {
                db.ChatFilingReplies.Add(new EfHatchChatFilingReply
                {
                    WorkspaceId = workspaceId,
                    ChannelId = channelId,
                    MessageId = messageId,
                    IssueId = filed.IssueId,
                    StatusId = filed.StatusId,
                    TitleIsGuess = filing.TitleIsGuess,
                    ThreadUnread = unread,
                    Shown = shown,
                    FiledMessageId = kept,
                    ReactedType = reactedType,
                    ReactedName = reactedName,
                    CreatedAt = time.GetUtcNow(),
                });
            }

            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The ticket is filed and its reply is up: only its buttons are lost, and they say so when pressed.
            db.ChangeTracker.Clear();
            logger.LogWarning("The reply to a filed ticket in chat workspace {WorkspaceId} could not be kept.", workspaceId);
        }
    }

    /// <summary>Whether a message says only that: trimmed, a closing full stop or bang dropped, in any case.</summary>
    private static bool IsCancel(string text) =>
        string.Equals(text.Trim().TrimEnd('.', '!').TrimEnd(), "cancel", StringComparison.OrdinalIgnoreCase);

    /// <summary>Says how to remove the ticket a thread was filed into: in Hatch. Nothing is changed.</summary>
    private async Task AnswerCancelAsync(
        string token, EfHatchChatFiledThread filed, string channelId, string threadId, CancellationToken ct)
    {
        var issue = await db.Issues.AsNoTracking()
            .Where(i => i.Id == filed.IssueId)
            .Select(i => new { i.Number, ProjectKey = i.Project!.Key })
            .FirstOrDefaultAsync(ct);
        if (issue is null) return;

        var key = IssueKey.Format(issue.ProjectKey, issue.Number);
        var result = await provider.PostInThreadAsync(token, channelId, threadId, new ChatMessageContent(
            $"To remove {key}, open it in Hatch",
            "Use Delete on the issue page. I have not changed it.",
            [], [new ChatLink(key, links.Issue(key))]), ct);
        if (result.Outcome != ChatSendOutcome.Sent)
            logger.LogWarning("A reply in channel {ChannelId} was not sent: {Sentence}", channelId, result.Sentence);
    }

    /// <summary>
    /// Appends a reply to the ticket the same member filed from this thread, while
    /// <see cref="FollowUpWindow"/> is open and the ticket has not left its filing column. Every
    /// check comes before the service is asked anything.
    /// </summary>
    public async Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
    {
        var filed = await FiledThreadAsync(workspaceId, message.ChannelId, message.ThreadId, message.MemberId, ct);
        var now = time.GetUtcNow();
        if (filed is null || now - filed.FiledAt > FollowUpWindow) return;

        // The service may send a message twice: only one later than the last taken is new.
        if (!Later(message.MessageId, filed.LastMessageId)) return;

        // Said alone, in the thread: no appending, and the last message taken stays as it was.
        if (IsCancel(message.Text))
        {
            if (await OpenAsync(workspaceId, ct) is var (_, cancelToken))
                await AnswerCancelAsync(cancelToken, filed, message.ChannelId, message.ThreadId, ct);
            return;
        }

        var issue = await db.Issues.FirstOrDefaultAsync(i => i.Id == filed.IssueId, ct);
        if (issue is null || issue.StatusId != filed.StatusId) return;

        // Asked of the text as it arrived, so a ticket with no room costs no call. Names change the length.
        if (IssueAttachmentsController.Append(issue.Description, message.Text).Length > EfHatchIssue.MaxDescriptionLength) return;

        if (await OpenAsync(workspaceId, ct) is not var (_, secret)) return;

        var text = await NamedAsync(secret, message.Text, message.Members, ct, ct);
        var to = IssueAttachmentsController.Append(issue.Description, text);
        if (to.Length > EfHatchIssue.MaxDescriptionLength) return;

        var actor = await ActorAsync(workspaceId, secret, message.MemberId, ct, ct);

        // What a person's edit of the description does, in IssuesController.
        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.Redescribed,
            Payload = JsonSerializer.Serialize(new { from = issue.Description, to }),
            At = now,
        });
        issue.Description = to;
        IssueTextWriters.SetDescription(issue, new IssueTextWriters.Writer(actor, ActorKind.Person), to);
        issue.ClearLeftWhole();
        issue.DesignDoneAt = null;
        issue.UpdatedAt = now;
        filed.LastMessageId = message.MessageId;

        await db.SaveChangesAsync(ct);

        logger.LogInformation("Appended a thread reply in chat workspace {WorkspaceId} to the ticket filed from it.", workspaceId);
    }

    /// <summary>
    /// What a read of the service answers, or <paramref name="late"/> where <paramref name="within"/> ran
    /// out first. The handler's own token being cancelled is not lateness, and is thrown.
    /// </summary>
    private static async Task<T> InTimeAsync<T>(
        Func<CancellationToken, Task<T>> ask, T late, CancellationToken within, CancellationToken ct)
    {
        try
        {
            return await ask(within);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return late;
        }
    }

    /// <summary>The workspace and its token, or null when it is gone or the token cannot be opened.</summary>
    internal async Task<(EfHatchChatWorkspace Workspace, string Token)?> OpenAsync(int workspaceId, CancellationToken ct)
    {
        var workspace = await db.ChatWorkspaces.AsNoTracking().FirstOrDefaultAsync(w => w.Id == workspaceId, ct);
        if (workspace is null) return null;

        var token = protector.Unprotect(workspace.Token, SecretStores.ChatWorkspace(workspace.Provider, workspace.ExternalId));
        if (token is null)
        {
            logger.LogWarning("Chat workspace {WorkspaceId} was heard from, but its stored token cannot be opened.", workspaceId);
            return null;
        }

        return (workspace, token.Reveal());
    }

    private Task<EfHatchChatFiledThread?> FiledThreadAsync(
        int workspaceId, string channelId, string threadId, string memberId, CancellationToken ct) =>
        db.ChatFiledThreads.FirstOrDefaultAsync(
            t => t.WorkspaceId == workspaceId && t.ChannelId == channelId && t.ThreadId == threadId && t.MemberId == memberId, ct);

    /// <summary>Whether one message's id is later than another's. Slack's are the time it was sent, as a decimal.</summary>
    private static bool Later(string id, string than) =>
        decimal.TryParse(id, NumberStyles.Number, CultureInfo.InvariantCulture, out var a)
        && decimal.TryParse(than, NumberStyles.Number, CultureInfo.InvariantCulture, out var b)
        && a > b;

    /// <summary>The projects bound to the workspace, by key: every project a message here may be filed in.</summary>
    internal async Task<List<ChatProject>> BoundProjectsAsync(int workspaceId, CancellationToken ct)
    {
        var ids = db.ChatWorkspaceProjects.Where(p => p.WorkspaceId == workspaceId).Select(p => p.ProjectId);

        var rows = await db.Projects.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name })
            .ToListAsync(ct);

        return rows.Select(r => new ChatProject(r.Id, r.Key, r.Name)).ToList();
    }

    /// <summary>The room's projects among the bound ones: those it chose, or all of them.</summary>
    private async Task<List<ChatProject>> RoomProjectsAsync(EfHatchChatRoom room, List<ChatProject> bound, CancellationToken ct)
    {
        if (room.AllProjects) return bound;

        var chosen = await db.ChatRoomProjects.Where(p => p.RoomId == room.Id).Select(p => p.ProjectId).ToListAsync(ct);
        return bound.Where(p => chosen.Contains(p.Id)).ToList();
    }

    /// <summary>
    /// The project a message that did not open with one is for: see <see cref="ChatProjectChoice"/>.
    /// A key written in the message settles it without the channel's name being read.
    /// </summary>
    private static async Task<ChatProject?> ChooseAsync(
        string text, List<ChatProject> bound, List<ChatProject> roomProjects, Func<Task<string?>> channel)
    {
        if (ChatProjectChoice.ByKey(text, bound) is { } keyed) return keyed;

        var channelName = await channel();
        return ChatProjectChoice.Choose(text, bound, roomProjects, () => channelName);
    }

    /// <summary>
    /// The channel's name as the service says it, else the room's stored name, else null. No longer
    /// than the ticket holds.
    /// </summary>
    private async Task<string?> ChannelNameAsync(
        string token, string channelId, EfHatchChatRoom? room, CancellationToken within, CancellationToken ct)
    {
        using var budget = new CancellationTokenSource(NameBudget, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(within, budget.Token);
        var found = await InTimeAsync(
            t => provider.FindChannelAsync(token, channelId, t), ChatChannelFound.Refused(OutOfTime), linked.Token, ct);
        var name = found.Channel?.Name ?? room?.Name;

        return name is { Length: > EfHatchIssue.MaxChatChannelNameLength }
            ? name[..EfHatchIssue.MaxChatChannelNameLength]
            : name;
    }

    /// <summary>A message's text, with each member it mentions named where the service can name them.</summary>
    private async Task<string> NamedAsync(
        string token, string text, IReadOnlyList<string> members, CancellationToken within, CancellationToken ct)
    {
        using var budget = new CancellationTokenSource(NameBudget, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(within, budget.Token);

        foreach (var id in members)
        {
            var found = await MemberInTimeAsync(token, id, linked.Token, ct);
            if (found.Member is { } member) text = text.Replace("@" + id, "@" + (member.DisplayName ?? member.Name), StringComparison.Ordinal);
        }

        return text;
    }

    private Task<ChatMemberFound> MemberInTimeAsync(string token, string memberId, CancellationToken within, CancellationToken ct) =>
        InTimeAsync(t => provider.FindMemberAsync(token, memberId, t), ChatMemberFound.Refused(OutOfTime), within, ct);

    /// <summary>
    /// The thread as a ticket quotes it, each person by the name a reader knows them by. Only the first
    /// message and the latest replies can be quoted, so only theirs are looked up; the rest are kept,
    /// unnamed, to be counted.
    /// </summary>
    private async Task<ChatThreadContext> ThreadAsync(
        int workspaceId, string token, ChatThreadPost parent, IReadOnlyList<ChatThreadPost> replies,
        CancellationToken within, CancellationToken ct)
    {
        using var budget = new CancellationTokenSource(NameBudget, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(within, budget.Token);

        // By member id; empty where the service cannot name one.
        var names = new Dictionary<string, string>();

        async Task<string> NameAsync(string id)
        {
            if (id.Length == 0) return "";
            if (names.TryGetValue(id, out var known)) return known;

            var member = (await MemberInTimeAsync(token, id, linked.Token, ct)).Member;
            var name = string.IsNullOrWhiteSpace(member?.DisplayName) ? member?.Name : member.DisplayName;
            return names[id] = name?.Trim() ?? "";
        }

        async Task<ChatThreadMessage> MessageAsync(ChatThreadPost post)
        {
            var text = post.Text;
            foreach (var id in post.Members)
                if (await NameAsync(id) is { Length: > 0 } mentioned)
                    text = text.Replace("@" + id, "@" + mentioned, StringComparison.Ordinal);

            var author = await NameAsync(post.AuthorId);
            return new ChatThreadMessage(author.Length > 0 ? author : Unnamed, text);
        }

        var first = await MessageAsync(parent);

        var messages = new ChatThreadMessage[replies.Count];
        var quotable = 0;
        for (var i = replies.Count - 1; i >= 0; i--)
            messages[i] = replies[i].Text.Trim().Length > 0 && quotable++ < ChatFilingText.MaxQuotedReplies
                ? await MessageAsync(replies[i])
                : new ChatThreadMessage("", replies[i].Text);

        if (linked.IsCancellationRequested)
            logger.LogWarning("The names in a thread in chat workspace {WorkspaceId} took too long to fetch.", workspaceId);

        return new ChatThreadContext(first, messages);
    }

    /// <summary>
    /// The latest replies, oldest first: as far back as the thread is quoted by count. A reply with no
    /// words is not quoted, so it takes no place in that count, and its screenshot still comes along.
    /// </summary>
    private static IEnumerable<ChatThreadPost> Recent(IReadOnlyList<ChatThreadPost> replies)
    {
        var from = replies.Count;
        var worded = 0;
        while (from > 0)
        {
            if (replies[from - 1].Text.Trim().Length > 0 && ++worded > ChatFilingText.MaxQuotedReplies) break;
            from--;
        }

        return replies.Skip(from);
    }

    /// <summary>
    /// The screenshots posted with these messages, as attachments of the project, not yet stored. A file
    /// that cannot be had, or whose bytes are not an image a ticket can show, is left out.
    /// </summary>
    private async Task<List<EfHatchAttachment>> ImagesAsync(
        string token, IReadOnlyList<ChatThreadPost> posts, int projectId, CancellationToken within, CancellationToken ct)
    {
        var files = posts.SelectMany(p => p.Files)
            .Where(f => ImagesController.ImageContentTypes.Contains(f.MimeType))
            .DistinctBy(f => f.Id)
            .Take(MaxThreadImages)
            .ToList();

        var images = new List<EfHatchAttachment>();
        if (files.Count == 0) return images;

        using var budget = new CancellationTokenSource(ImageBudget, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(within, budget.Token);

        foreach (var file in files)
        {
            ChatFileDownload download;
            try
            {
                download = await provider.DownloadFileAsync(token, file.Url, linked.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Out of time: the ticket is filed with what arrived.
                logger.LogWarning("The screenshots of a chat thread took too long to fetch: {Kept} of {Count} kept.", images.Count, files.Count);
                break;
            }

            // The bytes say what the file is, not the service: a sign-in page can answer for an image.
            if (download.Bytes is not { } bytes ||
                !PersonPhoto.TryDetectContentType(bytes.AsSpan(0, Math.Min(bytes.Length, SniffBytes)), out var contentType, out _))
                continue;

            images.Add(new EfHatchAttachment
            {
                Id = Guid.NewGuid(),
                Bytes = bytes,
                ContentType = contentType,
                FileName = AttachmentsController.NameOf(file.Name),
                Size = bytes.Length,
                CreatedById = null,
                ProjectId = projectId,
                CreatedAt = time.GetUtcNow(),
            });
        }

        return images;
    }

    /// <summary>The linked person's name, else the member's name in the service, else <see cref="Somebody"/>.</summary>
    internal async Task<string> ActorAsync(
        int workspaceId, string token, string memberId, CancellationToken within, CancellationToken ct)
    {
        var personId = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == memberId)
            .OrderBy(l => l.Id)
            .Select(l => (Guid?)l.PersonId)
            .FirstOrDefaultAsync(ct);

        if (personId is { } id && (await roster.NamesAsync([id], ct)).TryGetValue(id, out var name)) return name;

        using var budget = new CancellationTokenSource(NameBudget, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(within, budget.Token);
        var found = await MemberInTimeAsync(token, memberId, linked.Token, ct);
        var memberName = found.Member is { } m ? (string.IsNullOrWhiteSpace(m.DisplayName) ? m.Name : m.DisplayName) : null;

        return string.IsNullOrWhiteSpace(memberName) ? Somebody : memberName.Trim();
    }

    /// <summary>
    /// Mints the ticket, its <c>created</c> event, its screenshots and the record of the thread it was
    /// filed from in one save. Its key, or null when no number could be had.
    /// </summary>
    private async Task<Filed?> FileAsync(
        int workspaceId, int? filingStatusId, string chatProvider, string? channelName, Answer answer,
        int projectId, ChatFiling filing, bool unread, IReadOnlyList<EfHatchAttachment> images, string actor,
        AskedReply? asked, CancellationToken ct)
    {
        var mention = answer.Mention;
        // The column the workspace chose, where it still can be one; else where a program files. Either
        // way no person chose it for this ticket, so it is never gated by WIP.
        var status = filingStatusId is { } chosen
            ? await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == chosen && !s.IsDeferred && !s.IsTerminal, ct)
            : null;
        status ??= await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.AgentFiles && !s.IsDeferred && !s.IsTerminal, ct)
            ?? await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).FirstOrDefaultAsync(ct);
        if (status is null) return null;

        var writer = new IssueTextWriters.Writer(actor, ActorKind.Person);
        var now = time.GetUtcNow();

        for (var attempt = 1; attempt <= MintAttempts; attempt++)
        {
            var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null) return null;

            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber,
                Type = filing.Type,
                Category = filing.CategoryFiled,
                Title = filing.Title,
                Description = filing.Description,
                TitleLevel = filing.TitleGiven ? TitleLevels.Tidy : TitleLevels.Rewrite,
                TitleStandIn = filing.TitleIsGuess,
                ChatProvider = chatProvider,
                ChatChannelName = channelName,
                StatusId = status.Id,
                Rank = await ranks.BottomAsync(status.Id, ct),
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            IssueTextWriters.SetDescription(issue, writer, issue.Description);
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.Created,
                Payload = JsonSerializer.Serialize(new { type = issue.Type, title = issue.Title }),
                At = now,
            });

            project.NextIssueNumber++;
            db.Issues.Add(issue);
            db.Attachments.AddRange(images);

            // Read on each attempt: a retry clears what was tracked. A second ticket from the same
            // thread takes the row over, so replies follow the latest one.
            // A command has no thread to follow; its answer's row is made below.
            if (answer.InThread)
            {
                var filed = await FiledThreadAsync(workspaceId, mention.ChannelId, mention.ThreadId, mention.MemberId, ct);
                if (filed is null)
                {
                    filed = new EfHatchChatFiledThread
                    {
                        WorkspaceId = workspaceId,
                        ChannelId = mention.ChannelId,
                        ThreadId = mention.ThreadId,
                        MemberId = mention.MemberId,
                        LastMessageId = mention.MessageId,
                    };
                    db.ChatFiledThreads.Add(filed);
                }

                filed.Issue = issue;
                filed.StatusId = status.Id;
                filed.FiledAt = now;
                filed.LastMessageId = mention.MessageId;
            }

            // The ask this ticket answers becomes its reply, in the same save, so a press files it once.
            EfHatchChatFilingReply? kept = null;
            if (asked is not null)
            {
                var row = await db.ChatFilingReplies.FirstOrDefaultAsync(r => r.Id == asked.RowId && r.IssueId == null, ct);
                if (row is null) return null;

                row.Issue = issue;
                row.Mention = null;
                row.StatusId = status.Id;
                row.TitleIsGuess = filing.TitleIsGuess;
                row.ThreadUnread = unread;
                if (!answer.InThread)
                {
                    // The answer is private, so its buttons are tied to this row and to who ran the command;
                    // their time runs from now, when the answer is sent, not from the question.
                    row.MemberId = mention.MemberId;
                    row.CreatedAt = now;
                }

                kept = row;
            }
            else if (!answer.InThread)
            {
                // A command's private answer has no message id, so its row is made here, with the ticket, for
                // its buttons to carry. Built on each attempt: a failed save clears what was tracked.
                kept = new EfHatchChatFilingReply
                {
                    WorkspaceId = workspaceId,
                    ChannelId = mention.ChannelId,
                    MessageId = $"{CommandAskPrefix}{Guid.NewGuid():N}",
                    Issue = issue,
                    StatusId = status.Id,
                    TitleIsGuess = filing.TitleIsGuess,
                    ThreadUnread = unread,
                    MemberId = mention.MemberId,
                    CreatedAt = now,
                };
                db.ChatFilingReplies.Add(kept);
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return new Filed(IssueKey.Format(project.Key, issue.Number), issue.Id, status.Id, !answer.InThread && kept is not null ? kept.Id : 0);
            }
            catch (DbUpdateException)
            {
                // Somebody took the number: drop what this attempt staged and read the project again.
                db.ChangeTracker.Clear();
                // Staging tied each screenshot to the project just dropped, which would come back with it.
                foreach (var image in images) image.Project = null;
            }
        }

        logger.LogWarning("A ticket from a chat mention could not be given a number after {Attempts} attempts.", MintAttempts);
        return null;
    }

    private static ChatMessageContent Said(string title, string body) => new(title, body, [], []);

    /// <summary>A paragraph under a description, or alone where there is none.</summary>
    private static string Under(string description, string paragraph) =>
        description.Length > 0 ? $"{description}\n\n{paragraph}" : paragraph;

    /// <summary>
    /// A reply in the mention's thread, or to a command's typist alone. One that cannot be sent is logged
    /// and dropped. Nothing here logs a command's reply address or words, or an exception that might
    /// carry the address.
    /// </summary>
    private async Task<ChatSendResult> ReplyAsync(string token, Answer answer, ChatMessageContent content, CancellationToken ct)
    {
        var mention = answer.Mention;
        if (answer.ReplyUrl is { } replyUrl)
        {
            try
            {
                var sent = await provider.ReplyAsync(replyUrl, content, ct, answer.ReplaceOriginal);
                if (sent.Outcome != ChatSendOutcome.Sent)
                    logger.LogWarning("A reply to a command in channel {ChannelId} was not sent: {Sentence}", mention.ChannelId, sent.Sentence);
                return sent;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // The type alone: an HTTP exception's message can carry the address.
                logger.LogWarning("A reply to a command in channel {ChannelId} failed: {Kind}", mention.ChannelId, ex.GetType().Name);
                return ChatSendResult.Failed(ChatSendOutcome.Unreachable, "the reply could not be sent");
            }
        }

        var result = await provider.PostInThreadAsync(token, mention.ChannelId, mention.ThreadId, content, ct);
        if (result.Outcome != ChatSendOutcome.Sent)
            logger.LogWarning("A reply to a mention in channel {ChannelId} was not sent: {Sentence}", mention.ChannelId, result.Sentence);
        return result;
    }

    /// <summary>A ticket this filer minted: its key, its id, the column it stands in, and for a command the stored row of its private answer (0 elsewhere).</summary>
    private sealed record Filed(string Key, long IssueId, int StatusId, long ReplyRowId = 0);
}
