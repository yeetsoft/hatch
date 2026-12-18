using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a ticket from a message posted to a channel whose room files every message
/// (<see cref="EfHatchChatRoom.FilesMessages"/>), in the name of whoever posted it. A reply in a
/// thread files nothing. The filing itself is <see cref="ChatMentionFiler.FileUnaskedAsync"/>.
/// </summary>
public sealed class ChatChannelMessageFiler(HatchContext db, ChatMentionFiler filer) : IChatMessageHandler
{
    public async Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
    {
        if (message.ThreadId != message.MessageId) return;

        // Asked of the database, not of the listener's copy, which may be a tick behind a switch turned off.
        var files = await db.ChatRooms.AsNoTracking().AnyAsync(
            r => r.WorkspaceId == workspaceId && r.ExternalId == message.ChannelId && r.FilesMessages, ct);
        if (!files) return;

        // The service may send a message twice: one already filed from is not filed again.
        var filed = await db.ChatFiledThreads.AsNoTracking().AnyAsync(
            t => t.WorkspaceId == workspaceId && t.ChannelId == message.ChannelId && t.ThreadId == message.MessageId
                && t.MemberId == message.MemberId, ct);
        if (filed) return;

        var mention = new ChatMention(
            message.MemberId, message.ChannelId, message.MessageId, message.MessageId, message.Text, message.Members);

        await filer.FileUnaskedAsync(workspaceId, mention, ct);
    }
}
