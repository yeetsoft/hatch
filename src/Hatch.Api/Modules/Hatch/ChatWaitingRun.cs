using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A run in a direct message thread: a person said how long they have, and what waits on them is given out one
/// item at a time, each finished with a button, until the time is up, nothing left fits, nothing waits, or they say
/// "stop". See docs/hatch-in-slack.md, "A few minutes in Slack". No model is called.
/// </summary>
/// <remarks>
/// <para>The clock is judged where an item would be given out - at the start and at each press - and never by a
/// sweep. A run the person walks away from stays open until they press, start another or say "stop"; each item
/// stays pressable for its own day, and a press after the end finishes the item and sends nothing new.</para>
///
/// <para>The row of an item is written before its message is posted, since its id is in the buttons. A message
/// that cannot be posted takes the row back and ends the run, so nothing is left that nobody was shown. A
/// message that cannot be posted is logged with the type of the failure alone: no queue, no retry.</para>
/// </remarks>
public sealed class ChatWaitingRun(
    HatchContext db, IWaitingForPerson list, IEnumerable<IWaitingFinisher> finishers, ChatMentionFiler filer,
    IChatProvider provider, ChatLinks links, TimeProvider time, ILogger<ChatWaitingRun> logger)
{
    /// <summary>
    /// Starts a run in the message's thread. A thread that has a run already was sent twice by the service, and nothing
    /// is done. A run the link has open ends first, with its last message.
    /// </summary>
    public async Task StartAsync(int workspaceId, ChatConversationDecision decision, ChatMessagePosted message, CancellationToken ct)
    {
        if (decision.Link is not { } link) return;
        if (await filer.OpenAsync(workspaceId, ct) is not { } opened) return;

        if (await db.ChatWaitingRuns.AsNoTracking().AnyAsync(
                r => r.WorkspaceId == workspaceId && r.ChannelId == message.ChannelId && r.ThreadId == message.ThreadId, ct))
            return;

        var now = time.GetUtcNow();
        var run = new EfHatchChatWaitingRun
        {
            WorkspaceId = workspaceId, LinkId = link.Id, PersonId = link.PersonId,
            ChannelId = message.ChannelId, ThreadId = message.ThreadId,
            StartedAt = now, EndsAt = now.AddMinutes(decision.Minutes),
        };

        // The unique index refuses a message the service sent twice, as the conversation's row does.
        db.ChatWaitingRuns.Add(run);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(run).State = EntityState.Detached;
            return;
        }

        foreach (var open in await db.ChatWaitingRuns
                     .Where(r => r.LinkId == link.Id && r.EndedAt == null && r.Id != run.Id).ToListAsync(ct))
            await EndAsync(opened.Token, open, EfHatchChatWaitingRun.Replaced, null, true, ct);

        // Slack sends no presses without an app-level token, so a button would do nothing.
        if (opened.Workspace.AppToken is null)
        {
            var items = (await list.ReadAsync(run.PersonId, ct)).Items;
            await PostAsync(opened.Token, run, ChatWaitingRunContent.NoButtons(links, items), ct);
            await EndAsync(opened.Token, run, EfHatchChatWaitingRun.NoButtons, null, false, ct);
            return;
        }

        await AdvanceAsync(opened.Token, run, null, ct);
    }

    /// <summary>Ends the run the decision names, with its last message in its own thread.</summary>
    public async Task StopAsync(int workspaceId, ChatConversationDecision decision, CancellationToken ct)
    {
        if (decision.OpenRun is not { } open) return;
        if (await filer.OpenAsync(workspaceId, ct) is not { } opened) return;

        var run = await db.ChatWaitingRuns.FirstOrDefaultAsync(r => r.Id == open.Id && r.EndedAt == null, ct);
        if (run is null) return;

        await EndAsync(opened.Token, run, EfHatchChatWaitingRun.Stopped, null, true, ct);
    }

    /// <summary>
    /// Goes on from an item that was settled, or from the start: counts what a finished item freed, then ends the run
    /// if the time is up or nothing is to be given, and otherwise gives out the next item. Sends nothing for a run that
    /// has already ended.
    /// </summary>
    /// <param name="finished">The item that was just finished by its own button, or null.</param>
    public async Task AdvanceAsync(string token, EfHatchChatWaitingRun run, EfHatchChatWaitingRunItem? finished, CancellationToken ct)
    {
        // The run moves past an item, so a conversation held about it lets go of the thread: the next item can be asked about.
        await ReleaseThreadAsync(run, ct);

        await db.Entry(run).ReloadAsync(ct);
        if (run.EndedAt is not null) return;

        var waiting = await list.ReadAsync(run.PersonId, ct);

        if (finished is not null)
        {
            // What it frees is counted once the list no longer holds it: a ticket with another question is not yet free.
            run.DoneCount++;
            if (!waiting.Items.Any(i => i.Kind == finished.Kind && i.Key == finished.IssueKey)) run.FreedCount += finished.Frees;
            await db.SaveChangesAsync(ct);
        }

        var now = time.GetUtcNow();
        if (now >= run.EndsAt)
        {
            await EndAsync(token, run, EfHatchChatWaitingRun.TimeUp, waiting, true, ct);
            return;
        }

        var left = run.EndsAt - now;
        var given = await db.ChatWaitingRunItems.AsNoTracking()
            .Where(i => i.RunId == run.Id)
            .Select(i => new { i.Kind, i.IssueKey, i.State, i.Basis })
            .ToListAsync(ct);

        // What was sent or passed over is not given again; a finished one is, so a ticket's next question can follow.
        var skipped = given
            .Where(i => i.State is EfHatchChatWaitingRunItem.Sent or EfHatchChatWaitingRunItem.Passed)
            .Select(i => (i.Kind, i.IssueKey))
            .ToHashSet();

        foreach (var item in waiting.Items)
        {
            if (TimeSpan.FromMinutes(item.Minutes) > left || skipped.Contains((item.Kind, item.Key))) continue;
            if (finishers.FirstOrDefault(f => f.Handles(item.Kind)) is not { } finisher) continue;

            var seen = given.Where(i => i.Kind == item.Kind && i.IssueKey == item.Key && i.Basis is not null)
                .Select(i => i.Basis!).ToHashSet(StringComparer.Ordinal);
            if (await finisher.OfferAsync(item, run.PersonId, seen, ct) is not { } offer) continue;

            await SendAsync(token, run, item, offer, waiting, now, ct);
            return;
        }

        await EndAsync(
            token, run, waiting.Items.Count == 0 ? EfHatchChatWaitingRun.Empty : EfHatchChatWaitingRun.NothingFits, waiting, true, ct);
    }

    /// <summary>
    /// "Next" said while the thread's conversation is open: passes the item over as Later does, edits its message, lets
    /// the conversation go and sends the next item. The item is claimed once, by the one that moves it from sent to
    /// passed, so a "next" Slack sent twice passes one item. A turn still running goes on writing, stamped, and is not
    /// relayed to Slack.
    /// </summary>
    public async Task NextAsync(int workspaceId, ChatConversationDecision decision, ChatMessagePosted message, CancellationToken ct)
    {
        if (decision.OpenRun is not { } open || decision.Item is not { } seen) return;
        if (await filer.OpenAsync(workspaceId, ct) is not { } opened) return;

        var run = await db.ChatWaitingRuns.FirstOrDefaultAsync(r => r.Id == open.Id && r.EndedAt == null, ct);
        if (run is null) return;

        if (!await ClaimPassedAsync(seen.Id, message.MessageId, ct)) return;

        var item = await db.ChatWaitingRunItems.AsNoTracking().FirstAsync(i => i.Id == seen.Id, ct);
        if (item.MessageId is { } itemMessage)
            await SettleMessageAsync(opened.Token, run, itemMessage, ChatWaitingRunContent.Settled(links, "⏭️", "Left for later.", item.IssueKey), ct);

        await AdvanceAsync(opened.Token, run, null, ct);
    }

    /// <summary>
    /// Passes the item over once and takes the message's id as its last reply, in one statement where the database has
    /// them. False where it was not sent any more: another copy of the same "next" got here first.
    /// </summary>
    private async Task<bool> ClaimPassedAsync(long itemId, string messageId, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (db.Database.IsRelational())
        {
            var claimed = await db.ChatWaitingRunItems
                .Where(i => i.Id == itemId && i.State == EfHatchChatWaitingRunItem.Sent)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.State, EfHatchChatWaitingRunItem.Passed)
                    .SetProperty(i => i.FinishedAt, now)
                    .SetProperty(i => i.ReplyMessageId, messageId), ct);
            return claimed > 0;
        }

        var row = await db.ChatWaitingRunItems.FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (row is null || row.State != EfHatchChatWaitingRunItem.Sent) return false;

        (row.State, row.FinishedAt, row.ReplyMessageId) = (EfHatchChatWaitingRunItem.Passed, now, messageId);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Deletes the row of the run thread's conversation, where it has one; its answers go with it. What the person waited
    /// on their runner is given back to the run first, read before the row goes: the run's end moves later by it. See
    /// <see cref="ChatWaitingRunWait"/>.
    /// </summary>
    private async Task ReleaseThreadAsync(EfHatchChatWaitingRun run, CancellationToken ct)
    {
        var wait = await ChatWaitingRunWait.OfThreadAsync(db, run.WorkspaceId, run.ChannelId, run.ThreadId, time.GetUtcNow(), ct);

        if (db.Database.IsRelational())
        {
            var released = await db.ChatConversations
                .Where(r => r.WorkspaceId == run.WorkspaceId && r.ChannelId == run.ChannelId && r.ThreadId == run.ThreadId
                    && r.ConversationId != null)
                .ExecuteDeleteAsync(ct);

            // Only the press that let the thread go gives the wait back, so two presses at once give it once.
            if (released > 0 && wait > TimeSpan.Zero)
                await db.ChatWaitingRuns.Where(r => r.Id == run.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.EndsAt, r => r.EndsAt + wait), ct);
            return;
        }

        var rows = await db.ChatConversations
            .Where(r => r.WorkspaceId == run.WorkspaceId && r.ChannelId == run.ChannelId && r.ThreadId == run.ThreadId
                && r.ConversationId != null)
            .ToListAsync(ct);
        if (rows.Count == 0) return;

        db.ChatConversations.RemoveRange(rows);
        run.EndsAt += wait;
        await db.SaveChangesAsync(ct);
    }

    private async Task SendAsync(
        string token, EfHatchChatWaitingRun run, WaitingItemDto item, WaitingOffer offer, WaitingDto waiting, DateTimeOffset now,
        CancellationToken ct)
    {
        // Written first: its id is in every button's action id.
        var row = new EfHatchChatWaitingRunItem
        {
            RunId = run.Id, Kind = item.Kind, IssueKey = item.Key, Minutes = item.Minutes, Frees = item.Frees,
            State = EfHatchChatWaitingRunItem.Sent, Basis = offer.Basis, SentAt = now, ExpiresAt = now + EfHatchChatWaitingRunItem.Life,
        };
        db.ChatWaitingRunItems.Add(row);
        await db.SaveChangesAsync(ct);

        var content = ChatWaitingRunContent.Item(links, item, offer, row.Id);
        var posted = await PostAsync(token, run, content, ct);
        if (posted?.Outcome == ChatSendOutcome.Sent)
        {
            row.MessageId = posted.MessageId;
            // Kept so a person can ask about the item later; the words are what the message said.
            row.Told = ChatConversationRouter.Told(content);
            await db.SaveChangesAsync(ct);
            return;
        }

        // Nobody was shown it: take the row back, and end.
        db.ChatWaitingRunItems.Remove(row);
        await db.SaveChangesAsync(ct);
        await EndAsync(token, run, EfHatchChatWaitingRun.NotPosted, waiting, true, ct);
    }

    /// <summary>
    /// Ends the run once - the first to end it says so - and, where <paramref name="post"/>, says what was done in
    /// its thread. Reads the list for what still waits where the caller has not.
    /// </summary>
    internal async Task EndAsync(
        string token, EfHatchChatWaitingRun run, string because, WaitingDto? waiting, bool post, CancellationToken ct)
    {
        if (!await TryEndAsync(run, because, ct)) return;
        if (!post) return;

        int? still = null;
        try
        {
            still = (waiting ?? await list.ReadAsync(run.PersonId, ct)).Items.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("What still waits could not be counted for the end of a run: {Kind}", ex.GetType().Name);
        }

        await PostAsync(token, run, ChatWaitingRunContent.Last(links, run.DoneCount, run.FreedCount, still, because), ct);
    }

    /// <summary>Marks the run ended, in one statement where the database has them, so two ends say it once.</summary>
    private async Task<bool> TryEndAsync(EfHatchChatWaitingRun run, string because, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (db.Database.IsRelational())
        {
            var ended = await db.ChatWaitingRuns.Where(r => r.Id == run.Id && r.EndedAt == null).ExecuteUpdateAsync(
                s => s.SetProperty(r => r.EndedAt, now).SetProperty(r => r.EndedBecause, because), ct);
            if (ended == 0) return false;

            await db.Entry(run).ReloadAsync(ct);
            return true;
        }

        await db.Entry(run).ReloadAsync(ct);
        if (run.EndedAt is not null) return false;

        run.EndedAt = now;
        run.EndedBecause = because;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Posts in the run's thread. Null where it was not posted; never throws.</summary>
    internal async Task<ChatSendResult?> PostAsync(string token, EfHatchChatWaitingRun run, ChatMessageContent content, CancellationToken ct)
    {
        try
        {
            var result = await provider.PostInThreadAsync(token, run.ChannelId, run.ThreadId, content, ct);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning("A message of a run in a direct message thread was not posted: {Sentence}", result.Sentence);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry an address.
            logger.LogWarning("A message of a run in a direct message thread failed: {Kind}", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Edits an item's message to say how it was settled. Logged and dropped where it cannot be: the press is done.</summary>
    internal async Task SettleMessageAsync(string token, EfHatchChatWaitingRun run, string messageId, ChatMessageContent content, CancellationToken ct)
    {
        try
        {
            var result = await provider.UpdateAsync(token, run.ChannelId, messageId, content, ct);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning("A message of a run was not edited: {Sentence}", result.Sentence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("A message of a run could not be edited: {Kind}", ex.GetType().Name);
        }
    }
}
