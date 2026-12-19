using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Settings;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers in the chat thread of a conversation that has one (<see cref="EfHatchChatConversation"/>):
/// one message edited as a turn's answer grows, carried on in more messages where it is long, then what
/// the turn changed on the board. A timed job, since a turn runs for minutes, longer than a chat
/// listener gives a handler.
/// </summary>
/// <remarks>
/// <para>Each tick first gives every new turn its row (<see cref="EfHatchChatConversationAnswer"/>). A
/// row made for a chat message just before the turn takes it; a turn with none was sent on the Hatch
/// page, and its prompt is quoted in the thread ahead of the answer.</para>
///
/// <para>The answer is built from the turn's lines each time, since none of its words are stored here,
/// and a message is edited only when what it would show has changed, and at most once every
/// <see cref="ChatDelivery.Interval"/>. Splitting looks only at the words before the split, so a message
/// that is full is never edited again.</para>
///
/// <para>The message that offers a takeover of the conversation's runner, and then says where the takeover
/// stands, is kept by <see cref="ChatTakeoverRelay"/>, at the end of each tick.</para>
///
/// <para>Receipts and notices come from what the board recorded, never from what the agent said, and a
/// ticket is named only where its project is bound to the workspace.</para>
///
/// <para>Takes no send lock, as <see cref="ChatFiledReplySyncJob"/> takes none. Never throws, because
/// Quartz re-fires a job that does.</para>
/// </remarks>
[DisallowConcurrentExecution]
public class ChatConversationRelayJob(
    HatchContext db, ChatMentionFiler filer, IChatProvider provider, ChatLinks links, ConversationService conversations,
    Runners runners, IssueClaims claims, ISiteSettingsService settings, TimeProvider time,
    ChatTakeoverRelay takeoverRelay, ILogger<ChatConversationRelayJob> logger) : IAppJob
{
    /// <summary>The most calls to the chat service in one tick, across every workspace.</summary>
    public const int MaxCallsPerTick = 20;

    /// <summary>The most of an answer one message carries, in characters after escaping: the rest of what a message holds is for what follows it.</summary>
    internal const int MaxChunkLength = 2500;

    /// <summary>How long before its turn a chat message's row may have been made.</summary>
    internal static readonly TimeSpan BindWithin = TimeSpan.FromMinutes(1);

    /// <summary>The most receipts one answer lists.</summary>
    private const int MaxReceipts = 10;

    private const int MaxReceiptTitleLength = 80;
    /// <summary>The longest the line under an answer still being written: short enough never to need a message of its own.</summary>
    private const int MaxStatusLength = 300;
    private const int MaxQuoteLength = 500;

    internal const string CarryOn = "Reply in this thread to carry on";
    internal const string OpenInHatch = "Open in Hatch";

    public string Name => "ChatConversationRelay";

    public string Group => "Hatch.Api";

    // Shorter than the five seconds a message is held between edits: a tick as long as the hold comes a
    // moment before it ends as often as after, and the message would then wait for the next one.
    public TimeSpan Interval => TimeSpan.FromSeconds(2);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    /// <summary>A workspace that can be written to this tick, and the projects it carries.</summary>
    private sealed record Target(EfHatchChatWorkspace Workspace, string Token, List<ChatProject> Bound);

    /// <summary>What the notices are judged from, read once in a tick and only when one is needed.</summary>
    private sealed record Facts(
        Dictionary<Guid, Runner> Keyed,
        Dictionary<(string Runner, string Where), (string Key, ClaimSnapshot Claim, string? Status)> Held,
        TimeZoneInfo Zone);

    private Facts? facts;

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await TickAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            // The token is only ever in a header, which no exception's message quotes.
            logger.LogWarning(e, "Answering in chat threads failed - the next tick tries again");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        facts = null;
        await BindAsync(ct);

        var due = await db.ChatConversationAnswers.AsNoTracking()
            .Where(a => !a.Closed && a.TurnId != null)
            .OrderBy(a => a.EditedAt != null)
            .ThenBy(a => a.EditedAt)
            .ThenBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.EditedAt, a.ChatConversation!.WorkspaceId })
            .ToListAsync(ct);

        // Null is a workspace that is left alone for the rest of this tick.
        Dictionary<int, Target?> targets = [];
        var calls = 0;

        foreach (var answer in due)
        {
            if (calls >= MaxCallsPerTick) break;
            ct.ThrowIfCancellationRequested();

            if (time.GetUtcNow() - answer.EditedAt < ChatDelivery.Interval) continue;

            if (!targets.TryGetValue(answer.WorkspaceId, out var target))
                targets[answer.WorkspaceId] = target = await TargetAsync(answer.WorkspaceId, ct);
            if (target is null) continue;

            var (made, stopped) = await RelayAsync(answer.Id, target, MaxCallsPerTick - calls, ct);
            calls += made;
            if (stopped) targets[answer.WorkspaceId] = null;
        }

        // Then the takeover messages, with the workspaces looked at so far and the calls left.
        async Task<string?> TokenOf(int workspaceId)
        {
            if (!targets.TryGetValue(workspaceId, out var target))
                targets[workspaceId] = target = await TargetAsync(workspaceId, ct);
            return target?.Token;
        }

        if (calls < MaxCallsPerTick)
            await takeoverRelay.RunAsync(TokenOf, workspaceId => targets[workspaceId] = null, MaxCallsPerTick - calls, ct);
    }

    /// <summary>Gives every turn of a conversation with a thread its row.</summary>
    private async Task BindAsync(CancellationToken ct)
    {
        var turns = await (
                from c in db.ChatConversations.AsNoTracking()
                where c.ConversationId != null
                join t in db.ConversationTurns.AsNoTracking() on c.ConversationId!.Value equals t.ConversationId
                where t.CreatedAt >= c.CreatedAt && !db.ChatConversationAnswers.Any(a => a.TurnId == t.Id)
                orderby t.CreatedAt, t.Id
                select new { ThreadId = c.Id, TurnId = t.Id, t.CreatedAt })
            .ToListAsync(ct);

        foreach (var turn in turns)
        {
            // Measured from the turn and not from now, so a late tick still knows a chat message's turn.
            var since = turn.CreatedAt - BindWithin;
            var row = await db.ChatConversationAnswers
                .Where(a => a.ChatConversationId == turn.ThreadId && a.TurnId == null && a.SourceMessageId != null
                    && a.CreatedAt >= since && a.CreatedAt <= turn.CreatedAt)
                .OrderBy(a => a.CreatedAt)
                .ThenBy(a => a.Id)
                .FirstOrDefaultAsync(ct);

            if (row is null)
                db.ChatConversationAnswers.Add(new EfHatchChatConversationAnswer
                {
                    ChatConversationId = turn.ThreadId, TurnId = turn.TurnId, CreatedAt = turn.CreatedAt,
                });
            else
                row.TurnId = turn.TurnId;

            await SaveAsync(ct);
        }
    }

    /// <summary>The workspace to write to, or null where it cannot be opened, is another provider's, or is on hold.</summary>
    private async Task<Target?> TargetAsync(int workspaceId, CancellationToken ct)
    {
        if (await filer.OpenAsync(workspaceId, ct) is not var (workspace, token)) return null;
        if (workspace.Provider != provider.Name || workspace.HoldUntil > time.GetUtcNow()) return null;

        return new Target(workspace, token, await filer.BoundProjectsAsync(workspaceId, ct));
    }

    /// <summary>Brings one answer's messages up to date. Answers the calls made, and whether the workspace is to be left.</summary>
    private async Task<(int Calls, bool Stopped)> RelayAsync(long answerId, Target target, int budget, CancellationToken ct)
    {
        var row = await db.ChatConversationAnswers
            .Include(a => a.ChatConversation!).ThenInclude(c => c.Conversation)
            .FirstOrDefaultAsync(a => a.Id == answerId, ct);
        if (row?.ChatConversation is not { Conversation: { } conversation } thread) return (0, false);

        // Read before the lines: a turn that reads as ended has its lines written, or is within the
        // moment after that a second look allows for.
        var turn = await db.ConversationTurns.AsNoTracking().FirstOrDefaultAsync(t => t.Id == row.TurnId, ct);
        if (turn is null)
        {
            row.Closed = true;
            await SaveAsync(ct);
            return (0, false);
        }

        var lines = await db.ConversationEvents.AsNoTracking()
            .Where(e => e.ConversationId == conversation.Id && e.TurnId == turn.Id)
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        var messageIds = ReadList(row.MessageIds);
        var shown = ReadList(row.Shown);
        var contents = await ContentsAsync(row, thread, conversation, turn, lines, target, messageIds.Count, ct);

        var calls = 0;
        var cursor = lines.Count > 0 ? lines[^1].Id : 0;

        for (var i = 0; i < contents.Count; i++)
        {
            var hash = Hash(contents[i]);
            if (i < shown.Count && shown[i] == hash) continue;
            if (calls >= budget) return (calls, false);

            calls++;
            var posting = i >= messageIds.Count;
            var sent = posting
                ? await provider.PostInThreadAsync(target.Token, thread.ChannelId, thread.ThreadId, contents[i], ct)
                : await provider.UpdateAsync(target.Token, thread.ChannelId, messageIds[i], contents[i], ct);

            if (sent.Outcome is not (ChatSendOutcome.Sent or ChatSendOutcome.RoomRefused)) return (calls, true);

            // The thread, the channel or a message is gone: recorded as shown, so it is not asked again.
            if (sent.Outcome == ChatSendOutcome.RoomRefused)
            {
                logger.LogWarning(
                    "An answer in chat workspace {WorkspaceId} could not be posted: {Sentence}",
                    thread.WorkspaceId, sent.Sentence);
                row.Closed = true;
            }

            if (posting && sent.MessageId is { } id) messageIds.Add(id);
            // A post that named no message cannot be edited, and posting it again would repeat it.
            else if (posting) row.Closed = true;

            if (i < shown.Count) shown[i] = hash;
            else shown.Add(hash);

            row.MessageIds = JsonSerializer.Serialize(messageIds);
            row.Shown = JsonSerializer.Serialize(shown);
            row.CursorEventId = cursor;
            row.EditedAt = time.GetUtcNow();
            if (!await SaveAsync(ct)) return (calls, false);
            if (row.Closed) return (calls, false);
        }

        // A turn is marked ended a moment before its last line is written, so it is looked at once more.
        if (turn.State == EfHatchConversationTurn.Ended && time.GetUtcNow() - turn.EndedAt >= ChatDelivery.Interval)
        {
            row.CursorEventId = cursor;
            row.Closed = true;
            await SaveAsync(ct);
        }

        return (calls, false);
    }

    /// <summary>What each of an answer's messages is to show, in order.</summary>
    private async Task<List<ChatMessageContent>> ContentsAsync(
        EfHatchChatConversationAnswer row, EfHatchChatConversation thread, EfHatchConversation conversation,
        EfHatchConversationTurn turn, List<EfHatchConversationEvent> lines, Target target, int posted, CancellationToken ct)
    {
        List<ChatMessageContent> contents = [];

        if (row.SourceMessageId is null && lines.FirstOrDefault(l => l.Kind == EfHatchConversationEvent.User) is { } said)
            contents.Add(Message($"> {Shorten(said.Body, MaxQuoteLength)}"));

        var read = Read(lines);
        var ended = turn.State == EfHatchConversationTurn.Ended;
        var first = !await db.ConversationTurns.AnyAsync(
            t => t.ConversationId == conversation.Id && t.CreatedAt >= thread.CreatedAt && t.CreatedAt < turn.CreatedAt, ct);

        List<IReadOnlyList<ChatSpan>> tail = [];
        if (!ended)
        {
            var notice = await NoticeAsync(conversation, turn, false, ct);
            // A paused runner still answers, so what it is doing says more than that it is paused.
            var status = read.Activity is { } activity && (notice is null || notice.Value.Paused)
                ? activity
                : notice?.Words;
            if (status is not null) tail.Add(Italic(Shorten(status, MaxStatusLength)));
        }
        else
        {
            var end = read.End;
            if (read.Answer.Length == 0 && turn.Outcome == EfHatchConversationTurn.Failed
                && await NoticeAsync(conversation, turn, read.Cut, ct) is { Paused: false } why)
                end = why.Words;
            if (end is not null) tail.Add(Italic(end));

            tail.AddRange(await ReceiptLinesAsync(conversation.Id, turn.Id, target, ct));

            if (first)
            {
                tail.Add(Italic(CarryOn));
                if (links.Conversation(conversation.Id) is { } url) tail.Add([new ChatSpan(OpenInHatch, Url: url)]);
            }

            // What was posted while the turn ran must change, and no message can be edited to nothing.
            // More messages than the quoted prompt means something of the answer's own is up.
            if (tail.Count == 0 && read.Answer.Length == 0 && posted > contents.Count)
                tail.Add(Italic("Finished with no answer."));
        }

        var chunks = Split(read.Answer, MaxChunkLength);
        contents.AddRange(chunks.SkipLast(1).Select(Message));
        var last = chunks.Count > 0 ? chunks[^1] : null;

        if (tail.Count == 0)
        {
            if (last is not null) contents.Add(Message(last));
        }
        else if (ended && last is not null && Escaped(last) + Cost(tail) > SlackChatProvider.MaxTextLength)
        {
            // Too much to follow the words it ends: it goes in a message of its own.
            contents.Add(Message(last));
            contents.Add(Message(null) with { Rich = tail });
        }
        else
        {
            contents.Add(Message(last) with { Rich = tail });
        }

        return contents;
    }

    private async Task<List<IReadOnlyList<ChatSpan>>> ReceiptLinesAsync(
        Guid conversationId, Guid turnId, Target target, CancellationToken ct)
    {
        var receipts = await conversations.ReceiptsAsync(conversationId, [.. target.Bound.Select(p => p.Id)], ct);

        return receipts
            .Where(r => r.TurnId == turnId)
            .Take(MaxReceipts)
            .Select(r => (IReadOnlyList<ChatSpan>)
            [
                new ChatSpan($"{r.Verb.ToLowerInvariant()} {ChatTypeEmoji.For(r.Type, target.Workspace.TypeEmoji)} "),
                new ChatSpan(r.IssueKey, Url: links.Issue(r.IssueKey)),
                new ChatSpan($" {Shorten(r.Title, MaxReceiptTitleLength)}"),
            ])
            .ToList();
    }

    /// <summary>Why the conversation's runner cannot answer, or null. <c>Paused</c> is that it only says the runner is paused.</summary>
    private async Task<(string Words, bool Paused)?> NoticeAsync(
        EfHatchConversation conversation, EfHatchConversationTurn turn, bool cut, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        facts ??= new(
            await conversations.KeyedRunnersAsync(ct),
            await runners.HeldAsync(db, claims, now, ct),
            await ZoneAsync(ct));

        if (conversations.ViewFor(conversation, facts.Keyed, facts.Held, now) is not { } view) return null;

        var cutOff = cut || turn.State != EfHatchConversationTurn.Ended && (await conversations.CutOffAsync(
            [(conversation, turn)], facts.Keyed[conversation.ApiKeyId].Sessions ?? [], now, ct)).Contains(conversation.Id);

        if (AssistantNoticeWords.For(view, cutOff, now, facts.Zone) is not { } words) return null;

        // Paused is the last thing said, so it is all that is wrong where the same view unpaused says nothing.
        var paused = view.Paused && AssistantNoticeWords.For(view with { Paused = false }, cutOff, now, facts.Zone) is null;
        return (words, paused);
    }

    private async Task<TimeZoneInfo> ZoneAsync(CancellationToken ct) =>
        TimeZoneInfo.TryFindSystemTimeZoneById((await settings.GetAsync(ct)).TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>A turn's lines as the thread tells them.</summary>
    /// <param name="Answer">Everything the agent said.</param>
    /// <param name="Activity">The newest thing it was doing.</param>
    /// <param name="End">The line that ended the turn where it did not finish, or null.</param>
    private sealed record Told(string Answer, string? Activity, string? End, bool Cut);

    /// <summary>
    /// Text pieces are cut anywhere, mid-word included, and carry no break of their own: only something
    /// done between two of them ends a paragraph, as on the page (<c>lib/conversationLines.ts</c>).
    /// </summary>
    private static Told Read(List<EfHatchConversationEvent> lines)
    {
        var answer = new StringBuilder();
        string? activity = null, error = null;
        bool interrupted = false, cut = false, stopped = false;

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case EfHatchConversationEvent.Activity:
                    activity = line.Body;
                    interrupted |= answer.Length > 0;
                    break;
                case EfHatchConversationEvent.Text:
                    if (interrupted)
                    {
                        while (answer.Length > 0 && answer[^1] == '\n') answer.Length--;
                        answer.Append("\n\n");
                        interrupted = false;
                    }
                    answer.Append(line.Body);
                    break;
                case EfHatchConversationEvent.Error:
                    error = FirstLine(line.Body);
                    break;
                case EfHatchConversationEvent.Cut:
                    error = FirstLine(line.Body);
                    cut = true;
                    break;
                case EfHatchConversationEvent.Stopped:
                    stopped = true;
                    break;
            }
        }

        return new(answer.ToString().Trim(), activity, stopped ? EfHatchConversationEvent.Stopped : error, cut);
    }

    /// <summary>
    /// The text in pieces of at most <paramref name="max"/> characters once escaped, each cut at the last
    /// paragraph break, line break or space in its second half, else where it is full.
    /// </summary>
    internal static List<string> Split(string text, int max)
    {
        List<string> parts = [];
        var rest = text;

        while (Escaped(rest) > max)
        {
            var fits = 0;
            var used = 0;
            foreach (var rune in rest.EnumerateRunes())
            {
                used += rune.Value switch { '&' => 5, '<' or '>' => 4, _ => rune.Utf16SequenceLength };
                if (used > max) break;
                fits += rune.Utf16SequenceLength;
            }

            var head = rest[..fits];
            var at = head.LastIndexOf("\n\n", StringComparison.Ordinal);
            if (at < fits / 2) at = head.LastIndexOf('\n');
            if (at < fits / 2) at = head.LastIndexOf(' ');
            if (at < fits / 2) at = fits;

            parts.Add(rest[..at].TrimEnd());
            rest = rest[at..].TrimStart();
        }

        if (rest.Length > 0) parts.Add(rest);
        return parts;
    }

    private static int Escaped(string text) => text.Length + text.Sum(c => c switch { '&' => 4, '<' or '>' => 3, _ => 0 });

    /// <summary>No less than what these lines add to a message: each span's words, address and marks.</summary>
    private static int Cost(List<IReadOnlyList<ChatSpan>> lines) =>
        lines.Sum(l => 1 + l.Sum(s => Escaped(s.Text) + (s.Url?.Length ?? 0) + 7));

    private static ChatMessageContent Message(string? body) => new("", body, [], []);

    private static IReadOnlyList<ChatSpan> Italic(string words) => [new ChatSpan(words, Italic: true)];

    private static string FirstLine(string text) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    /// <summary>The text on one line, at most <paramref name="max"/> characters, ending in an ellipsis where cut.</summary>
    private static string Shorten(string text, int max)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= max) return line;

        var at = char.IsHighSurrogate(line[max - 2]) ? max - 2 : max - 1;
        return line[..at].TrimEnd() + "…";
    }

    private static string Hash(ChatMessageContent content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.Write())))[..16];

    private static List<string> ReadList(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];

    /// <summary>False where the row went with its thread or its conversation while this ran.</summary>
    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
