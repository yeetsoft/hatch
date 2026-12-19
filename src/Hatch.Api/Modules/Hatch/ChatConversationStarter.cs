using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>How a message put into a conversation fared.</summary>
public enum ChatSentOutcome
{
    /// <summary>A turn is queued; the relay answers in the thread.</summary>
    Sent,

    /// <summary>Slack sent the message twice, or another handler took the thread first. Nothing was done, and nothing is to be said.</summary>
    Repeated,

    /// <summary>The conversation would not take it. <see cref="ChatSent.Words"/> says why.</summary>
    Refused,
}

/// <summary>The result of a start or a send. <paramref name="Words"/> is the sentence a person reads, set only for <see cref="ChatSentOutcome.Refused"/>.</summary>
public sealed record ChatSent(ChatSentOutcome Outcome, string? Words = null);

/// <summary>
/// Starts a conversation in a chat thread and puts a message into it, in the order the relay job needs
/// (<see cref="ChatConversationRelayJob"/>): the thread's row first, then the conversation, then the
/// message's own row, then the turn. Shared by the handler of a message and the handler of a press.
/// </summary>
/// <remarks>
/// A row is the claim on a thread, and a message's row the claim on a message, so an event the service
/// repeats is taken once: the unique index refuses the second insert, and this stops. A refusal puts back
/// what it made, so the next attempt starts clean.
/// </remarks>
public sealed class ChatConversationStarter(HatchContext db, ConversationService conversations, TimeProvider time)
{
    /// <summary>
    /// Starts a conversation on <paramref name="runner"/> for the thread of <paramref name="row"/>, which
    /// the caller has saved, and sends <paramref name="text"/> into it as the message
    /// <paramref name="sourceMessageId"/>.
    /// </summary>
    public async Task<ChatSent> StartAsync(
        EfHatchChatConversation row, EfPerson? person, ConversationRunnerView runner, string text, string sourceMessageId,
        CancellationToken ct)
    {
        var (id, refusal) = await conversations.StartAsync(person, runner.Name, ct);
        if (id is not { } conversationId) return Refused(refusal, runner.Name);

        row.ConversationId = conversationId;
        if (!await SaveAsync(ct))
        {
            // The thread's row went while this ran: nothing carries on in it.
            await db.Conversations.Where(c => c.Id == conversationId).ExecuteDeleteAsync(ct);
            return new(ChatSentOutcome.Repeated);
        }

        var conversation = await db.Conversations.FirstAsync(c => c.Id == conversationId, ct);
        var sent = await SendAsync(row, conversation, text, sourceMessageId, ct);

        if (sent.Outcome != ChatSentOutcome.Sent)
        {
            // Put back as it was: the conversation is of no use with no message in it.
            row.ConversationId = null;
            await SaveAsync(ct);
            await db.Conversations.Where(c => c.Id == conversationId).ExecuteDeleteAsync(ct);
        }

        return sent;
    }

    /// <summary>Sends <paramref name="text"/> into the conversation the thread carries, as the message <paramref name="sourceMessageId"/>.</summary>
    public async Task<ChatSent> SendAsync(
        EfHatchChatConversation row, EfHatchConversation conversation, string text, string sourceMessageId, CancellationToken ct)
    {
        // The row before the turn: the relay gives it to the next turn made, and never quotes that turn's prompt.
        var answer = new EfHatchChatConversationAnswer
        {
            ChatConversationId = row.Id, SourceMessageId = sourceMessageId, CreatedAt = time.GetUtcNow(),
        };
        db.ChatConversationAnswers.Add(answer);
        if (!await SaveAsync(ct)) return new(ChatSentOutcome.Repeated);

        var refusal = await conversations.SendAsync(conversation, text, null, ct);
        if (refusal is null) return new(ChatSentOutcome.Sent);

        // Only a row no turn has taken: the relay may have bound it already.
        await db.ChatConversationAnswers.Where(a => a.Id == answer.Id && a.TurnId == null).ExecuteDeleteAsync(ct);
        db.Entry(answer).State = EntityState.Detached;

        return Refused(refusal, null);
    }

    private static ChatSent Refused(ConversationRefusal? refusal, string? runner) =>
        new(ChatSentOutcome.Refused,
            string.IsNullOrWhiteSpace(refusal?.Words)
                ? $"{runner ?? "The runner"} cannot start a conversation right now."
                : refusal.Words);

    /// <summary>False where a unique index refused the row, or the thread's row was deleted under it.</summary>
    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception e) when (e is DbUpdateException or DbUpdateConcurrencyException)
        {
            // What failed is dropped from the tracker, and nothing else the caller holds is.
            foreach (var entry in db.ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified).ToList())
                entry.State = EntityState.Detached;

            return false;
        }
    }
}
