using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// The one place that writes and reads what the "Post in channel" button carries: the ticket's id,
/// not its key, since a move changes the key. The ticket is read afresh at the press, so nothing else
/// needs carrying.
/// </summary>
/// <remarks>Form: <c>hatch.share:{issueId}</c>. Anything else reads as null, a <c>hatch.fix:</c> or
/// <c>hatch.answer:</c> button included: a button of another kind is not an error.</remarks>
public static class ChatShareAction
{
    public const string Prefix = "hatch.share:";

    /// <summary>The button's id for this ticket.</summary>
    public static string Write(long issueId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(issueId);
        return $"{Prefix}{issueId.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>The ticket's id <paramref name="actionId"/> names, or null when it is not one of these.</summary>
    public static long? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var text = actionId[Prefix.Length..];
        return text.Length > 0 && text.All(c => c is >= '0' and <= '9')
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : null;
    }
}
