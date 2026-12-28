using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a ticket from a message somebody reacts to with the workspace's filing emoji
/// (<see cref="EfHatchChatWorkspace.FilingEmoji"/>) or its own emoji for a type
/// (<see cref="EfHatchChatWorkspace.TypeEmoji"/>), already matched before this is queued
/// (<see cref="ChatListenService"/>). A type emoji files a ticket of that type, whatever the words say. The ticket is filed in the name of whoever added the
/// reaction, not the message's own author. A message that already carries
/// <see cref="ChatMentionFiler.FiledReaction"/>, whoever added it, is not filed again. Filing
/// itself stays <see cref="ChatMentionFiler.HandleAsync(int, ChatMention, CancellationToken)"/>:
/// this class only turns a reaction into the mention it expects.
/// </summary>
public sealed class ChatReactionFiler(IChatProvider provider, ChatMentionFiler filer, ILogger<ChatReactionFiler> logger) : IChatReactionHandler
{
    public async Task HandleAsync(int workspaceId, ChatReactionAdded reaction, CancellationToken ct)
    {
        if (await filer.OpenAsync(workspaceId, ct) is not var (workspace, secret)) return;

        // The listener filters too, but its copy of the setting can be a tick behind.
        var type = ChatTypeEmoji.TypeOfReaction(reaction.Name, workspace.TypeEmoji);
        if (type is null && reaction.Name != workspace.FilingEmoji) return;

        var read = await provider.ReadMessageAsync(secret, reaction.ChannelId, reaction.MessageId, null, ct);
        if (read.Refusal is not null)
        {
            logger.LogWarning(
                "A message reacted to in chat workspace {WorkspaceId} could not be read: {Refusal}", workspaceId, read.Refusal);
            return;
        }

        if (read.Reactions.Contains(ChatMentionFiler.FiledReaction)) return;

        var mention = new ChatMention(
            reaction.MemberId, reaction.ChannelId, reaction.MessageId, read.ThreadId ?? reaction.MessageId, read.Text ?? "", read.Members,
            Type: type);

        await filer.HandleAsync(workspaceId, mention, ct);
    }
}
