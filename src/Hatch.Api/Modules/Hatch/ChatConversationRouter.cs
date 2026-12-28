using Hatch.Api.Ef;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a direct message is for.</summary>
public enum ChatConversationRoute
{
    /// <summary>Not a conversation's: whatever else handles a message handles this one.</summary>
    NotForAConversation,

    /// <summary>For a conversation, and nothing is to be done: Slack sent it twice, or its thread is being set up.</summary>
    Handled,

    /// <summary>A reply in a thread that already carries a conversation.</summary>
    Join,

    /// <summary>A reply in a thread whose question asking which runner is still waiting for a press.</summary>
    WaitingOnAPress,

    /// <summary>Starts a conversation on <see cref="ChatConversationDecision.Chosen"/>, or on a candidate where that cannot answer.</summary>
    Start,

    /// <summary>Starts one, but the person must say which runner: more than one can answer and none is chosen.</summary>
    Ask,

    /// <summary>The person has runners and none can answer.</summary>
    NoneUsable,

    /// <summary>A message that only says how long the person has: starts a run of what waits on them, in its own thread. No runner is needed.</summary>
    Run,

    /// <summary>"Stop", said in an open run's thread, or alone while the person has a run with time left: ends it.</summary>
    RunStop,

    /// <summary>Any other reply in an open run's thread, about the item it last sent: offered back as the person's answer or comment, and written only by a press.</summary>
    RunReply,

    /// <summary>"Next", said in an open run's thread while its item is being asked about: passes the item over as Later does and sends the next.</summary>
    RunNext,
}

/// <summary>What <see cref="ChatConversationRouter"/> decided, with what the one that acts on it needs.</summary>
public sealed record ChatConversationDecision(ChatConversationRoute Route)
{
    public static ChatConversationDecision Not { get; } = new(ChatConversationRoute.NotForAConversation);

    /// <summary>Whether a conversation takes the message, so nothing else is to file it.</summary>
    public bool Takes => Route != ChatConversationRoute.NotForAConversation;

    public EfHatchChatLink? Link { get; init; }

    /// <summary>The linked person, or null where the wall is off and they have no row of their own.</summary>
    public EfPerson? Person { get; init; }

    /// <summary>The thread's row, for a join or a question waiting, or the row of the conversation a run item is being asked about in.</summary>
    public EfHatchChatConversation? Row { get; init; }

    /// <summary>For <see cref="ChatConversationRoute.Run"/>: how long the person has, in minutes.</summary>
    public int Minutes { get; init; }

    /// <summary>For <see cref="ChatConversationRoute.RunStop"/>: the open run the message ends. For <see cref="ChatConversationRoute.RunReply"/> and <see cref="ChatConversationRoute.RunNext"/>: the run it is said in.</summary>
    public EfHatchChatWaitingRun? OpenRun { get; init; }

    /// <summary>For <see cref="ChatConversationRoute.RunReply"/> and <see cref="ChatConversationRoute.RunNext"/>: the item the reply is about, the last one the run sent that can still be pressed.</summary>
    public EfHatchChatWaitingRunItem? Item { get; init; }

    /// <summary>A row of this thread that has run out, to be deleted before a new one is made. 0 for none.</summary>
    public long StaleRowId { get; init; }

    /// <summary>What to send: the message, with the words of the Hatch message it replies to in front where it replies to one.</summary>
    public string Text { get; init; } = "";

    /// <summary>Every runner of the person's, for the words where none can answer.</summary>
    public IReadOnlyList<ConversationRunnerView> Runners { get; init; } = [];

    /// <summary>The runners that can answer, the chosen one first where there is one.</summary>
    public IReadOnlyList<ConversationRunnerView> Candidates { get; init; } = [];

    /// <summary>The runner the person chose, or the only one that can answer.</summary>
    public ConversationRunnerView? Chosen { get; init; }
}

