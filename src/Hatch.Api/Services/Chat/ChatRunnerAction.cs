using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>What a runner button says: the thread's row, and the runner's key.</summary>
public sealed record ChatRunnerTarget(long RowId, Guid KeyId);

/// <summary>
/// The one place that writes and reads what a button asking which runner answers carries, so the
/// message that draws it and the handler that answers its press cannot disagree. The words to send are
/// never in the id: they are on the row, which only the member who asked may press.
/// </summary>
/// <remarks>Form: <c>hatch.runner:{rowId}:{keyId}</c>. Anything else reads as null, a <c>hatch.fix:</c> button included.</remarks>
public static class ChatRunnerAction
{
    public const string Prefix = "hatch.runner:";

    public static string Write(long rowId, Guid keyId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowId);
        return $"{Prefix}{rowId.ToString(CultureInfo.InvariantCulture)}:{keyId:D}";
    }

    /// <summary>What <paramref name="actionId"/> says, or null when it is not one of these.</summary>
    public static ChatRunnerTarget? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var parts = actionId[Prefix.Length..].Split(':');
        if (parts.Length != 2) return null;

        // ASCII digits only: NumberStyles.None still lets some others through.
        if (parts[0].Length == 0 || !parts[0].All(c => c is >= '0' and <= '9')) return null;
        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row <= 0) return null;
        if (!Guid.TryParseExact(parts[1], "D", out var key)) return null;

        return new ChatRunnerTarget(row, key);
    }
}
