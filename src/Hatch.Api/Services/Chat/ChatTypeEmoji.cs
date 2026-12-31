using Hatch.Api.Modules.Hatch;
using System.Text.RegularExpressions;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// The emoji a message names an issue's type with - "shipped 🔧" - chosen when the message is sent,
/// because the choice is the workspace's. One with a pattern such as <c>issue-{type}</c> gets its own
/// custom emoji alone, <c>:issue-task:</c>, since hovering in Slack names it. One with none gets the
/// standard emoji below and the type in words, <c>🔧 task</c>, since hovering a standard emoji names the
/// picture and not the type. A changelog post uses it, and so will anything else that names a type.
/// </summary>
public static partial class ChatTypeEmoji
{
    /// <summary>Where a pattern puts the type.</summary>
    public const string Placeholder = "{type}";

    public const int MaxPatternLength = 100;

    /// <summary>
    /// The standard emoji, by issue type. A type with none is named in words. None is one a question's
    /// message uses (❓, ✅, 🚀).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Standard = new Dictionary<string, string>
    {
        ["ambition"] = "🎯",
        ["epic"] = "🏛️",
        ["story"] = "📘",
        ["task"] = "🔧",
        ["bug"] = "🪲",
        ["reflection"] = "💭",
        ["brainstorm"] = "💡",
        ["screening"] = "🔍",
        ["shaping"] = "📐",
        ["work"] = "🧩",
    };

    /// <summary>
    /// The standard emoji by the names a chat service writes them in a message's text: Slack sends 🔧,
    /// typed or picked, as <c>:wrench:</c>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> StandardNames = new Dictionary<string, string>
    {
        ["ambition"] = "dart",
        ["epic"] = "classical_building",
        ["story"] = "blue_book",
        ["task"] = "wrench",
        ["bug"] = "beetle",
        ["reflection"] = "thought_balloon",
        ["brainstorm"] = "bulb",
        ["screening"] = "mag",
        ["shaping"] = "triangular_ruler",
        ["work"] = "jigsaw",
    };

    /// <summary>
    /// The type one word of a message names by its emoji, or null: the workspace's own emoji where it
    /// has a pattern, or a standard one, by its picture or its name.
    /// </summary>
    public static string? TypeOf(string word, string? pattern)
    {
        foreach (var (type, emoji) in Standard)
        {
            if (word == emoji || word == emoji.TrimEnd('\uFE0F') || word == $":{StandardNames[type]}:") return type;
            if (!string.IsNullOrEmpty(pattern) && word == $":{pattern.Replace(Placeholder, type, StringComparison.Ordinal)}:") return type;
        }

        return null;
    }

    /// <summary>
    /// The type as the message names it: the workspace's own emoji where it has a pattern, else the
    /// standard emoji and the word, else the word alone.
    /// </summary>
    public static string For(string type, string? pattern) =>
        !string.IsNullOrEmpty(pattern) ? $":{pattern.Replace(Placeholder, type, StringComparison.Ordinal)}:"
        : Standard.TryGetValue(type, out var emoji) ? $"{emoji} {type}"
        : type;

    /// <summary>
    /// The name a reaction to a message takes for the type, with no colons: the workspace's own emoji
    /// where it has a pattern, else the standard emoji's name, else null for a type with neither. A
    /// caller that changes a type later uses it for both the old type and the new one. With no pattern
    /// it is the standard name, which is what a workspace falls back to where its own is unknown.
    /// </summary>
    public static string? ReactionName(string type, string? pattern) =>
        !string.IsNullOrEmpty(pattern) ? pattern.Replace(Placeholder, type, StringComparison.Ordinal)
        : StandardNames.TryGetValue(type, out var name) ? name
        : null;

    /// <summary>
    /// The board type a reaction's name stands for under the workspace's own pattern: the reverse of
    /// <see cref="ReactionName"/>. Null for a name that is no type's, for <c>todo</c>, and always where the
    /// workspace has no pattern, so a standard emoji such as <c>beetle</c> never files.
    /// </summary>
    public static string? TypeOfReaction(string name, string? pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return null;
        foreach (var type in EfHatchIssue.BoardTypes)
            if (ReactionName(type, pattern) == name) return type;
        return null;
    }

    /// <summary>
    /// The content with its title type made an emoji at the end of its title prefix. Content with no
    /// title type is returned as it is.
    /// </summary>
    public static ChatMessageContent Apply(ChatMessageContent content, string? pattern)
    {
        if (string.IsNullOrEmpty(content.TitleType)) return content;

        var emoji = For(content.TitleType, pattern);
        var prefix = string.IsNullOrWhiteSpace(content.TitlePrefix) ? emoji : $"{content.TitlePrefix} {emoji}";
        return content with { TitlePrefix = prefix, TitleType = null };
    }

    /// <summary>
    /// A pattern as stored: trimmed, with any colons around it taken off, or null for none. Refused, with
    /// a sentence, when it is not a name Slack allows for an emoji or does not hold <see cref="Placeholder"/>.
    /// </summary>
    public static (string? Pattern, string? Refusal) Normalize(string? input)
    {
        var pattern = input?.Trim().Trim(':').Trim();
        if (string.IsNullOrEmpty(pattern)) return (null, null);

        if (pattern.Length > MaxPatternLength)
            return (null, $"a type emoji pattern is at most {MaxPatternLength} characters");
        if (!pattern.Contains(Placeholder, StringComparison.Ordinal))
            return (null, $"a type emoji pattern needs {Placeholder} where the type goes, for example issue-{Placeholder}");
        if (!Allowed().IsMatch(pattern.Replace(Placeholder, "x", StringComparison.Ordinal)))
            return (null, "an emoji name is lower-case letters, numbers, hyphens and underscores");

        return (pattern, null);
    }

    [GeneratedRegex("^[a-z0-9_-]+$")]
    private static partial Regex Allowed();
}
