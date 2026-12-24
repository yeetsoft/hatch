using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// The one place that writes and reads what a question's <em>Stop the clock</em> button carries, so the
/// message that draws it and the press that reads it cannot disagree. The press is read from the action
/// id alone: never from the button's label, or from anybody's name.
/// </summary>
/// <remarks>Form: <c>hatch.clock:{questionId}</c>. Anything else reads as null: a button of another kind is not an error.</remarks>
public static class ChatClockAction
{
    public const string Prefix = "hatch.clock:";

    /// <summary>The text for stopping <paramref name="questionId"/>'s clock.</summary>
    public static string Write(long questionId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(questionId);
        return $"{Prefix}{questionId.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>The question's id <paramref name="actionId"/> names, or null when it is not one of these.</summary>
    public static long? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var id = actionId[Prefix.Length..];

        // ASCII digits only, as ChatPressAction reads them.
        return id.Length > 0 && id.All(c => c is >= '0' and <= '9')
            && long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var questionId)
            ? questionId
            : null;
    }
}
