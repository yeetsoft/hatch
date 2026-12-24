using Hatch.Api.Ef;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What <see cref="RunAsk.AskAsync"/> came to.</summary>
public abstract record AskOutcome
{
    /// <summary>Nothing was started; <paramref name="Reply"/> is told to the presser alone.</summary>
    public sealed record Refused(ChatMessageContent Reply) : AskOutcome;

    /// <summary>A conversation was started on <paramref name="Runner"/>, and the item's offer is spent: not saved past the call, since the press's transaction commits.</summary>
    public sealed record Started(string Runner) : AskOutcome;

    /// <summary>Slack sent the press twice, or something else took the thread first. Nothing is to be said.</summary>
    public sealed record Repeated : AskOutcome;
}

/// <summary>
/// Puts a run's item to the person's own runner: one conversation in the run's thread, given the item's words and then
/// what the person typed. The press of <em>Ask about it</em> is the only caller, so the thread's row is made here and
/// never by an offer, and an offer nobody pressed leaves the thread free.
/// </summary>
/// <remarks>
/// One conversation holds a run's thread at a time. <see cref="ChatWaitingRun.AdvanceAsync"/> lets it go whenever the run
/// moves past an item. Where several runners can answer and none is chosen the person is told to choose one in Settings, and
/// nothing is changed: a run has no runner picker. The caller holds a transaction and the item's lock where the database has
/// them, and commits.
/// </remarks>
public sealed class RunAsk(
    HatchContext db, AppDbContext appDb, ConversationService conversations, ChatConversationStarter starter, ChatLinks links,
    TimeProvider time)
{
    public async Task<AskOutcome> AskAsync(
        EfHatchChatWaitingRunItem item, EfHatchChatWaitingRun thread, EfHatchChatLink link, ChatPress press, CancellationToken ct)
    {
        // Null once it was asked, or sent: the button works once.
        if (item.OfferText is not { } typed) return Refuse("This one is already used", "Nothing more was changed.");

        var held = await db.ChatConversations.AsNoTracking().AnyAsync(
            r => r.WorkspaceId == thread.WorkspaceId && r.ChannelId == thread.ChannelId && r.ThreadId == thread.ThreadId, ct);
        if (held) return Refuse("Something is already being asked here", "This thread holds a conversation already. Say next to move on, then ask about the next one.");

        var person = await appDb.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == link.PersonId, ct);
        var runners = await conversations.RunnersOfAsync(person, ct);
        var (usable, chosen, candidates) = ChatConversationRouter.Pick(runners, link);

        if (usable.Count == 0)
            return new AskOutcome.Refused(AssistantNoticeWords.NoneRunning(runners, time.GetUtcNow(), links.Runner));

        if (chosen is null)
        {
            return new AskOutcome.Refused(new ChatMessageContent(
                "Choose which runner answers", "More than one of your runners can answer. Choose one in Settings, then press the button again.",
                [], [new ChatLink("Settings", links.Settings())]));
        }

        // The item's words, then the person's: an older item has none stored, and the typed words go alone.
        var text = item.Told is { Length: > 0 } told ? $"This is about a message Hatch sent me: {told}\n\n{typed}" : typed;

        var row = new EfHatchChatConversation
        {
            WorkspaceId = thread.WorkspaceId, ChannelId = thread.ChannelId, ThreadId = thread.ThreadId, MemberId = press.MemberId,
            CreatedAt = time.GetUtcNow(),
        };
        db.ChatConversations.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(row).State = EntityState.Detached;
            return new AskOutcome.Repeated();
        }

        string? refused = null;
        foreach (var runner in candidates)
        {
            var sent = await starter.StartAsync(row, person, runner, text, item.ReplyMessageId ?? press.MessageId, ct);
            switch (sent.Outcome)
            {
                case ChatSentOutcome.Sent:
                    item.OfferText = null;
                    await db.SaveChangesAsync(ct);
                    return new AskOutcome.Started(runner.Name);

                case ChatSentOutcome.Repeated:
                    return new AskOutcome.Repeated();

                default:
                    refused = sent.Words;
                    break;
            }
        }

        // Every runner refused: the thread is free again, and the person is told why.
        await db.ChatConversations.Where(r => r.Id == row.Id && r.ConversationId == null).ExecuteDeleteAsync(ct);
        db.Entry(row).State = EntityState.Detached;
        return Refuse("That could not be sent", Sentence(refused));
    }

    private static AskOutcome Refuse(string title, string body) => new AskOutcome.Refused(new ChatMessageContent(title, body, [], []));

    private static string Sentence(string? words)
    {
        var said = string.IsNullOrWhiteSpace(words) ? "No runner could take it right now" : words.Trim();
        said = char.ToUpperInvariant(said[0]) + said[1..];
        return said.EndsWith('.') ? said : said + ".";
    }
}