/// <summary>
/// Decides, from one message in a direct message, whether a conversation takes it, and if so which.
/// The one place that decides, read by <see cref="ChatConversationFiler"/>, which acts, and by
/// <see cref="ChatDirectMessageFiler"/>, which files nothing where this says yes. Reads only: it makes
/// no row and posts nothing, so asking twice changes nothing.
/// </summary>
/// <remarks>
/// A conversation takes a message in a one-to-one direct message only, from a member whose confirmed
/// link is to a person who has a runner. A group direct message, a channel, a member nobody linked and
/// a person with no runner never reach it, and a reply in a thread that is neither a conversation's nor
/// a reply to one of Hatch's own messages about a failing runner or a stuck ticket is left to the filing work.
/// </remarks>
public sealed class ChatConversationRouter(HatchContext db, AppDbContext appDb, ConversationService conversations, TimeProvider time)
{
    /// <summary>
    /// How long a row with no conversation and no question holds its thread - a start in flight, or the
    /// words said where no runner could answer - before another message in it is taken as new.
    /// </summary>
    internal static readonly TimeSpan InFlight = TimeSpan.FromSeconds(15);

    /// <summary>The most of a Hatch message's words put in front of a reply to it.</summary>
    private const int MaxQuoted = 2000;

    /// <summary>
    /// The subjects of the Hatch messages a reply to starts a conversation: a failing runner and a stuck ticket,
    /// whose subject is <c>ticket:</c>, or <c>stuck:</c> where it was told before its message was kept current.
    /// </summary>
    private static readonly string[] AskedAbout = ["runner-failure:", "ticket:", "stuck:"];

    public async Task<ChatConversationDecision> DecideAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
    {
        if (message.ChannelType != "im" || string.IsNullOrWhiteSpace(message.Text)) return ChatConversationDecision.Not;

        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == message.MemberId)
            .OrderBy(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (link is null) return ChatConversationDecision.Not;

        var person = await appDb.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == link.PersonId, ct);

        var reply = message.ThreadId != message.MessageId;

        // A run needs no runner, so it is decided before the thread's row and the person's runners are read.
        if (await RunAsync(workspaceId, message, link, person, reply, ct) is { } run) return run;
        if (reply && await NextAsync(workspaceId, message, link, person, ct) is { } next) return next;
        if (reply && await ReplyAsync(workspaceId, message, link, person, ct) is { } inRun) return inRun;

        var text = message.Text;
        long stale = 0;

        var row = await db.ChatConversations.AsNoTracking().FirstOrDefaultAsync(
            r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId, ct);

        if (row is not null)
        {
            // The first message again: the service sent it twice.
            if (row.ThreadId == message.MessageId) return Taken(ChatConversationRoute.Handled, link, person, row);

            if (row.ConversationId is not null) return Taken(ChatConversationRoute.Join, link, person, row);

            var since = row.PendingSince ?? row.CreatedAt;
            var life = row.PendingSince is null ? InFlight : ChatMentionFiler.AskLifetime;
            if (time.GetUtcNow() - since < life)
                return Taken(row.PendingSince is null ? ChatConversationRoute.Handled : ChatConversationRoute.WaitingOnAPress, link, person, row);

            // Run out: the thread starts again with this message.
            stale = row.Id;
        }
        else
        {
            var filed = await db.ChatFiledThreads.AsNoTracking().AnyAsync(
                t => t.WorkspaceId == workspaceId && t.ChannelId == message.ChannelId && t.ThreadId == message.ThreadId, ct);
            if (filed) return ChatConversationDecision.Not;

            if (reply)
            {
                if (await HatchWordsAsync(link, message.ThreadId, ct) is not { } said) return ChatConversationDecision.Not;
                text = $"{said}\n\n{message.Text}";
            }
        }

        // A thread that carries a conversation is answered whatever has become of the runner; any other starts only for a person who has one.
        var runners = await conversations.RunnersOfAsync(person, ct);
        if (runners.Count == 0) return ChatConversationDecision.Not;

        var (usable, chosen, candidates) = Pick(runners, link);
        var common = new ChatConversationDecision(ChatConversationRoute.NoneUsable)
        {
            Link = link, Person = person, Text = text, StaleRowId = stale, Runners = runners,
        };
        if (usable.Count == 0) return common;

        if (chosen is null) return common with { Route = ChatConversationRoute.Ask, Candidates = candidates };

