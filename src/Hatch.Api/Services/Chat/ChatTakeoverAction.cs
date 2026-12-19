using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>What a takeover button says: which message, and what the press asks for.</summary>
public sealed record ChatTakeoverTarget(long RowId, string Verb);

/// <summary>
/// The one place that writes and reads what a takeover button carries, so the message that draws it
/// and the handler that answers its press cannot disagree. The runner and the conversation are never
/// in the id: they are on the row, which the press finds afresh.
/// </summary>
/// <remarks>Form: <c>hatch.takeover:{rowId}:{verb}</c>. Anything else reads as null, a
/// <c>hatch.runner:</c> button included.</remarks>
public static class ChatTakeoverAction
{
    public const string Prefix = "hatch.takeover:";

    /// <summary>Take over once the ticket in flight finishes, or at once where none is.</summary>
    public const string After = "after";

    /// <summary>Take over now, setting the ticket in flight aside.</summary>
    public const string Now = "now";

    /// <summary>Leave the offer; nothing changes but the message.</summary>
    public const string Dismiss = "dismiss";

    /// <summary>Call off a takeover that is not yet held.</summary>
    public const string Cancel = "cancel";

    /// <summary>Give the runner back.</summary>
    public const string GiveBack = "giveback";

    private static readonly string[] Verbs = [After, Now, Dismiss, Cancel, GiveBack];

    public static string Write(long rowId, string verb)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowId);
        if (Array.IndexOf(Verbs, verb) < 0) throw new ArgumentOutOfRangeException(nameof(verb), verb, "not a takeover verb");
        return $"{Prefix}{rowId.ToString(CultureInfo.InvariantCulture)}:{verb}";
    }

    /// <summary>What <paramref name="actionId"/> says, or null when it is not one of these.</summary>
    public static ChatTakeoverTarget? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var parts = actionId[Prefix.Length..].Split(':');
        if (parts.Length != 2 || Array.IndexOf(Verbs, parts[1]) < 0) return null;

        // ASCII digits only: NumberStyles.None still lets some others through.
        if (parts[0].Length == 0 || !parts[0].All(c => c is >= '0' and <= '9')) return null;
        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row <= 0) return null;

        return new ChatTakeoverTarget(row, parts[1]);
    }
}
