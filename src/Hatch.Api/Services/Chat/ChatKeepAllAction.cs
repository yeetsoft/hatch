namespace Hatch.Api.Services.Chat;

/// <summary>
/// The one place that writes and reads what a return message's <em>Keep all</em> button carries, so the
/// message that draws it and the press that reads it cannot disagree. The press is read from the action id
/// alone, never from the button's label.
/// </summary>
/// <remarks>Form: <c>hatch.keepall:{subject}</c>, where subject is the return message's own. Anything else reads as null.</remarks>
public static class ChatKeepAllAction
{
    public const string Prefix = "hatch.keepall:";

    /// <summary>The text for <em>Keep all</em> on the return message <paramref name="subject"/> names.</summary>
    public static string Write(string subject) => $"{Prefix}{subject}";

    /// <summary>The subject <paramref name="actionId"/> names, or null when it is not one of these.</summary>
    public static string? Read(string? actionId) =>
        actionId is not null && actionId.StartsWith(Prefix, StringComparison.Ordinal) ? actionId[Prefix.Length..] : null;
}
