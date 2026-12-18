using System.Text.RegularExpressions;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// The emoji that files a ticket from a message: adding it, with no colons, as a reaction to a
/// message files that message's text as a ticket. A workspace with none set hears nothing - no
/// reaction files anything. See <see cref="ChatTypeEmoji"/> for the emoji a filed message is marked
/// with, a different setting.
/// </summary>
public static partial class ChatFilingEmoji
{
    public const int MaxNameLength = 100;

    /// <summary>
    /// A name as stored: trimmed, with any colons around it taken off, or null for none. Refused,
    /// with a sentence, when it is not a name Slack allows for an emoji, or is
    /// <see cref="Modules.Hatch.ChatMentionFiler.FiledReaction"/>, the one Hatch puts on a message
    /// itself once it is filed.
    /// </summary>
    public static (string? Name, string? Refusal) Normalize(string? input)
    {
        var name = input?.Trim().Trim(':').Trim();
        if (string.IsNullOrEmpty(name)) return (null, null);

        if (name.Length > MaxNameLength)
            return (null, $"a filing emoji name is at most {MaxNameLength} characters");
        if (!Allowed().IsMatch(name))
            return (null, "an emoji name is lower-case letters, numbers, hyphens, underscores and plus signs");
        if (name == Modules.Hatch.ChatMentionFiler.FiledReaction)
            return (null, $"the filing emoji cannot be {Modules.Hatch.ChatMentionFiler.FiledReaction}, since Hatch puts that one on a message once it files it");

        return (name, null);
    }

    [GeneratedRegex("^[a-z0-9_+-]+$")]
    private static partial Regex Allowed();
}
