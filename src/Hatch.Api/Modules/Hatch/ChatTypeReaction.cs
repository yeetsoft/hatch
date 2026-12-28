using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the type emoji on a filed message came to: the type the app last tried it for and the exact name
/// it tried, to keep on the reply's row, and how many calls to the service it took.
/// </summary>
/// <param name="Type">The type whose emoji was tried, or the one already kept where nothing was asked.</param>
/// <param name="Name">The emoji name tried, or null where the type has none.</param>
/// <param name="Calls">Calls made to the service: none where the type had not changed.</param>
public sealed record ChatTypeReacted(string? Type, string? Name, int Calls);

/// <summary>
/// Keeps the type's emoji on the message a ticket was filed from, as the app's own reaction. Filing
/// puts it on and a retype swaps it, by one rule: the workspace's own emoji where it has a pattern, else
/// the standard one, and the standard one again where the service does not know the workspace's.
/// </summary>
/// <remarks>
/// What was tried is returned whether the service took it or not, so a refusal is never tried again: a
/// throttle and a missing scope look the same here, and the emoji is only decoration. Only the name the
/// row kept is taken off, so an emoji somebody else put on is left, and ✅ is never touched.
/// </remarks>
public sealed class ChatTypeReaction(IChatProvider provider)
{
    /// <summary>
    /// Puts the type's emoji on a message. Nothing is tried for a type with no emoji, and nothing again
    /// after any refusal but an unknown name.
    /// </summary>
    public async Task<ChatTypeReacted> PutOnAsync(
        string token, string channelId, string messageId, string type, string? pattern, CancellationToken ct)
    {
        if (ChatTypeEmoji.ReactionName(type, pattern) is not { } name) return new ChatTypeReacted(type, null, 0);

        var calls = 1;
        var outcome = await provider.ReactAsync(token, channelId, messageId, name, ct);
        if (outcome == ChatReactOutcome.UnknownName && !string.IsNullOrEmpty(pattern) &&
            ChatTypeEmoji.ReactionName(type, null) is { } standard)
        {
            calls++;
            await provider.ReactAsync(token, channelId, messageId, standard, ct);
            name = standard;
        }

        return new ChatTypeReacted(type, name, calls);
    }

    /// <summary>
    /// Swaps the emoji for the ticket's new type, from what the row kept. Nothing is asked where the row
    /// kept no message (an older ticket, or a command's) or the type is the one it already tried.
    /// </summary>
    public async Task<ChatTypeReacted> SwapAsync(
        string token, string channelId, string? filedMessageId, string? reactedType, string? reactedName,
        string type, string? pattern, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(filedMessageId) || reactedType == type)
            return new ChatTypeReacted(reactedType, reactedName, 0);

        var calls = 0;
        if (!string.IsNullOrEmpty(reactedName))
        {
            calls++;
            await provider.UnreactAsync(token, channelId, filedMessageId, reactedName, ct);
        }

        var put = await PutOnAsync(token, channelId, filedMessageId, type, pattern, ct);
        return put with { Calls = calls + put.Calls };
    }
}
