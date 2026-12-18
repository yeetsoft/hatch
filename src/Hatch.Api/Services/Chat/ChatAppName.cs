namespace Hatch.Api.Services.Chat;

/// <summary>
/// What the chat app and its bot are called in the manifest Hatch generates. An install names its
/// own app on the Chat screen, so that pasting a newer manifest over the app never renames it.
/// </summary>
public static class ChatAppName
{
    /// <summary>The name where the install has not chosen one.</summary>
    public const string Default = "Hatch";

    /// <summary>The longest name accepted: Slack's limit for an app's name.</summary>
    public const int MaxLength = 35;

    /// <summary>
    /// The name to store, or null to clear it, or a sentence saying why it is refused. Blank clears;
    /// a name must hold a letter or a digit and fit <see cref="MaxLength"/>.
    /// </summary>
    public static (string? Name, string? Refusal) Normalize(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return (null, null);
        if (trimmed.Length > MaxLength) return (null, $"An app name is at most {MaxLength} characters.");
        if (!trimmed.Any(char.IsLetterOrDigit)) return (null, "An app name needs a letter or a digit.");
        if (trimmed.Any(char.IsControl)) return (null, "An app name is one line of text.");
        return (trimmed, null);
    }
}
