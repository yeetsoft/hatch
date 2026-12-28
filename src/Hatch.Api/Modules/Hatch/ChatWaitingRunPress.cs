using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers a press on a button of a run: does the thing the item asked for as the person the press came from,
/// edits the message to say what was done, and gives out the next item. A press of another kind is left to its own
/// handler, as this one is left alone by theirs.
/// </summary>
/// <remarks>
/// <para>The item's row is the proof the message is Hatch's, so its id, channel and message must match what the
/// press says, or the press is dropped without a word. Then, in this order: the member's confirmed link must be the
/// run's, the item must still be open, and its day must not have gone. Each refusal is a reply only the presser sees
/// and changes nothing.</para>
///
/// <para>A lock on the item, held with the transaction that writes, makes two presses on one button do the thing
/// once: the second waits, reads the first's state and is told it is done. On a database with no locks - the
/// in-memory one the tests read on - there is no such guarantee.</para>
///
/// <para>The edit and the next item come after the lock is let go, so a slow Slack holds nothing. After the run has
/// ended, the item is still finished and its message edited, but nothing new is sent. A reply that cannot be sent is
/// logged and dropped, with the type of the failure alone: the reply address is a credential.</para>
/// </remarks>
public sealed class ChatWaitingRunPress(
    HatchContext db, IEnumerable<IWaitingFinisher> finishers, ChatWaitingRun run, ChatMentionFiler filer, RunTypedWords typed, RunAsk ask,
    IChatProvider provider, ChatLinks links, TimeProvider time, ILogger<ChatWaitingRunPress> logger) : IChatPressHandler
{
    /// <summary>The first half of the advisory lock's key; the second is the item's id.</summary>
    private const int LockClass = 0x72756e;

    /// <summary>What a press came to: nothing to say, a reply to the presser alone, or an item settled.</summary>
    private abstract record Pressed
    {
        public sealed record Ignored : Pressed;

        public sealed record Reply(ChatMessageContent Content) : Pressed;

        public sealed record Settled(
            EfHatchChatWaitingRun Run, EfHatchChatWaitingRunItem Item, ChatMessageContent Edit, bool Finished) : Pressed;

        /// <summary>A reply sent as the person's words: the offer's message is edited, and the item's too where it was settled.</summary>
        public sealed record Typed(EfHatchChatWaitingRun Run, EfHatchChatWaitingRunItem Item, TypedOutcome.Written Written) : Pressed;

        /// <summary>A conversation was started about the item: only the offer's message is edited, and the run does not go on.</summary>
        public sealed record Asked(EfHatchChatWaitingRun Run, string Runner, string? Key) : Pressed;
    }

    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        if (ChatRunAction.Read(press.ActionId) is not { } target) return;

        switch (await TakeAsync(workspaceId, press, target, ct))
        {
            case Pressed.Reply reply:
                await ReplyAsync(workspaceId, press, reply.Content, ct);
                break;

            case Pressed.Settled settled:
                if (await filer.OpenAsync(workspaceId, ct) is not { } opened) return;

                await run.SettleMessageAsync(opened.Token, settled.Run, settled.Item.MessageId!, settled.Edit, ct);
                await run.AdvanceAsync(opened.Token, settled.Run, settled.Finished ? settled.Item : null, ct);
                break;

            case Pressed.Asked asked:
                if (await filer.OpenAsync(workspaceId, ct) is not { } asking) return;

                await run.SettleMessageAsync(asking.Token, asked.Run, press.MessageId, ChatWaitingRunContent.Asking(links, asked.Key, asked.Runner), ct);
                break;

            case Pressed.Typed sent:
                if (await filer.OpenAsync(workspaceId, ct) is not { } workspace) return;

                await run.SettleMessageAsync(workspace.Token, sent.Run, press.MessageId, sent.Written.OfferEdit, ct);
                if (sent.Written.ItemEdit is { } edit && sent.Item.MessageId is { } itemMessage)
                    await run.SettleMessageAsync(workspace.Token, sent.Run, itemMessage, edit, ct);
                if (sent.Written.Advances)
                    await run.AdvanceAsync(workspace.Token, sent.Run, sent.Written.Finished ? sent.Item : null, ct);
                break;
        }
    }

    private async Task<Pressed> TakeAsync(int workspaceId, ChatPress press, ChatRunTarget target, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        if (db.Database.IsNpgsql())
        {
            // Released with the transaction, committed or not, so a press that fails leaves nothing held.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({LockClass}, {unchecked((int)target.ItemId)})", ct);
        }

        var item = await db.ChatWaitingRunItems.Include(i => i.Run).FirstOrDefaultAsync(i => i.Id == target.ItemId, ct);
        // The buttons that send a reply or ask about it are on the offer's message, which is not the item's own.
        var carries = target.Verb is ChatRunAction.Send or ChatRunAction.Ask ? item?.OfferMessageId : item?.MessageId;
        if (item?.Run is not { } thread || thread.WorkspaceId != workspaceId || thread.ChannelId != press.ChannelId
            || carries is null || carries != press.MessageId)
            return new Pressed.Ignored();

        // A link button opens its page in the person's own browser, and Slack posts the press as well: nothing is done.
        if (target.Verb == ChatRunAction.Link) return new Pressed.Ignored();

        // The workspace is the listener's, never the press's: a member id means nothing outside it.
        var link = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (link is null)
            return new Pressed.Reply(Say(
                "Link your Slack account to do this from here",
                "Hatch does not know which person you are in this Slack workspace. Link your account in Settings, then press the button again.",
                new ChatLink("Settings", links.Settings())));

        if (link.Id != thread.LinkId)
            return new Pressed.Reply(Say("This run is not yours", "Only the person who started it can press its buttons. Tell Hatch how long you have to start your own."));

        if (item.State != EfHatchChatWaitingRunItem.Sent)
            return new Pressed.Reply(Say("This one is already done", "Nothing more was changed."));

        var now = time.GetUtcNow();
        if (now >= item.ExpiresAt)
            return new Pressed.Reply(Say("These buttons have expired", "Buttons work for a day. Tell Hatch how long you have to start a new run."));

        var key = item.IssueKey;

        if (target.Verb == ChatRunAction.Later)
        {
            item.State = EfHatchChatWaitingRunItem.Passed;
            item.FinishedAt = now;
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);

            return new Pressed.Settled(thread, item, ChatWaitingRunContent.Settled(links, "⏭️", "Left for later.", key), false);
        }

        if (target.Verb == ChatRunAction.Send)
        {
            // Null once it was sent: the button works once.
            if (item.OfferText is null) return new Pressed.Reply(Say("This one is already sent", "Nothing more was changed."));

            switch (await typed.SendAsync(item, link.PersonId, ct))
            {
                case TypedOutcome.Written written:
                    if (transaction is not null) await transaction.CommitAsync(ct);
                    return new Pressed.Typed(thread, item, written);

                case TypedOutcome.Refused refused:
                    return new Pressed.Reply(refused.Reply);

                default:
                    return new Pressed.Ignored();
            }
        }

        if (target.Verb == ChatRunAction.Ask)
        {
            switch (await ask.AskAsync(item, thread, link, press, ct))
            {
                case AskOutcome.Started started:
                    if (transaction is not null) await transaction.CommitAsync(ct);
                    return new Pressed.Asked(thread, started.Runner, key);

                case AskOutcome.Refused refused:
                    return new Pressed.Reply(refused.Reply);

                default:
                    return new Pressed.Ignored();
            }
        }

        if (finishers.FirstOrDefault(f => f.Handles(item.Kind)) is not { } finisher)
            return new Pressed.Reply(Say("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead."));

        // The person is the link's, read just now - not the run's at its start - so a person who lost the right is refused.
        switch (await finisher.FinishAsync(item, target.Verb, link.PersonId, ct))
        {
            case WaitingFinish.Refused refused:
                return new Pressed.Reply(refused.Reply);

            case WaitingFinish.Finished finished:
                item.State = EfHatchChatWaitingRunItem.Done;
                item.FinishedAt = now;
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);

                return new Pressed.Settled(thread, item, ChatWaitingRunContent.Settled(links, "✅", finished.Said, key), true);

            case WaitingFinish.Cleared cleared:
                item.State = EfHatchChatWaitingRunItem.Cleared;
                item.FinishedAt = now;
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);

                return new Pressed.Settled(thread, item, ChatWaitingRunContent.Settled(links, "☑️", cleared.Said, key), false);

            default:
                return new Pressed.Ignored();
        }
    }

    private async Task ReplyAsync(int workspaceId, ChatPress press, ChatMessageContent reply, CancellationToken ct)
    {
        try
        {
            var result = await provider.ReplyAsync(press.ReplyUrl, reply, ct);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning(
                    "A reply to a button press in chat workspace {WorkspaceId} was not sent: {Sentence}", workspaceId, result.Sentence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry the address.
            logger.LogWarning(
                "A reply to a button press in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
        }
    }

    private static ChatMessageContent Say(string title, string? body, ChatLink? link = null) =>
        new(title, body, [], link is null ? [] : [link]);
}