        return common with { Route = ChatConversationRoute.Start, Candidates = candidates, Chosen = chosen };
    }

    /// <summary>
    /// Which of a person's runners can answer, which one they chose (or the only one that can), and the ones to try
    /// in order, the chosen one first. The one place that splits them, so a message and a run's button agree.
    /// </summary>
    internal static (IReadOnlyList<ConversationRunnerView> Usable, ConversationRunnerView? Chosen, IReadOnlyList<ConversationRunnerView> Candidates) Pick(
        IReadOnlyList<ConversationRunnerView> runners, EfHatchChatLink link)
    {
        var usable = runners.Where(r => r.Live && r.State != "off").ToList();
        var chosen = usable.FirstOrDefault(r => r.KeyId == link.AssistantRunnerKeyId) ?? (usable.Count == 1 ? usable[0] : null);

        IReadOnlyList<ConversationRunnerView> candidates = chosen is null ? usable : [chosen, .. usable.Where(r => r != chosen)];
        return (usable, chosen, candidates);
    }

    /// <summary>
    /// A run starts from a top-level message that only says how long the person has. "Stop" ends one: as a reply
    /// in an open run's thread, or alone while the link has a run with time left - any other "stop" files what it
    /// always did. Null where the message is neither.
    /// </summary>
    private async Task<ChatConversationDecision?> RunAsync(
        int workspaceId, ChatMessagePosted message, EfHatchChatLink link, EfPerson? person, bool reply, CancellationToken ct)
    {
        if (!reply && ChatMinutesReader.TryRead(message.Text, out var minutes))
            return new ChatConversationDecision(ChatConversationRoute.Run) { Link = link, Person = person, Minutes = minutes };

        if (!ChatMinutesReader.IsStop(message.Text)) return null;

        var now = time.GetUtcNow();
        if (reply)
        {
            var inThread = await db.ChatWaitingRuns.AsNoTracking().FirstOrDefaultAsync(
                r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId
                    && r.EndedAt == null, ct);
            return inThread is null
                ? null
                : new ChatConversationDecision(ChatConversationRoute.RunStop) { Link = link, Person = person, OpenRun = inThread };
        }

        // A run asked about is judged with the runner's wait added, so one past its first end time can still be open.
        EfHatchChatWaitingRun? open = null;
        var candidates = await db.ChatWaitingRuns.AsNoTracking()
            .Where(r => r.LinkId == link.Id && r.EndedAt == null)
            .OrderByDescending(r => r.Id)
            .ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            if (candidate.EndsAt > now
                || candidate.EndsAt + await ChatWaitingRunWait.OfThreadAsync(
                    db, candidate.WorkspaceId, candidate.ChannelId, candidate.ThreadId, now, ct) > now)
            {
                open = candidate;
                break;
            }
        }

        return open is null
            ? null
            : new ChatConversationDecision(ChatConversationRoute.RunStop) { Link = link, Person = person, OpenRun = open };
    }

    /// <summary>
    /// A reply in an open run's thread is about the last item the run sent that can still be pressed. It reads only,
    /// and stands aside for a thread that carries a conversation, which keeps its own replies. Null where the thread
    /// has no open run of this link, or the run has nothing to be about. The same message again is
    /// <see cref="ChatConversationRoute.Handled"/>: Slack sent it twice, or sent it edited, and it carries one id.
    /// </summary>
    private async Task<ChatConversationDecision?> ReplyAsync(
        int workspaceId, ChatMessagePosted message, EfHatchChatLink link, EfPerson? person, CancellationToken ct)
    {
        var open = await db.ChatWaitingRuns.AsNoTracking().FirstOrDefaultAsync(
            r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId
                && r.EndedAt == null && r.LinkId == link.Id, ct);
        if (open is null) return null;

        // The same message again: a "next" Slack sent twice finds its row gone, and a reply sent twice finds its offer made.
        var repeated = await db.ChatWaitingRunItems.AsNoTracking().AnyAsync(
            i => i.RunId == open.Id && i.ReplyMessageId == message.MessageId, ct);
        if (repeated) return new ChatConversationDecision(ChatConversationRoute.Handled) { Link = link, Person = person, OpenRun = open };

        var conversed = await db.ChatConversations.AsNoTracking().AnyAsync(
            r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId, ct);
        if (conversed) return null;

        var now = time.GetUtcNow();
        var item = await db.ChatWaitingRunItems.AsNoTracking()
            .Where(i => i.RunId == open.Id && i.State == EfHatchChatWaitingRunItem.Sent && i.ExpiresAt > now)
            .OrderByDescending(i => i.Id)
            .FirstOrDefaultAsync(ct);
        if (item is null) return null;

        // Where the item can be asked about: the runners that can answer, and the one chosen.
        var runners = await conversations.RunnersOfAsync(person, ct);
        var (_, chosen, candidates) = Pick(runners, link);

        return new ChatConversationDecision(ChatConversationRoute.RunReply)
        {
            Link = link, Person = person, OpenRun = open, Item = item,
            Runners = runners, Candidates = candidates, Chosen = chosen,
        };
    }

    /// <summary>
    /// "Next" in an open run's thread, said while the thread carries a conversation about the item the run last sent:
    /// passes the item over. Said before anyone asked, it is an ordinary reply. Null in every other case.
    /// </summary>
    private async Task<ChatConversationDecision?> NextAsync(
        int workspaceId, ChatMessagePosted message, EfHatchChatLink link, EfPerson? person, CancellationToken ct)
    {
        if (!ChatMinutesReader.IsNext(message.Text)) return null;

        var open = await db.ChatWaitingRuns.AsNoTracking().FirstOrDefaultAsync(
            r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId
                && r.EndedAt == null && r.LinkId == link.Id, ct);
        if (open is null) return null;

        var row = await db.ChatConversations.AsNoTracking().FirstOrDefaultAsync(
            r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId
                && r.ConversationId != null, ct);
        if (row is null) return null;

        var now = time.GetUtcNow();
        var item = await db.ChatWaitingRunItems.AsNoTracking()
            .Where(i => i.RunId == open.Id && i.State == EfHatchChatWaitingRunItem.Sent && i.ExpiresAt > now)
            .OrderByDescending(i => i.Id)
            .FirstOrDefaultAsync(ct);
        if (item is null) return null;

        // Said twice: the first already claimed the item with this message's id.
        if (item.ReplyMessageId == message.MessageId)
            return new ChatConversationDecision(ChatConversationRoute.Handled) { Link = link, Person = person, OpenRun = open };

        return new ChatConversationDecision(ChatConversationRoute.RunNext) { Link = link, Person = person, OpenRun = open, Item = item, Row = row };
    }

    private static ChatConversationDecision Taken(
        ChatConversationRoute route, EfHatchChatLink link, EfPerson? person, EfHatchChatConversation row) =>
        new(route) { Link = link, Person = person, Row = row };

    /// <summary>
    /// What a reply to a Hatch message about a failing runner or a stuck ticket is about, in words to put
    /// in front of it, or null where the thread is not one of those messages.
    /// </summary>
    private async Task<string?> HatchWordsAsync(EfHatchChatLink link, string threadId, CancellationToken ct)
    {
        var kind = ChatOutbox.KindName(ChatMessageKind.Direct);
        var sent = await db.ChatMessages.AsNoTracking()
            .Where(m => m.Kind == kind && m.LinkId == link.Id && m.ExternalId == threadId
                && (m.Subject.StartsWith(AskedAbout[0]) || m.Subject.StartsWith(AskedAbout[1]) || m.Subject.StartsWith(AskedAbout[2])))
            .OrderByDescending(m => m.Id)
            .Select(m => m.Content)
            .FirstOrDefaultAsync(ct);
        if (sent is null || ChatMessageContent.Read(sent) is not { } content) return null;

        return $"This is about a message Hatch sent me: {Told(content)}";
    }

    /// <summary>The words of a message in one run: its title, then its body and lines.</summary>
    internal static string Told(ChatMessageContent content)
    {
        var parts = new List<string>();
        var title = $"{content.TitlePrefix} {content.Title}".Trim();
        if (title.Length > 0) parts.Add(title.TrimEnd('.', ' ') + ".");
        if (!string.IsNullOrWhiteSpace(content.Body)) parts.Add(content.Body.Trim());
        parts.AddRange(content.Lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()));
        parts.AddRange((content.Rich ?? [])
            .Select(line => string.Concat(line.Select(s => s.Text)).Trim())
            .Where(l => l.Length > 0));

        var told = string.Join(' ', parts);
        return told.Length <= MaxQuoted ? told : told[..MaxQuoted].TrimEnd() + "…";
    }
}
