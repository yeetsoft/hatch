using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a ticket from a message sent to the app directly, or one in a group direct message that
/// mentions it, in the name of whoever sent it. This is the one place that decides a direct message
/// files a ticket, so a change to what one does is made here. It is answered as a mention is, help
/// included, since it is addressed to the app. A reply in a thread files nothing. A message that
/// <see cref="ChatConversationRouter"/> says a conversation takes - from a person with a runner - files
/// nothing either: <see cref="ChatConversationFiler"/> answers it.
/// </summary>
public sealed class ChatDirectMessageFiler(HatchContext db, ChatMentionFiler filer, ChatConversationRouter router) : IChatMessageHandler
{
    public async Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
    {
        if (message.ChannelType is not ("im" or "mpim")) return;
        if (message.ThreadId != message.MessageId) return;

        // Every handler runs for every message, so this one has to stand aside itself.
        if ((await router.DecideAsync(workspaceId, message, ct)).Takes) return;

        // The service may send a message twice: one already filed from is not filed again.
        var filed = await db.ChatFiledThreads.AsNoTracking().AnyAsync(
            t => t.WorkspaceId == workspaceId && t.ChannelId == message.ChannelId && t.ThreadId == message.MessageId
                && t.MemberId == message.MemberId, ct);
        if (filed) return;

        var mention = new ChatMention(
            message.MemberId, message.ChannelId, message.MessageId, message.MessageId, message.Text, message.Members);

        await filer.HandleAsync(workspaceId, mention, ct);
    }
}
